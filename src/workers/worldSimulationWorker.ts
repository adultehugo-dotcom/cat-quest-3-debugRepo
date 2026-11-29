// ============================================================================
// Web Worker — Simulation de chunks, placements procéduraux & houle maritime
// Décharge le thread principal pour un 60 FPS constant sur un monde 10× plus grand.
// ============================================================================

export interface ChunkScatterRequest {
  readonly type: 'scatter_chunk';
  readonly requestId: number;
  readonly cx: number;
  readonly cz: number;
  readonly chunkSize: number;
  readonly density: number;
  readonly seed: number;
  readonly biomeTag: string;
}

export interface ChunkScatterResult {
  readonly type: 'scatter_chunk_result';
  readonly requestId: number;
  readonly cx: number;
  readonly cz: number;
  /** Packed stride-6 Float32Array: [x, z, rotY, scale, variantIndex, tintFactor] */
  readonly transforms: Float32Array;
}

export interface DistantPatrolRequest {
  readonly type: 'step_distant_patrols';
  readonly requestId: number;
  readonly dt: number;
  readonly time: number;
  /** Packed stride-4 Float32Array: [homeX, homeZ, phase, radius] */
  readonly agents: Float32Array;
}

export interface DistantPatrolResult {
  readonly type: 'step_distant_patrols_result';
  readonly requestId: number;
  /** Packed stride-2 Float32Array: [x, z] */
  readonly positions: Float32Array;
}

export type WorkerInboundMessage = ChunkScatterRequest | DistantPatrolRequest;
export type WorkerOutboundMessage = ChunkScatterResult | DistantPatrolResult;

function mulberry32(seed: number): () => number {
  let a = seed >>> 0;
  return () => {
    a |= 0;
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

export function computeChunkScatterSync(
  req: Omit<ChunkScatterRequest, 'type' | 'requestId'>,
): Float32Array {
  const count = Math.max(0, Math.min(240, Math.floor(req.density)));
  const data = new Float32Array(count * 6);
  const hashSeed =
    (req.seed ^ Math.imul(req.cx + 4096, 374761393) ^ Math.imul(req.cz + 4096, 668265263)) >>> 0;
  const rng = mulberry32(hashSeed);

  const originX = req.cx * req.chunkSize;
  const originZ = req.cz * req.chunkSize;

  for (let i = 0; i < count; i++) {
    const base = i * 6;
    data[base + 0] = originX + rng() * req.chunkSize;
    data[base + 1] = originZ + rng() * req.chunkSize;
    data[base + 2] = rng() * Math.PI * 2;
    data[base + 3] = 0.78 + rng() * 0.48;
    data[base + 4] = Math.floor(rng() * 4);
    data[base + 5] = 0.85 + rng() * 0.3;
  }

  return data;
}

export function computeDistantPatrolsSync(
  time: number,
  agents: Float32Array,
): Float32Array {
  const count = Math.floor(agents.length / 4);
  const out = new Float32Array(count * 2);
  for (let i = 0; i < count; i++) {
    const src = i * 4;
    const homeX = agents[src];
    const homeZ = agents[src + 1];
    const phase = agents[src + 2];
    const radius = agents[src + 3];
    const t = time * 0.55 + phase;
    out[i * 2] = homeX + Math.cos(t) * radius;
    out[i * 2 + 1] = homeZ + Math.sin(t * 0.78) * radius;
  }
  return out;
}

// Exécution dans le contexte Web Worker dédié uniquement
const workerScope = globalThis as unknown as {
  postMessage?: (msg: WorkerOutboundMessage, transfer?: Transferable[]) => void;
  onmessage?: ((ev: MessageEvent<WorkerInboundMessage>) => void) | null;
  document?: unknown;
};

if (typeof workerScope.document === 'undefined' && typeof workerScope.postMessage === 'function') {
  workerScope.onmessage = (ev: MessageEvent<WorkerInboundMessage>) => {
    const msg = ev.data;
    if (!msg) return;
    if (msg.type === 'scatter_chunk') {
      const transforms = computeChunkScatterSync(msg);
      const reply: ChunkScatterResult = {
        type: 'scatter_chunk_result',
        requestId: msg.requestId,
        cx: msg.cx,
        cz: msg.cz,
        transforms,
      };
      workerScope.postMessage?.(reply, [transforms.buffer]);
    } else if (msg.type === 'step_distant_patrols') {
      const positions = computeDistantPatrolsSync(msg.time, msg.agents);
      const reply: DistantPatrolResult = {
        type: 'step_distant_patrols_result',
        requestId: msg.requestId,
        positions,
      };
      workerScope.postMessage?.(reply, [positions.buffer]);
    }
  };
}
