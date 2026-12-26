import {g, R, G, clear, px, check, target} from '../common.js';
target();clear(R);
g.colorMask(false,true,false,false);
clear(G);check('clear',px(),[255,255,0,255]);
g.colorMask(true,true,true,true);clear(R);
g.colorMask(false,true,false,false);
g.clearBufferfv(g.COLOR,0,new Float32Array([0,1,0,1]));
check('clearBufferfv',px(),[255,255,0,255]);
