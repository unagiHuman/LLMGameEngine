# Render Browser SDK

This SDK binds a statically compiled `IBrowserRenderGame` to a cooked common Render Plan, Scene and Assets. It uses .NET 10.0.401 and the pinned experimental NativeAOT-LLVM compiler. The compiler packages match `compilerHost` in `browser-sdk.json`; Emscripten 3.1.56 is supplied separately.

```powershell
./new-game.ps1 -Path ../MyGame
# Edit MyGame/Game.cs. Keep Update pure; acceptedState owns game state.
./build-game.ps1 -Project ../MyGame -EmsdkRoot <pinned-emsdk-directory> -OutputDirectory ../MyBuild
```

Serve `MyBuild/site/` through HTTPS or localhost with WebGPU enabled. `Rendering/` owns the cooked static payload. Replacing it requires a compatible successful common rendering publication. Dynamic updates can change Camera, existing instance values and author Uniforms, without changing asset identities.

`browser-render.json` defaults to `{ "schemaVersion": 1, "clocks": [] }`. Add only the scalar HistoryClock Uniforms that should receive elapsed time. Other HistoryClock roles keep their authored values.

The browser requests `high-performance` by default. This is a preference; inspect the reported actual adapter before comparing with Windows. For a repeatable paused check open `/?diagnostics&width=1920&height=1080`. The diagnostic controls step the Native game by 1/60 second or measure the current accepted frame with four warmup and twelve GPU timestamp samples. `powerPreference=default` or `powerPreference=low-power` changes the request. Normal play does not display diagnostic controls.

`attachmentBytes=32` or `attachmentBytes=52` limits the requested color-attachment bytes per sample (default 52, capped by the adapter limit). This selects the compatible raster path and lets the same adapter compare both paths. Inspect `requestedDeviceLimits`, `deviceLimits` and the publication's `rasterModes` for the actual selection. `report.preparation` records bounded compilation counts, cache hits and CPU startup stages; compare cold runs with matching adapter, resolution and assets to assess startup time.

The Host prepares a candidate and accepts C# state/clock only after a successful drawing transaction. A failed draw retains the same candidate for retry or explicit discard. Input updates are bounded and ownership is checked.

The Game references three engine IL assemblies. `sources/` is a reference snapshot; it never enters the Compile graph. SDK inventory, binding hashes and profile must match. Build output directories must be new and separate from Game/SDK inputs. Failed stages retain logs.

This profile does not convert arbitrary Console modules or dynamically load assemblies. A successful SDK export establishes package/IL ownership; verify the generated NativeAOT game and its target GPU separately.
