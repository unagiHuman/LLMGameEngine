const pace=`float stepLength=fract(markings.z)*2.;
float relative=floor(markings.z)/48.;
float speed=motion.w*stepLength;
float moving=smoothstep(.015,.13,speed);
float sprint=smoothstep(2.1,5.3,speed);
float trot=smoothstep(.66,1.8,speed);
`;
const contact=`  float lag=mix(mix(.25,.5,trot)*front+.5*left,.49*front+.046*left,sprint);
  float beat=fract(phase-lag);
  float duty=mix(mix(.61,.44,trot),.158,sprint);
  float swing=max(0.,(beat-duty)/(1.-duty));
  float arc=sin(swing*3.14159265);
  float sweep=swing*swing*(3.-2.*swing);
  float planted=.5*duty-min(beat,duty)+duty*sweep;
  float sweepM=planted*stepLength*moving;
  float kick=sprint*(1.-front)*arc*(1.-smoothstep(.05,.41,swing));
  float dy=arc*arc*(.058+.034*trot+.047*sprint+.065*sprint*(1.-front))*moving;
`;
export const pawShadow=`
  ${pace}
  ${contact}
  float stepZ=sweepM*cos(relative)/(dimensions.z*origin.w)+arc*(front-.5)*.154*sprint-.135*kick;
  float stepY=dy;
`;

// The stance is measured in metres along the supporting surface. Only the
// airborne part of the step uses an eased swing. +Z is the animal's nose.
export const runStride=`
float phase=fract(motion.z);
float clock=phase*6.2831853;
float frame=floor(motion.z);
float yaw=floor((frame+16.)/32.)/40.;
float pitch=(frame-32.*floor((frame+16.)/32.))/64.;
${pace}
float idle=(1.-moving)*step(.001,idleTime);
float f=seed*83.+idleTime*(1.19+.7*seed);
float airborne=sprint*(.5-.5*cos(clock*2.-.82));
float lift=moving*(.018*(1.-sprint)*sin(clock*2.)+.103*airborne);
float flex=sprint*sin(clock-.43);
float weight=moving*(.032*sin(clock)+.113*flex);
float neck=smoothstep(.075,.31,p.z);
float arch=sprint*.092*(1.-smoothstep(.02,.39,abs(p.z)))*max(0.,-flex);
float cling=idle*smoothstep(.036,.085,base.y-ground);
float groom=(idle-cling)*smoothstep(.57,.93,sin(f*.79));
float crouch=.036*idle+.064*cling+.05*groom;
float bank=clamp(yaw*.49,-.205,.205)*moving;
float body=lift+weight*p.z+arch-crouch+.042*airborne*smoothstep(.04,.36,-p.z);
float stretch=.16*flex;
if(part>4.5 && part<7.5){
  float front=step(0.,uv.y),left=step(p.x,0.);
  ${contact}
  float paw=smoothstep(.01,1.96,uv.x);
  float dz=sweepM*cos(relative)/(dimensions.z*size);
  float dx=-sweepM*sin(relative)/(dimensions.x*size*width);
  p.z+=mix(stretch*p.z,dz+arc*(front-.5)*.154*sprint-.135*kick,paw);
  p.x+=dx*paw;
  float scratch=groom*front*step(.5,fract(seed*43.)+left*.5)*(.5+.5*sin(10.*f));
  float shift=(idle-cling)*smoothstep(.77,.99,sin(3.*f+left*3.14+front*1.57));
  p.x-=bank*p.y*(1.-paw);
  p.z+=paw*(.065*scratch-.042*cling*sign(uv.y));
  p.y+=mix(body,dy+.104*scratch+.035*shift,paw)+.028*arc*sin(paw*3.14159);
  p.y=max(0.,p.y);
}else{
  float glance=fract(seed*217.3);
  float look=step(.95,glance)*smoothstep(.28,.92,cos(idleTime*(3.6+2.6*seed)+seed*425.));
  float turn=neck*clamp(yaw+.61*look*sin(seed*272.)+idle*.29*sin(f),-.61,.61);
  float dx=p.x,dz=p.z-.09;
  p.x=cos(turn)*dx-sin(turn)*dz;
  p.z=.09+sin(turn)*dx+cos(turn)*dz;
  p.z+=stretch*p.z*(1.-.46*neck);
  p.y+=body+.012*neck*sin(f)-.068*neck*groom;
  ${globalThis.runMode==='1'?`float nibble=idle*neck*(1.-cling)*(.5+.5*sin(f*1.62));
  p.y=max(.003,p.y-nibble*(.121+.023*sin(f*11.)));
  p.z+=.026*nibble;`:''}
  p.x-=bank*p.y;
  n.x-=bank*n.y;
}
`;
