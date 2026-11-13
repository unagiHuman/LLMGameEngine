# Custom Cook diagnostics

Call `CookDiagnostics.Report(result)` on the result of `RenderAuthoringJob.Build` or `VulkanRenderAuthoring.Compile`. The existing oversize persistent-cache warning appears once per process; the successful product remains valid. The message and structured fields show the file, required and selected bytes and budget choices. `CacheHits` counts memory hits; `PersistentCacheHits` counts validated disk hits. This snippet does not change cache budgets or perform a Cook by itself.
