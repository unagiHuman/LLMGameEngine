// KHR_parallel_shader_compile: programs made on other threads, asked for at once, never asked for, broken, deleted before they are ready; and the
// state of a draw with parts prepared before it is known (blending, colour mask, culling, depth, stencil), at first and once an optimized pipeline took over.
import {c, g, R, G, B, K, clear, px, check, target, pre, vs, fs, draw} from '../common.js';
const ext = g.getExtension('KHR_parallel_shader_compile'); check('extension', ext?.COMPLETION_STATUS_KHR, 0x91B1);
function link(f, v = vs) {
  const p = g.createProgram(); for (const [kind, src] of [[g.VERTEX_SHADER, v], [g.FRAGMENT_SHADER, f]]) { const s = g.createShader(kind); g.shaderSource(s, pre + src); g.compileShader(s); g.attachShader(p, s); }
  g.linkProgram(p); return p;
}
const colour = (r, gr, b, more = '') => `uniform float k;out vec4 o;void main(){float s=0.;for(int i=0;i<8;i++)s+=sin(float(i)*${r}.37+gl_FragCoord.x*k);${more}o=vec4(${r}.,${gr}.,${b}.,1.)+s*k;}`;
clear(K); g.useProgram(link(fs)); draw(); check('never asked', px(), G);
const many = Array.from({length: 24}, (_, i) => link(colour(i % 2, 1 - i % 2, 0, `s+=${i}.;`)));
const broken = link('out vec4 o;void main(){o=nothing;}'); g.deleteProgram(link(colour(1, 1, 1)));
const mid = c.height / 2, red = link(colour(1, 0, 0)), green = link(colour(0, 1, 0)), high = link(colour(0, 0, 1, `if(gl_FragCoord.y<${mid}.)discard;`)), T = target();
g.bindFramebuffer(g.FRAMEBUFFER, null);
function states(when) {
  for (const [where, f, w] of [['target', T.f, 4], ['canvas', null, c.width]]) {
    g.bindFramebuffer(g.FRAMEBUFFER, f); g.viewport(0, 0, w, f ? w : c.height); const say = (what, want, at = 1) => check(`${when} ${where} ${what}`, px(at, at), want);
    clear(K); g.useProgram(red); draw(); say('plain', R);
    g.enable(g.BLEND); g.blendFunc(g.ONE, g.ONE); g.useProgram(green); draw(); say('added', [255, 255, 0, 255]); g.disable(g.BLEND);
    g.colorMask(false, false, true, true); draw(); say('masked', [255, 255, 0, 255]); g.colorMask(true, true, true, true);
    g.enable(g.CULL_FACE); g.cullFace(g.FRONT); draw(); say('culled', [255, 255, 0, 255]); g.cullFace(g.BACK); draw(); say('faced', G); g.frontFace(g.CW); g.useProgram(red); draw(); say('turned', G); g.frontFace(g.CCW); g.disable(g.CULL_FACE);
    if (!f) {
      g.enable(g.DEPTH_TEST); g.clearDepth(0.2); g.clear(g.DEPTH_BUFFER_BIT); draw(); say('behind', G); g.depthFunc(g.GREATER); g.depthMask(false); draw(); say('greater', R); g.useProgram(green); draw(); say('not written', G); g.depthMask(true); draw(); g.useProgram(red); draw(); say('written', G); g.depthFunc(g.LESS); g.disable(g.DEPTH_TEST);
      clear(K); g.useProgram(high); draw(); check(`${when} canvas window below`, px(1, mid - 1), K); check(`${when} canvas window above`, px(1, mid), B);
    }
  }
}
states('first');
let n = 0, asked = false; const f = () => {
  n++;
  if (!asked && [...many, broken].every(p => g.getProgramParameter(p, ext.COMPLETION_STATUS_KHR))) {
    asked = true; check('all link', many.every(p => g.getProgramParameter(p, g.LINK_STATUS)), true); check('broken', [g.getProgramParameter(broken, g.LINK_STATUS), g.getProgramInfoLog(broken).includes('nothing')], [false, true]);
    g.bindFramebuffer(g.FRAMEBUFFER, null); g.viewport(0, 0, c.width, c.height);
    many.forEach((p, i) => { clear(K); g.useProgram(p); draw(); const got = px(); if (got[0] !== (i % 2) * 255 || got[1] !== (1 - i % 2) * 255) check('many ' + i, got, i % 2 ? R : G); });
    for (const p of many) g.deleteProgram(p);
  }
  if (n === 25) { check('completed', asked, true); states('later'); }
  if (n < 26) requestAnimationFrame(f);
};
requestAnimationFrame(f);
