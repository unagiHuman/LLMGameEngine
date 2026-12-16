# Skeleton render budget

A windowed `game-skeleton` example. It declares one `RenderBudgetPolicy` and draws a terrain mesh with 90,601 vertices and 540,000 indices. That mesh is above the Standard limit of 65,536 vertices and 196,608 indices, and a named material reads a data texture.

```powershell
# $sdk is the absolute path of the pinned SDK. Choose a new game directory beside it.
$game = Join-Path (Split-Path $sdk) 'BudgetTerrain'
& "$sdk/new-game.ps1" -Name BudgetTerrain -OutputDirectory $game
$example = Join-Path $sdk 'examples/skeleton-render-budget'
Copy-Item -LiteralPath "$example/GameRules.cs" -Destination "$game/GameRules.cs"
Copy-Item -LiteralPath "$example/AuthorShaders" -Destination $game -Recurse

# Build, then check the first frame. Without -Gpu, the GPU part of the check is reported as skipped.
& "$sdk/check-game.ps1" -Project $game -Gpu
```

| Where | What it does |
| --- | --- |
| [PostModule](AuthorShaders/PostModule.cs.txt) | Implements `ISkeletonRenderBudget`. `RenderBudget` is the only declaration. The skeleton uses it for `SceneDraw.Builder` (`new RenderSceneBuilder(policy)`), for the author pipeline (`ColorPipelineBuilder.UseDeviceBudget` before any declaration) and as `SceneDraw.RenderBudget`. `ConfigureTargets` declares a 4×1 `DataTexture` of height bands and binds it to the `terrain` program. |
| [MaterialModule](AuthorShaders/MaterialModule.cs.txt) | Declares the `terrain` program, which colors the surface by world height from the band texture. |
| [GameRules.Describe](GameRules.cs) | Adds the large mesh to `draw.Builder`. No code here chooses a budget. |

Pass `draw.RenderBudget` to `new UiCanvas(width, height, draw.RenderBudget)` or `new UiDocument(draw.RenderBudget)` to validate image bytes while drawing and allow more than 512 quads.

Without the declaration, the same `GameRules` is rejected with `MESH_SHAPE`. A scene that builds its own `new RenderSceneBuilder(policy)` while the pipeline has no budget is rejected with `SCENE_DEVICE_BUDGET_PIPELINE_REQUIRED`.

The renderer checks the policy against the actual device. Use `find-api -Code <code>` for any rejection.

`check-game.ps1` builds the product and runs `--first-frame`. That renders the first presented frame (tick 0, 1280×720, with the HUD) through the CPU checks the renderer applies before GPU work. With `-Gpu`, the same frame also goes through an offscreen renderer. A skeleton without author shaders draws it at 1280×720 with the HUD. An author pipeline allows at most 512 pixels per axis offscreen, so it draws the scene at 512×288 without the UI overlay; check-game reports that as `FirstFrameGpuUi SKIPPED`.
