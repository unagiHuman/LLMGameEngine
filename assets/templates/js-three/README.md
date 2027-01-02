# js-three

**First read [AGENTS.md](AGENTS.md):** TypeScript and three.js for everything, fast from the start, C# only as the last resort.

For lighting, reflections, worn materials, DOF and shadows, start with **Improve the look** at the top of
`docs/js-backend.md` in the SDK named by `sdk-path.txt`.

A three.js page on the engine. Edit `src/index.html` and `src/index.js` as for a browser: `import * as THREE from 'three'`
and `three/addons/...` resolve from `node_modules` (the SDK's three.js r174 unless this folder has its own
`node_modules/three`). `Program.cs` only starts the engine. Physics: `import * as CANNON from 'cannon-es'` gives the engine's
SoftStep physics in cannon-es spelling (no package needed; `docs/js-backend.md`). GPU compute: functions in
`src/<name>.compute.ts`, converted by the build and the development session (`tools/compute/README.md` of the SDK).

```powershell
& "$sdk/dev-game.ps1" start                      # build once, open the window; saving src/*.js or *.html reloads the page
& "$sdk/dev-game.ps1" iterate -Capture shot.png  # the picture now, and whether the last reload failed
& "$sdk/dev-game.ps1" stop
& "$sdk/check-game.ps1" -Gpu                     # build, self-test (120 frames), capture
& "$sdk/build-game.ps1" -Runtime NativeAOT       # product: exe + js/ + node_modules/three + libnode.dll
```

The product also takes `--capture out.png [--frames N] [--size WxH]`, `--self-test` and `--stats out.json [--seconds S]`.
A character that walks, runs and jumps on your level: `examples/js-character` of the SDK (plain three.js, copy it).
Thousands of trees, rocks or plants: `import {InstancedLod} from '../js/engine/instances.js'` draws only what the camera sees,
each with the detail its size on the screen needs (the choice runs in C#; usage at the top of that file).
Supported browser features, what stops with a named diagnostic and what differs silently: the SDK's `docs/js-backend.md`.
