import * as THREE from 'three';
import {
  MAX_FORGE_UPGRADE_LEVEL,
  type ActiveStatusEffect,
  type EnemyInstance,
  type EnemyTypeId,
  type EquipSlot,
  type GameState,
  type StatusEffectId,
} from '../game/types';
import { hasStatus } from '../game/statusEffects';
import { ENEMIES } from '../data/enemiesData';
import { getEquipmentDefinition, getWeaponCombatProfile } from '../data/equipmentData';
import {
  type GoblinSegmentedRig,
  type SlimeSegmentedRig,
  type WolfSegmentedRig,
  extractGoblinSegmentedRig,
  extractSlimeSegmentedRig,
  extractWolfSegmentedRig,
  updateGoblinSegmentedRig,
  updateSlimeSegmentedRig,
  updateWolfSegmentedRig,
} from './proceduralRigBuilder';
import {
  type EnemyAnimState,
  type HeroAnimState,
  type NpcAnimState,
  type SpriteUvRect,
  advanceSpriteAnimCursor,
  applyUvRectToTexture,
  computeGridFrameUvInto,
  createFixedStepAnimClock,
  createSpriteAnimCursor,
  createSpriteUvRect,
  sampleOneShotProgressFrame,
  stepFixed30FpsClock,
} from '../art/hdAssets';
import {
  type HeroBeltLanternState,
  type HeroFrameSockets,
  type PaperFlipOvershootState,
  createHeroBeltLanternState,
  createHeroFrameSockets,
  createPaperFlipOvershootState,
  sampleHeroFrameSockets,
  stepHeroBeltLantern,
  stepPaperFlipOvershoot,
} from '../art/spriteHero';
import {
  type EquipmentCalibrationEntry,
  HERO_BONE_ORDER,
  HERO_SKELETON_SPEC,
  type HeroBoneId,
  type HeroEquipmentMaskState,
  type HeroSkeletonPose,
  type NormalizedEquipmentFit,
  computeHeroEquipmentMaskState,
  createHeroSkeletonPose,
  solveHeroBoneTransformsInto,
  solveHeroEarPose,
} from '../art/equipmentRig';
import {
  type ResolvedSpriteClipSource,
  TextureRegistry,
} from '../art/textureRegistry';
import { CapeClothMesh, type CapeWindInput } from './capePhysics';
import {
  type HeroSpriteMaskUniforms,
  SPRITE_LIGHT_SLOT,
  clearSpriteLight,
  createHeroMaskUniforms,
  enableSpriteLighting,
  setSpriteLight,
} from './spriteLighting';
import {
  HERO_DIRECTION_DESCRIPTORS,
  type HeroDirection8,
} from '../game/heroDirection';
import {
  type ModelKey,
  sharedModelRegistry,
} from './modelRegistry';

export interface CapeWeatherWind {
  readonly windDirX: number;
  readonly windDirZ: number;
  readonly windIntensity: number;
  readonly stormIntensity?: number;
  readonly lanternBoost: number;
  readonly nightFactor?: number;
}

const SPRITE_TILT_X = -0.48;
const HERO_WIDTH = 3.05;
const HERO_HEIGHT = 3.18;
const HP_BAR_WIDTH = 1.45;
const HP_BAR_HEIGHT = 0.16;
const MAX_ENEMY_STATUS_PIPS = 4;

const STATUS_PIP_HEX: Readonly<Record<StatusEffectId, number>> = {
  burn: 0xff6b2b,
  chill: 0x38bdf8,
  poison: 0x4ade80,
  bleed: 0xf43f5e,
  stun: 0xfacc15,
  shock: 0xfde047,
  curse: 0xa855f7,
};

type HeroEquipCutoutKey =
  | 'armor'
  | 'helmet'
  | 'shield'
  | 'weapon';

interface HeroEquipCutoutEntry {
  pivot: THREE.Group;
  mesh: THREE.Mesh;
  material: THREE.MeshStandardMaterial;
  boneId: HeroBoneId;
  mirrorMode: 'none' | 'left' | 'right';
  lastItemId: string;
  lastRevision: number;
  calibration: EquipmentCalibrationEntry | null;
  fit: NormalizedEquipmentFit | null;
}

export interface DeckAnchorsLike {
  readonly heroWorldPos: { readonly x: number; readonly y: number; readonly z: number };
  readonly companionWorldPos: { readonly x: number; readonly y: number; readonly z: number };
  readonly deckRoll: number;
  readonly deckPitch: number;
  readonly waterY: number;
}

interface UvTextureBinding {
  clones: Map<THREE.Texture, THREE.Texture>;
}

function createUvTextureBinding(): UvTextureBinding {
  return { clones: new Map() };
}

function disposeUvTextureBinding(binding: UvTextureBinding): void {
  for (const tex of binding.clones.values()) {
    tex.dispose();
  }
  binding.clones.clear();
}

interface EnemyModelSpec {
  readonly key: ModelKey;
  readonly targetHeight: number;
  readonly tintHex?: number;
  readonly tintStrength?: number;
  readonly hasCrown?: boolean;
  readonly attachCrossbow?: boolean;
}

const _swarmDummy = new THREE.Object3D();
const _sparkleDummy = new THREE.Object3D();
const _sparkleColor = new THREE.Color();
const COMPANION_SPARKLE_COUNT = 16;
const RAT_SWARM_PER_VARIANT = 12;

interface RatKingSwarmVisual {
  group: THREE.Group;
  mouseBatches: THREE.InstancedMesh[];
  mouseScaleFactors: number[];
  mouseOffsetYs: number[];
  mouseSeeds: Float32Array;
  cheeseGroup: THREE.Group;
  cheeses: THREE.Object3D[];
  disposables: Array<{ dispose(): void }>;
}

function resolveEnemyModelSpec(typeId: EnemyTypeId, baseScale: number): EnemyModelSpec {
  switch (typeId) {
    case 'slime_yarn':
      return {
        key: 'char_enemy_slime_new',
        targetHeight: Math.max(1.28, baseScale * 0.68),
      };
    case 'mouse_goblin':
      return {
        key: 'char_enemy_goblin_new',
        targetHeight: Math.max(1.52, baseScale * 0.76),
      };
    case 'thorn_wolf':
      return {
        key: 'char_enemy_wolf',
        targetHeight: Math.max(1.58, baseScale * 0.7),
        tintHex: 0x5c7c60,
        tintStrength: 0.1,
      };
    case 'fishbone_skeleton':
      return {
        key: 'char_enemy_skeleton_crossbow',
        targetHeight: Math.max(2.15, baseScale * 0.82),
        tintHex: 0xd6c8ff,
        tintStrength: 0.16,
        attachCrossbow: true,
      };
    case 'frost_golem':
      return {
        key: 'char_enemy_ice_golem',
        targetHeight: Math.max(2.9, baseScale * 0.92),
        tintHex: 0x7dd3fc,
        tintStrength: 0.12,
      };
    case 'mimic':
      return {
        key: 'char_enemy_mimic',
        targetHeight: Math.max(1.26, baseScale * 0.82),
      };
    case 'corsair_crab':
      return {
        key: 'char_enemy_crab',
        targetHeight: Math.max(1.45, baseScale * 0.68),
        tintHex: 0xe64833,
        tintStrength: 0.32,
      };
    case 'swamp_toad':
      return {
        key: 'char_enemy_slime_frog',
        targetHeight: Math.max(1.65, baseScale * 0.72),
        tintHex: 0x3eb85d,
        tintStrength: 0.48,
      };
    case 'dune_viper':
      return {
        key: 'char_enemy_snake',
        targetHeight: Math.max(1.55, baseScale * 0.72),
        tintHex: 0xd9a438,
        tintStrength: 0.35,
      };
    case 'obsidian_spider':
      return {
        key: 'char_enemy_spider',
        targetHeight: Math.max(1.6, baseScale * 0.72),
        tintHex: 0x3b2c4a,
        tintStrength: 0.45,
      };
    case 'lava_knight':
      return {
        key: 'char_enemy_knight',
        targetHeight: Math.max(2.45, baseScale * 0.82),
        tintHex: 0x4d2222,
        tintStrength: 0.58,
      };
    case 'boss_rat_king':
      return {
        key: 'char_boss_rat_king_new',
        targetHeight: Math.max(3.35, baseScale * 0.88),
        tintHex: 0x9f7aea,
        tintStrength: 0.08,
        hasCrown: true,
      };
    case 'boss_corsair_captain':
      return {
        key: 'char_enemy_shark',
        targetHeight: Math.max(3.45, baseScale * 0.85),
        tintHex: 0x2b6cb0,
        tintStrength: 0.3,
        hasCrown: true,
      };
    case 'boss_swamp_hydra':
      return {
        key: 'char_enemy_snake',
        targetHeight: Math.max(3.6, baseScale * 0.88),
        tintHex: 0x2f855a,
        tintStrength: 0.48,
      };
    case 'boss_sand_sphinx':
      return {
        key: 'char_enemy_wolf',
        targetHeight: Math.max(3.35, baseScale * 0.84),
        tintHex: 0xe0a938,
        tintStrength: 0.42,
        hasCrown: true,
      };
    case 'boss_frost_colossus':
      return {
        key: 'char_enemy_ice_golem',
        targetHeight: Math.max(4.15, baseScale * 0.92),
        tintHex: 0x93c5fd,
        tintStrength: 0.18,
      };
    case 'boss_dragon_claw':
      return {
        key: 'char_boss_dragon_new',
        targetHeight: Math.max(2.35, baseScale * 0.48),
      };
    default:
      return { key: 'char_enemy_goblin_new', targetHeight: 1.65 };
  }
}

function collectClonedStandardMaterials(root: THREE.Object3D): THREE.MeshStandardMaterial[] {
  const mats: THREE.MeshStandardMaterial[] = [];
  const seenStd = new Set<THREE.MeshStandardMaterial>();
  const clonedMap = new Map<THREE.Material, THREE.Material>();

  const ensureUniqueInstanceMat = (m: THREE.Material): THREE.Material => {
    if (m.userData?.clonedForInstance) {
      return m;
    }
    let cloned = clonedMap.get(m);
    if (!cloned) {
      cloned = m.clone();
      cloned.userData = { ...cloned.userData, clonedForInstance: true };
      clonedMap.set(m, cloned);
    }
    return cloned;
  };

  root.traverse((obj) => {
    const mesh = obj as THREE.Mesh;
    if (!mesh.isMesh) return;
    if (Array.isArray(mesh.material)) {
      const cloned = mesh.material.map(ensureUniqueInstanceMat);
      mesh.material = cloned;
      for (const m of cloned) {
        const std = m as THREE.MeshStandardMaterial;
        if (std.isMeshStandardMaterial && !seenStd.has(std)) {
          seenStd.add(std);
          mats.push(std);
        }
      }
    } else if (mesh.material) {
      const cloned = ensureUniqueInstanceMat(mesh.material);
      mesh.material = cloned;
      const std = cloned as THREE.MeshStandardMaterial;
      if (std.isMeshStandardMaterial && !seenStd.has(std)) {
        seenStd.add(std);
        mats.push(std);
      }
    }
  });
  return mats;
}

interface EnemyVisual {
  id: string;
  typeId: EnemyTypeId;
  modelKey: ModelKey;
  isFallback: boolean;
  needsModelUpgrade: boolean;
  phase: 1 | 2;
  activeState: EnemyAnimState;
  lastStateName: EnemyInstance['state'];
  root: THREE.Group;
  modelPivot: THREE.Group;
  modelRoot: THREE.Group;
  materials: THREE.MeshStandardMaterial[];
  baseColors: THREE.Color[];
  mixer: THREE.AnimationMixer | null;
  clipsByState: Partial<Record<EnemyAnimState, THREE.AnimationClip>>;
  hasEmbeddedClips: boolean;
  activeAction: THREE.AnimationAction | null;
  shadowMesh: THREE.Mesh;
  shadowMat: THREE.MeshBasicMaterial;
  hpGroup: THREE.Group;
  hpFillMesh: THREE.Mesh;
  hpFillMat: THREE.MeshBasicMaterial;
  hpBgMat: THREE.MeshBasicMaterial;
  statusPips: THREE.Mesh[];
  statusPipMats: THREE.MeshBasicMaterial[];
  bossAuraRing: THREE.Mesh | null;
  bossAuraMat: THREE.MeshBasicMaterial | null;
  frostRing: THREE.Mesh;
  frostRingMat: THREE.MeshBasicMaterial;
  facingYaw: number;
  baseScale: number;
  modelHeight: number;
  animSeed: number;
  phase2TransitionTimer: number;
  mimicLidNode?: THREE.Object3D | null;
  mimicLidBaseRotX?: number;
  mimicTongueNode?: THREE.Object3D | null;
  mimicTongueBaseRotX?: number;
  mimicTongueMeshes?: THREE.Object3D[];
  slimeRig?: SlimeSegmentedRig | null;
  goblinRig?: GoblinSegmentedRig | null;
  wolfRig?: WolfSegmentedRig | null;
  iceCoreNode?: THREE.Object3D | null;
  ratSwarm?: RatKingSwarmVisual | null;
  lastTintHex: number | null;
  lastEmissiveHex: number;
  lastEmissiveInt: number;
  isCulled: boolean;
}

const ALL_HERO_ANIM_STATES: readonly HeroAnimState[] = [
  'idle',
  'walk',
  'attack',
  'roll',
  'hurt',
  'death',
  'deck_idle',
  'jump',
];

const EMPTY_ACTIVE_STATUSES: readonly ActiveStatusEffect[] = [];

const GLOW_FROST = { hex: 0x42ccff, intensity: 0.48 } as const;
const GLOW_SKELETON = { hex: 0x8e72ff, intensity: 0.28 } as const;
const GLOW_LAVA_KNIGHT = { hex: 0xff5a1f, intensity: 0.45 } as const;
const GLOW_RAT_KING = { hex: 0x9e66ff, intensity: 0.34 } as const;
const GLOW_SWAMP_HYDRA = { hex: 0x4ade80, intensity: 0.38 } as const;
const GLOW_SAND_SPHINX = { hex: 0xf5b942, intensity: 0.34 } as const;
const GLOW_DRAGON_CLAW = { hex: 0xff5a28, intensity: 0.36 } as const;

function getEnemyBaseGlow(
  typeId: EnemyTypeId,
): { readonly hex: number; readonly intensity: number } | null {
  switch (typeId) {
    case 'frost_golem':
    case 'boss_frost_colossus':
      return GLOW_FROST;
    case 'fishbone_skeleton':
      return GLOW_SKELETON;
    case 'lava_knight':
      return GLOW_LAVA_KNIGHT;
    case 'boss_rat_king':
      return GLOW_RAT_KING;
    case 'boss_swamp_hydra':
      return GLOW_SWAMP_HYDRA;
    case 'boss_sand_sphinx':
      return GLOW_SAND_SPHINX;
    case 'boss_dragon_claw':
      return GLOW_DRAGON_CLAW;
    default:
      return null;
  }
}

/**
 * Lie sans allocation par frame la frame active d'un clip (`uv-grid` ou `frame-sequence`)
 * au matériau principal (et éventuellement `emissiveMap` / `fringeMat`).
 * En mode `uv-grid`, un clone léger de `THREE.Texture` partageant la même `Source` GPU
 * est conservé par instance afin que deux entités du même type puissent lire deux
 * frames distinctes simultanément sans écraser mutuellement leurs `offset`/`repeat`.
 */
function bindResolvedFrameToMaterial(
  source: ResolvedSpriteClipSource,
  frameIndex: number,
  uvBinding: UvTextureBinding,
  uvRect: SpriteUvRect,
  material: THREE.MeshStandardMaterial,
  syncEmissive: boolean,
  fringeMat: THREE.MeshBasicMaterial | null,
): void {
  if (source.mode === 'uv-grid' && source.sheetTexture) {
    let activeTex = uvBinding.clones.get(source.sheetTexture);
    if (!activeTex) {
      const clone = source.sheetTexture.clone();
      // Filtre bilinéaire sans mip-bleeding inter-cellules sur les planches atlas
      if (source.grid.cols > 1 || source.grid.rows > 1) {
        clone.generateMipmaps = false;
        clone.minFilter = THREE.LinearFilter;
      }
      clone.magFilter = THREE.LinearFilter;
      clone.wrapS = THREE.ClampToEdgeWrapping;
      clone.wrapT = THREE.ClampToEdgeWrapping;
      clone.needsUpdate = true;
      uvBinding.clones.set(source.sheetTexture, clone);
      activeTex = clone;
    }

    computeGridFrameUvInto(source.grid, frameIndex, uvRect, true);
    applyUvRectToTexture(activeTex, uvRect);

    if (material.map !== activeTex) {
      const needsCompile = !material.map || (syncEmissive && !material.emissiveMap);
      material.map = activeTex;
      if (syncEmissive) {
        material.emissiveMap = activeTex;
      }
      if (needsCompile) {
        material.needsUpdate = true;
      }
    }
    if (fringeMat && fringeMat.map !== activeTex) {
      const needsCompile = !fringeMat.map;
      fringeMat.map = activeTex;
      if (needsCompile) {
        fringeMat.needsUpdate = true;
      }
    }
    return;
  }

  const frames = source.frames;
  if (frames.length === 0) return;
  const clamped = Math.max(0, Math.min(frames.length - 1, frameIndex));
  const nextTex = frames[clamped];

  uvRect.repeatX = 1;
  uvRect.repeatY = 1;
  uvRect.offsetX = 0;
  uvRect.offsetY = 0;
  uvRect.col = clamped;
  uvRect.row = 0;
  uvRect.frameIndex = clamped;

  if (material.map !== nextTex) {
    const needsCompile = !material.map || (syncEmissive && !material.emissiveMap);
    material.map = nextTex;
    if (syncEmissive) {
      material.emissiveMap = nextTex;
    }
    if (needsCompile) {
      material.needsUpdate = true;
    }
  }
  if (fringeMat && fringeMat.map !== nextTex) {
    const needsCompile = !fringeMat.map;
    fringeMat.map = nextTex;
    if (needsCompile) {
      fringeMat.needsUpdate = true;
    }
  }
}

export class EntityRenderer {
  private readonly scene: THREE.Scene;
  private readonly textures: TextureRegistry;
  private readonly rootGroup = new THREE.Group();

  // Géométries partagées
  private readonly spriteGeo: THREE.PlaneGeometry;
  private readonly glowGeo: THREE.PlaneGeometry;
  private readonly shadowGeo: THREE.PlaneGeometry;
  private readonly hpBgGeo: THREE.PlaneGeometry;
  private readonly hpFillGeo: THREE.PlaneGeometry;
  private readonly auraRingGeo: THREE.RingGeometry;

  // Joueur (PBR éclairé dynamiquement + squelette hiérarchique d'os + cape physique, ZÉRO faux halo)
  private readonly playerRoot = new THREE.Group();
  private readonly playerTiltGroup = new THREE.Group();
  private readonly playerMesh: THREE.Mesh;
  private readonly playerMat: THREE.MeshStandardMaterial;
  private readonly heroMaskUniforms: HeroSpriteMaskUniforms = createHeroMaskUniforms();
  private readonly heroMaskScratch: HeroEquipmentMaskState = computeHeroEquipmentMaskState({
    equipped: {},
  });
  private readonly heroRigRoot = new THREE.Group();
  private readonly heroBones: Record<HeroBoneId, THREE.Group>;
  private readonly heroPoseScratch: HeroSkeletonPose = createHeroSkeletonPose();
  private readonly heroSocketsScratch: HeroFrameSockets = createHeroFrameSockets();
  private readonly heroSocketOptsScratch = {
    blocking: false,
    facingSign: 1 as 1 | -1,
  };
  private readonly heroBoneOptsScratch = {
    blocking: false,
    time: 0,
    weaponId: undefined as string | undefined,
    comboStep: 0 as 0 | 1 | 2,
    stridePhase: 0,
    speedRatio: 1,
    deathProgress: 0,
  };
  private readonly heroEarPoseScratch = {
    leftRotZ: 0,
    rightRotZ: 0,
    leftScaleY: 1,
    rightScaleY: 1,
    visibility: 1,
  };
  private readonly heroMaskInputScratch: {
    equipped: Partial<Record<EquipSlot, string>>;
    heroState: HeroAnimState;
    bonePose: HeroSkeletonPose;
    showSocketEquip: boolean;
  } = {
    equipped: {},
    heroState: 'idle',
    bonePose: this.heroPoseScratch,
    showSocketEquip: false,
  };
  private readonly heroLanternInputScratch = {
    lanternBoost: 0,
    inDungeon: false,
    isOnDeck: false,
    isDead: false,
    vx: 0,
    vz: 0,
    facingSign: 1 as 1 | -1,
    windIntensity: 0.2,
  };
  private readonly lanternBeltAnchor = new THREE.Group();
  private readonly lanternHandAnchor = new THREE.Group();
  private readonly playerLanternLight: THREE.PointLight;
  private readonly playerWeaponLight: THREE.PointLight;
  private readonly companionLight: THREE.PointLight;
  private readonly enemyDynamicLight: THREE.PointLight;
  private readonly scratchWorldPosA = new THREE.Vector3();
  private readonly scratchWorldPosC = new THREE.Vector3();
  private readonly lanternGeo: THREE.PlaneGeometry;
  private readonly playerLanternMat: THREE.MeshStandardMaterial;
  private readonly playerLanternMesh: THREE.Mesh;
  private lanternTexLit = false;
  private readonly beltLantern: HeroBeltLanternState = createHeroBeltLanternState();
  private readonly helmetBackPivot = new THREE.Group();
  private readonly helmetBackMesh: THREE.Mesh;
  private readonly helmetBackMat: THREE.MeshStandardMaterial;
  private readonly heroDeathSpiritMesh: THREE.Mesh;
  private readonly heroDeathSpiritMat: THREE.MeshBasicMaterial;
  private readonly playerFlipOvershoot: PaperFlipOvershootState = createPaperFlipOvershootState(1);
  private readonly animClock30Fps = createFixedStepAnimClock();
  private readonly equipCutouts: Record<HeroEquipCutoutKey, HeroEquipCutoutEntry>;
  private readonly capeCloth: CapeClothMesh;
  private readonly capeInputScratch: CapeWindInput = {
    vx: 0,
    vz: 0,
    vy: 0,
    worldX: 0,
    worldY: 0,
    worldZ: 0,
    facingX: 1,
    windDirX: 0.85,
    windDirZ: 0.52,
    windIntensity: 0.2,
    stormIntensity: 0,
    isRolling: false,
    isAttacking: false,
    attackProgress: 0,
    isJumping: false,
    isOnDeck: false,
    bounceY: 0,
    elevationY: 0,
    collarSocketOffsetX: 0,
    collarSocketOffsetY: 0,
    speed: 0,
  };
  private lastCapeId = '';
  private lastCapeRevision = -1;
  private prevHeroWorldY = 0;
  private hasPrevHeroWorldY = false;
  private lastPlayerBounceY = 0;
  private readonly playerShadow: THREE.Mesh;
  private readonly playerShadowMat: THREE.MeshBasicMaterial;
  private readonly playerRegenRing: THREE.Mesh;
  private readonly playerRegenMat: THREE.MeshBasicMaterial;
  private readonly playerShieldRing: THREE.Mesh;
  private readonly playerShieldMat: THREE.MeshBasicMaterial;
  private playerFlipX = 1;
  private walkClock = 0;
  private walkStridePhase = 0;
  private walkSheetPhase = 0;
  private smoothedSpeedRatio = 0;
  private idleBreathClock = 0;
  private idleTwitchCooldown = 3.8;
  private idleTwitchProgress = -1;
  private idleCycleCounter = 0;
  private heroBackPrewarmStep = 0;

