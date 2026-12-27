// The player for the tests of other parts: it walks around the middle and has three lives.
import {Vector3} from 'three';

export function create() {
  const position = new Vector3(2, 0.4, 0);
  let time = 0;
  return {
    position,
    lives: 3,
    update(seconds) { time += seconds; position.set(2 * Math.cos(time), 0.4, 2 * Math.sin(time)); },
  };
}
