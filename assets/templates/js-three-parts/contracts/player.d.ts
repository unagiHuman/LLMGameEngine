import type {Vector3} from 'three';

/** The one the hand moves. Loses a life for each `hit` ({from: Vector3}), and cannot be hit again for one second. */
export interface Player {
  /** Where it stands. Read it; do not write to it. */
  readonly position: Vector3;
  /** From 3 down to 0; 0 is the end of the round. */
  readonly lives: number;
}