  // État d'animation 30 FPS zéro-allocation du héros (4 slots corps suivis par référence)
  private heroClipsCache: Record<HeroAnimState, ResolvedSpriteClipSource> | null = null;
  private lastHeroWeapon = '';
  private lastHeroShield = '';
  private lastHeroHelmet = '';
  private lastHeroArmor = '';
  private lastHeroRevision = -1;
  private readonly heroAnimCursor = createSpriteAnimCursor('hero_idle');
  private readonly heroUvRect = createSpriteUvRect();
  private readonly heroUvBinding: UvTextureBinding = createUvTextureBinding();
  private activeHeroState: HeroAnimState = 'idle';
  private activeAttackTotalDuration = 0.22;
  private prevAttackAnimTimer = 0;
  private prevComboStep: 0 | 1 | 2 = 0;
  private activeDodgeTotalDuration = 0.28;
  private prevDodgeTimer = 0;
  private activeHurtTotalDuration = 0.14;
  private prevHitFlashTimer = 0;

  // Direction 8 angles du Héros 2D
  private activeHeroDir8: HeroDirection8 = 'S';

  // Compagnon Petit Esprit (Miaou-sprit) 100 % 3D + lévitation + traînée étincelante InstancedMesh
  private readonly companionRoot = new THREE.Group();
  private readonly companionPivot = new THREE.Group();
  private companionModelRoot: THREE.Group | null = null;
  private companionHaloSubNode: THREE.Object3D | null = null;
  private companionMaterials: THREE.MeshStandardMaterial[] = [];
  private companionMixer: THREE.AnimationMixer | null = null;
  private readonly companionRingGeo: THREE.TorusGeometry;
  private readonly companionRingMat: THREE.MeshStandardMaterial;
  private readonly companionRingMesh: THREE.Mesh;
  private readonly companionHaloMesh: THREE.Mesh;
  private readonly companionHaloMat: THREE.MeshBasicMaterial;
  private readonly companionShadow: THREE.Mesh;
  private readonly companionShadowMat: THREE.MeshBasicMaterial;
  private readonly companionSparkleGeo: THREE.OctahedronGeometry;
  private readonly companionSparkleMat: THREE.MeshBasicMaterial;
  private readonly companionSparkles: THREE.InstancedMesh;
  private readonly companionSparklePos = new Float32Array(COMPANION_SPARKLE_COUNT * 3);
  private readonly companionSparkleLife = new Float32Array(COMPANION_SPARKLE_COUNT);
  private companionSparkleCursor = 0;
  private companionSparkleAccum = 0;
  private companionYaw = 0;
  private companionPitch = 0;
  private companionRoll = 0;
  private activeCompanionState: NpcAnimState = 'idle';
  private prevCompX = 0;
  private prevCompZ = 0;
  private hasPrevCompPos = false;
  private companionTeleportTimer = 0;

  // Ennemis dynamiques par ID (Set, cache inter-zones & files de priorité réutilisés pour zéro allocation par frame)
  private readonly enemies = new Map<string, EnemyVisual>();
  private readonly cachedEnemyVisuals = new Map<string, EnemyVisual>();
  private readonly seenEnemyIds = new Set<string>();
  private readonly pendingVisibleCandIndices: number[] = [];
  private readonly pendingVisibleCandScores: number[] = [];
  private readonly pendingOffscreenCandIndices: number[] = [];
  private readonly pendingOffscreenCandScores: number[] = [];
  private camera: THREE.PerspectiveCamera | null = null;
  private customAspectRatio: number | null = null;
  private lastInstantiationsInFrame = 0;
  private readonly pipColorsScratch: number[] = [];
  private equipCutoutEntries: Array<[HeroEquipCutoutKey, HeroEquipCutoutEntry]> | null = null;
  private readonly statusPipGeo: THREE.CircleGeometry;
  private readonly sharedEnemyHpBgMat = new THREE.MeshBasicMaterial({
    color: 0x2b1e16,
    transparent: true,
    opacity: 0.85,
    depthWrite: false,
    side: THREE.DoubleSide,
  });
  private readonly sharedEnemyFrostRingMat = new THREE.MeshBasicMaterial({
    color: new THREE.Color(0.55 * 1.35, 0.94 * 1.35, 1.0 * 1.35),
    transparent: true,
    opacity: 0.68,
    depthWrite: false,
    side: THREE.DoubleSide,
  });
  private readonly prismaticColorScratch = new THREE.Color();
  private readonly enemyTimingScratch = {
    elapsedSec: 0,
    durationSec: 1,
    progress: 0,
    oneShot: false,
  };
  private animTime = 0;

  constructor(
    scene: THREE.Scene,
    textures: TextureRegistry,
    camera?: THREE.PerspectiveCamera | null,
  ) {
    this.scene = scene;
    this.textures = textures;
    this.camera = camera ?? null;
    this.rootGroup.name = 'EntitiesRoot';
    this.scene.add(this.rootGroup);

    // Plan unitaire avec pivot au bas-centre (pieds à y = 0)
    this.spriteGeo = new THREE.PlaneGeometry(1, 1);
    this.spriteGeo.translate(0, 0.5, 0);

    // Plan unitaire centré pour halos/auras additifs
    this.glowGeo = new THREE.PlaneGeometry(1, 1);

    // Ombre elliptique de contact douce au sol
    this.shadowGeo = new THREE.PlaneGeometry(2, 2);
    this.shadowGeo.rotateX(-Math.PI / 2);

    // Géométries barres de PV discrètes & pastilles de statuts
    this.hpBgGeo = new THREE.PlaneGeometry(HP_BAR_WIDTH + 0.08, HP_BAR_HEIGHT + 0.08);
    this.hpFillGeo = new THREE.PlaneGeometry(HP_BAR_WIDTH, HP_BAR_HEIGHT);
    this.hpFillGeo.translate(HP_BAR_WIDTH * 0.5, 0, 0);
    this.statusPipGeo = new THREE.CircleGeometry(0.125, 12);

    // Anneau au sol pour auras (Boss Phase 2 / Glace / Regen)
    this.auraRingGeo = new THREE.RingGeometry(0.75, 1.05, 32);
    this.auraRingGeo.rotateX(-Math.PI / 2);

    // --- Construction du Héros ---
    this.playerTiltGroup.rotation.x = SPRITE_TILT_X;
    this.playerRoot.add(this.playerTiltGroup);

    this.playerMat = new THREE.MeshStandardMaterial({
      roughness: 0.72,
      metalness: 0.1,
      transparent: false,
      alphaTest: 0.5,
      depthWrite: true,
      side: THREE.DoubleSide,
      emissive: new THREE.Color(0x000000),
      emissiveIntensity: 0,
    });
    enableSpriteLighting(this.playerMat, {
      heroMaskUniforms: this.heroMaskUniforms,
    });
    this.playerMesh = new THREE.Mesh(this.spriteGeo, this.playerMat);
    this.playerMesh.scale.set(HERO_WIDTH, HERO_HEIGHT, 1);
    this.playerMesh.castShadow = true;
    this.playerMesh.receiveShadow = false;
    this.playerMesh.frustumCulled = false;
    this.playerMesh.userData.skipSSAO = true;
    this.playerMesh.userData.isSprite25D = true;
    this.playerTiltGroup.add(this.playerMesh);

    // Squelette hiérarchique 3D du héros (`pelvis -> spine -> chest -> head/arms, legs`)
    // Hérite exactement du squash/stretch et du flip du corps sans aucune dérive
    this.heroRigRoot.name = 'HeroSkeletonRig';
    this.playerTiltGroup.add(this.heroRigRoot);

    const bones = {} as Record<HeroBoneId, THREE.Group>;
    for (const boneId of HERO_BONE_ORDER) {
      const g = new THREE.Group();
      g.name = `Bone_${boneId}`;
      bones[boneId] = g;
    }
    for (const boneId of HERO_BONE_ORDER) {
      const spec = HERO_SKELETON_SPEC[boneId];
      const g = bones[boneId];
      g.position.set(spec.restX, spec.restY, spec.restZ);
      if (spec.parent) {
        bones[spec.parent].add(g);
      } else {
        this.heroRigRoot.add(g);
      }
    }
    this.heroBones = bones;

    // Ancres hiérarchiques de la lanterne (strictement sur la DROITE du héros : ceinture & main droite)
    this.lanternBeltAnchor.name = 'LanternBeltAnchor';
    this.lanternBeltAnchor.position.set(0.015, 0.012, 0.012);
    this.heroBones.waist.add(this.lanternBeltAnchor);

    this.lanternHandAnchor.name = 'LanternHandAnchor';
    this.lanternHandAnchor.position.set(0.115, 0.045, 0.018);
    this.heroBones.rightHand.add(this.lanternHandAnchor);

    // 9 couches d'équipement PBR parentées à leurs os anatomiques avec pivot mécanique dédié
    const createEquipCutout = (
      boneId: HeroBoneId,
      renderOrder: number,
      mirrorMode: 'none' | 'left' | 'right' = 'none',
    ): HeroEquipCutoutEntry => {
      const pivot = new THREE.Group();
      pivot.name = `Socket_${boneId}_${renderOrder}`;
      pivot.visible = false;
      this.heroBones[boneId].add(pivot);

      const material = new THREE.MeshStandardMaterial({
        roughness: 0.62,
        metalness: 0.18,
        transparent: true,
        alphaTest: 0.28,
        depthWrite: false,
        side: THREE.DoubleSide,
        emissive: new THREE.Color(0x000000),
        emissiveIntensity: 0,
      });
      enableSpriteLighting(material);
      const mesh = new THREE.Mesh(this.glowGeo, material);
      mesh.frustumCulled = false;
      mesh.renderOrder = renderOrder;
      mesh.castShadow = false;
      mesh.receiveShadow = false;
      mesh.userData.skipSSAO = true;
      mesh.userData.isSprite25D = true;
      pivot.add(mesh);
      return {
        pivot,
        mesh,
        material,
        boneId,
        mirrorMode,
        lastItemId: '',
        lastRevision: -1,
        calibration: null,
        fit: null,
      };
    };
    this.equipCutouts = {
      armor: createEquipCutout('chest', 4, 'none'),
      helmet: createEquipCutout('head', 8, 'none'),
      shield: createEquipCutout('leftHand', 9, 'none'),
      weapon: createEquipCutout('rightHand', 10, 'none'),
    };

    // Couche d'occlusion arrière du casque/chapeau (passe derrière la tête pour entourer
    // naturellement le crâne et masquer proprement l'arrière des oreilles sans déborder)
    this.helmetBackPivot.name = 'Socket_head_back_occlusion';
    this.helmetBackPivot.visible = false;
    this.heroBones.head.add(this.helmetBackPivot);
    this.helmetBackMat = new THREE.MeshStandardMaterial({
      roughness: 0.78,
      metalness: 0.14,
      color: new THREE.Color(0x2c3442),
      transparent: true,
      opacity: 0.78,
      alphaTest: 0.25,
      depthWrite: false,
      side: THREE.DoubleSide,
    });
    enableSpriteLighting(this.helmetBackMat);
    this.helmetBackMesh = new THREE.Mesh(this.glowGeo, this.helmetBackMat);
    this.helmetBackMesh.frustumCulled = false;
    this.helmetBackMesh.renderOrder = 1;
    this.helmetBackMesh.userData.skipSSAO = true;
    this.helmetBackMesh.userData.isSprite25D = true;
    this.helmetBackPivot.add(this.helmetBackMesh);

    // Vraies sources lumineuses PointLight (atténuation quadratique physique decay = 2)
    // Remplacent TOUS les anciens faux halos additifs (lanterne, arme, bijou, compagnon, boss)
    this.playerLanternLight = new THREE.PointLight(0xffb454, 0, 12.5, 2);
    this.playerLanternLight.castShadow = false;
    this.playerLanternLight.visible = false;
    this.playerLanternLight.position.set(0.55, 1.15, 0.45);
    this.playerLanternLight.userData.skipSSAO = true;
    this.rootGroup.add(this.playerLanternLight);

    this.playerWeaponLight = new THREE.PointLight(0x5ce6ff, 0, 8.0, 2);
    this.playerWeaponLight.castShadow = false;
    this.playerWeaponLight.visible = false;
    this.playerWeaponLight.userData.skipSSAO = true;
    this.rootGroup.add(this.playerWeaponLight);

    this.companionLight = new THREE.PointLight(0x78e8ff, 2.0, 7.0, 2);
    this.companionLight.castShadow = false;
    this.companionLight.visible = true;
    this.companionLight.userData.skipSSAO = true;
    this.rootGroup.add(this.companionLight);

    this.enemyDynamicLight = new THREE.PointLight(0xff4c24, 0, 13.0, 2);
    this.enemyDynamicLight.castShadow = false;
    this.enemyDynamicLight.visible = false;
    this.enemyDynamicLight.userData.skipSSAO = true;
    this.rootGroup.add(this.enemyDynamicLight);

    // Lanterne 2.5D du héros montée dans `heroRigRoot` avec pivot suspendu sur l'anneau supérieur
    this.lanternGeo = new THREE.PlaneGeometry(1, 1);
    this.lanternGeo.translate(0, -0.5, 0);
    this.playerLanternMat = new THREE.MeshStandardMaterial({
      map: this.textures.getHeroLanternTexture(false),
      emissive: new THREE.Color(0xffb648),
      emissiveIntensity: 0,
      roughness: 0.38,
      metalness: 0.48,
      transparent: true,
      alphaTest: 0.25,
      depthWrite: false,
      side: THREE.DoubleSide,
    });
    enableSpriteLighting(this.playerLanternMat);
    this.playerLanternMesh = new THREE.Mesh(this.lanternGeo, this.playerLanternMat);
    this.playerLanternMesh.frustumCulled = false;
    this.playerLanternMesh.renderOrder = 11;
    this.playerLanternMesh.userData.skipSSAO = true;
    this.heroRigRoot.add(this.playerLanternMesh);

    this.capeCloth = new CapeClothMesh();
    // Attachée directement à playerRoot (repère vertical monde) pour vraie gravité,
    // plancher anti-sol exact et barrière dorsale derrière le plan incliné du héros.
    this.capeCloth.mesh.position.set(0, 0, 0);
    this.playerRoot.add(this.capeCloth.mesh);

    this.playerShadowMat = new THREE.MeshBasicMaterial({
      map: this.textures.getShadowTexture(),
      transparent: true,
      opacity: 0.36,
      depthWrite: false,
    });
    this.playerShadow = new THREE.Mesh(this.shadowGeo, this.playerShadowMat);
    this.playerShadow.position.y = 0.03;
    this.playerShadow.scale.set(1.04, 1, 0.72);
    this.playerShadow.renderOrder = 1;
    this.playerShadow.userData.skipSSAO = true;
    this.playerRoot.add(this.playerShadow);

    this.playerRegenMat = new THREE.MeshBasicMaterial({
      color: new THREE.Color(0.45 * 1.4, 1.0 * 1.4, 0.58 * 1.4),
      transparent: true,
      opacity: 0.62,
      depthWrite: false,
      side: THREE.DoubleSide,
    });
    this.playerRegenRing = new THREE.Mesh(this.auraRingGeo, this.playerRegenMat);
    this.playerRegenRing.position.y = 0.05;
    this.playerRegenRing.renderOrder = 2;
    this.playerRegenRing.visible = false;
    this.playerRegenRing.userData.skipSSAO = true;
    this.playerRoot.add(this.playerRegenRing);

    this.playerShieldMat = new THREE.MeshBasicMaterial({
      color: new THREE.Color(1.45, 1.15, 0.42),
      transparent: true,
      opacity: 0.72,
      depthWrite: false,
      blending: THREE.AdditiveBlending,
      side: THREE.DoubleSide,
    });
    this.playerShieldRing = new THREE.Mesh(this.auraRingGeo, this.playerShieldMat);
    this.playerShieldRing.position.y = 0.08;
    this.playerShieldRing.renderOrder = 3;
    this.playerShieldRing.visible = false;
    this.playerShieldRing.userData.skipSSAO = true;
    this.playerRoot.add(this.playerShieldRing);

    // Esprit félin doré-cyan s'élevant doucement lors de la séquence de mort du héros
    this.heroDeathSpiritMat = new THREE.MeshBasicMaterial({
      map: this.textures.getStarParticleTexture(),
      color: new THREE.Color(1.4, 1.85, 2.2),
      transparent: true,
      opacity: 0,
      depthWrite: false,
      blending: THREE.AdditiveBlending,
      side: THREE.DoubleSide,
    });
    this.heroDeathSpiritMesh = new THREE.Mesh(this.glowGeo, this.heroDeathSpiritMat);
    this.heroDeathSpiritMesh.rotation.x = SPRITE_TILT_X;
    this.heroDeathSpiritMesh.visible = false;
    this.heroDeathSpiritMesh.renderOrder = 12;
    this.heroDeathSpiritMesh.userData.skipSSAO = true;
    this.playerRoot.add(this.heroDeathSpiritMesh);

    this.rootGroup.add(this.playerRoot);

    // --- Construction du Compagnon Miaou-sprit 100 % 3D `.glb` ---
    this.companionRoot.add(this.companionPivot);

    this.companionRingGeo = new THREE.TorusGeometry(0.46, 0.045, 8, 24);
    this.companionRingGeo.rotateX(Math.PI * 0.5);
    this.companionRingMat = new THREE.MeshStandardMaterial({
      color: 0xffe478,
      emissive: new THREE.Color(0xffd24d),
      emissiveIntensity: 1.4,
      roughness: 0.25,
      metalness: 0.65,
    });
    this.companionRingMesh = new THREE.Mesh(this.companionRingGeo, this.companionRingMat);
    this.companionRingMesh.position.set(0, 1.12, 0);
    this.companionPivot.add(this.companionRingMesh);

    this.rebuildCompanion3DModel();

    this.companionHaloMat = new THREE.MeshBasicMaterial({
      map: this.textures.getParticleTexture(),
      color: new THREE.Color(0x78e8ff),
      transparent: true,
      opacity: 0.22,
      blending: THREE.AdditiveBlending,
      depthWrite: false,
      side: THREE.DoubleSide,
    });
    this.companionHaloMesh = new THREE.Mesh(this.glowGeo, this.companionHaloMat);
    this.companionHaloMesh.scale.set(1.85, 1.85, 1);
    this.companionHaloMesh.rotation.x = SPRITE_TILT_X;
    this.companionHaloMesh.renderOrder = 3;
    this.companionHaloMesh.userData.skipSSAO = true;
    this.companionRoot.add(this.companionHaloMesh);

    this.companionShadowMat = new THREE.MeshBasicMaterial({
      map: this.textures.getShadowTexture(),
      transparent: true,
      opacity: 0.24,
      depthWrite: false,
    });
    this.companionShadow = new THREE.Mesh(this.shadowGeo, this.companionShadowMat);
    this.companionShadow.position.y = 0.03;
    this.companionShadow.scale.set(0.44, 1, 0.3);
    this.companionShadow.renderOrder = 1;
    this.companionShadow.userData.skipSSAO = true;
    this.companionRoot.add(this.companionShadow);

    this.companionSparkleGeo = new THREE.OctahedronGeometry(0.085, 0);
    this.companionSparkleMat = new THREE.MeshBasicMaterial({
      color: 0xffffff,
      transparent: true,
      opacity: 0.85,
      blending: THREE.AdditiveBlending,
      depthWrite: false,
    });
    this.companionSparkles = new THREE.InstancedMesh(
      this.companionSparkleGeo,
      this.companionSparkleMat,
      COMPANION_SPARKLE_COUNT,
    );
    this.companionSparkles.frustumCulled = false;
    this.companionSparkles.renderOrder = 4;
    this.companionSparkles.userData.skipSSAO = true;
    for (let i = 0; i < COMPANION_SPARKLE_COUNT; i++) {
      this.companionSparkleLife[i] = 0;
      _sparkleDummy.position.set(0, -100, 0);
      _sparkleDummy.scale.setScalar(0.001);
      _sparkleDummy.updateMatrix();
      this.companionSparkles.setMatrixAt(i, _sparkleDummy.matrix);
      _sparkleColor.setHex(i % 2 === 0 ? 0x7aeaff : 0xffe484);
      this.companionSparkles.setColorAt(i, _sparkleColor);
    }
    this.companionSparkles.instanceMatrix.needsUpdate = true;
    if (this.companionSparkles.instanceColor) {
      this.companionSparkles.instanceColor.needsUpdate = true;
    }
    this.rootGroup.add(this.companionSparkles);

    this.rootGroup.add(this.companionRoot);
  }

  private rebuildCompanion3DModel(): void {
    if (this.companionModelRoot) {
      this.companionPivot.remove(this.companionModelRoot);
      for (const m of this.companionMaterials) {
        m.dispose();
      }
      this.companionMaterials = [];
      this.companionMixer = null;
      this.companionModelRoot = null;
      this.companionHaloSubNode = null;
    }

    const inst = sharedModelRegistry.instantiate('char_little_spirit', {
      targetHeight: 1.08,
      emissiveHex: 0x38bdf8,
      emissiveIntensity: 0.42,
      castShadow: true,
      receiveShadow: true,
      createMixer: true,
    });
    this.companionModelRoot = inst.root;
    this.companionHaloSubNode = inst.root.getObjectByName('spirit_halo') ?? null;
    this.companionMaterials = collectClonedStandardMaterials(inst.root);
    this.companionMixer = inst.mixer;
    if (inst.mixer && inst.animations.length > 0) {
      const idleClip = sharedModelRegistry.findAnimationClip(inst.animations, [
        'float',
        'idle',
        'fly',
        'walk',
      ]);
      if (idleClip) {
        inst.mixer.clipAction(idleClip).play();
      }
    }
    this.companionPivot.add(inst.root);
  }

