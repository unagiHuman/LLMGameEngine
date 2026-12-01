using System.Numerics;
using Engine.Gameplay.Scene;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

public sealed class GameRules
{
    public sealed class StateData { public int Tick { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public void Step(in Input input) => State.Tick++;
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) => fields.Add("sceneTick", State.Tick);
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();

    private static ForwardMaterial Material(string id, Vector4 color) =>
        new(id, color, 0, .85f, [255, 255, 255, 255], new string('0', 64), nameof(GameRules));

    private static void SetCamera(SceneDraw draw, Vector3 near, Vector3 far, Vector3 target, Vector3 sun,
        Vector3? sunlight = null)
    {
        Vector3 eye = draw.CaptureView == "near" ? near : far;
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, draw.Aspect, .08f, 7000f);
        projection.M22 = -projection.M22;
        draw.Camera = ForwardCamera.Create(eye, target, sun * 8, Vector3.Zero) with {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection,
            LightColor = sunlight ?? new(1f, .91f, .78f), LightIntensity = 2.3f, Ambient = .19f
        };
    }

    private static readonly ForwardMesh Sparks = GpuParticleEmitterAuthoring.CreateMesh("rapidsSpray",
        new() { Capacity = 64, Rate = 52, LifetimeSeconds = 1.2f, Radius = .045f, Origin = new(0, .48f, 0) });

    public void Describe(SceneDraw draw)
    {
        SetCamera(draw, new(2, 1.4f, 2.9f), new(5, 4, 7), new(0, .6f, 0), Vector3.Normalize(new(-4, 7, 3)));
        draw.Plane("slate", 16, 16, color: new(.036f, .047f, .060f, 1));
        draw.Sphere("stone", new(0, .2f, 0), .55f, new(.13f, .14f, .16f, 1));
        draw.Mesh("spray", Sparks, Material("sparks", new(.87f, .31f, .06f, 1)), Matrix4x4.Identity, false);
        draw.SetShaderValue("spray-input", "emitterTime", (.5f + State.Tick / 64f) % 7200f);
    }
}
