# Bake mipmapped gravel and rock textures in the game skeleton

On Windows Vulkan HDR Forward, two GLSL Compute passes bake a repeating 1024×1024 height field and derive a detail field. The material samples that field once for gravel and from three world-space projections for rock. Both use implicit mip selection.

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

- [PostModule](AuthorShaders/PostModule.cs.txt) writes the periodic height using a `seed` uniform. A dependent pass reads level zero with repeat addressing, estimates the tangent-plane normal and cavity AO, and packs normal XY, AO and height into RGBA16F. `GlslTarget` builds the detail mip chain with `TextureMipFilter.Linear`. Both passes use `WhenInputsChange`. The renderer runs them on the first use and when the seed or the upstream output changes.
- [MaterialModule](AuthorShaders/MaterialModule.cs.txt) binds the same field to both named materials. Repeat addressing preserves the tile boundary. For rock, squared normal weights blend the three projections and the blended detail normal is applied in the mesh's tangent plane. The detail AO darkens the base color. The sun's shadow supplies rock-to-ground contact.
- [GameRules](GameRules.cs) sets the camera and the seed. `near` and `far` share seed 2. The `changed` view sets seed 7 to exercise rebaking.

Standard fixed buffers allow up to 512 texels per side. A 1024-wide `GlslTarget` under Standard produces `RENDER_BUFFER_EXTENT`. A Standard material field above 512 reports `MATERIAL_FIELD_EXTENT`. Declare `ISkeletonRenderBudget` on `PostModule` and return a `RenderBudgetPolicy`. The skeleton shares the policy with its scene and calls `UseDeviceBudget` before creating targets. These two RGBA16F targets need about 18.7 MiB for the height base level and the 11 detail levels alone. Include staging, scene resources and other renderer allocations in the estimate. The example declares 512 MiB native and 64 MiB input budgets, subject to device limits.

For CPU-generated gravel, pebbles or rock textures, use `StaticDataTexture` with `TextureMipFilter.Linear` and the same `MaterialField` wiring. Include every construction input and the algorithm version in the key. Use `DataTexture` when the texels are already available.
