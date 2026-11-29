// ============================================================================
// Résolution 8 Directions du Héros 2D Multi-Angles & Ordre de Couches (Z-Order)
// Pure TypeScript — ZÉRO import Three.js, ZÉRO dépendance DOM.
// ============================================================================

/**
 * 8 directions cardinales et diagonales vues depuis la caméra isométrique fixe
 * (caméra regardant vers -Z depuis +Z : S = face caméra, N = dos complet).
 */
export type HeroDirection8 = 'S' | 'SE' | 'E' | 'NE' | 'N' | 'NW' | 'W' | 'SW';

export const ALL_HERO_DIRECTIONS_8: readonly HeroDirection8[] = [
  'S',
  'SE',
  'E',
  'NE',
  'N',
  'NW',
  'W',
  'SW',
];

export type HeroLayerPart =
  | 'cape'
  | 'tail'
  | 'weapon'
  | 'shield'
  | 'body_armor'
  | 'head_helmet'
  | 'lantern';

export interface HeroDirectionDescriptor {
  readonly dir: HeroDirection8;
  /** Angle central en radians dans le plan monde (atan2(dz, dx)) */
  readonly centerAngleRad: number;
  /** Vrai si le héros regarde principalement vers le nord (dos visible) */
  readonly isBackView: boolean;
  /** Vrai si le profil ou diagonale regarde vers la gauche (-X) */
  readonly isLeftFacing: boolean;
  /** Vrai si vue diagonale (45°) */
  readonly isDiagonal: boolean;
  /** Signe horizontal canonique (-1 gauche, +1 droite) */
  readonly facingX: -1 | 1;
  /** Ordre de dessin du fond vers le premier plan pour le sprite 2D multi-angles */
  readonly layerOrder: readonly HeroLayerPart[];
  /** Décalage X de l'ancre d'arme en coordonnées canvas normalisées [-1..1] */
  readonly weaponOffsetX: number;
  /** Décalage Y de l'ancre d'arme en coordonnées canvas normalisées [-1..1] */
  readonly weaponOffsetY: number;
  /** Décalage X de l'ancre du bouclier en coordonnées canvas normalisées [-1..1] */
  readonly shieldOffsetX: number;
  /** Décalage Y de l'ancre du bouclier en coordonnées canvas normalisées [-1..1] */
  readonly shieldOffsetY: number;
  /** Décalage Z local de la cape 3D Verlet par rapport au plan sprite */
  readonly capeDepthOffsetZ: number;
}

const DIRECTION_CENTERS: ReadonlyArray<{
  readonly dir: HeroDirection8;
  readonly angle: number;
}> = [
  { dir: 'E', angle: 0 },
  { dir: 'SE', angle: Math.PI * 0.25 },
  { dir: 'S', angle: Math.PI * 0.5 },
  { dir: 'SW', angle: Math.PI * 0.75 },
  { dir: 'W', angle: Math.PI },
  { dir: 'NW', angle: -Math.PI * 0.75 },
  { dir: 'N', angle: -Math.PI * 0.5 },
  { dir: 'NE', angle: -Math.PI * 0.25 },
];

export const HERO_DIRECTION_DESCRIPTORS: Readonly<
  Record<HeroDirection8, HeroDirectionDescriptor>
> = {
  S: {
    dir: 'S',
    centerAngleRad: Math.PI * 0.5,
    isBackView: false,
    isLeftFacing: false,
    isDiagonal: false,
    facingX: 1,
    layerOrder: [
      'cape',
      'tail',
      'body_armor',
      'head_helmet',
      'shield',
      'weapon',
      'lantern',
    ],
    weaponOffsetX: 0.34,
    weaponOffsetY: 0.08,
    shieldOffsetX: -0.34,
    shieldOffsetY: 0.06,
    capeDepthOffsetZ: -0.14,
  },
  SE: {
    dir: 'SE',
    centerAngleRad: Math.PI * 0.25,
    isBackView: false,
    isLeftFacing: false,
    isDiagonal: true,
    facingX: 1,
    layerOrder: [
      'cape',
      'tail',
      'shield',
      'body_armor',
      'head_helmet',
      'weapon',
      'lantern',
    ],
    weaponOffsetX: 0.38,
    weaponOffsetY: 0.06,
    shieldOffsetX: -0.26,
    shieldOffsetY: 0.04,
    capeDepthOffsetZ: -0.13,
  },
  E: {
    dir: 'E',
    centerAngleRad: 0,
    isBackView: false,
    isLeftFacing: false,
    isDiagonal: false,
    facingX: 1,
    layerOrder: [
      'shield',
      'cape',
      'tail',
      'body_armor',
      'head_helmet',
      'weapon',
      'lantern',
    ],
    weaponOffsetX: 0.42,
    weaponOffsetY: 0.02,
    shieldOffsetX: -0.18,
    shieldOffsetY: 0.03,
    capeDepthOffsetZ: -0.1,
  },
  NE: {
    dir: 'NE',
    centerAngleRad: -Math.PI * 0.25,
    isBackView: true,
    isLeftFacing: false,
    isDiagonal: true,
    facingX: 1,
    layerOrder: [
      'shield',
      'weapon',
      'body_armor',
      'head_helmet',
      'cape',
      'tail',
      'lantern',
    ],
    weaponOffsetX: 0.36,
    weaponOffsetY: -0.04,
    shieldOffsetX: -0.26,
    shieldOffsetY: -0.02,
    capeDepthOffsetZ: 0.11,
  },
  N: {
    dir: 'N',
    centerAngleRad: -Math.PI * 0.5,
    isBackView: true,
    isLeftFacing: false,
    isDiagonal: false,
    facingX: 1,
    layerOrder: [
      'weapon',
      'shield',
      'body_armor',
      'head_helmet',
      'cape',
      'tail',
      'lantern',
    ],
    weaponOffsetX: 0.34,
    weaponOffsetY: -0.06,
    shieldOffsetX: -0.34,
    shieldOffsetY: -0.04,
    capeDepthOffsetZ: 0.14,
  },
  NW: {
    dir: 'NW',
    centerAngleRad: -Math.PI * 0.75,
    isBackView: true,
    isLeftFacing: true,
    isDiagonal: true,
    facingX: -1,
    layerOrder: [
      'weapon',
      'shield',
      'body_armor',
      'head_helmet',
      'cape',
      'tail',
      'lantern',
    ],
    weaponOffsetX: -0.36,
    weaponOffsetY: -0.04,
    shieldOffsetX: 0.26,
    shieldOffsetY: -0.02,
    capeDepthOffsetZ: 0.11,
  },
  W: {
    dir: 'W',
    centerAngleRad: Math.PI,
    isBackView: false,
    isLeftFacing: true,
    isDiagonal: false,
    facingX: -1,
    layerOrder: [
      'shield',
      'cape',
      'tail',
      'body_armor',
      'head_helmet',
      'weapon',
      'lantern',
    ],
    weaponOffsetX: -0.42,
    weaponOffsetY: 0.02,
    shieldOffsetX: 0.18,
    shieldOffsetY: 0.03,
    capeDepthOffsetZ: -0.1,
  },
  SW: {
    dir: 'SW',
    centerAngleRad: Math.PI * 0.75,
    isBackView: false,
    isLeftFacing: true,
    isDiagonal: true,
    facingX: -1,
    layerOrder: [
      'cape',
      'tail',
      'shield',
      'body_armor',
      'head_helmet',
      'weapon',
      'lantern',
    ],
    weaponOffsetX: -0.38,
    weaponOffsetY: 0.06,
    shieldOffsetX: 0.26,
    shieldOffsetY: 0.04,
    capeDepthOffsetZ: -0.13,
  },
};

