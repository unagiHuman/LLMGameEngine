using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>CPU declaration/wait-boundary checks only. These construct no compiler or GPU owner.</summary>
internal static class LiveStructuralPreparationChecks
{
    internal static int Run(string directory)
    {
        directory = Path.GetFullPath(directory);
        if (Directory.Exists(directory) || File.Exists(directory)) return 2;
        Directory.CreateDirectory(directory);
        var checks = new List<string>(); string? failure = null;
        void Check(bool success, string name)
        { if (!success) throw new InvalidOperationException("LIVE_STRUCTURAL_CHECK: " + name); checks.Add(name); }
        try
        {
            string product = Path.Combine(directory, "fixed-product.bin"); File.WriteAllBytes(product, [1, 2, 3, 4]);
            var initial = Fixture(product); var snapshot = LiveDeclarationDelta.Capture(initial);
            int drains = 0, applications = 0;
            void Drain() => drains++;
            bool Apply(PreparedRendererDeclarationRequest candidate, RenderFramePacket oldFrame)
            {
                if (!LiveStructuralPreparation.TryProceed(snapshot, candidate, Drain, out _)) return false;
                var sameClock = LiveDeclarationDelta.WithFrame(snapshot, oldFrame);
                var delta = LiveDeclarationDelta.Compare(sameClock, candidate);
                if (!delta.Compatible) return false;
                applications++; return true;
            }

            var changedPass = Fixture(product, differentPass: true);
            Check(!Apply(changedPass, initial.Frame) && drains == 0 && applications == 0,
                "changed Pass structure does not drain or apply on the active owner");
            Check(!LiveStructuralPreparation.TryProceed(snapshot, changedPass, Drain, out var passReason)
                && passReason == "LIVE_DELTA_DECLARATION_CHANGED" && drains == 0,
                "structural rejection preserves its declaration reason before a wait");
            Check(!Apply(Fixture(product, history: true), initial.Frame) && drains == 0 && applications == 0,
                "changed History/resource declaration has no preliminary drain");
            Check(!Apply(Fixture(product, profileInitialization: false), initial.Frame)
                && drains == 0 && applications == 0,
                "ProfileInitialization remains part of descriptor compatibility");
            File.WriteAllBytes(product, [4, 3, 2, 1]);
            Check(!Apply(Fixture(product), initial.Frame) && drains == 0 && applications == 0,
                "changed external Shader product bytes route to a private candidate before draining");
            File.WriteAllBytes(product, [1, 2, 3, 4]);

            var numeric = Fixture(product, roughness: .7f);
            Check(Apply(numeric, initial.Frame) && drains == 1 && applications == 1,
                "compatible material value change drains exactly once before its same-clock application");
            var numericDelta = LiveDeclarationDelta.Compare(snapshot, numeric);
            Check(numericDelta.Compatible && numericDelta.SceneChanged && numericDelta.RequiresHistoryReset
                && ReferenceEquals(numericDelta.Candidate!.BindingPlan, snapshot.BindingPlan),
                "numeric Scene edit requests reset while retaining the accepted runtime binding owner");

            var animation = Fixture(product, deformed: true);
            Check(Apply(animation, animation.Frame) && drains == 2 && applications == 2,
                "animated CPU geometry is evaluated at the candidate clock rather than the initial Mesh shape");
            Check(snapshot.SceneStructure != LiveDeclarationDelta.Capture(animation).SceneStructure,
                "animation fixture actually differs from the immutable initial Scene receipt");
            var changedScene = Fixture(product, differentObject: true);
            Check(!Apply(changedScene, initial.Frame) && drains == 3 && applications == 2,
                "true Scene identity mismatch is rejected by the final same-clock gate without application");
            Check(snapshot.Request == initial && ReferenceEquals(snapshot.BindingPlan, initial.Descriptor.PipelinePaths!.ColorPipeline),
                "rejected candidates leave the accepted declaration and binding owner unchanged");

            var order = new List<string>();
            if (LiveStructuralPreparation.TryProceed(snapshot, numeric, () => order.Add("drain"), out _))
            {
                order.Add("old-frame"); order.Add("old-camera");
                if (LiveDeclarationDelta.Compare(LiveDeclarationDelta.WithFrame(snapshot, initial.Frame), numeric).Compatible)
                    order.Add("apply");
            }
            Check(order.SequenceEqual(["drain", "old-frame", "old-camera", "apply"]),
                "only a compatible declaration reaches old Frame/camera and numeric application after the drain");

            var report = new LiveShowcaseReport
            {
                Reloads = [new()
                {
                    RendererInitializationTimings = [new("pipeline", 2.5, "shader-hash")],
                    DriverPipelineCache = new(true, "cache.bin", 32, 0, false, null),
                    IncrementalDrainCount = 0, IncrementalPreflightMilliseconds = .25
                }]
            };
            string serialized = JsonSerializer.Serialize(report, LiveJson.Default.LiveShowcaseReport);
            var restored = JsonSerializer.Deserialize(serialized, LiveJson.Default.LiveShowcaseReport)!;
            Check(restored.Reloads[0].RendererInitializationTimings.Single().ShaderSha256 == "shader-hash"
                && restored.Reloads[0].DriverPipelineCache!.LoadedBytes == 32
                && restored.Reloads[0].IncrementalPreflightMilliseconds == .25,
                "Live report source generation round-trips initialization stages and driver-cache observations");
        }
        catch (Exception error) { failure = error.ToString(); }
        var result = new LiveStructuralPreparationCheckReport(failure is null ? "passed" : "failed", checks.ToArray(), failure);
        File.WriteAllText(Path.Combine(directory, "report.json"),
            JsonSerializer.Serialize(result, LiveStructuralPreparationChecksJson.Default.LiveStructuralPreparationCheckReport));
        Console.WriteLine($"Live structural preparation: {result.Status}, {checks.Count} CPU checks");
        return failure is null ? 0 : 1;
    }

