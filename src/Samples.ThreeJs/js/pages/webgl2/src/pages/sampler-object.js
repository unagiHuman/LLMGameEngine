import {g, G, check, px, program, draw} from '../common.js';
const t = g.createTexture(); g.bindTexture(g.TEXTURE_2D, t); g.texImage2D(g.TEXTURE_2D, 0, g.RGBA8, 2, 1, 0, g.RGBA, g.UNSIGNED_BYTE, new Uint8Array([255, 0, 0, 255, 0, 255, 0, 255]));
for (const p of [g.TEXTURE_MIN_FILTER, g.TEXTURE_MAG_FILTER]) g.texParameteri(g.TEXTURE_2D, p, g.NEAREST); g.texParameteri(g.TEXTURE_2D, g.TEXTURE_WRAP_S, g.REPEAT);
program('uniform sampler2D u;out vec4 o;void main(){o=texture(u,vec2(1.25,.5));}');
draw(); check('the texture repeats', px(), [255, 0, 0, 255]);
const s = g.createSampler(); g.samplerParameteri(s, g.TEXTURE_WRAP_S, g.CLAMP_TO_EDGE); g.samplerParameteri(s, g.TEXTURE_MIN_FILTER, g.NEAREST); g.samplerParameteri(s, g.TEXTURE_MAG_FILTER, g.NEAREST); g.bindSampler(0, s);
draw(); check('the sampler clamps', px(), G);
g.samplerParameteri(s, g.TEXTURE_MIN_FILTER, g.NEAREST_MIPMAP_NEAREST); draw(); check('its filter asks for mips the texture lacks', px(), [0, 0, 0, 255]);
g.deleteSampler(s); draw(); check('deleted: the texture again', px(), [255, 0, 0, 255]);
