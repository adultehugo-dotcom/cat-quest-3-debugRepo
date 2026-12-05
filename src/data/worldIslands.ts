import type {
  BiomeId,
  ChestDef,
  DungeonPortalDef,
  EnemyCampDef,
  EnemySpawnDef,
  IslandId,
  MapLabelDef,
  Vec2,
  WorldProp,
} from '../game/types';

/**
 * Archipel de Félingard — îles situées au-delà du périmètre
 * de l'île principale (~57 u). Chaque île possède son propre rayon,
 * son biome, ses props 3D, ses camps, ses coffres et ses portails de donjon.
 * Le joueur accède librement à toutes les plages praticables par navigation.
 */
export type { IslandId };
export type NewIslandId = Exclude<IslandId, 'felingard'>;

export interface IslandDef {
  id: IslandId;
  name: string;
  biome: BiomeId;
  centerX: number;
  centerZ: number;
  radius: number; // rayon organique maximal
  description: string;
  // Propriétés de génération organique
  radiusOffset: number; // décalage relatif à getIslandRadiusAtAngle (si -1.6 utilisé)
  macroCount?: number; // nombre de variations organiques de surface
  props: WorldProp[];
  camps: EnemyCampDef[];
  chests: ChestDef[];
  dungeonPortals?: DungeonPortalDef[];
}

function createIslandProps(
  islandId: IslandId,
  centerX: number,
  centerZ: number,
  kinds: WorldProp['kind'][],
): WorldProp[] {
  return Array.from({ length: 12 }, (_, index) => {
    const angle = (index / 12) * Math.PI * 2 + 0.23;
    const distance =
      islandId === 'archipelago'
        ? index % 2 === 0
          ? 9
          : 12.5
        : index % 2 === 0
          ? 10
          : 15;
    const kind = kinds[index % kinds.length];
    return {
      id: `${islandId}_prop_${index + 1}`,
      kind,
      x: centerX + Math.cos(angle) * distance,
      z: centerZ + Math.sin(angle) * distance,
      scale: 0.85 + (index % 3) * 0.16,
      collidable: kind !== 'flower_patch' && kind !== 'mushroom' && kind !== 'bush',
      colliderRadius:
        kind === 'rock' || kind === 'snow_rock' || kind === 'cactus' ? 0.75 : 0.9,
    };
  });
}

function createIslandCamp(
  islandId: IslandId,
  biome: BiomeId,
  centerX: number,
  centerZ: number,
  enemyTypes: EnemySpawnDef['typeId'][],
  offsetX = 11,
  offsetZ = -8,
  suffix = '',
): EnemyCampDef {
  return {
    id: `${islandId}_camp${suffix}`,
    biome,
    centerX: centerX + offsetX,
    centerZ: centerZ + offsetZ,
    spawns: enemyTypes.map((typeId, index) => ({
      id: `${islandId}${suffix}_enemy_${index + 1}`,
      typeId,
      x: centerX + offsetX - 2 + index * (islandId === 'archipelago' ? 1.5 : 2.3),
      z: centerZ + offsetZ + 1 - (index % 2) * 1.6,
    })),
  };
}

function createIslandChest(
  islandId: IslandId,
  x: number,
  z: number,
  guaranteedItemId?: string,
  chestIdOverride?: string,
  tier: ChestDef['tier'] = 'rare',
  gold = 90,
): ChestDef {
  return {
    id: chestIdOverride ?? `chest_${islandId}_shore`,
    zoneId: 'overworld',
    x,
    z,
    tier,
    label: 'Ouvrir le coffre de l’île',
    loot: {
      gold,
      ...(guaranteedItemId ? { guaranteedItemId } : {}),
      rarityWeights: { common: 0.3, rare: 0.55, epic: 0.15 },
    },
  };
}

