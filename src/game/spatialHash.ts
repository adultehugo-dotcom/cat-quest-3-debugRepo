// ============================================================================
// SpatialHashGrid, Chunk Streaming & 3D LOD Tiers
// Pure TypeScript — ZÉRO import Three.js, ZÉRO dépendance DOM.
// ============================================================================

export interface SpatialItem {
  readonly id: string;
  readonly x: number;
  readonly z: number;
  readonly radius?: number;
}

export interface ChunkCoord {
  readonly cx: number;
  readonly cz: number;
  readonly key: string;
}

export type LodTier = 'high' | 'medium' | 'low' | 'culled';

export interface LodThresholds {
  readonly highMaxDist: number;
  readonly mediumMaxDist: number;
  readonly lowMaxDist: number;
}

export const DEFAULT_LOD_THRESHOLDS: LodThresholds = {
  highMaxDist: 42,
  mediumMaxDist: 86,
  lowMaxDist: 155,
};

export function makeChunkKey(cx: number, cz: number): string {
  return `${cx},${cz}`;
}

export function worldToChunkCoord(
  x: number,
  z: number,
  chunkSize: number,
): ChunkCoord {
  const safeSize = Math.max(1, chunkSize);
  const cx = Math.floor(x / safeSize);
  const cz = Math.floor(z / safeSize);
  return { cx, cz, key: makeChunkKey(cx, cz) };
}

/**
 * Calcule la liste déterministe des chunks à garder actifs autour du focus caméra/héros.
 */
export function getActiveChunksAround(
  focusX: number,
  focusZ: number,
  chunkSize: number,
  chunkRadius: number,
): ChunkCoord[] {
  const center = worldToChunkCoord(focusX, focusZ, chunkSize);
  const r = Math.max(0, Math.floor(chunkRadius));
  const result: ChunkCoord[] = [];
  for (let dz = -r; dz <= r; dz++) {
    for (let dx = -r; dx <= r; dx++) {
      const cx = center.cx + dx;
      const cz = center.cz + dz;
      result.push({ cx, cz, key: makeChunkKey(cx, cz) });
    }
  }
  return result;
}

/**
 * Résout le niveau de détail 3D (LOD) d'un objet ou d'un chunk en fonction de la distance.
 */
export function resolveLodTier(
  x: number,
  z: number,
  focusX: number,
  focusZ: number,
  thresholds: LodThresholds = DEFAULT_LOD_THRESHOLDS,
): LodTier {
  const dx = x - focusX;
  const dz = z - focusZ;
  const distSq = dx * dx + dz * dz;
  if (distSq <= thresholds.highMaxDist * thresholds.highMaxDist) return 'high';
  if (distSq <= thresholds.mediumMaxDist * thresholds.mediumMaxDist) return 'medium';
  if (distSq <= thresholds.lowMaxDist * thresholds.lowMaxDist) return 'low';
  return 'culled';
}

/**
 * Grille de hachage spatial 2D (X, Z) à insertion/requête O(1) amortie
 * pour le streaming de chunks, les requêtes de proximité et le frustum/distance culling.
 */
export class SpatialHashGrid<T extends SpatialItem> {
  public readonly cellSize: number;
  private readonly cells = new Map<string, T[]>();
  private readonly itemCells = new Map<string, string[]>();
  private readonly itemsById = new Map<string, T>();

  constructor(cellSize = 24) {
    this.cellSize = Math.max(2, cellSize);
  }

  public get size(): number {
    return this.itemsById.size;
  }

  public clear(): void {
    this.cells.clear();
    this.itemCells.clear();
    this.itemsById.clear();
  }

  public insert(item: T): void {
    if (this.itemsById.has(item.id)) {
      this.remove(item.id);
    }
    const r = Math.max(0, item.radius ?? 0);
    const minCx = Math.floor((item.x - r) / this.cellSize);
    const maxCx = Math.floor((item.x + r) / this.cellSize);
    const minCz = Math.floor((item.z - r) / this.cellSize);
    const maxCz = Math.floor((item.z + r) / this.cellSize);

    const keys: string[] = [];
    for (let cz = minCz; cz <= maxCz; cz++) {
      for (let cx = minCx; cx <= maxCx; cx++) {
        const key = makeChunkKey(cx, cz);
        let bucket = this.cells.get(key);
        if (!bucket) {
          bucket = [];
          this.cells.set(key, bucket);
        }
        bucket.push(item);
        keys.push(key);
      }
    }

    this.itemsById.set(item.id, item);
    this.itemCells.set(item.id, keys);
  }

  public remove(id: string): boolean {
    const keys = this.itemCells.get(id);
    if (!keys) return false;
    for (const key of keys) {
      const bucket = this.cells.get(key);
      if (!bucket) continue;
      const idx = bucket.findIndex((entry) => entry.id === id);
      if (idx >= 0) {
        bucket.splice(idx, 1);
      }
      if (bucket.length === 0) {
        this.cells.delete(key);
      }
    }
    this.itemCells.delete(id);
    this.itemsById.delete(id);
    return true;
  }

  public queryRadius(x: number, z: number, radius: number): T[] {
    const r = Math.max(0, radius);
    const minCx = Math.floor((x - r) / this.cellSize);
    const maxCx = Math.floor((x + r) / this.cellSize);
    const minCz = Math.floor((z - r) / this.cellSize);
    const maxCz = Math.floor((z + r) / this.cellSize);

    const seen = new Set<string>();
    const results: T[] = [];

    for (let cz = minCz; cz <= maxCz; cz++) {
      for (let cx = minCx; cx <= maxCx; cx++) {
        const bucket = this.cells.get(makeChunkKey(cx, cz));
        if (!bucket) continue;
        for (const item of bucket) {
          if (seen.has(item.id)) continue;
          const dx = item.x - x;
          const dz = item.z - z;
          const maxDist = r + Math.max(0, item.radius ?? 0);
          if (dx * dx + dz * dz <= maxDist * maxDist) {
            seen.add(item.id);
            results.push(item);
          }
        }
      }
    }

    return results;
  }

  public queryRect(
    minX: number,
    maxX: number,
    minZ: number,
    maxZ: number,
  ): T[] {
    const minCx = Math.floor(minX / this.cellSize);
    const maxCx = Math.floor(maxX / this.cellSize);
    const minCz = Math.floor(minZ / this.cellSize);
    const maxCz = Math.floor(maxZ / this.cellSize);

    const seen = new Set<string>();
    const results: T[] = [];

    for (let cz = minCz; cz <= maxCz; cz++) {
      for (let cx = minCx; cx <= maxCx; cx++) {
        const bucket = this.cells.get(makeChunkKey(cx, cz));
        if (!bucket) continue;
        for (const item of bucket) {
          if (seen.has(item.id)) continue;
          const r = Math.max(0, item.radius ?? 0);
          if (
            item.x + r >= minX &&
            item.x - r <= maxX &&
            item.z + r >= minZ &&
            item.z - r <= maxZ
          ) {
            seen.add(item.id);
            results.push(item);
          }
        }
      }
    }

    return results;
  }

  public getCellKeys(): string[] {
    return Array.from(this.cells.keys());
  }
}
