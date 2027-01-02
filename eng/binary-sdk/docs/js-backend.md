# JS backend (three.js pages on the engine)

## Improve the look

| What looks wrong | What to try | One line to start with |
|---|---|---|
| Everything looks like new plastic | PBR, edge wear and dirt | `wear(model)` on standard or physical materials |
| The scene looks flat, even in sunlight | Volumetric lighting / god rays | `const air = new VolumetricLight(renderer)` with a shadow-casting sun |
| Far hills look painted on | Atmospheric perspective | `const sky = new Sky({haze: .6, hazeSun: 1}); scene.add(sky)` |
| Every distance is sharp, like a model | DOF / bokeh | `const lens = new Lens(renderer, {focus: hero})` |
| I already have a composer and want simple DOF | three.js BokehPass | `composer.addPass(new BokehPass(scene, camera, {focus: 4, aperture: .002, maxblur: .012}))` |
| The water looks like a blue board | Planar reflections on waves | `const sea = new Ocean({mirror: true}); scene.add(sea)` |
| A polished floor needs a reflection | three.js Reflector | `scene.add(new Reflector(new THREE.PlaneGeometry(10, 10)).rotateX(-Math.PI / 2))` |
| Feet look as if they float | Contact shadows, AO | `composer.addPass(new GTAOPass(scene, camera, w, h))` |
| Unlit sides are black | Sky and ground fill | `scene.add(new THREE.HemisphereLight(0xdbeaff, 0x83654a, 1))` |
| A bright lamp has no glow | Bloom | `composer.addPass(new UnrealBloomPass(new THREE.Vector2(w, h), .65, .35, 1))` with emissive intensity above 1 |
| Highlights lose colour | Tone mapping | `renderer.toneMapping = THREE.ACESFilmicToneMapping` |

Import `wear`, `Lens`, `VolumetricLight`, `Ocean`, `Sky` from `engine/wear`, `engine/lens`, `engine/volumetric`, `engine/ocean`, `engine/sky` respectively (see **Select helpers** below).
Keep `sky` and `sea` in variables. Call `sky.update(camera, dt)` and `sea.update(dt)` before drawing, in seconds.
Replace `renderer.render(scene, camera)` with `air.render(scene, camera)` or `lens.render(scene, camera, dt)`. For both, pass `air` to [Lens](#lens) and call only the latter.
See [wear](#wear) for choosing the material.

The three.js passes are named imports from `three/addons/postprocessing/<Name>.js`, Reflector from `three/addons/objects/Reflector.js`.
Use pixel dimensions for `w, h`. Put the passes between `new RenderPass(scene, camera)` and `new OutputPass()` in an `EffectComposer` and call `composer.render(dt)`.
Checked separately with r174, WebGLRenderer, Windows Vulkan and Chrome. BokehPass draws depth again. Use Lens for moving focus, HDR highlights and the near edge spreading over the background.

## Select helpers

In a modular Windows installation `engine new js-three` starts with core and
the bundled three.js r174. Run `engine modules list` in the game to see the
installed packs, direct choices and their dependencies. Use
`engine modules add ocean --source D:\Downloads` once, then restart an open
window with `engine dev update`. After that, save edits as usual. A failed
import on reload keeps the last working page. If a save locks a source or
temporarily removes the HTML page, check the dev status for the path. The
window retries automatically. It also checks file sizes and modification
times periodically in case a change notification was lost. An error such as
`src/index.js:3 engine/ocean requires ocean` gives the ZIP size and the command.
Saving never installs anything.

Run `engine modules remove fir` in the game to remove a direct selection.
This updates both records and drops dependencies no longer needed. Installed
files and other games stay intact. Remove any named dependents first, then
remove the import at the reported file and line. To keep using a dependency
directly, add it by name before removing its parent. Computed imports cannot
be checked statically. Restart an open session with `engine dev update`.

```js
import { Ocean } from 'engine/ocean';
const sea = new Ocean({wind: 4});
scene.add(sea);
// In the frame callback, before renderer.render(scene, camera)
sea.update(deltaSeconds);
```

The name after `engine/` is the file stem. For example `engine/animator` comes
from the `animation` add-on. Relative imports such as `../js/engine/ocean.js`
resolve to the same file, including in the Web import map and iPhone bundle.
Use `engine modules add physics` for the Windows physics hook and
`engine modules add compute` for kernels. Use `engine build` for locked games.
The product includes the declared set and its dependencies, even for dynamic
imports. A browser worker has no document import map, so use relative paths there.
For full SDKs and games without a module record, all helpers remain available.

## Templates

A JS game is an HTML page and its module script, as in a browser. three.js runs unmodified in Node (libnode) on the
game thread; its WebGL2 calls run on the engine's Vulkan device and draw the window.

**Start with `js-three`:** drawing and logic in TypeScript and three.js. C# is for one measured, heavy loop that nothing else makes
fast enough. The order of steps is in the game's `AGENTS.md` (`templates/js-three/AGENTS.md` in the SDK). Templates:

| Template | What it is |
| --- | --- |
| `js-three` | `src/index.html` + `src/index.js`. `Program.cs` only calls `JsGame.Run`. |
| `js-ecs` | Only when the whole game state has to be C#. C# `EcsWorld` is the game state (fixed 60 Hz ticks); the page draws it through `js/engine/ecs.js`. |
| `js-three-parts` | `js-three` cut into parts for several agents at once ([js-parts.md](js-parts.md)) |
| `js-ecs-fast` | The C# ECS fast path (`FastWorld`, several threads, 64 Hz) moves tens of thousands of entities; the page draws them as one `InstancedMesh`. See [ECS fast path](ecs-fast.md). |

```powershell
& "$sdk/new-game.ps1" -Template js-three -Name MyGame -OutputDirectory C:\games\my-game
& "$sdk/dev-game.ps1" start -Project C:\games\my-game     # window; saving src/*.js or *.html reloads the page
& "$sdk/dev-game.ps1" iterate -Capture shot.png -Project C:\games\my-game
& "$sdk/check-game.ps1" -Project C:\games\my-game -Gpu    # build, --self-test, --capture
& "$sdk/build-game.ps1" -Project C:\games\my-game -Runtime NativeAOT
```

## C# entry: `Engine.Js.Game.JsGame.Run(args, JsGameOptions)`

- `JsGameOptions`: `Title`, `Html` (default `src/index.html`), `Width`/`Height` (initial client size), `Setup` (before
  each page load: `ctx.SetGlobal`, `ctx.ExposeEcs(bridge)`), `Tick` (fixed steps, `TicksPerSecond`), `BeforeFrame(ctx, alpha)`,
  `HtmlUi` (default true: draw the page's visible HTML, below), `Upscale` (default `Linear`; `CanvasUpscale.Fsr1` of
  `Engine.Rendering.WebGL2` enlarges a canvas with fewer pixels than the window along its edges and sharpens it) and
  `UpscaleSharpness` (0..1, default 0.8). For fewer GPU milliseconds: set `Upscale`, and in the page
  `renderer.setPixelRatio(devicePixelRatio / 2)`. Nothing else changes in the page, and its HTML stays at the window's
  pixels. The canvas must hold the finished picture (tone mapped, sRGB: what three.js draws by default).
- Product command line: none (play) · `--capture out.png [--frames N] [--size WxH]` (hidden window, fixed time steps
  t = frame × 1000/60, writes out.png and out.png.json; the window image with the visible HTML when the page shows any,
  else the canvas) · `--query "?a=1"` (`location.search`) · `--self-test [--frames 120]` (fails on a load error, an
  uncaught exception, `console.error` or no draw; prints `JS_GAME_SELF_TEST PASS`) · `--seed N|off` (`Math.random`: in `--capture`,
  `--self-test` and with `--input-replay` it gives the same numbers in each run, those of seed 1; another number gives another run, `off` the browser's.
  `performance.now()`, `Date` and so `THREE.Clock` stay the real time: move things by the time that `requestAnimationFrame` gives) · `--stats out.json [--seconds 10]` ·
  `--present-path rendererdevice|dxgiflip`.
- The window's client size is the engine output (`WindowOutputSize.FollowClient`); `innerWidth`/`innerHeight` are the
  client size in CSS pixels and `devicePixelRatio` is the window's DPI / 96 (the window is per-monitor DPI aware; its
  requested size is CSS pixels, J10). `--capture`, `--self-test` and input replays keep `devicePixelRatio` 1 and the
  requested size in pixels. The default present path is
  `DxgiFlip`: it keeps 60 Hz pacing when another window is in front, where `RendererDevice` stops waiting for vblank
  once the desktop composes the window. Without `--present-path`, a system that cannot create the DXGI path uses
  `RendererDevice` and says so (`JS_GAME_PRESENT_PATH_FALLBACK` on stderr, `presentPathFallback` in `--stats`); a path
  given on the command line is never replaced. `SeparateDevice` cannot follow the window and stops with
  `GPU_PRESENT_OUTPUT_RESIZE_UNSUPPORTED`.
- `backendMemoryBytes` in the `--stats` summary is the memory the WebGL2 layer holds (textures, buffers, render targets,
  upload rings) at the end of the run. Small buffers share 8 MiB blocks, an upload ring that a load made large shrinks again
  after 120 quiet frames, and an `<img>` of 256 KiB or more of pixels goes back to its encoded bytes after its texture upload
  (used again, it is decoded once more and then kept). To use less: compressed textures (KTX2; BC7 on Windows is a quarter
  of RGBA8), smaller render targets, targets that share memory (`discardTarget`, below), and no second copy of a geometry's
  arrays.
- `gpuFrameMs` and `gpuPageMs` in `--stats` are GPU times from the device's own clock (`median`, `p95`, `p99`, `max`, `mean`;
  the first 30 frames are left out, as everywhere in the summary). `gpuFrameMs` is the whole engine frame: the page's drawing,
  its visible HTML and the output. `gpuPageMs` is the page's drawing (three.js) alone. The frame interval cannot fall below the
  display's refresh, so `gpuFrameMs` is what tells how much room is left. The copy to the window and the desktop's
  composition are in neither. A GPU with little to do lowers its clock, so a light scene at 60 Hz reads longer than the same
  work takes under load (measured: about 1.6 times at 5 ms, 3 times at 2 ms): the room left is larger than it looks, and two
  runs compare only with the same scene, size and power state. Empty (`{}`) on a device without timestamps.
- `--stats` also writes `presentation` (the window's monitor and refresh rate, the share of measured frames the window
  was in front and who was in front otherwise, DWM's composition rate, and on `DxgiFlip` how many presents were composed,
  shown through an overlay or by independent flip) and `presenter` (present mode, present fence, queue depth). Compare
  speed runs only when `presentation.foregroundShare` is the same: a window behind another one also gets less CPU.
- At start the game asks Windows not to slow its own process for power saving (execution-speed power throttling, EcoQoS),
  so its simulation threads keep their speed when another window is in front; no system setting changes.
  `--allow-power-throttling` leaves it to Windows (for comparison); `--stats` writes the outcome as `powerThrottling`.
- Input: keys, pointer and wheel go to the page as DOM events (`keydown`, `pointerdown/move/up`, `wheel`): the pointer
  to the HTML element under it, else to the canvas. Mouse events follow the pointer events in Chrome's order
  (`mousemove`, `mousedown`, `mouseup`, `click` / `auxclick`, `contextmenu`, `dblclick`). The window's focus fires
  `window` `focus` / `blur` and sets `document.hasFocus()`. Esc does not close the window.
- Pointer lock (Windows): `element.requestPointerLock()` (after a click or key, as in a browser), `exitPointerLock()`,
  `pointerlockchange` and `movementX/Y` work, so three.js `PointerLockControls` (shipped as
  `three/addons/controls/PointerLockControls.js`) turns the camera with the mouse. The cursor is hidden and kept in the
  window; Esc, a focus loss or a reload ends the lock. macOS refuses with `JS_POINTER_LOCK_UNSUPPORTED`.
- Fullscreen (Windows): `element.requestFullscreen()` (after a click or key, as in a browser), `document.exitFullscreen()`, `fullscreenElement`,
  `fullscreenchange`, `:fullscreen` and the `webkit...` names. The window covers its display without a frame (the display mode stays), `resize` fires, then
  `fullscreenchange`. Esc leaves it (with the pointer lock) and does not reach the page. Ask `document.documentElement` for the whole page: any other
  element is alone in the window, as in a browser. macOS, iOS and `--present-path separatedevice`: `document.fullscreenEnabled` is false and a request
  is refused with `JS_FULLSCREEN_UNSUPPORTED`; hide the button there.
- `--capture out.png --frames B --capture-from A`: one run, every frame from A to B - 1 as `out-000123.png` (60 images a second,
  for a film); `ENGINE_JS_AUDIO_PCM` has the sound from frame 0.
