# Render Color feature CPU checks

Run `pwsh -File eng/verify-logic-authoring.ps1 -OutputDirectory <new-directory> -BuildRendering` on Windows with the pinned SDK. This builds the rendering assembly and executes this Console test through the real public `RenderAuthoringJob` / `RenderColorFeatureStack` / Graph compilation path, using declared device facts. It does not create or query a GPU.

The checks cover generated IDs at lengths 47/48/49 and the maximum 24-character slot/local names, the one-/two-digit slot-length prefix, unchanged valid legacy IDs, deterministic repeated composition, distinct long names and ambiguous concatenations in one graph, logical inspection, and rejected invalid names. No Shader Cook or new external package is needed.

Successful runs print their assertion count and write `rendering-cpu/report.json`; a failed assertion exits nonzero. Existing Graph identifier limits and public slot/local name limits remain unchanged. Real GPU, NativeAOT, browser and performance certification are separate checks.
