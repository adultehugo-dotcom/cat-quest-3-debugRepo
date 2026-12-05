import * as THREE from 'three';
import { GLTFLoader, type GLTF } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { DRACOLoader } from 'three/examples/jsm/loaders/DRACOLoader.js';
import { KTX2Loader } from 'three/examples/jsm/loaders/KTX2Loader.js';
import { MeshoptDecoder } from 'three/examples/jsm/libs/meshopt_decoder.module.js';
import * as SkeletonUtils from 'three/examples/jsm/utils/SkeletonUtils.js';
import { mergeGeometries } from 'three/examples/jsm/utils/BufferGeometryUtils.js';
import {
  attachProceduralMaiRig,
  attachProceduralSlimeRig,
  attachProceduralWolfRig,
} from './proceduralRigBuilder';

// ============================================================================
// ModelRegistry — Chargeur 3D GLB centralisé (Quaternius / KayKit CC0 + Drop-in externes)
// - Chemins strictement relatifs `./assets/models/...`
// - Manifeste `external-manifest.json` (zéro 404 pour les drop-ins Sketchfab / Unity / Poly Pizza)
// - Normalisation Stylized PBR lumineux (Box3, pivot y = 0, orientation +Z, sRGB, anisotropie)
// - Garde-fou budget triangles + LOD automatique pour modèles lourds (ex: panneau 500k tris)
// - Clonage squelettique propre (`SkeletonUtils.clone`) + clips d'animations
// - Fallbacks 3D multi-pièces Stylized PBR (zéro cube primitif vide)
// ============================================================================

THREE.Cache.enabled = true;

export const HIGH_POLY_TRIANGLE_THRESHOLD = 40_000;

export type ModelKey =
  // Buildings
  | 'building_inn'
  | 'building_forge'
  | 'building_house_1'
  | 'building_house_2'
  | 'building_mill'
  | 'building_bell_tower'
  | 'building_well'
  | 'building_market_stand'
  | 'building_gazebo'
  | 'building_tower'
  | 'building_bridge'
  // Nature (arbres, rochers, buissons, tonneaux, feux)
  | 'nature_oak_tree'
  | 'nature_oak_tree_2'
  | 'nature_twisted_tree'
  | 'nature_swamp_willow'
  | 'nature_snow_pine'
  | 'nature_palm_tree'
  | 'nature_cactus'
  | 'nature_rock'
  | 'nature_rock_moss'
  | 'nature_snow_rock'
  | 'nature_bush'
  | 'nature_flowers'
  | 'nature_barrel'
  | 'nature_bonfire'
  // Nature — Variantes Herbes (6 variantes distinctes)
  | 'nature_grass_1'
  | 'nature_grass_2'
  | 'nature_grass_3'
  | 'nature_grass_4'
  | 'nature_grass_5'
  | 'nature_grass_6'
  // Nature — Variantes Fleurs (6 variantes distinctes)
  | 'nature_flower_1'
  | 'nature_flower_2'
  | 'nature_flower_3'
  | 'nature_flower_4'
  | 'nature_flower_5'
  | 'nature_flower_6'
  // Nature — Variantes Champignons (5 variantes distinctes)
  | 'nature_mushroom_1'
  | 'nature_mushroom_2'
  | 'nature_mushroom_3'
  | 'nature_mushroom_4'
  | 'nature_mushroom_5'
  // Props spéciaux (Panneau de quêtes + feuilles, Trône gothique, 3 Fromages)
  | 'prop_quest_board'
  | 'prop_quest_poster_1'
  | 'prop_quest_poster_2'
  | 'prop_gothic_throne'
  | 'prop_cheese_1'
  | 'prop_cheese_2'
  | 'prop_cheese_3'
  // Dungeon
  | 'dungeon_entrance'
  | 'dungeon_arch'
  | 'dungeon_pillar'
  | 'dungeon_torch'
  | 'dungeon_spikes'
  | 'dungeon_pedestal'
  | 'dungeon_banner'
  | 'dungeon_chest_closed'
  | 'dungeon_chest_open'
  | 'dungeon_chest_gold'
  | 'dungeon_chest_new'
  | 'dungeon_chest_new_gold'
  | 'dungeon_crystal'
  // Ships
  | 'ship_sail'
  | 'ship_pirate'
  // Characters (NPCs, Companion, Enemies, Bosses, Mice)
  | 'char_npc_mayor'
  | 'char_npc_start_mai'
  | 'char_npc_forge'
  | 'char_npc_innkeeper'
  | 'char_companion_fox'
  | 'char_little_spirit'
  | 'char_enemy_wolf'
  | 'char_enemy_slime_frog'
  | 'char_enemy_slime_new'
  | 'char_enemy_goblin_rat'
  | 'char_enemy_goblin_new'
  | 'char_enemy_skeleton_crossbow'
  | 'char_enemy_ice_golem'
  | 'char_enemy_mimic'
  | 'char_enemy_spider'
  | 'char_enemy_snake'
  | 'char_enemy_crab'
  | 'char_enemy_knight'
  | 'char_enemy_shark'
  | 'char_boss_rat_king_new'
  | 'char_boss_dragon'
  | 'char_boss_dragon_new'
  | 'char_mouse_1'
  | 'char_mouse_2'
  | 'char_mouse_3'
  // Items
  | 'item_coin'
  | 'item_sword_gold'
  | 'item_crown'
  | 'item_key'
  | 'item_potion'
  | 'item_fishbone'
  | 'item_skeleton_crossbow';

export interface ModelAssetSpec {
  readonly path: string | null;
  readonly externalDropInFile?: string;
  readonly defaultHeight: number;
  readonly category: 'building' | 'nature' | 'dungeon' | 'ship' | 'character' | 'item' | 'prop';
  readonly defaultColor: number;
  readonly accentColor: number;
  readonly roughness?: number;
  readonly metalness?: number;
  readonly envMapIntensity?: number;
  readonly castShadow?: boolean;
  readonly receiveShadow?: boolean;
  /** Correction d'orientation frontale autour de +Y en radians (convention moteur : avant = +Z). */
  readonly frontRotationY?: number;
  /** Indique un modèle procédural sur-mesure quand aucun GLB externe n'est encore déposé. */
  readonly customFallbackKind?:
    | 'quest_board'
    | 'gothic_throne'
    | 'little_spirit'
    | 'ice_golem'
    | 'mimic'
    | 'start_npc_mai';
}

export interface ExternalDropInSpec {
  readonly modelKey: ModelKey;
  readonly filename: string;
  readonly targetPath: string;
  readonly role: string;
  readonly sourceUrl: string;
  readonly fallbackBehavior: string;
}

export const EXTERNAL_DROP_IN_SPECS: readonly ExternalDropInSpec[] = [
  {
    modelKey: 'prop_quest_board',
    filename: 'quest_board.glb',
    targetPath: 'public/assets/models/external/quest_board.glb',
    role: 'Panneau de quêtes médiéval (avec LOD automatique si > 40k triangles)',
    sourceUrl: 'https://sketchfab.com/3d-models/wooden-medieval-market-notice-board-f79a7040d92e40f0bb6df369dbdddcc8',
    fallbackBehavior: 'Panneau médiéval Stylized PBR multi-pièces + affiches 3D Quaternius épinglées',
  },
  {
    modelKey: 'prop_gothic_throne',
    filename: 'gothic_throne.glb',
    targetPath: 'public/assets/models/external/gothic_throne.glb',
    role: 'Trône gothique du Roi Rat-Spectre',
    sourceUrl: 'https://sketchfab.com/3d-models/gothic-throne-3504556a39b744498eb2cf4ab4b0a5e9',
    fallbackBehavior: 'Trône gothique KayKit/Stylized PBR orné + aura spectrale',
  },
  {
    modelKey: 'char_npc_start_mai',
    filename: 'npc_start_mai.glb',
    targetPath: 'public/assets/models/external/npc_start_mai.glb',
    role: 'PNJ du début (remplace Maire Moustache à Miaou-bourg)',
    sourceUrl: 'https://sketchfab.com/3d-models/mai-shiranui-238a9914b5b04acba248441e8800761c',
    fallbackBehavior: 'Modèle Stylized PBR dédié (éventail, rubans rouges/blancs) avec respiration & look-at',
  },
  {
    modelKey: 'char_little_spirit',
    filename: 'little_spirit.glb',
    targetPath: 'public/assets/models/external/little_spirit.glb',
    role: 'Petit esprit (remplace le compagnon Miaou-sprit)',
    sourceUrl: 'https://sketchfab.com/3d-models/little-spirit-52f8311b02764e6bb0e226259bf3465a',
    fallbackBehavior: 'Esprit lumineux 3D multi-pièces en lévitation avec halo et traînée scintillante',
  },
  {
    modelKey: 'char_enemy_slime_new',
    filename: 'enemy_slime_new.glb',
    targetPath: 'public/assets/models/external/enemy_slime_new.glb',
    role: 'Ennemi Slime (Sketchfab)',
    sourceUrl: 'https://sketchfab.com/3d-models/slime-623716f715d94a6ca43c7a7c66664f6d',
    fallbackBehavior: 'Modèle CC0 Quaternius enemy_slime_frog.glb avec animation squash-and-stretch',
  },
  {
    modelKey: 'char_enemy_ice_golem',
    filename: 'enemy_ice_golem.glb',
    targetPath: 'public/assets/models/external/enemy_ice_golem.glb',
    role: 'Ennemi Golem de glace (Sketchfab)',
    sourceUrl: 'https://sketchfab.com/3d-models/golem-ice-element-d3b3818b16a64c8c973e8b5324e4c5fb',
    fallbackBehavior: 'Golem cristallin 3D multi-pièces PBR (cœur runique cyan, épaulières flottantes)',
  },
  {
    modelKey: 'char_enemy_goblin_new',
    filename: 'enemy_goblin_new.glb',
    targetPath: 'public/assets/models/external/enemy_goblin_new.glb',
    role: 'Ennemi Gobelin animé (Sketchfab)',
    sourceUrl: 'https://sketchfab.com/3d-models/goblin-game-character-rigged-and-animated-4073bb74c4c349e6b2aa19152950055a',
    fallbackBehavior: 'Modèle CC0 Quaternius enemy_goblin_rat.glb avec clips squelettiques',
  },
  {
    modelKey: 'char_enemy_mimic',
    filename: 'enemy_mimic.glb',
    targetPath: 'public/assets/models/external/enemy_mimic.glb',
    role: 'Nouvel ennemi Mimic (Unity Asset Store converti en .glb)',
    sourceUrl: 'https://assetstore.unity.com/packages/3d/characters/creatures/rpg-monster-duo-pbr-polyart-157762',
    fallbackBehavior: 'Coffre Mimic 3D articulé (couvercle chest_lid, crocs, yeux rouges, langue) avec animation embuscade',
  },
  {
    modelKey: 'char_boss_rat_king_new',
    filename: 'boss_rat_king_new.glb',
    targetPath: 'public/assets/models/external/boss_rat_king_new.glb',
    role: 'Boss Roi Rat-Spectre (Sketchfab)',
    sourceUrl: 'https://sketchfab.com/3d-models/monster-mouse-c17597bb49b64473be2dd43f91b9769d',
    fallbackBehavior: 'Modèle CC0 Quaternius enemy_goblin_rat.glb couronné + aura spectrale',
  },
  {
    modelKey: 'char_boss_dragon_new',
    filename: 'boss_dragon_new.glb',
    targetPath: 'public/assets/models/external/boss_dragon_new.glb',
    role: 'Boss Dragon Drak-Miaou (Sketchfab)',
    sourceUrl: 'https://sketchfab.com/3d-models/dragon-attck-fe9bb7b446c149749994e3f6eb9574a7',
    fallbackBehavior: 'Modèle CC0 Quaternius boss_dragon.glb avec clips squelettiques et cinématiques',
  },
  {
    modelKey: 'char_mouse_2',
    filename: 'mouse_2.glb',
    targetPath: 'public/assets/models/external/mouse_2.glb',
    role: 'Souris variante 2 pour nuée InstancedMesh du Roi Rat',
    sourceUrl: 'https://sketchfab.com/3d-models/mouse-3608a1ff076747729300a729156c1983',
    fallbackBehavior: 'Variante teintée et redimensionnée de mouse_1.glb (Quaternius CC0)',
  },
  {
    modelKey: 'char_mouse_3',
    filename: 'mouse_3.glb',
    targetPath: 'public/assets/models/external/mouse_3.glb',
    role: 'Souris variante 3 (Poly Pizza)',
    sourceUrl: 'https://poly.pizza/m/F0C845yI4A',
    fallbackBehavior: 'Variante teintée et redimensionnée de mouse_1.glb (Quaternius CC0)',
  },
  {
    modelKey: 'dungeon_chest_new',
    filename: 'chest_sketchfab.glb',
    targetPath: 'public/assets/models/external/chest_sketchfab.glb',
    role: 'Coffre 3D stylisé (Ocean Chest Quaternius)',
    sourceUrl: 'https://sketchfab.com/3d-models/chest-stylized-81e531c8759448d6bc2f3ec70e90d4be',
    fallbackBehavior: 'Coffre articulé KayKit CC0 dungeon/chest_new.glb (couvercle chest_lid animé)',
  },
  {
    modelKey: 'dungeon_crystal',
    filename: 'crystal_new.glb',
    targetPath: 'public/assets/models/external/crystal_new.glb',
    role: 'Cristal de soin lumineux 3D (PBR + émissif)',
    sourceUrl: 'local://external/crystal_new.glb',
    fallbackBehavior: 'Cristal CC0 dungeon/crystal.glb avec aura émissive',
  },
  {
    modelKey: 'char_enemy_wolf',
    filename: 'enemy_wolf_new.glb',
    targetPath: 'public/assets/models/external/enemy_wolf_new.glb',
    role: 'Ennemi Loup 3D PBR',
    sourceUrl: 'local://external/enemy_wolf_new.glb',
    fallbackBehavior: 'Loup CC0 characters/enemy_wolf.glb',
  },
  {
    modelKey: 'dungeon_entrance',
    filename: 'dungeon_portal_new.glb',
    targetPath: 'public/assets/models/external/dungeon_portal_new.glb',
    role: 'Arche / Portail de donjon peint à la main',
    sourceUrl: 'local://external/dungeon_portal_new.glb',
    fallbackBehavior: 'Arche de donjon CC0 dungeon/entrance.glb',
  },
];

