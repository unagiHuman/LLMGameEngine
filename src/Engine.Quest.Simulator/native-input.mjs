// Only the native host installs this adapter. Frame scheduling and projections belong to the engine.
let game
globalThis.EngineXR = {
  register(callbacks) {
    if (game || typeof callbacks.update !== 'function' || typeof callbacks.renderEye !== 'function')
      throw Error('Expected one EngineXR game')
    game = callbacks
  }
}
globalThis.engineReady = () => game ? 'yes' : 'no'
globalThis.engineStereoReady = () => typeof game?.renderStereo === 'function' ? 'yes' : 'no'
globalThis.engineStereo = json => {
  const [left,right]=JSON.parse(json)
  requestAnimationFrame(()=>game.renderStereo(left,right))
}
globalThis.engineUpdate = json => game.update(JSON.parse(json))
globalThis.engineEye = json => {
  const eye=JSON.parse(json)
  requestAnimationFrame(()=>game.renderEye(eye))
}
globalThis.engineBlur = () => game.blur?.()
globalThis.engineStats = () => JSON.stringify(game.stats ?? null)
