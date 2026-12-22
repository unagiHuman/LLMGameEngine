// Uniform blocks, buffer copies and clearBuffer* read back and printed (Chrome and the engine must print the same lines), then
// ENGINE_compute, which only the engine has: its lines say "ok" when the values are the expected ones.
const canvas = document.createElement('canvas'); canvas.width = canvas.height = 8; document.body.appendChild(canvas);
const gl = canvas.getContext('webgl2'), px = new Uint8Array(4), say = s => console.log(s);
const program = (...stages) => { const p = gl.createProgram(); for (const [t, s] of stages) { const o = gl.createShader(t); gl.shaderSource(o, s); gl.compileShader(o); gl.attachShader(p, o); } gl.linkProgram(p); if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw Error(gl.getProgramInfoLog(p)); return p; };
const V = '#version 300 es\nvoid main(){ gl_Position = vec4(vec2(gl_VertexID & 1, gl_VertexID >> 1) * 4.0 - 1.0, 0.0, 1.0); }';
const F = '#version 300 es\nprecision highp float; layout(std140) uniform A { vec4 a; mat4 m; }; layout(std140) uniform B { vec4 b[2]; }; out vec4 o; void main(){ o = a + m[3] + b[1]; }';
const tex = gl.createTexture(), fb = gl.createFramebuffer(); gl.bindTexture(gl.TEXTURE_2D, tex); gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, 8, 8); gl.bindFramebuffer(gl.FRAMEBUFFER, fb); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, tex, 0); gl.viewport(0, 0, 8, 8);
const read = () => { gl.readPixels(2, 2, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, px); return [...px].join(); };
const test = (name, f) => { try { say(name + ': ' + f()); } catch (e) { say(name + ': THROW ' + e.message); } };
const p = program([gl.VERTEX_SHADER, V], [gl.FRAGMENT_SHADER, F]), ua = gl.createBuffer(), ub = gl.createBuffer(), ia = gl.getUniformBlockIndex(p, 'A'), ib = gl.getUniformBlockIndex(p, 'B');
const block = (r, g) => { const d = new Float32Array(20); d[0] = r; d[17] = g; return d; }, draw = () => { gl.useProgram(p); gl.drawArrays(gl.TRIANGLES, 0, 3); return read(); };
test('sizes', () => [gl.getActiveUniformBlockParameter(p, ia, gl.UNIFORM_BLOCK_DATA_SIZE), gl.getActiveUniformBlockParameter(p, ib, gl.UNIFORM_BLOCK_DATA_SIZE), gl.getUniformBlockIndex(p, 'none') === gl.INVALID_INDEX].join());
gl.uniformBlockBinding(p, ia, 3); gl.uniformBlockBinding(p, ib, 5);
test('two blocks', () => { gl.bindBuffer(gl.UNIFORM_BUFFER, ua); gl.bufferData(gl.UNIFORM_BUFFER, block(0.2, 0.4), gl.DYNAMIC_DRAW); gl.bindBufferBase(gl.UNIFORM_BUFFER, 3, ua); gl.bindBuffer(gl.UNIFORM_BUFFER, ub); gl.bufferData(gl.UNIFORM_BUFFER, new Float32Array([0, 0, 0, 0, 0, 0, 0.6, 1]), gl.DYNAMIC_DRAW); gl.bindBufferBase(gl.UNIFORM_BUFFER, 5, ub); return draw(); });
test('sub data', () => { gl.bindBuffer(gl.UNIFORM_BUFFER, ua); gl.bufferSubData(gl.UNIFORM_BUFFER, 0, new Float32Array([0.8])); return draw(); });
test('range', () => { const at = 1024, d = new Float32Array(at / 4 + 20); d.set(block(0.4, 0.2), at / 4); gl.bufferData(gl.UNIFORM_BUFFER, d, gl.DYNAMIC_DRAW); gl.bindBufferRange(gl.UNIFORM_BUFFER, 3, ua, at, 80); return draw(); });
test('grown past 64 KiB', () => { const d = new Float32Array(20000); d.set(block(1, 0.6)); gl.bufferData(gl.UNIFORM_BUFFER, d, gl.DYNAMIC_DRAW); gl.bindBufferBase(gl.UNIFORM_BUFFER, 3, ua); return draw(); });
test('small again', () => { gl.bufferData(gl.UNIFORM_BUFFER, block(0.6, 0.8), gl.DYNAMIC_DRAW); return draw(); });
test('copy and read back', () => { const a = gl.createBuffer(), b = gl.createBuffer(), out = new Float32Array(4); gl.bindBuffer(gl.COPY_READ_BUFFER, a); gl.bufferData(gl.COPY_READ_BUFFER, new Float32Array([1, 2, 3, 4]), gl.STATIC_DRAW); gl.bindBuffer(gl.COPY_WRITE_BUFFER, b); gl.bufferData(gl.COPY_WRITE_BUFFER, 16, gl.STATIC_DRAW); gl.copyBufferSubData(gl.COPY_READ_BUFFER, gl.COPY_WRITE_BUFFER, 4, 8, 8); gl.getBufferSubData(gl.COPY_WRITE_BUFFER, 0, out); return [...out].join(); });
test('clearBufferfv', () => { gl.clearBufferfv(gl.COLOR, 0, [0.2, 0.4, 0.6, 0.8]); return read(); });

