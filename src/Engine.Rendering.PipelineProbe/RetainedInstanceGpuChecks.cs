using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int RetainedInstanceGpuRun(string directory)
    {
        string Shader(string name) => Path.Combine(directory, name);
        var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"), Shader("shadow.vert.spv"),
            Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
        var composition = new RenderTargetCompositionBuilder();
        var source = composition.Forward("geometry", "world", "view");
        var plan = composition.Compile(source.Color, RenderTargetProfile.WindowsLight, TargetDeclaredCapabilities());
        var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv")) { ColorPipeline = plan };
        var renderer = ForwardRenderer.CreatePipeline(paths, new(1920, 1080, 1920, 1080), effects, gpuPresentation: true);
        nint window = NativeDemo.Create(0, "STATIC", "Retained instance verification",
            0x10cf0000, 0, 0, 640, 360, 0, 0, NativeDemo.Module(null), 0);
        if (window == 0) { renderer.Dispose(); throw new InvalidOperationException("RETAINED_INSTANCE_WINDOW_CREATE"); }
        try
        {
            NativeDemo.Show(window, 5);
            NativeDemo.Update(window);
            var presenter = renderer.CreateWindowPresenter(window, RenderPresentMode.Immediate);
            var scene = new RenderSceneBuilder();
            var mesh = new RetainedForwardMesh(ForwardGeometry.Quad("tile", .25f));
            var binding = Input(Hash("retained-instance-probe"u8)).Binding;
            Matrix4x4 center = Matrix4x4.Identity;
            void Describe(RenderSceneBuilder builder) => builder.AddRetainedMesh(mesh)
                .AddOpaqueMaterial("orange", new(.6f, .3f, .12f, 1))
                .AddInstance("center", "tile", "orange", center, 1)
                .AddCamera("view", ForwardCamera.Patch);
            void Draw(bool capture = false) => presenter.Present(scene.BuildFrame(binding, "view"), "world", captureDiagnostic: capture);
            Matrix4x4[] worlds = [Matrix4x4.CreateTranslation(-.45f, 0, 0), Matrix4x4.CreateTranslation(.45f, 0, 0)];
            try
            {
                scene.Declare(builder => { Describe(builder); builder.AddInstances("row", "tile", "orange", worlds, 10); });
                Draw(capture: true);
                var ordinaryImage = presenter.CaptureDiagnosticRgba();
                var initialCpu = renderer.InspectCpuPreparation();
                center = Matrix4x4.CreateTranslation(0, .15f, 0);
                scene.Declare(builder => { Describe(builder); builder.AddInstances("row", "tile", "orange", worlds, 10); });
                Draw();
                var changedCpu = renderer.InspectCpuPreparation();
                Check("retained-instance-vulkan-ordinary-batch-reuse",
                    changedCpu.InstanceRowsPacked == initialCpu.InstanceRowsPacked + 1 &&
                    changedCpu.InstanceUploadBytes == initialCpu.InstanceUploadBytes + 160,
                    "Moving the ordinary draw repacks and writes only its row while the two AddInstances rows are kept.");
                center = Matrix4x4.Identity;
                var retained = new RetainedInstanceSet("row", "tile", "orange", worlds, 10);
                scene.Declare(builder => { Describe(builder); builder.AddRetainedInstances(retained); });
                Draw(capture: true);
                Check("retained-instance-vulkan-byte-identical",
                    presenter.CaptureDiagnosticRgba().AsSpan().SequenceEqual(ordinaryImage),
                    "Retained and ordinary instance rows draw identical color bytes.");
                var before = renderer.InspectCpuPreparation();
                for (int i = 0; i < 8; i++)
                {
                    scene.Declare(builder => { Describe(builder); builder.AddRetainedInstances(retained); });
                    Draw();
                }
                var after = renderer.InspectCpuPreparation();
                Check("retained-instance-vulkan-packed-once", after.InstanceRowsPacked == before.InstanceRowsPacked &&
                    after.InstanceUploadReuses >= before.InstanceUploadReuses + 8,
                    $"Stable groups reuse packed rows and upload across 8 draws. Compared bytes={after.InstancePackingComparedBytes - before.InstancePackingComparedBytes}.");
                long peak = 0;
                for (int i = 0; i < 24; i++)
                {
                    // Omission and a new immutable version exercise the shared instance buffer at fixed capacity.
                    scene.Declare(builder =>
                    {
                        Describe(builder);
                        if (i % 3 != 0)
                            builder.AddRetainedInstances(new("row", "tile", "orange",
                                [Matrix4x4.CreateTranslation(-.4f, i * .005f, 0), worlds[1]], 10));
                    });
                    Draw();
                    peak = Math.Max(peak, renderer.Resources().AllocationBytes);
                }
                Console.WriteLine($"Retained instance cycle sampled allocation peak {peak} bytes");

                var owned = scene.BuildRetainedFrame(binding, "view");
                for (int frame = 0; frame < 3; frame++) presenter.BeginPresent(owned, "world");
                var transform = Matrix4x4.CreateTranslation(.08f, .15f, 0);
                scene.SetTransform(scene.GetInstance("center"), transform);
                var moved = scene.BuildRetainedFrame(binding, "view");
                presenter.BeginPresent(moved, "world");
                var rejected = scene.TryEdit(scene.Revision, next => next.SetTransform("center", default));
                Check("retained-frame-vulkan-reject-edit", !rejected.Applied &&
                    rejected.Diagnostics[0].Code == "INSTANCE_INVALID" &&
                    ReferenceEquals(moved, scene.BuildRetainedFrame(binding, "view")),
                    "An invalid edit is rejected while the accepted moved scene is in flight.");
                presenter.EndPresent(captureDiagnostic: true);
                var movedPixels = presenter.CaptureDiagnosticRgba();
                presenter.Present(scene.BuildFrame(binding, "view"), "world", captureDiagnostic: true);
                Check("retained-frame-vulkan-moved-byte-identical",
                    movedPixels.AsSpan().SequenceEqual(presenter.CaptureDiagnosticRgba()),
                    $"The accepted range and forced ordinary frame match, SHA-256={Hash(movedPixels)}.");

                // Static coloured casters and an independently animated batch share the upload.
                var mixed = new RenderSceneBuilder().AddRetainedMesh(mesh)
                    .AddOpaqueMaterial("orange", new(.6f, .3f, .12f, 1))
                    .AddInstances("fixed", "tile", "orange", worlds, 10, [Vector3.One, Vector3.UnitX])
                    .AddInstances("moving", "tile", "orange", [Matrix4x4.Identity], 20, [Vector3.One], castShadow: false)
                    .AddCamera("view", ForwardCamera.Patch with { ThreeRenderOrder = true });
                RenderSceneFrame Current() => mixed.BuildRetainedFrame(binding, "view");
                void Move(float x) => mixed.SetInstanceTransforms("moving", 0, [Matrix4x4.CreateTranslation(x, .25f, 0)]);
                presenter.Present(Current(), "world");
                Move(.1f);
                presenter.Present(Current(), "world");
                var baseCpu = renderer.InspectCpuPreparation();
                var prior = Current();
                var invalid = mixed.TryEdit(mixed.Revision, draft =>
                {
                    draft.SetInstanceTransforms("fixed", 0, [Matrix4x4.Identity]);
                    draft.SetInstanceTransforms("moving", 0, [default]);
                });
                Check("retained-batch-invalid-keeps-frame", !invalid.Applied &&
                    invalid.Diagnostics[0].Code == "INSTANCE_INVALID" && ReferenceEquals(prior, Current()),
                    "A rejected second edit preserves the submitted rows.");
                Move(-.1f);
                presenter.Present(Current(), "world", captureDiagnostic: true);
                var patchCpu = renderer.InspectCpuPreparation();
                Check("retained-batch-single-upload", patchCpu.InstanceRowsPacked == baseCpu.InstanceRowsPacked + 1 &&
                    patchCpu.InstanceUploadBytes == baseCpu.InstanceUploadBytes + 160,
                    "Only the moving row is repacked and uploaded after rejection.");
                presenter.Present(Current(), "world", captureDiagnostic: true);
                var repeatCpu = renderer.InspectCpuPreparation();
                Check("retained-batch-repeat", repeatCpu.InstanceRowsPacked == patchCpu.InstanceRowsPacked &&
                    repeatCpu.InstanceUploadBytes == patchCpu.InstanceUploadBytes,
                    "Presenting the same revision twice preserves the packed rows.");
                void CompareFull(string name)
                {
                    var pixels = presenter.CaptureDiagnosticRgba();
                    presenter.Present(mixed.BuildFrame(binding, "view"), "world", captureDiagnostic: true);
                    Check(name, pixels.AsSpan().SequenceEqual(presenter.CaptureDiagnosticRgba()),
                        $"Matches full rebuild, SHA-256={Hash(pixels)}.");
                }
                CompareFull("retained-batch-retry-pixels");
                presenter.Present(Current(), "world");
                Move(.15f);
                presenter.Present(Current(), "world");
                Move(4);
                presenter.Present(Current(), "world", captureDiagnostic: true);
                CompareFull("retained-batch-visibility-change");

                Move(-.1f);
                var rig = ForwardGeometry.Quad("rig", .1f);
                mixed.AddMesh(rig with { GpuSkinning = TileSkin(rig) })
                    .AddInstance("rig", "rig", "orange", Matrix4x4.Identity, 30);
                presenter.Present(Current(), "world");
                Move(.15f);
                presenter.Present(Current(), "world");
                var beforeSlots = renderer.InspectCpuPreparation();
                Move(.2f);
                presenter.BeginPresent(Current(), "world");
                Move(.25f);
                presenter.BeginPresent(Current(), "world");
                presenter.EndPresent(captureDiagnostic: true);
                var afterSlots = renderer.InspectCpuPreparation();
                Check("retained-batch-slot-uploads",
                    afterSlots.InstanceRowsPacked == beforeSlots.InstanceRowsPacked + 2 &&
                    afterSlots.InstanceUploadBytes == beforeSlots.InstanceUploadBytes + 320,
                    "Two queued updates each upload a private copy of just the changed row.");
                CompareFull("retained-batch-slot-pixels");
                CheckRetainedSkinSubmission(renderer, presenter, binding);
            }
            finally { presenter.Dispose(); renderer.Dispose(); }
            Check("retained-instance-vulkan-reclaimed",
                renderer.Resources() is { Live: 0, AllocationBytes: 0 } producer && producer.Created == producer.Destroyed &&
                presenter.Resources() is { Live: 0, AllocationBytes: 0 } consumer && consumer.Created == consumer.Destroyed &&
                consumer.NtHandlesOpened == consumer.NtHandlesClosed,
                "Renderer and presenter resources were reclaimed after 24 updates/removals.");
            foreach (var check in Checks) Console.WriteLine(check);
            return 0;
        }
        finally { renderer.Dispose(); NativeDemo.Destroy(window); }
    }

    private static RenderGpuSkinning TileSkin(ForwardMesh tile) =>
        new(tile.Vertices.Select(v =>
            new SkinVertex(v.Position, v.Normal, v.Uv, [0, 0, 0, 0], [1, 0, 0, 0])).ToArray(),
            [Matrix4x4.Identity], [Matrix4x4.Identity]);

    private static void CheckRetainedSkinSubmission(ForwardRenderer renderer, ForwardWindowPresenter presenter,
        ForwardBinding binding)
    {
        var tile = ForwardGeometry.Quad("animated", .2f);
        var skin = TileSkin(tile);
        var scene = new RenderSceneBuilder().AddMesh(tile with { GpuSkinning = skin })
            .AddOpaqueMaterial("animatedColor", new(.1f, .5f, .4f, 1))
            .AddInstance("actor", "animated", "animatedColor", Matrix4x4.Identity, 1)
            .AddCamera("view", ForwardCamera.Patch);
        var pose = scene.GetGeometry("animated");
        var initial = scene.BuildRetainedFrame(binding, "view");
        var before = renderer.InspectSplitShared();
        presenter.BeginPresent(initial, "world");
        var pending = renderer.InspectSplitShared();
        scene.SetGpuSkinningPose(pose, skin.WithPose([Matrix4x4.CreateTranslation(.35f, 0, 0)]));
        var moved = scene.BuildRetainedFrame(binding, "view");
        presenter.EndPresent(captureDiagnostic: true);
        var original = presenter.CaptureDiagnosticRgba();
        Check("retained-skin-split", pending.Pending && pending.Submissions == before.Submissions + 1,
            "The validated skin draw remains pending during the next pose edit.");
        long submitted = presenter.InspectFramePacing().SubmittedFrames;
        presenter.BeginPresent(initial, "world");
        presenter.BeginPresent(initial, "world");
        var pacing = presenter.InspectFramePacing();
        presenter.EndPresent(captureDiagnostic: true);
        Check("retained-skin-shared", pacing.SubmittedFrames == submitted + 2 && pacing.PeakPendingFrames == 2 &&
            renderer.InspectGpuSkinning() is { Meshes: 1, PaletteUploadBytes: 0 } &&
            original.AsSpan().SequenceEqual(presenter.CaptureDiagnosticRgba()),
            "Two local frames read one validated pose without uploading another palette.");
        presenter.BeginPresent(initial, "world");
        presenter.BeginPresent(initial, "world");
        scene.SetGpuSkinningPose(pose, skin.WithPose([Matrix4x4.CreateScale(0)]));
        bool rejected = false;
        try { presenter.BeginPresent(scene.BuildRetainedFrame(binding, "view"), "world"); }
        catch (RenderContractException error) when (error.Code == "GPU_SKIN_POSE_INVALID") { rejected = true; }
        Check("retained-skin-invalid", rejected && !renderer.InspectSplitShared().Pending && !presenter.PresentPending,
            "A singular pose fails before publication.");
        presenter.BeginPresent(initial, "world");
        presenter.EndPresent(captureDiagnostic: true);
        Check("retained-skin-restore", renderer.InspectGpuSkinning() is { PaletteUploadBytes: > 0 } &&
            original.AsSpan().SequenceEqual(presenter.CaptureDiagnosticRgba()),
            "After a rejected dispatch the old pose is recomputed before its vertices are used again.");
        submitted = presenter.InspectFramePacing().SubmittedFrames;
        presenter.BeginPresent(initial, "world");
        presenter.BeginPresent(initial, "world");
        presenter.BeginPresent(moved, "world");
        presenter.EndPresent(captureDiagnostic: true);
        Check("retained-skin-pose-change", presenter.InspectFramePacing().SubmittedFrames == submitted + 2 &&
            renderer.InspectGpuSkinning() is { PaletteUploadBytes: > 0 },
            "A changed pose waits for both readers and validates its new palette before drawing.");
        var retry = presenter.CaptureDiagnosticRgba();
        presenter.Present(moved, "world", captureDiagnostic: true);
        Check("retained-skin-retry", !original.AsSpan().SequenceEqual(retry) &&
            retry.AsSpan().SequenceEqual(presenter.CaptureDiagnosticRgba()),
            $"Retry matches synchronous rendering, SHA-256={Hash(retry)}.");
    }
}
