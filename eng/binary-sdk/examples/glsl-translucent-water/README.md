# GLSL translucent water

A directional light and shadow map light the opaque terrain and colored markers. The 88×88-cell water grid uses GLSL to add two small sine waves to its height and write their analytic normal. Its displacement bound is 0.051 world units for a maximum amplitude of 0.050 in the identity instance.

The fragment offsets `vScreenUv` with the normal and looks up `opaqueViewDepth` at that position. Subtracting `vViewDepth` gives thickness along the camera's forward axis. A negative result means the shifted UV picked up a foreground object, so the example samples the original UV there. It reads `opaqueColor` at the chosen UV, applies per-channel exponential absorption, and reduces alpha near the shore. The scene copies contain only opaque draws. The engine premultiplies the straight `gl_FragColor` and preserves opaque depth. The water instance casts no shadow.

Copy `Program.cs`, `WaterScene.cs` and `../coastal-water/Png.cs` into a `scene-window` project using an SDK that includes this example. Build with the SDK's `build-game.ps1`. Run the product with the SDK root and a new output directory. It writes two 1920×1080 PNGs from a fixed camera at 0 and 1.15 seconds.

Use `find-api.ps1 -ThreeJs depthTexture`, `-ThreeJs transmission` or `-ThreeJs refraction` to find the material entry. During development, `PipelineDevelopmentSession.TryApplyPrograms` validates the complete candidate on the GPU before adopting the vertex, fragment and scene-copy requirements together.

## Premultiplied instances

For Windows HDR Forward, register a named GLSL material compiled with `CompileTranslucentMaterial` and `GlslOutputs.TranslucentMaterial`. Use the same program name in its scene binding. This example assumes the named `mist` program is already registered and the frame enables instancing.

```csharp
using System.Numerics;
using Engine.Rendering;

var scene = new RenderSceneBuilder();
var quad = ForwardGeometry.Quad("mist-card");
var mist = new ForwardMaterial("mist", Vector4.One, 0, .5f,
    [255, 255, 255, 255], new string('0', 64), "Mist example")
{
    Blend = ForwardMaterialBlend.Premultiplied,
    AuthorOrderedPremultiplied = true,
    ProgramBinding = new MaterialProgramBinding("mist")
};
scene.AddMesh(quad).AddMaterial(mist);
scene.AddInstances("mist-group", quad.Id, mist.Id,
    [Matrix4x4.CreateTranslation(-.25f, 0, 0), Matrix4x4.CreateTranslation(.25f, 0, 0)],
    100, default, null, castShadow: false, renderOrder: 1);
```

Visible rows with the same raster state and receive-shadow setting use one draw in declaration order. `RenderOrder` sets priority between groups in the named authoring path, with declaration order breaking ties. Build ordinary frames with `BuildFrameInAuthorOrder` when using that path. For a double-sided material that must use one pass, set `ForwardRasterState.ForceSinglePass`. Two-pass back/front rendering keeps the face pair per row. Use the same winding across a group when the chosen raster state uses winding. A custom GLSL vertex program writes local `transformed`; the instance matrix then places it in the scene. `CullWithVertexDisplacement` can use the local-space bound declared at Cook time.
