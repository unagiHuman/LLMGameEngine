using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>CPU declaration tests. No Shader Cook, Device, renderer or image evidence is implied.</summary>
internal static class LiveDeclarationDeltaChecks
{
    internal static int Run(string directory)
    {
        directory = Path.GetFullPath(directory);
        if (Directory.Exists(directory) || File.Exists(directory)) return 2;
        Directory.CreateDirectory(directory); var checks = new List<string>(); string? failure = null;
        void Check(bool success, string name)
        { if (!success) throw new InvalidOperationException("LIVE_DELTA_CHECK: " + name); checks.Add(name); }
        try
        {
            string product = Path.Combine(directory, "fixed-product.bin"); File.WriteAllBytes(product, [1, 2, 3, 4]);
            var initial = Fixture(product);
            var snapshot = LiveDeclarationDelta.Capture(initial);
            var identical = LiveDeclarationDelta.Compare(snapshot, Fixture(product));
            Check(identical.Compatible && identical.UniformUpdates.Length == 0 && !identical.SceneChanged,
                "separate builder owners with identical public declarations need no replacement");
            var camera = LiveDeclarationDelta.Compare(snapshot, Fixture(product, exposure: 1.5f));
            Check(camera.Compatible && camera.SceneChanged && camera.RequiresHistoryReset,
                "camera/light value change is a scene delta with explicit reset request");
            Check(ReferenceEquals(camera.Candidate!.BindingPlan, snapshot.BindingPlan),
                "next author declaration retains the original runtime binding plan");
            var transform = LiveDeclarationDelta.Compare(snapshot, Fixture(product, translate: .2f));
            Check(transform.Compatible && transform.SceneChanged, "instance transform changes keep the layout");
            var sameClock = LiveDeclarationDelta.WithFrame(snapshot, Fixture(product, translate: .2f).Frame);
            Check(!LiveDeclarationDelta.Compare(sameClock, Fixture(product, translate: .2f)).SceneChanged,
                "old active frame evaluated at candidate clock separates normal animation from an edit");
            Check(snapshot.SceneValues != sameClock.SceneValues && snapshot.Structure == sameClock.Structure,
                "same-clock snapshot preserves accepted products and does not mutate the original receipt");
            var material = LiveDeclarationDelta.Compare(snapshot, Fixture(product, roughness: .6f));
            Check(material.Compatible && material.SceneChanged, "material scalar values keep static assets");
            var topology = LiveDeclarationDelta.Compare(snapshot, Fixture(product, differentMesh: true));
            Check(!topology.Compatible && topology.UniformUpdates.Length == 0 && topology.Candidate is null,
                "changed vertex asset routes to a complete candidate and exports no partial update");
            Check(!LiveDeclarationDelta.Compare(snapshot, Fixture(product, differentObject: true)).Compatible,
                "instance identity change requires a complete candidate");
            var color = LiveDeclarationDelta.Compare(snapshot, Fixture(product, differentColor: true));
            Check(!color.Compatible, "four-byte fallback texel changes require a complete candidate");
            Check(!LiveDeclarationDelta.Compare(snapshot, Fixture(product, differentTexture: true)).Compatible,
                "static material texel change requires a complete candidate");
            Check(!LiveDeclarationDelta.Compare(snapshot, Fixture(product, history: true)).Compatible,
                "new history declaration requires a complete candidate");
            var historySnapshot = LiveDeclarationDelta.Capture(Fixture(product, history: true));
            Check(!LiveDeclarationDelta.Compare(historySnapshot, Fixture(product, history: true, historyInitial: .25f)).Compatible,
                "history initial values are structural");
            var settings = initial with { Descriptor = new(initial.Descriptor.Paths,
                initial.Descriptor.Settings! with { RenderWidth = 32 }, initial.Descriptor.PipelinePaths) };
            Check(!LiveDeclarationDelta.Compare(snapshot, settings).Compatible,
                "render extent changes are not numeric shader updates");
            File.WriteAllBytes(product, [4, 3, 2, 1]);
            var afterExternalEdit = LiveDeclarationDelta.WithFrame(snapshot, Fixture(product).Frame);
            Check(!LiveDeclarationDelta.Compare(afterExternalEdit, Fixture(product)).Compatible,
                "same external product path with changed bytes is rejected by its accepted receipt");
            File.WriteAllBytes(product, [1, 2, 3, 4]);
            Check(LiveDeclarationDelta.Compare(snapshot, Fixture(product)).Compatible,
                "restored external bytes match the original receipt");
            Check(LiveDeclarationDelta.RebindUpdates(snapshot, []).Length == 0,
                "empty per-frame update has no candidate handle to transfer");
            var source = new Dictionary<string, float[]>(StringComparer.Ordinal) { ["x"] = [2] };
            var cloned = LiveDeclarationDelta.Clone([new("user-one", source)]);
            source["x"][0] = 7;
            Check(cloned[0].Values["x"][0] == 2, "exported uniform payload owns caller arrays");
            var again = LiveDeclarationDelta.Clone(cloned); cloned[0].Values["x"][0] = 9;
            Check(again[0].Values["x"][0] == 2, "rollback copy does not share numeric arrays");
        }
        catch (Exception error) { failure = error.ToString(); }
        var report = new LiveDeclarationDeltaCheckReport(failure is null ? "passed" : "failed", checks.ToArray(), failure);
        File.WriteAllText(Path.Combine(directory, "report.json"),
            JsonSerializer.Serialize(report, LiveDeltaChecksJson.Default.LiveDeclarationDeltaCheckReport));
        Console.WriteLine($"Live declaration delta: {report.Status}, {checks.Count} CPU checks");
        return failure is null ? 0 : 1;
    }

