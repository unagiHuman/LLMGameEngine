# LLM friction v2

Base: engine 8ec1b73. Items executed in workorder order; evaluation tasks/answers excluded. Existing limits retained.

## 1. Capture extents

Added live Vulkan device/profile extent query, detailed extent/capture diagnostics, metadata optional defaults and generic factory/capture documentation. Validated: Vulkan and SDK generator Release builds (win-x64, locked restore, AOT analyzers), metadata index generation verified RenderWidth=256 and Bloom=false. Initial direct restore omitted the fixed RID/AOT flags and failed without lock changes; corrected flags passed. Generator string escaping corrected to AOT-safe JsonEncodedText. Device query will also be exercised in final GPU check.
