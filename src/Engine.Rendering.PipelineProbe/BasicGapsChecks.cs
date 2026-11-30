using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>CPU checks for the Three.js basic rendering gaps: clipping planes, stencil, shadow-only material, decals and raster MRT.</summary>
internal static partial class Program
{
    private static int BasicGapsRun(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++) { if (i + 1 >= args.Length || !options.TryAdd(args[i], args[++i])) return 2; }
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        try { Checks.AddRange(BasicGapsChecks.Clipping()); Checks.AddRange(BasicGapsChecks.Decal()); Checks.AddRange(GlslBranchSampleChecks.Run()); Checks.AddRange(ShadowCascadeReuseChecks.Run()); report.Status = "passed"; }
        catch (Exception e) { report.Status = "failed"; report.Failure = e.ToString(); Console.Error.WriteLine(e); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    private static int BasicGapsGpuRun(string[] args)
    {
        if (args.Length != 2) return 2;
        string shaders = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
        if (Directory.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        try
        {
            Checks.AddRange(BasicGapsChecks.StencilGpu(shaders, output, report));
            Checks.AddRange(ShadowCascadeReuseChecks.Gpu(shaders, output, report));
            Checks.AddRange(RenderViewValueChecks(shaders, output, report));
            Checks.AddRange(ViewShadowRadiusChecks(shaders, output, report));
            Checks.AddRange(MaterialShadowRadiusChecks(shaders, output, report));
            Checks.AddRange(HdrColorChecks(shaders, output, report));
            report.Status = "passed";
            report.GpuStatus = "passed";
        }
        catch (Exception e) { report.Status = "failed"; report.Failure = e.ToString(); Console.Error.WriteLine(e); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }
}

internal static class BasicGapsChecks
{
    private static readonly ForwardBinding Binding = new("basic-gaps", new string('0', 64), "basic-gaps-fixture",
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("basic-gaps-fixture"))),
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("basic-gaps-assets-v1"u8)), 0, 1, 1);

    private static ForwardMaterial Material(string id) => new(id, new(.8f, .5f, .3f, 1), 0, .5f, [255, 255, 255, 255], new string('0', 64), "BasicGapsChecks");

    private static double Area(ForwardMesh mesh, Matrix4x4 world)
    {
        double area = 0;
        for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
        {
            var a = Vector3.Transform(mesh.Vertices[mesh.Indices[i]].Position, world);
            var b = Vector3.Transform(mesh.Vertices[mesh.Indices[i + 1]].Position, world);
            var c = Vector3.Transform(mesh.Vertices[mesh.Indices[i + 2]].Position, world);
            area += Vector3.Cross(b - a, c - a).Length() / 2;
        }
        return area;
    }