export const MODEL_CATALOG: Readonly<Record<ModelKey, ModelAssetSpec>> = {
  // Buildings
  building_inn: {
    path: './assets/models/buildings/inn.glb',
    defaultHeight: 5.4,
    category: 'building',
    defaultColor: 0xd9a86c,
    accentColor: 0xb84a39,
    roughness: 0.72,
    metalness: 0.08,
  },
  building_forge: {
    path: './assets/models/buildings/forge.glb',
    defaultHeight: 4.8,
    category: 'building',
    defaultColor: 0x8d837a,
    accentColor: 0xe87330,
    roughness: 0.78,
    metalness: 0.22,
  },
  building_house_1: {
    path: './assets/models/buildings/house_1.glb',
    defaultHeight: 4.4,
    category: 'building',
    defaultColor: 0xe6d3b3,
    accentColor: 0xc2543a,
    roughness: 0.74,
    metalness: 0.06,
  },
  building_house_2: {
    path: './assets/models/buildings/house_2.glb',
    defaultHeight: 4.6,
    category: 'building',
    defaultColor: 0xdcc6a4,
    accentColor: 0x4b7496,
    roughness: 0.74,
    metalness: 0.06,
  },
  building_mill: {
    path: './assets/models/buildings/mill.glb',
    defaultHeight: 6.4,
    category: 'building',
    defaultColor: 0xd6c4a4,
    accentColor: 0x8e5936,
    roughness: 0.76,
    metalness: 0.08,
  },
  building_bell_tower: {
    path: './assets/models/buildings/bell_tower.glb',
    defaultHeight: 7.2,
    category: 'building',
    defaultColor: 0xc7bea9,
    accentColor: 0xe6b84c,
    roughness: 0.72,
    metalness: 0.16,
  },
  building_well: {
    path: './assets/models/buildings/well.glb',
    defaultHeight: 2.8,
    category: 'building',
    defaultColor: 0x9c968d,
    accentColor: 0x5ba8cc,
    roughness: 0.78,
    metalness: 0.08,
  },
  building_market_stand: {
    path: './assets/models/buildings/market_stand.glb',
    defaultHeight: 2.9,
    category: 'building',
    defaultColor: 0xa66f3f,
    accentColor: 0xd94848,
    roughness: 0.75,
    metalness: 0.05,
  },
  building_gazebo: {
    path: './assets/models/buildings/gazebo.glb',
    defaultHeight: 4.2,
    category: 'building',
    defaultColor: 0xd9c29e,
    accentColor: 0x628c5c,
    roughness: 0.72,
    metalness: 0.08,
  },
  building_tower: {
    path: './assets/models/buildings/tower.glb',
    defaultHeight: 8.4,
    category: 'building',
    defaultColor: 0x9c9891,
    accentColor: 0xf0c14b,
    roughness: 0.74,
    metalness: 0.14,
  },
  building_bridge: {
    path: './assets/models/buildings/bridge.glb',
    defaultHeight: 2.2,
    category: 'building',
    defaultColor: 0x996d44,
    accentColor: 0x735032,
    roughness: 0.82,
    metalness: 0.06,
  },

  // Nature — Arbres, Rochers, Buissons
  nature_oak_tree: {
    path: './assets/models/nature/oak_tree.glb',
    defaultHeight: 4.6,
    category: 'nature',
    defaultColor: 0x4f9442,
    accentColor: 0x7a5134,
    roughness: 0.84,
    metalness: 0.02,
  },
  nature_oak_tree_2: {
    path: './assets/models/nature/oak_tree_2.glb',
    defaultHeight: 4.8,
    category: 'nature',
    defaultColor: 0x5ba64b,
    accentColor: 0x6e472d,
    roughness: 0.84,
    metalness: 0.02,
  },
  nature_twisted_tree: {
    path: './assets/models/nature/twisted_tree.glb',
    defaultHeight: 4.9,
    category: 'nature',
    defaultColor: 0x5c4f44,
    accentColor: 0x456e57,
    roughness: 0.86,
    metalness: 0.02,
  },
  nature_swamp_willow: {
    path: './assets/models/nature/swamp_willow.glb',
    defaultHeight: 5.2,
    category: 'nature',
    defaultColor: 0x4c7c59,
    accentColor: 0x5c4b3c,
    roughness: 0.85,
    metalness: 0.02,
  },
  nature_snow_pine: {
    path: './assets/models/nature/snow_pine.glb',
    defaultHeight: 5.1,
    category: 'nature',
    defaultColor: 0x3b6e5c,
    accentColor: 0xeef6ff,
    roughness: 0.76,
    metalness: 0.04,
  },
  nature_palm_tree: {
    path: './assets/models/nature/palm_tree.glb',
    defaultHeight: 5.4,
    category: 'nature',
    defaultColor: 0x63ad44,
    accentColor: 0x9c7246,
    roughness: 0.82,
    metalness: 0.02,
  },
  nature_cactus: {
    path: './assets/models/nature/cactus.glb',
    defaultHeight: 2.6,
    category: 'nature',
    defaultColor: 0x4d8f49,
    accentColor: 0xe3b84b,
    roughness: 0.78,
    metalness: 0.02,
  },
  nature_rock: {
    path: './assets/models/nature/rock.glb',
    defaultHeight: 1.9,
    category: 'nature',
    defaultColor: 0x87847f,
    accentColor: 0x686560,
    roughness: 0.88,
    metalness: 0.06,
  },
  nature_rock_moss: {
    path: './assets/models/nature/rock_moss.glb',
    defaultHeight: 2.0,
    category: 'nature',
    defaultColor: 0x768274,
    accentColor: 0x4f7d47,
    roughness: 0.86,
    metalness: 0.05,
  },
  nature_snow_rock: {
    path: './assets/models/nature/snow_rock.glb',
    defaultHeight: 2.1,
    category: 'nature',
    defaultColor: 0x97a8bd,
    accentColor: 0xf2f7ff,
    roughness: 0.76,
    metalness: 0.08,
  },
  nature_bush: {
    path: './assets/models/nature/bush.glb',
    defaultHeight: 1.35,
    category: 'nature',
    defaultColor: 0x4b8f42,
    accentColor: 0x72b354,
    roughness: 0.86,
    metalness: 0.02,
    castShadow: false,
  },
  nature_flowers: {
    path: './assets/models/nature/flowers.glb',
    defaultHeight: 0.75,
    category: 'nature',
    defaultColor: 0xf2c94c,
    accentColor: 0x5aa64b,
    roughness: 0.75,
    metalness: 0.02,
    castShadow: false,
  },
  nature_barrel: {
    path: './assets/models/nature/barrel.glb',
    defaultHeight: 1.25,
    category: 'nature',
    defaultColor: 0x8c5a34,
    accentColor: 0x4d4d52,
    roughness: 0.74,
    metalness: 0.18,
  },
  nature_bonfire: {
    path: './assets/models/nature/bonfire.glb',
    defaultHeight: 1.5,
    category: 'nature',
    defaultColor: 0x754b2c,
    accentColor: 0xff8c2b,
    roughness: 0.72,
    metalness: 0.05,
  },

  // Nature — 6 Variantes Herbes (Quaternius Ultimate Stylized Nature CC0)
  nature_grass_1: {
    path: './assets/models/nature/grass_1.glb',
    defaultHeight: 0.58,
    category: 'nature',
    defaultColor: 0x62a846,
    accentColor: 0x85c95c,
    roughness: 0.82,
    metalness: 0.01,
    castShadow: false,
    receiveShadow: true,
  },
  nature_grass_2: {
    path: './assets/models/nature/grass_2.glb',
    defaultHeight: 0.52,
    category: 'nature',
    defaultColor: 0x559c41,
    accentColor: 0x7cc454,
    roughness: 0.82,
    metalness: 0.01,
    castShadow: false,
    receiveShadow: true,
  },
  nature_grass_3: {
    path: './assets/models/nature/grass_3.glb',
    defaultHeight: 0.66,
    category: 'nature',
    defaultColor: 0x4f913d,
    accentColor: 0x76b84f,
    roughness: 0.82,
    metalness: 0.01,
    castShadow: false,
    receiveShadow: true,
  },
  nature_grass_4: {
    path: './assets/models/nature/grass_4.glb',
    defaultHeight: 0.48,
    category: 'nature',
    defaultColor: 0x6bb54c,
    accentColor: 0x91d166,
    roughness: 0.82,
    metalness: 0.01,
    castShadow: false,
    receiveShadow: true,
  },
  nature_grass_5: {
    path: './assets/models/nature/grass_5.glb',
    defaultHeight: 0.62,
    category: 'nature',
    defaultColor: 0x589e47,
    accentColor: 0x88c75e,
    roughness: 0.82,
    metalness: 0.01,
    castShadow: false,
    receiveShadow: true,
  },
  nature_grass_6: {
    path: './assets/models/nature/grass_6.glb',
    defaultHeight: 0.72,
    category: 'nature',
    defaultColor: 0x68ab48,
    accentColor: 0x9ad463,
    roughness: 0.82,
    metalness: 0.01,
    castShadow: false,
    receiveShadow: true,
  },

  // Nature — 6 Variantes Fleurs (Quaternius CC0)
  nature_flower_1: {
    path: './assets/models/nature/flower_1.glb',
    defaultHeight: 0.68,
    category: 'nature',
    defaultColor: 0xf7d046,
    accentColor: 0x5ba84c,
    roughness: 0.74,
    metalness: 0.02,
    castShadow: false,
  },
  nature_flower_2: {
    path: './assets/models/nature/flower_2.glb',
    defaultHeight: 0.72,
    category: 'nature',
    defaultColor: 0xf27999,
    accentColor: 0x54a047,
    roughness: 0.74,
    metalness: 0.02,
    castShadow: false,
  },
  nature_flower_3: {
    path: './assets/models/nature/flower_3.glb',
    defaultHeight: 0.66,
    category: 'nature',
    defaultColor: 0x73b7ff,
    accentColor: 0x58a64d,
    roughness: 0.74,
    metalness: 0.02,
    castShadow: false,
  },
  nature_flower_4: {
    path: './assets/models/nature/flower_4.glb',
    defaultHeight: 0.74,
    category: 'nature',
    defaultColor: 0xfff3c4,
    accentColor: 0x62ab4f,
    roughness: 0.74,
    metalness: 0.02,
    castShadow: false,
  },
  nature_flower_5: {
    path: './assets/models/nature/flower_5.glb',
    defaultHeight: 0.7,
    category: 'nature',
    defaultColor: 0xc88cff,
    accentColor: 0x4e9946,
    roughness: 0.74,
    metalness: 0.02,
    castShadow: false,
  },
  nature_flower_6: {
    path: './assets/models/nature/flower_6.glb',
    defaultHeight: 0.76,
    category: 'nature',
    defaultColor: 0xff8c52,
    accentColor: 0x58a147,
    roughness: 0.74,
    metalness: 0.02,
    castShadow: false,
  },

  // Nature — 5 Variantes Champignons (Quaternius CC0)
  nature_mushroom_1: {
    path: './assets/models/nature/mushroom_1.glb',
    defaultHeight: 0.65,
    category: 'nature',
    defaultColor: 0xd9433b,
    accentColor: 0xf7eedc,
    roughness: 0.68,
    metalness: 0.04,
    castShadow: false,
  },
  nature_mushroom_2: {
    path: './assets/models/nature/mushroom_2.glb',
    defaultHeight: 0.78,
    category: 'nature',
    defaultColor: 0xe6843c,
    accentColor: 0xf4e8d1,
    roughness: 0.68,
    metalness: 0.04,
    castShadow: false,
  },
  nature_mushroom_3: {
    path: './assets/models/nature/mushroom_3.glb',
    defaultHeight: 0.7,
    category: 'nature',
    defaultColor: 0x8b6ad9,
    accentColor: 0xdbcfff,
    roughness: 0.62,
    metalness: 0.06,
    castShadow: false,
  },
  nature_mushroom_4: {
    path: './assets/models/nature/mushroom_4.glb',
    defaultHeight: 0.58,
    category: 'nature',
    defaultColor: 0xb87a4b,
    accentColor: 0xebdcc0,
    roughness: 0.72,
    metalness: 0.04,
    castShadow: false,
  },
  nature_mushroom_5: {
    path: './assets/models/nature/mushroom_5.glb',
    defaultHeight: 0.85,
    category: 'nature',
    defaultColor: 0x3ecfb2,
    accentColor: 0xb2fff0,
    roughness: 0.52,
    metalness: 0.08,
    castShadow: false,
  },

  // Props spéciaux (Panneau de quêtes + feuilles, Trône gothique, 3 Fromages)
  prop_quest_board: {
    path: null,
    externalDropInFile: 'quest_board.glb',
    defaultHeight: 3.15,
    category: 'prop',
    defaultColor: 0x7c4f2b,
    accentColor: 0xc2935b,
    roughness: 0.78,
    metalness: 0.14,
    customFallbackKind: 'quest_board',
  },
  prop_quest_poster_1: {
    path: './assets/models/props/quest_poster_1.glb',
    defaultHeight: 0.52,
    category: 'prop',
    defaultColor: 0xf4e3be,
    accentColor: 0xb8382c,
    roughness: 0.85,
    metalness: 0.02,
    castShadow: false,
  },
  prop_quest_poster_2: {
    path: './assets/models/props/quest_poster_2.glb',
    defaultHeight: 0.48,
    category: 'prop',
    defaultColor: 0xede0c2,
    accentColor: 0xd99b26,
    roughness: 0.85,
    metalness: 0.02,
    castShadow: false,
  },
  prop_gothic_throne: {
    path: './assets/models/props/throne_chair.glb',
    externalDropInFile: 'gothic_throne.glb',
    defaultHeight: 3.9,
    category: 'prop',
    defaultColor: 0x3c2d4d,
    accentColor: 0xd9a838,
    roughness: 0.54,
    metalness: 0.38,
    customFallbackKind: 'gothic_throne',
  },
  prop_cheese_1: {
    path: './assets/models/props/cheese_1.glb',
    defaultHeight: 0.72,
    category: 'prop',
    defaultColor: 0xf5c842,
    accentColor: 0xdba022,
    roughness: 0.65,
    metalness: 0.05,
    castShadow: false,
  },
  prop_cheese_2: {
    path: './assets/models/props/cheese_2.glb',
    defaultHeight: 0.56,
    category: 'prop',
    defaultColor: 0xfad45c,
    accentColor: 0xd99b26,
    roughness: 0.65,
    metalness: 0.05,
    castShadow: false,
  },
  prop_cheese_3: {
    path: './assets/models/props/cheese_3.glb',
    defaultHeight: 0.48,
    category: 'prop',
    defaultColor: 0xffe066,
    accentColor: 0xe3a82b,
    roughness: 0.62,
    metalness: 0.05,
    castShadow: false,
  },

  // Dungeon
  dungeon_entrance: {
    path: './assets/models/dungeon/entrance.glb',
    externalDropInFile: 'dungeon_portal_new.glb',
    defaultHeight: 4.8,
    category: 'dungeon',
    defaultColor: 0x6f6c78,
    accentColor: 0x9b66ff,
    roughness: 0.78,
    metalness: 0.14,
  },
  dungeon_arch: {
    path: './assets/models/dungeon/arch.glb',
    externalDropInFile: 'dungeon_portal_new.glb',
    defaultHeight: 4.5,
    category: 'dungeon',
    defaultColor: 0x75727d,
    accentColor: 0x5c5866,
    roughness: 0.82,
    metalness: 0.12,
  },
  dungeon_pillar: {
    path: './assets/models/dungeon/pillar.glb',
    defaultHeight: 4.2,
    category: 'dungeon',
    defaultColor: 0x7d7a85,
    accentColor: 0x5c5866,
    roughness: 0.82,
    metalness: 0.12,
  },
  dungeon_torch: {
    path: './assets/models/dungeon/torch.glb',
    defaultHeight: 2.1,
    category: 'dungeon',
    defaultColor: 0x5e4a3d,
    accentColor: 0xffa033,
    roughness: 0.65,
    metalness: 0.35,
  },
  dungeon_spikes: {
    path: './assets/models/dungeon/spikes.glb',
    defaultHeight: 0.9,
    category: 'dungeon',
    defaultColor: 0x8f949e,
    accentColor: 0x454952,
    roughness: 0.45,
    metalness: 0.55,
  },
  dungeon_pedestal: {
    path: './assets/models/dungeon/pedestal.glb',
    defaultHeight: 1.5,
    category: 'dungeon',
    defaultColor: 0x888491,
    accentColor: 0x62d9b0,
    roughness: 0.75,
    metalness: 0.15,
  },
  dungeon_banner: {
    path: './assets/models/dungeon/banner.glb',
    defaultHeight: 3.1,
    category: 'dungeon',
    defaultColor: 0xb53232,
    accentColor: 0xf2c94c,
    roughness: 0.72,
    metalness: 0.12,
  },
  dungeon_chest_closed: {
    path: './assets/models/dungeon/chest_closed.glb',
    defaultHeight: 1.15,
    category: 'dungeon',
    defaultColor: 0x8c552b,
    accentColor: 0xf2c94c,
    roughness: 0.58,
    metalness: 0.35,
  },
  dungeon_chest_open: {
    path: './assets/models/dungeon/chest_open.glb',
    defaultHeight: 1.25,
    category: 'dungeon',
    defaultColor: 0x8c552b,
    accentColor: 0xf2c94c,
    roughness: 0.58,
    metalness: 0.35,
  },
  dungeon_chest_gold: {
    path: './assets/models/dungeon/chest_gold.glb',
    defaultHeight: 1.3,
    category: 'dungeon',
    defaultColor: 0xebba34,
    accentColor: 0xff6238,
    roughness: 0.36,
    metalness: 0.62,
  },
  dungeon_chest_new: {
    path: './assets/models/dungeon/chest_new.glb',
    externalDropInFile: 'chest_sketchfab.glb',
    defaultHeight: 1.24,
    category: 'dungeon',
    defaultColor: 0x8c552b,
    accentColor: 0xf2c94c,
    roughness: 0.52,
    metalness: 0.34,
  },
  dungeon_chest_new_gold: {
    path: './assets/models/dungeon/chest_new_gold.glb',
    externalDropInFile: 'chest_sketchfab.glb',
    defaultHeight: 1.4,
    category: 'dungeon',
    defaultColor: 0xf0be32,
    accentColor: 0xff7038,
    roughness: 0.34,
    metalness: 0.62,
  },
  dungeon_crystal: {
    path: './assets/models/dungeon/crystal.glb',
    externalDropInFile: 'crystal_new.glb',
    defaultHeight: 2.0,
    category: 'dungeon',
    defaultColor: 0x42f5c5,
    accentColor: 0xaefce6,
    roughness: 0.2,
    metalness: 0.15,
    envMapIntensity: 1.1,
  },

  // Ships
  ship_sail: {
    path: './assets/models/ships/sail_ship.glb',
    defaultHeight: 6.0,
    category: 'ship',
    defaultColor: 0x8f5830,
    accentColor: 0xf7ecd7,
    roughness: 0.68,
    metalness: 0.14,
  },
  ship_pirate: {
    path: './assets/models/ships/pirate_ship.glb',
    defaultHeight: 5.2,
    category: 'ship',
    defaultColor: 0x5c3824,
    accentColor: 0xc23838,
    roughness: 0.74,
    metalness: 0.18,
  },

  // Characters
  char_npc_mayor: {
    path: './assets/models/characters/npc_mayor.glb',
    defaultHeight: 2.15,
    category: 'character',
    defaultColor: 0xd9c6a3,
    accentColor: 0xf2be42,
    roughness: 0.64,
    metalness: 0.16,
  },
  char_npc_start_mai: {
    path: null,
    externalDropInFile: 'npc_start_mai.glb',
    defaultHeight: 3.45,
    category: 'character',
    defaultColor: 0xd92638,
    accentColor: 0xf7efe6,
    roughness: 0.56,
    metalness: 0.12,
    customFallbackKind: 'start_npc_mai',
  },
  char_npc_forge: {
    path: './assets/models/characters/npc_forge.glb',
    defaultHeight: 2.1,
    category: 'character',
    defaultColor: 0x6e5a50,
    accentColor: 0xe68432,
    roughness: 0.66,
    metalness: 0.22,
  },
  char_npc_innkeeper: {
    path: './assets/models/characters/npc_innkeeper.glb',
    defaultHeight: 2.0,
    category: 'character',
    defaultColor: 0xf5d5b0,
    accentColor: 0xc95a5a,
    roughness: 0.68,
    metalness: 0.08,
  },
  char_companion_fox: {
    path: './assets/models/characters/companion_fox.glb',
    defaultHeight: 1.05,
    category: 'character',
    defaultColor: 0x8be9ff,
    accentColor: 0xffe478,
    roughness: 0.34,
    metalness: 0.12,
    envMapIntensity: 0.95,
  },
  char_little_spirit: {
    path: null,
    externalDropInFile: 'little_spirit.glb',
    defaultHeight: 1.05,
    category: 'character',
    defaultColor: 0x9ef4ff,
    accentColor: 0xffe57f,
    roughness: 0.24,
    metalness: 0.12,
    envMapIntensity: 1.15,
    castShadow: false,
    customFallbackKind: 'little_spirit',
  },
  char_enemy_wolf: {
    path: './assets/models/characters/enemy_wolf.glb',
    externalDropInFile: 'enemy_wolf_new.glb',
    defaultHeight: 1.58,
    category: 'character',
    defaultColor: 0x5b6b59,
    accentColor: 0x8cc758,
    roughness: 0.76,
    metalness: 0.06,
  },
  char_enemy_slime_frog: {
    path: './assets/models/characters/enemy_slime_frog.glb',
    defaultHeight: 1.35,
    category: 'character',
    defaultColor: 0x67c767,
    accentColor: 0xb8f26d,
    roughness: 0.42,
    metalness: 0.08,
  },
  char_enemy_slime_new: {
    path: './assets/models/characters/enemy_slime_frog.glb',
    externalDropInFile: 'enemy_slime_new.glb',
    defaultHeight: 1.42,
    category: 'character',
    defaultColor: 0xff70a6,
    accentColor: 0xffc2d9,
    roughness: 0.32,
    metalness: 0.08,
  },
  char_enemy_goblin_rat: {
    path: './assets/models/characters/enemy_goblin_rat.glb',
    defaultHeight: 1.55,
    category: 'character',
    defaultColor: 0x99795c,
    accentColor: 0xd94c3d,
    roughness: 0.7,
    metalness: 0.12,
  },
  char_enemy_goblin_new: {
    path: './assets/models/characters/enemy_goblin_rat.glb',
    externalDropInFile: 'enemy_goblin_new.glb',
    defaultHeight: 1.62,
    category: 'character',
    defaultColor: 0x6da34d,
    accentColor: 0xd9a441,
    roughness: 0.64,
    metalness: 0.14,
  },
  char_enemy_skeleton_crossbow: {
    path: './assets/models/characters/enemy_skeleton_crossbow.glb',
    defaultHeight: 2.05,
    category: 'character',
    defaultColor: 0xe8e2d0,
    accentColor: 0x7f58af,
    roughness: 0.62,
    metalness: 0.18,
  },
  char_enemy_ice_golem: {
    path: null,
    externalDropInFile: 'enemy_ice_golem.glb',
    defaultHeight: 2.7,
    category: 'character',
    defaultColor: 0x7ec8e8,
    accentColor: 0xdcf7ff,
    roughness: 0.24,
    metalness: 0.22,
    envMapIntensity: 1.1,
    customFallbackKind: 'ice_golem',
  },
  char_enemy_mimic: {
    path: null,
    externalDropInFile: 'enemy_mimic.glb',
    defaultHeight: 1.32,
    category: 'character',
    defaultColor: 0x8c552b,
    accentColor: 0xf2c94c,
    roughness: 0.5,
    metalness: 0.34,
    customFallbackKind: 'mimic',
  },
  char_enemy_spider: {
    path: './assets/models/characters/enemy_spider.glb',
    defaultHeight: 1.5,
    category: 'character',
    defaultColor: 0x3b2c4a,
    accentColor: 0xff5252,
    roughness: 0.56,
    metalness: 0.22,
  },
  char_enemy_snake: {
    path: './assets/models/characters/enemy_snake.glb',
    defaultHeight: 1.45,
    category: 'character',
    defaultColor: 0xc99c38,
    accentColor: 0x62d952,
    roughness: 0.52,
    metalness: 0.14,
  },
  char_enemy_crab: {
    path: './assets/models/characters/enemy_crab.glb',
    defaultHeight: 1.45,
    category: 'character',
    defaultColor: 0xd9483b,
    accentColor: 0xf5a65b,
    roughness: 0.48,
    metalness: 0.18,
  },
  char_enemy_knight: {
    path: './assets/models/characters/enemy_knight.glb',
    defaultHeight: 2.25,
    category: 'character',
    defaultColor: 0x92a4b8,
    accentColor: 0x4fc3f7,
    roughness: 0.36,
    metalness: 0.58,
  },
  char_enemy_shark: {
    path: './assets/models/characters/enemy_shark.glb',
    defaultHeight: 1.8,
    category: 'character',
    defaultColor: 0x496d8c,
    accentColor: 0xe6eff5,
    roughness: 0.42,
    metalness: 0.12,
  },
  char_boss_rat_king_new: {
    path: './assets/models/characters/enemy_goblin_rat.glb',
    externalDropInFile: 'boss_rat_king_new.glb',
    defaultHeight: 3.15,
    category: 'character',
    defaultColor: 0x7b5eb5,
    accentColor: 0xf5c542,
    roughness: 0.54,
    metalness: 0.24,
    frontRotationY: 0.78,
  },
  char_boss_dragon: {
    path: './assets/models/characters/boss_dragon.glb',
    externalDropInFile: 'boss_dragon_new.glb',
    defaultHeight: 2.45,
    category: 'character',
    defaultColor: 0xb82937,
    accentColor: 0xffa630,
    roughness: 0.48,
    metalness: 0.2,
  },
  char_boss_dragon_new: {
    path: './assets/models/characters/boss_dragon.glb',
    externalDropInFile: 'boss_dragon_new.glb',
    defaultHeight: 2.45,
    category: 'character',
    defaultColor: 0xc22b3a,
    accentColor: 0xffb338,
    roughness: 0.46,
    metalness: 0.2,
  },
  char_mouse_1: {
    path: './assets/models/characters/mouse_1.glb',
    defaultHeight: 0.52,
    category: 'character',
    defaultColor: 0x8f8a84,
    accentColor: 0xd9a0a0,
    roughness: 0.72,
    metalness: 0.04,
    castShadow: false,
  },
  char_mouse_2: {
    path: './assets/models/characters/mouse_1.glb',
    externalDropInFile: 'mouse_2.glb',
    defaultHeight: 0.46,
    category: 'character',
    defaultColor: 0x6b5c52,
    accentColor: 0xc98b8b,
    roughness: 0.72,
    metalness: 0.04,
    castShadow: false,
  },
  char_mouse_3: {
    path: './assets/models/characters/mouse_1.glb',
    externalDropInFile: 'mouse_3.glb',
    defaultHeight: 0.58,
    category: 'character',
    defaultColor: 0xb5a898,
    accentColor: 0xe6b5b5,
    roughness: 0.72,
    metalness: 0.04,
    castShadow: false,
  },

  // Items
  item_coin: {
    path: './assets/models/items/coin.glb',
    defaultHeight: 0.55,
    category: 'item',
    defaultColor: 0xf5c842,
    accentColor: 0xfff0a6,
    roughness: 0.26,
    metalness: 0.78,
  },
  item_sword_gold: {
    path: './assets/models/items/sword_gold.glb',
    defaultHeight: 1.15,
    category: 'item',
    defaultColor: 0xf2c94c,
    accentColor: 0x5ec7ff,
    roughness: 0.28,
    metalness: 0.74,
  },
  item_crown: {
    path: './assets/models/items/crown.glb',
    defaultHeight: 0.6,
    category: 'item',
    defaultColor: 0xf5c542,
    accentColor: 0xe63946,
    roughness: 0.25,
    metalness: 0.82,
  },
  item_key: {
    path: './assets/models/items/key.glb',
    defaultHeight: 0.7,
    category: 'item',
    defaultColor: 0x6be0ff,
    accentColor: 0xf5d061,
    roughness: 0.3,
    metalness: 0.7,
  },
  item_potion: {
    path: './assets/models/items/potion.glb',
    defaultHeight: 0.72,
    category: 'item',
    defaultColor: 0xe84855,
    accentColor: 0xbef5ff,
    roughness: 0.22,
    metalness: 0.18,
  },
  item_fishbone: {
    path: './assets/models/items/fishbone.glb',
    defaultHeight: 0.65,
    category: 'item',
    defaultColor: 0xe8e0d0,
    accentColor: 0xc2b8a3,
    roughness: 0.7,
    metalness: 0.05,
  },
  item_skeleton_crossbow: {
    path: './assets/models/items/skeleton_crossbow.glb',
    defaultHeight: 0.88,
    category: 'item',
    defaultColor: 0x7c4e2e,
    accentColor: 0xd0d8e0,
    roughness: 0.55,
    metalness: 0.42,
  },
};

