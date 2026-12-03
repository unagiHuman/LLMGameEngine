# GPU grass from terrain

Use this example's `GameRules.cs` and `AuthorShaders` in a new skeleton. `SceneDraw.GpuGrass` submits the same `RenderGrassPopulation` used by an explicit host. The 64 Hz simulation clock bends the grass in both color and shadow. Capture `near` and `far`, and use different tick values with the same camera to see the wind. The Deferred main view owns one directional shadow map and the four opaque grass batches. For Forward, TAA or additional views, use CPU-scattered instances.

`PostModule.cs.txt` adds an explicit `AtmosphereSkyAuthoring.Build` pass on the Deferred color and depth. The sky uses the same sun direction as the grass lighting. The 45-unit directional shadow projection uses a 2048² map and interpolated PCF to reduce stepping around thin blades. The depth bias is set for this projection and grass height. Recheck close-up contact and self-shadowing when changing the projection or grass scale.
