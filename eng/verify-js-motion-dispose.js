// Run as the sample's module for four frames. Leave the geometry live on purpose.
import * as THREE from 'three';
import {motionOf} from 'engine/motion';
const renderer=new THREE.WebGLRenderer(), scene=new THREE.Scene(), camera=new THREE.PerspectiveCamera();
document.body.appendChild(renderer.domElement);
const box=new THREE.Mesh(new THREE.BoxGeometry(),new THREE.MeshBasicMaterial());
scene.add(box); camera.position.z=3;
const target=new THREE.WebGLRenderTarget(64,64), motion=motionOf(renderer,target);
renderer.setAnimationLoop(()=>{
  motion.begin(); box.geometry.attributes.position.needsUpdate=true;
  renderer.setRenderTarget(target); renderer.render(scene,camera);
  renderer.setRenderTarget(null); renderer.render(scene,camera);
});