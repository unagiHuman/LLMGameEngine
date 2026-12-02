using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int Gpu1SharedPreparationRun(string shaders)
    {
        string Shader(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"),
            Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(1920, 1080, 1920, 1080);
        var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
        var composition = new RenderTargetCompositionBuilder();
        var source = composition.Forward("geometry", "world", "view");
        var plan = composition.Compile(source.Color, RenderTargetProfile.WindowsLight, TargetDeclaredCapabilities());
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("panel", .7f))
            .AddOpaqueMaterial("paint", new(.7f, .3f, .2f, 1))
            .AddInstance("panel", "panel", "paint", Matrix4x4.Identity, 1, false)
            .AddCamera("view", ForwardCamera.Patch);
        var snapshot = scene.BuildFrame(Input(Hash("shared-preparation"u8)).Binding, "view", shadowEnabled: false);
        var bright = snapshot.WithCamera(ForwardCamera.Patch with { Ambient = 0.8f });
        scene.AddUi(new(.1f, .1f, .2f, .2f, new(.1f, .7f, .3f, 1)));
        var dark = scene.BuildFrame(snapshot.Binding, "view", shadowEnabled: false)
            .WithCamera(ForwardCamera.Patch with { Ambient = 0.05f });
        nint window = NativeDemo.Create(0, "STATIC", "GPU1 shared preparation verification",
            0x10cf0000, 0, 0, 1280, 720, 0, 0, NativeDemo.Module(null), 0);
        if (window == 0) throw new InvalidOperationException("GPU1_PREPARATION_WINDOW_CREATE");
        try
        {
            NativeDemo.Show(window, 5);
            NativeDemo.Update(window);
            ForwardRenderer Renderer() => ForwardRenderer.CreatePipeline(paths, settings, effects with { ColorPipeline = plan }, gpuPresentation: true);
            byte[] synchronousImage;
            using (var renderer = Renderer())
            using (var presenter = renderer.CreateWindowPresenter(window, RenderPresentMode.Immediate))
            {
                presenter.Present(bright, "world", captureDiagnostic: true);
                var first = presenter.CaptureDiagnosticRgba();
                presenter.Present(dark, "world", captureDiagnostic: true);
                synchronousImage = presenter.CaptureDiagnosticRgba();
                Check("gpu1-preparation-changing-uniform", !first.AsSpan().SequenceEqual(synchronousImage), "The comparison changes the main frame uniform.");
            }
            using var candidate = Renderer();
            var local = candidate.CreateWindowPresenter(window, RenderPresentMode.Immediate, new RenderFramePacing(1));
            try
            {
                bool oneSubmission = true;
                for (int index = 0; index < 240; index++)
                {
                    local.BeginPresent(index % 2 == 0 ? bright : dark, "world");
                    var resources = candidate.Resources();
                    oneSubmission &= resources.SubmittedSerial - resources.CompletedSerial == 1;
                }
                var discarded = candidate.PrepareNextSharedViewFrame(bright, "world");
                bool rejected = false;
                try { local.BeginPresent(bright, "wrong-world"); }
                catch (RenderContractException error) when (error.Code.StartsWith("TARGET_SCENE_VIEW_BINDING", StringComparison.Ordinal))
                { rejected = true; }
                Check("gpu1-preparation-rejected-frame", rejected && local.PresentPending && discarded?.CommandIndex >= 0,
                    "An unsubmitted recording in the other slot leaves the last submitted frame available after a rejection.");
                local.EndPresent(captureDiagnostic: true);
                Check("gpu1-preparation-byte-identical", local.CaptureDiagnosticRgba().AsSpan().SequenceEqual(synchronousImage),
                    "The accepted frame uses the same camera bytes after an invalid next frame.");
                var preparation = candidate.InspectSharedFramePreparation();
                Check("gpu1-preparation-single-submission", oneSubmission && preparation.EarlyRecordings == 239 &&
                    preparation.EarlyPreparationSkip is null && candidate.InspectSharedOutputPacks() == 239 &&
                    preparation.SlotAllocationBytes >= 2 * 512 * 32,
                    $"Early recordings={preparation.EarlyRecordings}, early output packs={candidate.InspectSharedOutputPacks()}, slot allocation={preparation.SlotAllocationBytes}.");
            }
            finally { local.Dispose(); candidate.Dispose(); }
            var producer = candidate.Resources();
            var consumer = local.Resources();
            Check("gpu1-preparation-reclaimed", producer is { Live: 0, AllocationBytes: 0 } && producer.Created == producer.Destroyed &&
                consumer is { Live: 0, AllocationBytes: 0 } && consumer.Created == consumer.Destroyed &&
                consumer.NtHandlesOpened == consumer.NtHandlesClosed, "The renderer and presenter reclaimed all tracked resources.");
            foreach (var check in Checks) Console.WriteLine(check);
            return 0;
        }
        finally { NativeDemo.Destroy(window); }
    }
}
