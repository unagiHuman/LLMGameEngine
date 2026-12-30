# Quickstart

The main way to make a game is `js-three`: an HTML page and plain three.js JavaScript, as in a browser, drawn by the
engine on Vulkan. C# users can take `game-three` (three.js spelled in C#, [below](#for-c-game-three)).

## Install

If you have already run `install.bat`, go straight to the next step.
Start with **`engine-sdk-<id>-windows-x64.zip` only**. Extract the folder, leave the inner ZIP closed and run
`install.bat`. It checks the PC, offers to install PowerShell 7.5+ and .NET SDK 10.0.403 if missing, checks Vulkan,
unpacks the SDK to `C:\EngineSdk` and offers to add the `engine` command. The first JS build (usually the installer's
self-test) needs nuget.org for native shaderc (~21 MB). See [Install and uninstall](docs/distribution.md).

## Make a js-three game

In a new terminal (PowerShell or cmd):

~~~powershell
engine new js-three MyGame C:\games\MyGame
cd C:\games\MyGame
engine build
engine dev
~~~

`engine build` prints the CoreCLR product folder. You can also run `engine web C:\games\MyGame-web`
to export a JS game to a new folder. Both commands work with core. Drawing needs a Vulkan 1.3 GPU.
If you just built the same game, append `-Product <product-folder>` to the Web command to skip another build.

Keep games in short folders (`C:\games\<name>`) and do not move them later: a game finds the SDK by a relative path,
and Windows limits paths to 260 characters.

