using System.Numerics;
using Engine.Rendering;

namespace Showcase.CommonRendering;

/// <summary>One common source recipe for opaque custom Materials, current retained fields and explicit View/Depth observations.</summary>
public static class ViewMaterialRecipe
{
    public const string ProgramId = "viewMaterial", FieldResource = "user-buffer-material-field";
    public const string WorldResource = "user-buffer-view-world", ProjectionResource = "user-buffer-view-projection", ImplicitWorldResource = "user-color-view-implicit-world";
    public const string ViewDepthsResource = "user-color-view-depths";
    public const float FieldStrength = .4f;
    public static Vector3 Tint => new(.65f, .8f, .45f);
    public static Vector3 FieldColor => new(.1f, .2f, .3f);
    public static ForwardBinding Binding() => SceneRecipe.Binding();
    public static float DisplayFactor(float depth) => 1 - .08f * depth;

    public static ShaderProgram MaterialFragment()
    {
        var g = new ShaderGraphBuilder(); var uv = g.Input<ShaderFloat2>("uv"); var zero = g.Constant(0f);
        var albedo = g.Sample(g.Texture2D("albedo"), uv, zero);
        var data = g.Sample(g.Texture2D("gainMap", ShaderSemantic.None), uv, zero);
        var field = g.Sample(g.StorageBuffer("illumination"), uv, zero);
        g.RegisterNative(new("commonDataGain", ShaderValueType.Float, ShaderSemantic.None, [new("value", ShaderValueType.Float4)], "value.x", [ShaderStage.Fragment], ["float32"]));
        var gain = g.Call<ShaderFloat>("commonDataGain", null, ShaderValue.From(data));
        var emitted = g.Add(g.Multiply(g.Rgb(albedo), g.Uniform<ShaderFloat3>("tint", ShaderSemantic.LinearColor)), g.Scale(g.Rgb(field), gain));
        return g.BuildSurface("commonViewMaterialSurface", new(g.Constant(new Vector4(0, 0, 0, 1), ShaderSemantic.LinearColor),
            g.Uniform<ShaderFloat>("metallic"), g.Uniform<ShaderFloat>("roughness"), emitted, g.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal)));
    }

    public static RenderSceneDocument BuildScene()
    {
        var scene = SceneRecipe.Build().ToForwardScene();
        scene = scene with { Instances = scene.Instances.Select(i => i with { MotionIdentity = "common-view-material:" + i.ObjectId }).ToArray() };
        var data = new Texture2DAsset(2, 2, [32,0,0,255,96,0,0,255,192,0,0,255,224,0,0,255], TextureColorSpace.Data, generateMips: true);
        var material = scene.Materials.Single(m => m.Id == "linear");
        var binding = new MaterialProgramBinding(ProgramId, new Dictionary<string, float[]> { ["tint"] = [Tint.X, Tint.Y, Tint.Z] },
            new Dictionary<string, Texture2DAsset> { ["albedo"] = material.BaseTexture!, ["gainMap"] = data })
            .WithFields(new Dictionary<string, RenderMaterialFieldBinding> { ["illumination"] = new(FieldResource, 4, 3) });
        int index = Array.FindIndex(scene.Materials, m => m.Id == "linear");
        scene.Materials[index] = material with { Metallic = .27f, Roughness = .42f, ProgramBinding = binding };
        return RenderSceneDocument.FromScene(scene);
    }

    public static RenderAuthoringPlan BuildPlan()
    {
        var builder = new RenderAuthoringBuilder();
        builder.MaterialProgram(ProgramId, MaterialFragment());
        var field = builder.StorageBuffer("material-field", new(4, 3)); var compute = new ShaderGraphBuilder();
        var value = compute.Compose(compute.Scale(compute.Constant(FieldColor), compute.Uniform<ShaderFloat>("fieldStrength")), compute.Constant(1f));
        builder.Compute("material-field-update", compute.Build("commonMaterialField", value), field,
            uniforms: new Dictionary<string, float[]> { ["fieldStrength"] = [FieldStrength] });
        builder.MaterialField(ProgramId, "illumination", field);

        var world = builder.StorageBuffer("view-world", RenderAuthoringBufferExtent.Render);
        var projection = builder.StorageBuffer("view-projection", RenderAuthoringBufferExtent.Render);
        var coordinates = new ShaderGraphBuilder(); var uv = coordinates.Input<ShaderFloat2>("uv");
        var depth = coordinates.SampleDepth(coordinates.Depth2D("sceneDepth"), uv);
        var surface = RenderViewShader.Reconstruct(coordinates, uv, depth);
        var projected = RenderViewShader.ProjectWithDepth(coordinates, surface.WorldPosition);
        coordinates.RegisterNative(new("commonWorldObservation", ShaderValueType.Float4, ShaderSemantic.None,
            [new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("depth", ShaderValueType.Float)], "float4(world,depth)", [ShaderStage.Compute], ["float32"]));
        coordinates.RegisterNative(new("commonProjectionObservation", ShaderValueType.Float4, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("depth", ShaderValueType.Float), new("valid", ShaderValueType.Bool), new("surfaceValid", ShaderValueType.Bool)], "valid&&surfaceValid?float4(uv,depth,1.0):float4(0)", [ShaderStage.Compute], ["float32"]));
        var worldValue = coordinates.Call<ShaderFloat4>("commonWorldObservation", null, ShaderValue.From(surface.WorldPosition), ShaderValue.From(surface.ViewDepth));
        var projectionValue = coordinates.Call<ShaderFloat4>("commonProjectionObservation", null, ShaderValue.From(projected.Uv), ShaderValue.From(projected.DeviceDepth), ShaderValue.From(projected.Valid), ShaderValue.From(surface.Valid));
        builder.ComputePair("view-coordinate-diagnostic", coordinates.BuildComputePair("commonViewCoordinateObservation", new("world", worldValue), new("projection", projectionValue)),
            new("world", world), new("projection", projection), samples: new Dictionary<string, RenderAuthoringSample> { ["sceneDepth"] = RenderAuthoringSample.Depth() });

        // Existing numerical Compute has explicit View nodes, while implicit current-pixel View inputs
        // belong to Color. Retain these diagnostic Color tensors separately from the displayed branch.
        var implicitGraph = new ShaderGraphBuilder();
        implicitGraph.RegisterNative(new("commonImplicitObservation", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("depth", ShaderValueType.Float)], "float4(world,depth)", [ShaderStage.Compute], ["float32"]));
        var implicitPosition = implicitGraph.Input<ShaderFloat3>(RenderViewInputs.WorldPositionInput, ShaderSemantic.WorldPosition);
        var implicitDistance = implicitGraph.Input<ShaderFloat>(RenderViewInputs.ViewDepthInput);
        var implicitValue = implicitGraph.Call<ShaderFloat4>("commonImplicitObservation", null, ShaderValue.From(implicitPosition), ShaderValue.From(implicitDistance));
        builder.Shader("view-implicit-world", builder.SceneColor, implicitGraph.Build("commonViewImplicitObservation", implicitValue));
        var depthGraph = new ShaderGraphBuilder(); var implicitViewDepth = depthGraph.Input<ShaderFloat>(RenderViewInputs.ViewDepthInput);
        var implicitValid = depthGraph.Input<ShaderBool>(RenderViewInputs.SurfaceValidInput);
        var implicitProjection = RenderViewShader.ProjectWithDepth(depthGraph, depthGraph.Input<ShaderFloat3>(RenderViewInputs.WorldPositionInput, ShaderSemantic.WorldPosition));
        depthGraph.RegisterNative(new("commonDepthObservation", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("implicitDepth", ShaderValueType.Float), new("projectedDepth", ShaderValueType.Float), new("deviceDepth", ShaderValueType.Float), new("valid", ShaderValueType.Bool)],
            "valid?float4(implicitDepth,projectedDepth,deviceDepth,1.0):float4(0)", [ShaderStage.Compute], ["float32"]));
        var depthValue = depthGraph.Call<ShaderFloat4>("commonDepthObservation", null, ShaderValue.From(implicitViewDepth), ShaderValue.From(implicitProjection.ViewDepth), ShaderValue.From(implicitProjection.DeviceDepth), ShaderValue.From(implicitValid));
        builder.Shader("view-depths", builder.SceneColor, depthGraph.Build("commonViewDepthObservation", depthValue));

        var fog = new ShaderGraphBuilder(); var fogUv = fog.Input<ShaderFloat2>("uv");
        var explicitDepth = fog.SampleDepth(fog.Depth2D("sceneDepth"), fogUv); var implicitDepth = fog.Input<ShaderFloat>("depth");
        var factor = fog.Subtract(fog.Constant(1f), fog.Multiply(fog.Add(explicitDepth, implicitDepth), fog.Constant(.04f)));
        // Explicit diagnostic injection tests failed-frame retention without depending on HDR attachment overflow conversion.
        fog.RegisterNative(new("commonDepthColor", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("factor", ShaderValueType.Float), new("rejectFrame", ShaderValueType.Float)],
            "rejectFrame>0?float4(asfloat(2143289344)):color*factor", [ShaderStage.Compute], ["float32"]));
        var fogValue = fog.Call<ShaderFloat4>("commonDepthColor", null, ShaderValue.From(fog.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor)), ShaderValue.From(factor), ShaderValue.From(fog.Uniform<ShaderFloat>("rejectFrame")));
        var color = builder.Shader("view-depth", builder.SceneColor, fog.Build("commonViewDepthFog", fogValue),
            uniforms: new Dictionary<string, float[]> { ["rejectFrame"] = [0] }, samples: new Dictionary<string, RenderAuthoringSample> { ["sceneDepth"] = RenderAuthoringSample.Depth() });
        return builder.Build(builder.ToneMap("tone", color));
    }
}
