// Host lifecycle, used by both shipped games and the delayed-operation regression tests.
export class PlaybackGate {
  focused=true; paused=false; previewing=false; phase='open'; reason=null; epoch=0; tail=Promise.resolve();
  constructor(onError=()=>{}) { this.onError=onError; }
  get running() { return this.phase==='open'&&this.focused&&!this.paused&&!this.previewing; }
  get state() { return this.phase!=='open'?this.phase:!this.focused?'paused':this.previewing?'previewing':this.paused?'paused':'running'; }
  focus(active) { if(this.phase!=='open')return;this.focused=active;if(!active){this.epoch++;this.paused=true;this.reason='focus-lost';} }
  pause(reason='user') { this.paused=true;this.reason=reason; }
  toggle() { if(!this.focused||this.phase!=='open')return;this.paused=!this.paused;this.reason=this.paused?'user':null; }
  enqueue(fn,{interactive=false}={}) {
    if(this.phase!=='open')return Promise.resolve();
    const stamp=this.epoch;
    const next=this.tail.then(()=>{if(this.phase!=='open'||interactive&&(stamp!==this.epoch||!this.focused))return;return fn();});
    this.tail=next.catch(e=>{if(this.phase==='open')this.onError(e);});return next;
  }
  close(cleanup) {
    if(this.phase!=='open')return this.tail;
    this.phase='closing';this.epoch++;this.pause('close');
    const final=this.tail.then(async()=>{await cleanup();this.phase='closed';});
    this.tail=final.catch(e=>{this.phase='closed';this.onError(e);});return this.tail;
  }
}

export class GameSaveStore {
  constructor(storage,{gameId,saveSchema,sourceHash}) { this.storage=storage;this.identity={gameId,saveSchema,sourceHash};this.key=`code-game:${gameId}:save:${saveSchema}`; }
  save(payload) { this.storage.setItem(this.key,JSON.stringify({...this.identity,payload})); }
  load() {
    const raw=this.storage.getItem(this.key);if(raw===null)throw new Error('SAVE_NOT_FOUND');
    let value;try{value=JSON.parse(raw);}catch{throw new Error('SAVE_CORRUPT');}
    if(value.gameId!==this.identity.gameId||value.saveSchema!==this.identity.saveSchema||typeof value.payload!=='string')throw new Error('SAVE_INCOMPATIBLE');
    return value.payload;
  }
}
export const memoryStorage=()=>{const values=new Map();return {getItem:key=>values.get(key)??null,setItem:(key,value)=>values.set(key,value),removeItem:key=>values.delete(key)};};

const gameKeys=new Set(['KeyA','KeyD','KeyW','KeyS','ArrowLeft','ArrowRight','ArrowUp','ArrowDown','ShiftLeft','ShiftRight','Space','Enter','Backspace','Digit1','Digit2']);
export function gameKey(event) {
  if(event.target?.isContentEditable||/^(INPUT|TEXTAREA|SELECT)$/.test(event.target?.tagName??''))return null;
  if(gameKeys.has(event.code))return event.code;
  return ({a:'KeyA',d:'KeyD',w:'KeyW',s:'KeyS',ArrowLeft:'ArrowLeft',ArrowRight:'ArrowRight',ArrowUp:'ArrowUp',ArrowDown:'ArrowDown',Shift:'ShiftLeft',' ':'Space',Enter:'Enter',Backspace:'Backspace','1':'Digit1','2':'Digit2'})[event.key?.length===1?event.key.toLowerCase():event.key]??null;
}

export async function withIsolatedGame(create,run) {
  const game=await create();
  try { return await run(game,memoryStorage()); }
  finally { game.dispose(); }
}

// The same input collector is used by keyboard, touch buttons and the canvas.
export class GameInput {
  held=new Set(); tapped=new Set(); presses=[]; pointer={x:32768,y:32768,inside:false}; sequence=0;
  down(key,running) { this.held.add(key);if(running)this.tapped.add(key); }
  up(key) { this.held.delete(key); }
  clear() { this.held.clear();this.tapped.clear();this.presses.length=0; }
  point(clientX,clientY,rect) {
    const x=(clientX-rect.left)/rect.width,y=(clientY-rect.top)/rect.height;
    this.pointer={x:Math.round(Math.max(0,Math.min(1,x))*65535),y:Math.round(Math.max(0,Math.min(1,y))*65535),inside:x>=0&&x<=1&&y>=0&&y<=1};
    return {...this.pointer};
  }
  press(aim,running,cameraRevision=0) {
    if(running&&this.pointer.inside) this.presses.push({sequence:++this.sequence,aim:{...aim,...(aim.origin?{origin:{...aim.origin}}:{})},pointer:{...this.pointer},cameraRevision});
  }
  take() {
    const down=k=>this.held.has(k)||this.tapped.has(k);
    const movement={x:+(down('KeyD')||down('ArrowRight'))-+(down('KeyA')||down('ArrowLeft')),z:+(down('KeyW')||down('ArrowUp'))-+(down('KeyS')||down('ArrowDown')),dash:down('ShiftLeft')||down('ShiftRight')};
    this.tapped.clear();return {...movement,primary:this.presses.shift()??null,pointer:{...this.pointer}};
  }
}
// Closed hosts retain their terminal report; never query a disposed WASM instance.
export function hostFocus(gate,input,active,refresh) {
  if(gate.phase!=='open')return;
  input.clear();gate.focus(active);refresh();
}
