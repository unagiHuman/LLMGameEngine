import * as THREE from 'three';

export function bend(z:number) {
  const u=Math.min(1,Math.max(0,(-z-16)/80));
  return 12*u*u*(3-2*u);
}

export const noise=`
float hash(vec2 p){
  vec3 q=fract(p.xyx*.1031);
  q+=dot(q,q.yzx+33.33);
  return fract((q.x+q.y)*q.z);
}
float noise(vec2 p){
  vec2 i=floor(p),f=fract(p);
  f=f*f*(3.-2.*f);
  return mix(mix(hash(i),hash(i+vec2(1,0)),f.x),
             mix(hash(i+vec2(0,1)),hash(i+1.),f.x),f.y);
}
vec3 haze(vec3 c,float distanceM){
  return mix(c,vec3(.974,.687,.392),1.-exp(-.019*max(0.,distanceM-3.)));
}`;

// Weathered pillars stand outside the navigable strip, with separate caps and talus.
export function canyon(scene:THREE.Scene,pasture=false){
  const pos:number[]=[],tint:number[]=[],triangles:number[]=[];
  let state=352;
  const random=()=>((state=Math.imul(state,1664525)+1013904223>>>0)/4294967296);
  function vertex(x:number,y:number,z:number,value:number){
    pos.push(x,y,z);tint.push(value);
  }
  function join(a:number,b:number,c:number,d:number){triangles.push(a,b,c,c,b,d);}
  // Rings share the same channels from the flared foot up to the rounded shoulder.
  const tower=[[0,1.27],[.15,1.12],[.28,.94],[.50,.97],[.72,.92],[.87,.84],[.96,.65],[1,.32]];
  const chunk=[[0,.94],[.49,1],[.89,.82],[1,.51]];
  function rock(side:number,z:number,bank:number,y:number,rx:number,rz:number,h:number,large=false){
    const rings=large?tower:chunk,n=large?(pasture?12:21):6;
    const tilt=(random()-.36)*rx*.71,along=(random()-.5)*rz*.65;
    const rotation=random()*6.28,shade=.75+.38*random();
    const base=tint.length;
    for(let i=0;i<n;i++){
      const a=i*Math.PI*2/n+rotation;
      const groove=large && i%5===1;
      const r=groove?.62:.89+.21*random();
      const dx=Math.cos(a)*rx*r,dz=Math.sin(a)*rz*r;
      for(let j=0;j<rings.length;j++){
        const [u,w]=rings[j],v=w*(.92+.16*random());
        const q=z+dz*v+along*u;
        const x=Math.max(12.32,bank+dx*v+tilt*u);
        const height=y+h*(u+(random()-.5)*(large?.057:.16));
        vertex(pasture?side*(47+x):bend(q)+side*x,height,q,shade*(groove?.42:.86+.26*random())*(.66+.34*Math.min(1,u*3)));
      }
    }
    const m=rings.length;
    for(let i=0;i<n;i++){
      const a=base+i*m,b=base+(i+1)%n*m;
      for(let j=0;j<m-1;j++)join(a+j,b+j,a+j+1,b+j+1);
      if(i>0 && i<n-1){
        triangles.push(base+m-1,a+m-1,b+m-1);
        if(y>0)triangles.push(base,b,a);
      }
    }
  }
  if(pasture){
    for(const side of [-1,1]){
      for(let z=-492;z<144;z+=7+10*random()){
        const base=z< -384?-21:z< -330?-10:0;
        const h=9+28*random(),r=3+5*random();
        rock(side,z,14+r,base-3,r,r*1.42,h,true);
        rock(side,z+3,14+r*.68,base-2,r*.8,r,h*.69,true);
      }
      for(let i=0;i<9;i++){
        const z=-328-i*8;
        rock(side,z,24+random()*9,-82,10+7*random(),13,75+26*random(),true);
      }
      for(let i=0;i<176;i++)rock(side,random()*460-325,14+random()*7,-2,3,3,3+random()*5);
    }
  }else{
  for(const side of [-1,1]){
    // The gaps in the two banks are staggered to let shafts of low light through.
    // The gate opens towards the bend. Break the skyline into small families,
    // with a low saddle behind the gap instead of a second solid wall.
    const spires=side<0?
      [[16,9,2.9],[20,9.1,2.6],[24,13.4,2.1],[27,10.1,1.7,1],
       [39,11.9,2.3,1],[42,10.8,2],[46,8.4,2.5],[53,10.3,2.7],[58,14.4,2.1],[62,11.5,1.8]]:
      [[17,8.6,2.8],[19.5,11.5,1.8,1],[21,8.3,1.7],[34,9.5,2.2,1],
       [37,14.2,2.75],[41,11.3,3],[50,8.8,2.3],[54,13.2,2.2],[59,11.8,2.8,1]];
    for(let z=66;z<126;z+=3.2+4*random())spires.push([z,8.4+6*random(),1.8+1.6*random()]);
    for(const [depth,h,rx,cap] of spires){
      const rz=rx*(.86+.36*random()),bank=13.5+rx+1.15*random();
      rock(side,-depth,bank,-.45,rx,rz,h+.45,true);
      if(cap)rock(side,-depth,bank,h-1.3,rx*.96,rz*.89,3.62);
      if(h>11)rock(side,-depth-.74*rz,bank+1.94,-.6,rx*.76,rz*.85,Math.max(9,h*.92),true);
    }
    // A sloping bench behind the grass, and broken fans down to the turf.
    for(let i=0;i<=132;i++){
      const z=8-i,c=bend(z),a=tint.length;
      vertex(c+12.28*side,-.08,z,.59);
      vertex(c+16*side,.27+random()*.87,z,.74);
      vertex(c+42*side,.41,z,.66);
      if(i){join(a-3,a,a-2,a+1);join(a-2,a+1,a-1,a+2);}
    }
    for(let i=0;i<395;i++){
      const z=6-108*random(),r=.105+random()**4*1.51;
      rock(side,z,12.33+r+random()*3.9,-.18*r,r,r*(.6+random()),r*(1.14+1.45*random()));
    }
    for(let i=0;i<65;i++){
      const z=-47-78*random(),h=1.2+random()**2*6.6;
      rock(side,z,19+random()*18,-.5,1.72,2.1,h);
    }
  }
  // The reverse slope becomes visible past the gate during the final pullback.
  rock(-1,-12,24,-.8,4.6,5.8,7.4,true);
  rock(-1,-9,21,-.6,2.64,3.25,9.2,true);
  rock(-1,-8,20,7.67,2.14,2.69,2.21);
  rock(-1,-6,18,-.4,2.6,3,5.5,true);
  rock(-1,-1,19,-.7,4.3,4.1,4.4,true);
  }
  const geom=new THREE.BufferGeometry();
  geom.setAttribute('position',new THREE.Float32BufferAttribute(pos,3));
  geom.setAttribute('tint',new THREE.Float32BufferAttribute(tint,1));
  geom.setIndex(triangles);
  const stone=new THREE.Mesh(geom,new THREE.ShaderMaterial({
    side:THREE.DoubleSide,
    vertexShader:`
      attribute float tint;
      varying vec3 pt;
      varying float gain;
      void main(){
        pt=position;gain=tint;
        gl_Position=projectionMatrix*viewMatrix*vec4(pt,1.);
      }`,
    fragmentShader:`
      varying vec3 pt;
      varying float gain;
      ${noise}
      void main(){
        vec3 n=normalize(cross(dFdx(pt),dFdy(pt)));
        vec2 p=vec2(pt.x-.71*pt.z,pt.y+.07*pt.x);
        float grain=hash(floor(pt.zy*59.)+floor(pt.x*59.));
        float wash=noise(p*vec2(1.73,.26));
        float pits=noise(vec2(pt.z+.35*pt.x,pt.y)*5.3+2.3*wash+.32*grain);
        float rust=smoothstep(.52,.83,wash+.23*(pits-.5)-.21*n.y);
        vec3 c=mix(vec3(.327,.307,.347),vec3(.57,.288,.17),rust);
        float lichen=smoothstep(.82,1.03,pits+.28*grain+.12*n.y-.29*wash);
        c=mix(c,vec3(.53,.591,.422),lichen*.94);
        float sun=max(0.,dot(n,vec3(.074,.145,-.986)));
        float sideLight=.48+.23*n.y+.87*sun;
        c*=gain*sideLight*(.71+.29*grain+.32*pits);
        c+=vec3(.23,.117,.044)*sun+vec3(.048,.036,.049);
        float d=length(pt-cameraPosition);
        float opening=1.-smoothstep(.2,4.6,abs(pt.z-.79*pt.y+(pt.x<0.?42.:38.)));
        float mist=1.-exp(-.0105*max(0.,d-5.)-.67*opening);
        c+=vec3(.32,.203,.07)*opening*sun;
        gl_FragColor=vec4(mix(c,vec3(.989,.709,.433),mist),1.);
      }`
  }));
  stone.frustumCulled=false;
  scene.add(stone);

  const sky=new THREE.Mesh(new THREE.PlaneGeometry(2,2),new THREE.ShaderMaterial({
    depthWrite:false,
    vertexShader:`
      varying vec3 ray;
      void main(){
        vec3 p=vec3(position.x/projectionMatrix[0].x,position.y/projectionMatrix[1].y,-1.);
        ray=vec3(dot(viewMatrix[0].xyz,p),dot(viewMatrix[1].xyz,p),dot(viewMatrix[2].xyz,p));
        gl_Position=vec4(position.xy,.999999,1.);
      }`,
    fragmentShader:`
      varying vec3 ray;
      ${noise}
      void main(){
        vec3 d=normalize(ray);
        float r=length(d-normalize(vec3(.075,.145,-1.)));
        vec3 c=mix(vec3(1.,.647,.306),vec3(.222,.29,.439),smoothstep(.008,.45,d.y));
        float veil=noise(d.xy*vec2(5.,34.));
        c=mix(c,vec3(.954,.683,.535),smoothstep(.45,.87,veil)*.34);
        c=mix(c,vec3(1.,.81,.374),.96*exp(-5.7*r));
        c=mix(c,vec3(1.,.94,.655),exp(-15.*r));
        c=mix(c,vec3(1.,.997,.883),1.-smoothstep(.016,.034,r));
        if(d.y<.128){
          float x=d.x,y=d.y;
          ${pasture?'vec3 clearSky=c;':''}float chip=noise(vec2(135.*x,.42))-.5;
          float summit=max(.108-.42*abs(x-.119),.088-.31*abs(x-.017));
          summit+=.009*chip+.026*(noise(vec2(x*41.,.4))-.5);
          float face=noise(vec2(x*97.+y*41.+chip,y*71.));
          face=.57*face+.43*noise(vec2(x*319.-y*123.,y*211.));
          float snow=smoothstep(.066,.085,y+.05*(face-.44)+.014*chip);
          vec3 peak=mix(vec3(.438,.37,.422),vec3(.91,.804,.832),snow)*(.72+.49*face);
          peak=mix(peak,vec3(1.,.772,.692),smoothstep(summit-.014,summit,y));
          float ridge=.022+.043*noise(vec2(x*14.,.41))+.005*chip;
          float spur=-.007+.034*noise(vec2(x*19.,6.2))+.004*chip;
          float air=.31*exp(-6.*r)+.69*(1.-smoothstep(-.015,.037,y));
          vec3 mist=vec3(1.,.731,.432);
          c=mix(mix(peak,mist,.31),c,smoothstep(summit-.002,summit,y));
          c=mix(mix(vec3(.35,.291,.38),mist,min(.78,air+.23)),c,smoothstep(ridge-.002,ridge,y));
          c=mix(mix(vec3(.197,.159,.261),mist,air*.88),c,smoothstep(spur-.002,spur,y));${pasture?`
          // Overlapping foothills descend into the gorge. The lower blend
          // ends in valley haze, never in the bright sky behind the summit.
          float flank=noise(vec2(x*6.3-1.2,2.91));
          float fold=noise(vec2(x*22.7+y*6.,1.14));
          float nearRidge=-.045+.063*flank+.027*fold+.007*chip;
          float basin=smoothstep(-.16,.044,y+.011*fold);
          vec3 dust=vec3(.952,.655,.402);
          vec3 hills=mix(vec3(.384,.282,.328),dust,.32+.42*fold+.12*chip);
          c=mix(hills,c,smoothstep(nearRidge-.005,nearRidge+.002,y));
          c=mix(dust,c,basin);
          float hazeBase=smoothstep(-.072,.066,y+.012*fold);
          c=mix(mix(dust,vec3(.986,.72,.455),.37+.24*flank),c,hazeBase);
          c=mix(c,clearSky,.36*smoothstep(.15,.53,abs(x))*smoothstep(.008,.079,y));`:''}
        }
        gl_FragColor=vec4(c,1.);
      }`
  }));
  sky.frustumCulled=false;
  scene.add(sky);
}