  private ensureHeroClipTable(
    equipped: Record<EquipSlot, string>,
  ): Record<HeroAnimState, ResolvedSpriteClipSource> {
    const rev = this.textures.revision;
    if (
      this.heroClipsCache &&
      this.lastHeroRevision === rev &&
      this.lastHeroWeapon === equipped.weapon &&
      this.lastHeroShield === equipped.shield &&
      this.lastHeroHelmet === equipped.helmet &&
      this.lastHeroArmor === equipped.armor
    ) {
      return this.heroClipsCache;
    }

    this.lastHeroRevision = rev;
    this.lastHeroWeapon = equipped.weapon;
    this.lastHeroShield = equipped.shield;
    this.lastHeroHelmet = equipped.helmet;
    this.lastHeroArmor = equipped.armor;

    const table = {} as Record<HeroAnimState, ResolvedSpriteClipSource>;
    for (let i = 0; i < ALL_HERO_ANIM_STATES.length; i++) {
      const st = ALL_HERO_ANIM_STATES[i];
      table[st] = this.textures.resolveHeroClip(equipped, st);
    }
    this.heroClipsCache = table;
    return table;
  }

  private createEnemyVisual(enemy: EnemyInstance): EnemyVisual {
    const def = ENEMIES[enemy.typeId];
    const baseScale = def.spriteScale;
    const animSeed = enemy.homeX * 0.31 + enemy.homeZ * 0.47;
    const spec = resolveEnemyModelSpec(enemy.typeId, baseScale);
    const baseGlow = getEnemyBaseGlow(enemy.typeId);

    const root = new THREE.Group();
    root.name = `Enemy3D_${enemy.typeId}_${enemy.id}`;
    const modelPivot = new THREE.Group();
    root.add(modelPivot);

    const inst = sharedModelRegistry.instantiate(spec.key, {
      targetHeight: spec.targetHeight,
      tintHex: spec.tintHex,
      tintStrength: spec.tintStrength ?? 0.35,
      emissiveHex: baseGlow?.hex,
      emissiveIntensity: baseGlow?.intensity ?? 0,
      castShadow: true,
      receiveShadow: true,
      createMixer: true,
      enableLod: enemy.isBoss ? false : undefined,
    });
    const modelRoot = inst.root;
    modelPivot.add(modelRoot);

    // Couronne dorée 3D sur les Boss couronnés (Roi Rat, Capitaine Corsaire, Sphinx)
    if (spec.hasCrown) {
      const crownInst = sharedModelRegistry.instantiate('item_crown', {
        targetHeight: spec.targetHeight * 0.22,
        castShadow: true,
      });
      crownInst.root.position.set(0, spec.targetHeight * 0.96, 0);
      modelRoot.add(crownInst.root);
    }

    // Attache d'arbalète 3D sur l'os `handslot.r` du Squelette Arbalétrier
    if (spec.attachCrossbow) {
      let handBone: THREE.Object3D | null = null;
      modelRoot.traverse((obj) => {
        if (handBone) return;
        const lower = obj.name.toLowerCase();
        if (lower === 'handslot.r' || lower.includes('handslot.r') || lower.includes('hand_r')) {
          handBone = obj;
        }
      });
      const crossbowInst = sharedModelRegistry.instantiate('item_skeleton_crossbow', {
        targetHeight: 0.72,
        castShadow: true,
        receiveShadow: true,
      });
      if (handBone) {
        // Ajustement dans le repère de l'os KayKit `handslot.r`
        crossbowInst.root.scale.multiplyScalar(1 / Math.max(0.2, modelRoot.scale.x || 1));
        crossbowInst.root.position.set(0, 0.04, 0.14);
        crossbowInst.root.rotation.set(Math.PI * 0.06, 0, 0);
        (handBone as THREE.Object3D).add(crossbowInst.root);
      } else {
        crossbowInst.root.position.set(0.42, spec.targetHeight * 0.56, 0.34);
        modelRoot.add(crossbowInst.root);
      }
    }

    // Sous-nœuds articulés (os couvercle/langue du Mimic riggé, squelette du Gobelin, noyau du Golem de Glace)
    let mimicLidNode: THREE.Object3D | null = null;
    let mimicLidBaseRotX = 0;
    let mimicTongueNode: THREE.Object3D | null = null;
    let mimicTongueBaseRotX = 0;
    const mimicTongueMeshes: THREE.Object3D[] = [];
    let slimeRig: SlimeSegmentedRig | null = null;
    let goblinRig: GoblinSegmentedRig | null = null;
    let wolfRig: WolfSegmentedRig | null = null;
    let iceCoreNode: THREE.Object3D | null = null;
    if (enemy.typeId === 'mimic') {
      let fallbackLid: THREE.Object3D | null = null;
      modelRoot.traverse((obj) => {
        const lower = obj.name.toLowerCase();
        if (lower === 'chest_lid' || lower === 'lid_06') {
          mimicLidNode = obj;
          mimicLidBaseRotX = obj.rotation.x;
        } else if (!fallbackLid && (lower.includes('lid') || lower.includes('jaw'))) {
          fallbackLid = obj;
        }
        if (!mimicTongueNode && (lower === 'tonguebase_01' || lower === 'tongue1_02')) {
          mimicTongueNode = obj;
          mimicTongueBaseRotX = obj.rotation.x;
        }
        if (
          (obj as THREE.Mesh).isMesh &&
          (lower.includes('tongue') ||
            lower.includes('eye') ||
            lower === 'object_7' ||
            lower === 'object_15')
        ) {
          mimicTongueMeshes.push(obj);
        }
      });
      if (!mimicLidNode && fallbackLid) {
        mimicLidNode = fallbackLid;
        mimicLidBaseRotX = (fallbackLid as THREE.Object3D).rotation.x;
      }
      if (enemy.state === 'disguised') {
        if (mimicTongueNode) (mimicTongueNode as THREE.Object3D).scale.setScalar(0.001);
        for (const m of mimicTongueMeshes) m.visible = false;
      }
    } else if (enemy.typeId === 'slime_yarn') {
      slimeRig = extractSlimeSegmentedRig(modelRoot);
    } else if (enemy.typeId === 'mouse_goblin') {
      goblinRig = extractGoblinSegmentedRig(modelRoot);
    } else if (enemy.typeId === 'thorn_wolf' || enemy.typeId === 'boss_sand_sphinx') {
      wolfRig = extractWolfSegmentedRig(modelRoot);
    } else if (enemy.typeId === 'frost_golem' || enemy.typeId === 'boss_frost_colossus') {
      iceCoreNode = modelRoot.getObjectByName('ice_core') ?? null;
    }

    const materials = collectClonedStandardMaterials(modelRoot);
    const baseColors = materials.map((m) => m.color.clone());

    const clipsByState: Partial<Record<EnemyAnimState, THREE.AnimationClip>> = {};
    if (inst.animations.length > 0) {
      if (enemy.typeId === 'fishbone_skeleton') {
        clipsByState.idle =
          sharedModelRegistry.findAnimationClip(inst.animations, ['idle', 'stand']) ?? undefined;
        clipsByState.move =
          sharedModelRegistry.findAnimationClip(inst.animations, ['running_a', 'walking_a', 'run', 'walk']) ??
          clipsByState.idle;
        clipsByState.windup =
          sharedModelRegistry.findAnimationClip(inst.animations, ['2h_ranged_aiming', '1h_ranged_aiming', 'aim']) ??
          clipsByState.idle;
        clipsByState.attack =
          sharedModelRegistry.findAnimationClip(inst.animations, ['2h_ranged_shoot', '1h_ranged_shoot', 'shoot', 'attack']) ??
          clipsByState.windup;
        clipsByState.hurt =
          sharedModelRegistry.findAnimationClip(inst.animations, ['hit_a', 'hit', 'hurt'], false) ??
          clipsByState.idle;
        clipsByState.death =
          sharedModelRegistry.findAnimationClip(inst.animations, ['death_a', 'death', 'die'], false) ??
          undefined;
      } else if (enemy.typeId === 'boss_dragon_claw') {
        // Utilise exclusivement le clip sur place `Walk` (le clip `Landing` déplace Root Bone_149 à Z = -150 hors de l'arène)
        const walkClip =
          sharedModelRegistry.findAnimationClip(inst.animations, ['walk', 'idle', 'hover'], false) ??
          inst.animations[0];
        clipsByState.idle = walkClip;
        clipsByState.move = walkClip;
        clipsByState.windup = walkClip;
        clipsByState.attack = walkClip;
        clipsByState.hurt = walkClip;
        clipsByState.death =
          sharedModelRegistry.findAnimationClip(inst.animations, ['death', 'die'], false) ??
          undefined;
      } else {
        clipsByState.idle =
          sharedModelRegistry.findAnimationClip(inst.animations, ['idle', 'stand', 'breath', 'metarig']) ??
          undefined;
        clipsByState.move =
          sharedModelRegistry.findAnimationClip(inst.animations, ['run', 'walk', 'gallop', 'swim', 'fly', 'jump', 'metarig']) ??
          clipsByState.idle;
        clipsByState.attack =
          sharedModelRegistry.findAnimationClip(inst.animations, ['bite_front', 'attack', 'bite', 'slash', 'punch', 'jump', 'metarig']) ??
          clipsByState.move;
        clipsByState.windup =
          sharedModelRegistry.findAnimationClip(inst.animations, ['jump', 'windup', 'prepare', 'attack', 'bite_front'], false) ??
          clipsByState.attack ??
          clipsByState.idle;
        clipsByState.hurt =
          sharedModelRegistry.findAnimationClip(inst.animations, ['hitrecieve', 'hit', 'hurt', 'react'], false) ??
          clipsByState.idle;
        clipsByState.death =
          sharedModelRegistry.findAnimationClip(inst.animations, ['death', 'die'], false) ??
          undefined;
      }
    }

    let activeAction: THREE.AnimationAction | null = null;
    if (inst.mixer && clipsByState.idle && !slimeRig) {
      activeAction = inst.mixer.clipAction(clipsByState.idle);
      if (
        enemy.typeId === 'boss_dragon_claw' ||
        enemy.typeId === 'frost_golem' ||
        enemy.typeId === 'boss_frost_colossus'
      ) {
        activeAction.timeScale = 0.45;
      }
      activeAction.play();
    }

    const shadowMat = new THREE.MeshBasicMaterial({
      map: this.textures.getShadowTexture(),
      transparent: true,
      opacity: 0.38,
      depthWrite: false,
    });
    const shadowMesh = new THREE.Mesh(this.shadowGeo, shadowMat);
    shadowMesh.position.y = 0.03;
    shadowMesh.scale.set(enemy.radius * 1.05, 1, enemy.radius * 0.78);
    shadowMesh.renderOrder = 1;
    shadowMesh.userData.skipSSAO = true;
    root.add(shadowMesh);

    const frostRingMat = this.sharedEnemyFrostRingMat;
    const frostRing = new THREE.Mesh(this.auraRingGeo, frostRingMat);
    frostRing.position.y = 0.05;
    frostRing.scale.set(enemy.radius * 1.15, 1, enemy.radius * 1.15);
    frostRing.renderOrder = 2;
    frostRing.visible = false;
    frostRing.userData.skipSSAO = true;
    root.add(frostRing);

    let bossAuraRing: THREE.Mesh | null = null;
    let bossAuraMat: THREE.MeshBasicMaterial | null = null;
    if (enemy.isBoss) {
      bossAuraMat = new THREE.MeshBasicMaterial({
        color: new THREE.Color(1.45, 0.22, 0.3),
        transparent: true,
        opacity: 0.78,
        depthWrite: false,
        side: THREE.DoubleSide,
      });
      bossAuraRing = new THREE.Mesh(this.auraRingGeo, bossAuraMat);
      bossAuraRing.position.y = 0.055;
      bossAuraRing.scale.set(enemy.radius * 1.55, 1, enemy.radius * 1.55);
      bossAuraRing.renderOrder = 2;
      bossAuraRing.visible = false;
      bossAuraRing.userData.skipSSAO = true;
      root.add(bossAuraRing);
    }

    // Barre de vie discrète flottant proprement au-dessus du modèle 3D
    const hpGroup = new THREE.Group();
    hpGroup.position.set(0, spec.targetHeight + 0.55, 0);
    hpGroup.rotation.x = SPRITE_TILT_X;

    const hpBgMat = this.sharedEnemyHpBgMat;
    const hpBgMesh = new THREE.Mesh(this.hpBgGeo, hpBgMat);
    hpBgMesh.renderOrder = 10;
    hpBgMesh.userData.skipSSAO = true;
    hpGroup.add(hpBgMesh);

    const hpFillMat = new THREE.MeshBasicMaterial({
      color: 0xe63946,
      transparent: true,
      opacity: 0.95,
      depthWrite: false,
      side: THREE.DoubleSide,
    });
    const hpFillMesh = new THREE.Mesh(this.hpFillGeo, hpFillMat);
    hpFillMesh.position.set(-HP_BAR_WIDTH * 0.5, 0, 0.01);
    hpFillMesh.renderOrder = 11;
    hpFillMesh.userData.skipSSAO = true;
    hpGroup.add(hpFillMesh);

    const statusPips: THREE.Mesh[] = [];
    const statusPipMats: THREE.MeshBasicMaterial[] = [];
    for (let i = 0; i < MAX_ENEMY_STATUS_PIPS; i++) {
      const pipMat = new THREE.MeshBasicMaterial({
        color: 0xffffff,
        transparent: true,
        opacity: 0.95,
        depthWrite: false,
        side: THREE.DoubleSide,
      });
      const pipMesh = new THREE.Mesh(this.statusPipGeo, pipMat);
      pipMesh.position.set(0, HP_BAR_HEIGHT + 0.16, 0.02);
      pipMesh.renderOrder = 12;
      pipMesh.visible = false;
      pipMesh.userData.skipSSAO = true;
      hpGroup.add(pipMesh);
      statusPips.push(pipMesh);
      statusPipMats.push(pipMat);
    }

    hpGroup.visible = false;
    root.add(hpGroup);

    const initialYaw = enemy.facingX < 0 ? -Math.PI * 0.5 : Math.PI * 0.5;
    modelPivot.rotation.y = initialYaw;
    root.position.set(enemy.x, 0, enemy.z);

    this.rootGroup.add(root);

    return {
      id: enemy.id,
      typeId: enemy.typeId,
      modelKey: spec.key,
      isFallback: inst.isFallback,
      needsModelUpgrade: false,
      phase: enemy.phase,
      activeState: 'idle',
      lastStateName: enemy.state,
      root,
      modelPivot,
      modelRoot,
      materials,
      baseColors,
      mixer: inst.mixer,
      clipsByState,
      hasEmbeddedClips: Object.keys(clipsByState).length > 0,
      activeAction,
      shadowMesh,
      shadowMat,
      hpGroup,
      hpFillMesh,
      hpFillMat,
      hpBgMat,
      statusPips,
      statusPipMats,
      bossAuraRing,
      bossAuraMat,
      frostRing,
      frostRingMat,
      facingYaw: initialYaw,
      baseScale,
      modelHeight: spec.targetHeight,
      animSeed,
      phase2TransitionTimer: 0,
      mimicLidNode,
      mimicLidBaseRotX,
      mimicTongueNode,
      mimicTongueBaseRotX,
      mimicTongueMeshes,
      slimeRig,
      goblinRig,
      wolfRig,
      iceCoreNode,
      ratSwarm: null,
      lastTintHex: -1,
      lastEmissiveHex: -1,
      lastEmissiveInt: -1,
      isCulled: false,
    };
  }

  private createRatKingSwarmVisual(): RatKingSwarmVisual {
    const group = new THREE.Group();
    group.name = 'RatKingInstancedSwarm';
    const disposables: Array<{ dispose(): void }> = [];

    const mouseKeys: readonly ModelKey[] = ['char_mouse_1', 'char_mouse_2', 'char_mouse_3'];
    const mouseTints = [0x9c92a8, 0xb8a389, 0x6f6880];
    const mouseBatches: THREE.InstancedMesh[] = [];
    const mouseScaleFactors: number[] = [];
    const mouseOffsetYs: number[] = [];
    const totalMice = mouseKeys.length * RAT_SWARM_PER_VARIANT;
    const mouseSeeds = new Float32Array(totalMice * 3);

    for (let v = 0; v < mouseKeys.length; v++) {
      const bp = sharedModelRegistry.getInstancedBlueprint(mouseKeys[v], 0.58 + v * 0.06);
      const clonedMat = bp.material.clone();
      if ((clonedMat as THREE.MeshStandardMaterial).isMeshStandardMaterial) {
        const std = clonedMat as THREE.MeshStandardMaterial;
        std.color.lerp(new THREE.Color(mouseTints[v]), 0.35);
      }
      disposables.push(clonedMat);

      const instMesh = new THREE.InstancedMesh(bp.geometry, clonedMat, RAT_SWARM_PER_VARIANT);
      instMesh.castShadow = true;
      instMesh.receiveShadow = true;
      instMesh.frustumCulled = false;

      for (let i = 0; i < RAT_SWARM_PER_VARIANT; i++) {
        const globalIdx = v * RAT_SWARM_PER_VARIANT + i;
        const baseAngle = (globalIdx / totalMice) * Math.PI * 2;
        const radius = 2.3 + (((globalIdx * 37) % 100) / 100) * 2.1;
        const speed = (1.35 + ((globalIdx * 53) % 100) / 100 * 1.1) * (globalIdx % 2 === 0 ? 1 : -1);
        mouseSeeds[globalIdx * 3] = baseAngle;
        mouseSeeds[globalIdx * 3 + 1] = radius;
        mouseSeeds[globalIdx * 3 + 2] = speed;

        _swarmDummy.position.set(
          Math.cos(baseAngle) * radius,
          bp.offsetY,
          Math.sin(baseAngle) * radius,
        );
        _swarmDummy.rotation.set(0, baseAngle + Math.PI * 0.5, 0);
        _swarmDummy.scale.setScalar(bp.scaleFactor);
        _swarmDummy.updateMatrix();
        instMesh.setMatrixAt(i, _swarmDummy.matrix);
      }
      instMesh.instanceMatrix.needsUpdate = true;

      group.add(instMesh);
      mouseBatches.push(instMesh);
      mouseScaleFactors.push(bp.scaleFactor);
      mouseOffsetYs.push(bp.offsetY);
    }

    // 6 vrais modèles 3D de Fromages (2× chaque variante prop_cheese_1 / 2 / 3) pour les cinématiques début & fin
    const cheeseGroup = new THREE.Group();
    cheeseGroup.name = 'RatKingCinematicCheeses';
    const cheeseKeys: readonly ModelKey[] = [
      'prop_cheese_1',
      'prop_cheese_2',
      'prop_cheese_3',
      'prop_cheese_1',
      'prop_cheese_2',
      'prop_cheese_3',
    ];
    const cheeses: THREE.Object3D[] = [];
    for (let c = 0; c < cheeseKeys.length; c++) {
      const cInst = sharedModelRegistry.instantiate(cheeseKeys[c], {
        targetHeight: 0.52 + (c % 3) * 0.08,
        emissiveHex: 0x7a5210,
        emissiveIntensity: 0.22,
        castShadow: true,
        receiveShadow: true,
      });
      const angle = (c / cheeseKeys.length) * Math.PI * 2;
      cInst.root.position.set(Math.cos(angle) * 2.1, 0.2, Math.sin(angle) * 2.1);
      cheeseGroup.add(cInst.root);
      cheeses.push(cInst.root);
    }
    cheeseGroup.visible = false;
    group.add(cheeseGroup);

    return {
      group,
      mouseBatches,
      mouseScaleFactors,
      mouseOffsetYs,
      mouseSeeds,
      cheeseGroup,
      cheeses,
      disposables,
    };
  }

  private disposeEnemyVisual(vis: EnemyVisual): void {
    this.rootGroup.remove(vis.root);
    vis.mixer?.stopAllAction();
    for (const mat of vis.materials) {
      mat.dispose();
    }
    vis.shadowMat.dispose();
    if (vis.hpBgMat !== this.sharedEnemyHpBgMat) {
      vis.hpBgMat.dispose();
    }
    vis.hpFillMat.dispose();
    for (const pipMat of vis.statusPipMats) {
      pipMat.dispose();
    }
    if (vis.frostRingMat !== this.sharedEnemyFrostRingMat) {
      vis.frostRingMat.dispose();
    }
    vis.bossAuraMat?.dispose();
    if (vis.ratSwarm) {
      for (const d of vis.ratSwarm.disposables) {
        d.dispose();
      }
      vis.ratSwarm = null;
    }
  }

  /**
   * Recharge à chaud Miaou-sprit et planifie la mise à niveau progressive (budgetée par frame)
   * des ennemis/boss 3D dès la résolution de `sharedModelRegistry.preloadAll()`, évitant tout
   * pic de 15–30 ms lié à la destruction et recréation synchrone de 15 ennemis sur une seule frame.
   */
  public setCamera(camera: THREE.PerspectiveCamera | null): void {
    this.camera = camera;
  }

  public setViewportAspect(aspect: number | null): void {
    this.customAspectRatio = aspect;
  }

  public getLastFrameInstantiationCount(): number {
    return this.lastInstantiationsInFrame;
  }

  public getFrustumBoundsAt(
    dzFocus: number,
    cullZoom = 1,
    pad = 0.8,
  ): {
    minDz: number;
    maxDz: number;
    maxAbsDx: number;
    maxRadial: number;
    aspectHorizScale: number;
  } {
    const camAspect =
      this.customAspectRatio !== null && this.customAspectRatio > 0
        ? this.customAspectRatio
        : this.camera && this.camera.aspect > 0
          ? this.camera.aspect
          : 16 / 9;
    const camFovDeg =
      this.camera && this.camera.fov > 0
        ? this.camera.fov
        : camAspect < 1.2
          ? Math.min(54, 38 / Math.max(0.65, camAspect * 0.85))
          : 38;
    const halfVertTan = Math.tan(THREE.MathUtils.degToRad(camFovDeg * 0.5));
    const halfHorizTan = halfVertTan * camAspect;
    const refHalfHorizTan16x9 =
      Math.tan(THREE.MathUtils.degToRad(19)) * (16 / 9);
    const aspectHorizScale = Math.max(
      0.75,
      halfHorizTan / refHalfHorizTan16x9,
    );
    const camDepthAtZ =
      (25.3 + Math.max(0, -dzFocus) * 0.686) * cullZoom;
    const minDz = -26.5 * cullZoom - pad;
    const maxDz = 14.5 * cullZoom + pad;
    const maxAbsDx = camDepthAtZ * halfHorizTan + 4.0 * cullZoom + pad;
    const maxRadial = 34.5 * cullZoom + pad;
    return { minDz, maxDz, maxAbsDx, maxRadial, aspectHorizScale };
  }

  public refresh3DModels(state?: GameState): void {
    this.rebuildCompanion3DModel();
    for (const vis of this.enemies.values()) {
      vis.needsModelUpgrade = true;
    }
    for (const vis of this.cachedEnemyVisuals.values()) {
      vis.needsModelUpgrade = true;
    }
    if (state) {
      this.updateCompanion(state, 0);
      this.updateEnemies(state, 0);
    }
  }