export interface LoadedModelTemplate {
  readonly key: ModelKey;
  readonly scene: THREE.Group;
  readonly animations: readonly THREE.AnimationClip[];
  readonly isFallback: boolean;
  readonly isExternalOverride: boolean;
  readonly normalizedScale: number;
  readonly baseOffsetY: number;
  readonly triangleCount: number;
  readonly isHighPoly: boolean;
}

export interface InstantiatedModel {
  readonly root: THREE.Group;
  readonly mixer: THREE.AnimationMixer | null;
  readonly animations: readonly THREE.AnimationClip[];
  readonly isFallback: boolean;
  readonly triangleCount: number;
  readonly isHighPoly: boolean;
}

export interface InstantiateOptions {
  readonly targetHeight?: number;
  readonly tintHex?: number;
  readonly tintStrength?: number;
  readonly emissiveHex?: number;
  readonly emissiveIntensity?: number;
  readonly castShadow?: boolean;
  readonly receiveShadow?: boolean;
  readonly createMixer?: boolean;
  readonly enableLod?: boolean;
}

export interface InstancedMeshBlueprint {
  readonly geometry: THREE.BufferGeometry;
  readonly material: THREE.Material;
  readonly scaleFactor: number;
  readonly offsetY: number;
}

/**
 * Construit un modèle 3D multi-pièces Stylized PBR sur-mesure (zéro cube primitif vide)
 * pour les assets en attente d'un `.glb` externe ou en fallback gracieux.
 */
