import {g, G, px, check, target, R, B, K} from '../common.js';
// WebGLRenderer.copyTextureToTexture, Box2 (1,1)..(2,2), DataTexture not previously uploaded.
target(1,1);
g.pixelStorei(g.UNPACK_ALIGNMENT,1);
g.pixelStorei(g.UNPACK_ROW_LENGTH,2);
g.pixelStorei(g.UNPACK_IMAGE_HEIGHT,2);
g.pixelStorei(g.UNPACK_SKIP_PIXELS,1);
g.pixelStorei(g.UNPACK_SKIP_ROWS,1);
const src=new Uint8Array([...R,...B,...K,...G]);
g.texSubImage2D(g.TEXTURE_2D,0,0,0,1,1,g.RGBA,g.UNSIGNED_BYTE,src);
check('green from (1,1)',px(),G);
check('saved state',[g.UNPACK_ROW_LENGTH,g.UNPACK_IMAGE_HEIGHT,g.UNPACK_SKIP_PIXELS,g.UNPACK_SKIP_ROWS].map(k=>g.getParameter(k)),[2,2,1,1]);