/** Toutes les nouvelles îles accessibles depuis Félingard par navigation libre */
export const NEW_ISLANDS: Record<NewIslandId, IslandDef> = {
  tropical: {
    id: 'tropical',
    name: 'Côte des Corsaires & Lagons',
    biome: 'tropical',
    centerX: 92,
    centerZ: 48,
    radius: 28,
    description: 'Lagons turquoise, palmiers, phare corsaire et criques aux trésors.',
    radiusOffset: -1.6,
    macroCount: 650,
    props: [
      ...createIslandProps('tropical', 92, 48, ['palm_tree', 'flower_patch', 'rock']),
      { id: 'tropical_lighthouse', kind: 'tower', x: 102, z: 58, scale: 1.3, collidable: true, colliderRadius: 1.6 },
      { id: 'tropical_bonfire', kind: 'bonfire', x: 89, z: 53, scale: 1.0, collidable: false },
      { id: 'tropical_bush_1', kind: 'bush', x: 86, z: 54, scale: 1.05, collidable: false },
      { id: 'tropical_barrel_1', kind: 'barrel', x: 83, z: 46, scale: 0.95, collidable: false },
      { id: 'tropical_barrel_2', kind: 'barrel', x: 85, z: 44, scale: 1.0, collidable: false },
    ],
    camps: [
      createIslandCamp('tropical', 'tropical', 92, 48, ['corsair_crab', 'corsair_crab', 'mouse_goblin']),
      createIslandCamp('tropical', 'tropical', 92, 48, ['corsair_crab', 'fishbone_skeleton', 'mimic'], -4, 10, '_south'),
    ],
    chests: [
      createIslandChest('tropical', 82, 43, 'claws_lynx'),
      createIslandChest('tropical', 100, 55, 'helm_knight', 'chest_tropical_lighthouse', 'epic', 140),
    ],
    dungeonPortals: [
      {
        id: 'portal_corsair_cove',
        label: 'Entrer — Crique des Corsaires (Niv. 5)',
        shortLabel: 'Niv. 5',
        x: 92,
        z: 36,
        radius: 3.1,
        targetZoneId: 'dungeon_corsair_cove',
        targetSpawn: { x: 0, z: 19.5 },
        recommendedLevel: 5,
        requiresRunicKey: false,
      },
    ],
  },
  mountain: {
    id: 'mountain',
    name: 'Pics de Griffe-de-Roc',
    biome: 'mountain',
    centerX: 75,
    centerZ: -85,
    radius: 26,
    description: 'Sommets enneigés, sapins givrés et forges naines taillées dans la glace.',
    radiusOffset: -1.6,
    macroCount: 550,
    props: [
      ...createIslandProps('mountain', 75, -85, ['snow_pine', 'snow_rock', 'flower_patch']),
      { id: 'mountain_bonfire_1', kind: 'bonfire', x: 70, z: -83, scale: 1.05, collidable: false },
      { id: 'mountain_tower_1', kind: 'bell_tower', x: 82, z: -93, scale: 1.15, collidable: true, colliderRadius: 1.5 },
    ],
    camps: [
      createIslandCamp('mountain', 'mountain', 75, -85, ['fishbone_skeleton', 'frost_golem', 'frost_golem']),
      createIslandCamp('mountain', 'mountain', 75, -85, ['frost_golem', 'thorn_wolf', 'mimic'], -6, -9, '_north'),
    ],
    chests: [createIslandChest('mountain', 65, -80, 'hammer_frost', undefined, 'epic', 180)],
    dungeonPortals: [
      {
        id: 'portal_frost_forge',
        label: 'Entrer — Forge Glaciale (Niv. 15)',
        shortLabel: 'Niv. 15',
        x: 75,
        z: -97,
        radius: 3.2,
        targetZoneId: 'dungeon_frost_forge',
        targetSpawn: { x: 0, z: 20 },
        recommendedLevel: 15,
        requiresRunicKey: false,
      },
    ],
  },
  mystic: {
    id: 'mystic',
    name: 'Marais des Moustaches Brumeuses',
    biome: 'mystic',
    centerX: -80,
    centerZ: 60,
    radius: 24,
    description: 'Marécages mystiques, saules tortueux, lucioles et sanctuaires engloutis.',
    radiusOffset: -1.6,
    macroCount: 600,
    props: [
      ...createIslandProps('mystic', -80, 60, ['swamp_willow', 'twisted_tree', 'mushroom', 'rock']),
      { id: 'mystic_gazebo', kind: 'gazebo', x: -86, z: 66, scale: 1.1, collidable: true, colliderRadius: 1.4 },
    ],
    camps: [
      createIslandCamp('mystic', 'mystic', -80, 60, ['swamp_toad', 'swamp_toad', 'fishbone_skeleton']),
      createIslandCamp('mystic', 'mystic', -80, 60, ['swamp_toad', 'mouse_goblin', 'mimic'], -7, -6, '_west'),
    ],
    chests: [createIslandChest('mystic', -70, 55, 'staff_ember', undefined, 'rare', 135)],
    dungeonPortals: [
      {
        id: 'portal_sunken_sanctum',
        label: 'Entrer — Sanctuaire Englouti (Niv. 8)',
        shortLabel: 'Niv. 8',
        x: -82,
        z: 49,
        radius: 3.1,
        targetZoneId: 'dungeon_sunken_sanctum',
        targetSpawn: { x: 0, z: 19.5 },
        recommendedLevel: 8,
        requiresRunicKey: false,
      },
    ],
  },
  wild: {
    id: 'wild',
    name: 'Terres des Griffes Sauvages',
    biome: 'wild',
    centerX: -95,
    centerZ: -75,
    radius: 30,
    description: 'Une jungle dense et inexplorée où la nature règne en maître.',
    radiusOffset: -1.6,
    macroCount: 700,
    props: [
      ...createIslandProps('wild', -95, -75, ['twisted_tree', 'oak_tree', 'mushroom']),
      { id: 'wild_bush_1', kind: 'bush', x: -89, z: -69, scale: 1.1, collidable: false },
    ],
    camps: [createIslandCamp('wild', 'wild', -95, -75, ['thorn_wolf', 'thorn_wolf', 'mouse_goblin', 'mimic'])],
    chests: [createIslandChest('wild', -85, -70, 'bow_hunter')],
  },
  archipelago: {
    id: 'archipelago',
    name: 'Archipel des Moustaches',
    biome: 'wild',
    centerX: 18,
    centerZ: -108,
    radius: 18,
    description: "Un groupe d'îles petites et verdoyantes reliant le monde.",
    radiusOffset: -1.6,
    macroCount: 400,
    props: createIslandProps('archipelago', 18, -108, ['oak_tree', 'flower_patch', 'rock']),
    camps: [createIslandCamp('archipelago', 'wild', 18, -108, ['slime_yarn', 'mouse_goblin'])],
    chests: [createIslandChest('archipelago', 11, -103, 'spear_fishbone')],
  },
  desert: {
    id: 'desert',
    name: 'Désert des Dunes Dorées & Oasis',
    biome: 'desert',
    centerX: 6,
    centerZ: 106,
    radius: 24,
    description: 'Dunes dorées brûlantes, cactus géants, oasis cristalline et tombeau du Sphinx.',
    radiusOffset: -1.6,
    macroCount: 580,
    props: [
      ...createIslandProps('desert', 6, 106, ['cactus', 'palm_tree', 'rock']),
      { id: 'desert_well', kind: 'well', x: 3, z: 108, scale: 1.15, collidable: true, colliderRadius: 1.0 },
      { id: 'desert_market', kind: 'market_stand', x: 11, z: 110, scale: 1.05, collidable: true, colliderRadius: 1.2 },
      { id: 'desert_bonfire', kind: 'bonfire', x: 1, z: 103, scale: 1.0, collidable: false },
    ],
    camps: [
      createIslandCamp('desert', 'desert', 6, 106, ['dune_viper', 'dune_viper', 'dune_viper'], 9, -5),
      createIslandCamp('desert', 'desert', 6, 106, ['dune_viper', 'fishbone_skeleton', 'mimic'], -8, 6, '_oasis'),
    ],
    chests: [
      createIslandChest('desert', -4, 111, 'crossbow_storm', 'chest_desert_oasis', 'epic', 210),
    ],
    dungeonPortals: [
      {
        id: 'portal_sphinx_tomb',
        label: 'Entrer — Tombeau du Sphinx (Niv. 11)',
        shortLabel: 'Niv. 11',
        x: 6,
        z: 118,
        radius: 3.2,
        targetZoneId: 'dungeon_sphinx_tomb',
        targetSpawn: { x: 0, z: 20 },
        recommendedLevel: 11,
        requiresRunicKey: false,
      },
    ],
  },
  volcanic: {
    id: 'volcanic',
    name: 'Terres Volcaniques de Drak-Miaou',
    biome: 'volcanic',
    centerX: 112,
    centerZ: -20,
    radius: 23,
    description: 'Caldeira de basalte, braises ardentes et avant-garde draconique de Drak-Miaou.',
    radiusOffset: -1.6,
    macroCount: 560,
    props: [
      ...createIslandProps('volcanic', 112, -20, ['rock', 'twisted_tree', 'bonfire']),
      { id: 'volcanic_tower', kind: 'tower', x: 118, z: -26, scale: 1.35, collidable: true, colliderRadius: 1.6 },
      { id: 'volcanic_bonfire_center', kind: 'bonfire', x: 112, z: -20, scale: 1.35, collidable: false },
    ],
    camps: [
      createIslandCamp('volcanic', 'volcanic', 112, -20, ['obsidian_spider', 'obsidian_spider', 'lava_knight'], 8, -4),
      createIslandCamp('volcanic', 'volcanic', 112, -20, ['lava_knight', 'lava_knight', 'obsidian_spider', 'mimic'], -6, 6, '_caldera'),
    ],
    chests: [
      createIslandChest('volcanic', 105, -26, 'blade_dragon', 'chest_volcanic_caldera', 'golden', 320),
    ],
  },
};