- `--input-replay input.json` with `--capture` or `--self-test`: keys, mouse buttons and moves, relative mouse movement
  gamepads and focus changes go through the window's own input path at fixed frames, without OS input. Version 1:
  `{"version":1,"events":[{"frame":5,"type":"pointerDown","button":"left","x":320,"y":180},{"frame":10,"type":"movement","dx":20,"dy":0},{"frame":20,"type":"keyDown","code":"Escape"}]}`.
  Types: `keyDown` / `keyUp` (`code`, optional `key`), `pointerDown` / `pointerUp` (`button`, `x`, `y`), `pointerMove`
  (`x`, `y`), `wheel` (`x`, `y`, `deltaY`: 100 for a notch towards the user), `movement` (`dx`, `dy`), `focus` (`focused`), `gamepadConnect` / `gamepadDisconnect` (`index` 0 to 3) and `gamepad`
  (`{"frame":10,"type":"gamepad","index":0,"axes":[0,-1],"buttons":{"0":1}}`: the page's own values, what is left out stays). With `"finger"` (0 to 9) `pointerDown`, `pointerMove`,
  `pointerUp` and `pointerCancel` are that finger (`pointerType` `touch`) instead of the mouse. A `keyDown` whose `key` is one character also types it into the
  focused text field; `text` (`text`) types a string, `composition` (`text`, `caret`, `targetStart`, `targetEnd`) and `compositionEnd` play an input method. Pages log what they check with `console.log`.

## Saved data and gamepads

Written as for a browser; a browser build uses the browser's own. For the state of a whole game: [`Save`](#a-saved-game-save).

```js
const best = Number(localStorage.getItem('best') ?? 0);
localStorage.setItem('best', String(Math.max(best, score)));   // kept after the game is closed

const pad = navigator.getGamepads()[0];                        // ask again every frame; null until a button is pressed
if (pad) { move(pad.axes[0], pad.axes[1]); if (pad.buttons[0].pressed) jump(); }   // axes[1]: down is positive
```

- `localStorage` is saved for the Windows user in `%LOCALAPPDATA%\LLMGameEngine\Games\<id>` (`local-storage.bin`, the version
  before it as `.bak`). The id is `JsGameOptions.StorageId`, by default the game's assembly name: set it, and keep it, when
  players' data must survive a rename. A development session has its own data in the `dev` folder there.
- A change is in the file within about a second, and at the end of the game. At most 5,242,880 characters, keys and values together;
  above it `setItem` throws `QuotaExceededError`, as in Chrome. There is no `indexedDB`.
- `--capture`, `--self-test` and `--stats` start with an empty `localStorage` and save nothing. `--storage <folder>` uses that
  folder instead, in every mode.
- Named on stderr, while the game goes on: `JS_STORAGE_CORRUPT` (the `.bak` is used, the damaged file is kept),
  `JS_STORAGE_IN_USE` (a second copy of the game reads but does not save), `JS_STORAGE_VERSION`, `JS_STORAGE_READ_FAILED`,
  `JS_STORAGE_WRITE_FAILED`. `JS_STORAGE_ID_INVALID` stops the start.
- iPhone: `localStorage` is a file of the app, kept across updates and in the owner's backup, and written before the app leaves the screen. A game whose `Options` are
  not `base.Options with {...}` sets `StorageFolder = StorageFolder` itself.
- `sessionStorage` lasts for the run, development reloads included.
- The `pipelines` folder beside `local-storage.bin` is the engine's: the driver's compiled pipelines, written when the game closes,
  so that the next start does not create them again in the first frame. It holds no player data and can be deleted; a damaged file or
  one of another GPU or driver is not used. The first start on a PC still creates them. `--stats` shows `pipelineCreateMs` and
  `pipelineCache`; to measure a second start, run it twice with the same `--storage <folder>`. Not on iOS.
- A game with many materials starts faster with its shaders already translated: put `shader-package.json` in the game's folder,
  `{"runs":[{"query":"","frames":120}]}`. A NativeAOT `build-game.ps1` then runs the finished product hidden once per run (a
  self-test, on the GPU; `query` is the page's `location.search`) and keeps what it translated in `shaders.pkg` beside the exe.
  Choose runs that draw every material. The game uses the file by itself: a shader that is not in it is translated at that moment, as
  without the file, and a file that cannot be used is named by `JS_GAME_SHADER_PACKAGE_NOT_USED`. `--stats` shows `shaderPackage`
  (`notInPackage` should be 0). Not for browser builds: a browser always translates shaders itself.
  Collecting takes as long as its runs. To check a product again and again, leave it out with `build-game.ps1 -Runtime NativeAOT
  -SkipShaderPackage`: everything else is the same, only the first start takes longer. `-DeliveryBuild` refuses it.
  A run can be short: with `--collect-scenes` (beside `--shader-package-out`, and `--self-test` or `--capture`) each picture in which a
  scene has something new is drawn with everything in that scene, hidden, out of view and far away too. It has to reach every scene, and
  what the game adds to one later (a boss, the lights of the night), not every thing in it. The iPhone package is made this way
  (`eng/ios/build-js-game-package.sh`). `--shader-cache <folder>` keeps the translations: the next run translates only new and changed ones.
- The same runs also write `pipelines.txt` beside `shaders.pkg`: the pipelines (a shader pair with its blending, depth, vertex layout and
  target format) that they drew with, and those of the GPU compute kernels that they ran. The game then makes them on several threads while
  the page loads, instead of one by one at the draw or dispatch that first needs each, which can stop a frame. Choose runs that also show what appears later (enemies, effects, menus): one that is not
  in the list is made when it is drawn, as without it. `--stats` shows `pipelineList` (made, taken, waited for, failed) and
  `pipelineCreateMs`, the time still spent at draws. To see a first start, give `--storage` a new empty folder.
- Shaders are translated and compiled on other threads from `linkProgram` on (Windows, macOS; `KHR_parallel_shader_compile`), with or without
  the two files above. A page gains most when it asks for all its materials before it draws them: `renderer.compileAsync(scene, camera)`, the
  standard three.js call, which resolves when they can be drawn without a stop, on the engine and in browsers.
  [`prepare`](#every-shader-before-the-first-picture-prepare) asks for them one after the other, so that a loading picture goes on moving. `--stats` shows `pipelineParts` (Windows with VK_EXT_graphics_pipeline_library;
  elsewhere the last step still happens at the first draw).
- `--gpu-markers` (or the environment variable `ENGINE_GPU_MARKERS=1`, for a game that a debugger starts) names the passes, uploads and
  resolves of a frame, and each draw by its material's type and name, in Nsight Graphics and RenderDoc. Name a material (`material.name`) to
  find it. It is for looking, not for timing: the names cost CPU time.
  Nsight Graphics counts frames at Vulkan's present, which the default `DxgiFlip` path does not use: start the game with
  `--gpu-markers --present-path rendererdevice`.
- Gamepads are the XInput ones (Xbox and compatible; Steam Input makes others look like one), up to 4, with the standard
  mapping, `gamepadconnected` / `gamepaddisconnected` and `vibrationActuator.playEffect('dual-rumble', ...)`. No dead zone is applied:
  ignore small stick values yourself. While the window has no focus nothing is pressed and the motors stop. The Guide button is never
  pressed. macOS and iOS: `getGamepads()` has no gamepads yet.

## Development reload

`dev-game.ps1 start` builds the CoreCLR product once and runs it with `--dev`. Each save under `src/` is copied into the
product's `src/` and the page loads again in a new Node runtime beside the running one; the engine, window and device
stay. On success the new page replaces the old one (GL objects and state of the old page are dropped). A syntax error or
an exception while loading keeps the old page drawing and prints `JS_GAME_RELOAD_FAILED` with the file and line
(`dev-game.ps1 status` / `iterate` show it too). Page state is not carried over: the new page starts from its module code.
C# changes need `dev-game.ps1 update` (rebuild and restart). `-Query "?level=3"` on `start` or `update` sets `location.search`. `localStorage` of the
session is in the game's own `.cache/js-dev-storage`, so copies of a game do not write into each other's saves. Typical save-to-picture time for the template: about 0.25 s.

## GPU compute in TypeScript (`src/*.compute.ts`)

Exported functions of `src/swarm.compute.ts` are GPU kernels; the page imports `./swarm.compute.js`, which `build-game.ps1`
and the development session make in the product (never in `src/`), and runs them with `computeOf(renderer)` from
`'engine/compute'`. On the engine they run through `ENGINE_compute` (below), in a browser on WebGPU. A file that does not
convert stops the build, or keeps the previous page in a development session, with `src/<file>:<line>: JS_COMPUTE_CONVERT`
and what to write instead. No Node.js installation. The language and the page's side: [tools/compute](../tools/compute/README.md);
example: `examples/js-compute`.

## Motion and upscaling (`engine/motion`)

`upscalerOf` draws a scene with fewer pixels and makes the full picture from the frames before it (AMD FSR 2.2.1), in place of
antialiasing. Copy `examples/js-upscale/src/picture.js` and call `picture.render(scene, camera, seconds)` instead of
`renderer.render(scene, camera)`. Nothing changes for a page that does not import `engine/motion`.

- The engine makes the motion of every pixel from the page's own shaders (`motionOf`; also for a motion blur or an antialiasing
  of your own): matrices, bones, instances, wind in a vertex shader, buffers written by a kernel. `WebGLRenderer` and
  `WebGPURenderer({forceWebGL: true})`. Each program is compiled once more at its first draw there.
- Not in the motion: transparent materials, textures that flow, moving shadows, morph targets, GLSL ES 1.00 shaders
  (`ENGINE_MOTION_PROGRAM` names a program that has none). These, and crowds of thin fast things, get a trail or a blur.
- It pays where the pixels are the cost. Compare `gpuFrameMs` in `--stats` with and without. At 2400x1350 on a GeForce RTX 4070
  Laptop, scale 0.67: `examples/js-upscale` with 200 lights 10.3 -> 6.5 ms, a light game 3.4 -> 4.9 ms. It took about 220 MB there.
- `picture.js` tone maps the whole picture, as three.js' `OutputPass` does: a plain `scene.background` colour and shader materials
  that did without tone mapping look a little different.
- The target has one HalfFloat texture, a `depthTexture` and samples 0; a perspective camera. After a jump of the camera pass `reset`.
- Windows only so far. Elsewhere (a browser, a Mac) both return null and `picture.js` draws at full size.

## Browser build

Both `engine/fir` and `engine/fir.js` resolve to the same file. A selected add-on without a Web implementation stops export with `JS_WEB_MODULE`.

`publish-js-web.ps1 -Project <game> -OutputDirectory <new folder>` (`engine web <folder>`) writes the game as static files with
relative paths: upload the folder as it is (itch.io, any web server; no special headers). The import map of every page gets the
entries it lacks (`three`, `three/webgpu`, `three/tsl`, `three/addons`, `three/addons/`, selected `engine/*` helpers and the game's npm packages). What only the engine has does not
run there: C# (`Step`, `Tick`, offload falls back to its JavaScript), `engine/physics`. A page with kernels needs a browser
with WebGPU (`JS_COMPUTE_UNAVAILABLE` otherwise).
The Web and NativeAOT builds use the same file rules for `src`. They list excluded files under
`JS_WEB_LEFT_OUT` or `JS_PRODUCT_LEFT_OUT`. These include dot files, keys, source maps, notes, art originals
and TypeScript sources. A quoted .ts path in HTML or JavaScript keeps ordinary .ts modules for Node.
The build writes the code of `enum`, `namespace` and parameter properties into the product's copy, on the same lines; `engine check` checks the types.
Browsers still require JavaScript. Compute kernels ship as generated JS. Development still mirrors `src`.
For a runtime asset, use `-Include 'src/data/*.md'` on build, release or web, or list exact paths in the
module request's `include`. For `-Product`, include the asset at build time as well. Check the list
for names built dynamically. Keep secrets outside `src`.
Look through the folder before you upload it: a secret in a `.js`, `.json` or `.txt` file is not noticed. `-Html` is a page in `src`.

- What the pages import is followed, and a warning names what a browser would not find: `JS_WEB_IMPORT` (a name that is in no import map),
  `JS_WEB_FILE_MISSING` (also a file whose name differs in capitals), `JS_WEB_EXTERNAL` (loaded from another server). Names that a script puts
  together (`import('./' + name)`) and files it fetches are not followed.
- `-Product <folder>` takes a product of `build-game.ps1` instead of building one; it has to be of this game as it is now
  (`JS_WEB_PRODUCT_OTHER`, `JS_WEB_PRODUCT_OLD`). When something stops, no folder is left.
- `-Slim` leaves out what no page imports of three.js (358 files, 9.4 MB in all; the js-online example keeps 4). Decoders and fonts stay when a script names
  their folder (`examples/jsm/libs/draco/`). Try such a game to its end before you publish it. Without `-Slim` all of three.js goes along.
- What a browser does differently, for every game: sound starts only after a click or a key; `requestFullscreen` and `requestPointerLock`
  work only there too, and both and `navigator.getGamepads` may be refused in a frame of another site (itch.io), so catch it and keep the
  keyboard; a hidden page gets no animation frames, and the first one after it a long time step, so limit the step; and
  `devicePixelRatio` changes with the monitor and the zoom, so set it in `resize` too. The examples do these.

## three.js

The SDK carries three.js r174 (`js/three/r174`, MIT, with its LICENSE and SHA256SUMS), with `three/webgpu` and `three/tsl`. A product gets it as
`node_modules/three` unless the game folder has its own `node_modules/three/package.json`; then that one
is copied and used (`three/addons/*` included). Only r174 is checked; other versions
may work but are unconfirmed. The product prints `[engine] three.js r<REVISION> (<version>) from <path>` at start.
All of three.js' add-ons are there (`three/addons/...`, `import {...} from 'three/addons'`), except the large libraries nothing
else needs (`libs/ammo`, `rhino3dm`, the Draco encoder). Being importable is not the same as working on the engine:

- Checked against Chrome: `OrbitControls`, `PointerLockControls`, `GLTFLoader`, `DRACOLoader`, `KTX2Loader`, `Octree` and `Capsule`,
  `EffectComposer` with `RenderPass`, `UnrealBloomPass` and `OutputPass`, `Sky`, `RoundedBoxGeometry`, `SimplexNoise`,
  `MeshSurfaceSampler`, `SkeletonUtils`. `lil-gui` is drawn, but its number, text and color fields cannot be typed in.
- Do not work: `physics/RapierPhysics` and `physics/JoltPhysics` (load from the network), `physics/AmmoPhysics` (needs ammo),
  `webxr/*`. Files for `WebGPURenderer` need `three/webgpu`.
- The others are unchecked.

### npm packages

`npm install <package>` in the game's folder, then `import {Client} from '@colyseus/sdk'` in the page, as with a bundler. No import map and no
bundler are needed: the build follows the page's imports and puts the files a browser would run into the product, and `engine dev`, the product,
the browser build and the iPhone's page file all run those same files. Example: `examples/js-colyseus`.

- Picked as bundlers pick for a browser: `browser`, `import`, `module`, `default` in a package's `exports`, its `browser` and `module` fields.
  CommonJS packages and JSON work. `process.env.NODE_ENV` is `"production"`.
- Only what the page imports goes into the product, with the licences and the packages' wasm, images, fonts and sounds. The list with names, versions
  and licences is `node_modules/packages.json` in the product. A game's server can keep its own packages in the same folder.
- Said when the game is built or saved: `JS_PACKAGE_MISSING` (install it), `JS_PACKAGE_NO_ENTRY`, `JS_PACKAGE_NOT_SCRIPT` (a style sheet: use `<link>`), and
  `JS_PACKAGE_NODE_ONLY`: the package needs a part of Node.js such as `fs`. On a PC that is a warning and the game runs; a browser build and an iPhone refuse it.
- Not followed: `import(name)` with a computed name, and folders made of links (pnpm; use npm). CommonJS files run in strict mode.
- A worker of the game (`new Worker(new URL('./w.js', import.meta.url), {type: 'module'})`) can import packages by name on the engine only: browsers have no
  import map in workers (`JS_PACKAGE_WORKER`). Import a relative path there.
- `cannon-es` is the engine's own physics on a PC, installed or not; a browser build uses the npm package.

A walking character, with an animated model (`GLTFLoader`, `AnimationMixer`, blended clips, feet on steps and slopes): `examples/js-character`.

The page's scripts run as in a browser: `<script type="importmap">` (`imports` and `scopes`) maps specifiers first,
then `<script type="module">` with `src` or inline runs in document order (relative imports resolve against the page).
A bare specifier the map does not name comes from `node_modules` ([npm packages](#npm-packages)). Scripts of other types (`x-shader/x-vertex`,
...) are data blocks and do not run. Classic scripts (no `type`, or a JavaScript type) run in the global scope with
`document.currentScript` set: those without `defer` / `async` first, in document order; then the deferred list
(`defer` classic scripts and modules without `async`) in document order; `DOMContentLoaded`; then `async` scripts;
then window `load`. A classic `src` must be a file beside the page (else `JS_GAME_CLASSIC_SCRIPT_SRC`);
`document.write` stops with `JS_DOCUMENT_WRITE_UNSUPPORTED` (the page is parsed before its scripts run). An import map
after a module script, with `src`, or with broken JSON stops with `JS_GAME_IMPORTMAP_LATE` / `_SRC` / `_INVALID`. So
a three.js example page (an import map and an inline module) or a bundled page (one inline classic script) opens
unchanged when its files are beside it.

### Many copies of a thing: `InstancedLod`

`import {InstancedLod} from '../js/engine/instances.js'` draws thousands of trees, rocks or plants: only the copies the camera
sees, each with the level of detail its size on the screen needs, optionally within a triangle budget and with shadows from
copies outside the view. The choice runs in C#; in a browser the same steps run as JavaScript.

```js
const trees = new InstancedLod(count, [{geometry: near, material, pixels: 60}, {geometry: far, material, pixels: 1}],
  {maxDistance: 300, maxTriangles: 500000, shadow: {level: 1, distance: 40}, colors: true});
trees.setMatrixAt(i, matrix); trees.setColorAt(i, color); scene.add(trees);
trees.update(camera, renderer);   // each frame, after the camera moved, before renderer.render
```

`pixels` is the radius on the screen in CSS pixels from which a level is used. Not for transparent things (drawn near to far) nor
for copies that all move every frame (use the ECS bridge). Wrong arguments stop with `JS_INSTANCED_LOD_*`.

### A world larger than the memory: `World`

```js
import {World} from '../js/engine/world.js';
const world = new World(scene, {size: 64, distance: 200, farDistance: 600, nav, occlusion});   // m; nav and occlusion are optional
world.build = async (x, z, saved) => { const g = new THREE.Group(); /* plain three.js around (0, 0, 0) */ return g; };
world.far = (x, z) => new THREE.Mesh(simpleGeometry(x, z), material);   // optional: seen until farDistance
world.save = group => ({open: group.userData.open});                    // optional: comes back as `saved`
world.keep(material, treeGeometry);                                     // shared by squares, never given back
await world.load(camera.position);   // before the start, and before a jump
world.update(camera);                // each frame, before render
```

Squares nearer than `distance` are made, sent to the GPU in parts of about 3 ms per frame and then seen; those left behind give back the geometries, materials and textures no other square uses. Put an `await` between the heavy parts of `build` (`JS_WORLD_SLOW_BUILD` tells when it held the picture up). `InstancedLod`s in a square are updated by the world. `userData.occluder = true` (or a simple geometry) on a mesh registers it with `occlusion`; `userData.navigation = false` keeps it out of `nav`. A saved game takes `JSON.stringify(world)` and `world.fromJSON(...)`.

A town that is one large `.glb`: `engine split town.glb src\town` (`split-world.ps1`, Node.js; `-Size 64 -Far 2.5`) cuts it into squares, with a simple shape of each for far away; then `await world.open('./town/', new GLTFLoader())` instead of `build` and `far`. Meshes larger than a square are cut at the borders; what an animation or a skeleton moves stays whole, and its clips are in `group.animations` (start them in `world.entered`). Shapes used in several squares, materials and pictures are loaded once. Suns and cameras are in `world.common`. Names and extras stay; the parents of things that do not move are gone. Leave the `.glb` itself outside `src`.

### Who walks by themselves: `NavMesh` and `Crowd`

`import {NavMesh, NavMeshHelper, Crowd} from '../js/engine/navigation.js'`: enemies and passers-by that find their way around walls, up
stairs and over bridges, and do not walk into each other. Do not write your own path search. Same results in a browser.

```js
const nav = new NavMesh(level, {radius: .35, height: 1.8});   // level: a Group or list of the ground, walls, stairs
const crowd = new Crowd(nav), guard = crowd.add(position, {speed: 3}), hero = crowd.add(player.position, {body: true});
guard.follow(hero, 1.2);  // or goTo(point), halt()
// each frame:  hero.position.copy(player.position); crowd.update(seconds); mesh.position.copy(guard.position); mesh.rotation.y = guard.heading;
```

- `guard.state`: `idle`, `waiting` (for its way), `moving`, `arrived`; `guard.complete` false: the goal itself cannot be reached.
- Leave out water, decoration and people with `mesh.userData.navigation = false`; `'block'`: in the way, but nobody walks on it (roofs, tables).
- A door or crate that moved: `nav.refresh(door)`; also `nav.add`, `nav.remove`. Not for things that move every frame: those are `{body: true}`.
- A jump, drop or ladder: `nav.link(from, to, {both, name})`. `nav.findPath(a, b)` → `{points, complete, length}` or null; `nav.clear(a, b)`:
  can walk straight there; `nav.nearest(p)`; `nav.random(Math.random, {near, within})`.
- With a character controller (`examples/js-character`): `crowd.add(p, {steer: true})`, each frame set `agent.position`, then use `agent.wish` as its input.
- Large levels: `cell: .25` (default: a third of the radius). Somebody walks where they should not, or not where they should: add `new NavMeshHelper(nav)` to the scene.

### Enemies that see, hear and decide: `Brains`

`import {Brains, SightHelper} from '../js/engine/brain.js'`, on top of `Crowd`. Do not write your own line of sight or state machine.

```js
const brains = new Brains(level, crowd), hero = brains.watch(player, {height: 1.7});   // level: what hides; player: anything with a position
const guard = brains.add(crowd.add(position, {speed: 4}), {patrol: [a, b, c]});
guard.onAttack = target => player.hurt(10);
// each frame:  hero.height = crouching ? .95 : 1.7; hero.noise = running ? 7 : 0; brains.update(seconds); crowd.update(seconds);
```

- `guard.state`: `patrol`, `suspicious`, `chase`, `attack`, `cover`, `search`, `flee`; `onChange(state, before)`; `awareness` 0..1, `sure`, `sees`, `target`.
- Settings: `sight: 18, angle: 110, near: 1.5, notice: 1.5, forget: 5, attack: 1.4` (12 for one that shoots), `before, every, search, call: 0` (m its shout
  brings others), `flee: false` (`true` or `b => b.health < 3`), `walk, hurry, wait, back, team`. The chase has the agent's own speed.
- `brains.noise(place, radius, hero)`: half as far through walls. `hero.visible` 0..1 for the dark, grass or a disguise. `guard.tell(hero)`: an alarm.
- See-through materials do not hide; `userData.sight = false` for grass and fences. A door that moved: `brains.sight.refresh(door)`.
  `brains.sight.blocked(a, b)` and `guard.canSee(point)` also serve bullets and cameras.
- Several that act together: `const pack = brains.squad([a, b, c], {patrol: [p, q], formation: 'wedge'})`. They march in formation (one behind the other through
  gates), tell each other whom they see, stand around the target (state `surround`) and go in `attackers: 2` at a time; nothing else to write.
  Also `blows: 1, pause: .5, distance: 3.5, voice: 30, spacing: 1.4`; formations `column`, `line`, `wedge`, `square`, `circle` or `(i, n, spacing) => ({x, z})`.
  `pack.goTo(place)`, `pack.arrived`, `pack.follow(player)` for companions (give them `team` and `brains.watch(player, {team})` the same), `pack.target`, `pack.attacking`, `pack.add/remove`.
- Enemies with guns that take cover: `brains.add(agent, {attack: 14, every: .2, before: .4, burst: 3, cover: true})`, alone or in a squad. Nothing to mark in the level:
  they hide behind whatever stands around, rise or lean out to shoot, change places, come from several sides, and leave when somebody gets round their crate.
  `onAttack` comes for each shot. The model: `guard.low` 0..1 (crouching; hits should count at that height), `guard.aiming`. Your own shots: `brains.shot(from, to, hero)`
  (`to`: where it ended) keeps those it passes down for a moment. In a squad `attackers` are out at a time. State `cover`; `crouch: 1` (m).
- A state of your own: `{states: {sleep: {enter(b) {}, update(b, dt) { return b.time > 30 ? 'patrol' : b.react(); }}}}`, `guard.go('sleep')`; keep numbers in `b.data`.
- Saved with `JSON.stringify(brains)` / `brains.fromJSON(text)`. `scene.add(new SightHelper(guard))` and `update()` each frame shows the view on the floor.
- A player without a character controller: `nav.slide(player.position, x, z)` moves it along the floor and the walls.

### Somebody who walks, climbs, swims, lifts, boxes to push: `Character`

`import {Character} from '../js/engine/character.js'`. Do not move a player with rays or as a `CANNON.Body` that is pushed by forces: such a player slips off lifts, shakes at walls, tips boxes over.

```js
const hero = new Character(gltf.scene, {level, physics: world});        // level: the group or the scene he walks in; physics: a world of cannon-es, if there is one
// on keys:      hero.jump();  (hero.releaseJump() when the key comes up: a short press jumps less high)     hero.grab();  hero.letGo();
// each frame:   move the lifts; world.step(1 / 60, seconds); copy the bodies to their meshes; then
hero.update(seconds, {x, z, run, crouch});                              // the way to go over the ground, length 0..1. It places and turns the model
anim.update(seconds, hero.values);                                      // Animator: speed, x, z, grounded, up, landed, pushing, holding, crouching, climbing, hanging, mounting, swimming, under
```

- The level includes visible meshes, terrain and `InstancedMesh`. It skips Character models, skinned meshes and objects marked `userData.solid = false` or `userData.sight = false` on a mesh or group. Set `solid = true` on the mesh to walk on a pane of glass. Add, remove, hide or move platforms before the first `update` of the step.
- What moves carries who stands on it, turns them with it, gives its speed to a jump and pushes who is in the way: lifts, turntables, rafts, doors, a mesh whose parent moves. Move them however you like, before `update`, by less than the character's radius in a frame. Between two things: event `crushed`, and he is back at the last safe place.
- With `physics`, boxes are pushed by walking against them (the heavier the slower; `strength: 500` N moves up to a quarter as many kg), pulled after `hero.grab()`, stood on, and they fall over edges. They stay level on the floor while they are pushed. Things up to 0.45 m are kicked aside. One that comes fast hits him: `hero.addEventListener('hit', ({body, speed}) => ...)`. The mesh of a dynamic body is known by its place: copy the bodies to the meshes before `update`.
- **Edges** need nothing: in the air, going towards a wall, he takes hold of its edge when he can reach it (1.2 times his height over his feet) and there is room above; on towards it or `jump()` pulls him up, sideways goes along, away or `crouch` lets go, away with `jump()` jumps off. `ledges: false`: not in this game.
- **Ladders** and what else can be climbed: `ladder.userData.climb = true` on the mesh or the group (rungs, a net, a rock face, a terrain of its own). Going towards it he climbs, over its top he gets off, walking (not running) over the edge above it he gets on. `jump()` jumps off, `crouch` lets go. Put it 0.1 m or more in front of its wall.
- **Crouching**: `crouch: true` while the key is down. He stays low as long as there is no room to stand up. `crouchHeight` (0.6 of the height), `crouchSpeed: 1.5`.
- **Water**: an `Ocean` in the scene of the level is found, with its waves; any other water needs `userData.water = true` on its mesh (a plane, or a box for a pool above another room), or `water: height | (x, z) => height`. He wades more slowly, swims where it is deeper than 0.8 of his height, `crouch` dives, `jump()` held comes up faster, and he pulls himself out over an edge or walks out on a beach. Water is never stood on. `swimSpeed: 2`; how long he can hold his breath is up to the game: `hero.values.under`.
- Their clips go before falling, for he stands on nothing there: `states: {mount: {clip: 'ClimbUp', once: true, when: v => v.mounting}, climb: {clip: 'Climb', when: v => v.climbing, speed: v => (v.up + v.speed) / 1.2}, hang: {clip: 'Hang', when: v => v.hanging}, swim: {clip: 'Swim', when: v => v.swimming}, crouch: {clip: 'CrouchWalk', when: v => v.crouching, speed: v => v.speed / 1.5}, jump: ..., fall: ...}`. `hero.doing` is `'climb'`, `'hang'`, `'mount'`, `'swim'` or null; events `climb`, `hang`, `mount` `{seconds, height}`, `swim` `{speed}` (a splash), `shore`.
- What boxes must not go through has to be in the physics world too: walls, the floor, and a lift that carries a box (a `KINEMATIC` body with its `velocity` set, the mesh copied from it).
- Settings: `height`, `radius` (from the model), `walkSpeed: 3`, `runSpeed: 6`, `jumpHeight: 1.2`, `maxSlope: 45`, `stepHeight: 0.3`, `gravity: 22`, `mass: 70`, `turn: 12` (how fast he turns; 0: only by `hero.heading`), `facing: Math.PI` for a model that looks along -z, `respawnBelow`, `ignore: [mesh or body]`, `others: [...]` (one list of all Characters: they do not walk through each other).
- `hero.position`, `velocity`, `grounded`, `on` (on something that moves), `heading`, `holding` (a body); events `jump`, `land` `{speed, fall}`, `crushed`; `hero.teleport(vector, heading)`. The way of a clip: `anim.play('Roll', {motion: true})` and `hero.update(seconds, {motion: anim.motion})`.
- `hero.values.pushing` and `holding` choose the arms: `anim.play('Push', {part: 'upper', loop: true})`.
- 50 people in a level of 1000 meshes take about 2 ms a frame. A browser build runs the npm `cannon-es`, whose friction is about 60 times too strong; the character takes it off the box while he pushes, so it moves as in the exe, but it stops sooner when he stops.
- Hands on the rungs, the edge and the box, feet on steps and slopes: [`Limbs`](#hands-and-feet-on-things-limbs), two lines more.
- Not there: going round a corner while hanging, sliding under something at a run, gliding, a current that carries a swimmer, somebody pushing another, a box pushed by a lift that is only a mesh, `BatchedMesh`. Check: `node eng/verify-js-mover.mjs`, `node eng/verify-js-climb.mjs`; samples: the pages `push` and `climb`.

### Clips joined: `Animator`

`import {Animator} from '../js/engine/animator.js'`. Do not write `crossFadeTo` chains or a state machine: a blow in the middle of another one jumps, feet slide between walk and run, and a blow stops the legs.

```js
const anim = new Animator(gltf.scene, gltf.animations, {
  move: {Idle: 0, Walk: 1.6, Run: 5},                                   // the speed at which each is seen alone
  states: {                                                             // the first whose `when` holds; else move
    jump: {clip: 'Jump', once: true, when: v => !v.grounded && v.up > 0},
    fall: {clip: 'Fall', when: v => !v.grounded},
    land: {clip: 'Land', whole: true, when: v => v.landed},             // to its end; only a state above it cuts it
  }});
anim.on('Punch', .25, () => hit());                                     // at this second of the clip, once a blow
// on a key:     anim.play('Punch', {part: 'upper'});                   // the legs go on
// each frame:   anim.update(seconds, {speed, grounded, up, landed});   // values not given stay as they were
```

- `move`: between two clips both are mixed, their feet in step, as fast as the feet do not slide at `speed` (how far they carry is read from the clips). In all directions: `{Idle: [0, 0], Walk: [0, 1.6], Back: [0, -1.4], Left: [-1.4, 0], Right: [1.4, 0]}` with
  `update(seconds, {x, z})`, the speed to the model's side and ahead. Clip names: as in the file, without regard to capitals and to `Armature|`.
- `states`: a clip name, or `{clip | blend, by: 'speed', when, once, whole, fade: .2, speed: 1, motion}`. `speed: v => v.up / 1.2`: as fast as a value says, 0 stands still, below 0 goes back (a ladder). `once`: stays in its last pose while `when` holds. Without any `when`: `anim.go('sit')`. `anim.state` is the name.
- `play(name, {part, fade: .15, speed, loop, hold, weight, add, from, motion, end})` lays a clip over the states and goes back; what the clip has no track for goes on below. `part`: `'upper'`, `'lower'`, `'head'`, `'leftArm'`, `'rightArm'` (found from the
  shape of the skeleton), a bone or its name (with all under it), a list. `hold`: the last pose stays (dying). `add`: on top of the pose (a recoil, breathing). It returns `{playing, progress, stop(fade)}`: a combo is `if (blow.progress > .6) anim.play('Punch2')`. `anim.stop()` lets all go.
- `on(name, seconds | 'end', call)`: a hit, a step, a shell; not when the blow was cut short before. It returns what takes it back.
- A clip that walks away from its place (as from Mixamo) stays on the spot in `move` and in loops. `play('Roll', {motion: true})`: add `anim.motion` (this frame's way) to the character's position or give it to its controller.
- `anim.speedOf('Walk')`: the speed the clip's feet show; good values for `move`. After `update`: `Ragdoll`, `Cloth`, `Sway`, looking at things. `anim.mixer` is the `AnimationMixer`, for `Cutscene.act`. One `Animator` for each clone (`SkeletonUtils.clone`); 100 people take about 1 ms.
- Not there: turning by a clip (only its way is taken), a part that keeps its direction while the hips lean (it moves with them), an editor. Hands and feet put on things: `Limbs`, below. Check: `node eng/verify-js-animator.mjs`.

### Clips of other models

Put the whole file among the clips; no `SkeletonUtils.retargetClip`, no list of bone names, no turning of bones by hand:

```js
const hero = await loader.loadAsync('hero.glb'), soldier = await loader.loadAsync('Soldier.glb');
const anim = new Animator(hero.scene, [...hero.animations, soldier], {move: {Idle: 0, Walk: 1.6, Run: 5}});   // soldier, not soldier.animations: his model says how he stands
```

- For human bodies: two arms, two legs, a head. What the bones are called, how many the back has, their axes, arms out or hanging at rest, front or back to the viewer, metres or centimetres, a child or a giant: all that is evened out. Arms, head and chest point as in the clip; feet stand where they stood, as high and as far as the legs are long; the way over the ground too, so `move`, `speedOf`, `motion`, `part` work as with own clips.
- What a loader gives is a file: `{scene, animations}` (`GLTFLoader`), a model with `.animations` (`FBXLoader`), `{skeleton, clip}` (`BVHLoader`). Mixamo calls every clip `mixamo.com`: `walk.animations[0].name = 'Walk'` before.
- It is made once, a few milliseconds a clip, and shared by all clones of the model.
- By hand: `import {retarget, Human} from '../js/engine/human.js'`; `retarget(soldier, hero.scene)` gives the clips. Where a bone is not found: `retarget(a, b, {bones: {from: {leftHand: 'Wrist_01'}, to: {...}}})`. `new Human(model).bones.leftHand` is the bone, in any model.
- Not there: hands on the place where they were (clapping with shorter arms: `Limbs.hold`), faces, clothes and weapons with bones of their own, animals, fingers where one of the two has none. Check: `node eng/verify-js-human.mjs`; sample: the page `borrow`.

### People without clips: `Body`

Standing, walking, running, stairs, jumps, crouching and swimming are worked out from how the model moves. Any human model will do, whatever its bones are called; feet stand where they were put and do not slide.

For a crowd, use the same `level` for everyone. `Body`, `Animal`, `Legs`, `Limbs` and `Character` share one ground scan per step for the same object or the same list of objects in the same order. A separate physics world or different exclusions can require a separate scan. Each model skips its own meshes. A box on another model can still be a platform.

Move the platforms first. Then move each model and call its `update(seconds)` once in the same loop. You can read its bones, feet and values immediately. A repeated update starts the next scan, even when simulating several steps before drawing. Keep the first caller consistent if you change which models run between steps in one callback. Check with `node eng/verify-js-crowd.mjs`.

On Windows the exe solves poses in C# for supported models, including those moved by a `Character`. Looking at a target, jumping, landing, taking a hit, editing `pose`, resting and layering over clips (`walk: false`) work in the same loop. The first call can take longer on CoreCLR. The calculation finishes inside each `update`, so another model can stand on a moving part of the first one.

The ground checks and your callbacks still run in JavaScript. Some poses use JavaScript temporarily, including a human `act`, swimming or climbing, a squat over a clip, and an animal eating from a function target. The next supported pose uses C# again. Web builds and unusual rigs use JavaScript throughout.

```js
import {Body} from '../js/engine/body.js';
const body = new Body(hero);                       // a Character; or a model you move yourself: new Body(gltf.scene, {level})
// each frame, after hero.update(seconds, input):
body.update(seconds);

body.look(lamp);                                   // an Object3D, a Vector3, a function; null lets go
body.hit(direction, 1);                            // a blow, the way it goes: he gives way and comes back
body.pose.chest.turn = .4;                         // stays until it is 0 again; body.pose.chest = {} clears it
body.act([[.14, {rightUpperArm: {forward: -.5}, rightLowerArm: {bend: 2.1}, chest: {turn: -.45}}],     // drawn back in .14 s
          [.08, {rightUpperArm: {forward: 1.5}, rightLowerArm: {bend: .1}, chest: {turn: .5}}],        // the punch
          [.25]], {mirror: false});                // and back to what he was doing
```

- Radians, all 0 when he stands with hanging arms; the same for left and right. `hips`, `spine`, `chest`, `neck`, `head`: `turn` (to his left), `bend` (forward), `lean` (to his left). `leftUpperArm`, `leftUpperLeg`: `forward`, `raise` (away from the body), `twist`. `LowerArm`, `LowerLeg`: `bend`. `Hand`: `bend`, `turn`, `grip` (0..1 closes the fingers). `Shoulder`: `raise`, `forward`. `Foot`: `raise`, `turn`. `hips.down`: 0..1 leg length, a squat with the feet where they are.
- `pose` is added to what he does; `keep: 0` in a part leaves out what he does with it. `act` takes the parts it names over until its end; a pose with only a time lets go.
- Manner: `new Body(hero, {armSwing: 1.4, bounce: 1.5, lean: .5, lively: 0, stride: 1.8})`; 1 is usual (`stride` 2.3).
- Over clips: `new Body(hero, {walk: false})`, then every frame `anim.update`, `body.update`, `limbs.update`. With `walk` (usual) no Animator is needed, and Limbs only does the hands: ladders, edges, boxes, `hold`.
- A clip with left and right changed about: `anim.play('Punch', {mirror: true})`, for a blend `mirror(clip, model, 'StrafeRight')` from `human.js`.
- Not there: falling over and getting up (`Ragdoll` is the falling), dancing, fighting styles: what has character of its own is better as a clip. Eyes that move by themselves.

### Dogs, deer, horses: `Animal`

Four-legged animals without clips. Do not write the swing of the legs with `Math.sin`: the feet slide, and nothing fits stones and slopes.

```js
import {Animal} from '../js/engine/animal.js';
const deer = new Animal(gltf.scene, {level});       // the model standing; level: what it walks on. Or a Character: new Animal(hero)
deer.object.position.z += speed * seconds;   deer.update(seconds);      // you move and turn it (or `Crowd`, a path); the rest follows

deer.look(player);                                  // an Object3D, a Vector3, a function; null lets go
deer.eat(true);                                     // the mouth to the ground; eat(trough): to its height; false: up again
deer.rest('lie');                                   // 'sit', 'lie', null. It gets up by itself when you move it
deer.wag = 1;                                       // 0..1, the tail
```

- It walks, trots and gallops by its speed for its size: the order of the feet, the back that bends and stretches, head, tail, leaning into a turn. A fox trots from 1.6 m/s and gallops from 4, a horse from 2.4 and 5.8; `trot`, `gallop` (metres a second) say otherwise, `Infinity`: never. `deer.values.gait`: `'stand'`, `'walk'`, `'trot'`, `'gallop'`, `'air'`; `deer.feet`: `[{name: 'frontLeft', air, position}]`, for sounds and prints.
- Move and turn the model before each update. Weight shifts onto the planted feet. The shoulders and hips move separately, and a high head stays steadier at a gallop. As soon as the model turns, the head leads the neck, chest and hips into the turn. Use `look` if you want it to notice a turn before you steer. The outside feet take a wider path. When the model stops, the body carries forward and the feet take small steps to settle.
- Give it time to accelerate and brake. A sudden change of speed can take a foot beyond its reach. For grazing, the neck bends from its base and the chest lowers as needed. With wrists that can fold, the front legs kneel first. Other rigs lower the hindquarters first. Getting up reverses the motion. Sitting brings the hind feet under the hips.
- Bones: legs, hips, chest, back, neck, head and tail are found by names and form; `deer.names` tells what was found. Otherwise `feet: [...]` (the ends of the four legs, any order), `head`, `tail` (its first bone), `null`: it has none. An animal built in code wants a bone or a `Group` for each joint: hips, back, chest, neck, head, three or four a leg; plain groups with meshes in them will do.
- In the air: `update(seconds, {grounded: false, up})` (a `Character` tells it by itself). Manner: `bounce`, `lively` (breathing, weight shifts and small movements while standing), `stride`. Independent ear bones under the head, such as `earL` and `earR`, can flick. Ears modelled as part of the head follow it.
- Over clips: `new Animal(model, {level, walk: false})`, then `anim.update`, `deer.update`: the feet of the clip come to the ground, the body tilts with it, and `look`, `eat`, `rest` work.
- The ground scan is shared with people and other animals on the same `level`. After `deer.update` you can run `Ragdoll`, `Cloth` or `Sway` on the current pose.
- The feet follow the ground. The belly and folded joints can still intersect uneven ground. There is one gallop lead. Swimming, climbing, moving eyes, jaws and claws, pacing and sprawling legs are unsupported. Check: `node eng/verify-js-animal.mjs`; sample: the page `animal`.

### Anything with legs: `Legs`

```js
import {Legs} from '../js/engine/legs.js';
const legs = new Legs(spider, {level});            // the model standing; legs are the chains of bones that end on the floor
spider.position.z += speed * seconds;   legs.update(seconds);      // you move it, the legs follow
```

For spiders, birds, machines; four-legged animals: `Animal`. Two legs or twenty, any number of joints, bones or plain groups. The trunk rises and tilts with the ground. `feet: ['Paw_FL', ...]` where they cannot be found; `stepHeight` (metres), `stride`, `sway`. Not there: tails and heads. Check for both: `node eng/verify-js-body.mjs`; sample: the page `legs`.

### Hands and feet on things: `Limbs`

`import {Limbs} from '../js/engine/limbs.js'`. Do not bend arms and legs with `CCDIKSolver` or by hand: it needs targets, limits and bones added to the model, and says nothing of where the ground is.

```js
const limbs = new Limbs(hero);                          // hero: a Character. Make it before the first clip plays
// each frame:   hero.update(seconds, input);   anim.update(seconds, hero.values);   limbs.update(seconds);

limbs.hold('leftHand', lantern);                        // an Object3D (it may move), a Vector3 of the world, or () => Vector3
limbs.letGo('leftHand');                                // back to the clip
```

- With a `Character` there is nothing to tell. Walking and standing: soles on steps, slopes and lifts, the hips lower where one foot stands lower. Climbing: hands and feet from rung to rung, or over the rock. Hanging and pulling up: hands on the edge. Pushing and after `grab()`: hands on the box, bent knees for a low one, feet not in it. In the air and in water: the clips. How he moves does not change.
- Any clip does, also one that climbs in the air or none at all for climbing; one that fits looks better, for back and head stay as the clip has them.
- Without a `Character` (a crowd, somebody led by a path): `new Limbs(gltf.scene, {level})` and `limbs.update(seconds, {grounded})` after the model was moved. `level` is read as by `Character`. Feet only; hands by `hold`.
- `hold(name, target, {fade: .15, turn})`: `'leftHand'`, `'rightHand'`, `'leftFoot'`, `'rightFoot'`; it is the wrist or the ankle that comes to the target, so put the target a hand's length before a handle. `turn: true` takes the rotation of the thing as well. Out of reach the arm is stretched towards it. A thing carried in two hands: give it two empty `Object3D`s as handles and hold both.
- `feet: false`, `hands: false`: those stay with the clips. Arms and legs are found from the shape of the skeleton; where that fails (four legs, a tail): `bones: {leftHand: 'Hand_L', leftFoot: 'Foot_L'}`.
- After it: `Ragdoll`, `Cloth`, `Sway`, a sword in the hand that is not a child of its bone. 100 people on uneven ground take about 2 ms a frame.
- Not there: fingers, a back that bends to reach further, hands on walls and rails he only walks past (`hold`), the four legs of animals (`Animal`, also over clips). The example `js-character` has its own older feet. Check: `node eng/verify-js-limbs.mjs`; samples: the pages `limbs`, `climb`, `push`.

### The camera behind somebody: `FollowCamera`

`import {FollowCamera} from '../js/engine/follow.js'`. Do not write `camera.position.lerp(...)` with an offset, and no `OrbitControls` on a moving target: such a camera stands in walls, over roofs and behind corners, and shakes on steps.

```js
const follow = new FollowCamera(camera, hero, {element: renderer.domElement});   // hero: a Character
// each frame:
const right = keys.has('KeyD') - keys.has('KeyA'), ahead = keys.has('KeyW') - keys.has('KeyS');
hero.update(seconds, {...follow.way(right, ahead), run});       // keys or a stick as the camera sees them. Then anim, limbs
follow.update(seconds);                                         // then Shake, Cutscene, render
```

- Nothing to tell about the level: it is that of the `Character`, with all that moves in it and the boxes of `physics`. In front of a wall at once, slowly back; nearer where a corner hides a shoulder; lower instead of nearer under a roof; not nearer for what is thin (posts, rails, rungs). What will be in the way in a moment is met slowly. With his back to the wall he is not drawn, but his shadow is (`hide: false`: always drawn). Over water with a swimmer, under it with a diver.
- Input: mouse (a click takes the pointer, `lock: false`: only while a button is held), wheel (`nearest`, `farthest`), a finger on the right 55% of the picture (`stick: .45` leaves the left to a stick of the game, `0`: all of it), the right stick of a gamepad. `speed`, `invert`, `up` and `down` (how far it goes down and up, radians: -0.6, 1.3). `follow.enabled = false` in a menu. Your own: `follow.turn(right, down)` in radians.
- Until a mouse turns it, it comes round behind him by itself while he walks (`behind: 1.2`; `0`: never).
- **Aiming**: `follow.aim = true` while the button is down: nearer, over the shoulder (`aimDistance`, `aimShoulder`, `aimFov`), and he keeps facing where the camera looks, so walk sideways with `values.x`, `values.z` (`move: {Left: [-1.4, 0], ...}` of `Animator`). `const {point, object} = follow.look(100, enemies)` is what the middle of the picture shows: shoot from the hand to `point`, not along the camera. Without aiming the middle of the picture is his head; `shoulder: .5` keeps the camera beside him always.
- **Locked on**: `follow.lock(enemy)`: both stay in the picture and he faces the enemy; `follow.lock(null)`, or the enemy leaves the scene: free.
- `follow.cut(heading)`: at once behind him, for a respawn; `hero.teleport` farther than 3 m is noticed. `follow.heading`: where it looks, as `hero.heading`. `distance: 4.2`, `height` (of the place looked at), `shoulder` can be changed at any time; `distance: 0` is first person.
- Something else than a `Character` (a car, a ball): `new FollowCamera(camera, car, {level: scene, distance: 8, behind: 3})`. Without `level` nothing is in its way.
- About 0.03 ms a frame. Not there: seeing through walls or fading them, two players in one picture, rails and fixed cameras (`Cutscene`), other people (they are not in its way), an `OrthographicCamera`. Through a doorway with a low lintel it still jumps by up to half a metre. Check: `node eng/verify-js-follow.mjs`; sample: the page `follow` (`?live=1` to walk about).

### A cutscene: `Cutscene`

`import {Cutscene} from '../js/engine/cutscene.js'`. Do not write a chain of `await` or timers: a skip in the middle would leave the door half open. Here everything that would have
happened has happened after `skip()`, and the frame rate makes no difference.

```js
const intro = new Cutscene(camera, {bars: .1, hide: ['#hud']});
intro.shot({from: [0, 6, 14], to: [0, 2, 6], look: gate, duration: 4})
     .to(gate.position, {y: 4, duration: 2, ease: 'power2.inOut'}, '<1')            // 1 s after the shot began
     .shot({on: elder, from: [1, 1.7, 2], look: [0, 1.5, 0], fov: 35})              // numbers as seen from the elder
     .say('長老', 'よく来たな。', {voice}, '<').act(elderMixer, wave, {}, '<.3')      // voice: a loaded THREE.Audio
     .call(() => quest.start())
     .back({duration: 1});                                                          // to the game's own view
await intro.play();                                                                 // {skipped}
// each frame, after the game's camera and mixers, before render:  intro.update(seconds);
// keys: Escape: intro.skip();  a click: intro.next();   while intro.playing the player does not steer (controls.enabled = false)
```

- When: the last argument, as in GSAP. Nothing: after everything so far. `2`: a second. `'<'`, `'>'`: start, end of the one before; `'<.5'`, `'>-.2'`, `'+=1'`, `'-=.5'`; `label('open')`, then `'open'`, `'open+=1'`.
- `to(target, {…, duration: .5, ease: 'power1.out'})`: numbers, vectors, rotations, colours, `{position: {y: 3}}`, `'+=1'`, a list of targets; `fromTo(target, from, to)`; `set(target, values)` at once, any value
  (`{visible: true}`). Eases: `none`, `sine power1 power2 power3 power4 expo circ back elastic bounce` with `.in .out .inOut`, or a function. `along(object, points, {duration, turn: true})` walks a way.
- `shot({from, to, path, look, lookTo, fov, fovTo, roll, shake, blend, on, duration: 3, ease})`: a cut, or `blend` seconds from the view before. Places are `[x, y, z]`, a `Vector3`, an `Object3D` that may
  move (its origin: often the feet) or a function. What is left out stays as it was. The camera itself is only moved with `shot`; afterwards the game has its own view again, also without `back`.
- `act(mixer, clip, {fade: .25, loop, duration, speed, from, hold, weight})` lays a clip over what the game plays there and goes back to it. The game's actions keep their weights and times. An `Object3D`
  without a mixer works too. Inverse kinematics of the game: after `update`.
- `say(who, text, {duration, voice, wait})`: as long as the voice, or as it takes to read. `wait: true`: the scene waits there for `next()`; loops and shaking go on. `next()` ends any line that is shown.
  CSS: `.cutscene-text`, `.cutscene-who` (`!important`). Your own box: `new Cutscene(camera, {text: line => …})` gets `{who, text, wait}` or null.
- `sound(audio, {volume, fade: .5, duration})` does not make the scene longer; at the end it fades out. `fadeOut(1)`, `fadeIn(1)` (`{duration, color}`), `wait(1)`.
- `call(run)`: `run` also runs in a skip, with `{skipped: true}`; it may `pause()` the scene until something is loaded and `resume()` it.
- `stay: true`: the last view, bars and fade stay until `clear()`, for a change of level. `play()` again starts again; it does not put moved things back.
- While making it: `intro.seek(6.5)` or `intro.seek('open')` shows that moment; also backwards, but functions that ran are not undone. A page with `?at=6.5` and `--capture` gives a picture of it.
- Saved games: `if (!seen.has('intro')) await intro.play(); else intro.play(), intro.skip();` leaves the same world. Do not save while a scene plays.

### Fire, smoke, sparks, rain: `Particles`

```js
import {Particles, looks} from '../js/engine/particles.js';
const smoke = new Particles({...looks.smoke, ground: 0}); chimney.add(smoke);            // a Mesh: goes with what it is in
const sparks = new Particles({...looks.sparks, ground: 0}); scene.add(sparks);
const rain = new Particles({...looks.rain, from: {box: [30, 0, 30]}, ground: heightAt, onLand: p => splash.burst(2, p)}); rain.position.y = 12; scene.add(rain);
sparks.burst(40, hitPoint, {direction: normal});      // at a place of the world; also speed, spread, color, size
// each frame:
for (const p of [smoke, sparks, rain]) p.update(seconds, camera);
```

- `looks`: `fire smoke sparks embers dust rain snow splash ripple heat shock`, plain options to spread and change; `scale: 2` makes a look twice as large.
  Looks with `rate: 0` (`sparks`, `dust`, `splash`, `ripple`, `shock`) wait for `burst()`.
- Options: `rate` (per second), `life`, `speed`, `spin` (one number, or `[from, to]` by chance), `from` (`'point'`, `{sphere} {ball} {disc} {ring}`
  with a radius, `{box: [x, y, z]}`, `{mesh}` also a moving or skinned one, or a function filling a Vector3), `direction` (`'out'`: away from the middle, or the
  normal of the mesh), `spread` (radians), `gravity` (9.8 pulls down), `rise`, `wind`, `drag`, `turbulence`, `vary` (0..1, sizes),
  `size`, `color`, `opacity` (one value, or several over the life; `[when, value]` for a time of its own), `brightness`, `glow` (0 covers, 1 adds light), `flicker`, `lit` (by the lights of the scene),
  `shape` (`soft dot smoke flame streak ring`) or `map` with `frames: [columns, rows]`, `facing` (`camera upright flat`), `stretch` (longer when fast), `local` (all of them go along),
  `ground` (a height or `(x, z) => height`), `bounce`, `dies` (on landing), `onLand(place)`, `soft`, `depth`, `sort`, `warm` (begins as if it had run for long), `max`, `seed`, `playing`. An unknown name stops with `PARTICLES_SETTING`.
- `rate`, `playing`, `wind`, `gravity` (a Vector3), `drag`, `position` may change at any time; those in the air go on from where they are. A wind that changes every frame costs a new
  flight for each particle: change it a few times a second when there are thousands. `positionOf(i)` gives a place, `alive` how many, `clear()`, `dispose()`.
- `soft: .3` fades the last 0.3 m above `ground`. For walls too: draw the scene without the particles into a target with a `depthTexture` first and give that as `depth`.
- Cost of `update` with 20,000: 0.4 ms, with `sort` (from the far to the near; on unless `glow` is 1) 3.7 ms. Large ones that cover much of the screen cost the GPU far more than many small ones.
- Not there: collisions with objects (only the ground), shadows of particles, particles that light the scene (add a `PointLight`), an editor. Trails: `Trail` below. The order between two `Particles`
  is that of their positions (`renderOrder`). `depth` does not work with `logarithmicDepthBuffer`. `WebGPURenderer` does not draw them.

### Fire, smoke, explosions that look real: `engine bake` and `Film`

Flames, smoke and explosions made of soft dots or noise do not look like the real thing, however long their numbers are tuned: the motion is missing. So compute it once as a fluid and play it as a film:

`engine bake fire src\campfire.json -Wide 1.3 -Tall 1.25` (also `smoke`, `explosion`) writes `src\campfire.json` and `src\campfire.png` and shows eight moments in one picture (`EFFECT_LOOK`).
One to three minutes on the processor (Node 22 or later); **choose with `-Draft`** (about 10 to 30 s, coarse), then run it once without. No downloads, no pictures by others: the result is yours.

```js
import {Film, loadFilm} from '../js/engine/film.js';
const fire = new Film(await loadFilm('./campfire.json'), {height: 1.9}); fire.position.set(0, .1, 0); scene.add(fire);   // stands on its place
const boom = new Film(await loadFilm('./boom.json'), {height: 6}); scene.add(boom);                                      // not seen before play()
boom.play(hitPoint);                                 // once; for several at a time have several Films of the same file
fire.power = .4;                                     // 0..1: burns low; 0 is out
fire.update(seconds); boom.update(seconds);          // each frame
```

- Bake: `-Wide` how broad the foot is, `-Tall`, `-Wind -1..1` (to the right of the picture when above 0), `-Wild 0..2` how torn and whirled, `-Seed` another one of the same kind. `EFFECT_HINT CUT`: too large for the picture.
- `height` (m) is that of the whole picture; the flames of a fire reach about two thirds of it. Twice as large moves 1.4 times slower, as in nature; `speed` changes that.
- Options: `power`, `smoke` (its colour), `colors: {edge, body, core}` of the flames, `brightness`, `opacity`, `lit` (smoke takes the light of the scene; true), `layers` (a fire is two pictures behind each other; 1 is cheaper), `start` (s): give fires side by side different ones.
- Many small ones, each playing it over its life: `new Particles({film: await loadFilm('./boom.json'), size: 2, life: 1.5, ...})`; `color` and `lit` are for its smoke. A picture turns to the camera: from every side it looks the same.
- A fire gives no light by itself: add a `PointLight` whose intensity flickers a little, and `looks.embers` or `looks.sparks` for sparks. Those, rain, dust and leaves are what `Particles` alone does well.
- Memory on the GPU: a fire about 9 MB, an explosion or smoke about 27 MB; files 0.7 to 2 MB.

### Hot air, shock waves, shields: `Heat`, `DistortionMaterial`

What is behind is seen bent. The engine's helper copies the picture so far just before the first of them is drawn; there is no pass, render target or order to set up, and it works the same on the canvas and through `EffectComposer`.

```js
import {Heat, DistortionMaterial} from '../js/engine/distort.js';

const heat = new Heat({width: 1.2, height: 2.5}); fire.add(heat);                        // hot air over a fire, an engine, sand
const shield = new THREE.Mesh(new THREE.SphereGeometry(1.5, 48, 24), new DistortionMaterial({rim: '#3a9cff'})); scene.add(shield);
shield.material.hit(shield, point);                                                      // rings from where it was hit (world)
const pool = new THREE.Mesh(circle, new DistortionMaterial({strength: .09, scale: .3, flow: [1, 0, 0], color: '#7fb8c4'}));
hero.traverse(o => { if (o.isMesh) o.material = unseen; });                              // unseen = new DistortionMaterial({strength: .02, scale: .2, lens: .08}): invisible, but not quite

// each frame:
heat.update(seconds); shield.material.update(seconds); pool.material.update(seconds); unseen.update(seconds);
```

- With the effects: `new Impacts({distort: true})` (explosions), `new Film(await loadFilm('./campfire.json'), {height: 1.9, heat: true})` (a baked fire; goes with its `power`).
- `Particles` with `distort` paint nothing and bend what is behind (`distort: .1`: by a tenth of their size; `opacity` is how much): `looks.shock` for a wave of your own (`waves.burst(1, place)`),
  `looks.heat` for hot air that stays behind something that flies. `shape: 'dot'` bends like a drop, `map` is taken as a normal map. `lit`, `glow`, `brightness` do nothing then.
- `Heat`: `width`, `height`, `strength` (m, .02), `scale` (size of the streaks, .16), `speed`; `heat.power` 0..1. In nature it is hardly seen in front of a plain wall: there have to be lines or edges behind it.
- `DistortionMaterial`: `strength` (m), `scale` (m, size of the waves), `speed`, `flow`, `lens` (as glass bends, m; below 0 the other way), `color` (a tint), `opacity`, `rim` (a colour at the edge), `rimWidth`, `ring` (how far the rings of `hit` run, m), `side`.
  Any mesh: skinned, instanced, with morph targets. It takes no light and casts the shadow of its mesh: `castShadow = false` for an invisible one.
- Cost at 1080p: about 1 ms of the GPU for a fire, a shield, a pool, a wave and an invisible person together (four copies), and 8 MB; hot air alone too little to tell. Those that only bend share one; each `DistortionMaterial` needs its own, so that it is seen through the next. Give the parts of one body the same material: they share.
- What stands before it is at times drawn in at its edge, as a thin seam: for `Particles` give `depth` (a depth texture), then not. Transparent things that are drawn after it (a higher `renderOrder` than 900 for `Heat` and particles) are not bent.
- Not there: two bends that add up where `Heat` and waves overlap (the nearer one is seen), blurring, `WebGPURenderer`. The sea and lakes: `Ocean`, below.


### The sea, a lake, and things that float

```js
import {Ocean} from 'engine/ocean';
const sea = new Ocean({wind: 6, ground: terrain}); scene.add(sea);   // to the horizon; sea.position.y is the level
sea.float(boat);          // an Object3D rides on the waves; x, z and rotation.y stay yours
sea.float(crateBody);     // a cannon-es Body swims or sinks by its mass
// each frame, before world.step(...) and renderer.render(...):
sea.update(seconds);
```

- `wind` (m/s) makes the waves: 2 a lake, 6 a fresh day, 12 a storm with white crests; `direction: [x, z]` where it blows to, `waves: 1.5` higher, `seed`. `sea.wind = 10` later: they are other waves at once. `size: [80, 60]` is a lake or a pool (it has an end and lower waves).
- `ground`: a Mesh, a Group, a list, a height or `(x, z) => height` (within `groundSize`, 400 m, around the water): waves become lower towards the shore. It is read once; `setGround(...)` when it has changed. Without it waves run through the beach.
- `color` of deep water, `clarity` in metres, `foam`, `ripples` 0..1 and more. The light is that of the scene (directional, hemisphere, ambient) and its fog. Foam and colour come from what is really under the water, so posts, rocks and hulls need nothing.
- `mirror: true` draws the scene once more, half as wide and high, for the reflection; `mirror: false` takes only the sky and what is around once (`refresh()` takes it again). Either way the depth of what is under water is drawn once more.
- `float(boat, {draft: .3, length, width, lean: 1, lid})`: `draft` is how deep it lies; `lid` is a mesh you make that closes an open hull at its edge, so that no water is seen inside. `float(body, {drag: 1})`: water weighs 1000 kg/m3, so a crate of 1 m3 with 500 kg swims half under. A thing lighter than a fifth of water lies a fifth deep. `release(thing)`.
- `sea.heightAt(x, z)` is where the water is now, the same waves as in the picture (`-Infinity` beside a lake); with a `Vector3` as third argument also how fast it moves. `sea.depthAt(x, z)`: at rest, below 0 is land. `sea.waveHeight`. A `Raycaster` finds the water.
- When the camera goes under, everything is seen through the water, with light on the ground; `sea.under` tells you (for a muffled sound). Splashes: `new Particles({...looks.splash})`.
- Not there: breakers that roll over, wakes behind boats, waves that go round an island, spray; the shadows of things on the surface; the sun's light under water does not know shadows. Water that flows: `River`, below. What is transparent (glass, smoke) is not seen through the water unless it is drawn before it (`renderOrder` below -1). One water is not seen in the mirror of another. Check: `node eng/verify-js-ocean.mjs`.

### Wide land with grass and trees

```js
import {Terrain, hills} from '../js/engine/terrain.js';
import {tree, bush, stone} from '../js/engine/plants.js';     // when there are no models
const land = new Terrain({size: 1000, height: hills({height: 60, seed: 3}), erosion: .5, layers: [
  {kind: 'grass', grass: true}, {kind: 'rock', steeper: [32, 42]}, {kind: 'sand', below: [2, 4]}, {kind: 'snow', above: [70, 85], flatter: 45}]});
scene.add(land);
land.plant([tree({kind: 'pine', seed: 1}), tree({kind: 'pine', seed: 2})], {spacing: 7, flatter: 28, on: 'grass'});
new Character(hero, {level: land});
// each frame, after the camera moved:
land.update(camera, seconds);
```

- `height`: `hills({height, width, seed, rough, ridges, flat})`, any `(x, z) => metres`, a number, or `{data, width}` (a square of heights in metres, such as a picture read by you). `size` in metres, `spacing` between two points of the grid. `erosion` 0..1 lets rain cut gullies.
- `layers`, from below upwards: `kind` is grass, rock, sand, snow, soil, gravel or forest; each has its own colour and grain, or give `color`, `map`, `normalMap`. Where a layer lies: `steeper`, `flatter` (degrees), `above`, `below` (metres) - a number, or two between which it begins - `where: (x, z, height, slope) => 0..1`, `painted: true` for `land.paint(name, x, z, radius)`. The first lies everywhere.
- `grass: true` on a layer, or `{height, width, density, distance, color}`: blades that move in the wind and give way to `land.tread(hero, radius)` (8 objects). `land.setWind([x, z], speed)`; a `Sky` does that by itself.
- `land.plant(object, {spacing, on, steeper, flatter, above, below, where, scale: [a, b], solid, distance, seed})`: an Object3D or a list, also a loaded model. Far copies get simpler forms made for them, or bring a `THREE.LOD`. Trunks and stones stand in the way; `solid: 'shape'` for things one climbs. `plants.near(x, z, r)`, `plants.remove(copy)`: to fell one.
- `land.heightAt(x, z)`, `normalAt`, `slopeAt` (degrees), `layerAt`, `contains`. A `Raycaster` finds it. `land.shape(x, z, radius, change)`, `flatten`, `road(points, width)` change it, also during the game.
- **Things to pick up, benches, tents: `land.lay(object | list, {clear: .25, shadow: .7})`.** The grass gives way under them and `clear` metres round them, and the ground beneath is dark, so that they lie on it and are found. They may be moved: what was picked up or hidden loses its shadow. Only within 20 m of the camera. Call it while loading (the ground and grass get other shaders once); `{clear: 0, shadow: 0}` ends it for an object.
- **Leaves between the camera and the hero: `land.reveal(hero, {radius: 1.1, height: 1.7})`.** Leaves in the way go tuft by tuft, trunks and shadows stay. For what `land.plant` planted with `alphaTest` leaves; `land.reveal(null)` ends it.
- The land itself goes to `Character`, `Ragdoll`, `Cloth`, `brains.sight`, `Occlusion`, `Ocean({ground})`. A `NavMesh` takes a piece of at most 400 x 400 cells: `new NavMesh(land.part(x, z, size))`. cannon-es: `world.addBody(land.body(CANNON))`.
- Look, both near and far, at what you made: numbers cannot tell a good hill. Not there: caves and overhangs (put meshes there), a land without end (`World`). Passes that draw the scene with one other material (`scene.overrideMaterial`, such as the normals of `GTAOPass`) see it flat. One sees when a tree changes its form. Check: `node eng/verify-js-terrain.mjs`.

### Fir trees for walking under

Run `engine modules add fir` for the tree alone. It brings in `outdoor`.
Add `terrain` for planting and `sky` for changing sunlight. The lightweight
`tree({kind:'pine'})` remains available as before.

```js
import {fir} from 'engine/fir';
const trees = [1,2,3].map(seed => fir({height:24, seed}));
scene.add(trees[0].clone()); // ordinary three.js lights
```

With a Terrain and a hero, use the same models in a stand.

```js
land.plant(trees, {spacing:7});
land.reveal(hero, {radius:1.05, height:1.7}); // optional
// Each frame, before drawing
sky.update(camera, dt);                     // when using Sky
land.update(camera, dt);
```

`fir()` returns a three-level `THREE.LOD` rooted at ground level. Defaults
are 24 metres (minimum 0.1) and seed 1. Use integer seeds. Reuse a few trees
or clone them. Each new seed builds new geometry, while the bark and needle
textures are generated once and shared. Clones share materials and geometry.
The standalone tree needs light and changes detail at 1.4 and 5 times its
height. Planted copies follow wind and weather, use a trunk post, and switch
by projected radius (default `pixels:[290,100,1.5]`). For smaller devices
raise the first two thresholds or limit `distance` and `shadow` on the stand.
Reveal retracts obstructing boughs as units. The trunk and the simplified
shadow stay in place. Call `land.reveal(null)` to stop it.

Try the `fir` page. Keys 1–4 select under the crown, the clearing, the slope
and a moving camera. T changes the hour. For a repeatable view use
`?view=walk&at=1.3&time=11`, or `?view=middle&time=18.5`. The `plain` view
uses a clone with hemisphere and directional lights. Check with
`node eng/verify-js-fir.mjs`.

### The sky, time of day and weather

```js
import {Sky} from '../js/engine/sky.js';
const sky = new Sky({time: 8.5}); scene.add(sky);       // it brings sun, light of the sky and fog: no other lights outdoors
sky.time = 18.2;   sky.setWeather('rain', 30);          // clear fair cloudy overcast rain storm snow fog mist, within 30 seconds
// each frame, after the camera moved:
sky.update(camera, seconds);
```

- `day: 20`: 24 hours last 20 minutes. `latitude`, `season` (day of the year), `north`. The sun rises at +x and stands at +z at noon; `sky.daylight`. The moon and stars turn too: `moon` 0 new, .5 full.
- `setWeather({rain: .2, wind: 8}, 10)`: `clouds`, `rain`, `snow`, `fog` 0..1, `wind` m/s, `lightning` strokes a minute; those not named stay. `sky.addEventListener('lightning', e => ...)`: `e.distance`, and `e.thunder`, the seconds until it is heard.
- A `Terrain` in the scene becomes wet with puddles, dries, turns white and windy by itself. Other things: `sky.soak(house, car)`. No rain in here: `sky.setShelter(house)` (boxes, 16); without it rain falls through roofs.
- `shadow: 90` metres round the camera have shadows (0: none), `sun` strength, `haze` 0..1, `adapt` 0..1: how much brighter dusk and night are shown than they are, as eyes get used to the dark. `fog: false` leaves `scene.fog` alone.
- `hazeSun: 1` (0..1, default 0): the haze over far land has the colour of the sky behind it, red towards the evening sun and grey away from it, instead of one colour all round. Make the `Sky` before the first picture. Materials with fog, `Ocean`, `Particles` and the clouds take part by themselves. About 1 ms at 1920 x 1080 over a wide forest. `WebGLRenderer` and three.js r174 only.
- Metal and glass: `scene.environment = sky.environment(renderer)`, again when the light has changed much. `renderer.toneMapping = THREE.ACESFilmicToneMapping` or AgX suits it.
- **`volumetric: true`: clouds with a body.** `new Sky({time: 8.5, weather: 'cloudy', volumetric: true})` and nothing else: `renderer.render()` stays. One can stand under them, in them and above them; they hang on mountains, throw shadows that move over the land, and turn red in the evening. Where they are broken (`cloudy`), beams of sunlight fall through the gaps, best seen towards a low sun; `beams: 2` makes them stronger, `0` takes them away.
  - `weather: 'mist'`, or `setWeather({mist: .7}, 60)`: mist that lies in the valleys up to `sky.mistTop` (metres; with a `Terrain` a fifth of its height by itself, otherwise 8), in drifts that move with the wind. Low sun, a hill to look down from. `fog` is even everywhere, as before.
  - `cloudBase: 900`, `cloudHeight: 900` metres: `cloudBase: 60, cloudHeight: 160` are low clouds round the hilltops. How many there are says the weather (`clouds`).
  - Every material of three.js takes them by itself, also transparent ones, `Points`, `Line` and `Sprite`, through `scene.fog`: `fog: false` on a material leaves it out. A `ShaderMaterial` takes part with `fog: true` and the fog chunks of three.js. Works with `VolumetricLight`, `Bounce`, `EffectComposer`.
  - The haze of the sky is then mixed in before tone mapping, so that land and sky meet in one colour: far land looks a little different from a sky without it.
  - Cost at 1920 x 1080 on a fast card: 1 to 3 ms (mist 1.2, fair 1.9, cloudy 2.8). For phones `cloudSize: .3` (default .5, of the picture's size) and `cloudSteps: 24` (48). About 60 MB.
  - Not there: rainbows, thunder clouds with an anvil, light shafts below the clouds (`VolumetricLight` knows the shadow map only), clouds in the picture of `sky.environment()` (it has the flat ones). `WebGLRenderer` and three.js r174 only.
- Check: `node eng/verify-js-sky.mjs`, `node eng/verify-js-clouds.mjs`.

### Many lamps

A street at night, lanterns at a feast, torches in a cave: write them as in any three.js page. There is nothing to import and nothing to call.

```js
const lamp = new THREE.PointLight(0xffa040, 14, 8); // colour, intensity, and how many metres it reaches
scene.add(lamp);
```

- **Say how far a lamp reaches** (the third number, `distance`). Where a scene has eight or more such lamps in different places, the engine gives each place only the lamps that reach it. The picture is that of three.js. 128 lamps at 1920 x 1080: 0.9 ms a picture instead of 5.4 in the exe, 0.6 instead of 8 to 9 in Chrome; the first picture after 0.3 s instead of 7 in Chrome. 1,000 lamps: 4.4 and 2.9 ms.
- A lamp that comes, goes, moves or changes its colour is no new shader, so nothing stops. (three.js makes all shaders anew when the number of lamps changes.)
- Without `distance` a lamp lights everything, however far, and costs as much as in three.js: a line in the console tells of 16 or more of them.
- **Shadows**: `renderer.shadowMap.enabled = true` and `lamp.castShadow = true`, as ever, on as many lamps as the scene has. From four on, their shadows lie in one picture, and only what changed is drawn again: a lamp that flickers costs nothing, someone who walks costs the lamps near them. The picture is that of three.js, which stops at about a dozen (a shader holds 16 textures) and draws the scene six times a frame for each `PointLight`. 12 lamps with shadows among 64: 0.9 ms instead of 3.7 in the exe; 64 with shadows and people walking: 1.6 ms.
  - Give small lamps `shadow.mapSize` 256 or keep 512. While all that can be seen fit into 4096 x 4096 (phones 2048), each side has the size you gave (2048 at most); beyond that the lamps that look small give way first.
  - When very much moves at once (more than 60 sides), far lamps follow a picture or two later.
  - `light.shadow.map` stays `null` for these lamps. `VSMShadowMap`, a `ShadowMaterial` in the scene, or a shader of the page that reads `pointShadowMap`, `spotShadowMap` or `getShadowMask()` keeps the lamps with shadows with three.js.
  - What stands still is kept apart: where people walk among many things, only the people are drawn again. 3,000 separate small things, 10 lamps, people walking: 4.4 ms in Chrome, three.js 23.7. Costly are lamps that move themselves among very many things: then all in their reach is drawn.
- Spot lights with a `map` stay with three.js: few of them.
- A `ShaderMaterial` with `lights: true` that goes through `pointLights` or `spotLights` itself keeps its scene with three.js; a line in the console names it. To take part, behind `#include <lights_pars_begin>`: `#ifdef ENGINE_LAMPS uvec2 lamps = lampsAt(p); IncidentLight light; for (uint n = 0u; n < lamps.y; n++) { lampLight(lamps, n, p, light); ... light.color, light.direction ... } #endif` (each on its own line; `p` as the camera sees it).
- `scene.userData.lamps = false` leaves a scene to three.js. In a browser build the pages get it by `publish-js-web.ps1`; `WebGLRenderer` and three.js r174 only. One more texture for each lit material.

### The light of the scene in a shader of your own

A `ShaderMaterial` knows nothing of the lamps of its scene. One line gives it all of them:

```glsl
#include <engine_light>                                  // in the fragmentShader, before main()
varying vec3 place, facing;                              // in the world: (modelMatrix * vec4(position, 1.)).xyz and mat3(modelMatrix) * normal
void main() { gl_FragColor = vec4(colour * engineLight(place, facing), 1.); }
```

- **Nothing else to write**: no import in a game, no `lights: true`, no uniforms, nothing in the vertex shader. Lamps, the sun, their shadows, `AmbientLight`, `HemisphereLight`, `LightProbe`, the many lamps above, the light of `Bounce` and the shadows of clouds are in it. A white surface looks as a white `MeshLambertMaterial` does. Receiving shadows takes `mesh.receiveShadow = true`, as ever.
- Wet or polished: `vec3 shine; vec3 light = engineLight(place, facing, .4, shine); gl_FragColor = vec4(colour * light + shine, 1.);` with the roughness .05 to 1.
- Without a normal: `engineLight(place)` takes the flat faces as they lie on the screen. The light from behind, for a leaf or a thin membrane: add some of `engineLight(place, -facing)`.
- `colour` is linear; what is drawn to the canvas ends with `#include <tonemapping_fragment>` and `#include <colorspace_fragment>`.
- Light a shader works out by itself (a glow, water that swallows red) stays the page's: multiply or add it.
- The page may have its own `PI`, `pow2()` or `#include <common>`; `#include <lights_pars_begin>` beside it is an error (`LIGHT_TWICE`).
- **What it does not have**: `RectAreaLight` and the reflections of `scene.environment` (nor has `MeshLambertMaterial`; the light of `scene.environment` comes with `Bounce`). A vertex shader that moves the corners throws the shadow of the unmoved mesh unless the mesh has a `customDepthMaterial`. For `Bounce` a `ShaderMaterial` gives grey light back: `mesh.userData.bounce = {color: 0x884422}` says its colour.
- `WebGLRenderer` and three.js r174 only. In a page that no engine built, `import '../js/engine/lamps.js'` first.

### Light that surfaces give back: `Bounce`

Global illumination: a red wall reddens the floor beside it, a room is lit by its window and its lamps, under a roof it is dark, a glowing panel (`emissive`) lights the room.

```js
import {Bounce} from '../js/engine/bounce.js';
const bounce = new Bounce(renderer, scene); // when the scene has been built
// each frame, before renderer.render(scene, camera):
bounce.update(camera);
```

- **Write the scene as always.** Nothing is baked, no material is changed, no second UV set. `AmbientLight`, `HemisphereLight`, `LightProbe` and `scene.environment` stay and become the sky: their light now comes only from where nothing stands in the way. In the open a scene looks as before, but for the colour that the ground gives back.
- **Inside a house it gets as dark as it would be in a photograph of the garden.** Too dark for the game: put a lamp there, or `keep: .2` leaves a fifth of the flat light everywhere. `strength: 1.5` makes the bounced light stronger than it is.
- **Move the objects and pose the characters before `bounce.update(camera)`.** Feet, bodies, moving boxes and instances soften the diffuse light nearby, including on other moving objects. Direct light and mirror reflections keep their own shadows. `mesh.userData.bounce = false` on an object or its parent leaves it out as a blocker. A character uses its skin weights and current bones. The closest and largest objects get more detail, so a distant crowd, small joints and irregular shapes can have faint or missing shadows. One update serves all views, with detail chosen for the camera passed to it.
- Lamps, the sun and the sky can change at any time. The indirect light catches up over several sweeps. In the sample room it takes about 1–2 seconds to see most of a change on a fast PC. A rigid object starts giving its colour back again after it has been still for about 30 updates. Light through a doorway can take longer to catch up. For a cut, `bounce.settle()` works through four sweeps immediately. This can block a browser for several seconds. For loading screens use `await bounce.prepare(camera)`.
- What counts is the colour with its `map`, `emissive`, `alphaTest`; a `MeshBasicMaterial` glows in its colour; glass and what writes no depth lets light through; a `ShaderMaterial` is grey. `mesh.userData.bounce = {color: 0x884422, glow: 0x000000}` says it otherwise, `false` leaves the mesh or lamp out. After painting a texture anew or bending a shape call `bounce.changed()`.
- The grid points stand `bounce.spacing` metres apart, usually .5 in a room. With the default `points: 4608`, a very large scene has a moving grid spaced 2 m apart around the camera. Light on the grid fades back to flat light in the distance. A smaller `spacing` gives finer detail over a smaller area. Simple rectangular faces, such as walls and floors made of boxes, also get finer samples on the surface itself. Those stay in place as the grid moves. Curved shapes, very large ground planes and normal-mapped details still depend on the grid. Thin walls can leak and small objects may still need ambient occlusion.
- Only one `Bounce` at a time: a new one takes the place of the old. `Terrain` gives its colours back; plants of `land.plant()`, `InstancedLod`, water, characters and `BatchedMesh` are lit but give nothing back; no `RectAreaLight`; reflections are dimmed where it is dark but show no walls. `WebGLRenderer` only.
- **It is worked out behind the picture**, in the exe and the iPhone app by C#, in a browser by up to six workers (nothing to write, no special headers): the game does not stop. For the first half second to a second the flat light of three.js is seen, then the other comes in softly. To have it in the first picture: `await bounce.prepare(camera)` while the game loads. `workers: 0` has the first light at once, and in a browser does all on the page's own thread, as happens by itself where no worker can be made. Pictures made in a loop without a pause (tests) need `workers: 0`; `--capture` does so by itself.
- Budget for one extra texture sampler per lit material. Surface lighting uses two extra layers of the same texture (about 1 MiB total). Each browser worker keeps a copy of the grid and surface samples. For 4,200 points the six copies alone take about 100 MiB. Consider `workers: 2` or fewer `points` on a phone. Once the light settles, tracing stops until something changes. Check with `node eng/verify-js-bounce.mjs`.

### Lens

```js
import {Lens} from 'engine/lens';
const lens = new Lens(renderer, {focus: hero}); // hero = gltf.scene
// in the frame callback
lens.render(scene, camera, dt);                 // replaces renderer.render(scene, camera)
```

- With no options, the plane in focus is **4 metres** in front of the camera. One unit is one metre. Set `lens.focus` at any time to a distance, a world `Vector3`, `[x,y,z]`, an Object3D, or a function of the camera returning one of those. For a figure it looks for named eyes, then a head. Otherwise it tracks the object's origin. Pick a particular bone or add a child at the point of interest for an off-centre pivot. A point behind the camera holds the previous focus.
- The first picture is in focus. Subsequent movement or a new target pulls focus over `pull` seconds (.28 to cover 90% of the change in optical power, 0 for immediate). Supply elapsed seconds as the third argument (default 1/60). Call `lens.reset()` on a cut. Read `lens.distance` in metres after drawing.
- **More blur**: lower `lens.fStop` from 2 to 1.4. **More in focus**: raise it to 5.6. The other defaults are `focalLength: 50` and `sensorWidth: 36`, both in mm. These set the amount of blur independently of the camera's field of view. Radius stops at 16 drawing-buffer pixels. Bright points need linear values above 1, for example an emissive material with high intensity.
- **Light in the air**: pass an existing `VolumetricLight` as `new Lens(renderer, {focus: hero, air})`. Keep `air.update(dt)` for drifting air. Draw only with Lens. It gets the scene depth and lit colour from the same scene draw. Set `samples` on the light in this case. Otherwise Lens matches canvas antialiasing by default, or set `samples: 0`, `2` or `4` at construction.
- **Sky, clouds, Ocean**: leave their updates in place. The sky blurs at the far end. The reflection blurs at the depth of the water. Water still uses its own internal views. **Particles, glass, transparency**: the nearest depth written at the pixel decides for the entire pixel. Smoke without depth writes gets the blur of the background. Draw overlays that must stay sharp afterwards. Cutouts with alphaTest and depth writes work better for leaves.
- **EffectComposer**: replace its RenderPass with the following first pass. Add your other colour passes and finally OutputPass. This writes colour only. Put any effect needing the scene depth before Lens. For a scene you have already drawn into a linear target with a DepthTexture, set a different output target and call `lens.over(input, scene, camera, dt)`. The input stays yours.

```js
composer.addPass({
  enabled: true, needsSwap: false, setSize() {},
  render(renderer, write, read, dt) {
    renderer.setRenderTarget(read);
    lens.render(scene, camera, dt);
  }
});
```

Use a full-frame WebGLRenderer and PerspectiveCamera, ordinary depth and an opaque background. A single depth layer can leave a fringe where the background is hidden, especially on fine edges. Tone mapping applies to the whole picture, including flat colours. Call `lens.dispose()` when done. It leaves the renderer and any light you supplied alive.

### Wear

```js
import {wear} from 'engine/wear';
const finish = wear(crate);    // or wear(crate, {kind: 'painted metal', edges: .6, dirt: .3})
```

- Call once on a mesh or a group. Its meshes get private copies of the geometry and standard or physical materials. Existing colour, normal and roughness maps still run. Edit the mesh's current material for subsequent changes. Other users of the originals stay clean. `finish.dispose()` restores originals and releases the copies.
- `kind` defaults to `'auto'`. Material name, mesh name and finally metalness give hints. Choose `'metal'`, `'painted metal'`, `'wood'`, `'stone'`, `'leather'`, `'cloth'` or `'plastic'` if the hints are poor. Bare metal polishes, chipped paint shows metal, wood follows the longest local axis. Stone pits, leather scuffs, cloth fades and plastic goes pale.
- `edges: .65`, `dirt: .42`, `scratches: .55` each take 0 to 1. `scale: 1` assumes metres. Raise it for larger marks. Each mesh gets a different pattern. Set an integer `seed` to repeat a whole treatment. Use a different seed or leave it out for the next copy.
- UVs are optional. Marks use the rest shape and local up (+Y). They travel with a skinned mesh or a moving object. With InstancedMesh they follow the instance slot, so keep slot numbers stable. Apply after setting up the model's scale. Large meshes cost extra memory because triangles need independent corners. Hard folds within a mesh give the strongest edges. Gaps between separate meshes have no shared edge.
- BatchedMesh, basic, unlit and custom shader materials are refused. Select just the suitable meshes of a mixed model. For custom `onBeforeCompile`, keep the standard vertex and normal map includes. The engine's lights and `sky.soak` can be used with wear.

### Light in the air: `VolumetricLight`

Sun shafts between trees (god rays), the beam of a torch or headlight, a fire's glow in mist. Whatever throws a shadow cuts through it.

```js
import {VolumetricLight} from '../js/engine/volumetric.js';
const air = new VolumetricLight(renderer, {density: .02});
// each frame, in place of renderer.render(scene, camera):
air.render(scene, camera);
```

- **Every `DirectionalLight`, `SpotLight` and `PointLight` that is on is seen**, with the shadow map three.js has made for it (`castShadow`; no further shadows are drawn). Without a shadow the light goes through walls. `light.userData.volumetric = 0` leaves one out, `2` is twice as strong.
- `density`: .005 clear air, .02 haze, .1 mist; with a strong lamp start at .01: too much makes the whole picture pale. `height: 2, ground: 0`: thinner upwards. `forward` 0..0.95: brighter towards the light. `uneven: .6, scale: 3, wind: [.3, 0, .1]`: drifts that move with `air.update(seconds)`. `reach: 60` metres. `strength` 0..1 fades it. All may be changed at any time.
- It only adds light. What is far away grows dim by `scene.fog`, as before.
- **The scene is drawn into a target of its own** (`air.target`, half float, 4 samples like the canvas), then tone mapped. As with every effect of the whole picture in three.js, `scene.fog`, a plain background colour and `toneMapped: false` are now tone mapped too and look a little different. With `prepare` pass `{target: air.target}`.
- A game with passes of its own: `air.over(target, scene, camera)` reads a target with a `depthTexture` and writes it and the light into the target that is set. `render` treats the samples of an edge one by one; `over` cannot, so edges may show a thin line.
- With a 1920 × 1080 drawing buffer, one fire with drifting mist added about 65 MB on a Windows RTX 4070 Laptop GPU (4 samples). Check `page.canvas` in `--stats` since display scaling can make it larger than the requested window size. To reduce the cost, try `size: .35` (default .5), `steps: 16` (32), `uneven: 0` or `samples: 0`.
- With `autoClear` on, a full-canvas `render()` can give up the previous canvas colour before drawing the scene. The engine reuses memory for the scene and canvas samples. A partial viewport, a scissor test or a separate output target keeps the canvas intact during the scene draw. Browsers decide how much memory to reuse.
- In a browser, if only the final image goes to the canvas, try `new THREE.WebGLRenderer({antialias: false})` with `new VolumetricLight(renderer, {samples: 4})`. This keeps four samples for the scene while avoiding a second set on the canvas. Anything drawn directly to that canvas loses multisample antialiasing.
- `WebGLRenderer` only (`WebGPURenderer`: three.js's `VolumeNodeMaterial`); not with `logarithmicDepthBuffer`; no `RectAreaLight`, no pictures of a `SpotLight.map`; transparent things have the light in front of what is behind them. Check: `node eng/verify-js-volumetric.mjs`.

### Rivers and waterfalls

```js
import {River} from '../js/engine/river.js';
const river = new River(land, {from: [120, -80], width: [3, 7], depth: 1.2}); scene.add(river);   // a spring: it finds its way down
river.float(log);        // an Object3D drifts down on it
// each frame:
river.update(seconds);
```

- `from: [x, z]` runs down to the edge of the land, or into the sea with `sea: ocean` (or a height); `path: [[x, z], ...]` goes along your points, from the top down. It digs its bed; where it would have to run uphill deeper than `cut` metres it stops with `RIVER_UPHILL`.
- Make it before `plant()`: trees do not stand in water (`water: true` lets them: stones in a brook). Water parts at the stones of `plant()` that lie in it, with foam before and behind; after other changes `river.refresh()`.
- Where the ground drops by `falls` metres (1.8) within a few metres there is a waterfall with mist; `river.falls` tells where (`x, y, z, height`), for a sound. `color`, `clarity` in metres, `foam`, `wind` (how much it wanders), `speed`.
- `river.heightAt(x, z)` (`-Infinity` beside it), `depthAt`, `flowAt(x, z)` (Vector3, m/s). A `Character` wades and swims in it, but is not carried along: add `river.flowAt(...)` yourself. `river.addEventListener('end', e => ...)` when what floats has arrived.
- Not there: two rivers that join, a mirror of the banks (only the sky's light), light bent by the water, floods. Check: `node eng/verify-js-river.mjs`.

### Sword trails, bullets, hits, marks, a shaking camera: `Trail`, `Impacts`, `Shake`

```js
import {Trail, Impacts, Shake} from '../js/engine/impact.js';

const slash = new Trail(sword, {from: [0, .2, 0], to: [0, 1.1, 0]}); scene.add(slash);   // foot and point of the blade, in the space of `sword` (any Object3D, also a bone)
slash.playing = attacking;                                                               // only during the blow
const tail = new Trail(bullet, {width: .03, life: .1}); scene.add(tail);                 // without `to`: a line behind it
scene.remove(bullet); tail.end();                                                        // the bullet is gone: its tail fades, then takes itself out (go on calling its update)

const impacts = new Impacts({ground: 0, shake: new Shake(camera)}); scene.add(impacts);
wall.userData.surface = 'metal';                                                         // or on the group it is in; without one: 'stone'
const hit = raycaster.intersectObjects(level)[0];
if (hit) impacts.strike(hit, {direction: raycaster.ray.direction});                      // sparks or splinters or dust, a flash of light, a mark that stays
impacts.strike({point, normal: [0, 1, 0]}, 'explosion', {power: 1.5});                   // without a ray; the kind by name

// each frame, after everything has moved, before render:
slash.update(seconds); tail.update(seconds); impacts.update(seconds, camera);
```

- Kinds: `metal stone wood dirt water body slash energy muzzle explosion`. Your own: `new Impacts({kinds: {ice: {...kinds.stone, mark: {shape: 'hole', size: .3}}}})` (`kinds` is exported): `particles` (a list of options of
  `Particles` with `count`; `back: true` flies off as the blow bounces, `away` metres from the wall), `mark` and `wave` (options of `Marks`), `light: [colour, strength, seconds]`, `shake: 0..1`. `kinds: ['metal', 'stone']` makes only these ready.
- `strike(hit, kind?, {power, direction, along, color, mark: false})`: `power` 2 is more and larger; `along` is the way of a cut. An unknown kind or surface stops with `IMPACT_KIND`. Two swords, a parry: `strike({point, normal}, 'metal')`.
- **A good explosion**: `engine bake explosion src\boom.json` once, then `new Impacts({film: await loadFilm('./boom.json')})`. Without it the ball of fire is made of dots and looks like it.
- `Trail`: `life` (s, .2), `color` and `opacity` (several: over the life), `width` (several too), `brightness`, `glow` (1 adds light, 0 covers), `map`. Fast swings are drawn as arcs, not corners. A target that is `visible = false` or
  not in the scene leaves nothing, so bullets that are used again need no more; one that jumps while visible needs `cut()`. For the smoke of a rocket put `Particles` into it.
- Marks lie on the triangles of what was hit, round a post and over the edges of floor tiles, and go with it when it moves (on a skinned body with the bone). `new Marks({shape, size, color, max})` alone, `marks.add(hit)`: `hole dent scorch splat cut`, or `map`;
  `max` (200): the oldest fade; `life` (s). They darken what is there, so they are right in light and shadow.
- `Shake` moves only the picture: `camera.position` and `rotation`, controls and following cameras never notice. Alone: `shake.add(.5)`, `shake.add(.5, place, {reach: 25})` (weaker farther away), `shake.update(seconds)`; `shake.strength = 0` for a setting.
- A stop at the moment of a hit: `if (hit) stop = .06; stop -= seconds; world.update(stop > 0 ? seconds * .05 : seconds)`, and give the effects the full `seconds`.
- Everything is in the scene from the start, so the first hit does not wait for shaders. `lights: 0` without the flash light (one `PointLight` is always there; more: several flashes at once). `reset()` for a new game, `dispose()`.
- Cost: a `strike` looks through the triangles of the mesh that was hit, as a ray does: 1.3 ms for 100,000 triangles (the ray itself 3 ms), 0.4 ms for 10,000. Each `Trail` is one draw call.
- `distort: true` (or how strongly, 1): the wave of `explosion` and `energy` bends the picture. For your own kinds put `{...looks.shock, count: 1, scale: .5}` into `particles`.
- Not there: marks across a mesh with `BatchedMesh` (a flat one instead), marks that bend with the skin at a joint, `WebGPURenderer`.

### A body that falls: `Ragdoll`

A skinned model goes limp from the pose it is in, tumbles down stairs and slopes, and lies still. No physics world, no bone names, no shapes to set up:

```js
import {Ragdoll} from '../js/engine/ragdoll.js';

const doll = new Ragdoll(gltf.scene, {level: [ground, house]});        // while it stands; level: the meshes or groups it falls on (or ground: 0, or ground: (x, z) => height)
const hit = raycaster.intersectObject(gltf.scene)[0];
if (hit) doll.fall({at: hit.point, push: raycaster.ray.direction.clone().multiplyScalar(3)});   // m/s. fall() alone: the knees give way

// each frame, also while it stands:
mixer.update(seconds); doll.update(seconds);

// getting up, when the game wants it:
if (doll.still) { const p = doll.position; model.position.set(p.x, groundHeight, p.z); (doll.faceUp ? upFromBack : upFromFront).reset().play(); doll.rise(.5); }
```

- One `Ragdoll` for each figure (`SkeletonUtils.clone` for several of one file). Arms, legs, elbows and knees are found from the skeleton and its skin: people and four-legged animals; look at `doll.found` and `scene.add(doll.helper())`.
- It keeps the speed it had: the pose and the place of the last frames count. `fall({velocity: [x, y, z]})` when the game knows it better. `push` is the speed of the whole body; the part at `at` gets more. `hit(at, push)` again while it lies.
- `state` is `'standing'`, `'down'` or `'rising'`; `down` is true for the last two: do not move the character then. With `Character` of the sample js-character: no `character.update` while `doll.down`; before `rise`, `character.teleport(place)`.
- The model itself stays where it was; what is seen lies at `doll.position`. For the camera and for sounds use that.
- Without a clip for getting up it rises like a board. `rise(.5)` blends from the lying pose into whatever the mixer plays.
- `joints: {'bone name': {hinge: [0, 130]}}` or `{cone: 40, twist: 20}` (degrees) when a joint bends wrongly. `stiff` (s, .5): how long the muscles still hold a little; `mass`; `gravity`.
- Out of `level`: `userData.ragdoll = false`. A floor that moves or disappears wakes the body.
- Many at once: go on calling `update` for each. In the exe the first of these calls moves all falling bodies together in C#, on several threads; the numbers are the same to the last bit. In a browser each is moved in JavaScript.
- Cost while they fall (desktop CPU, all together): 40 bodies 1.5 ms in the exe, 3.6 ms in a browser; 300 bodies 7.9 and 28 ms; so close that they fall over each other: 40 bodies 2.0 and 4.3 ms, 300 bodies 8.9 and 33 ms. Standing .003 ms each, lying .005 ms. `ground` as a function is JavaScript in the exe too; a mesh or a number is faster for a crowd.
- Bodies of one scene push each other and pile up; one that lies wakes when another falls on it or what it lies on goes. A figure that stands (its `Ragdoll` gets `update`) stops them and is not moved; walking through a body pushes it. Nothing to write for it. A figure without a `Ragdoll`, or one that is not `visible`, is not felt.
- Not there: pushing or being pushed by things of `cannon-es`, being carried by a moving floor, a mirrored model (negative scale), `BatchedMesh` in the level.
- The end place differs a little between the exe and a browser: do not decide a network game by it.

### Cloth, hair and ropes: `Cloth`, `Sway`, `Rope`

Any mesh with enough triangles becomes cloth; the bones of hair, tails, ears and skirts swing; a rope hangs, with something on it. No physics world:

```js
import {Cloth, Sway, Rope} from '../js/engine/cloth.js';

const wind = new THREE.Vector3(5, 0, 1);                                     // m/s, may be shared and changed at any time
const flag = new Cloth(flagMesh, {pin: 'left', wind});                       // new THREE.PlaneGeometry(1.8, 1.1, 36, 22), material.side = THREE.DoubleSide
const cloth = new Cloth(sheet, {pin: null, against: table, ground: 0});      // falls on the table and hangs over its edges
const cape = new Cloth(capeMesh, {pin: 'top', wind});                        // capeMesh was added to a bone of the back (bone.attach(capeMesh)), or is a SkinnedMesh
const hair = new Sway(gltf.scene);                                           // finds the bones by their names; hair.found shows them
const rope = new Rope({from: hook, length: 2, carry: lamp}); scene.add(rope); // from, to: an Object3D or [x, y, z]

// each frame, after the mixer and whatever moves the things they hang on:
mixer.update(seconds); for (const c of [flag, cloth, cape, hair, rope]) c.update(seconds);
```

- `pin`: `'top'` `'bottom'` `'left'` `'right'` `'corners'` (sides of the geometry before it is turned), `null`, a list of vertices, or `(place, vertex) => true | false | 0..1`. What is pinned stays where the mesh or its bones put it. `release()` lets go: the flag flies off, the rope falls.
- A cape does not go through who wears it: arms, legs and body are found from the skin. `against` is for everything else: meshes or groups, which may move. Boxes, spheres, capsules and cylinders of three.js cost least; any other mesh is felt from the front of its triangles. `ground`: a height, or `(x, z) => height`.
- `stiff` 0..1 (silk .1, cotton .25, canvas .7), `weight` (kg/m2), `gust` 0..1, `gravity`, `thick` (m), `warm: 2` (has hung there for 2 s already, for the first picture).
- One mesh of body and cape: `pin: (place, vertex) => !isCape(vertex)`. The skin goes on working for what is pinned.
- `Sway`: `bones` (a pattern, a list of names or bones) when the names say nothing; `stiff` 0..1: how fast it comes back to what the animation plays; `gravity: 9.8` for long hair that shall hang. Each chain keeps its length.
- `Rope`: `to` for both ends, `length` longer than the way for a bow, `radius`, `material`, `load` (how many times as heavy as the rope). What it carries turns with it.
- `push(place, speed, radius)`: a blow, a hand, an explosion. `positionOf(i)` for something that sits on it.
- Lying still it costs nothing (`still`), until something stirs it. The same at any frame rate. A teleport takes the cloth along.
- Many at once: go on calling `update` for each. In the exe all of a frame are moved together in C#, on several threads; the numbers are the same to the last bit. In a browser each is moved in JavaScript.
- Cost (desktop CPU, while they move): the page of the samples, 10 things with 8,700 points together, 5.4 ms a frame in the exe and 13 ms in a browser; with 60 more flags (34,000 points) 12 and 40 ms. The points decide: 500 to 1,000 are enough for a flag or a cape.
- Not there: cloth against cloth or against itself, tearing, cloth that pushes things or is felt by `cannon-es`, `InstancedMesh` as cloth, morph targets, `WebGPURenderer`. It differs a little between the exe and a browser.

### Things that break: `Breakable`

Any mesh or group falls to pieces where it is hit. The pieces have the shape of the thing, inside faces too; they tumble, pile up and lie still. No physics world, no model made in pieces:

```js
import {Breakable} from '../js/engine/fracture.js';

const crate = new Breakable(crateMesh, {level: ground, like: 'wood'});        // when the mesh stands in the scene; level: what the pieces fall on
const wall = new Breakable(wallMesh, {level: ground, pieces: 100});
const pane = new Breakable(paneMesh, {level: ground, like: 'glass'});         // also a PlaneGeometry

const hit = raycaster.intersectObjects(scene.children)[0];
Breakable.of(hit?.object)?.break({at: hit.point, push: ray.direction.clone().multiplyScalar(6), reach: .5});

// each frame, whole or broken:
for (const b of [crate, wall, pane]) b.update(seconds);
```

- `break({at, push, reach})`: `at` where it is hit, `push` which way and how fast (m/s) the pieces there fly; farther ones less. Without `reach` all of it comes apart; with it only what is that near (m), and what then hangs on nothing. A second `break` hits what is left. `break()` alone: it falls to pieces where it stands.
- `like`: `'stone'` (lumps), `'wood'` (long pieces along the longest side), `'glass'` (cracks round the blow, finest there), or `{pieces, long, round, fixed}`; without it `userData.surface`, as for `Impacts`. `pieces` 2 to 200.
- `level`: meshes or groups, which may move and then push the pieces; and/or `ground`: a height, or `(x, z) => height`. `Breakable`s in one scene feel each other's pieces, but a thing that is still whole is not in their way unless it is in `level`.
- `fixed`: what holds the rest: `'bottom'`, `'edges'` (a pane in its frame) or `place => true | false` (world). `inside`: the material of the cut faces (else that of the thing, its picture going on at the same size). `thick` (m) for shapes that are a skin without a thickness: a plane, a lathe, an open cylinder (else 2 % of the size, 3 cm at most).
- `onland({point, speed})` for sound and dust; `stays: 8` (s) and the pieces vanish; `mend()` whole again; `broken`, `still`, `pieces` (`{position, held}`); `dispose()`.
- Make the `Breakable` while loading, not when it is hit: then the cutting is done (a box 1 to 5 ms, 6,000 triangles 25 ms, 38,000 triangles 170 ms) and the shaders are ready. Things of one geometry and size share their pieces. Glass is cut once more at the blow (about 7 ms).
- A broken thing is one draw call per material. Pieces that lie still cost next to nothing. 285 pieces at once: 2 to 4 ms a frame while they fall; 1,000 pieces: 6 ms in the exe, 9 ms in JavaScript, 10 to 25 ms in the frames in which 40 crates break together. In the exe C# moves them; the numbers are the same to the last bit.
- The same blow gives the same pieces each time (`seed` for others). `Impacts` adds the dust and the splinters.
- Not there: pieces that break again into smaller ones, pieces that push a `cannon-es` body, a `Ragdoll`, a `Cloth` or a person, skinned or instanced meshes, morph targets, bending metal, a wall that falls because too little holds it, `WebGPURenderer`. Pieces just knocked out of a hole pass what stays for a quarter of a second, so that they do not jam in it.

### Looking at one effect: `engine effect`

Keep each effect in a file of its own (its textures and films are waited for) and look at it alone while making it, not only inside the game:

```js
// src/effects/fire.js: the game imports it too
import {looks} from '../../js/engine/particles.js';
export default [{...looks.fire, scale: 1.5}, looks.embers];
```

`engine effect src\effects\fire.js` (or `view-effect.ps1 -Game . -File src\effects\fire.js`) draws it at some moments, by night and by day, beside a person of 1.7 m and
a cube of 10 cm on tiles of 1 m, into one picture (`EFFECT_PICTURE`), and prints numbers. About 5 s, and 10 s more for the GPU time (`-NoGpu` leaves it out); the first time it builds the game.

- An export is: options of `Particles` (with `rate: 0` it gets a `burst` of `-Burst 40`), an Object3D, `{object, update(seconds, camera)}`, a list of these, or a function
  `({scene, camera, renderer}) => ...` that returns one or adds to `scene`. So an effect made of own shaders, or a class of the game, is shown as well. A function starts afresh for each showing.
- `-Name smoke` another export, `-Times 0.1,0.2,0.3` (seconds; close together to judge a motion), `-Box -1,0,1,2` the part to look at (left, bottom, right, top in metres; else it is found),
  `-Tone aces|agx|neutral|none` as the game's, `-Out fire.png`.
- `EFFECT_SIZE`: metres. `EFFECT_AT`: particles, `covers` % of the picture, `white` % of its bright part that is plain white, `contrast` to what is behind it (0..255). `EFFECT_HINT` names
  what is likely wrong: `WHITE`, `FAINT_BY_DAY`, `FAINT_BY_NIGHT`, `UNDER` the floor, `LARGE`, `MOST`. `EFFECT_UNSEEN`: nothing is seen. `EFFECT_GPU`: the time of the GPU over a screen of 1920x1080.
- The numbers find what is broken, not what is ugly: look at the picture.

### Looking at one model: `engine model` (Windows)

In a js-three game, `engine model src/robot.glb` opens a window. Drag to turn, use the wheel to come closer.
Choose a clip, stop it, drag the time back or play at quarter speed. To see exactly what the game builds,
put a small module in **view/** beside **src/**. Only the tool loads it. Keep the builder in the game:

```js
// view/items.js
import {makeBox, makeGuard} from '../src/actors.js'
export default () => makeBox() // an Object3D
export const robot = {glb: 'src/robot.glb', clip: 'Walk'}
export function guard() {
  const g = makeGuard()
  return {object: g.mesh, states: {idle: 4, warn: 1, strike: 0.5},
          pose: ({state, t}) => g.show(state, t)}
}
```

- `engine model view/items.js -Name guard -State warn` (`view-model.ps1 -Game . -File view/items.js …`).
  The buttons at the bottom are the exports. Save a change under `view/` or `src/` to see it in the same window.
  A failed load keeps the last page. Close and open again after C#, package or SDK changes.
- Click **撮影条件を保存** to stop and write `.cache/models/shot.json`. Give that file and
  `engine model view/items.js -Shot .cache/models/shot.json -Out check.png` to someone with the same game.
  The picture leaves out the controls. The game files themselves are not saved. A changed source gives `MODEL_CHANGED`.
- Or ask for a sheet: `engine model view/items.js -Name guard -State warn -Times 0,0.25,0.75 -Yaw 0,90,180 -Pitch 15 -Size 1536x1024 -Tone aces -Out guard.png`.
  Rows are seconds in this state, columns degrees from +Z towards +X. Pitch looks down from above when positive.
  `-View game` uses the game's camera instead of the two angles. Tone: aces, agx, neutral or none.
- A factory may be async. It gets `{scene, camera, renderer, overlay, seed, variant}`. Add the model to
  `scene` or return it. Add guides such as an attack outline to `overlay`. Keep the preview separate from a live game.
  `pose({state,t,view,seed})` sets an absolute pose, repeatable even backwards, in steps of 1/60 second.
  State lengths are seconds. Or return `{object, update(dt,camera)}` from a factory: going back starts it afresh.
  For node materials export `const renderer = 'nodes'` from the module (three/webgpu with forceWebGL).
- Optional on the result: `name`, `labels` (state names), `gameCamera(aspect)` returning the camera after pose,
  `dispose()` on leaving, and `variants: ['before']`. For `-Compare before`, the factory gets `variant === 'before'`
  for the left side and no variant for the right. They share the current camera and time. Keep the old builder in view/.
- `MODEL_PICTURE` names the PNG. The JSON beside it has `cells` (`MODEL_AT`: camera, time, triangle count including
  instances, world bounds in metres, excluding guides; shader deformation can only be estimated) and `gpu`
  (`MODEL_GPU`: first pose of each version, 1920×1080, median ms with and without the subject, and their difference).
  Small differences are noisy. `-NoGpu` skips timing. An unavailable time is null.

### A game in several languages: `Language`, `engine languages`

HTML is shown as in Chrome in any language without doing anything for it: Thai, Lao, Khmer and Burmese break between words, Arabic and Hebrew run from the right (`dir="rtl"` or `dir="auto"`, with
flex, grid, tables, lists and `margin-inline-start` turned), Chinese and Korean get their own letter shapes from `lang`. `Intl` and `navigator.languages` are there. `Language` adds the table of texts:

```js
import {Language} from '../js/engine/language.js';
const language = new Language({
  en: {start: 'Start', menu: {quit: 'Quit'}, found: {one: '{n} shell', other: '{n} shells'}},      // the first one stands in for a text that is missing
  ja: {start: 'はじめる', menu: {quit: 'やめる'}, found: '貝 {n} 個'},
}, {name: 'shell-garden'}), {t} = language;
t('menu.quit');  t('found', {n: 1200});                        // '1,200 shells': numbers and dates as the language writes them
language.put(label, 'found', {n: 3});                          // a text that stays right when the language changes; again with other values when they change
for (const {code, name, current} of language.list) addButton(name, () => language.use(code));   // names in the language itself; the choice is remembered
language.onChange(code => { drawSign(t('start')); });          // texts in pictures, on a canvas or in the 3D scene are the game's own to draw again
```

- In the HTML: `<button data-text="start"></button>`, `data-text-placeholder="name"` (any attribute). For elements added later: `language.fill(panel)`.
- The language: the option `language`, `?lang=de`, what the player chose before, the languages of the PC or the browser, the first of the table. `zh-TW` finds `zh-Hant`, `pt-PT` finds `pt-BR`.
- `<html>` gets `lang` and `dir`. For a page that turns with the language write `inset-inline-start`, `margin-inline-start`, `text-align: start` instead of `left`.
- Forms by number are those of `Intl.PluralRules`: `one`, `other` in English; `one`, `few`, `many`, `other` in Russian; Japanese, Chinese, Korean and Thai need one text only.
- Named once: `LANGUAGE_MISSING`, `LANGUAGE_VALUE` (a place without a value), `LANGUAGE_NUMBER` (forms, but no `n`).

`engine languages` runs the game in every language and gives one picture of all and what is wrong; the player's own choice stays as it is:

```text
> engine languages -Click '#options'
LANGUAGE_TABLE ru 'found': no text for the number form(s) few, many
LANGUAGE_FIT de button: 40 px over the edge of its box: 'Tastenbelegung'
LANGUAGE_PICTURE ...\.cache\languages\languages.png (one by one: languages-<language>.png)
```

- `-Click`: what is clicked first, in this order, to come to another screen; `-Query '?level=2'`, `-Languages de,ar`, `-Size 1280x720`, `-Frames 200` for a game that shows its screen late.
- It finds texts that are cut off, stand over the edge of their button or panel or of the window, or lie on another text. It sees the HTML of the screen it is on: not a canvas or the 3D scene, not what scrolls.
  `misfits()` of the same file gives the same list in a running page.
- To make room: `min-width` instead of `width` for buttons, `flex-wrap: wrap`, no `white-space: nowrap`. German and Russian are the long ones, Thai and Arabic the high ones.
- Not as in Chrome: from right to left the columns of `column-count`, sliders, `<select>`, text fields and scroll bars; Canvas 2D takes no letter shapes from `lang`; `font-style: italic` is upright without a font of your own.

### A saved game: `Save`

You can autosave while waiting for more roots to register. Unresolved references still set to null
keep their targets. Backups of broken slots now use a separate key. Old .aside names appear in the list.

`import {Save} from '../js/engine/save.js'`. `JSON.stringify` of a game loses vectors, `Map`, `Set` and what points to what, and gives back other objects than the ones on
the screen. `Save` writes what the game has as it is, and puts it back into the same objects.

```js
const save = new Save('garden', {version: 2, upgrade: {1: data => { data.player.coins = data.player.money; delete data.player.money; }}});
save.keep('player', player);                                   // an object: a mesh, a Map, an array, a class of your own
save.keep('score', () => score, v => { score = v; });          // a variable (`let`), also one that gets a new array: enemies = enemies.filter(...)
save.keep('trees', trees, {make: d => plant(d.kind, d.mesh ?? spot), drop: t => scene.remove(t.mesh)});   // things that come and go; also for a variable that holds one thing or null

if (!save.read('auto')) startNewGame();                        // false: there is no such slot, or it cannot be used (save.problem says why); nothing has changed then
save.write('auto', {day: 3});                                  // the second is for the list
for (const {slot, at, info, broken} of save.list()) addButton(slot, at, info);   // the newest first
save.reset();                                                  // everything as it was at keep(): a new game
```

- Call `keep` once the things exist, and `read` after it. What is kept after a `read` gets its saved value at that moment (`keep` returns true), so models may still be loading.
- Saved: numbers (`NaN`, `Infinity` too), texts, `null`, `undefined`, arrays, plain objects, `Map`, `Set`, `Date`, typed arrays, the vectors, colours, boxes and matrices of three.js; of an
  `Object3D` its position, rotation, scale, `visible`, `userData`, the fields the game added, and whether it is in its group; of a cannon-es body its place and speeds; the fields of your own
  classes. Two things that point to the same one do so again (`player.target = enemies[2]`).
- Left as they are, because the game's code makes them: functions, geometries, materials, textures, animations, sounds, controls, HTML, the children of a mesh, the colour or strength of a light
  (keep them as values if they change), the copies of an `InstancedMesh`.
- `Brains`, `World` and an `Agent` of the engine can be kept as they are (a `Brains` after its brains were added). After a `read` in the middle of a game: `await world.load(camera.position)`.
- A list whose things have meshes needs `make` and `drop`. `read` drops everything that is there and calls `make(data, key)` for each saved thing; what it returns then gets all saved values,
  so `make` only needs what the thing is built from. `data.mesh` is undefined. A field that is not in the save stays as `make` gave it. Vectors and plain objects in it are replaced, not filled.
- What cannot be made again (a mesh that came after `keep`, a shot enemy that is still somebody's target) is `null` in the save, and an error names it: `SAVE_NEW`, `SAVE_FUNCTION`, `SAVE_MADE`.
- Constants that things point to: `new Save(name, {tables: {ITEMS}})`; then `player.weapon` is `ITEMS.bow` itself again, with the numbers of today's version. Without it, it is a copy.
- `skip: ['keys', 'game']` leaves fields of that name alone everywhere. A class with `#fields` needs `toJSON()` and `fromJSON(data)`; other classes may have them.
- A new field that an old save does not have gets the value it had at `keep`. When something changed its name or meaning, raise `version` and add an `upgrade`. It sees the save as JSON: a vector is
  `{"$": "Vector3", "v": [1, 2, 3]}`. Autosaving before all calls to keep preserves references to and from the remaining objects. A slot that this game cannot read (`SAVE_NEWER`, `SAVE_UPGRADE`, `SAVE_DAMAGED`) stays in the list with `broken`; the next `write` puts its text aside, not over it.
- The slots are in `localStorage`: 5 million letters for all of them (about 25,000 small things). Full: `write` returns false, `problem` is `SAVE_FULL`, and the old slot is still there. 5,000 things take
  about 0.1 s to write and 0.15 s to read, so do not write each frame.
- `renderer`-level state, timers and animations in progress are not saved. After a `read` things may be drawn in another order (three.js orders by material number).

### Several players: `Room`

`import {Room} from '../js/engine/room.js'`. Do not write your own positions over `WebSocket`: the smoothing, the way back after a lost connection and who was first are done here.
The server is `examples/js-online/server.mjs` (`node server.mjs`, nothing to install); that example is a whole game. For a shooter whose hits a server has to judge: Colyseus, `examples/js-colyseus`.

```js
const room = await Room.join('ws://localhost:8787', 'lawn', {name});    // rejects with error.code: ROOM_NO_SERVER, ROOM_FULL, ROOM_REFUSED. Play alone then
room.share(player, () => ({running}));                                  // your own Object3D, and anything small that goes with it (which clip plays)
room.onJoin = p => { p.object = makePerson(p.info.name); scene.add(p.object); };   // also for those who are there already
room.onLeave = p => scene.remove(p.object);
// each frame, after your own movement:  room.update();  then p.object stands where p is, p.data is what they gave: for (const p of room.people.values()) ...
```

- A moment (a shot, a word): `room.send(message, person?)` and `room.onMessage = (message, person) => ...`. A state (a door, a score): `room.set(key, value)`, `room.get(key)` and
  `room.onChange = (key, value) => ...` (your own changes too); the room keeps it for those who come later, until the last player has gone. Not `set` each frame: that is what `share` is for.
- Who picks a thing up: `if (await room.claim('nut7')) ...` is true for one player only. `room.set('nut7', undefined)` gives it free again.
- What nobody owns (enemies, a ball, who was hit) one player looks after, the referee (`room.isHost`). They stay it while they are connected; then another player goes on:

  ```js
  const shared = room.hosted('wolf', wolf, () => ({hp, target}));   // everybody, with their own Object3D and the same name; null instead of it: gone
  // each frame:  if (room.isHost) moveWolf(dt);  room.update();    // for the others update() moves it; shared.data is what the referee gave with it
  room.onAsk = (question, person) => {                              // everybody sets it, it runs at the referee only. person: object, data, info, id (your own questions: room.me)
    if (question.hit !== 'wolf' || person.object.position.distanceTo(wolf.position) > 20) return false;
    hp -= 10; room.set('wolf hp', hp); return true;                 // the answer; a promise works too
  };
  if (await room.ask({hit: 'wolf'})) spark();                       // undefined: no answer (the connection was lost, 20 s)
  room.onHost = (person, mine) => { if (mine) ({hp, target} = shared.data ?? {hp, target}); };   // you are the referee now: go on from what the last one said
  ```

  A question the referee did not answer before leaving goes to the next one: it can be judged twice, so write down what it changes (`room.set`) in the same turn as the answer.
  Enemies that come and go: keep the list of their names in `room.set('enemies', [...])` and call `hosted` for each in `onChange`. 100 hosted things are the most.
- `room.time` (seconds) is the same for all: moving platforms, countdowns.
- `room.onState`: `'lost'` while it tries to come back (15 s keep the place: same `room.id`, nobody sees a leave; `p.away` is true for the others), then `'open'`. `room.close()` leaves.
- The others are shown about 0.1 to 0.2 s late, more on an uneven connection: do not decide a hit between two fast players by it. Faster than 100 m/s counts as being put there (no drawing on the way).
  Each player decides where they are, so this is for playing together, not proof against cheating. `position` is sent as it is in the object's parent. One object for each player.
- On the internet: `wss:`, and `allow(name, info, request)` in the server. In `info`, messages and values come from other people: put them on the page with `textContent`, not `innerHTML`.

### What is behind walls and hills: `Occlusion`

`import {Occlusion} from '../js/engine/occlusion.js'` leaves out meshes, and copies of an `InstancedLod`, that are completely hidden.
Worth it in towns, rooms and valleys; not on open sea or plains.

```js
const occlusion = new Occlusion(scene);
occlusion.add(hill); occlusion.add(house, {geometry: box});   // what hides; box: a simple shape INSIDE the real one
```

Then render as always. The test is made for the camera of each picture on the CPU, so nothing appears late, and shadows of hidden things
stay. It leaves out only what `frustumCulled` may (same rule for shaders that move vertices: a larger `boundingSphere` or `frustumCulled = false`).
A shape that sticks out of what is drawn makes visible things vanish: compare the picture with `occlusion.enabled = false`. `occlusion.stats` has
`tested`, `hidden`, `triangles`, `ms`; `trees.hidden` the copies. Hiders must be opaque (`JS_OCCLUSION_SEE_THROUGH`: give `geometry`).

### Every shader before the first picture: `prepare`

A shader is made when it is first drawn, and the picture stands still meanwhile: at the start, and again when an enemy, an effect or a
menu is seen for the first time. The templates begin with this call; in a browser it is what shortens the first visit most.

```js
import {prepare} from '../js/engine/prepare.js';
prepare(renderer, scene, camera, {progress: k => { bar.style.width = `${k * 100}%`; }}).then(() => {
  loading.remove(); renderer.setAnimationLoop(draw);
});
```

- **Everything in the scene is made**, also what is hidden or behind the camera. So put enemies and effects into the scene at the start with
  `visible = false`. A light that is out does not count: switching on another number of lights makes three.js build every lit material anew.
- **Do not render the scene before it resolves.** The page's HTML goes on moving; a picture of another scene may be drawn.
- **`target`: where the scene is drawn, when that is not the canvas.** Another target is another shader. `composer.readBuffer` with an
  `EffectComposer`, the render target of your own pass, or the TSL `pass(scene, camera)` itself, with its `mrt`.
- **`also: [[object, material], ...]`**: materials that things put on later (hit, chosen, seen from afar).
- It is three.js's `compileAsync`, for `WebGLRenderer` and `WebGPURenderer`, on the engine and in browsers. Shaders for shadows and for
  full-screen passes are made at the first picture, as before; textures go to the GPU then too.
- It resolves to `{kinds, seconds, failed}`. A shader that the graphics system refuses is named on the console (`PREPARE_FAILED`) and the rest goes
  on; with `WebGLRenderer` three.js names it itself at the first picture.
- iPhone app: at the first start after installing, the phone builds its own pipelines for some seconds. `prepare` waits for those in the
  app's `pipelines.txt`, with the loading picture going on. A game without `prepare` stops at its first picture instead. Give
  `build-js-game-package.sh` a `--query` for each scene (and each renderer) the game starts with: the list holds what these runs draw.
- In runs with fixed steps (`--capture`, `--self-test`) it waits for nothing, so that every run begins at the same frame.

### Render targets that share memory: `discardTarget`

Every render target keeps its memory for good, also while nothing needs what is in it: the multisampled buffers after three.js
resolved them, a blur's half-size image after the next pass read it. `import {discardTarget} from '../js/engine/targets.js'`
says that a target's contents are no longer needed; until it is drawn into again, other targets use its memory.

```js
renderer.setRenderTarget(sceneRT); renderer.render(scene, camera);     // sceneRT: samples 4, depthTexture
discardTarget(renderer, sceneRT, {keepTextures: true});               // the samples (the largest part) go, the textures stay
blur.render(renderer, half);  bloom.render(renderer, small);
discardTarget(renderer, half);                                        // after the last pass that reads half.texture
composite.render(renderer, null);
for (const t of [sceneRT, small, null]) discardTarget(renderer, t);   // null: the canvas's depth, after its last draw
```

- Call it only for a target that is cleared or drawn over whole before it is read again. Keep the previous frame of an effect
  (ping-pong), a shadow map or mirror that is not drawn every frame, and a target that several `render()` calls still add to.
- It is `gl.invalidateFramebuffer`, which raw WebGL2 code may call itself; browsers accept it too. three.js calls it for the
  samples on its own only on Quest. Cube, array, 3D and mipmapped targets keep their memory.
- Only the engine says so when it was wrong; a browser shows what its driver left there. A draw, `readPixels` or `blitFramebuffer` that uses a target between the call and the next drawing gets zeros, and the
  `unsupported` list and stderr name it (`WEBGL2_DISCARDED_TARGET_READ`, with its size and format).
- The engine finds places as the targets come; when a frame's order has been the same for 30 frames it computes the smallest
  arrangement and moves to it, so memory is briefly higher then. What nothing used for 120 frames is freed.
- On a Mac and an iPhone, a depth or multisampled target that a pass starts cleared and that is given up right after the pass takes no memory
  at all. Give up the canvas (`null`) first, right after its last draw: giving up another target first ends the canvas's pass,
  and its depth then needs memory. `Engine.WebGL2.TransientTargets` (`true` or `false`, set in the project file like
  `Engine.WebGL2.WholePasses`) chooses for one game.
- `discardedTargets` in `--stats`: how many targets share, `ownBytes` they would take each on its own, `bytes` they take;
  `transient`: how many images have no memory.

## libnode

libnode is the engine's own build of Node.js 26.15.0 (`Engine.LibNode.win-x64` 26.15.0-pc.1, in the SDK feed
`packages/`). It has the same source as `Microsoft.JavaScript.LibNode.win-x64` 26.3.27 (microsoft/v8-jsi, with the
Node.js embedding API) and turns on V8 pointer compression, as Chrome does: JS objects are smaller and three.js runs
faster (about 12k objects at 60 fps instead of 11k in the same scene). As in Chrome, the JS heap of a page is at most
4 GiB. There is no `Temporal`. How it is built: `notices/engine.libnode.win-x64-26.15.0-pc.1/README.md`.

The native shaderc (`Silk.NET.Shaderc.Native` 2.23.0) is not in the SDK. A JS game's restore fetches it from
nuget.org: the game's `NuGet.Config` and the SDK's `NuGet.js.Config` map only that package ID to nuget.org; everything
else comes from the SDK feed. The first build therefore needs the network (later builds use the NuGet cache). Products
contain `libnode.dll` and run when copied elsewhere. Games of other templates never reference them.

## Visible HTML (panels, info text, controls)

The page's HTML is drawn by the engine UI over the canvas, from a CSS subset; text uses the engine UI font
(Yu Gothic UI), or the page's own fonts (`@font-face`, below). A `font-family` that names a Windows or generic font changes nothing.

- The page's own fonts (Windows): `@font-face` in `<style>` with `url()` of a TTF, OTF, WOFF or WOFF2 file of the game (put it under `src`), a `data:` or `blob:`
  URL; `font-weight` (a range for variable fonts), `font-style`, `unicode-range`; `FontFace`, `document.fonts` (`add`, `load`, `ready`, `check`). HTML and
  Canvas 2D use them, with widths and line heights as in Chrome. The nearest weight is taken; bold and slant are simulated when the font has none.
  A font is read when it is first needed, in that frame (11 MB of WOFF2: about 0.2 s): `await document.fonts.load('20px Name')` while loading avoids the pause.
  - Put the page's font first in `font-family`: the list ends at the first name that is a font of Windows or generic. Characters no font of the page has are in the engine's font.
  - Not read: `local()`, `size-adjust`, `ascent-override` and the like, `font-feature-settings`, a style sheet from the network (a Google Fonts link: put the file in the game).
  - macOS and iOS: `JS_FONT_UNSUPPORTED` once, and the engine's font. Check the licence of a font before it goes into a game.
  - Errors: `JS_FETCH_NOT_FOUND ... (a font)`, `JS_FONT_INVALID` (not a font DirectWrite reads), `JS_FONT_SOURCE_UNSUPPORTED`, `JS_FONT_FACE_INVALID`.

- Elements: div, span, p, a, button, `form`, `input` (text fields, range / checkbox / radio / button), `textarea`, select, label, h1–h3, b, small, nav, br, and
  `img` (PNG, JPEG, BMP, GIF; `width` / `height` attributes, `object-fit`, rounded corners; the missing side follows the shape).
- CSS from `<style>`, `<link rel="stylesheet">` and `@import` (files of the game), `style=""` and `element.style`: position static / relative / absolute / fixed / sticky, top / left / right /
  bottom / inset, width / height (min / max), margin, padding, box-sizing, border, border-radius (each corner, `across / down`, %), `filter`, `mask`,
  background-color, `background` in layers of `url()` and gradients (`linear` at any angle, `radial`, `conic`, `repeating-`) with `background-position` / `size`
  (`cover`, `contain`) / `repeat` (`space`, `round`) / `origin`, color, font-size, font-weight, `font`, line-height, letter-spacing,
  display block / inline / inline-block / flex / inline-flex / grid / none, `hidden` (as in a browser: a `display` rule of the page wins over it),
  opacity, visibility, pointer-events, text-align,
  white-space, word-break, overflow-wrap (lines break where Chrome breaks them, Japanese punctuation too; `<wbr>`), vertical-align (texts, pictures, buttons and inline boxes stand on one baseline as in Chrome), flex-direction / grow / shrink / basis, flex-wrap, gap, align-* / justify-* / place-*, order, overflow (clip, with the round corners of the box), z-index,
  accent-color, `box-shadow` (several, spread, `inset`), `text-shadow`, `transform` (with
  `translate` / `rotate` / `scale`, `transform-origin`), `transition`, `animation` with `@keyframes`, `@media` width/height, `var()`. Selectors: tag, #id, .class, [attr], descendant, `>`, `+`, `~`, `::before` / `::after`, `:hover`,
  `:active`, `:focus`, `:focus-visible`, `:focus-within`, `:checked`, `:disabled`, `:not()`, `:is()`, `:where()`, `:has()`, and the structural ones as `querySelector` has them
  (`:empty`, `:root`, `:first-child`, `:last-child`, `:only-child`, `:*-of-type`, `:nth-child()` and the other `:nth-*`).
  Element properties read and write their attributes as in a browser (`title`, `id`, `className`, `hidden`, `lang`,
  `dir`, `tabIndex`, input `type` / `name` / `disabled`, ...).
- Also `float` / `clear`, columns (`column-count`, `column-width`, `column-rule`), `aspect-ratio`, `rem`, `min()` / `max()` / `clamp()`, `fit-content`,
  `padding-block` and the other logical sides, `list-style`, `@media (prefers-reduced-motion)`.
- `<dialog>` (`show()`, `showModal()`, `close()`, `returnValue`, `cancel`, `<form method="dialog">`, `::backdrop`; the page behind takes no input),
  `<details>`, `<progress>`, `<meter>`, `<output>`, `<fieldset>`, lists with their markers, `<ruby>`, and 2D canvases as pictures of the page. Margins, sizes
  and plain buttons look as in Chrome.
- Events the page makes: `dispatchEvent(new CustomEvent(...))`, `KeyboardEvent`, `PointerEvent` ..., also on `window`. `elementFromPoint()`, `scrollHeight` and
  `getBoundingClientRect()` right after a change give the new values. `alert()` and `confirm()` show a Windows message box (none in captures and
  replays, where `confirm()` is false); `prompt()` answers null and is named in the log: use an `<input>` in a `<dialog>`.
- Elements scroll as in Chrome on Windows (`overflow: auto` / `scroll`, and `hidden` from a script): the wheel (Shift: sideways), the bars, a finger, the
  arrow / Page / Home / End / Space keys after a press in the box, `scrollTop` / `scrollLeft`, `scrollTo()` / `scrollBy()` / `scrollIntoView()`, `focus()`,
  `scroll` / `scrollend`, `scroll-behavior`, `scroll-margin` / `padding`, `overscroll-behavior`, `touch-action`, `position: sticky`. A bar takes 15 px
  (`scrollbar-width: thin` 10, `none` 0); style it with `scrollbar-color` or `::-webkit-scrollbar`, `-thumb` (`:hover`, `:active`), `-track`, `-corner`.
  While the pointer is over a box the wheel goes to it, not to the canvas. The page is laid out again only when something in it changed or moves by itself (an animation, a video, a 2D canvas in the page, a text field with
  the focus); scrolling only moves what is there. A layout of 500 rows takes about 35 ms: change long lists rarely, or keep them short.
  Not there: scrolling of the page itself (`JS_UI_SCROLL_UNSUPPORTED`: put it in a box), `scroll-snap`, a sideways wheel or touchpad.
- `display: grid`: `grid-template-columns` / `rows` / `areas` (px, %, `fr`, `auto`, `min-content`, `max-content`, `minmax()`, `fit-content()`, `repeat()`
  with `auto-fill` / `auto-fit`, named lines), `grid-auto-*`, `grid-column` / `row` / `area` with `span`, gaps and alignment, as in a browser. No `subgrid`.
- Gradients that are not along the box are made as a picture of its size: one whose size, position or colours change every frame costs
  more than one that is moved with `transform` or faded with `opacity`.
- `filter` (`blur`, `brightness`, `contrast`, `grayscale`, `sepia`, `saturate`, `hue-rotate`, `invert`, `opacity`, `drop-shadow`) and `mask` (layers of
  `url()` and gradients with size, position, repeat, `composite`, `mode`) work on an element with all in it. Not applied, and named in the log: on the
  game's canvas or an element around it (use a three.js pass), on an inline element (give it `display: inline-block`), `url()` filters.
- A filter or a mask is made on the CPU once and kept: a still one costs nothing more, and neither does moving or fading it with `transform` / `opacity`.
  One that changes every frame costs CPU time by its size: for a 400 x 200 panel (window at 125 %) about 2 ms a frame for colours, 4 for a mask or a
  `blur`, 6 for a `drop-shadow`; a `blur` of the whole 1280 x 720 page about 22 ms, too much for 60 FPS: fade in a still blurred copy with `opacity` instead.
- `<svg>` in the page (also put in with `innerHTML` or `createElementNS`): `path`, `rect`, `circle`, `ellipse`, `line`, `polyline`, `polygon`, `g`,
  `use`, `symbol`, `defs`, nested `svg`, linear and radial gradients, dashes, `viewBox`, `preserveAspectRatio`, `currentColor`, `transform`, and CSS for all
  of them (rules, transitions, `@keyframes`: `stroke-dashoffset`, `fill`, `r`, `transform` ...). Shapes take clicks and `:hover`; `getTotalLength()`,
  `getPointAtLength()` and `getBBox()` are there. `<text>`, `<tspan>`, `<textPath>`,
  `<clipPath>` and `<mask>` work. Not drawn, named in the log: `filter`, `marker`, `textLength`, `pattern`, `image`, `<animate>`.
- `.svg` files work as `<img>`, backgrounds, masks and WebGL textures, drawn at the size they are shown. Give the `<svg>` a `width` and a `height` when it is a
  texture: without them a browser uploads nothing (`JS_SVG_TEXTURE_SIZE`). As in a browser, the page's CSS and fonts do not reach into the file.
- Tables: `<table>` with `caption`, `thead` / `tbody` / `tfoot`, `colspan` / `rowspan`, `border-collapse`, `border-spacing`, `table-layout: fixed`, and the DOM
  (`insertRow()`, `rows`, `cells` ...). Style them with CSS: the old attributes (`border`, `cellpadding` ...) are named in the log.
- `clip-path`: `circle()`, `ellipse()`, `inset()`, `polygon()`, `path()`, `url(#id)`; clicks follow it. `circle()`, `ellipse()` and `inset()` are cheap; other shapes
  are made on the CPU like a mask, so animate them only on small elements.
- `backdrop-filter` (`blur()`, `brightness()`, `saturate()` ...) blurs the game and the HTML under a panel on the GPU: 13 panels, one nearly the whole window,
  cost about 0.7 ms a frame at 1280 x 720 on the PC it was measured on. As in Chrome it shows nothing inside an element with `opacity` below 1 or another `backdrop-filter`: fade the panel
  itself. Not drawn inside a `filter` or a mask (named in the log). Write it without `-webkit-`.
- An `<svg>` is drawn on the CPU at the size it is shown and kept until something in it changes: 60 still icons cost about 2 ms a frame, a 120 px gauge that
  changes every frame about 1 ms, a 600 x 290 one about 6 ms of CPU time. To turn, move or fade a whole `<svg>`, use CSS `transform` / `opacity` on the
  `<svg>` itself: the GPU does it without a new picture.
- `::before` / `::after`: `content` of strings, escapes and `attr()`; `url()` and `counter()` are named in the log. Clicks go to the element.
- Pointer over a panel goes to that element (with `:hover`); elsewhere to the canvas. A press and release on the same
  element fires `click`; button, range drag (`input`, then `change`), checkbox / radio, label → control, and select
  (an engine-drawn option list; `input` + `change`) work. The pressed element takes the focus.
- Text fields (`<input>` of type text, search, password, number, email, tel, url, and `<textarea>`) on Windows: typing, the input method (Japanese
  conversion in the field, the candidates beside the caret, `composition*` events, `isComposing`), selection with keys and mouse, words, undo / redo, copy / cut /
  paste, `maxlength`, `readonly`, `disabled`, `placeholder`, `autofocus`, `selectionStart` / `setSelectionRange()` / `select()`, `beforeinput` / `input` /
  `change`, `::placeholder`, `::selection`, `caret-color`, `outline`, `:focus-visible`. The input method is on only while a text field has the focus,
  so game keys are never taken by it. Ignore game keys while typing: `if (e.target.matches?.('input, textarea')) return;`.
- Forms: Enter and a `<button>` (its type is `submit` unless you write `type="button"`) send `submit`; `required`, `min`, `pattern` ... are checked,
  `FormData(form)`, `reset()`. The page never leaves: handle `submit` in the page (otherwise `JS_FORM_SUBMIT_UNSUPPORTED`). An invalid field takes the
  focus and `JS_FORM_INVALID` is logged; there is no message bubble. Tab moves the focus (with a visible ring; `outline: none` removes it), Enter and Space press buttons.
- Not there: text fields on macOS and iOS (`JS_TEXT_INPUT_UNSUPPORTED` in the log), in C# `Engine.Three` pages, types date / time / color / file, `contenteditable`,
  the resize grip of a `<textarea>` (its scroll bar is thin and not dragged), the I-beam cursor, `navigator.clipboard.readText()`.
- Outside the subset is named once in the log, not dropped silently: `warn: JS_UI_CSS_UNSUPPORTED <property>`
  (e.g. `perspective`, `background-clip`, `filter: url()`), `JS_UI_SELECTOR_UNSUPPORTED` (other
  pseudo-elements and pseudo-classes: the rule is not used), `JS_UI_ELEMENT_UNSUPPORTED` (`controls` of a video).
- `transform` is 2D: `rotateX` / `rotateY` flatten the box as a browser does without `perspective`; `getBoundingClientRect`,
  clicks and `overflow` follow it. `animation` has every easing (also per keyframe), delay, count, direction, fill mode and
  `animation-play-state`, and fires `animationstart` / `iteration` / `end` / `cancel`.
- `element.animate(keyframes, options)` as in browsers: both keyframe forms, offsets, easings, delay, count, direction, fill; `finished`, `onfinish`,
  `play()`, `pause()`, `reverse()`, `finish()`, `cancel()`, `currentTime`, `playbackRate`, `commitStyles()`, `getAnimations()`. It needs no `transition` or
  `@keyframes` in the page. Not there: `composite: 'add'` (named in the log, drawn as replace), scroll timelines; `getAnimations()` lists only these.
- Building lists and menus: `cloneNode`, `<template>` with `.content`, `createDocumentFragment`, `replaceChildren`, `prepend`, `before`, `after`,
  `replaceWith`, `replaceChild`, `firstElementChild`, `nextElementSibling` ... and `dataset`.
- `ResizeObserver` and `IntersectionObserver` run after the frame's `requestAnimationFrame` callbacks and before it is drawn, so a renderer resized (and
  drawn) in the callback shows in that frame; while one observes, the HTML is laid out twice a frame (a HUD of 60 boxes: about 2 ms more on the CPU; `disconnect()` ends it, and the `resize` event costs nothing). `MutationObserver` as in browsers. A canvas whose size the page's CSS gives (`width: 100%`)
  reports it as `clientWidth` / `clientHeight`; the engine still draws the WebGL canvas over the whole window.
- `DOMParser` reads XML, SVG and HTML, so three.js `SVGLoader`, `ColladaLoader`, `KMZLoader`, `3MFLoader`, `AMFLoader` and XML `VTKLoader` files load.
  Not there: `XMLSerializer` (use `outerHTML`), XPath, comments in the tree.
- `transition` moves transforms, lengths, colors, opacity, shadows, font-size and visibility on the `requestAnimationFrame` clock, with
  every easing, delay and reversal as in a browser, and fires `transitionrun` / `start` / `end` / `cancel`. Setting a value,
  reading `offsetWidth` or `getComputedStyle`, then setting another starts from the first, as in a browser. A moving
  `font-size`, image size or blur makes new textures each frame: prefer moving `transform`, `opacity` and colors.
- Silently different: text metrics, letter-spacing not drawn in the text of select / input, no parent/child margin
  collapsing, one stacking context, what a browser paints before the WebGL2 canvas (html / body
  backgrounds) is not drawn, no arrow keys on range / select. `JsGameOptions.HtmlUi = false` draws only the canvas and sends every pointer event to it.

## Browser surface

Resource diagnostics omit credentials, queries and fragments. Game code still receives the original URL.
`texImage2D` and `texSubImage2D` accept a canvas, image, video, ImageBitmap or ImageData with explicit
dimensions. Use UNPACK_SKIP_PIXELS and UNPACK_SKIP_ROWS for a source rectangle. Unsupported sources throw.
The context warns if you request depth or premultipliedAlpha set to false. Both stay enabled.

Supported: HTML parsed into a DOM tree, events with capture/bubble (mouse events and `click` from pointers),
`requestAnimationFrame`, `innerWidth`, `resize`, `focus` / `blur`, `location`, `console`, range/select form values,
WebGL2 (three.js r174's use, multisampled renderbuffers, `blitFramebuffer`, stencil, line loops, multiple render targets).
- `new THREE.WebGLRenderer({antialias: true})` smooths the edges on the canvas, as in a browser: 4 samples per pixel, averaged before the picture is shown or read.
  three.js leaves it off when nothing is said; a raw `getContext('webgl2')` has it on. It costs little where the page draws straight to the canvas (1080p, desktop GPU:
  0.1 to 0.4 ms, and 58 MB of GPU memory), and does nothing for what is drawn into a render target first (`EffectComposer`: give its target `samples: 4`, and leave
  `antialias` off). `blitFramebuffer` into such a canvas is an error in WebGL2 and does nothing. Edge pixels may differ a little from Chrome's.
- Stencil needs `new THREE.WebGLRenderer({stencil: true})` for the canvas or `stencilBuffer: true` on a target, as in a browser.
- Not built in raw WebGL2: queries and transform feedback (the methods are absent). Named once under `unsupported`: a clear of an integer target
  under a partial color mask (it writes every channel). Silently different: `checkFramebufferStatus` does not look at formats that cannot be drawn
  into, and a cube map's mip level counts as given with its first face.
- As in a browser, a texture with a mipmapped filter and missing mip levels draws black, and a program whose fragment shader reads a varying
  that its vertex shader does not write fails to link.
- Multiple render targets: `new THREE.WebGLRenderTarget(w, h, {count: n})` with `layout(location = i) out` in a GLSL3
  `ShaderMaterial`, up to `MAX_DRAW_BUFFERS` / `MAX_COLOR_ATTACHMENTS` (8, or the GPU's limit if lower). Each texture may have
  its own type (RGBA8, half, float); depth, `samples` (each target is resolved), mipmaps, blending, `clear()` and the color mask
  act on every target, as in WebGL2. In raw WebGL2, `drawBuffers` takes `NONE` entries and `readBuffer` picks the attachment
  that `readPixels` and `blitFramebuffer` read.
  - A draw whose fragment shader has no float output for an enabled target is not drawn, as in Chrome (INVALID_OPERATION), and is
    named once on stderr and under `unsupported` in the `--capture` / `--stats` summary: `WEBGL2_DRAW_BUFFER_WITHOUT_OUTPUT`
    (e.g. a `MeshBasicMaterial` drawn into a `count: 2` target) or `WEBGL2_DRAW_BUFFER_OUTPUT_TYPE`.
  - Throws where it is called: `WEBGL2_DRAW_BUFFERS_INVALID` (an entry other than `NONE` or its own `COLOR_ATTACHMENTi`),
    `WEBGL2_DRAW_BUFFERS_LIMIT`, `WEBGL2_COLOR_ATTACHMENT_LIMIT`, `WEBGL2_READ_BUFFER_INVALID`.
  - Not built: a blend state per target
    (`OES_draw_buffers_indexed` is not offered), `gl_FragData` in GLSL ES 1.00, one `blitFramebuffer` into several targets.
- Uniform blocks (`bindBufferBase` / `bindBufferRange`, 24 points), `copyBufferSubData`, `getBufferSubData` (waits for the GPU, except for pixels that
  `readPixels` put into a `PIXEL_PACK_BUFFER` in a frame the GPU has finished: `readRenderTargetPixelsAsync`; RGBA/UNSIGNED_BYTE only)
  and `clearBufferfv/iv/uiv/fi`. three.js's `WebGPURenderer({forceWebGL: true})` and TSL node materials (`three/webgpu`,
  `three/tsl`) run on these; there is no `navigator.gpu`. A block without a buffer of its size is not drawn and is named once:
  `WEBGL2_BLOCK_WITHOUT_BUFFER`. three.js r174's WebGL2 path resolves only the color of a multisampled target, so its
  `depthTexture` stays unwritten (in a browser too): copy the depth with `blitFramebuffer`.
- GPU compute (kernels in TypeScript do this for you, see above): `const cs = gl.getExtension('ENGINE_compute')` (the engine only; in a browser it is `null`, use WebGPU there).
  Create a shader of type `cs.COMPUTE_SHADER` in GLSL ES 3.10 (`#version 310 es`), link it alone in a program, set uniforms as usual, bind
  storage buffers with `gl.bindBufferBase(cs.SHADER_STORAGE_BUFFER, n, buffer)` for `layout(std430, binding = n)` (0..15), and call
  `cs.dispatchCompute(x, y, z)`. The engine orders dispatches and draws: no barrier calls. The same buffer can be a vertex
  attribute, so results need not come back to JavaScript. Another point throws `WEBGL2_BUFFER_BINDING_POINT`.
- Loading: `fetch` (GET of `file:`, `data:` and `blob:` URLs, relative to the page; a missing file rejects with
  `TypeError: Failed to fetch` and `JS_FETCH_NOT_FOUND` on the console; http(s): see Network), `Blob`, `URL.createObjectURL`, `<img>` (PNG, JPEG, BMP, GIF),
  `createImageBitmap` / `ImageBitmap` (from a Blob, `<img>`, 2D canvas or ImageBitmap; `imageOrientation`,
  `premultiplyAlpha`). three.js `TextureLoader`, `ImageBitmapLoader`, `CubeTextureLoader`, `FileLoader` and
  `GLTFLoader` (`.glb`, `.gltf` with outside `.bin` and images) work unchanged. `DRACOLoader`, `KTX2Loader` (Basis
  transcoder) and `MeshoptDecoder` work unchanged too (Draco, `KHR_texture_basisu`, `EXT_meshopt_compression`): their
  wasm decoders are in the SDK's three at `three/examples/jsm/libs/` (wasm builds only; licenses in `libs/LICENSES.md`),
  e.g. `dracoLoader.setDecoderPath('../node_modules/three/examples/jsm/libs/draco/gltf/')` from `src/index.html`.
- Network (every platform), written as in a browser: `fetch` of http(s) (every method, headers, `FormData`, streams, `AbortSignal`),
  `WebSocket` (text, Blob, ArrayBuffer), `XMLHttpRequest` (not synchronous), `EventSource`, `navigator.sendBeacon`; images, fonts, sounds and videos from http(s) too.
  A failed request rejects with `TypeError: Failed to fetch` and `JS_FETCH_NETWORK` with the reason on the console (a `--capture` run then exits with 1, as for every console error).
  Answers arrive between frames: a round trip takes one frame at least. The first frame does not wait for a server. Reload and closing the window end every request and socket.
  - Different from a browser: no origin check, no cookies, the system's proxy settings are not used. `JS_NETWORK_BROWSER` names once per server what the browser build would
    be refused: an answer without `Access-Control-Allow-Origin`, or `http:` / `ws:` from an https page (itch.io is one). A `content-type: application/json` or an own header
    also makes a browser ask first with OPTIONS: the server has to answer that with `Access-Control-Allow-Headers`.
  - Never put a secret key in the game: anyone can read it there. A score sent by a player can be made up; the server has to check what matters.
  - Stop, named: modules and `importScripts` from http(s) (put the file in the game).
  - iPhone, and the Mac's page on JavaScriptCore: the same, with .NET's client instead of Node's. A server in the same Wi-Fi needs `NSLocalNetworkUsageDescription` in the app's
    `Info.plist` (the player is asked once; what was asked before the answer fails). iOS closes the connections of an app in the background: `Room` comes back by itself, a `WebSocket` of
    your own hears `close`. TLS up to 1.2. `close()` without a code reaches the server as 1000. No workers there, so none of theirs.
- Workers: `new Worker(url, {type})` (classic or module; file:, data: or blob: URLs, so loaders' Blob workers work),
  `postMessage` with transfer, `onmessage` / `onerror`, `terminate()`; inside: `self`, `postMessage`, `close()`,
  `importScripts`, `fetch`, `WebSocket`, `WebAssembly`, and `console` (it reaches the page's console). Each worker is a real thread.
  Reload and closing the window stop them; `--stats` counts them under `workers`.
- Compressed textures: `WEBGL_compressed_texture_s3tc` (and `_srgb`), `EXT_texture_compression_bptc`,
  `EXT_texture_compression_rgtc` when the GPU has BC formats (as Chrome on Windows), with `compressedTexImage2D` /
  `compressedTexSubImage2D` (and 3D).
- Canvas 2D: paths (with `arcTo`, `roundRect`, `Path2D`), transforms, fill (nonzero, evenodd), stroke (caps, joins, dashes), `fillRect` / `strokeRect` /
  `clearRect`, clips of any shape, CSS colors, gradients (linear, radial, conic), patterns, shadows, `filter`, all `globalCompositeOperation`s,
  `isPointInPath()`, and text: `font`, `fillText`,
  `strokeText` (with `maxWidth`), `measureText`, `textAlign`, `textBaseline`. Fonts are the page's own (`@font-face`, `FontFace`) and the Windows fonts found by family
  name; the generic families map as Chrome (Japanese) maps them on Windows 11 (sans-serif → Noto Sans JP, serif → Noto
  Serif JP, monospace → MS Gothic, system-ui → Yu Gothic UI). A family Windows lacks uses the sans-serif font and is
  named once: `JS_FONT_FALLBACK <name>`. `drawImage` (2D canvas, `<img>`, ImageBitmap; any transform),
  `getImageData` / `putImageData` / `createImageData`. 2D canvases, `<img>` and ImageBitmaps upload as textures.
- `querySelector(All)`: tag, #id, .class, [attr], descendant, `>`, `+` and `~` combinators, comma lists, `:is()` / `:where()` / `:has()` / `:not()`.
  `element.style.setProperty` / `getPropertyValue` / `removeProperty` keep values (lil-gui works unchanged).
Stops with a named diagnostic: Canvas 2D outside the subset (`drawImage` of the WebGL canvas, `direction: rtl`), `requestPointerLock()` on macOS (`JS_POINTER_LOCK_UNSUPPORTED`),
a second WebGL2 canvas, Web Audio nodes outside the built set,
`SharedWorker` / `ServiceWorker` (absent), http(s) in workers.
Silently different (full list: engine spec `js-backend-browser-surface-v1.md`): the visible HTML above, no
`mouseover` / `mouseenter` family, Canvas 2D antialiasing differs (text edges are thinner than Chrome's hinted glyphs; no
kerning or ligatures), rAF time is the frame start.
Shaders behave as in a browser in two ways a plain Vulkan driver does not (as ANGLE does for WebGL): uninitialized
variables read as zero (three.js relies on it, e.g. the physical material's iridescence fields), and float arithmetic
is not fused into FMA or regrouped (`precise` on every operation), so float hashes such as `fract(p * 233.34)` give the
same value for the same input everywhere (no seams in value noise).
The second rule is left out on Metal (macOS, iOS), where it makes long shaders many times slower. To choose for one game
on every system, set it in the game's project file: `true` lets arithmetic be fused, `false` keeps it as written.

```xml
<ItemGroup><RuntimeHostConfigurationOption Include="Engine.WebGL2.AllowContraction" Value="false" Trim="false" /></ItemGroup>
```

`--stats` reports the rule in use as `unfusedArithmetic`. If noise shows seams on a Mac, try `false` first.

On Metal (macOS, iOS) a render pass is also kept in one piece: uploads of data the pass has not used yet run before it. The
picture is the same. `Engine.WebGL2.WholePasses` (`true` or `false`, set the same way) chooses for one game on every system.

The ECS bridge (`js-ecs`): C# writes three.js column-major matrices for each kind into shared memory; the page's
`EcsBridge` places objects (`define(kind, {parent, create})`) or InstancedMeshes (`{instanced: true, geometry, material}`).
The page may send integer requests back (`ecs.request`); it never changes the world directly.

## Video and audio elements

`<video>`, `<audio>` and `new Audio(src)` play as in a browser, on Windows and in a browser build: `play()`, `pause()`, `currentTime`, `loop`, `muted`,
`volume`, `playbackRate`, `autoplay`, `poster`, `<source>`, the events, `requestVideoFrameCallback`. three.js `VideoTexture` and `createMediaElementSource`
work without changes; a video is also drawn in the page (`object-fit`, round corners, transforms) and by `drawImage` / `createImageBitmap`.

```js
const video = document.createElement('video');
video.src = 'intro.mp4'; video.muted = true; video.loop = true; await video.play();
const map = new THREE.VideoTexture(video); map.colorSpace = THREE.SRGBColorSpace;
```

- Files: use MP4 with H.264 and AAC (every Windows and every browser reads it). WebM (VP8, VP9, AV1) and HEVC need the Windows video extensions, which a
  player may not have: `play()` then rejects and `JS_MEDIA_LOAD_FAILED` says why. Sound files as well: MP3, WAV, OGG Vorbis, M4A.
- The file is read on a thread of its own, three pictures ahead. A 1920x1080 film costs the page thread about 1 ms for each new picture and 8 MB of upload,
  and about 4 ms when it is drawn in the page as HTML; its five pictures stay in memory (40 MB). `removeAttribute('src')` with `load()` lets go of them, as does dropping the element.
- A browser plays sound only after a click or a key; the engine plays at once. For a browser build start films with sound from a click.
- In `--capture` and `--self-test` a film goes by the fixed steps: each run shows the same pictures.
- Not there: macOS and iOS (`JS_MEDIA_UNSUPPORTED`: `play()` rejects, so catch it and go on), the `controls` bar (make buttons with HTML),
  subtitles (`<track>`), `srcObject`, `captureStream()`, DRM. With `playbackRate` the pitch changes too (`JS_MEDIA_PITCH`; a browser keeps it).

## Web Audio (J22)

A page's `AudioContext` plays through the engine: three.js `AudioListener`, `Audio`, `PositionalAudio`, `AudioAnalyser` and
`AudioLoader` work without changes. The graph (gain, buffer source, oscillator with `setPeriodicWave`, panner, stereo panner,
analyser, biquad and IIR filter, delay, convolver, compressor, wave shaper, constant source, splitter, merger) renders on a
C# audio thread, 128 frames at a time, into WASAPI shared mode; `currentTime` counts the frames rendered. Nothing starts until
the page makes an `AudioContext`. `decodeAudioData` reads WAV, MP3 and AAC (M4A/MP4) and OGG Vorbis; Opus and FLAC are
refused with `JS_AUDIO_FORMAT_UNSUPPORTED_OPUS` / `_FLAC`, and other nodes (`AudioWorklet`, `ScriptProcessor`, media streams)
with `JS_AUDIO_UNSUPPORTED_<name>`. The graph carries two channels: a merger input past the second cannot be connected. There is no autoplay rule, and
`HRTF` panning is equal-power.

- Cost of one core per second of sound (one node, 48 kHz stereo): a 4 s reverb about 30 ms, a 4x wave shaper 25 ms, a compressor
  5 ms. Share one reverb between sounds (a send gain for each) instead of one for each sound.
- A long file decodes on the page thread (30 s of OGG: about 50 ms): load it before play starts.
- macOS: the same thread writes an AudioQueue, and AudioToolbox decodes MP3 and AAC (`mode` in the summary is `audioqueue`).
- `ENGINE_JS_AUDIO_PCM=<file.wav>`: what the first context sends to the device, as a float WAV (a reload writes `-gen2` etc.).
- The `--stats` / `--capture` summary has an `audio` block (device, WASAPI writes, frames, allocation on the audio thread).
- `--capture` and `--self-test` render the sound 1/60 s per frame without a device, so the result is the same on every run.

## Physics: cannon-es on SoftStep (J24)

After `removeBody`, the removed side of `endContact` is `undefined` on the next step. Check it before use.
A ray before the first step leaves the choice of tick rate open. Pose queries preserve pending velocity changes.

`import * as CANNON from 'cannon-es'` (or `'engine/physics'`) gives the engine's physics in cannon-es spelling: `World`,
`Body`, `Box`, `Sphere`, `Cylinder` (a prism of `numSegments` sides, 3..32), `ConvexPolyhedron({vertices, faces})` (J24c: 4..64 vertices, faces counter-clockwise seen from outside; checked when made, `SOFT_CONVEX_<problem>`; the body position is the vertex origin, it turns about the solid's centre of mass), `Plane`, `Vec3`, `Quaternion`, `Material`, `ContactMaterial`, rays, `collide` / `beginContact` /
`endContact` / `sleep` / `wakeup` events, `addBody` / `removeBody` at any time, dynamic / static / kinematic bodies,
`collisionFilterGroup` / `collisionFilterMask` and triggers (`isTrigger`, `collisionResponse = false`: events, no push). An import map that points `cannon-es` at a CDN
gets the same module (the engine has no network); one that points at a file of the game loads that file. In a modular js-three game, select it with
`engine modules add physics`. Other JS games enable it by default in `build/js.props` unless the project sets
`<EnginePhysics>false</EnginePhysics>`.

- `world.step()` runs SoftStep (the deterministic float32 solver, [SoftStep](softstep.md)) on the page's thread, with its
  workers (`--physics-threads N`, default half the logical CPUs, 1..8). The page and C# share the body state; nothing is copied
  across per body except the page's own fields.
- Values cross as float32 (`(float)` of the page's double); after a step `body.position` etc. hold float32 values. The same page
  and input give the same `CANNON.engineInfo(world).hash` (after `CANNON.engineProfile(world, true)` it also has `jsMs`: the
  page thread's time in `world.step` by part, ms: flush, tick, read, events, add, interpolate); `--capture` / `--self-test` step once per `fixedStep()` call.
- For static bodies also `Trimesh(vertices, indices)` and `Heightfield(data, {elementSize})`. Joints: `PointToPointConstraint`,
  `HingeConstraint` (with its motor), `DistanceConstraint`, `ConeTwistConstraint` (limits of lean and turn: a shoulder, a hanging sign) and the others the spec lists.
- Several shapes in one body: `body.addShape(shape, offset, orientation)`, as many as you like (a table with legs, a car's body
  and cabin). Each may have its own `material` and `collisionResponse`; `contact.si` / `sj` and a ray's `result.shape` name it.
- Vehicles, written as in the cannon-es examples: `new CANNON.RaycastVehicle({chassisBody})` with `addWheel`, `applyEngineForce`,
  `setSteeringValue`, `setBrake`, `addToWorld(world)`, and for drawing `updateWheelTransform(i)` then
  `wheelInfos[i].worldTransform`; `new CANNON.RigidVehicle({chassisBody})` for wheels that are bodies. With the default axes a
  negative engine force drives towards -x. Set `world.defaultContactMaterial.friction` as you need: the tyres use `frictionSlip` instead.
- Stops with `JS_PHYSICS_UNSUPPORTED_<NAME>` where used: meshes and height fields on moving bodies or as triggers, `Particle`, cones,
  cylinders of more than 32 segments, a plane or a mesh among several shapes of a body, own equations,
  collision filters on shapes (set them on the body),
  linear/angular factors other than all-1 (angular all-0 = `fixedRotation`), `body.sleep()`, a changed fixed time step.
- For a browser build, which runs the npm `cannon-es` 0.20.0: after `new CANNON.Body({mass: 0, shape: new CANNON.Plane()})` and turning its
  `quaternion`, also set `body.aabbNeedsUpdate = true` (or pass `quaternion` in the options); without it rays and the wheels of a `RaycastVehicle`
  miss half of the ground there. `RigidVehicle.setMotorSpeed` stops the wheels there whatever the value: use `setWheelForce`, or
  `vehicle.constraints[i].enableMotor()` and `.setMotorSpeed(speed)`. On flat ground a car drives as on a PC to about 1%; after hits the paths differ.
- Silently different (full list in the spec `js-physics-cannon-v1`): a different solver (trajectories differ from cannon-es),
  sleep by island with one threshold per world, contacts begin/end on a positive normal impulse, rays test every body, the
  broadphase / solver objects do nothing.
- The `--stats` / `--capture` summary has a `physics` block (bodies, ticks, step time, allocation per tick, events, hash).

## NativeAOT

`build-game.ps1 -Runtime NativeAOT` publishes one exe with the JS modules, three.js and libnode.dll beside it.
NodeApi's runtime-code warnings IL3000/IL3002 are not errors for JS games (the host does not marshal game types).

`engine release` stages the JS product, statistics and summary before replacing a delivery.
Keep delivery.json and product/game-product.json together. Choose a fresh destination if the receipts
are missing or belong to a different game.