function buildStylizedFallbackGroup(spec: ModelAssetSpec): THREE.Group {
  const group = new THREE.Group();
  const mainMat = new THREE.MeshStandardMaterial({
    color: spec.defaultColor,
    roughness: spec.roughness ?? 0.72,
    metalness: spec.metalness ?? 0.12,
    envMapIntensity: spec.envMapIntensity ?? 0.65,
  });
  const accentMat = new THREE.MeshStandardMaterial({
    color: spec.accentColor,
    roughness: Math.max(0.25, (spec.roughness ?? 0.72) - 0.15),
    metalness: Math.min(0.8, (spec.metalness ?? 0.12) + 0.12),
    envMapIntensity: spec.envMapIntensity ?? 0.75,
  });

  if (spec.customFallbackKind === 'quest_board') {
    const darkWood = new THREE.MeshStandardMaterial({
      color: 0x5c391e,
      roughness: 0.82,
      metalness: 0.08,
    });
    const corkMat = new THREE.MeshStandardMaterial({
      color: 0xb68a57,
      roughness: 0.9,
      metalness: 0.02,
    });
    const ironMat = new THREE.MeshStandardMaterial({
      color: 0x3b4048,
      roughness: 0.45,
      metalness: 0.72,
    });
    const roofTile = new THREE.MeshStandardMaterial({
      color: 0x993e2e,
      roughness: 0.72,
      metalness: 0.08,
    });

    // Socles de pierre + 2 poteaux sculptés
    for (const sx of [-1.15, 1.15]) {
      const stoneBase = new THREE.Mesh(new THREE.CylinderGeometry(0.18, 0.23, 0.3, 8), ironMat);
      stoneBase.position.set(sx, 0.15, 0);
      const post = new THREE.Mesh(new THREE.CylinderGeometry(0.11, 0.13, 2.75, 8), darkWood);
      post.position.set(sx, 1.48, 0);
      const bracket = new THREE.Mesh(new THREE.BoxGeometry(0.18, 0.16, 0.24), ironMat);
      bracket.position.set(sx, 2.55, 0);
      group.add(stoneBase, post, bracket);
    }

    // Cadre et surface du panneau
    const frame = new THREE.Mesh(new THREE.BoxGeometry(2.38, 1.45, 0.16), darkWood);
    frame.position.set(0, 1.65, 0);
    const backing = new THREE.Mesh(new THREE.BoxGeometry(2.12, 1.22, 0.18), corkMat);
    backing.position.set(0, 1.65, 0.01);

    // Auvent médiéval à deux pans + poutre faîtière
    const roofLeft = new THREE.Mesh(new THREE.BoxGeometry(2.78, 0.12, 0.65), roofTile);
    roofLeft.position.set(0, 2.76, 0.22);
    roofLeft.rotation.x = 0.44;
    const roofRight = new THREE.Mesh(new THREE.BoxGeometry(2.78, 0.12, 0.65), roofTile);
    roofRight.position.set(0, 2.76, -0.22);
    roofRight.rotation.x = -0.44;
    const ridge = new THREE.Mesh(new THREE.CylinderGeometry(0.08, 0.08, 2.86, 8), darkWood);
    ridge.rotation.z = Math.PI * 0.5;
    ridge.position.set(0, 2.9, 0);

    // Traverse inférieure décorative
    const lowerRail = new THREE.Mesh(new THREE.BoxGeometry(2.35, 0.12, 0.14), darkWood);
    lowerRail.position.set(0, 0.68, 0);

    // Lanterne suspendue sur le côté
    const lanternHook = new THREE.Mesh(new THREE.BoxGeometry(0.32, 0.05, 0.05), ironMat);
    lanternHook.position.set(1.32, 2.38, 0.06);
    const lanternMat = new THREE.MeshStandardMaterial({
      color: 0xffd275,
      emissive: 0xffaa33,
      emissiveIntensity: 1.15,
      roughness: 0.25,
    });
    const lantern = new THREE.Mesh(new THREE.OctahedronGeometry(0.14, 0), lanternMat);
    lantern.position.set(1.44, 2.2, 0.06);

    group.add(frame, backing, roofLeft, roofRight, ridge, lowerRail, lanternHook, lantern);
    return group;
  }

  if (spec.customFallbackKind === 'gothic_throne') {
    const obsidianMat = new THREE.MeshStandardMaterial({
      color: 0x2c2438,
      roughness: 0.48,
      metalness: 0.42,
    });
    const velvetMat = new THREE.MeshStandardMaterial({
      color: 0x7a1c38,
      roughness: 0.85,
      metalness: 0.05,
    });
    const goldMat = new THREE.MeshStandardMaterial({
      color: 0xf2c144,
      roughness: 0.28,
      metalness: 0.78,
      emissive: 0x4a3106,
      emissiveIntensity: 0.25,
    });

    const dais = new THREE.Mesh(new THREE.CylinderGeometry(1.5, 1.75, 0.32, 8), obsidianMat);
    dais.position.y = 0.16;
    const seatBase = new THREE.Mesh(new THREE.BoxGeometry(1.55, 0.72, 1.25), obsidianMat);
    seatBase.position.set(0, 0.68, 0);
    const cushion = new THREE.Mesh(new THREE.BoxGeometry(1.32, 0.22, 1.05), velvetMat);
    cushion.position.set(0, 1.12, 0.05);

    const backrest = new THREE.Mesh(new THREE.BoxGeometry(1.42, 2.35, 0.26), obsidianMat);
    backrest.position.set(0, 2.18, -0.48);
    const backVelvet = new THREE.Mesh(new THREE.BoxGeometry(1.06, 1.92, 0.28), velvetMat);
    backVelvet.position.set(0, 2.15, -0.46);

    // Flèches gothiques latérales et centrale
    for (const sx of [-0.66, 0, 0.66]) {
      const h = sx === 0 ? 0.92 : 0.62;
      const spire = new THREE.Mesh(new THREE.ConeGeometry(sx === 0 ? 0.2 : 0.14, h, 5), obsidianMat);
      spire.position.set(sx, 3.35 + h * 0.45, -0.48);
      const finial = new THREE.Mesh(new THREE.OctahedronGeometry(0.11, 0), goldMat);
      finial.position.set(sx, 3.35 + h * 0.95, -0.48);
      group.add(spire, finial);
    }

    // Accoudoirs sculptés
    for (const sx of [-0.74, 0.74]) {
      const arm = new THREE.Mesh(new THREE.BoxGeometry(0.22, 0.56, 1.15), obsidianMat);
      arm.position.set(sx, 1.25, 0.04);
      const cap = new THREE.Mesh(new THREE.SphereGeometry(0.14, 10, 8), goldMat);
      cap.position.set(sx, 1.54, 0.56);
      group.add(arm, cap);
    }

    // Emblème royal au sommet
    const crest = new THREE.Mesh(new THREE.TorusGeometry(0.24, 0.055, 8, 16), goldMat);
    crest.position.set(0, 2.86, -0.32);

    group.add(dais, seatBase, cushion, backrest, backVelvet, crest);
    return group;
  }

  if (spec.customFallbackKind === 'little_spirit') {
    const coreMat = new THREE.MeshStandardMaterial({
      color: 0xdffbff,
      emissive: 0x6be8ff,
      emissiveIntensity: 0.95,
      roughness: 0.18,
      metalness: 0.08,
      transparent: true,
      opacity: 0.94,
    });
    const cloakMat = new THREE.MeshStandardMaterial({
      color: 0x8be9ff,
      emissive: 0x3ec8f5,
      emissiveIntensity: 0.52,
      roughness: 0.28,
      metalness: 0.06,
      transparent: true,
      opacity: 0.85,
    });
    const eyeMat = new THREE.MeshStandardMaterial({
      color: 0x1b2b48,
      emissive: 0xffe478,
      emissiveIntensity: 0.8,
      roughness: 0.15,
    });
    const goldHaloMat = new THREE.MeshStandardMaterial({
      color: 0xffe478,
      emissive: 0xffc845,
      emissiveIntensity: 1.0,
      roughness: 0.2,
      metalness: 0.6,
    });

    // Corps vaporeux en goutte inversée
    const body = new THREE.Mesh(new THREE.SphereGeometry(0.32, 16, 14), coreMat);
    body.scale.set(0.95, 1.12, 0.95);
    body.position.y = 0.58;

    const tail = new THREE.Mesh(new THREE.ConeGeometry(0.26, 0.52, 12), cloakMat);
    tail.rotation.x = Math.PI;
    tail.position.set(0, 0.25, -0.04);

    // Petites oreilles/cornes félines lumineuses
    for (const sx of [-0.17, 0.17]) {
      const ear = new THREE.Mesh(new THREE.ConeGeometry(0.09, 0.24, 8), cloakMat);
      ear.position.set(sx, 0.9, 0.02);
      ear.rotation.z = sx < 0 ? 0.26 : -0.26;
      group.add(ear);
    }

    // Petits bras / ailerons éthérés
    for (const sx of [-0.34, 0.34]) {
      const wing = new THREE.Mesh(new THREE.SphereGeometry(0.11, 10, 8), cloakMat);
      wing.scale.set(1.3, 0.55, 0.7);
      wing.position.set(sx, 0.54, 0.02);
      wing.rotation.z = sx < 0 ? 0.35 : -0.35;
      group.add(wing);
    }

    // Yeux expressifs orientés vers +Z
    for (const sx of [-0.11, 0.11]) {
      const eye = new THREE.Mesh(new THREE.SphereGeometry(0.055, 10, 8), eyeMat);
      eye.position.set(sx, 0.62, 0.27);
      group.add(eye);
    }

    // Halo doré flottant au-dessus de la tête
    const halo = new THREE.Mesh(new THREE.TorusGeometry(0.22, 0.028, 8, 20), goldHaloMat);
    halo.name = 'spirit_halo';
    halo.rotation.x = Math.PI * 0.5;
    halo.position.y = 1.04;

    group.add(body, tail, halo);
    return group;
  }

  if (spec.customFallbackKind === 'ice_golem') {
    const iceMat = new THREE.MeshStandardMaterial({
      color: 0x7ec8e8,
      emissive: 0x164e63,
      emissiveIntensity: 0.35,
      roughness: 0.2,
      metalness: 0.22,
    });
    const frostCapMat = new THREE.MeshStandardMaterial({
      color: 0xe6f8ff,
      roughness: 0.35,
      metalness: 0.12,
    });
    const coreMat = new THREE.MeshStandardMaterial({
      color: 0x38e8ff,
      emissive: 0x22d3ee,
      emissiveIntensity: 1.35,
      roughness: 0.15,
      metalness: 0.2,
    });

    // Jambes cristallines massives
    for (const sx of [-0.42, 0.42]) {
      const leg = new THREE.Mesh(new THREE.CylinderGeometry(0.24, 0.3, 0.85, 6), iceMat);
      leg.position.set(sx, 0.42, 0);
      group.add(leg);
    }

    // Torse facetté + cœur runique
    const torso = new THREE.Mesh(new THREE.DodecahedronGeometry(0.76, 0), iceMat);
    torso.scale.set(1.18, 1.05, 0.88);
    torso.position.set(0, 1.42, 0);

    const core = new THREE.Mesh(new THREE.OctahedronGeometry(0.32, 0), coreMat);
    core.name = 'ice_core';
    core.position.set(0, 1.44, 0.52);

    // Tête anguleuse + crête de givre
    const head = new THREE.Mesh(new THREE.OctahedronGeometry(0.36, 0), frostCapMat);
    head.position.set(0, 2.26, 0.08);
    for (const sx of [-0.14, 0.14]) {
      const eye = new THREE.Mesh(new THREE.SphereGeometry(0.06, 8, 8), coreMat);
      eye.position.set(sx, 2.28, 0.36);
      group.add(eye);
    }

    // Épaulières et bras massifs
    for (const sx of [-1.02, 1.02]) {
      const pauldron = new THREE.Mesh(new THREE.ConeGeometry(0.36, 0.68, 5), frostCapMat);
      pauldron.position.set(sx * 0.92, 1.98, 0);
      pauldron.rotation.z = sx < 0 ? 0.42 : -0.42;
      const forearm = new THREE.Mesh(new THREE.DodecahedronGeometry(0.36, 0), iceMat);
      forearm.scale.set(0.9, 1.35, 0.9);
      forearm.position.set(sx, 1.05, 0.18);
      group.add(pauldron, forearm);
    }

    group.add(torso, core, head);
    return group;
  }

  if (spec.customFallbackKind === 'mimic') {
    const woodMat = new THREE.MeshStandardMaterial({
      color: 0x7d4924,
      roughness: 0.62,
      metalness: 0.14,
    });
    const goldBandMat = new THREE.MeshStandardMaterial({
      color: 0xf2c244,
      roughness: 0.32,
      metalness: 0.72,
    });
    const mawDarkMat = new THREE.MeshStandardMaterial({
      color: 0x2b0a14,
      roughness: 0.9,
      metalness: 0.05,
    });
    const toothMat = new THREE.MeshStandardMaterial({
      color: 0xfaf5e8,
      roughness: 0.32,
      metalness: 0.08,
    });
    const tongueMat = new THREE.MeshStandardMaterial({
      color: 0xd93654,
      emissive: 0x5c0c1c,
      emissiveIntensity: 0.35,
      roughness: 0.42,
    });
    const eyeMat = new THREE.MeshStandardMaterial({
      color: 0xffd147,
      emissive: 0xff451a,
      emissiveIntensity: 1.5,
      roughness: 0.2,
    });

    // Base du coffre (identique à un vrai coffre quand fermé)
    const base = new THREE.Mesh(new THREE.BoxGeometry(1.24, 0.62, 0.92), woodMat);
    base.position.set(0, 0.31, 0);
    const bandFront = new THREE.Mesh(new THREE.BoxGeometry(1.28, 0.12, 0.96), goldBandMat);
    bandFront.position.set(0, 0.14, 0);
    const bandTop = new THREE.Mesh(new THREE.BoxGeometry(1.28, 0.1, 0.96), goldBandMat);
    bandTop.position.set(0, 0.58, 0);
    const lockPlate = new THREE.Mesh(new THREE.BoxGeometry(0.24, 0.24, 0.08), goldBandMat);
    lockPlate.position.set(0, 0.56, 0.48);

    // Intérieur de la gueule + crocs inférieurs + langue (cachés tant que le couvercle est fermé)
    const maw = new THREE.Mesh(new THREE.BoxGeometry(1.06, 0.18, 0.76), mawDarkMat);
    maw.position.set(0, 0.56, 0);

    const teethGroup = new THREE.Group();
    teethGroup.name = 'mimic_lower_teeth';
    for (let i = -3; i <= 3; i++) {
      const tooth = new THREE.Mesh(new THREE.ConeGeometry(0.055, 0.19, 5), toothMat);
      tooth.position.set(i * 0.15, 0.67, 0.34);
      teethGroup.add(tooth);
    }

    const tongue = new THREE.Mesh(new THREE.BoxGeometry(0.32, 0.1, 0.62), tongueMat);
    tongue.name = 'mimic_tongue';
    tongue.position.set(0, 0.64, 0.35);
    tongue.rotation.x = 0.22;

    // Couvercle articulé autour de la charnière arrière (z = -0.46, y = 0.62)
    const lidPivot = new THREE.Group();
    lidPivot.name = 'chest_lid';
    lidPivot.position.set(0, 0.62, -0.46);

    const lidBox = new THREE.Mesh(new THREE.BoxGeometry(1.26, 0.36, 0.94), woodMat);
    lidBox.position.set(0, 0.18, 0.46);
    const lidArch = new THREE.Mesh(
      new THREE.CylinderGeometry(0.46, 0.46, 1.26, 12, 1, false, 0, Math.PI),
      woodMat,
    );
    lidArch.rotation.z = Math.PI * 0.5;
    lidArch.position.set(0, 0.22, 0.46);

    const lidBandL = new THREE.Mesh(new THREE.BoxGeometry(0.14, 0.44, 0.98), goldBandMat);
    lidBandL.position.set(-0.44, 0.2, 0.46);
    const lidBandR = new THREE.Mesh(new THREE.BoxGeometry(0.14, 0.44, 0.98), goldBandMat);
    lidBandR.position.set(0.44, 0.2, 0.46);

    // Crocs supérieurs & yeux lumineux fixés sous le couvercle
    for (let i = -3; i <= 3; i++) {
      const upperTooth = new THREE.Mesh(new THREE.ConeGeometry(0.055, 0.2, 5), toothMat);
      upperTooth.rotation.x = Math.PI;
      upperTooth.position.set(i * 0.15, -0.02, 0.8);
      lidPivot.add(upperTooth);
    }
    for (const sx of [-0.26, 0.26]) {
      const eye = new THREE.Mesh(new THREE.SphereGeometry(0.09, 10, 8), eyeMat);
      eye.name = sx < 0 ? 'mimic_eye_l' : 'mimic_eye_r';
      eye.position.set(sx, 0.05, 0.72);
      lidPivot.add(eye);
    }

    lidPivot.add(lidBox, lidArch, lidBandL, lidBandR);
    group.add(base, bandFront, bandTop, lockPlate, maw, teethGroup, tongue, lidPivot);
    return group;
  }

  if (spec.customFallbackKind === 'start_npc_mai') {
    const crimsonMat = new THREE.MeshStandardMaterial({
      color: 0xd92638,
      roughness: 0.56,
      metalness: 0.1,
    });
    const silkWhiteMat = new THREE.MeshStandardMaterial({
      color: 0xfaf2e8,
      roughness: 0.62,
      metalness: 0.05,
    });
    const skinMat = new THREE.MeshStandardMaterial({
      color: 0xf4ccb0,
      roughness: 0.68,
      metalness: 0.02,
    });
    const hairMat = new THREE.MeshStandardMaterial({
      color: 0x3b2316,
      roughness: 0.58,
      metalness: 0.08,
    });
    const goldMat = new THREE.MeshStandardMaterial({
      color: 0xf5c842,
      roughness: 0.3,
      metalness: 0.7,
    });

    // Bottines & jambes
    for (const sx of [-0.14, 0.14]) {
      const leg = new THREE.Mesh(new THREE.CylinderGeometry(0.08, 0.07, 0.76, 8), skinMat);
      leg.position.set(sx, 0.42, 0);
      const boot = new THREE.Mesh(new THREE.CylinderGeometry(0.09, 0.095, 0.22, 8), silkWhiteMat);
      boot.position.set(sx, 0.11, 0.02);
      group.add(leg, boot);
    }

    // Tenue stylisée rouge & blanche + obi + ruban arrière
    const torso = new THREE.Mesh(new THREE.CylinderGeometry(0.2, 0.26, 0.68, 10), crimsonMat);
    torso.position.set(0, 1.08, 0);
    const sash = new THREE.Mesh(new THREE.TorusGeometry(0.24, 0.065, 8, 14), silkWhiteMat);
    sash.rotation.x = Math.PI * 0.5;
    sash.position.set(0, 0.88, 0);
    const frontTabard = new THREE.Mesh(new THREE.BoxGeometry(0.28, 0.48, 0.06), crimsonMat);
    frontTabard.position.set(0, 0.64, 0.2);
    const backRibbon = new THREE.Mesh(new THREE.BoxGeometry(0.24, 0.62, 0.08), crimsonMat);
    backRibbon.position.set(0, 0.78, -0.26);
    backRibbon.rotation.x = 0.28;

    // Tête + queue de cheval + bandeau blanc
    const head = new THREE.Mesh(new THREE.SphereGeometry(0.22, 14, 12), skinMat);
    head.position.set(0, 1.62, 0);
    const hairCrown = new THREE.Mesh(new THREE.SphereGeometry(0.235, 12, 10), hairMat);
    hairCrown.position.set(0, 1.67, -0.04);
    const ponytail = new THREE.Mesh(new THREE.ConeGeometry(0.14, 0.62, 8), hairMat);
    ponytail.position.set(0, 1.48, -0.34);
    ponytail.rotation.x = 0.42;
    const hairTie = new THREE.Mesh(new THREE.TorusGeometry(0.08, 0.025, 6, 12), silkWhiteMat);
    hairTie.position.set(0, 1.72, -0.22);

    // Bras + éventail doré/rouge tenu dans la main droite
    for (const sx of [-0.28, 0.28]) {
      const arm = new THREE.Mesh(new THREE.CapsuleGeometry(0.06, 0.36, 4, 8), skinMat);
      arm.position.set(sx, 1.12, 0.06);
      arm.rotation.z = sx < 0 ? 0.24 : -0.36;
      group.add(arm);
    }
    const fan = new THREE.Mesh(
      new THREE.CylinderGeometry(0.24, 0.04, 0.03, 8, 1, false, 0, Math.PI * 0.85),
      goldMat,
    );
    fan.rotation.x = Math.PI * 0.5;
    fan.position.set(0.38, 1.02, 0.22);

    group.add(torso, sash, frontTabard, backRibbon, head, hairCrown, ponytail, hairTie, fan);
    return group;
  }

  if (spec.category === 'building') {
    const plinth = new THREE.Mesh(new THREE.BoxGeometry(2.8, 0.45, 2.5), accentMat);
    plinth.position.y = 0.225;
    const body = new THREE.Mesh(new THREE.BoxGeometry(2.5, 2.0, 2.2), mainMat);
    body.position.y = 1.45;
    const roof = new THREE.Mesh(new THREE.ConeGeometry(2.15, 1.55, 4), accentMat);
    roof.rotation.y = Math.PI * 0.25;
    roof.position.y = 3.15;
    const chimney = new THREE.Mesh(new THREE.BoxGeometry(0.42, 1.0, 0.42), accentMat);
    chimney.position.set(0.7, 3.3, -0.45);
    group.add(plinth, body, roof, chimney);
  } else if (spec.category === 'nature') {
    const trunk = new THREE.Mesh(new THREE.CylinderGeometry(0.18, 0.3, 1.4, 7), accentMat);
    trunk.position.y = 0.7;
    const crownA = new THREE.Mesh(new THREE.DodecahedronGeometry(0.95, 1), mainMat);
    crownA.position.set(0, 1.85, 0);
    const crownB = new THREE.Mesh(new THREE.DodecahedronGeometry(0.68, 1), mainMat);
    crownB.position.set(0.42, 2.25, 0.18);
    group.add(trunk, crownA, crownB);
  } else if (spec.category === 'dungeon') {
    const base = new THREE.Mesh(new THREE.CylinderGeometry(0.65, 0.8, 0.45, 8), accentMat);
    base.position.y = 0.225;
    const core = new THREE.Mesh(new THREE.OctahedronGeometry(0.65, 1), mainMat);
    core.position.y = 1.05;
    const ring = new THREE.Mesh(new THREE.TorusGeometry(0.62, 0.1, 8, 16), accentMat);
    ring.rotation.x = Math.PI * 0.5;
    ring.position.y = 0.65;
    group.add(base, core, ring);
  } else if (spec.category === 'character') {
    const body = new THREE.Mesh(new THREE.CapsuleGeometry(0.36, 0.65, 6, 12), mainMat);
    body.position.y = 0.82;
    const head = new THREE.Mesh(new THREE.SphereGeometry(0.34, 12, 10), mainMat);
    head.position.y = 1.52;
    const crest = new THREE.Mesh(new THREE.ConeGeometry(0.24, 0.42, 6), accentMat);
    crest.position.y = 1.92;
    const shoulder = new THREE.Mesh(new THREE.TorusGeometry(0.35, 0.08, 8, 14), accentMat);
    shoulder.rotation.x = Math.PI * 0.5;
    shoulder.position.y = 1.15;
    group.add(body, head, crest, shoulder);
  } else {
    const body = new THREE.Mesh(new THREE.OctahedronGeometry(0.45, 1), mainMat);
    body.position.y = 0.52;
    const rim = new THREE.Mesh(new THREE.TorusGeometry(0.42, 0.08, 8, 16), accentMat);
    rim.position.y = 0.52;
    group.add(body, rim);
  }

  return group;
}

