using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Strict Live eligibility with existing cooked B/C Color products. No Cook, compiler,
/// Device, native pipeline or GPU output is constructed or validated by this CPU check.</summary>
internal static class LiveColorShaderReplacementChecks
{
    internal static int Run(string output, string beforeDirectory, string afterDirectory)
    {
        output = Path.GetFullPath(output); beforeDirectory = Path.GetFullPath(beforeDirectory);
        afterDirectory = Path.GetFullPath(afterDirectory);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output); var checks = new List<string>(); string? failure = null;
        string? beforeKey = null, afterKey = null; int beforeNodes = 0, afterNodes = 0;
        void Check(bool success, string name)
        { if (!success) throw new InvalidOperationException("LIVE_COLOR_SHADER_CHECK: " + name); checks.Add(name); }
        try
        {
            var before = PostShaderPackage.Load(Path.Combine(beforeDirectory, "package.json"));
            var after = PostShaderPackage.Load(Path.Combine(afterDirectory, "package.json"));
            beforeKey = before.Manifest.CacheKey; afterKey = after.Manifest.CacheKey;
            beforeNodes = before.Program.Nodes.Length; afterNodes = after.Program.Nodes.Length;
            Check(before.Program.EntryPoint == "authoringCyanResponse" && after.Program.EntryPoint == before.Program.EntryPoint
                && beforeNodes == 29 && afterNodes == 47 && before.Manifest.IrSha256 != after.Manifest.IrSha256,
                "fixtures are the existing 29-node B and 47-node C authored Color products");
            string product = Path.Combine(output, "fixed-product.bin"); File.WriteAllBytes(product, [1, 2, 3, 4]);
            var initial = Fixture(product, before); var snapshot = LiveDeclarationDelta.Capture(initial);
            var candidate = Fixture(product, after);
            var backend = ColorShaderReplacement.Compare(initial.Descriptor.PipelinePaths!.ColorPipeline!, candidate.Descriptor.PipelinePaths!.ColorPipeline!);
            Check(backend.Compatible && backend.PassId == "user-cyan-response",
                "one resource-free Color Shader with an identical Float uniform has backend CPU eligibility");
            var replacement = LiveDeclarationDelta.CompareColorShaderReplacement(snapshot, candidate);
            Check(replacement.Compatible && replacement.PassId == backend.PassId && replacement.Candidate is not null,
                "B to C is classified as a strict Shader replacement without loosening numeric Reload");
            Check(!LiveDeclarationDelta.Compare(snapshot, candidate).Compatible
                && !LiveDeclarationDelta.CompareDeclaration(snapshot, candidate).Compatible,
                "both numeric delta entry points continue to reject changed Shader IR");
            Check(ReferenceEquals(replacement.Candidate!.BindingPlan, candidate.Descriptor.PipelinePaths!.ColorPipeline)
                && !ReferenceEquals(replacement.Candidate.BindingPlan, snapshot.BindingPlan),
                "uncommitted Shader candidate does not pretend to own the accepted runtime binding plan");

            bool Reject(PreparedRendererDeclarationRequest value)
            {
                var result = LiveDeclarationDelta.CompareColorShaderReplacement(snapshot, value);
                return !result.Compatible && result.Candidate is null && result.PassId is null;
            }
            Check(Reject(Fixture(product, after, uniform: 1.5f)), "simultaneous authored Uniform value change is rejected");
            Check(Reject(Fixture(product, after, frameUniform: 1.5f)), "simultaneous per-frame parameter value change is rejected");
            Check(Reject(Fixture(product, after, exposure: 1.5f)), "camera and light rendering values must remain exact");
            Check(Reject(Fixture(product, after, jitter: .25f)), "camera Jitter omitted by general Scene JSON is still checked for Shader replacement");
            Check(Reject(Fixture(product, after, roughness: .6f)), "material scalar changes use another Reload route");
            Check(Reject(Fixture(product, after, differentProvenance: true)), "material asset/import provenance remains fixed");
            Check(Reject(Fixture(product, after, deformed: true)), "a changed Mesh frame cannot silently become Shader-only replacement");
            Check(Reject(Fixture(product, after, profileInitialization: false)), "Descriptor settings remain exact");
            Check(Reject(Fixture(product, after, history: true)), "History is outside the initial safe Shader replacement scope");
            Check(Reject(Fixture(product, before)), "the Shader replacement route requires an actual single Shader product change");
            Check(Reject(Fixture(product, after, differentPass: true)), "Pass identity and output resource cannot change");
            Check(Reject(Fixture(product, after, budget: 8L * 1024 * 1024)), "resource capacity declarations must remain exact");
            var twoBefore = LiveDeclarationDelta.Capture(Fixture(product, before, twoShaders: true));
            Check(!LiveDeclarationDelta.CompareColorShaderReplacement(twoBefore, Fixture(product, after, twoShaders: true)).Compatible,
                "two changed Color Shader products require a complete candidate");
            File.WriteAllBytes(product, [4, 3, 2, 1]);
            Check(Reject(Fixture(product, after)), "fixed external product bytes are checked against the frozen accepted receipt");
            File.WriteAllBytes(product, [1, 2, 3, 4]);
            Check(LiveDeclarationDelta.Compare(snapshot, Fixture(product, before, differentProvenance: true)).Compatible,
                "additional strict Shader provenance checks do not change the numeric delta contract");
            var oldAtClock = LiveDeclarationDelta.WithFrame(snapshot, Fixture(product, before, frameUniform: 1.5f).Frame);
            Check(LiveDeclarationDelta.CompareColorShaderReplacement(oldAtClock, Fixture(product, after, frameUniform: 1.5f)).Compatible,
                "an explicitly supplied same-clock old parameter receipt permits identical animated values");
            Check(snapshot.Request == initial && ReferenceEquals(snapshot.BindingPlan, initial.Descriptor.PipelinePaths!.ColorPipeline)
                && snapshot.Uniforms.Single().Values["cyanLift"].Single() == 1.25f,
                "eligibility and rejected candidates preserve accepted ownership and numeric arrays");

            var composedBefore = Fixture(product, before, composition: true);
            var composedAfter = Fixture(product, after, composition: true);
            var composedSnapshot = LiveDeclarationDelta.Capture(composedBefore);
            Check(composedBefore.Descriptor.PipelinePaths!.ColorPipeline!.Composition is { } beforeComposition
                && composedAfter.Descriptor.PipelinePaths!.ColorPipeline!.Composition is { } afterComposition
                && beforeComposition.Identity != afterComposition.Identity
                && LiveDeclarationDelta.CompareColorShaderReplacement(composedSnapshot, composedAfter).Compatible,
                "public Composition B to C normalizes only the derived identity and selected Shader cache key");
            Check(!LiveDeclarationDelta.CompareColorShaderReplacement(composedSnapshot,
                    Fixture(product, after, composition: true, differentCompositionProfile: true)).Compatible,
                "Composition profile identity remains exact despite the same lowered Pass chain");
            Check(!LiveDeclarationDelta.CompareColorShaderReplacement(composedSnapshot,
                    Fixture(product, after, composition: true, differentCompositionScene: true)).Compatible,
                "Composition Scene declaration remains exact despite the same rendered Scene frame");
        }
        catch (Exception error) { failure = error.ToString(); }
        var report = new LiveColorShaderReplacementCheckReport(failure is null ? "passed" : "failed", checks.ToArray(), failure,
            beforeDirectory, afterDirectory, beforeKey, afterKey, beforeNodes, afterNodes);
        File.WriteAllText(Path.Combine(output, "report.json"),
            JsonSerializer.Serialize(report, LiveColorShaderReplacementChecksJson.Default.LiveColorShaderReplacementCheckReport));
        Console.WriteLine($"Live Color Shader replacement: {report.Status}, {checks.Count} CPU checks");
        return failure is null ? 0 : 1;
    }

    private static PreparedRendererDeclarationRequest Fixture(string product, PostShaderPackage package,
        float uniform = 1.25f, float? frameUniform = null, float exposure = 1, float jitter = 0,
        float roughness = .4f, bool differentProvenance = false, bool deformed = false,
        bool profileInitialization = true, bool history = false, bool differentPass = false,
        long budget = ColorPipelineBuilder.DefaultStorageBufferBudget, bool twoShaders = false,
        bool composition = false, bool differentCompositionProfile = false, bool differentCompositionScene = false)
    {
        var target = composition ? new RenderTargetCompositionBuilder() : null;
        target?.Forward("geometry", differentCompositionScene ? "other-scene" : "scene", "view");
        var colors = target?.Colors ?? new ColorPipelineBuilder(); colors.StorageBudget(budget);
        var values = new Dictionary<string, float[]>(StringComparer.Ordinal) { ["cyanLift"] = [uniform] };
        var color = colors.Shader(differentPass ? "other-response" : "cyan-response", colors.SceneColor, package, values);
        if (twoShaders) color = colors.Shader("second-response", color, package, values);
        if (history)
        {
            var previous = colors.History("previous"); colors.StoreHistory(previous, color);
        }
        var plan = target is null ? colors.Build(colors.ToneMap("tone", color))
            : target.Compile(color, differentCompositionProfile
                ? new RenderTargetProfile("other-light", 1, "windows", ["forward-v1"])
                : RenderTargetProfile.WindowsLight,
                new RenderDeviceCapabilities("declared CPU fixture", "1.3", true, true, true, true, true,
                    8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false),
                [new RenderRequirement("geometry", true, ["forward-v1"])]);
        const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var scene = new RenderSceneBuilder();
        scene.AddMesh(new("mesh", [new(new(-.5f, -.5f, 0), Vector3.UnitZ, Vector2.Zero),
            new(new(.5f, -.5f, 0), Vector3.UnitZ, Vector2.UnitX),
            new(new(0, deformed ? .6f : .5f, 0), Vector3.UnitZ, Vector2.UnitY)], [0, 1, 2], hash, "Replacement.Mesh"));
        scene.AddMaterial(new("material", Vector4.One, 0, roughness, [255, 255, 255, 255], hash,
            differentProvenance ? "Replacement.ChangedMaterial" : "Replacement.Material")
            { ImportSourceSha256 = differentProvenance ? hash : null });
        scene.AddCamera("camera", ForwardCamera.Patch with { Exposure = exposure, JitterPixels = new(jitter, 0) });
        scene.AddInstance("one", "mesh", "material", Matrix4x4.Identity, 1u);
        const string state = "{}";
        var frame = scene.BuildFrame(new("replacement-check", hash, state,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state))), hash, 0, 1, 1), "camera");
        var descriptor = new RenderThreadRendererDescriptor(new("", "", "", "", "", ""), new(16, 16, 16, 16),
            new("") { ColorPipeline = plan }, profileInitialization: profileInitialization);
        RenderShaderParameterUpdate[] updates = frameUniform is null ? []
            : [new("user-cyan-response", plan.ShaderValues("user-cyan-response",
                new Dictionary<string, float[]>(StringComparer.Ordinal) { ["cyanLift"] = [frameUniform.Value] }))];
        return new(descriptor, new(frame, "scene", 1, updates), product);
    }
}

internal sealed record LiveColorShaderReplacementCheckReport(string Status, string[] Checks, string? Failure,
    string BeforeDirectory, string AfterDirectory, string? BeforeShaderCacheKey, string? AfterShaderCacheKey,
    int BeforeNodeCount, int AfterNodeCount);
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(LiveColorShaderReplacementCheckReport))]
internal partial class LiveColorShaderReplacementChecksJson : JsonSerializerContext;
