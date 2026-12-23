// Render targets given up with gl.invalidateFramebuffer and drawn again: what is read before the call and after the next drawing
// is right in every frame, whichever memory the engine uses. The page knows each frame's colour and counts the wrong ones. Every
// line is the same in Chrome.
const gl = document.getElementById('c').getContext('webgl2');
const log = (name, value) => console.log('DISCARD ' + name + ' ' + value);
const shader = (type, text) => { const s = gl.createShader(type); gl.shaderSource(s, '#version 300 es\nprecision highp float;\n' + text); gl.compileShader(s); if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw Error(gl.getShaderInfoLog(s)); return s; };
const program = gl.createProgram();
gl.attachShader(program, shader(gl.VERTEX_SHADER, 'uniform float depth; void main() { gl_Position = vec4(vec2(gl_VertexID & 1, gl_VertexID >> 1) * 4. - 1., depth, 1); }'));
gl.attachShader(program, shader(gl.FRAGMENT_SHADER, 'uniform sampler2D a, b; uniform int mode; uniform vec4 color; out vec4 o; void main() { vec4 x = texture(a, vec2(.5)), y = texture(b, vec2(.5)); o = mode == 0 ? color : mode == 1 ? x : vec4(x.xy, y.xy); }'));
gl.linkProgram(program); gl.useProgram(program);
const at = Object.fromEntries(['depth', 'mode', 'color', 'a', 'b'].map(n => [n, gl.getUniformLocation(program, n)]));
gl.uniform1i(at.a, 0); gl.uniform1i(at.b, 1); gl.bindVertexArray(gl.createVertexArray()); gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LEQUAL);

const framebuffer = attach => { const f = gl.createFramebuffer(); gl.bindFramebuffer(gl.FRAMEBUFFER, f); attach(); return f; };
const texture = size => {
  const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, size, size);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
  return {size, t, f: framebuffer(() => gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, t, 0)), given: [gl.COLOR_ATTACHMENT0]};
};
const buffer = (samples, format, size, attachment) => {
  const r = gl.createRenderbuffer(); gl.bindRenderbuffer(gl.RENDERBUFFER, r); gl.renderbufferStorageMultisample(gl.RENDERBUFFER, samples, format, size, size);
  gl.framebufferRenderbuffer(gl.FRAMEBUFFER, attachment, gl.RENDERBUFFER, r);
};
const samples = (size, format = gl.DEPTH_COMPONENT24, attachment = gl.DEPTH_ATTACHMENT) => ({size, given: [gl.COLOR_ATTACHMENT0, attachment],
  f: framebuffer(() => { buffer(4, gl.RGBA8, size, gl.COLOR_ATTACHMENT0); buffer(4, format, size, attachment); })});
const give = target => { gl.bindFramebuffer(gl.READ_FRAMEBUFFER, target.f); gl.invalidateFramebuffer(gl.READ_FRAMEBUFFER, target.given); };
const into = target => { gl.bindFramebuffer(gl.FRAMEBUFFER, target.f); gl.viewport(0, 0, target.size, target.size); };
const draw = (mode, depth, color) => { gl.uniform1i(at.mode, mode); gl.uniform1f(at.depth, depth); if (color) read({t: null}); if (color) gl.uniform4f(at.color, ...color.map(v => v / 255)); gl.drawArrays(gl.TRIANGLES, 0, 3); };
const read = (a, b) => { gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, b && b.t); gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, a.t); };

// A multisampled scene with a depth buffer: a near triangle, then one behind it, over a clear.
const scene = (target, result, color) => {
  into(target); gl.clearColor(1, 0, 1, 1); gl.clearDepth(1); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
  draw(0, .2, color); draw(0, .7, [9, 9, 9, 9]);
  gl.bindFramebuffer(gl.READ_FRAMEBUFFER, target.f); gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, result.f);
  gl.blitFramebuffer(0, 0, target.size, target.size, 0, 0, target.size, target.size, gl.COLOR_BUFFER_BIT, gl.NEAREST);
  give(target);
};
const pass = (target, a, b) => { into(target); gl.disable(gl.DEPTH_TEST); read(a, b); draw(b ? 2 : 1, 0); gl.enable(gl.DEPTH_TEST); };
const near = (p, q) => p.every((v, k) => Math.abs(v - q[k]) <= 1);
const pixel = target => { gl.bindFramebuffer(gl.FRAMEBUFFER, target.f); const p = new Uint8Array(4); gl.readPixels(target.size >> 1, target.size >> 1, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, p); return [...p]; };

