using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int StaticProbePipelineRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            AuthoringCatalogCpuChecks();
            Check("probe-pipeline-independent-bounds", StaticProbePipelineAsset.MaximumBytes == 524288 && StaticProbeAsset.MaximumBytes == 1048576 && DevelopmentPipelinePackage.MaximumBytes == 524288, "TPB1, standalone SPB1 and inner DPV have independent strict budgets.");
            StaticProbeReject("pipeline-truncated", () => StaticProbePipelineAsset.Load("TPB1"u8), "PROBE_PIPELINE_SIZE");
            StaticProbeReject("pipeline-over-limit", () => StaticProbePipelineAsset.Load(new byte[524289]), "PROBE_PIPELINE_SIZE");
            if (gpu)
            {
                using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                StaticProbePipelineGpu(new RenderAuthoringJob(cooker), cooker, options["--shaders"], output, report); report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    private static void StaticProbePipelineGpu(RenderAuthoringJob job, ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(16, 16, 16, 16);
        var captureBuilder = new RenderShaderBuilder(RenderShaderKind.Material); var captureSurface = captureBuilder.MaterialSurface(); var gain = captureBuilder.Uniform("captureGain", 1f);
        var captureMaterial = captureBuilder.BuildSurface("pipelineProbeCapture", captureSurface with
        {
            LightingRadiance = captureBuilder.Graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor),
            Emission = captureBuilder.Graph.Scale(captureBuilder.Graph.Constant(new Vector3(.3f, .4f, .5f), ShaderSemantic.LinearColor), gain.Expression)
        });
        var captureScene = StaticProbeRoomScene(report.BuildHash, captureMaterial); byte[] captureBytes;
        using (var session = job.CreateSession(paths, settings, effects))
        {
            try
            {
                report.Device = session.DeviceInfo;
                var applied = job.TryApply(session, session.Revision, captureScene, "world", settings, effects, c => { c.Material("room", captureMaterial); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
                Check("probe-pipeline-capture-source", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Public bounded direct/emission-only source.");
                if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired); captureBytes = job.SaveCurrent(session);
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        File.WriteAllBytes(Path.Combine(output, "capture-source.dpv"), captureBytes); var capturePackage = DevelopmentPipelinePackage.Load(captureBytes); var source = captureScene.ToForwardFrameInput();
        var options = new StaticSpecularProbeCaptureOptions("room", Vector3.Zero, 64, 16, StaticDiffuseProbeSource.DirectAndEmissionOnly) { DiffuseSize = 3, SpecularSize = 8, Samples = 16 };
        var baked = new StaticSpecularProbeBakeJob().Bake(capturePackage, source, options); report.Teardowns.Add(baked.Teardown);
        var baselineProbe = StaticProbeAsset.Create(baked.Probe, options); baselineProbe.RequireCurrentSource(capturePackage, source);
        var changedBinding = source.Scene.Materials[0].ProgramBinding!.WithUniforms(new Dictionary<string, float[]> { ["captureGain"] = [.05f] });
        var changedSource = source with { Scene = source.Scene with { Materials = source.Scene.Materials.Select((m, i) => i == 0 ? m with { ProgramBinding = changedBinding } : m).ToArray() } };
        StaticProbeReject("pipeline-capture-source-stale", () => baselineProbe.RequireCurrentSource(capturePackage, changedSource), "PROBE_CAPTURE_SOURCE_STALE");
        var rebaked = baselineProbe.Rebake(capturePackage, changedSource); report.Teardowns.Add(rebaked.Teardown); var updatedProbe = rebaked.Asset;
        updatedProbe.RequireCurrentSource(capturePackage, changedSource);
        Check("probe-pipeline-real-rebake", baked.CapturedFaces == 6 && rebaked.CapturedFaces == 6 && baked.ExplicitLinearTensorReadbackBytes == 24576 && rebaked.ExplicitLinearTensorReadbackBytes == 24576
            && baselineProbe.DiffuseProbe.DiffuseCube.ContentSha256 != updatedProbe.DiffuseProbe.DiffuseCube.ContentSha256 && baselineProbe.SpecularProbe!.SpecularCube.ContentSha256 != updatedProbe.SpecularProbe!.SpecularCube.ContentSha256,
            "Explicit actual six-face Bake/Rebake changed radiance at identical placement/shape.");
        File.WriteAllBytes(Path.Combine(output, "baseline.spb"), baselineProbe.Save()); File.WriteAllBytes(Path.Combine(output, "updated.spb"), updatedProbe.Save());
        File.WriteAllBytes(Path.Combine(output, "captured-baseline.cub"), CubePayload.Encode(baked.CapturedRadiance));
        File.WriteAllBytes(Path.Combine(output, "captured-updated.cub"), CubePayload.Encode(rebaked.CapturedRadiance));
        var receiver = StaticSpecularReceiverScene(report.BuildHash, null); StaticProbePipelineAsset? deferredArchive = null;
        foreach (bool deferred in new[] { false, true })
        {
            string mode = deferred ? "deferred" : "material"; byte[] pipeline;
            using (var session = job.CreateSession(paths, settings, effects))
            {
                try
                {
                    RenderShaderDefinition? material = null;
                    var authored = deferred ? StaticSpecularLighting([baselineProbe.SpecularProbe!], true) : null;
                    var built = job.Build(c =>
                    {
                        RenderColor color;
                        if (deferred) color = c.Deferred("scene", "world", "view", authored!, 256L * 1024 * 1024).Color;
                        else
                        {
                            var sun = RenderLight.Directional("sun", Vector3.UnitZ, Vector3.One, 1, true);
                            var shadow = c.DirectionalShadow("receiverMap", "world", sun, Matrix4x4.CreateScale(1, 1, -1), 32);
                            material = ProbePipelineReceiverMaterial(baselineProbe.SpecularProbe!, shadow, sun);
                            c.Material("receiver", material); color = c.Forward("scene", "world", "view").Color;
                        }
                        var history = c.Resources.History("probeHistory", initial: new(0, 0, 0, 1)); var b = new RenderShaderBuilder();
                        var uv = b.Graph.Input<ShaderFloat2>("uv"); var current = b.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
                        var resolved = b.Graph.Lerp(current, b.Graph.Sample(b.History("previous", history), uv, b.Graph.Constant(0f)), b.Graph.Constant(.5f));
                        var outputColor = c.Color("probeResolve", color, b.Build("probePipelineHistory", resolved)); c.Resources.StoreHistory(history, outputColor); return outputColor;
                    }, deferred ? RenderTargetProfile.WindowsDeferred : RenderTargetProfile.WindowsLight, session.Capabilities);
                    Check("probe-pipeline-author-build-" + mode, built.Succeeded, built.Diagnostics.Length == 0 ? "Public lighting declaration and one History." : string.Join("\n", built.Diagnostics.Select(d => d.ToString())));
                    var scene = deferred ? receiver : StaticSpecularReceiverScene(report.BuildHash, material);
                    var applied = session.TryApplyAuthoring(session.Revision, built.RequirePlan(), settings, effects, scene, "world", built.MaterialPrograms);
                    Check("probe-pipeline-author-" + mode, applied.Applied, applied.Code ?? "Applied");
                    if (applied.PreviousTeardown is { } retired) report.Teardowns.Add(retired); pipeline = job.SaveCurrent(session);
                }
                finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            }
            var target = deferred ? StaticProbePipelineBindingTarget.DeferredLighting : StaticProbePipelineBindingTarget.MaterialDefault;
            string targetId = deferred ? "scene" : "receiver";
            StaticProbePipelineBinding[] bindings = [new(target, targetId, "probe_0", "room", StaticProbePipelineComponent.Diffuse), new(target, targetId, "reflection_0", "room", StaticProbePipelineComponent.Specular)];
            var baseline = StaticProbePipelineAsset.Create(pipeline, [baselineProbe], bindings); int cookCount = cooker.CookCount, cacheHits = cooker.CacheHits;
            var updated = baseline.WithProbe(updatedProbe);
            Check("probe-pipeline-identical-probe-bytes-" + mode, baseline.WithProbe(baselineProbe).Save().AsSpan().SequenceEqual(baseline.Save()), "An identical Probe retains canonical accepted TPB bytes for Console no-op handling.");
            ProbePipelineAlternateEncodingNoOp(pipeline, baselineProbe, bindings, mode);
            Check("probe-pipeline-no-cook-" + mode, cookCount == cooker.CookCount && cacheHits == cooker.CacheHits, "WithProbe uses only owned products and typed binding replacement.");
            ProbePipelinePreserved(baseline, updated, mode); ProbePipelineRoundtrip(baseline, mode + "-baseline"); ProbePipelineRoundtrip(updated, mode + "-updated");
            ProbePipelineRejections(baseline, baselineProbe, updatedProbe, bindings, mode); ProbePipelineWireRejections(baseline, mode);
            var originalBytes = baseline.Save(); var sceneInput = receiver.ToForwardFrameInput(); byte[] baselineColor, updatedColor;
            using (var renderer = baseline.Package.CreateRenderer())
            {
                try
                {
                    _ = renderer.CapturePipelineDevelopment(sceneInput); baselineColor = renderer.CapturePipelineDevelopment(sceneInput).ColorRgba;
                    var before = renderer.InspectColorHistory();
                    StaticProbeReject("pipeline-failed-placement-held-" + mode, () => baseline.WithProbe(ProbePipelineChangedAsset(baselineProbe, position: new(.125f, 0, 0))), "PROBE_PIPELINE_PLACEMENT_REQUIRES_AUTHORING");
                    Check("probe-pipeline-old-warm-history-" + mode, before.SequenceEqual(renderer.InspectColorHistory()) && baseline.Save().AsSpan().SequenceEqual(originalBytes), "Rejected pure candidate keeps old archive and active warm GPU history.");
                    _ = renderer.DrawPipeline(sceneInput); Check("probe-pipeline-normal-readback-zero-" + mode, renderer.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Normal Draw performs no image readback.");
                }
                finally { renderer.Dispose(); report.Teardowns.Add(renderer.Resources()); }
            }
            using (var renderer = updated.Package.CreateRenderer())
            {
                try { _ = renderer.CapturePipelineDevelopment(sceneInput); updatedColor = renderer.CapturePipelineDevelopment(sceneInput).ColorRgba; }
                finally { renderer.Dispose(); report.Teardowns.Add(renderer.Resources()); }
            }
            Check("probe-pipeline-real-radiance-change-" + mode, !baselineColor.AsSpan().SequenceEqual(updatedColor), "Same receiver/History accumulation order with actual new owned Cube radiance changes Color.");
            File.WriteAllBytes(Path.Combine(output, mode + "-baseline.rgba"), baselineColor); File.WriteAllBytes(Path.Combine(output, mode + "-updated.rgba"), updatedColor);
            File.WriteAllBytes(Path.Combine(output, mode + "-baseline.tpb"), baseline.Save()); File.WriteAllBytes(Path.Combine(output, mode + "-updated.tpb"), updated.Save());
            if (deferred)
            {
                deferredArchive = baseline; File.WriteAllBytes(Path.Combine(output, "baseline.tpb"), baseline.Save()); File.WriteAllBytes(Path.Combine(output, "updated.tpb"), updated.Save());
                File.WriteAllBytes(Path.Combine(output, "baseline.dpv"), baseline.OwnedPipelineBytes); File.WriteAllBytes(Path.Combine(output, "updated.dpv"), updated.OwnedPipelineBytes);
                File.WriteAllText(Path.Combine(output, "baseline-inspect.json"), JsonSerializer.Serialize(baseline.Inspect(), StaticProbePipelineJson.Default.StaticProbePipelineAssetInspection) + "\n");
                File.WriteAllText(Path.Combine(output, "updated-inspect.json"), JsonSerializer.Serialize(updated.Inspect(), StaticProbePipelineJson.Default.StaticProbePipelineAssetInspection) + "\n");
            }
        }
        Check("probe-pipeline-console-fixture", deferredArchive is not null && deferredArchive.Package.ColorPipeline!.InspectHistory().Length == 1 && deferredArchive.Package.Deferred!.Binding.Cubes.Keys.Order(StringComparer.Ordinal).SequenceEqual(new[] { "probe_0", "reflection_0" }) && deferredArchive.Inspect().Probes[0].InfluenceRadius == 64,
            "Console/SDK fixture: Deferred scene/world/view, one Color History, radius64 and explicit two component bindings; no AO/SSR.");
    }

    private static RenderShaderDefinition ProbePipelineReceiverMaterial(StaticSpecularProbe probe, RenderDirectionalShadow shadow, RenderLight light)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; b.SetLighting(new RenderLighting([light])); var s = b.MaterialSurface();
        var worldPosition = g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var radiance = g.Add(MaterialSpecularProbe.Radiance(b, s, [probe]), MaterialDiffuseProbe.Radiance(b, s, [probe.DiffuseProbe]));
        var untouched = g.Rgb(g.SampleCube(b.Cube("untouched", probe.DiffuseProbe.DiffuseCube), g.Constant(Vector3.UnitZ, ShaderSemantic.WorldDirection), g.Constant(0f)));
        radiance = g.Add(radiance, g.Scale(untouched, g.Constant(.01f)));
        radiance = g.Add(radiance, g.Scale(MaterialLighting.Direct(g, s), g.Constant(.001f)));
        var visible = g.ShadowVisibility(b.Shadow("retainedShadow", shadow), worldPosition);
        return b.BuildSurface("probePipelineReceiver", s with { LightingRadiance = g.Scale(radiance, g.Add(g.Constant(.999f), g.Multiply(visible, g.Constant(.001f)))) });
    }

    private static void ProbePipelineAlternateEncodingNoOp(byte[] pipeline, StaticProbeAsset probe, StaticProbePipelineBinding[] bindings, string tag)
    {
        _ = DevelopmentPipelinePackage.Load(pipeline);
        int header = pipeline.AsSpan(0, 4).SequenceEqual("DPV5"u8) ? 16 : 12;
        Check("probe-pipeline-alternate-compressed-format-" + tag,
            pipeline.AsSpan(0, 4).SequenceEqual("DPV3"u8) || pipeline.AsSpan(0, 4).SequenceEqual("DPV4"u8)
                || pipeline.AsSpan(0, 4).SequenceEqual("DPV5"u8) || pipeline.AsSpan(0, 4).SequenceEqual("DPV6"u8),
            "The no-op regression uses an actual accepted compressed owned DPV closure.");
        var raw = new byte[BinaryPrimitives.ReadInt32LittleEndian(pipeline.AsSpan(4))];
        Check("probe-pipeline-alternate-decode-" + tag, BrotliDecoder.TryDecompress(pipeline.AsSpan(header), raw, out int written) && written == raw.Length,
            "Decode the complete validated DPV body without changing configuration or products.");
        var compressed = new byte[BrotliEncoder.GetMaxCompressedLength(raw.Length)];
        Check("probe-pipeline-alternate-encode-" + tag, BrotliEncoder.TryCompress(raw, compressed, out int count, quality: 4, window: 22)
            && count + header <= DevelopmentPipelinePackage.MaximumBytes, "A different valid compression quality remains within the unchanged inner DPV budget.");
        var alternate = new byte[header + count]; pipeline.AsSpan(0, header).CopyTo(alternate);
        BinaryPrimitives.WriteInt32LittleEndian(alternate.AsSpan(8), count); compressed.AsSpan(0, count).CopyTo(alternate.AsSpan(header));
        var package = DevelopmentPipelinePackage.Load(alternate);
        Check("probe-pipeline-alternate-valid-different-bytes-" + tag, !pipeline.AsSpan().SequenceEqual(alternate)
            && package.MaterialCacheKey == DevelopmentPipelinePackage.Load(pipeline).MaterialCacheKey,
            "Different compressed bytes restore the same actual Shader closure.");
        var archive = StaticProbePipelineAsset.Create(alternate, [probe], bindings); var before = archive.Save();
        var noOp = archive.WithProbe(StaticProbeAsset.Load(probe.Save()));
        Check("probe-pipeline-alternate-identical-probe-no-op-" + tag, ReferenceEquals(archive, noOp) && noOp.ContentSha256 == archive.ContentSha256
            && noOp.Save().AsSpan().SequenceEqual(before) && noOp.OwnedPipelineBytes.AsSpan().SequenceEqual(alternate),
            "An identical complete SPB receipt returns the accepted archive, preserving noncanonical inner DPV bytes and Console epoch/History no-op semantics.");
    }

    private static void ProbePipelineRoundtrip(StaticProbePipelineAsset original, string tag)
    {
        var bytes = original.Save(); var loaded = StaticProbePipelineAsset.Load(bytes);
        Check("probe-pipeline-roundtrip-" + tag, bytes.AsSpan().SequenceEqual(loaded.Save()) && original.ContentSha256 == loaded.ContentSha256 && original.OwnedPipelineBytes.AsSpan().SequenceEqual(loaded.OwnedPipelineBytes), "TPB1/SPB1/DPV full owned bytes and complete archive SHA survive bounded restore.");
        var inspect = loaded.Inspect(); Check("probe-pipeline-inspect-receipts-" + tag, !inspect.SourceCurrentVerified && inspect.Probes.Count == 1 && inspect.Bindings.Count == 2 && inspect.OwnedPipelineSha256 == loaded.Package.PayloadSha256, "Read-only inspect reports stored receipts and explicit paths without claiming current capture source.");
        bytes[0] ^= 1; var pipeline = loaded.OwnedPipelineBytes; pipeline[0] ^= 1;
        Check("probe-pipeline-owned-byte-isolation-" + tag, loaded.Save()[0] == (byte)'T' && loaded.OwnedPipelineBytes[0] == (byte)'D', "Caller byte-array mutation cannot modify restored archive or pipeline.");
    }
    private static void ProbePipelinePreserved(StaticProbePipelineAsset baseline, StaticProbePipelineAsset updated, string tag)
    {
        var a = baseline.Package; var b = updated.Package;
        Check("probe-pipeline-settings-preserved-" + tag, a.Settings == b.Settings, "Render and output settings remain exact.");
        Check("probe-pipeline-default-products-preserved-" + tag, a.MaterialCacheKey == b.MaterialCacheKey && a.PostCacheKey == b.PostCacheKey,
            "Default Material and Post compiled product keys remain exact.");
        var ac = a.ColorPipeline!; var bc = b.ColorPipeline!;
        Check("probe-pipeline-color-passes-preserved-" + tag,
            JsonSerializer.Serialize(ac.Inspect(), StaticProbePipelineJson.Default.ColorPassInspectionArray) == JsonSerializer.Serialize(bc.Inspect(), StaticProbePipelineJson.Default.ColorPassInspectionArray),
            "All Color Passes, sampled dependencies, Shader keys, Uniform values and View reads remain exact.");
        Check("probe-pipeline-resources-preserved-" + tag, ac.OutputResource == bc.OutputResource && ac.ResourceProfile == bc.ResourceProfile && ac.StorageBufferBudget == bc.StorageBufferBudget
            && ac.InspectHistory().SequenceEqual(bc.InspectHistory()) && ac.InspectBuffers().SequenceEqual(bc.InspectBuffers()) && ac.InspectImages().SequenceEqual(bc.InspectImages()),
            "Output, resource profile/budget and every History/Buffer/Image declaration remain exact.");
        using var compositionBefore = JsonDocument.Parse(RenderTargetCompositionJson.Write(ac.Composition!));
        using var compositionAfter = JsonDocument.Parse(RenderTargetCompositionJson.Write(bc.Composition!));
        Check("probe-pipeline-composition-structure-preserved-" + tag,
            compositionBefore.RootElement.EnumerateObject().Where(p => p.Name != "identity").Select(p => p.Name + ":" + p.Value.GetRawText())
                .SequenceEqual(compositionAfter.RootElement.EnumerateObject().Where(p => p.Name != "identity").Select(p => p.Name + ":" + p.Value.GetRawText())),
            "Every Target declaration/capability/selection, lowered Pass/Resource and History policy is preserved; only the binding-dependent identity is considered separately.");
        bool bindingChanged = a.Deferred is not null && a.Deferred.Binding.StaticContentSha256 != b.Deferred!.Binding.StaticContentSha256;
        Check("probe-pipeline-composition-identity-" + tag, bindingChanged ? ac.Composition!.Identity != bc.Composition!.Identity : ac.Composition!.Identity == bc.Composition!.Identity,
            "Deferred composition identity includes StaticContentSha256 and follows the changed Cube binding; unchanged binding identity remains exact.");
        var ap = a.MaterialPrograms; var bp = b.MaterialPrograms;
        if (ap is not null)
        {
            Check("probe-pipeline-material-products-preserved-" + tag, bp is not null && ap.Programs.Keys.Order(StringComparer.Ordinal).SequenceEqual(bp.Programs.Keys.Order(StringComparer.Ordinal)) && ap.Programs.All(p => p.Value.Fragment.IrSha256 == bp.Programs[p.Key].Fragment.IrSha256 && p.Value.ExportFiles().All(f => f.Value.AsSpan().SequenceEqual(bp.Programs[p.Key].ExportFiles()[f.Key])))
                && ap.DeclaredShadows.Keys.Order(StringComparer.Ordinal).SequenceEqual(bp.DeclaredShadows.Keys.Order(StringComparer.Ordinal)) && ap.DeclaredShadows.All(p => p.Value.ContentSha256 == bp.DeclaredShadows[p.Key].ContentSha256), "Every owned Material IR/product and named Shadow declaration is unchanged.");
            if (ap.Defaults.TryGetValue("receiver", out var ar))
                Check("probe-pipeline-other-material-values-preserved-" + tag, ar.Cubes["untouched"].ContentSha256 == bp!.Defaults["receiver"].Cubes["untouched"].ContentSha256
                    && ar.Lighting!.ContentSha256 == bp.Defaults["receiver"].Lighting!.ContentSha256 && ar.Shadows["retainedShadow"].ContentSha256 == bp.Defaults["receiver"].Shadows["retainedShadow"].ContentSha256,
                    "The extra ordinary Cube, Light and actual named Shadow binding are retained at the same Material default.");
        }
        if (a.Deferred is { } ad)
        {
            var bd = b.Deferred!;
            Check("probe-pipeline-deferred-products-preserved-" + tag, ad.DefaultGeometry.Manifest.CacheKey == bd.DefaultGeometry.Manifest.CacheKey && ad.Lighting.Program.IrSha256 == bd.Lighting.Program.IrSha256
                && ad.Lighting.ExportFiles().All(f => f.Value.AsSpan().SequenceEqual(bd.Lighting.ExportFiles()[f.Key])) && ad.DefaultGeometry.ExportFiles().All(f => f.Value.AsSpan().SequenceEqual(bd.DefaultGeometry.ExportFiles()[f.Key]))
                && ad.Binding.Shadows.All(p => p.Value.ContentSha256 == bd.Binding.Shadows[p.Key].ContentSha256), "Deferred geometry/lighting IR and compiled bytes plus Shadow values are preserved.");
        }
    }
    private static void ProbePipelineRejections(StaticProbePipelineAsset baseline, StaticProbeAsset original, StaticProbeAsset update, StaticProbePipelineBinding[] bindings, string tag)
    {
        byte[] frozen = baseline.Save(); byte[] pipeline = baseline.OwnedPipelineBytes;
        var partial = StaticProbePipelineAsset.Create(pipeline, [original], [bindings[0]]); var partialUpdate = partial.WithProbe(update);
        var untouched = bindings[1];
        TextureCubeAsset OtherCube(StaticProbePipelineAsset a) => untouched.Target == StaticProbePipelineBindingTarget.DeferredLighting ? a.Package.Deferred!.Binding.Cubes[untouched.CubeName] : a.Package.MaterialPrograms!.Defaults[untouched.TargetId].Cubes[untouched.CubeName];
        Check("probe-pipeline-unlisted-cube-preserved-" + tag, OtherCube(partial).ContentSha256 == OtherCube(partialUpdate).ContentSha256 && OtherCube(partialUpdate).ContentSha256 == original.SpecularProbe!.SpecularCube.ContentSha256,
            "Only explicit paths are replaced; other declared Cube values remain fully owned and unchanged.");
        var second = ProbePipelineChangedAsset(original, id: "second"); var secondUpdate = ProbePipelineChangedAsset(update, id: "second");
        var pair = StaticProbePipelineAsset.Create(pipeline, [original, second], [bindings[0], bindings[1] with { ProbeId = "second" }]);
        var pairUpdate = pair.WithProbe(secondUpdate);
        Check("probe-pipeline-two-explicit-donors-" + tag, pairUpdate.Inspect().Probes.Count == 2 && pairUpdate.Inspect().Probes.Single(p => p.Id == "room").ContentSha256 == original.ContentSha256
            && pairUpdate.Inspect().Probes.Single(p => p.Id == "second").ContentSha256 == secondUpdate.ContentSha256,
            "Two stored recipes are independently addressed and the other Probe is retained.");
        var diffuseOnly = StaticProbeAsset.Create(original.DiffuseProbe, original.DiffuseOptions);
        StaticProbeReject("pipeline-specular-component-on-diffuse-" + tag, () => StaticProbePipelineAsset.Create(pipeline, [diffuseOnly], bindings), "PROBE_PIPELINE_COMPONENT");
        StaticProbeReject("pipeline-kind-change-" + tag, () => baseline.WithProbe(diffuseOnly), "PROBE_PIPELINE_PLACEMENT_REQUIRES_AUTHORING");
        StaticProbeReject("pipeline-duplicate-path-" + tag, () => StaticProbePipelineAsset.Create(pipeline, [original], [bindings[0], bindings[0]]), "PROBE_PIPELINE_DUPLICATE_PATH");
        StaticProbeReject("pipeline-duplicate-probe-" + tag, () => StaticProbePipelineAsset.Create(pipeline, [original, original], bindings), "PROBE_PIPELINE_PROBE_ID");
        StaticProbeReject("pipeline-missing-cube-" + tag, () => StaticProbePipelineAsset.Create(pipeline, [original], [bindings[0] with { CubeName = "missing" }]), "PROBE_PIPELINE_CUBE_MISSING");
        StaticProbeReject("pipeline-missing-target-" + tag, () => StaticProbePipelineAsset.Create(pipeline, [original], [bindings[0] with { TargetId = "missing" }]), "PROBE_PIPELINE_TARGET");
        StaticProbeReject("pipeline-component-hash-" + tag, () => StaticProbePipelineAsset.Create(pipeline, [original], [bindings[0] with { Component = StaticProbePipelineComponent.Specular }]), "PROBE_PIPELINE_CUBE_MISMATCH");
        StaticProbeReject("pipeline-wrong-probe-radiance-" + tag, () => StaticProbePipelineAsset.Create(pipeline, [update], bindings), "PROBE_PIPELINE_CUBE_MISMATCH");
        StaticProbeReject("pipeline-unused-probe-" + tag, () => StaticProbePipelineAsset.Create(pipeline, [original, ProbePipelineChangedAsset(original, id: "unused")], bindings), "PROBE_PIPELINE_PROBE_UNUSED");
        StaticProbeReject("pipeline-new-id-" + tag, () => baseline.WithProbe(ProbePipelineChangedAsset(original, id: "new")), "PROBE_PIPELINE_PROBE_MISSING");
        StaticProbeReject("pipeline-moved-" + tag, () => baseline.WithProbe(ProbePipelineChangedAsset(original, position: new(.125f, 0, 0))), "PROBE_PIPELINE_PLACEMENT_REQUIRES_AUTHORING");
        StaticProbeReject("pipeline-signed-zero-" + tag, () => baseline.WithProbe(ProbePipelineChangedAsset(original, position: new(BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)), 0, 0))), "PROBE_PIPELINE_PLACEMENT_REQUIRES_AUTHORING");
        StaticProbeReject("pipeline-radius-" + tag, () => baseline.WithProbe(ProbePipelineChangedAsset(original, radius: 32)), "PROBE_PIPELINE_PLACEMENT_REQUIRES_AUTHORING");
        StaticProbeReject("pipeline-box-" + tag, () => baseline.WithProbe(ProbePipelineChangedAsset(original, box: new(new(-8), new(8)))), "PROBE_PIPELINE_PLACEMENT_REQUIRES_AUTHORING");
        StaticProbeReject("pipeline-diffuse-shape-" + tag, () => baseline.WithProbe(ProbePipelineChangedAsset(original, diffuse: ProbePipelineConstantCube(1))), "PROBE_PIPELINE_SHAPE_REQUIRES_AUTHORING");
        StaticProbeReject("pipeline-specular-shape-" + tag, () => baseline.WithProbe(ProbePipelineChangedAsset(original, specular: ProbePipelineConstantCube(4, true))), "PROBE_PIPELINE_SHAPE_REQUIRES_AUTHORING");
        StaticProbeReject("pipeline-archive-budget-" + tag, () => StaticProbePipelineAsset.Create(pipeline, [ProbePipelineChangedAsset(original, specular: ProbePipelineConstantCube(64, true))], [bindings[0]]), "PROBE_PIPELINE_SIZE");
        Check("probe-pipeline-rejects-retain-bytes-" + tag, baseline.Save().AsSpan().SequenceEqual(frozen), "All failed candidates preserve accepted TPB1 and DPV bytes.");
    }
    private static void ProbePipelineWireRejections(StaticProbePipelineAsset asset, string tag)
    {
        byte[] original = asset.Save();
        void Mutate(string name, Action<byte[]> change, string code, bool repair = true)
        { var bytes = original.ToArray(); change(bytes); if (repair) SHA256.HashData(bytes.AsSpan(48), bytes.AsSpan(16, 32)); StaticProbeReject("pipeline-wire-" + tag + "-" + name, () => StaticProbePipelineAsset.Load(bytes), code); }
        Mutate("magic", b => b[0] ^= 1, "PROBE_PIPELINE_MAGIC"); Mutate("version", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), 2), "PROBE_PIPELINE_VERSION");
        Mutate("schema", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12), 1), "PROBE_PIPELINE_SCHEMA");
        Mutate("body-hash", b => b[^1] ^= 1, "PROBE_PIPELINE_BODY_HASH", false);
        Mutate("block", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(48), int.MaxValue), "PROBE_PIPELINE_BLOCK_LENGTH");
        int probeCount = 52 + asset.OwnedPipelineBytes.Length; Mutate("probe-count", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(probeCount), 3), "PROBE_PIPELINE_PROBES");
        int spb = probeCount + 8; Mutate("spb-magic", b => b[spb] ^= 1, "PROBE_ASSET_MAGIC");
        int bindings = spb + asset.Inspect().Probes[0].SavedBytes;
        Mutate("binding-count", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(bindings), int.MaxValue), "PROBE_PIPELINE_BINDINGS");
        Mutate("target-kind", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(bindings + 4), 17), "PROBE_PIPELINE_BINDING_KIND");
        Mutate("string-length", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(bindings + 8), 129), "PROBE_PIPELINE_STRING_LENGTH");
        var trailing = original.Concat(new byte[] { 0 }).ToArray(); BinaryPrimitives.WriteUInt32LittleEndian(trailing.AsSpan(8), (uint)(trailing.Length - 48)); SHA256.HashData(trailing.AsSpan(48), trailing.AsSpan(16, 32));
        StaticProbeReject("pipeline-wire-inner-trailing-" + tag, () => StaticProbePipelineAsset.Load(trailing), "PROBE_PIPELINE_TRAILING");
    }

    // Produce structurally valid saved receipts with changed placement/shape to reach WithProbe's own guards.
    // These deliberately do not claim current capture source; standalone Load has that same receipt boundary.
    private static StaticProbeAsset ProbePipelineChangedAsset(StaticProbeAsset original, string? id = null, Vector3? position = null,
        float? radius = null, StaticProbeParallaxBox? box = null, TextureCubeAsset? diffuse = null, TextureCubeAsset? specular = null)
    {
        var d = original.DiffuseProbe; var o = original.SpecularOptions!; var p = d.Provenance; var e = original.SpecularProbe!.Environment;
        string nextId = id ?? d.Id; Vector3 nextPosition = position ?? d.Position; float nextRadius = radius ?? d.InfluenceRadius; var cube = diffuse ?? d.DiffuseCube; var specularCube = specular ?? e.SpecularCube;
        string BinaryHash(Action<BinaryWriter> write) { using var s = new MemoryStream(); using (var w = new BinaryWriter(s, Encoding.UTF8, true)) write(w); return Hash(s.ToArray()); }
        void Vec(BinaryWriter w, Vector3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        void Box(BinaryWriter w) { w.Write(box is not null); if (box is not null) { Vec(w, box.Minimum); Vec(w, box.Maximum); } }
        string diffuseContent = BinaryHash(w => { w.Write("static-diffuse-probe-v1"); w.Write(nextId); Vec(w, nextPosition); w.Write(nextRadius); w.Write(cube.ContentSha256); w.Write(p.SourceInputSha256); });
        var environment = EnvironmentLighting.FromBaked(cube, specularCube, e.SourceContentSha256, e.Samples);
        string specSource = BinaryHash(w => { w.Write("static-specular-probe-source-v1"); w.Write(p.SourceInputSha256); w.Write(specularCube.Size); Box(w); });
        string specContent = BinaryHash(w => { w.Write("static-specular-probe-v1"); w.Write(diffuseContent); w.Write(environment.ContentSha256); w.Write(specSource); Box(w); });
        using var body = new MemoryStream(); using (var w = new BinaryWriter(body, Encoding.UTF8, true))
        {
            void String(string value) { var b = Encoding.UTF8.GetBytes(value); w.Write(b.Length); w.Write(b); }
            void Cube(TextureCubeAsset value) { var b = CubePayload.Encode(value); w.Write(b.Length); w.Write(b); }
            String(nextId); Vec(w, nextPosition); w.Write(nextRadius); w.Write(o.CaptureSize); w.Write(cube.Size); w.Write(o.Samples); w.Write(o.NearPlane); w.Write(o.FarPlane); Vec(w, o.BackgroundRadiance); w.Write((int)o.Source); w.Write(o.IncludeDeclaredShadows);
            w.Write(specularCube.Size); Box(w); String(p.SourceInputSha256); String(p.SourceStateSha256); String(p.CapturePackageSha256); String(p.CapturedRadianceSha256);
            w.Write(p.CaptureSize); w.Write(cube.Size); w.Write(p.Samples); w.Write(p.NearPlane); w.Write(p.FarPlane); Vec(w, p.BackgroundRadiance); String(p.SourceIntent); w.Write(p.Shadows); String(p.ShadowDeclarationSha256); String(p.ShadowSelectionSha256);
            String(diffuseContent); String(cube.ContentSha256); Cube(cube); String(specSource); w.Write(specularCube.Size); String(specularCube.ContentSha256); String(environment.ContentSha256); String(specContent); String(e.SourceContentSha256); w.Write(e.Samples); Cube(specularCube);
        }
        var bytes = new byte[48 + body.Length]; "SPB1"u8.CopyTo(bytes); BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 1); BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 1); BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), (uint)body.Length);
        body.ToArray().CopyTo(bytes, 48); SHA256.HashData(bytes.AsSpan(48), bytes.AsSpan(16, 32)); return StaticProbeAsset.Load(bytes);
    }
    private static TextureCubeAsset ProbePipelineConstantCube(int size, bool fullMips = false)
    {
        var levels = Enumerable.Range(0, fullMips ? TextureCubeAsset.FullMipCount(size) : 1).Select(mip =>
        { int extent = Math.Max(1, size >> mip); var face = Enumerable.Range(0, extent * extent).SelectMany(_ => new[] { .3f, .4f, .5f, 1f }).ToArray(); return Enumerable.Range(0, 6).Select(_ => face).ToArray(); });
        return TextureCubeAsset.FromMips(size, levels);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(StaticProbePipelineAssetInspection))]
[JsonSerializable(typeof(ColorPassInspection[]))]
internal sealed partial class StaticProbePipelineJson : JsonSerializerContext;
