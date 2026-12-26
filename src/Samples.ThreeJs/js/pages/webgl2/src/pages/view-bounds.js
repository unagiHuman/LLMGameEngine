import {g, G, clear, px, check} from '../common.js';
// A short output view has a larger underlying JavaScript ArrayBuffer. No large sizes.
clear(G);
const a=new Uint8Array(8).fill(13);
g.readPixels(0,0,1,1,g.RGBA,g.UNSIGNED_BYTE,a.subarray(2,4));
check('untouched on invalid size',[...a],Array(8).fill(13));
check('original pixel',px(),G);
