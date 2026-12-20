import * as THREE from 'three';

// One cycle per stride. A phase origin is a touchdown, beginning at the right hind.
// Scalar form keeps the Metal path independent of matrix constructors.
const timingShader = `
float trot=smoothstep(1.6,4.2,rate);
float bound=smoothstep(5.5,12.,rate);
float stroke=min(1.64,.42+.078*rate);
float span=max(rate/12.,stroke);
float duty=mix(mix(.75,.49,trot),.19,bound)*stroke/span;
float lag=mix(.25,.5,trot)*front+.5*left;
lag=mix(lag,.46*front+.062*left,bound);
float beat=fract(phase-lag);
float swing=max(0.,(beat-duty)/(1.-duty));
float sweep=swing*swing*(3.-2.*swing);
// Above twelve cycles per second, shorten stance, never stretch the leg.
float stepZ=span*(.5*duty-min(beat,duty))+span*duty*sweep
  +stroke*(1.-duty)*(sweep-swing);
`;

export const stepShader = `
${timingShader}
float arc=sin(3.14159265*swing);
float stepY=arc*arc*(.046+.016*trot+.025*bound);
float kick=bound*(1.-front)*smoothstep(0.,.084,swing)*(1.-smoothstep(.389,.46,swing));
float bend=kick*2.74+.31*arc*(1.-swing);
stepZ-=.014*kick;
stepZ+=.038*bound*front*arc;
// Fold the hock below the belly as the toes pass forward.
float fold=bound*(1.-front)*smoothstep(.38,.46,swing)*(1.-smoothstep(.59,.81,swing));
stepY*=(1.-.86*kick)*(1.-.64*fold);
`;

// At subpixel foot widths retain the contact interval and the four beats.
// One sine for the trunk. No rigid-sole rotation, neck pitch or shin normals.
export const distantShader = `
float rate=motion.w;
float phase=fract(motion.z);
float pitch=floor(motion.z)/64.;
float clock=phase*6.2831853;
float moving=smoothstep(.012,.16,rate);
float gallop=smoothstep(5.5,12.,rate);
float wave=sin(clock);
float bounce=moving*(.018*wave+.019*gallop);
if(part>4.5){
  float front=step(0.,uv.y),left=step(p.x,0.);
  ${timingShader}
  float dy=swing*(1.-swing)*(.21+.11*gallop);
  float air=smoothstep(.006,.086,base.y);
  #ifdef VALLEY
    air=0.;
  #endif
  float reach=wave*(1.-2.*abs(front-left));
  float weight=min(1.,uv.x*.5);
  p.z+=weight*moving*mix(stepZ,mix(.096*reach,mix(-.152,.108,front),seal),air);
  p.y+=mix(bounce,moving*mix(dy,.054+.034*reach,air),weight);
}else{
  p.y+=bounce;
  p.z+=p.z*.068*gallop*wave;
}
p.y=max(0.,p.y);
`;

