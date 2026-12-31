// The game's module script: plain three.js, as in a browser. 'three' resolves from node_modules (the SDK's r174 copy
// unless the game has its own node_modules/three). Save this file during `dev-game.ps1 start` to see the change.
// Lighting, reflections, wear and focus: "Improve the look" in the SDK's docs/js-backend.md.
import * as THREE from 'three';
import {OrbitControls} from 'three/addons/controls/OrbitControls.js';
import {prepare} from '../js/engine/prepare.js';

const renderer = new THREE.WebGLRenderer({antialias: !globalThis.EngineXR});
renderer.setPixelRatio(window.devicePixelRatio);
renderer.setSize(window.innerWidth, window.innerHeight);
document.body.appendChild(renderer.domElement);

const scene = new THREE.Scene();
scene.background = new THREE.Color(0x20252e);
const camera = new THREE.PerspectiveCamera(50, window.innerWidth / window.innerHeight, 0.1, 100);
camera.position.set(3, 2.2, 4);
const controls = new OrbitControls(camera, renderer.domElement);
controls.target.set(0, 0.5, 0);
controls.update();

scene.add(new THREE.HemisphereLight(0xdfe8ff, 0x3a3328, 1.0));
const sun = new THREE.DirectionalLight(0xffffff, 2.5);
sun.position.set(4, 8, 5);
scene.add(sun);

const box = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), new THREE.MeshStandardMaterial({color: 0xe2703a, roughness: 0.45}));
box.position.y = 0.5;
scene.add(box);
const ground = new THREE.Mesh(new THREE.PlaneGeometry(10, 10), new THREE.MeshStandardMaterial({color: 0x4a5563, roughness: 0.9}));
ground.rotation.x = -Math.PI / 2;
scene.add(ground);

window.addEventListener('resize', () => {
  camera.aspect = window.innerWidth / window.innerHeight;
  camera.updateProjectionMatrix();
  renderer.setPixelRatio(window.devicePixelRatio); // another monitor, or the browser's zoom
  renderer.setSize(window.innerWidth, window.innerHeight);
});

// Native OpenXR owns tracking, frame timing and each Vulkan target.
// Keep the regular desktop and web orbit demo unchanged.
if (globalThis.EngineXR) {
  startWorkshop();
} else {
  const loading = document.getElementById('loading');
  prepare(renderer, scene, camera, {progress: k => { loading.style.width = `${k * 100}%`; }}).then(() => {
    loading.remove();
    renderer.setAnimationLoop(time => {
      box.rotation.y = time / 1000 * 0.8;
      controls.update();
      renderer.render(scene, camera);
    });
  });
}

