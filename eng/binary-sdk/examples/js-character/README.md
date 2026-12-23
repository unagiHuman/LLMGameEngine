# js-character: a character that walks, runs and jumps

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
// when the button goes down: character.jump();
```

Speeds, jump height, the steepest slope and the highest step are in `defaults` at the top of `character.js`, with units.
`character.grounded` and `character.velocity` choose an animation. Walking up a slope or steps keeps the horizontal speed.

- The level is static: no moving platforms, no pushing of boxes, no other characters. Things that move belong to a physics
  library (`cannon-es`).
- Building the tree takes time with the number of triangles (about 0.2 s for 10,000 and 1.7 s for 100,000). Give it simple
  shapes instead of the drawn ones: `fromGraphNode(collisionGroup)`; the group need not be in the scene.
- `LevelOctree` is three.js' `Octree` with a margin at the top and fewer levels. With `Octree` itself, a flat top of the level can
  be missing, and boxes that overlap with sides in one plane can fill the memory.
