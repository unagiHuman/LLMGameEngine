// What a page can see of the backend's memory reductions: small buffers share blocks, a render target texture starts with
// one level, a decoded <img> is dropped after its upload. Every line is the same in Chrome.
const gl = document.getElementById('c').getContext('webgl2');
const log = (name, value) => console.log('MEMORY ' + name + ' ' + value);
const shader = (type, text) => { const s = gl.createShader(type); gl.shaderSource(s, '#version 300 es\nprecision highp float;\n' + text); gl.compileShader(s); if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw Error(gl.getShaderInfoLog(s)); return s; };
const program = gl.createProgram();
gl.attachShader(program, shader(gl.VERTEX_SHADER, 'void main() { gl_Position = vec4(vec2(gl_VertexID & 1, gl_VertexID >> 1) * 4. - 1., 0, 1); }'));
gl.attachShader(program, shader(gl.FRAGMENT_SHADER, 'uniform sampler2D map; uniform float level; uniform int mode; uniform vec4 color; out vec4 o; void main() { o = mode == 0 ? color : mode == 1 ? textureLod(map, vec2(.5), level) : texture(map, gl_FragCoord.xy / 4.); }'));
gl.linkProgram(program); gl.useProgram(program);
const at = Object.fromEntries(['level', 'mode', 'color'].map(n => [n, gl.getUniformLocation(program, n)]));
const vao = gl.createVertexArray(); gl.bindVertexArray(vao);
const out = gl.createFramebuffer(), outTexture = gl.createTexture();
gl.bindTexture(gl.TEXTURE_2D, outTexture); gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, 4, 4);
gl.bindFramebuffer(gl.FRAMEBUFFER, out); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, outTexture, 0);
const fill = (texture, level, size, rgba) => {
  const f = gl.createFramebuffer(); gl.bindFramebuffer(gl.FRAMEBUFFER, f);
  gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, texture, level);
  gl.viewport(0, 0, size, size); gl.clearColor(...rgba); gl.clear(gl.COLOR_BUFFER_BIT); gl.deleteFramebuffer(f);
};
const sample = (texture, level) => {
  gl.bindFramebuffer(gl.FRAMEBUFFER, out); gl.viewport(0, 0, 4, 4); gl.bindTexture(gl.TEXTURE_2D, texture);
  gl.uniform1i(at.mode, 1); gl.uniform1f(at.level, level); gl.drawArrays(gl.TRIANGLES, 0, 3);
  const p = new Uint8Array(4); gl.readPixels(1, 1, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, p); return p.join(',');
};
const empty = (size, filter = gl.NEAREST_MIPMAP_NEAREST) => {
  const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t);
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, size, size, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, filter); return t;
};
const sum = (buffer, bytes) => { gl.bindBuffer(gl.COPY_READ_BUFFER, buffer); const p = new Uint8Array(bytes); gl.getBufferSubData(gl.COPY_READ_BUFFER, 0, p); return p.reduce((a, b) => a + b, 0); };
let frame = 0, old = [];
const sizes = Array.from({length: 600}, (_, i) => 16 + i * 37 % 9000);
function step() {
  frame++;
  if (frame === 1) { // 600 buffers full of 255, half of them dropped
    for (const n of sizes) { const b = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, b); gl.bufferData(gl.ARRAY_BUFFER, new Uint8Array(n).fill(255), gl.STATIC_DRAW); old.push(b); }
    old.forEach((b, i) => { if (i & 1) gl.deleteBuffer(b); });
  }
  if (frame === 6) { // the GPU is done with them: their places are used again
    const made = sizes.map(n => { const b = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, b); gl.bufferData(gl.ARRAY_BUFFER, n, gl.STATIC_DRAW); return b; });
    log('bufferData(size) after reuse, sum of the bytes', made.reduce((a, b, i) => a + sum(b, sizes[i]), 0));
    log('buffers kept, wrong ones', old.filter((b, i) => !(i & 1) && sum(b, sizes[i]) !== sizes[i] * 255).length);
    const part = made[3]; gl.bindBuffer(gl.ARRAY_BUFFER, part); gl.bufferSubData(gl.ARRAY_BUFFER, 8, new Uint8Array([1, 2, 3, 4]));
    log('bufferSubData into zeros', sum(part, sizes[3]));
    const odd = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, odd); gl.bufferData(gl.ARRAY_BUFFER, new Uint8Array([9, 8, 7]), gl.STATIC_DRAW); log('3 bytes', sum(odd, 3));
  }
  if (frame === 7) {
    let t = empty(64); fill(t, 0, 64, [1, 0, 0, 1]);
    log('mipmap filter, one level defined', sample(t, 0));
    gl.bindTexture(gl.TEXTURE_2D, t); gl.generateMipmap(gl.TEXTURE_2D);
    log('generateMipmap', [0, 3, 6].map(l => sample(t, l)).join(' '));
    t = empty(64, gl.NEAREST); fill(t, 0, 64, [0, 1, 0, 1]); log('nearest, one level', sample(t, 0));
    t = empty(8);
    for (let l = 1, n = 4; n >= 1; l++, n >>= 1) gl.texImage2D(gl.TEXTURE_2D, l, gl.RGBA8, n, n, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    fill(t, 0, 8, [1, 0, 0, 1]); fill(t, 1, 4, [0, 1, 0, 1]); fill(t, 2, 2, [0, 0, 1, 1]); fill(t, 3, 1, [1, 1, 1, 1]);
    log('levels drawn one by one', [0, 1, 2, 3].map(l => sample(t, l)).join(' '));
    const f = gl.createFramebuffer(), c = gl.createTexture(); gl.bindTexture(gl.TEXTURE_CUBE_MAP, c);
    for (let k = 0; k < 6; k++) gl.texImage2D(gl.TEXTURE_CUBE_MAP_POSITIVE_X + k, 0, gl.RGBA8, 16, 16, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    gl.bindFramebuffer(gl.FRAMEBUFFER, f);
    for (let k = 0; k < 6; k++) { gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_CUBE_MAP_POSITIVE_X + k, c, 0); gl.clearColor(k / 5, 0, 0, 1); gl.clear(gl.COLOR_BUFFER_BIT); }
    gl.generateMipmap(gl.TEXTURE_CUBE_MAP);
    log('cube faces, level 2', Array.from({length: 6}, (_, k) => { gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_CUBE_MAP_POSITIVE_X + k, c, 2); const p = new Uint8Array(4); gl.readPixels(1, 1, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, p); return p[0]; }).join(','));
  }
  if (frame === 8) image().catch(e => log('error', e)).finally(() => log('done', gl.getError()));
  gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.clearColor(0, .3, .6, 1); gl.clear(gl.COLOR_BUFFER_BIT);
  requestAnimationFrame(step);
}
// 512x512: orange above, blue below
const PICTURE = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAgAAAAIACAIAAAB7GkOtAAAFo0lEQVR42u3XQREAIAwDQYoSpFQKUnBeBPBAQHcl5HOTqDMAaGiaAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAOAnVm4rAHgAAAgAAAIAgAAAIAAACAAAAgCAAAAgAAAIAAACAIAAACAAAAgAAAIAgAAAIAAACAAAAgCAAAAgAAAIAAACACAAAAgAAAIAgAAAIAAACAAAAgCAAAAgAAAIAAACAIAAACAAAAgAAAIAgAAAIAAACAAAAgCAAAAgAAAIAAACACAAAAgAAAIAgAAAIAAACAAAAgCAAAAgAAAIAAACAIAAACAAAAgAAAIAgAAAIAAACAAAAgCAAAAgAAAIAAACAIAAAAgAAAIAgAAAIAAACAAAAgCAAAAgAAAIAAACAIAAACAAAAgAAAIAgAAAIAAACAAAAgCAAAAgAAAIAAACAIAAAAgAAAIAgAAAIAAACAAAAgCAAAAgAAAIAAACAIAAACAAAAgAAAIAgAAAIAAACAAAAgCAAAAgAAAIAAACAIAAAAiACQAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAAQAAAEAAABAEAAABAAAAQAAAEAQAAAEAAABAAAAQBAAAB4XXT9Bj4MGUElAAAAAElFTkSuQmCC';
async function image() {
  const canvas = document.createElement('canvas'); canvas.width = canvas.height = 512;
  const g = canvas.getContext('2d');
  const img = new Image(); img.src = PICTURE; await img.decode();
  const row = [];
  await new Promise(done => requestAnimationFrame(() => {
    for (let k = 0; k < 3; k++) {
      const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, k === 1);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, img);
      const f = gl.createFramebuffer(); gl.bindFramebuffer(gl.FRAMEBUFFER, f); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, t, 0);
      const p = new Uint8Array(4); gl.readPixels(5, 5, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, p); row.push(p.join(','));
    }
    done();
  }));
  await img.decode();
  log('one image uploaded three times', row.join(' ') + ' ' + img.naturalWidth + 'x' + img.naturalHeight);
  g.drawImage(img, 0, 0); log('and drawn on a 2D canvas', Array.from(g.getImageData(5, 5, 1, 1).data).join(','));
}
requestAnimationFrame(step);
