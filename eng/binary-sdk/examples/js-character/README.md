# js-character: an animated character that walks, runs, jumps and rides platforms

Plain three.js; the same files run in a browser. `src/character.js` is the movement (copy it into a game), `src/model.js` an
animated model on it, `src/pose.js` its feet on steps and slopes, its look and its lean, `src/hero.glb` that model,
`src/index.js` the keyboard, mouse and gamepad and the camera, `src/touch.js` a stick, a look area and a jump button for fingers,
`src/level.js` a small test level.

```powershell
& "$sdk/new-game.ps1" -Template js-three -Name Walker -OutputDirectory C:\games\Walker
Copy-Item "$sdk/examples/js-character/src/*" C:\games\Walker\src -Force
& "$sdk/dev-game.ps1" start -Project C:\games\Walker
```

```js
import {Character, LevelOctree} from './character.js';
import {loadModel, Model} from './model.js';
const world = new LevelOctree().fromGraphNode(level);           // the level's meshes, once, before play
const character = new Character(world, new THREE.Vector3(0, 0, 0), {jumpHeight: 1.5});
const model = new Model(await loadModel('./hero.glb'), character);   // one file serves any number of Models
scene.add(model.object);
// each frame:
character.update(dt, {x, z, run});                              // x, z: the direction to go, length 0..1
model.update(dt);                                               // places the model and chooses its clips (or poses.update, below)
// when the button goes down: character.jump();   when it comes up: character.releaseJump();   (a short press jumps less high)
```

Speeds, jump height, the steepest slope and the highest step are in `defaults` at the top of `character.js`, with units.
Walking up a slope or steps keeps the horizontal speed.

- Lifts, moving platforms, turntables and doors: `character.movers = [new Mover(mesh)]`. Move and turn the mesh as you like, each
  frame before `character.update`; the character rides on it, keeps its speed in a jump and is pushed by it. A mover has few triangles (boxes), is not part of the level's tree, and moves by
  less than 0.35 m (the radius) in a frame.
- Other characters: `character.others = everyone` (one array for all, itself included). They stop each other and slide round;
  nobody is pushed away, and nobody can stand on a head.
- Events: `character.addEventListener('land', e => ...)` with `e.speed` (m/s) and `e.fall` (m), `'jump'`, and `'crushed'` (between a
  mover and something else: it goes back to its last safe place).
- Boxes that are pushed, and a level that need not be prepared: `Character` of `js/engine/character.js` (docs/js-backend.md). The camera does not see movers.
- Building the tree takes time with the number of triangles (about 0.2 s for 10,000 and 1.7 s for 100,000). Give it simple
  shapes instead of the drawn ones: `fromGraphNode(collisionGroup)`; the group need not be in the scene.
- `LevelOctree` is three.js' `Octree` with a margin at the top and fewer levels. With `Octree` itself, a flat top of the level can
  be missing, and boxes that overlap with sides in one plane can fill the memory.

## Feet, look and lean

```js
import {Poses} from './pose.js';
const poses = new Poses({capacity: 64});                        // one for everybody; the most people there will be
poses.add(model);                                               // right after new Model(...); poses.remove(model) when it goes
// each frame, after every character.update, instead of model.update(dt):
model.look = new THREE.Vector3(0, 1.5, 3);                      // a point in the world, or null
poses.update(dt);
```

- Feet stand on the ground under them: steps, slopes, movers. The body goes down for the lower foot, a foot in motion rises before
  a step. In the air the clip alone counts.
- Head, neck and chest turn to `model.look`, up to 70 degrees; not to a point behind.
- The body leans into starts, stops and curves. How much, how far and how fast: `defaults` at the top of `pose.js`.
- Another model needs the names of its bones: `poses.add(model, {hips: 'mixamorigHips', chest: null, ...})` (`bones` in
  `pose.js`). Two legs of thigh, shin and foot; the thighs hang on the hips.
- The ground is the level given to `Character`: with simple shapes instead of the drawn ones, the feet stand on the simple ones.
- On stairs a foot goes up to 12 cm forward or back from where the clip puts it, to have its whole sole on one step (`shiftMost`; `toe`
  and `heel` are the length of the sole from the ankle). On steps less deep than the sole it stays where the clip puts it.

It is built as an ECS: `pose-systems.js` holds a row per person and per leg in typed arrays, and its systems (`reach`, `solve`) loop over
the rows. They run as JavaScript everywhere, and that is fast enough: 1000 people take 0.6 ms a frame (Windows, 16 threads). The same
systems convert to C# on the threads of the engine's ECS, with the same results to the last bit. For these two that gains nothing up to
1000 people (0.8 ms); it is worth it once you add heavier work to the rows:

```powershell
Copy-Item "$sdk/examples/js-character/ts","$sdk/examples/js-character/tsconfig.json" C:\games\Walker -Recurse   # tsconfig's typeRoots: where TypeScript is
& "$sdk/dev-game.ps1" offload add ts/pose-systems.ts:PoseSystems.solve -Project C:\games\Walker    # and PoseSystems.reach
```

Change `ts/pose-systems.ts`, not `src/pose-systems.js`: `tsc -p tsconfig.json` writes that one.

## Another model

```js
const file = await loadModel('./Fox.glb', {
  clips: {idle: 'Survey', walk: 'Walk', run: 'Run', jump: 'Run', fall: 'Run', land: 'Survey'},   // its names; one may serve twice
  walkCycle: 1.2, runCycle: 2.5,     // m that one round of the walk and the run goes
  scale: 0.012, facing: 0,           // to metres; facing (radians) if it does not look along +z
});
```

- A name that the file does not have stops with the list of the names it has.
- The clips stay in place: `character.js` moves the model. A walk that moves its root bone forward needs that track removed.
- `walkCycle` and `runCycle` keep the feet from sliding: change them until a foot on the ground stays there.
- The model's origin is between its feet. The capsule (`radius`, `height` in `character.js`) should be about its size.
- There is one walk, forward: the model turns to where it goes.
- `node make-model.mjs <SDK>/js/three/r174` writes `src/hero.glb` again: its shape and its poses are numbers in that file.