  /**
   * Rafraîchit à chaud les sprites 2D du Héros et ses couches d'équipement multi-angles.
   */
  public refreshTextures(state?: GameState): void {
    this.heroClipsCache = null;
    this.lastHeroRevision = -1;
    this.lastCapeRevision = -1;

    for (const eq of Object.values(this.equipCutouts)) {
      eq.lastRevision = -1;
      eq.calibration = null;
      eq.fit = null;
    }

    const lanternTex = this.textures.getHeroLanternTexture(this.lanternTexLit);
    this.playerLanternMat.map = lanternTex;
    this.playerLanternMat.emissiveMap = this.lanternTexLit ? lanternTex : null;
    this.playerLanternMat.needsUpdate = true;

    if (state) {
      this.updatePlayer(state, 0);
      this.updateCompanion(state, 0);
      this.updateEnemies(state, 0);
    }
  }

  private syncBoneEquipment(
    key: HeroEquipCutoutKey,
    itemId: string,
    showSocketEquip: boolean,
    rev: number,
  ): void {
    const entry = this.equipCutouts[key];
    if (!showSocketEquip || !itemId) {
      entry.pivot.visible = false;
      return;
    }
    if (entry.lastItemId !== itemId || entry.lastRevision !== rev) {
      entry.lastItemId = itemId;
      entry.lastRevision = rev;
      const resolved = this.textures.getNormalizedEquipmentOverlay(itemId);
      if (resolved) {
        entry.calibration = resolved.calibration;
        entry.fit = resolved.fit;
        entry.material.map = resolved.texture;
        entry.material.roughness = resolved.calibration.pbr.roughness;
        entry.material.metalness = resolved.calibration.pbr.metalness;
        entry.material.emissiveMap =
          resolved.calibration.pbr.emissiveHex !== undefined ? resolved.texture : null;
        entry.material.needsUpdate = true;
      } else {
        entry.calibration = null;
        entry.fit = null;
        entry.material.map = null;
        entry.material.emissiveMap = null;
        entry.material.needsUpdate = true;
      }
    }
    if (!entry.material.map || !entry.calibration || !entry.fit) {
      entry.pivot.visible = false;
      return;
    }
    const cal = entry.calibration;
    const fit = entry.fit;
    const mirrorSign =
      entry.mirrorMode === 'left'
        ? (cal.leftMirrorSign ?? 1)
        : entry.mirrorMode === 'right'
          ? (cal.rightMirrorSign ?? 1)
          : 1;

    entry.pivot.visible = true;
    entry.pivot.position.set(cal.offsetX, cal.offsetY, cal.offsetZ);
    entry.pivot.rotation.z = cal.baseRotZ;
    entry.pivot.scale.set(mirrorSign, 1, 1);

    entry.mesh.position.set(fit.meshOffsetX, fit.meshOffsetY, 0);
    entry.mesh.scale.set(fit.quadW, fit.quadH, 1);
  }

