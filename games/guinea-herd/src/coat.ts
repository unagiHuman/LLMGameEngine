import {runStride,pawShadow} from './stride.ts';
import {bodyShader,stepShader,distantShader} from './gait.ts';
import {liningColour} from './packed.ts';

// Pose, scale and coat all come from the same instance, across every LOD.
const running=globalThis.runMode==='1';
const ground=running?`
  float ground=.68*sin(.069*base.x+.05*base.z)+.5*cos(.091*base.z-.034*base.x)+.21*sin(.151*base.x-.112*base.z);
  float down=-base.z;
  if(down>=384.)ground=-21.+max(0.,4.-.002*(base.x*base.x+(down-464.)*(down-464.)));
  else if(down>338.)ground=-90.;
  else if(down>=330.)ground=-11.144+(down-330.)*.268;
  else if(down>=278.)ground=-(down-278.)*.21430769;
  else if(down>=158.)ground=min(1.,min((down-158.)*.08,abs(down-237.)*.05))*1.65;
  else if(down>130.)ground=-1.36;
  else ground*=min(1.,(130.-down)*.09);`:'';
const altitude=running?'(base.y-ground)':'base.y';
export const vertexShader = `
attribute float part;
attribute vec4 origin;
attribute vec4 motion;
attribute vec4 markings;
uniform vec3 dimensions;
uniform vec3 centre;
uniform float idleTime;
uniform float seal;
#ifdef RIDER
  uniform vec3 course;
  uniform float seconds;
#endif
varying vec3 localPos, worldNormal;
varying vec2 detail;
varying vec4 colourData;
varying vec3 lighting;
#ifdef VALLEY
  varying float farHaze;
#endif
#ifdef LEGS
varying float legHeight;
#endif
void main(){
  vec3 p=position;
  float seed=markings.y;
  vec3 base=origin.xyz;${ground}
  #ifdef RIDER
    // Local Y is the giant's outward normal. Local Z points toward its nose.
    vec3 up=motion.xyz;
    if(markings.z==3.){
      float fit=max(.5,length(up));
      up/=fit;
      p.z*=fit;
    }
    vec3 side=normalize(cross(up,vec3(course.x,0.,course.z)));
    #ifdef DISTANT
    float turn=motion.w;
    p.y-=.285;
    #else
    float wave=sin(seconds*(2.65+1.26*seed)+seed*81.);
    float amplitude=.016+.021*course.y;
    float head=smoothstep(.10,.425,p.z);
    float turn=motion.w+amplitude*head*wave;
    p.y+=(markings.z==6.?0.:amplitude*.48*cos(seconds*3.1+seed*47.))-.285;
    #endif
    vec3 forward=cross(side,up)*cos(turn)+side*sin(turn);
    side=cross(up,forward);
    #ifdef DISTANT
    if(part>4.5 && part<7.5){
      // Clasp the adjacent back with splayed paws at the exposed edges.
      float grip=clamp((uv.x-.45)*.65,0.,1.);
      p.x+=sign(p.x)*grip*.109;
      p.y+=grip*.083;
      p.z+=grip*sign(uv.y)*.043;
    }
    #endif
    p*=dimensions*origin.w;
    p=side*p.x+up*p.y+forward*p.z;
    p.y=max(-base.y,p.y);
    worldNormal=side*normal.x+up*normal.y+forward*normal.z;
    float joined=1.;
  #else
    float joined=${running?'0.':'markings.z'};
    float size=origin.w*(1.+.19*joined);
    float width=.91+.18*fract(seed*17.13);
    #if defined(VALLEY) && defined(DISTANT)
      // Recover the volume lost on the five-sided silhouette.
      width*=1.145;
    #endif
    vec2 dir=motion.xy;
    dir=dot(dir,dir)<.001 ? vec2(0.,1.) : normalize(dir);
    vec3 n=normal;
    #ifdef DISTANT
      ${running?runStride:distantShader}
    #else
      ${running?runStride:bodyShader}
    #endif
    #ifdef VALLEY
      // Extend bearing feet into the fur. The local plane follows the slope.
      if(part>4.5 && part<7.5){
        float grip=.05+.077*smoothstep(.12,.44,abs(pitch));
        p.y-=grip*smoothstep(0.,1.96,uv.x)*smoothstep(.02,.1,${altitude});
        p.y=max(p.y,-${altitude}/(size*dimensions.y));
      }
    #endif
    if(abs(pitch)>.001){
      #ifdef VALLEY
        float roll=${running?'0.':`(.18+.16*abs(pitch))*sin(clock*3.1+seed*65.)*smoothstep(.02,.17,${altitude})`};
      #else
        float roll=.18*abs(pitch)*sin(clock+seed*65.);
      #endif
      float c=cos(pitch),s=sin(pitch);
      p.y-=.24;
      p.yz=vec2(c*p.y+s*p.z,c*p.z-s*p.y);
      n.yz=vec2(c*n.y+s*n.z,c*n.z-s*n.y);
      p.xy=vec2(p.x-roll*p.y,p.y+roll*p.x);
      n.xy=vec2(n.x-roll*n.y,n.y+roll*n.x);
      p.y=max(-${altitude}/(size*dimensions.y),p.y+.24);
    }
    p*=dimensions*size;
    p.x*=width;
    #ifdef CLOSE
      if(part>7.5 && uv.y>.5){
        vec3 viewDir=vec3(viewMatrix[0].z,viewMatrix[1].z,viewMatrix[2].z);
        vec3 normalDir=vec3(dir.y*n.x+dir.x*n.z,n.y,dir.y*n.z-dir.x*n.x);
        float border=1.-smoothstep(.03,.31,abs(dot(normalDir,viewDir)));
        p+=(n*.0048-vec3(0.,0.,.011))*border*dimensions*size;
      }
    #endif
    // Avoid mat2 products on Metal.
    p=vec3(dir.y*p.x+dir.x*p.z,p.y,dir.y*p.z-dir.x*p.x);
    worldNormal=vec3(dir.y*n.x+dir.x*n.z,n.y,dir.y*n.z-dir.x*n.x);
  #endif
  #ifdef LEGS
    float tilt=base.y<0. ? (base.x>0.?-.325:.26):.065;
    float c=cos(tilt),s=sin(tilt);
    p.yz=vec2(c*p.y-s*p.z,c*p.z+s*p.y);
    worldNormal.yz=vec2(c*worldNormal.y-s*worldNormal.z,c*worldNormal.z+s*worldNormal.y);
  #endif
  vec4 view=viewMatrix*vec4(base+p,1.);
  gl_Position=projectionMatrix*view;
  localPos=position;
  #ifdef LEGS
    legHeight=p.y/dimensions.y;
  #endif
  detail=uv;
  colourData=vec4(part,${running?'markings.x,markings.y,0.':'markings.xyz'});
  vec3 rel=(base-vec3(centre.x,0.,centre.y))/centre.z;
  #ifdef RIDER
  // The flank facing another body is below the crown even on a sloping cheek.
  if(part<.5) detail.x=normal.y;
  float volume=clamp(.58+.176*rel.y+.034*(rel.z-rel.x),.51,1.10);
  #else
  float volume=clamp(.57+.168*rel.y+.058*(rel.z-rel.x),mix(.60,.46,seal),1.15);
  #endif
  lighting=vec3(mix(1.,volume,joined),smoothstep(24.,205.,-view.z),markings.w);
  #ifdef VALLEY
    lighting.y=1.-exp(-.016*max(0.,-view.z-2.));
    farHaze=smoothstep(77.,109.,-view.z);
  #endif
}`;

