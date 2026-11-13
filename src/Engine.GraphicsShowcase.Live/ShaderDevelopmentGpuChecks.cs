using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

// This exercises an offscreen GPU renderer. A capture is not a window Present.
internal static class ShaderDevelopmentGpuChecks
{
    internal static int Run(string root, string shaders, string output
#if SHADER_DEVELOPMENT_WORKER
        , string? residentWorker = null, bool compareCook = false
#endif
        )
    {
        output = Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new ShaderDevelopmentGpuReport();
        try { Exercise(Path.GetFullPath(root), Path.GetFullPath(shaders), output, report
#if SHADER_DEVELOPMENT_WORKER
            ,residentWorker,compareCook
#endif
            ); report.Status = "passed"; }
        catch (Exception e) { report.Failure = e.ToString(); Console.Error.WriteLine(e); }
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, ShaderDevelopmentGpuJson.Default.ShaderDevelopmentGpuReport));
        Console.WriteLine($"Shader development GPU: {report.Status}; {report.Checks.Count} checks");
        return report.Status == "passed" ? 0 : 1;
    }

    private static void Exercise(string root, string shaders, string output, ShaderDevelopmentGpuReport report
#if SHADER_DEVELOPMENT_WORKER
        ,string? residentWorker,bool compareCook
#endif
        )
    {
        string file = Path.Combine(output, "PostModule.cs");
        string source = File.ReadAllText(Path.Combine(root, "assets/showcase/shader-development/PostModule.cs.txt"));
        File.WriteAllText(file, source);
        using var service = new ShaderDevelopmentReload(file, "PostModule", root, Path.Combine(output, "cook"), Path.Combine(output, "cache"), ShaderDevelopmentKind.Color
#if SHADER_DEVELOPMENT_WORKER
            ,residentWorker
#endif
            );
        service.Ready.GetAwaiter().GetResult();
        var first = service.RequestAsync(file).GetAwaiter().GetResult();
        Check(report, first.Prepared && first.Color is not null, "initial post prepared");
        ColorPipelinePlan Plan(PostShaderPackage package, bool gain = false)
        {
            var target = new RenderTargetCompositionBuilder();
            target.Forward("geometry", "scene", "camera");
            var builder = target.Colors;
            var values = new Dictionary<string, float[]>();
            if (gain) values.Add("gain", [0.5f]);
            var pass = builder.Shader("shaderDev", builder.SceneColor, package, values);
            return target.Compile(pass, RenderTargetProfile.WindowsLight,
                new RenderDeviceCapabilities("declared probe", "1.3", true, true, true, true, true,
                    8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false),
                [new RenderRequirement("geometry", true, ["forward-v1"])]);
        }
        var initialPlan = Plan(first.Color!);
        string passId = initialPlan.Inspect().Single(p => p.ShaderCacheKey == first.Color!.Manifest.CacheKey).Id;
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(64, 64, 64, 64);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")) { ColorPipeline = initialPlan };
        var scene = new RenderSceneBuilder();
        const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        scene.AddMesh(new("mesh", [new(new(-.5f,-.5f,0), Vector3.UnitZ, Vector2.Zero), new(new(.5f,-.5f,0), Vector3.UnitZ, Vector2.UnitX),
            new(new(0,.5f,0), Vector3.UnitZ, Vector2.UnitY)], [0,1,2], hash, "ShaderDev.Mesh"));
        scene.AddMaterial(new("material", Vector4.One, 0, .4f, [255,255,255,255], hash, "ShaderDev.Material"));
        scene.AddCamera("camera", ForwardCamera.Patch); scene.AddInstance("one", "mesh", "material", Matrix4x4.Identity, 1u);
        string stateHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("{}")));
        var frame = scene.BuildFrame(new("shader-dev", hash, "{}", stateHash, hash, 0, 1, 1), "camera");
        using var host = new RenderThreadHost();
        using var renderer = host.CreateRendererAsync(new RenderThreadRendererDescriptor(paths, settings, effects)).GetAwaiter().GetResult();
        var original = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
