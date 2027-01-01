import {receiveMessageOnPort, MessageChannel} from 'node:worker_threads'
import {createSimulation as schedule} from './engine/simulation.mjs'
// Only the native host installs this adapter. Frame scheduling and projections belong to the engine.
let game, sampling=false, pulses
globalThis.EngineXR = {
  pulse(hand, amplitude, milliseconds) {
    if (!sampling || (hand!=='left' && hand!=='right') || !Number.isFinite(amplitude) ||
        !Number.isFinite(milliseconds) || amplitude<=0 || milliseconds<1) return false
    const i=hand==='left'?0:2
    pulses??=[0,0,0,0]
    pulses[i]=Math.min(1,amplitude)
    pulses[i+1]=Math.min(250,Math.trunc(milliseconds))
    return true
  },
  createSimulation,
  createBufferStream,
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
globalThis.engineUpdate = json => {
  const frame=JSON.parse(json)
  sampling=!!frame.focused
  pulses=null
  try {
    game.update(frame)
    return pulses ? JSON.stringify(pulses) : ''
  } finally { sampling=false }
}
globalThis.engineEye = json => {
  const eye=JSON.parse(json)
  requestAnimationFrame(()=>game.renderEye(eye))
}
globalThis.engineBlur = () => game.blur?.()
globalThis.engineStats = () => JSON.stringify(game.stats ?? null)

// For CPU-owned vertex/index arrays that are rebuilt each tick. Keep private
// bytes, never a reference to a transferable Worker view. The caller owns
// the VAO and must use the current draw count, not the reserved capacity.
export function createBufferStream(gl, {target=gl.ARRAY_BUFFER, usage=gl.DYNAMIC_DRAW,
  reserveBytes=0, maxCacheBytes=4*1024*1024}={}) {
  if ((target!==gl.ARRAY_BUFFER && target!==gl.ELEMENT_ARRAY_BUFFER) ||
      ![reserveBytes,maxCacheBytes].every(n=>Number.isSafeInteger(n)&&n>=0&&n<=0x7fffffff))
    throw new RangeError('Invalid buffer stream target or capacity')
  const buffer=gl.createBuffer()
  if(!buffer)throw Error('Cannot allocate stream buffer')
  let cache,used=0,disposed=false
  return {
    buffer,
    get byteLength(){return used},
    // Binds the buffer even when no bytes change. For indices, bind the
    // desired VAO first. Return the actual byte count sent to the driver.
    upload(view){
      if(disposed)throw Error('Disposed buffer stream')
      if(!ArrayBuffer.isView(view))throw TypeError('Expected an ArrayBuffer view')
      const n=view.byteLength, bytes=new Uint8Array(view.buffer,view.byteOffset,n)
      gl.bindBuffer(target,buffer)
      if(n>maxCacheBytes){
        cache=undefined
        gl.bufferData(target,bytes,usage)
        used=n
        return n
      }
      let lo=0,hi=n
      if(!cache || n>cache.length){
        const next=new Uint8Array(Math.min(maxCacheBytes,n+reserveBytes))
        gl.bufferData(target,next.length,usage)
        cache=next
        used=0
      }else{
        const bound=Math.min(n,used)
        // Word comparisons preserve signed zero and NaN payloads. Unaligned
        // views and the last few bytes use the byte comparison below.
        if(!(bytes.byteOffset&3) && bound>=4){
          const a=new Uint32Array(bytes.buffer,bytes.byteOffset,bound>>>2)
          const b=new Uint32Array(cache.buffer,0,a.length)
          let i=0
          while(i<a.length && a[i]===b[i])i++
          lo=i*4
        }
        while(lo<bound && bytes[lo]===cache[lo])lo++
        // After shrink, always upload a newly exposed tail on regrowth.
        if(n<=used)while(hi>lo && bytes[hi-1]===cache[hi-1])hi--
      }
      if(hi>lo){
        const span=bytes.subarray(lo,hi)
        gl.bufferSubData(target,lo,span)
        cache.set(span,lo)
      }
      used=n
      return hi-lo
    },
    dispose(){
      if(!disposed)gl.deleteBuffer(buffer)
      disposed=true
      cache=undefined
      used=0
    }
  }
}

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
