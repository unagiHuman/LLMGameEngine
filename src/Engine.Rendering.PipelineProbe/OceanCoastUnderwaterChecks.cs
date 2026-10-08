using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly Matrix4x4 CoastWorldTransform = Matrix4x4.CreateRotationY(.23f);
    private static readonly Vector3 CoastWorldX = Vector3.TransformNormal(Vector3.UnitX, CoastWorldTransform), CoastWorldZ = Vector3.TransformNormal(Vector3.UnitZ, CoastWorldTransform);

    private static WorldBathymetry CoastBathymetry(WorldBathymetryBoundary boundary = WorldBathymetryBoundary.Clamp)
    {
        float angle = .57f; var u = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
        var v = new Vector3(-MathF.Sin(angle), 0, MathF.Cos(angle));
        var domain = new WorldBathymetryDomain { Origin = -u * 8 - v * 7, AxisU = u, AxisV = v, Size = new(16, 14), Boundary = boundary };
        var values = new float[5 * 4];
        for (int y = 0; y < 4; y++) for (int x = 0; x < 5; x++)
        { float a = x / 4f, b = y / 3f; values[y * 5 + x] = .05f + 3 * a + .5f * b + .4f * a * b; }
        return WorldBathymetry.Create(5, 4, values, domain);
    }

    private static RenderSceneFrame OceanCopyScene(RenderSceneFrame original, ForwardCamera? camera = null, Matrix4x4? waterWorld = null)
    {
        var input = original.ToForwardFrameInput(); var b = new RenderSceneBuilder();
        foreach (var mesh in input.Scene.Meshes) b.AddMesh(mesh);
        foreach (var material in input.Scene.Materials) b.AddMaterial(material);
        foreach (var instance in input.Scene.Instances)
            b.AddInstance("copy-" + instance.ObjectId, input.Scene.Meshes[instance.MeshIndex].Id,
                input.Scene.Materials[instance.MaterialIndex].Id, instance.ObjectId == 1 && waterWorld.HasValue ? waterWorld.Value : instance.World,
                instance.ObjectId, instance.CastShadow);
        b.AddCamera("view", camera ?? input.Scene.Camera);
        return b.BuildFrame(input.Binding, "view", shadowEnabled: false, instanced: false);
    }

    private static Vector3 CoastRest(OceanFftDefinition fft, Vector2 uv)
        => fft.Settings.Origin + new Vector3((uv.X - .5f) * fft.Settings.Size.X, 0, (uv.Y - .5f) * fft.Settings.Size.Y);
    private static Vector3 CoastWorld(Vector3 local) => CoastWorldX * local.X + Vector3.UnitY * local.Y + CoastWorldZ * local.Z;
    private static float CoastIndependentFactor(float d)
    { double t = Math.Clamp(d / 4d, 0, 1); return (float)(t * t * (3 - 2 * t)); }
    private static Vector3 CoastDftPosition(OceanFftDefinition fft, WorldBathymetry source, Vector2 uv, float time)
    {
        var rest = CoastRest(fft, uv); var full = fft.Evaluate(uv, time).Position;
        return rest + (full - rest) * CoastIndependentFactor(source.Sample(CoastWorld(rest)));
    }
    private static ForwardVertex CoastExpected(OceanFftDefinition fft, WorldBathymetry source, Vector2 uv, float time)
    {
        var rest = CoastRest(fft, uv); var full = fft.Evaluate(uv, time); var sample = source.SampleWithGradient(CoastWorld(rest));
        float factor = CoastIndependentFactor(sample.Depth), t = sample.Depth / 4f;
        float derivative = t is > 0 and < 1 ? 6 * t * (1 - t) / 4 : 0;
        var displacement = full.Position - rest;
        // DFT's analytic height derivatives are recovered from its independent unit normal.
        var tx = new Vector3(1, -full.Normal.X / full.Normal.Y * factor, 0)
            + displacement * (derivative * Vector3.Dot(sample.WorldGradient, CoastWorldX));
        var tz = new Vector3(0, -full.Normal.Z / full.Normal.Y * factor, 1)
            + displacement * (derivative * Vector3.Dot(sample.WorldGradient, CoastWorldZ));
        return new(rest + displacement * factor, Vector3.Normalize(Vector3.Cross(tz, tx)), uv);
    }

    private static void OceanCoastGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var source = CoastBathymetry(); var bytes = source.Save(); var loaded = WorldBathymetry.Load(bytes);
        bytes[^1] ^= 1;
        Check("ocean-coast-owned-source-bits", loaded.Save().SequenceEqual(source.Save()) && loaded.ContentSha256 == source.ContentSha256
            && loaded.Texture.Rgba.SequenceEqual(source.Texture.Rgba), "Bathymetry owns caller storage and round-trips domain plus every depth bit.");
        var recipe = PriorityFft(n: 16, chop: 0); float cpuError = 0, nontrivialDerivative = 0;
        foreach (var uv in new[] { new Vector2(.23f, .31f), new Vector2(.52f, .47f), new Vector2(.73f, .62f) })
        {
            const float h = .001f; var expected = CoastExpected(recipe, source, uv, .37f);
            var px = (CoastDftPosition(recipe, source, uv + new Vector2(h / recipe.Settings.Size.X, 0), .37f)
                - CoastDftPosition(recipe, source, uv - new Vector2(h / recipe.Settings.Size.X, 0), .37f)) / (2 * h);
            var pz = (CoastDftPosition(recipe, source, uv + new Vector2(0, h / recipe.Settings.Size.Y), .37f)
                - CoastDftPosition(recipe, source, uv - new Vector2(0, h / recipe.Settings.Size.Y), .37f)) / (2 * h);
            cpuError = MathF.Max(cpuError, Vector3.Distance(expected.Normal, Vector3.Normalize(Vector3.Cross(pz, px))));
            var full = recipe.Evaluate(uv, .37f); float f = CoastIndependentFactor(source.Sample(CoastWorld(CoastRest(recipe, uv))));
            var missingProduct = Vector3.Normalize(new Vector3(full.Normal.X / full.Normal.Y * f, 1, full.Normal.Z / full.Normal.Y * f));
            nontrivialDerivative = MathF.Max(nontrivialDerivative, Vector3.Distance(expected.Normal, missingProduct));
        }
        Check("ocean-coast-independent-product-rule", cpuError < .001f && nontrivialDerivative > .00001f,
            "Rotated depth domain and explicit rigid world basis; independent damped-position differences check product-rule normals: max=" + cpuError.ToString("R", CultureInfo.InvariantCulture));
        var domain = source.Domain; var outside = domain.Origin - domain.AxisU;
        var clamp = source.SampleWithGradient(outside);
        Check("ocean-coast-boundary-gradient", MathF.Abs(Vector3.Dot(clamp.WorldGradient, domain.AxisU)) < .00001f
            && CoastBathymetry(WorldBathymetryBoundary.Dry).SampleWithGradient(outside) == new WorldBathymetrySample(0, Vector3.Zero),
            "Outside Clamp has no outward derivative and Dry has zero depth/gradient.");

        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(OceanWidth, OceanHeight, OceanWidth, OceanHeight); var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var scene = OceanCopyScene(WaterScene(report.BuildHash, recipe), waterWorld: CoastWorldTransform);
        var input = scene.ToForwardFrameInput(); var job = new RenderAuthoringJob(cooker);
        using var session = job.CreateSession(paths, settings, effects); OceanFftFieldComposition? field = null; OceanGeometryComposition? coast = null; WaterFoamComposition? foam = null;
        RenderColor Compose(RenderAuthoringComposer c, bool invalid = false)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended); field = recipe.ComposeFields(c, "fft");
            if (invalid) new WorldBathymetryDomain { AxisU = Vector3.Zero }.Validate();
            coast = OceanGeometryAuthoring.Build(c, recipe.Grid, "water", "coast", recipe.Bounds, (b, uv) =>
            {
                var g = b.Graph; var surface = field.SampleSurface(b, uv); var rest = CoastRestExpression(g, uv, recipe);
                var world = CoastWorldExpression(g, rest);
                return WorldBathymetryAuthoring.AttenuateSurface(b, source, world, surface, rest, fullWaveDepth: 4, worldAxisX: CoastWorldX, worldAxisZ: CoastWorldZ);
            });
            foam = WaterFoamAuthoring.Build(c, "shore", (b, uv, world) => WorldBathymetryAuthoring.ShoreFoamSource(b, source, world, foamDepth: 4),
                new WaterFoamOptions { Resolution = 16, Origin = new(-4, 0, -3), Size = new(8, 6) });
            var view = c.Deferred("waterGeometry", "world", "view", WaterBaseLighting("waterSceneColour", layout: RenderGBufferLayout.StandardHalf),
                memoryBudget: RenderDeferredPipelineDefinition.MaximumMemoryBudget, guideStorage: RenderDeferredGuideStorage.GBufferImage,
                layers: [new("background", RenderSceneSelection.Exclude(1), WaterBaseLighting("waterOpaqueColour", layout: RenderGBufferLayout.StandardHalf))]);
            return WaterSurfaceAuthoring.Build(c, view, view.Layers["background"], "water", accumulatedFoam: foam, options: new() { FoamStrength = 0 }).Color;
        }
        try
        {
            var apply = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => Compose(c), RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(apply, report); Check("ocean-coast-public-apply", apply.Applied, string.Join(';', apply.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            double maximum = 0;
            foreach (float time in new[] { 0f, .37f })
            {
                job.SetParameters(session, session.Revision, "user-" + field!.TimePassId, recipe.WithTime(time)); session.Draw(input);
                var vertices = session.ReadPipelineTensor(coast!.Vertices.ResourceId); int cells = recipe.GridResolution;
                foreach (var point in new[] { (0, 0), (cells, 0), (0, cells), (cells, cells), (1, 3), (cells / 2, cells / 2), (cells - 2, cells - 1) })
                {
                    var expected = CoastExpected(recipe, source, new((float)point.Item1 / cells, (float)point.Item2 / cells), time);
                    float[] value = [expected.Position.X, expected.Position.Y, expected.Position.Z, expected.Normal.X, expected.Normal.Y, expected.Normal.Z, expected.Uv.X, expected.Uv.Y];
                    int offset = (point.Item2 * recipe.Grid.Width + point.Item1) * 8;
                    for (int i = 0; i < 8; i++) maximum = Math.Max(maximum, Math.Abs(vertices[offset + i] - value[i]));
                }
                Check("ocean-coast-sparse-dft-" + time.ToString(CultureInfo.InvariantCulture), vertices.All(float.IsFinite) && maximum < .001,
                    "Actual FFT → public surface → depth product rule → guarded geometry against independent DFT: max=" + maximum.ToString("R", CultureInfo.InvariantCulture));
            }
            var capture = session.Capture(input); var acceptedVertices = session.ReadPipelineTensor(coast!.Vertices.ResourceId); var owned = job.SaveCurrent(session);
            File.WriteAllBytes(Path.Combine(output, "coast.dpv"), owned); PngCapture.Write(Path.Combine(output, "coast.png"), capture.ColorRgba, OceanWidth, OceanHeight);
            using (var cold = DevelopmentPipelinePackage.Load(owned).CreateRenderer())
            {
                try
                {
                    var coldFrame = cold.CaptureComposition(scene, "world"); var coldVertices = cold.ReadPipelineTensor(coast.Vertices.ResourceId);
                    Check("ocean-coast-owned-cold", coldFrame.ColorRgba.SequenceEqual(capture.ColorRgba)
                        && MemoryMarshal.AsBytes(coldVertices.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(acceptedVertices.AsSpan()))
                        && cold.ReadPipelineTensor(foam!.Field.ResourceId).Where((_, i) => i % 4 == 0).All(v => v == 0),
                        "Compiler-free owned restore preserves world asset/geometry and begins with empty world foam History.");
                }
                finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
            }
            long generation = session.InspectColorHistory().Single().Generation;
            job.SetParameters(session, session.Revision, foam!.PassId, foam.WithTime(.1f)); session.Draw(input); var coverage = session.ReadPipelineTensor(foam.Field.ResourceId);
            Check("ocean-coast-world-shore-foam", coverage.All(float.IsFinite) && coverage.Where((_, i) => i % 4 == 0).Any(v => v > .001f)
                && session.InspectColorHistory().Single().Generation == generation, "View-independent authored world depth injects bounded shoreline foam.");
            var moved = OceanCopyScene(WaterScene(report.BuildHash, recipe, .5f), waterWorld: CoastWorldTransform);
            session.Draw(moved.ToForwardFrameInput());
            Check("ocean-coast-world-shore-camera-idempotent", coverage.SequenceEqual(session.ReadPipelineTensor(foam.Field.ResourceId)), "Changing camera at the same foam clock retains the world field bit for bit.");
            var before = session.Capture(input); owned = job.SaveCurrent(session); long revision = session.Revision;
            var invalid = job.TryApply(session, revision, scene, "world", settings, effects, c => Compose(c, true), RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(invalid, report); Check("ocean-coast-invalid-old-retained", !invalid.Applied && invalid.Diagnostics.Any(d => d.Code == "WORLD_BATHYMETRY_DOMAIN")
                && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(owned) && session.Capture(input).ColorRgba.SequenceEqual(before.ColorRgba), "Invalid authored bathymetry cannot replace accepted saved values or warm output.");
            var ordinary = session.Draw(input); Check("ocean-coast-ordinary", ordinary.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Ordinary coast/shore display transfers no image or tensor.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }

    private static ShaderExpr<ShaderFloat3> CoastRestExpression(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> uv, OceanFftDefinition fft)
    {
        g.RegisterNative(new("coastRest", ShaderValueType.Float3, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("origin", ShaderValueType.Float3)],
            "origin+float3((uv.x-0.5)*size.x,0,(uv.y-0.5)*size.y)", [ShaderStage.Compute], ["float32"]));
        return g.Call<ShaderFloat3>("coastRest", null, ShaderValue.From(uv), ShaderValue.From(g.Constant(fft.Settings.Size)), ShaderValue.From(g.Constant(fft.Settings.Origin)));
    }
    private static ShaderExpr<ShaderFloat3> CoastWorldExpression(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> rest)
    {
        g.RegisterNative(new("coastWorld", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("p", ShaderValueType.Float3), new("x", ShaderValueType.Float3), new("z", ShaderValueType.Float3)], "p.x*x+float3(0,p.y,0)+p.z*z", [ShaderStage.Compute], ["float32"]));
        return g.Call<ShaderFloat3>("coastWorld", null, ShaderValue.From(rest), ShaderValue.From(g.Constant(CoastWorldX)), ShaderValue.From(g.Constant(CoastWorldZ)));
    }

    private static void OceanUnderwaterGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        foreach (var pair in new[] { (UnderwaterFeature.DeformedExit, "UNDERWATER_DEFORMED_EXIT_UNSUPPORTED"),
            (UnderwaterFeature.SurfaceTotalInternalReflection, "UNDERWATER_TIR_UNSUPPORTED"),
            (UnderwaterFeature.MultipleWaterLayers, "UNDERWATER_MULTIPLE_LAYERS_UNSUPPORTED"), (UnderwaterFeature.PhysicalCaustics, "UNDERWATER_PHYSICAL_CAUSTICS_UNSUPPORTED") })
        {
            string? code = null; try { UnderwaterAuthoring.RequireFeatures(pair.Item1); } catch (RenderContractException error) { code = error.Message; }
            Check("ocean-underwater-required-" + pair.Item1, code == pair.Item2, "Unsupported required surface physics is rejected specifically: " + code);
        }
        var options = new UnderwaterOptions { ExtinctionPerWorldUnit = new(.35f, .08f, .035f), ScatteringColour = new(.01f, .12f, .18f), MaximumDistanceWorldUnits = 20 };
        var scalar = UnderwaterAuthoring.Evaluate(Vector4.One, new(0, -1, 0), new(0, -.9f, 0), Vector3.UnitY, 10, options);
        double expectedScalar = Math.Exp(-.35 * .9) + .01 * (1 - Math.Exp(-.35 * .9));
        Check("ocean-underwater-cpu-plane-exit", Math.Abs(scalar.X - expectedScalar) < .000001, "Upward near-plane ray clips to the mean-plane exit instead of its scene endpoint.");
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(OceanWidth, OceanHeight, OceanWidth, OceanHeight); var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var recipe = PriorityFft(n: 16, chop: 0); var original = WaterScene(report.BuildHash, recipe);
        var eye = new Vector3(1.8f, -.55f, 6.5f); var target = new Vector3(0, -.2f, 0);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3.1f, (float)OceanWidth / OceanHeight, .1f, 30); projection.M22 *= -1;
        var camera = original.Camera with { Eye = eye, ViewDirection = Vector3.Normalize(eye - target), ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection };
        var scene = OceanCopyScene(original, camera); var input = scene.ToForwardFrameInput(); var job = new RenderAuthoringJob(cooker);
        using var session = job.CreateSession(paths, settings, effects); UnderwaterComposition? underwater = null; RenderColor? incoming = null;
        RenderColor Compose(RenderAuthoringComposer c, UnderwaterOptions values)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended); recipe.Compose(c, "fft", "water");
            var view = c.Deferred("waterGeometry", "world", "view", WaterBaseLighting("waterSceneColour", layout: RenderGBufferLayout.StandardHalf),
                memoryBudget: RenderDeferredPipelineDefinition.MaximumMemoryBudget, guideStorage: RenderDeferredGuideStorage.GBufferImage,
                layers: [new("background", RenderSceneSelection.Exclude(1), WaterBaseLighting("waterOpaqueColour", layout: RenderGBufferLayout.StandardHalf))]);
            incoming = view.Layers["background"].Color;
            underwater = UnderwaterAuthoring.Build(c, incoming, view.Layers["background"].Depth, "underwater", values); return underwater.Output;
        }
        try
        {
            var apply = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => Compose(c, options), RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(apply, report); Check("ocean-underwater-public-apply", apply.Applied, string.Join(';', apply.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var capture = session.Capture(input); var actual = session.ReadPipelineTensor(underwater!.Output.ResourceId);
            var colors = session.ReadPipelineTensor(incoming!.ResourceId); var depth = session.ReadDeferredLayerGBuffer("background", "depth").Values;
            Matrix4x4.Invert(camera.ViewProjection, out var inverse); double maximum = 0; int exits = 0, covered = 0;
            Vector3 World(int x, int y, float z)
            { var h = Vector4.Transform(new Vector4(2f * (x + .5f) / OceanWidth - 1, 2f * (y + .5f) / OceanHeight - 1, z, 1), inverse); return new Vector3(h.X, h.Y, h.Z) / h.W; }
            for (int y = 0; y < OceanHeight; y++) for (int x = 0; x < OceanWidth; x++)
            {
                int pixel = y * OceanWidth + x, offset = pixel * 4; var origin = World(x, y, 0); var direction = Vector3.Normalize(origin - eye);
                float distance = depth[pixel] == 1 ? options.MaximumDistanceWorldUnits : Math.Clamp(Vector3.Dot(World(x, y, depth[pixel]) - origin, direction), 0, options.MaximumDistanceWorldUnits);
                if (depth[pixel] < 1) covered++; if (direction.Y > 0 && origin.Y < 0 && -origin.Y / direction.Y < distance) exits++;
                var expected = UnderwaterAuthoring.Evaluate(new(colors[offset], colors[offset + 1], colors[offset + 2], colors[offset + 3]), eye, origin, direction, distance, options);
                float[] values = [expected.X, expected.Y, expected.Z, expected.W];
                for (int i = 0; i < 4; i++) maximum = Math.Max(maximum, Math.Abs(actual[offset + i] - values[i]));
            }
            Check("ocean-underwater-same-view-near-plane-oracle", actual.All(float.IsFinite) && maximum < .0002 && covered > 20 && exits > 20 && !actual.SequenceEqual(colors),
                "Actual excluded-water Depth/Color, submerged Eye and mean-plane exit agree with independent near-ray CPU transport: max=" + maximum.ToString("R", CultureInfo.InvariantCulture) + ", geometry=" + covered + ", exits=" + exits);
            var owned = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "underwater.dpv"), owned); PngCapture.Write(Path.Combine(output, "underwater.png"), capture.ColorRgba, OceanWidth, OceanHeight);
            using (var cold = DevelopmentPipelinePackage.Load(owned).CreateRenderer())
            { try { Check("ocean-underwater-owned-cold", cold.CaptureComposition(scene, "world").ColorRgba.SequenceEqual(capture.ColorRgba), "Compiler-free owned restore preserves selected layer, plane and optical values exactly."); } finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); } }
            int cooked = cooker.CookCount; long created = session.Resources().Created;
            job.SetParameters(session, session.Revision, underwater.PassId, underwater.WithOptics(Vector3.Zero, options.ScatteringColour, options.MaximumDistanceWorldUnits)); session.Draw(input);
            Check("ocean-underwater-zero-extinction", session.ReadPipelineTensor(underwater.Output.ResourceId).SequenceEqual(session.ReadPipelineTensor(incoming.ResourceId))
                && cooker.CookCount == cooked && session.Resources().Created == created, "Zero total extinction is identity through an ordinary value edit, with no Cook or native allocation.");
            job.SetParameters(session, session.Revision, underwater.PassId, underwater.WithOptics(options.ExtinctionPerWorldUnit, options.ScatteringColour, options.MaximumDistanceWorldUnits));
            session.Draw(original.ToForwardFrameInput());
            Check("ocean-underwater-above-identity", session.ReadPipelineTensor(underwater.Output.ResourceId).SequenceEqual(session.ReadPipelineTensor(incoming.ResourceId)), "Above-plane Eye is exact identity with nonzero optical coefficients.");
            var before = session.Capture(input); owned = job.SaveCurrent(session); long revision = session.Revision;
            var invalid = job.TryApply(session, revision, scene, "world", settings, effects, c => Compose(c, options with { RequiredFeatures = UnderwaterFeature.PhysicalCaustics }), RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(invalid, report); Check("ocean-underwater-invalid-old-retained", !invalid.Applied && invalid.Diagnostics.Any(d => d.Code == "UNDERWATER_PHYSICAL_CAUSTICS_UNSUPPORTED")
                && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(owned) && session.Capture(input).ColorRgba.SequenceEqual(before.ColorRgba), "A specifically unsupported required feature preserves the accepted values and image.");
            var ordinary = session.Draw(input); Check("ocean-underwater-ordinary", ordinary.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Ordinary underwater display transfers no image or tensor.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }
}