  private updatePlayer(
    state: GameState,
    dt: number,
    shipDeck?: DeckAnchorsLike | null,
    weather?: CapeWeatherWind,
  ): void {
    const p = state.player;
    this.playerRoot.visible = true;

    const shipMode = state.ship.mode;
    const isOnDeck =
      state.zoneId === 'overworld' &&
      (Boolean(p.onShipDeck) || shipMode === 'sailing' || shipMode === 'docking');
    const isShipJumping =
      state.zoneId === 'overworld' &&
      (shipMode === 'boarding' || shipMode === 'disembarking');

    const inDungeon = state.zoneId !== 'overworld';
    const portalTr = state.portalTransition;
    const isPortalWalking = Boolean(portalTr);

    const speed = Math.hypot(p.vx, p.vz);
    const isDeathSequence = Boolean(state.deathSequence);
    const isDead = isDeathSequence || p.hp <= 0 || state.screen === 'defeat';
    const deathProgress = state.deathSequence
      ? Math.max(0, Math.min(1, state.deathSequence.elapsed / Math.max(0.1, state.deathSequence.duration)))
      : isDead
        ? 1
        : 0;
    const isMoving =
      !isDead &&
      !isOnDeck &&
      !isShipJumping &&
      (speed > 0.35 || isPortalWalking);

    // Synchronise finement la cadence de foulée à la vitesse réelle au sol (plus posée et naturelle)
    const maxWalkSpeed = 7.4;
    const effectiveSpeed = isPortalWalking ? Math.max(speed, 4.2) : speed;
    const rawSpeedRatio = isMoving ? Math.max(0.22, Math.min(1.15, effectiveSpeed / maxWalkSpeed)) : 0;
    this.smoothedSpeedRatio += (rawSpeedRatio - this.smoothedSpeedRatio) * Math.min(1, dt * 10);
    if (isMoving) {
      this.walkClock += dt * (4.6 * Math.max(0.35, this.smoothedSpeedRatio));
      this.walkStridePhase += dt * (effectiveSpeed * 1.12);
      this.walkSheetPhase += dt * (11.5 * Math.max(0.35, this.smoothedSpeedRatio));
    } else {
      this.idleBreathClock += dt;
    }

    // Suivi sans allocation de la durée totale des actions ponctuelles (combo, roulade, impact)
    if (
      p.attackAnimTimer > this.prevAttackAnimTimer + 1e-4 ||
      (p.attackAnimTimer > 0 && p.comboStep !== this.prevComboStep)
    ) {
      this.activeAttackTotalDuration = Math.max(0.08, p.attackAnimTimer);
      this.heroAnimCursor.elapsed = 0;
      this.heroAnimCursor.frameIndex = 0;
      this.heroAnimCursor.finished = false;
    }
    this.prevAttackAnimTimer = p.attackAnimTimer;
    this.prevComboStep = p.comboStep;

    if (p.dodgeTimer > this.prevDodgeTimer + 1e-4) {
      this.activeDodgeTotalDuration = Math.max(0.08, p.dodgeTimer);
      this.heroAnimCursor.elapsed = 0;
      this.heroAnimCursor.frameIndex = 0;
      this.heroAnimCursor.finished = false;
    }
    this.prevDodgeTimer = p.dodgeTimer;

    if (p.hitFlashTimer > this.prevHitFlashTimer + 1e-4) {
      this.activeHurtTotalDuration = Math.max(0.06, p.hitFlashTimer);
      this.heroAnimCursor.elapsed = 0;
      this.heroAnimCursor.frameIndex = 0;
      this.heroAnimCursor.finished = false;
    }
    this.prevHitFlashTimer = p.hitFlashTimer;

    // Sélection de l'état d'animation sémantique 30 FPS du héros
    let heroState: HeroAnimState = 'idle';
    if (isDead) {
      heroState = 'death';
    } else if (isOnDeck) {
      heroState = 'deck_idle';
    } else if (isShipJumping) {
      heroState = 'jump';
    } else if (p.dodgeTimer > 0) {
      heroState = 'roll';
    } else if (p.attackAnimTimer > 0) {
      heroState = 'attack';
    } else if (p.hitFlashTimer > 0 && !isMoving) {
      heroState = 'hurt';
    } else if (isMoving) {
      heroState = 'walk';
    }
    this.activeHeroState = heroState;

    const heroClips = this.ensureHeroClipTable(p.equipped);
    const activeClipSource = heroClips[heroState];

    let frameIdx = 0;
    if (heroState === 'roll') {
      const rollProgress = Math.max(
        0,
        Math.min(1, 1 - p.dodgeTimer / this.activeDodgeTotalDuration),
      );
      this.heroAnimCursor.clipId = activeClipSource.clip.id;
      this.heroAnimCursor.elapsed =
        (rollProgress * activeClipSource.frameCount) / activeClipSource.clip.fps;
      frameIdx = sampleOneShotProgressFrame(rollProgress, activeClipSource.frameCount);
      this.heroAnimCursor.frameIndex = frameIdx;
      this.heroAnimCursor.finished = rollProgress >= 1 - 1e-4;
    } else if (heroState === 'attack') {
      const atkProgress = Math.max(
        0,
        Math.min(1, 1 - p.attackAnimTimer / this.activeAttackTotalDuration),
      );
      this.heroAnimCursor.clipId = activeClipSource.clip.id;
      this.heroAnimCursor.elapsed =
        (atkProgress * activeClipSource.frameCount) / activeClipSource.clip.fps;
      frameIdx = sampleOneShotProgressFrame(atkProgress, activeClipSource.frameCount);
      this.heroAnimCursor.frameIndex = frameIdx;
      this.heroAnimCursor.finished = atkProgress >= 1 - 1e-4;
    } else if (heroState === 'hurt') {
      const hurtProgress = Math.max(
        0,
        Math.min(1, 1 - p.hitFlashTimer / this.activeHurtTotalDuration),
      );
      this.heroAnimCursor.clipId = activeClipSource.clip.id;
      frameIdx = sampleOneShotProgressFrame(hurtProgress, activeClipSource.frameCount);
      this.heroAnimCursor.frameIndex = frameIdx;
      this.heroAnimCursor.finished = hurtProgress >= 1 - 1e-4;
    } else if (heroState === 'death') {
      this.heroAnimCursor.clipId = activeClipSource.clip.id;
      frameIdx = sampleOneShotProgressFrame(deathProgress, activeClipSource.frameCount);
      this.heroAnimCursor.frameIndex = frameIdx;
      this.heroAnimCursor.finished = deathProgress >= 1 - 1e-4;
    } else if (heroState === 'jump') {
      const tr = state.ship.transition;
      const jumpProgress = tr
        ? Math.max(0, Math.min(1, tr.elapsed / Math.max(0.01, tr.duration)))
        : 0.5;
      this.heroAnimCursor.clipId = activeClipSource.clip.id;
      frameIdx = sampleOneShotProgressFrame(jumpProgress, activeClipSource.frameCount);
      this.heroAnimCursor.frameIndex = frameIdx;
      this.heroAnimCursor.finished = jumpProgress >= 1 - 1e-4;
    } else {
      frameIdx = advanceSpriteAnimCursor(
        this.heroAnimCursor,
        activeClipSource.clip,
        activeClipSource.frameCount,
        dt,
      );
    }

    // Sur les planches HD chargées en jeu réel :
    // - au repos : cadence plus calme et variée (pauses naturelles avant un léger mouvement d'oreilles)
    // - en marche : cadence des jambes/pieds plus posée et synchronisée à la vitesse réelle
    let renderedFrameIdx = frameIdx;
    if (
      this.textures.isHdLoaded &&
      activeClipSource.mode === 'uv-grid' &&
      activeClipSource.frameCount > 8
    ) {
      if (heroState === 'idle' || heroState === 'deck_idle') {
        if (this.idleTwitchProgress >= 0) {
          this.idleTwitchProgress += dt * 0.56;
          if (this.idleTwitchProgress >= 1) {
            this.idleTwitchProgress = -1;
            this.idleCycleCounter += 1;
            // Pause variable (~4.2 s à 7.1 s) pour éviter toute boucle nerveuse/répétitive
            const variedGap = 4.2 + ((this.idleCycleCounter * 1.37) % 2.9);
            this.idleTwitchCooldown = variedGap;
          } else {
            renderedFrameIdx = Math.min(
              activeClipSource.frameCount - 1,
              Math.floor(this.idleTwitchProgress * activeClipSource.frameCount),
            );
          }
        } else {
          this.idleTwitchCooldown -= dt;
          if (this.idleTwitchCooldown <= 0) {
            this.idleTwitchProgress = 0;
          }
          // Respiration très lente sur les premières frames calmes (sans tic répété d'oreilles)
          const calmSpan = Math.min(6, activeClipSource.frameCount - 1);
          const wave = 0.5 - 0.5 * Math.cos(this.idleBreathClock * 1.15);
          renderedFrameIdx = Math.round(wave * calmSpan);
        }
      } else if (heroState === 'walk') {
        renderedFrameIdx =
          Math.floor(this.walkSheetPhase) % Math.max(1, activeClipSource.frameCount);
      }
    }

    // Résolution 8 directions complètes du Héros 2D (`S, SE, E, NE, N [dos], NW, W, SW`)
    const dir8: HeroDirection8 = p.dir8 ?? 'S';
    this.activeHeroDir8 = dir8;
    const dirDesc = HERO_DIRECTION_DESCRIPTORS[dir8];

    if (dirDesc.isBackView) {
      const backFrame = Math.floor(this.walkSheetPhase) % 8;
      const backTex = this.textures.getHeroBackBodyTexture(heroState, backFrame);
      if (this.playerMat.map !== backTex) {
        const needsCompile = !this.playerMat.map;
        this.playerMat.map = backTex;
        if (needsCompile) {
          this.playerMat.needsUpdate = true;
        }
      }
    } else {
      bindResolvedFrameToMaterial(
        activeClipSource,
        renderedFrameIdx,
        this.heroUvBinding,
        this.heroUvRect,
        this.playerMat,
        false,
        null,
      );
      // Pré-génération incrémentale (1 frame/trame après démarrage) des 16 sprites de dos
      // pour éviter tout micro-stutter lors de la première marche vers le Nord.
      if (dt > 0 && this.animTime > 0.45 && this.heroBackPrewarmStep < 16) {
        const step = this.heroBackPrewarmStep++;
        this.textures.getHeroBackBodyTexture(step < 8 ? 'idle' : 'walk', step % 8);
      }
    }

    // Position ancrée au sol, au pont du voilier (repère local transformé) ou sur l'arc de saut
    if (isOnDeck && shipDeck) {
      this.playerRoot.position.set(
        shipDeck.heroWorldPos.x,
        shipDeck.heroWorldPos.y,
        shipDeck.heroWorldPos.z,
      );
      this.playerTiltGroup.rotation.z = -shipDeck.deckRoll * 0.35;
      this.playerShadow.visible = true;
      this.playerShadow.position.y = 0.028;
      this.playerShadow.scale.set(0.96, 1, 0.66);
    } else if (isShipJumping) {
      const elevY = p.elevationY ?? 0;
      this.playerRoot.position.set(p.x, elevY, p.z);
      this.playerTiltGroup.rotation.z = 0;
      this.playerShadow.visible = elevY < 0.25;
      this.playerShadow.position.y = Math.max(0.03, -elevY + 0.03);
      const sScale = Math.max(0.35, 1 - elevY * 0.22);
      this.playerShadow.scale.set(1.04 * sScale, 1, 0.72 * sScale);
    } else {
      this.playerRoot.position.set(p.x, p.elevationY ?? 0, p.z);
      this.playerTiltGroup.rotation.z = 0;
      this.playerShadow.visible = true;
      this.playerShadow.position.y = 0.03;
      this.playerShadow.scale.set(1.04, 1, 0.72);
    }

    // Retournement 180° façon feuille rigide synchronisé aux 8 directions
    const targetFlip: 1 | -1 = dirDesc.isLeftFacing ? -1 : 1;
    stepPaperFlipOvershoot(this.playerFlipOvershoot, targetFlip, dt, 0.16);
    this.playerFlipX = this.playerFlipOvershoot.scaleX;
    this.playerMesh.rotation.y = 0;

    // Squash & stretch expressif selon l'action (ligne de sol pieds préservée)
    let sx = HERO_WIDTH;
    let sy = HERO_HEIGHT;
    let bounceY = 0;
    let portalScale = 1;

    if (portalTr) {
      const pt = Math.max(0, Math.min(1, portalTr.elapsed / Math.max(0.05, portalTr.duration)));
      if (portalTr.phase === 'entering') {
        portalScale = Math.max(0.28, 1 - pt * pt * 0.68);
      } else {
        const emerge = 1 - Math.pow(1 - pt, 2);
        portalScale = 0.35 + emerge * 0.65;
      }
    }

    if (isOnDeck) {
      const seaBreath = Math.sin(this.animTime * 2.4) * 0.02;
      sx = HERO_WIDTH * (1 - seaBreath * 0.45);
      sy = HERO_HEIGHT * (1 + seaBreath);
      bounceY = 0;
    } else if (isShipJumping) {
      const tr = state.ship.transition;
      const t = tr ? Math.min(1, tr.elapsed / Math.max(0.01, tr.duration)) : 0.5;
      const stretch = Math.sin(t * Math.PI) * 0.14;
      sx = HERO_WIDTH * (1 - stretch * 0.55);
      sy = HERO_HEIGHT * (1 + stretch);
      bounceY = 0;
    } else if (heroState === 'death') {
      // Séquence de mort du héros (~2.0 s) : choc -> bascule latérale -> affaissement au sol
      const stagger = deathProgress < 0.25 ? Math.sin((deathProgress / 0.25) * Math.PI) * 0.08 : 0;
      const fallT = Math.max(0, Math.min(1, (deathProgress - 0.18) / 0.58));
      const fallEase = fallT * fallT * (3 - 2 * fallT);
      sx = HERO_WIDTH * (1.0 + fallEase * 0.1 + stagger);
      sy = HERO_HEIGHT * (1.0 - fallEase * 0.26 - stagger * 0.5);
      bounceY = stagger * 0.16 - fallEase * 0.18;
      this.playerTiltGroup.rotation.z = -fallEase * 1.18 * targetFlip;
      this.playerShadow.scale.set(1.04 + fallEase * 0.55, 1, 0.72 + fallEase * 0.25);
    } else if (heroState === 'roll') {
      const sq = 1 + Math.sin(this.animTime * 28) * 0.1;
      sx = HERO_WIDTH * 0.96 * sq;
      sy = (HERO_HEIGHT * 0.88) / sq;
      bounceY = 0.22;
    } else if (heroState === 'attack') {
      const weaponProfile = getWeaponCombatProfile(p.equipped.weapon);
      const isHeavyWeapon =
        weaponProfile.attackShape === 'cleave' ||
        weaponProfile.weaponFamily === 'axe_hammer' ||
        p.equipped.weapon === 'blade_dragon';
      const isArcaneWeapon =
        weaponProfile.weaponFamily === 'staff' ||
        weaponProfile.weaponFamily === 'bow_crossbow';
      sx = HERO_WIDTH * (isHeavyWeapon ? 1.14 : isArcaneWeapon ? 1.07 : 1.1);
      sy = HERO_HEIGHT * (isHeavyWeapon ? 0.92 : 0.95);
      bounceY = isHeavyWeapon ? 0.08 : 0.05;
    } else if (heroState === 'hurt') {
      sx = HERO_WIDTH * 1.05;
      sy = HERO_HEIGHT * 0.95;
      bounceY = 0.03;
    } else if (isMoving) {
      const hop = Math.abs(Math.sin(this.walkStridePhase)) * Math.min(1, this.smoothedSpeedRatio);
      sx = HERO_WIDTH * (1.03 - hop * 0.055);
      sy = HERO_HEIGHT * (0.97 + hop * 0.07);
      bounceY = hop * 0.09;
    } else {
      const breath = Math.sin(this.animTime * 1.9) * 0.018;
      sx = HERO_WIDTH * (1 - breath * 0.45);
      sy = HERO_HEIGHT * (1 + breath);
    }

    // Compression subtile en profil (E/W) et diagonales (NE/SE/NW/SW) pour distinguer nettement les 8 angles
    const profileWidthScale =
      dir8 === 'E' || dir8 === 'W' ? 0.87 : dir8 === 'S' || dir8 === 'N' ? 1.0 : 0.94;
    sx *= portalScale * profileWidthScale;
    sy *= portalScale;

    this.playerMesh.scale.set(sx * this.playerFlipX, sy, 1);
    this.heroRigRoot.scale.set(sx * this.playerFlipX, sy, 1);
    this.playerTiltGroup.position.y = bounceY;
    this.lastPlayerBounceY = bounceY;

    // Esprit félin s'élevant à la fin de la séquence de mort du héros
    if (heroState === 'death' && deathProgress > 0.42) {
      const soulT = Math.min(1, (deathProgress - 0.42) / 0.58);
      this.heroDeathSpiritMesh.visible = true;
      this.heroDeathSpiritMesh.position.set(
        Math.sin(soulT * Math.PI * 3) * 0.22,
        0.55 + soulT * 2.1,
        0.2,
      );
      const soulScale = 0.55 + Math.sin(soulT * Math.PI) * 0.45;
      this.heroDeathSpiritMesh.scale.set(soulScale, soulScale, 1);
      this.heroDeathSpiritMat.opacity = Math.sin(soulT * Math.PI) * 0.88;
    } else {
      this.heroDeathSpiritMesh.visible = false;
      this.heroDeathSpiritMat.opacity = 0;
    }

    // 1. Résolution de la pose hiérarchique des 16 os du squelette (zéro allocation)
    const isBlocking = (p.shieldHp ?? 0) > 0 && (p.shieldTimer ?? 0) > 0;
    this.heroBoneOptsScratch.blocking = isBlocking;
    this.heroBoneOptsScratch.time = this.animTime;
    this.heroBoneOptsScratch.weaponId = p.equipped.weapon;
    this.heroBoneOptsScratch.comboStep = p.comboStep;
    this.heroBoneOptsScratch.stridePhase = this.walkStridePhase;
    this.heroBoneOptsScratch.speedRatio = Math.max(0.2, this.smoothedSpeedRatio);
    this.heroBoneOptsScratch.deathProgress = deathProgress;
    const bonePose = solveHeroBoneTransformsInto(
      this.heroPoseScratch,
      heroState,
      frameIdx,
      activeClipSource.frameCount,
      this.heroBoneOptsScratch,
    );
    const earPose = solveHeroEarPose(
      this.animTime,
      heroState,
      p.equipped.helmet,
      this.heroEarPoseScratch,
    );
    for (const boneId of HERO_BONE_ORDER) {
      const b = bonePose[boneId];
      const node = this.heroBones[boneId];
      node.position.set(b.x, b.y, b.z);
      const extraHeadTilt = boneId === 'head' ? (earPose.leftRotZ + earPose.rightRotZ) * 0.14 : 0;
      node.rotation.z = b.rotZ + extraHeadTilt;
      node.scale.set(b.scaleX, b.scaleY, 1);
    }

    // 2. Synchronisation des 9 couches d'équipement PBR parentées à leurs os anatomiques
    // Restent visibles & articulées pendant TOUTES les animations (roulade & séquence de mort incluses)
    const showSocketEquip = activeClipSource.mode === 'uv-grid';
    const rev = this.textures.revision;

    this.syncBoneEquipment('armor', p.equipped.armor, showSocketEquip, rev);
    this.syncBoneEquipment('helmet', p.equipped.helmet, showSocketEquip, rev);
    this.syncBoneEquipment('shield', p.equipped.shield, showSocketEquip, rev);
    this.syncBoneEquipment('weapon', p.equipped.weapon, showSocketEquip, rev);

    // Tri Z dynamique des couches d'équipement 2D + cape selon les 8 directions (dos vs face/profil)
    if (dirDesc.isBackView) {
      this.equipCutouts.weapon.mesh.renderOrder = 2;
      this.equipCutouts.shield.mesh.renderOrder = 2;
      this.equipCutouts.armor.mesh.renderOrder = 5;
      this.equipCutouts.helmet.mesh.renderOrder = 7;
      this.equipCutouts.weapon.pivot.position.z = -0.028;
      this.equipCutouts.shield.pivot.position.z = -0.024;
      this.equipCutouts.armor.material.color.setHex(0xd8d0c8);
      this.equipCutouts.helmet.material.color.setHex(0xdcd5cc);
      this.capeCloth.mesh.renderOrder = 14;
      this.capeCloth.mesh.position.z = 0.24;
    } else {
      this.equipCutouts.armor.mesh.renderOrder = 4;
      this.equipCutouts.helmet.mesh.renderOrder = 8;
      this.equipCutouts.shield.mesh.renderOrder = 9;
      this.equipCutouts.weapon.mesh.renderOrder = 10;
      this.equipCutouts.armor.material.color.setHex(0xffffff);
      this.equipCutouts.helmet.material.color.setHex(0xffffff);
      this.capeCloth.mesh.renderOrder = 2;
      this.capeCloth.mesh.position.z = 0;
    }

    // Masquage anatomique 3D (désactivé sur vue de dos pour préserver la silhouette dorsale tigrée)
    this.heroMaskInputScratch.equipped = p.equipped;
    this.heroMaskInputScratch.heroState = heroState;
    this.heroMaskInputScratch.bonePose = bonePose;
    this.heroMaskInputScratch.showSocketEquip =
      !dirDesc.isBackView &&
      showSocketEquip &&
      (this.equipCutouts.armor.pivot.visible || this.equipCutouts.helmet.pivot.visible);
    const mask = computeHeroEquipmentMaskState(
      this.heroMaskInputScratch,
      this.heroMaskScratch,
    );
    const torsoActive = !dirDesc.isBackView && mask.torsoMasked && this.equipCutouts.armor.pivot.visible;
    const headActive = !dirDesc.isBackView && mask.headMaskEnabled && this.equipCutouts.helmet.pivot.visible;
    this.heroMaskUniforms.uHeroTorsoMask.value.set(
      mask.torsoCenterU,
      mask.torsoCenterV,
      mask.torsoHalfW,
      mask.torsoHalfH,
    );
    this.heroMaskUniforms.uHeroHeadMask.value.set(
      mask.headCenterU,
      mask.headCenterV,
      mask.headHalfW,
      mask.headHalfH,
    );
    this.heroMaskUniforms.uHeroMaskMeta.value.set(
      torsoActive ? 1 : 0,
      headActive ? 1 : 0,
      mask.torsoRotZ,
      mask.headRotZ,
    );

    // Couche d'occlusion arrière du casque/chapeau (derrière la tête pour un port cohérent)
    const helmEntry = this.equipCutouts.helmet;
    const helmOcc = helmEntry.calibration?.helmetOcclusion;
    if (helmEntry.pivot.visible && helmEntry.material.map && helmEntry.calibration && helmEntry.fit && helmOcc) {
      this.helmetBackPivot.visible = true;
      this.helmetBackPivot.position.set(
        helmEntry.calibration.offsetX,
        helmEntry.calibration.offsetY + helmOcc.backOffsetY,
        -0.018,
      );
      this.helmetBackPivot.rotation.z = helmEntry.calibration.baseRotZ;
      if (this.helmetBackMat.map !== helmEntry.material.map) {
        const needsCompile = !this.helmetBackMat.map;
        this.helmetBackMat.map = helmEntry.material.map;
        if (needsCompile) {
          this.helmetBackMat.needsUpdate = true;
        }
      }
      this.helmetBackMat.color.setHex(helmOcc.backTintHex);
      this.helmetBackMat.opacity = helmOcc.backLayerAlpha;
      this.helmetBackMesh.position.set(helmEntry.fit.meshOffsetX, helmEntry.fit.meshOffsetY, 0);
      this.helmetBackMesh.scale.set(
        helmEntry.fit.quadW * helmOcc.backScaleX,
        helmEntry.fit.quadH * helmOcc.backScaleY,
        1,
      );
    } else {
      this.helmetBackPivot.visible = false;
    }

    // 3. Lanterne de CEINTURE permanente (JAMAIS en main) :
    // - Rangée et invisible dans les lieux lumineux
    // - Dans les lieux sombres (nuit, tempête, brouillard, donjon) : commence ÉTEINTE à la
    //   ceinture puis s'allume progressivement en ~2.0 secondes
    this.heroSocketOptsScratch.blocking = isBlocking;
    this.heroSocketOptsScratch.facingSign = targetFlip;
    const sockets = sampleHeroFrameSockets(
      heroState,
      frameIdx,
      activeClipSource.frameCount,
      this.heroSocketOptsScratch,
      this.heroSocketsScratch,
    );
    this.heroLanternInputScratch.lanternBoost = weather?.lanternBoost ?? 0;
    this.heroLanternInputScratch.inDungeon = inDungeon;
    this.heroLanternInputScratch.isOnDeck = isOnDeck;
    this.heroLanternInputScratch.isDead = isDead;
    this.heroLanternInputScratch.vx = isDead ? 0 : p.vx;
    this.heroLanternInputScratch.vz = isDead ? 0 : p.vz;
    this.heroLanternInputScratch.facingSign = targetFlip;
    this.heroLanternInputScratch.windIntensity = weather?.windIntensity ?? 0.2;
    stepHeroBeltLantern(
      this.beltLantern,
      this.heroLanternInputScratch,
      dt,
    );

    const lanternLit = this.beltLantern.visible && this.beltLantern.lightLevel > 0.06;
    if (this.lanternTexLit !== lanternLit) {
      this.lanternTexLit = lanternLit;
      const nextLanternTex = this.textures.getHeroLanternTexture(lanternLit);
      this.playerLanternMat.map = nextLanternTex;
      this.playerLanternMat.emissiveMap = lanternLit ? nextLanternTex : null;
      this.playerLanternMat.needsUpdate = true;
    }

    // Met à jour la matrice monde de l'arbre d'os pour ancrer la lanterne STRICTEMENT sur la ceinture
    this.playerRoot.updateMatrixWorld(true);
    this.lanternBeltAnchor.getWorldPosition(this.scratchWorldPosA);
    this.heroRigRoot.worldToLocal(this.scratchWorldPosA);
    const deploySmooth =
      this.beltLantern.deploy * this.beltLantern.deploy * (3 - 2 * this.beltLantern.deploy);

    this.playerLanternMesh.visible = this.beltLantern.visible;
    this.playerLanternMesh.position.set(
      this.scratchWorldPosA.x,
      this.scratchWorldPosA.y - (1 - deploySmooth) * 0.028,
      this.scratchWorldPosA.z + 0.022,
    );
    this.playerLanternMesh.rotation.z = this.beltLantern.swingAngle * targetFlip;
    const lanternWorldScale = 0.42 * (0.28 + 0.72 * deploySmooth);
    this.playerLanternMesh.scale.set(
      lanternWorldScale / HERO_WIDTH,
      lanternWorldScale / HERO_HEIGHT,
      1,
    );
    // Vitre de lanterne émissive HDR synchronisée à la montée progressive 2.0 s
    this.playerLanternMat.emissiveIntensity = lanternLit
      ? 0.1 +
        this.beltLantern.effectiveIntensity * 0.92 +
        Math.sin(this.animTime * 9.5) * 0.06 * this.beltLantern.lightLevel
      : 0;

    // 4. Vraie PointLight de la lanterne de ceinture (slot 8 du shader PBR, strictement synchronisée)
    this.playerLanternMesh.updateMatrixWorld(true);
    this.playerLanternMesh.getWorldPosition(this.scratchWorldPosC);
    this.scratchWorldPosC.y = Math.max(0.82, this.scratchWorldPosC.y - 0.14);
    this.scratchWorldPosC.z += 0.36;
    this.playerLanternLight.position.copy(this.scratchWorldPosC);
    if (this.beltLantern.visible && this.beltLantern.effectiveIntensity > 0.015) {
      const flicker = 0.94 + Math.sin(this.animTime * 11.4) * 0.06;
      const baseLanternInt = inDungeon ? 6.8 : 5.9;
      this.playerLanternLight.visible = true;
      this.playerLanternLight.intensity =
        baseLanternInt * this.beltLantern.effectiveIntensity * flicker;
      this.playerLanternLight.distance = 8.4 + 3.2 * this.beltLantern.lightLevel;
      setSpriteLight(
        SPRITE_LIGHT_SLOT.HERO_LANTERN,
        this.playerLanternLight.position,
        this.playerLanternLight.color,
        this.playerLanternLight.intensity,
        this.playerLanternLight.distance,
      );
    } else {
      this.playerLanternLight.visible = false;
      this.playerLanternLight.intensity = 0;
      clearSpriteLight(SPRITE_LIGHT_SLOT.HERO_LANTERN);
    }

    // 5. Vraie PointLight de l'arme lumineuse (`staff_arcane`, `blade_dragon`, ou arme forgée +3 prismatique) (slot 9)
    const equippedWeaponOwned = p.equipped.weapon ? p.inventory[p.equipped.weapon] : undefined;
    const isWeaponPrismatic =
      (equippedWeaponOwned?.upgradeLevel ?? 0) >= MAX_FORGE_UPGRADE_LEVEL;
    const weaponRealLight = this.equipCutouts.weapon.calibration?.pbr.realLight;
    if (!isDead && (weaponRealLight || isWeaponPrismatic) && this.equipCutouts.weapon.pivot.visible) {
      this.equipCutouts.weapon.mesh.getWorldPosition(this.scratchWorldPosC);
      this.scratchWorldPosC.y += 0.18;
      this.scratchWorldPosC.z += 0.25;
      const wWave = 0.88 + Math.sin(this.animTime * 4.6) * 0.12;
      this.playerWeaponLight.visible = true;
      if (isWeaponPrismatic) {
        const hue = (this.animTime * 0.28) % 1;
        this.prismaticColorScratch.setHSL(hue, 0.82, 0.66);
        this.playerWeaponLight.color.copy(this.prismaticColorScratch);
        this.playerWeaponLight.intensity = (weaponRealLight ? weaponRealLight.intensity : 1.05) * wWave;
        this.playerWeaponLight.distance = weaponRealLight ? weaponRealLight.distance : 3.2;
      } else if (weaponRealLight) {
        this.playerWeaponLight.color.setHex(weaponRealLight.colorHex);
        this.playerWeaponLight.intensity = weaponRealLight.intensity * wWave;
        this.playerWeaponLight.distance = weaponRealLight.distance;
      }
      this.playerWeaponLight.position.copy(this.scratchWorldPosC);
      setSpriteLight(
        SPRITE_LIGHT_SLOT.HERO_WEAPON,
        this.playerWeaponLight.position,
        this.playerWeaponLight.color,
        this.playerWeaponLight.intensity,
        this.playerWeaponLight.distance,
      );
    } else {
      this.playerWeaponLight.visible = false;
      this.playerWeaponLight.intensity = 0;
      clearSpriteLight(SPRITE_LIGHT_SLOT.HERO_WEAPON);
    }

    // Simulation de la cape en tissu souple (uniquement couche de rendu, zéro alloc/frame,
    // support non destructif d'une texture plane de cape séparée si fournie)
    const texRev = this.textures.revision;
    if (this.lastCapeId !== p.equipped.cape || this.lastCapeRevision !== texRev) {
      const capeChanged = this.lastCapeId !== p.equipped.cape;
      this.lastCapeId = p.equipped.cape;
      this.lastCapeRevision = texRev;
      const cape = getEquipmentDefinition(p.equipped.cape);
      if (cape) {
        this.capeCloth.setCapeAppearance({
          id: cape.id,
          primaryColor: cape.visualStyle.primaryColor,
          secondaryColor: cape.visualStyle.secondaryColor,
          accentColor: cape.visualStyle.accentColor,
          luminous: cape.visualStyle.luminous,
          glowColor: cape.visualStyle.glowColor,
          fabricTexture: this.textures.getCapeFabricTexture(cape.id),
        });
      } else {
        this.capeCloth.setCapeAppearance(null);
        if (capeChanged) {
          this.capeCloth.reset();
        }
      }
    }

    const currWorldY = this.playerRoot.position.y;
    const heroVy =
      this.hasPrevHeroWorldY && dt > 0.0001
        ? (currWorldY - this.prevHeroWorldY) / dt
        : 0;
    this.prevHeroWorldY = currWorldY;
    this.hasPrevHeroWorldY = true;

    this.capeInputScratch.vx = isDead ? 0 : p.vx;
    this.capeInputScratch.vz = isDead ? 0 : p.vz;
    this.capeInputScratch.vy = heroVy;
    this.capeInputScratch.worldX = this.playerRoot.position.x;
    this.capeInputScratch.worldY = currWorldY;
    this.capeInputScratch.worldZ = this.playerRoot.position.z;
    this.capeInputScratch.facingX = this.playerFlipX;
    this.capeInputScratch.windDirX = weather?.windDirX ?? 0.85;
    this.capeInputScratch.windDirZ = weather?.windDirZ ?? 0.52;
    this.capeInputScratch.windIntensity = weather?.windIntensity ?? 0.2;
    this.capeInputScratch.stormIntensity = weather?.stormIntensity ?? 0;
    this.capeInputScratch.speed = isDead ? 0 : speed;
    this.capeInputScratch.isRolling = heroState === 'roll';
    this.capeInputScratch.isAttacking = heroState === 'attack';
    this.capeInputScratch.attackProgress =
      p.attackAnimTimer > 0
        ? Math.max(0, Math.min(1, 1 - p.attackAnimTimer / this.activeAttackTotalDuration))
        : 0;
    this.capeInputScratch.isJumping = isShipJumping || (p.elevationY ?? 0) > 0.06;
    this.capeInputScratch.isOnDeck = isOnDeck;
    this.capeInputScratch.bounceY = bounceY;
    this.capeInputScratch.elevationY = isOnDeck ? 0 : (p.elevationY ?? 0);
    this.capeInputScratch.collarSocketOffsetX = sockets.cape.x * 0.35;
    this.capeInputScratch.collarSocketOffsetY = (sockets.cape.y - 0.52) * 0.55;
    this.capeCloth.update(dt, this.capeInputScratch);

    // Flash blanc HDR sur impact & clignotement i-frames post-coup (synchronisé sur les couches d'équipement)
    if (p.hitFlashTimer > 0) {
      this.playerMat.emissive.setHex(0xffffff);
      this.playerMat.emissiveIntensity = 1.25;
      this.playerMat.color.setHex(0xffffff);
    } else if (p.invulnTimer > 0 && p.dodgeTimer <= 0) {
      const pulse = Math.sin(this.animTime * 32) > 0 ? 0.42 : 0;
      this.playerMat.emissive.setHex(0xffe9b0);
      this.playerMat.emissiveIntensity = pulse;
      this.playerMat.color.setHex(0xffffff);
    } else if ((p.perfectDodgeBuffTimer ?? 0) > 0) {
      this.playerMat.emissive.setHex(0xffd859);
      this.playerMat.emissiveIntensity = 0.28 + Math.sin(this.animTime * 10) * 0.12;
      this.playerMat.color.setHex(0xffffff);
    } else if (hasStatus(p, 'burn')) {
      this.playerMat.emissive.setHex(0xff5e1a);
      this.playerMat.emissiveIntensity = 0.42 + Math.sin(this.animTime * 10) * 0.14;
      this.playerMat.color.setHex(0xffd0b0);
    } else if (hasStatus(p, 'chill')) {
      this.playerMat.emissive.setHex(0x2884c8);
      this.playerMat.emissiveIntensity = 0.45;
      this.playerMat.color.setHex(0x88dcff);
    } else if (hasStatus(p, 'poison')) {
      this.playerMat.emissive.setHex(0x46b830);
      this.playerMat.emissiveIntensity = 0.38;
      this.playerMat.color.setHex(0xc8ffb8);
    } else if (hasStatus(p, 'bleed')) {
      this.playerMat.emissive.setHex(0xc91e3a);
      this.playerMat.emissiveIntensity = 0.38 + Math.sin(this.animTime * 12) * 0.12;
      this.playerMat.color.setHex(0xffb8c2);
    } else if (hasStatus(p, 'stun')) {
      this.playerMat.emissive.setHex(0xffcf40);
      this.playerMat.emissiveIntensity = 0.44 + Math.sin(this.animTime * 18) * 0.16;
      this.playerMat.color.setHex(0xfff4c2);
    } else if (hasStatus(p, 'shock')) {
      this.playerMat.emissive.setHex(0xffe042);
      this.playerMat.emissiveIntensity = 0.46;
      this.playerMat.color.setHex(0xfff6b8);
    } else if (hasStatus(p, 'curse')) {
      this.playerMat.emissive.setHex(0x7e22ce);
      this.playerMat.emissiveIntensity = 0.46 + Math.sin(this.animTime * 8) * 0.14;
      this.playerMat.color.setHex(0xd8b4fe);
    } else {
      this.playerMat.emissive.setHex(0x000000);
      this.playerMat.emissiveIntensity = 0;
      this.playerMat.color.setHex(0xffffff);
    }
    const eqEmissiveHex = this.playerMat.emissive.getHex();
    const eqEmissiveInt = this.playerMat.emissiveIntensity;
    if (!this.equipCutoutEntries) {
      this.equipCutoutEntries = Object.entries(this.equipCutouts) as Array<
        [HeroEquipCutoutKey, HeroEquipCutoutEntry]
      >;
    }
    for (let eIdx = 0; eIdx < this.equipCutoutEntries.length; eIdx++) {
      const [slotKey, eq] = this.equipCutoutEntries[eIdx];
      if (!eq.pivot.visible) continue;
      if (eqEmissiveInt > 0.01) {
        eq.material.emissive.setHex(eqEmissiveHex);
        eq.material.emissiveIntensity = eqEmissiveInt;
      } else if (slotKey === 'weapon' && isWeaponPrismatic) {
        const hue = (this.animTime * 0.34) % 1;
        this.prismaticColorScratch.setHSL(hue, 0.85, 0.58);
        eq.material.emissive.copy(this.prismaticColorScratch);
        eq.material.emissiveIntensity = 0.28 + Math.sin(this.animTime * 4.8) * 0.1;
      } else {
        const pbr = eq.calibration?.pbr;
        if (pbr?.emissiveHex !== undefined && pbr.emissiveIntensity) {
          const pulse = 0.88 + Math.sin(this.animTime * 4.2) * 0.12;
          eq.material.emissive.setHex(pbr.emissiveHex);
          eq.material.emissiveIntensity = pbr.emissiveIntensity * pulse;
        } else {
          eq.material.emissive.setHex(0x000000);
          eq.material.emissiveIntensity = 0;
        }
      }
    }

    // Aura verte HDR de régénération (Soin-velours)
    if (p.regenTimer > 0) {
      this.playerRegenRing.visible = true;
      const rPulse = 1.05 + Math.sin(this.animTime * 7) * 0.12;
      this.playerRegenRing.scale.set(rPulse, 1, rPulse);
      this.playerRegenRing.rotation.y = this.animTime * 2.2;
      this.playerRegenMat.opacity = 0.48 + Math.sin(this.animTime * 7) * 0.2;
    } else {
      this.playerRegenRing.visible = false;
    }

    // Aura dorée-cyan persistante du bouclier (Égide de Ronron)
    if ((p.shieldHp ?? 0) > 0 && (p.shieldTimer ?? 0) > 0 && !isOnDeck) {
      this.playerShieldRing.visible = true;
      const sPulse = 1.24 + Math.sin(this.animTime * 6.5) * 0.09;
      this.playerShieldRing.scale.set(sPulse, 1, sPulse);
      this.playerShieldRing.rotation.y = -this.animTime * 1.8;
      this.playerShieldMat.opacity = 0.52 + Math.sin(this.animTime * 9) * 0.16;
    } else {
      this.playerShieldRing.visible = false;
    }
  }

