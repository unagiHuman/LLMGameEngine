# JS backend (three.js pages on the engine)

A JS game is an HTML page and its module script, as in a browser. three.js runs unmodified in Node (libnode) on the
game thread; its WebGL2 calls run on the engine's Vulkan device and draw the window. Two templates:

| Template | What it is |
| --- | --- |
| `js-three` | `src/index.html` + `src/index.js`. `Program.cs` only calls `JsGame.Run`. |
| `js-ecs` | C# `EcsWorld` is the game state (fixed 60 Hz ticks); the page draws it through `js/engine/ecs.js`. |

```powershell
& "$sdk/new-game.ps1" -Template js-three -Name MyGame -OutputDirectory C:\games\my-game
& "$sdk/dev-game.ps1" start -Project C:\games\my-game     # window; saving src/*.js or *.html reloads the page
& "$sdk/dev-game.ps1" iterate -Capture shot.png -Project C:\games\my-game
& "$sdk/check-game.ps1" -Project C:\games\my-game -Gpu    # build, --self-test, --capture
& "$sdk/build-game.ps1" -Project C:\games\my-game -Runtime NativeAOT
```

## C# entry: `Engine.Js.Game.JsGame.Run(args, JsGameOptions)`

- `JsGameOptions`: `Title`, `Html` (default `src/index.html`), `Width`/`Height` (initial client size), `Setup` (before
  each page load: `ctx.SetGlobal`, `ctx.ExposeEcs(bridge)`), `Tick` (fixed steps, `TicksPerSecond`), `BeforeFrame(ctx, alpha)`.
- Product command line: none (play) · `--capture out.png [--frames N] [--size WxH]` (hidden window, fixed time steps
  t = frame × 1000/60, writes out.png and out.png.json) · `--self-test [--frames 120]` (fails on a load error, an
  uncaught exception, `console.error` or no draw; prints `JS_GAME_SELF_TEST PASS`) · `--stats out.json [--seconds 10]` ·
  `--present-path rendererdevice|dxgiflip`.
- The window's client size is the engine output (`WindowOutputSize.FollowClient`); `innerWidth`/`innerHeight` are the
  client size in CSS pixels and `devicePixelRatio` is the window's DPI / 96. The default present path is
  `RendererDevice`: `SeparateDevice` cannot follow the window and stops with `GPU_PRESENT_OUTPUT_RESIZE_UNSUPPORTED`.
- Input: keys, pointer and wheel go to the page as DOM events (`keydown`, `pointerdown/move/up`, `wheel`). Esc does not close the window.

## Development reload

`dev-game.ps1 start` builds the CoreCLR product once and runs it with `--dev`. Each save under `src/` is copied into the
product's `src/` and the page loads again in a new Node runtime beside the running one; the engine, window and device
stay. On success the new page replaces the old one (GL objects and state of the old page are dropped). A syntax error or
an exception while loading keeps the old page drawing and prints `JS_GAME_RELOAD_FAILED` with the file and line
(`dev-game.ps1 status` / `iterate` show it too). Page state is not carried over: the new page starts from its module code.
C# changes need `dev-game.ps1 update` (rebuild and restart). Typical save-to-picture time for the template: about 0.25 s.

## three.js

The SDK carries three.js r174 (`js/three/r174`, MIT, with its LICENSE and SHA256SUMS). A product gets it as
`node_modules/three` unless the game folder has its own `node_modules/three/package.json`; then the game's whole
`node_modules` is copied and used (Node's resolver, `three/addons/*` included). Only r174 is checked; other versions
may work but are unconfirmed. The product prints `[engine] three.js r<REVISION> (<version>) from <path>` at start.
Only `<script type="module" src>` runs; import maps, inline modules and classic scripts stop with
`JS_GAME_IMPORTMAP` / `JS_GAME_INLINE_MODULE` / `JS_GAME_CLASSIC_SCRIPT`.

## libnode

libnode (`Microsoft.JavaScript.LibNode.win-x64` 26.3.27, about 41 MB) and the native shaderc
(`Silk.NET.Shaderc.Native` 2.23.0) are not in the SDK. A JS game's restore fetches them from nuget.org: the game's
`NuGet.Config` and the SDK's `NuGet.js.Config` map only those two package IDs to nuget.org; everything else comes from
the SDK feed. The first build therefore needs the network (later builds use the NuGet cache). Products contain
`libnode.dll` and run when copied elsewhere. Games of other templates never reference them.

## Browser surface

Supported: HTML parsed into a DOM tree (no layout), events with capture/bubble, `requestAnimationFrame`, `innerWidth`,
`resize`, `location`, `console`, range/select form values, a Canvas 2D subset (paths, fill, stroke, text is not
drawn), 2D canvases as textures, WebGL2 (three.js r174's use, multisampled renderbuffers, blit resolve).
Stops with a named diagnostic: Canvas 2D outside the subset, `getComputedStyle`, compound selectors, a second WebGL2
canvas, image sources other than 2D canvases (no image/model loading yet), other `blitFramebuffer` forms.
Silently different (full list: engine spec `js-backend-browser-surface-v1.md`): HTML/CSS is not drawn (panels are
invisible), `:hover` is false and pointer events always go to the canvas, no default actions (button keys, Tab, scroll,
select lists, range drag), no mouse/click events synthesized from pointers, Canvas 2D antialiasing differs, rAF time
is the frame start.

The ECS bridge (`js-ecs`): C# writes three.js column-major matrices for each kind into shared memory; the page's
`EcsBridge` places objects (`define(kind, {parent, create})`) or InstancedMeshes (`{instanced: true, geometry, material}`).
The page may send integer requests back (`ecs.request`); it never changes the world directly.

## NativeAOT

`build-game.ps1 -Runtime NativeAOT` publishes one exe with the JS modules, three.js and libnode.dll beside it.
NodeApi's runtime-code warnings IL3000/IL3002 are not errors for JS games (the host does not marshal game types).
