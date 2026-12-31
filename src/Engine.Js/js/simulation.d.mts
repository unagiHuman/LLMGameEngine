export interface FrameStatus {
  id: number
  fresh: boolean
  ready: boolean
  due: boolean
  ageMs: number
  phase: number
}

export interface Simulation<Boot, Input> {
  start(value: Boot, transfer?: Transferable[]): Promise<void>
  begin(time: number): FrameStatus
  submit(value: Input, transfer?: Transferable[]): boolean
  stop(reason?: Error): void
}

export function createSimulation<Boot, Input, Output>(worker: Worker, options: {
  hz?: number
  timeoutMs?: number
  toleranceMs?: number
  apply(value: Output, id: number, sampleTime?: number, commitTime?: number): void
}): Simulation<Boot, Input>

export class TransferArena {
  constructor(recycled?: ArrayBuffer, blockSize?: number)
  readonly buffers: ArrayBuffer[]
  readonly bytes: number
  copy<T extends Float32Array | Int32Array | Uint32Array | Uint8Array | Int16Array>(view: T): T
  reusable(limit?: number): ArrayBuffer | undefined
}
