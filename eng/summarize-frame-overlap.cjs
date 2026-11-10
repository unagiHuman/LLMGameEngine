// Stage 3b: summarize the existing B stats and C producer loop observations.
const fs = require('fs');
const path = require('path');
const root = process.argv[2];
if (!root) throw Error('Usage: node summarize-frame-overlap.cjs <stage3-run-directory>');
const manifest = JSON.parse(fs.readFileSync(path.join(root, 'manifest.json'), 'utf8'));
const results = manifest.cases.map(c => {
  if (c.status !== 'completed') return {id: c.id, status: c.status, reason: c.reason || null};
  if (c.id.startsWith('b-')) {
    const line = (c.stats || []).find(s => s.includes('mean frame')) || '';
    const m = line.match(/mean frame\s+([\d.]+) ms.*p95 frame\s+([\d.]+) ms/);
    return {id: c.id, status: c.status, meanMs: m ? Number(m[1]) : null, p95Ms: m ? Number(m[2]) : null,
      scope: 'B application frame intervals, 30 wall-clock seconds; animation steps are fixed.'};
  }
  const live = JSON.parse(fs.readFileSync(c.live, 'utf8'));
  const meta = JSON.parse(fs.readFileSync(c.meta, 'utf8'));
  const frames = (live.frameTimings || []).slice().sort((a,b) => a.sequence-b.sequence);
  const freq = live.frameTimingFrequency;
  const cutoff = Math.max(meta.speedAfterCaptureSequence || 0, ...frames.filter(f => f.capture).map(f => f.sequence));
  const candidates = frames.filter(f => f.sequence > cutoff + 2);
  const end = candidates.length ? candidates.at(-1).loopStartTicks : 0;
  const kept = candidates.filter(f => (end-f.loopStartTicks)/freq <= 30);
  const intervals=[];
  for(let i=1;i<kept.length;i++) if(kept[i].sequence===kept[i-1].sequence+1)
    intervals.push((kept[i].loopStartTicks-kept[i-1].loopStartTicks)*1000/freq);
  const sorted=[...intervals].sort((a,b)=>a-b);
  const span=kept.length>1?(kept.at(-1).loopStartTicks-kept[0].loopStartTicks)/freq:0;
  return {id:c.id,status:c.status,samples:intervals.length,meanMs:intervals.length?intervals.reduce((a,b)=>a+b,0)/intervals.length:null,
    p95Ms:sorted.length?sorted[Math.ceil(sorted.length*.95)-1]:null,spanSeconds:span,
    valid:span>=29&&meta.exitCode===0&&meta.pausedClockFrames===0&&live.frameTimingDroppedFrames===0,
    pausedClockFrames:meta.pausedClockFrames,timingDroppedFrames:live.frameTimingDroppedFrames,
    gpuCapacity:live.gpuInFlight?.capacity??null,profileEnabled:live.gpuProfilingEnabled,
    scope:'C producer loop intervals, last 30 seconds after diagnostic capture; not physical scanout.'};
});
fs.writeFileSync(path.join(root,'summary.json'),JSON.stringify({scope:manifest.scope,results},null,2)+'\n');
