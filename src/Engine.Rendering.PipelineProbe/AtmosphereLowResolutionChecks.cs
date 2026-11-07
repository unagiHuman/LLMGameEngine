using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static void AtmosphereLowResolutionCpuChecks()
    {
        var p = new AtmosphereParameters { ObserverAltitudeMetres = 5_000f, SunDirection = Vector3.Normalize(new(1f, .3f, 0f)) };
        var model = new AtmosphereModel(p, new() { ViewSamples = 16, SunSamples = 8 });
        var frame = AtmosphereSkyViewShader.ReferenceFrame(model, new(0f, 250f, 0f), Vector3.Zero);
        Check("atmosphere-low-actual-eye-height", frame.AltitudeMetres == 5_250f && frame.Up == Vector3.UnitY,
            "Sky uses actual Eye altitude relative to the authored observer, independently of the reference anchor.");
        var lateral = AtmosphereSkyViewShader.ReferenceFrame(model, new(2_000f, 0f, 0f), Vector3.Zero);
        double expectedRadius = Math.Sqrt(Math.Pow((double)p.PlanetRadiusMetres + p.ObserverAltitudeMetres, 2d) + 4_000_000d);
        Check("atmosphere-low-spherical-reference", Math.Abs(lateral.AltitudeMetres - (expectedRadius - p.PlanetRadiusMetres)) < .001
            && lateral.Up.X > 0f && MathF.Abs(Vector3.Dot(lateral.Up, lateral.SunTangent)) < 1e-6f,
            "Lateral Eye displacement changes radial altitude and the sun-plane basis through spherical geometry.");
        bool finite = true, classes = true;
        for (int y = 0; y < 32; y++) for (int x = 0; x < 16; x++)
        {
            var d = AtmosphereSkyViewShader.ReferenceDirection(frame, x, y, 16, 32);
            finite &= float.IsFinite(d.X) && float.IsFinite(d.Y) && float.IsFinite(d.Z) && MathF.Abs(d.LengthSquared() - 1f) < 1e-6f;
            double b = (p.PlanetRadiusMetres + (double)frame.AltitudeMetres) * Vector3.Dot(d, frame.Up);
            double c = frame.AltitudeMetres * (2d * p.PlanetRadiusMetres + frame.AltitudeMetres);
            bool intersectsGround = b < 0d && b * b >= c;
            classes &= intersectsGround == (y >= 16);
        }
        Check("atmosphere-low-horizon-banks", finite && classes,
            "Independent ray/sphere discriminants classify every finite unit texel in its own sky or ground bank, including both tangent limits.");
        Check("atmosphere-low-zenith-nadir", Vector3.Distance(AtmosphereSkyViewShader.ReferenceDirection(frame, 7, 0, 16, 32), frame.Up) < 1e-6f
            && Vector3.Distance(AtmosphereSkyViewShader.ReferenceDirection(frame, 7, 31, 16, 32), -frame.Up) < 1e-6f,
            "The grid retains exact zenith/nadir endpoints and covers the full spherical view without the analytic solar disk.");
        foreach (var sun in new[] { Vector3.UnitY, -Vector3.UnitY })
        {
            var pole = AtmosphereSkyViewShader.ReferenceFrame(new AtmosphereModel(p with { SunDirection = sun }), Vector3.Zero, Vector3.Zero);
            Check("atmosphere-low-solar-pole-" + sun.Y, float.IsFinite(pole.SunTangent.X) && MathF.Abs(pole.SunTangent.LengthSquared() - 1f) < 1e-6f
                && MathF.Abs(Vector3.Dot(pole.Up, pole.SunTangent)) < 1e-6f,
                "A sun exactly at the radial pole has a deterministic finite tangent basis.");
        }

        // This graph uses the same public helpers as the authoring recipe. No cooker, compiler process or GPU is invoked.
        var vacuum = new AtmosphereModel(p with { GroundAlbedo = new(.2f), RayleighScatteringPerMetre = Vector3.Zero,
            MieScatteringPerMetre = Vector3.Zero, MieAbsorptionPerMetre = Vector3.Zero, OzoneAbsorptionPerMetre = Vector3.Zero },
            new() { ViewSamples = 16, SunSamples = 8, MultipleScattering = new() { AltitudeSamples = 4, SunZenithSamples = 8,
                DirectionSamples = 16, GroundHemisphereSamples = 8 } });
        var table = AtmosphereTransportTable.Create(vacuum);
        foreach (int steps in new[] { 8, 16, 32 })
        {
            var g = new ShaderGraphBuilder(); var uv = g.Input<ShaderFloat2>("uv");
            var shaderFrame = LowCheckFrame(g, vacuum);
            var eye = RenderViewShader.Eye(g); var mapping = AtmosphereSkyViewShader.Frame(g, eye, vacuum, shaderFrame);
            var d = AtmosphereSkyViewShader.Direction(g, uv, mapping, 16, 32);
            var lut = g.StorageBuffer("transmittance"); var data = g.TextureCube("transport");
            var transport = AtmosphereGpuShader.Integrate(g, new(eye, d, g.Constant(0f)), g.Constant(true), vacuum, shaderFrame,
                point => new(g.Multiply(AtmosphereLookupShader.Transmittance(g, lut, point.AltitudeMetres, point.SunZenithCosine, vacuum), shaderFrame.SolarIrradiance),
                    table.IsotropicRadiance(g, data, point.AltitudeMetres, point.SunZenithCosine)),
                point => table.GroundRadiance(g, data, point.SunZenithCosine), steps);
            var program = g.Build("lowSkyBudget", AtmosphereSkyViewShader.Record(g, transport.ScatteringRadiance, uv));
            var generated = ComputeShaderAuthoring.Generate(program);
            Check("atmosphere-low-sky-native-budget-" + steps, generated.Success && program.NativeFunctions.Length <= 32
                && program.Nodes.Length <= 4096 && program.NativeFunctions.All(n => n.Expression.Length <= 4096 && n.Expression.Count(c => c == '(') <= 64),
                "Sky with both transport readers: Native=" + program.NativeFunctions.Length + "; Nodes=" + program.Nodes.Length
                + "; generator=" + generated.Diagnostics.FirstOrDefault()?.Code + "; no capacity increase or disk energy in the cached record.");
        }
        {
            var g = new ShaderGraphBuilder(); var uv = g.Input<ShaderFloat2>("uv");
            var shaderFrame = LowCheckFrame(g, model); var eye = RenderViewShader.Eye(g);
            var mapping = AtmosphereSkyViewShader.Frame(g, eye, model, shaderFrame);
            var d = RenderViewShader.IncidentDirection(g, RenderViewShader.Reconstruct(g, uv, g.Constant(0f)).WorldPosition);
            var sky = AtmosphereSkyViewShader.Sample(g, g.StorageBuffer("sky"), d, mapping, 16, 32);
            var depth = g.SampleDepth(g.Depth2D("depth"), uv);
            var low = VolumeTransportShader.Upsample(g, g.StorageBuffer("scattering"), g.StorageBuffer("transmission"), uv, depth, new());
            var solar = AtmosphereGpuShader.SolarTransmittance(g, g.StorageBuffer("lookup"), eye, model, new(), shaderFrame);
            var disk = AtmosphereGpuShader.SolarDisc(g, d, shaderFrame,
                g.Multiply(solar, shaderFrame.SolarIrradiance), model.Parameters.SolarAngularRadiusRadians);
            var color = AtmosphereShader.Composite(g, g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), low.Transport);
            var program = g.Build("lowCompositeBudget", g.Select(g.Less(depth, g.Constant(1f)), color,
                g.Compose(g.Add(g.Multiply(sky.Radiance, shaderFrame.SolarIrradiance), disk), g.Constant(1f))));
            var generated = ColorShaderAuthoring.Generate(program);
            Check("atmosphere-low-full-composite-budget", generated.Success && program.Resources.Length == 5 && program.NativeFunctions.Length <= 32,
                "Five explicit reads reconstruct RGB S/T and horizon-safe Sky, with an analytic full-resolution disk: Native="
                + program.NativeFunctions.Length + "; Nodes=" + program.Nodes.Length + "; generator=" + generated.Diagnostics.FirstOrDefault()?.Code);
        }
        Reject("atmosphere-low-odd-height", () => AtmosphereSkyViewShader.ValidateExtent(16, 31));
        Reject("atmosphere-low-extent-budget", () => AtmosphereSkyViewShader.ValidateExtent(513, 32));
        Reject("atmosphere-low-invalid-eye", () => AtmosphereSkyViewShader.ReferenceFrame(model, new(float.NaN), Vector3.Zero));
        Reject("atmosphere-low-eye-above-atmosphere", () => AtmosphereSkyViewShader.ReferenceFrame(model, new(0f, 100_000f, 0f), Vector3.Zero));
        Reject("atmosphere-low-eye-inside-planet", () => AtmosphereSkyViewShader.ReferenceFrame(model, new(0f, -6_000f, 0f), Vector3.Zero));
        Reject("atmosphere-low-direction", () => AtmosphereSkyViewShader.ReferenceCoordinate(frame, Vector3.Zero, 16, 32));
        Reject("atmosphere-low-resolution", () => (new VolumeTransportResolutionOptions { DownsampleLevel = 4 }).Validate());
        Reject("atmosphere-low-depth-policy", () => (new VolumeTransportResolutionOptions { RelativeDepthTolerance = float.NaN }).Validate());
        Reject("volume-low-unmatched-policy", () => (new VolumeTransportResolutionOptions { Unmatched = (VolumeTransportUnmatchedPolicy)2 }).Validate());
    }

    private static ShaderAtmosphereGpuFrame LowCheckFrame(ShaderGraphBuilder g, AtmosphereModel model)
    {
        var sun = AtmosphereGpuShader.DirectionToSun(g, g.Uniform<ShaderFloat3>("sun"));
        g.RegisterNative(new("lowReferencePosition", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("value", ShaderValueType.Float3)], "value", [ShaderStage.Compute], ["float32"]));
        var reference = g.Call<ShaderFloat3>("lowReferencePosition", null, ShaderValue.From(g.Uniform<ShaderFloat3>("reference")));
        return new(sun, g.Constant(Vector3.One, ShaderSemantic.LinearColor), g.Uniform<ShaderFloat>("height"), reference);
    }
}
