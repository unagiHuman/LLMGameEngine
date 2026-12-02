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
}
