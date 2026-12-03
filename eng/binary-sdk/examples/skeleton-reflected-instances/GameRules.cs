using System.Numerics;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules : IRetainedSceneRules
{
    public sealed class StateData { public long Tick { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
    public void Step(in Input input) => State.Tick++;
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) { }

    private const uint MirrorObject = 1;
    private static readonly RenderPlanarReflection Plane = new(MirrorObject, Vector3.Zero, Vector3.UnitY, .002f);
    private static readonly RetainedForwardMesh Block = new(ForwardGeometry.Cube("block"));
    private static readonly RetainedInstanceSet Sculpture = new("posts", "block", "ceramic",
        [Post(-1.35f, -.2f), Post(-.45f, -.6f), Post(.45f, -.35f), Post(1.35f, -.9f)], 2,
        [new(.84f, .15f, .06f), new(.97f, .59f, .08f), new(.12f, .65f, .32f), new(.12f, .32f, .94f)],
        [new ForwardAttribute("lift", new float[] { 0, .34f, .64f, .95f })], castShadow: false);

    public void Describe(SceneDraw draw)
    {
        SetupScene(draw);
        UpdateScene(draw);
    }

    public void SetupScene(SceneDraw draw)
    {
        draw.Builder.AddRetainedMesh(Block)
            .AddOpaqueMaterial("mirror", Vector4.One)
            .AddOpaqueMaterial("ceramic", Vector4.One)
            .AddInstance("mirror", "block", "mirror", Matrix4x4.CreateScale(2.5f, .03f, 2.25f) *
                Matrix4x4.CreateTranslation(0f, -.03f, 0f), MirrorObject, castShadow: false)
            .AddRetainedInstances(Sculpture);
        var reflection = RenderPlanarReflector.View("post-reflection", Plane, RenderViewExtent.RelativeToOutput(.5f))
            with { Layers = 1 };
        draw.Views = new RenderViews([reflection], [new("mirror", "reflectionFeed", reflection.Id)], [new(MirrorObject, 2)]);
        draw.ShadowsEnabled = false;
    }

    public void UpdateScene(SceneDraw draw)
    {
        var eye = draw.CaptureView == "near" ? new Vector3(-2.2f, 1.3f, 3.1f) : new Vector3(2.3f, 2.2f, 5.4f);
        draw.Camera = ForwardCamera.Create(eye, new(0, .36f, -.25f), new(-3, 6, 3), Vector3.Zero);
        var projection = RenderPlanarReflector.TextureProjection(draw.Camera, Plane);
        draw.SetMaterialShaderValue("mirror", "projectX", new Vector4(projection.M11, projection.M21, projection.M31, projection.M41));
        draw.SetMaterialShaderValue("mirror", "projectY", new Vector4(projection.M12, projection.M22, projection.M32, projection.M42));
        draw.SetMaterialShaderValue("mirror", "projectW", new Vector4(projection.M14, projection.M24, projection.M34, projection.M44));
    }

    private static Matrix4x4 Post(float x, float z)
        => Matrix4x4.CreateScale(.23f, .31f, .23f) * Matrix4x4.CreateTranslation(x, .31f, z);
}
