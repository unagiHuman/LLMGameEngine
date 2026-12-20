import * as T from 'three';
import {instances} from './range.ts';

// Each distant animal still occupies its own depth-tested, oriented silhouette.
export function distant(scene:T.Scene){
  const g=new T.InstancedBufferGeometry();
  g.setAttribute('position',new T.Float32BufferAttribute([-1,-1,0,1,-1,0,1,1,0,-1,1,0],3));
  g.setIndex([0,1,2,0,2,3]);
  return instances(scene,g,new T.ShaderMaterial({side:T.DoubleSide,vertexShader:`
    attribute vec4 body,path;
    varying vec2 q; varying vec3 fur;
    void main(){
      vec4 centre=viewMatrix*vec4(body.xyz+vec3(0.,.067*body.w,0.),1.);
      vec2 f=vec2(dot(vec3(viewMatrix[0].x,viewMatrix[1].x,viewMatrix[2].x),vec3(path.x,0.,path.y)),
        dot(vec3(viewMatrix[0].y,viewMatrix[1].y,viewMatrix[2].y),vec3(path.x,0.,path.y)));
      float a=length(f);
      vec2 d=a>.001?f/a:vec2(1.,0.);
      q=position.xy;
      centre.xy+=(d*q.x*(.089+.061*a)+vec2(-d.y,d.x)*q.y*.082)*body.w;
      gl_Position=projectionMatrix*centre;
      vec3 c=path.z<.5?vec3(.54,.33,.2):path.z<1.5?vec3(.23,.153,.125):path.z<2.5?vec3(.73,.52,.32):vec3(.86,.747,.57);
      // Keep the unresolved pelts in the same warm haze and shadow
      // range as the last mesh. A bright fringe exposes the budget cutoff.
      float haze=1.-exp(-.016*max(0.,-centre.z-2.));
      float lift=smoothstep(.37,2.43,path.w);
      vec3 mass=mix(vec3(.144,.081,.073),vec3(.89,.60,.343),lift);
      c*=vec3(.97,.91,.88)*path.w;
      c/=(1.+max(c-.55,vec3(0.)));
      fur=mix(mix(c,mass,.35),vec3(.93,.627,.335),.37*haze);
    }`,fragmentShader:`varying vec2 q;varying vec3 fur;
      void main(){
        float r=dot(q,q);if(r>1.)discard;
        gl_FragColor=vec4(fur*(1.1-.48*r+.11*q.y),1.);
      }`}),100000,['body','path']);
}