const cs = gl.getExtension('ENGINE_compute');
if (cs) {
  const kernel = src => program([cs.COMPUTE_SHADER, '#version 310 es\nlayout(local_size_x = 64) in;\n' + src]), S = cs.SHADER_STORAGE_BUFFER;
  const buffer = (at, data) => { const b = gl.createBuffer(); gl.bindBuffer(S, b); gl.bufferData(S, data, gl.DYNAMIC_COPY); gl.bindBufferBase(S, at, b); return b; };
  const back = (b, out) => { gl.bindBuffer(S, b); gl.getBufferSubData(S, 0, out); return out; }, N = 4096;
  test('compute in order', () => { const b = buffer(0, new Float32Array(N).map((_, i) => i)), k = kernel('uniform float gain; layout(std430, binding = 0) buffer D { float d[]; }; void main(){ uint i = gl_GlobalInvocationID.x; d[i] = d[i] * gain + 1.0; }'); gl.useProgram(k); const u = gl.getUniformLocation(k, 'gain'); gl.uniform1f(u, 2); cs.dispatchCompute(N / 64, 1, 1); gl.uniform1f(u, 3); cs.dispatchCompute(N / 64, 1, 1); return back(b, new Float32Array(N)).every((v, i) => v === (i * 2 + 1) * 3 + 1) ? 'ok' : 'WRONG'; });
  test('compute atomic and block', () => { const b = buffer(1, new Int32Array(4)), g = gl.createBuffer(); gl.bindBuffer(gl.UNIFORM_BUFFER, g); gl.bufferData(gl.UNIFORM_BUFFER, new Int32Array([5, 0, 0, 0]), gl.DYNAMIC_DRAW); gl.bindBufferBase(gl.UNIFORM_BUFFER, 7, g); const k = kernel('layout(std140) uniform G { int add; }; layout(std430, binding = 1) buffer C { int c[4]; }; void main(){ atomicAdd(c[gl_GlobalInvocationID.x % 4u], add); }'); gl.uniformBlockBinding(k, gl.getUniformBlockIndex(k, 'G'), 7); gl.useProgram(k); cs.dispatchCompute(N / 64, 1, 1); return back(b, new Int32Array(4)).every(v => v === N / 4 * 5) ? 'ok' : 'WRONG'; });
  test('compute then draw', () => { const b = buffer(2, new Float32Array(64 * 4)), k = kernel('layout(std430, binding = 2) buffer P { vec4 v[]; }; void main(){ uint i = gl_GlobalInvocationID.x; v[i] = vec4(vec2(float(i & 1u), float(i >> 1)) * 4.0 - 1.0, 0.0, 1.0); }'); gl.useProgram(k); cs.dispatchCompute(1, 1, 1); const d = program([gl.VERTEX_SHADER, '#version 300 es\nlayout(location=0) in vec4 q; void main(){ gl_Position = q; }'], [gl.FRAGMENT_SHADER, '#version 300 es\nprecision highp float; out vec4 o; void main(){ o = vec4(0.4, 0.6, 0.8, 1.0); }']); gl.clearBufferfv(gl.COLOR, 0, [0, 0, 0, 0]); gl.useProgram(d); gl.bindBuffer(gl.ARRAY_BUFFER, b); gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 4, gl.FLOAT, false, 16, 0); gl.drawArrays(gl.TRIANGLES, 0, 3); return read() === '102,153,204,255' ? 'ok' : 'WRONG'; });
  test('compute compile error', () => { try { kernel('void main(){ nope(); }'); return 'WRONG'; } catch (e) { return /nope/.test(e.message) ? 'ok' : e.message; } });
  test('binding out of range', () => { try { gl.bindBufferBase(S, 16, null); return 'WRONG'; } catch (e) { return e.message.startsWith('WEBGL2_BUFFER_BINDING_POINT') ? 'ok' : e.message; } });
}
window.ready = true;
