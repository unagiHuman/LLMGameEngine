using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int RenderViewRoomRun(string shaders, string output, bool timing = false)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        string S(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")) };
        var box = ForwardGeometry.Cube("room-box");
        var panel = ForwardGeometry.Quad("room-panel", 0);
        // Forward image targets use an upper-left origin.
        var monitorVertices = panel.Vertices.Select(vertex =>
            new ForwardVertex(vertex.Position, vertex.Normal, new(vertex.Uv.X, 1 - vertex.Uv.Y))).ToArray();
        var monitorMesh = panel with { Vertices = monitorVertices, AssetSha256 = Hash(MemoryMarshal.AsBytes(monitorVertices.AsSpan())) };
        ForwardMaterial[] materials = [Material("floor", new(.34f, .24f, .15f, 1)),
            Material("plaster", new(.62f, .54f, .44f, 1)),
            Material("frame", new(.06f, .07f, .075f, 1)), Material("monitor", Vector4.One),
            Material("red", new(.8f, .065f, .035f, 1)), Material("blue", new(.06f, .22f, .7f, 1)),
            Material("opaqueYellow", new(.85f, .52f, .09f, 1))];
        var instances = new List<ForwardInstance>();
        void Place(string id, int material, Vector3 size, Vector3 position, bool isPanel = false)
            => instances.Add(new((uint)instances.Count + 1, isPanel ? 1 : 0, material,
                Matrix4x4.CreateScale(isPanel ? size : size * .5f) * Matrix4x4.CreateTranslation(position), !isPanel, id));
        Place("floor", 0, new(9, .24f, 9), new(0, -.12f, 0));
        Place("back-wall", 1, new(9, 4.2f, .22f), new(0, 2.1f, -4.4f));
        Place("left-wall", 1, new(.22f, 4.2f, 9), new(-4.4f, 2.1f, 0));
        Place("monitor-frame", 2, new(3.42f, 2.04f, .12f), new(0, 2.1f, -4.17f));
        Place("monitor", 3, new(3.2f, 1.8f, 1), new(0, 2.1f, -4.10f), true);
        Place("red-case", 4, new(.9f, 1.3f, .9f), new(2.2f, .65f, 1.1f));
        Place("blue-case", 5, new(1.1f, .7f, .8f), new(1.25f, .35f, .3f));
        Place("yellow-case", 6, new(.46f, .45f, .5f), new(2.27f, 1.525f, 1.1f));
        Place("left-case", 5, new(.9f, .8f, .9f), new(-2.54f, .4f, -1.45f));
        static ForwardCamera Camera(Vector3 eye, Vector3 target)
        {
            var camera = ForwardCamera.Create(eye, target, new(-1.2f, 7, 3), Vector3.Zero);
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, 1920f / 1080, .1f, 100);
            projection.M22 = -projection.M22;
            return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, Ambient = .28f };
        }
        var target = new Vector3(0, 1.78f, -4.1f);
        Vector3[] eyes = [new(.42f, 2.55f, 6.5f), new(.76f, 2.46f, 4.7f),
            new(1.05f, 2.36f, 2.5f), new(.85f, 2.2f, -.65f)];
        var monitor = new RenderView2D("security", Camera(new(-1.4f, 2.65f, 2.2f), new(1.85f, .8f, .65f)),
            RenderViewExtent.Fixed(512, 288), RetainDepth: true, ExcludeReaders: true);
        var views = new RenderViews([monitor], [new("monitor", null, monitor.Id)]);
        var source = new ForwardScene([box, monitorMesh], materials, instances.ToArray(), Camera(eyes[0], target)) { Views = views };
        var binding = new ForwardBinding("view-room", new string('0', 64), "{}", Hash("{}"u8), new string('0', 64), 0, 1, 1);
        ForwardRenderer Open() => ForwardRenderer.CreatePipeline(paths, new(1920, 1080, 1920, 1080), new(S("effects.comp.spv")), gpuPresentation: true);
        if (timing)
        {
            using var csv = File.CreateText(Path.Combine(output, "gpu-timings.csv"));
            csv.WriteLine("utc,rendererOrder,views,frame,forwardMs,viewNativeBytes");
            for (int first = 0; first < 3; first++)
            {
                // Compare each count as the process's first renderer in separate invocations of
                // this command, and as each later renderer within the same process.
                int start = int.TryParse(Environment.GetEnvironmentVariable("G7_VIEW_TIMING_FIRST"), out int selected) ? selected : 0;
                int count = (start + first) % 3;
                RenderViews? declaration = count switch
                {
                    0 => null,
                    1 => views,
                    _ => new([monitor, monitor with { Id = "aside", Camera = Camera(new(3, 2.4f, 2.0f), target) }], views.MaterialInputs)
                };
                using var timed = Open();
                var input = new ForwardFrameInput(binding, source with { Views = declaration }, "Desktop", true, true, []);
                for (int frame = 0; frame < 72; frame++)
                {
                    var captured = timed.CapturePipeline(input);
                    double milliseconds = captured.PassTimings.Single(pass => pass.PassId == "forward-pass").GpuMilliseconds ?? double.NaN;
                    long bytes = timed.InspectRenderViews().Sum(view => view.NativeBytes);
                    csv.WriteLine(FormattableString.Invariant($"{DateTimeOffset.Now:O},{first},{count},{frame},{milliseconds},{bytes}"));
                }
            }
            return 0;
        }
        var renderer = Open();
        using (renderer)
        {
            for (int i = 0; i < eyes.Length; i++)
            {
                var scene = source with { Camera = Camera(eyes[i], target) };
                var frame = renderer.CapturePipeline(new(binding, scene, "Desktop", true, true, []));
                PngCapture.Write(Path.Combine(output, $"engine-{i}.png"), frame.ColorRgba, frame.OutputWidth, frame.OutputHeight);
                File.WriteAllText(Path.Combine(output, $"scene-{i}.json"), RenderSceneDocument.FromScene(scene, shadowEnabled: true).CanonicalJson);
            }
        }
        Console.WriteLine(renderer.Resources());
        return 0;
    }
}
