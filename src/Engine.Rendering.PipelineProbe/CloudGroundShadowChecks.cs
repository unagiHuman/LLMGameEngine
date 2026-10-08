using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly Vector3 GroundIndirectDiffuse = new(.07f, .03f, .04f), GroundIndirectSpecular = new(.02f, .05f, .03f);
    private sealed class GroundRecipe
    {
        public RenderDeferredOutputs Source = null!;
        public CloudGroundShadowComposition Main = null!;
        public RenderGBufferLightingDefinition MainDefinition = null!;
        public Dictionary<string, (CloudGroundShadowComposition Composition, RenderGBufferLightingDefinition Definition)> Outputs = new();
    }
    private static RenderLighting GroundRig(bool geometryShadow = false) => new([
        RenderLight.Directional("sun", Vector3.UnitZ, new(1f, .7f, .4f), 2f, geometryShadow),
        RenderLight.Directional("fill", Vector3.UnitZ, new(.1f, .8f, .3f), .6f),
        RenderLight.Point("point", new(-.4f, 0, 1.25f), new(.2f, .3f, 1f), .9f, 2f),
        RenderLight.Spot("spot", new(.3f, 0, 1.25f), -Vector3.UnitZ, new(.4f, .2f, .8f), .8f, 2f, .08f, .4f)]);
    private static VolumetricCloudParameters GroundMedium(RenderLighting rig) => new()
    {
        LayerMinimum = new(-.75f, -2f, .5f), LayerMaximum = new(-.15f, 2f, 1f),
        ExtinctionPerWorldUnit = new(.4f, .7f, 1.1f), Coverage = .6f,
        SunDirection = rig.Lights.Single(l => l.Id == "sun").DirectionToLight
    };
    private static RenderShaderDefinition GroundSurface()
    {
        var material = new RenderShaderBuilder(RenderShaderKind.Material);
        return material.BuildSurface("groundSurface", material.MaterialSurface() with
        { Emission = material.Graph.Constant(DeferredEmission, ShaderSemantic.LinearColor) });
    }
    private static RenderSceneFrame GroundScene(string hash, bool geometryShadow = false)
    {
        var input = (geometryShadow ? ShadowScene(hash, null) : GBufferScene(hash, null)).ToForwardFrameInput();
        var builder = new RenderSceneBuilder(); var binding = GroundSurface().MaterialBinding("groundMaterial");
        foreach (var mesh in input.Scene.Meshes) builder.AddMesh(mesh);
        // Registration alone does not select an authored Surface for a Scene material. Both test
        // materials must explicitly bind the emission program expected by the independent oracle.
        foreach (var material in input.Scene.Materials) builder.AddMaterial(material with { ProgramBinding = binding });
        foreach (var instance in input.Scene.Instances)
            builder.AddInstance(instance.SourceEntityId, input.Scene.Meshes[instance.MeshIndex].Id,
                input.Scene.Materials[instance.MaterialIndex].Id, instance.World, instance.ObjectId, instance.CastShadow);
        return builder.AddCamera("view", input.Scene.Camera).BuildFrame(input.Binding, "view", shadowEnabled: false);
    }
    private static (CloudGroundShadowComposition Composition, RenderGBufferLightingDefinition Definition) GroundLighting(
        RenderLighting rig, VolumetricCloudParameters medium, string role = "total", bool invalidDensity = false,
        RenderDirectionalShadow? shadow = null, int steps = 8)
    {
        var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard); var g = b.Graph;
        var cloud = CloudGroundShadowAuthoring.Build(b, rig, "sun", medium, steps, density: shader =>
        {
            var fault = shader.Uniform("groundDensityFault", invalidDensity ? 1f : 0f);
            shader.Graph.RegisterNative(new("groundHomogeneousDensity", ShaderValueType.Float, ShaderSemantic.None,
                [new("fault", ShaderValueType.Float)], "(fault==0.0?1.0:asfloat(2143289344))", [ShaderStage.Compute], ["float32"]));
            var value = shader.Graph.Call<ShaderFloat>("groundHomogeneousDensity", new("<CloudGroundShadowChecks>"), ShaderValue.From(fault.Expression));
            return _ => value;
        }, geometryShadow: shadow);
        // Named Deferred outputs carry LinearColor. This is an explicit diagnostic visualization of the
        // numerical unit transmission; the production selected-Sun expression keeps its numerical meaning.
        if (role == "transmission") return (cloud, b.BuildRadiance("groundTransmission", VolumeFogShader.LinearRadiance(g, cloud.Transmittance), addEmission: false));
        if (role == "other") return (cloud, b.BuildRadiance("groundOther", cloud.OtherDirect, addEmission: false));
        var terms = cloud.Terms(g.Constant(GroundIndirectDiffuse, ShaderSemantic.LinearColor), g.Constant(GroundIndirectSpecular, ShaderSemantic.LinearColor));
        return (cloud, b.BuildRadiance("groundTotal", SurfaceLightingComposition.ComposeTotal(g, terms), addEmission: false));
    }

    private static void CloudGroundShadowCpuChecks()
    {
        void Rejection(string name, Action action)
        {
            try { action(); } catch (RenderContractException e) { Check(name, true, e.Code); return; }
            catch (ShaderBuildException e) { Check(name, true, e.Diagnostic.Code); return; }
            throw new RenderContractException("VERIFY_" + name);
        }
        var original = RenderLight.Directional("oddSun", new(.2f, .6f, .9f), new(.2f, .3f, .4f), 7f, true);
        var muted = original.WithIntensity(0f);
        Check("ground-light-immutable-exact-direction", original.Intensity == 7f && muted.Intensity == 0f && muted.Id == original.Id
            && muted.Direction == original.Direction && muted.CastShadow && muted.LinearColor == original.LinearColor,
            "Immutable intensity edit retains exact normalized direction, ID, RGB and geometry-Shadow request.");
        var spot = RenderLight.Spot("spotEdit", new(1, 2, 3), new(.3f, -.7f, .4f), Vector3.One, 4f, 8f, .1f, .5f);
        Check("ground-light-immutable-spot-contract", spot.WithIntensity(2f).EmissionDirection == spot.EmissionDirection
            && spot.WithIntensity(2f).Position == spot.Position && spot.WithIntensity(2f).Range == 8f, "General intensity edit preserves Spot position, direction, range and cone.");
        Rejection("ground-light-invalid-intensity", () => original.WithIntensity(float.NaN));
        var rig = GroundRig(); var medium = GroundMedium(rig);
        foreach (int steps in new[] { 4, 8, 16 }) foreach (bool shadowed in new[] { false, true })
        {
            var lights = GroundRig(shadowed); var layer = GroundMedium(lights);
            var shadow = shadowed ? new RenderDirectionalShadow("groundCpuMap", "world", lights.Lights.Single(l => l.Id == "sun"), ShadowProjection, 16) : null;
            var value = GroundLighting(lights, layer, shadow: shadow, steps: steps); var program = value.Definition.Program;
            var generated = GBufferLightingShaderAuthoring.Generate(program);
            Check("ground-public-typed-budget-" + steps + "-" + shadowed, generated.Success
                && program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions && program.Nodes.Length <= ShaderGraphBuilder.MaximumNodes
                && ShaderProgram.ParseJson(program.CanonicalJson).CanonicalJson == program.CanonicalJson
                && GBufferLightingShaderAuthoring.Wrap(program, value.Definition.Layout, generated).Length < 1048576,
                "Existing G-buffer ABI and IR; explicit Sun/direct terms, no sampled Buffer; Native=" + program.NativeFunctions.Length + "; nodes=" + program.Nodes.Length);
            Check("ground-other-light-receipts-" + steps + "-" + shadowed, lights.Lights.Where(l => l.Id != "sun")
                .All(l => value.Composition.RemainderLighting.Lights.Any(r => ReferenceEquals(l, r)))
                && value.Composition.RemainderLighting.Lights.Single(l => l.Id == "sun").Intensity == 0f,
                "Every other immutable Light object is retained; only selected Sun energy leaves the summed Direct op.");
        }
        Rejection("ground-unknown-sun", () => CloudGroundShadowAuthoring.Build(new(RenderGBufferLayout.Standard), rig, "missing", medium));
        Rejection("ground-point-sun", () => CloudGroundShadowAuthoring.Build(new(RenderGBufferLayout.Standard), rig, "point", medium));
        Rejection("ground-source-direction-mismatch", () => CloudGroundShadowAuthoring.Build(new(RenderGBufferLayout.Standard), rig, "sun", medium with { SunDirection = Vector3.UnitY }));
        Rejection("ground-quadrature-unsupported", () => CloudGroundShadowAuthoring.Build(new(RenderGBufferLayout.Standard), rig, "sun", medium, 6));
        Rejection("ground-required-geometry-shadow", () => GroundLighting(GroundRig(true), GroundMedium(GroundRig(true))));
        var recipe = GroundLighting(rig, medium);
        var changedRig = rig.WithLight(rig.Lights.Single(l => l.Id == "sun").WithIntensity(4f));
        var changed = recipe.Composition.WithSource(recipe.Definition, changedRig, medium with { Coverage = .4f });
        Check("ground-source-atomic-values", changed.Program.IrSha256 == recipe.Definition.Program.IrSha256
            && changed.Binding.Lighting!.Lights.Single(l => l.Id == "sun").Intensity == 0f
            && changed.Uniforms["cloudGroundRadiance"].SequenceEqual(new[] { 4f, 2.8f, 1.6f })
            && changed.Uniforms["cloudGroundCoverage"][0] == .4f, "Explicit ID-calibrated Sun Uniform transfer and complete remainder binding reuse the product.");
        Rejection("ground-source-foreign-definition", () => recipe.Composition.WithSource(GroundLighting(rig, medium).Definition, rig, medium));
        var badSemantic = new ShaderGraphBuilder();
        Rejection("ground-response-semantic", () => DirectionalLightShader.Direct(badSemantic,
            new(badSemantic.Constant(Vector4.One, ShaderSemantic.LinearColor), badSemantic.Constant(0f), badSemantic.Constant(.6f),
                badSemantic.Constant(Vector3.Zero, ShaderSemantic.LinearColor), badSemantic.Constant(Vector3.UnitZ, ShaderSemantic.WorldNormal)),
            badSemantic.Constant(Vector3.UnitZ), badSemantic.Constant(Vector3.UnitZ), badSemantic.Constant(Vector3.One, ShaderSemantic.LinearColor)));
    }

    private static int CloudGroundShadowRun(string[] args)
    {
        var options = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--engine-root" or "--output" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.TryGetValue("--output", out var output) || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
        output = Path.GetFullPath(output); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            CloudGroundShadowCpuChecks();
            if (gpu) { CloudGroundShadowGpu(new(options["--engine-root"], Path.Combine(output, "cook")), options["--shaders"], output, report); report.GpuStatus = "passed"; }
            report.Status = "passed";
        }
        catch (Exception e) { report.Status = "failed"; report.Failure = e.ToString(); Console.Error.WriteLine(e); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    private static RenderColor GroundCompose(RenderAuthoringComposer c, RenderLighting rig, VolumetricCloudParameters medium,
        GroundRecipe recipe, bool invalid = false, RenderDirectionalShadow? shadow = null)
    {
        if (shadow is not null) shadow = c.DirectionalShadow(shadow.Id, shadow.SceneId, rig.Lights.Single(l => l.Id == "sun"),
            shadow.ViewProjection, shadow.Size, shadow.DepthBias, shadow.PcfRadius);
        c.Material("groundMaterial", GroundSurface());
        var main = GroundLighting(rig, medium, invalidDensity: invalid, shadow: shadow);
        recipe.Main = main.Composition; recipe.MainDefinition = main.Definition;
        recipe.Outputs["transmission"] = GroundLighting(rig, medium, "transmission", shadow: shadow);
        recipe.Outputs["other"] = GroundLighting(rig, medium, "other", shadow: shadow);
        recipe.Source = c.Deferred("ground", "world", "view", main.Definition, outputs: recipe.Outputs.ToDictionary(p => p.Key, p => p.Value.Definition));
        return recipe.Source.Color;
    }

    private static Vector3 GroundTransmissionOracle(Vector3 receiver, VolumetricCloudParameters medium)
    {
        double begin = 0, end = 1000000;
        double[] o = [receiver.X, receiver.Y, receiver.Z], d = [medium.SunDirection.X, medium.SunDirection.Y, medium.SunDirection.Z];
        double[] lo = [medium.LayerMinimum.X, medium.LayerMinimum.Y, medium.LayerMinimum.Z], hi = [medium.LayerMaximum.X, medium.LayerMaximum.Y, medium.LayerMaximum.Z];
        for (int axis = 0; axis < 3; axis++)
        {
            if (d[axis] == 0) { if (o[axis] < lo[axis] || o[axis] > hi[axis]) return Vector3.One; continue; }
            double near = (lo[axis] - o[axis]) / d[axis], far = (hi[axis] - o[axis]) / d[axis];
            begin = Math.Max(begin, Math.Min(near, far)); end = Math.Min(end, Math.Max(near, far));
        }
        double distance = Math.Max(end - begin, 0) * medium.Coverage;
        return new((float)Math.Exp(-medium.ExtinctionPerWorldUnit.X * distance), (float)Math.Exp(-medium.ExtinctionPerWorldUnit.Y * distance),
            (float)Math.Exp(-medium.ExtinctionPerWorldUnit.Z * distance));
    }
    private static void GroundOracle(string name, float[] hdr, float[] transmission, float[] other, RenderLighting rig,
        VolumetricCloudParameters medium, bool geometry = false, RenderDirectionalShadow? map = null)
    {
        double maxHdr = 0, maxT = 0, maxOther = 0; int shadowed = 0, clear = 0, geoDark = 0;
        var sun = new RenderLighting([rig.Lights.Single(l => l.Id == "sun")]); var rest = rig.WithoutLight("sun");
        for (int y = 0; y < GBufferHeight; y++) for (int x = 0; x < GBufferWidth; x++)
        {
            var p = new Vector3(2f * (x + .5f) / GBufferWidth - 1f, 2f * (y + .5f) / GBufferHeight - 1f, .25f);
            bool left = MathF.Abs(p.X + .45f) < .4f, right = MathF.Abs(p.X - .45f) < .4f;
            bool valid = geometry ? MathF.Abs(p.X) < .79f && MathF.Abs(p.Y) < .79f : MathF.Abs(p.Y) < .4f && (left || right);
            if (!valid) continue;
            // Skip the caster's visible square: its surface is a different depth/material and is not a ground receiver.
            if (geometry && MathF.Abs(p.X) < .21f && MathF.Abs(p.Y) < .21f) continue;
            var color = geometry ? ShadowBase : left ? new Vector3(.2f, .3f, .4f) : new Vector3(.6f, .4f, .2f);
            float metallic = geometry ? .1f : left ? .25f : .5f;
            var t = GroundTransmissionOracle(p, medium);
            float visibility = map is null ? 1f : ShadowVisibilityOracle(map, p, .2f, .6f, 0);
            var others = LightOracle(rest, p, color, metallic, .6f);
            var expected = DeferredEmission + GroundIndirectDiffuse + GroundIndirectSpecular + others + LightOracle(sun, p, color, metallic, .6f) * t * visibility;
            int index = (y * GBufferWidth + x) * 4;
            maxHdr = Math.Max(maxHdr, Vector3.Distance(expected, new(hdr[index], hdr[index + 1], hdr[index + 2])));
            maxT = Math.Max(maxT, Vector3.Distance(t, new(transmission[index], transmission[index + 1], transmission[index + 2])));
            maxOther = Math.Max(maxOther, Vector3.Distance(others, new(other[index], other[index + 1], other[index + 2])));
            if (t.X < .99f) shadowed++; else clear++; if (visibility < 1f) geoDark++;
        }
        Check(name, maxHdr < .003f && maxT < .000002f && maxOther < .003f && shadowed + clear > 500,
            "Independent double Box Beer–Lambert plus existing direct GGX oracle; HDR=" + maxHdr + "; T=" + maxT
            + "; other=" + maxOther + "; cloud hits=" + shadowed + "; misses=" + clear + "; geometry-dark=" + geoDark);
    }

    private static void CloudGroundShadowGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        using (cooker)
        {
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(GBufferWidth, GBufferHeight, GBufferWidth, GBufferHeight);
            var job = new RenderAuthoringJob(cooker); using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
            try
            {
                var rig = GroundRig(); var medium = GroundMedium(rig); var scene = GroundScene(report.BuildHash); var input = scene.ToForwardFrameInput(); var recipe = new GroundRecipe();
                var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => GroundCompose(c, rig, medium, recipe), RenderTargetProfile.WindowsDeferred);
                if (applied.Application?.CandidateTeardown is { } rejected) report.Teardowns.Add(rejected);
                Check("ground-public-candidate", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Authored selected-Sun/direct and named numerical diagnostic outputs.");
                report.Teardowns.Add(applied.Application!.PreviousTeardown!);
                void Observe(string name)
                {
                    _ = session.Capture(input); GroundOracle(name, session.ReadPipelineTensor("extracted"), session.ReadPipelineTensor(recipe.Source.Lighting["transmission"].ResourceId),
                        session.ReadPipelineTensor(recipe.Source.Lighting["other"].ResourceId), rig, medium);
                }
                void Values(RenderLighting lights, VolumetricCloudParameters layer)
                {
                    var main = recipe.Main.WithSource(recipe.MainDefinition, lights, layer);
                    var outputs = recipe.Outputs.ToDictionary(p => p.Key, p => p.Value.Composition.WithSource(p.Value.Definition, lights, layer));
                    _ = session.SetDeferredLightingBatch(session.Revision, main, outputs); recipe.MainDefinition = main;
                    foreach (var pair in outputs) recipe.Outputs[pair.Key] = (recipe.Outputs[pair.Key].Composition, pair.Value);
                    rig = lights; medium = layer;
                }
                Observe("ground-receiver-full-grid"); var baselineOther = session.ReadPipelineTensor(recipe.Source.Lighting["other"].ResourceId);
                int cooks = cooker.CookCount; long created = session.Resources().Created;
                Values(rig, medium with { Coverage = 0f }); Observe("ground-zero-coverage-identity");
                Values(rig, medium with { Coverage = .6f, ExtinctionPerWorldUnit = Vector3.Zero }); Observe("ground-vacuum-identity");
                Values(rig, medium with { ExtinctionPerWorldUnit = new(.4f, .7f, 1.1f), LayerMinimum = new(3f, -2f, .5f), LayerMaximum = new(4f, 2f, 1f) }); Observe("ground-no-hit-identity");
                medium = GroundMedium(rig); Values(rig.WithLight(rig.Lights.Single(l => l.Id == "sun").WithIntensity(0f)), medium); Observe("ground-zero-sun-preserves-other-emission-indirect");
                Check("ground-other-light-bits-preserved", session.ReadPipelineTensor(recipe.Source.Lighting["other"].ResourceId).AsSpan().SequenceEqual(baselineOther), "Directional fill, Point and Spot outputs remain exactly unchanged by cloud and selected Sun updates.");
                var movedSun = RenderLight.Directional("sun", new(.3f, .1f, 1f), new(1f, .7f, .4f), 2f);
                Values(rig.WithLight(movedSun), medium with { SunDirection = movedSun.DirectionToLight }); Observe("ground-oblique-source-update");
                Check("ground-value-updates-reuse-product", cooker.CookCount == cooks && session.Resources().Created == created, "Complete ID-calibrated value updates preserve compiled products and GPU allocations.");
                var rgba = session.Capture(input).ColorRgba; var hdr = session.ReadPipelineTensor("extracted"); var table = session.ReadPipelineTensor(recipe.Source.Lighting["transmission"].ResourceId);
                var saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "cloud-ground.dpv"), saved);
                using (var cold = DevelopmentPipelinePackage.Load(saved).CreateRenderer())
                {
                    try
                    {
                        Check("ground-owned-cold", cold.CapturePipeline(input).ColorRgba.AsSpan().SequenceEqual(rgba)
                            && cold.ReadPipelineTensor("extracted").AsSpan().SequenceEqual(hdr)
                            && cold.ReadPipelineTensor(recipe.Source.Lighting["transmission"].ResourceId).AsSpan().SequenceEqual(table),
                            "Current Light/Uniform values, numerical output and selected-Sun recipe restore without compiler.");
                    }
                    finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
                }
                long revision = session.Revision; byte[] oldPackage = job.SaveCurrent(session);
                var bad = job.TryApply(session, revision, scene, "world", settings, effects,
                    c => GroundCompose(c, rig.WithLight(movedSun.WithIntensity(0f)), medium with { Coverage = 0f }, new(), invalid: true), RenderTargetProfile.WindowsDeferred);
                if (bad.Application?.CandidateTeardown is { } invalidOwner) report.Teardowns.Add(invalidOwner);
                Check("ground-invalid-density-zero-weight-keeps-old", !bad.Applied && session.Revision == revision
                    && session.Capture(input).ColorRgba.AsSpan().SequenceEqual(rgba) && job.SaveCurrent(session).AsSpan().SequenceEqual(oldPackage),
                    "GPU NaN density rejects even with zero Sun energy/coverage; previous pixels, package and revision retained.");
                for (int i = 0; i < 8; i++) session.Draw(input);
                Check("ground-normal-transfer-zero", session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Normal display uses G-buffer GPU lighting only; diagnostic reads are explicit.");

                var shadowRig = GroundRig(true); var shadowMedium = GroundMedium(shadowRig) with { LayerMinimum = new(-1, -1, .7f), LayerMaximum = new(1, 1, .9f) };
                var map = new RenderDirectionalShadow("groundGpuMap", "world", shadowRig.Lights.Single(l => l.Id == "sun"), ShadowProjection, 32, .001f, 1);
                var shadowScene = GroundScene(report.BuildHash, geometryShadow: true); var shadowRecipe = new GroundRecipe();
                var shadowApply = job.TryApply(session, session.Revision, shadowScene, "world", settings, effects, c => GroundCompose(c, shadowRig, shadowMedium, shadowRecipe, shadow: map), RenderTargetProfile.WindowsDeferred);
                if (shadowApply.Application?.CandidateTeardown is { } shadowRejected) report.Teardowns.Add(shadowRejected);
                Check("ground-geometry-shadow-candidate", shadowApply.Applied, shadowApply.Diagnostics.FirstOrDefault()?.Code ?? "Existing exact-ID map retained on zero-intensity Sun receipt.");
                report.Teardowns.Add(shadowApply.Application!.PreviousTeardown!);
                _ = session.Capture(shadowScene.ToForwardFrameInput()); GroundOracle("ground-geometry-and-cloud-direct-only", session.ReadPipelineTensor("extracted"),
                    session.ReadPipelineTensor(shadowRecipe.Source.Lighting["transmission"].ResourceId), session.ReadPipelineTensor(shadowRecipe.Source.Lighting["other"].ResourceId), shadowRig, shadowMedium, true, map);
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        Check("ground-native-recovered", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0), "Accepted, failed candidate, cold and geometry-Shadow owners recovered.");
    }
}