#if SHADER_DEVELOPMENT_WORKER
        if(compareCook)
        {
            string validationPath=Path.Combine(shaders,"finite-validation.comp.spv");
            renderer.ValidatePipelineFiniteOutputsAsync(validationPath).GetAwaiter().GetResult();
            File.WriteAllText(file,source.Replace(".5f",".8f",StringComparison.Ordinal));
            var replacement=service.RequestAsync(file).GetAwaiter().GetResult();
            Check(report,replacement.Prepared&&replacement.Color is not null,"replacement post prepared for Cook comparison");
            var applied=service.ApplyColorBackgroundAsync(replacement,renderer,Plan(replacement.Color!),passId,validationPath).GetAwaiter().GetResult();
            Check(report,applied.Applied,"replacement post applied for Cook comparison");
            var replaced=renderer.CaptureCompositionAsync(frame,"scene").GetAwaiter().GetResult();
            using var normalCook=new ShaderDevelopmentCooker(root,Path.Combine(output,"standard-cook"));
            var standard=normalCook.Cook(replacement.Color!.Program,RenderShaderKind.Color).Package;
            var standardEffects=effects with{ColorPipeline=Plan(standard)};
            using var standardRenderer=host.CreateRendererAsync(new RenderThreadRendererDescriptor(paths,settings,standardEffects)).GetAwaiter().GetResult();
            var normal=standardRenderer.CaptureCompositionAsync(frame,"scene").GetAwaiter().GetResult();
            string iterationHash=Convert.ToHexStringLower(SHA256.HashData(replaced.ColorRgba));
            string standardHash=Convert.ToHexStringLower(SHA256.HashData(normal.ColorRgba));
            File.WriteAllText(Path.Combine(output,"cook-image-comparison.txt"),$"iterationRgbaSha256={iterationHash}\nstandardRgbaSha256={standardHash}\nbytes={replaced.ColorRgba.Length}\n");
            Check(report,replaced.ColorRgba.AsSpan().SequenceEqual(normal.ColorRgba),"replaced iteration and standard Cook produce identical GPU RGBA");
            return;
        }
#endif
        string validator = Path.Combine(shaders, "finite-validation.comp.spv");
        renderer.ValidatePipelineFiniteOutputsAsync(validator).GetAwaiter().GetResult();
        File.WriteAllText(file, source.Replace(".5f", ".8f", StringComparison.Ordinal));
        var changed = service.RequestAsync(file).GetAwaiter().GetResult();
        Check(report, changed.Prepared && changed.Color is not null, "changed post prepared");
        var plan = Plan(changed.Color!);
        var result =
#if SHADER_DEVELOPMENT_WORKER
            residentWorker is not null ? service.ApplyColorBackgroundAsync(changed, renderer, plan, passId, validator).GetAwaiter().GetResult() :
#endif
            service.ApplyColorAsync(changed, renderer, plan, passId, validator).GetAwaiter().GetResult();
        report.ApplyCode = result.Code;
        Check(report, result.Supported && result.Applied, "GPU candidate validated and applied");
        var after = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
        Check(report, !original.ColorRgba.AsSpan().SequenceEqual(after.ColorRgba), "edited shader changes offscreen image");
#if SHADER_DEVELOPMENT_WORKER
        if (residentWorker is not null)
        {
            File.WriteAllText(file, source.Replace(".5f", ".7f", StringComparison.Ordinal));
            var next = service.RequestAsync(file).GetAwaiter().GetResult();
            Check(report, next.Prepared && next.Color is not null, "second background shader prepared");
            var staged = renderer.BeginBackgroundColorShaderAsync(Plan(next.Color!), validator, passId, next.Color!.Manifest.CacheKey).GetAwaiter().GetResult();
            var during = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
            Check(report, after.ColorRgba.AsSpan().SequenceEqual(during.ColorRgba), "old shader draws while candidate is outstanding");
            System.Threading.Tasks.Task.WhenAny(staged.Ready).GetAwaiter().GetResult();
            var applied = renderer.FinishBackgroundColorShaderAsync(staged).GetAwaiter().GetResult();
            Check(report, applied.Applied, "second background pipeline applied");
            after = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
        }