export const fragmentShader = `
#ifdef RIDER
uniform float seal;
${liningColour}
#endif
varying vec3 localPos,worldNormal;
varying vec2 detail;
varying vec4 colourData;
varying vec3 lighting;
#ifdef VALLEY
  varying float farHaze;
#endif
#ifdef LEGS
varying float legHeight;
#endif

float hash(vec2 p){
  vec3 q=fract(p.xyx*.1031);
  q+=dot(q,q.yzx+33.33);
  return fract((q.x+q.y)*q.z);
}
float noise(vec2 p){
  vec2 i=floor(p),f=fract(p);
  f=f*f*(3.-2.*f);
  return mix(mix(hash(i),hash(i+vec2(1.,0.)),f.x),
             mix(hash(i+vec2(0.,1.)),hash(i+1.),f.x),f.y);
}
float patchMask(vec2 p,vec2 radius,float edge){
  vec2 q=p/radius;
  return 1.-smoothstep(.79,1.23,dot(q,q)+edge);
}
void main(){
  #ifdef LEGS
    if(legHeight>.365 || legHeight<-.15) discard;
  #endif
  float part=colourData.x, family=colourData.y, seed=colourData.z, joined=colourData.w;
  vec3 sky=vec3(.83,.88,.90);
  vec3 n=normalize(worldNormal);
  #ifdef VALLEY
    vec3 sun=normalize(vec3(.075,.145,-1.));
  #else
    vec3 sun=normalize(vec3(-.57,.84,.51));
  #endif
  vec3 toEye=vec3(viewMatrix[0].z,viewMatrix[1].z,viewMatrix[2].z);
  float facing=abs(dot(n,toEye));
  float light=max(dot(n,sun),0.);
  float side=localPos.x, h=localPos.y, u=.5-localPos.z;
  float style=floor(seed*6.);
  float a=fract(seed*13.71), b=fract(seed*29.19);
  vec3 ivory=vec3(.885,.858,.803);
  vec3 dark=vec3(.241,.214,.193);
  vec3 cocoa=vec3(.331,.241,.186);
  vec3 tan=vec3(.654,.462,.312);
  vec3 cream=vec3(.796,.677,.521);
  vec3 brown=mix(cocoa,tan,.22+.78*a);
  vec3 locked=family<.5 ? brown : family<1.5 ? dark : family<2.5 ? cream : ivory;
  vec3 diffuse=vec3(.791,.782,.776)+.093*n.y+vec3(.17,.164,.158)*light;
  #ifdef RIDER
    float role=joined;
    bool backing=role>6.5 && role<10.5;
    // Preserve each animal's patch mask and brightness, with its assigned family dominant.
    joined=family<1.5 && family>.5 ? .92 : .62;
    if(backing) joined=0.;
    if(role>3.5 && role<4.5) joined=.97;
  #else
    // Approach the settled coat without erasing the patches in flight.
    joined=(family>.5 && family<1.5 ? .92 : .62)*smoothstep(.58,1.,joined);
  #endif
  // White slots also have pigmented head and haunch patches when scattered.
  vec3 pigment=family>2.5 ? (b<.31 ? dark : b<.73 ? brown : cream) : locked;
  float edge=0., fibre=0., tuft=0.;
  #ifdef CLOSE
    float arc=atan(side,h-.224);
    float flow=.20*arc-(.112*u+.046*smoothstep(.04,.30,u))*sin(arc);
    vec2 field=vec2(u+.045*h,flow);
    #ifdef RIDER
      // Keep several pixels per lock even on a small back.
      field*=vec2(.78,.53);
    #endif
    tuft=noise(field*vec2(5.,47.)+seed*39.)-.5;
    field.y+=.005*tuft+.0017*sin(19.*u+4.*arc);
    float shafts=noise(field*vec2(14.,204.))-.5;
    float tips=noise(field*vec2(31.,410.)+19.)-.5;
    fibre=tuft*(.092+.065*(1.-smoothstep(.05,.32,h)))+.099*shafts+.046*tips;
    // Switch to cheek-plane coordinates before the angular field pinches at the nose.
    if(u<.085){
      vec2 jaw=vec2(abs(side)+.48*u,h+.28*abs(side)+.24*u);
      float roots=noise(jaw*vec2(11.,61.)+seed*39.)-.5;
      jaw.y+=.005*roots;
      float strands=noise(jaw*vec2(32.,239.)+seed*19.)-.5;
      fibre=mix(.15*roots+.099*strands,fibre,smoothstep(.013,.085,u));
    }
    edge=.82*(noise(vec2(u+side*.37,h+.42*side)*12.+seed*12.)-.5)+.5*tuft+.23*shafts;
    if(part>7.5) fibre+=.086*(detail.x-.48)*(1.-detail.y)+.025*detail.y;
    #ifdef RIDER
      fibre*=1.48;
      edge+=.42*shafts+.24*tips;
    #endif
  #elif defined(RIDER) && !defined(DISTANT)
    float arc=atan(side,h-.224);
    vec2 field=vec2(u+.045*h,arc*.2-(.112*u+.046*smoothstep(.04,.30,u))*sin(arc));
    tuft=noise(field*vec2(4.,20.)+seed*39.)-.5;
    float strands=noise(field*vec2(10.,56.)+tuft*.32)-.5;
    edge=1.12*tuft+.66*strands;
    fibre=.144*tuft+.099*strands;
  #elif ${running?"defined(VALLEY)":"!defined(DISTANT)"}
    ${running?`
    float arc=atan(side,h-.224);
    float whorl=smoothstep(.26,.42,u)-smoothstep(.71,.93,u);
    vec2 locks=vec2(u,.21*arc+.058*(whorl-.5)*sin(arc*2.));
    tuft=noise(locks*vec2(6.,24.)+seed*17.)-.5;
    float strands=noise(locks*vec2(12.,69.)+tuft*.44)-.5;
    fibre=.19*tuft+.13*strands;
    edge=.86*tuft+.68*strands;
    `:'edge=.23*sin(26.*u+15.*side+18.*h+seed*9.);'}
  #endif
  float cheek=patchMask(vec2(u-.179-.39*side*(a-.5),h-.282),
    vec2(.192+.145*a,.178+.108*b),edge);
  float rump=patchMask(vec2(u-.85+.56*side*(b-.37),h-.302+.42*side),
    vec2(.262+.19*b,.238+.16*a),edge);
  float hood=patchMask(vec2(u-.249+.14*side,h-.37),vec2(.115,.126),edge);
  float split=side+.067*(a-.42)+.14*(h-.28)+.057*edge+.022*tuft;
  #if defined(CLOSE) && !defined(RIDER)
    if(u<.31 && ((style>.5 && style<1.5) || (style>2.5 && style<3.5))){
      // Sweep a broken blaze from the forehead towards one whisker pad.
      vec2 sweep=vec2(side+.55*u*(a-.5),h+.36*abs(side)-.17*u);
      float roots=noise(sweep*vec2(8.,33.)+seed*14.)-.5;
      float wisps=noise(sweep*vec2(19.,137.)+roots*.7)-.5;
      split+=(1.-smoothstep(.12,.31,u))*(.038*sin(23.*h+seed*37.)+.065*roots+.033*wisps);
    }
  #endif
  if(style<1.){
    pigment=mix(ivory,pigment,max(rump,1.-smoothstep(.269,.344,u+.20*side+.067*edge)));
    pigment=mix(pigment,cocoa,.89*hood);
  }else if(style<2.){
    float mask=cheek*smoothstep(-.027,.026,split);
    pigment=mix(ivory,pigment,max(mask,rump));
  }else if(style<3.){
    pigment=mix(ivory,pigment,max(cheek,rump));
    pigment=mix(pigment,dark,hood*(.55+.4*b));
  }else if(style<4.){
    if(family>2.5 && a>.56) pigment=ivory;
    pigment=mix(pigment,ivory,1.-smoothstep(.07,.16,h+.064*edge));
    pigment=mix(pigment,mix(tan,cocoa,b),cheek*smoothstep(-.030,.027,-split));
  }else if(style<5.){
    pigment=mix(vec3(.31,.293,.263),vec3(.60,.57,.52),.31+.52*a);
    pigment=mix(pigment,ivory,.76*(1.-smoothstep(.07,.18,h+.053*edge)));
    pigment+=vec3(.18,.15,.12)*fibre;
  }else{
    pigment=mix(pigment,ivory,1.-smoothstep(.04,.10,abs(u-.40+.23*side+.21*h+.064*edge)));
    pigment=mix(pigment,dark,hood*.92);
  }
  if((style>1.5 && style<2.5) || style>4.5){
    float width=.024+.022*b+.052*(1.-smoothstep(.018,.154,u))+.015*tuft;
    float blaze=(1.-smoothstep(width-.014,width+.014,abs(split)))*
      (1.-smoothstep(.20,.35,u+.04*edge));
    pigment=mix(pigment,ivory,blaze);
  }
  float muzzle=(1.-smoothstep(.026,.162,u))*(1.-smoothstep(.19,.295,h));
  pigment=mix(pigment,ivory,.51*muzzle);
  pigment=mix(pigment,locked,joined);
  #if defined(RIDER) || defined(AIRBORNE)
    if(family>2.5){
      // Leave a small asymmetric part of the original mask on the cheek or rump.
      vec2 spot=vec2(u-(a<.55 ? .20 : .79),h-.32+side*(b-.52));
      float mask=patchMask(spot,vec2(.084+.058*b,.113+.035*a),edge);
      pigment=mix(pigment,ivory,(1.-mask)*smoothstep(0.,.62,joined));
    }
  #endif
  #ifdef RIDER
    pigment*=mix(lighting.z,1.,family>2.5 ? .14 : .12)*(1.+fibre);
  #else
    pigment*=lighting.z*(1.+fibre);
  #endif
  #ifdef VALLEY
    // Keep the darker coat under the pale blaze when its edges become subpixel.
    vec3 baseCoat=family<.5?mix(cocoa,brown,.52):family<1.5?dark*.69:family<2.5?tan:ivory;
    pigment=mix(pigment,baseCoat*lighting.z,.38*smoothstep(.012,.095,lighting.y));
  #endif
  float rim=pow(max(0.,1.-facing),3.)*(.035+.057*light);
  float contact=.70+.30*smoothstep(.005,.208,h);
  #ifdef RIDER
    diffuse=vec3(.863,.856,.847)+.069*n.y+.104*light;
    contact=1.;
    rim=(.033+.014*light)*(1.-facing)*(1.-facing);
    if(part<.5) pigment=mix(pigment,ivory,.29*(1.-smoothstep(.01,.22,u)));
  #elif defined(CLOSE)
    float black=1.-smoothstep(.245,.39,pigment.r);
    float gloss=black*(.55+.40*tuft+1.45*fibre);
    rim+=gloss*(.12*(1.-facing)*(1.-facing)+.047*light);
  #else
    diffuse*=.85+.19*smoothstep(.04,.428,h);
    contact=.59+.41*smoothstep(.005,.225,h);
    rim+=.072*(1.-facing)*(1.-facing);
  #endif
  ${running?`
  // Broad warm backscatter, with the undercoat in shade along the flanks.
  float wrap=.5+.5*dot(n,sun);
  float openFur=smoothstep(.07,.43,h)*(.74+.26*smoothstep(-.42,.82,n.y));
  diffuse=vec3(.79,.75,.72)+vec3(.32,.29,.24)*wrap+.08*n.y;
  contact=.39+.61*openFur;
  rim=.034*(1.-facing)*wrap;
  `:''}vec3 c=(pigment*diffuse+rim)*contact;
  #ifdef DISTANT
    // A subpixel eye on the cheek of the small airborne mesh.
    vec2 eyeOffset=vec2(u-.112,h-.346);
    float eyeMask=1.-smoothstep(.0005,.0022,dot(eyeOffset,eyeOffset));
    if(part<.5) c=mix(c,vec3(.078,.053,.045),eyeMask);
  #endif
  if(part>.5 && part<1.5){
    float fold=smoothstep(.35,1.,abs(detail.x));
    vec3 skin=mix(vec3(.43,.298,.256),vec3(.718,.516,.448),a);
    float fuzz=smoothstep(.38,.93,detail.y);
    c=mix(skin,pigment,.32+.20*fold+.38*fuzz)*(.62+.25*light+.16*fold+.10*detail.y);
    c*=1.+fuzz*.085*tuft;
  }
  #if !defined(DISTANT) || defined(RIDER)
  else if(part>1.5 && part<2.5){
    c=mix(vec3(.435,.366,.309)*(.81+.19*light),c*.72,smoothstep(.24,.46,pigment.r));
  }else if(part>2.5 && part<3.5){
    vec3 halfDir=normalize(toEye+vec3(-.29,.86,.27));
    float glint=smoothstep(.970,.998,dot(n,halfDir));
    c=vec3(.072,.045,.031)+vec3(.054,.045,.04)*light+vec3(.86,.845,.79)*glint;
  }else if(part>5.5 && part<7.5){
    vec3 skin=b<.32 ? vec3(.26,.235,.232) : b<.71 ? vec3(.84,.585,.509) : vec3(.914,.815,.753);
    skin=mix(skin,pigment,.22);
    c=skin*diffuse*(.78+.20*smoothstep(.001,.024,h));
    if(part>6.5) c=mix(c,b<.25?dark:ivory,.57);
  }
  #endif
  #ifdef CLOSE
  // The skin and nostrils follow the muzzle surface, with a tiny shadow below.
  if(part<.5 && u<.049){
    float x=abs(side), y=h-.265;
    float branch=abs(y-.38*x);
    float nose=1.-smoothstep(.004,.010,branch+.27*x);
    nose=max(nose,(1.-smoothstep(.001,.004,x))*(1.-smoothstep(.004,.016,abs(y+.006))));
    float slit=1.-smoothstep(.65,1.22,length(vec2((x-.012)/.006,(y-.39*x+.001)/.0023)));
    vec3 leather=mix(vec3(.773,.589,.517),vec3(.31,.214,.176),1.-smoothstep(.18,.55,pigment.r));
    c=mix(c,leather*diffuse,.87*nose);
    c*=1.-.59*slit;
    c*=1.-.21*(1.-smoothstep(.001,.005,abs(y+.023)))*(1.-smoothstep(.008,.024,x));
    // Fine whiskers lie against the cheek. Fade them before the silhouette.
    float line=abs(fract((h+.24*x-.19)*60.)-.5);
    float whisker=(1.-smoothstep(.01,.115,line))*smoothstep(.025,.061,x);
    c*=1.-.12*whisker*(1.-smoothstep(.023,.048,u))*(1.-smoothstep(.02,.052,abs(y)));
  }
  #endif
  #ifdef RIDER
    // Occlusion at the roots follows the animal, including on the chin and rump.
    float crown=smoothstep(.14,.446,h);
    float openSide=part<.5 ? smoothstep(.04,.94,detail.x) : crown;
    float ambient=.22+.78*lighting.x;
    float contactShade=.44+.56*crown*(.08+.92*openSide);
    if(part>.5 && part<1.5) contactShade=.86;
    if(part>5.5 && part<7.5) contactShade=.81;
    float exposure=1.05;
    if(role>10.5 && role<13.5) exposure*=.82;
    if(role==6.) c=mix(c,vec3(.78,.53,.46)*diffuse,.44);
    if(role>4.5 && role<5.5){
      c=mix(c,vec3(.95,.54,.496)*diffuse*(1.+fibre),.93);
      contactShade=.97;
    }
    if(role>1.5 && role<2.5) exposure*=.84;
    if(role>2.5 && role<3.5){
      exposure*=.54;
      if(part>.5) c=mix(c,locked,.85);
      // Broad reflection across the black backs, separate from the white glint.
      float sheen=max(0.,dot(n,normalize(toEye+vec3(-.22,.63,.21))));
      c+=vec3(.136,.151,.17)*crown*pow(sheen,14.);
    }
    if(role>3.5 && role<4.5){exposure=1.42;contactShade=1.;}
    float gain=ambient*exposure;
    if(seal<1.){
      // Keep the open pile legible down to its roots, including the rear layer.
      float openGain=backing ? clamp(.60+.22*lighting.x+.08*crown,.60,.92) :
        max(.60,gain*contactShade);
      gain=mix(openGain,gain,seal);
      contactShade=mix(1.,contactShade,seal);
    }
    c*=gain;
  #else
    c*=lighting.x;
  #endif
  // Compress warm highlights before the output clips.
  #ifdef RIDER
    // Soft shoulder with a display-space asymptote below 235/255.
    vec3 excess=max(c-.80,vec3(0.));
    c=(c-excess*excess/(.121+excess))*contactShade;
  #elif defined(DISTANT)
    c=min(c,vec3(.931,.915,.882));
  #else
    vec3 excess=max(c-.82,vec3(0.));
    c-=excess*excess/(.14+excess);
  #endif
  #ifdef VALLEY
    float contour=max(0.,1.-facing);
    float edgeLight=contour*contour*smoothstep(.06,.58,n.y+.24*light);
    edgeLight*=smoothstep(.13,.36,h)*(.88+.55*fibre);
    float farMix=smoothstep(.019,.15,lighting.y);
    float crown=smoothstep(.43,1.33,lighting.z);
    float earLight=part>.5 && part<1.5 ? .35*smoothstep(.29,.88,abs(detail.x)) : 0.;
    ${running?`
    float velvet=(1.-facing)*smoothstep(.12,.78,wrap)*openFur;
    c*=vec3(1.,.90,.81)*(.84+.19*crown);
    c+=vec3(1.,.734,.421)*(.015+.154*velvet*(1.+fibre)+.22*earLight);
    vec3 pale=max(c-.59,vec3(0.));
    c-=pale*pale/(.29+pale);
    `:`c*=vec3(.96,.806,.715)*(.54+.47*smoothstep(.025,.46,h))*(.76+.29*crown);
    c+=vec3(.033,.022,.025)+vec3(1.,.738,.316)*(.76*edgeLight*(.36+.67*crown)+earLight+.14*light);`}
    // At distance follow the light wrapping the fold. Retain a little
    // colour variation within the fleece, suppress individual hard glints.
    float lift=smoothstep(.37,2.43,lighting.z);
    vec3 mass=mix(vec3(.144,.081,.073),vec3(.89,.60,.343),lift);
    mass*=.86+.14*smoothstep(.05,.41,h);
    c=mix(c,mass,farMix*(${globalThis.wallMode==='1' || globalThis.runMode==='1'?'.24':'.76'}+.13*smoothstep(.14,.38,lighting.y)));
    c=mix(c,vec3(.93,.627,.335),${globalThis.wallMode==='1' || globalThis.runMode==='1'?'.37':'.72'}*lighting.y);
    c=mix(c,vec3(.903,.619,.354),farHaze);
    vec3 shoulder=max(vec3(0.),c-.8);
    c-=shoulder*shoulder/(.18+shoulder);
  #else
    c=mix(c,sky,.44*lighting.y);
  #endif
  #ifdef RIDER
    if(backing) c=mix(c,liningShade(family,seed,0.),smoothstep(0.,.88,seal)*(role==8.?.32:1.));
  #endif
  gl_FragColor=vec4(c,1.);
}`;

