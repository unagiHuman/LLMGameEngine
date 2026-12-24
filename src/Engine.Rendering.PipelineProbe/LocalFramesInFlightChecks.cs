using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int LocalFramesInFlightRun(string shaders)
    {
        string Shader(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"),
            Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"))
            { OverlayShaders = new(Shader("ui-overlay.vert.spv"), Shader("ui-overlay.frag.spv")) };
        var settings = new RenderPipelineSettings(1920, 1080, 1920, 1080);
        var composition = new RenderTargetCompositionBuilder();
        var source = composition.Forward("geometry", "world", "view");
        var plan = composition.Compile(source.Color, RenderTargetProfile.WindowsLight, TargetDeclaredCapabilities());
        var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv")) { ColorPipeline = plan };
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("panel", .7f))
            .AddOpaqueMaterial("paint", new(.7f, .3f, .2f, 1))
            .AddInstances("panels", "panel", "paint", [Matrix4x4.Identity], 1, castShadow: false)
            .AddCamera("view", ForwardCamera.Patch);
        var binding = Input(Hash("local-frames-in-flight"u8)).Binding;
        RenderSceneFrame Frame() => scene.BuildRetainedFrame(binding, "view", shadowEnabled: false);
        var initial = Frame();
        scene.SetInstanceTransforms("panels", 0, [Matrix4x4.CreateTranslation(.2f, 0, 0)]);
        var moved = Frame();
        var narrower = ForwardGeometry.Quad("panel", .7f);
        for (int index = 0; index < narrower.Vertices.Length; index++)
            narrower.Vertices[index].Position.X *= .6f;
        scene.SetGeometry(scene.GetGeometry("panel"), narrower);
        var meshEdited = Frame();
        scene.SetMaterialColor(scene.GetMaterial("paint"), new(.15f, .7f, .3f, 1));
        var materialEdited = Frame();
        // Same blank texture key for live and immutable UI. Only the live layer
        // has coverage, and every submission must preserve its own revision.
        var texture = new Texture2DAsset(1, 1, new byte[4], TextureColorSpace.Data, TextureFilter.Linear);
        var quad = new UiImageQuad(texture, new(920, 520, 80, 40), new(0, 0, 1, 1), Vector4.One);
        var coverage = new byte[1];
        var hud = new UiLayer(1920, 1080, [quad]) { LiveCoverage = coverage };
        var withHud = materialEdited.WithOverlay(hud);
        var blank = materialEdited.WithOverlay(new UiLayer(1920, 1080, [quad]));
        var white = new Texture2DAsset(1, 1, [255, 255, 255, 255], TextureColorSpace.Data, TextureFilter.Linear);
        var baked = materialEdited.WithOverlay(new UiLayer(1920, 1080, [quad with { Texture = white }]));
        // Several pictures of one size (films, lines of text) beside one that stays: 0 -> 1 changes two at once, 1 -> 2 one while the
        // other moves to another place, 2 -> 3 has fewer.
        Texture2DAsset Picture(byte red, byte blue) => new(2, 1, [red, 0, blue, 255, blue, red, 0, 255], TextureColorSpace.Data, TextureFilter.Nearest);
        Texture2DAsset[] pictures = [Picture(255, 0), Picture(0, 255), Picture(200, 90), Picture(90, 200), Picture(30, 60)];
        RenderSceneFrame Pictures(params int[] shown) => materialEdited.WithOverlay(new UiLayer(1920, 1080,
            [quad with { Texture = white }, .. shown.Select((k, i) => quad with { Texture = pictures[k], Bounds = new(700 + 100 * i, 400, 80, 40) })]));
        RenderSceneFrame[] several = [Pictures(0, 1), Pictures(2, 3), Pictures(3, 4), Pictures(4)];
        RenderSceneFrame Label(byte alpha)
        {
            coverage[0] = alpha;
            hud.CoverageRevision++;
            return withHud;
        }
        var expected = new List<byte[]>();
        nint window = NativeDemo.Create(0, "STATIC", "Local Forward frames in flight",
            0x10cf0000, 0, 0, 1280, 720, 0, 0, NativeDemo.Module(null), 0);
        if (window == 0) throw new InvalidOperationException("LOCAL_FRAMES_WINDOW_CREATE");
        try
        {
            NativeDemo.Show(window, 5);
            NativeDemo.Update(window);
            ForwardRenderer Renderer() => ForwardRenderer.CreatePipeline(paths, settings, effects, gpuPresentation: true);
            using (var renderer = Renderer())
            using (var single = renderer.CreateWindowPresenter(window, RenderPresentMode.Immediate, new RenderFramePacing(1)))
            {
                foreach (var frame in new[] { initial, moved, meshEdited, materialEdited })
                {
                    single.Present(frame, "world", captureDiagnostic: true);
                    expected.Add(single.CaptureDiagnosticRgba());
                }
                for (int index = 1; index < expected.Count; index++)
                    Check("local-two-edit-visible-" + index, !expected[index - 1].AsSpan().SequenceEqual(expected[index]),
                        "The edits change visible coverage or color in the one-frame reference.");
                single.Present(Label(255), "world", captureDiagnostic: true);
                expected.Add(single.CaptureDiagnosticRgba());
                Check("local-hud-visible", !expected[3].AsSpan().SequenceEqual(expected[4]),
                    "A live label covers the background.");
                foreach (var frame in several)
                {
                    single.Present(blank, "world"); // another number of pictures: each is uploaded anew
                    single.Present(frame, "world", captureDiagnostic: true);
                    expected.Add(single.CaptureDiagnosticRgba());
                }
                Check("local-pictures-visible", Enumerable.Range(5, 3).All(i => !expected[i].AsSpan().SequenceEqual(expected[i + 1])),
                    "Each set of pictures looks different in the one-frame reference.");
            }

            var candidate = Renderer();
            var local = candidate.CreateWindowPresenter(window, RenderPresentMode.Immediate, new RenderFramePacing(2));
            try
            {
                local.Present(initial, "world");
                local.BeginPresent(initial, "world");
                local.BeginPresent(moved, "world");
                var resources = candidate.Resources();
                Check("local-two-native-submissions", resources.SubmittedSerial - resources.CompletedSerial == 2,
                    "The row update was submitted before observing the previous native fence.");
                bool rejected = false;
                try { local.BeginPresent(initial, "wrong-world"); }
                catch (RenderContractException error) when (error.Code.StartsWith("TARGET_SCENE_VIEW_BINDING", StringComparison.Ordinal))
                { rejected = true; }
                Check("local-two-invalid-candidate", rejected && local.PresentPending, "Rejected frame kept the accepted presentation pending.");
                CheckImage(1);
                local.BeginPresent(moved, "world");
                local.BeginPresent(meshEdited, "world");
                CheckImage(2);
                local.BeginPresent(meshEdited, "world");
                local.BeginPresent(materialEdited, "world");
                CheckImage(3);
                local.BeginPresent(Label(0), "world");
                local.BeginPresent(Label(255), "world");
                var pending = candidate.Resources();
                Check("local-hud-overlap", pending.SubmittedSerial - pending.CompletedSerial == 2,
                    "Updating coverage did not drain the previous frame.");
                CheckImage(4);
                local.Present(blank, "world", captureDiagnostic: true);
                Check("local-hud-static", expected[3].AsSpan().SequenceEqual(local.CaptureDiagnosticRgba()),
                    "A static transparent texture sharing the initial hash has no residual label.");
                // Old hosts replace a baked text texture on every score change.
                // Exercise both native slots, including reuse of an earlier content key.
                local.BeginPresent(blank, "world");
                local.BeginPresent(baked, "world");
                CheckOverlap("local-baked-white");
                CheckImage(4);
                local.BeginPresent(baked, "world");
                local.BeginPresent(blank, "world");
                CheckOverlap("local-baked-blank");
                CheckImage(3);
                local.BeginPresent(Label(255), "world");
                local.BeginPresent(blank, "world");
                CheckOverlap("local-live-to-static");
                CheckImage(3);

                local.Present(several[0], "world");
                foreach (var (from, to) in new[] { (0, 1), (1, 2), (2, 1), (1, 0) })
                {
                    local.BeginPresent(several[from], "world");
                    local.BeginPresent(several[to], "world");
                    CheckOverlap($"local-pictures-{from}-{to}");
                    CheckImage(5 + to);
                }
                local.Present(several[3], "world", captureDiagnostic: true);
                Check("local-pictures-fewer", expected[8].AsSpan().SequenceEqual(local.CaptureDiagnosticRgba()), "Fewer pictures than before.");

                void CheckOverlap(string name)
                {
                    var state = candidate.Resources();
                    Check(name, state.SubmittedSerial - state.CompletedSerial == 2,
                        "The baked overlay changed without retiring the previous submission.");
                }

                void CheckImage(int index)
                {
                    local.EndPresent(captureDiagnostic: true);
                    Check("local-two-image-" + index, expected[index].AsSpan().SequenceEqual(local.CaptureDiagnosticRgba()),
                        "Bytes match the completed one-frame reference.");
                }
            }
            finally { local.Dispose(); candidate.Dispose(); }
            Check("local-two-teardown", candidate.Resources() is { Live: 0, AllocationBytes: 0 } &&
                local.Resources() is { Live: 0, AllocationBytes: 0 } &&
                local.Resources().NtHandlesOpened == local.Resources().NtHandlesClosed,
                "Renderer, presenter and imported handles were reclaimed.");
            foreach (var check in Checks) Console.WriteLine(check);
            return 0;
        }
        finally { NativeDemo.Destroy(window); }
    }
}