  private updateCompanion(
    state: GameState,
    dt: number,
    shipDeck?: DeckAnchorsLike | null,
    weather?: CapeWeatherWind,
  ): void {
    this.companionRoot.visible = true;
    this.companionMixer?.update(dt);

    const p = state.player;
    const comp = state.companion;
    const shipMode = state.ship.mode;
    const isOnDeck =
      state.zoneId === 'overworld' &&
      (Boolean(comp.onShipDeck) || shipMode === 'sailing' || shipMode === 'docking');
    const isShipJumping =
      state.zoneId === 'overworld' &&
      (shipMode === 'boarding' || shipMode === 'disembarking');

    const reactTimer = comp.reactionTimer ?? 0;
    const reactDur = Math.max(0.01, comp.reactionDuration ?? 0.5);
    const reactProgress = reactTimer > 0 ? 1 - reactTimer / reactDur : 0;
    let reactBounceY = 0;
    let reactSpinY = 0;
    let reactScale = 1;
    let reactEmissiveBoost = 0;
    if (reactTimer > 0 && comp.reactionKind) {
      if (comp.reactionKind === 'crit') {
        reactBounceY = Math.abs(Math.sin(reactProgress * Math.PI * 2)) * 0.42;
        reactScale = 1 + Math.sin(reactProgress * Math.PI) * 0.22;
        reactEmissiveBoost = 0.55 * (1 - reactProgress);
      } else if (comp.reactionKind === 'perfect_dodge') {
        reactBounceY = Math.sin(reactProgress * Math.PI) * 0.48;
        reactSpinY = reactProgress * Math.PI * 2;
        reactScale = 1 + Math.sin(reactProgress * Math.PI) * 0.28;
        reactEmissiveBoost = 0.85 * Math.sin(reactProgress * Math.PI);
      } else if (comp.reactionKind === 'boss_victory') {
        reactBounceY = Math.abs(Math.sin(reactProgress * Math.PI * 3)) * 0.65;
        reactSpinY = Math.sin(reactProgress * Math.PI * 4) * 0.45;
        reactScale = 1 + Math.sin(reactProgress * Math.PI) * 0.34;
        reactEmissiveBoost = 1.05 * (0.5 + 0.5 * Math.sin(reactProgress * Math.PI * 3));
      }
    }

    let bobY = 1.25 + Math.sin(this.animTime * 4.0 + comp.bobPhase) * 0.22 + reactBounceY;

    if (isOnDeck && shipDeck) {
      this.companionRoot.position.set(
        shipDeck.companionWorldPos.x,
        shipDeck.companionWorldPos.y,
        shipDeck.companionWorldPos.z,
      );
      bobY = 0.35 + Math.sin(this.animTime * 3.6 + comp.bobPhase) * 0.14 + reactBounceY;
      this.companionPivot.position.y = bobY;
      this.companionShadow.visible = true;
      this.companionShadow.position.y = -0.11;
      this.companionShadow.scale.set(0.32, 1, 0.22);
    } else if (isShipJumping) {
      const compY = comp.y ?? 0;
      this.companionRoot.position.set(comp.x, compY, comp.z);
      bobY = 0.68 + Math.sin(this.animTime * 4.2 + comp.bobPhase) * 0.12 + reactBounceY;
      this.companionPivot.position.y = bobY;
      this.companionShadow.visible = false;
    } else {
      const distToPlayer = Math.hypot(comp.x - p.x, comp.z - p.z);
      const cx = distToPlayer < 16 ? comp.x : p.x - p.facingX * 1.4;
      const cz = distToPlayer < 16 ? comp.z : p.z - 0.8;

      this.companionRoot.position.set(cx, 0, cz);
      this.companionPivot.position.y = bobY;
      this.companionShadow.visible = true;
      this.companionShadow.position.y = 0.03;

      const shadowScale = 0.44 - (bobY - 1.0) * 0.09;
      this.companionShadow.scale.set(
        Math.max(0.24, shadowScale),
        1,
        Math.max(0.18, shadowScale * 0.68),
      );
    }

    let compSpeed = 0;
    const curX = this.companionRoot.position.x;
    const curZ = this.companionRoot.position.z;
    let moveDx = p.x - curX;
    let moveDz = p.z - curZ;
    if (this.hasPrevCompPos && dt > 1e-4) {
      const dx = curX - this.prevCompX;
      const dz = curZ - this.prevCompZ;
      const jumpDist = Math.hypot(dx, dz);
      if (jumpDist > 5.5) {
        this.companionTeleportTimer = 0.36;
      }
      compSpeed = jumpDist / dt;
      if (jumpDist > 0.02) {
        moveDx = dx;
        moveDz = dz;
      }
    }
    this.prevCompX = curX;
    this.prevCompZ = curZ;
    this.hasPrevCompPos = true;
    if (this.companionTeleportTimer > 0) {
      this.companionTeleportTimer = Math.max(0, this.companionTeleportTimer - dt);
    }

    const currentDialogueLine = state.dialogue.active
      ? state.dialogue.lines[state.dialogue.currentIndex]
      : undefined;
    const isCompanionSpeaking = Boolean(
      currentDialogueLine && currentDialogueLine.portraitId === 'miaou_sprit',
    );
    this.activeCompanionState = isCompanionSpeaking
      ? 'talk'
      : !isOnDeck && compSpeed > 0.45
        ? 'move'
        : 'idle';

    // Orientation 3D fluide + inclinaison cinématique (pitch/bank) du Petit Esprit
    const targetYaw = Math.atan2(moveDx, moveDz);
    let yawDiff = targetYaw - this.companionYaw;
    while (yawDiff > Math.PI) yawDiff -= Math.PI * 2;
    while (yawDiff < -Math.PI) yawDiff += Math.PI * 2;
    this.companionYaw += yawDiff * Math.min(1, dt * 8.0);
    const speedFactor = Math.min(1, compSpeed / 5.5);
    const targetPitch = speedFactor * 0.28;
    const targetRoll = THREE.MathUtils.clamp(-yawDiff * 0.35, -0.32, 0.32);
    this.companionPitch = THREE.MathUtils.damp(this.companionPitch, targetPitch, 9, dt);
    this.companionRoll = THREE.MathUtils.damp(this.companionRoll, targetRoll, 9, dt);
    this.companionPivot.rotation.set(
      this.companionPitch,
      this.companionYaw + reactSpinY,
      this.companionRoll,
    );

    const tpRatio = this.companionTeleportTimer > 0 ? this.companionTeleportTimer / 0.36 : 0;
    const talkBoost = isCompanionSpeaking ? 0.24 + Math.abs(Math.sin(this.animTime * 11.5)) * 0.2 : 0;
    const isGuiding = comp.guideKind === 'chest' || comp.guideKind === 'quest';
    const guideBoost = isGuiding ? 0.18 + Math.sin(this.animTime * 5.2) * 0.12 : 0;

    const emissiveInt =
      0.66 +
      Math.sin(this.animTime * 3.4 + comp.bobPhase) * 0.16 +
      talkBoost +
      guideBoost +
      reactEmissiveBoost +
      tpRatio * 0.9;
    for (const mat of this.companionMaterials) {
      mat.emissiveIntensity = emissiveInt;
    }

    this.companionRingMesh.rotation.z = this.animTime * 1.9;
    this.companionRingMesh.position.y = 1.08 + Math.sin(this.animTime * 5.2) * 0.06;
    if (this.companionHaloSubNode) {
      this.companionHaloSubNode.rotation.z = -this.animTime * 2.2;
    }

    // Traînée d'étincelles 3D InstancedMesh du Petit Esprit (zéro allocation par frame)
    if (dt > 0) {
      this.companionSparkleAccum += dt;
      const spawnInterval = compSpeed > 0.6 ? 0.055 : 0.11;
      if (this.companionSparkleAccum >= spawnInterval) {
        this.companionSparkleAccum = 0;
        const idx = this.companionSparkleCursor;
        this.companionSparkleCursor = (idx + 1) % COMPANION_SPARKLE_COUNT;
        const jitterAngle = this.animTime * 5.3 + idx * 1.7;
        this.companionSparklePos[idx * 3] =
          this.companionRoot.position.x + Math.cos(jitterAngle) * 0.24;
        this.companionSparklePos[idx * 3 + 1] =
          this.companionRoot.position.y + bobY + 0.38 + Math.sin(jitterAngle * 1.3) * 0.14;
        this.companionSparklePos[idx * 3 + 2] =
          this.companionRoot.position.z + Math.sin(jitterAngle) * 0.24;
        this.companionSparkleLife[idx] = 1.0;
      }
      for (let i = 0; i < COMPANION_SPARKLE_COUNT; i++) {
        const life = this.companionSparkleLife[i];
        if (life > 0) {
          const nextLife = Math.max(0, life - dt * 1.45);
          this.companionSparkleLife[i] = nextLife;
          this.companionSparklePos[i * 3 + 1] += dt * 0.55;
          const sc = Math.sin(nextLife * Math.PI) * 1.15;
          _sparkleDummy.position.set(
            this.companionSparklePos[i * 3],
            this.companionSparklePos[i * 3 + 1],
            this.companionSparklePos[i * 3 + 2],
          );
          _sparkleDummy.rotation.set(
            this.animTime * 3.1 + i,
            this.animTime * 4.2 + i,
            0,
          );
          _sparkleDummy.scale.setScalar(Math.max(0.001, sc));
        } else {
          _sparkleDummy.position.set(0, -100, 0);
          _sparkleDummy.scale.setScalar(0.001);
        }
        _sparkleDummy.updateMatrix();
        this.companionSparkles.setMatrixAt(i, _sparkleDummy.matrix);
      }
      this.companionSparkles.instanceMatrix.needsUpdate = true;
    }

    const talkScaleY = isCompanionSpeaking ? 1 + Math.sin(this.animTime * 12) * 0.06 : 1;
    const tpPop = tpRatio > 0 ? 1 + Math.sin((1 - tpRatio) * Math.PI) * 0.32 : 1;
    this.companionPivot.scale.set(
      tpPop * reactScale,
      talkScaleY * tpPop * reactScale,
      tpPop * reactScale,
    );

    const inDungeon = state.zoneId !== 'overworld';
    const nightDarkness = Math.max(
      weather?.nightFactor ?? 0,
      (weather?.lanternBoost ?? 0) * 0.85,
    );
    const warmthBlend = inDungeon ? 1.0 : Math.max(0, Math.min(1, nightDarkness));
    this.companionLight.color.setRGB(
      0.47 + (1.0 - 0.47) * warmthBlend,
      0.91 + (0.78 - 0.91) * warmthBlend,
      1.0 + (0.47 - 1.0) * warmthBlend,
    );
    this.companionLight.distance = 7.0 + warmthBlend * 3.5;

    const compLightPulse =
      0.9 +
      Math.sin(this.animTime * 3.4 + comp.bobPhase) * 0.12 +
      tpRatio * 0.8 +
      reactEmissiveBoost * 0.45;
    this.companionLight.position.set(
      this.companionRoot.position.x,
      this.companionRoot.position.y + bobY + 0.55,
      this.companionRoot.position.z + 0.18,
    );
    this.companionLight.intensity = (2.0 + warmthBlend * 1.4) * compLightPulse;
    this.companionLight.visible = true;

    this.companionHaloMesh.position.set(0, bobY + 0.52, -0.05);
    const haloScale =
      (1.75 + warmthBlend * 0.5 + (isGuiding ? 0.35 : 0) + reactEmissiveBoost * 0.4) *
      (1 + Math.sin(this.animTime * 4.2) * 0.08);
    this.companionHaloMesh.scale.set(haloScale, haloScale, 1);
    this.companionHaloMat.color.copy(this.companionLight.color);
    this.companionHaloMat.opacity = Math.min(
      0.5,
      0.14 + warmthBlend * 0.16 + (isGuiding ? 0.12 : 0) + reactEmissiveBoost * 0.14,
    );

    setSpriteLight(
      SPRITE_LIGHT_SLOT.COMPANION,
      this.companionLight.position,
      this.companionLight.color,
      this.companionLight.intensity,
      this.companionLight.distance,
    );
  }

  private switchEnemyAnimation(
    vis: EnemyVisual,
    nextState: EnemyAnimState,
    instantSnap = false,
    isChilled = false,
  ): void {
    if (!vis.mixer || vis.slimeRig) return;
    const clip = vis.clipsByState[nextState] ?? vis.clipsByState.idle;
    if (!clip) return;
    const nextAction = vis.mixer.clipAction(clip);
    const isSingleClipRig =
      vis.typeId === 'frost_golem' ||
      vis.typeId === 'boss_frost_colossus' ||
      (vis.typeId === 'boss_dragon_claw' && nextState === 'idle');
    const baseTimeScale =
      vis.typeId === 'boss_dragon_claw'
        ? nextState === 'idle'
          ? 0.45
          : nextState === 'attack'
            ? 1.25
            : nextState === 'windup'
              ? 0.85
              : 1.0
        : isSingleClipRig
          ? nextState === 'idle'
            ? 0.42
            : nextState === 'windup'
              ? 0.32
              : nextState === 'attack'
                ? 1.55
                : 1.0
          : 1.0;
    const chillFactor = isChilled && nextState !== 'death' ? 0.55 : 1.0;
    nextAction.timeScale = baseTimeScale * chillFactor;

    if (vis.activeAction === nextAction) {
      if (instantSnap) {
        nextAction.setEffectiveWeight(1);
        nextAction.enabled = true;
      }
      return;
    }
    if (nextState === 'death') {
      nextAction.setLoop(THREE.LoopOnce, 1);
      nextAction.clampWhenFinished = true;
    } else {
      nextAction.setLoop(THREE.LoopRepeat, Infinity);
    }
    if (instantSnap) {
      if (vis.activeAction && vis.activeAction !== nextAction) {
        vis.activeAction.stop();
      }
      nextAction.reset();
      nextAction.setEffectiveWeight(1);
      nextAction.play();
    } else {
      nextAction.reset().fadeIn(0.14).play();
      vis.activeAction?.fadeOut(0.14);
    }
    vis.activeAction = nextAction;
  }

  /**
   * Calcule sans allocation le temps écoulé et la progression normalisée `[0, 1]`
   * de l'état IA courant de l'ennemi à partir de ses compteurs (`stateTimer`, `staggeredTimer`,
   * `hitFlashTimer`, `deathTimer`).
   */
  private computeEnemyAiStateElapsedSec(
    enemy: EnemyInstance,
    isDead: boolean,
    animSeed: number,
    out: {
      elapsedSec: number;
      durationSec: number;
      progress: number;
      oneShot: boolean;
    },
  ): void {
    if (isDead) {
      if ((enemy.deathDuration ?? 0) > 0) {
        const dur = Math.max(0.05, enemy.deathDuration ?? 0.35);
        const elapsed = Math.max(0, dur - Math.max(0, enemy.deathTimer ?? 0));
        out.durationSec = dur;
        out.elapsedSec = elapsed;
        out.progress = Math.max(0, Math.min(1, elapsed / dur));
        out.oneShot = true;
      } else {
        out.durationSec = 1;
        out.elapsedSec = 1;
        out.progress = 1;
        out.oneShot = true;
      }
      return;
    }

    const phaseMult = enemy.isBoss && enemy.phase === 2 ? 1.3 : 1;

    if (enemy.state === 'windup') {
      const def = ENEMIES[enemy.typeId];
      const patterns = def?.patterns;
      let pat = patterns && patterns.length > 0 ? patterns[0] : undefined;
      if (patterns && enemy.activePatternId) {
        for (let i = 0; i < patterns.length; i++) {
          if (patterns[i].id === enemy.activePatternId) {
            pat = patterns[i];
            break;
          }
        }
      }
      const baseDur = pat?.windupDuration ?? 0.55;
      const totalDur = Math.max(0.05, Math.max(baseDur / phaseMult, enemy.stateTimer));
      const elapsed = Math.max(0, totalDur - Math.max(0, enemy.stateTimer));
      out.durationSec = totalDur;
      out.elapsedSec = elapsed;
      out.progress = Math.max(0, Math.min(1, elapsed / totalDur));
      out.oneShot = true;
      return;
    }

    if (enemy.state === 'recover') {
      const def = ENEMIES[enemy.typeId];
      const patterns = def?.patterns;
      let pat = patterns && patterns.length > 0 ? patterns[0] : undefined;
      if (patterns && patterns.length > 0) {
        if (enemy.activePatternId) {
          for (let i = 0; i < patterns.length; i++) {
            if (patterns[i].id === enemy.activePatternId) {
              pat = patterns[i];
              break;
            }
          }
        } else {
          const lastIdx =
            (((enemy.attackPatternIndex ?? 1) - 1) % patterns.length +
              patterns.length) %
            patterns.length;
          pat = patterns[lastIdx];
        }
      }
      const baseDur = pat?.recoverDuration ?? 0.5;
      const totalDur = Math.max(0.05, Math.max(baseDur / phaseMult, enemy.stateTimer));
      const elapsed = Math.max(0, totalDur - Math.max(0, enemy.stateTimer));
      out.durationSec = totalDur;
      out.elapsedSec = elapsed;
      out.progress = Math.max(0, Math.min(1, elapsed / totalDur));
      out.oneShot = true;
      return;
    }

    if (enemy.state === 'reveal') {
      const totalDur = Math.max(0.52, enemy.stateTimer);
      const elapsed = Math.max(0, totalDur - Math.max(0, enemy.stateTimer));
      out.durationSec = totalDur;
      out.elapsedSec = elapsed;
      out.progress = Math.max(0, Math.min(1, elapsed / totalDur));
      out.oneShot = true;
      return;
    }

    if (
      enemy.state === 'staggered' ||
      (enemy.staggeredTimer ?? 0) > 0 ||
      (enemy.hitFlashTimer > 0 && enemy.state === 'idle')
    ) {
      const rem =
        (enemy.staggeredTimer ?? 0) > 0
          ? (enemy.staggeredTimer ?? 0)
          : enemy.state === 'staggered'
            ? enemy.stateTimer
            : enemy.hitFlashTimer;
      const baseDur =
        (enemy.staggeredTimer ?? 0) > 0 || enemy.state === 'staggered'
          ? 0.42
          : 0.15;
      const totalDur = Math.max(0.05, Math.max(baseDur, rem));
      const elapsed = Math.max(0, totalDur - Math.max(0, rem));
      out.durationSec = totalDur;
      out.elapsedSec = elapsed;
      out.progress = Math.max(0, Math.min(1, elapsed / totalDur));
      out.oneShot = true;
      return;
    }

    out.durationSec = 1;
    out.elapsedSec = this.animTime + animSeed;
    out.progress = out.elapsedSec % 1;
    out.oneShot = false;
  }

  /**
   * Synchronise immédiatement la tête de lecture de l'`AnimationAction` active
   * avec le temps exact écoulé dans l'état IA lors de l'entrée ou du retour dans le frustum.
   */
  private syncEnemyMixerToAiPhase(
    vis: EnemyVisual,
    enemy: EnemyInstance,
    isDead: boolean,
  ): void {
    const action = vis.activeAction;
    if (!vis.mixer || !action) return;
    const clip = action.getClip();
    const clipDur = clip.duration;
    if (!(clipDur > 0)) {
      vis.mixer.update(0);
      return;
    }
    this.computeEnemyAiStateElapsedSec(
      enemy,
      isDead,
      vis.animSeed,
      this.enemyTimingScratch,
    );
    const { elapsedSec, progress, oneShot } = this.enemyTimingScratch;
    if (oneShot) {
      const clampedProg = Math.max(0, Math.min(0.999, progress));
      action.time = clampedProg * clipDur;
    } else {
      const effScale =
        Math.abs(action.timeScale) > 1e-4 ? Math.abs(action.timeScale) : 1.0;
      action.time = (((elapsedSec * effScale) % clipDur) + clipDur) % clipDur;
    }
    vis.mixer.update(0);
  }

  private stashEnemyVisualInCache(id: string, vis: EnemyVisual): void {
    if (vis.activeState === 'death') {
      this.disposeEnemyVisual(vis);
      return;
    }
    vis.root.visible = false;
    vis.isCulled = true;
    this.cachedEnemyVisuals.delete(id);
    this.cachedEnemyVisuals.set(id, vis);
    const MAX_CACHED_ENEMY_VISUALS = 96;
    if (this.cachedEnemyVisuals.size > MAX_CACHED_ENEMY_VISUALS) {
      const oldestKey = this.cachedEnemyVisuals.keys().next().value;
      if (oldestKey !== undefined) {
        const oldestVis = this.cachedEnemyVisuals.get(oldestKey);
        if (oldestVis) {
          this.disposeEnemyVisual(oldestVis);
        }
        this.cachedEnemyVisuals.delete(oldestKey);
      }
    }
  }