const mirror = samples(512), view = samples(512), wide = samples(300, gl.DEPTH24_STENCIL8, gl.DEPTH_STENCIL_ATTACHMENT);
const mirrored = texture(512), viewed = texture(512), widened = texture(300), half = texture(256), quarter = texture(128), again = texture(256), out = texture(4);
const early = [512, 480, 500].map(texture); // drawn before anything larger: at first they get memory of their own
const rare = texture(200), late = texture(400), past = [texture(333), texture(333)];
const color = (frame, k) => [frame * 7 + k * 31 & 255, frame * 3 + k * 57 & 255, frame + k * 13 & 255, 255];
const wrong = {}; let frame = 0, rareColor, history;
function check(phase, got, want) { wrong[phase] ??= 0; if (!near(got, want)) { if (!wrong[phase]++) console.log('first wrong: ' + phase + ' frame ' + frame + ' got ' + got + ' want ' + want); } }

function step() {
  frame++;
  // 1..70 the same passes every frame; ..110 with a history of two targets in turn; ..150 with a pass left out every 7th
  // frame; ..220 with a target that is read, and given up, in the next frame; ..240 with a texture deleted right after the draw that
  // reads it, before that drawing is resolved into a target that was given up.
  const phase = frame <= 70 ? 'the same frame' : frame <= 110 ? 'a history' : frame <= 150 ? 'a pass left out' : frame <= 220 ? 'kept into the next frame' : 'deleted after a draw';
  const a = color(frame, 1), b = color(frame, 2), c = color(frame, 3);
  if (frame % 10 === 1) { into(rare); draw(0, 0, rareColor = color(frame, 4)); } // drawn every 10th frame, never given up
  if (frame > 151) { pass(out, late); check(phase, pixel(out), color(frame - 1, 5)); give(late); }
  early.forEach((t, k) => { into(t); draw(0, 0, color(frame, 7 + k)); });
  early.forEach((t, k) => { pass(out, t); check(phase, pixel(out), color(frame, 7 + k)); }); early.forEach(give);
  scene(mirror, mirrored, a);
  scene(view, viewed, b);
  const all = phase !== 'a pass left out' || frame % 7;
  if (all) { scene(wide, widened, c); pass(out, widened); check(phase, pixel(out), c); give(widened); }
  pass(half, mirrored, viewed); give(mirrored); give(viewed);
  pass(quarter, half); give(half);
  pass(again, quarter); give(quarter);
  pass(out, again, rare); check(phase, pixel(out), [a[0], a[1], rareColor[0], rareColor[1]]); give(again);
  if (phase === 'a history') {
    const now = past[frame & 1], then = past[1 - (frame & 1)];
    if (!history) { into(now); draw(0, 0, history = color(frame, 6)); } else { pass(now, then); give(then); }
    pass(out, now); check(phase, pixel(out), history);
  }
  if (frame > 150) { into(late); draw(0, 0, color(frame, 5)); }
  if (frame > 220) {
    // New targets every frame, of one size: the second takes the memory the first one leaves.
    const result = texture(512), brief = texture(512); into(result); draw(0, 0, b); give(result); into(brief); draw(0, 0, a); give(brief); into(brief); draw(0, 0, c);
    into(view); gl.clear(gl.DEPTH_BUFFER_BIT); read(brief); draw(1, .2);
    gl.deleteFramebuffer(brief.f); gl.deleteTexture(brief.t);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, view.f); gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, result.f);
    gl.blitFramebuffer(0, 0, 512, 512, 0, 0, 512, 512, gl.COLOR_BUFFER_BIT, gl.NEAREST);
    give(view); check(phase, pixel(result), c); gl.deleteFramebuffer(result.f); gl.deleteTexture(result.t);
  }
  gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.clearColor(0, .3, .6, 1); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
  gl.invalidateFramebuffer(gl.FRAMEBUFFER, [gl.DEPTH, gl.STENCIL]);
  if (frame < 240) return requestAnimationFrame(step);
  for (const [name, n] of Object.entries(wrong)) log(name + ', wrong ones', n);
  log('error', gl.getError()); globalThis.__discardDone = true;
  requestAnimationFrame(function idle() { gl.clear(gl.COLOR_BUFFER_BIT); requestAnimationFrame(idle); });
}
requestAnimationFrame(step);
