using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

sealed partial class ThreeJsExamples
{
    public void Lod()
    {
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Sphere("near"))
            .AddMesh(ForwardGeometry.Cube("far"))
            .AddOpaqueMaterial("lod", new(.14f, .5f, .7f, 1))
            .AddInstance("shape", "near", "lod", Matrix4x4.Identity, 1, false)
            .AddCamera("view", Camera(new(2, 1, 3), Vector3.Zero));
        var group = new RenderSceneLodGroup("shape", ["near", "far"], [4.5f], hysteresis: .2f);
        var state = new RenderSceneLodCrossfadeState(200_000);
        state.Apply(Frame(scene).ToForwardFrameInput().Scene, [group], 0);
        scene.SetCamera("view", Camera(new(3, 2, 4), Vector3.Zero));
        var frame = Frame(scene);
        var forward = frame.ToForwardFrameInput().Scene;
        state.Apply(forward, [group], 10_000);
        var midway = state.Apply(forward, [group], 110_000);
        if (midway.Instances.Single().LodCrossfade?.Weight != .5f)
            throw new InvalidOperationException("Expected the middle of the LOD transition.");
        // Forward supports hard switches. Coverage crossfade uses an opaque Deferred layout.
        Capture("lod", frame, c =>
        {
            var lighting = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
            lighting.SetLighting(new([RenderLight.Directional("sun", new(3, 6, 4), Vector3.One, 2)]));
            var direct = lighting.BuildRadiance("lodLighting", MaterialLighting.Direct(lighting.Graph, lighting.Surface));
            return c.Deferred("geometry", "world", "view", direct, 64 * 1024 * 1024).Color;
        }, replacement: midway, profile: RenderTargetProfile.WindowsDeferred);
    }

    public void Normals()
    {
        var mesh = ForwardGeometry.Quad();
        mesh.Vertices[2] = mesh.Vertices[2] with { Position = new(.5f, .5f, .65f) };
        RenderMeshNormals.Generate(mesh.Vertices, mesh.Indices);
        var scene = new RenderSceneBuilder().AddMesh(mesh)
            .AddOpaqueMaterial("fold", new(.12f, .52f, .72f, 1))
            .AddInstance("fold", mesh.Id, "fold", Matrix4x4.CreateScale(1.8f), 1, false)
            .AddCamera("view", Camera(new(1.2f, .9f, 3), Vector3.Zero));
        Capture("normals", Frame(scene));
    }

    public void Line()
    {
        var camera = Camera(new(.5f, .6f, 4), Vector3.Zero);
        var path = new RenderLineDefinition([new(-1, -.45f, 0), new(-.45f, .5f, 0),
            new(.35f, -.2f, 0), new(1, .55f, 0)], new() { Width = .10f });
        var ribbon = path.CreateMesh("ribbon", camera);
        var material = path.Material(blend: ForwardMaterialBlend.Opaque);
        var scene = new RenderSceneBuilder().AddMesh(ribbon)
            .AddOpaqueMaterial("line", Vector4.One)
            .BindMaterialProgram("line", path.MaterialBinding(material, "line"))
            .AddInstance("stroke", ribbon.Id, "line", Matrix4x4.Identity, 1, false)
            .AddCamera("view", camera);
        Capture("line", Frame(scene), c =>
        {
            c.Material("line", material);
            return Forward(c);
        });
    }

    public void Cutout()
    {
        var shader = new RenderShaderBuilder(RenderShaderKind.Material);
        var g = shader.Graph;
        var u = g.Component(g.Input<ShaderFloat2>("uv"), 0);
        var rgb = g.Constant(new Vector3(.1f, .6f, .24f), ShaderSemantic.LinearColor);
        var surface = shader.MaterialSurface() with { BaseColor = g.Compose(rgb, u) };
        var masked = shader.BuildMaskedSurface("panel", surface);
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad())
            .AddOpaqueMaterial("panel", Vector4.One)
            .BindMaterialProgram("panel", masked.MaterialBinding("panel"))
            .AddInstance("panel", "quad", "panel", Matrix4x4.CreateScale(1.7f), 1, false)
            .AddCamera("view", Camera(new(0, 0, 3), Vector3.Zero));
        Capture("cutout", Frame(scene), c =>
        {
            c.Material("panel", masked);
            return Forward(c);
        });
    }
}
