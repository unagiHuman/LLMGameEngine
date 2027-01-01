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
const advance=Number(process.argv.find(p=>p.startsWith('--advance='))?.slice(10)??0);
assert(Number.isInteger(advance)&&advance>=0&&advance<=8);
const replay=`
  const far=${process.argv.includes('--far')};
  let n=stats.ticks+1;
  if(far&&n>=49){
    if(n===49||n===136)stats.turnAt=n;
    if(n>=223)n-=174;else n=-n;
  }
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
  if(n<0&&-n-stats.turnAt<=1)point(.13,.505,-n===stats.turnAt);
  if(n>=50&&n<=85)point(far ? .52 : .48,.34+Math.min(34,n-50)*.009,n<=84);
  if(n>=99&&n<=102)point(far ? .405 : .595,.496,n<=101);
  if(n>=160&&n<=198)point(far ? .52-.22*(n-160)/38 : .48+.22*(n-160)/38,.50-.11*(n-160)/38,n<=197);
  // Count display frames, including frames where the worker did not reply.
  const phase=stats.xrGrip?.[32];
  if(phase===1&&stats.readyFrame==null){
    stats.readyFrame=stats.updates;
    stats.readyGrains=stats.xrGrip[48];
    stats.hipLoadMs=stats.xrGrip[52];
    stats.advance=${advance};
    stats.startCollections=stats.xrGrip[54];
    stats.startKiB=stats.xrGrip[55];
    stats.startFullGC=stats.xrGrip[56];
  }
  if(stats.readyFrame!=null&&!stats.handOff){
    if(stats.startCollections!=null){
      stats.jointCollections=stats.xrGrip[54]-stats.startCollections;
      stats.jointAllocatedKiB=stats.xrGrip[55]-stats.startKiB;
      if(stats.startFullGC!=null)stats.jointFullGC=stats.xrGrip[56]-stats.startFullGC;
    }
    if(stats.lastJointTick!==stats.ticks){
      if(stats.lastReply!=null)stats.maxReplyGapMs=Math.max(stats.maxReplyGapMs||0,time-stats.lastReply);
      stats.lastJointTick=stats.ticks;stats.lastReply=time;
    }
  }
  if(phase===1||phase===2){
    if(stats.physicsMs>(stats.maxJointWorkMs||0)){
      stats.maxJointWorkMs=stats.physicsMs;
      stats.maxJointWorkFrame=stats.updates;
      stats.peakRelativeFrame=stats.updates-stats.readyFrame;
    }
    if(stats.xrGrip[48]&&!stats.firstPrepared)stats.firstPrepared=stats.updates;
    if(phase===2&&stats.grabFrame==null&&stats.pressFrame!=null){
      stats.grabFrame=stats.updates;
      stats.grabMs=time-stats.pressTime;
    }
  }
  // Move on the very next display update regardless of worker progress.
  if(stats.cutFrame&&lastGrip){
    releasedAt??=stats.cutFrame;
    const t=stats.updates-releasedAt;
    [left,right]=carryHands(lastGrip,t,${process.argv.includes('--drop')}&&t>=95);
    if(${process.argv.includes('--early')}&&t>=2)left.squeeze=0;
    if(${process.argv.includes('--grill')}&&stats.separated&&stats.xrGrip?.[32]===0){
      stats.benchTick??=n;
      const after=n-stats.benchTick;
      const lines=scene.runs.map(r=>textLabels.get(r.image)).filter(Boolean);
      if(!stats.netMenu&&lines.includes('網で焼く'))stats.netMenu=n;
      if(stats.netMenu){
        const at=n-stats.netMenu;
        if(at<2)point(.35,.68,false);
        if(at>=8&&at<=12)point(.918,.32,at<12);
      }else if(after>=165&&after<255){
        const hit=[[.35,.68],[.38,.68],[.335,.665],[.4,.67],[.36,.71]][Math.floor((after-165)/18)];
        const i=(after-165)%18;
        if(i<=4)point(...hit,i>0&&i<4);
      }
      if(stats.heatBatches>0)stats.firstHeat??=stats.updates;
    }
    if(stats.xrGrip?.[32]===6){
      stats.afterCarry=stats.xrGrip.slice(33,36);
      stats.carry=stats.xrGrip[44];
    }
  }else if(n>=${process.argv.includes('--immediate')?1:235}&&stats.xrGrip?.[32]&&!releasedAt){
    stats.jointStart??=n;
    const elapsed=${process.argv.includes('--immediate')?'(stats.updates===stats.readyFrame?0:stats.updates-stats.readyFrame+1)':'n-stats.jointStart'};
    [left,right]=replayHands(${process.argv.includes('--hold')?'Math.min(23,elapsed)':'elapsed'},
      stats.xrGrip,scene.view,origin,cameraRig,Vector3,${process.argv.includes('--reach')?'Quaternion':'undefined'},${advance});
    if(left.squeeze>=.55&&stats.pressFrame==null){
      stats.pressFrame=stats.updates;stats.pressTime=time;
    }
    lastGrip=left;
    stats.beforeCarry=stats.xrGrip.slice(33,36);
  }
  const stage=stats.xrGrip?.[32]||0;
  const stages=stats.jointStages??=[];
  if(stage!==stages.at(-1)?.[0])stages.push([stage,n,stats.updates]);
  if(stage===6&&!stats.separated){
    stats.separated=stats.xrGrip.slice(43,47);stats.cutSide=stats.xrGrip[47];
    stats.handOff=stats.updates;
    stats.cookGrains=stats.xrGrip[49];
    stats.cookFaces=stats.xrGrip[50];
    stats.hipPrepareMs=stats.xrGrip[51];
    stats.commitWorkMs=stats.physicsMs;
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
    stats.preparedGrains=stats.xrGrip[48];
    stats.shankSlot=stats.xrGrip[53];
    stats.shankCount=scene.items.find(one=>one.slot===stats.shankSlot)?.count;
    stats.immediateFeedback=hip?.active!=null||joint.guide?.crossed===true;
  }`);
