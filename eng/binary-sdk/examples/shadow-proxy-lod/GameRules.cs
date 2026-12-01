using System.Numerics;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules
{
    public sealed class StateData { }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
    public void Step(in Input input) { }
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) { }

    private const string MeshId = "block";
    private static readonly RetainedForwardMesh Block = new(ForwardGeometry.Cube(MeshId));
    private static readonly Vector3 ToSun = Vector3.Normalize(new Vector3(-4, 7, 3));
    private static readonly RenderPlanarReflection Mirror = new(900, Vector3.Zero, Vector3.UnitY, .002f);
    private static readonly RenderViewInstanceLayers[] ColorLayers =
        [new(110, 2), new(111, 2), new(120, 0), new(121, 0), new(900, 1)];

    public void Describe(SceneDraw draw)
    {
        var eye = new Vector3(3, 3, draw.CaptureView == "2" ? 12 : 6);
        draw.Camera = ForwardCamera.Create(eye, new(0, .4f, 0), ToSun * 20, Vector3.Zero);
        draw.ShadowsEnabled = false;
        var builder = draw.Builder.AddRetainedMesh(Block)
            .AddOpaqueMaterial("object", new(.68f, .28f, .12f, 1))
            .AddOpaqueMaterial("floor", new(.22f, .28f, .3f, 1));
        builder.AddInstance("body", MeshId, "object", Place(1.2f, .65f, .63f), 100, false)
            .AddInstance("top", MeshId, "object", Place(.5f, 1.45f, .18f), 101, false)
            .AddInstance("reflection-body", MeshId, "object", Place(1.1f, .65f, .55f), 110, false)
            .AddInstance("reflection-top", MeshId, "object", Place(.4f, 1.4f, .12f), 111, false)
            .AddInstance("near-caster", MeshId, "object", Place(.9f, .65f, .46f), 120, true)
            .AddInstance("far-caster", MeshId, "object", Place(.7f, .55f, .35f), 121, true)
            .AddInstance("mirror", MeshId, "floor", Matrix4x4.CreateScale(7, .04f, 5) *
                Matrix4x4.CreateTranslation(0, -.02f, 0), 900, false);

        var reflection = RenderPlanarReflector.View("reflection", Mirror, RenderViewExtent.Fixed(480, 270))
            with { Layers = 2, ShadowPcfRadius = 0 };
        draw.Views = new RenderViews([reflection], [new("floor", null, reflection.Id)], ColorLayers)
            .WithMainLayers(1);
        var sun = RenderLight.Directional("sun", ToSun, Vector3.One, 2, castShadow: true);
        var fitted = RenderShadowCascadeFitting.Fit("sun-maps", "main", sun, draw.Camera, .1f, [9f, 30f], [512, 512]);
        var maps = fitted.Cascades;
        maps[0] = maps[0] with { Layers = 2 };
        maps[1] = maps[1] with { Layers = 4 };
        var shadow = fitted.WithCascades(draw.Camera, maps).WithInstanceLayers([new(120, 2), new(121, 4)]);
        draw.DirectionalLight("sun", ToSun, Vector3.One, ForwardLightShadow.ProjectedDirectionalCascades(shadow), 2);
    }

    private static Matrix4x4 Place(float scale, float y, float x)
        => Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(x, y, 0);
}
