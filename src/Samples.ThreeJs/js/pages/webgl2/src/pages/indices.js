import {g, R, G, clear, px, check, program} from '../common.js';
program();g.bindBuffer(g.ELEMENT_ARRAY_BUFFER,g.createBuffer());clear(R);
g.bufferData(g.ELEMENT_ARRAY_BUFFER,new Uint8Array([0,1,2]),g.STATIC_DRAW);
g.drawElements(g.TRIANGLES,3,g.UNSIGNED_BYTE,0);check('u8',px(1,1),G);
// The restart token splits 2+1 vertices. There is no complete triangle.
// Vertex shader uses no vertex buffers. Even ID 65535 cannot index memory.
clear(R);g.bufferData(g.ELEMENT_ARRAY_BUFFER,new Uint16Array([1,2,65535,0]),g.STATIC_DRAW);
g.drawElements(g.TRIANGLE_STRIP,4,g.UNSIGNED_SHORT,0);check('restart',px(1,1),R);
