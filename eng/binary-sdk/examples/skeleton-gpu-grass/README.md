# GPU grass from terrain

Use this example's `GameRules.cs` and `AuthorShaders` in a new skeleton. `SceneDraw.GpuGrass` submits the same `RenderGrassPopulation` used by an explicit host. The 64 Hz simulation clock bends the grass in both color and shadow. Capture `near` and `far`, and use different tick values with the same camera to see the wind. The Deferred main view owns one directional shadow map and the four opaque grass batches. For Forward, TAA or additional views, use CPU-scattered instances.
