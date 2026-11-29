import {
  computeChunkScatterSync,
  computeDistantPatrolsSync,
  type ChunkScatterRequest,
  type DistantPatrolRequest,
  type WorkerOutboundMessage,
} from '../workers/worldSimulationWorker';

// ============================================================================
// WorkerBridge — Pont asynchrone vers worldSimulationWorker (fallback sync en Node/Vitest)
// ============================================================================

export class WorldWorkerBridge {
  private worker: Worker | null = null;
  private nextRequestId = 1;
  private readonly pendingScatter = new Map<number, (transforms: Float32Array) => void>();
  private readonly pendingPatrol = new Map<number, (positions: Float32Array) => void>();

  constructor() {
    if (typeof Worker !== 'undefined' && typeof window !== 'undefined') {
      try {
        this.worker = new Worker(
          new URL('../workers/worldSimulationWorker.ts', import.meta.url),
          { type: 'module' },
        );
        this.worker.onmessage = (ev: MessageEvent<WorkerOutboundMessage>) => {
          const data = ev.data;
          if (!data) return;
          if (data.type === 'scatter_chunk_result') {
            const resolver = this.pendingScatter.get(data.requestId);
            if (resolver) {
              this.pendingScatter.delete(data.requestId);
              resolver(data.transforms);
            }
          } else if (data.type === 'step_distant_patrols_result') {
            const resolver = this.pendingPatrol.get(data.requestId);
            if (resolver) {
              this.pendingPatrol.delete(data.requestId);
              resolver(data.positions);
            }
          }
        };
        this.worker.onerror = () => {
          this.fallbackAndDisableWorker();
        };
      } catch {
        this.worker = null;
      }
    }
  }

  public get isThreaded(): boolean {
    return this.worker !== null;
  }

  public requestChunkScatter(
    cx: number,
    cz: number,
    chunkSize: number,
    density: number,
    seed: number,
    biomeTag: string,
  ): Promise<Float32Array> {
    if (!this.worker) {
      return Promise.resolve(
        computeChunkScatterSync({ cx, cz, chunkSize, density, seed, biomeTag }),
      );
    }

    const requestId = this.nextRequestId++;
    return new Promise<Float32Array>((resolve) => {
      this.pendingScatter.set(requestId, resolve);
      const msg: ChunkScatterRequest = {
        type: 'scatter_chunk',
        requestId,
        cx,
        cz,
        chunkSize,
        density,
        seed,
        biomeTag,
      };
      this.worker?.postMessage(msg);
    });
  }

  public requestDistantPatrols(
    dt: number,
    time: number,
    agents: Float32Array,
  ): Promise<Float32Array> {
    if (!this.worker) {
      return Promise.resolve(computeDistantPatrolsSync(time, agents));
    }

    const requestId = this.nextRequestId++;
    const copy = new Float32Array(agents);
    return new Promise<Float32Array>((resolve) => {
      this.pendingPatrol.set(requestId, resolve);
      const msg: DistantPatrolRequest = {
        type: 'step_distant_patrols',
        requestId,
        dt,
        time,
        agents: copy,
      };
      this.worker?.postMessage(msg, [copy.buffer]);
    });
  }

  private fallbackAndDisableWorker(): void {
    if (this.worker) {
      this.worker.terminate();
      this.worker = null;
    }
    for (const resolve of this.pendingScatter.values()) {
      resolve(new Float32Array(0));
    }
    for (const resolve of this.pendingPatrol.values()) {
      resolve(new Float32Array(0));
    }
    this.pendingScatter.clear();
    this.pendingPatrol.clear();
  }

  public dispose(): void {
    this.fallbackAndDisableWorker();
  }
}
