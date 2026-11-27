using System.Numerics;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules
{
    private readonly RetainedForwardMesh floor = new(ForwardGeometry.Quad("floor"));

    public sealed class StateData { }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public void Step(in Input input) { }
    public void Describe(SceneDraw draw)
    {
        draw.Builder.AddRetainedMesh(floor)
            .AddOpaqueMaterial("sand", new(.6f, .42f, .22f, 1))
            .AddInstance("floor", "floor", "sand", Matrix4x4.Identity, 1);
    }
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) { }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
}
