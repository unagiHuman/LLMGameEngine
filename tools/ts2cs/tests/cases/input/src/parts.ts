import {LIMIT} from './limits.ts';
export {LIMIT};
export {SPEED} from './limits.ts';
export class Mover { x = 0; move(by: number, to: number): void { this.x = Math.min(this.x + by, to); } }
