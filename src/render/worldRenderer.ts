import * as THREE from 'three';
import { mergeGeometries } from 'three/examples/jsm/utils/BufferGeometryUtils.js';
import {
  type MaiSegmentedRig,
  extractMaiSegmentedRig,
  updateMaiRealisticRig,
} from './proceduralRigBuilder';
import type {
  BuildingDef,
  ChestInstance,
  ChestTier,
  DungeonDefinition,
  DungeonPortalDef,
  DungeonThemeId,
  GameEvent,
  GameState,
  PropKind,
  WorldProp,
  ZoneId,
} from '../game/types';
import {
  OVERWORLD_DATA,
  OVERWORLD_HALF_SIZE,
  getBiomeAt,
  isInsideIsland,
  isInsideVillage,
} from '../data/worldData';
import {
  ALL_NEW_ISLANDS,
  NEW_ISLANDS,
  getBiomeAtNewIsland,
  isInsideNewIsland,
} from '../data/worldIslands';
import { getIslandTerrainHeightLocal } from '../game/shorelineNavigation';
import { DUNGEONS } from '../data/dungeonsData';
import { DUNGEON_PALETTE, GOLD_LIGHT } from '../art/palette';
import { TextureRegistry } from '../art/textureRegistry';
import {
  type WaterDynamicUpdate,
  createWaterGeometry,
  createWaterMaterial,
  updateWaterMaterial,
} from './shaders/waterShader';
import type { WeatherSnapshot } from './weatherSystem';
import {
  SHARED_HERO_BEND_UNIFORMS,
  SHARED_PROP_WIND_UNIFORMS,
  applyInstancedVegetationWindShader,
  createPortalExitVortexMaterial,
  createPortalRunicSealMaterial,
} from './shaders/propShaders';
import type { DynamicLightFlickerMode } from './sceneManager';
import {
  MODEL_CATALOG,
  type ModelKey,
  sharedModelRegistry,
} from './modelRegistry';
import {
  SpatialHashGrid,
  getActiveChunksAround,
  resolveLodTier,
  worldToChunkCoord,
} from '../game/spatialHash';
import { WorldWorkerBridge } from './workerBridge';

const WATER_LEVEL_Y = -0.14;
const CHUNK_SIZE = 44;
const ACTIVE_CHUNK_RADIUS = 3;
const IMMEDIATE_CHUNK_BUILD_RADIUS_SQ = (CHUNK_SIZE * 2.15) * (CHUNK_SIZE * 2.15);
const PROGRESSIVE_CHUNK_BUDGET_MS = 4.5;
const DRAGON_LAIR_CLEARED_EMISSIVE = new THREE.Color(0xffe6ba);
const DRAGON_LAIR_CLEARED_COLOR = new THREE.Color(0xfff2d9);
const DRAGON_LAIR_HEAT_EMISSIVE = new THREE.Color(0xff3d14);

/**
 * Fige les matrices locales des objets strictement statiques (`matrixAutoUpdate = false`)
 * afin d'éliminer les recalculs de matrices CPU par frame sans aucune perte visuelle.
 * Les sous-arbres présents dans `skipSubtrees` restent dynamiques.
 */
function freezeStaticTree(
  root: THREE.Object3D,
  skipSubtrees?: ReadonlySet<THREE.Object3D>,
): number {
  let count = 0;
  const stack: THREE.Object3D[] = [root];
  while (stack.length > 0) {
    const obj = stack.pop()!;
    if (skipSubtrees && skipSubtrees.has(obj)) continue;
    obj.updateMatrix();
    obj.matrixAutoUpdate = false;
    count += 1;
    const children = obj.children;
    for (let i = children.length - 1; i >= 0; i--) {
      stack.push(children[i]);
    }
  }
  root.updateMatrixWorld(true);
  return count;
}

/**
 * Extrait d'une boîte murale UV-mappée ses faces verticales (côtés) et horizontales (dessus/dessous)
 * en 2 géométries indexées prêtes pour `mergeGeometries` (tous les murs = 2 draw calls).
 */
