using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.Lightning;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int LightningSampleRun(string[] args)
    {
        var options = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root")
            || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath!,
            BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
                RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe"))) };
        try
        {
            LightningSampleCpu();
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"),
                null, ShaderCookReflectionEncoding.CompactJson);
            var job = new RenderAuthoringJob(cooker); var lab = new LightningLabScene(report.BuildHash);
            var built = job.Build(lab.Compose, LightningSampleProfile(), LightningSampleFacts());
            Check("lightning-public-cook", built.Succeeded, string.Join(';', built.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var plan = built.RequirePlan(); string json = ColorPipelineJson.Write(plan);
            File.WriteAllText(Path.Combine(output, "lightning-plan.json"), json);
            var restored = ColorPipelineJson.Load(Path.Combine(output, "lightning-plan.json"));
            Check("lightning-existing-owned-plan", ColorPipelineJson.Write(restored) == json
                && !plan.UsesComputeGeometry && plan.InspectHistory().Length == 0 && plan.InspectGeometryInputs().Length == 0,
                "Ordinary CPU point-list meshes and authored HDR Surface/Bloom use the accepted Forward plan, exact owned roundtrip and no generated-geometry stream or History.");
            if (gpu)
            {
                cooker.BeginJob(); LightningSampleGpu(job, cooker, options["--shaders"], output, report);
                Check("lightning-native-reclaimed", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
                    "Accepted, rejected and bindingless cold owners reclaim every tracked native resource.");
                report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static RenderTargetProfile LightningSampleProfile() => new("windows-lightning", 1, "windows", ["forward-v1"],
        requiredFeatures: ["forward-additive-hdr-v1"]);
    private static RenderDeviceCapabilities LightningSampleFacts() => new("declared lightning sample fixture", "1.3", true, true, true, true, true,
        8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false, features: ["forward-additive-hdr-v1"]);
    private static bool LightningSampleRefuses(Action action)
    { try { action(); return false; } catch (RenderContractException) { return true; } }
    private static bool LightningSampleMeshEqual(ForwardMesh a, ForwardMesh b) => a.Indices.SequenceEqual(b.Indices)
        && MemoryMarshal.AsBytes(a.Vertices.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.Vertices.AsSpan()));
    private static double LightningSampleRgbSum(float[] hdr) => hdr.Where((_, i) => i % 4 != 3).Sum(x => (double)x);
    private static float LightningSampleRgbMax(float[] hdr) => hdr.Where((_, i) => i % 4 != 3).Max();
    private static double LightningSampleClearRgbError(float[] hdr)
    {
        // The accepted Forward pass clears its HDR attachment to this linear RGB before any meshes.
        float[] clear = [.02f, .025f, .04f]; double error = 0;
        for (int i = 0; i < hdr.Length; i++) if (i % 4 != 3) error = Math.Max(error, Math.Abs((double)hdr[i] - clear[i % 4]));
        return error;
    }
    private static bool LightningSampleSameRgbBits(float[] a, float[] b) => a.Length == b.Length
        && Enumerable.Range(0, a.Length).Where(i => i % 4 != 3)
            .All(i => BitConverter.SingleToInt32Bits(a[i]) == BitConverter.SingleToInt32Bits(b[i]));
    private static ForwardFrameInput LightningSampleEffectsOnly(ForwardFrameInput input) => input with {
        Scene = input.Scene with { Instances = input.Scene.Instances.Where(i => input.Scene.Materials[i.MaterialIndex].Blend == ForwardMaterialBlend.Additive).ToArray() } };

    private static void LightningSampleCpu()
    {
        var first = LightningGeometry.Paths(0); var second = LightningGeometry.Paths(1);
        bool topology = first.Length == 7 && second.Length == 7;
        bool finite = true, connected = true, distinct = false; double minSegment = double.PositiveInfinity;
        foreach (var paths in new[] { first, second })
        {
            topology &= paths[0].Length == 35 && paths.Skip(1).All(p => p.Length == 9);
            foreach (var path in paths)
            {
                finite &= path.All(p => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)
                    && Math.Abs(p.X) < 20 && Math.Abs(p.Y) < 20 && Math.Abs(p.Z) < 20);
                for (int i = 1; i < path.Length; i++) minSegment = Math.Min(minSegment, Vector3.Distance(path[i], path[i - 1]));
            }
            connected &= paths.Skip(1).All(branch => paths[0].Contains(branch[0])
                && Vector3.Distance(branch[0], branch[^1]) > .08f);
            connected &= paths[0][0].Y > paths[0][^1].Y + 2;
        }
        for (int p = 0; p < first.Length; p++) distinct |= !first[p].SequenceEqual(second[p]);
        Check("lightning-authored-path-topology", topology && connected && finite && minSegment > .0001,
            "Each event has an independently counted 35-point cloud-to-ground channel and six 9-point branches whose first point exactly equals a channel node; all authored segments are finite and nonzero; shortest metres=" + minSegment);
        var repeated = LightningGeometry.Paths(0);
        bool deterministic = first.Zip(repeated).All(p => p.First.SequenceEqual(p.Second));
        var original = first[0][0]; first[0][0] = new(999);
        Check("lightning-deterministic-owned-event-paths", deterministic && distinct && LightningGeometry.Paths(0)[0][0] == original,
            "Two authored events have distinct bounded paths; repeated generation is bit-exact and mutation of an exported point list cannot alter the next event path.");

        var lab = new LightningLabScene(new string('a', 64));
        float[] invalid = [float.NaN, float.PositiveInfinity, -.001f, 86400.01f];
        Check("lightning-finite-clock-input-contract", invalid.All(t => LightningSampleRefuses(() => LightningGeometry.Evaluate(t))
            && LightningSampleRefuses(() => lab.FrameAt(t, 0, 192, 128))
            && LightningSampleRefuses(() => lab.FrameAt(0, t, 192, 128)))
            && LightningSampleRefuses(() => lab.Frame(0, 0, 128)),
            "The authored timeline and effect/Camera inputs reject nonfinite or unsupported clocks and invalid image extents before accepting a Scene edit.");
        bool envelope = true, empty = true, strike = true; double largestGain = 0;
        for (int i = 0; i <= 2400; i++)
        {
            float time = i * .0025f; var state = LightningGeometry.Evaluate(time);
            float[] gains = [state.ChannelGain, state.HaloGain, state.ImpactGain, state.SparkGain, state.Illumination];
            envelope &= float.IsFinite(state.Age) && float.IsFinite(state.LeaderFraction)
                && state.LeaderFraction is >= 0 and <= 1 && gains.All(g => float.IsFinite(g) && g is >= 0 and <= 100);
            largestGain = Math.Max(largestGain, gains.Max());
            bool outside = time < .7f || time > 2.2f && time < 3.25f || time > 4.75f;
            if (outside) empty &= gains.All(g => g == 0);
        }
        foreach (float time in new[] { .92f, 3.47f })
        {
            var s = LightningGeometry.Evaluate(time);
            strike &= s.LeaderFraction > .99f && s.ChannelGain > .1f && s.ImpactGain > .1f && s.Illumination > .1f;
        }
        Check("lightning-finite-two-event-envelope", envelope && empty && strike,
            "2,401 independently selected clocks confirm nonnegative finite envelopes, complete silence outside the two bounded 1.5-second events and a completed leader/impact at each declared strike; largest gain=" + largestGain);
        double envelopeError = 0; int comparedClocks = 0;
        for (int i = 0; i <= 2400; i++)
        {
            float time = i * .0025f;
            var expected = LightningSampleTimeline(time, out bool nearBoundary);
            if (nearBoundary) continue;
            var actual = LightningGeometry.Evaluate(time);
            double[] observed = [actual.Age, actual.LeaderFraction, actual.ChannelGain, actual.HaloGain,
                actual.ImpactGain, actual.SparkGain, actual.Illumination];
            for (int c = 0; c < observed.Length; c++) envelopeError = Math.Max(envelopeError, Math.Abs(observed[c] - expected[c]));
            comparedClocks++;
        }
        Check("lightning-independent-double-discharge-timeline", comparedClocks > 2300 && envelopeError < .00002,
            "An independent double pulse, exponential afterglow, impact and spark oracle verifies both finite events; samples within 2 microseconds of float branch boundaries are excluded; clocks="
            + comparedClocks + " maximum=" + envelopeError);

        var held = lab.FrameAt(1, 0, 192, 128); var heldInput = held.ToForwardFrameInput();
        var meshes = heldInput.Scene.Meshes; bool meshFields = true; int active = 0, effectInstances = 0;
        foreach (var mesh in meshes)
        {
            mesh.Validate();
            meshFields &= mesh.Vertices.All(v => Math.Abs(v.Normal.Length() - 1) < .0002
                && float.IsFinite(v.Uv.X) && float.IsFinite(v.Uv.Y));
        }
        foreach (var instance in heldInput.Scene.Instances)
        {
            if (heldInput.Scene.Materials[instance.MaterialIndex].Blend != ForwardMaterialBlend.Additive) continue;
            effectInstances++; var mesh = meshes[instance.MeshIndex];
            for (int t = 0; t < mesh.Indices.Length / 3; t++)
            {
                var a = mesh.Vertices[mesh.Indices[t * 3]].Position;
                var b = mesh.Vertices[mesh.Indices[t * 3 + 1]].Position;
                var c = mesh.Vertices[mesh.Indices[t * 3 + 2]].Position;
                if (Vector3.Cross(b - a, c - a).LengthSquared() > 1e-12) active++;
            }
        }
        lab.FrameAt(6, 1, 192, 128); var exportedAgain = held.ToForwardFrameInput();
        Check("lightning-owned-finite-cpu-line-meshes", meshFields && effectInstances == 4 && active > 100
            && Marshal.SizeOf<ForwardVertex>() == 32 && meshes.Zip(exportedAgain.Scene.Meshes).All(p => LightningSampleMeshEqual(p.First, p.Second)),
            "The active main/branch/impact CPU line meshes use finite 32-byte vertices and unit normals, contain real nonzero triangles, and remain an owned immutable frame after a later Scene update; additive instances=" + effectInstances + " triangles=" + active);
    }

    // Independent double formula: this never calls the authored production Evaluate implementation.
    private static double[] LightningSampleTimeline(double time, out bool nearBoundary)
    {
        double start = time >= 3.25f ? 3.25f : .7f, age = time - start;
        double[] boundaries = [0, .22f, .22f + (double).14f, .22f + (double).25f,
            .22f + (double).25f + .075f, .22f + (double).49f, .22f + (double).49f + .105f,
            .22f + (double).85f, .22f + (double).72f, .22f + (double)1.05f, 1.5f];
        nearBoundary = boundaries.Any(b => Math.Abs(age - b) < .000002) || Math.Abs(time - 3.25f) < .000002;
        if (age < 0 || age >= 1.5f) return [age, 0, 0, 0, 0, 0, 0];
        double after = age - .22f;
        double Pulse(double onset, double duration, double amplitude)
            => after >= onset && after < onset + duration ? amplitude * (1 - .8f * (after - onset) / duration) : 0;
        double flash = Pulse(0, .14f, 1) + Pulse(.25f, .075f, .65f) + Pulse(.49f, .105f, .8f);
        double tail = after >= 0 && after < .85f ? .045f * Math.Exp(-4 * after) * (1 - after / .85f) : 0;
        double impact = after >= 0 && after < .72f ? Math.Exp(-6 * after) * (1 - after / .72f) : 0;
        double sparks = after >= 0 && after < 1.05f ? Math.Pow(1 - after / 1.05f, 1.3f) : 0;
        return [age, Math.Clamp(age / .22f, 0, 1), after < 0 ? .055f : flash + tail,
            after < 0 ? .025f : flash * .8f + tail * 3, impact, sparks, flash];
    }

    private static void LightningSampleGpu(RenderAuthoringJob job, ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        const int width = 192, height = 128;
        const float activeTime = 1.0f, finishedTime = 6f;
        var settings = new RenderPipelineSettings(width, height, width, height);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var lab = new LightningLabScene(report.BuildHash); var initial = lab.FrameAt(0, 0, width, height);
        using var session = job.CreateSession(VfxVolumePaths(shaders), settings, effects);
        try
        {
            report.Device = session.DeviceInfo;
            var apply = job.TryApply(session, session.Revision, initial, "world", settings, effects, lab.Compose, LightningSampleProfile());
            AtmosphereTeardowns(apply, report);
            Check("lightning-gpu-apply", apply.Applied, string.Join(';', apply.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            string hdrResource = lab.View!.Color.ResourceId;
            int cooks = cooker.CookCount; bool ordinary = true;
            var samples = new Dictionary<float, float[]>();
            foreach (float time in new[] { 0f, activeTime, finishedTime })
            {
                var input = LightningSampleEffectsOnly(lab.FrameAt(time, 0, width, height).ToForwardFrameInput());
                var frame = session.Draw(input); var transfer = session.LastReadbackObservation();
                ordinary &= frame.ColorRgba.Length == 0 && transfer is { HostMappedBytes: 0, Copies.Length: 0 }
                    && cooker.CookCount == cooks && session.InspectGeometryValidation().Length == 0;
                samples[time] = session.ReadPipelineTensor(hdrResource);
            }
            var begin = samples[0]; var active = samples[activeTime]; var after = samples[finishedTime];
            double beginClearError = LightningSampleClearRgbError(begin), afterClearError = LightningSampleClearRgbError(after);
            bool sameRgbBits = LightningSampleSameRgbBits(begin, after), sameAllBits = SameBits(begin, after);
            double emittedSum = LightningSampleRgbSum(active) - LightningSampleRgbSum(begin);
            double alphaDifference = Enumerable.Range(0, begin.Length / 4).Max(i => Math.Abs((double)begin[i * 4 + 3] - after[i * 4 + 3]));
            Check("lightning-finite-hdr-strike-and-disappearance", begin.All(float.IsFinite) && active.All(float.IsFinite) && after.All(float.IsFinite)
                && beginClearError <= .000001 && afterClearError <= .000001 && sameRgbBits
                && LightningSampleRgbMax(active) > 1 && emittedSum > 10,
                "Actual Forward HDR from the additive bolt/impact meshes has finite bright strike radiance and returns every RGB pixel to the independently declared (.02,.025,.04) native clear before/after the event, with opaque illumination excluded; active max="
                + LightningSampleRgbMax(active) + " emittedSum=" + emittedSum + " beginMax=" + LightningSampleRgbMax(begin)
                + " afterMax=" + LightningSampleRgbMax(after) + " beginClearError=" + beginClearError + " afterClearError=" + afterClearError
                + " sameRgbBits=" + sameRgbBits + " sameAllBits=" + sameAllBits + " alphaDifference=" + alphaDifference);
            Check("lightning-normal-image-transfer-zero", ordinary && session.InspectColorHistory().Length == 0,
                "Ordinary frames read no image or generated-vertex records and perform no Cook/History. CPU point-list meshes still use their normal GPU upload path.");

            var heldFrame = lab.FrameAt(activeTime, 0, width, height); var heldInput = heldFrame.ToForwardFrameInput();
            session.Draw(heldInput); var heldHdr = session.ReadPipelineTensor(hdrResource); var heldImage = session.Capture(heldInput);
            SaveCompositionCapture("lightning-active", heldImage, report, output);
            session.Draw(heldInput);
            Check("lightning-same-clock-exact", SameBits(heldHdr, session.ReadPipelineTensor(hdrResource))
                && session.Capture(heldInput).ColorRgba.SequenceEqual(heldImage.ColorRgba) && cooker.CookCount == cooks,
                "A repeated finite clock and immutable caller Scene produce exact HDR and displayed pixels without Shader Cook or previous-frame state.");
            byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "lightning.dpv"), saved);
            var package = DevelopmentPipelinePackage.Load(saved);
            var effectMaterials = heldInput.Scene.Materials.Where(m => m.Blend == ForwardMaterialBlend.Additive).ToArray();
            bool ownedGains = effectMaterials.Length == 4 && effectMaterials.All(m => m.ProgramBinding is { } incoming
                && package.MaterialPrograms!.Defaults.TryGetValue(m.Id, out var owned) && owned.ProgramId == incoming.ProgramId
                && owned.Uniforms.TryGetValue(LightningAppearance.GainUniform, out var gain)
                && gain.SequenceEqual(incoming.Uniforms[LightningAppearance.GainUniform]) && owned.Textures.Count == 0);
            Check("lightning-owned-current-material-defaults", saved.Length <= DevelopmentPipelinePackage.MaximumBytes
                && ownedGains && package.ColorPipeline!.InspectHistory().Length == 0
                && !package.ColorPipeline.UsesComputeGeometry,
                "Draw-time SaveCurrent owns all four current discharge gains, accepted Material/light defaults and Shader programs within unchanged 512KiB; the CPU point-list Scene remains explicit caller input; bytes=" + saved.Length);
            using var cold = package.CreateRenderer();
            try
            {
                var noBindings = heldInput with { Scene = heldInput.Scene with {
                    Materials = heldInput.Scene.Materials.Select(m => m with { ProgramBinding = null }).ToArray() } };
                cold.DrawPipeline(noBindings); var coldImage = cold.CapturePipeline(noBindings);
                Check("lightning-bindingless-cold-exact-with-same-scene", coldImage.ColorRgba.SequenceEqual(heldImage.ColorRgba)
                    && SameBits(cold.ReadPipelineTensor(hdrResource), heldHdr) && cold.InspectColorHistory().Length == 0,
                    "A fresh owner restores exact HDR/image from the owned Material defaults and same immutable caller-supplied Scene, without binding callbacks or GPU checkpoint.");
            }
            finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }

            var bad = new RenderShaderBuilder(RenderShaderKind.Material); var g = bad.Graph;
            var negative = bad.BuildSurface("lightningInvalid", new(g.Constant(Vector4.One, ShaderSemantic.LinearColor), g.Constant(0f), g.Constant(1f),
                g.Constant(new Vector3(-1, 0, 0), ShaderSemantic.LinearColor), g.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal))
                { LightingRadiance = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor) });
            var invalidFrame = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("lightning-invalid"))
                .AddMaterial(new ForwardMaterial("lightning-invalid", Vector4.One, 0, 1, [255, 255, 255, 255], report.BuildHash, "LightningSampleChecks") {
                    Blend = ForwardMaterialBlend.Additive, ProgramBinding = negative.MaterialBinding("lightningInvalid") })
                .AddInstance("lightning-invalid", "lightning-invalid", "lightning-invalid", Matrix4x4.Identity, 1, false)
                .AddCamera("view", ForwardCamera.Patch).BuildFrame(SceneBuilderBinding(report.BuildHash), "view", shadowEnabled: false);
            long revision = session.Revision;
            var rejected = job.TryApply(session, revision, invalidFrame, "world", settings, effects, c => {
                c.Material("lightningInvalid", negative); return c.Forward("scene", "world", "view").Color;
            }, LightningSampleProfile());
            AtmosphereTeardowns(rejected, report);
            Check("lightning-invalid-candidate-keeps-owner", !rejected.Applied && session.Revision == revision
                && job.SaveCurrent(session).SequenceEqual(saved) && session.Capture(heldInput).ColorRgba.SequenceEqual(heldImage.ColorRgba)
                && SameBits(session.ReadPipelineTensor(hdrResource), heldHdr),
                "A replacement candidate with negative radiance is rejected while the accepted lightning revision, defaults, HDR and displayed image remain usable; diagnostics="
                + string.Join(';', rejected.Diagnostics.Select(d => d.Code + ":" + d.Message)));
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }
}
