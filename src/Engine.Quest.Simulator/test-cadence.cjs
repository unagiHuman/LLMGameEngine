const assert=require('node:assert/strict')
const {cadence}=require('./cadence.cjs')
const rows=[],lines=[]
for(let s=0;s<2;s++){
  const period=s?10000000:13888888
  let time=1234567890123456789n
  for(let i=0;i<35;i++){
    lines.push('time='+time+' period='+period+' flags=ok')
    rows.push([s,i,100,4,i===0||i===34?120:i===31?12:8,period])
    time+=BigInt(period)*(i===32?3n:1n)
  }
}
const log=lines.join('\r\n')
const {csv,sessions:[a,b]}=cadence(log,rows)
assert.equal(a.all.intervals,34)
assert.equal(a.all.overBudget,2)
assert.equal(a.steady.frames,4)
assert.equal(a.steady.intervals,4)
assert.equal(a.steady.maxWorkMs,12)
assert.equal(a.steady.overBudget,0)
assert.equal(b.steady.overBudget,1)
assert.equal(b.steady.workP99Ms,12)
assert.equal(b.steady.longIntervals,1)
assert.equal(b.steady.estimatedSkippedPeriods,2)
assert.equal(b.steady.submissionsPerSecond,4e9/60000000)
assert(csv.includes('0,0,1234567890123456789,13888888,13888888\n'))
assert.equal(cadence(lines[0],rows.slice(0,1)).sessions[0].steady,null)
assert.equal(cadence(log,rows.slice(1)),null)
assert.equal(cadence(log.replace(lines[1],lines[0]),rows),null)
assert.equal(cadence(log.replace('period=13888888','period=1'),rows),null)
console.log('XR cadence, startup/readback, skipped periods, clock precision and restart passed')