    private static ForwardScene Frame(Action<RenderSceneBuilder> edit, Matrix4x4? world = null, bool castShadow = false, ForwardMaterial? material = null)
    {
        var builder = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("quad", 0)).AddMaterial(material ?? Material("m"))
            .AddInstance("quad/a", "quad", (material ?? Material("m")).Id, world ?? Matrix4x4.Identity, 1, castShadow)
            .AddCamera("main", ForwardCamera.Patch);
        edit(builder);
        return builder.BuildFrame(Binding, "main", shadowEnabled: castShadow).ToForwardFrameInput().Scene;
    }

    private static string Rejected(Action action)
    {
        try { action(); return "accepted"; }
        catch (RenderContractException error) { return error.Code; }
    }

    internal static PipelineCheck[] Clipping()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        { checks.Add(new("clipping-" + name, passed, detail)); if (!passed) throw new RenderContractException("CLIPPING_VERIFY_" + name, detail); }

        // The quad spans x and y in [-0.5, 0.5] at z = 0; area 1.
        var half = Material("half") with { ClippingPlanes = [new Plane(Vector3.UnitX, 0)] };
        var scene = Frame(_ => { }, material: half);
        var cut = scene.Meshes[scene.Instances[0].MeshIndex];
        double area = Area(cut, Matrix4x4.Identity);
        Check("half", Math.Abs(area - .5) < 1e-5 && cut.Vertices.All(v => v.Position.X >= -1e-6f) && cut.Vertices.Any(v => MathF.Abs(v.Uv.X - .5f) < 1e-6f),
            $"x >= 0 keeps half of the quad: area {area:F6}, cut UV at u = 0.5.");
        Check("material-marked", scene.Materials.All(m => m.ClippingPlanes is null && m.ClippedGeometry),
            "Frame materials carry the cut geometry, not the planes.");

        var moved = Frame(_ => { }, Matrix4x4.CreateTranslation(.25f, 0, 0), material: half);
        double movedArea = Area(moved.Meshes[moved.Instances[0].MeshIndex], Matrix4x4.CreateTranslation(.25f, 0, 0));
        Check("world-space", Math.Abs(movedArea - .75) < 1e-5, $"The plane is in world space: moving the quad by +0.25 keeps area {movedArea:F6}.");

        var two = new[] { new Plane(Vector3.UnitX, 0), new Plane(Vector3.UnitY, 0) };
        var both = Frame(_ => { }, material: Material("both") with { ClippingPlanes = two });
        var union = Frame(_ => { }, material: Material("union") with { ClippingPlanes = two, ClipIntersection = true });
        double bothArea = Area(both.Meshes[both.Instances[0].MeshIndex], Matrix4x4.Identity);
        double unionArea = Area(union.Meshes[union.Instances[0].MeshIndex], Matrix4x4.Identity);
        Check("intersection", Math.Abs(bothArea - .25) < 1e-5 && Math.Abs(unionArea - .75) < 1e-5,
            $"Default keeps the inside of every plane (area {bothArea:F6}); clipIntersection removes only the part outside all planes (area {unionArea:F6}).");

        var gone = Frame(_ => { }, material: Material("gone") with { ClippingPlanes = [new Plane(Vector3.UnitX, -2)] });
        Check("fully-clipped", gone.Instances.Length == 1 && Area(gone.Meshes[gone.Instances[0].MeshIndex], Matrix4x4.Identity) == 0,
            "A mesh entirely outside a plane keeps its instance with one zero-area triangle and draws nothing.");

        var none = Frame(_ => { });
        Check("unchanged-without-planes", none.Meshes.Length == 1 && none.Materials.All(m => !m.ClippedGeometry) &&
            ReferenceEquals(ForwardMeshClipping.Clip(none.Meshes[0], Matrix4x4.Identity, new(null, null, false), "x"), null) == false,
            "Without planes the frame keeps the registered mesh and materials.");

        var scenePlanes = Frame(b => b.SetClippingPlanes([new Plane(-Vector3.UnitY, 0)]));
        double sceneArea = Area(scenePlanes.Meshes[scenePlanes.Instances[0].MeshIndex], Matrix4x4.Identity);
        Check("scene-planes", Math.Abs(sceneArea - .5) < 1e-5, $"renderer.clippingPlanes counterpart keeps y <= 0: area {sceneArea:F6}.");

        // Two triangles share the diagonal edge (0,2); a cut across that edge must create one shared vertex.
        var grid = ForwardGeometry.Quad("grid", 0);
        var cutGrid = ForwardMeshClipping.Clip(grid, Matrix4x4.Identity, new(null, (ForwardClippingPlanes?)(Material("g") with { ClippingPlanes = [new Plane(Vector3.UnitX, -.1f)] }).ClippingPlanes, false), "grid-cut");
        int uniquePositions = cutGrid!.Vertices.Select(v => v.Position).Distinct().Count();
        Check("watertight", uniquePositions == cutGrid.Vertices.Length && cutGrid.Vertices.Length == 5, $"Shared edges produce shared cut vertices ({cutGrid.Vertices.Length} vertices, {uniquePositions} distinct positions).");

        var textured = grid with { Tangents = Enumerable.Repeat(new Vector4(1, 0, 0, 1), 4).ToArray(), VertexColors = [new(1, 0, 0, 1), new(0, 1, 0, 1), new(0, 0, 1, 1), new(1, 1, 1, 1)],
            VertexAttributes = [new ForwardAttribute("height", [0f, 1f, 2f, 3f])] };
        var cutTextured = ForwardMeshClipping.Clip(textured, Matrix4x4.Identity, new(null, (ForwardClippingPlanes?)half.ClippingPlanes, false), "textured-cut")!;
        cutTextured.Validate();
        Check("streams", cutTextured.Tangents!.Length == cutTextured.Vertices.Length && cutTextured.VertexColors!.Length == cutTextured.Vertices.Length &&
            cutTextured.VertexAttributes![0].Count == cutTextured.Vertices.Length,
            "Tangents, vertex colors and named attributes are interpolated with the cut vertices.");

        var builder = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("quad", 0)).AddMaterial(half).AddInstance("quad/a", "quad", "half", Matrix4x4.Identity, 1, false).AddCamera("main", ForwardCamera.Patch);
        var first = builder.BuildFrame(Binding, "main", shadowEnabled: false).ToForwardFrameInput().Scene;
        var second = builder.BuildFrame(Binding, "main", shadowEnabled: false).ToForwardFrameInput().Scene;
        var observation = builder.InspectValidation();
        Check("reuse", observation.MeshScanReuses > 0, $"A second frame with the same mesh, transform and planes reuses the cut mesh's validation ({observation.MeshScanReuses} reuses).");
        var plain = Material("e");
        Check("equality", (plain with { ClippingPlanes = [new Plane(Vector3.UnitX, 0)] }) == (plain with { ClippingPlanes = new List<Plane> { new(Vector3.UnitX, 0) } }) &&
            (plain with { ClippingPlanes = [new Plane(Vector3.UnitX, 0)] }) != (plain with { ClippingPlanes = [new Plane(Vector3.UnitX, .1f)] }),
            "Materials with equal planes are equal and different planes differ, so a per-frame declaration keeps unchanged planes.");
        var declared = new RenderSceneBuilder();
        var d1 = declared.Declare(b => b.AddMesh(ForwardGeometry.Quad("quad", 0)).AddMaterial(Material("d") with { ClippingPlanes = [new Plane(Vector3.UnitX, 0)] }).AddInstance("quad/a", "quad", "d", Matrix4x4.Identity, 1, false).AddCamera("main", ForwardCamera.Patch));
        var d2 = declared.Declare(b => b.AddMesh(ForwardGeometry.Quad("quad", 0)).AddMaterial(Material("d") with { ClippingPlanes = [new Plane(Vector3.UnitX, 0)] }).AddInstance("quad/a", "quad", "d", Matrix4x4.Identity, 1, false).AddCamera("main", ForwardCamera.Patch));
        Check("declare-keeps", d2.Unchanged, $"Declaring the same planes again changes nothing (reused {d2.Reused}).");

        string shadow = Rejected(() => Frame(_ => { }, castShadow: true, material: half));
        Check("reject-shadow", shadow == "MATERIAL_CLIPPING_SHADOW", "castShadow with ClipShadows = false: " + shadow);
        string shadowOk = Rejected(() => Frame(_ => { }, castShadow: true, material: half with { ClipShadows = true }));
        Check("clip-shadows", shadowOk == "accepted", "castShadow with ClipShadows = true: " + shadowOk);
        string sceneShadow = Rejected(() => Frame(b => b.SetClippingPlanes([new Plane(Vector3.UnitX, 0)]), castShadow: true));
        string sceneShadowOk = Rejected(() => Frame(b => b.SetClippingPlanes([new Plane(Vector3.UnitX, 0)], clipShadows: true), castShadow: true));
        Check("reject-scene-shadow", sceneShadow == "SCENE_CLIPPING_SHADOW" && sceneShadowOk == "accepted", $"Scene planes with a shadow caster: {sceneShadow}; with clipShadows: {sceneShadowOk}.");
        string many = Rejected(() => _ = Material("many") with { ClippingPlanes = Enumerable.Repeat(new Plane(Vector3.UnitX, 0), 9).ToArray() });
        string zero = Rejected(() => _ = Material("zero") with { ClippingPlanes = [new Plane(Vector3.Zero, 0)] });
        Check("reject-planes", many == "MATERIAL_CLIPPING_PLANES" && zero == "MATERIAL_CLIPPING_PLANES", $"Nine planes: {many}; zero normal: {zero}.");
        string flag = Rejected(() => (Material("flag") with { ClipShadows = true }).Validate());
        Check("reject-flag-without-planes", flag == "MATERIAL_CLIPPING_PLANES", "ClipShadows without planes: " + flag);
        var direct = new ForwardScene([ForwardGeometry.Quad("quad", 0)], [half], [new ForwardInstance(1, 0, 0, Matrix4x4.Identity, false, "quad/a")], ForwardCamera.Patch);
        string builderRequired = Rejected(direct.ValidateMaterials);
        Check("reject-direct-scene", builderRequired == "MATERIAL_CLIPPING_BUILDER_REQUIRED", "A directly built ForwardScene with planes: " + builderRequired);
        return checks.ToArray();
    }

    /// <summary>A portal: an invisible mask writes stencil 1 in the centre; a full-screen quad draws only where the stencil is 1.</summary>
    internal static PipelineCheck[] StencilGpu(string shaders, string output, PipelineReport report)
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        { checks.Add(new("stencil-" + name, passed, detail)); if (!passed) throw new RenderContractException("STENCIL_VERIFY_" + name, detail); }
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        const int width = 64, height = 48;
        var mask = Material("mask") with
        {
            RasterState = new() { ColorWrite = false, DepthWrite = false, StencilWrite = true, StencilRef = 1, StencilZPass = ForwardStencilOp.Replace }
        };
        var inside = Material("inside") with
        {
            BaseColorLinear = new(.1f, .8f, .2f, 1),
            RasterState = new() { StencilWrite = true, StencilRef = 1, StencilFunc = ForwardStencilFunc.Equal }
        };
        RenderSceneFrame Scene(ForwardMaterial insideMaterial) => new RenderSceneBuilder()
            .AddMesh(ForwardGeometry.Quad("quad")).AddMaterial(mask).AddMaterial(insideMaterial)
            .AddInstance("mask", "quad", "mask", Matrix4x4.CreateScale(.5f, .5f, 1), 1, false, -1)
            .AddInstance("inside", "quad", insideMaterial.Id, Matrix4x4.CreateScale(1.6f, 1.6f, 1), 2, false, 0)
            .AddCamera("main", ForwardCamera.Patch with { Ambient = 1 })
            .BuildFrame(Binding, "main", shadowEnabled: false);
        byte[] Capture(bool stencil, ForwardMaterial insideMaterial)
        {
            using var renderer = AuthorShaderComposition.CreateStandardHdrForward(paths, new RenderPipelineSettings(width, height, width, height) { Stencil = stencil }, false, false);
            report.Device = renderer.DeviceInfo;
            return renderer.CapturePipeline(Scene(insideMaterial).ToForwardFrameInput()).ColorRgba;
        }
        byte[] Pixel(byte[] rgba, int x, int y) => rgba.AsSpan((y * width + x) * 4, 4).ToArray();
        var portal = Capture(true, inside);
        File.WriteAllBytes(Path.Combine(output, "portal-64x48.rgba"), portal);
        var plain = Capture(true, inside with { RasterState = default });
        File.WriteAllBytes(Path.Combine(output, "plain-64x48.rgba"), plain);
        var centre = Pixel(portal, width / 2, height / 2); var corner = Pixel(portal, 10, 12);
        var plainCentre = Pixel(plain, width / 2, height / 2); var plainCorner = Pixel(plain, 10, 12);
        Check("portal-centre", centre.SequenceEqual(plainCentre) && centre[1] > centre[0] + 40,
            $"Inside the mask the green quad draws: portal {string.Join(',', centre)}, without stencil {string.Join(',', plainCentre)}.");
        Check("portal-outside", !corner.SequenceEqual(plainCorner) && corner[1] < plainCorner[1] - 40,
            $"Outside the mask the stencil test rejects it: portal {string.Join(',', corner)}, without stencil {string.Join(',', plainCorner)}.");
        string missing = Rejected(() => Capture(false, inside));
        Check("buffer-required", missing == "MATERIAL_STENCIL_BUFFER_REQUIRED", "A stencil material on a renderer without a stencil buffer: " + missing);
        string values = Rejected(() => (Material("bad") with { RasterState = new() { StencilRef = 1 } }).Validate());
        Check("write-required", values == "MATERIAL_STENCIL_STATE", "Stencil values without StencilWrite: " + values);
        string msaa = Rejected(() => new RenderPipelineSettings(64, 48, 64, 48) { Stencil = true, Msaa = RenderMsaaSamples.Four }.Validate());
        Check("msaa", msaa == "FORWARD_STENCIL_MSAA_UNSUPPORTED", "Stencil with MSAA: " + msaa);
        return checks.ToArray();
    }

    internal static PipelineCheck[] Decal()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        { checks.Add(new("decal-" + name, passed, detail)); if (!passed) throw new RenderContractException("DECAL_VERIFY_" + name, detail); }

        // A 6 x 6 ground at y = 0 (normal +Y), moved by (1, 0, 0). The decal box looks down: its local -Z is world -Y.
        var ground = ForwardGeometry.Ground("ground");
        var world = Matrix4x4.CreateTranslation(1, 0, 0);
        var down = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2);
        var decal = ForwardGeometry.Decal("mark", ground, world, new(1.5f, 0, .5f), down, new(1, 2, .5f))!;
        decal.Validate();
        double area = Area(decal, Matrix4x4.Identity);
        var min = decal.Vertices.Aggregate(new Vector3(float.MaxValue), (m, v) => Vector3.Min(m, v.Position));
        var max = decal.Vertices.Aggregate(new Vector3(float.MinValue), (m, v) => Vector3.Max(m, v.Position));
        Check("footprint", Math.Abs(area - 2) < 1e-4 && Vector3.Distance(min, new(1, 0, -.5f)) < 1e-4f && Vector3.Distance(max, new(2, 0, 1.5f)) < 1e-4f,
            $"The box (1 x 2 on the surface) cuts a world-space patch of area {area:F5} from {min} to {max}.");
        Check("uv", decal.Vertices.All(v => v.Uv.X is >= -1e-5f and <= 1.00001f && v.Uv.Y is >= -1e-5f and <= 1.00001f) &&
            decal.Vertices.Any(v => v.Uv.X < 1e-4f) && decal.Vertices.Any(v => v.Uv.X > .9999f),
            "UV spans the box face from 0 to 1.");
        Check("normals", decal.Vertices.All(v => Vector3.Distance(v.Normal, Vector3.UnitY) < 1e-5f), "Normals follow the target surface.");
        Check("outside", ForwardGeometry.Decal("none", ground, world, new(20, 0, 0), down, Vector3.One) is null, "A box that misses the target returns null.");
        string bad = Rejected(() => ForwardGeometry.Decal("bad", ground, world, Vector3.Zero, down, new(1, 0, 1)));
        Check("reject-size", bad == "DECAL_GEOMETRY", "A zero size is rejected: " + bad);

        var catcher = ForwardMaterial.Shadow("catcher", Vector3.Zero, .5f);
        catcher.Validate();
        string maps = Rejected(() => (catcher with { PbrMaps = catcher.PbrMaps! with { EmissionColorLinear = Vector3.One } }).Validate());
        string blend = Rejected(() => (catcher with { Blend = ForwardMaterialBlend.Opaque }).Validate());
        checks.Add(new("shadow-material-contract", catcher.Blend == ForwardMaterialBlend.AlphaBlend && catcher.PbrMaps!.ShadowOnly &&
            maps == "MATERIAL_SHADOW_ONLY_MAPS" && blend == "MATERIAL_SHADOW_ONLY_BLEND",
            $"ForwardMaterial.Shadow is an AlphaBlend shadow-only surface; an emissive map: {maps}; opaque blend: {blend}."));
        if (!checks[^1].Passed) throw new RenderContractException("SHADOW_MATERIAL_VERIFY", checks[^1].Detail);
        return checks.ToArray();
    }
}