function countSceneTriangles(scene: THREE.Object3D): number {
  let triangles = 0;
  scene.traverse((obj) => {
    const mesh = obj as THREE.Mesh;
    if (!mesh.isMesh || !mesh.geometry) return;
    const geo = mesh.geometry;
    if (geo.index) {
      triangles += Math.floor(geo.index.count / 3);
    } else {
      const pos = geo.getAttribute('position');
      if (pos) triangles += Math.floor(pos.count / 3);
    }
  });
  return triangles;
}

const MAX_EMBEDDED_TEXTURE_DIM = 2048;

/**
 * Réduit proprement en RAM/VRAM les textures embarquées surdimensionnées (> 2048 px,
 * ex. 8192×8192 = 256 Mo RGBA) avant upload WebGL tout en conservant une netteté 100 % identique
 * à la distance caméra diorama (zéro micro-freeze `texImage2D`).
 */
function clampOversizedEmbeddedTexture(tex: THREE.Texture | null | undefined): void {
  if (!tex || !tex.image || typeof document === 'undefined') return;
  const img = tex.image as {
    width?: number;
    height?: number;
    naturalWidth?: number;
    naturalHeight?: number;
  };
  const srcW = img.naturalWidth || img.width || 0;
  const srcH = img.naturalHeight || img.height || 0;
  if (srcW <= MAX_EMBEDDED_TEXTURE_DIM && srcH <= MAX_EMBEDDED_TEXTURE_DIM) return;

  const scale = MAX_EMBEDDED_TEXTURE_DIM / Math.max(srcW, srcH);
  const dstW = Math.max(1, Math.round(srcW * scale));
  const dstH = Math.max(1, Math.round(srcH * scale));
  try {
    const canvas = document.createElement('canvas');
    canvas.width = dstW;
    canvas.height = dstH;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;
    ctx.imageSmoothingEnabled = true;
    ctx.imageSmoothingQuality = 'high';
    ctx.drawImage(tex.image as CanvasImageSource, 0, 0, dstW, dstH);
    tex.image = canvas;
    tex.needsUpdate = true;
  } catch {
    // Headless ou source non dessinable : conserve l'image d'origine
  }
}