#endif
        File.WriteAllText(file, source + "\ninvalid C#");
        var invalid = service.RequestAsync(file).GetAwaiter().GetResult();
        Check(report, !invalid.Prepared && invalid.Diagnostics.Any(d => d.File == file && d.Line > 0), "C# error reports file and line");
        var retained = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
        Check(report, after.ColorRgba.AsSpan().SequenceEqual(retained.ColorRgba), "failed candidate retains image");
        File.WriteAllText(file, source.Replace("\"color\"", "\"unsupportedInput\"", StringComparison.Ordinal));
        var shaderError = service.RequestAsync(file).GetAwaiter().GetResult();
        Check(report, !shaderError.Prepared && shaderError.Diagnostics.Any(d => d.File == file), "invalid shader reports file");
        retained = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
        Check(report, after.ColorRgba.AsSpan().SequenceEqual(retained.ColorRgba), "shader error retains image");
        File.WriteAllText(file, source.Replace("graph.Constant(.5f)", "graph.Uniform<ShaderFloat>(\"gain\")", StringComparison.Ordinal));
        var bindingChange = service.RequestAsync(file).GetAwaiter().GetResult();
        Check(report, bindingChange.Prepared && bindingChange.Color is not null, "changed binding prepared privately");
#if SHADER_DEVELOPMENT_WORKER
        if (residentWorker is not null)
        {
            try { service.ApplyColorBackgroundAsync(bindingChange, renderer, Plan(bindingChange.Color!, gain: true), passId, validator).GetAwaiter().GetResult(); throw new InvalidOperationException("binding change accepted"); }
            catch (ShaderDevelopmentRejectedException error)
            {
                report.BindingCode = error.Diagnostic.Code;
                Check(report, error.Diagnostic.Code == "COLOR_SHADER_REPLACEMENT_PARAMETER_CONTRACT_CHANGED"
                    && error.Diagnostic.File == file && error.Diagnostic.Line > 0, "changed binding rejected with source location");
            }
        }
        else
#endif
        {
            var rejected = service.ApplyColorAsync(bindingChange, renderer, Plan(bindingChange.Color!, gain: true), passId, validator).GetAwaiter().GetResult();
            report.BindingCode = rejected.Code;
            Check(report, !rejected.Applied && rejected.Code == "COLOR_SHADER_REPLACEMENT_PARAMETER_CONTRACT_CHANGED", "changed binding rejected");
        }
        retained = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
        Check(report, after.ColorRgba.AsSpan().SequenceEqual(retained.ColorRgba), "binding rejection retains image");
#if SHADER_DEVELOPMENT_WORKER
        // The dedicated background-path probe stops before the separate 20-swap exercise.
        if (residentWorker is not null) return;
#endif
        var retiredContexts = new List<WeakReference>();
        for (int i = 0; i < 20; i++)
        {
            string text = i % 2 == 0 ? source : source.Replace(".5f", ".8f", StringComparison.Ordinal);
            File.WriteAllText(file, text);
            var prepared = service.RequestAsync(file).GetAwaiter().GetResult();
            Check(report, prepared.Prepared && prepared.Color is not null, "cycle prepared " + (i + 1));
            if (prepared.RetiredContext is not null) retiredContexts.Add(prepared.RetiredContext);
            var swapped = service.ApplyColorAsync(prepared, renderer, Plan(prepared.Color!), passId, validator).GetAwaiter().GetResult();
            Check(report, swapped.Applied, "cycle applied " + (i + 1));
            _ = renderer.CaptureCompositionAsync(frame, "scene").GetAwaiter().GetResult();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            var resources = renderer.ResourcesAsync().GetAwaiter().GetResult();
            report.Cycles.Add(new(i + 1, resources.Live, resources.AllocationBytes, GC.GetTotalMemory(true),
                retiredContexts.Count(c => c.IsAlive)));
        }
        Check(report, report.Cycles[^1].Live == report.Cycles[0].Live
            && report.Cycles[^1].AllocationBytes == report.Cycles[0].AllocationBytes, "GPU resource totals return to initial cycle values");
        Check(report, report.Cycles[^1].LiveContexts == 0, "all cycle contexts unload");
    }
    private static void Check(ShaderDevelopmentGpuReport report, bool ok, string name)
    { if (!ok) throw new InvalidOperationException(name); report.Checks.Add(name); }
}
internal sealed class ShaderDevelopmentGpuReport
{
    public string Status { get; set; } = "failed";
    public string? Failure { get; set; }
    public string? ApplyCode { get; set; }
    public string? BindingCode { get; set; }
    public List<string> Checks { get; set; } = [];
    public List<ShaderDevelopmentGpuCycle> Cycles { get; set; } = [];
}
internal sealed record ShaderDevelopmentGpuCycle(int Cycle, long Live, long AllocationBytes, long ManagedBytes, int LiveContexts);
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ShaderDevelopmentGpuReport))]
internal partial class ShaderDevelopmentGpuJson : JsonSerializerContext;