/** Rayon organique maximal pour chaque île (identique à getIslandRadiusAtAngle mais centré) */
export function getNewIslandRadiusAtAngle(islandId: NewIslandId, angle: number): number {
  const def = NEW_ISLANDS[islandId];
  if (!def) return 0;
  const base = def.radius;
  // Forme organique similaire à l'île principale mais indépendante
  return (
    base +
    2.0 * Math.cos(angle * 2.0 - 0.3) +
    1.5 * Math.sin(angle * 3.0 + 0.7) +
    0.8 * Math.cos(angle * 5.0 - 0.1)
  );
}

/** Vérifie si (x, z) se trouve sur une île nouvelle (au-delà de l'île principale) */
export function isInsideNewIsland(
  islandId: NewIslandId,
  x: number,
  z: number,
  margin = 1.8,
): boolean {
  const def = NEW_ISLANDS[islandId];
  if (!def) return false;
  const angle = Math.atan2(z - def.centerZ, x - def.centerX);
  const maxR = Math.max(0, getNewIslandRadiusAtAngle(islandId, angle) - margin);
  return Math.hypot(x - def.centerX, z - def.centerZ) <= maxR;
}

/** Projecte une position hors-limite sur la bordure navigable de l'île nouvelle */
export function clampToNewIsland(
  islandId: NewIslandId,
  x: number,
  z: number,
  margin = 1.8,
  out?: Vec2,
): Vec2 {
  const def = NEW_ISLANDS[islandId];
  if (!def) {
    if (out) {
      out.x = x;
      out.z = z;
      return out;
    }
    return { x, z };
  }
  const dx = x - def.centerX;
  const dz = z - def.centerZ;
  const dist = Math.hypot(dx, dz);
  if (dist < 1e-6) {
    if (out) {
      out.x = def.centerX;
      out.z = def.centerZ;
      return out;
    }
    return { x: def.centerX, z: def.centerZ };
  }
  const angle = Math.atan2(dz, dx);
  const maxR = Math.max(0, getNewIslandRadiusAtAngle(islandId, angle) - margin);
  if (dist <= maxR) {
    if (out) {
      out.x = def.centerX + dx;
      out.z = def.centerZ + dz;
      return out;
    }
    return { x: def.centerX + dx, z: def.centerZ + dz };
  }
  const scale = maxR / dist;
  if (out) {
    out.x = def.centerX + dx * scale;
    out.z = def.centerZ + dz * scale;
    return out;
  }
  return { x: def.centerX + dx * scale, z: def.centerZ + dz * scale };
}

