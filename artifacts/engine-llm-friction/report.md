# Engine LLM friction improvements

Base: c2e6939. Workorder items 1–7, in order. No evaluation tasks, reference answers, limits or baseline changes.

## 1. Source-free API index

Export emits metadata-derived api-index.json / api-index.md and XML summaries, profile mapping and a getting-started guide. Source snapshots are hashed for provenance but are not copied. Existing optional sources metadata is retained for manifest compatibility. XML generation suppresses only the newly introduced missing-comment warning CS1591; existing compiler errors and warnings-as-errors stay enabled.

Validation: fixed Windows CoreCLR generator Build passed (0 warnings/errors). Metadata index check passed (10,115 entries) for InputActionMap / RenderSceneBuilder, XML summary presence, and exclusion of private types / sources. Initial wrong-profile restore and XML parameter-comment failures retained; corrected without lock changes. Full export verification follows at publication.

## 2. Common launch

run-game.ps1 resolves the fixed host, product generation, SDK shaders, pinned SDK verification, runtime and new run output. Explicitly incompatible hosts produce GAME_RUN_DOTNET. GameWindow implements bounded smoke and scheduled keyboard controls; successful smoke requires exactly N pump frames, a receipt, exit zero and normal disposal. Generated README contains the launcher path and old-host recovery instructions.

Validation: verify-input-actions.ps1 passed all 43 checks, including held/release input, exact smoke bound, no premature receipt and invalid schedule/frame rejection. Full generated-game launch is checked with the final SDK. CPU-only templates and legacy Gravity/Physics window smoke are explicitly unsupported, with diagnostics; their normal launch / existing CLI checks remain available. A direct incompatible dotnet invocation cannot run application code to customize the host's missing-runtime message; the wrapper detects it before launch.

## 3. UI / input diagnostics

TEXT_OPTIONS reports the field, value and valid bounds. TEXT_LAYOUT_OVERFLOW reports supplied / required canvas sizes and layout settings. Measure shares DirectWrite shaping with Cook without a coverage texture; Fit explicitly shrinks within the existing font range. Wrap / AllowClipping remain explicit. XML docs explain Active (Held), Pressed, Released and cancellation. The entry guide names Engine.Gameplay.Scene and Engine.Assets.

Validation: verify-text-assets.ps1 passed 41 checks on both CoreCLR and NativeAOT, native references 86 acquired / 86 released on each, identical Japanese texture SHA256. Tests cover measure, fit, wrap, clipping, diagnostics, codec roundtrip and unchanged limits. Initial NativeAOT tool discovery failures were caused by a 29,911-character inherited PATH; using a short process-local PATH succeeded without changing tool checks or machine settings.

## 4. Physics profile preflight

ValidateBody and ValidateConfiguration reuse production body / World / v19 / body-state-change guards and return their first Code and complete Message. Angular failures include body, actual Q32.32 magnitude, maximum and profile. v19 diagnostics describe incompatible settings/envelopes; body-state diagnostics list current flags and bodies. The getting-started guide contains the unchanged limit/combination table.

Validation: verify-physics-profile.ps1 passed 13 checks, including exact agreement between preflight and actual errors, accepted-state bytes unchanged after rejection, valid combinations and exact v19 Save/Load bytes. First compile-string and requested-profile-message failures are retained and were corrected. Existing speed bound is still 16 rad/s; no solver, integration, envelope or budget change.

## 5. Renderer construction

CreateDefault and CreatePipeline separate default construction from explicit settings / pipeline paths. Old constructors remain compatible. PIPELINE_ARGUMENTS reports null/provided state and both minimal factories before allocation. The scene-window template uses CreateDefault. Detail-bearing text/render exceptions preserve their original one-argument constructor signatures.

Validation: verify-renderer-construction.ps1 passed five invalid-pair checks; both complete factory signatures compile. No GPU workload, shader, resource or rendering-algorithm change. Real GPU default-factory construction is checked with the generated game at publication.

## 6. Scene identity / transform diagnostics

Builder and raw scene diagnostics identify instance, objectId and zero / duplicate / invalid index / non-finite / non-invertible reason. Duplicate ids identify the existing instance. Transform validation retains its inverse for the unchanged normal path. XML docs and the guide point to PrimitiveScene.Bind for automatic per-scene sequential ids, with explicit nonoverlapping ranges for multiple bindings.

Validation: verify-primitive-scene.ps1 passed 61 checks including all new diagnostic cases, unchanged accepted transform/topology after rejection, existing typed binding synchronization, lifetime and save/restore behavior. Initial interpolation / inverse-scope / test-name compile failures are retained; no guard was removed or relaxed. Diagnostic-only non-finite detail added after the successful run uses the same existing predicates.
