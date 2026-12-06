# Bake mipmapped gravel and rock textures in the game skeleton

On Windows Vulkan HDR Forward, two GLSL Compute passes bake a repeating 1024×1024 height and tone atlas and derive a detail atlas. The material samples it once for gravel and from three world-space projections for rock. The left half is packed Voronoi gravel with sandy gaps. The right half is layered rock with narrow ridges carved into its height and muted lichen tones.

```powershell
# Set $sdk to the pinned SDK and $game, $session and $product to new paths.
$example = Join-Path $sdk 'examples/skeleton-texture-bake'
& "$sdk/new-game.ps1" -Name TextureBake -OutputDirectory $game
Copy-Item -LiteralPath "$example/GameRules.cs","$example/skeleton-render-profile.txt" -Destination $game
Copy-Item -LiteralPath "$example/AuthorShaders" -Destination $game -Recurse
& "$sdk/dev-game.ps1" start -Project $game -SessionDirectory $session -FixedTick 0 -FixedView near
try {
    & "$sdk/dev-game.ps1" update -Project $game -SessionDirectory $session -Views near,far -Capture "$session-views" -CaptureFormat Png -NoReview
} finally {
    & "$sdk/dev-game.ps1" stop -Project $game -SessionDirectory $session
}
# Optional CoreCLR product
& "$sdk/build-game.ps1" -Project $game -OutputDirectory $product
```

- [PostModule](AuthorShaders/PostModule.cs.txt) writes periodic height and tone using a `seed` uniform. A dependent pass reads level zero, estimates the tangent-plane normal and cavity AO from the height, and packs normal XY, AO and tone into RGBA16F. `GlslTarget` builds the detail mip chain with `TextureMipFilter.Linear`. Both passes use `WhenInputsChange` and run on first use or when their inputs change.
- [MaterialModule](AuthorShaders/MaterialModule.cs.txt) binds the same atlas to both named materials. Each half pads its repeating horizontal core with wrapped texels. `textureGrad` uses gradients from before the wrap and bounds the footprint to keep samples inside that padding. For rock, squared normal weights blend the three projections and the blended detail normal is applied in the mesh's tangent plane. The detail AO darkens the base color. The sun's shadow supplies rock-to-ground contact.
- [GameRules](GameRules.cs) sets the camera and the seed. `near` and `far` share seed 2. The `changed` view sets seed 7 to exercise rebaking.

Standard fixed buffers allow up to 512 texels per side. A 1024-wide `GlslTarget` under Standard produces `RENDER_BUFFER_EXTENT`. A Standard material field above 512 reports `MATERIAL_FIELD_EXTENT`. Declare `ISkeletonRenderBudget` on `PostModule` and return a `RenderBudgetPolicy`. The skeleton shares the policy with its scene and calls `UseDeviceBudget` before creating targets. These two RGBA16F targets need about 18.7 MiB for the height base level and the 11 detail levels alone. Include staging, scene resources and other renderer allocations in the estimate. The example declares 512 MiB native and 64 MiB input budgets, subject to device limits.

For CPU-generated gravel, pebbles or rock textures, use `StaticDataTexture` with `TextureMipFilter.Linear` and the same `MaterialField` wiring. Include every construction input and the algorithm version in the key. Use `DataTexture` when the texels are already available.
