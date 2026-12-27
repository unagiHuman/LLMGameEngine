import type {Vector3} from 'three';

/** The ground everybody stands on: a square around the origin, y = 0. */
export interface World {
  /** Metres from the middle to an edge. */
  readonly half: number;
  /** Moves the place back onto the ground when it is outside; `radius` stays inside too. Returns the same Vector3. */
  keepInside(place: Vector3, radius: number): Vector3;
}