    private static PreparedRendererDeclarationRequest Fixture(string product, float exposure = 1,
        float translate = 0, float roughness = .4f, bool differentMesh = false, bool differentObject = false,
        bool differentTexture = false, bool differentColor = false, bool history = false, float historyInitial = 0)
    {
        var colors = new ColorPipelineBuilder();
        if (history)
        {
            var previous = colors.History("previous", ShaderSemantic.LinearColor, new(historyInitial));
            colors.StoreHistory(previous, colors.SceneColor);
        }
        var plan = colors.Build(colors.ToneMap("tone", colors.SceneColor));
        const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var scene = new RenderSceneBuilder();
        scene.AddMesh(new("mesh", [new(new(-.5f, -.5f, 0), Vector3.UnitZ, Vector2.Zero),
            new(new(.5f, -.5f, 0), Vector3.UnitZ, Vector2.UnitX),
            new(new(0, differentMesh ? .6f : .5f, 0), Vector3.UnitZ, Vector2.UnitY)], [0, 1, 2], hash, "Delta.Mesh"));
        scene.AddMaterial(new("material", Vector4.One, 0, roughness,
            differentColor ? [128, 255, 255, 255] : [255, 255, 255, 255], hash, "Delta.Material")
            { BaseTexture = differentTexture ? new(1, 1, [128, 255, 255, 255]) : null });
        scene.AddCamera("camera", ForwardCamera.Patch with { Exposure = exposure });
        scene.AddInstance("one", "mesh", "material", Matrix4x4.CreateTranslation(translate, 0, 0), differentObject ? 2u : 1u);
        string state = "{}";
        var frame = scene.BuildFrame(new("delta-check", hash, state,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state))), hash, 0, 1, 1), "camera");
        var descriptor = new RenderThreadRendererDescriptor(new("", "", "", "", "", ""), new(16, 16, 16, 16),
            new("") { ColorPipeline = plan });
        return new(descriptor, new(frame, "scene", 1), product);
    }
}

internal sealed record LiveDeclarationDeltaCheckReport(string Status, string[] Checks, string? Failure);
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(LiveDeclarationDeltaCheckReport))]
internal partial class LiveDeltaChecksJson : JsonSerializerContext;
