# js-compute: GPU compute in a three.js page

`src/sparks.compute.ts` is ordinary TypeScript; each exported function becomes a GPU kernel. Nothing to install and no
conversion step to run: `dev-game.ps1` and `build-game.ps1` convert it.

```powershell
& "$sdk/new-game.ps1" -Template js-three -Name Sparks -OutputDirectory C:\games\Sparks
Copy-Item "$sdk/examples/js-compute/src/*" C:\games\Sparks\src -Force
& "$sdk/dev-game.ps1" start -Project C:\games\Sparks          # save sparks.compute.ts: the page reloads with the new kernels
& "$sdk/build-game.ps1" -Project C:\games\Sparks -Runtime NativeAOT
& "$sdk/publish-js-web.ps1" -Project C:\games\Sparks -OutputDirectory C:\games\Sparks-web   # a folder for a browser (WebGPU)
```

The language, its rules and the page's side: `tools/compute/README.md`.