function extractWallSideAndTopGeometries(
  w: number,
  h: number,
  d: number,
  cx: number,
  cy: number,
  cz: number,
  tileSize: number,
): { sideGeo: THREE.BufferGeometry; topGeo: THREE.BufferGeometry } {
  const boxGeo = new THREE.BoxGeometry(w, h, d);
  applyBoxWorldUVs(boxGeo, w, h, d, tileSize);
  boxGeo.translate(cx, cy, cz);

  const srcPos = boxGeo.getAttribute('position') as THREE.BufferAttribute;
  const srcNorm = boxGeo.getAttribute('normal') as THREE.BufferAttribute;
  const srcUv = boxGeo.getAttribute('uv') as THREE.BufferAttribute;
  const srcIdx = boxGeo.getIndex();

  const buildSubset = (ranges: readonly [number, number][]): THREE.BufferGeometry => {
    const indices: number[] = [];
    if (srcIdx) {
      for (let r = 0; r < ranges.length; r++) {
        const [start, count] = ranges[r];
        for (let i = start; i < start + count; i++) {
          indices.push(srcIdx.getX(i));
        }
      }
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', srcPos.clone());
    g.setAttribute('normal', srcNorm.clone());
    g.setAttribute('uv', srcUv.clone());
    g.setIndex(indices);
    return g;
  };

  // BoxGeometry : groupes 0 (+X: 0..5), 1 (-X: 6..11), 2 (+Y: 12..17), 3 (-Y: 18..23), 4 (+Z: 24..29), 5 (-Z: 30..35)
  const sideGeo = buildSubset([
    [0, 12],
    [24, 12],
  ]);
  const topGeo = buildSubset([[12, 12]]);
  boxGeo.dispose();
  return { sideGeo, topGeo };
}

export interface TorchLightPosition {
  x: number;
  y: number;
  z: number;
  intensity?: number;
  distance?: number;
  outdoor?: boolean;
  color?: number;
  flickerMode?: DynamicLightFlickerMode;
}

// Sources lumineuses réelles des lampadaires extérieurs (PointLights physiques decay=2).
export const OVERWORLD_LAMP_LIGHTS: readonly TorchLightPosition[] = [
  { x: 2.4, y: 2.45, z: 21.0, intensity: 13.0, distance: 15.0, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: -4.4, y: 2.45, z: 23.2, intensity: 12.2, distance: 15.0, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: 5.6, y: 2.45, z: 23.2, intensity: 12.2, distance: 15.0, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: 2.8, y: 2.45, z: 31.2, intensity: 12.0, distance: 14.5, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: 0.3, y: 2.45, z: 5.0, intensity: 12.0, distance: 14.5, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: 4.8, y: 2.45, z: -19.0, intensity: 12.0, distance: 14.5, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: 8.2, y: 2.45, z: -36.0, intensity: 12.2, distance: 15.0, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: 17.0, y: 2.45, z: 17.0, intensity: 12.0, distance: 14.5, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: 27.0, y: 2.45, z: 9.0, intensity: 11.5, distance: 14.5, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: -18.0, y: 2.45, z: 10.0, intensity: 12.0, distance: 14.5, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: -32.0, y: 2.45, z: -10.0, intensity: 11.5, distance: 14.5, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: 86.0, y: 2.45, z: 48.0, intensity: 11.8, distance: 14.5, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: 68.0, y: 2.45, z: -84.0, intensity: 11.8, distance: 14.5, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: -79.0, y: 2.45, z: 58.0, intensity: 11.8, distance: 14.5, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: -111.0, y: 2.45, z: -74.0, intensity: 11.8, distance: 14.5, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
  { x: 18.0, y: 2.45, z: -107.0, intensity: 11.8, distance: 14.5, outdoor: true, color: 0xffbe55, flickerMode: 'lamp' },
];

export type TorchLightsHandler = (positions: readonly TorchLightPosition[]) => void;

interface PortalVisual {
  id: string;
  theme: DungeonThemeId;
  levelLabel: string;
  requiresRunicKey: boolean;
  root: THREE.Group;
  sealMesh: THREE.Mesh;
  sealMat: THREE.ShaderMaterial;
  badgeMat: THREE.MeshBasicMaterial;
  sealed: boolean;
  barrierRing: THREE.Mesh | null;
}

interface ChestVisual {
  id: string;
  tier: ChestTier;
  x: number;
  z: number;
  root: THREE.Group;
  modelRoot: THREE.Group;
  lidNode: THREE.Object3D | null;
  lidBaseRotX: number;
  innerGlowMesh: THREE.Mesh | null;
  innerGlowMat: THREE.MeshBasicMaterial | null;
  glowMaterials: THREE.MeshStandardMaterial[];
  shadow: THREE.Mesh;
  stateKey: 'closed' | 'opening' | 'open' | 'locked';
  openAnimProgress: number;
  baseY: number;
  phase: number;
}

interface CrystalVisual {
  id: string;
  x: number;
  z: number;
  root: THREE.Group;
  materials: THREE.MeshStandardMaterial[];
  shadow: THREE.Mesh;
  used: boolean;
  phase: number;
  shakeTimer: number;
}

interface InteractivePropVisual {
  object?: THREE.Object3D;
  instancedMesh?: THREE.InstancedMesh;
  instanceIndex?: number;
  baseX: number;
  baseY: number;
  baseZ: number;
  baseRotY: number;
  baseRotZ: number;
  baseScale: number;
  shakeTimer: number;
  hitDirX: number;
  hitDirZ: number;
  amplitude: number;
}

interface GrassTuftData {
  x: number;
  y: number;
  z: number;
  scale: number;
  phase: number;
  rotY: number;
  bendX: number;
  bendZ: number;
}

interface WindPetalParticle {
  x: number;
  y: number;
  z: number;
  vx: number;
  vy: number;
  vz: number;
  phase: number;
  scale: number;
}

interface TorchVisual {
  x: number;
  z: number;
  instanceIndex: number;
  phase: number;
  light?: THREE.PointLight;
  baseIntensity: number;
}

interface LamppostVisual {
  root: THREE.Group;
  bulbMat: THREE.MeshStandardMaterial;
  lit: boolean;
  phase: number;
}

interface BuildingVisual {
  kind: BuildingDef['kind'];
  x: number;
  z: number;
  root: THREE.Object3D;
  emissiveMaterials: THREE.MeshStandardMaterial[];
  posters?: THREE.Object3D[];
  beacon?: THREE.Object3D;
  phase: number;
}

interface NpcVisual {
  id: string;
  x: number;
  z: number;
  root: THREE.Group;
  modelRoot: THREE.Group;
  mixer: THREE.AnimationMixer | null;
  maiRig?: MaiSegmentedRig | null;
  baseY: number;
  baseRotY: number;
  phase: number;
  state: 'idle' | 'talk' | 'greet';
}

interface BonfireVisual {
  x: number;
  y: number;
  z: number;
  scale: number;
  instanceIndex: number;
  phase: number;
}

interface ChunkVisualBucket {
  readonly id: string;
  readonly x: number;
  readonly z: number;
  readonly key: string;
  readonly cx: number;
  readonly cz: number;
  readonly centerX: number;
  readonly centerZ: number;
  readonly mainGroup: THREE.Group;
  readonly detailGroup: THREE.Group;
}

interface StaticShadowSpec {
  x: number;
  y: number;
  z: number;
  rx: number;
  rz: number;
  rotationY?: number;
}

interface InstancedPropItem {
  x: number;
  y: number;
  z: number;
  scale: number;
  rotY: number;
  isDetail: boolean;
  colorHex?: number;
}

interface OverworldInstancedPool {
  modelKey: ModelKey;
  isDetail: boolean;
  skipSSAO: boolean;
  useInstanceColor: boolean;
  targetHeight: number;
  capacity: number;
  items: InstancedPropItem[];
  meshes: THREE.InstancedMesh[];
}

interface PendingChunkBonfire {
  x: number;
  y: number;
  z: number;
  scale: number;
  rotY: number;
  sinkY: number;
  height: number;
  phase: number;
}

interface PendingChunkWoodProp {
  id: string;
  kind: 'signpost' | 'fence';
  x: number;
  y: number;
  z: number;
  scale: number;
  rotY: number;
}

interface PendingChunkBuildTask {
  readonly cx: number;
  readonly cz: number;
  readonly chunkKey: string;
  readonly centerX: number;
  readonly centerZ: number;
  readonly instancedBatches: Map<ModelKey, InstancedPropItem[]>;
  readonly bonfires: PendingChunkBonfire[];
  readonly woodProps: PendingChunkWoodProp[];
}

interface CachedOverworldState {
  group: THREE.Group;
  disposables: Array<{ dispose(): void }>;
  chunkBuckets: Map<string, ChunkVisualBucket>;
  overworldGroundMat: THREE.MeshStandardMaterial | null;
  islandGroundMats: THREE.MeshStandardMaterial[];
  waterShaderMat: THREE.ShaderMaterial | null;
  lavaPoolMat: THREE.MeshStandardMaterial | null;
  seaLabelMats: THREE.MeshBasicMaterial[];
  portals: PortalVisual[];
  lampposts: LamppostVisual[];
  sharedLampBulbMat: THREE.MeshStandardMaterial | null;
  buildings: BuildingVisual[];
  bonfires: BonfireVisual[];
  bonfireFlameMesh: THREE.InstancedMesh | null;
  bonfireFlameMat: THREE.MeshStandardMaterial | null;
  overworldSignpostMesh: THREE.InstancedMesh | null;
  overworldFenceMesh: THREE.InstancedMesh | null;
  overworldSignpostCount: number;
  overworldFenceCount: number;
  overworldInstancedPools: Map<ModelKey, OverworldInstancedPool>;
  overworldPoolCapacities: Map<ModelKey, number>;
  overworldLandmarksGroup: THREE.Group | null;
  overworldNpcsGroup: THREE.Group | null;
  overworldPortalArchesGroup: THREE.Group | null;
  npcs: NpcVisual[];
  chests: Map<string, ChestVisual>;
  crystals: Map<string, CrystalVisual>;
  interactiveProps: Map<string, InteractivePropVisual>;
  windPetalMesh: THREE.InstancedMesh | null;
  windPetals: WindPetalParticle[];
  pendingChunkTasks: PendingChunkBuildTask[];
  pendingModelRefreshTasks: Array<() => void>;
  needsModelRefresh: boolean;
  buildToken: number;
  staticFrozenCount: number;
}

const PROP_BASE_SIZES: Record<
  PropKind,
  { w: number; h: number; shadowR: number; sinkRatio: number; sways?: boolean }
> = {
  oak_tree: { w: 4.5, h: 4.8, shadowR: 1.55, sinkRatio: 0.02, sways: false },
  twisted_tree: { w: 4.8, h: 5.0, shadowR: 1.6, sinkRatio: 0.02, sways: false },
  snow_pine: { w: 4.2, h: 5.2, shadowR: 1.45, sinkRatio: 0.02, sways: false },
  palm_tree: { w: 4.4, h: 5.5, shadowR: 1.45, sinkRatio: 0.02, sways: false },
  swamp_willow: { w: 5.0, h: 5.3, shadowR: 1.65, sinkRatio: 0.02, sways: false },
  cactus: { w: 2.0, h: 2.6, shadowR: 0.72, sinkRatio: 0.02 },
  rock: { w: 2.3, h: 2.0, shadowR: 1.05, sinkRatio: 0.04 },
  snow_rock: { w: 2.5, h: 2.2, shadowR: 1.1, sinkRatio: 0.04 },
  flower_patch: { w: 1.5, h: 0.8, shadowR: 0, sinkRatio: 0.0 },
  mushroom: { w: 1.4, h: 1.35, shadowR: 0.45, sinkRatio: 0.02 },
  house_cat: { w: 4.8, h: 4.8, shadowR: 1.9, sinkRatio: 0.01 },
  signpost: { w: 1.6, h: 2.0, shadowR: 0.45, sinkRatio: 0.02 },
  fence: { w: 2.2, h: 1.25, shadowR: 0.35, sinkRatio: 0.02 },
  bush: { w: 1.8, h: 1.45, shadowR: 0.72, sinkRatio: 0.02 },
  barrel: { w: 1.3, h: 1.35, shadowR: 0.55, sinkRatio: 0.02 },
  well: { w: 2.8, h: 2.9, shadowR: 1.25, sinkRatio: 0.01 },
  market_stand: { w: 3.4, h: 3.1, shadowR: 1.5, sinkRatio: 0.01 },
  mill: { w: 5.8, h: 6.8, shadowR: 2.3, sinkRatio: 0.01 },
  bell_tower: { w: 4.6, h: 7.6, shadowR: 1.9, sinkRatio: 0.01 },
  gazebo: { w: 4.4, h: 4.5, shadowR: 1.85, sinkRatio: 0.01 },
  tower: { w: 5.4, h: 8.6, shadowR: 2.2, sinkRatio: 0.01 },
  bonfire: { w: 1.8, h: 1.5, shadowR: 0.8, sinkRatio: 0.02 },
  bridge: { w: 4.4, h: 1.2, shadowR: 1.6, sinkRatio: 0.02 },
};

const ISLAND_TINTS: Record<(typeof ALL_NEW_ISLANDS)[number], number> = {
  tropical: 0xc8b57c,
  mountain: 0xb2ccd8,
  mystic: 0x9aa694,
  wild: 0x82aa68,
  archipelago: 0x93bd83,
  desert: 0xe6c16e,
  volcanic: 0x523b3f,
};

function getDungeonThemeAccent(theme: DungeonThemeId): {
  primaryHex: number;
  secondaryHex: number;
  tintHex: number;
} {
  switch (theme) {
    case 'corsair_cove':
      return { primaryHex: 0x2dd4bf, secondaryHex: 0xfde047, tintHex: 0x7da39f };
    case 'sunken_sanctum':
      return { primaryHex: 0x4ade80, secondaryHex: 0xa855f7, tintHex: 0x627d6b };
    case 'sphinx_tomb':
      return { primaryHex: 0xf59e0b, secondaryHex: 0xfef08a, tintHex: 0xc9a86a };
    case 'frost_forge':
      return { primaryHex: 0x38bdf8, secondaryHex: 0xe0f2fe, tintHex: 0x9ec5db };
    case 'dragon_lair':
      return { primaryHex: 0xff6224, secondaryHex: 0xffe485, tintHex: 0x6e4744 };
    case 'ghost_cave':
    default:
      return { primaryHex: 0x9b66ff, secondaryHex: 0x62f0ff, tintHex: 0x76708a };
  }
}

const GRASS_VARIANT_KEYS: readonly ModelKey[] = [
  'nature_grass_1',
  'nature_grass_2',
  'nature_grass_3',
  'nature_grass_4',
  'nature_grass_5',
  'nature_grass_6',
];

const FLOWER_VARIANT_KEYS: readonly ModelKey[] = [
  'nature_flower_1',
  'nature_flower_2',
  'nature_flower_3',
  'nature_flower_4',
  'nature_flower_5',
  'nature_flower_6',
];

const MUSHROOM_VARIANT_KEYS: readonly ModelKey[] = [
  'nature_mushroom_1',
  'nature_mushroom_2',
  'nature_mushroom_3',
  'nature_mushroom_4',
  'nature_mushroom_5',
];

function isWindAnimatedVegetationKey(key: ModelKey): boolean {
  return (
    key.startsWith('nature_grass_') ||
    key.startsWith('nature_flower_') ||
    key.startsWith('nature_mushroom_') ||
    key === 'nature_flowers'
  );
}

function resolvePropInstancedModelKey(kind: PropKind, hashSeed: number): ModelKey | null {
  const safeHash = Math.abs(Math.floor(hashSeed));
  switch (kind) {
    case 'oak_tree':
      return safeHash % 2 === 0 ? 'nature_oak_tree' : 'nature_oak_tree_2';
    case 'twisted_tree':
      return 'nature_twisted_tree';
    case 'snow_pine':
      return 'nature_snow_pine';
    case 'palm_tree':
      return 'nature_palm_tree';
    case 'swamp_willow':
      return 'nature_swamp_willow';
    case 'cactus':
      return 'nature_cactus';
    case 'rock':
      return safeHash % 3 === 0 ? 'nature_rock_moss' : 'nature_rock';
    case 'snow_rock':
      return 'nature_snow_rock';
    case 'bush':
      return 'nature_bush';
    case 'flower_patch':
      return FLOWER_VARIANT_KEYS[safeHash % FLOWER_VARIANT_KEYS.length];
    case 'mushroom':
      return MUSHROOM_VARIANT_KEYS[safeHash % MUSHROOM_VARIANT_KEYS.length];
    case 'barrel':
      return 'nature_barrel';
    default:
      return null;
  }
}

function resolvePropLandmarkModelKey(kind: PropKind): ModelKey | null {
  switch (kind) {
    case 'house_cat':
      return 'building_house_2';
    case 'well':
      return 'building_well';
    case 'market_stand':
      return 'building_market_stand';
    case 'mill':
      return 'building_mill';
    case 'bell_tower':
      return 'building_bell_tower';
    case 'gazebo':
      return 'building_gazebo';
    case 'tower':
      return 'building_tower';
    case 'bonfire':
      return 'nature_bonfire';
    default:
      return null;
  }
}

function getAllOverworldDungeonPortals(): DungeonPortalDef[] {
  const portals: DungeonPortalDef[] = [...OVERWORLD_DATA.dungeonPortals];
  for (const islandId of ALL_NEW_ISLANDS) {
    const islandPortals = NEW_ISLANDS[islandId].dungeonPortals;
    if (islandPortals && islandPortals.length > 0) {
      portals.push(...islandPortals);
    }
  }
  return portals;
}

function sampleOverworldGroundY(worldX: number, worldZ: number): number {
  let bestY = getIslandTerrainHeightLocal('felingard', worldX, worldZ);
  let bestDistSq = worldX * worldX + worldZ * worldZ;
  for (const islandId of ALL_NEW_ISLANDS) {
    const isl = NEW_ISLANDS[islandId];
    const lx = worldX - isl.centerX;
    const lz = worldZ - isl.centerZ;
    const dSq = lx * lx + lz * lz;
    if (dSq < bestDistSq) {
      bestDistSq = dSq;
      bestY = getIslandTerrainHeightLocal(islandId, lx, lz);
    }
  }
  return Math.max(WATER_LEVEL_Y + 0.02, bestY);
}

function createPortalBadgeTexture(label: string, theme: DungeonThemeId, sealed: boolean): THREE.CanvasTexture | null {
  if (typeof document === 'undefined') return null;
  const canvas = document.createElement('canvas');
  canvas.width = 256;
  canvas.height = 80;
  const ctx = canvas.getContext('2d');
  if (!ctx) return null;

  const accent = getDungeonThemeAccent(theme);
  const borderHex = sealed ? '#5be6ff' : `#${accent.secondaryHex.toString(16).padStart(6, '0')}`;

  ctx.clearRect(0, 0, canvas.width, canvas.height);
  ctx.fillStyle = 'rgba(20, 16, 28, 0.86)';
  ctx.strokeStyle = borderHex;
  ctx.lineWidth = 4;
  ctx.beginPath();
  ctx.roundRect(10, 10, canvas.width - 20, canvas.height - 20, 14);
  ctx.fill();
  ctx.stroke();

  ctx.fillStyle = sealed ? '#9beeff' : '#fff4d2';
  ctx.font = 'bold 26px system-ui, sans-serif';
  ctx.textAlign = 'center';
  ctx.textBaseline = 'middle';
  ctx.fillText(sealed ? `🔒 ${label}` : label, canvas.width * 0.5, canvas.height * 0.52);

  const tex = new THREE.CanvasTexture(canvas);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.needsUpdate = true;
  return tex;
}

function createIslandTerrainGeometry(mapSize: number): THREE.PlaneGeometry {
  const geo = new THREE.PlaneGeometry(mapSize, mapSize, 256, 256);
  geo.rotateX(-Math.PI / 2);

  const pos = geo.getAttribute('position') as THREE.BufferAttribute;
  for (let i = 0; i < pos.count; i++) {
    const x = pos.getX(i);
    const z = pos.getZ(i);
    pos.setY(i, getIslandTerrainHeightLocal('felingard', x, z));
  }
  pos.needsUpdate = true;
  geo.computeVertexNormals();
  return geo;
}

function createNewIslandTerrainGeometry(
  islandId: (typeof ALL_NEW_ISLANDS)[number],
  segments: number,
): THREE.PlaneGeometry {
  const island = NEW_ISLANDS[islandId];
  const mapSize = (island.radius + 5) * 2;
  const geo = new THREE.PlaneGeometry(mapSize, mapSize, segments, segments);
  geo.rotateX(-Math.PI / 2);

  const pos = geo.getAttribute('position') as THREE.BufferAttribute;
  for (let i = 0; i < pos.count; i++) {
    const x = pos.getX(i);
    const z = pos.getZ(i);
    pos.setY(i, getIslandTerrainHeightLocal(islandId, x, z));
  }
  pos.needsUpdate = true;
  geo.computeVertexNormals();
  return geo;
}

function applyBoxWorldUVs(
  geo: THREE.BoxGeometry,
  w: number,
  h: number,
  d: number,
  tileWorld = 3.0,
): void {
  const uv = geo.getAttribute('uv') as THREE.BufferAttribute;
  const norm = geo.getAttribute('normal') as THREE.BufferAttribute;
  for (let i = 0; i < uv.count; i++) {
    const nx = Math.abs(norm.getX(i));
    const nz = Math.abs(norm.getZ(i));
    const uScale = nx > 0.5 ? d / tileWorld : w / tileWorld;
    const vScale = nx > 0.5 || nz > 0.5 ? h / tileWorld : d / tileWorld;
    uv.setXY(i, uv.getX(i) * uScale, uv.getY(i) * vScale);
  }
  uv.needsUpdate = true;
}

function collectStandardMaterials(root: THREE.Object3D): THREE.MeshStandardMaterial[] {
  const out: THREE.MeshStandardMaterial[] = [];
  root.traverse((obj) => {
    const mesh = obj as THREE.Mesh;
    if (!mesh.isMesh) return;
    const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
    for (const m of mats) {
      if ((m as THREE.MeshStandardMaterial)?.isMeshStandardMaterial) {
        out.push(m as THREE.MeshStandardMaterial);
      }
    }
  });
  return out;
}

export class WorldRenderer {
  private readonly scene: THREE.Scene;
  private readonly textures: TextureRegistry;
  private readonly rootGroup = new THREE.Group();
  private zoneGroup: THREE.Group | null = null;
  private currentZoneId: ZoneId | null = null;
  private torchLightsHandler: TorchLightsHandler | null = null;

  // Worker PC pour scatter de micro-détails 3D sans bloquer le thread principal
  private readonly workerBridge = new WorldWorkerBridge();
  private zoneBuildToken = 0;

  // Chunk streaming & SpatialHashGrid pour le monde étendu (8 îles)
  private chunkBuckets = new Map<string, ChunkVisualBucket>();
  private readonly chunkSpatialIndex = new SpatialHashGrid<ChunkVisualBucket>(CHUNK_SIZE);
  private readonly visibleChunkKeys = new Set<number>();
  private lastFocusChunkPacked = Number.NaN;
  private pendingChunkTasks: PendingChunkBuildTask[] = [];

  // Cache de l'overworld conservé en mémoire lors des visites en donjon (retour instantané 0 ms)
  private overworldCache: CachedOverworldState | null = null;
  private overworldCacheHits = 0;
  private staticFrozenCount = 0;

  // Géométries & matériaux partagés réutilisables (disposés uniquement dans dispose())
  private readonly glowGeo: THREE.PlaneGeometry;
  private readonly shadowGeo: THREE.PlaneGeometry;
  private readonly highlightRingGeo: THREE.RingGeometry;
  private readonly highlightRingMat: THREE.MeshBasicMaterial;
  private readonly highlightRing: THREE.Mesh;
  private sharedSignpostGeo: THREE.BufferGeometry | null = null;
  private sharedFenceGeo: THREE.BufferGeometry | null = null;
  private sharedWoodMat: THREE.MeshStandardMaterial | null = null;
  private sharedLamppostPlinthGeo: THREE.BufferGeometry | null = null;
  private sharedLamppostFrameGeo: THREE.BufferGeometry | null = null;
  private sharedLamppostBulbGeo: THREE.BufferGeometry | null = null;
  private sharedLampBulbMat: THREE.MeshStandardMaterial | null = null;

  // Ressources temporaires de la zone courante à disposer au changement de zone
  private zoneDisposables: Array<{ dispose(): void }> = [];

  // Références aux surfaces PBR actives pour hot-swap HD sans recharge
  private overworldGroundMat: THREE.MeshStandardMaterial | null = null;
  private islandGroundMats: THREE.MeshStandardMaterial[] = [];
  private activeDungeon: DungeonDefinition | null = null;
  private dungeonFloorMat: THREE.MeshStandardMaterial | null = null;
  private dungeonWallSideMat: THREE.MeshStandardMaterial | null = null;

  // Objets animés dynamiquement
  private waterShaderMat: THREE.ShaderMaterial | null = null;
  private seaLabelMats: THREE.MeshBasicMaterial[] = [];
  private lavaPoolMat: THREE.MeshStandardMaterial | null = null;
  private readonly waterUpdatePayload: WaterDynamicUpdate = {
    time: 0,
    fogNear: 120,
    fogFar: 295,
    waveAmplitude: 1.18,
    waveChoppiness: 0.48,
    stormIntensity: 0,
    windDirX: 0.86,
    windDirZ: 0.51,
    windIntensity: 0.2,
    sunGlintIntensity: 1.05,
    causticsIntensity: 0.9,
    sunsetFactor: 0,
    nightFactor: 0,
    lightningFlash: 0,
    shipX: 0,
    shipZ: 53.03,
    shipHeading: 0,
    shipSignedSpeedRatio: 0,
    shipAbsSpeedRatio: 0,
    shipTurnRate: 0,
    shipActive: true,
  };
  private portals: PortalVisual[] = [];
  private exitPortalVortexMat: THREE.ShaderMaterial | null = null;
  private exitPortalRing: THREE.Mesh | null = null;
  private torches: TorchVisual[] = [];
  private dungeonTorchFlameMesh: THREE.InstancedMesh | null = null;
  private dungeonTorchFlameMat: THREE.MeshStandardMaterial | null = null;
  private lampposts: LamppostVisual[] = [];
  private buildings: BuildingVisual[] = [];
  private bonfires: BonfireVisual[] = [];
  private bonfireFlameMesh: THREE.InstancedMesh | null = null;
  private bonfireFlameMat: THREE.MeshStandardMaterial | null = null;
  private overworldSignpostMesh: THREE.InstancedMesh | null = null;
  private overworldFenceMesh: THREE.InstancedMesh | null = null;
  private overworldSignpostCount = 0;
  private overworldFenceCount = 0;
  private overworldInstancedPools = new Map<ModelKey, OverworldInstancedPool>();
  private overworldPoolCapacities = new Map<ModelKey, number>();
  private overworldLandmarksGroup: THREE.Group | null = null;
  private overworldNpcsGroup: THREE.Group | null = null;
  private overworldPortalArchesGroup: THREE.Group | null = null;
  private pendingModelRefreshTasks: Array<() => void> = [];
  private sharedDynamicShadowMat: THREE.MeshBasicMaterial | null = null;
  private npcs: NpcVisual[] = [];
  private chests = new Map<string, ChestVisual>();
  private crystals = new Map<string, CrystalVisual>();
  private interactiveProps = new Map<string, InteractivePropVisual>();
  private readonly shakingProps = new Set<InteractivePropVisual>();
  private readonly seenChestIds = new Set<string>();
  private readonly seenCrystalIds = new Set<string>();
  private grassTuftMesh: THREE.InstancedMesh | null = null;
  private grassTufts: GrassTuftData[] = [];
  private windPetalMesh: THREE.InstancedMesh | null = null;
  private windPetals: WindPetalParticle[] = [];
  private readonly decorDummy = new THREE.Object3D();
  private readonly decorColorScratch = new THREE.Color();

  private animTime = 0;

  constructor(
    scene: THREE.Scene,
    textures: TextureRegistry,
    torchLightsHandler?: TorchLightsHandler,
  ) {
    this.scene = scene;
    this.textures = textures;
    this.torchLightsHandler = torchLightsHandler ?? null;
    this.rootGroup.name = 'WorldRoot';
    this.scene.add(this.rootGroup);

    this.glowGeo = new THREE.PlaneGeometry(1, 1);
    this.shadowGeo = new THREE.PlaneGeometry(2, 2);
    this.shadowGeo.rotateX(-Math.PI / 2);

    this.highlightRingGeo = new THREE.RingGeometry(0.96, 1.12, 48);
    this.highlightRingGeo.rotateX(-Math.PI / 2);
    this.highlightRingMat = new THREE.MeshBasicMaterial({
      color: new THREE.Color(GOLD_LIGHT).multiplyScalar(0.95),
      transparent: true,
      opacity: 0.72,
      depthWrite: false,
      side: THREE.DoubleSide,
    });
    this.highlightRing = new THREE.Mesh(this.highlightRingGeo, this.highlightRingMat);
    this.highlightRing.position.y = 0.052;
    this.highlightRing.renderOrder = 2;
    this.highlightRing.visible = false;
    this.highlightRing.userData.skipSSAO = true;
    this.rootGroup.add(this.highlightRing);
  }

  public setTorchLightsHandler(handler: TorchLightsHandler | null): void {
    this.torchLightsHandler = handler;
  }

  private trackDisposable<T extends { dispose(): void }>(item: T): T {
    this.zoneDisposables.push(item);
    return item;
  }

  private createShadowMesh(
    x: number,
    z: number,
    rx: number,
    rz = rx * 0.72,
    options?: {
      y?: number;
      opacity?: number;
      rotationY?: number;
    },
  ): THREE.Mesh {
    const requestedOpacity = options?.opacity ?? 0.36;
    let mat: THREE.MeshBasicMaterial;
    if (Math.abs(requestedOpacity - 0.4) < 0.05) {
      if (!this.sharedDynamicShadowMat) {
        this.sharedDynamicShadowMat = new THREE.MeshBasicMaterial({
          map: this.textures.getShadowTexture(),
          transparent: true,
          opacity: 0.4,
          depthWrite: false,
        });
      }
      mat = this.sharedDynamicShadowMat;
    } else {
      mat = this.trackDisposable(
        new THREE.MeshBasicMaterial({
          map: this.textures.getShadowTexture(),
          transparent: true,
          opacity: requestedOpacity,
          depthWrite: false,
        }),
      );
    }
    const mesh = new THREE.Mesh(this.shadowGeo, mat);
    mesh.position.set(x, (options?.y ?? 0) + 0.026, z);
    mesh.scale.set(rx, 1, rz);
    if (options?.rotationY) {
      mesh.rotation.y = options.rotationY;
    }
    mesh.renderOrder = 1;
    mesh.castShadow = false;
    mesh.receiveShadow = false;
    mesh.userData.skipSSAO = true;
    return mesh;
  }

  /**
   * Regroupe toutes les ombres de contact statiques d'une zone en un unique `InstancedMesh`
   * (1 seul draw call + 1 seul matériau au lieu de 40+).
   */
  private buildStaticShadowBatch(
    specs: readonly StaticShadowSpec[],
    parent: THREE.Group,
    opacity = 0.42,
  ): THREE.InstancedMesh | null {
    if (specs.length === 0) return null;
    const mat = this.trackDisposable(
      new THREE.MeshBasicMaterial({
        map: this.textures.getShadowTexture(),
        transparent: true,
        opacity,
        depthWrite: false,
      }),
    );
    const inst = new THREE.InstancedMesh(this.shadowGeo, mat, specs.length);
    inst.name = 'ZoneStaticShadows';
    inst.renderOrder = 1;
    inst.castShadow = false;
    inst.receiveShadow = false;
    inst.frustumCulled = false;
    inst.userData.skipSSAO = true;

    const dummy = this.decorDummy;
    for (let i = 0; i < specs.length; i++) {
      const s = specs[i];
      dummy.position.set(s.x, s.y + 0.026, s.z);
      dummy.rotation.set(0, s.rotationY ?? 0, 0);
      dummy.scale.set(s.rx, 1, s.rz);
      dummy.updateMatrix();
      inst.setMatrixAt(i, dummy.matrix);
    }
    inst.instanceMatrix.needsUpdate = true;
    parent.add(inst);
    this.staticFrozenCount += freezeStaticTree(inst);
    return inst;
  }

  private ensureSharedWoodAssets(): void {
    if (!this.sharedWoodMat) {
      this.sharedWoodMat = new THREE.MeshStandardMaterial({
        color: 0x805430,
        roughness: 0.84,
        metalness: 0.05,
      });
    }
    if (!this.sharedSignpostGeo) {
      const post = new THREE.CylinderGeometry(0.08, 0.11, 1.75, 7);
      post.translate(0, 0.88, 0);
      const plankA = new THREE.BoxGeometry(0.95, 0.24, 0.08);
      plankA.rotateY(0.22);
      plankA.translate(0.16, 1.48, 0);
      const plankB = new THREE.BoxGeometry(0.84, 0.22, 0.08);
      plankB.rotateY(-0.3);
      plankB.translate(-0.14, 1.15, 0);
      this.sharedSignpostGeo = mergeGeometries([post, plankA, plankB], false);
      post.dispose();
      plankA.dispose();
      plankB.dispose();
    }
    if (!this.sharedFenceGeo) {
      const p1 = new THREE.BoxGeometry(0.15, 1.05, 0.15);
      p1.translate(-0.78, 0.52, 0);
      const p2 = new THREE.BoxGeometry(0.15, 1.05, 0.15);
      p2.translate(0.78, 0.52, 0);
      const r1 = new THREE.BoxGeometry(1.78, 0.12, 0.08);
      r1.translate(0, 0.78, 0);
      const r2 = new THREE.BoxGeometry(1.78, 0.12, 0.08);
      r2.translate(0, 0.36, 0);
      this.sharedFenceGeo = mergeGeometries([p1, p2, r1, r2], false);
      p1.dispose();
      p2.dispose();
      r1.dispose();
      r2.dispose();
    }
  }

  private ensureSharedLamppostGeometries(): void {
    if (!this.sharedLamppostPlinthGeo) {
      const plinth = new THREE.CylinderGeometry(0.2, 0.28, 0.35, 8);
      plinth.translate(0, 0.175, 0);
      this.sharedLamppostPlinthGeo = plinth;
    }
    if (!this.sharedLamppostFrameGeo) {
      const pole = new THREE.CylinderGeometry(0.06, 0.095, 2.35, 8);
      pole.translate(0, 1.45, 0);
      const arm = new THREE.BoxGeometry(0.46, 0.07, 0.07);
      arm.translate(0.2, 2.52, 0);
      const cap = new THREE.ConeGeometry(0.22, 0.22, 6);
      cap.translate(0.38, 2.46, 0);
      this.sharedLamppostFrameGeo = mergeGeometries([pole, arm, cap], false);
      pole.dispose();
      arm.dispose();
      cap.dispose();
    }
    if (!this.sharedLamppostBulbGeo) {
      const bulb = new THREE.OctahedronGeometry(0.16, 1);
      bulb.translate(0.38, 2.24, 0);
      this.sharedLamppostBulbGeo = bulb;
    }
  }

  /**
   * Rend les 16 lampadaires 3D de l'archipel en seulement 3 `InstancedMesh`
   * (socle pierre, structure fer forgé fusionnée, ampoule verre émissive) au lieu de 80 draw calls.
   */
  private buildInstancedLampposts(
    group: THREE.Group,
    shadowSpecs: StaticShadowSpec[],
  ): void {
    const count = OVERWORLD_LAMP_LIGHTS.length;
    if (count === 0) return;

    this.ensureSharedLamppostGeometries();
    const stoneMat = this.trackDisposable(
      new THREE.MeshStandardMaterial({ color: 0x7e7d82, roughness: 0.88, metalness: 0.06 }),
    );
    const ironMat = this.trackDisposable(
      new THREE.MeshStandardMaterial({ color: 0x343840, roughness: 0.42, metalness: 0.76 }),
    );
    const bulbMat = this.trackDisposable(
      new THREE.MeshStandardMaterial({
        color: 0xfff0c2,
        emissive: new THREE.Color(0xffc055),
        emissiveIntensity: 0.05,
        roughness: 0.25,
        metalness: 0.1,
      }),
    );
    this.sharedLampBulbMat = bulbMat;

    const plinths = new THREE.InstancedMesh(this.sharedLamppostPlinthGeo!, stoneMat, count);
    plinths.name = 'OverworldLamppostPlinths';
    plinths.castShadow = true;
    plinths.receiveShadow = true;

    const frames = new THREE.InstancedMesh(this.sharedLamppostFrameGeo!, ironMat, count);
    frames.name = 'OverworldLamppostFrames';
    frames.castShadow = true;
    frames.receiveShadow = true;

    const bulbs = new THREE.InstancedMesh(this.sharedLamppostBulbGeo!, bulbMat, count);
    bulbs.name = 'OverworldLamppostBulbs';
    bulbs.castShadow = false;
    bulbs.receiveShadow = false;

    const dummy = this.decorDummy;
    for (let i = 0; i < count; i++) {
      const lp = OVERWORLD_LAMP_LIGHTS[i];
      const groundY = sampleOverworldGroundY(lp.x, lp.z);
      const rotY = (i % 4) * (Math.PI * 0.5) + 0.3;

      dummy.position.set(lp.x, groundY - 0.03, lp.z);
      dummy.rotation.set(0, rotY, 0);
      dummy.scale.setScalar(1);
      dummy.updateMatrix();
      plinths.setMatrixAt(i, dummy.matrix);
      frames.setMatrixAt(i, dummy.matrix);
      bulbs.setMatrixAt(i, dummy.matrix);

      shadowSpecs.push({ x: lp.x, y: groundY, z: lp.z, rx: 0.48, rz: 0.36 });
    }

    plinths.instanceMatrix.needsUpdate = true;
    frames.instanceMatrix.needsUpdate = true;
    bulbs.instanceMatrix.needsUpdate = true;
    plinths.computeBoundingSphere();
    frames.computeBoundingSphere();
    bulbs.computeBoundingSphere();

    group.add(plinths, frames, bulbs);
    this.staticFrozenCount += freezeStaticTree(plinths);
    this.staticFrozenCount += freezeStaticTree(frames);
    this.staticFrozenCount += freezeStaticTree(bulbs);
  }

  /**
   * Construit le panneau de quêtes 3D médiéval (`prop_quest_board` avec LOD auto si > 40k tris)
   * agrémenté de plusieurs feuilles/affiches 3D (`prop_quest_poster_1` & `prop_quest_poster_2`)
   * légèrement inclinées et fixées directement sur la surface du panneau.
   */
  private create3DQuestBoard(): {
    root: THREE.Group;
    emissiveMaterials: THREE.MeshStandardMaterial[];
    posters: THREE.Object3D[];
    beacon: THREE.Object3D;
  } {
    const root = new THREE.Group();
    root.name = 'Building3D_quest_board';

    const boardInst = sharedModelRegistry.instantiate('prop_quest_board', {
      targetHeight: 3.15,
      castShadow: true,
      receiveShadow: true,
      enableLod: true,
    });
    root.add(boardInst.root);

    // Fixe 5 feuilles/affiches 3D (2 variantes distinctes) directement sur la face avant du panneau
    const posterPlacements: Array<{
      key: ModelKey;
      x: number;
      y: number;
      z: number;
      rotZ: number;
      scale: number;
    }> = [
      { key: 'prop_quest_poster_1', x: -0.66, y: 1.98, z: 0.16, rotZ: 0.11, scale: 0.42 },
      { key: 'prop_quest_poster_2', x: -0.08, y: 1.92, z: 0.17, rotZ: -0.07, scale: 0.38 },
      { key: 'prop_quest_poster_1', x: 0.54, y: 2.0, z: 0.16, rotZ: 0.06, scale: 0.4 },
      { key: 'prop_quest_poster_2', x: -0.4, y: 1.44, z: 0.17, rotZ: -0.09, scale: 0.38 },
      { key: 'prop_quest_poster_1', x: 0.3, y: 1.4, z: 0.16, rotZ: 0.08, scale: 0.4 },
    ];

    const posters: THREE.Object3D[] = [];
    const pinMat = this.trackDisposable(
      new THREE.MeshStandardMaterial({
        color: 0xd93838,
        emissive: new THREE.Color(0xffaa33),
        emissiveIntensity: 0.28,
        roughness: 0.35,
        metalness: 0.45,
      }),
    );
    const pinGeo = this.trackDisposable(new THREE.SphereGeometry(0.038, 8, 6));
    const pinsInst = new THREE.InstancedMesh(pinGeo, pinMat, posterPlacements.length);
    pinsInst.name = 'QuestBoardPins';
    pinsInst.castShadow = false;
    pinsInst.receiveShadow = false;
    const dummy = this.decorDummy;

    for (let i = 0; i < posterPlacements.length; i++) {
      const p = posterPlacements[i];
      const holder = new THREE.Group();
      holder.name = `QuestBoardPoster_${i}`;
      holder.position.set(p.x, p.y, p.z);
      holder.rotation.z = p.rotZ;

      const posterInst = sharedModelRegistry.instantiate(p.key, {
        targetHeight: p.scale,
        emissiveHex: 0xffd275,
        emissiveIntensity: 0.12,
        castShadow: false,
        receiveShadow: true,
      });
      // Redresse le parchemin/feuille contre le panneau (face avant orientée vers +Z)
      posterInst.root.rotation.x = Math.PI * 0.48;
      posterInst.root.position.set(0, -p.scale * 0.32, 0.02);
      holder.add(posterInst.root);

      dummy.position.set(p.x, p.y + 0.06, p.z + 0.06);
      dummy.rotation.set(0, 0, p.rotZ);
      dummy.scale.setScalar(1);
      dummy.updateMatrix();
      pinsInst.setMatrixAt(i, dummy.matrix);

      holder.userData.baseRotZ = p.rotZ;
      holder.userData.phase = i * 1.37;
      root.add(holder);
      posters.push(holder);
    }
    pinsInst.instanceMatrix.needsUpdate = true;
    root.add(pinsInst);

    // Balise dorée « ! » fusionnée en 1 seul draw call au-dessus du panneau
    const beacon = new THREE.Group();
    beacon.name = 'QuestBoardBeacon';
    beacon.position.set(0, 3.55, 0.08);
    const beaconMat = this.trackDisposable(
      new THREE.MeshStandardMaterial({
        color: 0xffe066,
        emissive: new THREE.Color(0xffb824),
        emissiveIntensity: 1.35,
        roughness: 0.22,
        metalness: 0.55,
      }),
    );
    const barGeo = new THREE.CylinderGeometry(0.075, 0.05, 0.42, 8);
    barGeo.translate(0, 0.18, 0);
    const dotGeo = new THREE.SphereGeometry(0.072, 10, 8);
    dotGeo.translate(0, -0.14, 0);
    const mergedBeaconGeo = mergeGeometries([barGeo, dotGeo], false);
    barGeo.dispose();
    dotGeo.dispose();
    if (mergedBeaconGeo) {
      this.trackDisposable(mergedBeaconGeo);
      const beaconMesh = new THREE.Mesh(mergedBeaconGeo, beaconMat);
      beaconMesh.castShadow = false;
      beacon.add(beaconMesh);
    }
    root.add(beacon);

    const emissiveMaterials = [...collectStandardMaterials(root), pinMat, beaconMat];
    return { root, emissiveMaterials, posters, beacon };
  }

  private getOrCreateChunkBucket(cx: number, cz: number, parent: THREE.Group): ChunkVisualBucket {
    const key = `${cx},${cz}`;
    const existing = this.chunkBuckets.get(key);
    if (existing) return existing;

    const mainGroup = new THREE.Group();
    mainGroup.name = `Chunk_${cx}_${cz}_Main`;
    const detailGroup = new THREE.Group();
    detailGroup.name = `Chunk_${cx}_${cz}_Detail`;
    mainGroup.add(detailGroup);
    parent.add(mainGroup);

    const centerX = (cx + 0.5) * CHUNK_SIZE;
    const centerZ = (cz + 0.5) * CHUNK_SIZE;
    const bucket: ChunkVisualBucket = {
      id: key,
      x: centerX,
      z: centerZ,
      key,
      cx,
      cz,
      centerX,
      centerZ,
      mainGroup,
      detailGroup,
    };
    this.chunkBuckets.set(key, bucket);
    this.chunkSpatialIndex.insert(bucket);
    return bucket;
  }

  private updateChunkStreaming(focusX: number, focusZ: number): void {
    if (this.chunkBuckets.size === 0) return;
    const focus = worldToChunkCoord(focusX, focusZ, CHUNK_SIZE);
    const focusPacked = (focus.cx + 1024) * 2048 + (focus.cz + 1024);
    if (focusPacked === this.lastFocusChunkPacked) return;
    this.lastFocusChunkPacked = focusPacked;

    const activeCoords = getActiveChunksAround(focusX, focusZ, CHUNK_SIZE, ACTIVE_CHUNK_RADIUS);
    const activeSet = this.visibleChunkKeys;
    activeSet.clear();
    for (let i = 0; i < activeCoords.length; i++) {
      activeSet.add((activeCoords[i].cx + 1024) * 2048 + (activeCoords[i].cz + 1024));
    }

    const fallbackDistSq = (CHUNK_SIZE * 2.8) * (CHUNK_SIZE * 2.8);
    for (const bucket of this.chunkBuckets.values()) {
      const packed = (bucket.cx + 1024) * 2048 + (bucket.cz + 1024);
      const dx = bucket.centerX - focusX;
      const dz = bucket.centerZ - focusZ;
      const visible = activeSet.has(packed) || dx * dx + dz * dz < fallbackDistSq;
      bucket.mainGroup.visible = visible;
      if (visible) {
        const lod = resolveLodTier(bucket.centerX, bucket.centerZ, focusX, focusZ);
        // En LOD high/medium tout est visible ; en LOD low/culled on masque les micro-fleurs/buissons
        bucket.detailGroup.visible = lod === 'high' || lod === 'medium';
      }
    }
  }

  private publishZoneLights(): void {
    if (!this.torchLightsHandler) return;
    const lights: TorchLightPosition[] = [];

    if (this.currentZoneId === 'overworld') {
      for (const lp of OVERWORLD_LAMP_LIGHTS) {
        lights.push(lp);
      }
      for (const b of OVERWORLD_DATA.buildings) {
        const groundY = sampleOverworldGroundY(b.x, b.z);
        if (b.kind === 'forge') {
          lights.push({
            x: b.x + 0.15,
            y: groundY + 1.65,
            z: b.z + 1.2,
            intensity: 10.5,
            distance: 14.5,
            outdoor: false,
            color: 0xff7824,
            flickerMode: 'forge',
          });
        } else if (b.kind === 'inn') {
          lights.push({
            x: b.x,
            y: groundY + 1.95,
            z: b.z + 1.5,
            intensity: 8.5,
            distance: 13.5,
            outdoor: true,
            color: 0xffc86b,
            flickerMode: 'lamp',
          });
        }
      }
      const allPortals = getAllOverworldDungeonPortals();
      for (const portal of allPortals) {
        const dungeonDef =
          portal.targetZoneId !== 'overworld' ? DUNGEONS[portal.targetZoneId] : undefined;
        const theme: DungeonThemeId = dungeonDef?.theme ?? 'ghost_cave';
        const accent = getDungeonThemeAccent(theme);
        const groundY = sampleOverworldGroundY(portal.x, portal.z);
        lights.push({
          x: portal.x,
          y: groundY + 2.1,
          z: portal.z + 0.8,
          intensity: 9.2,
          distance: 14.0,
          outdoor: false,
          color: accent.primaryHex,
          flickerMode: 'magic',
        });
      }
      // Feux de camp 3D sur les îles
      const allProps = [
        ...OVERWORLD_DATA.props,
        ...ALL_NEW_ISLANDS.flatMap((id) => NEW_ISLANDS[id].props),
      ];
      for (const p of allProps) {
        if (p.kind === 'bonfire') {
          const gy = sampleOverworldGroundY(p.x, p.z);
          lights.push({
            x: p.x,
            y: gy + 1.15,
            z: p.z,
            intensity: 11.5,
            distance: 14.0,
            outdoor: false,
            color: 0xff8c2b,
            flickerMode: 'torch',
          });
        }
      }
    } else if (this.activeDungeon) {
      const dungeon = this.activeDungeon;
      const accent = getDungeonThemeAccent(dungeon.theme);
      for (const pos of dungeon.torches) {
        lights.push({
          x: pos.x,
          y: 2.05,
          z: pos.z,
          distance: 16.5,
          flickerMode: 'torch',
        });
      }
      lights.push({
        x: dungeon.exitPortal.x,
        y: 1.75,
        z: dungeon.exitPortal.z + 0.35,
        intensity: 10.5,
        distance: 14.5,
        outdoor: false,
        color: accent.secondaryHex,
        flickerMode: 'magic',
      });
      for (const crystal of this.crystals.values()) {
        if (!crystal.used) {
          lights.push({
            x: crystal.x,
            y: 1.4,
            z: crystal.z + 0.25,
            intensity: 8.2,
            distance: 11.5,
            outdoor: false,
            color: 0x3ef59c,
            flickerMode: 'magic',
          });
        }
      }
      for (const chest of this.chests.values()) {
        if (chest.stateKey === 'closed' && (chest.tier === 'golden' || chest.tier === 'epic')) {
          lights.push({
            x: chest.x,
            y: 1.05,
            z: chest.z + 0.3,
            intensity: chest.tier === 'golden' ? 5.5 : 4.8,
            distance: 8.5,
            outdoor: false,
            color: chest.tier === 'golden' ? 0xffd048 : 0xb866ff,
            flickerMode: 'magic',
          });
        }
      }
    }

    this.torchLightsHandler(lights);
  }

  private disposeOverworldCache(): void {
    const cache = this.overworldCache;
    if (!cache) return;
    this.overworldCache = null;
    this.rootGroup.remove(cache.group);
    for (const item of cache.disposables) {
      item.dispose();
    }
    cache.disposables.length = 0;
    cache.chunkBuckets.clear();
    cache.overworldInstancedPools.clear();
    cache.overworldPoolCapacities.clear();
    cache.chests.clear();
    cache.crystals.clear();
    cache.interactiveProps.clear();
    cache.pendingChunkTasks.length = 0;
    cache.pendingModelRefreshTasks.length = 0;
  }

  private resetActiveZonePointers(): void {
    this.zoneGroup = null;
    this.zoneDisposables = [];
    this.chunkBuckets = new Map<string, ChunkVisualBucket>();
    this.chunkSpatialIndex.clear();
    this.visibleChunkKeys.clear();
    this.shakingProps.clear();
    this.lastFocusChunkPacked = Number.NaN;
    this.pendingChunkTasks = [];
    this.pendingModelRefreshTasks = [];
    this.staticFrozenCount = 0;

    this.overworldGroundMat = null;
    this.activeDungeon = null;
    this.dungeonFloorMat = null;
    this.dungeonWallSideMat = null;
    this.lavaPoolMat = null;

    this.waterShaderMat = null;
    this.seaLabelMats = [];
    this.portals = [];
    this.exitPortalVortexMat = null;
    this.exitPortalRing = null;
    this.torches = [];
    this.dungeonTorchFlameMesh = null;
    this.dungeonTorchFlameMat = null;
    this.lampposts = [];
    this.sharedLampBulbMat = null;
    this.islandGroundMats = [];
    this.buildings = [];
    this.bonfires = [];
    this.bonfireFlameMesh = null;
    this.bonfireFlameMat = null;
    this.overworldSignpostMesh = null;
    this.overworldFenceMesh = null;
    this.overworldSignpostCount = 0;
    this.overworldFenceCount = 0;
    this.overworldInstancedPools = new Map<ModelKey, OverworldInstancedPool>();
    this.overworldPoolCapacities = new Map<ModelKey, number>();
    this.overworldLandmarksGroup = null;
    this.overworldNpcsGroup = null;
    this.overworldPortalArchesGroup = null;
    this.npcs = [];
    this.chests = new Map<string, ChestVisual>();
    this.crystals = new Map<string, CrystalVisual>();
    this.interactiveProps = new Map<string, InteractivePropVisual>();
    this.grassTuftMesh = null;
    this.grassTufts = [];
    this.windPetalMesh = null;
    this.windPetals = [];
  }

  private stashOverworldToCache(): void {
    if (!this.zoneGroup || this.currentZoneId !== 'overworld') return;
    this.disposeOverworldCache();
    this.zoneGroup.visible = false;
    this.overworldCache = {
      group: this.zoneGroup,
      disposables: this.zoneDisposables,
      chunkBuckets: this.chunkBuckets,
      overworldGroundMat: this.overworldGroundMat,
      islandGroundMats: this.islandGroundMats,
      waterShaderMat: this.waterShaderMat,
      lavaPoolMat: this.lavaPoolMat,
      seaLabelMats: this.seaLabelMats,
      portals: this.portals,
      lampposts: this.lampposts,
      sharedLampBulbMat: this.sharedLampBulbMat,
      buildings: this.buildings,
      bonfires: this.bonfires,
      bonfireFlameMesh: this.bonfireFlameMesh,
      bonfireFlameMat: this.bonfireFlameMat,
      overworldSignpostMesh: this.overworldSignpostMesh,
      overworldFenceMesh: this.overworldFenceMesh,
      overworldSignpostCount: this.overworldSignpostCount,
      overworldFenceCount: this.overworldFenceCount,
      overworldInstancedPools: this.overworldInstancedPools,
      overworldPoolCapacities: this.overworldPoolCapacities,
      overworldLandmarksGroup: this.overworldLandmarksGroup,
      overworldNpcsGroup: this.overworldNpcsGroup,
      overworldPortalArchesGroup: this.overworldPortalArchesGroup,
      npcs: this.npcs,
      chests: this.chests,
      crystals: this.crystals,
      interactiveProps: this.interactiveProps,
      windPetalMesh: this.windPetalMesh,
      windPetals: this.windPetals,
      pendingChunkTasks: this.pendingChunkTasks,
      pendingModelRefreshTasks: this.pendingModelRefreshTasks,
      needsModelRefresh: false,
      buildToken: this.zoneBuildToken,
      staticFrozenCount: this.staticFrozenCount,
    };
    this.resetActiveZonePointers();
  }

  private restoreOverworldFromCache(state?: GameState): boolean {
    const cache = this.overworldCache;
    if (!cache) return false;

    this.clearZone();
    this.overworldCache = null;
    this.currentZoneId = 'overworld';
    this.zoneBuildToken = cache.buildToken;
    this.zoneGroup = cache.group;
    this.zoneGroup.visible = true;
    this.zoneDisposables = cache.disposables;
    this.chunkBuckets = cache.chunkBuckets;
    this.chunkSpatialIndex.clear();
    for (const bucket of this.chunkBuckets.values()) {
      this.chunkSpatialIndex.insert(bucket);
    }
    this.overworldGroundMat = cache.overworldGroundMat;
    this.islandGroundMats = cache.islandGroundMats;
    this.waterShaderMat = cache.waterShaderMat;
    this.lavaPoolMat = cache.lavaPoolMat;
    this.seaLabelMats = cache.seaLabelMats;
    this.portals = cache.portals;
    this.lampposts = cache.lampposts;
    this.sharedLampBulbMat = cache.sharedLampBulbMat;
    this.buildings = cache.buildings;
    this.bonfires = cache.bonfires;
    this.bonfireFlameMesh = cache.bonfireFlameMesh;
    this.bonfireFlameMat = cache.bonfireFlameMat;
    this.overworldSignpostMesh = cache.overworldSignpostMesh;
    this.overworldFenceMesh = cache.overworldFenceMesh;
    this.overworldSignpostCount = cache.overworldSignpostCount;
    this.overworldFenceCount = cache.overworldFenceCount;
    this.overworldInstancedPools = cache.overworldInstancedPools;
    this.overworldPoolCapacities = cache.overworldPoolCapacities;
    this.overworldLandmarksGroup = cache.overworldLandmarksGroup;
    this.overworldNpcsGroup = cache.overworldNpcsGroup;
    this.overworldPortalArchesGroup = cache.overworldPortalArchesGroup;
    this.npcs = cache.npcs;
    this.chests = cache.chests;
    this.crystals = cache.crystals;
    this.interactiveProps = cache.interactiveProps;
    this.windPetalMesh = cache.windPetalMesh;
    this.windPetals = cache.windPetals;
    this.pendingChunkTasks = cache.pendingChunkTasks;
    this.pendingModelRefreshTasks = cache.pendingModelRefreshTasks;
    this.staticFrozenCount = cache.staticFrozenCount;
    this.lastFocusChunkPacked = Number.NaN;
    this.overworldCacheHits += 1;

    if (cache.needsModelRefresh) {
      this.scheduleOverworldInPlaceModelRefresh(state);
    }

    if (state) {
      this.syncChests(state.chests, this.zoneGroup);
      this.syncHealingCrystals(state);
    }
    const focusX = state?.player.x ?? 0;
    const focusZ = state?.player.z ?? 24;
    this.updateChunkStreaming(focusX, focusZ);
    this.publishZoneLights();
    return true;
  }

  private clearZone(): void {
    this.zoneBuildToken += 1;
    if (this.zoneGroup) {
      this.rootGroup.remove(this.zoneGroup);
      this.zoneGroup = null;
    }
    for (const item of this.zoneDisposables) {
      item.dispose();
    }
    this.resetActiveZonePointers();
  }

  public loadZone(zoneId: ZoneId, state?: GameState): void {
    // Retour instantané vers l'overworld mis en cache (zéro reconstruction)
    if (zoneId === 'overworld' && this.overworldCache) {
      this.restoreOverworldFromCache(state);
      return;
    }

    // Entrée dans un donjon : conserve l'overworld en mémoire (`visible = false`) au lieu de le détruire
    if (zoneId !== 'overworld' && this.currentZoneId === 'overworld' && this.zoneGroup) {
      this.stashOverworldToCache();
    } else {
      this.clearZone();
    }

    this.currentZoneId = zoneId;

    const group = new THREE.Group();
    group.name = `Zone_${zoneId}`;
    this.zoneGroup = group;
    this.rootGroup.add(group);

    if (zoneId === 'overworld') {
      this.buildOverworld(group, state);
    } else {
      const dungeon = DUNGEONS[zoneId];
      this.activeDungeon = dungeon;
      this.buildDungeon(group, dungeon);
    }

    if (state) {
      this.syncChests(state.chests, group);
      this.syncHealingCrystals(state);
    }
    this.publishZoneLights();
  }

  /**
   * Met à jour en place et de manière progressive (time-slicing, <= 4.5 ms/frame)
   * les meshes `.glb` de l'overworld sans JAMAIS détruire ni reconstruire le terrain, l'océan,
   * les îles, les lampadaires ou les ombres statiques (zéro freeze au démarrage).
   */
  private scheduleOverworldInPlaceModelRefresh(state?: GameState): void {
    const group = this.zoneGroup;
    if (!group || this.currentZoneId !== 'overworld') return;

    const tasks: Array<() => void> = [];

    // Étape 1 : Remplace en place les bâtiments du village + épave pirate + arches des 6 portails
    tasks.push(() => {
      if (this.zoneGroup !== group || this.currentZoneId !== 'overworld') return;
      this.rebuildOverworldLandmarksAndPortalArches(group);
    });

    // Étape 2 : Remplace en place les PNJ du village + coffres/cristaux actifs
    tasks.push(() => {
      if (this.zoneGroup !== group || this.currentZoneId !== 'overworld') return;
      this.rebuildOverworldNpcs(group);
      if (state) {
        for (const vis of this.chests.values()) {
          group.remove(vis.root);
          group.remove(vis.shadow);
        }
        this.chests.clear();
        for (const vis of this.crystals.values()) {
          group.remove(vis.root);
          group.remove(vis.shadow);
        }
        this.crystals.clear();
        this.syncChests(state.chests, group);
        this.syncHealingCrystals(state);
      }
    });

    // Étape 3..N : Remplace chaque pool d'InstancedMesh (arbres, rochers, fleurs, herbes, repères)
    // individuellement sur plusieurs frames en réutilisant les emplacements déjà calculés
    for (const modelKey of this.overworldInstancedPools.keys()) {
      tasks.push(() => {
        if (this.zoneGroup !== group || this.currentZoneId !== 'overworld') return;
        this.refreshOverworldInstancedPoolInPlace(modelKey, group);
      });
    }

    this.pendingModelRefreshTasks = tasks;
  }

  /**
   * Rafraîchit la zone courante avec les vrais modèles 3D `.glb` chargés en arrière-plan :
   * - Overworld : mise à jour progressive en place sans jamais détruire terrain/océan/cache (zéro freeze).
   * - Donjon : conserve l'overworld en cache (marqué pour mise à jour paresseuse au retour) et rafraîchit la salle.
   */
  public refresh3DModels(state?: GameState): void {
    if (!this.currentZoneId) return;
    if (this.currentZoneId === 'overworld') {
      this.scheduleOverworldInPlaceModelRefresh(state);
      return;
    }

    // Dans un donjon : préserve le cache overworld en mémoire sans le détruire !
    if (this.overworldCache) {
      this.overworldCache.needsModelRefresh = true;
    }
    const targetZone = this.currentZoneId;
    this.clearZone();
    this.loadZone(targetZone, state);
  }

  /**
   * Construit immédiatement tous les chunks périphériques et rafraîchissements en attente (utile pour les tests).
   */
  public flushPendingChunks(): number {
    if (!this.zoneGroup) return 0;
    let built = 0;
    while (this.pendingChunkTasks.length > 0) {
      const task = this.pendingChunkTasks.shift()!;
      this.executeChunkBuildTask(task, this.zoneGroup);
      built += 1;
    }
    while (this.pendingModelRefreshTasks.length > 0) {
      const step = this.pendingModelRefreshTasks.shift()!;
      step();
    }
    this.lastFocusChunkPacked = Number.NaN;
    return built;
  }

  public getPerfDiagnostics(): {
    overworldCached: boolean;
    pendingChunks: number;
    pendingModelRefreshes: number;
    staticFrozenCount: number;
    overworldCacheHits: number;
  } {
    return {
      overworldCached: this.overworldCache !== null,
      pendingChunks: this.pendingChunkTasks.length,
      pendingModelRefreshes: this.pendingModelRefreshTasks.length,
      staticFrozenCount: this.staticFrozenCount,
      overworldCacheHits: this.overworldCacheHits,
    };
  }

  public refreshTextures(state?: GameState): void {
    const pbr =
      this.overworldGroundMat || this.overworldCache?.overworldGroundMat
        ? this.textures.getOverworldPbrTextures()
        : null;

    if (pbr && this.overworldGroundMat) {
      this.overworldGroundMat.map = pbr.map;
      this.overworldGroundMat.normalMap = pbr.normalMap;
      this.overworldGroundMat.roughnessMap = pbr.roughnessMap;
      this.overworldGroundMat.needsUpdate = true;
      for (const islandMat of this.islandGroundMats) {
        islandMat.map = pbr.map;
        islandMat.normalMap = pbr.normalMap;
        islandMat.roughnessMap = pbr.roughnessMap;
        islandMat.needsUpdate = true;
      }
    }

    // Met aussi à jour l'overworld mis en cache si le joueur est actuellement dans un donjon
    if (pbr && this.overworldCache?.overworldGroundMat) {
      this.overworldCache.overworldGroundMat.map = pbr.map;
      this.overworldCache.overworldGroundMat.normalMap = pbr.normalMap;
      this.overworldCache.overworldGroundMat.roughnessMap = pbr.roughnessMap;
      this.overworldCache.overworldGroundMat.needsUpdate = true;
      for (const islandMat of this.overworldCache.islandGroundMats) {
        islandMat.map = pbr.map;
        islandMat.normalMap = pbr.normalMap;
        islandMat.roughnessMap = pbr.roughnessMap;
        islandMat.needsUpdate = true;
      }
    }

    if (this.activeDungeon && this.dungeonFloorMat) {
      const floorPbr = this.textures.getDungeonFloorPbrTextures(this.activeDungeon);
      this.dungeonFloorMat.map = floorPbr.map;
      this.dungeonFloorMat.normalMap = floorPbr.normalMap;
      this.dungeonFloorMat.roughnessMap = floorPbr.roughnessMap;
      this.dungeonFloorMat.emissiveMap = floorPbr.emissiveMap;
      this.dungeonFloorMat.needsUpdate = true;
    }

    if (this.activeDungeon && this.dungeonWallSideMat) {
      const wallPbr = this.textures.getWallPbrTextures(this.activeDungeon.theme);
      this.dungeonWallSideMat.map = wallPbr.map;
      this.dungeonWallSideMat.normalMap = wallPbr.normalMap;
      this.dungeonWallSideMat.roughnessMap = wallPbr.roughnessMap;
      this.dungeonWallSideMat.needsUpdate = true;
    }

    if (state && this.zoneGroup) {
      this.syncChests(state.chests, this.zoneGroup);
      this.syncHealingCrystals(state);
    }
  }

  private buildInstancedPoolMeshes(
    pool: OverworldInstancedPool,
    group: THREE.Group,
  ): void {
    // Retire les anciens meshes du pool sans toucher au cache partagé du ModelRegistry
    for (let i = 0; i < pool.meshes.length; i++) {
      group.remove(pool.meshes[i]);
    }
    pool.meshes.length = 0;

    const catalogSpec = MODEL_CATALOG[pool.modelKey];
    const parts = sharedModelRegistry.getInstancedPartBlueprints(pool.modelKey, pool.targetHeight);
    const isGrass = pool.modelKey.startsWith('nature_grass_');
    const isMushroom = pool.modelKey.startsWith('nature_mushroom_');
    const windAnimated = isWindAnimatedVegetationKey(pool.modelKey);
    const dummy = this.decorDummy;
    const itemCount = pool.items.length;
    const capacity = Math.max(pool.capacity, itemCount, 1);
    pool.capacity = capacity;

    for (let pIdx = 0; pIdx < parts.length; pIdx++) {
      const part = parts[pIdx];
      if (windAnimated) {
        applyInstancedVegetationWindShader(part.material, {
          strength: isMushroom ? 0.035 : isGrass ? 0.11 : 0.085,
          frequency: isMushroom ? 1.55 : isGrass ? 2.5 : 2.3,
          bendRadius: isGrass ? 2.35 : 2.2,
          bendStrength: isMushroom ? 0.14 : isGrass ? 0.45 : 0.38,
        });
      }
      const instMesh = new THREE.InstancedMesh(part.geometry, part.material, capacity);
      instMesh.name = `OverworldPool_${pool.modelKey}_p${pIdx}`;
      instMesh.castShadow = pool.skipSSAO ? false : (catalogSpec.castShadow ?? true);
      instMesh.receiveShadow = catalogSpec.receiveShadow ?? true;
      instMesh.frustumCulled = false;
      if (pool.skipSSAO) {
        instMesh.userData.skipSSAO = true;
      }
      instMesh.count = itemCount;

      for (let i = 0; i < itemCount; i++) {
        const it = pool.items[i];
        dummy.position.set(it.x, it.y + part.offsetY * it.scale, it.z);
        dummy.rotation.set(0, it.rotY, 0);
        dummy.scale.setScalar(part.scaleFactor * it.scale);
        dummy.updateMatrix();
        instMesh.setMatrixAt(i, dummy.matrix);
        if (pool.useInstanceColor && it.colorHex !== undefined) {
          this.decorColorScratch.setHex(it.colorHex);
          instMesh.setColorAt(i, this.decorColorScratch);
        }
      }
      instMesh.instanceMatrix.needsUpdate = true;
      if (instMesh.instanceColor) instMesh.instanceColor.needsUpdate = true;

      group.add(instMesh);
      this.staticFrozenCount += freezeStaticTree(instMesh);
      pool.meshes.push(instMesh);
    }
  }

  private appendToOverworldInstancedPool(
    modelKey: ModelKey,
    newItems: readonly InstancedPropItem[],
    group: THREE.Group,
    opts?: {
      isDetail?: boolean;
      skipSSAO?: boolean;
      useInstanceColor?: boolean;
      targetHeight?: number;
    },
  ): void {
    if (newItems.length === 0) return;

    let pool = this.overworldInstancedPools.get(modelKey);
    const catalogH = opts?.targetHeight ?? MODEL_CATALOG[modelKey].defaultHeight;
    if (!pool) {
      const plannedCap = Math.max(
        this.overworldPoolCapacities.get(modelKey) ?? 0,
        newItems.length,
      );
      pool = {
        modelKey,
        isDetail: opts?.isDetail ?? newItems[0].isDetail,
        skipSSAO: opts?.skipSSAO ?? false,
        useInstanceColor: opts?.useInstanceColor ?? false,
        targetHeight: catalogH,
        capacity: plannedCap,
        items: [],
        meshes: [],
      };
      this.overworldInstancedPools.set(modelKey, pool);
      for (let i = 0; i < newItems.length; i++) {
        pool.items.push(newItems[i]);
      }
      this.buildInstancedPoolMeshes(pool, group);
      return;
    }

    const startIdx = pool.items.length;
    for (let i = 0; i < newItems.length; i++) {
      pool.items.push(newItems[i]);
    }

    // Si le scatter asynchrone dépasse la capacité pré-allouée, reconstruit uniquement ce pool
    if (pool.items.length > pool.capacity || pool.meshes.length === 0) {
      pool.capacity = pool.items.length + 16;
      this.buildInstancedPoolMeshes(pool, group);
      return;
    }

    const parts = sharedModelRegistry.getInstancedPartBlueprints(modelKey, pool.targetHeight);
    if (parts.length !== pool.meshes.length) {
      this.buildInstancedPoolMeshes(pool, group);
      return;
    }

    const dummy = this.decorDummy;
    const totalCount = pool.items.length;
    for (let pIdx = 0; pIdx < parts.length; pIdx++) {
      const part = parts[pIdx];
      const instMesh = pool.meshes[pIdx];
      for (let i = startIdx; i < totalCount; i++) {
        const it = pool.items[i];
        dummy.position.set(it.x, it.y + part.offsetY * it.scale, it.z);
        dummy.rotation.set(0, it.rotY, 0);
        dummy.scale.setScalar(part.scaleFactor * it.scale);
        dummy.updateMatrix();
        instMesh.setMatrixAt(i, dummy.matrix);
        if (pool.useInstanceColor && it.colorHex !== undefined) {
          this.decorColorScratch.setHex(it.colorHex);
          instMesh.setColorAt(i, this.decorColorScratch);
        }
      }
      instMesh.count = totalCount;
      instMesh.instanceMatrix.needsUpdate = true;
      if (instMesh.instanceColor) instMesh.instanceColor.needsUpdate = true;
    }
  }

  private refreshOverworldInstancedPoolInPlace(
    modelKey: ModelKey,
    group: THREE.Group,
  ): void {
    const pool = this.overworldInstancedPools.get(modelKey);
    if (!pool || pool.items.length === 0) return;
    this.buildInstancedPoolMeshes(pool, group);
  }

  private rebuildOverworldLandmarksAndPortalArches(
    group: THREE.Group,
    staticShadows?: StaticShadowSpec[],
  ): void {
    // 1. Remplace en place les bâtiments du village & l'épave pirate
    if (this.overworldLandmarksGroup) {
      group.remove(this.overworldLandmarksGroup);
      this.overworldLandmarksGroup = null;
    }
    this.buildings = [];

    const landmarksGroup = new THREE.Group();
    landmarksGroup.name = 'OverworldLandmarks';
    this.overworldLandmarksGroup = landmarksGroup;
    group.add(landmarksGroup);

    const tropicalIsl = NEW_ISLANDS.tropical;
    if (tropicalIsl) {
      const wreck = sharedModelRegistry.instantiate('ship_pirate', {
        targetHeight: 5.4,
        castShadow: true,
        receiveShadow: true,
      });
      const wx = tropicalIsl.centerX + 16;
      const wz = tropicalIsl.centerZ + 12;
      wreck.root.position.set(wx, WATER_LEVEL_Y + 0.35, wz);
      wreck.root.rotation.set(0.14, -0.82, 0.18);
      landmarksGroup.add(wreck.root);
      this.staticFrozenCount += freezeStaticTree(wreck.root);
    }

    const villageHouseBatches = new Map<
      ModelKey,
      Array<{ x: number; y: number; z: number; yaw: number; scale: number }>
    >();
    let houseCounter = 0;
    for (const b of OVERWORLD_DATA.buildings) {
      const groundY = sampleOverworldGroundY(b.x, b.z);
      const kind: BuildingDef['kind'] = b.kind;

      if (kind === 'quest_board') {
        const qb = this.create3DQuestBoard();
        qb.root.position.set(b.x, groundY, b.z);
        qb.root.rotation.y = 0.18;
        landmarksGroup.add(qb.root);
        const dynamicSkip = new Set<THREE.Object3D>([...qb.posters, qb.beacon]);
        this.staticFrozenCount += freezeStaticTree(qb.root, dynamicSkip);
        staticShadows?.push({ x: b.x, y: groundY, z: b.z, rx: 1.45, rz: 0.78 });
        this.buildings.push({
          kind,
          x: b.x,
          z: b.z,
          root: qb.root,
          emissiveMaterials: qb.emissiveMaterials,
          posters: qb.posters,
          beacon: qb.beacon,
          phase: b.x * 0.41 + b.z * 0.27,
        });
        continue;
      }

      if (kind === 'house') {
        const houseKey: ModelKey =
          houseCounter++ % 2 === 0 ? 'building_house_1' : 'building_house_2';
        const targetHeight = 4.8;
        const catalogH = MODEL_CATALOG[houseKey].defaultHeight;
        const yaw = b.x < 0 ? 0.35 : -0.35;
        let list = villageHouseBatches.get(houseKey);
        if (!list) {
          list = [];
          villageHouseBatches.set(houseKey, list);
        }
        list.push({
          x: b.x,
          y: groundY - 0.04,
          z: b.z,
          yaw,
          scale: targetHeight / Math.max(0.2, catalogH),
        });
        staticShadows?.push({
          x: b.x,
          y: groundY,
          z: b.z,
          rx: targetHeight * 0.56,
          rz: targetHeight * 0.44,
        });
        continue;
      }

      const modelKey: ModelKey = kind === 'inn' ? 'building_inn' : 'building_forge';
      const targetHeight = kind === 'inn' ? 6.2 : 5.2;
      const inst = sharedModelRegistry.instantiate(modelKey, {
        targetHeight,
        emissiveHex: kind === 'forge' ? 0xff7020 : 0xffc66e,
        emissiveIntensity: kind === 'forge' ? 0.14 : 0.06,
        castShadow: true,
        receiveShadow: true,
      });
      inst.root.position.set(b.x, groundY - 0.04, b.z);
      const yaw = kind === 'inn' ? 0.18 : -0.32;
      inst.root.rotation.y = yaw;
      landmarksGroup.add(inst.root);
      this.staticFrozenCount += freezeStaticTree(inst.root);
      staticShadows?.push({
        x: b.x,
        y: groundY,
        z: b.z,
        rx: targetHeight * 0.56,
        rz: targetHeight * 0.44,
      });

      this.buildings.push({
        kind,
        x: b.x,
        z: b.z,
        root: inst.root,
        emissiveMaterials: collectStandardMaterials(inst.root),
        phase: b.x * 0.41 + b.z * 0.27,
      });
    }

    const dummy = this.decorDummy;
    for (const [houseKey, items] of villageHouseBatches.entries()) {
      if (items.length === 0) continue;
      const catalogSpec = MODEL_CATALOG[houseKey];
      const parts = sharedModelRegistry.getInstancedPartBlueprints(houseKey, catalogSpec.defaultHeight);
      for (let pIdx = 0; pIdx < parts.length; pIdx++) {
        const part = parts[pIdx];
        const instMesh = new THREE.InstancedMesh(part.geometry, part.material, items.length);
        instMesh.name = `Village_${houseKey}_p${pIdx}`;
        instMesh.castShadow = true;
        instMesh.receiveShadow = true;
        for (let i = 0; i < items.length; i++) {
          const it = items[i];
          dummy.position.set(it.x, it.y + part.offsetY * it.scale, it.z);
          dummy.rotation.set(0, it.yaw, 0);
          dummy.scale.setScalar(part.scaleFactor * it.scale);
          dummy.updateMatrix();
          instMesh.setMatrixAt(i, dummy.matrix);
        }
        instMesh.instanceMatrix.needsUpdate = true;
        instMesh.computeBoundingSphere();
        landmarksGroup.add(instMesh);
        this.staticFrozenCount += freezeStaticTree(instMesh);
      }
    }

    // 2. Arches des 6 portails de donjons batchées en un seul `InstancedMesh` (au lieu de 6..18 draw calls)
    if (this.overworldPortalArchesGroup) {
      group.remove(this.overworldPortalArchesGroup);
      this.overworldPortalArchesGroup = null;
    }
    const archesGroup = new THREE.Group();
    archesGroup.name = 'OverworldPortalArchesGroup';
    this.overworldPortalArchesGroup = archesGroup;
    group.add(archesGroup);

    const allPortals = getAllOverworldDungeonPortals();
    if (allPortals.length > 0) {
      const archBaseH = MODEL_CATALOG.dungeon_entrance.defaultHeight;
      const archParts = sharedModelRegistry.getInstancedPartBlueprints('dungeon_entrance', archBaseH);
      const white = new THREE.Color(0xffffff);
      for (let pIdx = 0; pIdx < archParts.length; pIdx++) {
        const part = archParts[pIdx];
        const archInst = new THREE.InstancedMesh(part.geometry, part.material, allPortals.length);
        archInst.name = pIdx === 0 ? 'OverworldPortalArches' : `OverworldPortalArches_p${pIdx}`;
        archInst.castShadow = true;
        archInst.receiveShadow = true;
        archInst.frustumCulled = false;

        for (let i = 0; i < allPortals.length; i++) {
          const portal = allPortals[i];
          const dungeonDef =
            portal.targetZoneId !== 'overworld' ? DUNGEONS[portal.targetZoneId] : undefined;
          const theme: DungeonThemeId = dungeonDef?.theme ?? 'ghost_cave';
          const accent = getDungeonThemeAccent(theme);
          const size = theme === 'dragon_lair' ? 6.2 : 5.4;
          const groundY = sampleOverworldGroundY(portal.x, portal.z);
          const relScale = size / Math.max(0.2, archBaseH);

          dummy.position.set(portal.x, groundY + part.offsetY * relScale, portal.z);
          dummy.rotation.set(0, 0, 0);
          dummy.scale.setScalar(part.scaleFactor * relScale);
          dummy.updateMatrix();
          archInst.setMatrixAt(i, dummy.matrix);

          this.decorColorScratch.copy(white).lerp(new THREE.Color(accent.tintHex), 0.16);
          archInst.setColorAt(i, this.decorColorScratch);
        }
        archInst.instanceMatrix.needsUpdate = true;
        if (archInst.instanceColor) archInst.instanceColor.needsUpdate = true;
        archesGroup.add(archInst);
        this.staticFrozenCount += freezeStaticTree(archInst);
      }
    }
  }

  private rebuildOverworldNpcs(
    group: THREE.Group,
    staticShadows?: StaticShadowSpec[],
  ): void {
    if (this.overworldNpcsGroup) {
      group.remove(this.overworldNpcsGroup);
      this.overworldNpcsGroup = null;
    }
    this.npcs = [];

    const npcsGroup = new THREE.Group();
    npcsGroup.name = 'OverworldNpcs';
    this.overworldNpcsGroup = npcsGroup;
    group.add(npcsGroup);

    for (const npc of OVERWORLD_DATA.npcs) {
      const groundY = sampleOverworldGroundY(npc.x, npc.z);
      const npcModelKey: ModelKey =
        npc.id === 'mayor_moustache'
          ? 'char_npc_start_mai'
          : npc.id === 'forgeron_griffe'
            ? 'char_npc_forge'
            : 'char_npc_innkeeper';
      const inst = sharedModelRegistry.instantiate(npcModelKey, {
        targetHeight: npc.id === 'mayor_moustache' ? 3.45 : 2.35,
        castShadow: true,
        receiveShadow: true,
        createMixer: true,
      });

      const npcRoot = new THREE.Group();
      npcRoot.name = `Npc3D_${npc.id}`;
      npcRoot.position.set(npc.x, groundY, npc.z);
      npcRoot.add(inst.root);
      npcsGroup.add(npcRoot);
      staticShadows?.push({
        x: npc.x,
        y: groundY,
        z: npc.z,
        rx: npc.id === 'mayor_moustache' ? 0.92 : 0.72,
        rz: npc.id === 'mayor_moustache' ? 0.72 : 0.56,
      });

      if (inst.mixer && inst.animations.length > 0) {
        const idleClip = sharedModelRegistry.findAnimationClip(inst.animations, ['idle', 'stand', 'breath']);
        if (idleClip) {
          inst.mixer.clipAction(idleClip).play();
        }
      }

      this.npcs.push({
        id: npc.id,
        x: npc.x,
        z: npc.z,
        root: npcRoot,
        modelRoot: inst.root,
        mixer: inst.mixer,
        maiRig: npc.id === 'mayor_moustache' ? extractMaiSegmentedRig(inst.root) : null,
        baseY: groundY,
        baseRotY: npc.x < 0 ? 0.45 : npc.x > 0 ? -0.45 : 0,
        phase: npc.x * 0.7 + npc.z * 0.3,
        state: 'idle',
      });
    }
  }

  private executeChunkBuildTask(
    task: PendingChunkBuildTask,
    group: THREE.Group,
  ): void {
    // Enregistre le bucket spatial du chunk (léger, 0 draw call dédié)
    this.getOrCreateChunkBucket(task.cx, task.cz, group);
    const dummy = this.decorDummy;

    // 1. Feux de camp 3D batchés : bûches/pierres dans `overworldInstancedPools` + flammes dans `OverworldBonfireFlames`
    if (task.bonfires.length > 0) {
      const bonfireCatalogH = MODEL_CATALOG.nature_bonfire.defaultHeight;
      const bonfireBaseItems: InstancedPropItem[] = [];
      for (let i = 0; i < task.bonfires.length; i++) {
        const bf = task.bonfires[i];
        bonfireBaseItems.push({
          x: bf.x,
          y: bf.y - bf.sinkY,
          z: bf.z,
          scale: bf.height / Math.max(0.2, bonfireCatalogH),
          rotY: bf.rotY,
          isDetail: false,
        });
        const flameIdx = this.bonfires.length;
        this.bonfires.push({
          x: bf.x,
          y: bf.y,
          z: bf.z,
          scale: bf.scale,
          instanceIndex: flameIdx,
          phase: bf.phase,
        });
        if (this.bonfireFlameMesh && flameIdx < this.bonfireFlameMesh.instanceMatrix.count) {
          dummy.position.set(bf.x, bf.y + 0.58 * bf.scale, bf.z);
          dummy.rotation.set(0, 0, 0);
          dummy.scale.setScalar(bf.scale);
          dummy.updateMatrix();
          this.bonfireFlameMesh.setMatrixAt(flameIdx, dummy.matrix);
          this.bonfireFlameMesh.count = this.bonfires.length;
          this.bonfireFlameMesh.instanceMatrix.needsUpdate = true;
        }
      }
      this.appendToOverworldInstancedPool('nature_bonfire', bonfireBaseItems, group, {
        isDetail: false,
        skipSSAO: false,
        useInstanceColor: false,
      });
    }

    // 2. Panneaux & barrières 3D interactifs consolidés en 2 `InstancedMesh` (tout en gardant le shake au coup)
    for (let i = 0; i < task.woodProps.length; i++) {
      const wp = task.woodProps[i];
      const isSign = wp.kind === 'signpost';
      const targetMesh = isSign ? this.overworldSignpostMesh : this.overworldFenceMesh;
      if (!targetMesh) continue;
      const idx = isSign ? this.overworldSignpostCount++ : this.overworldFenceCount++;
      if (idx >= targetMesh.instanceMatrix.count) continue;

      dummy.position.set(wp.x, wp.y - 0.02, wp.z);
      dummy.rotation.set(0, wp.rotY, 0);
      dummy.scale.setScalar(wp.scale);
      dummy.updateMatrix();
      targetMesh.setMatrixAt(idx, dummy.matrix);
      targetMesh.count = isSign ? this.overworldSignpostCount : this.overworldFenceCount;
      targetMesh.instanceMatrix.needsUpdate = true;

      this.interactiveProps.set(wp.id, {
        instancedMesh: targetMesh,
        instanceIndex: idx,
        baseX: wp.x,
        baseY: wp.y - 0.02,
        baseZ: wp.z,
        baseRotY: wp.rotY,
        baseRotZ: 0,
        baseScale: wp.scale,
        shakeTimer: 0,
        hitDirX: 1,
        hitDirZ: 0,
        amplitude: 0.14,
      });
    }

    // 3. Nature & repères architecturaux statiques fusionnés dans des pools `InstancedMesh` globaux par modèle
    //    (supprime la fragmentation par chunk : ~280 draw calls -> ~25 draw calls)
    for (const [modelKey, items] of task.instancedBatches.entries()) {
      if (items.length === 0) continue;
      this.appendToOverworldInstancedPool(modelKey, items, group, {
        isDetail: items[0].isDetail,
        skipSSAO: false,
        useInstanceColor: false,
      });
    }
  }

  /**
   * Draine progressivement les chunks périphériques et les mises à jour de modèles `.glb`
   * sur plusieurs frames dans un budget CPU strict (time-slicing <= 4.5 ms/frame).
   */
  private processPendingChunkTasks(
    focusX: number,
    focusZ: number,
    budgetMs = PROGRESSIVE_CHUNK_BUDGET_MS,
  ): void {
    if (!this.zoneGroup) return;
    if (this.pendingChunkTasks.length === 0 && this.pendingModelRefreshTasks.length === 0) return;

    const start = typeof performance !== 'undefined' ? performance.now() : 0;
    let builtAny = false;

    // 1. Construit immédiatement tout chunk proche du joueur/bateau pour zéro pop-in
    for (let i = this.pendingChunkTasks.length - 1; i >= 0; i--) {
      const t = this.pendingChunkTasks[i];
      const dx = t.centerX - focusX;
      const dz = t.centerZ - focusZ;
      if (dx * dx + dz * dz <= IMMEDIATE_CHUNK_BUILD_RADIUS_SQ) {
        this.pendingChunkTasks.splice(i, 1);
        this.executeChunkBuildTask(t, this.zoneGroup);
        builtAny = true;
      }
    }

    // 2. Précharge progressivement les chunks lointains dans le budget temps CPU par frame
    if (this.pendingChunkTasks.length > 0) {
      let builtInSlice = 0;
      while (this.pendingChunkTasks.length > 0) {
        const nextTask = this.pendingChunkTasks.shift()!;
        this.executeChunkBuildTask(nextTask, this.zoneGroup);
        builtAny = true;
        builtInSlice += 1;
        if (
          builtInSlice >= 1 &&
          start > 0 &&
          typeof performance !== 'undefined' &&
          performance.now() - start >= budgetMs
        ) {
          break;
        }
      }
    }

    // 3. Draine les mises à jour en place des modèles `.glb` dans le même budget CPU par frame
    if (this.pendingModelRefreshTasks.length > 0) {
      let refreshedInSlice = 0;
      while (this.pendingModelRefreshTasks.length > 0) {
        if (
          refreshedInSlice >= 1 &&
          start > 0 &&
          typeof performance !== 'undefined' &&
          performance.now() - start >= budgetMs
        ) {
          break;
        }
        const refreshStep = this.pendingModelRefreshTasks.shift()!;
        refreshStep();
        refreshedInSlice += 1;
        if (
          start > 0 &&
          typeof performance !== 'undefined' &&
          performance.now() - start >= budgetMs
        ) {
          break;
        }
      }
    }

    if (builtAny) {
      this.lastFocusChunkPacked = Number.NaN;
      this.updateChunkStreaming(focusX, focusZ);
    }
  }

  private buildOverworld(group: THREE.Group, state?: GameState): void {
    const buildToken = this.zoneBuildToken;
    const focusX = state?.player.x ?? 0;
    const focusZ = state?.player.z ?? 24;
    const staticShadows: StaticShadowSpec[] = [];

    // 1. Océan GLSL réaliste & agité couvrant TOUT l'archipel (8 îles)
    const waterGeo = this.trackDisposable(createWaterGeometry(560, 288));
    const waterMat = this.trackDisposable(
      createWaterMaterial({
        coastOffset: 0.6,
        waveAmplitude: 1.0,
        fogNear: 120,
        fogFar: 295,
        coastIslands: [
          new THREE.Vector4(0, 0, 52.5, 1),
          ...ALL_NEW_ISLANDS.map((islandId) => {
            const island = NEW_ISLANDS[islandId];
            return new THREE.Vector4(island.centerX, island.centerZ, island.radius, 1);
          }),
        ],
      }),
    );
    this.waterShaderMat = waterMat;

    const waterMesh = new THREE.Mesh(waterGeo, waterMat);
    waterMesh.name = 'FelingardOcean';
    waterMesh.position.set(0, WATER_LEVEL_Y, 0);
    waterMesh.receiveShadow = false;
    waterMesh.castShadow = false;
    waterMesh.renderOrder = -1;
    waterMesh.userData.skipSSAO = true;
    group.add(waterMesh);
    this.staticFrozenCount += freezeStaticTree(waterMesh);

    // 2. Terrain Diorama PBR Overworld + 7 îles de l'archipel
    const mapSize = OVERWORLD_HALF_SIZE * 2;
    const groundGeo = this.trackDisposable(createIslandTerrainGeometry(mapSize));
    const pbr = this.textures.getOverworldPbrTextures();
    const groundMat = this.trackDisposable(
      new THREE.MeshStandardMaterial({
        map: pbr.map,
        normalMap: pbr.normalMap,
        normalScale: new THREE.Vector2(0.85, 0.85),
        roughnessMap: pbr.roughnessMap,
        roughness: 1.0,
        metalness: 0.04,
      }),
    );
    this.overworldGroundMat = groundMat;

    const groundMesh = new THREE.Mesh(groundGeo, groundMat);
    groundMesh.position.set(0, 0, 0);
    groundMesh.receiveShadow = true;
    groundMesh.castShadow = false;
    groundMesh.renderOrder = 0;
    group.add(groundMesh);
    this.staticFrozenCount += freezeStaticTree(groundMesh);

    for (const islandId of ALL_NEW_ISLANDS) {
      const islandGeo = this.trackDisposable(createNewIslandTerrainGeometry(islandId, 76));
      const islandMat = this.trackDisposable(groundMat.clone());
      islandMat.color.setHex(ISLAND_TINTS[islandId]);
      islandMat.needsUpdate = true;
      this.islandGroundMats.push(islandMat);
      const islandMesh = new THREE.Mesh(islandGeo, islandMat);
      islandMesh.name = `Island_${islandId}`;
      islandMesh.position.set(NEW_ISLANDS[islandId].centerX, 0, NEW_ISLANDS[islandId].centerZ);
      islandMesh.receiveShadow = true;
      islandMesh.castShadow = false;
      group.add(islandMesh);
      this.staticFrozenCount += freezeStaticTree(islandMesh);
    }

    // 2a. Grands repères géographiques 3D (Oasis du Désert, Caldeira de Lave, Épave Pirate)
    const desertIsl = NEW_ISLANDS.desert;
    if (desertIsl) {
      const oasisMat = this.trackDisposable(
        new THREE.MeshStandardMaterial({
          color: 0x26c6da,
          emissive: new THREE.Color(0x0b6b7d),
          emissiveIntensity: 0.28,
          roughness: 0.16,
          metalness: 0.25,
        }),
      );
      const oasisPool = new THREE.Mesh(
        this.trackDisposable(new THREE.CylinderGeometry(7.2, 7.6, 0.14, 32)),
        oasisMat,
      );
      const oasisY = sampleOverworldGroundY(desertIsl.centerX + 4, desertIsl.centerZ + 2);
      oasisPool.position.set(desertIsl.centerX + 4, oasisY + 0.04, desertIsl.centerZ + 2);
      oasisPool.receiveShadow = true;
      group.add(oasisPool);
      this.staticFrozenCount += freezeStaticTree(oasisPool);
    }

    const volcanicIsl = NEW_ISLANDS.volcanic;
    if (volcanicIsl) {
      const lavaMat = this.trackDisposable(
        new THREE.MeshStandardMaterial({
          color: 0xff5a1f,
          emissive: new THREE.Color(0xff4214),
          emissiveIntensity: 1.45,
          roughness: 0.3,
          metalness: 0.1,
        }),
      );
      this.lavaPoolMat = lavaMat;
      const lavaPool = new THREE.Mesh(
        this.trackDisposable(new THREE.CylinderGeometry(8.5, 9.2, 0.16, 32)),
        lavaMat,
      );
      const lavaY = sampleOverworldGroundY(volcanicIsl.centerX, volcanicIsl.centerZ - 4);
      lavaPool.position.set(volcanicIsl.centerX, lavaY + 0.05, volcanicIsl.centerZ - 4);
      group.add(lavaPool);
      this.staticFrozenCount += freezeStaticTree(lavaPool);
    }

    // 2b. Étiquettes cartographiques maritimes
    const seaLabelGeo = this.trackDisposable(new THREE.PlaneGeometry(22, 5.5));
    seaLabelGeo.rotateX(-Math.PI / 2);
    for (const label of OVERWORLD_DATA.mapLabels) {
      if (label.style !== 'sea') continue;
      const labelMat = this.trackDisposable(
        new THREE.MeshBasicMaterial({
          map: this.textures.getSeaLabelTexture(label.text),
          transparent: true,
          opacity: 0.88,
          depthWrite: false,
          side: THREE.DoubleSide,
          fog: true,
        }),
      );
      this.seaLabelMats.push(labelMat);
      const labelMesh = new THREE.Mesh(seaLabelGeo, labelMat);
      labelMesh.position.set(label.x, WATER_LEVEL_Y + 0.62, label.z);
      labelMesh.rotation.y = -(label.rotation ?? 0);
      labelMesh.renderOrder = 1;
      labelMesh.userData.skipSSAO = true;
      group.add(labelMesh);
      this.staticFrozenCount += freezeStaticTree(labelMesh);
    }

    // 3. Bâtiments 100 % 3D Stylized PBR de Miaou-bourg + Épave Pirate + Arches des 6 Portails (Instanced)
    this.rebuildOverworldLandmarksAndPortalArches(group, staticShadows);

    // 3b. Lampadaires 100 % 3D en fer forgé (3 InstancedMesh au lieu de 80 draw calls)
    this.buildInstancedLampposts(group, staticShadows);

    // 4. PNJ du village en vraie 3D `.glb` (remplaçables en place sans détruire l'overworld)
    this.rebuildOverworldNpcs(group, staticShadows);

    // 5. Sceaux runiques, badges et barrières des 6 Portails de Donjons (les arches sont instanciées ci-dessus)
    const hasKey = state?.player.hasRunicKey ?? false;
    const allPortals = getAllOverworldDungeonPortals();
    for (const portal of allPortals) {
      const dungeonDef =
        portal.targetZoneId !== 'overworld' ? DUNGEONS[portal.targetZoneId] : undefined;
      const theme: DungeonThemeId = dungeonDef?.theme ?? 'ghost_cave';
      const accent = getDungeonThemeAccent(theme);
      const sealed = Boolean(portal.requiresRunicKey && !hasKey);
      const size = theme === 'dragon_lair' ? 6.2 : 5.4;
      const groundY = sampleOverworldGroundY(portal.x, portal.z);

      const portalRoot = new THREE.Group();
      portalRoot.name = `Portal3D_${portal.id}`;
      portalRoot.position.set(portal.x, groundY, portal.z);

      // Sceau runique GLSL rotatif au cœur de l'arche 3D
      const sealMat = this.trackDisposable(
        createPortalRunicSealMaterial(accent.primaryHex, accent.secondaryHex),
      );
      const sealMesh = new THREE.Mesh(this.glowGeo, sealMat);
      sealMesh.position.set(0, size * 0.44, 0.32);
      sealMesh.scale.set(size * 0.56, size * 0.56, 1);
      sealMesh.renderOrder = 3;
      sealMesh.userData.skipSSAO = true;
      portalRoot.add(sealMesh);

      // Badge flottant lisible (Niv. X / Scellé)
      const badgeTex = createPortalBadgeTexture(portal.shortLabel, theme, sealed);
      if (badgeTex) this.trackDisposable(badgeTex);
      const badgeMat = this.trackDisposable(
        new THREE.MeshBasicMaterial({
          map: badgeTex ?? undefined,
          transparent: true,
          depthWrite: false,
          side: THREE.DoubleSide,
        }),
      );
      const badgeMesh = new THREE.Mesh(this.glowGeo, badgeMat);
      badgeMesh.position.set(0, size + 0.72, 0.2);
      badgeMesh.scale.set(3.2, 1.0, 1);
      badgeMesh.rotation.x = -0.36;
      badgeMesh.renderOrder = 5;
      badgeMesh.userData.skipSSAO = true;
      portalRoot.add(badgeMesh);

      let barrierRing: THREE.Mesh | null = null;
      if (portal.requiresRunicKey) {
        const ringGeo = this.trackDisposable(new THREE.RingGeometry(2.4, 2.9, 36));
        ringGeo.rotateX(-Math.PI / 2);
        const ringMat = this.trackDisposable(
          new THREE.MeshBasicMaterial({
            color: new THREE.Color(0.55 * 1.45, 0.96 * 1.45, 1.0 * 1.45),
            transparent: true,
            opacity: 0.74,
            depthWrite: false,
            side: THREE.DoubleSide,
          }),
        );
        barrierRing = new THREE.Mesh(ringGeo, ringMat);
        barrierRing.position.set(0, 0.06, 0.45);
        barrierRing.renderOrder = 2;
        barrierRing.visible = sealed;
        barrierRing.userData.skipSSAO = true;
        portalRoot.add(barrierRing);
      }

      group.add(portalRoot);
      const portalSkip = barrierRing ? new Set<THREE.Object3D>([barrierRing]) : undefined;
      this.staticFrozenCount += freezeStaticTree(portalRoot, portalSkip);
      staticShadows.push({
        x: portal.x,
        y: groundY,
        z: portal.z,
        rx: size * 0.54,
        rz: size * 0.38,
      });

      this.portals.push({
        id: portal.id,
        theme,
        levelLabel: portal.shortLabel,
        requiresRunicKey: Boolean(portal.requiresRunicKey),
        root: portalRoot,
        sealMesh,
        sealMat,
        badgeMat,
        sealed,
        barrierRing,
      });
    }

    // Batch unique de toutes les ombres de contact statiques de l'overworld (1 draw call)
    this.buildStaticShadowBatch(staticShadows, group, 0.42);

    // 6. Props & Landmarks 100 % 3D avec pools GPU Instancing consolidés + Construction Progressive (Time-Slicing)
    const allOverworldProps: WorldProp[] = [
      ...OVERWORLD_DATA.props,
      ...ALL_NEW_ISLANDS.flatMap((id) => NEW_ISLANDS[id].props),
    ];

    const chunkTasksMap = new Map<string, PendingChunkBuildTask>();
    const getOrCreateChunkTask = (cx: number, cz: number): PendingChunkBuildTask => {
      const chunkKey = `${cx},${cz}`;
      let task = chunkTasksMap.get(chunkKey);
      if (!task) {
        task = {
          cx,
          cz,
          chunkKey,
          centerX: (cx + 0.5) * CHUNK_SIZE,
          centerZ: (cz + 0.5) * CHUNK_SIZE,
          instancedBatches: new Map<ModelKey, InstancedPropItem[]>(),
          bonfires: [],
          woodProps: [],
        };
        chunkTasksMap.set(chunkKey, task);
      }
      return task;
    };

    this.overworldPoolCapacities.clear();
    const bumpPoolCap = (key: ModelKey, delta = 1): void => {
      this.overworldPoolCapacities.set(key, (this.overworldPoolCapacities.get(key) ?? 0) + delta);
    };
    let totalBonfires = 0;
    let totalSignposts = 0;
    let totalFences = 0;

    for (let i = 0; i < allOverworldProps.length; i++) {
      const prop = allOverworldProps[i];
      const spec = PROP_BASE_SIZES[prop.kind] ?? PROP_BASE_SIZES.rock;
      const groundY = sampleOverworldGroundY(prop.x, prop.z);
      const hashSeed = Math.abs(Math.floor(prop.x * 17 + prop.z * 31)) + i;
      const rotY = ((hashSeed * 73) % 628) * 0.01;
      const { cx, cz } = worldToChunkCoord(prop.x, prop.z, CHUNK_SIZE);
      const task = getOrCreateChunkTask(cx, cz);

      // A) Grands repères architecturaux 3D : feux de camp & repères statiques instanciés
      const landmarkKey = resolvePropLandmarkModelKey(prop.kind);
      if (landmarkKey) {
        const h = spec.h * prop.scale;
        if (prop.kind === 'bonfire') {
          totalBonfires += 1;
          bumpPoolCap('nature_bonfire');
          task.bonfires.push({
            x: prop.x,
            y: groundY,
            z: prop.z,
            scale: prop.scale,
            rotY,
            sinkY: h * spec.sinkRatio,
            height: h,
            phase: hashSeed * 0.7,
          });
        } else {
          const catalogH = MODEL_CATALOG[landmarkKey].defaultHeight;
          bumpPoolCap(landmarkKey);
          let list = task.instancedBatches.get(landmarkKey);
          if (!list) {
            list = [];
            task.instancedBatches.set(landmarkKey, list);
          }
          list.push({
            x: prop.x,
            y: groundY - h * spec.sinkRatio,
            z: prop.z,
            scale: h / Math.max(0.2, catalogH),
            rotY: prop.kind === 'house_cat' ? (prop.x < 0 ? 0.42 : -0.42) : rotY,
            isDetail: false,
          });
        }
        continue;
      }

      // B) Panneaux et barrières 3D interactifs (consolidés en 2 InstancedMesh)
      if (prop.kind === 'signpost' || prop.kind === 'fence') {
        if (prop.kind === 'signpost') totalSignposts += 1;
        else totalFences += 1;
        task.woodProps.push({
          id: prop.id,
          kind: prop.kind,
          x: prop.x,
          y: groundY,
          z: prop.z,
          scale: prop.scale,
          rotY: prop.kind === 'fence' ? prop.x * 0.03 : rotY * 0.25,
        });
        continue;
      }

      // C) Nature & props batchés dans des pools `THREE.InstancedMesh` globaux par modèle
      const instKey = resolvePropInstancedModelKey(prop.kind, hashSeed);
      if (instKey) {
        bumpPoolCap(instKey);
        let list = task.instancedBatches.get(instKey);
        if (!list) {
          list = [];
          task.instancedBatches.set(instKey, list);
        }
        const targetH = spec.h * prop.scale;
        const catalogH = MODEL_CATALOG[instKey].defaultHeight;
        list.push({
          x: prop.x,
          y: groundY - targetH * spec.sinkRatio,
          z: prop.z,
          scale: targetH / Math.max(0.2, catalogH),
          rotY,
          isDetail: prop.kind === 'flower_patch' || prop.kind === 'bush' || prop.kind === 'mushroom',
        });
      }
    }

    // Pré-alloue les InstancedMesh consolidés des flammes de feux de camp, panneaux et barrières
    if (totalBonfires > 0) {
      const flameGeo = this.trackDisposable(new THREE.ConeGeometry(0.36, 0.95, 7));
      const flameMat = this.trackDisposable(
        new THREE.MeshStandardMaterial({
          color: 0xffc857,
          emissive: new THREE.Color(0xff6b1a),
          emissiveIntensity: 1.85,
          roughness: 0.3,
        }),
      );
      const flameInst = new THREE.InstancedMesh(flameGeo, flameMat, totalBonfires);
      flameInst.name = 'OverworldBonfireFlames';
      flameInst.castShadow = false;
      flameInst.receiveShadow = false;
      flameInst.frustumCulled = false;
      flameInst.userData.skipSSAO = true;
      flameInst.count = 0;
      group.add(flameInst);
      this.staticFrozenCount += freezeStaticTree(flameInst);
      this.bonfireFlameMesh = flameInst;
      this.bonfireFlameMat = flameMat;
    }

    if (totalSignposts > 0 || totalFences > 0) {
      this.ensureSharedWoodAssets();
      if (totalSignposts > 0 && this.sharedSignpostGeo && this.sharedWoodMat) {
        const signInst = new THREE.InstancedMesh(
          this.sharedSignpostGeo,
          this.sharedWoodMat,
          totalSignposts,
        );
        signInst.name = 'OverworldSignposts';
        signInst.castShadow = true;
        signInst.receiveShadow = true;
        signInst.frustumCulled = false;
        signInst.count = 0;
        group.add(signInst);
        this.staticFrozenCount += freezeStaticTree(signInst);
        this.overworldSignpostMesh = signInst;
        this.overworldSignpostCount = 0;
      }
      if (totalFences > 0 && this.sharedFenceGeo && this.sharedWoodMat) {
        const fenceInst = new THREE.InstancedMesh(
          this.sharedFenceGeo,
          this.sharedWoodMat,
          totalFences,
        );
        fenceInst.name = 'OverworldFences';
        fenceInst.castShadow = true;
        fenceInst.receiveShadow = true;
        fenceInst.frustumCulled = false;
        fenceInst.count = 0;
        group.add(fenceInst);
        this.staticFrozenCount += freezeStaticTree(fenceInst);
        this.overworldFenceMesh = fenceInst;
        this.overworldFenceCount = 0;
      }
    }

    // Trie les chunks du plus proche au plus éloigné du joueur :
    // - Zone visible immédiate construite synchroniquement (zéro pop-in au 1er rendu)
    // - Chunks lointains / îles périphériques empilés dans `pendingChunkTasks` (time-slicing sur plusieurs frames)
    const sortedTasks = Array.from(chunkTasksMap.values()).sort((a, b) => {
      const da = (a.centerX - focusX) * (a.centerX - focusX) + (a.centerZ - focusZ) * (a.centerZ - focusZ);
      const db = (b.centerX - focusX) * (b.centerX - focusX) + (b.centerZ - focusZ) * (b.centerZ - focusZ);
      return da - db;
    });

    this.pendingChunkTasks = [];
    for (let i = 0; i < sortedTasks.length; i++) {
      const task = sortedTasks[i];
      const dx = task.centerX - focusX;
      const dz = task.centerZ - focusZ;
      if (dx * dx + dz * dz <= IMMEDIATE_CHUNK_BUILD_RADIUS_SQ) {
        this.executeChunkBuildTask(task, group);
      } else {
        this.pendingChunkTasks.push(task);
      }
    }

    // 6b. Web Worker PC : scatter asynchrone de micro-détails 3D (fleurs & pierres) fusionné dans les pools
    this.scheduleWorkerIslandScatter(group, buildToken);

    // 7. Touffes d'herbe 3D flexibles & pétales portés par le vent
    this.buildOverworldGrassAndPetals(group);

    // Initialise le streaming des chunks autour du joueur
    this.updateChunkStreaming(focusX, focusZ);
  }

  private scheduleWorkerIslandScatter(group: THREE.Group, buildToken: number): void {
    const scatterTargets: Array<{
      islandId: 'felingard' | (typeof ALL_NEW_ISLANDS)[number];
      centerX: number;
      centerZ: number;
      radius: number;
      modelKey: ModelKey;
      density: number;
      seed: number;
    }> = [
      { islandId: 'felingard', centerX: 0, centerZ: 0, radius: 44, modelKey: 'nature_flowers', density: 42, seed: 101 },
      { islandId: 'tropical', centerX: NEW_ISLANDS.tropical.centerX, centerZ: NEW_ISLANDS.tropical.centerZ, radius: NEW_ISLANDS.tropical.radius - 4, modelKey: 'nature_flowers', density: 28, seed: 202 },
      { islandId: 'mystic', centerX: NEW_ISLANDS.mystic.centerX, centerZ: NEW_ISLANDS.mystic.centerZ, radius: NEW_ISLANDS.mystic.radius - 4, modelKey: 'nature_rock_moss', density: 22, seed: 303 },
      { islandId: 'desert', centerX: NEW_ISLANDS.desert.centerX, centerZ: NEW_ISLANDS.desert.centerZ, radius: NEW_ISLANDS.desert.radius - 4, modelKey: 'nature_rock', density: 24, seed: 404 },
      { islandId: 'mountain', centerX: NEW_ISLANDS.mountain.centerX, centerZ: NEW_ISLANDS.mountain.centerZ, radius: NEW_ISLANDS.mountain.radius - 4, modelKey: 'nature_snow_rock', density: 22, seed: 505 },
      { islandId: 'volcanic', centerX: NEW_ISLANDS.volcanic.centerX, centerZ: NEW_ISLANDS.volcanic.centerZ, radius: NEW_ISLANDS.volcanic.radius - 4, modelKey: 'nature_rock', density: 26, seed: 606 },
    ];

    for (const t of scatterTargets) {
      const { cx, cz } = worldToChunkCoord(t.centerX, t.centerZ, CHUNK_SIZE);
      void this.workerBridge
        .requestChunkScatter(cx, cz, t.radius * 2, t.density, t.seed, t.islandId)
        .then((raw) => {
          if (buildToken !== this.zoneBuildToken || !this.zoneGroup || this.zoneGroup !== group) {
            return;
          }
          if (!raw || raw.length < 6) return;

          const validPoints: Array<{ x: number; y: number; z: number; rotY: number; scale: number }> = [];
          const stride = 6;
          const count = Math.floor(raw.length / stride);
          for (let i = 0; i < count; i++) {
            const base = i * stride;
            const lx = (raw[base] - (cx + 0.5) * t.radius * 2) * 0.9;
            const lz = (raw[base + 2] - (cz + 0.5) * t.radius * 2) * 0.9;
            const wx = t.centerX + lx;
            const wz = t.centerZ + lz;
            if (t.islandId === 'felingard') {
              if (!isInsideIsland(wx, wz, 4.5) || isInsideVillage(wx, wz, 2.5)) continue;
            } else {
              if (!isInsideNewIsland(t.islandId, wx, wz, 4.5)) continue;
            }
            const gy = sampleOverworldGroundY(wx, wz);
            if (gy <= WATER_LEVEL_Y + 0.08) continue;
            validPoints.push({
              x: wx,
              y: gy - 0.03,
              z: wz,
              rotY: raw[base + 3],
              scale: 0.42 + (raw[base + 4] % 0.45),
            });
          }

          if (validPoints.length === 0) return;

          // Fusionne les micro-fleurs et pierres du worker dans les pools `InstancedMesh` globaux (0 draw call en plus !)
          if (t.modelKey === 'nature_flowers') {
            const perVariant = new Map<ModelKey, InstancedPropItem[]>();
            for (let i = 0; i < validPoints.length; i++) {
              const pt = validPoints[i];
              const vKey = FLOWER_VARIANT_KEYS[(i + t.seed) % FLOWER_VARIANT_KEYS.length];
              const catalogH = MODEL_CATALOG[vKey].defaultHeight;
              let arr = perVariant.get(vKey);
              if (!arr) {
                arr = [];
                perVariant.set(vKey, arr);
              }
              arr.push({
                x: pt.x,
                y: pt.y,
                z: pt.z,
                rotY: pt.rotY,
                scale: (0.72 * pt.scale) / Math.max(0.2, catalogH),
                isDetail: true,
              });
            }
            for (const [vKey, pts] of perVariant.entries()) {
              this.appendToOverworldInstancedPool(vKey, pts, group, {
                isDetail: true,
                skipSSAO: true,
                useInstanceColor: false,
              });
            }
          } else {
            const catalogH = MODEL_CATALOG[t.modelKey].defaultHeight;
            const rockItems: InstancedPropItem[] = validPoints.map((pt) => ({
              x: pt.x,
              y: pt.y,
              z: pt.z,
              rotY: pt.rotY,
              scale: (0.95 * pt.scale) / Math.max(0.2, catalogH),
              isDetail: true,
            }));
            this.appendToOverworldInstancedPool(t.modelKey, rockItems, group, {
              isDetail: true,
              skipSSAO: false,
              useInstanceColor: false,
            });
          }
        });
    }
  }

  private buildOverworldGrassAndPetals(group: THREE.Group): void {
    // 6 variantes 3D d'herbes (`nature_grass_1`..`nature_grass_6`) + 5 variantes de champignons
    // réparties aléatoirement sur tous les biomes compatibles en GPU Instancing + shader vent/héros.
    let seed = 918273;
    const rand = (): number => {
      seed = (seed * 1664525 + 1013904223) >>> 0;
      return seed / 4294967296;
    };

    const variantBuckets = new Map<
      ModelKey,
      Array<{ x: number; y: number; z: number; scale: number; rotY: number; colorHex: number }>
    >();

    const MAX_TUFTS = 360;
    let totalPlaced = 0;
    for (let attempt = 0; attempt < 1500 && totalPlaced < MAX_TUFTS; attempt++) {
      let wx = 0;
      let wz = 0;
      let biome: string = 'plains';
      let groundY = 0;

      if (attempt % 3 === 0) {
        const islId = ALL_NEW_ISLANDS[attempt % ALL_NEW_ISLANDS.length];
        const isl = NEW_ISLANDS[islId];
        if (isl.biome === 'mountain' || isl.biome === 'volcanic') continue;
        const a = rand() * Math.PI * 2;
        const r = 3 + rand() * Math.max(4, isl.radius - 5);
        wx = isl.centerX + Math.cos(a) * r;
        wz = isl.centerZ + Math.sin(a) * r;
        if (!isInsideNewIsland(islId, wx, wz, 2.5)) continue;
        biome = getBiomeAtNewIsland(islId, wx, wz);
        groundY = getIslandTerrainHeightLocal(islId, wx - isl.centerX, wz - isl.centerZ);
      } else {
        wx = (rand() - 0.5) * 92;
        wz = (rand() - 0.5) * 92;
        if (!isInsideIsland(wx, wz, 2.5) || isInsideVillage(wx, wz, 1.5)) continue;
        biome = getBiomeAt(wx, wz);
        if (biome === 'frost') continue;
        groundY = getIslandTerrainHeightLocal('felingard', wx, wz);
      }

      // Ajoute aussi des grappes de champignons variés en forêt, marais et terres sauvages
      const spawnMushroom =
        (biome === 'forest' || biome === 'mystic' || biome === 'wild') && rand() < 0.16;
      const vKey = spawnMushroom
        ? MUSHROOM_VARIANT_KEYS[Math.floor(rand() * MUSHROOM_VARIANT_KEYS.length)]
        : GRASS_VARIANT_KEYS[Math.floor(rand() * GRASS_VARIANT_KEYS.length)];

      const colorHex = spawnMushroom
        ? 0xffffff
        : biome === 'forest'
          ? 0x8cc87a
          : biome === 'wild'
            ? 0x9bd682
            : biome === 'tropical'
              ? 0xb5e68c
              : biome === 'desert'
                ? 0xdcc47c
                : biome === 'mystic'
                  ? 0x92bfa4
                  : 0xa6db88;

      let list = variantBuckets.get(vKey);
      if (!list) {
        list = [];
        variantBuckets.set(vKey, list);
      }
      list.push({
        x: wx,
        y: groundY - 0.03,
        z: wz,
        scale: (spawnMushroom ? 0.65 : 0.72) + rand() * 0.58,
        rotY: rand() * Math.PI * 2,
        colorHex,
      });
      totalPlaced += 1;
    }

    for (const [vKey, pts] of variantBuckets.entries()) {
      if (pts.length === 0) continue;
      const isMushroom = vKey.startsWith('nature_mushroom_');
      const poolItems: InstancedPropItem[] = pts.map((pt) => ({
        x: pt.x,
        y: pt.y,
        z: pt.z,
        scale: pt.scale,
        rotY: pt.rotY,
        isDetail: true,
        colorHex: isMushroom ? undefined : pt.colorHex,
      }));
      this.appendToOverworldInstancedPool(vKey, poolItems, group, {
        isDetail: true,
        skipSSAO: true,
        useInstanceColor: !isMushroom,
      });
    }

    this.grassTuftMesh = null;
    this.grassTufts = [];

    const petalGeo = this.trackDisposable(new THREE.PlaneGeometry(0.16, 0.11));
    const petalMat = this.trackDisposable(
      new THREE.MeshBasicMaterial({
        color: 0xffffff,
        transparent: true,
        opacity: 0.78,
        side: THREE.DoubleSide,
        depthWrite: false,
      }),
    );
    const PETAL_COUNT = 72;
    const petalMesh = new THREE.InstancedMesh(petalGeo, petalMat, PETAL_COUNT);
    petalMesh.name = 'OverworldWindPetals';
    petalMesh.frustumCulled = false;
    petalMesh.userData.skipSSAO = true;
    const petals: WindPetalParticle[] = [];
    for (let i = 0; i < PETAL_COUNT; i++) {
      petals.push({
        x: (rand() - 0.5) * 44,
        y: 0.5 + rand() * 3.8,
        z: (rand() - 0.5) * 44,
        vx: 0,
        vy: -0.25 - rand() * 0.3,
        vz: 0,
        phase: rand() * Math.PI * 2,
        scale: 0.75 + rand() * 0.7,
      });
      const col = i % 3 === 0 ? 0xffb7d5 : i % 3 === 1 ? 0xffe484 : 0x8be06e;
      this.decorColorScratch.setHex(col);
      petalMesh.setColorAt(i, this.decorColorScratch);
    }
    if (petalMesh.instanceColor) petalMesh.instanceColor.needsUpdate = true;
    group.add(petalMesh);
    this.windPetalMesh = petalMesh;
    this.windPetals = petals;
  }

  private buildDungeon(group: THREE.Group, dungeon: DungeonDefinition): void {
    const pal = DUNGEON_PALETTE[dungeon.theme];
    const accent = getDungeonThemeAccent(dungeon.theme);
    const staticShadows: StaticShadowSpec[] = [];

    // 1. Sol dallé PBR
    const floorGeo = this.trackDisposable(new THREE.PlaneGeometry(dungeon.width, dungeon.depth));
    floorGeo.rotateX(-Math.PI / 2);
    const floorPbr = this.textures.getDungeonFloorPbrTextures(dungeon);
    const floorMat = this.trackDisposable(
      new THREE.MeshStandardMaterial({
        map: floorPbr.map,
        normalMap: floorPbr.normalMap,
        normalScale: new THREE.Vector2(1.05, 1.05),
        roughnessMap: floorPbr.roughnessMap,
        roughness: 0.95,
        metalness: 0.08,
        emissive: new THREE.Color(0xffffff),
        emissiveMap: floorPbr.emissiveMap,
        emissiveIntensity: 1.35,
      }),
    );
    this.dungeonFloorMat = floorMat;

    const floorMesh = new THREE.Mesh(floorGeo, floorMat);
    floorMesh.position.set(0, 0, 0);
    floorMesh.receiveShadow = true;
    floorMesh.castShadow = false;
    floorMesh.renderOrder = 0;
    group.add(floorMesh);
    this.staticFrozenCount += freezeStaticTree(floorMesh);

    // 2. Murs 3D PBR sculptés fusionnés en 2 draw calls (faces latérales + dessus)
    const wallPbr = this.textures.getWallPbrTextures(dungeon.theme);
    const wallTopMat = this.trackDisposable(
      new THREE.MeshStandardMaterial({
        color: pal.wallTop,
        roughness: 0.9,
        metalness: 0.05,
      }),
    );
    const wallSideBaseMat = this.trackDisposable(
      new THREE.MeshStandardMaterial({
        map: wallPbr.map,
        normalMap: wallPbr.normalMap,
        normalScale: new THREE.Vector2(0.95, 0.95),
        roughnessMap: wallPbr.roughnessMap,
        roughness: 0.92,
        metalness: 0.06,
      }),
    );
    this.dungeonWallSideMat = wallSideBaseMat;

    const southLimitZ = dungeon.depth * 0.5 - 3.5;
    const wallSideGeos: THREE.BufferGeometry[] = [];
    const wallTopGeos: THREE.BufferGeometry[] = [];
    for (const wall of dungeon.walls) {
      const w = Math.max(0.5, wall.maxX - wall.minX);
      const d = Math.max(0.5, wall.maxZ - wall.minZ);
      const cx = (wall.minX + wall.maxX) * 0.5;
      const cz = (wall.minZ + wall.maxZ) * 0.5;
      const isSouthEdge = wall.minZ >= southLimitZ;
      const h = isSouthEdge ? 1.25 : Math.min(wall.height ?? 3.2, 3.0);

      const { sideGeo, topGeo } = extractWallSideAndTopGeometries(w, h, d, cx, h * 0.5, cz, 3.0);
      wallSideGeos.push(sideGeo);
      wallTopGeos.push(topGeo);
    }

    if (wallSideGeos.length > 0) {
      const mergedSides = mergeGeometries(wallSideGeos, false);
      for (const g of wallSideGeos) g.dispose();
      if (mergedSides) {
        this.trackDisposable(mergedSides);
        const sideMesh = new THREE.Mesh(mergedSides, wallSideBaseMat);
        sideMesh.name = 'DungeonWallsSides';
        sideMesh.castShadow = true;
        sideMesh.receiveShadow = true;
        group.add(sideMesh);
        this.staticFrozenCount += freezeStaticTree(sideMesh);
      }
    }
    if (wallTopGeos.length > 0) {
      const mergedTops = mergeGeometries(wallTopGeos, false);
      for (const g of wallTopGeos) g.dispose();
      if (mergedTops) {
        this.trackDisposable(mergedTops);
        const topMesh = new THREE.Mesh(mergedTops, wallTopMat);
        topMesh.name = 'DungeonWallsTops';
        topMesh.castShadow = true;
        topMesh.receiveShadow = true;
        group.add(topMesh);
        this.staticFrozenCount += freezeStaticTree(topMesh);
      }
    }

    // 3. Colonnes 100 % 3D `.glb` + anneaux runiques émissifs batchés en `InstancedMesh`
    const pillarCount = dungeon.pillars.length;
    if (pillarCount > 0) {
      const dummy = this.decorDummy;
      const pillarParts = sharedModelRegistry.getInstancedPartBlueprints('dungeon_pillar', 4.1);
      const tintColor = new THREE.Color(accent.tintHex);

      for (let pIdx = 0; pIdx < pillarParts.length; pIdx++) {
        const part = pillarParts[pIdx];
        const mat = this.trackDisposable(part.material.clone()) as THREE.MeshStandardMaterial;
        if (mat.color) {
          mat.color.lerp(tintColor, 0.38);
        }
        const pillarInst = new THREE.InstancedMesh(part.geometry, mat, pillarCount);
        pillarInst.name = `DungeonPillars_p${pIdx}`;
        pillarInst.castShadow = true;
        pillarInst.receiveShadow = true;
        for (let i = 0; i < pillarCount; i++) {
          const pillar = dungeon.pillars[i];
          dummy.position.set(pillar.x, part.offsetY, pillar.z);
          dummy.rotation.set(0, 0, 0);
          dummy.scale.setScalar(part.scaleFactor);
          dummy.updateMatrix();
          pillarInst.setMatrixAt(i, dummy.matrix);
        }
        pillarInst.instanceMatrix.needsUpdate = true;
        pillarInst.computeBoundingSphere();
        group.add(pillarInst);
        this.staticFrozenCount += freezeStaticTree(pillarInst);
      }

      const runeCollarGeo = this.trackDisposable(new THREE.TorusGeometry(0.68, 0.06, 8, 20));
      runeCollarGeo.rotateX(Math.PI * 0.5);
      const runeCollarMat = this.trackDisposable(
        new THREE.MeshStandardMaterial({
          color: accent.secondaryHex,
          emissive: new THREE.Color(accent.primaryHex),
          emissiveIntensity: 1.35,
          roughness: 0.3,
        }),
      );
      const collarInst = new THREE.InstancedMesh(runeCollarGeo, runeCollarMat, pillarCount);
      collarInst.name = 'DungeonPillarCollars';
      collarInst.castShadow = false;
      collarInst.receiveShadow = false;
      for (let i = 0; i < pillarCount; i++) {
        const pillar = dungeon.pillars[i];
        dummy.position.set(pillar.x, 2.85, pillar.z);
        dummy.rotation.set(0, 0, 0);
        dummy.scale.setScalar(1);
        dummy.updateMatrix();
        collarInst.setMatrixAt(i, dummy.matrix);
        staticShadows.push({ x: pillar.x, y: 0, z: pillar.z, rx: 1.15, rz: 0.92 });
      }
      collarInst.instanceMatrix.needsUpdate = true;
      collarInst.computeBoundingSphere();
      group.add(collarInst);
      this.staticFrozenCount += freezeStaticTree(collarInst);
    }

    // 4. Torches 100 % 3D `.glb` batchées en `InstancedMesh` + flammes HDR animées
    const useSceneTorchLights = this.torchLightsHandler !== null;
    const torchCount = dungeon.torches.length;
    const maxFallbackLights = 6;
    const lightStep = Math.max(1, Math.ceil(torchCount / maxFallbackLights));
    const flameGeo = this.trackDisposable(new THREE.ConeGeometry(0.18, 0.52, 7));

    if (torchCount > 0) {
      const dummy = this.decorDummy;
      const torchParts = sharedModelRegistry.getInstancedPartBlueprints('dungeon_torch', 1.95);
      for (let pIdx = 0; pIdx < torchParts.length; pIdx++) {
        const part = torchParts[pIdx];
        const torchInst = new THREE.InstancedMesh(part.geometry, part.material, torchCount);
        torchInst.name = `DungeonTorches_p${pIdx}`;
        torchInst.castShadow = true;
        torchInst.receiveShadow = true;
        for (let i = 0; i < torchCount; i++) {
          const pos = dungeon.torches[i];
          dummy.position.set(pos.x, part.offsetY, pos.z);
          dummy.rotation.set(0, 0, 0);
          dummy.scale.setScalar(part.scaleFactor);
          dummy.updateMatrix();
          torchInst.setMatrixAt(i, dummy.matrix);
        }
        torchInst.instanceMatrix.needsUpdate = true;
        torchInst.computeBoundingSphere();
        group.add(torchInst);
        this.staticFrozenCount += freezeStaticTree(torchInst);
      }
      // Toutes les flammes de torches consolidées en 1 seul `InstancedMesh` (au lieu de N draw calls)
      const sharedFlameMat = this.trackDisposable(
        new THREE.MeshStandardMaterial({
          color: 0xffe082,
          emissive: new THREE.Color(dungeon.theme === 'dragon_lair' ? 0xff6224 : 0xffa63d),
          emissiveIntensity: 1.9,
          roughness: 0.25,
        }),
      );
      const flameInst = new THREE.InstancedMesh(flameGeo, sharedFlameMat, torchCount);
      flameInst.name = 'DungeonTorchFlames';
      flameInst.castShadow = false;
      flameInst.receiveShadow = false;
      flameInst.frustumCulled = false;
      flameInst.userData.skipSSAO = true;
      for (let i = 0; i < torchCount; i++) {
        const pos = dungeon.torches[i];
        dummy.position.set(pos.x, 2.02, pos.z);
        dummy.rotation.set(0, 0, 0);
        dummy.scale.setScalar(1);
        dummy.updateMatrix();
        flameInst.setMatrixAt(i, dummy.matrix);
      }
      flameInst.instanceMatrix.needsUpdate = true;
      group.add(flameInst);
      this.staticFrozenCount += freezeStaticTree(flameInst);
      this.dungeonTorchFlameMesh = flameInst;
      this.dungeonTorchFlameMat = sharedFlameMat;
    }

    dungeon.torches.forEach((pos, idx) => {
      staticShadows.push({ x: pos.x, y: 0, z: pos.z, rx: 0.52, rz: 0.38 });

      let pointLight: THREE.PointLight | undefined;
      if (
        !useSceneTorchLights &&
        idx % lightStep === 0 &&
        this.torches.filter((t) => t.light).length < maxFallbackLights
      ) {
        pointLight = new THREE.PointLight(accent.primaryHex, 14.5, 18, 2);
        pointLight.position.set(pos.x, 2.1, pos.z);
        group.add(pointLight);
      }

      this.torches.push({
        x: pos.x,
        z: pos.z,
        instanceIndex: idx,
        phase: idx * 1.37,
        light: pointLight,
        baseIntensity: 14.5,
      });
    });

    // Batch unique des ombres statiques du donjon (1 draw call)
    this.buildStaticShadowBatch(staticShadows, group, 0.48);

    // 5. Portail de sortie 3D `.glb` + Vortex GLSL spiralé
    const exit = dungeon.exitPortal;
    const exitArch = sharedModelRegistry.instantiate('dungeon_arch', {
      targetHeight: 3.9,
      tintHex: accent.tintHex,
      tintStrength: 0.16,
      castShadow: true,
      receiveShadow: true,
    });
    exitArch.root.position.set(exit.x, 0, exit.z);
    group.add(exitArch.root);
    this.staticFrozenCount += freezeStaticTree(exitArch.root);

    const vortexMat = this.trackDisposable(
      createPortalExitVortexMaterial(accent.primaryHex, accent.secondaryHex),
    );
    const vortexMesh = new THREE.Mesh(this.glowGeo, vortexMat);
    vortexMesh.position.set(exit.x, 1.65, exit.z + 0.1);
    vortexMesh.scale.set(2.45, 2.45, 1);
    vortexMesh.renderOrder = 4;
    vortexMesh.userData.skipSSAO = true;
    group.add(vortexMesh);
    this.staticFrozenCount += freezeStaticTree(vortexMesh);
    this.exitPortalVortexMat = vortexMat;

    const ringGeo = this.trackDisposable(new THREE.RingGeometry(1.45, 1.85, 32));
    ringGeo.rotateX(-Math.PI / 2);
    const ringMat = this.trackDisposable(
      new THREE.MeshBasicMaterial({
        color: new THREE.Color(accent.secondaryHex).multiplyScalar(1.35),
        transparent: true,
        opacity: 0.78,
        depthWrite: false,
        side: THREE.DoubleSide,
      }),
    );
    const exitRing = new THREE.Mesh(ringGeo, ringMat);
    exitRing.position.set(exit.x, 0.05, exit.z);
    exitRing.renderOrder = 2;
    exitRing.userData.skipSSAO = true;
    group.add(exitRing);
    this.exitPortalRing = exitRing;

    // 6. Props décoratifs 3D du donjon (tonneaux, champignons variés, etc.)
    for (const prop of dungeon.props ?? []) {
      const spec = PROP_BASE_SIZES[prop.kind] ?? PROP_BASE_SIZES.barrel;
      const modelKey = resolvePropInstancedModelKey(prop.kind, Math.floor(prop.x * 13 + prop.z * 7)) ?? 'nature_barrel';
      const inst = sharedModelRegistry.instantiate(modelKey, {
        targetHeight: spec.h * prop.scale,
        castShadow: MODEL_CATALOG[modelKey].castShadow ?? true,
        receiveShadow: true,
      });
      const rotY = (prop.x * 1.7 + prop.z * 2.3) % (Math.PI * 2);
      inst.root.position.set(prop.x, 0, prop.z);
      inst.root.rotation.y = rotY;
      group.add(inst.root);
      this.interactiveProps.set(prop.id, {
        object: inst.root,
        baseX: prop.x,
        baseY: 0,
        baseZ: prop.z,
        baseRotY: rotY,
        baseRotZ: 0,
        baseScale: 1,
        shakeTimer: 0,
        hitDirX: 1,
        hitDirZ: 0,
        amplitude: 0.16,
      });
    }

    // 7. Mise en scène spéciale de la Salle du Trône du Roi Rat-Spectre :
    //    Trône gothique + 3 variantes de fromages décoratives + grappes de champignons de grotte
    if (dungeon.id === 'dungeon_ghost_cave') {
      const throneInst = sharedModelRegistry.instantiate('prop_gothic_throne', {
        targetHeight: 4.1,
        emissiveHex: 0x6b21a8,
        emissiveIntensity: 0.24,
        castShadow: true,
        receiveShadow: true,
      });
      throneInst.root.name = 'RatKingGothicThrone';
      throneInst.root.position.set(0, 0, -20.6);
      throneInst.root.rotation.y = 0; // Orienté vers le sud (+Z) face au joueur
      group.add(throneInst.root);
      this.staticFrozenCount += freezeStaticTree(throneInst.root);

      // Halo runique violet sous le Trône gothique
      const throneHaloGeo = this.trackDisposable(new THREE.RingGeometry(1.7, 2.5, 32));
      throneHaloGeo.rotateX(-Math.PI * 0.5);
      const throneHaloMat = this.trackDisposable(
        new THREE.MeshBasicMaterial({
          color: 0xa855f7,
          transparent: true,
          opacity: 0.42,
          depthWrite: false,
          side: THREE.DoubleSide,
        }),
      );
      const throneHalo = new THREE.Mesh(throneHaloGeo, throneHaloMat);
      throneHalo.position.set(0, 0.04, -20.6);
      throneHalo.userData.skipSSAO = true;
      group.add(throneHalo);
      this.staticFrozenCount += freezeStaticTree(throneHalo);

      // 3 variantes de fromages 3D (entier, entamé, tranche) en offrandes royales autour du trône — batchées en InstancedMesh
      const cheesePlacements: Array<{ key: ModelKey; x: number; z: number; h: number; rotY: number }> = [
        { key: 'prop_cheese_1', x: -2.4, z: -20.2, h: 0.78, rotY: 0.4 },
        { key: 'prop_cheese_2', x: 2.5, z: -20.0, h: 0.66, rotY: -0.6 },
        { key: 'prop_cheese_3', x: -1.8, z: -18.8, h: 0.54, rotY: 1.2 },
        { key: 'prop_cheese_1', x: 3.6, z: -18.6, h: 0.68, rotY: 2.1 },
        { key: 'prop_cheese_2', x: -3.9, z: -19.0, h: 0.62, rotY: -1.3 },
        { key: 'prop_cheese_3', x: 1.7, z: -18.5, h: 0.52, rotY: 0.8 },
        { key: 'prop_cheese_1', x: -10.5, z: -16.8, h: 0.72, rotY: 0.2 },
        { key: 'prop_cheese_2', x: 10.6, z: -16.6, h: 0.64, rotY: 1.8 },
      ];
      const dummy = this.decorDummy;
      const cheesesByKey = new Map<ModelKey, Array<{ x: number; z: number; h: number; rotY: number }>>();
      for (let i = 0; i < cheesePlacements.length; i++) {
        const cp = cheesePlacements[i];
        let bucket = cheesesByKey.get(cp.key);
        if (!bucket) {
          bucket = [];
          cheesesByKey.set(cp.key, bucket);
        }
        bucket.push(cp);
      }
      for (const [cKey, bucket] of cheesesByKey) {
        const parts = sharedModelRegistry.getInstancedPartBlueprints(cKey, 1.0);
        for (let pIdx = 0; pIdx < parts.length; pIdx++) {
          const part = parts[pIdx];
          const mat = this.trackDisposable(part.material.clone()) as THREE.MeshStandardMaterial;
          if (mat.emissive) {
            mat.emissive.setHex(0xf5c542);
            mat.emissiveIntensity = 0.08;
          }
          const inst = new THREE.InstancedMesh(part.geometry, mat, bucket.length);
          inst.name = `RatKingRoomCheese_${cKey}_p${pIdx}`;
          inst.castShadow = true;
          inst.receiveShadow = true;
          for (let i = 0; i < bucket.length; i++) {
            const cp = bucket[i];
            dummy.position.set(cp.x, part.offsetY * cp.h, cp.z);
            dummy.rotation.set(0, cp.rotY, 0);
            dummy.scale.setScalar(part.scaleFactor * cp.h);
            dummy.updateMatrix();
            inst.setMatrixAt(i, dummy.matrix);
          }
          inst.instanceMatrix.needsUpdate = true;
          inst.computeBoundingSphere();
          group.add(inst);
          this.staticFrozenCount += freezeStaticTree(inst);
        }
      }

      // Champignons bioluminescents variés dans les coins humides de la Grotte Fantôme — batchés en InstancedMesh
      const caveMushrooms: Array<{ x: number; z: number; scale: number; variant: number }> = [
        { x: -14.2, z: 19.2, scale: 0.95, variant: 0 },
        { x: 14.2, z: 18.8, scale: 1.05, variant: 2 },
        { x: -9.6, z: -6.2, scale: 0.85, variant: 4 },
        { x: 9.6, z: 2.8, scale: 0.9, variant: 1 },
        { x: -14.4, z: -22.2, scale: 1.1, variant: 3 },
        { x: 14.4, z: -22.0, scale: 1.0, variant: 4 },
      ];
      const mushroomsByKey = new Map<ModelKey, Array<{ x: number; z: number; scale: number }>>();
      for (let i = 0; i < caveMushrooms.length; i++) {
        const cm = caveMushrooms[i];
        const mKey = MUSHROOM_VARIANT_KEYS[cm.variant % MUSHROOM_VARIANT_KEYS.length];
        let bucket = mushroomsByKey.get(mKey);
        if (!bucket) {
          bucket = [];
          mushroomsByKey.set(mKey, bucket);
        }
        bucket.push(cm);
      }
      for (const [mKey, bucket] of mushroomsByKey) {
        const parts = sharedModelRegistry.getInstancedPartBlueprints(mKey, 0.78);
        for (let pIdx = 0; pIdx < parts.length; pIdx++) {
          const part = parts[pIdx];
          const mat = this.trackDisposable(part.material.clone()) as THREE.MeshStandardMaterial;
          if (mat.emissive) {
            mat.emissive.setHex(0x62f0ff);
            mat.emissiveIntensity = 0.22;
          }
          const inst = new THREE.InstancedMesh(part.geometry, mat, bucket.length);
          inst.name = `CaveMushrooms_${mKey}_p${pIdx}`;
          inst.castShadow = true;
          inst.receiveShadow = true;
          for (let i = 0; i < bucket.length; i++) {
            const cm = bucket[i];
            dummy.position.set(cm.x, part.offsetY * cm.scale, cm.z);
            dummy.rotation.set(0, cm.x * 0.7 + cm.z * 0.4, 0);
            dummy.scale.setScalar(part.scaleFactor * cm.scale);
            dummy.updateMatrix();
            inst.setMatrixAt(i, dummy.matrix);
          }
          inst.instanceMatrix.needsUpdate = true;
          inst.computeBoundingSphere();
          group.add(inst);
          this.staticFrozenCount += freezeStaticTree(inst);
        }
      }
    }
  }

  private syncChests(chests: ChestInstance[], group: THREE.Group): void {
    const activeIds = this.seenChestIds;
    activeIds.clear();
    let lightsChanged = false;

    for (let i = 0; i < chests.length; i++) {
      const c = chests[i];
      activeIds.add(c.id);
      const stateKey: 'closed' | 'opening' | 'open' | 'locked' = c.opened
        ? 'open'
        : c.opening
          ? 'opening'
          : c.locked
            ? 'locked'
            : 'closed';

      const existing = this.chests.get(c.id);
      if (existing) {
        const groundY = this.currentZoneId === 'overworld' ? sampleOverworldGroundY(c.x, c.z) : 0;
        existing.x = c.x;
        existing.z = c.z;
        existing.baseY = groundY;
        existing.root.position.x = c.x;
        existing.root.position.z = c.z;
        existing.shadow.position.set(c.x, groundY + 0.026, c.z);

        if (stateKey === 'opening') {
          existing.stateKey = 'opening';
          existing.openAnimProgress = Math.max(0, Math.min(1, c.openingProgress ?? 0));
        } else if (existing.stateKey !== stateKey) {
          const wasClosed = existing.stateKey === 'closed' || existing.stateKey === 'locked';
          existing.stateKey = stateKey;
          existing.openAnimProgress = wasClosed && stateKey === 'open' ? 0.001 : 1;
          if (c.tier === 'golden' || c.tier === 'epic') {
            lightsChanged = true;
          }
        }
        continue;
      }

      const groundY = this.currentZoneId === 'overworld' ? sampleOverworldGroundY(c.x, c.z) : 0;
      const height = c.tier === 'golden' ? 1.48 : c.tier === 'epic' ? 1.36 : 1.24;
      const chestKey: ModelKey =
        c.tier === 'golden' ? 'dungeon_chest_new_gold' : 'dungeon_chest_new';
      const glowHex = c.tier === 'golden' ? 0xffcc42 : c.tier === 'epic' ? 0xb366ff : undefined;

      const chestRoot = new THREE.Group();
      chestRoot.name = `Chest3D_${c.id}`;
      chestRoot.position.set(c.x, groundY, c.z);

      const inst = sharedModelRegistry.instantiate(chestKey, {
        targetHeight: height,
        tintHex: c.tier === 'epic' ? 0x9b5de5 : c.tier === 'rare' ? 0x3b82f6 : undefined,
        tintStrength: c.tier === 'epic' ? 0.42 : c.tier === 'rare' ? 0.28 : 0,
        emissiveHex: glowHex,
        emissiveIntensity: stateKey === 'closed' && glowHex ? 0.35 : 0,
        castShadow: true,
        receiveShadow: true,
      });

      // Localise le nœud charnière `chest_lid` pour l'animation fluide du couvercle
      let lidNode: THREE.Object3D | null = null;
      inst.root.traverse((obj) => {
        if (!lidNode && obj.name.toLowerCase().includes('lid')) {
          lidNode = obj;
        }
      });
      const lidBaseRotX = lidNode ? (lidNode as THREE.Object3D).rotation.x : 0;
      if (lidNode && stateKey === 'open') {
        (lidNode as THREE.Object3D).rotation.x = lidBaseRotX - 1.42;
      }

      // Lueur dorée intérieure révélée à l'ouverture
      const innerGlowMat = this.trackDisposable(
        new THREE.MeshBasicMaterial({
          color: c.tier === 'epic' ? 0xd8b4fe : 0xffe484,
          transparent: true,
          opacity: stateKey === 'open' ? 0.45 : 0,
          blending: THREE.AdditiveBlending,
          depthWrite: false,
        }),
      );
      const innerGlowMesh = new THREE.Mesh(
        this.trackDisposable(new THREE.SphereGeometry(height * 0.32, 10, 8)),
        innerGlowMat,
      );
      innerGlowMesh.position.set(0, height * 0.48, 0);
      innerGlowMesh.visible = stateKey === 'open' || stateKey === 'opening';
      innerGlowMesh.userData.skipSSAO = true;

      chestRoot.add(inst.root, innerGlowMesh);

      const shadow = this.createShadowMesh(c.x, c.z, height * 0.65, height * 0.48, {
        y: groundY,
        opacity: 0.4,
      });
      group.add(chestRoot, shadow);

      this.chests.set(c.id, {
        id: c.id,
        tier: c.tier,
        x: c.x,
        z: c.z,
        root: chestRoot,
        modelRoot: inst.root,
        lidNode,
        lidBaseRotX,
        innerGlowMesh,
        innerGlowMat,
        glowMaterials: collectStandardMaterials(inst.root),
        shadow,
        stateKey,
        openAnimProgress: stateKey === 'opening' ? (c.openingProgress ?? 0) : 1,
        baseY: groundY,
        phase: c.x * 0.5 + c.z * 0.3,
      });

      if (stateKey === 'closed' && (c.tier === 'golden' || c.tier === 'epic')) {
        lightsChanged = true;
      }
    }

    for (const [id, vis] of this.chests.entries()) {
      if (!activeIds.has(id)) {
        group.remove(vis.root);
        group.remove(vis.shadow);
        this.chests.delete(id);
        lightsChanged = true;
      }
    }
    if (lightsChanged && this.activeDungeon) {
      this.publishZoneLights();
    }
  }

  private syncHealingCrystals(state: GameState): void {
    if (!this.zoneGroup) return;
    const activeIds = this.seenCrystalIds;
    activeIds.clear();
    let lightsChanged = false;

    for (let i = 0; i < state.healingCrystals.length; i++) {
      const crystal = state.healingCrystals[i];
      activeIds.add(crystal.id);
      const existing = this.crystals.get(crystal.id);
      if (existing) {
        if (existing.used !== crystal.used) {
          existing.used = crystal.used;
          for (const mat of existing.materials) {
            mat.emissive.setHex(crystal.used ? 0x000000 : 0x3ef59c);
            mat.emissiveIntensity = crystal.used ? 0 : 1.35;
            mat.color.setHex(crystal.used ? 0x5b6b66 : 0x5af5be);
            mat.needsUpdate = true;
          }
          lightsChanged = true;
        }
        continue;
      }

      const inst = sharedModelRegistry.instantiate('dungeon_crystal', {
        targetHeight: 2.1,
        tintHex: crystal.used ? 0x5b6b66 : 0x42f5b3,
        tintStrength: crystal.used ? 0.6 : 0.22,
        emissiveHex: crystal.used ? 0x000000 : 0x3ef59c,
        emissiveIntensity: crystal.used ? 0 : 1.2,
        castShadow: true,
        receiveShadow: true,
      });
      inst.root.position.set(crystal.x, 0.15, crystal.z);
      const shadow = this.createShadowMesh(crystal.x, crystal.z, 0.85, 0.65, { opacity: 0.4 });
      this.zoneGroup.add(inst.root, shadow);

      this.crystals.set(crystal.id, {
        id: crystal.id,
        x: crystal.x,
        z: crystal.z,
        root: inst.root,
        materials: collectStandardMaterials(inst.root),
        shadow,
        used: crystal.used,
        phase: crystal.x * 0.4,
        shakeTimer: 0,
      });
      if (!crystal.used) {
        lightsChanged = true;
      }
    }

    for (const [id, vis] of this.crystals.entries()) {
      if (!activeIds.has(id)) {
        this.zoneGroup.remove(vis.root);
        this.zoneGroup.remove(vis.shadow);
        this.crystals.delete(id);
        lightsChanged = true;
      }
    }
    if (lightsChanged && this.activeDungeon) {
      this.publishZoneLights();
    }
  }

  public processEvents(events: readonly GameEvent[]): void {
    for (let i = 0; i < events.length; i++) {
      const ev = events[i];
      if (ev.type === 'decor_hit' && ev.propId) {
        const ang = ev.angle ?? 0;
        const propVis = this.interactiveProps.get(ev.propId);
        if (propVis) {
          propVis.shakeTimer = 0.34;
          propVis.hitDirX = Math.cos(ang);
          propVis.hitDirZ = Math.sin(ang);
          this.shakingProps.add(propVis);
        }
        const crystalVis = this.crystals.get(ev.propId);
        if (crystalVis) {
          crystalVis.shakeTimer = 0.34;
        }
      }
    }
  }

  public update(
    state: GameState,
    dt: number,
    weather?: WeatherSnapshot | null,
    fogNear = 120,
    fogFar = 295,
  ): void {
    const safeDt = Math.min(Math.max(dt, 0), 0.05);
    this.animTime += safeDt;

    if (this.currentZoneId !== state.zoneId) {
      this.loadZone(state.zoneId, state);
    }
    if (!this.zoneGroup) return;

    this.syncChests(state.chests, this.zoneGroup);
    this.syncHealingCrystals(state);

    // Chunk streaming dynamique + construction progressive + rafraîchissement `.glb` en place (time-slicing)
    if (state.zoneId === 'overworld') {
      const focusX = state.ship.mode === 'sailing' ? state.ship.position.x : state.player.x;
      const focusZ = state.ship.mode === 'sailing' ? state.ship.position.z : state.player.z;
      if (this.pendingChunkTasks.length > 0 || this.pendingModelRefreshTasks.length > 0) {
        this.processPendingChunkTasks(focusX, focusZ, PROGRESSIVE_CHUNK_BUDGET_MS);
      }
      this.updateChunkStreaming(focusX, focusZ);
    }

    // Synchronise la position du héros et son attaque avec le shader GPU de végétation (herbes/fleurs/champignons)
    SHARED_HERO_BEND_UNIFORMS.uHeroPos.value.set(
      state.player.x,
      state.player.elevationY ?? 0,
      state.player.z,
    );
    SHARED_HERO_BEND_UNIFORMS.uHeroAttackPulse.value =
      state.player.attackAnimTimer > 0 ? Math.min(1, state.player.attackAnimTimer * 4.5) : 0;

    // 1. Océan GLSL réaliste
    if (this.waterShaderMat) {
      const p = this.waterUpdatePayload;
      p.time = weather ? weather.oceanTime : this.animTime;
      p.fogNear = fogNear;
      p.fogFar = fogFar;

      if (weather) {
        p.sunDirection = weather.sunDirection;
        p.sunColor = weather.sunColor;
        p.ambientColor = weather.ambientColor;
        p.skyReflectColor = weather.skyReflectColor;
        p.horizonReflectColor = weather.horizonReflectColor;
        p.shallowColor = weather.waterShallowColor;
        p.midColor = weather.waterMidColor;
        p.deepColor = weather.waterDeepColor;
        p.foamColor = weather.waterFoamColor;
        p.fogColor = weather.fogColor;
        p.waveAmplitude = weather.waveAmplitude;
        p.waveChoppiness = weather.waveChoppiness;
        p.stormIntensity = weather.stormIntensity;
        p.windDirX = weather.windDirX;
        p.windDirZ = weather.windDirZ;
        p.windIntensity = weather.windIntensity;
        p.sunGlintIntensity = weather.sunGlintIntensity;
        p.causticsIntensity = weather.causticsIntensity;
        p.sunsetFactor = weather.sunsetFactor;
        p.nightFactor = weather.nightFactor;
        p.lightningFlash = weather.lightningFlash;
      }

      const ship = state.ship;
      const isActivelyMoving = ship.mode === 'sailing' || ship.mode === 'docking';
      p.shipActive = state.zoneId === 'overworld';
      p.shipX = ship.position.x;
      p.shipZ = ship.position.z;
      p.shipHeading = ship.angle;
      p.shipSignedSpeedRatio = isActivelyMoving
        ? ship.speed >= 0
          ? Math.min(1, ship.speed / 13.5)
          : -Math.min(1, Math.abs(ship.speed) / 4.2)
        : 0;
      p.shipAbsSpeedRatio = isActivelyMoving
        ? Math.min(1, Math.max(Math.abs(ship.speed) / 13.5, ship.wakeIntensity * 0.85))
        : 0;
      p.shipTurnRate = isActivelyMoving
        ? Math.max(-1, Math.min(1, ship.angularVelocity * 0.65))
        : 0;

      updateWaterMaterial(this.waterShaderMat, p);
    }

    if (this.lavaPoolMat) {
      this.lavaPoolMat.emissiveIntensity = 1.35 + Math.sin(this.animTime * 2.8) * 0.25;
    }

    if (this.seaLabelMats.length > 0) {
      const labelDim = weather
        ? Math.max(0.28, 0.82 - weather.fogIntensity * 0.38 - weather.nightFactor * 0.25)
        : 0.82;
      for (const mat of this.seaLabelMats) {
        mat.opacity = labelDim;
      }
    }

    // 2. Uniforms de vent GLSL
    const windPower = weather ? weather.windIntensity : 0.2;
    SHARED_PROP_WIND_UNIFORMS.uGlobalWindTime.value = this.animTime;
    SHARED_PROP_WIND_UNIFORMS.uGlobalWindPower.value = windPower;
    SHARED_PROP_WIND_UNIFORMS.uGlobalWindDirX.value = weather ? weather.windDirX : 0.85;

    // 2b. Lampadaires 3D instanciés synchronisés nuit/météo (1 seul matériau partagé)
    const lampBoost = weather ? weather.lanternBoost : 0;
    const lampsLit = lampBoost > 0.08;
    if (this.sharedLampBulbMat) {
      if (lampsLit) {
        const flick = 0.92 + Math.sin(this.animTime * 7.4) * 0.08;
        this.sharedLampBulbMat.emissiveIntensity = lampBoost * 2.1 * flick;
      } else {
        this.sharedLampBulbMat.emissiveIntensity = 0.05;
      }
    }
    for (const lamp of this.lampposts) {
      lamp.lit = lampsLit;
      if (lampsLit) {
        const flick = 0.92 + Math.sin(this.animTime * 7.4 + lamp.phase) * 0.08;
        lamp.bulbMat.emissiveIntensity = lampBoost * 2.1 * flick;
      } else {
        lamp.bulbMat.emissiveIntensity = 0.05;
      }
    }

    // 2c. Feux de camp 3D vacillants (1 seul InstancedMesh GPU)
    if (this.bonfireFlameMesh && this.bonfires.length > 0) {
      const dummy = this.decorDummy;
      for (let i = 0; i < this.bonfires.length; i++) {
        const bf = this.bonfires[i];
        const flick = 0.9 + Math.sin(this.animTime * 13.0 + bf.phase) * 0.14;
        const xz = bf.scale * (1 + (flick - 1) * 0.5);
        dummy.position.set(bf.x, bf.y + 0.58 * bf.scale, bf.z);
        dummy.rotation.set(0, 0, 0);
        dummy.scale.set(xz, bf.scale * flick, xz);
        dummy.updateMatrix();
        this.bonfireFlameMesh.setMatrixAt(bf.instanceIndex, dummy.matrix);
      }
      this.bonfireFlameMesh.instanceMatrix.needsUpdate = true;
      if (this.bonfireFlameMat) {
        this.bonfireFlameMat.emissiveIntensity = 1.65 + Math.sin(this.animTime * 15) * 0.35;
      }
    }

    // 2d. Bâtiments 3D vivants (foyer forge, auberge, panneau de quêtes)
    let hasAvailableQuest = false;
    for (const qKey in state.quests) {
      if (state.quests[qKey as keyof typeof state.quests]?.status === 'available') {
        hasAvailableQuest = true;
        break;
      }
    }
    for (const b of this.buildings) {
      if (b.kind === 'forge') {
        const fire = 0.14 + Math.sin(this.animTime * 9.5 + b.phase) * 0.06 + lampBoost * 0.18;
        for (const m of b.emissiveMaterials) m.emissiveIntensity = fire;
      } else if (b.kind === 'inn') {
        const glow = 0.05 + lampBoost * 0.24;
        for (const m of b.emissiveMaterials) m.emissiveIntensity = glow;
      } else if (b.kind === 'quest_board') {
        const windAmp = weather ? 0.04 + weather.windIntensity * 0.09 : 0.06;
        if (b.posters) {
          for (let pi = 0; pi < b.posters.length; pi++) {
            const poster = b.posters[pi];
            const baseZ = (poster.userData.baseRotZ as number | undefined) ?? 0;
            const ph = (poster.userData.phase as number | undefined) ?? pi;
            poster.rotation.z = baseZ + Math.sin(this.animTime * 2.8 + ph) * windAmp;
            poster.rotation.x = Math.sin(this.animTime * 4.1 + ph * 1.4) * (windAmp * 0.65);
          }
        }
        if (b.beacon) {
          b.beacon.visible = hasAvailableQuest;
          if (hasAvailableQuest) {
            b.beacon.position.y = 3.55 + Math.sin(this.animTime * 4.2) * 0.14;
            b.beacon.rotation.y = this.animTime * 1.9;
          }
        }
        for (const m of b.emissiveMaterials) {
          m.emissiveIntensity = hasAvailableQuest ? 0.28 + Math.sin(this.animTime * 4.2) * 0.12 : 0.05;
        }
      }
    }

    // 3. PNJ 3D vivants (AnimationMixer + rotation douce vers le héros + posture vivante propre au personnage)
    const activeFocusedX = state.ship.mode === 'sailing' ? state.ship.position.x : state.player.x;
    const activeFocusedZ = state.ship.mode === 'sailing' ? state.ship.position.z : state.player.z;
    const activeDialogueSpeaker = state.dialogue.active
      ? state.dialogue.lines[state.dialogue.currentIndex]?.portraitId
      : null;
    for (const npc of this.npcs) {
      const fdx = activeFocusedX - npc.x;
      const fdz = activeFocusedZ - npc.z;
      if (state.zoneId === 'overworld' && !state.dialogue.active && fdx * fdx + fdz * fdz > 4225) {
        npc.root.visible = false;
        continue;
      }
      npc.root.visible = true;
      npc.mixer?.update(safeDt);
      const dx = state.player.x - npc.x;
      const dz = state.player.z - npc.z;
      const distNpc = Math.hypot(dx, dz);
      const isTalking = activeDialogueSpeaker === npc.id;
      const isGreeting = !isTalking && distNpc < 6.0;
      const isMainMai = npc.id === 'mayor_moustache';
      npc.state = isTalking ? 'talk' : isGreeting ? 'greet' : 'idle';

      const playerBearingYaw = Math.atan2(dx, dz);
      const targetYaw = isTalking || isGreeting ? playerBearingYaw : npc.baseRotY;
      let diff = targetYaw - npc.root.rotation.y;
      while (diff > Math.PI) diff -= Math.PI * 2;
      while (diff < -Math.PI) diff += Math.PI * 2;
      npc.root.rotation.y += diff * Math.min(1, safeDt * (isMainMai ? 4.8 : 6.5));

      let localLookYaw = playerBearingYaw - npc.root.rotation.y;
      while (localLookYaw > Math.PI) localLookYaw -= Math.PI * 2;
      while (localLookYaw < -Math.PI) localLookYaw += Math.PI * 2;

      if (isMainMai && npc.maiRig) {
        // Animation biomécanique hyper réaliste sur 16 os (contrapposto, cage thoracique, suivi tête/cou, bras/éventail, queue de cheval & ruban)
        npc.root.position.y = npc.baseY;
        npc.modelRoot.scale.set(1, 1, 1);
        npc.modelRoot.rotation.set(0, 0, 0);
        updateMaiRealisticRig(
          npc.maiRig,
          npc.state,
          this.animTime,
          npc.phase,
          distNpc < 11.0 ? localLookYaw : 0,
        );
      } else if (npc.state === 'talk') {
        const talkBob = Math.abs(Math.sin(this.animTime * 10.0 + npc.phase));
        const sway = Math.sin(this.animTime * 5.0 + npc.phase);
        npc.root.position.y = npc.baseY + talkBob * (isMainMai ? 0.14 : 0.12);
        npc.modelRoot.scale.set(1 + talkBob * 0.035, 0.98 + talkBob * 0.055, 1 + talkBob * 0.035);
        npc.modelRoot.rotation.z = sway * (isMainMai ? 0.055 : 0.03);
        npc.modelRoot.rotation.x = Math.sin(this.animTime * 10.0 + npc.phase) * 0.04;
      } else if (npc.state === 'greet') {
        const wave = Math.sin(this.animTime * 5.2 + npc.phase);
        npc.root.position.y = npc.baseY + Math.abs(wave) * (isMainMai ? 0.085 : 0.06);
        npc.modelRoot.scale.set(
          1 - Math.abs(wave) * 0.02,
          1 + Math.abs(wave) * 0.045,
          1 - Math.abs(wave) * 0.02,
        );
        // Salutation gracieuse / garde martiale accueillante à l'approche du joueur
        npc.modelRoot.rotation.z = wave * (isMainMai ? 0.06 : 0.03);
        npc.modelRoot.rotation.x = isMainMai ? 0.05 + Math.abs(wave) * 0.04 : 0;
      } else if (isMainMai) {
        const cadence = this.animTime * 3.6 + npc.phase;
        const breath = Math.sin(cadence) * 0.022;
        const hipSway = Math.sin(cadence * 0.5) * 0.028;
        const poisePitch = Math.cos(cadence) * 0.015;
        npc.root.position.y = npc.baseY;
        npc.modelRoot.scale.set(1 - breath * 0.35, 1 + breath, 1 - breath * 0.35);
        npc.modelRoot.rotation.z = hipSway;
        npc.modelRoot.rotation.x = poisePitch;
      } else {
        const breath = Math.sin(this.animTime * 2.8 + npc.phase) * 0.02;
        npc.root.position.y = npc.baseY;
        npc.modelRoot.scale.set(1 - breath * 0.5, 1 + breath, 1 - breath * 0.5);
        npc.modelRoot.rotation.z = 0;
        npc.modelRoot.rotation.x = 0;
      }
    }

    // 4. Portails 3D des 6 donjons (masque les sceaux/badges sur les îles hors-écran > 68 u)
    for (const portal of this.portals) {
      const pdx = portal.root.position.x - activeFocusedX;
      const pdz = portal.root.position.z - activeFocusedZ;
      if (state.zoneId === 'overworld' && pdx * pdx + pdz * pdz > 4624) {
        portal.root.visible = false;
        continue;
      }
      portal.root.visible = true;
      const shouldBeSealed = portal.requiresRunicKey && !state.player.hasRunicKey;
      if (portal.sealed !== shouldBeSealed) {
        portal.sealed = shouldBeSealed;
        const nextTex = createPortalBadgeTexture(portal.levelLabel, portal.theme, shouldBeSealed);
        if (nextTex) {
          this.trackDisposable(nextTex);
          portal.badgeMat.map = nextTex;
          portal.badgeMat.needsUpdate = true;
        }
      }
      if (portal.sealMat.uniforms.uTime) {
        portal.sealMat.uniforms.uTime.value = this.animTime;
      }
      if (portal.sealMat.uniforms.uSealed) {
        portal.sealMat.uniforms.uSealed.value = shouldBeSealed ? 1.0 : 0.0;
      }
      if (portal.barrierRing) {
        portal.barrierRing.visible = shouldBeSealed;
        if (shouldBeSealed) {
          portal.barrierRing.rotation.y = this.animTime * 0.7;
          const pulse = 1 + Math.sin(this.animTime * 4) * 0.05;
          portal.barrierRing.scale.set(pulse, 1, pulse);
        }
      }
    }

    // 5. Torches 3D de donjon (flammes consolidées en 1 seul InstancedMesh)
    if (this.torches.length > 0) {
      const flameInst = this.dungeonTorchFlameMesh;
      const dummy = this.decorDummy;
      for (let i = 0; i < this.torches.length; i++) {
        const torch = this.torches[i];
        const flicker = 0.92 + Math.sin(this.animTime * 15 + torch.phase) * 0.14;
        if (flameInst) {
          dummy.position.set(torch.x, 2.02, torch.z);
          dummy.rotation.set(0, 0, 0);
          dummy.scale.set(0.95 + (flicker - 1) * 0.4, flicker, 0.95 + (flicker - 1) * 0.4);
          dummy.updateMatrix();
          flameInst.setMatrixAt(torch.instanceIndex, dummy.matrix);
        }
        if (torch.light) {
          torch.light.intensity =
            torch.baseIntensity * (0.88 + Math.sin(this.animTime * 15 + torch.phase) * 0.14);
        }
      }
      if (flameInst) {
        flameInst.instanceMatrix.needsUpdate = true;
      }
      if (this.dungeonTorchFlameMat) {
        this.dungeonTorchFlameMat.emissiveIntensity = 1.75 + Math.sin(this.animTime * 17) * 0.35;
      }
    }

    // 6. Portail de sortie de donjon
    if (this.exitPortalRing) {
      this.exitPortalRing.rotation.y = this.animTime * 1.2;
    }
    if (this.exitPortalVortexMat) {
      if (this.exitPortalVortexMat.uniforms.uTime) {
        this.exitPortalVortexMat.uniforms.uTime.value = this.animTime;
      }
      if (this.exitPortalVortexMat.uniforms.uFrameNorm) {
        this.exitPortalVortexMat.uniforms.uFrameNorm.value = (this.animTime * 0.5) % 1;
      }
    }

    // 6b. Secousse des props interactifs 3D (uniquement les props actifs en vibration — Object3D & InstancedMesh)
    if (this.shakingProps.size > 0) {
      const dummy = this.decorDummy;
      for (const propVis of this.shakingProps) {
        let vib = 0;
        if (propVis.shakeTimer > 0) {
          propVis.shakeTimer = Math.max(0, propVis.shakeTimer - safeDt);
          const elapsed = 0.34 - propVis.shakeTimer;
          vib = Math.sin(elapsed * 44) * Math.exp(-elapsed * 8.5);
        } else {
          this.shakingProps.delete(propVis);
        }

        if (propVis.instancedMesh && propVis.instanceIndex !== undefined) {
          dummy.position.set(
            propVis.baseX + vib * propVis.hitDirX * 0.08,
            propVis.baseY,
            propVis.baseZ,
          );
          dummy.rotation.set(0, propVis.baseRotY, propVis.baseRotZ + vib * propVis.amplitude);
          dummy.scale.setScalar(propVis.baseScale);
          dummy.updateMatrix();
          propVis.instancedMesh.setMatrixAt(propVis.instanceIndex, dummy.matrix);
          propVis.instancedMesh.instanceMatrix.needsUpdate = true;
        } else if (propVis.object) {
          propVis.object.rotation.z = propVis.baseRotZ + vib * propVis.amplitude;
          propVis.object.position.x = propVis.baseX + vib * propVis.hitDirX * 0.08;
        }
      }
    }

    // 6c. Touffes d'herbe 3D flexibles
    if (safeDt > 0 && this.grassTuftMesh && this.grassTufts.length > 0 && state.zoneId === 'overworld') {
      const windX = weather ? weather.windDirX : 0.85;
      const windStr = weather ? weather.windIntensity : 0.2;
      const lerpAlpha = Math.min(1, safeDt * 12);
      const swayFreq = 1.8 + windStr * 2.2;
      const swayAmp = (0.08 + windStr * 0.16) * windX;
      for (let i = 0; i < this.grassTufts.length; i++) {
        const gt = this.grassTufts[i];
        const dx = gt.x - state.player.x;
        const dz = gt.z - state.player.z;
        const dSq = dx * dx + dz * dz;
        let tBendX = 0;
        let tBendZ = 0;
        if (dSq < 1.65 * 1.65 && dSq > 1e-6) {
          const d = Math.sqrt(dSq);
          const push = (1 - d / 1.65) * 0.62;
          tBendX = (dz / d) * push;
          tBendZ = -(dx / d) * push;
        }
        gt.bendX += (tBendX - gt.bendX) * lerpAlpha;
        gt.bendZ += (tBendZ - gt.bendZ) * lerpAlpha;
        const sway = Math.sin(this.animTime * swayFreq + gt.phase) * swayAmp;
        this.decorDummy.position.set(gt.x, gt.y, gt.z);
        this.decorDummy.rotation.set(gt.bendX, gt.rotY, gt.bendZ + sway);
        this.decorDummy.scale.setScalar(gt.scale);
        this.decorDummy.updateMatrix();
        this.grassTuftMesh.setMatrixAt(i, this.decorDummy.matrix);
      }
      this.grassTuftMesh.instanceMatrix.needsUpdate = true;
    }

    // 6d. Pétales & feuilles emportés par le vent
    if (safeDt > 0 && this.windPetalMesh && this.windPetals.length > 0 && state.zoneId === 'overworld') {
      const wx = weather ? weather.windDirX : 0.85;
      const wz = weather ? weather.windDirZ : 0.35;
      const wInt = weather ? weather.windIntensity : 0.22;
      const windSpeed = 1.4 + wInt * 5.2;
      const focusX = state.ship.mode === 'sailing' ? state.ship.position.x : state.player.x;
      const focusZ = state.ship.mode === 'sailing' ? state.ship.position.z : state.player.z;

      for (let i = 0; i < this.windPetals.length; i++) {
        const pt = this.windPetals[i];
        pt.phase += safeDt * (2.5 + wInt * 3.0);
        pt.x += (wx * windSpeed + Math.sin(pt.phase) * 0.6) * safeDt;
        pt.z += (wz * windSpeed + Math.cos(pt.phase * 0.8) * 0.5) * safeDt;
        pt.y += pt.vy * safeDt;

        if (pt.y < 0.08 || Math.abs(pt.x - focusX) > 26 || Math.abs(pt.z - focusZ) > 26) {
          pt.x = focusX + ((i * 73) % 44) - 22;
          pt.z = focusZ + ((i * 137) % 44) - 22;
          pt.y = 2.6 + (i % 5) * 0.55;
        }
        this.decorDummy.position.set(pt.x, pt.y, pt.z);
        this.decorDummy.rotation.set(pt.phase, pt.phase * 1.3, pt.phase * 0.7);
        this.decorDummy.scale.setScalar(pt.scale);
        this.decorDummy.updateMatrix();
        this.windPetalMesh.setMatrixAt(i, this.decorDummy.matrix);
      }
      this.windPetalMesh.instanceMatrix.needsUpdate = true;
    }

    // 7. Coffres 3D scintillants + animation fluide du couvercle (masque ceux sur les îles hors-écran > 64 u)
    for (const chest of this.chests.values()) {
      const cdx = chest.x - activeFocusedX;
      const cdz = chest.z - activeFocusedZ;
      if (state.zoneId === 'overworld' && chest.stateKey !== 'opening' && cdx * cdx + cdz * cdz > 4096) {
        chest.root.visible = false;
        chest.shadow.visible = false;
        continue;
      }
      chest.root.visible = true;
      chest.shadow.visible = true;
      if (chest.stateKey === 'closed' || chest.stateKey === 'locked') {
        const bob =
          chest.stateKey === 'closed'
            ? Math.max(0, Math.sin(this.animTime * 3.2 + chest.phase)) * 0.05
            : 0;
        chest.root.position.y = chest.baseY + bob;
        chest.root.rotation.z = 0;
        chest.modelRoot.rotation.x = 0;
        chest.modelRoot.scale.set(1, 1, 1);
        if (chest.lidNode) {
          chest.lidNode.rotation.x = chest.lidBaseRotX;
        }
        if (chest.innerGlowMesh) chest.innerGlowMesh.visible = false;
        if (chest.tier === 'golden' || chest.tier === 'epic') {
          const glow = 0.34 + Math.sin(this.animTime * 3.2 + chest.phase) * 0.12;
          for (const m of chest.glowMaterials) m.emissiveIntensity = glow;
        }
      } else if (chest.stateKey === 'opening') {
        const prog = Math.max(0, Math.min(1, chest.openAnimProgress));
        const rattle = prog < 0.38 ? Math.sin(this.animTime * 38) * 0.08 * (1 - prog / 0.38) : 0;
        const squash = 1 + Math.sin(prog * Math.PI) * 0.16;
        chest.root.position.y = chest.baseY + Math.sin(prog * Math.PI) * 0.28;
        chest.root.rotation.z = rattle;
        chest.modelRoot.scale.set(1 / Math.sqrt(squash), squash, 1 / Math.sqrt(squash));
        // Ouverture progressive du couvercle `chest_lid` (ou bascule arrière expressive pour coffre monobloc)
        const lidT = Math.max(0, Math.min(1, (prog - 0.32) / 0.68));
        const easeOutBack = 1 - Math.pow(1 - lidT, 3) + Math.sin(lidT * Math.PI) * 0.12;
        if (chest.lidNode) {
          chest.lidNode.rotation.x = chest.lidBaseRotX - 1.45 * Math.min(1.08, easeOutBack);
        } else {
          chest.modelRoot.rotation.x = -0.24 * Math.min(1.08, easeOutBack);
        }
        if (chest.innerGlowMesh && chest.innerGlowMat) {
          chest.innerGlowMesh.visible = lidT > 0.08;
          chest.innerGlowMat.opacity = Math.sin(lidT * Math.PI) * 0.92;
          chest.innerGlowMesh.scale.setScalar(0.6 + lidT * 1.25);
        }
      } else if (chest.stateKey === 'open' && chest.openAnimProgress < 1) {
        chest.openAnimProgress = Math.min(1, chest.openAnimProgress + safeDt / 0.55);
        const p = chest.openAnimProgress;
        chest.root.position.y = chest.baseY + Math.sin(p * Math.PI) * 0.24;
        chest.root.rotation.z = 0;
        const bounce = 1 + Math.sin(p * Math.PI) * 0.12;
        chest.modelRoot.scale.set(1 / Math.sqrt(bounce), bounce, 1 / Math.sqrt(bounce));
        if (chest.lidNode) {
          chest.lidNode.rotation.x = chest.lidBaseRotX - 1.45 * Math.min(1, p * 1.35);
        } else {
          chest.modelRoot.rotation.x = -0.18 * Math.min(1, p * 1.25);
        }
        if (chest.innerGlowMesh && chest.innerGlowMat) {
          chest.innerGlowMesh.visible = true;
          chest.innerGlowMat.opacity = 0.38 + (1 - p) * 0.52;
          chest.innerGlowMesh.scale.setScalar(1.0 + Math.sin(p * Math.PI) * 0.35);
        }
      } else {
        chest.root.position.y = chest.baseY;
        chest.root.rotation.z = 0;
        chest.modelRoot.scale.set(1, 1, 1);
        if (chest.lidNode) {
          chest.lidNode.rotation.x = chest.lidBaseRotX - 1.42;
        } else {
          chest.modelRoot.rotation.x = -0.14;
        }
        if (chest.innerGlowMesh && chest.innerGlowMat) {
          chest.innerGlowMesh.visible = true;
          chest.innerGlowMat.opacity = 0.28 + Math.sin(this.animTime * 2.8 + chest.phase) * 0.08;
          chest.innerGlowMesh.scale.setScalar(0.95);
        }
      }
    }

    // 8. Cristaux de soin 3D flottants & rotatifs
    for (const crystal of this.crystals.values()) {
      let shakeX = 0;
      if (crystal.shakeTimer > 0) {
        crystal.shakeTimer = Math.max(0, crystal.shakeTimer - safeDt);
        const el = 0.34 - crystal.shakeTimer;
        shakeX = Math.sin(el * 44) * Math.exp(-el * 8.5) * 0.08;
      }
      crystal.root.position.x = crystal.x + shakeX;
      if (!crystal.used) {
        crystal.root.position.y = 0.22 + Math.sin(this.animTime * 3.4 + crystal.phase) * 0.14;
        crystal.root.rotation.y += safeDt * 1.1;
        const glow = 1.32 + Math.sin(this.animTime * 3.8 + crystal.phase) * 0.26;
        for (const m of crystal.materials) m.emissiveIntensity = glow;
      } else {
        crystal.root.position.y = 0.02;
      }
    }

    // 9. Halo doré discret sous l'élément interactif le plus proche
    const nearest = state.nearestInteractable;
    if (nearest && state.screen === 'playing' && !state.dialogue.active) {
      this.highlightRing.visible = true;
      const ringY =
        nearest.type === 'ship_board'
          ? WATER_LEVEL_Y + 0.18
          : state.zoneId === 'overworld'
            ? sampleOverworldGroundY(nearest.x, nearest.z) + 0.06
            : 0.052;
      this.highlightRing.position.set(nearest.x, ringY, nearest.z);
      const p = 1 + Math.sin(this.animTime * 5.0) * 0.05;
      const baseR =
        nearest.type === 'ship_board'
          ? 2.75
          : nearest.type === 'ship_disembark'
            ? 1.25
            : nearest.type === 'dungeon_entrance' || nearest.type === 'dungeon_exit'
              ? 1.6
              : nearest.type === 'inn' || nearest.type === 'forge'
                ? 1.2
                : 1.05;
      this.highlightRing.scale.set(baseR * p, 1, baseR * p);
      this.highlightRingMat.opacity = 0.56 + Math.sin(this.animTime * 5.0) * 0.16;
    } else {
      this.highlightRing.visible = false;
    }
  }

  public dispose(): void {
    this.torchLightsHandler?.([]);
    this.disposeOverworldCache();
    this.clearZone();
    this.workerBridge.dispose();
    this.rootGroup.remove(this.highlightRing);
    this.scene.remove(this.rootGroup);
    this.glowGeo.dispose();
    this.shadowGeo.dispose();
    this.highlightRingGeo.dispose();
    this.highlightRingMat.dispose();
    this.sharedSignpostGeo?.dispose();
    this.sharedSignpostGeo = null;
    this.sharedFenceGeo?.dispose();
    this.sharedFenceGeo = null;
    this.sharedWoodMat?.dispose();
    this.sharedWoodMat = null;
    this.sharedLamppostPlinthGeo?.dispose();
    this.sharedLamppostPlinthGeo = null;
    this.sharedLamppostFrameGeo?.dispose();
    this.sharedLamppostFrameGeo = null;
    this.sharedLamppostBulbGeo?.dispose();
    this.sharedLamppostBulbGeo = null;
    this.sharedDynamicShadowMat?.dispose();
    this.sharedDynamicShadowMat = null;
  }

  public setDragonLairAtmosphere(heatIntensity: number, clearedProgress: number): void {
    if (!this.activeDungeon || this.activeDungeon.theme !== 'dragon_lair') {
      return;
    }
    const heat = Math.max(0, Math.min(1, heatIntensity));
    const cleared = Math.max(0, Math.min(1, clearedProgress));

    if (this.dungeonFloorMat) {
      if (cleared > 0.01) {
        this.dungeonFloorMat.emissive
          .setHex(0xffffff)
          .lerp(DRAGON_LAIR_CLEARED_EMISSIVE, cleared * 0.45);
        this.dungeonFloorMat.emissiveIntensity = Math.max(0.45, 1.35 * (1 - cleared * 0.65));
        this.dungeonFloorMat.color.setHex(0xffffff).lerp(DRAGON_LAIR_CLEARED_COLOR, cleared * 0.25);
      } else {
        this.dungeonFloorMat.emissive
          .setHex(0xffffff)
          .lerp(DRAGON_LAIR_HEAT_EMISSIVE, heat * 0.85);
        this.dungeonFloorMat.emissiveIntensity = 1.35 + heat * 1.55;
        this.dungeonFloorMat.color.setHex(0xffffff);
      }
    }

    if (this.dungeonWallSideMat) {
      if (cleared > 0.01) {
        this.dungeonWallSideMat.emissive.setHex(0xffe6ba);
        this.dungeonWallSideMat.emissiveIntensity = cleared * 0.24;
      } else {
        this.dungeonWallSideMat.emissive.setHex(0xff3814);
        this.dungeonWallSideMat.emissiveIntensity = heat * 0.36;
      }
    }

    for (const torch of this.torches) {
      torch.baseIntensity = cleared > 0.01 ? 14.5 + cleared * 4.5 : 14.5 + heat * 6.5;
    }
  }
}
