using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GlslFragmentDepthProbe(string engineRoot, string shaders, string output, bool measure = false)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", HostPath = Environment.ProcessPath! };
        report.BuildHash = Hash(File.ReadAllBytes(RuntimeFeature.IsDynamicCodeSupported
            ? Path.Combine(AppContext.BaseDirectory, "Engine.Rendering.PipelineProbe.dll") : report.HostPath));
        try
        {
            int width = measure ? 512 : 256, height = measure ? 384 : 192;
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            var settings = new RenderPipelineSettings(width, height, width, height);
            using var cooker = new ShaderDevelopmentCooker(engineRoot, Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker);
            var seed = Input(report.BuildHash);
            var sceneBuilder = new RenderSceneBuilder()
                .AddMesh(TranslucentQuad("farQuad", .75f)).AddMesh(TranslucentQuad("nearQuad", .25f))
                .AddMaterial(seed.Scene.Materials[0] with { Id = "depthFar", ProgramBinding = new MaterialProgramBinding("depthFarProgram") })
                .AddMaterial(seed.Scene.Materials[0] with { Id = "depthNear", ProgramBinding = new MaterialProgramBinding("depthNearProgram") })
                .AddInstance("first", "nearQuad", "depthNear", Matrix4x4.Identity, 1, false)
                .AddInstance("second", "farQuad", "depthFar", Matrix4x4.Identity, 2, false)
                .AddCamera("view", ForwardCamera.Patch with { ViewProjection = Matrix4x4.Identity, Ambient = 0, LightIntensity = 0 });
            if (measure)
                for (int layer = 0; layer < 16; layer++)
                    sceneBuilder.AddInstance($"occluded{layer:D2}", "farQuad", "depthFar", Matrix4x4.Identity, (uint)layer + 3, false);
            var scene = sceneBuilder.BuildFrame(seed.Binding, "view", shadowEnabled: false);

            static RenderShaderDefinition Material(string entry, string source)
            {
                var builder = new RenderShaderBuilder(RenderShaderKind.Material);
                var graph = builder.Graph;
                var compiler = GlslInputs.Material(graph, graph.Constant(0f));
                return builder.BuildSurface(entry, GlslOutputs.Material(graph, compiler.CompileMaterial(source, "fragment-depth.glsl")));
            }
            RenderColor Compose(RenderAuthoringComposer composer, string depth)
            {
                var far = Material("depthFarMain", "void main(){gl_FragColor=vec4(0.0,1.0,0.0,1.0);" + depth + "}");
                string json = far.Program.CanonicalJson;
                Check("glsl-depth-ir-roundtrip", ShaderProgram.ParseJson(json).CanonicalJson == json, "typed IR preserves optional fragment depth");
                composer.Material("depthNearProgram", Material("depthNearMain", "void main(){gl_FragColor=vec4(1.0,0.0,0.0,1.0);}"));
                composer.Material("depthFarProgram", far);
                return composer.Forward("scene", "world", "view").Color;
            }

            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                var baseline = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                    composer => Compose(composer, ""), RenderTargetProfile.WindowsLight);
                Check("glsl-depth-control-apply", baseline.Applied, string.Join("; ", baseline.Diagnostics));
                var control = session.Capture(scene.ToForwardFrameInput());
                if (measure)
                {
                    var times = new List<string> { "variant,frame,gpuMilliseconds,allocationBytes" };
                    foreach (string variant in new[] { "raster", "written", "written-repeat", "raster-repeat" })
                    {
                        var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                            composer => Compose(composer, variant.StartsWith("written", StringComparison.Ordinal) ? "gl_FragDepth=0.75;" : ""),
                            RenderTargetProfile.WindowsLight);
                        Check("glsl-depth-cost-apply-" + variant, applied.Applied, string.Join("; ", applied.Diagnostics));
                        for (int index = 0; index < 9; index++)
                        {
                            var sample = session.Capture(scene.ToForwardFrameInput());
                            if (!sample.ColorRgba.AsSpan().SequenceEqual(control.ColorRgba)) throw new InvalidOperationException("Depth cost variants must render the same bytes.");
                            var gpu = sample.PassTimings.Single(timing => timing.PassId == "forward-pass").GpuMilliseconds
                                ?? throw new InvalidOperationException("Missing forward GPU timestamps.");
                            times.Add(FormattableString.Invariant($"{variant},{index},{gpu:F6},{sample.Resources.AllocationBytes}"));
                        }
                    }
                    File.WriteAllLines(Path.Combine(output, "depth-timings.csv"), times);
                }
                var accepted = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                    composer => Compose(composer, "if(vUv.x < 0.5) gl_FragDepth=0.125;"), RenderTargetProfile.WindowsLight);
                Check("glsl-depth-gpu-apply", accepted.Applied, string.Join("; ", accepted.Diagnostics));
                var frame = session.Capture(scene.ToForwardFrameInput());
                int left = (height / 2 * width + width / 4) * 4, right = (height / 2 * width + width * 3 / 4) * 4;
                bool Red(byte[] image, int offset) => image[offset] > 128 && image[offset + 1] == 0;
                bool Green(byte[] image, int offset) => image[offset + 1] > 128 && image[offset] == 0;
                Check("glsl-depth-gpu-occlusion", Red(control.ColorRgba, left) && Red(control.ColorRgba, right)
                    && Green(frame.ColorRgba, left) && Red(frame.ColorRgba, right),
                    $"raster left RG={control.ColorRgba[left]}/{control.ColorRgba[left + 1]}, authored left={frame.ColorRgba[left]}/{frame.ColorRgba[left + 1]}, right={frame.ColorRgba[right]}/{frame.ColorRgba[right + 1]}");
                PngCapture.Write(Path.Combine(output, "control.png"), control.ColorRgba, width, height);
                PngCapture.Write(Path.Combine(output, "authored.png"), frame.ColorRgba, width, height);
                var revision = session.Revision;
                var rejected = job.TryApply(session, revision, scene, "world", settings, effects,
                    composer => Compose(composer, "gl_FragDepth=2.0;"), RenderTargetProfile.WindowsLight);
                Check("glsl-depth-reject", !rejected.Applied && rejected.Diagnostics.Any(diagnostic => diagnostic.Code.StartsWith("SHADER_GLSL_FRAG_DEPTH", StringComparison.Ordinal))
                    && session.Revision == revision && session.Capture(scene.ToForwardFrameInput()).ColorRgba.SequenceEqual(frame.ColorRgba),
                    string.Join("; ", rejected.Diagnostics));
                if (!measure)
                {
                    var package = job.SaveCurrent(session);
                    File.WriteAllBytes(Path.Combine(output, "fragment-depth.dpv"), package);
                    using var restored = DevelopmentPipelinePackage.Load(package).CreateRenderer();
                    var cold = restored.CaptureComposition(scene, "world");
                    Check("glsl-depth-restore", cold.ColorRgba.SequenceEqual(frame.ColorRgba), "cold saved renderer preserves every resulting color byte");
                    restored.Dispose(); report.Teardowns.Add(restored.Resources());
                }
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("glsl-depth-reclaim", report.Teardowns.All(resources => resources.Live == 0 && resources.AllocationBytes == 0), "all tracked resources reclaimed");
            report.GpuStatus = report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        return report.Status == "passed" ? 0 : 1;
    }
}
