# Instance collections

`RenderSceneBuilder.AddInstances` takes one mesh ID and one material ID, followed by a row of world matrices, a starting object ID, optional linear RGB tints, and optional named value streams. Windows Forward multiplies each tint by the material's base factor, preserving the material's alpha. The stream values have one entry per world matrix. The default scene limit is 4,096 instances. A DeviceBudget scene uses the policy of the matching pipeline and GPU.

The game skeleton exposes the same declaration in `Describe`.

```csharp
draw.InstancedMesh("group", mesh, material, worlds, colors, [waves]);
```

Keep the collection ID stable and redeclare it each frame to update its values. A collection casts shadows by default. Set `castShadow: false` when a collection should receive lighting without casting.

The full program binds the `wave` stream before declaring `attribute vec2 wave;` in the vertex GLSL. The typed equivalent is `vertexGraph.InstanceAttribute<ShaderFloat2>("wave")`. Supported stream widths are float, vec2, vec3 and vec4, with four named streams per collection.

Generate a game with `new-game.ps1 -Template game-skeleton`, replace its `Program.cs` with the file here, and use `build-game.ps1`. Pass the SDK directory and a new output directory to the program. It writes `instances.ppm`.

The Scene document persists collections, tint and named values. WebGPU reports `TARGET_INSTANCE_STREAMS_FORWARD` if the scene uses these fields.
