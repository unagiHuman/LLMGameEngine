// Use predicted display times, not process wall time (which includes loading).
// Never span xrBeginSession boundaries or assume that a period is 1/72 s.
function describe(rows) {
  if(!rows.length)return null
  const times=rows.map(r=>r.work).sort((a,b)=>a-b)
  const intervals=rows.filter(r=>r.delta!==null)
  const ns=intervals.reduce((total,r)=>total+r.delta,0)
  return {
    frames:rows.length,intervals:intervals.length,
    submissionsPerSecond:ns?intervals.length*1e9/ns:null,
    workP95Ms:times[Math.ceil(times.length*.95)-1],
    workP99Ms:times[Math.ceil(times.length*.99)-1],maxWorkMs:times.at(-1),
    overBudget:rows.filter(r=>r.work*1e6>r.period).length,
    longIntervals:intervals.filter(r=>r.delta>1.5*r.period).length,
    estimatedSkippedPeriods:intervals.reduce((n,r)=>n+Math.max(0,Math.round(r.delta/r.period)-1),0)
  }
}

function cadence(log,timing){
  const clocks=[...log.matchAll(/^time=(-?\d+) period=(\d+) flags=/gm)]
  if(clocks.length!==timing.length)return null
  const sessions=[],csv=['session,frame,predictedNs,periodNs,nextIntervalNs']
  for(let i=0;i<timing.length;i++){
    const [s,frame,,gpu,work,period]=timing[i]
    if(!Number.isFinite(work)||!Number.isFinite(gpu)||!Number.isSafeInteger(period)||period<=0||
        +clocks[i][2]!==period||s<0||frame!==(sessions[s]?.length??0))return null
    const predicted=clocks[i][1]
    const delta=timing[i+1]?.[0]===s?Number(BigInt(clocks[i+1][1])-BigInt(predicted)):null
    if(delta!==null&&(!Number.isSafeInteger(delta)||delta<=0))return null
    ;(sessions[s]??=[]).push({work,period,delta})
    csv.push([s,frame,predicted,period,delta].join(','))
  }
  return {csv:csv.join('\n')+'\n',sessions:sessions.map(rows=>({
    all:describe(rows),
    // Keep startup and synchronous final eye readback visible in "all".
    steady:describe(rows.slice(30,-1))
  }))}
}
module.exports={cadence}
