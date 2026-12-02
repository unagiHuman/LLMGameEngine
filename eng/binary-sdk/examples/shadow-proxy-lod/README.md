# Choose meshes for the main camera, reflection and two shadow maps

Generate a `game-skeleton` with `new-game.ps1`, copy both files from this directory to the game root and run `build-game.ps1` followed by `run-game.ps1`. The main camera draws the body and top. The mirror samples a view containing smaller proxy blocks. Each cascade draws one dedicated caster.

Color masks come from `RenderViews.WithMainLayers` and `RenderView2D.Layers`. Entries target a specific object ID. An unlisted instance uses bit 1. An entry with mask 0 stays out of every color camera. Use `RenderViews.ForMainLayers` to select the main view when there are no additional cameras.

Each shadow map has its own mask. Set `castShadow` on the proxy and use `WithInstanceLayers` and `RenderShadowCascade.Layers` to select it. To reuse a far map, set `Update = Manual` and keep its projection stable, then advance its revision when the projection or casters need to change.

For vegetation, assign the visible tree's named material to its caster, even if the caster uses a lower-detail mesh. Emit `discard` in `CompileLitMaterial` or return opacity with `BuildAlphaToCoverageSurface`. The latter uses a binary 0.5 cutoff in the depth pass. The [scene-lights example](../skeleton-scene-lights/README.md) uses one GLSL cutout material for color and shadow.

New binary skeletons use `CoverageProjectedMip` in `skeleton-shadow-depth.txt`. The Cook tool keeps the position deformation and the values needed for coverage in the depth products. Use `Coverage` to hold authored sampling rules, for example when checking whether a change comes from mip selection. A top-level `textureLod(mask, uv, 0.0).a` on a bound 2D image with mips receives a light-projected sample in `CoverageProjectedMip`. Verify atlas padding and coverage across levels. The image's `TextureSampler.Anisotropy` also applies.

For compatible casters in Windows Vulkan Forward GPU1, Coverage enables compaction of surviving ranges after the shadow layer and projection tests. Use `WithShadowInstanceMerging(false)` on the built `RenderSceneFrame` to compare the original draw ranges. If vertex and index reads dominate, measure `WithDeviceLocalShadowGeometry()` separately. Use `ENGINE_GPU_PROFILE_SHADOW_STATISTICS=1` with `ENGINE_GPU_PROFILE_DIRECTORY` to see the per-map vertex and fragment counts. See the [performance guide](../../docs/render-performance.md#shadow-pipeline-statistics).

Set `ENGINE_GPU_PROFILE_DIRECTORY` and `ENGINE_GPU_PROFILE_SCENE=1` with `ENGINE_GPU_PROFILE_VIEWS=1` to time each map. Use `ENGINE_GPU_PROFILE_SHADOW_DRAWS=1` in a separate profiling run to break down the map by material and mesh. A reused map has no draw time for that frame.

Find this example with `find-api.ps1 -ThreeJs 'camera.layers'` or `find-api.ps1 -Query 'shadow proxy LOD'`. Use the Windows HDR Forward GPU1 profile. A zero main-camera mask produces `RENDER_VIEW_MAIN_LAYERS`. A layer entry for an object absent from the scene produces `RENDER_VIEW_INSTANCE`.