    private static PreparedRendererDeclarationRequest Fixture(string product, float roughness = .4f,
        bool differentPass = false, bool history = false, bool profileInitialization = true,
        bool deformed = false, bool differentObject = false)
    {
        var colors = new ColorPipelineBuilder();
        if (history)
        {
            var previous = colors.History("previous", ShaderSemantic.LinearColor, new(0));
            colors.StoreHistory(previous, colors.SceneColor);
        }
        var plan = colors.Build(colors.ToneMap(differentPass ? "other-tone" : "tone", colors.SceneColor));
        const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var scene = new RenderSceneBuilder();
        scene.AddMesh(new("mesh", [new(new(-.5f, -.5f, 0), Vector3.UnitZ, Vector2.Zero),
            new(new(.5f, -.5f, 0), Vector3.UnitZ, Vector2.UnitX),
            new(new(0, deformed ? .6f : .5f, 0), Vector3.UnitZ, Vector2.UnitY)], [0, 1, 2], hash, "Structural.Mesh"));
        scene.AddMaterial(new("material", Vector4.One, 0, roughness, [255, 255, 255, 255], hash, "Structural.Material"));
        scene.AddCamera("camera", ForwardCamera.Patch);
        scene.AddInstance("one", "mesh", "material", Matrix4x4.Identity, differentObject ? 2u : 1u);
        const string state = "{}";
        var frame = scene.BuildFrame(new("structural-check", hash, state,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state))), hash, 0, 1, 1), "camera");
        var descriptor = new RenderThreadRendererDescriptor(new("", "", "", "", "", ""), new(16, 16, 16, 16),
            new("") { ColorPipeline = plan }, profileInitialization: profileInitialization);
        return new(descriptor, new(frame, "scene", 1), product);
    }
}

internal sealed record LiveStructuralPreparationCheckReport(string Status, string[] Checks, string? Failure);
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(LiveStructuralPreparationCheckReport))]
internal partial class LiveStructuralPreparationChecksJson : JsonSerializerContext;
