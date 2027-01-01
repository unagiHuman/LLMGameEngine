// Stage a disposable OpenXR replay. Never modify the SDK product or ship test input.
import {cpSync,copyFileSync,readFileSync,writeFileSync,existsSync} from 'node:fs';
import {join,resolve} from 'node:path';
import assert from 'node:assert/strict';
const product=resolve(process.argv[2]),target=resolve(process.argv[3]);
assert(!existsSync(target),'Choose an unused replay directory');
const path=join(target,'src/index.js');
cpSync(product,target,{recursive:true});
copyFileSync(new URL('./joint-replay.mjs',import.meta.url),join(target,'src/joint-replay.mjs'));
const source=readFileSync(path,'utf8');
assert(source.includes('  stats.updates++;'));
const replay=`
  const n=stats.ticks+1;
  left=right=null;
  focused=true;
  function point(x,y,down){
    const d=scene?.view[55]||2.46;
    const at=new Vector3(.14,-.16,-.3);
    const axis=new Vector3((x*2-1)*d*tanX,(1-y*2)*d*tanY,-d).sub(at).normalize();
    const q=new Quaternion().setFromUnitVectors(new Vector3(0,0,-1),axis);
    right={aim:[...at.add(origin??v().fromArray(head)).toArray(),...q.toArray()],trigger:down?1:0,y:0};
  }
  if(n>=5&&n<=9)point(656/1920,89/1080,n<=8);
  if(n>=50&&n<=85)point(.48,.34+Math.min(34,n-50)*.009,n<=84);
  if(n>=99&&n<=102)point(.595,.496,n<=101);
  if(n>=160&&n<=198)point(.48+.22*(n-160)/38,.50-.11*(n-160)/38,n<=197);
  if(stats.xrGrip?.[32]===6&&lastGrip){
    releasedAt??=n;
    [left,right]=carryHands(lastGrip,n-releasedAt,${process.argv.includes('--drop')});
    stats.afterCarry=stats.xrGrip.slice(33,36);
    stats.carry=stats.xrGrip[44];
  }else if(n>=235&&stats.xrGrip?.[32]&&!releasedAt){
    stats.jointStart??=n;
    const elapsed=n-stats.jointStart;
    [left,right]=replayHands(${process.argv.includes('--hold')?'Math.min(23,elapsed)':'elapsed'},
      stats.xrGrip,scene.view,origin,cameraRig,Vector3,${process.argv.includes('--reach')?'Quaternion':'undefined'});
    lastGrip=left;
    stats.beforeCarry=stats.xrGrip.slice(33,36);
  }
  const stage=stats.xrGrip?.[32]||0;
  const stages=stats.jointStages??=[];
  if(stage!==stages.at(-1)?.[0])stages.push([stage,n,stats.updates]);
  if(stage===6&&!stats.separated){
    stats.separated=stats.xrGrip.slice(43,47);
    stats.handOff=stats.updates;
    stats.cutToHandFrames=stats.handOff-stats.cutFrame;
    stats.cutToHandMs=time-stats.cutTime;
  }
  if(n===230&&scene)stats.beforeJoint=scene.runs.map(r=>textLabels.get(r.image)).filter(Boolean).join(' ');
`;
// Measure the first accepted controller sweep, including worker queueing,
// mesh staging and any missed periods. Phase 3 may never need to be displayed.
const hand='  page.hand?.(leg??sample);';
assert(source.includes(hand));
const timed=source.replace(hand,hand+`
  if(leg?.[13]===1&&stats.cutFrame==null){
    stats.cutFrame=stats.updates;
    stats.cutTime=time;
    stats.immediateFeedback=joint.guide?.crossed===true;
  }`);
writeFileSync(path,"import {replayHands,carryHands} from './joint-replay.mjs';\nlet lastGrip,releasedAt;\n"+timed.replace('  stats.updates++;','  stats.updates++;'+replay));