/** Biome lookup pour les nouvelles îles (partagé entre moteur et générateur de texture) */
export function getBiomeAtNewIsland(islandId: NewIslandId, x: number, z: number): BiomeId {
  const def = NEW_ISLANDS[islandId];
  if (!def) return 'plains';
  if (isInsideVillageGlobal(x, z)) return 'village';
  return def.biome;
}

/** Vérifie si un point est dans la zone sûre de Miaou-bourg (pour les nouvelles îles aussi) */
export function isInsideVillageGlobal(x: number, z: number, padding = 0): boolean {
  return (
    x >= -14 - padding && x <= 14 + padding && z >= 12 - padding && z <= 34 + padding
  );
}

// Export toutes les îles (sauf felingard) en ordre déterministe
export const ALL_NEW_ISLANDS: NewIslandId[] = [
  'tropical',
  'mountain',
  'mystic',
  'wild',
  'archipelago',
  'desert',
  'volcanic',
];

/** Centre mondial approximatif de toutes les nouvelles îles (pour la caméra globale / minimap) */
export function getNewIslandsCenters(): Vec2 {
  let sumX = 0,
    sumZ = 0;
  for (const id of ALL_NEW_ISLANDS) {
    const def = NEW_ISLANDS[id];
    sumX += def.centerX;
    sumZ += def.centerZ;
  }
  return { x: sumX / ALL_NEW_ISLANDS.length, z: sumZ / ALL_NEW_ISLANDS.length };
}

