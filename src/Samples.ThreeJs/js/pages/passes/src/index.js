// Uses of a render pass that break if data moves to the wrong side of a draw (WebGl2BackendOptions.WholePasses).
// The picture depends on the frame number only; the raw WebGL part checks its own pixels and throws.
import * as THREE from 'three';
const renderer = new THREE.WebGLRenderer({antialias: false});
renderer.setPixelRatio(devicePixelRatio); renderer.autoClear = false;
renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFSoftShadowMap;
document.body.append(renderer.domElement);
const target = new THREE.WebGLRenderTarget(16, 16, {samples: 4, type: THREE.HalfFloatType, depthTexture: new THREE.DepthTexture(16, 16)});
const cube = new THREE.WebGLCubeRenderTarget(64, {generateMipmaps: true, minFilter: THREE.LinearMipmapLinearFilter}), cubeCamera = new THREE.CubeCamera(.1, 50, cube);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(50, 1, .1, 60); camera.position.set(0, 4, 11); camera.lookAt(0, 1, 0);
scene.background = new THREE.Color(0x35506a); scene.add(new THREE.HemisphereLight(0xbcd7ff, 0x40382c, 1.2));
const sun = new THREE.DirectionalLight(0xfff0d8, 3); sun.position.set(5, 9, 4); sun.castShadow = true; sun.shadow.mapSize.set(1024, 1024);
Object.assign(sun.shadow.camera, {left: -8, right: 8, top: 8, bottom: -8}); scene.add(sun);
const floor = new THREE.Mesh(new THREE.PlaneGeometry(24, 24).rotateX(-Math.PI / 2), new THREE.MeshStandardMaterial({color: 0x9a917f})); floor.receiveShadow = true; scene.add(floor);
// uploads every frame, in the middle of the pass: instances, a vertex buffer that grows, a data texture
const boxes = new THREE.InstancedMesh(new THREE.BoxGeometry(.5, .5, .5), new THREE.MeshStandardMaterial({color: 0xd9603b}), 60); boxes.castShadow = boxes.receiveShadow = true; scene.add(boxes);
const data = new Uint8Array(16 * 16 * 4), texture = new THREE.DataTexture(data, 16, 16); texture.colorSpace = THREE.SRGBColorSpace;
const panel = new THREE.Mesh(new THREE.PlaneGeometry(3, 3), new THREE.MeshStandardMaterial({map: texture, side: THREE.DoubleSide})); panel.position.set(-4, 2, 0); panel.castShadow = true; scene.add(panel);
const ball = new THREE.Mesh(new THREE.SphereGeometry(1.2, 32, 16), new THREE.MeshStandardMaterial({metalness: 1, roughness: .15, envMap: cube.texture})); ball.position.set(3.6, 1.4, 1); ball.castShadow = true; scene.add(ball);
const line = new THREE.Line(new THREE.BufferGeometry(), new THREE.LineBasicMaterial({color: 0x8dffcf})); line.frustumCulled = false; scene.add(line);
const glass = new THREE.Mesh(new THREE.SphereGeometry(.9, 24, 12), new THREE.MeshStandardMaterial({color: 0x66aaff, transparent: true, opacity: .4})); glass.position.set(0, 1.2, 3); scene.add(glass);
// a second scene over a depth clear in the same pass
const over = new THREE.Scene(), gizmo = new THREE.Mesh(new THREE.TorusKnotGeometry(.6, .2, 64, 12), new THREE.MeshNormalMaterial()); gizmo.position.set(0, 3.4, 0); over.add(gizmo);
const screen = new THREE.Scene(), flat = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 1);
screen.add(new THREE.Mesh(new THREE.PlaneGeometry(2, 2), new THREE.ShaderMaterial({uniforms: {picture: {value: target.texture}, depth: {value: target.depthTexture}}, depthTest: false, depthWrite: false,
  vertexShader: 'varying vec2 at; void main(){at=uv;gl_Position=vec4(position.xy,0.,1.);}',
  fragmentShader: 'varying vec2 at; uniform sampler2D picture,depth; void main(){vec3 c=texture2D(picture,at).rgb; float d=texture2D(depth,at).r; gl_FragColor=vec4(pow(c/(1.+c*.4),vec3(1./2.2))*mix(1.,.8,smoothstep(.98,1.,d)),1.);}'})));

