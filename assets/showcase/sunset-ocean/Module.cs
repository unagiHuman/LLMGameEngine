using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.SunsetOcean;

/// <summary>Game-side open ocean: GPU FFT geometry, filtered wind ripples and one shared sunset sky.</summary>
public sealed class SunsetOceanModule : IRenderLiveBackgroundModule, IRenderLiveDeltaModule,
    IRenderLiveParameters, IRenderLiveTargetProfile, IRenderLiveSourceInspection
{
    private readonly RenderSceneBuilder scene = new();
    private readonly string identity;
    private readonly OceanFftDefinition swell, wind, ripples;
    private readonly AtmosphereSky sky;
    private readonly Vector3 sun;
    private readonly Texture2DAsset cloudNoise = CreateCloudNoise();
    private OceanFftComposition? swellField;
    private OceanFftFieldComposition? windField, rippleField;
    private readonly string view = Environment.GetEnvironmentVariable("SUNSET_VIEW") ?? "Overview";
    private readonly bool travel = Environment.GetEnvironmentVariable("SUNSET_CAMERA") == "Travel";
    public string SceneId => "world";
    public RenderTargetProfile Profile => new("windows-sunset-ocean", 1, "windows", ["forward-v1", "fxaa-v1"]);

    public SunsetOceanModule(string identity)
    {
        this.identity = identity;
        if (view is not ("Overview" or "Close" or "Far")) throw new ArgumentException("SUNSET_VIEW");
        sun = Vector3.Normalize(new(-.14f, .075f, -1f));
        var atmosphere = new AtmosphereModel(new AtmosphereParameters
        {
            SunDirection = sun, ObserverAltitudeMetres = 2.6f, SolarIrradiance = new(6f),
            MieScatteringPerMetre = new(.55e-6f), MieAbsorptionPerMetre = new(.07e-6f),
            GroundAlbedo = new(.08f), MultipleScatteringScale = .5f
        }, new() { MultipleScattering = new() { AltitudeSamples = 8, SunZenithSamples = 16,
            DirectionSamples = 16, GroundHemisphereSamples = 8 } });
        sky = AtmosphereSky.Create(atmosphere, faceSize: 32);
        swell = OceanFftAuthoring.BuildForHeightRms(new()
        {
            Resolution = 128, Size = new(192), Origin = new(0, 0, -70),
            WindDirection = new(.8f, .6f), WindSpeed = 11, MaximumAmplitude = 2,
            MinimumWavelength = 5, MaximumWavelength = 32, ShortWaveDamping = .15f,
            ButterflyStagesPerPass = 3, Choppiness = 0, Seed = 733
        }, .32f);
        wind = OceanFftAuthoring.BuildForHeightRms(new()
        {
            Resolution = 128, Size = new(23), WindDirection = new(.4f, 1), WindSpeed = 7,
            MaximumAmplitude = .4f, MinimumWavelength = .55f, MaximumWavelength = 5,
            ShortWaveDamping = .045f, ButterflyStagesPerPass = 3, Seed = 137
        }, .05f);
        ripples = OceanFftAuthoring.BuildForHeightRms(new()
        {
            Resolution = 64, Size = new(4.7f), WindDirection = new(.7f, .65f), WindSpeed = 4,
            MaximumAmplitude = .08f, MinimumWavelength = .18f, MaximumWavelength = .9f,
            ShortWaveDamping = .015f, ButterflyStagesPerPass = 3, Seed = 911
        }, .0065f);
        scene.AddCamera("view", Camera(0));
        scene.AddMesh(swell.CreateGeometry("ocean"));
        scene.AddOpaqueMaterial("water", new(.012f, .07f, .09f, 1), roughness: .12f);
        scene.AddInstance("open-ocean", "ocean", "water", Matrix4x4.Identity, 1, castShadow: false);
    }

    private ForwardCamera Camera(float time)
    {
        float blend = travel ? .5f - .5f * MathF.Cos(time * MathF.Tau / 18) : view == "Far" ? 1 : 0;
        var eye = travel ? new Vector3(12 * MathF.Sin(time * MathF.Tau / 18), 1.5f + 8.5f * blend, -18 * blend)
            : new Vector3(0, view == "Close" ? 1.5f : view == "Far" ? 10f : 2.6f, 0);
        float pitch = travel ? -.24f + .14f * blend : view == "Close" ? -.28f : view == "Far" ? -.12f : -.09f;
        float yaw = -.14f + (travel ? .12f * MathF.Sin(time * MathF.Tau / 18) : 0);
        var direction = Vector3.Normalize(new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch)));
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, 16f / 9, .08f, 8000);
        projection.M22 *= -1;
        return ForwardCamera.Create(eye, eye + direction, sun * 100, Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, eye + direction, Vector3.UnitY) * projection,
            DirectionToLight = sun, LightColor = sky.Model.DirectSunIrradiance, LightIntensity = 1,
            Ambient = 0, Exposure = 1.1f
        };
    }

    public RenderSceneFrame Frame(float elapsed)
    {
        scene.SetCamera("view", Camera(elapsed));
        const string state = "render-only/sunset-ocean/v1";
        return scene.BuildFrame(new("sunset-ocean", identity, state, Hash(state), Hash("sunset-ocean-assets-v1"), 0, 1, 1),
            "view", shadowEnabled: false);
    }

    public RenderColor Compose(RenderAuthoringComposer c)
    {
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        c.Resources.StorageBudget(ColorPipelineBuilder.MaximumStorageBufferBudget);
        swellField = swell.Compose(c, "sunset-swell", "ocean");
        windField = wind.ComposeFields(c, "sunset-wind");
        rippleField = ripples.ComposeFields(c, "sunset-ripples");
        var raster = c.Forward("ocean-raster", "world", "view");
        var b = new RenderShaderBuilder(); var g = b.Graph;
        g.OutlineComputeValidation(); g.ReuseComputeConstantProofs();
        var uv = g.Input<ShaderFloat2>("uv");
        var eye = RenderViewShader.Eye(g);
        var near = RenderViewShader.Reconstruct(g, uv, g.Constant(0f));
        var ray = RenderViewShader.IncidentDirection(g, near.WorldPosition);
        var depth = g.SampleDepth(b.Depth("oceanDepth", raster.Depth), uv);
        var hit = RenderViewShader.Reconstruct(g, uv, depth);
        var cube = b.Cube("sunsetSky", sky.Radiance);
        var cloudTexture = b.Texture("cloudNoise", cloudNoise);
        var swellMap = b.Buffer("swellSpatial", swellField.SpatialBuffer, TextureFilter.Linear, TextureAddress.Repeat);
        var windMap = b.Buffer("windSpatial", windField.SpatialBuffer, TextureFilter.Linear, TextureAddress.Repeat);
        var rippleMap = b.Buffer("rippleSpatial", rippleField.SpatialBuffer, TextureFilter.Linear, TextureAddress.Repeat);
        var sunExpr = g.Constant(sun, ShaderSemantic.WorldDirection);
        var solar = g.Constant(sky.Model.DirectSunIrradiance, ShaderSemantic.LinearColor);
        ShaderExpr<ShaderFloat3> Sky(ShaderExpr<ShaderFloat3> direction)
        {
            var radiance = g.Rgb(g.SampleCube(cube, direction, g.Constant(0f)));
            // Fixed world cloud-plane coordinates and owned fBm texture, shared with the reflection.
            var cloudUv = Call<ShaderFloat2>(g, "oceanCloudUv", ShaderValueType.Float2, ShaderSemantic.None,
                [new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
                "r.xz/max(r.y,0.03)*float2(0.12,0.19)+float2(0.31,0.17)", ShaderValue.From(direction));
            var noise = g.Sample(cloudTexture, cloudUv, g.Constant(0f));
            var cloud = Call<ShaderFloat>(g, "oceanCloud", ShaderValueType.Float, ShaderSemantic.None,
                [new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("v", ShaderValueType.Float4)],
                "smoothstep(0.52,0.71,v.x)*smoothstep(0.03,0.14,r.y)*(1.0-smoothstep(0.45,0.8,r.y))*0.35",
                ShaderValue.From(direction), ShaderValue.From(noise));
            radiance = Call<ShaderFloat3>(g, "oceanSkyGrade", ShaderValueType.Float3, ShaderSemantic.LinearColor,
                [new("c", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
                "c*lerp(float3(1.0,1.0,1.0),float3(0.67,0.90,1.28),smoothstep(0.03,0.6,r.y))",
                ShaderValue.From(radiance), ShaderValue.From(direction));
            return g.Lerp(radiance, g.Add(g.Scale(radiance, g.Constant(1.3f)), g.Scale(solar, g.Constant(.045f))), cloud);
        }
        var disc = AtmosphereSkyAuthoring.SolarDisc(g, ray, sky.Model,
            new() { ApparentAngularDiameterDegrees = .8f, PixelEdgeFiltering = true },
            g.Constant(1.1547f / 1080));
        var halo = Call<ShaderFloat>(g, "oceanSunHalo", ShaderValueType.Float, ShaderSemantic.None,
            [new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("s", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "0.38*exp((dot(r,s)-1.0)/0.0012)", ShaderValue.From(ray), ShaderValue.From(sunExpr));
        var background = g.Compose(g.Add(g.Add(Sky(ray), disc), g.Scale(solar, halo)), g.Constant(1f));
        var enabled = Call<ShaderBool>(g, "oceanVisible", ShaderValueType.Bool, ShaderSemantic.None,
            [new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("d", ShaderValueType.Float)],
            "r.y<0.0||d<1.0", ShaderValue.From(ray), ShaderValue.From(depth));
        var output = g.When(enabled, background, () =>
        {
            var plane = Call<ShaderFloat3>(g, "oceanPlane", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
                [new("e", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
                "e+r*min(e.y/max(-r.y,0.00001),8000.0)", ShaderValue.From(eye), ShaderValue.From(ray));
            var p = g.Select(g.Less(depth, g.Constant(1f)), hit.WorldPosition, plane);
            var distance = Call<ShaderFloat>(g, "oceanDistance", ShaderValueType.Float, ShaderSemantic.None,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("e", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
                "length(p-e)", ShaderValue.From(p), ShaderValue.From(eye));
            ShaderExpr<ShaderFloat4> Sample(ShaderSampled2D map, Vector2 size, Vector2 origin, int resolution)
            {
                var at = Call<ShaderFloat2>(g, "oceanUv", ShaderValueType.Float2, ShaderSemantic.None,
                    [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("s", ShaderValueType.Float2), new("o", ShaderValueType.Float2), new("n", ShaderValueType.Float)],
                    "(p.xz-o)/s+0.5+0.5/n", ShaderValue.From(p), ShaderValue.From(g.Constant(size)),
                    ShaderValue.From(g.Constant(origin)), ShaderValue.From(g.Constant((float)resolution)));
                return g.Sample(map, at, g.Constant(0f));
            }
            var large = Sample(swellMap, swell.Settings.Size, new(0, -70), 128);
            var small = Sample(windMap, wind.Settings.Size, Vector2.Zero, 128);
            var fine = Sample(rippleMap, ripples.Settings.Size, Vector2.Zero, 64);
            var normal = Call<ShaderFloat3>(g, "oceanNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
                [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4), new("f", ShaderValueType.Float4), new("d", ShaderValueType.Float)],
                "normalize(float3(-(a.z+b.z*(1.0-smoothstep(45.0,240.0,d))+f.z*(1.0-smoothstep(3.0,38.0,d))),1.0,-(a.w+b.w*(1.0-smoothstep(45.0,240.0,d))+f.w*(1.0-smoothstep(3.0,38.0,d)))))",
                ShaderValue.From(large), ShaderValue.From(small), ShaderValue.From(fine), ShaderValue.From(distance));
            var reflected = Call<ShaderFloat3>(g, "oceanReflect", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
                [new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
                "normalize(float3((r-2.0*dot(r,n)*n).x,max((r-2.0*dot(r,n)*n).y,0.015),(r-2.0*dot(r,n)*n).z))", ShaderValue.From(ray), ShaderValue.From(normal));
            var fresnel = Call<ShaderFloat>(g, "oceanFresnel", ShaderValueType.Float, ShaderSemantic.None,
                [new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
                "0.02037+0.97963*pow(1.0-saturate(dot(-r,n)),5.0)", ShaderValue.From(ray), ShaderValue.From(normal));
            var rough = Call<ShaderFloat>(g, "oceanRoughness", ShaderValueType.Float, ShaderSemantic.None,
                [new("d", ShaderValueType.Float)],
                "sqrt(0.0018+0.005*smoothstep(4.0,65.0,d)+0.012*smoothstep(45.0,240.0,d))", ShaderValue.From(distance));
            // GGX alpha, Smith visibility and water Fresnel; omitted high-frequency slope variance broadens the lobe.
            var glint = Call<ShaderFloat>(g, "oceanSolar", ShaderValueType.Float, ShaderSemantic.None,
                [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                    new("s", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("a", ShaderValueType.Float)],
                "max(dot(n,s),0.0)*a*a/max(12.5663706*max(dot(n,-r),0.03)*max(dot(n,s),0.03)*pow(pow(saturate(dot(n,normalize(s-r))),2.0)*(a*a-1.0)+1.0,2.0),0.0000001)*(2.0*max(dot(n,-r),0.0)/max(dot(n,-r)+sqrt(a*a+(1.0-a*a)*pow(dot(n,-r),2.0)),0.001))*(2.0*max(dot(n,s),0.0)/max(dot(n,s)+sqrt(a*a+(1.0-a*a)*pow(dot(n,s),2.0)),0.001))*(0.02037+0.97963*pow(1.0-saturate(dot(-r,normalize(s-r))),5.0))",
                ShaderValue.From(normal), ShaderValue.From(ray), ShaderValue.From(sunExpr), ShaderValue.From(rough));
            // Bounded appearance for deep-water scattering. This is not a volumetric water solve.
            var body = Call<ShaderFloat3>(g, "oceanBody", ShaderValueType.Float3, ShaderSemantic.LinearColor,
                [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                    new("s", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
                "float3(0.013,0.058,0.064)*(0.55+0.45*smoothstep(-0.35,0.45,a.x+b.x)+0.6*smoothstep(-0.12,0.25,dot(n,s)))",
                ShaderValue.From(large), ShaderValue.From(small), ShaderValue.From(normal), ShaderValue.From(sunExpr));
            var water = g.Add(g.Lerp(body, Sky(reflected), fresnel), g.Scale(solar, glint));
            // Sparse whitecaps on high crests; the same evolving FFT controls their broad support.
            var foam = Call<ShaderFloat>(g, "oceanFoam", ShaderValueType.Float, ShaderSemantic.None,
                [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4), new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("d", ShaderValueType.Float)],
                "smoothstep(0.36,0.63,a.x)*smoothstep(0.025,0.065,b.x)*(0.55+0.45*sin(p.x*32.0+p.z*27.0))*(1.0-smoothstep(80.0,350.0,d))*0.35",
                ShaderValue.From(large), ShaderValue.From(small), ShaderValue.From(p), ShaderValue.From(distance));
            water = g.Lerp(water, g.Constant(new Vector3(.34f, .32f, .27f), ShaderSemantic.LinearColor), foam);
            var haze = Call<ShaderFloat>(g, "oceanHaze", ShaderValueType.Float, ShaderSemantic.None,
                [new("d", ShaderValueType.Float)], "1.0-exp(-d*0.00035)", ShaderValue.From(distance));
            var horizon = Call<ShaderFloat3>(g, "oceanHorizon", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
                [new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
                "normalize(float3(r.x,0.015,r.z))", ShaderValue.From(ray));
            return g.Compose(g.Lerp(water, Sky(horizon), haze), g.Constant(1f));
        });
        var surface = b.Build("sunsetOceanSurface", output);
        var hdr = c.Color("ocean-surface", raster.Color, surface);
        return LensPsfAuthoring.Build(c, "ocean-lens", hdr, LensPsfKernel.FromPupil(LensPsfQuality.Low),
            new() { Threshold = new(.8f), ScatteredFraction = .12f });
    }

    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {
        if (swellField is null || windField is null || rippleField is null) yield break;
        yield return new("user-" + swellField.TimePassId, swellField.WithTime(elapsed));
        yield return new("user-" + windField.TimePassId, windField.WithTime(elapsed));
        yield return new("user-" + rippleField.TimePassId, rippleField.WithTime(elapsed));
    }

    public RenderLiveSourceInspection InspectSource() => new("SunsetOcean/" + view,
        new Dictionary<string, double> { ["swellHeightRmsMetres"] = swell.MeasureSpectrum().EnsembleHeightRms,
            ["windHeightRmsMetres"] = wind.MeasureSpectrum().EnsembleHeightRms, ["rippleHeightRmsMetres"] = ripples.MeasureSpectrum().EnsembleHeightRms,
            ["sunElevationDegrees"] = Math.Asin(sun.Y) * 180 / Math.PI,
            ["swellPeriodMetres"] = 192, ["windPeriodMetres"] = 23 },
        new Dictionary<string, string> { ["camera"] = travel ? "Travel/18-second closed path; 1.5m to 10m rise, 18m forward and return, 12m lateral arc" : view,
            ["surface"] = "GPU FFT mesh within 192m, same FFT slopes on infinite mean-plane background; fine wind waves are optical normal detail",
            ["sky"] = "one physical AtmosphereSky for visible and reflected sky; fixed procedural high thin cloud approximation",
            ["limits"] = "no underwater view, no conserved foam transport, no sea-state or 60FPS certification" });

    private static ShaderExpr<T> Call<T>(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression, params ShaderValue[] arguments) where T : struct
    {
        g.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
            { Source = new("assets/showcase/sunset-ocean/Module.cs", Symbol: name) });
        return g.Call<T>(name, null, arguments);
    }
    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static Texture2DAsset CreateCloudNoise()
    {
        const int n = 256;
        var rgba = new byte[n*n*4];
        float Knot(int x, int y, int period)
        {
            uint h = unchecked((uint)((x%period+period)%period)*374761393u+(uint)((y%period+period)%period)*668265263u+731u);
            h = (h ^ (h >> 13))*1274126177u;
            return (h ^ (h >> 16)) / (float)uint.MaxValue;
        }
        float Noise(float x, float y, int period)
        {
            int ix=(int)MathF.Floor(x), iy=(int)MathF.Floor(y);
            float fx=x-ix, fy=y-iy; fx=fx*fx*(3-2*fx); fy=fy*fy*(3-2*fy);
            return float.Lerp(float.Lerp(Knot(ix,iy,period),Knot(ix+1,iy,period),fx),
                float.Lerp(Knot(ix,iy+1,period),Knot(ix+1,iy+1,period),fx),fy);
        }
        for(int y=0;y<n;y++) for(int x=0;x<n;x++)
        {
            float value=0, weight=0, amplitude=1;
            for(int octave=0;octave<5;octave++)
            {
                int period=4<<octave;
                value+=amplitude*Noise(x*period/(float)n,y*period/(float)n,period);
                weight+=amplitude; amplitude*=.5f;
            }
            byte v=(byte)Math.Clamp((int)(255*value/weight),0,255); int at=(y*n+x)*4;
            rgba[at]=rgba[at+1]=rgba[at+2]=v; rgba[at+3]=255;
        }
        return new(n,n,rgba,TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Repeat,generateMips:true);
    }
}
