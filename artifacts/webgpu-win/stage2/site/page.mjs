import {renderer} from './render.mjs';

const args = new URLSearchParams(location.search);
const verify = args.has('verify');
const count = Number(args.get('count') ?? 4096);
const byId = id => document.getElementById(id);
const nextFrame = () => new Promise(resolve => requestAnimationFrame(resolve));
const status = byId('status');
const errors = [];
const result = {status:'running',count,tick:0,expected:null,actual:null,hashMatch:false,
  frames:0,gpuMs:null,gpuReason:null,validationErrors:[],errors};
let m, stopped = false;

function finish(error) {
  if (stopped) return;
  stopped = true;
  if (error) errors.push(String(error));
  if (errors.length || result.validationErrors.length) {
    result.status='failed';
    status.className='bad';
    status.textContent='失敗　'+[...errors,...result.validationErrors].join(' / ');
    console.error('BOIDS_WEBGPU_ERROR',status.textContent);
  } else {
    result.status='verified';
    status.textContent='検証成功　448 刻み一致・60 フレーム描画';
  }
  m?._boids_dispose();
  if (verify) console.log('BOIDS_WEBGPU_VERIFY',JSON.stringify(result));
}

function median(values) {
  const sorted = values.toSorted((a,b)=>a-b);
  const mid = sorted.length>>1;
  return sorted.length%2 ? sorted[mid] : (sorted[mid-1]+sorted[mid])/2;
}

async function main() {
  if (![1024,4096,16384,32768].includes(count)) throw Error('匹数の指定が不正です');
  byId('count').textContent=count.toLocaleString('ja-JP');
  for (const a of document.querySelectorAll('nav a')) {
    if (Number(new URL(a.href).searchParams.get('count'))===count) a.setAttribute('aria-current','page');
    if (verify) a.href+='&verify';
  }
  m = await window.createBoids();
  if (!m._boids_init(count)) throw Error('群れの初期化失敗');
  if (!navigator.gpu) throw Error('WebGPU を利用できません');
  const adapter = await navigator.gpu.requestAdapter();
  if (!adapter) throw Error('WebGPU アダプターなし');
  const timed = verify && adapter.features.has('timestamp-query');
  if (verify && !timed) result.gpuReason='アダプターが timestamp-query 非対応';
  const device = await adapter.requestDevice({requiredFeatures:timed ? ['timestamp-query'] : []});
  device.lost.then(info => finish('WebGPU デバイス喪失 '+info.message));
  device.addEventListener('uncapturederror',e => {
    if (e.error instanceof GPUValidationError) result.validationErrors.push(e.error.message);
    finish(e.error.message);
  });
  if (verify) device.pushErrorScope('validation');
  try {
    const draw = await renderer(device,document.querySelector('canvas'),count,m._boids_side(),timed);
    const recent = [];
    function update(ms) {
      const steps = m._boids_update(ms);
      if (steps<0) throw Error('時刻または更新のエラー');
      for (let i=0; i<steps; i++) {
        recent.push(m._boids_step_ms(i));
        if (recent.length>64) recent.shift();
      }
      result.tick=m._boids_tick();
      byId('tick').textContent=result.tick;
      byId('steps').textContent=steps;
      byId('drop').textContent=m._boids_dropped_ms().toFixed(2)+' ms';
      byId('median').textContent=recent.length ? median(recent).toFixed(3)+' ms' : '—';
      return steps;
    }
    async function frame(measure) {
      const ptr = m._boids_frame();
      if (!ptr) throw Error('行列の書き出し失敗');
      return draw(m.HEAPF32,ptr,measure);
    }
    if (!verify) {
      status.textContent='観測中';
      while (!stopped) {
        const ms = await nextFrame();
        if (stopped) break;
        update(ms);
        await frame(false);
      }
      return;
    }

    const response = await fetch('./hashes.json');
    if (!response.ok) throw Error('基準値の読込失敗');
    result.expected=(await response.json())[count];
    if (!/^[0-9A-F]{64}$/.test(result.expected)) throw Error('基準値が不正です');
    // Exactly 448 ticks regardless of browser refresh rate. Time the last 60 draws.
    const gpu = [], step = [], write = [];
    update(0);
    for (let tick=1; tick<=448; tick++) {
      const measure = tick>388;
      if (measure || tick%4===1) await nextFrame();
      if (stopped) return;
      if (update((tick+.5)*15.625)!==1) throw Error('検証の刻み数が不正です');
      status.textContent='検証中　'+tick+' / 448';
      if (measure) {
        step.push(m._boids_step_ms(0));
        const t = performance.now();
        const ptr = m._boids_frame();
        write.push(performance.now()-t);
        if (!ptr) throw Error('行列の書き出し失敗');
        const duration = await draw(m.HEAPF32,ptr,true);
        if (timed) gpu.push(duration);
        result.frames++;
      } else if (tick%4===0) await frame(false);
    }
    const hash = m._boids_hash();
    if (!hash) throw Error('保存状態の取得失敗');
    result.actual=m.UTF8ToString(hash);
    result.hashMatch=result.actual===result.expected;
    if (!result.hashMatch || result.tick!==448) errors.push('保存状態または Tick が不一致');
    if (result.frames!==60 || (timed && gpu.length!==60)) errors.push('描画の標本数が不正です');
    result.stepMedianMs=median(step);
    result.writeMedianMs=median(write);
    if (timed) result.gpuMs={median:median(gpu),samples:gpu};
    await device.queue.onSubmittedWorkDone();
  } finally {
    if (verify) {
      const validation = await device.popErrorScope();
      if (validation) result.validationErrors.push(validation.message);
    }
  }
  finish();
}
main().catch(finish);
