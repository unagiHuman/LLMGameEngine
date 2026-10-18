// Dependency-free simulation/input regression. Canvas is mocked; this is not a human playtest.
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const html=fs.readFileSync(__dirname+'/index.html','utf8');
const source=html.match(/<script>([\s\S]*?)<\/script>/)[1];
new vm.Script(source);const results=[];
function check(name,fn){fn();results.push({name,passed:true});}
function harness(){
 const elements={},listeners={},docListeners={};let callback,time=0;
 function element(id){return {id,tagName:'DIV',textContent:'',style:{},open:false,handlers:{},classList:{add(){},remove(){}},focus(){},addEventListener(n,f){this.handlers[n]=f;},setPointerCapture(){},getBoundingClientRect(){return{left:0,top:0,width:960,height:540};},getContext(){return new Proxy({createLinearGradient(){return{addColorStop(){}};},createRadialGradient(){return{addColorStop(){}};}},{get(t,k){return k in t?t[k]:()=>{};},set(t,k,v){t[k]=v;return true;}});}};}
 const win={addEventListener(n,f){listeners[n]=f;}};
 const script=source.replace('requestAnimationFrame(frame);\n})();','window.test={world:()=>world,metrics:()=>metrics,entry,covered,joy:()=>joy}; requestAnimationFrame(frame);\n})();');
 vm.runInNewContext(script,{document:{getElementById(id){return elements[id]??(elements[id]=element(id));},addEventListener(n,f){docListeners[n]=f;}},window:win,performance:{now(){return time;}},requestAnimationFrame(fn){callback=fn;},Math,Array,Set,console});
 const api={elements,win,listeners,get w(){return win.test.world();},frames(n,ms=1000/60){for(let i=0;i<n;i++){time+=ms;callback(time);}},key(code,repeat=false){listeners.keydown({code,repeat,preventDefault(){}});},up(code){listeners.keyup({code});},click(x,y,button=0){elements.river.handlers.pointerdown({button,pointerType:'mouse',clientX:x,clientY:y,preventDefault(){}});},point(x,y){elements.river.handlers.pointermove({pointerType:'mouse',clientX:x,clientY:y});},start(calm=false){elements[calm?'mode-off':'start'].onclick();}};
 api.frames(1);return api;
}
check('start, fixed clock, movement and readable telemetry',()=>{const h=harness();h.start();h.key('KeyD');h.frames(60);h.up('KeyD');assert(Math.abs(h.w.player.x-317)<.01);h.elements.report.onclick();assert(JSON.parse(h.elements['metrics-json'].textContent).currentRun.path.length>0);});
check('quiet movement is slower for the same duration',()=>{const h=harness();h.start();h.key('ShiftLeft');h.key('KeyD');h.frames(60);assert(Math.abs(h.w.player.x-225)<.01);assert(h.w.sneakTime>.99);});
check('player cannot cross the rock footprint',()=>{const h=harness();h.start();h.w.player.x=280;h.w.player.y=280;h.key('KeyD');h.frames(60);assert(h.w.player.x<=285.01);});
check('the rock blocks sight and the first spear contact',()=>{const h=harness();h.start(true);const f=h.w.fish;Object.assign(h.w.player,{x:730,y:413});Object.assign(f,{x:872,y:413,homeX:872,homeY:413});assert(h.win.test.covered(h.w.player,f));h.click(872,413);h.frames(25);assert.equal(h.w.caught,0);assert(h.w.events.some(e=>e.type==='miss'&&e.reason==='rock'));});
check('click never instantly catches; aim is frozen and moving tip catches later',()=>{const h=harness();h.start(true);Object.assign(h.w.fish,{x:300,y:420,homeX:300,homeY:420});h.click(300,420);assert.equal(h.w.caught,0);h.point(50,50);h.frames(1);assert.equal(h.w.caught,0);assert.equal(h.w.shot.b.x,315);h.frames(30);assert.equal(h.w.caught,1);assert(h.w.ended);assert.equal(h.win.test.metrics()[0].outcome,'caught');});
check('finite reach cannot catch a distant fish',()=>{const h=harness();h.start(true);h.click(669,260);h.frames(30);assert.equal(h.w.caught,0);assert(h.w.events.some(e=>e.type==='miss'));});
check('recovery prevents an extra thrust',()=>{const h=harness();h.start(true);h.click(500,420);h.frames(10);assert(h.w.shot.resolved);h.click(500,420);h.frames(1);assert.equal(h.w.attempts,1);h.frames(20);h.click(500,420);h.frames(1);assert.equal(h.w.attempts,2);});
check('right mouse and repeated Space do not shoot',()=>{const h=harness();h.start();h.click(300,420,2);h.key('Space',true);h.frames(10);assert.equal(h.w.attempts,0);});
check('pause and focus loss clear pending/held input and freeze time',()=>{const h=harness();h.start();h.key('KeyD');h.click(300,420);h.listeners.blur();const t=h.w.tick;h.frames(120);assert.equal(h.w.tick,t);h.click(300,420);h.elements.pause.onclick();h.frames(10);assert.equal(h.w.attempts,0);assert.equal(h.w.player.x,160);});
check('30, 60 and 144 render FPS produce identical simulation',()=>{const samples=[30,60,144].map(fps=>{const h=harness();h.start(true);h.key('KeyD');h.frames(fps,fps===30?1000/30:1000/fps);return JSON.stringify({tick:h.w.tick,p:h.w.player,f:h.w.fish,path:h.w.path});});assert.equal(samples[0],samples[1]);assert.equal(samples[1],samples[2]);});
check('reactive/calm use the same untouched starting environment and far patrol',()=>{const a=harness(),b=harness();a.start();b.start(true);a.frames(120);b.frames(120);assert.deepEqual(JSON.parse(JSON.stringify(a.w.fish)),JSON.parse(JSON.stringify(b.w.fish)));assert.equal(b.w.fish.alert,0);});
check('reactive fish warn and escape from a noisy visible approach',()=>{const h=harness();h.start();Object.assign(h.w.player,{x:610,y:260});h.key('KeyD');h.frames(150);assert(h.w.events.some(e=>e.type==='fish_watch'||e.type==='fish_spooked'));assert(h.w.events.some(e=>e.type==='fish_spooked'));});
check('relative segment catches a fast crossing fish without tunnelling',()=>{const h=harness(),t=h.win.test.entry({x:0,y:0},{x:100,y:0},{x:80,y:0},{x:20,y:0},5);assert(t>0&&t<1);});
check('reset and mode switch retain interrupted attempts with a bounded history',()=>{const h=harness();h.start();h.frames(5);h.elements['mode-off'].onclick();assert.equal(h.win.test.metrics()[0].outcome,'interrupted');assert.equal(h.win.test.metrics()[0].reason,'mode-change');for(let i=0;i<30;i++)h.elements.reset.onclick();assert.equal(h.win.test.metrics().length,24);assert.equal(h.w.tick,0);});
check('90 seconds ends once and produces a timeout record',()=>{const h=harness();h.start(true);h.frames(360,250);assert.equal(h.w.tick,10800);assert(h.w.ended);assert.equal(h.win.test.metrics().at(-1).outcome,'timeout');h.frames(10);assert.equal(h.win.test.metrics().length,1);});
check('touch chooses aim without firing and the jab button fires once',()=>{const h=harness();h.start(true);h.elements.river.handlers.pointerdown({button:0,pointerType:'touch',clientX:300,clientY:420,preventDefault(){}});h.frames(1);assert.equal(h.w.attempts,0);h.elements.jab.onclick();h.elements.jab.onclick();h.frames(1);assert.equal(h.w.attempts,1);});
check('cancelling the movement stick releases movement',()=>{const h=harness();h.start(true);const s=h.elements.stick.handlers;s.pointerdown({pointerId:7,clientX:900,clientY:270,preventDefault(){}});h.frames(10);assert(h.w.player.x>160);s.pointercancel({pointerId:7});const x=h.w.player.x;h.frames(10);assert.equal(h.w.player.x,x);});
check('all WASD/arrows move in screen directions independently of mouse aim',()=>{
 for(const [key,dx,dy] of [['KeyW',0,-1],['ArrowUp',0,-1],['KeyS',0,1],['ArrowDown',0,1],['KeyA',-1,0],['ArrowLeft',-1,0],['KeyD',1,0],['ArrowRight',1,0]])for(const [ax,ay] of [[800,50],[50,500],[800,500]]){
  const h=harness();h.start(true);h.point(ax,ay);const p={...h.w.player};h.key(key);h.frames(6);h.up(key);
  const x=h.w.player.x-p.x,y=h.w.player.y-p.y;assert(dx?x*dx>0:Math.abs(x)<1e-8);assert(dy?y*dy>0:Math.abs(y)<1e-8);
  assert(Math.abs(Math.cos(h.w.player.facing)-dx)<1e-8);assert(Math.abs(Math.sin(h.w.player.facing)-dy)<1e-8);
 }
});
check('moving the mouse while idle does not rotate the body',()=>{const h=harness();h.start(true);h.key('KeyW');h.frames(6);h.up('KeyW');const facing=h.w.player.facing;h.point(900,500);h.frames(6);assert.equal(h.w.player.facing,facing);assert.equal(h.w.player.moving,false);});
check('an obstructed direction reports why movement stopped',()=>{const h=harness();h.start(true);Object.assign(h.w.player,{x:284.9,y:280});h.key('KeyD');h.frames(2);assert(h.w.player.blocked);assert(h.elements['direction-hud'].textContent.includes('停止'));});
const report={status:'passed',scope:'Node VM + mock Canvas; browser, touch hardware and fun are separate',humanEvaluation:'not-performed',checks:results};
if(process.argv[2])fs.writeFileSync(process.argv[2],JSON.stringify(report,null,2)+'\n');
console.log('PASS: '+results.length+' meaningful input/simulation boundary checks');
