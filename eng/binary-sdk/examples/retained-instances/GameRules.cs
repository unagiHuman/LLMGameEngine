using System.Numerics;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules
{
    public sealed class StateData { }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public void Step(in Input input) { }
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) { }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();

    private static readonly RetainedForwardMesh Near = new(ForwardGeometry.Cube("near-block"));
    private static readonly RetainedForwardMesh Far = new(ForwardGeometry.Cube("far-block"));
    private static readonly RetainedInstanceSet WestNear = Cluster("west-near", "near-block", -2, 100, 4);
    private static readonly RetainedInstanceSet WestFar = Cluster("west-far", "far-block", -2, 100, 2);
    private static readonly RetainedInstanceSet EastNear = Cluster("east-near", "near-block", 2, 200, 4);
    private static readonly RetainedInstanceSet EastFar = Cluster("east-far", "far-block", 2, 200, 2);
    private static readonly RenderPlanarReflection Reflector = new(900, Vector3.Zero, Vector3.UnitY, .002f);
    private static readonly Vector3 Sun = Vector3.Normalize(new Vector3(-4, 7, 3));

    public void Describe(SceneDraw draw)
    {
        float distance = draw.CaptureView == "2" ? 14 : 6;
        var eye = new Vector3(-2, 3.5f, distance);
        draw.Camera = ForwardCamera.Create(eye, new(0, .4f, 0), Sun * 10, Vector3.Zero);
        var builder = draw.Builder.AddRetainedMesh(Near).AddRetainedMesh(Far)
            .AddOpaqueMaterial("blocks", new(.7f, .34f, .15f, 1));
        builder.AddRetainedInstances(Vector3.DistanceSquared(eye, new(-2, 0, 0)) < 64 ? WestNear : WestFar);
        builder.AddRetainedInstances(Vector3.DistanceSquared(eye, new(2, 0, 0)) < 64 ? EastNear : EastFar);
        draw.DirectionalLight("sun", Sun, Vector3.One,
            ForwardLightShadow.Directional(Sun, Vector3.Zero, 10, mapSize: 512), intensity: 2);
        draw.ShadowsEnabled = false;

        builder.AddMesh(ForwardGeometry.Cube("mirror-mesh"))
            .AddOpaqueMaterial("mirror", new(.28f, .33f, .39f, 1))
            .AddInstance("mirror", "mirror-mesh", "mirror",
                Matrix4x4.CreateScale(9, .04f, 5) * Matrix4x4.CreateTranslation(0, -.02f, 0), 900, false);
        var reflection = RenderPlanarReflector.View("reflection", Reflector, RenderViewExtent.Fixed(480, 270))
            with { Layers = 1 };
        draw.Views = new RenderViews([reflection], [new("mirror", null, reflection.Id)], [new(900, 2)]);
    }

    private static RetainedInstanceSet Cluster(string id, string mesh, float x, uint first, int count)
    {
        var worlds = new Matrix4x4[count];
        for (int i = 0; i < count; i++)
            worlds[i] = Matrix4x4.CreateScale(.45f, .7f + i * .12f, .45f) *
                Matrix4x4.CreateTranslation(x + (i % 2) * .6f, .6f, -.6f + (i / 2) * 1.2f);
        return new(id, mesh, "blocks", worlds, first,
            bounds: new(new(x - 1, -.5f, -2), new(x + 2, 2, 2)));
    }
}
