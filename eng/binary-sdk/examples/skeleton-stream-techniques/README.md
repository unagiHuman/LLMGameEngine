# Skeleton stream techniques

This Windows Vulkan GPU1 example combines two planar reflections, flow-map water, history-based foam advection, triplanar terrain, caustics and depth-based light shafts in the standard game skeleton.

See [the texture bake example](../skeleton-texture-bake/README.md) for a mipmapped 1024² gravel and rock field.

Generate a game using the SDK that contains this example. Set `$game` to a short new directory and `$sdk` to the published SDK directory.

```powershell
$example = Join-Path $sdk 'examples/skeleton-stream-techniques'
& "$sdk/new-game.ps1" -Template game-skeleton -Name TechniqueComboC2 -OutputDirectory $game
Copy-Item -LiteralPath "$example/GameRules.cs","$example/skeleton-render-profile.txt" -Destination $game
Copy-Item -LiteralPath "$example/AuthorShaders" -Destination $game -Recurse
& "$sdk/dev-game.ps1" start -Project $game -SessionDirectory "$game-dev" -FixedTick 0
& "$sdk/dev-game.ps1" update -Project $game -SessionDirectory "$game-dev" -Views '1..9' -Capture "$game-views"
& "$sdk/dev-game.ps1" stop -Project $game -SessionDirectory "$game-dev"
& "$sdk/build-game.ps1" -Project $game
& "$sdk/release-game.ps1" -Project $game -Declaration "$example/distribution.json"
```

Use the CoreCLR or NativeAOT product directory printed by its wrapper to run `TechniqueComboC2.exe`. The product supports `--capture-views <new-directory> '1..9' <sdk-shaders> <new-run-directory>`. The `near` view shows refraction at the lip. `move1,move2,move3,move4` moves the camera in short steps.

The release declaration includes the fixed HDR local-shadow shader for the standard materials on the tree trunks. `release-game.ps1` checks its hash against the pinned SDK before copying it to the product.

