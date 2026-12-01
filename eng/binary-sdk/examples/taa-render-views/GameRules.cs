using System.Numerics;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules
{
    public sealed class StateData { public long Tick { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
    public void Step(in Input input) => State.Tick++;
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) { }

    private static readonly RetainedForwardMesh Block = new(ForwardGeometry.Cube("block"));

    public void Describe(SceneDraw draw)
    {
        draw.Camera = ForwardCamera.Create(new(3, 3, 6), new(0, .45f, 0), new(3, 6, 3), Vector3.Zero);
        draw.ShadowsEnabled = false;
        draw.Builder.AddRetainedMesh(Block)
            .AddOpaqueMaterial("floor", new(.8f, .8f, .8f, 1))
            .AddOpaqueMaterial("orange", new(.9f, .22f, .04f, 1))
            .AddOpaqueMaterial("blue", new(.05f, .35f, .95f, 1))
            .AddInstance("floor", "block", "floor", Matrix4x4.CreateScale(6, .04f, 5) *
                Matrix4x4.CreateTranslation(0, -.02f, 0), 1, false)
            .AddInstance("orange", "block", "orange", Matrix4x4.CreateTranslation(-.8f, .5f, 0), 2, false)
            .AddInstance("blue", "block", "blue", Matrix4x4.CreateTranslation(.8f, .5f, -.6f), 3, false);
        var reflection = RenderPlanarReflector.View("reflection", new(1, Vector3.Zero, Vector3.UnitY, .001f),
            RenderViewExtent.Fixed(480, 270)) with { Layers = 2 };
        draw.Views = new RenderViews([reflection], [new("floor", null, reflection.Id)], [new(2, 3), new(3, 2)])
            .WithMainLayers(1);
        float seconds = State.Tick / 64f;
        draw.SetMaterialShaderValue("orange", "uTime", seconds);
        draw.SetPostShaderValue("uTimePost", seconds);
    }
}
