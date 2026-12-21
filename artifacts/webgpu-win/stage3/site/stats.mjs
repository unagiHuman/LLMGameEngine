export const cases = {'stride-30k':30000, 'stride-70k':70000, 'stride-100k':100000, tour:0};

export function stats(values) {
  const x = values.slice().sort((a,b) => a-b);
  const n = x.length;
  if (!n || !x.every(v => Number.isFinite(v) && v >= 0)) throw Error('不正な時間');
  return {median:(x[(n-1)>>1]+x[n>>1])/2, p95:x[Math.ceil(.95*n)-1], max:x[n-1]};
}

// Sum each pair before sorting the samples.
export function times(d) {
  const ms = a => a.slice(d.warmup).map(v => v*1000/d.frequency);
  const step = ms(d.step), bridge = ms(d.bridge);
  return {step, bridge, total:step.map((v,i)=>v+bridge[i])};
}

export function describe(series) {
  return Object.fromEntries(Object.entries(series).map(([key,x]) => [key,stats(x)]));
}

export function verify(name, d, expected, cross=false) {
  const tour = name === 'tour';
  const errors = [];
  const check = (ok, key) => { if (!ok) errors.push(key); };
  check(d.threads === 1 && d.writeThreads === 1, 'スレッド数');
  check(d.route === (tour?'tour':'stride') && d.start === (cases[name] || 30000), '台本・初期数');
  check(d.warmup === (tour?0:64), '準備区間');
  check(d.tick === (tour?Number(Object.keys(expected).at(-1)):448), '終了刻み');
  check(Number.isSafeInteger(d.tick) && d.tick>0 && d.tick<=135*64, '長さ');
  check(d.frequency>0 && [d.step,d.bridge].every(a => a.length === d.tick &&
    a.every(v => Number.isSafeInteger(v) && v>=0)), '時間列');
  if (tour) {
    check(d.page === 'Results' && d.goal>0 && d.finish === 200, 'ゴール');
    check(d.bridgeTicks>0 && d.ballTicks>0 && d.wallHits>0, '橋・球・石垣');
    check(d.savedTick>0 && d.savedTick<d.tick && d.savedTick%64===0 && d.savedBytes>0,'途中保存');
  }
  const ticks = [];
  for (let t=64; t<Math.min(d.tick,135*64); t+=64) ticks.push(t);
  ticks.push(d.tick);
  function compare(key, wanted) {
    const actual = d[key];
    check(Object.keys(actual).length === wanted.length, key+' 件数');
    const fail = wanted.find(t => !/^[0-9A-F]{64}$/.test(actual[t]) || actual[t]!==expected[t]);
    if (fail!==undefined) errors.push(key+' 刻み '+fail+' '+actual[fail]+' / '+expected[fail]);
  }
  check(Object.keys(expected).length===ticks.length,'基準件数');
  compare('hashes',ticks);
  const resume = tour ? ticks.filter(t => t>=d.savedTick) : [];
  compare('local',resume);
  compare('imported',cross ? resume : []);
  if (tour && cross) check(d.fromWin===expected[d.savedTick],'Windows 保存ファイル');
  return errors;
}