  private updateEnemies(state: GameState, dt: number): void {
    const seenIds = this.seenEnemyIds;
    seenIds.clear();
    let bestEnemyLightDistSq = Number.POSITIVE_INFINITY;
    let bestEnemyLightX = 0;
    let bestEnemyLightY = 1.4;
    let bestEnemyLightZ = 0;
    let bestEnemyLightHex = 0xff4822;
    let bestEnemyLightInt = 0;
    let bestEnemyLightRange = 10;

    const isSailing =
      state.zoneId === 'overworld' && state.ship.mode === 'sailing';
    const shipSpeedFactor = isSailing
      ? Math.min(1, state.ship.speed / 12.5)
      : 0;
    const focusX = isSailing
      ? state.ship.position.x +
        Math.sin(state.ship.angle) * shipSpeedFactor * 4.5
      : state.player.x;
    const focusZ = isSailing
      ? state.ship.position.z +
        Math.cos(state.ship.angle) * shipSpeedFactor * 4.5
      : state.player.z;
    const cullZoom = isSailing ? 1.0 + shipSpeedFactor * 0.25 : 1.0;
    const cin = state.cinematic;

    // Paramètres réels du frustum caméra (compatibles 16:9, 21:9, 32:9 et formats étroits)
    const camAspect =
      this.customAspectRatio !== null && this.customAspectRatio > 0
        ? this.customAspectRatio
        : this.camera && this.camera.aspect > 0
          ? this.camera.aspect
          : 16 / 9;
    const camFovDeg =
      this.camera && this.camera.fov > 0
        ? this.camera.fov
        : camAspect < 1.2
          ? Math.min(54, 38 / Math.max(0.65, camAspect * 0.85))
          : 38;
    const halfVertTan = Math.tan(THREE.MathUtils.degToRad(camFovDeg * 0.5));
    const halfHorizTan = halfVertTan * camAspect;
    const refHalfHorizTan16x9 =
      Math.tan(THREE.MathUtils.degToRad(19)) * (16 / 9);
    const aspectHorizScale = Math.max(
      0.75,
      halfHorizTan / refHalfHorizTan16x9,
    );

    const MAX_ENEMY_MODEL_UPGRADES_PER_FRAME = 2;
    let modelUpgradesThisFrame = 0;
    const MAX_ENEMY_INSTANTIATIONS_PER_FRAME = 4;
    const MAX_OFFSCREEN_PREINSTANTIATIONS_PER_FRAME = 2;
    let instantiationsThisFrame = 0;
    const instantiationDist =
      (state.zoneId === 'overworld' ? 44 : 42) * cullZoom;
    const instantiationDistSq = instantiationDist * instantiationDist;

    // Pré-passe 0-allocation : restauration depuis le cache inter-zones et collecte
    // des candidats à l'instanciation priorisés (visibles et menaces immédiates d'abord).
    const visCandIndices = this.pendingVisibleCandIndices;
    const visCandScores = this.pendingVisibleCandScores;
    const offCandIndices = this.pendingOffscreenCandIndices;
    const offCandScores = this.pendingOffscreenCandScores;
    visCandIndices.length = 0;
    visCandScores.length = 0;
    offCandIndices.length = 0;
    offCandScores.length = 0;

    for (let idx = 0; idx < state.enemies.length; idx++) {
      const enemy = state.enemies[idx];
      let vis = this.enemies.get(enemy.id);
      if (!vis && this.cachedEnemyVisuals.size > 0) {
        const cached = this.cachedEnemyVisuals.get(enemy.id);
        if (cached) {
          this.cachedEnemyVisuals.delete(enemy.id);
          if (cached.typeId === enemy.typeId) {
            this.enemies.set(enemy.id, cached);
            vis = cached;
          } else {
            this.disposeEnemyVisual(cached);
          }
        }
      }
      if (vis) continue;

      const isDead = enemy.state === 'dead' || enemy.hp <= 0;
      const isBossInDeathCin =
        isDead && cin && cin.kind === 'boss_death' && cin.bossId === enemy.id;
      const isBossInIntroCin =
        !isDead && cin && cin.kind === 'boss_intro' && cin.bossId === enemy.id;
      const isCinematicTarget =
        Boolean(isBossInIntroCin) ||
        Boolean(isBossInDeathCin) ||
        (cin !== null && cin.bossId === enemy.id);
      const bypassCulling =
        enemy.isBoss ||
        isCinematicTarget ||
        cin !== null ||
        state.screen === 'title';

      const dxFocus = enemy.x - focusX;
      const dzFocus = enemy.z - focusZ;
      const dxNorm = dxFocus / aspectHorizScale;
      const normDistFocusSq = dxNorm * dxNorm + dzFocus * dzFocus;

      if (!bypassCulling && normDistFocusSq > instantiationDistSq) {
        continue;
      }

      // Le boss ou une cible cinématique n'est jamais retardé lorsque la mise en scène l'exige
      if (enemy.isBoss || isCinematicTarget) {
        const bossVis = this.createEnemyVisual(enemy);
        this.enemies.set(enemy.id, bossVis);
        instantiationsThisFrame++;
        continue;
      }

      const pad = enemy.radius || 0.8;
      const minDz = -26.5 * cullZoom - pad;
      const maxDz = 14.5 * cullZoom + pad;
      const camDepthAtZ =
        (25.3 + Math.max(0, -dzFocus) * 0.686) * cullZoom;
      const maxAbsDx = camDepthAtZ * halfHorizTan + 4.0 * cullZoom + pad;
      const maxRadial = 34.5 * cullZoom + pad;
      const inFrustum =
        bypassCulling ||
        (dzFocus >= minDz &&
          dzFocus <= maxDz &&
          Math.abs(dxFocus) <= maxAbsDx &&
          normDistFocusSq <= maxRadial * maxRadial);

      const dxPlayer = enemy.x - state.player.x;
      const dzPlayer = enemy.z - state.player.z;
      const distPlayerSq = dxPlayer * dxPlayer + dzPlayer * dzPlayer;
      const threatBonus =
        enemy.state === 'windup' ||
        enemy.state === 'recover' ||
        enemy.state === 'reveal'
          ? -100000
          : enemy.state === 'chase' || enemy.aggroed
            ? -50000
            : 0;
      const score = distPlayerSq + threatBonus;

      if (inFrustum) {
        visCandIndices.push(idx);
        visCandScores.push(score);
      } else if (!isDead) {
        offCandIndices.push(idx);
        offCandScores.push(normDistFocusSq + threatBonus);
      }
    }

    // Instanciation plafonnée des candidats visibles par ordre de priorité (menaces immédiates & proximité)
    while (
      instantiationsThisFrame < MAX_ENEMY_INSTANTIATIONS_PER_FRAME &&
      visCandIndices.length > 0
    ) {
      let bestPos = 0;
      let bestScore = visCandScores[0];
      for (let i = 1; i < visCandScores.length; i++) {
        if (visCandScores[i] < bestScore) {
          bestScore = visCandScores[i];
          bestPos = i;
        }
      }
      const enemyIdx = visCandIndices[bestPos];
      const lastPos = visCandIndices.length - 1;
      visCandIndices[bestPos] = visCandIndices[lastPos];
      visCandScores[bestPos] = visCandScores[lastPos];
      visCandIndices.length = lastPos;
      visCandScores.length = lastPos;

      const enemy = state.enemies[enemyIdx];
      const newVis = this.createEnemyVisual(enemy);
      this.enemies.set(enemy.id, newVis);
      instantiationsThisFrame++;
    }

    // Pré-instanciation hors-écran plafonnée (max 2/frame et dans la limite du plafond global par frame)
    let offscreenPreInstantiationsThisFrame = 0;
    while (
      instantiationsThisFrame < MAX_ENEMY_INSTANTIATIONS_PER_FRAME &&
      offscreenPreInstantiationsThisFrame <
        MAX_OFFSCREEN_PREINSTANTIATIONS_PER_FRAME &&
      offCandIndices.length > 0
    ) {
      let bestPos = 0;
      let bestScore = offCandScores[0];
      for (let i = 1; i < offCandScores.length; i++) {
        if (offCandScores[i] < bestScore) {
          bestScore = offCandScores[i];
          bestPos = i;
        }
      }
      const enemyIdx = offCandIndices[bestPos];
      const lastPos = offCandIndices.length - 1;
      offCandIndices[bestPos] = offCandIndices[lastPos];
      offCandScores[bestPos] = offCandScores[lastPos];
      offCandIndices.length = lastPos;
      offCandScores.length = lastPos;

      const enemy = state.enemies[enemyIdx];
      const preVis = this.createEnemyVisual(enemy);
      preVis.root.visible = false;
      preVis.isCulled = true;
      preVis.root.position.set(enemy.x, 0, enemy.z);
      this.enemies.set(enemy.id, preVis);
      instantiationsThisFrame++;
      offscreenPreInstantiationsThisFrame++;
    }

    this.lastInstantiationsInFrame = instantiationsThisFrame;

    for (let idx = 0; idx < state.enemies.length; idx++) {
      const enemy = state.enemies[idx];
      seenIds.add(enemy.id);

      const isDead = enemy.state === 'dead' || enemy.hp <= 0;
      const isBossInDeathCin =
        isDead && cin && cin.kind === 'boss_death' && cin.bossId === enemy.id;
      const isBossInIntroCin =
        !isDead && cin && cin.kind === 'boss_intro' && cin.bossId === enemy.id;
      const bypassCulling =
        enemy.isBoss ||
        Boolean(isBossInIntroCin) ||
        Boolean(isBossInDeathCin) ||
        cin !== null ||
        state.screen === 'title';

      const dxFocus = enemy.x - focusX;
      const dzFocus = enemy.z - focusZ;
      const distFocusSq = dxFocus * dxFocus + dzFocus * dzFocus;
      const dxNorm = dxFocus / aspectHorizScale;
      const normDistFocusSq = dxNorm * dxNorm + dzFocus * dzFocus;
      let vis = this.enemies.get(enemy.id);

      // 1. Rayon d'instanciation (~44 u Overworld / ~42 u Donjon mis à l'échelle du zoom maritime et du ratio horizontal)
      if (!bypassCulling && normDistFocusSq > instantiationDistSq) {
        if (vis) {
          vis.root.visible = false;
          vis.isCulled = true;
        }
        continue;
      }

      // 2. Culling visuel selon le frustum trapézoïdal 2.5D réel de la caméra (tenant compte de camera.aspect et camera.fov) + hystérésis (+2.5 u)
      const wasCulled = vis ? vis.isCulled : true;
      const hyst = wasCulled ? 0 : 2.5;
      const pad = (enemy.radius || 0.8) + hyst;
      const minDz = -26.5 * cullZoom - pad;
      const maxDz = 14.5 * cullZoom + pad;
      const camDepthAtZ =
        (25.3 + Math.max(0, -dzFocus) * 0.686) * cullZoom;
      const maxAbsDx = camDepthAtZ * halfHorizTan + 4.0 * cullZoom + pad;
      const maxRadial = 34.5 * cullZoom + pad;
      const inFrustum =
        bypassCulling ||
        (dzFocus >= minDz &&
          dzFocus <= maxDz &&
          Math.abs(dxFocus) <= maxAbsDx &&
          normDistFocusSq <= maxRadial * maxRadial);

      if (!inFrustum) {
        if (vis) {
          vis.root.visible = false;
          vis.isCulled = true;
        }
        continue;
      }

      if (!vis) {
        // L'ennemi sera instancié dès la frame suivante dans le cadre du budget par frame
        continue;
      }

      const justEnteredFrustum = wasCulled;
      if (
        (vis.needsModelUpgrade ||
          (vis.isFallback && sharedModelRegistry.isLoaded(vis.modelKey))) &&
        modelUpgradesThisFrame < MAX_ENEMY_MODEL_UPGRADES_PER_FRAME &&
        instantiationsThisFrame < MAX_ENEMY_INSTANTIATIONS_PER_FRAME
      ) {
        if (vis.isFallback && sharedModelRegistry.isLoaded(vis.modelKey)) {
          const prevYaw = vis.facingYaw;
          this.disposeEnemyVisual(vis);
          vis = this.createEnemyVisual(enemy);
          vis.facingYaw = prevYaw;
          vis.modelPivot.rotation.y = prevYaw;
          this.enemies.set(enemy.id, vis);
          modelUpgradesThisFrame++;
          instantiationsThisFrame++;
          this.lastInstantiationsInFrame = instantiationsThisFrame;
        } else {
          vis.needsModelUpgrade = false;
        }
      }
      vis.isCulled = false;

      if (vis.phase !== enemy.phase) {
        if (vis.phase === 1 && enemy.phase === 2 && enemy.typeId === 'boss_dragon_claw') {
          vis.phase2TransitionTimer = 0.95;
        }
        vis.phase = enemy.phase;
      }
      if (vis.phase2TransitionTimer > 0) {
        vis.phase2TransitionTimer = Math.max(0, vis.phase2TransitionTimer - dt);
      }

      // Nuée InstancedMesh de 3 variantes de souris (36 souris en 3 draw calls) + 3 variantes de Fromages 3D en cinématique
      if (enemy.typeId === 'boss_rat_king' && (!isDead || isBossInDeathCin)) {
        const shouldDeferSwarmOneFrame =
          !vis.ratSwarm &&
          !isBossInIntroCin &&
          !isBossInDeathCin &&
          cin === null &&
          instantiationsThisFrame >= 2 &&
          distFocusSq > 22 * 22;
        if (!vis.ratSwarm && !shouldDeferSwarmOneFrame) {
          vis.ratSwarm = this.createRatKingSwarmVisual();
          vis.root.add(vis.ratSwarm.group);
        }
        const swarm = vis.ratSwarm;
        if (swarm) {
          swarm.group.visible = true;
          const cProg = cin ? Math.min(1, cin.elapsed / Math.max(0.1, cin.duration)) : 0;
          const phaseMult = enemy.phase === 2 ? 1.55 : 1.0;
          const attackExpand =
            enemy.state === 'recover' ? 1.45 : enemy.state === 'windup' ? 0.78 : 1.0;

          for (let v = 0; v < swarm.mouseBatches.length; v++) {
            const batch = swarm.mouseBatches[v];
            const baseSc = swarm.mouseScaleFactors[v];
            const baseOffY = swarm.mouseOffsetYs[v];
            for (let i = 0; i < RAT_SWARM_PER_VARIANT; i++) {
              const gIdx = v * RAT_SWARM_PER_VARIANT + i;
              const a0 = swarm.mouseSeeds[gIdx * 3];
              const r0 = swarm.mouseSeeds[gIdx * 3 + 1];
              const spd = swarm.mouseSeeds[gIdx * 3 + 2] * phaseMult;

              let mx = 0;
              let my = baseOffY;
              let mz = 0;
              let yaw = 0;
              let sc = baseSc;

              if (isBossInDeathCin) {
                // Fuite radiale paniquée des souris lors de la cinématique de fin
                const fleeDist = r0 + cProg * 11.5;
                const angle = a0 + cProg * spd * 0.45;
                mx = Math.cos(angle) * fleeDist;
                mz = Math.sin(angle) * fleeDist;
                my = baseOffY + Math.abs(Math.sin(this.animTime * 18 + gIdx)) * 0.24;
                yaw = Math.atan2(mx, mz);
                sc = baseSc * Math.max(0.02, 1 - Math.max(0, cProg - 0.55) / 0.45);
              } else if (isBossInIntroCin) {
                // Éruption tourbillonnante autour du trône gothique au début du combat
                const swirlRadius = 1.15 + cProg * (r0 * 1.15);
                const angle = a0 + this.animTime * spd * 1.35;
                mx = Math.cos(angle) * swirlRadius;
                mz = Math.sin(angle) * swirlRadius;
                my = baseOffY + Math.abs(Math.sin(this.animTime * 14 + gIdx)) * 0.22;
                yaw = angle + (spd >= 0 ? Math.PI : 0);
              } else {
                // Combat actif : meute dynamique qui orbite et surgit lors des attaques du Roi Rat
                const orbitR = r0 * attackExpand + Math.sin(this.animTime * 2.4 + gIdx) * 0.35;
                const angle = a0 + this.animTime * spd;
                mx = Math.cos(angle) * orbitR;
                mz = Math.sin(angle) * orbitR;
                my = baseOffY + Math.abs(Math.sin(this.animTime * 13 * phaseMult + gIdx)) * 0.16;
                yaw = angle + (spd >= 0 ? Math.PI : 0);
              }

              _swarmDummy.position.set(mx, my, mz);
              _swarmDummy.rotation.set(0, yaw, 0);
              _swarmDummy.scale.setScalar(sc);
              _swarmDummy.updateMatrix();
              batch.setMatrixAt(i, _swarmDummy.matrix);
            }
            batch.instanceMatrix.needsUpdate = true;
          }

          // Chorégraphie des 3 variantes de Fromages 3D en cinématique de début & de fin
          if (isBossInIntroCin || isBossInDeathCin) {
            swarm.cheeseGroup.visible = true;
            for (let c = 0; c < swarm.cheeses.length; c++) {
              const cObj = swarm.cheeses[c];
              const baseAngle = (c / swarm.cheeses.length) * Math.PI * 2;
              if (isBossInDeathCin) {
                const scatter = 1.8 + cProg * 5.6;
                const bounce = Math.abs(Math.sin(cProg * Math.PI * 2.5 + c * 0.9)) * (1.25 - cProg * 0.75);
                cObj.position.set(
                  Math.cos(baseAngle + cProg * 0.6) * scatter,
                  Math.max(0.05, bounce),
                  Math.sin(baseAngle + cProg * 0.6) * scatter,
                );
                cObj.rotation.set(cProg * 4.5 + c, cProg * 6.5 + c, cProg * 3.2);
                const fadeScale = cProg > 0.75 ? Math.max(0.05, 1 - (cProg - 0.75) / 0.25) : 1;
                cObj.scale.setScalar(fadeScale);
              } else {
                // Cinématique d'intro : festin royal de fromages flottants/tournoyants devant le trône
                const introAngle = baseAngle + this.animTime * 1.15;
                const introR = 2.0 + Math.sin(cProg * Math.PI) * 0.65;
                cObj.position.set(
                  Math.cos(introAngle) * introR,
                  0.28 + Math.sin(this.animTime * 3.6 + c) * 0.22 + cProg * 0.35,
                  Math.sin(introAngle) * introR,
                );
                cObj.rotation.set(0, introAngle * 1.4, Math.sin(this.animTime * 2.5 + c) * 0.14);
                cObj.scale.setScalar(0.85 + Math.sin(cProg * Math.PI) * 0.25);
              }
            }
          } else {
            swarm.cheeseGroup.visible = false;
          }
        }
      } else if (vis.ratSwarm) {
        vis.ratSwarm.group.visible = false;
      }

      if (isDead) {
        if (vis.activeState !== 'death') {
          vis.activeState = 'death';
          this.switchEnemyAnimation(vis, 'death', justEnteredFrustum, false);
        }
        if (vis.mixer) {
          if (justEnteredFrustum) {
            this.syncEnemyMixerToAiPhase(vis, enemy, true);
          } else if (dt > 0) {
            vis.mixer.update(dt);
          }
        }
        if (isBossInDeathCin && cin) {
          const cProg = Math.min(1, cin.elapsed / Math.max(0.1, cin.duration));
          vis.root.visible = true;
          vis.root.position.set(enemy.x, 0, enemy.z);
          vis.hpGroup.visible = false;
          const shrink = cProg > 0.65 ? Math.max(0.05, 1 - (cProg - 0.65) / 0.35) : 1;
          vis.modelPivot.scale.setScalar(shrink);
          vis.modelPivot.rotation.z = cProg * 0.85;
          for (const mat of vis.materials) {
            mat.emissive.setHex(enemy.typeId === 'boss_dragon_claw' ? 0xff6224 : 0xffcc66);
            mat.emissiveIntensity = (0.6 + Math.abs(Math.sin(this.animTime * 16)) * 1.0) * (1 - cProg * 0.4);
          }
          continue;
        }

        if ((enemy.deathTimer ?? 0) > 0 && (enemy.deathDuration ?? 0) > 0) {
          const dProg = 1 - (enemy.deathTimer ?? 0) / Math.max(0.05, enemy.deathDuration ?? 0.35);
          vis.root.visible = true;
          vis.root.position.set(enemy.x, 0, enemy.z);
          vis.hpGroup.visible = false;
          vis.modelPivot.rotation.z = dProg * 1.25;
          vis.modelPivot.position.y = Math.sin(dProg * Math.PI) * 0.35;
          vis.modelPivot.scale.setScalar(Math.max(0.08, 1 - dProg * 0.85));
          continue;
        }

        vis.root.visible = false;
        continue;
      }

      vis.root.visible = true;
      vis.root.position.set(enemy.x, 0, enemy.z);
      vis.modelPivot.rotation.z = 0;

      const isStaggered = enemy.state === 'staggered' || (enemy.staggeredTimer ?? 0) > 0;
      const isChilled = enemy.slowTimer > 0 || hasStatus(enemy, 'chill');

      const moveSpeed = Math.hypot(enemy.vx ?? 0, enemy.vz ?? 0);
      let enemyState: EnemyAnimState = 'idle';
      if (isStaggered) {
        enemyState = 'hurt';
      } else if (enemy.state === 'windup') {
        enemyState = 'windup';
      } else if (enemy.state === 'recover') {
        enemyState = 'attack';
      } else if (enemy.hitFlashTimer > 0 && enemy.state === 'idle' && moveSpeed <= 0.25) {
        enemyState = 'hurt';
      } else if (enemy.state === 'chase' || moveSpeed > 0.25) {
        enemyState = 'move';
      }
      if (vis.activeState !== enemyState || justEnteredFrustum) {
        vis.activeState = enemyState;
        this.switchEnemyAnimation(vis, enemyState, justEnteredFrustum, isChilled);
      } else if (vis.activeAction) {
        this.switchEnemyAnimation(vis, enemyState, false, isChilled);
      }
      vis.lastStateName = enemy.state;

      // 3. Actualisation de l'AnimationMixer uniquement dans le frustum avec synchronisation exacte de phase IA lors de l'entrée/retour
      if (vis.mixer) {
        if (justEnteredFrustum) {
          this.syncEnemyMixerToAiPhase(vis, enemy, false);
        } else if (dt > 0) {
          vis.mixer.update(dt);
        }
      }

      const isMimic = enemy.typeId === 'mimic';
      const isMimicDisguised = isMimic && enemy.state === 'disguised';
      const isMimicReveal = isMimic && enemy.state === 'reveal';

      // Orientation 3D naturelle (synchronisée instantanément lors de la réentrée dans le frustum)
      if (!isMimicDisguised) {
        const lookDx =
          moveSpeed > 0.3 ? (enemy.vx ?? 0) : state.player.x - enemy.x;
        const lookDz =
          moveSpeed > 0.3 ? (enemy.vz ?? 0) : state.player.z - enemy.z;
        if (Math.hypot(lookDx, lookDz) > 0.05) {
          const targetYaw = Math.atan2(lookDx, lookDz);
          if (justEnteredFrustum) {
            vis.facingYaw = targetYaw;
          } else {
            let diff = targetYaw - vis.facingYaw;
            while (diff > Math.PI) diff -= Math.PI * 2;
            while (diff < -Math.PI) diff += Math.PI * 2;
            vis.facingYaw += diff * Math.min(1, dt * 10);
          }
        }
      } else {
        vis.facingYaw = 0;
      }
      vis.modelPivot.rotation.y = vis.facingYaw;

      // Squash & stretch 3D expressif + animations procédurales de secours (gobelin/loup/bossrat/mimic)
      let scaleXZ = 1;
      let scaleY = 1;
      let hopY = 0;
      let pitchX = 0;
      const hasSkeletalClips =
        (vis.mixer !== null && vis.hasEmbeddedClips) ||
        Boolean(vis.slimeRig || vis.goblinRig || vis.wolfRig);

      if (isMimic) {
        if (vis.mimicTongueNode) {
          vis.mimicTongueNode.scale.setScalar(isMimicDisguised ? 0.001 : 1);
        }
        if (vis.mimicTongueMeshes) {
          for (let mIdx = 0; mIdx < vis.mimicTongueMeshes.length; mIdx++) {
            vis.mimicTongueMeshes[mIdx].visible = !isMimicDisguised;
          }
        }
      }

      if (isMimicDisguised) {
        // Presque immobile comme un vrai coffre, avec un très léger frémissement suspect toutes les ~3,8 s
        const twitchCycle = (this.animTime + (enemy.mimicTwitchPhase ?? vis.animSeed)) % 3.8;
        if (twitchCycle < 0.28) {
          const tProg = twitchCycle / 0.28;
          const shiver = Math.sin(tProg * Math.PI * 4) * 0.035;
          vis.modelPivot.rotation.z = shiver;
          if (vis.mimicLidNode) {
            vis.mimicLidNode.rotation.x =
              (vis.mimicLidBaseRotX ?? 0) - Math.sin(tProg * Math.PI) * 0.16;
          }
        } else if (vis.mimicLidNode) {
          vis.mimicLidNode.rotation.x = vis.mimicLidBaseRotX ?? 0;
        }
        if (vis.mimicTongueNode) {
          vis.mimicTongueNode.rotation.x = vis.mimicTongueBaseRotX ?? 0;
        }
      } else if (isMimicReveal) {
        const rProg = 1 - Math.max(0, Math.min(1, enemy.stateTimer / 0.52));
        const leapArc = Math.sin(rProg * Math.PI);
        hopY = leapArc * 1.45;
        scaleY = 1 + leapArc * 0.34;
        scaleXZ = 1.14 - leapArc * 0.12;
        if (vis.mimicLidNode) {
          vis.mimicLidNode.rotation.x =
            (vis.mimicLidBaseRotX ?? 0) - Math.sin(Math.min(1, rProg * 1.55) * Math.PI * 0.5) * 1.28;
        }
        if (vis.mimicTongueNode) {
          vis.mimicTongueNode.rotation.x =
            (vis.mimicTongueBaseRotX ?? 0) + Math.sin(this.animTime * 22) * 0.45;
        }
      } else if (isStaggered) {
        if (!vis.wolfRig && !vis.slimeRig) {
          const wobble = Math.sin(this.animTime * 16) * 0.06;
          scaleXZ = 1.08 + wobble;
          scaleY = 0.86 - wobble * 0.5;
          pitchX = -0.14 + Math.sin(this.animTime * 18) * 0.08;
        }
        if (vis.mimicLidNode) {
          vis.mimicLidNode.rotation.x =
            (vis.mimicLidBaseRotX ?? 0) - 0.65 + Math.sin(this.animTime * 14) * 0.14;
        }
      } else if (enemy.state === 'windup') {
        if (!vis.wolfRig && !vis.slimeRig) {
          const pulse = 1 + Math.sin(this.animTime * 22) * 0.06;
          scaleXZ = 1.1 * pulse;
          scaleY = 0.9 / pulse;
          pitchX = hasSkeletalClips ? -0.06 : -0.18;
        }
        if (vis.mimicLidNode) {
          vis.mimicLidNode.rotation.x =
            (vis.mimicLidBaseRotX ?? 0) - 1.22 + Math.sin(this.animTime * 28) * 0.08;
        }
        if (vis.mimicTongueNode) {
          vis.mimicTongueNode.rotation.x =
            (vis.mimicTongueBaseRotX ?? 0) + Math.sin(this.animTime * 26) * 0.35;
        }
      } else if (enemy.state === 'recover') {
        this.computeEnemyAiStateElapsedSec(
          enemy,
          false,
          vis.animSeed,
          this.enemyTimingScratch,
        );
        const recoverProg = this.enemyTimingScratch.progress;
        if (isMimic) {
          const snap = Math.sin(recoverProg * Math.PI);
          scaleXZ = 1.14;
          scaleY = 0.88;
          pitchX = 0.14;
          if (vis.mimicLidNode) {
            vis.mimicLidNode.rotation.x = (vis.mimicLidBaseRotX ?? 0) - (0.18 + snap * 0.65);
          }
          if (vis.mimicTongueNode) {
            vis.mimicTongueNode.rotation.x =
              (vis.mimicTongueBaseRotX ?? 0) + Math.sin(recoverProg * Math.PI * 2) * 0.42;
          }
        } else if (!vis.wolfRig && !vis.slimeRig) {
          // Élan d'attaque vers l'avant synchronisé avec la progression réelle de l'état IA `recover`
          const lunge = Math.sin(recoverProg * Math.PI);
          pitchX = hasSkeletalClips ? 0.08 * lunge : 0.24 * lunge;
          scaleXZ = 1.04 + lunge * 0.04;
          scaleY = 0.96 - lunge * 0.03;
        }
      } else if (enemy.state === 'chase') {
        if (!vis.wolfRig && !vis.slimeRig) {
          const pace =
            enemy.typeId === 'slime_yarn' || enemy.typeId === 'swamp_toad'
              ? 7.5
              : isMimic
                ? 8.8
                : enemy.typeId === 'thorn_wolf'
                  ? 12.0
                  : 9.5;
          const hop = Math.abs(Math.sin(this.animTime * pace + vis.animSeed));
          const amp =
            enemy.typeId === 'slime_yarn' || enemy.typeId === 'swamp_toad'
              ? 0.28
              : isMimic
                ? 0.28
                : enemy.typeId === 'thorn_wolf'
                  ? 0.25
                  : hasSkeletalClips
                    ? 0.06
                    : 0.16;
          scaleXZ = 1.05 - hop * 0.08;
          scaleY = 0.95 + hop * 0.1;
          hopY = hop * amp;
          if (!hasSkeletalClips) {
            if (enemy.typeId === 'thorn_wolf') {
              // Galop félin/lupin : bascule avant-arrière synchronisée avec la foulée
              const stridePhase = this.animTime * pace + vis.animSeed;
              pitchX = Math.cos(stridePhase) * 0.18;
              vis.modelPivot.rotation.z = Math.sin(stridePhase * 0.5) * 0.06;
            } else {
              pitchX = 0.09 + Math.sin(this.animTime * pace + vis.animSeed) * 0.07;
              vis.modelPivot.rotation.z = Math.sin(this.animTime * pace * 0.5 + vis.animSeed) * 0.07;
            }
          }
        }
        if (vis.mimicLidNode) {
          const hop = Math.abs(Math.sin(this.animTime * 8.8 + vis.animSeed));
          vis.mimicLidNode.rotation.x = (vis.mimicLidBaseRotX ?? 0) - (0.35 + hop * 0.68);
        }
        if (vis.mimicTongueNode) {
          vis.mimicTongueNode.rotation.x =
            (vis.mimicTongueBaseRotX ?? 0) + Math.sin(this.animTime * 14 + vis.animSeed) * 0.3;
        }
      } else {
        if (!vis.wolfRig && !vis.slimeRig) {
          const breath = Math.sin(this.animTime * 2.8 + vis.animSeed) * 0.025;
          scaleXZ = 1 - breath * 0.5;
          scaleY = 1 + breath;
          if (enemy.typeId === 'thorn_wolf') {
            pitchX = Math.sin(this.animTime * 2.6 + vis.animSeed) * 0.035;
            vis.modelPivot.rotation.z = Math.cos(this.animTime * 1.9 + vis.animSeed) * 0.025;
          } else if (enemy.typeId === 'boss_rat_king') {
            // Ronronnement lourd d'armure mécanique à vapeur
            pitchX = Math.sin(this.animTime * 3.4 + vis.animSeed) * 0.04;
            vis.modelPivot.rotation.z = Math.cos(this.animTime * 2.2 + vis.animSeed) * 0.03;
          }
        }
        if (vis.mimicLidNode) {
          vis.mimicLidNode.rotation.x =
            (vis.mimicLidBaseRotX ?? 0) - (0.42 + Math.sin(this.animTime * 4.5) * 0.18);
        }
        if (vis.mimicTongueNode) {
          vis.mimicTongueNode.rotation.x =
            (vis.mimicTongueBaseRotX ?? 0) + Math.sin(this.animTime * 6 + vis.animSeed) * 0.16;
        }
      }

      // Animation biomécanique par rigs & segments (Slime 9 os hydrostatiques, Gobelin 19 os, Loup quadrupède 24 os)
      if (vis.slimeRig) {
        updateSlimeSegmentedRig(
          vis.slimeRig,
          isStaggered ? 'staggered' : enemy.state,
          this.animTime,
          vis.animSeed,
          moveSpeed,
          enemy.stateTimer,
          enemy.activePatternId,
        );
      }
      if (vis.goblinRig) {
        updateGoblinSegmentedRig(
          vis.goblinRig,
          enemy.state,
          this.animTime,
          vis.animSeed,
          moveSpeed,
        );
      }
      if (vis.wolfRig) {
        updateWolfSegmentedRig(
          vis.wolfRig,
          isStaggered ? 'staggered' : enemy.state,
          this.animTime,
          vis.animSeed,
          moveSpeed,
          enemy.stateTimer,
          enemy.activePatternId,
        );
      }

      if (enemy.hitFlashTimer > 0 && !isMimicDisguised) {
        pitchX -= 0.12;
        vis.modelPivot.rotation.z += Math.sin(this.animTime * 42) * 0.09;
      }

      if (vis.iceCoreNode) {
        vis.iceCoreNode.rotation.y = this.animTime * 1.4;
      }

      if (vis.phase2TransitionTimer > 0) {
        const tr = vis.phase2TransitionTimer / 0.95;
        const roarSwell = 1 + Math.sin(tr * Math.PI) * 0.16;
        scaleXZ *= roarSwell;
        scaleY *= roarSwell;
      }

      if (isBossInIntroCin && cin) {
        if (enemy.typeId === 'boss_dragon_claw') {
          const cProg = Math.min(1, cin.elapsed / Math.max(0.1, cin.duration));
          const desc = cProg < 0.55 ? 1 - cProg / 0.55 : 0;
          hopY = desc * desc * 10.5;
          vis.shadowMesh.scale.set(
            enemy.radius * (1.05 - desc * 0.55),
            1,
            enemy.radius * (0.78 - desc * 0.35),
          );
        } else if (enemy.typeId === 'boss_rat_king') {
          hopY = 0.52 + Math.sin(this.animTime * 8) * 0.06;
        }
      } else {
        vis.shadowMesh.scale.set(enemy.radius * 1.05, 1, enemy.radius * 0.78);
      }

      vis.modelPivot.rotation.x = pitchX;
      vis.modelPivot.scale.set(scaleXZ, scaleY, scaleXZ);
      vis.modelPivot.position.y = hopY;

      // Émissif & teintes PBR de combat sur tous les sous-matériaux 3D
      const baseGlow = getEnemyBaseGlow(enemy.typeId);
      let tintHex: number | null = null;
      let emissiveHex = 0x000000;
      let emissiveInt = 0;

      if (enemy.hitFlashTimer > 0) {
        emissiveHex = 0xffffff;
        emissiveInt = 1.35;
      } else if (isMimicReveal) {
        tintHex = 0xffd6a5;
        emissiveHex = 0xff3b1f;
        emissiveInt = 0.95 + Math.sin(this.animTime * 28) * 0.35;
      } else if (isStaggered) {
        tintHex = 0xffe8b0;
        emissiveHex = 0xffaa2b;
        emissiveInt = 0.65 + Math.sin(this.animTime * 14) * 0.22;
      } else if (isChilled) {
        tintHex = 0x88dcff;
        emissiveHex = 0x2884c8;
        emissiveInt = 0.52;
      } else if (hasStatus(enemy, 'burn')) {
        tintHex = 0xffc8a0;
        emissiveHex = 0xff5e1a;
        emissiveInt = 0.48 + Math.sin(this.animTime * 10) * 0.14;
      } else if (hasStatus(enemy, 'poison')) {
        tintHex = 0xc8ffb8;
        emissiveHex = 0x46b830;
        emissiveInt = 0.42;
      } else if (hasStatus(enemy, 'shock')) {
        tintHex = 0xfff6b8;
        emissiveHex = 0xffe042;
        emissiveInt = 0.48;
      } else if (hasStatus(enemy, 'bleed')) {
        tintHex = 0xffb8c2;
        emissiveHex = 0xc91e3a;
        emissiveInt = 0.42 + Math.sin(this.animTime * 12) * 0.14;
      } else if (hasStatus(enemy, 'stun')) {
        tintHex = 0xfff4c2;
        emissiveHex = 0xffcf40;
        emissiveInt = 0.46 + Math.sin(this.animTime * 18) * 0.16;
      } else if (hasStatus(enemy, 'curse')) {
        tintHex = 0xd8b4fe;
        emissiveHex = 0x7e22ce;
        emissiveInt = 0.48 + Math.sin(this.animTime * 8) * 0.14;
      } else if (enemy.isBoss && enemy.phase === 2) {
        const surge = vis.phase2TransitionTimer > 0 ? 0.65 * (vis.phase2TransitionTimer / 0.95) : 0;
        tintHex = 0xffd0c4;
        emissiveHex = 0xff3822;
        emissiveInt = 0.78 + Math.sin(this.animTime * 9) * 0.25 + surge;
      } else if (isMimic && !isMimicDisguised) {
        emissiveHex = 0xdc2626;
        emissiveInt = 0.28 + Math.sin(this.animTime * 7 + vis.animSeed) * 0.1;
      } else if (baseGlow) {
        emissiveHex = baseGlow.hex;
        emissiveInt =
          baseGlow.intensity * (0.9 + Math.sin(this.animTime * 3.5 + vis.animSeed) * 0.12);
      }

      if (
        tintHex !== vis.lastTintHex ||
        emissiveHex !== vis.lastEmissiveHex ||
        Math.abs(emissiveInt - vis.lastEmissiveInt) > 0.004
      ) {
        vis.lastTintHex = tintHex;
        vis.lastEmissiveHex = emissiveHex;
        vis.lastEmissiveInt = emissiveInt;
        if (tintHex !== null) {
          this.prismaticColorScratch.setHex(tintHex);
        }
        for (let mIdx = 0; mIdx < vis.materials.length; mIdx++) {
          const mat = vis.materials[mIdx];
          mat.color.copy(vis.baseColors[mIdx]);
          if (tintHex !== null) {
            mat.color.lerp(this.prismaticColorScratch, 0.45);
          }
          mat.emissive.setHex(emissiveHex);
          mat.emissiveIntensity = emissiveInt;
        }
      }

      if (baseGlow || (enemy.isBoss && enemy.phase === 2)) {
        const dSq =
          (enemy.x - state.player.x) * (enemy.x - state.player.x) +
          (enemy.z - state.player.z) * (enemy.z - state.player.z);
        const isPhase2Boss = enemy.isBoss && enemy.phase === 2;
        const effectiveDistSq = isPhase2Boss ? dSq * 0.25 : dSq;
        if (effectiveDistSq < bestEnemyLightDistSq && dSq < 26 * 26) {
          bestEnemyLightDistSq = effectiveDistSq;
          bestEnemyLightX = enemy.x;
          bestEnemyLightY = Math.max(1.2, vis.modelHeight * 0.55);
          bestEnemyLightZ = enemy.z + 0.35;
          if (isPhase2Boss) {
            bestEnemyLightHex = 0xff441e;
            bestEnemyLightInt = 11.5 + Math.sin(this.animTime * 8.0) * 2.2;
            bestEnemyLightRange = 14.5;
          } else if (baseGlow) {
            bestEnemyLightHex = baseGlow.hex;
            bestEnemyLightInt =
              (enemy.isBoss ? 8.5 : 5.2) *
              (0.9 + Math.sin(this.animTime * 3.5 + vis.animSeed) * 0.12);
            bestEnemyLightRange = enemy.isBoss ? 12.0 : 8.5;
          }
        }
      }

      vis.frostRing.visible = isChilled;
      if (isChilled) {
        vis.frostRing.rotation.y = -this.animTime * 1.8;
      }

      if (vis.bossAuraRing && vis.bossAuraMat) {
        const showPhase2 = enemy.isBoss && enemy.phase === 2;
        vis.bossAuraRing.visible = showPhase2;
        if (showPhase2) {
          const p2Scale = enemy.radius * (1.48 + Math.sin(this.animTime * 8) * 0.14);
          vis.bossAuraRing.scale.set(p2Scale, 1, p2Scale);
          vis.bossAuraRing.rotation.y = this.animTime * 1.5;
          vis.bossAuraMat.opacity = 0.58 + Math.sin(this.animTime * 8) * 0.22;
        }
      }

      const isActiveHudBoss = enemy.isBoss && state.activeBossId === enemy.id;
      const activeStatuses = enemy.activeStatuses ?? EMPTY_ACTIVE_STATUSES;
      const hasAnyStatusPip = activeStatuses.length > 0 || isStaggered;
      const showHpBar =
        !isActiveHudBoss &&
        !isMimicDisguised &&
        enemy.hp > 0 &&
        (enemy.hp < enemy.maxHp || hasAnyStatusPip || isMimicReveal);
      vis.hpGroup.visible = showHpBar;
      if (showHpBar) {
        const ratio = Math.max(0.02, Math.min(1, enemy.hp / enemy.maxHp));
        vis.hpFillMesh.scale.x = ratio;
        vis.hpFillMat.color.setHex(ratio > 0.35 ? 0xe63946 : 0xff7b29);

        const pipColors = this.pipColorsScratch;
        pipColors.length = 0;
        if (isStaggered) {
          pipColors.push(0xffc83d);
        }
        for (let s = 0; s < activeStatuses.length && pipColors.length < MAX_ENEMY_STATUS_PIPS; s++) {
          const st = activeStatuses[s];
          if (st.remainingSec > 0) {
            pipColors.push(STATUS_PIP_HEX[st.id] ?? 0xffffff);
          }
        }
        const pipCount = pipColors.length;
        const pipSpacing = 0.31;
        const startX = -((pipCount - 1) * pipSpacing) * 0.5;
        for (let pIdx = 0; pIdx < MAX_ENEMY_STATUS_PIPS; pIdx++) {
          const pip = vis.statusPips[pIdx];
          if (pIdx < pipCount) {
            pip.visible = true;
            pip.position.x = startX + pIdx * pipSpacing;
            const pulse = 0.92 + Math.sin(this.animTime * 8 + pIdx) * 0.12;
            pip.scale.set(pulse, pulse, 1);
            vis.statusPipMats[pIdx].color.setHex(pipColors[pIdx]);
          } else {
            pip.visible = false;
          }
        }
      } else {
        for (let pIdx = 0; pIdx < MAX_ENEMY_STATUS_PIPS; pIdx++) {
          vis.statusPips[pIdx].visible = false;
        }
      }
    }

    if (bestEnemyLightInt > 0.05) {
      this.enemyDynamicLight.visible = true;
      this.enemyDynamicLight.position.set(bestEnemyLightX, bestEnemyLightY, bestEnemyLightZ);
      this.enemyDynamicLight.color.setHex(bestEnemyLightHex);
      this.enemyDynamicLight.intensity = bestEnemyLightInt;
      this.enemyDynamicLight.distance = bestEnemyLightRange;
      setSpriteLight(
        SPRITE_LIGHT_SLOT.ENEMY_OR_SPELL,
        this.enemyDynamicLight.position,
        this.enemyDynamicLight.color,
        this.enemyDynamicLight.intensity,
        this.enemyDynamicLight.distance,
      );
    } else {
      this.enemyDynamicLight.visible = false;
      this.enemyDynamicLight.intensity = 0;
      clearSpriteLight(SPRITE_LIGHT_SLOT.ENEMY_OR_SPELL);
    }

    for (const [id, vis] of this.enemies.entries()) {
      if (!seenIds.has(id)) {
        this.enemies.delete(id);
        this.stashEnemyVisualInCache(id, vis);
      }
    }
  }

