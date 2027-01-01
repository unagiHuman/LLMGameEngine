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

/** Self-contained function without imported or captured bindings. Time is in ms, zero at boot. */
export type PhysicsStep<State> = (input: Float32Array, id: number, time: number, state: Partial<State>) => Float32Array

export function createPhysicsSimulation<State extends object = Record<string, unknown>>(step: PhysicsStep<State>, options: {
  hz?: number
  timeoutMs?: number
  toleranceMs?: number
  apply(value: Float32Array, id: number, sampleTime?: number, commitTime?: number): void
}): {
  start(value: Float32Array): Promise<void>
  begin(time: number): FrameStatus
  submit(value: Float32Array): boolean
  stop(reason?: Error): void
}
