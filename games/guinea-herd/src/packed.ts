import * as THREE from 'three';

// The unit icosahedron contains a sphere of radius 0.794654. Shell uses 0.7946.
export function hull() {
  const g=new THREE.InstancedBufferGeometry(), f=(1+Math.sqrt(5))/2;
  const unit=[
    -1,f,0, 1,f,0, -1,-f,0, 1,-f,0, 0,-1,f, 0,1,f, 0,-1,-f, 0,1,-f,
    f,0,-1, f,0,1, -f,0,-1, -f,0,1
  ].map(v=>v/Math.sqrt(1+f*f));
  g.setIndex([0,11,5,0,5,1,0,1,7,0,7,10,0,10,11,1,5,9,5,11,4,11,10,2,10,7,6,7,1,8,
    3,9,4,3,4,2,3,2,6,3,6,8,3,8,9,4,9,5,2,4,11,6,2,10,8,6,7,9,8,1]);
  g.setAttribute('position',new THREE.Float32BufferAttribute(unit,3));
  return g;
}

// Shared by the retiring coat and the filler underneath it.
export const liningColour = `
vec3 liningShade(float family,float seed,float height){
  vec3 hair=family<.5 ? vec3(.48,.30,.205) : family<1.5 ? vec3(.15,.118,.10) :
    family<2.5 ? vec3(.78,.64,.47) : vec3(.885,.858,.803);
  return hair*(.234+.033*height+.032*seed);
}`;

// Only the inner lining uses this program. Every centre belongs to a settled animal.
export const liningVertex = `
attribute vec4 origin;
attribute vec4 markings;
uniform float packedRadius;
varying vec3 shade;
${liningColour}
void main(){
  float r=markings.z<7.5 ? packedRadius : markings.z<8.5 ? .061 : markings.z<9.5 ? .065 : .049;
  shade=liningShade(markings.x,markings.y,position.y);
  gl_Position=projectionMatrix*viewMatrix*vec4(origin.xyz+position*(r*origin.w),1.);
}`;

export const liningFragment = `
varying vec3 shade;
void main(){gl_FragColor=vec4(shade,1.);}
`;
