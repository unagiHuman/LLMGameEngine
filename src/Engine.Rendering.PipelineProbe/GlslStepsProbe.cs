using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GlslStepsProbe(string engineRoot, string shaders, string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", HostPath = Environment.ProcessPath! };
        report.BuildHash = Hash(File.ReadAllBytes(RuntimeFeature.IsDynamicCodeSupported
            ? Path.Combine(AppContext.BaseDirectory, "Engine.Rendering.PipelineProbe.dll") : report.HostPath));
        try
        {
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var settings = new RenderPipelineSettings(AtmosphereWidth, AtmosphereHeight, AtmosphereWidth, AtmosphereHeight);
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            using var cooker = new ShaderDevelopmentCooker(engineRoot, Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker);
            var scene = AtmosphereScene(report.BuildHash);
            RenderColor Compose(RenderAuthoringComposer composer, int steps)
            {
                var forward = composer.Forward("scene", "world", "view");
                var target = composer.Resources.GlslTarget("particles", 8, 1, previousFrame: "prior", initial: new Vector4(0, 1, 0, 1));
                var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
                var compiler = GlslInputs.Pass(shader.Graph);
                compiler.BindResource("prior", shader.NumericHistory("prior", target.PreviousFrame!));
                var computed = compiler.CompilePass("""
                    uniform sampler2D prior;
                    void main() {
                        vec4 state = texture(prior, vUv);
                        gl_FragColor = vec4(state.x + state.y, state.y + 1.0, vUv.x, 1.0);
                    }
                    """, "steps.glsl");
                composer.ComputeGlslSteps("advance", target, shader.Build("advance", computed), steps);
                return forward.Color;
            }
            RenderColor ComposePair(RenderAuthoringComposer composer, bool swap)
            {
                var forward = composer.Forward("scene", "world", "view");
                var position = composer.Resources.GlslTarget("position", 8, 1);
                var velocity = composer.Resources.GlslTarget("velocity", 8, 1);
                var sum = composer.Resources.GlslTarget("pairSum", 8, 1);
                var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
                var definition = shader.BuildGlslPassPair("pair", """
                    layout(location=1) out vec4 speed;
                    layout(location=0) out vec4 coords;
                    void main() {
                        float sharedValue = vUv.x * 8.0;
                        coords = vec4(sharedValue, 2.0, 3.0, 1.0);
                        speed = vec4(sharedValue, 4.0, 5.0, 1.0);
                    }
                    """, "pair.glsl");
                var parsed = ShaderProgram.ParseJson(definition.Program.CanonicalJson);
                if (!parsed.IsGlslPass || parsed.ComputePairOutputs is not { First.Name: "coords", Second.Name: "speed" })
                    throw new InvalidOperationException("GLSL pair IR round trip lost output locations.");
                var reader = new RenderShaderBuilder(RenderShaderKind.Compute);
                var compiler = GlslInputs.Pass(reader.Graph);
                compiler.BindResource("coords", reader.Buffer("coords", position, TextureFilter.Nearest));
                compiler.BindResource("speed", reader.Buffer("speed", velocity, TextureFilter.Nearest));
                var result = compiler.CompilePass("uniform sampler2D coords; uniform sampler2D speed; void main(){ gl_FragColor = texture(coords,vUv) + texture(speed,vUv); }");
                composer.Compute("continue-pair", sum, reader.Build("readPair", result));
                composer.ComputePair("mrt", definition, new(swap ? "speed" : "coords", position), new("speed", velocity));
                return forward.Color;
            }
            RenderColor ComposeLayered(RenderAuthoringComposer composer, bool wrongSampler)
            {
                var forward = composer.Forward("scene", "world", "view");
                var layers = new Texture2DArrayAsset(2, 2, 2,
                    [Enumerable.Range(0, 8).SelectMany(index => new float[] { index / 4, 0, 0, 1 }).ToArray(), [4, 0, 0, 1, 7, 0, 0, 1]]);
                var volume = new Texture3DAsset(2, 2, 2,
                    [Enumerable.Range(0, 8).SelectMany(index => new float[] { index / 4, 0, 0, 1 }).ToArray(), [9, 0, 0, 1]]);
                var arraySampler = composer.Resources.DataTexture("layers", layers);
                var volumeSampler = composer.Resources.DataTexture("volume", volume);
                var output = composer.Resources.GlslTarget("layeredResult", 8, 1);
                var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
                var compiler = GlslInputs.Pass(shader.Graph);
                shader.BindGlslDataTexture(compiler, "layers", arraySampler);
                shader.BindGlslDataTexture(compiler, "volume", volumeSampler);
                var source = """
                    uniform sampler2DArray layers;
                    uniform sampler3D volume;
                    void main() {
                        int level = vUv.x < 0.5 ? 0 : 1;
                        float arrayValue = textureLod(layers, vec3(vUv, 0.6), float(level)).r;
                        float volumeValue = texture(volume, vec3(vUv, 0.5)).r;
                        float fetched = texelFetch(volume, ivec3(9, -1, 0), level).r;
                        gl_FragColor = vec4(arrayValue, volumeValue, fetched, float(textureSize(layers, level).z + textureSize(volume, level).z));
                    }
                    """;
                var computed = compiler.CompilePass(wrongSampler ? source.Replace("sampler2DArray layers", "sampler3D layers") : source, "layered.glsl");
                composer.Compute("layered", output, shader.Build("sampleLayered", computed));
                return forward.Color;
            }
            RenderColor ComposeMrt(RenderAuthoringComposer composer, int count, bool duplicate = false)
            {
                var forward = composer.Forward("scene", "world", "view");
                var outputNames = Enumerable.Range(0, count).Select(index => "value" + index).ToArray();
                var targets = outputNames.Select(name => composer.Resources.GlslTarget(name, 8, 1)).ToArray();
                var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
                string declarations = string.Concat(outputNames.Select((name, index) => $"layout(location={index}) out vec4 {name};\n").Reverse());
                string results = string.Concat(outputNames.Select((name, index) => $"{name} = vec4(vUv.x, {index + 1}.0, total, 1.0);\n"));
                var definition = shader.BuildGlslPassOutputs("multiple", declarations +
                    "void main(){ float total=0.0; int n=int(floor(vUv.x * 8.0)); for(int index=0;index<n;index+=1) total+=1.0;\n" + results + "}", "mrt.glsl");
                var parsed = ShaderProgram.ParseJson(definition.Program.CanonicalJson);
                Check("glsl-mrt-ir-" + count, parsed.CanonicalJson == definition.Program.CanonicalJson, "IR round trip retains all declared roots");
                var readback = composer.Resources.GlslTarget("readLast", 8, 1);
                var reader = new RenderShaderBuilder(RenderShaderKind.Compute);
                var readerCompiler = GlslInputs.Pass(reader.Graph);
                readerCompiler.BindResource("last", reader.Buffer("last", targets[^1], TextureFilter.Nearest));
                composer.Compute("read-last", readback, reader.Build("readLast", readerCompiler.CompilePass("uniform sampler2D last; void main(){gl_FragColor=texture(last,vUv);}")));
                composer.ComputeOutputs("multiple", definition, targets.Select((target, index) => new RenderComputeOutputBinding(outputNames[index],
                    duplicate && index == count - 1 ? targets[0] : target)).ToArray());
                return forward.Color;
            }
            RenderColor ComposePairSteps(RenderAuthoringComposer composer, int steps)
            {
                var forward = composer.Forward("scene", "world", "view");
                var position = composer.Resources.GlslTarget("stepPosition", 8, 1, previousFrame: "oldPosition", initial: new Vector4(0, 0, 0, 1));
                var velocity = composer.Resources.GlslTarget("stepVelocity", 8, 1, previousFrame: "oldVelocity", initial: new Vector4(1, 0, 0, 1));
                var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
                var definition = shader.BuildGlslPassPair("pairSteps", """
                    uniform sampler2D oldPosition;
                    uniform sampler2D oldVelocity;
                    layout(location=0) out vec4 coords;
                    layout(location=1) out vec4 speed;
                    void main(){
                        vec4 previous = texture(oldVelocity, vUv);
                        coords = vec4(texture(oldPosition,vUv).x + previous.x, vUv.x, 0.0, 1.0);
                        speed = vec4(previous.x + 1.0, 0.0, 0.0, 1.0);
                    }
                    """, "pairSteps.glsl", compiler =>
                {
                    compiler.BindResource("oldPosition", shader.NumericHistory("oldPosition", position.PreviousFrame!));
                    compiler.BindResource("oldVelocity", shader.NumericHistory("oldVelocity", velocity.PreviousFrame!));
                });
                composer.ComputeGlslSteps("pairSteps", new("coords", position), new("speed", velocity), definition, steps);
                return forward.Color;
            }
            using var session = job.CreateSession(paths, settings, effects);
            report.Device = session.DeviceInfo;
            try
            {
                var accepted = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                    composer => Compose(composer, 4), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(accepted, report);
                Check("glsl-steps-apply", accepted.Applied, accepted.Diagnostics.FirstOrDefault()?.ToString() ?? "four sequential dispatches");
                var cold = session.ReadPipelineTensor("user-buffer-particles");
                bool StepIs(float[] values, float position, float velocity) => values.Length == 32 && Enumerable.Range(0, 8).All(item =>
                    values[item * 4] == position && values[item * 4 + 1] == velocity && values[item * 4 + 2] == (item + .5f) / 8f && values[item * 4 + 3] == 1f);
                Check("glsl-steps-cold", StepIs(cold, 10, 5), "4 substeps: sum 1+2+3+4, velocity 5");
                var capture = session.Capture(scene.ToForwardFrameInput());
                var warm = session.ReadPipelineTensor("user-buffer-particles");
                var timings = capture.PassTimings.Where(timing => timing.PassId.StartsWith("user-advance", StringComparison.Ordinal)).ToArray();
                Check("glsl-steps-warm", StepIs(warm, 36, 9), "the next frame reads the previous frame's fourth step");
                Check("glsl-steps-inspect", timings.Length == 4 && timings.All(timing => timing.GpuMilliseconds > 0),
                    string.Join(", ", timings.Select(timing => $"{timing.PassId}: {timing.GpuMilliseconds:F4} ms")));
                var revision = session.Revision;
                var rejected = job.TryApply(session, revision, scene, "world", settings, effects,
                    composer => Compose(composer, 9), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(rejected, report);
                Check("glsl-steps-reject", !rejected.Applied && rejected.Diagnostics.Any(diagnostic => diagnostic.Code == "GLSL_PASS_STEP_LIMIT")
                    && session.Revision == revision && session.ReadPipelineTensor("user-buffer-particles").SequenceEqual(warm), "9 dispatches leave the accepted revision and state unchanged");
                var saved = job.SaveCurrent(session);
                File.WriteAllBytes(Path.Combine(output, "steps.dpv"), saved);
                using var restored = DevelopmentPipelinePackage.Load(saved).CreateRenderer();
                _ = restored.CaptureComposition(scene, "world");
                Check("glsl-steps-restore", restored.ReadPipelineTensor("user-buffer-particles").SequenceEqual(cold), "saved topology restores the same cold start");
                restored.Dispose(); report.Teardowns.Add(restored.Resources());
                var pair = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                    composer => ComposePair(composer, false), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(pair, report);
                Check("glsl-mrt-apply", pair.Applied, pair.Diagnostics.FirstOrDefault()?.ToString() ?? "location order compiles and binds both outputs");
                var positions = session.ReadPipelineTensor("user-buffer-position");
                var velocities = session.ReadPipelineTensor("user-buffer-velocity");
                var sums = session.ReadPipelineTensor("user-buffer-pairSum");
                Check("glsl-mrt-values", Enumerable.Range(0, 8).All(item =>
                    positions.AsSpan(item * 4, 4).SequenceEqual(new float[] { item + .5f, 2, 3, 1 })
                    && velocities.AsSpan(item * 4, 4).SequenceEqual(new float[] { item + .5f, 4, 5, 1 })
                    && sums.AsSpan(item * 4, 4).SequenceEqual(new float[] { item * 2 + 1, 6, 8, 2 })),
                    "one producer, two outputs and a forward-declared reader");
                var pairRevision = session.Revision;
                var invalidPair = job.TryApply(session, pairRevision, scene, "world", settings, effects,
                    composer => ComposePair(composer, true), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(invalidPair, report);
                Check("glsl-mrt-reject", !invalidPair.Applied && invalidPair.Diagnostics.Any(diagnostic => diagnostic.Code == "RENDER_COMPUTE_PAIR_NAMES")
                    && session.Revision == pairRevision && session.ReadPipelineTensor("user-buffer-pairSum").SequenceEqual(sums), "wrong location binding preserves the accepted generation");
                using var restoredPair = DevelopmentPipelinePackage.Load(job.SaveCurrent(session)).CreateRenderer();
                _ = restoredPair.CaptureComposition(scene, "world");
                Check("glsl-mrt-restore", restoredPair.ReadPipelineTensor("user-buffer-position").SequenceEqual(positions)
                    && restoredPair.ReadPipelineTensor("user-buffer-velocity").SequenceEqual(velocities)
                    && restoredPair.ReadPipelineTensor("user-buffer-pairSum").SequenceEqual(sums), "DPV restores both selected resources and downstream reads");
                restoredPair.Dispose(); report.Teardowns.Add(restoredPair.Resources());
                foreach (int count in new[] { 3, 4 })
                {
                    var multiple = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                        composer => ComposeMrt(composer, count), RenderTargetProfile.WindowsLight);
                    AtmosphereTeardowns(multiple, report);
                    Check("glsl-mrt-apply-" + count, multiple.Applied, multiple.Diagnostics.FirstOrDefault()?.ToString() ?? "all outputs accepted in one dispatch");
                    var tensors = Enumerable.Range(0, count).Select(index => session.ReadPipelineTensor("user-buffer-value" + index)).ToArray();
                    Check("glsl-mrt-values-" + count, tensors.Select((values, channel) => Enumerable.Range(0, 8).All(index =>
                        values.AsSpan(index * 4, 4).SequenceEqual(new float[] { (index + .5f) / 8f, channel + 1, index, 1 }))).All(valid => valid)
                        && session.ReadPipelineTensor("user-buffer-readLast").SequenceEqual(tensors[^1]), "all writes and the last target's graph dependency");
                    var captured = session.Capture(scene.ToForwardFrameInput());
                    Check("glsl-mrt-dispatch-" + count, captured.PassTimings.Count(timing => timing.PassId == "user-multiple") == 1
                        && captured.Graph.Passes.Single(pass => pass.Id == "user-multiple").Accesses.Count(access => access.Access == "compute-write") == count,
                        "one timed dispatch declares all output writes");
                    long multipleRevision = session.Revision;
                    var bad = job.TryApply(session, multipleRevision, scene, "world", settings, effects,
                        composer => ComposeMrt(composer, count, true), RenderTargetProfile.WindowsLight);
                    Check("glsl-mrt-reject-" + count, !bad.Applied && bad.Diagnostics.Any(diagnostic => diagnostic.Code == "RENDER_COMPUTE_PAIR_DESTINATIONS")
                        && session.Revision == multipleRevision && session.ReadPipelineTensor("user-buffer-readLast").SequenceEqual(tensors[^1]), "an aliased extra destination preserves the current generation");
                    using var restoredMultiple = DevelopmentPipelinePackage.Load(job.SaveCurrent(session)).CreateRenderer();
                    _ = restoredMultiple.CaptureComposition(scene, "world");
                    Check("glsl-mrt-restore-" + count, Enumerable.Range(0, count).All(index => restoredMultiple.ReadPipelineTensor("user-buffer-value" + index).SequenceEqual(tensors[index]))
                        && restoredMultiple.ReadPipelineTensor("user-buffer-readLast").SequenceEqual(tensors[^1]), "cold restoration retains every output byte");
                    restoredMultiple.Dispose(); report.Teardowns.Add(restoredMultiple.Resources());
                }
                var layered = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                    composer => ComposeLayered(composer, false), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(layered, report);
                Check("glsl-layered-apply", layered.Applied, layered.Diagnostics.FirstOrDefault()?.ToString() ?? "two owned dimensional assets");
                var samples = session.ReadPipelineTensor("user-buffer-layeredResult");
                Check("glsl-layered-values", Enumerable.Range(0, 8).All(index => samples.AsSpan(index * 4, 4)
                    .SequenceEqual(index < 4 ? new float[] { 1, .5f, 0, 4 } : new float[] { 7, .5f, 9, 3 })),
                    "array layers do not interpolate, 3D slices interpolate, mip chains preserve their actual dimensionality");
                var layeredRevision = session.Revision;
                var invalidLayered = job.TryApply(session, layeredRevision, scene, "world", settings, effects,
                    composer => ComposeLayered(composer, true), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(invalidLayered, report);
                Check("glsl-layered-reject", !invalidLayered.Applied && invalidLayered.Diagnostics.Any(diagnostic => diagnostic.Code == "SHADER_GLSL_LAYERED_SAMPLER")
                    && session.Revision == layeredRevision && session.ReadPipelineTensor("user-buffer-layeredResult").SequenceEqual(samples), "dimension mismatch preserves the accepted generation");
                var layeredSaved = job.SaveCurrent(session);
                File.WriteAllBytes(Path.Combine(output, "layered.dpv"), layeredSaved);
                using var restoredLayered = DevelopmentPipelinePackage.Load(layeredSaved).CreateRenderer();
                _ = restoredLayered.CaptureComposition(scene, "world");
                Check("glsl-layered-restore", restoredLayered.ReadPipelineTensor("user-buffer-layeredResult").SequenceEqual(samples), "DPV restores packed mip payload and logical dimensions");
                restoredLayered.Dispose(); report.Teardowns.Add(restoredLayered.Resources());
                var pairSteps = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                    composer => ComposePairSteps(composer, 4), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(pairSteps, report);
                Check("glsl-mrt-steps-apply", pairSteps.Applied, pairSteps.Diagnostics.FirstOrDefault()?.ToString() ?? "two independent owned histories");
                float[] PairState() => [session.ReadPipelineTensor("user-buffer-stepPosition")[0], session.ReadPipelineTensor("user-buffer-stepVelocity")[0]];
                Check("glsl-mrt-steps-cold", PairState().SequenceEqual(new float[] { 10, 5 }), "both outputs advance four times in one frame");
                var pairCapture = session.Capture(scene.ToForwardFrameInput());
                Check("glsl-mrt-steps-warm", PairState().SequenceEqual(new float[] { 36, 9 })
                    && pairCapture.PassTimings.Count(timing => timing.PassId.StartsWith("user-pairSteps", StringComparison.Ordinal) && timing.GpuMilliseconds > 0) == 4,
                    "only the fourth pass feeds the next frame, four measured dispatches");
                var stepRevision = session.Revision;
                var rejectedPairSteps = job.TryApply(session, stepRevision, scene, "world", settings, effects,
                    composer => ComposePairSteps(composer, 9), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(rejectedPairSteps, report);
                Check("glsl-mrt-steps-reject", !rejectedPairSteps.Applied && rejectedPairSteps.Diagnostics.Any(diagnostic => diagnostic.Code == "GLSL_PASS_STEP_LIMIT")
                    && session.Revision == stepRevision && PairState().SequenceEqual(new float[] { 36, 9 }), "rejection retains both histories");
                var stepsSaved = job.SaveCurrent(session);
                File.WriteAllBytes(Path.Combine(output, "pair-steps.dpv"), stepsSaved);
                using var restoredPairSteps = DevelopmentPipelinePackage.Load(stepsSaved).CreateRenderer();
                _ = restoredPairSteps.CaptureComposition(scene, "world");
                Check("glsl-mrt-steps-restore", restoredPairSteps.ReadPipelineTensor("user-buffer-stepPosition")[0] == 10
                    && restoredPairSteps.ReadPipelineTensor("user-buffer-stepVelocity")[0] == 5, "saved plan restores both seeds and dependency chains");
                restoredPairSteps.Dispose(); report.Teardowns.Add(restoredPairSteps.Resources());
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("glsl-steps-reclaim", report.Teardowns.All(resources => resources.Live == 0 && resources.AllocationBytes == 0), "all tracked resources reclaimed");
            report.GpuStatus = report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        return report.Status == "passed" ? 0 : 1;
    }
}
