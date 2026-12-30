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
test('focus loss clears modifiers', () => {
  let shift;
  pg.canvases()[0].addEventListener('pointerdown', e => shift=e.shiftKey);
  pg.dispatch('keydown','document','{"key":"Shift","code":"ShiftLeft"}');
  pg.focus(false); pg.focus(true); pg.dispatch('pointerdown','canvas','{"button":0,"buttons":1,"clientX":2,"clientY":2}');
  assert.equal(shift,false);
});