/**
 * Fusionne sans aucune perte visuelle les sous-maillages statiques opaques sans texture
 * d'un modèle 3D (ex: maisons 9->1, moulin 14->1, forge 8->1, arbres 3->1, navires 12->1)
 * en cuisant la couleur linéaire de chaque matériau dans l'attribut `color` (vertexColors).
 * Préserve strictement les normales, UV, roughness, metalness, émissif et ombres.
 */
function buildMergedStaticPartBlueprints(
  scene: THREE.Object3D,
  spec: ModelAssetSpec,
  normalizedScale: number,
  baseOffsetY: number,
): InstancedMeshBlueprint[] {
  scene.updateMatrixWorld(true);

  interface MergeBucket {
    templateMat: THREE.MeshStandardMaterial;
    geometries: THREE.BufferGeometry[];
    needsUv: boolean;
    roughnessSum: number;
    metalnessSum: number;
    vertexCount: number;
  }

  const opaqueUntexturedBuckets = new Map<string, MergeBucket>();
  const passthroughParts: InstancedMeshBlueprint[] = [];
  const tempColor = new THREE.Color();

  scene.traverse((obj) => {
    const mesh = obj as THREE.Mesh;
    if (!mesh.isMesh || !mesh.geometry) return;
    if ((obj as THREE.SkinnedMesh).isSkinnedMesh) return;

    const srcMat = Array.isArray(mesh.material) ? mesh.material[0] : mesh.material;
    const std = srcMat as THREE.MeshStandardMaterial | undefined;
    const isMergeableUntextured =
      Boolean(std && std.isMeshStandardMaterial) &&
      !std!.map &&
      !std!.normalMap &&
      !std!.roughnessMap &&
      !std!.metalnessMap &&
      !std!.emissiveMap &&
      !std!.aoMap &&
      !std!.alphaMap &&
      !std!.transparent &&
      std!.alphaTest === 0;

    if (!isMergeableUntextured || !std) {
      const geometry = mesh.geometry.clone();
      geometry.applyMatrix4(mesh.matrixWorld);
      const material = srcMat
        ? srcMat.clone()
        : new THREE.MeshStandardMaterial({
            color: spec.defaultColor,
            roughness: spec.roughness ?? 0.8,
            metalness: spec.metalness ?? 0.05,
          });
      passthroughParts.push({
        geometry,
        material,
        scaleFactor: normalizedScale,
        offsetY: baseOffsetY,
      });
      return;
    }

    // Regroupe toutes les pièces mates non-émissives en 1 seul draw call par couleur de sommet,
    // tout en isolant les sous-pièces réellement métalliques (>= 0.55) ou émissives.
    const isHighMetal = (std.metalness ?? 0) >= 0.55 ? 1 : 0;
    const rawEmHex = std.emissive ? std.emissive.getHex() : 0;
    const rawEmInt = std.emissiveIntensity ?? 0;
    const hasEmissive = rawEmHex !== 0 && rawEmInt > 0.02;
    const emHex = hasEmissive ? rawEmHex : 0;
    const emInt = hasEmissive ? Math.round(rawEmInt * 10) : 0;
    const bucketKey = `${isHighMetal}|${emHex}|${emInt}|${std.side}|${std.flatShading ? 1 : 0}`;

    let geo = mesh.geometry.clone();
    geo.applyMatrix4(mesh.matrixWorld);
    if (geo.index) {
      const nonIndexed = geo.toNonIndexed();
      geo.dispose();
      geo = nonIndexed;
    }
    if (!geo.getAttribute('normal')) {
      geo.computeVertexNormals();
    }

    const posAttr = geo.getAttribute('position');
    if (!posAttr || posAttr.count === 0) {
      geo.dispose();
      return;
    }

    // Cuit `material.color` (en espace linéaire) dans l'attribut `color` pour préserver 100 % des teintes
    const existingColor = geo.getAttribute('color');
    const colors = new Float32Array(posAttr.count * 3);
    tempColor.copy(std.color);
    if (existingColor) {
      for (let i = 0; i < posAttr.count; i++) {
        colors[i * 3] = existingColor.getX(i) * tempColor.r;
        colors[i * 3 + 1] = existingColor.getY(i) * tempColor.g;
        colors[i * 3 + 2] = existingColor.getZ(i) * tempColor.b;
      }
    } else {
      for (let i = 0; i < posAttr.count; i++) {
        colors[i * 3] = tempColor.r;
        colors[i * 3 + 1] = tempColor.g;
        colors[i * 3 + 2] = tempColor.b;
      }
    }
    geo.setAttribute('color', new THREE.BufferAttribute(colors, 3));

    // Ne conserve que les attributs standards compatibles entre géométries fusionnées
    const keepAttrs = new Set(['position', 'normal', 'color', 'uv']);
    for (const attrName of Object.keys(geo.attributes)) {
      if (!keepAttrs.has(attrName)) {
        geo.deleteAttribute(attrName);
      }
    }

    let bucket = opaqueUntexturedBuckets.get(bucketKey);
    if (!bucket) {
      bucket = {
        templateMat: std,
        geometries: [],
        needsUv: false,
        roughnessSum: 0,
        metalnessSum: 0,
        vertexCount: 0,
      };
      opaqueUntexturedBuckets.set(bucketKey, bucket);
    }
    if (geo.getAttribute('uv')) {
      bucket.needsUv = true;
    }
    bucket.roughnessSum += (std.roughness ?? 0.8) * posAttr.count;
    bucket.metalnessSum += (std.metalness ?? 0.05) * posAttr.count;
    bucket.vertexCount += posAttr.count;
    bucket.geometries.push(geo);
  });

  const mergedParts: InstancedMeshBlueprint[] = [];
  for (const bucket of opaqueUntexturedBuckets.values()) {
    if (bucket.geometries.length === 0) continue;
    // Uniformise la présence de l'attribut `uv` si certaines pièces du bucket en possèdent
    for (let i = 0; i < bucket.geometries.length; i++) {
      const g = bucket.geometries[i];
      if (bucket.needsUv && !g.getAttribute('uv')) {
        const count = g.getAttribute('position').count;
        g.setAttribute('uv', new THREE.BufferAttribute(new Float32Array(count * 2), 2));
      } else if (!bucket.needsUv && g.getAttribute('uv')) {
        g.deleteAttribute('uv');
      }
    }

    const mergedGeo =
      bucket.geometries.length === 1
        ? bucket.geometries[0]
        : mergeGeometries(bucket.geometries, false);
    if (bucket.geometries.length > 1) {
      for (let i = 0; i < bucket.geometries.length; i++) {
        bucket.geometries[i].dispose();
      }
    }
    if (!mergedGeo) continue;

    const mergedMat = bucket.templateMat.clone();
    mergedMat.color.setHex(0xffffff);
    if (bucket.vertexCount > 0) {
      mergedMat.roughness = bucket.roughnessSum / bucket.vertexCount;
      mergedMat.metalness = bucket.metalnessSum / bucket.vertexCount;
    }
    mergedMat.vertexColors = true;
    mergedMat.needsUpdate = true;

    mergedParts.push({
      geometry: mergedGeo,
      material: mergedMat,
      scaleFactor: normalizedScale,
      offsetY: baseOffsetY,
    });
  }

  return [...mergedParts, ...passthroughParts];
}

const COMPACTABLE_RIGID_CHARACTER_KEYS = new Set<ModelKey>([
  'char_npc_forge',
  'char_npc_innkeeper',
  'char_npc_mayor',
  'char_companion_fox',
  'char_mouse_1',
  'char_mouse_2',
  'char_mouse_3',
]);

/**
 * Remplace les sous-maillages statiques d'un template non animé/non skinné par leur version fusionnée
 * (ex: `building_inn` 7->1 draw call, `building_forge` 8->1, `ship_sail` 12->1, `prop_quest_board` 14->1).
 */
function compactStaticTemplateScene(
  key: ModelKey,
  scene: THREE.Group,
  spec: ModelAssetSpec,
  animations: readonly THREE.AnimationClip[],
): THREE.Group {
  // Ne jamais fusionner les personnages articulés par segments/os ni les coffres à couvercle articulé
  const isCompactableCharacter = COMPACTABLE_RIGID_CHARACTER_KEYS.has(key);
  if (
    (spec.category === 'character' && !isCompactableCharacter) ||
    animations.length > 0 ||
    key.startsWith('dungeon_chest')
  ) {
    return scene;
  }

  let meshCount = 0;
  let hasSkinnedOrSpecial = false;
  scene.traverse((obj) => {
    const mesh = obj as THREE.Mesh;
    if ((obj as THREE.SkinnedMesh).isSkinnedMesh) {
      hasSkinnedOrSpecial = true;
      return;
    }
    if (obj.name.toLowerCase().includes('lid')) {
      hasSkinnedOrSpecial = true;
      return;
    }
    if (mesh.isMesh && mesh.geometry) {
      meshCount += 1;
    }
  });

  if (hasSkinnedOrSpecial || meshCount <= 1) {
    return scene;
  }

  const mergedParts = buildMergedStaticPartBlueprints(scene, spec, 1, 0);
  if (mergedParts.length === 0 || mergedParts.length >= meshCount) {
    // Aucun gain : libère les clones temporaires et garde la scène intacte
    for (const p of mergedParts) {
      p.geometry.dispose();
      p.material.dispose();
    }
    return scene;
  }

  // Libère les anciennes géométries/matériaux remplacés pour éviter toute fuite mémoire
  scene.traverse((obj) => {
    const mesh = obj as THREE.Mesh;
    if (!mesh.isMesh) return;
    mesh.geometry?.dispose();
    const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
    for (const m of mats) m?.dispose();
  });

  const compacted = new THREE.Group();
  compacted.name = `CompactStatic_${key}`;
  for (let i = 0; i < mergedParts.length; i++) {
    const part = mergedParts[i];
    const m = new THREE.Mesh(part.geometry, part.material);
    m.name = `${key}_merged_${i}`;
    compacted.add(m);
  }
  return compacted;
}

export class ModelRegistry {
  private readonly loader = new GLTFLoader();
  private readonly templates = new Map<ModelKey, LoadedModelTemplate>();
  private readonly inflight = new Map<ModelKey, Promise<LoadedModelTemplate>>();
  private readonly instancedBlueprints = new Map<ModelKey, InstancedMeshBlueprint>();
  private readonly instancedPartBlueprints = new Map<ModelKey, InstancedMeshBlueprint[]>();
  private readonly onModelLoadedListeners = new Set<(key: ModelKey) => void>();
  private externalManifestFiles: Set<string> | null = null;
  private externalManifestPromise: Promise<Set<string>> | null = null;
  private maxAnisotropy = 4;
  private loadedCount = 0;
  private meshoptEnabled = false;
  private dracoLoader: DRACOLoader | null = null;
  private ktx2Loader: KTX2Loader | null = null;

