using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int StaticProbeVisibilityPipelineRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders" or "--probe-inputs")
                || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--probe-inputs")
            || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            var original = StaticProbeAsset.Load(File.ReadAllBytes(Path.Combine(options["--probe-inputs"], "warmRoom.spb")));
            var originalVisibility = StaticProbeVisibilityAsset.Load(File.ReadAllBytes(Path.Combine(options["--probe-inputs"], "warmRoom.spv")));
            var update = StaticProbeAsset.Load(File.ReadAllBytes(Path.Combine(options["--probe-inputs"], "updated.spb")));
            var updateVisibility = StaticProbeVisibilityAsset.Load(File.ReadAllBytes(Path.Combine(options["--probe-inputs"], "updated.spv")));
            originalVisibility.RequireProbe(original.DiffuseProbe); updateVisibility.RequireProbe(update.DiffuseProbe);
            Check("probe-visibility-pipeline-fixed-pairs", original.Kind == StaticProbeAssetKind.Specular && update.Kind == StaticProbeAssetKind.Specular
                && original.DiffuseProbe.Id == "warmRoom" && update.DiffuseProbe.Id == "warmRoom"
                && original.ContentSha256 != update.ContentSha256 && originalVisibility.ContentSha256 != updateVisibility.ContentSha256,
                "Four fixed inputs preserve the previously measured six-face Bake receipts; this suite does not rebake them.");
            StaticProbeReject("visibility-pipeline-mismatched-pair", () => originalVisibility.RequireProbe(update.DiffuseProbe), "PROBE_VISIBILITY_PROBE_MISMATCH");
            Check("probe-visibility-pipeline-budgets", StaticProbePipelineAsset.MaximumBytes == 524288 && StaticProbeVisibilityAsset.MaximumBytes == 524288
                && DevelopmentPipelinePackage.MaximumBytes == 524288 && MaterialProgramBinding.MaximumTextures == 4,
                "TPB2/SPV1/inner DPV and existing sampled-resource capacity are unchanged independent bounds.");
            StaticProbeReject("visibility-pipeline-truncated", () => StaticProbePipelineAsset.Load("TPB2"u8), "PROBE_PIPELINE_SIZE");
            StaticProbeReject("visibility-pipeline-too-large", () => StaticProbePipelineAsset.Load(new byte[524289]), "PROBE_PIPELINE_SIZE");
            var portal = new Vector3(.03125f, -.1f, .25f);
            Check("probe-visibility-pipeline-source-portal", VisibilityReferenceFactor(originalVisibility, portal) == 1 && VisibilityReferenceFactor(updateVisibility, portal) == 0,
                "An independent CPU ray/axis lookup classifies the original portal as open and the updated real partition as closed.");
            File.WriteAllBytes(Path.Combine(output, "baseline.spb"), original.Save()); File.WriteAllBytes(Path.Combine(output, "updated.spb"), update.Save());
            File.WriteAllBytes(Path.Combine(output, "baseline.spv"), originalVisibility.Save()); File.WriteAllBytes(Path.Combine(output, "updated.spv"), updateVisibility.Save());
            AuthoringCatalogCpuChecks();
            if (gpu)
            {
                using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                foreach (bool deferred in new[] { false, true })
                    VisibilityPipelineGpu(new(cooker), cooker, options["--shaders"], output, report, original, originalVisibility, update, updateVisibility, deferred);
                report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    // The fixture deliberately maps game coordinates into the original capture's portal domain through public C#.
    // It demonstrates paired publication; it does not claim that the GravityGate geometry was baked into these room assets.
    private static StaticProbeCoverageBuilder VisibilityPipelineCoverage(ShaderGraphBuilder graph, StaticProbeVisibilityBinding visibility)
        => context => visibility.Factor(context with { WorldPosition = graph.Add(graph.Scale(context.WorldPosition, graph.Constant(.1f)),
            graph.Constant(new Vector3(.03125f, -.1f, .25f), ShaderSemantic.WorldPosition)) });

    private static RenderShaderDefinition VisibilityPipelineMaterial(StaticProbeAsset probe, StaticProbeVisibilityAsset visibility)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var surface = b.MaterialSurface(); var v = StaticProbeVisibility.Bind(b, visibility, probe.DiffuseProbe, "visibility");
        var coverage = VisibilityPipelineCoverage(b.Graph, v);
        var radiance = b.Graph.Add(MaterialDiffuseProbe.Radiance(b, surface, [probe.DiffuseProbe], outsideIrradiance: new(.01f), coverage: coverage),
            MaterialSpecularProbe.Radiance(b, surface, [probe.SpecularProbe!], outsideRadiance: new(.01f), coverage: coverage));
        return b.BuildSurface("visibilityPipelineMaterial", surface with { LightingRadiance = radiance });
    }
    private static RenderGBufferLightingDefinition VisibilityPipelineLighting(StaticProbeAsset probe, StaticProbeVisibilityAsset visibility)
    {
        var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard); var v = StaticProbeVisibility.Bind(b, visibility, probe.DiffuseProbe, "visibility");
        var coverage = VisibilityPipelineCoverage(b.Graph, v);
        var radiance = b.Graph.Add(MaterialDiffuseProbe.Radiance(b, b.Surface, [probe.DiffuseProbe], outsideIrradiance: new(.01f), coverage: coverage),
            MaterialSpecularProbe.Radiance(b, b.Surface, [probe.SpecularProbe!], outsideRadiance: new(.01f), coverage: coverage));
        return b.BuildRadiance("visibilityPipelineLighting", radiance);
    }
    private static StaticProbePipelineBinding[] VisibilityPipelineBindings(string id) => [
        new(StaticProbePipelineBindingTarget.MaterialDefault, "receiver", "probe_0", id, StaticProbePipelineComponent.Diffuse),
        new(StaticProbePipelineBindingTarget.MaterialDefault, "receiver", "reflection_0", id, StaticProbePipelineComponent.Specular),
        new(StaticProbePipelineBindingTarget.MaterialDefault, "receiver", "visibility", id, StaticProbePipelineComponent.Visibility),
        new(StaticProbePipelineBindingTarget.DeferredLighting, "scene", "probe_0", id, StaticProbePipelineComponent.Diffuse),
        new(StaticProbePipelineBindingTarget.DeferredLighting, "scene", "reflection_0", id, StaticProbePipelineComponent.Specular),
        new(StaticProbePipelineBindingTarget.DeferredLighting, "scene", "visibility", id, StaticProbePipelineComponent.Visibility)];

    private static void VisibilityPipelineGpu(RenderAuthoringJob job, ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report,
        StaticProbeAsset original, StaticProbeVisibilityAsset originalVisibility, StaticProbeAsset update, StaticProbeVisibilityAsset updateVisibility, bool deferred)
    {
        string mode = deferred ? "deferred" : "material";
        void Check(string name, bool passed, string detail) => Program.Check(name + "-" + mode, passed, detail);
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(16, 16, 16, 16);
        var material = VisibilityPipelineMaterial(original, originalVisibility); var lighting = VisibilityPipelineLighting(original, originalVisibility);
        var scene = StaticSpecularReceiverScene(report.BuildHash, deferred ? null : material); byte[] pipeline;
        using (var session = job.CreateSession(paths, settings, effects))
        {
            try
            {
                report.Device = session.DeviceInfo;
                var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c =>
                {
                    RenderColor color;
                    if (deferred) color = c.Deferred("scene", "world", "view", lighting, 256L * 1024 * 1024).Color;
                    else { c.Material("receiver", material); color = c.Forward("scene", "world", "view").Color; }
                    var history = c.Resources.History("probeHistory", initial: new(0, 0, 0, 1)); var b = new RenderShaderBuilder();
                    var uv = b.Graph.Input<ShaderFloat2>("uv"); var current = b.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
                    var resolved = b.Graph.Lerp(current, b.Graph.Sample(b.History("previous", history), uv, b.Graph.Constant(0f)), b.Graph.Constant(.25f));
                    var result = c.Color("probeResolve", color, b.Build("visibilityPipelineHistory", resolved)); c.Resources.StoreHistory(history, result); return result;
                }, deferred ? RenderTargetProfile.WindowsDeferred : RenderTargetProfile.WindowsLight);
                Check("probe-visibility-pipeline-author", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Public lighting and one History, with distinct Surface and lighting-stage contracts.");
                if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired); pipeline = job.SaveCurrent(session);
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        var target = deferred ? StaticProbePipelineBindingTarget.DeferredLighting : StaticProbePipelineBindingTarget.MaterialDefault;
        var bindings = VisibilityPipelineBindings(original.DiffuseProbe.Id).Where(b => b.Target == target).ToArray();
        var baseline = StaticProbePipelineAsset.Create(pipeline, [original], [originalVisibility], bindings);
        int cookCount = cooker.CookCount, cacheHits = cooker.CacheHits; var updated = baseline.WithProbe(update, updateVisibility);
        Check("probe-visibility-pipeline-no-cook", cooker.CookCount == cookCount && cooker.CacheHits == cacheHits, "Atomic replacement uses owned products without invoking the cooker.");
        Check("probe-visibility-pipeline-no-op-owner", ReferenceEquals(baseline, baseline.WithProbe(original, originalVisibility)) && ReferenceEquals(baseline, baseline.WithProbe(original)),
            "Identical accepted pair and identical single SPB preserve the whole current archive owner.");
        Check("probe-visibility-pipeline-reverse-canonical", updated.WithProbe(original, originalVisibility).Save().AsSpan().SequenceEqual(baseline.Save()), "Reverse atomic exchange restores exact owned DPV and TPB2 bytes.");
        VisibilityPipelineAlternateNoOp(pipeline, original, originalVisibility, bindings, mode);
        VisibilityPipelinePreserved(baseline, updated, mode);
        VisibilityPipelineRejects(baseline, original, originalVisibility, update, updateVisibility, bindings, mode);
        VisibilityPipelineWire(baseline, mode);
        byte[] originalArchive = baseline.Save(); var input = StaticSpecularReceiverScene(report.BuildHash, null).ToForwardFrameInput(); byte[] oldColor, newColor;
        using (var renderer = baseline.Package.CreateRenderer())
        {
            try
            {
                _ = renderer.CapturePipelineDevelopment(input); oldColor = renderer.CapturePipelineDevelopment(input).ColorRgba;
                var metadata = renderer.InspectColorHistory(); var history = renderer.ReadColorHistory("probeHistory");
                StaticProbeReject("visibility-pipeline-pair-old-warm-" + mode, () => baseline.WithProbe(update, originalVisibility), "PROBE_VISIBILITY_PROBE_MISMATCH");
                Check("probe-visibility-pipeline-old-warm-held", metadata.SequenceEqual(renderer.InspectColorHistory()) && history.AsSpan().SequenceEqual(renderer.ReadColorHistory("probeHistory"))
                    && baseline.Save().AsSpan().SequenceEqual(originalArchive), "Rejected mismatched pair preserves accepted archive and warm history contents/receipts.");
                _ = renderer.DrawPipeline(input); Check("probe-visibility-pipeline-normal-zero", renderer.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Normal drawing adds no image readback or transfer.");
            }
            finally { renderer.Dispose(); report.Teardowns.Add(renderer.Resources()); }
        }
        using (var renderer = updated.Package.CreateRenderer())
        {
            try { _ = renderer.CapturePipelineDevelopment(input); newColor = renderer.CapturePipelineDevelopment(input).ColorRgba; }
            finally { renderer.Dispose(); report.Teardowns.Add(renderer.Resources()); }
        }
        Check("probe-visibility-pipeline-color-changed", !oldColor.AsSpan().SequenceEqual(newColor), "Identical receiver, camera and accumulation order distinguish the open/closed source portal pair.");
        string prefix = deferred ? "" : "material-";
        File.WriteAllBytes(Path.Combine(output, prefix + "baseline.rgba"), oldColor); File.WriteAllBytes(Path.Combine(output, prefix + "updated.rgba"), newColor);
        foreach (var pair in new[] { ("baseline", baseline), ("updated", updated) })
        {
            var loaded = StaticProbePipelineAsset.Load(pair.Item2.Save()); var inspection = loaded.Inspect();
            Check("probe-visibility-pipeline-roundtrip-" + pair.Item1, loaded.Save().AsSpan().SequenceEqual(pair.Item2.Save()) && inspection.Version == 2
                && !inspection.SourceCurrentVerified && inspection.Visibilities.Count == 1 && !inspection.Visibilities[0].SourceCurrentVerified
                && inspection.Bindings.Count == 3 && inspection.Visibilities[0].ProbeContentSha256 == inspection.Probes[0].DiffuseProbeContentSha256,
                "GPU-free strict Load preserves complete pair receipts without claiming the current source.");
            File.WriteAllBytes(Path.Combine(output, prefix + pair.Item1 + ".tpb"), pair.Item2.Save()); File.WriteAllBytes(Path.Combine(output, prefix + pair.Item1 + ".dpv"), pair.Item2.OwnedPipelineBytes);
            File.WriteAllText(Path.Combine(output, prefix + pair.Item1 + "-inspect.json"), JsonSerializer.Serialize(inspection, StaticProbePipelineJson.Default.StaticProbePipelineAssetInspection) + "\n");
            using var cold = loaded.Package.CreateRenderer();
            try
            {
                _ = cold.CapturePipelineDevelopment(input); var rgba = cold.CapturePipelineDevelopment(input).ColorRgba;
                Check("probe-visibility-pipeline-owned-cold-" + pair.Item1, rgba.AsSpan().SequenceEqual(pair.Item1 == "baseline" ? oldColor : newColor), "Owned cold renderer needs no original SPB/SPV files or cooking inputs.");
            }
            finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
        }
        if (deferred) Check("probe-visibility-pipeline-console-fixture", baseline.Package.Deferred!.Id == "scene" && baseline.Package.Deferred.SceneId == "world"
            && baseline.Package.Deferred.ViewId == "view" && baseline.Package.ColorPipeline!.InspectHistory().Length == 1,
            "Console fixture uses the ordinary scene/world/view binding and a single Color History. Explicit coverage maps game coordinates into the source portal domain.");
        Check("probe-visibility-pipeline-reclaimed", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0), "Accepted and cold renderers reclaim tracked resources.");
    }

    private static void VisibilityPipelineAlternateNoOp(byte[] pipeline, StaticProbeAsset probe, StaticProbeVisibilityAsset visibility, StaticProbePipelineBinding[] bindings, string mode)
    {
        void Check(string name, bool passed, string detail) => Program.Check(name + "-" + mode, passed, detail);
        int header = pipeline.AsSpan(0, 4).SequenceEqual("DPV5"u8) ? 16 : 12;
        var raw = new byte[BinaryPrimitives.ReadInt32LittleEndian(pipeline.AsSpan(4))];
        Check("probe-visibility-pipeline-alternate-decode", BrotliDecoder.TryDecompress(pipeline.AsSpan(header), raw, out int written) && written == raw.Length, "Decode the full accepted DPV body.");
        var encoded = new byte[BrotliEncoder.GetMaxCompressedLength(raw.Length)];
        Check("probe-visibility-pipeline-alternate-encode", BrotliEncoder.TryCompress(raw, encoded, out int count, quality: 4, window: 22)
            && count + header <= DevelopmentPipelinePackage.MaximumBytes, "Alternate compressed closure retains the unchanged inner DPV budget.");
        var alternate = new byte[header + count]; pipeline.AsSpan(0, header).CopyTo(alternate);
        BinaryPrimitives.WriteInt32LittleEndian(alternate.AsSpan(8), count); encoded.AsSpan(0, count).CopyTo(alternate.AsSpan(header));
        var archive = StaticProbePipelineAsset.Create(alternate, [probe], [visibility], bindings);
        Check("probe-visibility-pipeline-alternate-no-op", !pipeline.AsSpan().SequenceEqual(alternate) && ReferenceEquals(archive, archive.WithProbe(probe, visibility))
            && archive.Save().AsSpan().SequenceEqual(archive.WithProbe(probe, visibility).Save()), "An accepted alternate DPV compression keeps all bytes on identical-pair no-op.");
    }
    private static void VisibilityPipelinePreserved(StaticProbePipelineAsset baseline, StaticProbePipelineAsset updated, string mode)
    {
        void Check(string name, bool passed, string detail) => Program.Check(name + "-" + mode, passed, detail);
        var a = baseline.Package; var b = updated.Package;
        Check("probe-visibility-pipeline-layout-preserved", a.Settings == b.Settings && a.MaterialCacheKey == b.MaterialCacheKey && a.PostCacheKey == b.PostCacheKey
            && JsonSerializer.Serialize(a.ColorPipeline!.Inspect(), StaticProbePipelineJson.Default.ColorPassInspectionArray) == JsonSerializer.Serialize(b.ColorPipeline!.Inspect(), StaticProbePipelineJson.Default.ColorPassInspectionArray)
            && a.ColorPipeline.InspectHistory().SequenceEqual(b.ColorPipeline.InspectHistory()) && a.ColorPipeline.InspectBuffers().SequenceEqual(b.ColorPipeline.InspectBuffers())
            && a.ColorPipeline.InspectImages().SequenceEqual(b.ColorPipeline.InspectImages()), "Settings, shaders, declared Pass/Resource/History layout remain unchanged.");
        bool materialProducts = a.MaterialPrograms is null ? b.MaterialPrograms is null : a.MaterialPrograms.Programs.All(p => p.Value.ExportFiles().All(f => f.Value.AsSpan().SequenceEqual(b.MaterialPrograms!.Programs[p.Key].ExportFiles()[f.Key])));
        bool deferredProducts = a.Deferred is null ? b.Deferred is null : a.Deferred.Lighting.ExportFiles().All(f => f.Value.AsSpan().SequenceEqual(b.Deferred!.Lighting.ExportFiles()[f.Key]))
            && a.Deferred.DefaultGeometry.ExportFiles().All(f => f.Value.AsSpan().SequenceEqual(b.Deferred!.DefaultGeometry.ExportFiles()[f.Key]))
            && a.Deferred.Lighting.Program.IrSha256 == b.Deferred!.Lighting.Program.IrSha256;
        Check("probe-visibility-pipeline-all-products-preserved", materialProducts && deferredProducts, "Every Material or Deferred Shader product/IR stays owned and unchanged.");
        Check("probe-visibility-pipeline-all-paths-exchanged", updated.Inspect().Bindings.All(binding => binding.CubeSha256 != baseline.Inspect().Bindings.Single(old => old.Binding == binding.Binding).CubeSha256),
            "All three explicit diffuse, specular and visibility paths change together.");
    }
    private static void VisibilityPipelineRejects(StaticProbePipelineAsset baseline, StaticProbeAsset original, StaticProbeVisibilityAsset originalVisibility,
        StaticProbeAsset update, StaticProbeVisibilityAsset updateVisibility, StaticProbePipelineBinding[] bindings, string mode)
    {
        void Check(string name, bool passed, string detail) => Program.Check(name + "-" + mode, passed, detail);
        void StaticProbeReject(string name, Action action, string expected) => Program.StaticProbeReject(name + "-" + mode, action, expected);
        byte[] pipeline = baseline.OwnedPipelineBytes; var frozen = baseline.Save();
        StaticProbeReject("visibility-pipeline-tpb1-refuses", () => StaticProbePipelineAsset.Create(pipeline, [original], bindings), "PROBE_PIPELINE_VISIBILITY_RECEIPT_REQUIRED");
        StaticProbeReject("visibility-pipeline-single-change", () => baseline.WithProbe(update), "PROBE_PIPELINE_VISIBILITY_PAIR_REQUIRED");
        StaticProbeReject("visibility-pipeline-mixed-create", () => StaticProbePipelineAsset.Create(pipeline, [original], [updateVisibility], bindings), "PROBE_VISIBILITY_PROBE_MISMATCH");
        StaticProbeReject("visibility-pipeline-mixed-update", () => baseline.WithProbe(update, originalVisibility), "PROBE_VISIBILITY_PROBE_MISMATCH");
        StaticProbeReject("visibility-pipeline-missing-receipt", () => StaticProbePipelineAsset.Create(pipeline, [original], [], bindings), "PROBE_PIPELINE_VISIBILITIES");
        StaticProbeReject("visibility-pipeline-duplicate-receipt", () => StaticProbePipelineAsset.Create(pipeline, [original], [originalVisibility, originalVisibility], bindings), "PROBE_PIPELINE_VISIBILITY_ID");
        StaticProbeReject("visibility-pipeline-missing-target-path", () => StaticProbePipelineAsset.Create(pipeline, [original], [originalVisibility], bindings.Where(b => b.Component != StaticProbePipelineComponent.Visibility).ToArray()), "PROBE_PIPELINE_VISIBILITY_RECEIPT_REQUIRED");
        StaticProbeReject("visibility-pipeline-duplicate-path", () => StaticProbePipelineAsset.Create(pipeline, [original], [originalVisibility], bindings.Append(bindings[0]).ToArray()), "PROBE_PIPELINE_DUPLICATE_PATH");
        var moved = ProbePipelineChangedAsset(original, position: original.DiffuseProbe.Position + new Vector3(.1f, 0, 0), box: original.SpecularProbe!.ParallaxBox);
        var movedVisibility = StaticProbeVisibilityAsset.Create(moved, originalVisibility.DistanceCube);
        StaticProbeReject("visibility-pipeline-moved-pair", () => baseline.WithProbe(moved, movedVisibility), "PROBE_PIPELINE_PLACEMENT_REQUIRES_AUTHORING");
        var alteredRecipe = ProbeBudgetSyntheticAsset(original.SpecularOptions! with { NearPlane = originalVisibility.NearPlane + .01f }, true);
        var alteredVisibility = StaticProbeVisibilityAsset.Create(alteredRecipe, originalVisibility.DistanceCube);
        StaticProbeReject("visibility-pipeline-axis-constants", () => baseline.WithProbe(alteredRecipe, alteredVisibility), "PROBE_PIPELINE_VISIBILITY_LAYOUT_REQUIRES_AUTHORING");
        var other = ProbePipelineChangedAsset(original, id: "unused", box: original.SpecularProbe.ParallaxBox); var otherVisibility = StaticProbeVisibilityAsset.Create(other, originalVisibility.DistanceCube);
        var otherBindings = bindings.Select(b => b == bindings[0] ? b with { ProbeId = "unused" } : b).ToArray();
        StaticProbeReject("visibility-pipeline-unused-receipt", () => StaticProbePipelineAsset.Create(pipeline, [original, other], [originalVisibility, otherVisibility], otherBindings), "PROBE_PIPELINE_VISIBILITY_UNUSED");
        Check("probe-visibility-pipeline-rejections-held", baseline.Save().AsSpan().SequenceEqual(frozen), "Pure preflight rejections preserve every accepted byte.");
    }
    private static void VisibilityPipelineWire(StaticProbePipelineAsset asset, string mode)
    {
        byte[] original = asset.Save();
        void Mutate(string tag, Action<byte[]> mutate, string expected, bool repair = true)
        { var bytes = original.ToArray(); mutate(bytes); if (repair) SHA256.HashData(bytes.AsSpan(48), bytes.AsSpan(16, 32)); StaticProbeReject("visibility-pipeline-wire-" + tag + "-" + mode, () => StaticProbePipelineAsset.Load(bytes), expected); }
        Mutate("magic", b => b[0] ^= 1, "PROBE_PIPELINE_MAGIC"); Mutate("version", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), 1), "PROBE_PIPELINE_VERSION");
        Mutate("schema", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), 1), "PROBE_PIPELINE_SCHEMA");
        Mutate("digest", b => b[^1] ^= 1, "PROBE_PIPELINE_BODY_HASH", false); Mutate("dpv-length", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(48), int.MaxValue), "PROBE_PIPELINE_BLOCK_LENGTH");
        int offset = 52 + asset.OwnedPipelineBytes.Length; offset += 4;
        for (int i = 0; i < asset.Inspect().Probes.Count; i++) offset += 4 + asset.Inspect().Probes[i].SavedBytes;
        int visibilityCount = offset; Mutate("visibility-count", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(visibilityCount), int.MaxValue), "PROBE_PIPELINE_VISIBILITIES");
        int visibilityBlock = offset + 4; Mutate("visibility-block", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(visibilityBlock), 524289), "PROBE_PIPELINE_BLOCK_LENGTH");
        int visibilityMagic = offset + 8; Mutate("visibility-magic", b => b[visibilityMagic] ^= 1, "PROBE_VISIBILITY_MAGIC");
        var trailing = original.Concat(new byte[] { 0 }).ToArray(); BinaryPrimitives.WriteUInt32LittleEndian(trailing.AsSpan(8), (uint)(trailing.Length - 48)); SHA256.HashData(trailing.AsSpan(48), trailing.AsSpan(16, 32));
        StaticProbeReject("visibility-pipeline-wire-trailing-" + mode, () => StaticProbePipelineAsset.Load(trailing), "PROBE_PIPELINE_TRAILING");
    }
}
