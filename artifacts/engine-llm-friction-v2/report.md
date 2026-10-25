# LLM friction v2

Base: engine 8ec1b73. Items executed in workorder order; evaluation tasks/answers excluded. Existing limits retained.

## 1. Capture extents

Added live Vulkan device/profile extent query, detailed extent/capture diagnostics, metadata optional defaults and generic factory/capture documentation. Validated: Vulkan and SDK generator Release builds (win-x64, locked restore, AOT analyzers), metadata index generation verified RenderWidth=256 and Bloom=false. Initial direct restore omitted the fixed RID/AOT flags and failed without lock changes; corrected flags passed. Generator string escaping corrected to AOT-safe JsonEncodedText. Device query will also be exercised in final GPU check.

## 2. Window / capture and smoke diagnosis

Added generic offscreen example reusing StateCheckpoint, without window/input map. Added nested receipt-parent creation, per-pump progress, timeout/surface/child diagnostics and persisted stdout/stderr. Build receipts bind SDK/runtime/profile, source fingerprint and product bytes; stale products require rebuild. Published key names and explicit key-* non-support, with strict case-normalized validation. Validation: generator/Gameplay Release build, PowerShell parse, extent rejection details, nested receipt parent, scheduled key/progress/completion, unknown/case-duplicate keys, source-change detection and obj exclusion passed. Full wrapper/GPU launch scheduled after SDK publication.
