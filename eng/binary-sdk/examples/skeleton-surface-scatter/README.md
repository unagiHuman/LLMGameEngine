# Scatter pebbles and rocks on a surface

`SurfaceScatter.Scatter` samples `TerrainHeightfield` or an indexed `ForwardMesh` on the CPU. It selects triangles by their 3D area and samples within them uniformly. Mesh positions are world coordinates and the index winding sets the geometric normal. The terrain overload uses the finest terrain triangles. Use matching surface geometry for the rendered ground.

- Supply `Count` or `DensityPerSquareMetre`. Density is multiplied by the full surface area before rounding down. The optional Boolean `Mask(position, normal)` rejects contact points, for example by looking up a painted texture using world coordinates. It must be deterministic.
- `MinimumDistance` measures the 3D distance between accepted contact points. Increase the attempt budget or lower the spacing or requested count if a restrictive mask leaves fewer rows. Check `Transforms.Length` against `RequestedCount`. The attempt limit bounds work even when every candidate fails.
- The placed mesh has its base centered on its local Y axis at `Object.MinimumY`. Supply its local height and a conservative horizontal footprint radius. Pick a uniform scale range. The helper rotates local up from +Y toward the surface normal by `NormalAlignment`, tilts it by up to `MaximumTiltRadians` in a random direction and spins around the resulting up axis. Embed fractions move the base below the sampled contact plane along the surface normal by that fraction of the scaled mesh height.
- Pass `Transforms.Span` to `RetainedInstanceSet`. Each corresponding footprint gives the original surface position and scaled radius. Bake and retain the results in scene setup. The helper uses an explicit seed and local RNG state for reproducible rendering placement.
- Declare `MaxInstances`, `MaxAttempts` and `MaxSurfaceTriangles` for the CPU call. Input triangles and requested rows that exceed the respective bounds throw `SURFACE_SCATTER_BUDGET` with both counts. A renderer with more than 4,096 instances also requires its own DeviceBudget.

`GameRules.cs` scatters 180 rocks first. A mask rejects pebbles within each rock's footprint plus 12 cm, then minimum spacing separates the 20,000 pebble centers. `GroundTint` bakes the rock footprint falloff at the ground vertices. The vertex UV selects a base color from a grayscale ramp so the baked tint can render with the Forward depth and normal inputs for SSAO. The scene keeps individual instance rows in retained scene setup and uses three opaque materials for pebble color variation. The camera supplies the directional light and shadow.

`SkeletonPostSettings.AmbientOcclusion` adds half-resolution SSAO to the Windows Forward scene. A strength of `.55f` limits the extra darkening where the scene already has baked ambient occlusion. Remove the `PostSettings` line and update the same development session to compare contact shadows with SSAO disabled.

```powershell
# Use the pinned SDK containing SurfaceScatter and AmbientOcclusion, and new game and session paths.
$sample = Join-Path $sdk 'examples/skeleton-surface-scatter'
& "$sdk/new-game.ps1" -Name SurfaceScatter -OutputDirectory $game
Copy-Item -LiteralPath "$sample/GameRules.cs" -Destination $game
Copy-Item -LiteralPath "$sample/AuthorShaders" -Destination $game -Recurse -Force
try {
    & "$sdk/dev-game.ps1" start -Project $game -SessionDirectory $session -FixedTick 0 -FixedView near
    & "$sdk/dev-game.ps1" update -Project $game -SessionDirectory $session -View near -Capture "$session-near.png" -CaptureFormat Png -NoReview
} finally {
    & "$sdk/dev-game.ps1" stop -Project $game -SessionDirectory $session
}
```
