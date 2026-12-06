# Scatter pebbles and rocks on a surface

`SurfaceScatter.Scatter` samples `TerrainHeightfield` or an indexed `ForwardMesh` on the CPU. It selects triangles by their 3D area and samples within them uniformly. Mesh positions are world coordinates and the index winding sets the geometric normal. The terrain overload uses the finest terrain triangles. Use matching surface geometry for the rendered ground.

- Supply `Count` or `DensityPerSquareMetre`. Density is multiplied by the full surface area before rounding down. The optional Boolean `Mask(position, normal)` rejects contact points, for example by looking up a painted texture using world coordinates. It must be deterministic.
- `MinimumDistance` measures the 3D distance between accepted contact points. Increase the attempt budget or lower the spacing or requested count if a restrictive mask leaves fewer rows. Check `Transforms.Length` against `RequestedCount`. The attempt limit bounds work even when every candidate fails.
- The placed mesh has its base centered on its local Y axis at `Object.MinimumY`. Supply its local height and a conservative horizontal footprint radius. Pick a uniform scale range. The helper rotates local up from +Y toward the surface normal by `NormalAlignment`, tilts it by up to `MaximumTiltRadians` in a random direction and spins around the resulting up axis. Embed fractions move the base below the sampled contact plane along the surface normal by that fraction of the scaled mesh height.
- Pass `Transforms.Span` to `RetainedInstanceSet`. Each corresponding footprint gives the original surface position and scaled radius. Bake and retain the results in scene setup. The helper uses an explicit seed and local RNG state for reproducible rendering placement.
- Declare `MaxInstances`, `MaxAttempts` and `MaxSurfaceTriangles` for the CPU call. Input triangles and requested rows that exceed the respective bounds throw `SURFACE_SCATTER_BUDGET` with both counts. A renderer with more than 4,096 instances also requires its own DeviceBudget.

`GameRules.cs` scatters 180 rocks first. A mask rejects pebbles within each rock's footprint plus 12 cm, then minimum spacing separates the 20,000 pebble centers. Two retained sets hold the rocks and pebbles. `GroundColor` bakes the rock footprint falloff into the linear ground vertex colors. Each pebble has its own instance color. The rocks reuse the [baked GLSL texture material](../skeleton-texture-bake/README.md).

`SkeletonPostSettings.AmbientOcclusion` adds half-resolution SSAO to the Windows Vulkan Forward main view. When enabled, it defaults to `DepthReconstruction`. It samples opaque depth after rasterization, including opaque GLSL and ShaderGraph materials, authored vertex displacement, retained instances, vertex colors and instance colors. The estimated geometric normal comes from neighboring depths. Clear depth and depth discontinuities are rejected during the resolve. Transparent surfaces do not contribute depth at their default settings. SSAO modulates the HDR color at its position in the post chain.

Use a single-sampled Forward target. In `DepthReconstruction`, a visible opaque material with depth testing or writing disabled reports `FORWARD_AO_OPAQUE_DEPTH_REQUIRED`. A transparent material that writes depth reports `FORWARD_AO_TRANSPARENT_DEPTH_WRITE`. Set `NormalSource = ForwardAmbientOcclusionNormalSource.SceneGuide` to opt into the scene-guide path used by default by `ForwardAmbientOcclusion.Add` and `RenderAuthoringComposer.AmbientOcclusion`. Scene guides require surface attachments and conflict with lit GLSL materials (`MATERIAL_GLSL_LIT_FORWARD_REQUIRED`). For a comparison without SSAO, remove `PostSettings` and start a fresh development session with the same fixed view.

```powershell
# Use the pinned SDK containing SurfaceScatter and AmbientOcclusion, and new game and session paths.
$sample = Join-Path $sdk 'examples/skeleton-surface-scatter'
$bake = Join-Path $sdk 'examples/skeleton-texture-bake'
& "$sdk/new-game.ps1" -Name SurfaceScatter -OutputDirectory $game
Copy-Item -LiteralPath "$sample/GameRules.cs","$bake/skeleton-render-profile.txt" -Destination $game -Force
Copy-Item -LiteralPath "$bake/AuthorShaders" -Destination $game -Recurse -Force
$post = Join-Path $game 'AuthorShaders/PostModule.cs.txt'
$constructor = '    public PostModule(string identity) { }'
$ao = '    public SkeletonPostSettings PostSettings => new() { AmbientOcclusion = new(Radius: .6f, Strength: .55f, HalfResolution: true) };'
$source = [IO.File]::ReadAllText($post)
[IO.File]::WriteAllText($post, $source.Replace($constructor, "$constructor`n`n$ao"))
try {
    & "$sdk/dev-game.ps1" start -Project $game -SessionDirectory $session -FixedTick 0 -FixedView near
    & "$sdk/dev-game.ps1" update -Project $game -SessionDirectory $session -View near -Capture "$session-near.png" -CaptureFormat Png -NoReview
} finally {
    & "$sdk/dev-game.ps1" stop -Project $game -SessionDirectory $session
}
```
