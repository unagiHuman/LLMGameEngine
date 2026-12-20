import * as THREE from 'three';

export function ground(scene: THREE.Scene, width: number) {
  scene.background = new THREE.Color(0xd4e0e6);
  const field = new THREE.Mesh(new THREE.PlaneGeometry(width,width),new THREE.ShaderMaterial({
    vertexShader: `
      varying vec2 coord;
      varying float haze;
      void main(){
        coord = position.xy;
        vec4 v = modelViewMatrix*vec4(position,1.);
        haze = smoothstep(24.,205.,-v.z);
        gl_Position = projectionMatrix*v;
      }`,
    fragmentShader: `
      varying vec2 coord;
      varying float haze;
      float hash(vec2 p){
        vec3 q = fract(p.xyx*.1031);
        q += dot(q,q.yzx+33.33);
        return fract((q.x+q.y)*q.z);
      }
      float noise(vec2 p){
        vec2 i = floor(p), f = fract(p);
        f = f*f*(3.-2.*f);
        return mix(mix(hash(i),hash(i+vec2(1,0)),f.x),
                   mix(hash(i+vec2(0,1)),hash(i+1.),f.x),f.y);
      }
      void main(){
        float bands = .64*noise(coord*.088) + .27*noise(coord*.55) + .09*noise(coord*4.);
        vec3 c = mix(vec3(.355,.442,.321),vec3(.697,.681,.467),bands);
        gl_FragColor = vec4(mix(c,vec3(.83,.88,.90),.53*haze),1.);
      }`
  }));
  field.rotation.x = -Math.PI/2;
  scene.add(field);
}
