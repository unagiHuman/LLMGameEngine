using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int RenderOutputViewsRun(string shaders, string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        string S(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")) };
        const int width = 1920, height = 1080;
        var renderer = ForwardRenderer.CreatePipeline(paths, new(width, height, width, height),
            new(S("effects.comp.spv")), gpuPresentation: true);
        var binding = new ForwardBinding("viewport-room", new string('0', 64), "{}", Hash("{}"u8), new string('0', 64), 0, 1, 1);
        var ground = Material("ground", new(.42f, .33f, .22f, 1));
        var red = Material("red", new(.84f, .1f, .06f, 1));
        var blue = Material("blue", new(.06f, .3f, .9f, 1));
        var wall = Material("wall", new(.72f, .61f, .48f, 1));
        var box = ForwardGeometry.Cube("viewport-box");
        Vector3 leftSubject = new(-1.5f, .65f, 0), rightSubject = new(1.5f, .65f, 0);
        ForwardInstance[] instances = [
            new(1, 0, 0, World(new(9, .2f, 9), new(0, -.1f, 0)), false, "ground"),
            new(2, 0, 1, World(new(1, 1.3f, .9f), leftSubject), false, "red-box"),
            new(3, 0, 2, World(new(1, 1.3f, .9f), rightSubject), false, "blue-box"),
            new(4, 0, 3, World(new(9, 2.5f, .22f), new(0, 1.25f, -4.2f)), false, "wall")
        ];
        RenderViewInstanceLayers[] layers = [new(2, 2), new(3, 4)];
        var main = Camera(new(0, 5, 9), new(0, .5f, 0), 16f / 9, .1f, 60);
        var topEye = new Vector3(0, 8, .005f);
        var top = ForwardCamera.Create(topEye, Vector3.Zero, new(2, 7, 4), Vector3.Zero);
        var ortho = Matrix4x4.CreateOrthographic(6.8f, 4.36f, .1f, 40);
        ortho.M22 = -ortho.M22;
        top = top with { ViewProjection = Matrix4x4.CreateLookAt(topEye, Vector3.Zero, -Vector3.UnitZ) * ortho,
            Orthographic = true, Ambient = main.Ambient };
        var minimap = new RenderOutputView("map", top, new(1470, 42, 420, 270), new(1490, 60, 384, 235));
        var left = new RenderViewportRect(0, 0, 960, 1080);
        var right = new RenderViewportRect(960, 0, 960, 1080);
        var strip = new UiQuad(.44f, .018f, .12f, .02f, new(.995f, .9f, .06f, 1));
        ForwardScene scene = new([box], [ground, red, blue, wall], instances, main);
        using (renderer)
        {
            for (int frame = 0; frame < 4; frame++)
            {
                float travel = frame * .75f;
                var leftEye = new Vector3(-2.9f + travel * .43f, 2.7f - travel * .42f, 6.7f - travel * 1.4f);
                var rightEye = new Vector3(3.15f - travel * .36f, 3.15f - travel * .43f, 6.3f - travel * 1.3f);
                var views = RenderViews.ForOutput([
                    new("left", Camera(leftEye, leftSubject, 960f / 1080, .1f, 60), left, Layers: 3),
                    new("right", Camera(rightEye, rightSubject, 960f / 1080, .1f, 60), right, Layers: 5),
                    minimap
                ], layers);
                var source = scene with { Views = views };
                var input = new ForwardFrameInput(binding, source, "Desktop", false, true, [strip]);
                var result = renderer.CapturePipelineDevelopment(input);
                var inspection = renderer.InspectOutputViews();
                var ids = result.ObjectIds;
                int leftCenter = 540 * width + 480, rightCenter = 540 * width + 1440;
                Check("viewport-depth-id-" + frame, result.Depth[leftCenter] < 1 && result.Depth[rightCenter] < 1 &&
                    ids[leftCenter] == 2 && ids[rightCenter] == 3, $"{ids[leftCenter]}/{ids[rightCenter]} with native depth.");
                Check("viewport-order-" + frame, inspection.Length == 3 && inspection[2].Scissor == minimap.Scissor &&
                    inspection.All(view => !view.Skipped), string.Join(" ", inspection.Select(view => view.ToString())));
                int ui = (30 * width + 960) * 4;
                Check("viewport-ui-last-" + frame, result.ColorRgba[ui] > 190 && result.ColorRgba[ui + 1] > 170 &&
                    result.ColorRgba[ui + 2] < 100, "UI strip crosses the split boundary.");
                PngCapture.Write(Path.Combine(output, $"engine-{frame}.png"), result.ColorRgba, width, height);
                var document = RenderSceneDocument.FromScene(source);
                File.WriteAllText(Path.Combine(output, $"scene-{frame}.json"), document.CanonicalJson);
                if (frame == 0)
                {
                    Check("viewport-webgpu-rejected", document.Check("webgpu", "render-authoring-webgpu-v1").Diagnostics
                        .Any(diagnostic => diagnostic.Code == "TARGET_RENDER_VIEWS_FORWARD"),
                        "The target diagnoses the unsupported viewport declaration.");
                    Check("viewport-schema-20", document.JsonSchemaVersion == 20 &&
                        RenderSceneDocumentJson.Parse(document.CanonicalJson).CanonicalJson == document.CanonicalJson, document.Sha256);
                    File.WriteAllBytes(Path.Combine(output, "output-depth.f32"), MemoryMarshal.AsBytes(result.Depth.AsSpan()).ToArray());
                    File.WriteAllBytes(Path.Combine(output, "output-object-ids.u32"), MemoryMarshal.AsBytes(ids.AsSpan()).ToArray());
                    var noMap = renderer.CapturePipelineDevelopment(input with { Scene = scene with { Views = views.WithOutputViews(views.OutputViews.Take(2)) } });
                    var scissor = minimap.Scissor!.Value;
                    bool identicalOutside = ids.Length == noMap.ObjectIds.Length;
                    int changedInside = 0;
                    for (int index = 0; index < ids.Length; index++)
                    {
                        int x = index % width, y = index / width;
                        bool differs = ids[index] != noMap.ObjectIds[index] || result.Depth[index] != noMap.Depth[index];
                        if (!differs) continue;
                        if (x >= scissor.X && x < scissor.X + scissor.Width && y >= scissor.Y && y < scissor.Y + scissor.Height) changedInside++;
                        else identicalOutside = false;
                    }
                    Check("viewport-scissor-guides", identicalOutside && changedInside > 1000, $"{changedInside} changed pixels in the map scissor.");
                    var invalid = views.WithOutputViews([minimap with { Viewport = new(1800, 0, 420, 270) }]);
                    Reject("viewport-out-of-bounds", () => renderer.CapturePipelineDevelopment(input with { Scene = scene with { Views = invalid } }));
                    var restored = renderer.CapturePipelineDevelopment(input);
                    Check("viewport-rejection-retains-image", restored.ColorRgba.AsSpan().SequenceEqual(result.ColorRgba) &&
                        restored.Depth.AsSpan().SequenceEqual(result.Depth) && restored.ObjectIds.AsSpan().SequenceEqual(result.ObjectIds),
                        "Color, depth and ID match after rejected candidate and a view removal.");
                }
            }
        }
        var resources = renderer.Resources();
        Check("viewport-teardown", resources.Created == resources.Destroyed && resources.Live == 0 && resources.AllocationBytes == 0, resources.ToString());
        Console.WriteLine(string.Join(Environment.NewLine, Checks));
        return 0;

        static ForwardCamera Camera(Vector3 eye, Vector3 target, float aspect, float near, float far)
        {
            var source = ForwardCamera.Create(eye, target, new(2, 7, 4), Vector3.Zero);
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, aspect, near, far);
            projection.M22 = -projection.M22;
            return source with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, Ambient = .28f };
        }
        static Matrix4x4 World(Vector3 size, Vector3 center) => Matrix4x4.CreateScale(size * .5f) * Matrix4x4.CreateTranslation(center);
    }
}
