# GPU particle emitter

Use this example's `GameRules.cs` and `AuthorShaders` in a new skeleton. The existing emitter authoring API adds GPU birth/velocity history and generated vertices to the HDR Forward composition. The mesh ID must match the compute producer. `SceneDraw.SetShaderValue` writes the simulation clock to the existing emitter input pass. The example uses an opaque emissive material and omits casting shadows.