// Separate transparent contact pass keeps the whole opaque coat free of discard.
export const contactVertex = `
attribute vec4 origin;
attribute vec4 motion;
attribute vec4 markings;
uniform vec3 dimensions;
varying vec2 ellipse;
varying float strength;
#ifdef PAWS
varying vec4 soleZ, soleY;
vec2 contactPoint(float front,float left,float rate,float phase){
  ${running?pawShadow:stepShader}
  float activeStep=smoothstep(.012,.16,rate);
  return vec2(mix(-.29,.228,front)+activeStep*stepZ,activeStep*stepY);
}
#endif
void main(){
  #ifdef PAWS
    vec2 a=contactPoint(0.,0.,motion.w,fract(motion.z));
    vec2 b=contactPoint(1.,0.,motion.w,fract(motion.z));
    vec2 c=contactPoint(0.,1.,motion.w,fract(motion.z));
    vec2 d=contactPoint(1.,1.,motion.w,fract(motion.z));
    soleZ=vec4(a.x,b.x,c.x,d.x);
    soleY=vec4(a.y,b.y,c.y,d.y);
  #endif
  vec3 base=origin.xyz;
  vec2 dir=motion.xy;
  dir=dot(dir,dir)<.001 ? vec2(0.,1.) : normalize(dir);
  vec3 p=position*dimensions*origin.w;
  p=vec3(dir.y*p.x+dir.x*p.z,p.y,dir.y*p.z-dir.x*p.x);
  #ifdef STUDIO
    p.y-=.073*p.z;
    strength=.56;
  #else
    ${running?ground+'\n    base.y-=ground;\n    ':''}if(base.y>.08${running?'':' || markings.z>.25'}){gl_Position=vec4(2.,2.,2.,1.);return;}
    strength=.67*(1.-smoothstep(0.,.08,base.y));
    base.y=${globalThis.runMode==='1'?'ground+.008':'0.'};
  #endif
  #ifdef RUNNER
    // Extend a soft shadow away from the setting sun.
    p.z+=.037*origin.w*(1.+uv.y*.52);
    p.x*=1.22;
  #endif
  ellipse=uv;
  gl_Position=projectionMatrix*viewMatrix*vec4(base+p,1.);
}`;
export const contactFragment = `
varying vec2 ellipse;
varying float strength;
#ifdef PAWS
varying vec4 soleZ, soleY;
#endif
void main(){
  float falloff=1.-smoothstep(.015,.99,dot(ellipse,ellipse));
  float alpha=falloff*falloff;
  #ifdef PAWS
    vec4 dx=(ellipse.x*.38-vec4(.176,.13,-.176,-.13))/.077;
    vec4 dz=(ellipse.y*.57-soleZ)/vec4(.133,.093,.133,.093);
    vec4 shade=(1.-smoothstep(vec4(.03),vec4(1.),dx*dx+dz*dz))*(1.-smoothstep(vec4(0.),vec4(.036),soleY));
    alpha=mix(.86*alpha,1.31,max(max(shade.x,shade.y),max(shade.z,shade.w)));
  #endif
  gl_FragColor=vec4(.096,.069,.056,strength*alpha);
}`;
