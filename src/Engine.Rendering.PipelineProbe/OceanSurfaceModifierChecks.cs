using System.Globalization;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // Focused pure-expression GPU fixture. Two tiny numerical outputs remain independent of the
    // ocean scene; the double reference does not reuse any Shader expression or modifier implementation.
    private static void OceanSurfaceModifierGpu(ShaderDevelopmentCooker cooker, string shaders, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(64, 48, 64, 48);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var camera = ForwardCamera.Create(new(2.5f, 3, 3.5f), Vector3.Zero, new(-3, 8, 4), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, 4f / 3, .1f, 30); projection.M22 *= -1;
        camera = camera with { ViewProjection = Matrix4x4.CreateLookAt(camera.Eye, Vector3.Zero, Vector3.UnitY) * projection };
        var scene = new RenderSceneBuilder().AddMesh(OceanGeometryAuthoring.CreateGeometry(RenderedFixtureGrid, "modifier-grid"))
            .AddOpaqueMaterial("modifier-material", new(.06f, .2f, .3f, 1), 0, .25f)
            .AddInstance("modifier-water", "modifier-grid", "modifier-material", Matrix4x4.Identity, 1, false)
            .AddCamera("view", camera).BuildFrame(Input(report.BuildHash).Binding, "view", shadowEnabled: false, instanced: false);
        var input = scene.ToForwardFrameInput(); var job = new RenderAuthoringJob(cooker);
        using var session = job.CreateSession(paths, settings, effects);
        RenderStorageBuffer? positionOutput = null, normalOutput = null; RenderShaderDefinition? modifierDefinition = null;
        const float time = .43f;
        float filteredAmplitude = (float)(.009 * Math.Exp(-.5 * (7 * 7 + 5 * 5) * .04 * .04));
        try
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, composer =>
            {
                var forward = composer.Forward("modifier-scene", "world", "view");
                positionOutput = composer.Resources.StorageBuffer("modifier-position", new(RenderedSampleWidth, RenderedSampleHeight));
                normalOutput = composer.Resources.StorageBuffer("modifier-normal", positionOutput.Extent);
                var builder = new RenderShaderBuilder(RenderShaderKind.Compute); var graph = builder.Graph;
                graph.EnsureNative(new("modifierSampleUv", ShaderValueType.Float2, ShaderSemantic.None,
                    [new("invocation", ShaderValueType.Float2)], "floor(invocation*float2(9.0,7.0))/float2(8.0,6.0)",
                    [ShaderStage.Compute], ["float32"]));
                var uv = graph.Call<ShaderFloat2>("modifierSampleUv", null, ShaderValue.From(graph.Input<ShaderFloat2>("uv")));
                var original = RenderedFixtureSurface(builder, uv, out var clock);
                var rest = graph.Call<ShaderFloat3>("renderedFixtureRest", null, ShaderValue.From(uv));
                void Function(string name, ShaderValueType type, ShaderNativeParameter[] args, string expression)
                    => graph.EnsureNative(new(name, type, ShaderSemantic.None, args, expression, [ShaderStage.Compute], ["float32"]));
                ShaderNativeParameter[] restArgs = [new("p", ShaderValueType.Float3)];
                Function("modifierFactor", ShaderValueType.Float, restArgs, "0.6+0.08*p.x-0.06*p.z+0.03*p.x*p.z");
                Function("modifierFactorGradient", ShaderValueType.Float2, restArgs, "float2(0.08+0.03*p.z,-0.06+0.03*p.x)");
                var tapered = OceanSurfaceAuthoring.BlendHorizontal(builder, rest, original,
                    graph.Call<ShaderFloat>("modifierFactor", null, ShaderValue.From(rest)),
                    graph.Call<ShaderFloat2>("modifierFactorGradient", null, ShaderValue.From(rest)));
                ShaderNativeParameter[] pointArgs = [new("p", ShaderValueType.Float3, tapered.Position.Semantic)];
                Function("modifierSetHeight", ShaderValueType.Float, pointArgs,
                    "0.12+0.17*p.x*p.x+0.09*p.x*p.z-0.11*p.z*p.z+0.03*p.x");
                Function("modifierSetGradient", ShaderValueType.Float2, pointArgs, "float2(0.34*p.x+0.09*p.z+0.03,0.09*p.x-0.22*p.z)");
                var set = OceanSurfaceAuthoring.SetWorldHeight(builder, tapered,
                    graph.Call<ShaderFloat>("modifierSetHeight", null, ShaderValue.From(tapered.Position)),
                    graph.Call<ShaderFloat2>("modifierSetGradient", null, ShaderValue.From(tapered.Position)));
                ShaderNativeParameter[] fineArgs = [new("p", ShaderValueType.Float3, set.Position.Semantic), new("amplitude", ShaderValueType.Float)];
                Function("modifierFineHeight", ShaderValueType.Float, fineArgs, "amplitude*sin(7.0*p.x-5.0*p.z+0.43)");
                Function("modifierFineGradient", ShaderValueType.Float2, fineArgs, "amplitude*cos(7.0*p.x-5.0*p.z+0.43)*float2(7.0,-5.0)");
                ShaderValue[] fineValues = [ShaderValue.From(set.Position), ShaderValue.From(graph.Constant(filteredAmplitude))];
                var detailed = OceanSurfaceAuthoring.AddWorldHeight(builder, set,
                    graph.Call<ShaderFloat>("modifierFineHeight", null, fineValues), graph.Call<ShaderFloat2>("modifierFineGradient", null, fineValues));
                var normal = OceanSurfaceAuthoring.Normal(builder, detailed);
                var jacobian = OceanSurfaceAuthoring.HorizontalJacobian(builder, detailed);
                Function("modifierPositionRecord", ShaderValueType.Float4,
                    [new("p", ShaderValueType.Float3, detailed.Position.Semantic), new("j", ShaderValueType.Float4)], "float4(p,j.x)");
                Function("modifierNormalRecord", ShaderValueType.Float4,
                    [new("n", ShaderValueType.Float3, normal.Semantic), new("j", ShaderValueType.Float4)], "float4(n,j.w)");
                modifierDefinition = builder.BuildComputePair("modifierMain",
                    new("position", graph.Call<ShaderFloat4>("modifierPositionRecord", null, ShaderValue.From(detailed.Position), ShaderValue.From(jacobian))),
                    new("normal", graph.Call<ShaderFloat4>("modifierNormalRecord", null, ShaderValue.From(normal), ShaderValue.From(jacobian)))).WithParameter(clock, time);
                composer.ComputePair("modifier-sample", modifierDefinition, new("position", positionOutput), new("normal", normalOutput));
                var display = new RenderShaderBuilder(); var dg = display.Graph; var screen = dg.Input<ShaderFloat2>("uv");
                var p = dg.Sample(display.Buffer("position", positionOutput, TextureFilter.Nearest), screen, dg.Constant(0f));
                var n = dg.Sample(display.Buffer("normal", normalOutput, TextureFilter.Nearest), screen, dg.Constant(0f));
                dg.EnsureNative(new("modifierDisplay", ShaderValueType.Float4, ShaderSemantic.LinearColor,
                    [new("p", ShaderValueType.Float4), new("n", ShaderValueType.Float4)], "float4(0.25+0.2*abs(p.xyz)+0.1*n.xyz,1.0)",
                    [ShaderStage.Compute], ["float32"]));
                return composer.Color("modifier-display", forward.Color,
                    display.Build("modifierDisplayMain", dg.Call<ShaderFloat4>("modifierDisplay", null, ShaderValue.From(p), ShaderValue.From(n))));
            }, RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied, report);
            Check("ocean-modifier-gpu-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(diagnostic => diagnostic.Code + ":" + diagnostic.Message)));
            session.Draw(input);
            var positions = session.ReadPipelineTensor(positionOutput!.ResourceId); var normals = session.ReadPipelineTensor(normalOutput!.ResourceId);
            double positionError = 0, normalError = 0, unitError = 0, jacobianError = 0;
            for (int y = 0; y < RenderedSampleHeight; y++) for (int x = 0; x < RenderedSampleWidth; x++)
            {
                var uv = new Vector2((float)x / (RenderedSampleWidth - 1), (float)y / (RenderedSampleHeight - 1));
                var expected = ModifierReference(uv, time, filteredAmplitude); int offset = (y * RenderedSampleWidth + x) * 4;
                var p = new Vector3(positions[offset], positions[offset + 1], positions[offset + 2]);
                var n = new Vector3(normals[offset], normals[offset + 1], normals[offset + 2]);
                positionError = Math.Max(positionError, Vector3.Distance(p, expected.Position));
                normalError = Math.Max(normalError, Vector3.Distance(n, expected.Normal));
                unitError = Math.Max(unitError, Math.Abs(n.Length() - 1));
                jacobianError = Math.Max(jacobianError, Math.Max(Math.Abs(positions[offset + 3] - expected.Determinant), Math.Abs(normals[offset + 3] - expected.CrossProduct)));
            }
            Check("ocean-modifier-gpu-double-chain-rule", positions.All(float.IsFinite) && normals.All(float.IsFinite)
                && positionError < 2e-5 && normalError < 2e-5 && unitError < 2e-5 && jacobianError < 2e-5,
                "All 63 varying-taper / world-height replacement / filtered-height addition samples against an independent double product/chain rule: position="
                + positionError.ToString("R", CultureInfo.InvariantCulture) + ", normal=" + normalError.ToString("R", CultureInfo.InvariantCulture)
                + ", Jacobian=" + jacobianError.ToString("R", CultureInfo.InvariantCulture));
            Check("ocean-modifier-gpu-tiny-contract", positionOutput.Extent == new RenderBufferExtent(RenderedSampleWidth, RenderedSampleHeight)
                && normalOutput.Extent == positionOutput.Extent && positionOutput.Lifetime == RenderResourceLifetime.Retained
                && normalOutput.Lifetime == RenderResourceLifetime.Retained && session.InspectColorHistory().Length == 0
                && modifierDefinition!.Program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions
                && modifierDefinition.Program.Resources.Length == 0,
                "Two tiny retained RGBA32F outputs include position, unit Normal and two Jacobian diagnostics; no numerical source resource or History is added.");
            int cooks = cooker.CookCount; long created = session.Resources().Created; var ordinary = session.Draw(input);
            Check("ocean-modifier-gpu-ordinary", ordinary.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }
                && cooker.CookCount == cooks && session.Resources().Created == created,
                "The repeated ordinary frame transfers no image/tensor and creates no Cook or resource; diagnostic reads remain explicit.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }

    private readonly record struct ModifierExpected(Vector3 Position, Vector3 Normal, double Determinant, double CrossProduct);

    private static ModifierExpected ModifierReference(Vector2 uv, double time, double amplitude)
    {
        double x = ((double)uv.X - .5) * 2, z = ((double)uv.Y - .5) * 2;
        double dx = .08 * z + .03 * time, dz = -.06 * x - .04 * time;
        double factor = .6 + .08 * x - .06 * z + .03 * x * z, fx = .08 + .03 * z, fz = -.06 + .03 * x;
        double worldX = x + factor * dx, worldZ = z + factor * dz;
        double txX = 1 + dx * fx, txZ = -.06 * factor + dz * fx;
        double tzX = .08 * factor + dx * fz, tzZ = 1 + dz * fz;
        double phase = 7 * worldX - 5 * worldZ + .43;
        double height = .12 + .17 * worldX * worldX + .09 * worldX * worldZ - .11 * worldZ * worldZ + .03 * worldX + amplitude * Math.Sin(phase);
        double gx = .34 * worldX + .09 * worldZ + .03 + amplitude * 7 * Math.Cos(phase);
        double gz = .09 * worldX - .22 * worldZ - amplitude * 5 * Math.Cos(phase);
        double txY = gx * txX + gz * txZ, tzY = gx * tzX + gz * tzZ;
        double nx = tzY * txZ - tzZ * txY, ny = tzZ * txX - tzX * txZ, nz = tzX * txY - tzY * txX;
        double inverseLength = 1 / Math.Sqrt(nx * nx + ny * ny + nz * nz);
        return new(new((float)worldX, (float)height, (float)worldZ), new((float)(nx * inverseLength), (float)(ny * inverseLength), (float)(nz * inverseLength)),
            txX * tzZ - tzX * txZ, tzX * txZ);
    }
}
