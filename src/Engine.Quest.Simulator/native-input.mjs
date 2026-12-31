import {receiveMessageOnPort, MessageChannel} from 'node:worker_threads'
import {createSimulation as schedule} from './engine/simulation.mjs'
// Only the native host installs this adapter. Frame scheduling and projections belong to the engine.
let game
globalThis.EngineXR = {
  createSimulation,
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

// Only native Node hosts can drain a port before the event loop runs.
function openChannel() {
  const {port1, port2} = new MessageChannel()
  return {
    port1: {
      postMessage: (value, transfer) => port1.postMessage(value, transfer),
      poll: () => receiveMessageOnPort(port1),
      close: () => port1.close()
    },
    port2
  }
}

export function createSimulation(worker, {direct = false, ...options} = {}) {
  return schedule(worker, {...options, openChannel:direct ? openChannel : undefined})
}