const gl = renderer.getContext(); let raw;
function makeRaw() {
  const shader = (type, text) => { const s = gl.createShader(type); gl.shaderSource(s, text); gl.compileShader(s); return s; };
  const program = gl.createProgram();
  gl.attachShader(program, shader(gl.VERTEX_SHADER, '#version 300 es\nlayout(location=0) in vec2 p; void main(){gl_Position=vec4(p,0.,1.);}'));
  gl.attachShader(program, shader(gl.FRAGMENT_SHADER, '#version 300 es\nprecision highp float; uniform sampler2D t; out vec4 o; void main(){o=texture(t,vec2(.5));}'));
  gl.linkProgram(program); if (!gl.getProgramParameter(program, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(program));
  const vao = gl.createVertexArray(), buffer = gl.createBuffer(), unused = gl.createBuffer(), tex = gl.createTexture(), fb = gl.createFramebuffer(), color = gl.createTexture();
  gl.bindVertexArray(vao); gl.bindBuffer(gl.ARRAY_BUFFER, unused); gl.bufferData(gl.ARRAY_BUFFER, 48, gl.DYNAMIC_DRAW);
  gl.bindBuffer(gl.ARRAY_BUFFER, buffer); gl.bufferData(gl.ARRAY_BUFFER, 48, gl.DYNAMIC_DRAW); gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
  for (const [t, size] of [[color, 8], [tex, 1]]) {
    gl.bindTexture(gl.TEXTURE_2D, t); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, size, size, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    for (const p of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, p, gl.NEAREST);
  }
  gl.bindFramebuffer(gl.FRAMEBUFFER, fb); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, color, 0);
  return {program, vao, buffer, unused, tex, fb, color};
}
const quad = (x0, y0, x1, y1) => new Float32Array([x0, y0, x1, y0, x1, y1, x0, y0, x1, y1, x0, y1]);
// Four quarters in one pass. The vertex buffer and the texture change between the draws, so each draw must see its own values.
function drawRaw() {
  raw ??= makeRaw();
  gl.bindFramebuffer(gl.FRAMEBUFFER, raw.fb); gl.viewport(0, 0, 8, 8); gl.disable(gl.DEPTH_TEST); gl.disable(gl.CULL_FACE); gl.disable(gl.BLEND); gl.disable(gl.SCISSOR_TEST); gl.colorMask(true, true, true, true);
  gl.clearColor(1, 1, 1, 1); gl.clear(gl.COLOR_BUFFER_BIT);
  gl.useProgram(raw.program); gl.bindVertexArray(raw.vao); gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, raw.tex);
  gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false); gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
  const texel = (r, g, b) => gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([r, g, b, 255]));
  const place = (...at) => { gl.bindBuffer(gl.ARRAY_BUFFER, raw.buffer); gl.bufferSubData(gl.ARRAY_BUFFER, 0, quad(...at)); };
  place(0, 0, 1, 1); place(-1, -1, 0, 0); texel(0, 0, 0); texel(255, 0, 0);    // the last of two writes in a row wins
  gl.drawArrays(gl.TRIANGLES, 0, 6);
  place(0, -1, 1, 0); gl.drawArrays(gl.TRIANGLES, 0, 6);                       // same texel, new vertices
  texel(0, 255, 0); place(-1, 0, 0, 1); gl.drawArrays(gl.TRIANGLES, 0, 6);     // both new
  gl.bindBuffer(gl.ARRAY_BUFFER, raw.unused); gl.bufferSubData(gl.ARRAY_BUFFER, 0, quad(0, 0, 1, 1)); // not used by this pass yet
  gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0); gl.drawArrays(gl.TRIANGLES, 0, 6);
  gl.bindBuffer(gl.ARRAY_BUFFER, raw.buffer); gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
  gl.enable(gl.SCISSOR_TEST); gl.scissor(0, 0, 2, 2); gl.clearColor(0, 0, 1, 1); gl.clear(gl.COLOR_BUFFER_BIT); gl.disable(gl.SCISSOR_TEST); // part of the image, after draws
  const pixels = new Uint8Array(8 * 8 * 4); gl.readPixels(0, 0, 8, 8, gl.RGBA, gl.UNSIGNED_BYTE, pixels);
  renderer.resetState();
  return pixels;
}
// Two halves in one pass: the index buffer and a uniform block (in a buffer that was a vertex buffer first) change between the draws.
let block;
function drawBlock() {
  if (!block) {
    const shader = (type, text) => { const s = gl.createShader(type); gl.shaderSource(s, text); gl.compileShader(s); return s; }, program = gl.createProgram();
    gl.attachShader(program, shader(gl.VERTEX_SHADER, '#version 300 es\nlayout(location=0) in vec2 p; void main(){gl_Position=vec4(p,0.,1.);}'));
    gl.attachShader(program, shader(gl.FRAGMENT_SHADER, '#version 300 es\nprecision highp float; layout(std140) uniform B {vec4 c;}; out vec4 o; void main(){o=c;}'));
    gl.linkProgram(program); if (!gl.getProgramParameter(program, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(program));
    gl.uniformBlockBinding(program, gl.getUniformBlockIndex(program, 'B'), 3);
    const vao = gl.createVertexArray(), vertices = gl.createBuffer(), indices = gl.createBuffer(), uniforms = gl.createBuffer();
    gl.bindVertexArray(vao); gl.bindBuffer(gl.ARRAY_BUFFER, vertices); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 0, -1, 1, -1, -1, 1, 0, 1, 1, 1]), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, indices); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, 12, gl.DYNAMIC_DRAW);
    gl.bindBuffer(gl.ARRAY_BUFFER, uniforms); gl.bufferData(gl.ARRAY_BUFFER, 16, gl.DYNAMIC_DRAW);
    block = {program, vao, uniforms};
  }
  gl.bindFramebuffer(gl.FRAMEBUFFER, raw.fb); gl.viewport(0, 0, 8, 8); gl.disable(gl.DEPTH_TEST); gl.disable(gl.CULL_FACE); gl.disable(gl.BLEND); gl.disable(gl.SCISSOR_TEST);
  gl.useProgram(block.program); gl.bindVertexArray(block.vao); gl.bindBufferBase(gl.UNIFORM_BUFFER, 3, block.uniforms);
  const half = (from, ...color) => { gl.bufferSubData(gl.ELEMENT_ARRAY_BUFFER, 0, new Uint16Array([0, 1, 4, 0, 4, 3].map(i => i + from))); gl.bufferSubData(gl.UNIFORM_BUFFER, 0, new Float32Array([...color, 1])); gl.drawElements(gl.TRIANGLES, 6, gl.UNSIGNED_SHORT, 0); };
  half(0, 1, 0, 0); half(1, 0, 1, 0);
  const pixels = new Uint8Array(8 * 8 * 4); gl.readPixels(0, 0, 8, 8, gl.RGBA, gl.UNSIGNED_BYTE, pixels);
  gl.bindBufferBase(gl.UNIFORM_BUFFER, 3, null); renderer.resetState();
  return [1, 6].map(x => [...pixels.subarray((4 * 8 + x) * 4, (4 * 8 + x) * 4 + 3)].join()).join(' ');
}
const wanted = [[0, 0, '0,0,255'], [3, 3, '255,0,0'], [6, 1, '255,0,0'], [1, 6, '0,255,0'], [6, 6, '0,255,0']];

