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

    // Match the atmosphere source in PostModule. The Forward light artist scale is for the terrain.
    private static readonly Vector3 Sun = Vector3.Normalize(new(-.56f, .62f, -.55f));
    private static readonly AtmosphereModel Atmosphere = new(new()
    {
        SunDirection = Sun, ObserverAltitudeMetres = 25, SolarIrradiance = new(14f), GroundAlbedo = new(.24f)
    });

    public void Describe(SceneDraw draw)
    {
        Vector3 eye = draw.CaptureView == "near" ? new(2, 2, 7) : new(7, 5, 20);
        Vector3 target = new(0, 13, -70);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, draw.Aspect, .08f, 7000f);
        projection.M22 = -projection.M22;
        draw.Camera = ForwardCamera.Create(eye, target, Sun * 8, Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection,
            LightColor = Atmosphere.DirectSunIrradiance, LightIntensity = .15f, Ambient = .24f
        };
        draw.Plane("heath", 3400, 3400, new(0, -.2f, -1550), new(.16f, .22f, .10f, 1));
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