function startWorkshop() {
  controls.dispose();
  scene.remove(box);
  scene.background.setHex(0x142638);
  ground.material.color.setHex(0x314955);
  ground.scale.setScalar(1.6);
  const V = THREE.Vector3;
  const rig = new THREE.Group();
  rig.position.y = 1.4;
  camera.position.set(0,0,0);
  camera.quaternion.identity();
  rig.add(camera);
  scene.add(rig);
  const stats = {updates:0, grabs:0, throws:0, teleports:0, resets:0, clicks:0};
  const unit = new THREE.BoxGeometry();
  function part(parent, color, x,y,z, w,h,d, lit=false) {
    const mat = lit ? new THREE.MeshStandardMaterial({color,roughness:.58}) : new THREE.MeshBasicMaterial({color});
    const mesh = new THREE.Mesh(unit,mat);
    mesh.scale.set(w,h,d);
    mesh.position.set(x,y,z);
    parent.add(mesh);
    return mesh;
  }
  function ring(parent,color,r,width) {
    const obj = new THREE.Mesh(new THREE.RingGeometry(r-width,r,48),new THREE.MeshBasicMaterial({color,side:THREE.DoubleSide}));
    parent.add(obj);
    return obj;
  }
  const mint=0x65f3c3, ink=0x132e41;
  const grid = new THREE.GridHelper(16,32,0x608593,0x42616b);
  grid.position.y=.002;
  scene.add(grid);
  for(const side of [-1,1]) {
    part(scene,0x264458,side*3.95,1.25,-3,.12,2.5,9,true);
    for(let i=0;i<6;i++) part(scene,0x537588,side*3.87,1.25,1-i*1.5,.02,2.5,.035);
  }
  part(scene,0x244056,0,1.25,-5,8,2.5,.1,true);
  part(scene,mint,0,2.43,-4.94,7.9,.027,.02);
  // Small raised workbench, with a bright edge to make reach and depth easy to judge.
  const top=.77, size=.23, half=size/2;
  part(scene,ink,0,top-.055,-1.25,1.65,.11,.86,true);
  part(scene,mint,0,top-.04,-.816,1.61,.012,.01);
  for(const x of [-.69,.69])part(scene,0x48667b,x,.34,-1.25,.09,.68,.73,true);
  const blocks=[];
  for(const [i,color] of [0xff7445,0x65d9ee,0xffce55,0xa984ff,0x58e4ab,0xff855e].entries()) {
    const mesh=new THREE.Group();
    const body=part(mesh,color,0,0,0,size,size,size,true);
    for(const face of [-1,1]) {
      part(mesh,ink,0,0,face*(half+.001),.115,.115,.002);
      for(let j=0;j<=i%3;j++)part(mesh,color,(j-i%3/2)*.028,0,face*(half+.003),.014,.068,.002);
    }
    const home=new V(((i%3)-1)*.30,top+half+Math.floor(i/3)*size,-1.18);
    mesh.position.copy(home);
    scene.add(mesh);
    blocks.push({mesh,body,home,v:new V(),holder:null});
  }
  part(scene,ink,.85,1.35,-1.6,.39,.26,.04);
  const button=part(scene,mint,.85,1.35,-1.57,.35,.22,.03);
  const icon=new THREE.Mesh(new THREE.RingGeometry(.05,.063,36,1,.72,5.25),new THREE.MeshBasicMaterial({color:ink}));
  icon.position.set(.85,1.35,-1.55);
  scene.add(icon);
  part(scene,ink,.906,1.335,-1.546,.034,.016,.005).rotation.z=.72;
  const marker=ring(scene,mint,.23,.024);
  marker.rotation.x=-Math.PI/2;
  marker.visible=false;
  const bodies=blocks.map(b=>b.body);
  const ray=new THREE.Raycaster();
  const down=new V(0,0,-1);
  const velocity=new V(), up=new V(0,1,0);
  const world=new V(), dir=new V(), rot=new THREE.Quaternion();
  const hands=[0,1].map(i=>{
    const aim=new THREE.Group(),grip=new THREE.Group();
    rig.add(aim,grip);
    const color=i?0xff8f68:0x5ddafa;
    const line=part(aim,color,0,0,-1,.004,.004,2);
    part(grip,ink,0,0,0,.072,.102,.13,true);
    part(grip,color,0,.053,0,.056,.01,.095);
    const hand={aim,grip,line,color,held:null,last:new V(),press:false,squeeze:false,button:false,stick:false};
    return hand;
  });
  function release(h,throwing) {
    if(!h.held)return;
    if(!throwing)h.held.v.setScalar(0);
    else stats.throws++;
    h.held.holder=null;
    h.held=null;
  }
  function reset() {
    for(const h of hands)release(h,false);
    for(const b of blocks){b.mesh.position.copy(b.home);b.v.setScalar(0);}
    rig.position.set(0,1.4,0);
    marker.visible=false;
    stats.resets++;
  }
  function input(h,dt) {
    if(!h.source||!h.aim.visible){release(h,false);return;}
    const pad=h.source;
    h.aim.getWorldPosition(world);
    dir.copy(down).applyQuaternion(h.aim.getWorldQuaternion(rot));
    ray.set(world,dir);
    const hit=ray.intersectObject(button,false)[0];
    const target=ray.intersectObjects(bodies,false)[0];
    const ui=hit&&(!target||hit.distance<target.distance);
    const length=ui?hit.distance:target?.distance??2.4;
    h.line.scale.z=length;
    h.line.position.z=-length/2;
    h.line.material.color.setHex(ui?mint:h.color);
    if(ui)button.material.color.setHex(0xffffff);
    const trigger=pad.trigger>.5, squeeze=pad.squeeze>.5;
    const primary=pad.primary, secondary=pad.secondary;
    if(ui&&trigger&&!h.press){stats.clicks++;reset();}
    if(primary&&!h.button)reset();
    if(secondary&&!h.secondary){rig.position.set(0,1.4,0);marker.visible=false;}
    h.press=trigger; h.button=primary; h.secondary=secondary;
    h.grip.getWorldPosition(world);
    if(squeeze&&!h.squeeze&&h.grip.visible) {
      const near=blocks.filter(b=>!b.holder&&b.mesh.position.distanceTo(world)<.26)
        .sort((a,b)=>a.mesh.position.distanceToSquared(world)-b.mesh.position.distanceToSquared(world))[0];
      const b=near||(!ui&&target?.distance<2.5&&blocks.find(b=>b.body===target.object&&!b.holder));
      if(b){h.held=b;b.holder=h;h.last.copy(world);b.v.setScalar(0);stats.grabs++;}
    }
    if(!squeeze||!h.grip.visible)release(h,h.grip.visible);
    h.squeeze=squeeze;
    if(h.held) {
      const b=h.held;
      b.v.lerp(velocity.subVectors(world,h.last).divideScalar(dt),.55).clampLength(0,7);
      h.last.copy(world);
      b.mesh.position.copy(world);
    }
    if(h===hands[0]) {
      const {x,y}=pad;
      const active=Math.hypot(x,y)>.55;
      if(active&&!hands.some(k=>k.held)) {
        const p=marker.position;
        p.set(x*2.6,0,y*2.6).applyAxisAngle(up,Math.atan2(-dir.x,-dir.z)).add(rig.position);
        p.y=.012;
        marker.visible=Math.abs(p.x)<3.5&&p.z>-4.55&&p.z<3.5&&!(Math.abs(p.x)<1.1&&Math.abs(p.z+1.25)<.76);
      } else if(!active&&h.stick&&marker.visible&&!hands.some(k=>k.held)) {
        rig.position.set(marker.position.x,1.4,marker.position.z);
        stats.teleports++;
        marker.visible=false;
      } else marker.visible=false;
      h.stick=active;
    }
  }
  // Fixed substeps, axis-aligned cubes and a single support plane per contact.
  function simulate(dt) {
    const steps=Math.ceil(dt*180), step=dt/steps;
    for(let k=0;k<steps;k++) {
      for(const b of blocks) {
        if(b.holder)continue;
        const p=b.mesh.position;
        b.v.y-=9.81*step;
        p.addScaledVector(b.v,step);
        const surface=Math.abs(p.x)<.825&&Math.abs(p.z+1.25)<.43&&p.y>top-.02?top:0;
        if(p.y<surface+half){
          p.y=surface+half;
          b.v.y=b.v.y<-.7?-b.v.y*.24:0;
          b.v.x*=.94;b.v.z*=.94;
        }
        if(Math.abs(p.x)>3.75||p.z< -4.8||p.z>5){p.copy(b.home);b.v.setScalar(0);}
      }
      for(let i=0;i<blocks.length;i++)for(let j=i+1;j<blocks.length;j++){
        const a=blocks[i],b=blocks[j];
        if(a.holder||b.holder)continue;
        const p=a.mesh.position,q=b.mesh.position;
        const axis=['x','y','z'].reduce((u,v)=>Math.abs(p[u]-q[u])>Math.abs(p[v]-q[v])?u:v);
        const gap=size-Math.abs(p[axis]-q[axis]);
        if(gap<=0)continue;
        const sign=p[axis]>q[axis]?1:-1;
        if(axis==='y'){
          const [upper,lower]=sign>0?[a,b]:[b,a];
          upper.mesh.position.y+=gap;
          upper.v.y=Math.max(upper.v.y,lower.v.y);
        } else {
          p[axis]+=sign*gap/2;q[axis]-=sign*gap/2;
          const impulse=(b.v[axis]-a.v[axis])*.56;
          if(sign*impulse>0){a.v[axis]+=impulse;b.v[axis]-=impulse;}
        }
      }
    }
  }
  // The swapchain is sRGB. Vulkan encodes the linear shader output once.
  renderer.outputColorSpace=THREE.LinearSRGBColorSpace;
  let lastTime;
  function applyPose(node,pose){
    node.position.fromArray(pose);
    node.quaternion.fromArray(pose,3);
  }
  function track(h,source){
    h.source=source;
    h.aim.visible=h.grip.visible=!!source;
    if(source){
      applyPose(h.aim,source.aim);
      applyPose(h.grip,source.grip);
    } else {
      release(h,false);
      h.press=h.squeeze=h.stick=h.button=h.secondary=false;
      if(h===hands[0])marker.visible=false;
    }
  }
  // Single-pass Vulkan stereo for the workshop's standard, basic and line materials.
  // Keep lighting in the left view basis. Translate the right eye origin in that basis,
  // and put any relative rotation in its off-axis projection.
  const rightCamera = new THREE.PerspectiveCamera();
  const rightFrustum = new THREE.Frustum();
  const rightProject = new THREE.Matrix4();
  const offset = new V();
  const prepared = new WeakSet();
  const restore = [];
  function prepareStereo(material){
    if(prepared.has(material))return;
    prepared.add(material);
    material.onBeforeCompile = shader => {
      shader.uniforms.xrOffset = {value:offset};
      shader.uniforms.xrProject = {value:rightProject};
      const project = THREE.ShaderChunk.project_vertex.replace(
        /gl_Position\s*=\s*projectionMatrix\s*\*\s*mvPosition\s*;/,
        'if(gl_ViewIndex == 1){ mvPosition.xyz += xrOffset * mvPosition.w; gl_Position = xrProject * mvPosition; } else { gl_Position = projectionMatrix * mvPosition; }');
      if(!project.includes('gl_ViewIndex') || !shader.vertexShader.includes('#include <project_vertex>'))
        throw Error('Missing stereo projection in workshop shader');
      shader.vertexShader = '#extension GL_EXT_multiview : require\nuniform vec3 xrOffset;\nuniform mat4 xrProject;\n' +
        shader.vertexShader.replace('#include <project_vertex>',project);
    };
    material.needsUpdate=true;
  }
  function setView(node,{pose,projection}){
    applyPose(node,pose);
    node.projectionMatrix.fromArray(projection);
    node.projectionMatrixInverse.copy(node.projectionMatrix).invert();
  }
  function draw(left,right){
    const {width,height}=left;
    if(renderer.domElement.width!==width||renderer.domElement.height!==height)
      renderer.setSize(width,height,false);
    setView(camera,left);
    if(right){
      setView(rightCamera,right);
      if(!rightCamera.parent)rig.add(rightCamera);
      scene.updateMatrixWorld(true);
      rightProject.multiplyMatrices(rightCamera.projectionMatrix,rightCamera.matrixWorldInverse);
      rightFrustum.setFromProjectionMatrix(rightProject);
      rightProject.multiplyMatrices(rightCamera.matrixWorldInverse,camera.matrixWorld);
      offset.setFromMatrixPosition(rightCamera.matrixWorld).applyMatrix4(camera.matrixWorldInverse).negate();
      rightProject.setPosition(0,0,0).premultiply(rightCamera.projectionMatrix);
      scene.traverseVisible(obj=>{
        if(!obj.material)return;
        prepareStereo(obj.material);
        // Let Three test the left frustum for everything outside the right one.
        if(obj.frustumCulled && rightFrustum.intersectsObject(obj)){
          obj.frustumCulled=false;
          restore.push(obj);
        }
      });
    }
    try {
      renderer.render(scene,camera);
    } finally {
      for(const obj of restore)obj.frustumCulled=true;
      restore.length=0;
    }
  }
  EngineXR.register({
    stats,
    blur(){for(const h of hands)track(h,null);lastTime=undefined;},
    update({time,left,right}){
      const dt=THREE.MathUtils.clamp((time-(lastTime??time-14))/1000,.001,.05);
      lastTime=time;
      stats.updates++;
      track(hands[0],left);track(hands[1],right);
      scene.updateMatrixWorld(true);
      button.material.color.setHex(mint);
      for(const h of hands)input(h,dt);
      simulate(dt);
    },
    renderEye(view){draw(view);},
    renderStereo(left,right){draw(left,right);}
  });
  document.getElementById('loading')?.remove();
}
