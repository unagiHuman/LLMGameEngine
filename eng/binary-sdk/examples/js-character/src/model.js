// An animated model on a Character: which clip plays, from how the character moves. Plain three.js.
//   const file = await loadModel('./hero.glb');
//   const model = new Model(file, character);   scene.add(model.object);   each frame, after character.update: model.update(dt);
import {AnimationMixer, LoopOnce} from 'three';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {clone} from 'three/addons/utils/SkeletonUtils.js';

// For another model: its clips' names (one may serve twice, e.g. jump: 'Run'), and how far (m) one round of its walk and run goes. null: as the file says (hero.glb does).
export const defaults = {
  clips: {idle: 'idle', walk: 'walk', run: 'run', jump: 'jump', fall: 'fall', land: 'land'},
  walkCycle: null, runCycle: null,   // m. Too short: the feet run on the spot. Too long: they slide
  scale: 1, facing: 0,               // facing: radians to turn a model that does not look along +z
  walkFrom: 1,                       // m/s: from here on it walks; below, partly stands
  blend: 0.08,                       // s: a change of clip is two thirds done after this time
  turn: 0.07,                        // s: the same for the direction
  landFall: 0.5, landTime: 0.4,      // m, s: from this fall on it bends its knees, for this long
};

/** Loads the file once, for any number of Models. */
export async function loadModel(url, settings = {}) {
  const s = {...defaults, ...settings, clips: {...defaults.clips, ...settings.clips}};
  const {scene, animations} = await new GLTFLoader().loadAsync(url);
  const clips = {}, missing = [];
  for (const [use, name] of Object.entries(s.clips)) {
    const clip = animations.find(clip => clip.name === name);
    if (clip) clips[use] = clip.clone(); else missing.push(`${use} ('${name}')`);   // a copy: one clip may serve two uses
  }
  if (missing.length) throw new Error(`${url} has no clip for ${missing.join(', ')}. It has: ${animations.map(clip => `'${clip.name}'`).join(', ') || 'none'}. Set their names in clips (model.js).`);
  let cycles; scene.traverse(node => cycles ??= node.userData.cycles);
  s.walkCycle ??= cycles?.walk; s.runCycle ??= cycles?.run;
  if (!s.walkCycle || !s.runCycle) throw new Error(`${url} does not say how far one round of its walk and run goes: set walkCycle and runCycle (model.js).`);
  scene.traverse(mesh => { if (mesh.isMesh) mesh.castShadow = true; });
  return {scene, clips, settings: s};
}

export class Model {
  constructor({scene, clips, settings}, character) {
    this.character = character; this.settings = settings;
    this.object = clone(scene);                          // its own bones; geometry and materials are shared
    this.object.scale.setScalar(settings.scale);
    this.angle = 0;
    this.mixer = new AnimationMixer(this.object);
    this.actions = {}; this.weights = {};
    for (const [use, clip] of Object.entries(clips)) {
      const action = this.actions[use] = this.mixer.clipAction(clip).play();
      this.weights[use] = use === 'idle' ? 1 : 0;
      if (use === 'jump' || use === 'land') { action.setLoop(LoopOnce); action.clampWhenFinished = true; }
      if (use === 'walk' || use === 'run') action.timeScale = 0;   // placed by the way walked, below
    }
    this.round = 0;                                      // where in the walk's round, 0..1
    this.jumped = false; this.sinceLand = Infinity; this.bend = 0;
    character.addEventListener('jump', () => { this.jumped = true; this.actions.jump.reset(); });
    character.addEventListener('land', ({fall}) => {
      if (fall < settings.landFall) return;
      this.sinceLand = 0; this.actions.land.reset();
      this.bend = 1 - 0.6 * Math.min(1, Math.hypot(character.velocity.x, character.velocity.z) / settings.walkFrom);   // less, and shorter, when it runs on
    });
  }

  update(dt) {
    const {character, settings: s, actions, weights} = this, v = character.velocity, speed = Math.hypot(v.x, v.z);   // on a platform: relative to it
    const {walkSpeed, runSpeed} = character.settings, near = time => 1 - Math.exp(-dt / time);

    // How much of each clip there should be: together always 1.
    const goal = {idle: 0, walk: 0, run: 0, jump: 0, fall: 0, land: 0};
    if (character.grounded) {
      this.jumped = false;
      const go = Math.min(1, speed / s.walkFrom), run = Math.min(1, Math.max(0, (speed - walkSpeed) / (runSpeed - walkSpeed)));
      goal.land = this.sinceLand < s.landTime * this.bend ? this.bend : 0;
      const rest = 1 - goal.land;
      goal.idle = (1 - go) * rest; goal.walk = go * (1 - run) * rest; goal.run = go * run * rest;
    } else {
      this.sinceLand = Infinity;
      goal[this.jumped && v.y > 0 ? 'jump' : 'fall'] = 1;
    }
    this.sinceLand += dt;
    const part = near(s.blend);
    for (const use in weights) actions[use].setEffectiveWeight(weights[use] += (goal[use] - weights[use]) * part);

    // Walk and run in step with each other, and with the ground.
    const share = weights.walk + weights.run > 1e-6 ? weights.run / (weights.walk + weights.run) : 0;
    if (character.grounded) this.round = (this.round + speed * dt / (s.walkCycle + (s.runCycle - s.walkCycle) * share)) % 1;
    for (const use of ['walk', 'run']) actions[use].time = this.round * actions[use].getClip().duration;
    this.mixer.update(dt);

    this.angle += character.turned;
    if (speed > 0.2) {
      const to = Math.atan2(v.x, v.z) - this.angle;
      this.angle += Math.atan2(Math.sin(to), Math.cos(to)) * near(s.turn);
    }
    this.object.rotation.y = this.angle + s.facing;
    this.object.position.copy(character.position);
  }
}