/** Étiquettes cartographiques pour les nouvelles îles (rendu séparé hors OVERWORLD_DATA) */
export const NEW_ISLAND_LABELS: MapLabelDef[] = [
  {
    text: 'CÔTE DES CORSAIRES',
    x: 92,
    z: 48,
    rotation: 0,
    size: 'medium',
    style: 'land',
  },
  {
    text: 'PICS DE GRIFFE-DE-ROC',
    x: 75,
    z: -85,
    rotation: 0,
    size: 'medium',
    style: 'land',
  },
  {
    text: 'MARAIS DES MOUSTACHES',
    x: -80,
    z: 60,
    rotation: 0,
    size: 'medium',
    style: 'land',
  },
  {
    text: 'TERRES DES GRIFFES SAUVAGES',
    x: -95,
    z: -75,
    rotation: 0,
    size: 'medium',
    style: 'land',
  },
  {
    text: 'ARCHIPEL DES MOUSTACHES',
    x: 18,
    z: -108,
    rotation: 0,
    size: 'small',
    style: 'land',
  },
  {
    text: 'DUNES DORÉES & OASIS',
    x: 6,
    z: 106,
    rotation: 0,
    size: 'medium',
    style: 'land',
  },
  {
    text: 'TERRES VOLCANIQUES',
    x: 112,
    z: -20,
    rotation: 0,
    size: 'medium',
    style: 'land',
  },
];