The game is `src/index.html` and `src/index.js`; `Program.cs` only calls `JsGame.Run`. `index.js` is a plain three.js
module (`import * as THREE from 'three'`, `three/addons/...`). Images, glTF and sounds go beside the page and load with
relative paths (`new GLTFLoader().load('assets/fox.glb', ...)`). Save progress with `localStorage` and read Xbox gamepads with
`navigator.getGamepads()`, as in a browser ([details](docs/js-backend.md#saved-data-and-gamepads)).

## Add a feature to this game

The modular Windows download starts with core. In a new `js-three` game, keep
`engine.modules.json` and `engine.modules.lock.json` in source control.
Place `addons-<id>.zip` from the same release next to the installer, or give
its folder with `--source D:\Downloads`. Leave the ZIP closed.

~~~powershell
engine modules list
engine modules add ocean
engine dev update
~~~

Use `engine dev` if the window is closed. In `src/index.js` import
`{ Ocean }` from `'engine/ocean'`, add `const sea = new Ocean({wind: 4}); scene.add(sea);`
and call `sea.update(1 / 60)` before rendering at 60 Hz. The game now includes
`distort` and `haze` too. Another game still chooses its own add-ons.
See [packs and restore](docs/distribution.md#choose-packs) for offline ZIP paths,
other JS templates and C# tools. A full SDK with no module record keeps all helpers available.

## Develop: save, see

`engine dev` builds the game once and opens its window. Each save under `src/` reloads the page in about 0.25 s; the
window and GPU device stay. A syntax error keeps the old page drawing and prints `JS_GAME_RELOAD_FAILED` with the file
and line.

~~~powershell
engine dev iterate -Capture shot.png   # reload now and save the window as a PNG
engine dev status                      # the page's state and the last reload error
engine dev update                      # after changing Program.cs (C#): rebuild and restart
engine dev stop
engine check -Gpu                      # build, run --self-test and a capture
~~~

`--self-test` fails on a load error, an uncaught exception, `console.error` or no draw, and prints
`JS_GAME_SELF_TEST PASS` otherwise. More: [JS backend](docs/js-backend.md).

An error has a code. `engine explain <code>` says what it means and what to do ([all codes](docs/errors.md)).

## Product

For NativeAOT, install the Visual Studio C++ tools. Check `engine modules list` and, if missing, download
`windows-native-<id>.zip` (~255 MB) from the same release. Leave it zipped. Replace `D:\Downloads` with its folder.

~~~powershell
engine modules add windows-native --source D:\Downloads
engine release
~~~

For a JS game this builds the native (NativeAOT) product, runs it with `--self-test` and 10 seconds of `--stats`, and
only then replaces `deliverables/product`: `MyGame.exe` with `libnode.dll`, the page, three.js and
`THIRD-PARTY-NOTICES.txt` beside it. `deliverables/summary.txt` and `stats.json` hold the check. Copy the whole
`product` folder to share the game. For C# games (`game-three` and the others) `engine release` runs
`release-game.ps1 -Deliver deliverables` ([below](#product-1)). To build the starter game without the GPU checks,
use `engine build -Runtime NativeAOT`. Compiling and linking can take several minutes. The default `engine build`
makes a CoreCLR product that needs the .NET 10 runtime on the player's PC. See the [distribution checklist](docs/distribution-checklist.md).

## Common parts

On a modular SDK, use `engine modules list` and select each add-on before importing it.
For `js-three-parts`, `js-ecs`, `js-ecs-fast` and compute tools, install the pack with `engine modules add addons` first.
The `examples/` files and detailed reference guides such as `docs/js-parts.md` ship with csharp.

| What | How |
| --- | --- |
| Physics | `import * as CANNON from 'cannon-es'`: the engine's deterministic solver in cannon-es spelling (bodies, boxes, spheres, cylinders, convex shapes, several shapes per body, joints, vehicles (`RaycastVehicle`), contact events, rays). [Physics](docs/js-backend.md#physics-cannon-es-on-softstep-j24) |
| Walking character | Copy `examples/js-character/src/character.js`: walking, running, jumping, slopes, steps, walls, lifts, moving platforms, doors, other characters, on any level of three.js meshes; an animated model (`model.js`: stand, walk, run, jump, fall, land, blended), its feet on steps and slopes, its look and lean (`pose.js`). [Guide](examples/js-character/README.md) |
| Enemies, guards, companions | `import {Brains} from '../js/engine/brain.js'`: they see and hear, patrol, chase, attack, search, flee, shoot from cover (`cover: true`); `brains.squad([a, b, c])` makes them march in formation, surround and take turns. [Enemies](docs/js-backend.md#enemies-that-see-hear-and-decide-brains) |
| Finding a way, crowds | `import {NavMesh, Crowd} from '../js/engine/navigation.js'`: the floor is found from the level's meshes; many walk without bumping into each other. [Ways](docs/js-backend.md#who-walks-by-themselves-navmesh-and-crowd) |
| Cutscenes | `import {Cutscene} from '../js/engine/cutscene.js'`: camera shots, movements in GSAP's spelling, animation over the game's own, subtitles, voices, black bars; skip, pause, look at any moment. [Cutscenes](docs/js-backend.md#a-cutscene-cutscene) |
| Fire, smoke, sparks, rain | `import {Particles, looks} from '../js/engine/particles.js'`: ready looks or your own; wind, gravity, bouncing on the ground, soft edges; the GPU moves them. [Particles](docs/js-backend.md#fire-smoke-sparks-rain-particles) |
| Somebody who walks, jumps, climbs, hangs on edges, crouches, swims, rides lifts, pushes and pulls boxes | `import {Character} from '../js/engine/character.js'`: `const hero = new Character(gltf.scene, {level, physics: world})`, `hero.update(seconds, {x, z, run, crouch})`, `hero.jump()`, `hero.grab()`; moving floors carry him, edges and an `Ocean` are found, nothing to tell; `ladder.userData.climb = true`. [Character](docs/js-backend.md#somebody-who-walks-climbs-swims-lifts-boxes-to-push-character) |
| A model that stands, walks, runs by its speed, strikes while it runs | `import {Animator} from '../js/engine/animator.js'`: `const anim = new Animator(gltf.scene, gltf.animations, {move: {Idle: 0, Walk: 1.6, Run: 5}})`, `anim.play('Punch', {part: 'upper'})`, `anim.update(seconds, {speed})`. [Animator](docs/js-backend.md#clips-joined-animator) |
| Hands on rungs, edges, boxes and handles, feet on stairs and slopes | `import {Limbs} from '../js/engine/limbs.js'`: `const limbs = new Limbs(hero)`, after `anim.update`: `limbs.update(seconds)`; `limbs.hold('leftHand', lantern)`, `limbs.letGo('leftHand')`. [Limbs](docs/js-backend.md#hands-and-feet-on-things-limbs) |
| A loading picture, and no stop when something is seen for the first time | `import {prepare} from '../js/engine/prepare.js'`: `prepare(renderer, scene, camera, {progress: k => { bar.style.width = k * 100 + '%'; }}).then(() => renderer.setAnimationLoop(draw))`; `target` when the scene is drawn into a render target or a TSL `pass`. [prepare](docs/js-backend.md#every-shader-before-the-first-picture-prepare) |
| A camera behind the player, over the shoulder, locked on an enemy | `import {FollowCamera} from '../js/engine/follow.js'`: `const follow = new FollowCamera(camera, hero, {element: renderer.domElement})`, `hero.update(seconds, follow.way(right, ahead))`, `follow.update(seconds)`; `follow.aim = true`, `follow.look(100, enemies).point`, `follow.lock(enemy)`. Walls, corners, roofs, mouse, finger and gamepad are its work. [FollowCamera](docs/js-backend.md#the-camera-behind-somebody-followcamera) |
| A clip made for another model (Mixamo, motion capture) | `new Animator(hero.scene, [...hero.animations, other], {...})` with `other` the whole loaded file: bones, build and rest pose are matched by themselves. [Clips of other models](docs/js-backend.md#clips-of-other-models) |
| A person without clips: walks, runs, looks, strikes, is hit | `new Body(hero, {level})`, `body.update(seconds)`, `body.look(...)`, `body.act([...])`. [Body](docs/js-backend.md#people-without-clips-body) |
| A spider, dog, bird, walking machine | `new Legs(model, {level})`, `legs.update(seconds)`: steps are worked out. [Legs](docs/js-backend.md#anything-with-legs-legs) |
| Hills, ground that changes with height and slope, grass, thousands of trees and stones | `import {Terrain, hills} from '../js/engine/terrain.js'`: `const land = new Terrain({size: 1000, height: hills({height: 60}), layers: [{kind: 'grass', grass: true}, {kind: 'rock', steeper: [32, 42]}]})`, `land.plant(pine, {spacing: 7})`, `land.update(camera, seconds)`; things lying in the grass `land.lay(things)`, leaves in front of the hero `land.reveal(hero)`. [Wide land](docs/js-backend.md#wide-land-with-grass-and-trees) |
| The sky of a day: sun, dusk, stars, clouds, fog, rain, snow | `import {Sky} from '../js/engine/sky.js'`: `const sky = new Sky({time: 8.5})`, `sky.setWeather('rain', 30)`, `sky.update(camera, seconds)`; a haze that is red towards the evening sun: `hazeSun: 1`. [The sky](docs/js-backend.md#the-sky-time-of-day-and-weather) |
| A brook, a river, waterfalls | `import {River} from '../js/engine/river.js'`: `const river = new River(land, {from: [120, -80], width: 5})`, `river.update(seconds)`. [Rivers](docs/js-backend.md#rivers-and-waterfalls) |
| The sea, a lake, boats and boxes that float | `import {Ocean} from '../js/engine/ocean.js'`: `const sea = new Ocean({wind: 6, ground: terrain})`, `sea.float(boat)`, `sea.update(seconds)`. [The sea](docs/js-backend.md#the-sea-a-lake-and-things-that-float) |
| Hot air, shock waves, shields, water, somebody invisible | `import {Heat, DistortionMaterial} from '../js/engine/distort.js'`: what is behind is seen bent; `new Impacts({distort: true})`, `new Film(fire, {heat: true})`, `new Particles({...looks.shock})`. [Distortion](docs/js-backend.md#hot-air-shock-waves-shields-heat-distortionmaterial) |
| Light seen in the air: sun shafts (god rays), the beam of a torch, a fire's glow in mist | `import {VolumetricLight} from '../js/engine/volumetric.js'`: `air.render(scene, camera)` in place of `renderer.render`. [Volumetric light](docs/js-backend.md#light-in-the-air-volumetriclight) |
| Light that walls and ground give back (global illumination, indirect light, light probes), a room lit by its window, dark under a roof, surfaces that glow and light a room | `import {Bounce} from '../js/engine/bounce.js'`: `const bounce = new Bounce(renderer, scene)`, each frame `bounce.update(camera)`. [Bounced light](docs/js-backend.md#light-that-surfaces-give-back-bounce) |
| Sword trails, bullets, hits, bullet holes, camera shake | `import {Trail, Impacts, Shake} from '../js/engine/impact.js'`: `impacts.strike(raycasterHit)` gives sparks, dust, light and a mark by what was hit; explosions. [Hits](docs/js-backend.md#sword-trails-bullets-hits-marks-a-shaking-camera-trail-impacts-shake) |
| A body that falls, a ragdoll, getting up again | `import {Ragdoll} from '../js/engine/ragdoll.js'`: `new Ragdoll(gltf.scene, {level})`, then `doll.fall({at, push})`; no bone names to give. [Ragdoll](docs/js-backend.md#a-body-that-falls-ragdoll) |
| A flag, a cape, a curtain, hair and tails that swing, a rope | `import {Cloth, Sway, Rope} from '../js/engine/cloth.js'`: `new Cloth(mesh, {pin: 'left', wind})`, `new Sway(gltf.scene)`, `new Rope({from, length, carry})`, then `update(seconds)`. [Cloth](docs/js-backend.md#cloth-hair-and-ropes-cloth-sway-rope) |
| Crates, walls, glass, vases that break where they are hit | `import {Breakable} from '../js/engine/fracture.js'`: `new Breakable(mesh, {level: scene, like: 'wood'})`, `.break({at, push})`, `reach` for a hole in a wall, then `update(seconds)`. [Breaking](docs/js-backend.md#things-that-break-breakable) |
| Fire, smoke, explosions that look real | `engine bake fire src\fire.json` computes one as a fluid; `new Film(await loadFilm('./fire.json'), {height: 2})` plays it. [Films](docs/js-backend.md#fire-smoke-explosions-that-look-real-engine-bake-and-film) |
| Look at one effect while making it | `engine effect src\effects\fire.js`: one picture, moments by night and day beside a person, with size, white-out, visibility and GPU time. [One effect](docs/js-backend.md#looking-at-one-effect-engine-effect) |
| Saved games | `import {Save} from '../js/engine/save.js'`: meshes, Maps, vectors and your own classes are written as they are and come back into the same objects; slots, a new game, old versions, enemies that come and go. [Saved games](docs/js-backend.md#a-saved-game-save) |
| Several languages | `import {Language} from '../js/engine/language.js'`: the texts in one table, `t('found', {n: 3})`, `<button data-text="start">`; the player's language is found and can be changed while the game runs; `engine languages` shows each and names the texts that do not fit. [Languages](docs/js-backend.md#a-game-in-several-languages-language-engine-languages) |
| Several players | `import {Room} from '../js/engine/room.js'`: who is there, the others moving smoothly, messages, shared values, enemies and hits that one player decides for all, coming back after a lost connection. Example with its server: `examples/js-online`. [Several players](docs/js-backend.md#several-players-room) |
| npm packages | `npm install <package>` in the game's folder and `import` it by name: the same in `engine dev`, the product, the browser build and on an iPhone. Example, a shooter with its own server: `examples/js-colyseus`. [npm packages](docs/js-backend.md#npm-packages) |
| Mouse look | `element.requestPointerLock()` after a click, then three.js `PointerLockControls`. [Input](docs/js-backend.md#c-entry-enginejsgamejsgamerunargs-jsgameoptions) |
| Compressed models and textures | `DRACOLoader`, `KTX2Loader`, `MeshoptDecoder` unchanged; decoders at `../node_modules/three/examples/jsm/libs/` (e.g. `dracoLoader.setDecoderPath('../node_modules/three/examples/jsm/libs/draco/gltf/')`). [Loading](docs/js-backend.md#browser-surface) |
| Sound | `AudioContext` and three.js `AudioListener` / `Audio` / `PositionalAudio`; WAV, MP3, AAC. [Web Audio](docs/js-backend.md#web-audio-j22) |
| HTML panels | Buttons, sliders, text from a CSS subset are drawn over the canvas. [Visible HTML](docs/js-backend.md#visible-html-panels-info-text-controls) |
| GPU compute | Write `src/swarm.compute.ts` (TypeScript functions) and import `./swarm.compute.js`: the build and `engine dev` turn it into GPU kernels, on the engine and in a browser with WebGPU. [Guide](tools/compute/README.md), example `examples/js-compute` |
| Browser version | `engine web C:\games\MyGame-web`: a static folder (itch.io, any web server). [Browser build](docs/js-backend.md#browser-build) |
| Several agents at once | `engine new js-three-parts MyGame C:\games\MyGame`: a game cut into parts, each with its folder, contract, stand-in and test; `engine parts` finds broken borders. [Made by several agents](docs/js-parts.md) |
| Many objects | `engine new js-ecs-fast MyCrowd C:\games\MyCrowd`: a C# ECS moves tens of thousands of entities; the page draws them. [ECS fast path](docs/ecs-fast.md) |

three.js is r174 (the SDK's copy); a game with its own `node_modules/three` uses that instead. The first build of a JS
game downloads the native shaderc (`Silk.NET.Shaderc.Native`, about 21 MB) from nuget.org; later builds use the cache.
libnode is in the SDK ([docs/js-backend.md](docs/js-backend.md#libnode)).

## Without the engine command

The `engine` verbs call the SDK's scripts, which can be run directly from PowerShell 7 with `$sdk` set to the SDK folder
(`engine sdk` prints it):

| engine | Script |
| --- | --- |
| `engine new js-three MyGame C:\games\MyGame` | `& "$sdk/new-game.ps1" -Template js-three -Name MyGame -OutputDirectory C:\games\MyGame` |
| `engine dev` | `& "$sdk/dev-game.ps1" start -Project .` |
| `engine dev iterate -Capture shot.png` | `& "$sdk/dev-game.ps1" iterate -Capture shot.png -Project .` |
| `engine check -Gpu` | `& "$sdk/check-game.ps1" -Project . -Gpu` |
| `engine build -Runtime NativeAOT` | `& "$sdk/build-game.ps1" -Project . -Runtime NativeAOT` |
| `engine explain JS_FORM_INVALID` | `& "$sdk/explain-error.ps1" JS_FORM_INVALID` |
| `engine web C:\games\MyGame-web` | `& "$sdk/publish-js-web.ps1" -Project . -OutputDirectory C:\games\MyGame-web` |
| `engine release` | `& "$sdk/release-game.ps1" -Project . -Deliver deliverables` |

## For C#: game-three

On a modular installation, first run `engine modules add csharp --source D:\Downloads`.
For C# browser templates, also get `csharp-web-<id>.zip` from a release that includes it and run
`engine modules add csharp-web --source D:\Downloads` after adding csharp. Wasm builds require Emscripten 3.1.56.

`game-three` takes Three.js code in C#: `engine new game-three MyGame C:\games\MyGame`. For `game-skeleton` and the
lower-level engine API see [Getting started](docs/getting-started.md).

### Create a game

From a folder outside the SDK, in PowerShell 7.5+ with .NET SDK 10.0.403 (Visual Studio C++ tools for NativeAOT):

~~~powershell
& "$sdk/new-game.ps1" -Template game-three -Name MyGame
Set-Location MyGame
$sdk = [IO.Path]::GetFullPath((Get-Content ./sdk-path.txt -Raw).Trim(), $PWD.Path)
~~~

### Where the code goes

Write the scene in `AuthorShaders/ThreeScene.cs`. Keep the generated `THREE.IScene` class and its static `Create()` method, which builds the scene and returns the renderer. Helper `.cs` files anywhere under `AuthorShaders/` are compiled with it. Keep `ThreeSceneRules.cs` as generated.

| JavaScript | C# in game-three |
| --- | --- |
| `import * as THREE from 'three'` | `using THREE = Engine.Three.THREE;` |
| addons (`OrbitControls`, `GLTFLoader`, `EffectComposer`, ...) | `using Engine.Three.Addons;` |
| `const scene = new THREE.Scene()` | `var scene = new THREE.Scene();` |
| `uniforms: { t: { value: 0 } }` | `uniforms = new() { ["t"] = new(0f) }` |
| `mat.uniforms.t.value = time` | `mat.uniforms["t"].value = time;` |
| `renderer.setAnimationLoop(t => renderer.render(scene, camera))` | `renderer.setAnimationLoop(t => renderer.render(scene, camera));` |
| `window`, `document` | `THREE.window`, `THREE.document` |

Cook reads the scene at the end of `Create()` and the first animation frame, as WebGL compiles programs at the first draw. Materials, textures, render targets and passes are created in `Create()`, and every `render` call a frame can make appears in the first frame. A call, material or layout that Cook did not see stops with a `THREE_*` diagnostic that names it.

Images, glTF and HDR files go under `assets/` and are loaded with the game-relative path, for example `new THREE.TextureLoader().load("assets/ground.png")`.

### What differs from a browser

- [Three.js differences](docs/threejs-differences.md): the behavior that differs without stopping the game.
- [Reference](docs/threejs-reference.md): rules that stop with a diagnostic, budgets and engine options.
- `& "$sdk/find-api.ps1" -ThreeJs <name>` returns the rows for one Three.js name, for example `-ThreeJs setRenderTarget`. `-Code <diagnostic>` explains a diagnostic. `-Query 'foam advection'` searches techniques and [examples by purpose](docs/examples-by-purpose.md).

### Development session

~~~powershell
# A new directory outside the game and the SDK.
$session = [IO.Path]::GetFullPath('../MyGame-dev-session', $PWD.Path)
& "$sdk/dev-game.ps1" iterate -Project $PWD.Path -SessionDirectory $session -FixedTick 0
& "$sdk/dev-game.ps1" stats 5 -SessionDirectory $session
& "$sdk/dev-game.ps1" stop -SessionDirectory $session
~~~

- `iterate` starts the session if needed, applies the saved C# and GLSL, and prints one full-resolution PNG path per view. Each line ends with `(first capture)`, `(unchanged)` or `(changed N px)`. The default views are `1..9`; `-View 4` or `-Views '3,2'` select views in that order.
- `-Sheet` adds a grid and a diff, `-BeforeAfter` the most changed area before and after at 1:1, and `-Crop '4:x,y,w,h'` a rectangle of view 4. `-Review` adds per-view reviews.
- `dev-game.ps1 update -Views '1..9' -Capture <new-directory>` saves captures without the iterate summary. Add `-CaptureTicks '0..3'` for consecutive frames.
- `dev-game.ps1 inspect -SessionDirectory $session -Pixel '480,270' -View 1` reports the draw, material, shader, depth, world position and later fullscreen passes behind a pixel. See [inspect a pixel](docs/fast-edit-and-delivery.md#inspect-a-pixel).
- `stats` prints mean and p95 frame times of the running session. `status`, `pause` and `resume` are also available. See [Fast edit and full delivery](docs/fast-edit-and-delivery.md).

### Views

The game accepts view names `1` through `9` (`GameRules.ViewNames` in the generated rules). `--view 3` or a session view sets `THREE.window.location.search` to `"?view=3"`, read with `new URLSearchParams(THREE.window.location.search).get("view")`. `Create()` runs with an empty query; the requested view applies from the first displayed frame, so camera choices per view go in the animation callback. See [the three-view example](examples/three-views/README.md).

### Product

~~~powershell
& "$sdk/release-game.ps1" -Project . -Deliver deliverables
~~~

`-Deliver` builds or reuses the NativeAOT product, checks its files and runs it for 30 seconds of `--stats` on view 1. The first line reports GPU times and FPS. Success replaces `deliverables`, including `product/<game>.exe`, `summary.txt` and `stats.txt`; a failed run leaves the previous delivery. `-Stats 0` runs a short launch capture only, `-Views '1..9'` adds development images, `-ProductCaptures` adds product images, `-FullCheck` full validation and `-Zip` a local archive. See the [distribution checklist](docs/distribution-checklist.md).

Launch options of the built executable:

| Option | Effect |
| --- | --- |
| `--view 3` | Selects a view name. |
| `--capture 5 --frames 2 --out still.png` | Draws from tick 0, advances History and saves the image without the host HUD. |
| `CaptureSeekFrames` | A scene posed only by its clock (the `setAnimationLoop` time) can declare `public int CaptureSeekFrames => 1;` beside `ViewNames` in `ThreeSceneRules.cs`: `--capture` and dev captures then step the rules without drawing and draw only the last frame. Keep the default 0 for physics, History or accumulating effects. See [seek captures](docs/fast-edit-and-delivery.md#seek-captures). |
| `--width 1280 --height 720` | Sets the window and output size. |
| `--stats` | Measures 30 seconds after the first Present and warmup and prints mean, p95, present mode and peak pending frames. |
| `--input-replay input.json --out end.png --state-out end.json` | Replays keyboard and mouse events in a hidden window and saves the final image and state. See [product input replay](docs/window-input.md#product-input-replay). |

The executable finds `shaders` beside it and creates a new run directory beside the product directory. See the [launch contract](docs/fast-edit-and-delivery.md#evaluation-and-distribution-launch-options).
