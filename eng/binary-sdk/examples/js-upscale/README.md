# js-upscale: fewer pixels, the same size of picture

`src/index.js` draws a three.js scene with 0.67 of the width and height and lets the engine make the full picture from the
frames before (AMD FSR 2.2.1), in place of antialiasing. `picture.js` is the whole of it: copy it into a game and call
`picture.render(scene, camera, seconds)` instead of `renderer.render(scene, camera)`.

```powershell
& "$sdk/new-game.ps1" -Template js-three -Name Upscaling -OutputDirectory C:\games\Upscaling
Copy-Item "$sdk/examples/js-upscale/src/*" C:\games\Upscaling\src -Force
& "$sdk/build-game.ps1" -Project C:\games\Upscaling -Runtime NativeAOT
```

It pays where the pixels are the cost: heavy materials, a large window. Measure with `--stats` (`gpuFrameMs`): a light scene
gets slower. Windows only; elsewhere `picture.js` draws at full size with antialiasing. How it works and what it does not see:
`docs/js-backend.md`, "Motion and upscaling".