  public update(
    state: GameState,
    dt: number,
    shipDeck?: DeckAnchorsLike | null,
    weather?: CapeWeatherWind,
  ): void {
    const safeDt = Math.min(Math.max(dt, 0), 0.05);
    this.animTime += safeDt;
    stepFixed30FpsClock(this.animClock30Fps, safeDt);

    this.updatePlayer(state, safeDt, shipDeck, weather);
    this.updateCompanion(state, safeDt, shipDeck, weather);
    this.updateEnemies(state, safeDt);
  }

  public getCapeDiagnostics(): {
    visible: boolean;
    activeCapeId: string;
    hasCustomFabricTexture: boolean;
    vertexCount: number;
    minWorldY: number;
    maxZViolation: number;
    hemOffsetX: number;
    hemOffsetZ: number;
    lanternActive: boolean;
    lanternIntensity: number;
    lanternSocket: 'belt' | 'hand';
    lanternHandBlend: number;
    lanternSwingAngle: number;
    lanternVisible: boolean;
    lanternLightLevel: number;
    flipOvershootRad: number;
  } {
    const s = this.capeCloth.solver;
    const rootY = this.playerRoot.position.y;
    const tanTilt = Math.tan(Math.abs(SPRITE_TILT_X));
    let minWorldY = Number.POSITIVE_INFINITY;
    let maxZViolation = 0;
    for (let i = 0; i < s.vertexCount; i++) {
      const wy = rootY + s.posY[i];
      if (wy < minWorldY) minWorldY = wy;
      const heroPlaneZ = -Math.max(0, s.posY[i] - this.lastPlayerBounceY) * tanTilt;
      const zDiff = s.posZ[i] - heroPlaneZ;
      if (zDiff > maxZViolation) maxZViolation = zDiff;
    }
    const bottomCenterIdx = (s.rows - 1) * s.cols + Math.floor(s.cols / 2);
    return {
      visible: this.capeCloth.mesh.visible,
      activeCapeId: this.capeCloth.getActiveCapeId(),
      hasCustomFabricTexture: this.capeCloth.hasCustomFabricTexture(),
      vertexCount: s.vertexCount,
      minWorldY: Number.isFinite(minWorldY) ? Math.round(minWorldY * 1000) / 1000 : 0,
      maxZViolation: Math.round(maxZViolation * 1000) / 1000,
      hemOffsetX: Math.round(s.posX[bottomCenterIdx] * 1000) / 1000,
      hemOffsetZ: Math.round(s.posZ[bottomCenterIdx] * 1000) / 1000,
      lanternActive: this.playerLanternLight.visible,
      lanternIntensity: Math.round(this.playerLanternLight.intensity * 100) / 100,
      lanternSocket: this.beltLantern.socket,
      lanternHandBlend: 0,
      lanternSwingAngle: Math.round(this.beltLantern.swingAngle * 1000) / 1000,
      lanternVisible: this.playerLanternMesh.visible,
      lanternLightLevel: Math.round(this.beltLantern.lightLevel * 1000) / 1000,
      flipOvershootRad: Math.round(this.playerFlipOvershoot.overshootRad * 1000) / 1000,
    };
  }

  /**
   * Diagnostic en lecture seule de l'état d'animation 30 FPS (héros, compagnon et ennemis).
   */
  public getAnimationDiagnostics(): {
    hero: {
      state: HeroAnimState;
      dir8: HeroDirection8;
      frameIndex: number;
      frameCount: number;
      finished: boolean;
      uv: Readonly<SpriteUvRect>;
      textureUuid: string;
    };
    companion: {
      state: NpcAnimState;
      is3D: boolean;
    };
    enemies: Record<
      string,
      {
        typeId: EnemyTypeId;
        phase: 1 | 2;
        visible: boolean;
        state: EnemyAnimState;
        is3D: boolean;
      }
    >;
  } {
    const heroClip = this.heroClipsCache?.[this.activeHeroState];
    const enemiesOut: Record<
      string,
      {
        typeId: EnemyTypeId;
        phase: 1 | 2;
        visible: boolean;
        state: EnemyAnimState;
        is3D: boolean;
      }
    > = {};

    for (const [id, vis] of this.enemies.entries()) {
      enemiesOut[id] = {
        typeId: vis.typeId,
        phase: vis.phase,
        visible: vis.root.visible,
        state: vis.activeState,
        is3D: true,
      };
    }

    return {
      hero: {
        state: this.activeHeroState,
        dir8: this.activeHeroDir8,
        frameIndex: this.heroAnimCursor.frameIndex,
        frameCount: heroClip?.frameCount ?? 1,
        finished: this.heroAnimCursor.finished,
        uv: { ...this.heroUvRect },
        textureUuid: this.playerMat.map?.uuid ?? '',
      },
      companion: {
        state: this.activeCompanionState,
        is3D: true,
      },
      enemies: enemiesOut,
    };
  }

  public clear(): void {
    for (const [id, vis] of this.enemies.entries()) {
      this.stashEnemyVisualInCache(id, vis);
    }
    this.enemies.clear();
    this.seenEnemyIds.clear();
    this.hasPrevHeroWorldY = false;
    this.hasPrevCompPos = false;
    this.capeCloth.reset();
  }

  public dispose(): void {
    this.clear();
    for (const vis of this.cachedEnemyVisuals.values()) {
      this.disposeEnemyVisual(vis);
    }
    this.cachedEnemyVisuals.clear();
    clearSpriteLight(SPRITE_LIGHT_SLOT.HERO_LANTERN);
    clearSpriteLight(SPRITE_LIGHT_SLOT.HERO_WEAPON);
    clearSpriteLight(SPRITE_LIGHT_SLOT.COMPANION);
    clearSpriteLight(SPRITE_LIGHT_SLOT.ENEMY_OR_SPELL);
    disposeUvTextureBinding(this.heroUvBinding);
    this.companionMixer?.stopAllAction();
    for (const mat of this.companionMaterials) {
      mat.dispose();
    }
    this.companionMaterials = [];
    this.scene.remove(this.rootGroup);
    this.spriteGeo.dispose();
    this.lanternGeo.dispose();
    this.glowGeo.dispose();
    this.shadowGeo.dispose();
    this.hpBgGeo.dispose();
    this.hpFillGeo.dispose();
    this.statusPipGeo.dispose();
    this.auraRingGeo.dispose();
    this.companionRingGeo.dispose();
    this.companionRingMat.dispose();
    this.companionSparkleGeo.dispose();
    this.companionSparkleMat.dispose();
    this.playerMat.dispose();
    for (const eq of Object.values(this.equipCutouts)) {
      eq.material.dispose();
    }
    this.helmetBackMat.dispose();
    this.heroDeathSpiritMat.dispose();
    this.playerLanternMat.dispose();
    this.capeCloth.dispose();
    this.playerShadowMat.dispose();
    this.playerRegenMat.dispose();
    this.playerShieldMat.dispose();
    this.companionHaloMat.dispose();
    this.companionShadowMat.dispose();
  }
}
