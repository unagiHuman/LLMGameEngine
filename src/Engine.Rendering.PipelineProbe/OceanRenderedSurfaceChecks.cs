using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly OceanGridDefinition RenderedFixtureGrid = new(3, 3, new(2, 2), Vector3.Zero);
    private static readonly RenderGeometryBounds RenderedFixtureBounds = new(new(-2, -1, -2), new(2, 1, 2));
    private const int RenderedSampleWidth = 9, RenderedSampleHeight = 7;

    internal static void OceanRenderedSurfaceCpuChecks()
    {
        var grid = RenderedFixtureGrid; var vertices = RenderedFixtureVertices(0);
        Vector2[] endpoints = [Vector2.Zero, Vector2.UnitX, Vector2.UnitY, Vector2.One];
        int[] indices = [0, 2, 6, 8];
        bool boundary = true;
        for (int i = 0; i < endpoints.Length; i++)
        {
            var sampled = OceanGeometrySurfaceSampling.Interpolate(vertices, grid, endpoints[i]);
            boundary &= Vector3.Distance(sampled.Position, vertices[indices[i]].Position) < 1e-6f
                && Vector3.Distance(sampled.Normal, vertices[indices[i]].Normal) < 1e-6f;
        }
        Check("ocean-rendered-cpu-boundary", boundary, "Inclusive UV0/1 chooses the last valid cell without loading a nonexistent endpoint.");
        var lower = OceanGeometrySurfaceSampling.Interpolate(vertices, grid, new(.125f, .125f));
        var upper = OceanGeometrySurfaceSampling.Interpolate(vertices, grid, new(.375f, .375f));
        Vector3 lowerPosition = .5f * vertices[0].Position + .25f * vertices[3].Position + .25f * vertices[1].Position;
        Vector3 upperPosition = .25f * vertices[1].Position + .25f * vertices[3].Position + .5f * vertices[4].Position;
        Vector3 lowerNormal = Vector3.Normalize(.5f * vertices[0].Normal + .25f * vertices[3].Normal + .25f * vertices[1].Normal);
        Vector3 upperNormal = Vector3.Normalize(.25f * vertices[1].Normal + .25f * vertices[3].Normal + .5f * vertices[4].Normal);
        Check("ocean-rendered-cpu-both-triangles", Vector3.Distance(lower.Position, lowerPosition) < 1e-6f
            && Vector3.Distance(upper.Position, upperPosition) < 1e-6f
            && Vector3.Distance(lower.Normal, lowerNormal) < 1e-6f && Vector3.Distance(upper.Normal, upperNormal) < 1e-6f,
            "Independent explicit vertex weights select both published triangles and normalize their interpolated vertex normals.");
        Vector2 offKnot = new(.125f, .25f);
        var triangle = OceanGeometrySurfaceSampling.Interpolate(vertices, grid, offKnot);
        Check("ocean-rendered-cpu-triangle-not-continuous", Vector3.Distance(triangle.Position, RenderedFixtureVertex(offKnot, 0).Position) > .01f,
            "The diagnostic returns the rendered triangle rather than silently reevaluating the continuous quadratic source.");
        double motionDifference = 0;
        for (int y = 0; y < RenderedSampleHeight; y++) for (int x = 0; x < RenderedSampleWidth; x++)
        {
            var uv = new Vector2((float)x / (RenderedSampleWidth - 1), (float)y / (RenderedSampleHeight - 1));
            var sampled = OceanGeometrySurfaceSampling.Interpolate(vertices, grid, uv);
            motionDifference = Math.Max(motionDifference, Vector3.Distance(sampled.Position,
                GeometryDeformationMotionAuthoring.InterpolatePrevious(vertices, grid.Width, grid.Height, uv)));
        }
        Check("ocean-rendered-cpu-motion-topology", motionDifference < 1e-6, "Current surface sampling and the existing prior-vertex Motion diagnostic use the same indexed-grid topology.");
        Vector2[] invalidUvs = [new(-.001f, .5f), new(1.001f, .5f), new(float.NaN, .5f), new(.5f, float.PositiveInfinity)];
        for (int i = 0; i < invalidUvs.Length; i++)
        {
            var uv = invalidUvs[i];
            Reject("ocean-rendered-cpu-invalid-uv-" + i, () => OceanGeometrySurfaceSampling.Interpolate(vertices, grid, uv));
        }
        Reject("ocean-rendered-cpu-count", () => OceanGeometrySurfaceSampling.Interpolate(vertices[..^1], grid, Vector2.Zero));
        var zeroNormals = vertices.Select(vertex => vertex with { Normal = Vector3.Zero }).ToArray();
        Reject("ocean-rendered-cpu-degenerate-normal", () => OceanGeometrySurfaceSampling.Interpolate(zeroNormals, grid, new(.125f, .125f)));
        var overflowNormals = vertices.Select(vertex => vertex with { Normal = new Vector3(float.MaxValue) }).ToArray();
        Reject("ocean-rendered-cpu-overflow-normal", () => OceanGeometrySurfaceSampling.Interpolate(overflowNormals, grid, new(.125f, .125f)));

        var owner = new ColorPipelineBuilder();
        var stream = owner.StorageBuffer("rendered-fixture-vertices", grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead);
        var sourceBuilder = new RenderShaderBuilder(RenderShaderKind.Compute);
        var source = sourceBuilder.Build("renderedFixtureSource", sourceBuilder.Graph.Constant(Vector4.Zero));
        var geometry = new OceanGeometryComposition(grid, "rendered-fixture", "rendered-source", RenderedFixtureBounds, source, stream);
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph; var parameter = g.Input<ShaderFloat2>("uv");
        var first = geometry.SampleRenderedSurface(b, parameter, "firstRendered");
        var second = geometry.SampleRenderedSurface(b, parameter, "secondRendered");
        var definition = b.BuildComputePair("renderedFixtureReader", new("position", RenderedPack(b, "renderedPosition", first.Position)),
            new("normal", RenderedPack(b, "renderedNormal", second.Normal)));
        Check("ocean-rendered-api-declaration", ComputeShaderAuthoring.Generate(definition.Program).Success
            && first.Position.Semantic == ShaderSemantic.None && first.Normal.Semantic == ShaderSemantic.None
            && definition.Program.NativeFunctions.Count(function => function.Name.StartsWith("oceanRendered", StringComparison.Ordinal)) == 5
            && definition.Program.Resources.Length == 2 && definition.HistoryClockUniforms.Count == 0,
            "Two explicit samplers reuse five pure Native contracts and bind only the current vertex stream, without allocating state or declaring a clock.");
        var restored = ShaderProgram.ParseJson(definition.Program.CanonicalJson);
        Check("ocean-rendered-api-ir-roundtrip", restored.CanonicalJson == definition.Program.CanonicalJson
            && restored.IrSha256 == definition.Program.IrSha256, "The typed raw-texel triangle reader uses the existing owned IR and exact roundtrip.");
        var explicitWorld = new RenderShaderBuilder(RenderShaderKind.Compute);
        var tagged = geometry.SampleRenderedSurface(explicitWorld, explicitWorld.Graph.Constant(Vector2.Zero), space: OceanGeometrySampleSpace.IdentityWorld);
        Check("ocean-rendered-api-explicit-identity-world", tagged.Position.Semantic == ShaderSemantic.WorldPosition
            && tagged.Normal.Semantic == ShaderSemantic.WorldNormal,
            "World tags require the caller's explicit identity-instance convention; the default remains generated numerical coordinates.");
        void DeclarationReject(string name, Action action)
        {
            try { action(); throw new RenderContractException("VERIFY_REJECTION_" + name); }
            catch (ShaderBuildException error) { Check(name, true, error.Diagnostic.Code); }
            catch (RenderContractException error) when (!error.Code.StartsWith("VERIFY_REJECTION_", StringComparison.Ordinal)) { Check(name, true, error.Code); }
        }
        var local = new RenderShaderBuilder(RenderShaderKind.Compute); var foreign = new RenderShaderBuilder(RenderShaderKind.Compute);
        DeclarationReject("ocean-rendered-api-expression-owner", () => geometry.SampleRenderedSurface(local, foreign.Graph.Constant(Vector2.Zero)));
        DeclarationReject("ocean-rendered-api-uv-semantic", () => geometry.SampleRenderedSurface(local, local.Graph.Input<ShaderFloat2>("taggedUv", ShaderSemantic.WorldPosition)));
        DeclarationReject("ocean-rendered-api-space", () => geometry.SampleRenderedSurface(local, local.Graph.Constant(Vector2.Zero), space: (OceanGeometrySampleSpace)99));
        DeclarationReject("ocean-rendered-api-prefix", () => geometry.SampleRenderedSurface(local, local.Graph.Constant(Vector2.Zero), "bad-prefix"));
        foreach (var kind in new[] { RenderShaderKind.Color, RenderShaderKind.Material })
        {
            var wrongStage = new RenderShaderBuilder(kind);
            DeclarationReject("ocean-rendered-api-stage-" + kind, () => geometry.SampleRenderedSurface(wrongStage, wrongStage.Graph.Constant(Vector2.Zero)));
        }
    }

    private static int OceanRenderedSurfaceRun(string[] args)
    {
        var options = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || gpu && (!options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders"))) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            OceanRenderedSurfaceCpuChecks();
            if (gpu)
            {
                using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                OceanRenderedSurfaceGpu(cooker, options["--shaders"], report);
                OceanSurfaceModifierGpu(cooker, options["--shaders"], report);
                report.GpuStatus = "passed";
                Check("ocean-rendered-gpu-reclaimed", report.Teardowns.All(teardown => teardown.Created == teardown.Destroyed
                    && teardown.Live == 0 && teardown.AllocationBytes == 0), "The focused geometry and reader owner reclaims its tracked resources.");
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json"));
        return report.Status == "passed" ? 0 : 1;
    }

    private static void OceanRenderedSurfaceGpu(ShaderDevelopmentCooker cooker, string shaders, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(64, 48, 64, 48);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var camera = ForwardCamera.Create(new(2.5f, 3, 3.5f), Vector3.Zero, new(-3, 8, 4), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, 4f / 3, .1f, 30); projection.M22 *= -1;
        camera = camera with { ViewProjection = Matrix4x4.CreateLookAt(camera.Eye, Vector3.Zero, Vector3.UnitY) * projection };
        var scene = new RenderSceneBuilder().AddMesh(OceanGeometryAuthoring.CreateGeometry(RenderedFixtureGrid, "rendered-grid"))
            .AddOpaqueMaterial("rendered-material", new(.06f, .2f, .3f, 1), 0, .25f)
            .AddInstance("rendered-water", "rendered-grid", "rendered-material", Matrix4x4.Identity, 1, false)
            .AddCamera("view", camera).BuildFrame(Input(report.BuildHash).Binding, "view", shadowEnabled: false, instanced: false);
        var input = scene.ToForwardFrameInput(); var job = new RenderAuthoringJob(cooker);
        using var session = job.CreateSession(paths, settings, effects);
        OceanGeometryComposition? geometry = null; RenderShaderParameter<ShaderFloat>? geometryTime = null;
        RenderStorageBuffer? positionOutput = null, normalOutput = null;
        try
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, composer =>
            {
                geometry = OceanGeometryAuthoring.Build(composer, RenderedFixtureGrid, "rendered-grid", "rendered-geometry", RenderedFixtureBounds,
                    (builder, uv) => { var surface = RenderedFixtureSurface(builder, uv, out var time); geometryTime = time; return surface; });
                var forward = composer.Forward("rendered-scene", "world", "view");
                positionOutput = composer.Resources.StorageBuffer("rendered-position", new(RenderedSampleWidth, RenderedSampleHeight));
                normalOutput = composer.Resources.StorageBuffer("rendered-normal", positionOutput.Extent);
                var reader = new RenderShaderBuilder(RenderShaderKind.Compute); var graph = reader.Graph;
                graph.EnsureNative(new("renderedSampleUv", ShaderValueType.Float2, ShaderSemantic.None,
                    [new("invocation", ShaderValueType.Float2)],
                    "floor(invocation*float2(9.0,7.0))/float2(8.0,6.0)", [ShaderStage.Compute], ["float32"]));
                var uv = graph.Call<ShaderFloat2>("renderedSampleUv", null, ShaderValue.From(graph.Input<ShaderFloat2>("uv")));
                var sampled = geometry.SampleRenderedSurface(reader, uv);
                composer.ComputePair("rendered-sample", reader.BuildComputePair("renderedSampleMain",
                    new("position", RenderedPack(reader, "renderedPositionRecord", sampled.Position)),
                    new("normal", RenderedPack(reader, "renderedNormalRecord", sampled.Normal))),
                    new("position", positionOutput), new("normal", normalOutput));
                var display = new RenderShaderBuilder(); var dg = display.Graph; var screen = dg.Input<ShaderFloat2>("uv");
                var position = dg.Sample(display.Buffer("position", positionOutput, TextureFilter.Nearest), screen, dg.Constant(0f));
                var normal = dg.Sample(display.Buffer("normal", normalOutput, TextureFilter.Nearest), screen, dg.Constant(0f));
                dg.EnsureNative(new("renderedDisplay", ShaderValueType.Float4, ShaderSemantic.LinearColor,
                    [new("p", ShaderValueType.Float4), new("n", ShaderValueType.Float4)],
                    "float4(0.25+0.2*abs(p.xyz)+0.1*n.xyz,1.0)", [ShaderStage.Compute], ["float32"]));
                return composer.Color("rendered-display", forward.Color,
                    display.Build("renderedDisplayMain", dg.Call<ShaderFloat4>("renderedDisplay", null, ShaderValue.From(position), ShaderValue.From(normal))));
            }, RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied, report);
            Check("ocean-rendered-gpu-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(diagnostic => diagnostic.Code + ":" + diagnostic.Message)));
            float[]? previousPositions = null;
            foreach (float time in new[] { 0f, .37f })
            {
                if (time != 0) job.SetParameters(session, session.Revision, "user-" + geometry!.PassId, geometry.Shader.WithParameter(geometryTime!, time));
                session.Draw(input);
                var packed = session.ReadPipelineTensor(geometry!.Vertices.ResourceId);
                var currentVertices = new ForwardVertex[RenderedFixtureGrid.VertexCount];
                double vertexError = 0;
                for (int i = 0; i < currentVertices.Length; i++)
                {
                    int offset = i * 8;
                    currentVertices[i] = new(new(packed[offset], packed[offset + 1], packed[offset + 2]),
                        new(packed[offset + 3], packed[offset + 4], packed[offset + 5]), new(packed[offset + 6], packed[offset + 7]));
                    var expected = RenderedFixtureVertex(new((float)(i % 3) / 2, (float)(i / 3) / 2), time);
                    vertexError = Math.Max(vertexError, Math.Max(Vector3.Distance(expected.Position, currentVertices[i].Position), Vector3.Distance(expected.Normal, currentVertices[i].Normal)));
                }
                var positions = session.ReadPipelineTensor(positionOutput!.ResourceId); var normals = session.ReadPipelineTensor(normalOutput!.ResourceId);
                double positionError = 0, normalError = 0, unitError = 0;
                for (int y = 0; y < RenderedSampleHeight; y++) for (int x = 0; x < RenderedSampleWidth; x++)
                {
                    var expected = OceanGeometrySurfaceSampling.Interpolate(currentVertices, RenderedFixtureGrid,
                        new((float)x / (RenderedSampleWidth - 1), (float)y / (RenderedSampleHeight - 1)));
                    int offset = (y * RenderedSampleWidth + x) * 4;
                    var actualPosition = new Vector3(positions[offset], positions[offset + 1], positions[offset + 2]);
                    var actualNormal = new Vector3(normals[offset], normals[offset + 1], normals[offset + 2]);
                    positionError = Math.Max(positionError, Vector3.Distance(actualPosition, expected.Position));
                    normalError = Math.Max(normalError, Vector3.Distance(actualNormal, expected.Normal));
                    unitError = Math.Max(unitError, Math.Abs(actualNormal.Length() - 1));
                }
                string suffix = time.ToString("R", CultureInfo.InvariantCulture);
                Check("ocean-rendered-gpu-oracle-" + suffix, vertexError < 2e-5 && positionError < 2e-5 && normalError < 2e-5 && unitError < 2e-5
                    && packed.All(float.IsFinite) && positions.All(float.IsFinite) && normals.All(float.IsFinite),
                    "Nine generated vertices and all 63 endpoint/interior triangle samples versus independent CPU interpolation: vertex="
                    + vertexError.ToString("R", CultureInfo.InvariantCulture) + ", position=" + positionError.ToString("R", CultureInfo.InvariantCulture)
                    + ", normal=" + normalError.ToString("R", CultureInfo.InvariantCulture));
                if (previousPositions is not null) Check("ocean-rendered-gpu-current-producer", !previousPositions.SequenceEqual(positions),
                    "The updated generated stream reaches the reader in the same successful frame, rather than reading previous vertices or reevaluating another clock.");
                previousPositions = positions;
            }
            int cooks = cooker.CookCount; long created = session.Resources().Created;
            var ordinary = session.Draw(input);
            Check("ocean-rendered-gpu-ordinary", ordinary.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }
                && cooker.CookCount == cooks && session.Resources().Created == created,
                "Ordinary drawing creates no Cook/resource or image/tensor transfer; the fixture's prior reads are explicit diagnostics.");
            Check("ocean-rendered-gpu-small-outputs", positionOutput!.Extent == new RenderBufferExtent(RenderedSampleWidth, RenderedSampleHeight)
                && positionOutput.Lifetime == RenderResourceLifetime.Retained && normalOutput!.Lifetime == RenderResourceLifetime.Retained
                && session.InspectColorHistory().Length == 0,
                "Two 9x7 retained RGBA32F outputs exercise the reader without adding screen fields or History.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }

    private static ShaderExpr<ShaderFloat4> RenderedPack(RenderShaderBuilder builder, string name, ShaderExpr<ShaderFloat3> value)
    {
        builder.Graph.EnsureNative(new(name, ShaderValueType.Float4, ShaderSemantic.None,
            [new("value", ShaderValueType.Float3, value.Semantic)], "float4(value,1.0)", [ShaderStage.Compute], ["float32"]));
        return builder.Graph.Call<ShaderFloat4>(name, null, ShaderValue.From(value));
    }

    private static OceanSurfaceExpressions RenderedFixtureSurface(RenderShaderBuilder builder, ShaderExpr<ShaderFloat2> uv,
        out RenderShaderParameter<ShaderFloat> time)
    {
        var graph = builder.Graph; time = builder.Uniform("renderedFixtureTime", 0f);
        graph.EnsureNative(new("renderedFixtureRest", ShaderValueType.Float3, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2)], "float3((uv.x-0.5)*2.0,0.0,(uv.y-0.5)*2.0)", [ShaderStage.Compute], ["float32"]));
        var rest = graph.Call<ShaderFloat3>("renderedFixtureRest", null, ShaderValue.From(uv));
        ShaderNativeParameter[] args = [new("p", ShaderValueType.Float3), new("time", ShaderValueType.Float)];
        void Function(string name, string expression) => graph.EnsureNative(new(name, ShaderValueType.Float3, ShaderSemantic.None,
            args, expression, [ShaderStage.Compute], ["float32"]));
        Function("renderedFixturePosition", "float3(p.x+0.08*p.z+0.03*time,0.2*p.x*p.x+0.1*p.x*p.z-0.15*p.z*p.z+time*(0.1+0.05*p.x),p.z-0.06*p.x-0.04*time)");
        Function("renderedFixtureTangentX", "float3(1.0,0.4*p.x+0.1*p.z+0.05*time,-0.06)");
        Function("renderedFixtureTangentZ", "float3(0.08,0.1*p.x-0.3*p.z,1.0)");
        ShaderValue[] values = [ShaderValue.From(rest), ShaderValue.From(time.Expression)];
        return new(graph.Call<ShaderFloat3>("renderedFixturePosition", null, values),
            graph.Call<ShaderFloat3>("renderedFixtureTangentX", null, values), graph.Call<ShaderFloat3>("renderedFixtureTangentZ", null, values));
    }

    private static ForwardVertex[] RenderedFixtureVertices(float time)
        => Enumerable.Range(0, RenderedFixtureGrid.VertexCount)
            .Select(index => RenderedFixtureVertex(new((float)(index % 3) / 2, (float)(index / 3) / 2), time)).ToArray();

    private static ForwardVertex RenderedFixtureVertex(Vector2 uv, float time)
    {
        double x = ((double)uv.X - .5) * 2, z = ((double)uv.Y - .5) * 2, t = time;
        var position = new Vector3((float)(x + .08 * z + .03 * t),
            (float)(.2 * x * x + .1 * x * z - .15 * z * z + t * (.1 + .05 * x)), (float)(z - .06 * x - .04 * t));
        var tangentX = new Vector3(1, (float)(.4 * x + .1 * z + .05 * t), -.06f);
        var tangentZ = new Vector3(.08f, (float)(.1 * x - .3 * z), 1);
        return new(position, Vector3.Normalize(Vector3.Cross(tangentZ, tangentX)), uv);
    }
}
