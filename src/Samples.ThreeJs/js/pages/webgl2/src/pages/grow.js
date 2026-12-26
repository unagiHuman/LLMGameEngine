import {g, G, clear, px, check} from '../common.js';
// Positive control for the staging ring growth path. No actual device failure is requested.
// cpu-ranges.ps1 tests failure using only a fake allocation and no Vulkan calls.
const a=new Uint8Array(9*1024*1024);a.set(G);
const b=g.createBuffer();g.bindBuffer(g.ARRAY_BUFFER,b);g.bufferData(g.ARRAY_BUFFER,a,g.STATIC_DRAW);
const v=new Uint8Array(4);g.getBufferSubData(g.ARRAY_BUFFER,0,v);
check('first word after ring growth',[...v],G);
clear([...v]);check('pixel',px(),G);
