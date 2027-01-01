import assert from 'node:assert/strict'
import {createSimulation} from './native-input.mjs'

class Manual {
  calls = []
  postMessage(data, transfer) { this.calls.push(structuredClone(data, {transfer})) }
  reply(value, id = this.calls.at(-1).id) { this.onmessage({data:{value,id}}) }
  terminate() { this.stopped = true }
}
function setup(options) {
  const worker = new Manual(), seen = []
  const sim = createSimulation(worker, {apply:(data, id) => seen.push([id,data]), ...options})
  const boot = sim.start('initial')
  return {worker,sim,seen,boot}
}
const {worker,sim,seen,boot} = setup()
worker.reply('loaded')
await boot
assert.equal(sim.begin(10).due,true)
const transfer = new ArrayBuffer(32)
assert(sim.submit(transfer,[transfer]))
assert.equal(transfer.byteLength,0)
assert.equal(sim.begin(24).ready,false)
assert.equal(sim.submit('rejected'),false)
worker.reply('frame 1')
// No mutation between views. Exactly one commit on the next begin.
assert.deepEqual(seen,[[0,'loaded']])
const next = sim.begin(25)
assert(next.fresh && next.ready && !next.due && next.ageMs === 15 && next.phase === 0)
assert.equal(sim.begin(38).due,true)
assert.deepEqual(seen,[[0,'loaded'],[1,'frame 1']])
assert(sim.submit('frame 2'))
for(let i=40;i<1000;i+=14) {
  assert.equal(sim.begin(i).id,1)
  assert.equal(sim.submit('extra'),false)
}
assert.equal(worker.calls.length,3)
worker.reply('late')
assert.equal(sim.begin(1001).id,2)
assert.equal(sim.begin(0).ageMs,0)
assert(sim.submit('frame 3'))
worker.reply('stale',1)
assert.throws(()=>sim.begin(20),/sequence/)
assert(worker.stopped)
const bad=setup()
bad.worker.onerror({message:'boom'})
await assert.rejects(bad.boot,/boom/)
const closed=setup()
closed.sim.stop()
await assert.rejects(closed.boot,/closed/)
const crashed=setup({apply(){throw Error('submit failed')}})
crashed.worker.reply(null)
await assert.rejects(crashed.boot,/submit failed/)
const hung=setup({timeoutMs:10})
await assert.rejects(hung.boot,/timed out/)
assert(hung.worker.stopped)
assert.throws(()=>createSimulation(new Manual(),{apply(){},hz:0}))
const link=setup({direct:true})
const port=link.worker.calls[0].port
link.worker.reply('ready')
await link.boot
link.sim.begin(10)
assert(link.sim.submit('motion'))
const {receiveMessageOnPort}=await import('node:worker_threads')
assert.deepEqual(receiveMessageOnPort(port).message,{id:1,time:10,value:'motion'})
port.postMessage({id:1,value:'motion applied'})
assert.equal(link.seen.length,1)
assert.equal(link.sim.begin(24).fresh,true)
assert.deepEqual(link.seen.at(-1),[1,'motion applied'])
assert.equal(link.sim.begin(38).fresh,false)
port.close()
link.sim.stop()
console.log('XR simulation snapshot tests passed')