const SECTOR_HALF_WIDTH = Math.PI / 8; // 22.5°
const DEFAULT_HYSTERESIS_RAD = (10 * Math.PI) / 180; // ±10° anti-oscillation

function shortestAngleDiff(a: number, b: number): number {
  let diff = a - b;
  while (diff > Math.PI) diff -= Math.PI * 2;
  while (diff < -Math.PI) diff += Math.PI * 2;
  return diff;
}

/**
 * Convertit un angle monde `atan2(dz, dx)` en l'une des 8 directions cardinales/diagonales
 * avec hystérésis angulaire (±10°) pour éviter tout clignotement aux frontières de secteurs.
 */
export function resolveHeroDirection8FromAngle(
  angleRad: number,
  previousDir?: HeroDirection8,
  hysteresisRad: number = DEFAULT_HYSTERESIS_RAD,
): HeroDirection8 {
  if (!Number.isFinite(angleRad)) {
    return previousDir ?? 'S';
  }

  if (previousDir) {
    const prevCenter = HERO_DIRECTION_DESCRIPTORS[previousDir].centerAngleRad;
    const prevDelta = Math.abs(shortestAngleDiff(angleRad, prevCenter));
    if (prevDelta <= SECTOR_HALF_WIDTH + Math.max(0, hysteresisRad)) {
      return previousDir;
    }
  }

  let bestDir: HeroDirection8 = 'S';
  let bestAbs = Number.POSITIVE_INFINITY;
  for (const entry of DIRECTION_CENTERS) {
    const delta = Math.abs(shortestAngleDiff(angleRad, entry.angle));
    if (delta < bestAbs) {
      bestAbs = delta;
      bestDir = entry.dir;
    }
  }
  return bestDir;
}

/**
 * Résout la direction 8-angles du héros à partir de sa vélocité (prioritaire en course),
 * de son angle de visée/attaque, ou de son facingX par défaut.
 */
export function resolveHeroDirection8(opts: {
  vx: number;
  vz: number;
  aimAngle?: number;
  isAttacking?: boolean;
  facingX?: number;
  previousDir?: HeroDirection8;
  hysteresisRad?: number;
}): HeroDirection8 {
  const speedSq = opts.vx * opts.vx + opts.vz * opts.vz;
  if (opts.isAttacking && typeof opts.aimAngle === 'number' && Number.isFinite(opts.aimAngle)) {
    return resolveHeroDirection8FromAngle(
      opts.aimAngle,
      opts.previousDir,
      (opts.hysteresisRad ?? DEFAULT_HYSTERESIS_RAD) * 0.5,
    );
  }
  if (speedSq > 0.04) {
    const moveAngle = Math.atan2(opts.vz, opts.vx);
    return resolveHeroDirection8FromAngle(
      moveAngle,
      opts.previousDir,
      opts.hysteresisRad ?? DEFAULT_HYSTERESIS_RAD,
    );
  }
  if (typeof opts.aimAngle === 'number' && Number.isFinite(opts.aimAngle)) {
    return resolveHeroDirection8FromAngle(
      opts.aimAngle,
      opts.previousDir,
      opts.hysteresisRad ?? DEFAULT_HYSTERESIS_RAD,
    );
  }
  if (opts.previousDir) return opts.previousDir;
  return (opts.facingX ?? 1) < 0 ? 'W' : 'E';
}

export function getHeroDirectionDescriptor(
  dir: HeroDirection8,
): HeroDirectionDescriptor {
  return HERO_DIRECTION_DESCRIPTORS[dir];
}
