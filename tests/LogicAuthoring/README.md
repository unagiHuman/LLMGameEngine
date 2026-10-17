# Logic authoring CPU checks

Run `pwsh -File eng/verify-logic-authoring.ps1 -OutputDirectory <new-directory>` from the repository root on Windows with the pinned SDK. Add `-BuildRendering` to compile the rendering feature wrapper and run the focused [Color feature CPU checks](../RenderColorFeatures/README.md), without running a GPU.

`Program.cs` is also a compiled authoring example: standard and game-owned rules, slot replacement, explicit ordering, transaction rollback, owner/generation checks, snapshot compatibility, and precision-preserving catalog JSON. A failed assertion exits nonzero. Successful runs print their actual assertion count; no fixed count is claimed before execution.

No test framework or new NuGet package is introduced. Existing locks and acceptance budgets remain unchanged. These checks do not establish rendering quality, automatic physics integration, NativeAOT, SDK, browser, performance, or full-release acceptance.

The public API and limitations are documented in `spec/llm-composable-authoring-v1.md`.
