// The light around a place, from night.bin or room.bin: 16 points of soft light, then 64, 32, 16 and 8 of mirrored light.
function lightCubes(T, data) {
  const half = new Uint16Array(data);
  let at = 0;
  const level = size => new T.CubeTexture(Array.from({ length: 6 }, () => {
    const face = half.subarray(at, at += size * size * 4);
    return new T.DataTexture(face, size, size, T.RGBAFormat, T.HalfFloatType);
  }));
  const cube = (size, mips) => {
    const texture = level(size);
    texture.type = T.HalfFloatType;
    texture.generateMipmaps = false;
    texture.mipmaps = mips.map(level);
    texture.minFilter = mips.length ? T.LinearMipmapLinearFilter : T.LinearFilter;
    texture.needsUpdate = true;
    return texture;
  };
  return { soft: cube(16, []), sharp: cube(64, [32, 16, 8]) };
}

// Default Three.js scene passes. The native WebGL2 path owns the shared
// targets, 2D textures, Frame uniform buffer, post processing and photos.
function createThreeRenderer(T, canvas, light) {
  class ThreeRenderer extends WebGL2Renderer {
    constructor() {
      super(canvas, light);
      this.renderer = new T.WebGLRenderer({ canvas, context: this.gl, alpha: false, antialias: false });
      this.renderer.autoClear = false;
      this.renderer.sortObjects = false; // C# already orders translucent objects.
      this.renderer.resetState();
      this.camera = new T.Camera(); // the shader applies the original view-projection
      this.scene = new T.Scene();
      this.scene.matrixWorldAutoUpdate = false;
      this.pool = [];
      this.images = new WeakMap();
      this.bindings = [];
    }

    // Defer scene shader compilation to Three, including on context restore.
    sceneProgram(vertex, fragment) { return { from: [vertex, fragment] }; }

    rebuild() {
      this.renderer.resetState();
      this.images = new WeakMap();
      this.bindings.length = 0;
      this.scene.clear();
      this.pool.length = 0;
      super.rebuild();
    }

    cubes(data) { return lightCubes(T, data); }

    image(texture) {
      if (!texture) return null;
      if (!this.images.has(texture)) this.images.set(texture, new T.ExternalTexture(texture));
      return this.images.get(texture);
    }

    // The slot owns the WebGL buffers, even before Three sees its first draw.
    buffer(type, size) {
      const gl = this.gl, handle = gl.createBuffer();
      if (!handle && !gl.isContextLost()) throw Error('メッシュ用のバッファを確保できません');
      return new T.GLBufferAttribute(handle, type, size, 4, 0);
    }

    createMesh() {
      const gl = this.gl, geometry = new T.BufferGeometry();
      const vertex = this.buffer(gl.FLOAT, 8);
      // r188 unwraps InterleavedBufferAttribute.data in WebGLAttributes and
      // uses data.itemSize as the stride for a GLBufferAttribute. Attach data
      // after construction: there is no CPU array for normalization or picking.
      for (const [name, size, offset] of [['position', 3, 0], ['normal', 3, 3], ['uv', 2, 6]]) {
        const view = new T.InterleavedBufferAttribute(undefined, size, offset);
        view.data = vertex;
        geometry.setAttribute(name, view);
      }
      const index = this.buffer(gl.UNSIGNED_INT, 1);
      geometry.setIndex(index);
      return { geometry, vertex, index, color: null };
    }

    /** @param {MeshUpload} upload */
    mesh(slot, upload) {
      const gl = this.gl, { vertexCapacity, colors, indices, tinted } = upload;
      let m = this.meshes.get(slot);
      if (!m) {
        m = this.createMesh();
        this.meshes.set(slot, m);
      }
      // count describes storage for meshBufferBytes. The live index count
      // comes from the frame and limits all passes via setDrawRange.
      this.uploadVertices(m.vertex.buffer, m.vertex.count, upload);
      if (m.vertex.count !== vertexCapacity) m.vertex.setCount(vertexCapacity);
      if (indices) {
        // Element bindings belong to the current VAO. Leave the pass VAOs alone.
        gl.bindVertexArray(null);
        this.upload(gl.ELEMENT_ARRAY_BUFFER, m.index, indices);
        gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, null);
      }
      if (colors) {
        m.color ??= this.buffer(gl.FLOAT, 4);
        this.upload(gl.ARRAY_BUFFER, m.color, colors);
      }
      if (tinted && m.color) {
        if (!m.geometry.hasAttribute('color')) m.geometry.setAttribute('color', m.color);
      } else if (m.geometry.hasAttribute('color')) m.geometry.deleteAttribute('color');
    }

    // Consume the WASM view synchronously. Replacing storage on the same
    // handle keeps the VAOs and the other two streams valid across resizes.
    upload(target, attribute, source) {
      const gl = this.gl, count = source.length / attribute.itemSize;
      gl.bindBuffer(target, attribute.buffer);
      if (attribute.count === count && count > 0) {
        gl.bufferSubData(target, 0, source);
      } else {
        gl.bufferData(target, source, target === gl.ELEMENT_ARRAY_BUFFER ? gl.STATIC_DRAW : gl.DYNAMIC_DRAW);
        attribute.setCount(count);
      }
    }

    freeMesh(slot) {
      const m = this.meshes.get(slot);
      if (!m) return;
      // Three deletes registered attributes on dispose. Detach our buffers
      // first so drawn, never drawn and temporarily uncoloured slots have one owner.
      m.geometry.setIndex(null);
      for (const name of Object.keys(m.geometry.attributes)) m.geometry.deleteAttribute(name);
      m.geometry.dispose();
      this.gl.deleteBuffer(m.vertex.buffer);
      this.gl.deleteBuffer(m.index.buffer);
      if (m.color) this.gl.deleteBuffer(m.color.buffer);
      this.meshes.delete(slot);
    }

    get meshCopyBytes() {
      let total = 0;
      for (const { vertex, index, color } of this.meshes.values()) {
        total += (vertex.array?.byteLength ?? 0) + (index.array?.byteLength ?? 0) + (color?.array?.byteLength ?? 0);
      }
      return total;
    }

    get meshBufferBytes() {
      const bytes = a => a.count * a.itemSize * a.elementSize;
      let total = 0;
      for (const { vertex, index, color } of this.meshes.values()) {
        total += bytes(vertex) + bytes(index) + (color ? bytes(color) : 0);
      }
      return total;
    }

    shader(program, depth, clear) {
      const [vertex, fragment] = program.from.map(s => s.replace(/^#version 300 es\s*/, ''));
      const uniforms = { u_size: { value: new T.Vector2() } };
      for (const [, names] of fragment.matchAll(/uniform\s+sampler(?:2D|Cube)\s+([^;]+)/g)) {
        for (const name of names.split(',')) uniforms[name.trim()] = { value: null };
      }
      const shader = new T.RawShaderMaterial({
        glslVersion: T.GLSL3, uniforms,
        vertexShader: vertex.replaceAll('u_world', 'modelMatrix').replaceAll('u_turn', 'normalMatrix'),
        fragmentShader: fragment, side: T.DoubleSide,
        depthFunc: depth ? T.LessDepth : T.LessEqualDepth,
        depthWrite: depth, colorWrite: !depth, transparent: clear, premultipliedAlpha: clear,
      });
      shader.forceSinglePass = true;
      shader.defaultAttributeValues.color = [1, 1, 1, 1];
      return shader;
    }

    material(id, value) {
      this.bindings[id]?.shader.dispose();
      this.bindings[id] = undefined;
      super.material(id, value);
    }

    surface(id, around, w, h) {
      const material = this.materials[id], program = this.programs.get(material.name);
      let binding = this.bindings[id];
      if (binding?.program !== program) {
        binding?.shader.dispose();
        binding = this.bindings[id] = { program, shader: this.shader(program, false, material.clear) };
      }
      const shader = binding.shader, u = shader.uniforms;
      u.u_size.value.set(w, h);
      for (const [key, number] of material.images) if (u[key]) u[key].value = this.image(this.textures.get(number));
      if (u.e_shadow) u.e_shadow.value = this.image(this.shadow);
      if (u.e_dfg) u.e_dfg.value = this.image(this.dfg);
      if (u.e_diffuse) u.e_diffuse.value = around.soft;
      if (u.e_specular) u.e_specular.value = around.sharp;
      if (u.e_solid) u.e_solid.value = this.image(this.copy);
      if (u.e_solidDepth) u.e_solidDepth.value = this.image(this.copyFar);
      return shader;
    }

    /** @param {SceneFrame} frame */
    drawScene(frame, w, h) {
      const gl = this.gl, r = this.renderer, around = frame.night ? this.night : this.room;
      r.resetState();
      gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, this.frame);
      const pass = (depth, clear) => {
        let used = 0;
        for (const one of frame.items) {
          if (depth === this.dark ? !one.shadow : this.materials[one.material].clear !== clear) continue;
          const shader = depth ? (depth.shader ??= this.shader(depth, true, false)) : this.surface(one.material, around, w, h);
          const geometry = this.meshes.get(one.slot).geometry;
          geometry.setDrawRange(0, one.count);
          let mesh = this.pool[used++];
          if (!mesh) {
            mesh = new T.Mesh(geometry, shader);
            mesh.matrixAutoUpdate = mesh.matrixWorldAutoUpdate = mesh.frustumCulled = false;
            this.pool.push(mesh);
            this.scene.add(mesh);
          }
          mesh.visible = true;
          mesh.geometry = geometry;
          mesh.material = shader;
          mesh.matrixWorld.fromArray(frame.transforms, one.worldOffset);
        }
        for (let i = used; i < this.pool.length; i++) this.pool[i].visible = false;
        if (used) r.render(this.scene, this.camera);
      };
      gl.bindFramebuffer(gl.FRAMEBUFFER, this.shadowInto);
      gl.viewport(0, 0, 512, 512);
      gl.clear(gl.DEPTH_BUFFER_BIT);
      pass(this.dark, false);
      gl.bindFramebuffer(gl.FRAMEBUFFER, this.hdrInto);
      gl.viewport(0, 0, w, h);
      gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
      pass(this.solid, false);
      pass(null, false);
      if (frame.items.some(item => this.materials[item.material].clear)) {
        this.copyBackground(w, h);
        pass(null, true);
      }
      r.resetState();
    }
  }
  return new ThreeRenderer();
}