// Measure the real colour pass of each eye, not a marker or the physics flag.
// Only the disposable copy contains these probes.
let replaySource=timed.replace('  stats.updates++;','  stats.updates++;'+replay);
if(source.includes('new PreparedHip(')){
  const drawPath=join(target,'src/draw.js');
  let draw=readFileSync(drawPath,'utf8');
  const use='    solid.forEach(use);';
  assert(draw.includes(use));
  draw=draw.replace(use,use+`
    this.partDraw=null;
    this.shankDraw=frame.items.find(one=>one.group?.child&&one.group.name==='camp')?.slot;
    for(const one of solid)if(one.group?.child){
      this.partDraw=Array.from(frame.transforms.slice(one.worldOffset+12,one.worldOffset+15));
      break;
    }`);
  writeFileSync(drawPath,draw);
  replaySource=replaySource.replace('  stats.updates++;',`
  stats.updates++;
  stats.displayTime=time;`).replace('  stats.eyes++;',`
  if(stats.pressFrame&&stats.updates>=stats.pressFrame&&!stats.cutFrame){
    if(renderer.grip?.leg&&renderer.gripDraws>(stats.previousDraws||0)){
      stats.liveEyes=(stats.liveEyes||0)+1;
      if(stats.updates===stats.pressFrame)stats.gripEyes=(stats.gripEyes||0)+1;
    }else stats.missingPullEyes=(stats.missingPullEyes||0)+1;
  }
  stats.previousDraws=renderer.gripDraws;
  if(stats.cutFrame&&stats.updates>=stats.cutFrame+2&&!stats.handOff&&
     ${process.argv.includes('--early')}&&(!renderer.partDraw||hip?.body?.state!=='free'))
    stats.badRelease=true;
  if(renderer.partDraw&&hip?.body?.state==='held'){
    if(stats.shankSlot&&renderer.shankDraw!==stats.shankSlot)stats.badShank=true;
    const pos=renderer.partDraw;
    stats.lastHeldFrame=stats.updates;
    const expected=joint.motion;
    const now=stats.updates;
    if(!stats.rigidFrame){
      stats.rigidFrame=now;
      stats.initialPos=pos;
      stats.initialBytes=stats.sent;
      stats.preparedBytes=hip.bytes;
    }
    const shift=Math.hypot(...pos.map((x,k)=>x-stats.initialPos[k]));
    const error=Math.hypot(...pos.map((x,k)=>x-stats.initialPos[k]-(expected[k]-stats.initialMotion[k])));
    if(error>.001)stats.badPoses=(stats.badPoses||0)+1;
    if(shift>.002&&error<.001){
      if(index===0)stats.movedLeft=now;
      if(index===1&&stats.movedLeft===now&&stats.followMs==null){
        stats.followFrames=now-stats.cutFrame;
        stats.followMs=stats.displayTime-stats.cutTime;
        stats.followDistance=shift;
        stats.followBytes=stats.sent-stats.initialBytes;
      }
    }
    stats.peakShift=Math.max(stats.peakShift||0,shift);
    stats.rigidEyes=(stats.rigidEyes||0)+1;
  }
  stats.eyes++;`).replace('    stats.cutFrame=stats.updates;',`
    stats.cutFrame=stats.updates;
    stats.initialMotion=joint.motion.slice();`);
}
writeFileSync(path,"import {replayHands,carryHands} from './joint-replay.mjs';\nlet lastGrip,releasedAt;\n"+replaySource);
