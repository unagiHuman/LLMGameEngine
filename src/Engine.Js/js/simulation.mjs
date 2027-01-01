// Opt-in, one producer per simulation. The worker echoes {id, value} or
// {id, error}. Only boot waits. After boot a reply is committed at begin(),
// never from an event handler between views. Delta snapshots cannot be dropped.
export function createSimulation(worker, {hz = 36, apply, openChannel, timeoutMs = 30000, toleranceMs = 0.01} = {}) {
  if (!(Number.isFinite(hz) && hz > 0 && Number.isFinite(timeoutMs) && timeoutMs > 0) ||
      !Number.isFinite(toleranceMs) || toleranceMs < 0 || typeof apply !== 'function' || typeof worker?.postMessage !== 'function')
    throw TypeError('Invalid simulation configuration')
  const interval = 1000 / hz
  let port, id = 0, pending, completed, error, boot, timer, stopped = false
  let applied = -1, sampleTime, committed, next, last
  function stop(reason = Error('simulation closed')) {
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
  worker.onmessageerror = () => stop(Error('simulation could not deserialize a snapshot'))
  worker.onerror = e => stop(Error(e?.message || 'simulation worker failed'))
  worker.onmessage = ({data}) => {
    if (stopped) return
    if (!pending || data?.id !== pending.id || completed)
      return stop(Error('Unexpected simulation sequence'))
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
      if (openChannel && pending.id === 0) {
        const {port1, port2} = openChannel()
        port = port1
        worker.postMessage({...request, port:port2}, [...transfer, port2])
      } else (port ?? worker).postMessage(request, transfer)
    }
    catch (e) { stop(e); throw e }
  }
  return {
    start(value, transfer = []) {
      if (stopped || id) throw error || Error('simulation already started')
      return new Promise((resolve,reject) => {
        boot = {resolve,reject}
        timer = setTimeout(() => stop(Error('simulation boot timed out')), timeoutMs)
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
      // already completed transfer now, without waiting an extra frame.
      if (port && pending && !completed) {
        const reply = port.poll()
        if (reply) worker.onmessage({data:reply.message})
        if (stopped) throw error
      }
      const fresh = !!completed
      if (fresh) {
        try { commit(time) } catch (e) { stop(e); throw e }
      } else if (pending && performance.now() - pending.started > timeoutMs) {
        stop(Error('simulation stopped responding'))
        throw error
      }
      return {
        id:applied, fresh, ready:!pending, due:!pending && (next == null || time + toleranceMs >= next),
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

// Copy borrowed typed arrays into a transferable packet. The receiver may
// return one bounded block with a later request after it has finished reading.
export class TransferArena {
  buffers = []
  bytes = 0
  offset = 0
  constructor(recycled, blockSize = 65536) {
    if (!Number.isSafeInteger(blockSize) || blockSize <= 0) throw RangeError('Invalid transfer block size')
    this.blockSize = blockSize
    if (recycled?.byteLength) this.current = recycled
  }
  copy(view) {
    const size = view.byteLength
    const start = Math.ceil(this.offset / view.BYTES_PER_ELEMENT) * view.BYTES_PER_ELEMENT
    if (!this.current || start + size > this.current.byteLength) {
      this.current = new ArrayBuffer(Math.max(this.blockSize, size))
      this.offset = 0
    } else this.offset = start
    if (this.offset === 0 && this.buffers.at(-1) !== this.current) this.buffers.push(this.current)
    const target = new view.constructor(this.current, this.offset, view.length)
    target.set(view)
    this.offset += size
    this.bytes += size
    return target
  }
  reusable(limit = 2 * 1024 * 1024) {
    let best
    for (const b of this.buffers)
      if (b.byteLength <= limit && (!best || b.byteLength > best.byteLength)) best = b
    return best
  }
}

// A portable, synchronous numeric step. Only the function travels: keep
// persistent state in the fourth argument, not in a closure on the page.
// The per-host transports never share a mutable view with the solver.
export function createPhysicsSimulation(step, options) {
  if (typeof step !== 'function') throw TypeError('Expected a physics step')
  const source = Function.prototype.toString.call(step)
  const body = `(() => {
    "use strict"
    const step = (${source}), state = Object.create(null)
    return (input, id, time) => {
      const output = step(input, id, time, state)
      if (!(output instanceof Float32Array)) throw TypeError("Expected Float32Array physics output")
      return output
    }
  })()`
  const local = globalThis.__native?.physics
  let endpoint, timer, request, url
  function close() {
    clearTimeout(timer)
    endpoint?.terminate()
    if (url) URL.revokeObjectURL(url)
    endpoint = request = url = undefined
  }
  // JSC has no browser Worker. Poll during boot, then once per frame.
  // The native bridge copies only the selected range of each typed array.
  function poll() {
    if (!request) return
    try {
      const bytes = endpoint.poll()
      if (bytes === null) {
        if (request.id === 0) timer = setTimeout(poll, 1)
        return
      }
      const {id} = request
      request = undefined
      transport.onmessage({data:{id, value:new Float32Array(bytes)}})
    } catch (e) { transport.onerror(e) }
  }
  const transport = {
    terminate: close,
    postMessage(packet) {
      const {value, id, time} = packet
      if (!(value instanceof Float32Array) || !(value.buffer instanceof ArrayBuffer))
        throw TypeError('Expected Float32Array physics input on a private buffer')
      if (local) {
        endpoint ??= local(body)
        endpoint.submit(value, id, time ?? 0)
        request = {id}
        if (id === 0) timer = setTimeout(poll, 1)
      } else {
        if (!endpoint) {
          const script = `const advance = ${body};
            self.onmessage = ({data:{value, id, time}}) => {
              try {
                const result = advance(value, id, time ?? 0)
                // State may retain a view, so transfer a private copy.
                const output = new Float32Array(result)
                self.postMessage({id, value:output}, [output.buffer])
              } catch (e) { self.postMessage({id, error:String(e)}) }
            }`
          url = URL.createObjectURL(new Blob([script], {type:'text/javascript'}))
          endpoint = new Worker(url, {name:'physics'})
          endpoint.onmessage = transport.onmessage
          endpoint.onmessageerror = transport.onmessageerror
          endpoint.onerror = transport.onerror
        }
        const input = new Float32Array(value)
        endpoint.postMessage({id, time, value:input}, [input.buffer])
      }
    }
  }
  const sim = createSimulation(transport, options)
  return {
    start: value => sim.start(value),
    begin(time) { poll(); return sim.begin(time) },
    submit: value => sim.submit(value),
    stop: sim.stop
  }
}
