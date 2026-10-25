const f = Math.fround;
const finite = x => Number.isFinite(x) && Number.isFinite(f(x));
const fail = () => new Error('WEBGPU_VIEW_CAMERA');

/** Same fixed partial-pivot double inverse and final float rounding as RenderViewMatrixInverse. */
export function currentViewUniforms(frame, width, height) {
  const u = frame?.uniform;
  if (!Array.isArray(u) || u.length !== 52 || !u.every(finite)
      || !Number.isInteger(width) || !Number.isInteger(height) || width < 1 || height < 1 || width > 4096 || height > 4096) throw fail();
  const values = u.map(f);
  const rows = Array.from({length:4}, (_,r) => [...values.slice(r*4,r*4+4), ...Array.from({length:4},(_,c)=>Number(r===c))]);
  for (let column=0;column<4;column++) {
    let pivot=column;
    for (let row=column+1;row<4;row++) if (Math.abs(rows[row][column])>Math.abs(rows[pivot][column])) pivot=row;
    const divisor=rows[pivot][column]; if (divisor===0 || !Number.isFinite(divisor)) throw fail();
    [rows[column],rows[pivot]]=[rows[pivot],rows[column]];
    for(let lane=column+1;lane<8;lane++) rows[column][lane]/=divisor;
    rows[column][column]=1;
    for(let row=0;row<4;row++) if(row!==column) {
      const factor=rows[row][column];
      for(let lane=column+1;lane<8;lane++) { const product=factor*rows[column][lane]; rows[row][lane]-=product; }
      rows[row][column]=0;
    }
  }
  const inverse=rows.flatMap(row=>row.slice(4).map(f)); if(!inverse.every(finite)) throw fail();
  const direction=values.slice(36,39);
  const squared=f(f(f(direction[0]*direction[0])+f(direction[1]*direction[1]))+f(direction[2]*direction[2]));
  if(!finite(squared)||squared<1e-8||![0,1].includes(values[39]))throw fail();
  const length=f(Math.sqrt(squared)),forward=direction.map(x=>f(-f(x/length)));
  if(!forward.every(finite))throw fail();
  return new Float32Array([...inverse,...values.slice(32,35),width,...forward,height,...values.slice(0,16),values[39],0,0,0]);
}

export function writeCurrentView(target, offset, count, view) {
  if(count===24){ target.set(view.subarray(0,24),offset);target[offset+19]=0;target[offset+23]=0; }
  else if(count===44)target.set(view,offset);
  else if(count!==0)throw new Error('WEBGPU_VIEW_ABI');
}
