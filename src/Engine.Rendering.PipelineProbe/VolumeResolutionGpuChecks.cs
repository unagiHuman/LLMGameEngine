using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static int VolumeResolutionGpuRun(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !options.TryAdd(args[i], args[++i])) return 2;
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            VolumeResolutionGpu(new(options["--engine-root"], Path.Combine(output, "cook")), options["--shaders"], output, report);
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private sealed record VolumeResolutionWitness(RenderColor Direct, VolumetricCloudLowResolutionComposition Low,
        RenderStorageBuffer Depth, RenderStorageBuffer Scattering, RenderStorageBuffer Transmission, RenderStorageBuffer Weight);

    // Full column 38 (on the near quad, columns 30..49) lies between the level-2 coarse centres at full columns 36 and 40.
    private const int VolumeNearThinColumn = 38;

    private static RenderSceneFrame VolumeResolutionScene(string hash, int width, int height, bool nearThin = false)
    {
        var original = AtmosphereScene(hash).ToForwardFrameInput();
        var builder = new RenderSceneBuilder();
        foreach (var mesh in original.Scene.Meshes) builder.AddMesh(mesh);
        foreach (var material in original.Scene.Materials) builder.AddMaterial(material);
        foreach (var instance in original.Scene.Instances) builder.AddInstance(instance.SourceEntityId,
            original.Scene.Meshes[instance.MeshIndex].Id, original.Scene.Materials[instance.MaterialIndex].Id,
            instance.World, instance.ObjectId, instance.CastShadow);
        // At level 2 the coarse centres around column 86 sample full columns 83 and 87. An explicit sub-coarse
        // foreground spans only full column 86, so its missing clipped transport is observable without threshold tuning.
        var view = RenderViewInputs.Create(original.Scene.Camera); const float z = .984f;
        var centreUv = new Vector2((width - 10.5f) / width, .5f);
        var centre = view.Sample(centreUv, z).WorldPosition;
        var left = view.Sample(centreUv - new Vector2(.4f / width, 0f), z).WorldPosition;
        var right = view.Sample(centreUv + new Vector2(.4f / width, 0f), z).WorldPosition;
        var top = view.Sample(centreUv - new Vector2(0f, 10f / height), z).WorldPosition;
        var bottom = view.Sample(centreUv + new Vector2(0f, 10f / height), z).WorldPosition;
        builder.AddInstance("volume-thin", original.Scene.Meshes[0].Id, original.Scene.Materials[0].Id,
            Matrix4x4.CreateScale(MathF.Abs(right.X - left.X), MathF.Abs(bottom.Y - top.Y), 1f)
            * Matrix4x4.CreateTranslation(centre), 3, false);
        if (nearThin)
        {
            // A sub-coarse geometry column 15% in front of the near quad: all four taps are the same
            // (geometry) class but fail the depth test, so only SameClassDepthBlend gives it transport.
            Vector3 eye = original.Scene.Camera.Eye;
            var uvN = new Vector2((VolumeNearThinColumn + .5f) / width, .5f);
            Vector3 direction = Vector3.Normalize(view.Sample(uvN, .5f).WorldPosition - eye);
            float hit = -eye.Z / direction.Z; Vector3 onQuad = eye + direction * hit;
            if (!(hit > 0f) || !float.IsFinite(onQuad.X))
                throw new RenderContractException("VERIFY_VOLUME_NEAR_THIN_PLACEMENT");
            float target = hit * .85f, low = 0f, high = 1f;
            for (int step = 0; step < 40; step++)
            {
                float mid = (low + high) * .5f;
                if (Vector3.Distance(view.Sample(uvN, mid).WorldPosition, eye) < target) low = mid; else high = mid;
            }
            float zn = (low + high) * .5f;
            var c = view.Sample(uvN, zn).WorldPosition;
            var l = view.Sample(uvN - new Vector2(.4f / width, 0f), zn).WorldPosition;
            var r = view.Sample(uvN + new Vector2(.4f / width, 0f), zn).WorldPosition;
            var t = view.Sample(uvN - new Vector2(0f, 6f / height), zn).WorldPosition;
            var b = view.Sample(uvN + new Vector2(0f, 6f / height), zn).WorldPosition;
            builder.AddInstance("volume-thin-near", original.Scene.Meshes[0].Id, original.Scene.Materials[0].Id,
                Matrix4x4.CreateScale(Vector3.Distance(l, r), Vector3.Distance(t, b), 1f)
                * Matrix4x4.CreateTranslation(c), 4, false);
        }
        return builder.AddCamera("view", original.Scene.Camera).BuildFrame(original.Binding, "view", shadowEnabled: false);
    }

    private static RenderColor VolumeResolutionCompose(RenderAuthoringComposer composer, VolumetricCloudOptions options,
        VolumeTransportResolutionOptions resolution, Action<VolumeResolutionWitness> capture, float density = 1f)
    {
        var source = composer.Forward("scene", "world", "view");
        var colorShader = new RenderShaderBuilder();
        var incoming = composer.Color("volume-input", source.Color,
            colorShader.Build("volumeHdrInput", colorShader.Graph.Constant(CloudIncoming, ShaderSemantic.LinearColor)));
        var ds = new RenderShaderBuilder(RenderShaderKind.Compute); var dg = ds.Graph;
        var depth = dg.SampleDepth(ds.Depth("sameDepth", source.Depth), dg.Input<ShaderFloat2>("uv"));
        var depths = composer.Resources.StorageBuffer("volume-depth", RenderBufferExtent.Render);
        composer.Compute("volume-depth", depths, ds.Build("volumeDepthWitness", dg.Compose(dg.Broadcast(depth), dg.Constant(1f))));
        VolumetricCloudDensityFactory samples = shader => _ => shader.Graph.Constant(density);
        VolumetricCloudSolarTransmissionFactory solar = shader => _ => shader.Graph.Constant(CloudSolarTransmission);
        VolumetricCloudWorldShadowFactory shadow = shader => _ => shader.Graph.Constant(.7f);
        var direct = VolumetricCloudAuthoring.Build(composer, source, incoming, "volume-direct", options, samples, solar, shadow);
        var low = VolumetricCloudLowResolutionAuthoring.Build(composer, source, incoming, "volume-low", options, resolution, samples, solar, shadow);
        var s = composer.Resources.StorageBuffer("volume-saved-s", low.Transport.ScatteringDepth.Extent);
        var t = composer.Resources.StorageBuffer("volume-saved-t", low.Transport.Transmittance.Extent);
        composer.Resources.Copy("volume-copy-s", low.Transport.ScatteringDepth, s);
        composer.Resources.Copy("volume-copy-t", low.Transport.Transmittance, t);
        var ws = new RenderShaderBuilder(RenderShaderKind.Compute); var g = ws.Graph;
        var uv = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        var currentDepth = g.SampleDepth(ws.Depth("sameDepth", source.Depth), uv);
        var gathered = VolumeTransportShader.Upsample(g, ws.Buffer("reducedS", low.Transport.ScatteringDepth, TextureFilter.Nearest),
            ws.Buffer("reducedT", low.Transport.Transmittance, TextureFilter.Nearest), uv, currentDepth, resolution);
        var weight = composer.Resources.StorageBuffer("volume-weight", RenderBufferExtent.Render);
        composer.Compute("volume-weight", weight, ws.Build("volumeWeightWitness", g.Compose(g.Broadcast(gathered.WeightSum), currentDepth)));
        capture(new(direct.Output, low, depths, s, t, weight)); return low.Output;
    }

    private static void VolumeResolutionGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        int width = AtmosphereWidth + 1, height = AtmosphereHeight + 1;
        var settings = new RenderPipelineSettings(width, height, width, height);
        var scene = VolumeResolutionScene(report.BuildHash, width, height); var input = scene.ToForwardFrameInput();
        var options = new VolumetricCloudOptions { Steps = 8, MaxDistance = 8f,
            Medium = new() { LayerMinimum = new(-5f, -4f, -2f), LayerMaximum = new(5f, 4f, 2f),
                ExtinctionPerWorldUnit = new(.12f, .2f, .3f), Coverage = .75f, Anisotropy = .2f } };
        var job = new RenderAuthoringJob(cooker); using var session = job.CreateSession(paths, settings, effects);
        report.Device = session.DeviceInfo; VolumeResolutionWitness? witness = null;
        try
        {
            foreach (int level in new[] { 0, 2 })
            {
                float[][]? split = null; byte[]? splitPixels = null;
                foreach (bool paired in new[] { false, true })
                {
                string mode = "level" + level + (paired ? "-pair" : "-split");
                var resolution = new VolumeTransportResolutionOptions { DownsampleLevel = level, RelativeDepthTolerance = .05f, UseComputePair = paired };
                var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                    c => VolumeResolutionCompose(c, options, resolution, w => witness = w), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(applied, report);
                File.WriteAllLines(Path.Combine(output, mode + "-diagnostics.ndjson"), applied.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
                Check("volume-low-public-apply-" + mode, applied.Applied, string.Join(";", applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                VolumeResolutionOracle(mode, session, witness!, input.Scene.Camera, width, height, output, level == 0);
                SaveCompositionCapture("volume-" + mode, applied.Application!.Frame!, report, output);
                var values = new[] { witness!.Low.Output.ResourceId, witness.Scattering.ResourceId, witness.Transmission.ResourceId, witness.Weight.ResourceId }
                    .Select(session.ReadPipelineTensor).ToArray();
                if (!paired) { split = values; splitPixels = applied.Application.Frame!.ColorRgba; }
                else
                {
                    double maximum = 0d; bool matches = true;
                    for (int buffer = 0; buffer < values.Length; buffer++) for (int at = 0; at < values[buffer].Length; at++)
                    {
                        double error = Math.Abs(values[buffer][at] - split![buffer][at]); maximum = Math.Max(maximum, error);
                        matches &= error <= 2e-5 + 2e-4 * Math.Abs(split![buffer][at]);
                    }
                    Check("volume-pair-preserves-both-records-level" + level, matches && applied.Application.Frame!.ColorRgba.SequenceEqual(splitPixels!),
                        "Same Scene/medium/samples: both transport records, full composite and gather weights match the frozen existing numeric tolerance; display pixels exact. Maximum component error=" + maximum.ToString("R", CultureInfo.InvariantCulture));
                    Check("volume-pair-one-evaluation-level" + level, witness.Low.Transport.EvaluationPasses.Count == 1,
                        "Both named transport records share a single public Compute invocation.");
                }
                }
            }
            {
                // Explicit SameClassDepthBlend on the same Scene plus a sub-coarse column in front of the near quad.
                var resolution = new VolumeTransportResolutionOptions { DownsampleLevel = 2, RelativeDepthTolerance = .05f,
                    UseComputePair = true, Unmatched = VolumeTransportUnmatchedPolicy.SameClassDepthBlend };
                var nearScene = VolumeResolutionScene(report.BuildHash, width, height, nearThin: true);
                var applied = job.TryApply(session, session.Revision, nearScene, "world", settings, effects,
                    c => VolumeResolutionCompose(c, options, resolution, w => witness = w), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(applied, report);
                File.WriteAllLines(Path.Combine(output, "level2-blend-diagnostics.ndjson"), applied.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
                Check("volume-low-public-apply-level2-blend", applied.Applied, string.Join(";", applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                VolumeResolutionOracle("level2-blend", session, witness!, input.Scene.Camera, width, height, output, false);
                SaveCompositionCapture("volume-level2-blend", applied.Application!.Frame!, report, output);
                // Restore the default-policy level 2 pair for the owned/cold/update checks below.
                var restore = new VolumeTransportResolutionOptions { DownsampleLevel = 2, RelativeDepthTolerance = .05f, UseComputePair = true };
                var back = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                    c => VolumeResolutionCompose(c, options, restore, w => witness = w), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(back, report);
                Check("volume-low-public-apply-level2-restore", back.Applied, string.Join(";", back.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            }
            var current = witness!;
            var frame = session.Capture(input); var tensor = session.ReadPipelineTensor(current.Low.Output.ResourceId);
            var payload = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "volume-low.dpv"), payload);
            var owned = DevelopmentPipelinePackage.Load(payload);
            Check("volume-low-owned-budget", payload.Length <= DevelopmentPipelinePackage.MaximumBytes
                && owned.ColorPipeline!.InspectBuffers().Count(b => b.Lifetime == RenderResourceLifetime.FrameTransient) == 2,
                "Two RenderLevel transient records plus explicit retained diagnostic witnesses are owned within the unchanged physical save limit: " + payload.Length);
            string cookPath = Path.GetFullPath(Path.Combine(output, "cook")), detached = Path.GetFullPath(Path.Combine(output, "cook-detached"));
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output)) + Path.DirectorySeparatorChar;
            if (!cookPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !detached.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new RenderContractException("VERIFY_VOLUME_COOK_PATH");
            int cooks = cooker.CookCount; Directory.Move(cookPath, detached);
            try
            {
                using var restored = owned.CreateRenderer();
                try
                {
                    var cold = restored.CaptureComposition(scene, "world");
                    Check("volume-low-owned-compiler-free-cold", cold.ColorRgba.SequenceEqual(frame.ColorRgba) && cooker.CookCount == cooks
                        && MemoryMarshal.AsBytes(restored.ReadPipelineTensor(current.Low.Output.ResourceId).AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(tensor.AsSpan())),
                        "Cold restores full low-resolution composition HDR bits and displayed pixels with the original Cook folder absent.");
                }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
            }
            finally { Directory.Move(detached, cookPath); }
            var changed = options with { Medium = options.Medium with { Coverage = .45f, DensityOffset = new(.1f, 0f, 0f) } };
            var update = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => VolumeResolutionCompose(c, changed, current.Low.ResolutionOptions, w => witness = w), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(update, report);
            Check("volume-low-complete-value-candidate", update.Applied, "Both S/T producers change through a complete accepted candidate; no per-pass atomic or zero-native-allocation claim.");
            VolumeResolutionOracle("updated", session, witness!, input.Scene.Camera, width, height, output, false);
            var accepted = session.Capture(input); var acceptedBytes = job.SaveCurrent(session); long revision = session.Revision;
            var invalid = job.TryApply(session, revision, scene, "world", settings, effects,
                c => VolumeResolutionCompose(c, changed, current.Low.ResolutionOptions, _ => { }, density: -1f), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(invalid, report);
            File.WriteAllLines(Path.Combine(output, "invalid-diagnostics.ndjson"), invalid.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
            Check("volume-low-failed-candidate-retains", !invalid.Applied && session.Revision == revision
                && invalid.Application?.CandidateTeardown is { Live: 0, AllocationBytes: 0 }
                && acceptedBytes.SequenceEqual(job.SaveCurrent(session)) && accepted.ColorRgba.SequenceEqual(session.Capture(input).ColorRgba),
                "An invalid GPU density rejects the complete two-record candidate and retains accepted Revision, owned values and pixels.");
            long native = session.Resources().Created; var draw = session.Draw(input);
            Check("volume-low-ordinary-gpu-only", draw.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 } && session.Resources().Created == native,
                "Ordinary reduced Compute, diagnostic GPU Copies and full-resolution Color composite require no image CPU transfer or native creation.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("volume-low-resources-returned", report.Teardowns.Count > 0
            && report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "Accepted, replaced, failed and compiler-free cold renderer owners return all tracked GPU resources and allocations.");
    }

    private static void VolumeResolutionOracle(string name, PipelineDevelopmentSession session, VolumeResolutionWitness witness,
        ForwardCamera camera, int width, int height, string output, bool fullResolution)
    {
        var direct = session.ReadPipelineTensor(witness.Direct.ResourceId); var actual = session.ReadPipelineTensor(witness.Low.Output.ResourceId);
        var depth = session.ReadPipelineTensor(witness.Depth.ResourceId); var s = session.ReadPipelineTensor(witness.Scattering.ResourceId);
        var t = session.ReadPipelineTensor(witness.Transmission.ResourceId); var weights = session.ReadPipelineTensor(witness.Weight.ResourceId);
        var extent = witness.Low.Transport.ScatteringDepth.Extent.Resolve(width, height); var view = RenderViewInputs.Create(camera);
        bool valid = actual.All(float.IsFinite) && direct.All(float.IsFinite) && depth.All(float.IsFinite)
            && weights.All(float.IsFinite) && s.All(float.IsFinite) && t.All(float.IsFinite), alpha = true, identity = true, gatherMatches = true, level0Matches = true;
        int foreground = 0, background = 0, classRejected = 0, unmatched = 0, thinPixels = 0, thinUnmatched = 0, blended = 0, skyBlend = 0, nearBlended = 0;
        bool blendPolicy = witness.Low.ResolutionOptions.Unmatched == VolumeTransportUnmatchedPolicy.SameClassDepthBlend;
        double qualitySum = 0d, qualityMaximum = 0d, gatherMaximum = 0d, weightMaximum = 0d, level0Maximum = 0d;
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            int index = (y * width + x) * 4; float z = depth[index]; if (z == 1f) background++; else foreground++;
            var uv = new Vector2((x + .5f) / width, (y + .5f) / height);
            float px = uv.X * extent.Width - .5f, py = uv.Y * extent.Height - .5f;
            int bx = (int)MathF.Floor(px), by = (int)MathF.Floor(py); float fx = px - MathF.Floor(px), fy = py - MathF.Floor(py);
            Vector3 sumS = Vector3.Zero, sumT = Vector3.Zero; float sum = 0f;
            Vector3 blendS = Vector3.Zero, blendT = Vector3.Zero; float blendSum = 0f;
            float viewDepth = z == 1f ? 0f : view.Sample(uv, z).ViewDepth;
            bool allOtherClass = true;
            for (int dy = 0; dy < 2; dy++) for (int dx = 0; dx < 2; dx++)
            {
                int tx = Math.Clamp(bx + dx, 0, extent.Width - 1), ty = Math.Clamp(by + dy, 0, extent.Height - 1);
                int at = (ty * extent.Width + tx) * 4; float tapZ = s[at + 3];
                bool sameClass = (z == 1f) == (tapZ == 1f); allOtherClass &= !sameClass;
                if (!sameClass) { classRejected++; continue; }
                var tapUv = RenderViewInputs.TexelUv(new Vector2((tx + .5f) / extent.Width, (ty + .5f) / extent.Height), width, height);
                float tapViewDepth = tapZ == 1f ? 0f : view.Sample(tapUv, tapZ).ViewDepth;
                if (blendPolicy && z != 1f)
                {
                    float b = 1f / (MathF.Abs(viewDepth - tapViewDepth) + .001f * MathF.Max(MathF.Abs(viewDepth), .01f));
                    blendS += new Vector3(s[at], s[at + 1], s[at + 2]) * b; blendT += new Vector3(t[at], t[at + 1], t[at + 2]) * b; blendSum += b;
                }
                if (z != 1f && MathF.Abs(viewDepth - tapViewDepth) > witness.Low.ResolutionOptions.RelativeDepthTolerance
                    * MathF.Max(MathF.Max(MathF.Abs(viewDepth), MathF.Abs(tapViewDepth)), .01f)) continue;
                float w = (dx == 0 ? 1f - fx : fx) * (dy == 0 ? 1f - fy : fy);
                sumS += new Vector3(s[at], s[at + 1], s[at + 2]) * w; sumT += new Vector3(t[at], t[at + 1], t[at + 2]) * w; sum += w;
            }
            if (blendPolicy && sum <= 1e-8f)
            {
                if (z == 1f) { if (!allOtherClass) skyBlend++; }
                else if (blendSum > 1e-8f) { blended++; if (x == VolumeNearThinColumn) nearBlended++; sumS = blendS; sumT = blendT; sum = blendSum; }
            }
            bool matched = sum > 1e-8f;
            Vector3 expected = matched ? new Vector3(CloudIncoming.X, CloudIncoming.Y, CloudIncoming.Z) * (sumT / sum) + sumS / sum
                : new(CloudIncoming.X, CloudIncoming.Y, CloudIncoming.Z);
            if (!matched) { unmatched++; identity &= actual[index] == CloudIncoming.X && actual[index + 1] == CloudIncoming.Y && actual[index + 2] == CloudIncoming.Z; }
            if (x == width - 11 && z < 1f) { thinPixels++; if (!matched && allOtherClass) thinUnmatched++; }
            weightMaximum = Math.Max(weightMaximum, Math.Abs(weights[index] - sum) / Math.Max(1f, sum));
            gatherMatches &= Math.Abs(weights[index] - sum) <= 5e-5f * Math.Max(1f, sum);
            alpha &= actual[index + 3] == CloudIncoming.W && direct[index + 3] == CloudIncoming.W;
            for (int k = 0; k < 3; k++)
            {
                float reference = k == 0 ? expected.X : k == 1 ? expected.Y : expected.Z;
                double error = Math.Abs(actual[index + k] - reference); gatherMaximum = Math.Max(gatherMaximum, error);
                gatherMatches &= error <= 2e-5 + 2e-4 * Math.Abs(reference);
                double difference = Math.Abs(actual[index + k] - direct[index + k]); qualitySum += difference; qualityMaximum = Math.Max(qualityMaximum, difference);
                level0Maximum = Math.Max(level0Maximum, difference); level0Matches &= difference <= 2e-5 + 2e-4 * Math.Abs(direct[index + k]);
            }
        }
        File.WriteAllBytes(Path.Combine(output, name + "-direct.f32"), MemoryMarshal.AsBytes(direct.AsSpan()).ToArray());
        File.WriteAllBytes(Path.Combine(output, name + "-reduced.f32"), MemoryMarshal.AsBytes(actual.AsSpan()).ToArray());
        File.WriteAllBytes(Path.Combine(output, name + "-depth.f32"), MemoryMarshal.AsBytes(depth.AsSpan()).ToArray());
        File.WriteAllBytes(Path.Combine(output, name + "-scattering-depth.f32"), MemoryMarshal.AsBytes(s.AsSpan()).ToArray());
        File.WriteAllBytes(Path.Combine(output, name + "-transmission.f32"), MemoryMarshal.AsBytes(t.AsSpan()).ToArray());
        File.WriteAllBytes(Path.Combine(output, name + "-weights.f32"), MemoryMarshal.AsBytes(weights.AsSpan()).ToArray());
        string numbers = "extent=" + width + "x" + height + "; reduced=" + extent.Width + "x" + extent.Height + "; foreground=" + foreground
            + "; background=" + background + "; classRejectedTaps=" + classRejected + "; unmatched=" + unmatched + "; thinPixels=" + thinPixels
            + "; thinClassUnmatched=" + thinUnmatched + "; policy=" + witness.Low.ResolutionOptions.Unmatched + "; blended=" + blended + "; nearThinBlended=" + nearBlended + "; skyBlend=" + skyBlend + "; directMeanAbsRGB=" + (qualitySum / (width * height * 3)).ToString("R", CultureInfo.InvariantCulture)
            + "; directMaxAbsRGB=" + qualityMaximum.ToString("R", CultureInfo.InvariantCulture) + "; gatherMax=" + gatherMaximum.ToString("R", CultureInfo.InvariantCulture)
            + "; weightMax=" + weightMaximum.ToString("R", CultureInfo.InvariantCulture) + "; frozen composite tolerance=2e-5+2e-4*abs(reference); weight tolerance=5e-5.";
        File.WriteAllText(Path.Combine(output, name + "-quality.txt"), numbers + "\n");
        Check("volume-low-finite-alpha-" + name, valid && alpha && foreground > 50 && background > 100
            && s.Length == extent.Width * extent.Height * 4 && t.Length == s.Length, "RGBT finite, original alpha exact, NPOT ceil extent and both Depth classes. " + numbers);
        Check("volume-low-nearest-depth-gather-" + name, gatherMatches && identity,
            "Independent CPU nearest four-tap class/ViewDepth-gated gather matches GPU reconstruction; no-match is exact identity. " + numbers);
        if (blendPolicy) Check("volume-low-blend-unmatched-" + name, nearBlended >= 10 && skyBlend == 0 && thinPixels > 0 && thinUnmatched == thinPixels,
            "SameClassDepthBlend: depth-rejected same-class surfaces receive the inverse view-depth blend (matched to the CPU gather above); geometry/background never mix, so the thin foreground with only background taps keeps identity. " + numbers);
        if (fullResolution) Check("volume-low-level0-direct-hdr", level0Matches,
            "Same Scene, medium and explicit callbacks agree with direct Color cloud at level zero; max=" + level0Maximum.ToString("R", CultureInfo.InvariantCulture));
        else Check("volume-low-thin-depth-limit-" + name, classRejected > 0 && thinPixels > 0 && thinUnmatched == thinPixels && unmatched > 0 && qualityMaximum > 0d,
            "A full-resolution thin foreground absent from the coarse grid rejects background transport and remains unchanged. Its missing cloud is an explicit quality limitation, not a correctness match to direct integration. " + numbers);
    }
}