| Technique | Where to look |
| --- | --- |
| T1 Planar reflection, refraction and absorption | `GameRules.Describe` declares two 806×454 offscreen HDR views, keeps each water surface and the other translucent draws out of both views via layers and supplies the reflection projection columns. `MaterialModule.Water` binds the reflection as a named color sampler and reads the main view's `opaqueColor` and `opaqueViewDepth`. GLSL computes the sun glint. [Rules](GameRules.cs) [Material module](AuthorShaders/MaterialModule.cs.txt) |
| T2 Flow map and foam advection | `PostModule` builds a vector `DataTexture` and a 256×96 `GlslTarget`. Compute samples upstream in the previous numeric history and adds froth below the ledge. The water reads density, velocity and the clock from the same field. The foam and caustics clocks use `HistoryClock`, and foam history advances once per rendered frame. [Post module](AuthorShaders/PostModule.cs.txt) |
| T5 Triplanar projection and wet terrain | `MaterialModule.Terrain` blends world-space projections using normal weights. The banks and bed share a repeating numeric texture with mipmaps. Position controls wet color and roughness. [Triplanar terrain](#triplanar-terrain) [Material module](AuthorShaders/MaterialModule.cs.txt) |
| T3 Caustics | `PostModule` writes a periodic 128×128 numeric target on the GPU. The terrain samples it with a repeating material field and attenuates the result by water depth. [Post module](AuthorShaders/PostModule.cs.txt) |
| T4 Light shafts | `PostModule.BuildShader` uses opaque view depth and reconstructed world position for procedural light bands and haze. A shadow-map ray march requires its own shadow input. [Post module](AuthorShaders/PostModule.cs.txt) |
| T6 Cutout leaves, wind and shadows | The lit material shares its UV cutout with the shadow caster. The scene sun owns one directional shadow map and the tick clock moves the leaf cards. [Rules](GameRules.cs) [Material module](AuthorShaders/MaterialModule.cs.txt) |
| T7 Retained geometry | The bed, banks and water use `AddRetainedMesh`. Individual rock instances share the rock mesh. Explicit instance batches and attribute streams are separate from the additional-view route. [Rules](GameRules.cs) |
| T8 HDR, FXAA, bloom and tone mapping | The authored chain feeds HDR color through bloom, then the depth post and ACES Filmic. FXAA runs at the default output setting. [Post module](AuthorShaders/PostModule.cs.txt) |
| T9 Multiple views and ticks | `CaptureView` selects nine camera angles and the four movement views. The standard host owns batch capture and ticks. [Rules](GameRules.cs) |
| T10 Directional cascades | The skeleton uses one named directional shadow. The separate Composer example demonstrates the cascaded routes and their fitted projections. [Moving outdoor sun](../moving-outdoor-sun/README.md) |
| T11 Particles | CPU tick-based droplets, mist and drifting specks share one batched mesh built with `ForwardGeometry.Sprite`. The translucent fragment softens intersections using opaque depth. [Rules](GameRules.cs) [Material module](AuthorShaders/MaterialModule.cs.txt) |
| T12 Forward foliage LOD crossfade | A camera-distance fade chooses complementary UV dither thresholds for the near crossed cards and far cards. `CompileLitMaterial` uses the same discard predicate in the shadow pass. The example uses binary dither with FXAA. [Rules](GameRules.cs) [Material module](AuthorShaders/MaterialModule.cs.txt) |

The `reload-proof` capture frames a static rock for the shader replacement check. The other views include the live foam history and spray.

Use `find-api.ps1 -ThreeJs Reflector`, `-ThreeJs Water2`, `-ThreeJs GPUComputationRenderer`, `-ThreeJs Triplanar` and `-ThreeJs 'God rays'` for the API mappings. The C1 queries `planar reflection`, `foam advection`, `caustics`, `flow map`, `wet rocks`, `triplanar`, `biplanar`, `god rays` and `volumetric light` lead to this example.

## Triplanar terrain

The terrain uses `triplanarNoTile` by default. It reads three samples per active projection, for three, six or nine per pixel. A normalized axis weight of 1% or less skips that projection. Set `LLMGE_STREAM_FAST_TRIPLANAR` to `0` in `AuthorShaders/MaterialModule.cs.txt` and rebuild to compare the nine-sample blend. [GLSL sampling details](../../docs/glsl-noise-library.md)

For per-draw GPU timing in the Windows GPU1 host, set `ENGINE_GPU_PROFILE_DIRECTORY` to a new output directory, plus `ENGINE_GPU_PROFILE_VIEWS=1` and `ENGINE_GPU_PROFILE_DRAWS=1`. Capture `move1,move2,move3,move4` at 1920×1080 with `--capture-ticks 24,48,72,96 --gpu1 --present fifo`. In the producer profile, sum the `main-draw/ground/…` timestamps per frame and compare the medians after the first 32 frames. Additional views (for example the planar reflections) record their draws as `view-draw/{view id}/{material}/…`, and their totals as `view-offscreen-{view id}`; sum them per material to see what a reflection costs. Record the GPU clocks and keep the same capture settings. Use views `near,5` at tick 0 to compare the visible change.

With `--gpu1 --present immediate`, the renderer can validate the next frame, prepare visibility and raster variants, and record camera uniform uploads in a free command slot while the GPU draws the previous frame. The renderer submits after the previous draw fence. GPU profile records and `ForwardRenderer.InspectSharedFramePreparation()` report `earlyPreparationSkip` when recording must wait, for example `cube-capture` or `forward-taa`. The development session's `stats` command measures synchronous draws.

## Sun shadow cascades

In `GameRules.Describe`, after setting the camera, declare a named sun.

```csharp
draw.DirectionalLight("sun", Sun, new(1, .89f, .72f),
    ForwardLightShadow.DirectionalCascades([4f, 9f, 18f]), intensity: 3);
```

The increasing split endpoints are positive main-camera view depths in world units.
Reflection views reuse the main camera's projection slices and blend by that camera's
view depth. The default near depth is 0.1 world units. The 1,024 texel map size keeps
the memory cost per slice bounded, and the 10-unit caster padding includes nearby
off-screen casters. Ten percent of the shorter neighboring slice blends each boundary.
Interpolated comparisons and a one-texel radius smooth edges. Set `filter` to
`RenderShadowFilter.Nearest` or `pcfRadius` to zero to inspect comparisons with fewer taps.
The default 0.001 device-depth bias offsets receivers toward the light.
The existing single-map `ForwardLightShadow.Directional` remains available.

### Shadowed post effects

Read the same named sun from the post pass. A single fixed map and multiple
cascades use the same post binding and shader.

```csharp
// In BuildShader. Use a world-position expression reconstructed from camera depth.
var sun = graph.ShadowCascades2D("sunDepth", RenderShadowFilter.Interpolated);
var visibility = graph.ShadowVisibility(sun, worldPosition);
```

In ConfigurePost, return `new SkeletonPostPass(input, Samples: new Dictionary<string,
ColorSampleBinding> { ["sunDepth"] = ColorSampleBinding.ForwardDirectionalShadow("sun") })`.
The renderer borrows the scene's depth layers and passes the current projections,
split planes and blend widths to the post shader. The filter on the binding must
match the shader resource's filter. This route supports Windows HDR Forward color
post passes.

For a surface-to-surface comparison in GLSL, sample `shadowVisibility(sunDepth, vWorldPosition)`
where `vSurfaceValid` is true. Cascade selection uses the main camera's view depth.
Points marched along a ray for fog or light shafts can lie in a different cascade
and see different occluders from the visible surface. Compare the visibility factor at
the same world point before applying lighting, fog, and tone mapping.

### Batches in reflection views

Use `AddInstances` with transforms for repeated meshes shared by the main and
additional views. Per-instance colors and named instance attributes in additional
views still require a separate attribute binding for each view.
