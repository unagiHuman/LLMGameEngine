import {cases, describe, times, verify} from './stats.mjs';

const status = document.getElementById('status');
const output = document.getElementById('result');
const progress = document.getElementById('progress');
const focus = () => ({visibilityState:document.visibilityState,hasFocus:document.hasFocus()});
const report = {status:'running',userAgent:navigator.userAgent, ...focus(),foreground:true,
  events:[], results:[], errors:[]};
function observe() {
  const state = focus();
  if (state.visibilityState!=='visible' || !state.hasFocus) report.foreground=false;
  return state;
}
function record(event) {
  report.events.push({event:event.type,ms:performance.now(),...observe()});
}
const listeners = [[document,'visibilitychange'],[window,'focus'],[window,'blur']];
for (const [target,name] of listeners) target.addEventListener(name,record);
const show = () => { output.textContent=JSON.stringify(report,null,2); };
const pause = () => new Promise(resolve=>setTimeout(resolve,0));
observe();
try {
  const response = await fetch('./hashes.json',{cache:'no-store'});
  if (!response.ok) throw Error('基準値の読み込み失敗 '+response.status);
  const references = await response.json();
  for (const [name,count] of Object.entries(cases)) {
    const before=observe();
    status.textContent=name+' を準備中';
    await pause();
    const start=performance.now();
    const m=await globalThis.createHerd();
    const check = code => {
      if (code<0) throw Error(m.UTF8ToString(m._herd_error()));
      return code;
    };
    try {
      check(m._herd_init(count));
      check(m._herd_tick(0));
      const firstMs=performance.now()-start;
      const pageFirstMs=performance.now();
      async function advance(replay) {
        let last=performance.now(), n=replay ? 0 : 1;
        while (!check(m._herd_tick(replay))) {
          n++;
          if (performance.now()-last < 200) continue;
          observe();
          status.textContent=name+(replay?' 再開後 ':' ')+n+' 刻み';
          await pause();
          last=performance.now();
        }
      }
      await advance(0);
      if (name==='tour') {
        check(m._herd_load());
        await advance(1);
      }
      const ptr=m._herd_result();
      if (!ptr) check(-1);
      const data=JSON.parse(m.UTF8ToString(ptr));
      const errors=verify(name,data,references[name]);
      report.errors.push(...errors.map(e=>name+' '+e));
      const {step,bridge,firstUs,peakBytes,imported,...details}=data;
      await pause();
      const result={name,before,after:observe(),firstMs,pageFirstMs,heapBytes:m.HEAPU8.byteLength,
        ...describe(times(data)),...details,verified:!errors.length};
      report.results.push(result);
      progress.value=report.results.length;
      show();
      console.log('HERD_CASE', JSON.stringify(result));
    } finally { m._herd_dispose(); }
  }
} catch (err) {
  report.errors.push(String(err));
} finally {
  for (const [target,name] of listeners) target.removeEventListener(name,record);
  report.end=observe();
  report.status=report.errors.length || report.results.length!==4 ? 'failed':'verified';
  status.textContent=(report.status==='verified'?'4 条件の照合が完了しました。':'検証に失敗しました。')+
    (report.foreground?'':' 前面を外れたため、時間は再計測してください。');
  show();
  console.log('HERD_STAGE3', JSON.stringify(report));
}