let frame = 0, checked = false; const matrix = new THREE.Matrix4(), size = new THREE.Vector2(); globalThis.passesChecked = 0;
function draw() {
  requestAnimationFrame(draw); frame++;
  const w = innerWidth, h = innerHeight; if (camera.aspect !== w / h || frame === 1) { renderer.setSize(w, h); camera.aspect = w / h; camera.updateProjectionMatrix(); renderer.getDrawingBufferSize(size); target.setSize(size.x, size.y); }
  const t = Math.min(frame, 90) / 30;
  for (let i = 0; i < boxes.count; i++) boxes.setMatrixAt(i, matrix.makeRotationY(i + t).setPosition(Math.sin(i * 2.4 + t) * (1 + i * .07), .3 + (i % 5) * .45, Math.cos(i * 2.4 + t) * (1 + i * .07)));
  boxes.instanceMatrix.needsUpdate = true;
  for (let i = 0; i < 256; i++) data.set([(i * 7 + t * 60) % 256, (i * 3) % 256, 255 - i, 255], i * 4); texture.needsUpdate = true;
  if (frame < 90) { const n = 2 + frame, p = new Float32Array(n * 3); for (let i = 0; i < n; i++) p.set([-6 + i * .13, 4.5 + Math.sin(i * .3), -2], i * 3); line.geometry.dispose(); line.geometry = new THREE.BufferGeometry().setAttribute('position', new THREE.BufferAttribute(p, 3)); }
  gizmo.rotation.y = t; ball.visible = false; cubeCamera.position.copy(ball.position); renderer.setClearColor(0x000000); cubeCamera.update(renderer, scene); ball.visible = true;
  renderer.setRenderTarget(target); renderer.clear(); renderer.render(scene, camera); renderer.clearDepth(); renderer.render(over, camera);
  renderer.setRenderTarget(null); renderer.clear(); renderer.render(screen, flat);
  if (frame % 30 === 5) {
    const pixels = drawRaw();
    for (const [x, y, rgb] of wanted) { const at = (y * 8 + x) * 4, got = [...pixels.subarray(at, at + 3)].join(); if (got !== rgb && frame > 30) throw new Error(`PASS_ORDER frame ${frame} (${x},${y}): ${got}, wanted ${rgb}`); }
    const halves = drawBlock(); if (halves !== '255,0,0 0,255,0' && frame > 30) throw new Error(`PASS_ORDER block frame ${frame}: ${halves}`);
    if (!checked && frame > 30) { checked = true; console.log('PASS_ORDER ok'); }
  }
}
draw();