  constructor() {
    // Active le décodeur Meshopt embarqué dans Three.js (zéro CDN externe, compatible GLB compressés)
    try {
      this.loader.setMeshoptDecoder(MeshoptDecoder);
      this.meshoptEnabled = true;
    } catch {
      this.meshoptEnabled = false;
    }
    // Configure DRACOLoader en chargement paresseux (aucun fetch réseau tant qu'un GLB Draco n'est pas rencontré)
    try {
      const draco = new DRACOLoader();
      draco.setDecoderPath('./assets/draco/');
      this.loader.setDRACOLoader(draco);
      this.dracoLoader = draco;
    } catch {
      this.dracoLoader = null;
    }
  }

  /**
   * Attache le WebGLRenderer actif pour activer le support natif KTX2 / Basis Universal
   * sur les modèles GLB équipés de textures compressées GPU.
   */
  public attachRenderer(renderer: THREE.WebGLRenderer): void {
    if (this.ktx2Loader) return;
    try {
      const ktx2 = new KTX2Loader();
      ktx2.setTranscoderPath('./assets/basis/');
      ktx2.detectSupport(renderer);
      this.loader.setKTX2Loader(ktx2);
      this.ktx2Loader = ktx2;
    } catch {
      this.ktx2Loader = null;
    }
  }

  public get hasMeshoptDecoder(): boolean {
    return this.meshoptEnabled;
  }

  public get hasDracoDecoder(): boolean {
    return this.dracoLoader !== null;
  }

  public get hasKtx2Support(): boolean {
    return this.ktx2Loader !== null;
  }

  public setMaxAnisotropy(value: number): void {
    this.maxAnisotropy = Math.max(1, Math.min(16, Math.floor(value || 1)));
  }

  public get loadedModelCount(): number {
    return this.loadedCount;
  }

  public get totalCatalogCount(): number {
    return Object.keys(MODEL_CATALOG).length;
  }

  public isLoaded(key: ModelKey): boolean {
    const tpl = this.templates.get(key);
    return Boolean(tpl && !tpl.isFallback);
  }

  public getTemplateStats(key: ModelKey): {
    loaded: boolean;
    isFallback: boolean;
    isExternalOverride: boolean;
    triangleCount: number;
    isHighPoly: boolean;
  } | null {
    const tpl = this.templates.get(key);
    if (!tpl) return null;
    return {
      loaded: !tpl.isFallback,
      isFallback: tpl.isFallback,
      isExternalOverride: tpl.isExternalOverride,
      triangleCount: tpl.triangleCount,
      isHighPoly: tpl.isHighPoly,
    };
  }

  public onModelLoaded(listener: (key: ModelKey) => void): () => void {
    this.onModelLoadedListeners.add(listener);
    return () => {
      this.onModelLoadedListeners.delete(listener);
    };
  }

  public async preload(
    keys: readonly ModelKey[],
    concurrency = 5,
    yieldDelayMs = 0,
  ): Promise<void> {
    if (keys.length === 0) return;
    if (!this.canFetchInEnvironment()) {
      await Promise.all(keys.map((k) => this.load(k)));
      return;
    }

    await this.ensureExternalManifest();
    const limit = Math.max(1, Math.min(concurrency, keys.length));
    let cursor = 0;

    const yieldToBrowser = (): Promise<void> =>
      new Promise((resolve) => {
        if (typeof window !== 'undefined' && typeof window.setTimeout === 'function') {
          window.setTimeout(resolve, yieldDelayMs);
        } else {
          resolve();
        }
      });

    const workers: Promise<void>[] = [];
    for (let w = 0; w < limit; w++) {
      workers.push(
        (async () => {
          while (cursor < keys.length) {
            const key = keys[cursor++];
            await this.load(key);
            // Cède brièvement le thread principal entre les parsages GLB pour éviter tout freeze
            await yieldToBrowser();
          }
        })(),
      );
    }
    await Promise.all(workers);
  }

  public preloadAll(): Promise<void> {
    const allKeys = Object.keys(MODEL_CATALOG) as ModelKey[];
    return this.preload(allKeys, 5);
  }

  /**
   * Précharge en priorité les modèles immédiatement visibles (village & zone active),
   * puis le reste du catalogue en arrière-plan sans bloquer le thread principal.
   */
  public preloadPrioritized(
    priorityKeys: readonly ModelKey[],
    concurrency = 5,
  ): Promise<void> {
    const ordered: ModelKey[] = [];
    const seen = new Set<ModelKey>();
    for (const k of priorityKeys) {
      if (k in MODEL_CATALOG && !seen.has(k)) {
        seen.add(k);
        ordered.push(k);
      }
    }
    for (const k of Object.keys(MODEL_CATALOG) as ModelKey[]) {
      if (!seen.has(k)) {
        seen.add(k);
        ordered.push(k);
      }
    }
    return this.preload(ordered, concurrency);
  }

  /**
   * Collecte les textures PBR embarquées dans un modèle `.glb` chargé (ou tous les modèles chargés)
   * pour le pré-upload GPU progressif via `renderer.initTexture()`.
   */
  public collectModelTextures(key?: ModelKey): THREE.Texture[] {
    const out: THREE.Texture[] = [];
    const seen = new Set<THREE.Texture>();
    const collectFromTemplate = (tpl: LoadedModelTemplate | undefined): void => {
      if (!tpl || tpl.isFallback) return;
      tpl.scene.traverse((obj) => {
        const mesh = obj as THREE.Mesh;
        if (!mesh.isMesh || !mesh.material) return;
        const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
        for (let i = 0; i < mats.length; i++) {
          const mat = mats[i] as THREE.MeshStandardMaterial;
          if (!mat) continue;
          const maps = [
            mat.map,
            mat.normalMap,
            mat.roughnessMap,
            mat.metalnessMap,
            mat.emissiveMap,
            mat.aoMap,
          ];
          for (let j = 0; j < maps.length; j++) {
            const tex = maps[j];
            if (tex && !seen.has(tex)) {
              seen.add(tex);
              out.push(tex);
            }
          }
        }
      });
    };

    if (key) {
      collectFromTemplate(this.templates.get(key));
    } else {
      for (const tpl of this.templates.values()) {
        collectFromTemplate(tpl);
      }
    }
    return out;
  }

  private canFetchInEnvironment(): boolean {
    return (
      typeof window !== 'undefined' &&
      typeof window.location?.protocol === 'string' &&
      (window.location.protocol === 'http:' ||
        window.location.protocol === 'https:' ||
        window.location.protocol === 'file:')
    );
  }

  /**
   * Interroge `./assets/models/external-manifest.json` une seule fois afin de détecter
   * les fichiers `.glb` externes déposés par l'utilisateur sans jamais provoquer de 404.
   */
  private ensureExternalManifest(): Promise<Set<string>> {
    if (this.externalManifestFiles) {
      return Promise.resolve(this.externalManifestFiles);
    }
    if (this.externalManifestPromise) {
      return this.externalManifestPromise;
    }
    if (!this.canFetchInEnvironment() || typeof fetch !== 'function') {
      this.externalManifestFiles = new Set<string>();
      return Promise.resolve(this.externalManifestFiles);
    }
    this.externalManifestPromise = fetch('./assets/models/external-manifest.json')
      .then((res) => (res.ok ? res.json() : { files: [] }))
      .then((data: { files?: unknown }) => {
        const set = new Set<string>();
        if (Array.isArray(data?.files)) {
          for (const item of data.files) {
            if (typeof item === 'string' && item.endsWith('.glb')) {
              set.add(item);
            }
          }
        }
        this.externalManifestFiles = set;
        return set;
      })
      .catch(() => {
        this.externalManifestFiles = new Set<string>();
        return this.externalManifestFiles;
      });
    return this.externalManifestPromise;
  }

  private loadGlbPath(
    key: ModelKey,
    url: string,
    isExternalOverride: boolean,
  ): Promise<LoadedModelTemplate | null> {
    return new Promise<LoadedModelTemplate | null>((resolve) => {
      try {
        this.loader.load(
          url,
          (gltf: GLTF) => {
            const tpl = this.prepareTemplate(
              key,
              gltf.scene,
              gltf.animations ?? [],
              false,
              isExternalOverride,
            );
            resolve(tpl);
          },
          undefined,
          () => resolve(null),
        );
      } catch {
        resolve(null);
      }
    });
  }

  public load(key: ModelKey): Promise<LoadedModelTemplate> {
    const existing = this.templates.get(key);
    if (existing && !existing.isFallback) {
      return Promise.resolve(existing);
    }
    const pending = this.inflight.get(key);
    if (pending) return pending;

    if (!this.canFetchInEnvironment()) {
      return Promise.resolve(this.getOrCreateFallbackTemplate(key));
    }

    const spec = MODEL_CATALOG[key];
    const promise = (async (): Promise<LoadedModelTemplate> => {
      const manifest = await this.ensureExternalManifest();
      let resolvedTpl: LoadedModelTemplate | null = null;

      // 1. Priorité au drop-in externe si présent dans external-manifest.json (zéro 404)
      if (spec.externalDropInFile && manifest.has(spec.externalDropInFile)) {
        resolvedTpl = await this.loadGlbPath(
          key,
          `./assets/models/external/${spec.externalDropInFile}`,
          true,
        );
      }

      // 2. Sinon chargement du GLB CC0 intégré au projet (si défini)
      if (!resolvedTpl && spec.path) {
        resolvedTpl = await this.loadGlbPath(key, spec.path, false);
      }

      if (resolvedTpl) {
        this.templates.set(key, resolvedTpl);
        this.instancedBlueprints.delete(key);
        this.instancedPartBlueprints.delete(key);
        this.loadedCount += 1;
        this.inflight.delete(key);
        for (const listener of this.onModelLoadedListeners) {
          listener(key);
        }
        return resolvedTpl;
      }

      const fallback = this.getOrCreateFallbackTemplate(key);
      this.inflight.delete(key);
      return fallback;
    })();

    this.inflight.set(key, promise);
    return promise;
  }

  /**
   * Instancie immédiatement un modèle 3D (GLB chargé si disponible, sinon fallback 3D Stylized PBR
   * qui déclenche le chargement asynchrone pour le rafraîchissement à chaud).
   * Si un modèle externe dépasse le budget triangles WebGL, un `THREE.LOD` automatique est créé.
   */
  public instantiate(
    key: ModelKey,
    options: InstantiateOptions = {},
  ): InstantiatedModel {
    let tpl = this.templates.get(key);
    if (!tpl) {
      tpl = this.getOrCreateFallbackTemplate(key);
      void this.load(key);
    }

    const spec = MODEL_CATALOG[key];
    const cloned = SkeletonUtils.clone(tpl.scene) as THREE.Group;
    const root = new THREE.Group();
    root.name = `Model_${key}`;

    const desiredHeight = options.targetHeight ?? spec.defaultHeight;
    const scaleFactor = tpl.normalizedScale * desiredHeight;
    cloned.scale.setScalar(scaleFactor);
    cloned.position.y = tpl.baseOffsetY * scaleFactor;

    // Sur un modèle externe très lourd (>40k triangles), désactive castShadow par défaut pour préserver 60 FPS,
    // sauf lorsque l'appelant demande explicitement l'ombre sans LOD (ex. boss unique d'arène).
    const castShadow =
      tpl.isHighPoly && options.enableLod !== false
        ? false
        : (options.castShadow ?? spec.castShadow ?? true);
    const receiveShadow = options.receiveShadow ?? spec.receiveShadow ?? true;

    const tintColor =
      options.tintHex !== undefined ? new THREE.Color(options.tintHex) : null;
    const tintStrength = THREE.MathUtils.clamp(options.tintStrength ?? 0.32, 0, 1);
    const emissiveColor =
      options.emissiveHex !== undefined ? new THREE.Color(options.emissiveHex) : null;

    const clonedMatMap =
      tintColor || emissiveColor ? new Map<THREE.Material, THREE.Material>() : null;
    const cloneAndTintMaterial = (srcMat: THREE.Material): THREE.Material => {
      let mat = clonedMatMap!.get(srcMat);
      if (!mat) {
        mat = srcMat.clone();
        mat.userData = { ...mat.userData, clonedForInstance: true };
        const std = mat as THREE.MeshStandardMaterial;
        if (tintColor && std.color) {
          std.color.lerp(tintColor, tintStrength);
        }
        if (emissiveColor && std.emissive) {
          std.emissive.copy(emissiveColor);
          std.emissiveIntensity = options.emissiveIntensity ?? 0.45;
        }
        clonedMatMap!.set(srcMat, mat);
      }
      return mat;
    };

    cloned.traverse((obj) => {
      const mesh = obj as THREE.Mesh;
      if (!mesh.isMesh) return;
      mesh.castShadow = castShadow;
      mesh.receiveShadow = receiveShadow;

      if (clonedMatMap) {
        if (Array.isArray(mesh.material)) {
          mesh.material = mesh.material.map(cloneAndTintMaterial);
        } else if (mesh.material) {
          mesh.material = cloneAndTintMaterial(mesh.material);
        }
      }
    });

    if (tpl.isHighPoly && options.enableLod !== false && tpl.animations.length === 0) {
      // Garde-fou LOD automatique : affiche le mesh haute densité à proximité, proxy léger au loin
      const lod = new THREE.LOD();
      lod.name = `LOD_${key}`;
      lod.addLevel(cloned, 0);

      const proxy = buildStylizedFallbackGroup(spec);
      const proxyBox = new THREE.Box3().setFromObject(proxy);
      const proxySize = new THREE.Vector3();
      proxyBox.getSize(proxySize);
      const proxyScale = desiredHeight / Math.max(0.1, proxySize.y);
      proxy.scale.setScalar(proxyScale);
      proxy.position.y = -proxyBox.min.y * proxyScale;
      lod.addLevel(proxy, 26);

      root.add(lod);
    } else {
      root.add(cloned);
    }

    let mixer: THREE.AnimationMixer | null = null;
    if (options.createMixer && tpl.animations.length > 0) {
      mixer = new THREE.AnimationMixer(cloned);
    }

    return {
      root,
      mixer,
      animations: tpl.animations,
      isFallback: tpl.isFallback,
      triangleCount: tpl.triangleCount,
      isHighPoly: tpl.isHighPoly,
    };
  }

