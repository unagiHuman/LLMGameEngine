# LLM friction v2

Base: engine 8ec1b73. Items executed in workorder order; evaluation tasks/answers excluded. Existing limits retained.

## 1. Capture extents

Added live Vulkan device/profile extent query, detailed extent/capture diagnostics, metadata optional defaults and generic factory/capture documentation. Validated: Vulkan and SDK generator Release builds (win-x64, locked restore, AOT analyzers), metadata index generation verified RenderWidth=256 and Bloom=false. Initial direct restore omitted the fixed RID/AOT flags and failed without lock changes; corrected flags passed. Generator string escaping corrected to AOT-safe JsonEncodedText. Device query will also be exercised in final GPU check.

## 2. Window / capture and smoke diagnosis

Added generic offscreen example reusing StateCheckpoint, without window/input map. Added nested receipt-parent creation, per-pump progress, timeout/surface/child diagnostics and persisted stdout/stderr. Build receipts bind SDK/runtime/profile, source fingerprint and product bytes; stale products require rebuild. Published key names and explicit key-* non-support, with strict case-normalized validation. Validation: generator/Gameplay Release build, PowerShell parse, extent rejection details, nested receipt parent, scheduled key/progress/completion, unknown/case-duplicate keys, source-change detection and obj exclusion passed. Full wrapper/GPU launch scheduled after SDK publication.

## 3. Physics shape preflight

Shared primitive dimension checks now report kind, metres/raw Q32.32 values and axis-specific bounds. Added RigidGeometry.ValidatePrimitiveDimensions before geometry/mesh creation and PrimitivePhysics.ValidateBodyDimensions before CreateBody; documented subsequent ValidateBody/ValidateConfiguration order and full-vs-half Primitive dimensions. Validation: target libraries built with each existing locked profile, no lock updates. eng/verify-llm-friction-preflight.ps1 passed minimum/maximum/one-raw-unit-invalid Sphere/Box/Capsule, matching preflight/constructor diagnostics, thin Primitive rejection, valid body/world order. One aggregate restore failed because Assets uses a different lock profile; per-library locked restore/build passed. Compound/hull contracts unchanged.

## 4. Narrow API discovery and exact template paths

SDK find-api.ps1 supports full/partial Type, Category or diagnostic Code, returns deduplicated signatures/defaults with only related notes/examples/diagnostics, reports truncation and offers JSON. Index JSON now carries categories and curated generic guide links. Actual exported template file paths (including extensions) are generated into SDK README, index MD/JSON and Templates search. Validation: generator Release Build and metadata fixture; Type/default, Code SHAPE_DIMENSIONS, Category Input and exact real template paths/README checks passed. Existing eng/verify-sdk-api-index.ps1 passed. No evaluation content included.

## 5. Text and Input authoring preflight

TextCookOptions.Validate is public and runs before native allocation; MaximumCanvasDimension=1024 is discoverable. InputActionMap exposes MaximumBindings=256, ValidateBindingCount, BindingCount and RemainingBindingCapacity. ACTION_BINDINGS_LIMIT reports current/min/max; GameException preserves the original one-argument constructor and Code. Added exact UiDocument texture-based example and Validate→Measure→Fit→Cook order. Validation: generator/Gameplay/Assets Release builds; representative shape tests retained, 1024 accepted/1025 detailed rejection, native Measure/Fit/Cook→UiDocument with zero retained text handles, binding 0/256/257 and accepted-map held state preserved after failed candidate. No clipping/limit changes.

## 6. State example entry points

Getting-started opens with direct state/offscreen example links and minimal Step→display→Inspect→Save/Load code. Generated README links directly to the pinned SDK example; real newlines replace literal backslash-n suffixes. Existing generic example physical F5/F9 bindings corrected to key-74/key-78; smoke non-support remains explicit. Validation: generator Release Build and state projection/phase/held-input/invalid-candidate preservation passed. Normal complete SDK export and --verify-binary-sdk passed at artifacts/binary-sdk/EngineSdk-llm-friction-v2-premerge-ready. Initial long-path and incomplete local cache attempts failed; raw logs retained. The same worktree was addressed through V:/llm-friction-v2 without raising 260-character checks, using a complete copy of fixed package cache metadata. No cleanup/deletion. Final integration, publication id and published-SDK checks will be recorded after execution.