export const bodyShader = `
float rate=motion.w;
float phase=fract(motion.z);
float pitch=floor(motion.z)/64.;
float clock=phase*6.2831853;
float moving=smoothstep(.012,.16,rate);
float gallop=smoothstep(5.5,12.,rate);
float neck=smoothstep(.08,.366,p.z);
float rest=(1.-moving)*step(.001,idleTime);
float cycle=idleTime*(1.24+.49*seed)+seed*94.;
float graze=rest*smoothstep(.54,.90,-sin(cycle*.63));
float sit=.046*rest*smoothstep(.12,.78,sin(cycle*.57));
float heave=moving*mix(.009*sin(2.*clock-.84),.023-.021*cos(clock-.32),gallop);
float rock=moving*mix(.026*sin(clock+.41),.096*sin(clock-1.06),gallop);
float arch=.029*gallop*cos(clock+.3);
float stretch=.079*gallop*sin(clock-.44);
float bodyY=heave+rock*p.z+arch*max(0.,1.-9.*p.z*p.z)-sit;
if(part>4.5 && part<7.5){
  float front=step(0.,uv.y);
  float left=step(p.x,0.);
  ${stepShader}
  // A climbing stroke alternates even at high transfer speeds.
  float air=smoothstep(.006,.086,base.y)*step(.001,idleTime);
  #ifdef VALLEY
    air=0.;
  #endif
  float reach=sin(clock+3.141593*(front+left));
  float climb=1.-seal;
  float jump=mix(-.152,.108-.102*clamp(pitch,-.62,.85),front);
  stepZ=mix(stepZ,mix(jump,.096*reach,climb),air);
  stepY=mix(stepY,mix(.054,.05+.037*cos(clock+3.141593*(front+left)),climb),air);
  bend=mix(bend,(1.-front)*1.37,air*(1.-climb));
  // Rigid foot rotation about the wrist/hock. The heel rises before the toes turn.
  float reachZ=mix(.142,.09,front);
  float ankle=mix(-.34,.20,front);
  float sn=sin(bend),cs=cos(bend);
  float lift=stepY+reachZ*sn+.012*(1.-cs);
  float dz=p.z-ankle,dy=p.y-.023;
  float lower=clamp(uv.x-1.,0.,1.);
  float upper=min(1.,uv.x);
  float hinge=mix(1.,-1.,front)*(.039*arc-.75*stepZ*stepZ)-.037*kick;
  float jointZ=.42*stepZ+hinge;
  float jointY=.38*stepY+.45*bodyY+.015*kick-.046*fold;
  float zMove=mix(mix(p.z*stretch,jointZ,upper),stepZ,lower);
  float yMove=mix(mix(bodyY,jointY,upper),lift,lower);
  // Rotate the shin sections towards the hock as the trailing limb straightens.
  float rollShin=(kick+.42*fold)*lower*step(part,5.5)*(abs(uv.y)-2.);
  #ifdef VALLEY
    // Hook the front claws over a rising ledge, then load the wrist.
    float hook=front*smoothstep(.15,.54,pitch)*lower*arc;
    zMove+=.075*hook;
    yMove+=.086*hook;
    // Keep the distal ring round at full extension, sharing the sole's ankle centre.
    rollShin*=1.-smoothstep(.52,1.,lower);
    float tuck=kick*smoothstep(.25,1.,lower);
    zMove+=.046*tuck;
    yMove+=.017*tuck;
    float cuff=kick*lower*step(part,5.5);
    p.x+=(p.x-sign(p.x)*.176)*cuff*.36;
  #endif
  yMove-=rollShin*(.087-.059*lower);
  zMove-=rollShin*(.062-.039*lower);
  float rigid=step(1.99,uv.x)*step(5.5,part);
  p.z+=moving*(zMove+rigid*(sn*dy+(cs-1.)*dz));
  p.y+=mix(-sit*(1.-lower),yMove+rigid*((cs-1.)*dy-sn*dz),moving);
}else{
  p.y+=bodyY*(1.-.83*neck)+.004*rest*cos(cycle)*smoothstep(.2,.44,p.y);
  p.z+=stretch*p.z*(1.-.37*neck);
  p.x+=neck*rest*.052*sin(cycle);
  // Pitch the muzzle toward the grass about the nape.
  float down=smoothstep(-.04,.275,p.z)*graze*.55;
  p.y-=neck*graze*(.079-.82*sit);
  float y=p.y-.25,z=p.z-.19;
  p.y+=y*(cos(down)-1.)-z*sin(down)+.028*neck*rest*sin(cycle*.61)*(1.-graze);
  p.z+=y*sin(down)+z*(cos(down)-1.);
}
p.y=max(0.,p.y);
`;

// Foot placement lives in the simulation. Use the same interpolated phase for
// the trunk and the same four sole centres for the contact shadows.
export function giantStride() {
  const feet=[new THREE.Vector3(),new THREE.Vector3(),new THREE.Vector3(),new THREE.Vector3()];
  let weight=0;
  const stride={
    feet, heave:0, nod:0,
    advance(phase:number,seconds:number,complete:boolean,moving:boolean){
      weight=complete ? (moving?1:weight*.86) : 0;
      this.heave=complete ? .052*weight*Math.sin(4*Math.PI*phase-.84)+.021*(1-weight)*Math.sin(seconds*3.26) : 0;
      this.nod=complete ? .091*(1-weight)*Math.max(0,Math.sin(seconds*1.57))**4-.5*this.heave : 0;
    }
  };
  for(let i=0;i<128;i++) stride.advance(i/128,i*.015625,i<127,i%3!==0);
  return stride;
}
