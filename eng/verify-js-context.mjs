import test from 'node:test';
import assert from 'node:assert/strict';
import {environment} from '../src/Engine.Js/js/gl.js';
test('fixed context attributes are diagnosed', () => {
  const warn=console.warn;
  try {
    for(const name of ['depth','premultipliedAlpha']){
      let text=''; console.warn=m=>text+=m;
      const gl=environment({canvas:{},host:{},ring:new ArrayBuffer(4096),partWords:1024,info:{params:{}},width:1,height:1}).context({[name]:false});
      assert(!gl.getContextAttributes()[name] || text.includes(name), name);
    }
  } finally { console.warn=warn; }
});