  /**
   * Extrait la géométrie et le matériau principal d'un modèle 3D pour `THREE.InstancedMesh`
   * (arbres, herbes, fleurs, champignons, rochers, nuées de souris — 1 seul draw call).
   */
  public getInstancedBlueprint(
    key: ModelKey,
    targetHeight?: number,
  ): InstancedMeshBlueprint {
    let tpl = this.templates.get(key);
    if (!tpl) {
      tpl = this.getOrCreateFallbackTemplate(key);
      void this.load(key);
    }
    const spec = MODEL_CATALOG[key];
    const desiredHeight = targetHeight ?? spec.defaultHeight;

    let cached = this.instancedBlueprints.get(key);
    if (!cached) {
      let bestMesh: THREE.Mesh | null = null;
      let bestScore = -1;
      tpl.scene.updateMatrixWorld(true);
      tpl.scene.traverse((obj) => {
        const mesh = obj as THREE.Mesh;
        if (!mesh.isMesh || !mesh.geometry) return;
        const posAttr = mesh.geometry.getAttribute('position');
        const score = posAttr ? posAttr.count : 0;
        if (score > bestScore) {
          bestScore = score;
          bestMesh = mesh;
        }
      });

      const sourceMesh = bestMesh as THREE.Mesh | null;
      let geometry: THREE.BufferGeometry;
      let material: THREE.Material;
      if (sourceMesh) {
        geometry = sourceMesh.geometry.clone();
        geometry.applyMatrix4(sourceMesh.matrixWorld);
        const srcMat = Array.isArray(sourceMesh.material)
          ? sourceMesh.material[0]
          : sourceMesh.material;
        material = srcMat.clone();
      } else {
        geometry = new THREE.DodecahedronGeometry(0.65, 1);
        material = new THREE.MeshStandardMaterial({
          color: spec.defaultColor,
          roughness: spec.roughness ?? 0.8,
          metalness: spec.metalness ?? 0.05,
        });
      }

      geometry.computeBoundingBox();
      const box = geometry.boundingBox ?? new THREE.Box3();
      const size = new THREE.Vector3();
      box.getSize(size);
      const rawHeight = Math.max(0.05, size.y);
      const normScale = 1 / rawHeight;
      const baseOffsetY = -box.min.y;

      cached = {
        geometry,
        material,
        scaleFactor: normScale,
        offsetY: baseOffsetY,
      };
      this.instancedBlueprints.set(key, cached);
    }

    return {
      geometry: cached.geometry,
      material: cached.material,
      scaleFactor: cached.scaleFactor * desiredHeight,
      offsetY: cached.offsetY * cached.scaleFactor * desiredHeight,
    };
  }

  /**
   * Extrait TOUS les sous-maillages d'un modèle 3D `.glb` (ex: tronc + feuillage, tige + pétales)
   * pour un rendu `THREE.InstancedMesh` complet à 100 % sans aucune perte graphique.
   */
  public getInstancedPartBlueprints(
    key: ModelKey,
    targetHeight?: number,
  ): readonly InstancedMeshBlueprint[] {
    let tpl = this.templates.get(key);
    if (!tpl) {
      tpl = this.getOrCreateFallbackTemplate(key);
      void this.load(key);
    }
    const spec = MODEL_CATALOG[key];
    const desiredHeight = targetHeight ?? spec.defaultHeight;

    let cached = this.instancedPartBlueprints.get(key);
    if (!cached) {
      cached = buildMergedStaticPartBlueprints(
        tpl.scene,
        spec,
        tpl.normalizedScale,
        tpl.baseOffsetY,
      );

      if (cached.length === 0) {
        const single = this.getInstancedBlueprint(key, 1);
        cached.push({
          geometry: single.geometry.clone(),
          material: single.material.clone(),
          scaleFactor: tpl.normalizedScale,
          offsetY: tpl.baseOffsetY,
        });
      }
      this.instancedPartBlueprints.set(key, cached);
    }

    return cached.map((part) => ({
      geometry: part.geometry,
      material: part.material,
      scaleFactor: part.scaleFactor * desiredHeight,
      offsetY: part.offsetY * part.scaleFactor * desiredHeight,
    }));
  }

  /**
   * Sélectionne un clip d'animation par mots-clés (insensible à la casse, ignore les PoseLib Blender).
   */
  public findAnimationClip(
    clips: readonly THREE.AnimationClip[],
    keywords: readonly string[],
    fallbackToFirst = true,
  ): THREE.AnimationClip | null {
    const validClips = clips.filter((clip) => !/^poselib$/i.test(clip.name.trim()));
    if (validClips.length === 0) return null;
    for (const kw of keywords) {
      const lower = kw.toLowerCase();
      const match = validClips.find((clip) => clip.name.toLowerCase().includes(lower));
      if (match) return match;
    }
    return fallbackToFirst ? (validClips[0] ?? null) : null;
  }

  private getOrCreateFallbackTemplate(key: ModelKey): LoadedModelTemplate {
    const existing = this.templates.get(key);
    if (existing) return existing;
    const spec = MODEL_CATALOG[key];
    const fallbackGroup = buildStylizedFallbackGroup(spec);
    const tpl = this.prepareTemplate(key, fallbackGroup, [], true, false);
    this.templates.set(key, tpl);
    return tpl;
  }

  private prepareTemplate(
    key: ModelKey,
    scene: THREE.Group,
    animations: readonly THREE.AnimationClip[],
    isFallback: boolean,
    isExternalOverride: boolean,
  ): LoadedModelTemplate {
    const spec = MODEL_CATALOG[key];

    if (spec.frontRotationY) {
      scene.rotation.y += spec.frontRotationY;
    }

    // Injection automatique des squelettes multi-segments (THREE.SkinnedMesh)
    // sur les modèles externes (Loup 24 os, Slime 9 os hydrostatiques & PNJ principal Mai 20 os).
    if (!isFallback) {
      if (key === 'char_enemy_wolf') {
        attachProceduralWolfRig(scene);
      } else if (key === 'char_enemy_slime_new') {
        attachProceduralSlimeRig(scene);
      } else if (key === 'char_npc_start_mai') {
        attachProceduralMaiRig(scene);
      }
    }

    // Fusionne les sous-maillages statiques opaques sans texture (ex. maisons 9->1, moulin 14->1)
    // avec cuisson couleur vertex (100 % identique visuellement, drastiquement moins de draw calls).
    scene = compactStaticTemplateScene(key, scene, spec, animations);

    const triangleCount = countSceneTriangles(scene);
    const isHighPoly = triangleCount > HIGH_POLY_TRIANGLE_THRESHOLD;

    // Normalisation Stylized PBR lumineux + sRGB + anisotropie + clamp textures 8K + ombres douces
    scene.traverse((obj) => {
      const mesh = obj as THREE.Mesh;
      if (!mesh.isMesh) return;
      mesh.castShadow = isHighPoly ? false : (spec.castShadow ?? true);
      mesh.receiveShadow = spec.receiveShadow ?? true;

      const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
      for (const rawMat of mats) {
        if (!rawMat) continue;
        const std = rawMat as THREE.MeshStandardMaterial;
        if (std.isMeshStandardMaterial) {
          if (spec.roughness !== undefined && std.roughness > 0.92) {
            std.roughness = spec.roughness;
          }
          if (spec.metalness !== undefined && std.metalness === 0 && spec.metalness > 0.1) {
            std.metalness = spec.metalness * 0.65;
          }
          std.envMapIntensity = spec.envMapIntensity ?? 0.68;
          if (std.map) {
            clampOversizedEmbeddedTexture(std.map);
            std.map.colorSpace = THREE.SRGBColorSpace;
            std.map.anisotropy = this.maxAnisotropy;
          }
          if (std.normalMap) clampOversizedEmbeddedTexture(std.normalMap);
          if (std.roughnessMap) clampOversizedEmbeddedTexture(std.roughnessMap);
          if (std.metalnessMap) clampOversizedEmbeddedTexture(std.metalnessMap);
          if (std.emissiveMap) {
            clampOversizedEmbeddedTexture(std.emissiveMap);
            std.emissiveMap.colorSpace = THREE.SRGBColorSpace;
          }
          std.needsUpdate = true;
        } else {
          const basic = rawMat as THREE.MeshBasicMaterial;
          if (basic.map) {
            clampOversizedEmbeddedTexture(basic.map);
            basic.map.colorSpace = THREE.SRGBColorSpace;
            basic.map.anisotropy = this.maxAnisotropy;
            basic.needsUpdate = true;
          }
        }
      }
    });

    scene.updateMatrixWorld(true);

    // Calcule la boîte englobante réelle en tenant compte du skinning GPU (SkinnedMesh.applyBoneTransform)
    // afin que les modèles FBX/Sketchfab dont la géométrie brute est excentrée (ex: Ice Golem)
    // soient centrés et mis à l'échelle au millimètre près.
    const box = new THREE.Box3();
    const tmpVert = new THREE.Vector3();
    const tmpMeshBox = new THREE.Box3();
    const isProcedurallyRiggedInRestPose =
      key === 'char_enemy_wolf' ||
      key === 'char_enemy_slime_new' ||
      key === 'char_npc_start_mai';
    scene.traverse((obj) => {
      const mesh = obj as THREE.Mesh;
      if (!mesh.isMesh || !mesh.geometry) return;
      const skinned = obj as THREE.SkinnedMesh;
      if (skinned.isSkinnedMesh) {
        // Évite toute disparition prématurée au frustum culling lorsque le squelette bouge
        skinned.frustumCulled = false;
      }
      const posAttr = mesh.geometry.getAttribute('position');
      if (!posAttr || posAttr.count === 0) return;
      if (skinned.isSkinnedMesh && skinned.skeleton && !isProcedurallyRiggedInRestPose) {
        skinned.skeleton.update();
        const step = Math.max(1, Math.floor(posAttr.count / 320));
        for (let i = 0; i < posAttr.count; i += step) {
          tmpVert.fromBufferAttribute(posAttr, i);
          skinned.applyBoneTransform(i, tmpVert);
          tmpVert.applyMatrix4(skinned.matrixWorld);
          box.expandByPoint(tmpVert);
        }
      } else {
        if (!mesh.geometry.boundingBox) {
          mesh.geometry.computeBoundingBox();
        }
        if (mesh.geometry.boundingBox && !mesh.geometry.boundingBox.isEmpty()) {
          tmpMeshBox.copy(mesh.geometry.boundingBox).applyMatrix4(mesh.matrixWorld);
          box.union(tmpMeshBox);
        }
      }
    });
    if (box.isEmpty()) {
      box.setFromObject(scene);
    }

    const size = new THREE.Vector3();
    const center = new THREE.Vector3();
    box.getSize(size);
    box.getCenter(center);

    // Pour le loup (dont la longue queue s'étend loin vers -Z et décale le centre AABB de la boîte),
    // on aligne le centre du torse/pattes directement sur la hitbox physique (0, 0).
    let targetCenterZ = center.z;
    if (key === 'char_enemy_wolf' && !isFallback && Number.isFinite(size.z) && size.z > 0.1) {
      targetCenterZ = center.z + size.z * 0.2;
    }

    // Encapsule la scène centrée dans un groupe pivot pour que `instantiate()`
    // applique `scaleFactor` à l'ensemble (offset X/Z/Y compris) sans jamais écraser `position.y`.
    const wrapper = new THREE.Group();
    wrapper.name = `Normalized_${key}`;
    if (Number.isFinite(center.x) && Number.isFinite(targetCenterZ)) {
      scene.position.x -= center.x;
      scene.position.z -= targetCenterZ;
    }
    if (Number.isFinite(box.min.y)) {
      scene.position.y -= box.min.y;
    }
    wrapper.add(scene);

    const safeX = Number.isFinite(size.x) ? size.x : 1;
    const safeY = Number.isFinite(size.y) ? size.y : 1;
    const safeZ = Number.isFinite(size.z) ? size.z : 1;
    const maxHoriz = Math.max(safeX, safeZ);
    const isFlatProp = spec.category === 'prop' && maxHoriz > safeY * 1.45;
    // Seuil bas (0.001) afin que les modèles exportés en centimètres/mètres réduits (ex. mimic_rigged) se normalisent exactement
    const rawDim = Math.max(0.001, isFlatProp ? Math.max(safeY, maxHoriz) : safeY);
    const normalizedScale = 1 / rawDim;
    const baseOffsetY = 0;

    return {
      key,
      scene: wrapper,
      animations,
      isFallback,
      isExternalOverride,
      normalizedScale,
      baseOffsetY,
      triangleCount,
      isHighPoly,
    };
  }

  public dispose(): void {
    this.dracoLoader?.dispose();
    this.dracoLoader = null;
    this.ktx2Loader?.dispose();
    this.ktx2Loader = null;
    for (const bp of this.instancedBlueprints.values()) {
      bp.geometry.dispose();
      bp.material.dispose();
    }
    this.instancedBlueprints.clear();
    for (const parts of this.instancedPartBlueprints.values()) {
      for (const bp of parts) {
        bp.geometry.dispose();
        bp.material.dispose();
      }
    }
    this.instancedPartBlueprints.clear();

    for (const tpl of this.templates.values()) {
      tpl.scene.traverse((obj) => {
        const mesh = obj as THREE.Mesh;
        if (!mesh.isMesh) return;
        mesh.geometry?.dispose();
        const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
        for (const m of mats) {
          m?.dispose();
        }
      });
    }
    this.templates.clear();
    this.inflight.clear();
    this.onModelLoadedListeners.clear();
  }
}

export const sharedModelRegistry = new ModelRegistry();
