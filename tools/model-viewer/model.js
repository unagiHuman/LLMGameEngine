// A fresh subject per pane. The stage, overlays and controls never enter its measurements.
export function fail(code, reason) { throw Error('MODEL_' + code + ': ' + reason) }

export async function library(file) {
  if (/\.glb$/i.test(file)) return {default: {glb: file}}
  return import('../' + file.split('/').map(encodeURIComponent).join('/'))
}

export async function subject(T, renderer, source, seed, variant) {
  const scene = new T.Scene(), root = new T.Group(), overlay = new T.Group()
  const sun = new T.DirectionalLight(0xb6fbff, 2.14), rim = new T.DirectionalLight(0x4c84ff, 2)
  rim.position.set(2, 4, -6)
  const grid = new T.GridHelper(80, 80, 0x345667, 0x294754)
  grid.material.transparent = true
  grid.material.opacity = .48
  scene.background = new T.Color(0x0b1924)
  scene.add(root, overlay, grid, sun, rim, new T.HemisphereLight(0xc5edff, 0x416089, 1.18))
  const camera = new T.PerspectiveCamera(34, 1, .01, 500)
  let pending = false, missing
  const files = T.DefaultLoadingManager
  const old = [files.onStart, files.onLoad, files.onError]
  files.onStart = () => { pending = true }
  files.onLoad = () => { pending = false }
  files.onError = url => { missing = url }
  let model
  async function create() {
    let value = typeof source === 'function'
      ? await source({scene: root, camera, renderer, overlay, seed, variant}) : source
    if (value?.glb) {
      if (!/^src\/.+\.glb$/i.test(value.glb) || /\\|\.\./.test(value.glb)) fail('FILE', value.glb)
      const {GLTFLoader} = await import('three/addons/loaders/GLTFLoader.js')
      const asset = await new GLTFLoader().loadAsync('./' + value.glb.slice(4))
      const mixer = new T.AnimationMixer(asset.scene)
      const clips = new Map(asset.animations.map((c, i) => [c.name || 'clip' + i, c]))
      let active
      model = {object: asset.scene, initial: value.clip || 'rest',
        states: Object.fromEntries([['rest', 1], ...Array.from(clips, ([k, c]) => [k, c.duration])]),
        pose({state, t}) {
          if (active !== state) {
            mixer.stopAllAction()
            if (clips.has(state)) mixer.clipAction(clips.get(state)).play()
            active = state
          }
          mixer.setTime(t)
        }, dispose() { mixer.stopAllAction(); mixer.uncacheRoot(asset.scene) }}
    } else model = value?.isObject3D ? {object: value} : value || {}
    if (model.object && !root.getObjectById(model.object.id)) root.add(model.object)
    if (!root.children.length) fail('EMPTY', 'Return an Object3D or add one to scene.')
  }
  async function load() {
    try {
      await create()
      for (let i = 0; pending; ++i) {
        if (i > 2000) fail('LOAD', 'still loading after 20 seconds')
        await new Promise(resolve => setTimeout(resolve, 10))
      }
      if (missing) fail('LOAD', missing)
    } finally { [files.onStart, files.onLoad, files.onError] = old }
  }
  await load()
  const states = model.states || {idle: 4}
  if (!Object.keys(states).length || Object.values(states).some(d => !Number.isFinite(d) || d <= 0))
    fail('STATE', 'Give each state a positive duration in seconds.')
  let frame = 0, last
  function dispose() {
    model.dispose?.()
    for (const parent of [root, overlay]) {
      parent.traverse(o => {
        o.geometry?.dispose()
        for (const m of [].concat(o.material || [])) {
          if (model.glb || source.glb) for (const v of Object.values(m)) if (v?.isTexture) v.dispose()
          m.dispose()
        }
      })
      parent.clear()
    }
  }
  async function pose(s) {
    if (!Object.hasOwn(states, s.state)) fail('STATE', s.state + ' (choose ' + Object.keys(states).join(', ') + ')')
    const target = Math.min(Math.round(s.time * 60), Math.ceil(states[s.state] * 60) - 1)
    if (model.pose) await model.pose({state:s.state, t:target / 60, view:s.view, seed})
    else if (model.update) {
      if (frame > target || (last && last !== s.state)) {
        if (typeof source !== 'function') fail('REWIND', 'Export a function to create the model again.')
        dispose(); await load(); frame = 0
      }
      while (frame < target) { await model.update(1 / 60, camera); ++frame }
      last = s.state
    }
    root.updateWorldMatrix(true, true)
    const a = s.angle * Math.PI / 180
    sun.position.set(-4 * Math.cos(a) + 5 * Math.sin(a), 9, 5 * Math.cos(a) + 4 * Math.sin(a))
    sun.intensity = s.light * 2.14
    return target
  }
  function bounds() {
    root.traverseVisible(o => {
      if (o.isInstancedMesh || o.isSkinnedMesh) o.computeBoundingBox()
      else if (o.geometry?.attributes.position) o.geometry.computeBoundingBox()
    })
    const box = new T.Box3()
    root.traverseVisible(o => {
      if (!o.geometry?.attributes.position || o.count === 0) return
      box.union((o.boundingBox || o.geometry.boundingBox).clone().applyMatrix4(o.matrixWorld))
    })
    return box
  }
  function measure() {
    let triangles = 0, approximate = false
    root.traverseVisible(o => {
      if (!o.isMesh) return
      const g = o.geometry, total = (g.index || g.attributes.position)?.count || 0
      const end = Math.min(total, g.drawRange.start + g.drawRange.count)
      for (const group of Array.isArray(o.material) ? g.groups : [{start:0, count:total}]) {
        const m = Array.isArray(o.material) ? o.material[group.materialIndex] : o.material
        if (!m?.visible) continue
        approximate ||= !!(m.isShaderMaterial || m.positionNode || m.displacementMap || o.morphTargetInfluences)
        const n = Math.min(end, group.start + group.count) - Math.max(group.start, g.drawRange.start)
        triangles += Math.max(0, Math.floor(n / 3)) * (o.isInstancedMesh ? o.count : 1)
      }
    })
    return {triangles, metres: bounds().getSize(new T.Vector3()).toArray(), approximate}
  }
  function view(s, aspect) {
    if (s.matrices) {
      camera.matrixAutoUpdate = false
      camera.matrix.fromArray(s.matrices.world)
      camera.matrix.decompose(camera.position, camera.quaternion, camera.scale)
      camera.projectionMatrix.fromArray(s.matrices.projection)
      camera.projectionMatrixInverse.copy(camera.projectionMatrix).invert()
      camera.updateMatrixWorld(true)
      return camera
    }
    camera.matrixAutoUpdate = true
    if (s.view === 'game') {
      if (!model.gameCamera) fail('VIEW', 'This model has no gameCamera.')
      return model.gameCamera(aspect)
    }
    if (!s.center) {
      const ball = bounds().getBoundingSphere(new T.Sphere())
      s.center = ball.center.toArray()
      s.radius = ball.radius || 1
    }
    const center = new T.Vector3(...s.center)
    const d = s.radius * 1.12 / Math.sin(Math.atan(Math.tan(Math.PI * 17 / 180) * Math.min(1, aspect))) / s.zoom
    camera.aspect = aspect
    camera.near = d / 500; camera.far = Math.max(200, d * 50)
    camera.position.setFromSphericalCoords(d, (90 - s.pitch) * Math.PI / 180, s.yaw * Math.PI / 180).add(center)
    camera.lookAt(center); camera.updateProjectionMatrix(); camera.updateMatrixWorld()
    return camera
  }
  return {model, states, pose, measure, view, render(cam, hide) {
    root.visible = !hide
    renderer.render(scene, cam)
  }, dispose() { dispose(); grid.dispose() }}
}
