using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void PreviousViewCpuChecks()
    {
        foreach (bool pair in new[] { false, true })
        {
            var g = new ShaderGraphBuilder();
            var projected = RenderPreviousViewShader.Project(g, g.Motion2D("previousCamera"), g.Constant(Vector3.Zero, ShaderSemantic.WorldPosition));
            g.RegisterNative(new("previousRecord", ShaderValueType.Float4, ShaderSemantic.None,
                [new("uv", ShaderValueType.Float2), new("d", ShaderValueType.Float), new("valid", ShaderValueType.Bool)],
                "float4(uv,d,valid?1.0:0.0)", [ShaderStage.Compute], ["float32"]));
            var record = g.Call<ShaderFloat4>("previousRecord", null, ShaderValue.From(projected.Uv), ShaderValue.From(projected.DeviceDepth), ShaderValue.From(projected.Valid));
            var raw = g.LoadBufferTexel(g.StorageBuffer("previousData"), g.Constant(Vector2.Zero));
            var value = g.Add(record, raw);
            var p = pair ? g.BuildComputePair("previousPointPair", new("first", value), new("second", raw)) : g.Build("previousPoint", value);
            var generated = ComputeShaderAuthoring.Generate(p);
            Check("previous-view-ir21-" + pair, p.IrSchemaVersion == 21 && generated.Success
                && ShaderProgram.ParseJson(p.CanonicalJson).CanonicalJson == p.CanonicalJson
                && ComputeShaderAuthoring.Wrap(p, generated).Contains("float4 _enginePreviousViewProject(float3 worldPosition)", StringComparison.Ordinal),
                "Explicit world point and raw texel operations share IR21 with optional pair roots, unchanged Motion descriptors and strict completed-camera context.");
            ShaderReject("previous-view-reject-old-schema-" + pair, () => ShaderProgram.ParseJson(p.CanonicalJson.Replace("\"schemaVersion\":21", "\"schemaVersion\":20", StringComparison.Ordinal)));
            ShaderReject("previous-view-reject-current-only-reference-" + pair, () => ShaderEvaluator.Evaluate(p, new Dictionary<string, Vector4>()));
        }
        ShaderReject("previous-view-reject-non-motion", () => { var g = new ShaderGraphBuilder(); RenderPreviousViewShader.Project(g, g.StorageBuffer("wrong"), g.Constant(Vector3.Zero, ShaderSemantic.WorldPosition)); });
        ShaderReject("previous-view-reject-foreign-resource", () => { var g = new ShaderGraphBuilder(); var other = new ShaderGraphBuilder(); RenderPreviousViewShader.Project(g, other.Motion2D("foreign"), g.Constant(Vector3.Zero, ShaderSemantic.WorldPosition)); });
        ShaderReject("previous-view-reject-foreign-point", () => { var g = new ShaderGraphBuilder(); var other = new ShaderGraphBuilder(); RenderPreviousViewShader.Project(g, g.Motion2D("local"), other.Constant(Vector3.Zero, ShaderSemantic.WorldPosition)); });
        ShaderReject("previous-view-reject-untyped-point", () => { var g = new ShaderGraphBuilder(); RenderPreviousViewShader.Project(g, g.Motion2D("local"), g.Constant(Vector3.Zero)); });
    }
}
