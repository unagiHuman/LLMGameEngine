# Engine LLM friction improvements

Base: c2e6939. Workorder items 1–7, in order. No evaluation tasks, reference answers, limits or baseline changes.

## 1. Source-free API index

Export emits metadata-derived api-index.json / api-index.md and XML summaries, profile mapping and a getting-started guide. Source snapshots are hashed for provenance but are not copied. Existing optional sources metadata is retained for manifest compatibility. XML generation suppresses only the newly introduced missing-comment warning CS1591; existing compiler errors and warnings-as-errors stay enabled.

Validation: fixed Windows CoreCLR generator Build passed (0 warnings/errors). Metadata index check passed (10,115 entries) for InputActionMap / RenderSceneBuilder, XML summary presence, and exclusion of private types / sources. Initial wrong-profile restore and XML parameter-comment failures retained; corrected without lock changes. Full export verification follows at publication.

## 2. Common launch

run-game.ps1 resolves the fixed host, product generation, SDK shaders, pinned SDK verification, runtime and new run output. Explicitly incompatible hosts produce GAME_RUN_DOTNET. GameWindow implements bounded smoke and scheduled keyboard controls; successful smoke requires exactly N pump frames, a receipt, exit zero and normal disposal. Generated README contains the launcher path and old-host recovery instructions.

Validation: verify-input-actions.ps1 passed all 43 checks, including held/release input, exact smoke bound, no premature receipt and invalid schedule/frame rejection. Full generated-game launch is checked with the final SDK. CPU-only templates and legacy Gravity/Physics window smoke are explicitly unsupported, with diagnostics; their normal launch / existing CLI checks remain available. A direct incompatible dotnet invocation cannot run application code to customize the host's missing-runtime message; the wrapper detects it before launch.
