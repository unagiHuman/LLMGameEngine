using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static PipelineCheck[] HdrColorChecks(string shaders, string output, PipelineReport report)
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        {
            checks.Add(new("hdr-color-" + name, passed, detail));
            if (!passed) throw new RenderContractException("HDR_COLOR_VERIFY_" + name, detail);
        }

        static string Reject(Action run)
        {
            try { run(); }
            catch (RenderContractException error) { return error.Code; }
            return "accepted";
        }

        string S(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")) };
        const int width = 256, height = 256;
        var full = new RenderPipelineSettings(width, height, width, height);
        var half = full with { HdrColor = RenderHdrColorFormat.Rgba16Float };
        var type = PipelineJson.Default.RenderPipelineSettings;
        string fullJson = JsonSerializer.Serialize(full, type), halfJson = JsonSerializer.Serialize(half, type);
        using var halfDocument = JsonDocument.Parse(halfJson);
        Check("settings-json", !fullJson.Contains("\"hdrColor\"", StringComparison.Ordinal)
            && halfDocument.RootElement.GetProperty("hdrColor").GetInt32() == 1
            && JsonSerializer.Deserialize(fullJson, type) == full
            && JsonSerializer.Deserialize(halfJson, type) == half, "Only the opt-in format is saved and both settings round-trip.");
        string invalid = Reject(() => (full with { HdrColor = (RenderHdrColorFormat)2 }).Validate());
        Check("invalid", invalid == "RENDER_HDR_COLOR_FORMAT", invalid);

        var opaque = Material("opaque", new(.247f, .177f, .384f, 1));
        var additive = Material("additive", new(.385f, .104f, .225f, 1)) with { Blend = ForwardMaterialBlend.Additive };
        var scene = new ForwardScene([ForwardGeometry.Quad()], [opaque, additive],
            [new(1, 0, 0, Matrix4x4.CreateTranslation(0, 0, .55f), false, "opaque"),
             new(2, 0, 1, Matrix4x4.CreateScale(.57f, .57f, 1) * Matrix4x4.CreateTranslation(0, 0, .2f), false, "additive")],
            ForwardCamera.Patch with { Ambient = 1 });
        var binding = new ForwardBinding("hdr-color", new string('0', 64), "{}", Hash("{}"u8), new string('0', 64), 0, 1, 1);
        var input = new ForwardFrameInput(binding, scene, "Desktop", false, true, []);

        RenderDeviceCapabilities? capabilities = null;
        foreach (var samples in new[] { RenderMsaaSamples.Disabled, RenderMsaaSamples.Four })
        {
            (byte[] Color, ulong Attachments, ulong Multisample, string Format) Capture(RenderPipelineSettings settings, bool verifyBlend)
            {
                using var renderer = AuthorShaderComposition.CreateStandardHdrForward(paths, settings with { Msaa = samples }, false, false);
                report.Device = renderer.DeviceInfo;
                capabilities = renderer.Capabilities;
                var frame = renderer.CapturePipeline(input);
                if (verifyBlend)
                {
                    var opaqueOnly = renderer.CapturePipeline(input with { Scene = scene with { Instances = [scene.Instances[0]] } });
                    int brighter = frame.ColorRgba.Zip(opaqueOnly.ColorRgba, (a, b) => a - b).Count(delta => delta > 2);
                    Check($"additive-{samples}", brighter > 100, $"Additive material brightens {brighter} channels.");
                }
                string colorFormat = frame.Graph.Resources.Single(r => r.Id == "color").Format;
                return (frame.ColorRgba, renderer.ForwardAttachmentBytes, renderer.MultisampleAttachmentBytes, colorFormat);
            }

            var a = Capture(full, false);
            var b = Capture(half, true);
            int delta = a.Color.Zip(b.Color, (x, y) => Math.Abs(x - y)).Max();
            Check($"rgba-{samples}", delta <= 2 && a.Format == "RGBA32_SFLOAT" && b.Format == "RGBA16_SFLOAT",
                $"Maximum packed channel delta: {delta}; {a.Format} / {b.Format}.");
            ulong savedPerSample = (ulong)width * height * 8;
            ulong savedMsaa = samples == RenderMsaaSamples.Disabled ? 0 : savedPerSample * (ulong)samples;
            Check($"bytes-{samples}", a.Attachments == b.Attachments + savedPerSample + savedMsaa &&
                a.Multisample == b.Multisample + savedMsaa,
                $"Forward allocation {a.Attachments}->{b.Attachments}; MSAA allocation {a.Multisample}->{b.Multisample} bytes. Only the HDR attachments change.");
            PngCapture.Write(Path.Combine(output, $"hdr-color-{samples}-full.png"), a.Color, width, height);
            PngCapture.Write(Path.Combine(output, $"hdr-color-{samples}-half.png"), b.Color, width, height);
        }

        var cubeScene = scene with
        {
            Instances = [scene.Instances[0]],
            Views = RenderViews.ForCube(new("hdr-cube", new(0, 0, -1), 32))
        };
        (float[] Values, long Bytes) ReadCube(RenderPipelineSettings settings)
        {
            using var renderer = AuthorShaderComposition.CreateStandardHdrForward(paths, settings, false, false);
            renderer.CapturePipeline(input with { Scene = cubeScene });
            return (renderer.ReadRenderCube().SelectMany(face => face).ToArray(), renderer.InspectRenderCube()!.NativeBytes);
        }
        var fullCube = ReadCube(full);
        var halfCube = ReadCube(half);
        Check("cube-unchanged", fullCube.Values.SequenceEqual(halfCube.Values) && fullCube.Bytes == halfCube.Bytes,
            $"Six float32 faces match; cube native allocation is {halfCube.Bytes} bytes.");

        using var cooker = new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(), Path.Combine(output, "hdr-color-cook"));
        var light = DeferredDirect(RenderGBufferLayout.Standard, DeferredRig());
        var job = new RenderAuthoringJob(cooker);
        var deferred = job.Build(c => DeferredCompose(c, light.Definition, DeferredColor().Shader),
            RenderTargetProfile.WindowsDeferred, capabilities!);
        if (deferred.Plan is null) throw new RenderContractException("HDR_COLOR_DEFERRED_FIXTURE");
        string unsupported = Reject(() => ForwardRenderer.CreatePipeline(paths, half,
            new RenderPipelineShaderPaths(S("effects.comp.spv")) { ColorPipeline = deferred.Plan }).Dispose());
        Check("deferred", unsupported == "RENDER_HDR_COLOR_FORMAT_UNSUPPORTED", unsupported);

        var postBuilder = new RenderShaderBuilder();
        var postShader = postBuilder.Build("hdrColorPost", postBuilder.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor));
        var post = cooker.Cook(postShader.Program, RenderShaderKind.Color).Package;
        var plan = AuthorShaderComposition.BuildPlan(post, null, null, null, false, RenderMsaaSamples.Disabled, half.HdrColor);
        string planDir = Path.Combine(output, "half-plan");
        var restored = AuthorShaderTargetProduct.Load(planDir, AuthorShaderTargetProduct.Save(planDir, plan, post), post);
        var fullPlan = AuthorShaderComposition.BuildPlan(post, null, null, null, false, RenderMsaaSamples.Disabled);
        string fullPlanDir = Path.Combine(output, "full-plan");
        _ = AuthorShaderTargetProduct.Save(fullPlanDir, fullPlan, post);
        Check("target-plan", !File.ReadAllText(Path.Combine(fullPlanDir, "target-plan.json")).Contains("\"hdrColor\"", StringComparison.Ordinal)
            && plan.Composition!.Identity == restored.Composition!.Identity
            && fullPlan.Composition!.Identity != restored.Composition.Identity
            && restored.Composition.InspectResources().Single(resource => resource.Id == "color").Format == "RGBA16_SFLOAT",
            "Only the half plan saves hdrColor; loading restores the selected attachment and composition identity.");
        var diagnostics = restored.CheckTarget("webgpu").Diagnostics;
        Check("webgpu", diagnostics.Any(d => d.Code == "RENDER_HDR_COLOR_FORMAT_UNSUPPORTED"), string.Join(", ", diagnostics.Select(d => d.Code)));
        return checks.ToArray();
    }
}
