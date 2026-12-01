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

    private static readonly Vector3 Sun = Vector3.Normalize(new(-.08f, .24f, -.97f));
    private static readonly AtmosphereModel Atmosphere = new(new() { SunDirection = Sun, ObserverAltitudeMetres = 25 });
    public void Describe(SceneDraw draw)
    {
        SetCamera(draw, new(2, 2, 7), new(7, 5, 20), new(0, 6, -70), Sun, Atmosphere.DirectSunIrradiance);
        draw.Camera = draw.Camera with { LightIntensity = 1f };
        draw.Plane("heath", 220, 1250, new(0, -.2f, -575), new(.16f, .22f, .10f, 1));
        for (int i = 0; i < 7; i++)
        {
            float z = -18 - i * i * 20;
            draw.Cone("ridge" + i, new((i % 2 - .5f) * (20 + i * 8), 1 + i * 2, z), 9 + i * 4, 7 + i * 4,
                new(.26f, .29f, .21f, 1));
        }
        draw.Sphere("nearRock", new(.2f, .55f, 1.5f), .65f, new(.31f, .24f, .15f, 1));
        draw.SetShaderValue("weather-cloud", "cloudOffset", new Vector3(State.Tick * .013f, 0, 0));
    }
}
