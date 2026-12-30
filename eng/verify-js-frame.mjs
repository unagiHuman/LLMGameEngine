import test from 'node:test';
import assert from 'node:assert/strict';
import {page} from '../src/Engine.Js/js/page.js';
const pg = page({html:'<canvas></canvas>',url:'http://localhost/',width:100,height:100});
test('a callback can cancel a later callback in this frame', () => {
  const times = [];
  requestAnimationFrame(() => cancelAnimationFrame(id));
  const id = requestAnimationFrame(t => times.push(t));
  pg.runAnimationFrame(0); requestAnimationFrame(t => times.push(t)); pg.runAnimationFrame(1);
  assert.deepEqual(times,[1]);
});
