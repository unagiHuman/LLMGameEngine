using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Showcase.CommonRendering;

/// <summary>Current opaque identity, rigid surface Motion and explicit previous successful camera diagnostics.
/// There is no History, simulation state, deformation correspondence, Texture fixture or UI.</summary>
public static class MotionRecipe
{
    public const string MotionResource = "user-buffer-motion-packed", IdentityResource = "user-buffer-motion-identity";
    public const string ProjectResource = "user-buffer-motion-previous-project", RayResource = "user-buffer-motion-previous-ray";
    public const string RejectPass = "motion-color", RejectUniform = "rejectFrame";
    private static ShaderSourceSpan Source => new("assets/showcase/render-authoring-motion/SceneRecipe.cs", Symbol: "MotionRecipe");

    public static ForwardBinding Binding(RenderAuthoringPlan plan, int tick = 0, uint simEpoch = 1, uint renderEpoch = 1)
    {
        const string state = "common-motion-example";
        return new("common-motion", plan.Sha256, state, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state))),
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("common-motion-fixed-assets-v1"))), tick, simEpoch, renderEpoch);
    }

    public static RenderSceneDocument BuildScene()
    {
        var material = new ForwardMaterial("plain", new(.65f, .8f, .45f, 1), .2f, .55f, [255, 255, 255, 255], new string('0', 64), "MotionRecipe");
        var scene = new ForwardScene([ForwardGeometry.Quad("left", 0), ForwardGeometry.Quad("right", 0)], [material],
            [new(1, 0, 0, Matrix4x4.CreateTranslation(-.48f, .08f, .3f), false, "left") { MotionIdentity = "motion-left:1" },
             new(0x12345678, 1, 0, Matrix4x4.CreateScale(.65f, .7f, 1) * Matrix4x4.CreateTranslation(.55f, -.12f, .4f), false, "right") { MotionIdentity = "motion-right:1" }],
            ForwardCamera.Patch with { LightIntensity = 0, Ambient = 1, Exposure = 1 });
        return RenderSceneDocument.FromScene(scene);
    }

    /// <summary>Move both the raster camera and one rigid object, retaining identity and fixed assets.</summary>
    public static ForwardScene MovedScene(ForwardScene scene)
    {
        var instances = scene.Instances.ToArray();
        instances[1] = instances[1] with { World = instances[1].World * Matrix4x4.CreateTranslation(-.08f, .025f, 0) };
        return scene with { Camera = scene.Camera with { ViewProjection = scene.Camera.ViewProjection * Matrix4x4.CreateTranslation(.06f, -.025f, 0) }, Instances = instances };
    }

    public static RenderAuthoringPlan BuildPlan()
    {
        var b = new RenderAuthoringBuilder();
        var packed = b.StorageBuffer("motion-packed", RenderAuthoringBufferExtent.Render);
        var identity = b.StorageBuffer("motion-identity", RenderAuthoringBufferExtent.Render);
        var project = b.StorageBuffer("motion-previous-project", RenderAuthoringBufferExtent.Render);
        var ray = b.StorageBuffer("motion-previous-ray", RenderAuthoringBufferExtent.Render);
        var motionGraph = new ShaderGraphBuilder(); var uv = motionGraph.Input<ShaderFloat2>("uv", source: Source);
        var motion = motionGraph.Motion2D("sceneMotion"); var sampled = RenderMotionShader.Sample(motionGraph, motion, uv);
        motionGraph.RegisterNative(new("commonMotionPacked", ShaderValueType.Float4, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("depth", ShaderValueType.Float), new("valid", ShaderValueType.Bool)],
            "valid?float4(uv,depth,1.0):float4(0)", [ShaderStage.Compute], ["float32"]));
        var packedValue = motionGraph.Call<ShaderFloat4>("commonMotionPacked", Source, ShaderValue.From(sampled.PreviousUv), ShaderValue.From(sampled.PreviousDeviceDepth), ShaderValue.From(sampled.Valid));
        var identityValue = RenderMotionShader.SurfaceIdentity(motionGraph, motion, uv);
        b.ComputePair("motion-observation", motionGraph.BuildComputePair("commonMotionObservation", new("motion", packedValue), new("identity", identityValue)),
            new("motion", packed), new("identity", identity), samples: new Dictionary<string, RenderAuthoringSample> { ["sceneMotion"] = RenderAuthoringSample.Motion() });

        var previous = new ShaderGraphBuilder(); var pointUv = previous.Input<ShaderFloat2>("uv", source: Source); var context = previous.Motion2D("sceneMotion");
        var depth = previous.SampleDepth(previous.Depth2D("sceneDepth"), pointUv, Source);
        var surface = RenderViewShader.Reconstruct(previous, pointUv, depth, Source);
        var projected = RenderPreviousViewShader.Project(previous, context, surface.WorldPosition, Source);
        var incident = RenderPreviousViewShader.IncidentDirectionAtUv(previous, context, RenderViewShader.TexelUv(previous, pointUv, Source), Source);
        previous.RegisterNative(new("commonPreviousProject", ShaderValueType.Float4, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("depth", ShaderValueType.Float), new("valid", ShaderValueType.Bool), new("surfaceValid", ShaderValueType.Bool)],
            "valid&&surfaceValid?float4(uv,depth,1.0):float4(0)", [ShaderStage.Compute], ["float32"]));
        previous.RegisterNative(new("commonPreviousRay", ShaderValueType.Float4, ShaderSemantic.None,
            [new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("valid", ShaderValueType.Bool)],
            "valid?float4(direction,1.0):float4(0)", [ShaderStage.Compute], ["float32"]));
        var projectValue = previous.Call<ShaderFloat4>("commonPreviousProject", Source, ShaderValue.From(projected.Uv), ShaderValue.From(projected.DeviceDepth), ShaderValue.From(projected.Valid), ShaderValue.From(surface.Valid));
        var rayValue = previous.Call<ShaderFloat4>("commonPreviousRay", Source, ShaderValue.From(incident.IncidentDirection), ShaderValue.From(incident.Valid));
        b.ComputePair("motion-previous-camera", previous.BuildComputePair("commonPreviousCamera", new("project", projectValue), new("ray", rayValue)),
            new("project", project), new("ray", ray), samples: new Dictionary<string, RenderAuthoringSample> { ["sceneMotion"] = RenderAuthoringSample.Motion(), ["sceneDepth"] = RenderAuthoringSample.Depth() });

        var color = new ShaderGraphBuilder();
        color.RegisterNative(new("commonMotionColor", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("rejectFrame", ShaderValueType.Float)],
            "rejectFrame>0?float4(asfloat(2143289344)):color", [ShaderStage.Compute], ["float32"]));
        var result = color.Call<ShaderFloat4>("commonMotionColor", Source, ShaderValue.From(color.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor, Source)), ShaderValue.From(color.Uniform<ShaderFloat>(RejectUniform, source: Source)));
        var output = b.Shader("motion-color", b.SceneColor, color.Build("commonMotionColorPass", result), uniforms: new Dictionary<string, float[]> { [RejectUniform] = [0] });
        return b.Build(b.ToneMap("motion-tone", output));
    }
}
