import {receiveMessageOnPort, MessageChannel} from 'node:worker_threads'
// Only the native host installs this adapter. Frame scheduling and projections belong to the engine.
let game
globalThis.EngineXR = {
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
globalThis.engineUpdate = json => game.update(JSON.parse(json))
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

// Opt-in, one producer per simulation. The worker echoes {id, value} or
// {id, error}. Only boot waits. After boot a reply is committed at begin(),
// never from an event handler between views. Delta snapshots cannot be dropped.
export function createSimulation(worker, {hz = 36, apply, direct = false, timeoutMs = 30000} = {}) {
  if (!(Number.isFinite(hz) && hz > 0 && Number.isFinite(timeoutMs) && timeoutMs > 0) ||
      typeof apply !== 'function' || typeof worker?.postMessage !== 'function')
    throw TypeError('Invalid XR simulation configuration')
  const interval = 1000 / hz
  let port, id = 0, pending, completed, error, boot, timer, stopped = false
  let applied = -1, sampleTime, committed, next, last
  function stop(reason = Error('XR simulation closed')) {
    if (stopped) return
    stopped = true
    error = reason
    clearTimeout(timer)
    if (boot) boot.reject(error)
    boot = pending = completed = undefined
    worker.onmessage = worker.onmessageerror = worker.onerror = null
    port?.close()
    worker.terminate()
  }
  worker.onmessageerror = () => stop(Error('XR simulation could not deserialize a snapshot'))
  worker.onerror = e => stop(Error(e?.message || 'XR simulation worker failed'))
  worker.onmessage = ({data}) => {
    if (stopped) return
    if (!pending || data?.id !== pending.id || completed)
      return stop(Error('Unexpected XR simulation sequence'))
    if (data.error != null) return stop(Error(String(data.error)))
    completed = data
    if (boot) {
      const {resolve} = boot
      try { commit(undefined) } catch (e) { stop(e); return }
      clearTimeout(timer)
      boot = undefined
      resolve()
    }
  }
  function commit(time) {
    const {id, value} = completed
    const sample = pending.time
    apply(value, id, sample, time)
    applied = id
    sampleTime = sample
    committed = time
    completed = pending = undefined
  }
  function send(time, value, transfer) {
    pending = {id: id++, time, started: performance.now()}
    try {
      const request = {id:pending.id, time, value}
      if (direct && pending.id === 0) {
        const {port1, port2} = new MessageChannel()
        port = port1
        worker.postMessage({...request, port:port2}, [...transfer, port2])
      } else (port ?? worker).postMessage(request, transfer)
    }
    catch (e) { stop(e); throw e }
  }
  return {
    start(value, transfer = []) {
      if (stopped || id) throw error || Error('XR simulation already started')
      return new Promise((resolve,reject) => {
        boot = {resolve,reject}
        timer = setTimeout(() => stop(Error('XR simulation boot timed out')), timeoutMs)
        send(undefined, value, transfer)
      })
    },
    begin(time) {
      if (stopped) throw error
      if (applied < 0 || !Number.isFinite(time)) throw Error('Start the simulation before begin(time)')
      // A new session can have a different display time origin.
      if (time < last) { next = undefined; committed = sampleTime = undefined }
      last = time
      // The native host pumps its event loop after rendering. Collect an
      // already completed transfer now, without waiting an extra XR frame.
      if (port && pending && !completed) {
        const reply = receiveMessageOnPort(port)
        if (reply) worker.onmessage({data:reply.message})
        if (stopped) throw error
      }
      const fresh = !!completed
      if (fresh) {
        try { commit(time) } catch (e) { stop(e); throw e }
      } else if (pending && performance.now() - pending.started > timeoutMs) {
        stop(Error('XR simulation stopped responding'))
        throw error
      }
      return {
        id:applied, fresh, ready:!pending, due:!pending && (next == null || time + 0.01 >= next),
        ageMs:sampleTime == null ? 0 : Math.max(0, time - sampleTime),
        phase:committed == null ? 1 : Math.min(1, Math.max(0, (time - committed) / interval))
      }
    },
    // The caller owns input until accepted. No queue of stale poses or skipped deltas.
    submit(value, transfer = []) {
      if (stopped) throw error
      if (last == null || pending) return false
      send(last, value, transfer)
      next = next == null || Math.abs(last - next) >= interval ? last + interval : Math.min(next + interval, last + interval)
      return true
    },
    stop
  }
}
