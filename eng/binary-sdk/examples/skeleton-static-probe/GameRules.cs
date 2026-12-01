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

    private static readonly StaticDiffuseProbeCaptureOptions Probe = new("canopy", new(0, .65f, 0), 5f, 24,
        StaticDiffuseProbeSource.DirectAndEmissionOnly)
    { DiffuseSize = 8, Samples = 96, BackgroundRadiance = new(.14f, .21f, .32f) };

    public void Describe(SceneDraw draw)
    {
        SetCamera(draw, new(3.5f, 2f, 4.2f), new(8, 5, 9), new(0, .6f, 0), Vector3.Normalize(new(-3, 7, 1)));
        Grove(draw);
        draw.Sphere("moss", new(0, .68f, 0), .66f, new(.38f, .39f, .24f, 1));
        draw.DiffuseProbe(Probe, "moss", "canopyReceiver", "canopyCube", Grove);
        draw.SetMaterialShaderValue("canopyReceiver", "probeIntensity", draw.CaptureView == "without" ? 0f : 1.7f);
    }

    private static void Grove(SceneDraw draw)
    {
        draw.Camera = draw.Camera with { Ambient = 0, LightColor = new(1f, .88f, .66f), LightIntensity = 2.3f };
        draw.Plane("forestFloor", 25, 25, color: new(.13f, .10f, .055f, 1));
        draw.Cylinder("trunk", new(-1.4f, 1.3f, -.55f), .25f, .34f, 2.8f, new(.27f, .12f, .043f, 1), castShadow: false);
        draw.Sphere("canopy1", new(-.7f, 2.4f, -.5f), 1.2f, new(.077f, .30f, .071f, 1));
        draw.Sphere("canopy2", new(1.25f, 2.85f, -.8f), 1.3f, new(.11f, .36f, .068f, 1));
        draw.Box("warmBank", new(-2.2f, .65f, -.4f), new(.9f, 1.3f, 2.1f), new(.57f, .17f, .047f, 1));
    }
}
