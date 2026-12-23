# js-character: a character that walks, runs, jumps and rides platforms

Plain three.js; the same files run in a browser. `src/character.js` is the movement (copy it into a game), `src/index.js` the
keyboard, mouse and gamepad, the camera and the body, `src/level.js` a small test level.

```powershell
& "$sdk/new-game.ps1" -Template js-three -Name Walker -OutputDirectory C:\games\Walker
Copy-Item "$sdk/examples/js-character/src/*" C:\games\Walker\src -Force
& "$sdk/dev-game.ps1" start -Project C:\games\Walker
```

```js
import {Character, LevelOctree} from './character.js';
const world = new LevelOctree().fromGraphNode(level);           // the level's meshes, once, before play
const character = new Character(world, new THREE.Vector3(0, 0, 0), {jumpHeight: 1.5});
// each frame:
character.update(dt, {x, z, run});                              // x, z: the direction to go, length 0..1
model.position.copy(character.position);                        // the feet
// when the button goes down: character.jump();   when it comes up: character.releaseJump();   (a short press jumps less high)
```

Speeds, jump height, the steepest slope and the highest step are in `defaults` at the top of `character.js`, with units.
`character.grounded` and `character.velocity` choose an animation. Walking up a slope or steps keeps the horizontal speed.

- Lifts, moving platforms, turntables and doors: `character.movers = [new Mover(mesh)]`. Move and turn the mesh as you like, each
  frame before `character.update`; the character rides on it, keeps its speed in a jump and is pushed by it. Add
  `character.turned` to the model's `rotation.y`. A mover has few triangles (boxes), is not part of the level's tree, and moves by
  less than 0.35 m (the radius) in a frame.
- Other characters: `character.others = everyone` (one array for all, itself included). They stop each other and slide round;
  nobody is pushed away, and nobody can stand on a head.
- Events: `character.addEventListener('land', e => ...)` with `e.speed` (m/s) and `e.fall` (m), `'jump'`, and `'crushed'` (between a
  mover and something else: it goes back to its last safe place).
- Boxes that are pushed and fall belong to a physics library (`cannon-es`). The camera does not see movers.
- Building the tree takes time with the number of triangles (about 0.2 s for 10,000 and 1.7 s for 100,000). Give it simple
  shapes instead of the drawn ones: `fromGraphNode(collisionGroup)`; the group need not be in the scene.
- `LevelOctree` is three.js' `Octree` with a margin at the top and fewer levels. With `Octree` itself, a flat top of the level can
  be missing, and boxes that overlap with sides in one plane can fill the memory.
