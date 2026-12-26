import {g, G, clear, check, target} from '../common.js';
target(2,2);clear(G);
// Only check the texel that lies inside the attachment. Leave the other texel unconstrained.
const a=new Uint8Array(8).fill(31);
g.readPixels(-1,0,2,1,g.RGBA,g.UNSIGNED_BYTE,a);
check('in-bounds column',[...a.slice(4)],G);
