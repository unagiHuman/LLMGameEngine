using Engine.Rendering;
using Engine.Rendering.Vulkan;
using System.Numerics;
using System;
using Engine.Gameplay;

namespace SdkExamples;

/// <summary>Public-API composition pieces, not a standalone beach or a complete scene.</summary>
public static class CoastalWaterParts
{
    // A local swash patch around the Shore and Wet Sand views, not the whole coast.
    public const int CoastResolution = 256;
    public static readonly Vector3 CoastOrigin = new(-24, 0, -20);
    public static readonly Vector2 CoastSize = new(32, 38);
    public const float WetRed = .49f, WetGreen = .47f, WetBlue = .43f, WetRoughness = .25f, SandSlope = .16f;
    public const float MaximumRunupHeight = .35f, WetSkyReflection = .035f;
    public const float FoamBirthShallow = .03f, FoamBirthDeep = .25f;
    private static readonly FoamDetailTexture FoamDetail = CoastalFoamDetail.Create(256, 0x51f15e5d);
    private static readonly WaterFoamDetailOptions DetailOptions = new() {
        PatchWorldSize = 5f, BubbleWorldSize = .12f, StretchPerSpeed = 0f,
        MaximumStretch = 1f, BreakupStrength = 1f, BubbleStrength = 0f, CoverageErosion = .75f };
    private static readonly WaterFoamDetailOptions DetailOptionsCross = DetailOptions with { PatchWorldSize = 8f };
    public static OceanFftDefinition CreateOcean() => OceanFftAuthoring.BuildForHeightRms(new OceanFftSettings
        { Resolution = 128, Size = new(512, 640), Origin = new(0, 0, -180),
          WindDirection = new(.45f, 1f), DirectionalSpread = .7f, WindSpeed = 8f, MaximumWavelength = 90f }, .15f);

    public static OceanGridDefinition WaterGrid(OceanFftDefinition ocean) => new(181, 181, ocean.Grid.Size, ocean.Grid.Origin);

    // The water mesh has an identity instance transform, so its numerical positions already are world coordinates.
    public static RenderColor Compose(RenderAuthoringComposer composer, OceanFftDefinition ocean,
        Action<OceanFftTemporalFieldComposition, WaterCoastComposition, WaterSurfaceComposition, RenderShaderParameter<ShaderFloat>>? capture = null)
    {
        composer.Resources.UseDeviceBudget(new RenderBudgetPolicy(nativeBytes: 1024L * 1024 * 1024, inputBytes: 32L * 1024 * 1024));
        composer.Resources.StorageBudget(256L * 1024 * 1024);
        composer.SetToneMap(ToneMapOperator.Reinhard, 1f);
        var bounds = new RenderGeometryBounds(ocean.Bounds.Minimum - new Vector3(0, 12, 0), ocean.Bounds.Maximum + new Vector3(0, 12, 0));
        var filmOptions=new WaterFilmOptions{DrySeparation=.08f,CoverageThickness=.08f};
        var runup = new CoastalRunupOptions { SourceMaximumHeightDisplacement = MathF.Max(1, ocean.HeightBound), MaximumRunupHeight = MaximumRunupHeight };
        var coast = CoastalWaterPreset.BuildGeometry(composer, ocean, WaterGrid(ocean), "ocean", "water-mesh", "coastal-geometry", bounds,
            (shader, position) => shader.Graph.DeclareWorldPosition(position), (shader, world) => TerrainExpression(shader.Graph, world),
            runup,filmOptions,
            (shader,uv)=>CoastalWaterPreset.WarpGrid(shader,uv,new(.2f,.3f),new(.8f,.85f),new(.3046875f,.71875f),new(.6171875f,.84375f)));
        var waves = coast.Waves;
        // This example has zero choppiness, so FFT parameter XZ equals world XZ.
        var contacts = new Dictionary<RenderShaderBuilder, ShaderCoastalRunupSample>();
        ShaderCoastalRunupSample Contact(RenderShaderBuilder shader, ShaderExpr<ShaderFloat3> world)
        {
            if (contacts.TryGetValue(shader, out var value)) return value;
            var g = shader.Graph;
            g.OutlineComputeValidation();
            g.ReuseComputeConstantProofs();
            var xz = g.Vector2(g.Dot(world, g.Constant(Vector3.UnitX)), g.Dot(world, g.Constant(Vector3.UnitZ)));
            var center = g.Constant(new Vector2(ocean.Settings.Origin.X, ocean.Settings.Origin.Z));
            var uv = g.Add(g.Divide(g.Subtract(xz, center), g.Constant(ocean.Settings.Size)), g.Constant(new Vector2(.5f)));
            value = coast.SampleContact(shader, uv, world);
            contacts.Add(shader, value); return value;
        }
        var options = new WaterCoastOptions { ExportFlowField = true, WettingRate = 5, DryingRate = .04f,
            Foam = new() { Resolution = CoastResolution, Origin = CoastOrigin, Size = CoastSize,
                Boundary = WaterFoamBoundary.Clear, MaximumFlowSpeed = runup.MaximumFlowSpeed,
                ProductionRate = 1.2f, DecayRate = .5f } };
        var shore = WaterFoamAuthoring.BuildCoast(composer, "shore",
            (b, uv, world) => {
                var g = b.Graph; var contact = Contact(b, world);
                var shallow = g.Subtract(g.Constant(1f), g.Smoothstep(g.Constant(FoamBirthShallow), g.Constant(FoamBirthDeep), contact.Thickness));
                return g.Saturate(g.Multiply(g.Multiply(contact.Contact, contact.CoastalWeight), shallow));
            },
            (b, uv, world) => b.Graph.Saturate(Contact(b, world).Contact), options, 0,
            (b, uv, world) => Contact(b, world).Flow);
        var sand = new RenderShaderBuilder(RenderShaderKind.Material); var sg = sand.Graph;
        var sandSurface = sand.MaterialSurface();
        var sandWorld = sg.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var wet = shore.SampleWetness(sand, sandWorld);
        sg.EnsureNative(new("shoreWetTint",ShaderValueType.Float3,ShaderSemantic.LinearColor,
            [new("c",ShaderValueType.Float3,ShaderSemantic.LinearColor),new("wet",ShaderValueType.Float),new("f",ShaderValueType.Float3)],
            "c*lerp(float3(1.0,1.0,1.0),f,wet)",[ShaderStage.Fragment],["float32"]));
        var wetColor=sg.Call<ShaderFloat3>("shoreWetTint",null,ShaderValue.From(sg.Rgb(sandSurface.BaseColor)),
            ShaderValue.From(wet),ShaderValue.From(sg.Constant(new Vector3(WetRed,WetGreen,WetBlue))));
        sandSurface = sandSurface with {
            BaseColor = sg.Compose(wetColor, sg.Constant(1f)),
            Roughness = sg.Lerp(sandSurface.Roughness, sg.Constant(WetRoughness), wet) };
        composer.Material("shoreSand", sand.BuildSurface("shoreSandMain", sandSurface));
        RenderGBufferLightingDefinition Lighting(string id)
        {
            var light = new RenderGBufferLightingBuilder(RenderGBufferLayout.StandardHalf);
            light.SetLighting(new RenderLighting([RenderLight.Directional("sun", Vector3.Normalize(new Vector3(-.3f, 1, .4f)), new Vector3(1, .95f, .8f), 2)]));
            return light.BuildRadiance(id, MaterialLighting.Direct(light.Graph, light.Surface));
        }
        var view = composer.Deferred("geometry", "world", "view", Lighting("mainLight"),
            memoryBudget: RenderDeferredPipelineDefinition.MaximumMemoryBudget,
            guideStorage: RenderDeferredGuideStorage.GBufferImage,
            layers: [new("without-water", RenderSceneSelection.Exclude(1), Lighting("donorLight"))]);
        var donor = view.Layers["without-water"];
        var sunDirection=Vector3.Normalize(new Vector3(-.3f,1,.4f));
        var atmosphere=new AtmosphereModel(new(){ObserverAltitudeMetres=2,MetresPerWorldUnit=1,SolarIrradiance=new Vector3(30),SunDirection=sunDirection});
        var sky=AtmosphereSky.Create(atmosphere,8);
        var environment=OceanEnvironmentReflectionAuthoring.Build(composer,view,"environment",sky);
        var causticField=composer.Resources.StorageBuffer("caustic-field",RenderBufferExtent.Render);
        var cb=composer.CreateShaderBuilder(RenderShaderKind.Compute,"caustic-field");var cg=cb.Graph;
        var pixel=RenderViewShader.TexelUv(cg,cg.Input<ShaderFloat2>("uv"));
        var depth=cg.SampleDepth(cb.Depth("causticDepth",donor.Depth),pixel);
        var foreground=cg.Less(depth,cg.Constant(1f));
        var reconstructed=RenderViewShader.Reconstruct(cg,pixel,cg.Select(foreground,depth,cg.Constant(0f)));
        var world=cg.Select(foreground,reconstructed.WorldPosition,cg.Constant(new Vector3(0,-1,0),ShaderSemantic.WorldPosition));
        ShaderExpr<ShaderFloat> Height(RenderShaderBuilder shader,ShaderExpr<ShaderFloat3> position)
        {
            var graph=shader.Graph;
            var xz=graph.Vector2(graph.Dot(position,graph.Constant(Vector3.UnitX)),graph.Dot(position,graph.Constant(Vector3.UnitZ)));
            var center=graph.Constant(new Vector2(ocean.Settings.Origin.X,ocean.Settings.Origin.Z));
            var uv=graph.Add(graph.Divide(graph.Subtract(xz,center),graph.Constant(ocean.Settings.Size)),graph.Constant(new Vector2(.5f)));
            return graph.Dot(waves.SampleParameterPosition(shader,uv,"causticWave"),graph.Constant(Vector3.UnitY));
        }
        var patch=WaterCausticsAuthoring.SampleHeightPatch(cb,world,ocean.Settings.Size.X/ocean.Settings.Resolution,Height);
        var terrainGradient=TerrainExpression(cg,world).Gradient;
        cg.EnsureNative(new("coastalTerrainNormal",ShaderValueType.Float3,ShaderSemantic.WorldNormal,
            [new("gradient",ShaderValueType.Float2)],"normalize(float3(-gradient.x,1.0,-gradient.y))",[ShaderStage.Compute],["float32"]));
        var normal=cg.Call<ShaderFloat3>("coastalTerrainNormal",null,ShaderValue.From(terrainGradient));
        var sun=cg.Constant(sunDirection,ShaderSemantic.WorldDirection);
        var enhancement=WaterCausticsAuthoring.SampleEnhancement(cb,world,normal,patch,sun,cg.Constant(1f),cg.Constant(.01f));
        composer.Compute("caustic-field",causticField,cb.Build("coastalCaustic",cg.Compose(cg.Broadcast(enhancement),cg.Constant(1f))));
        var grade=composer.CreateShaderBuilder(RenderShaderKind.Color,"caustic-color");var gg=grade.Graph;
        var sourceColor=gg.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);var texel=gg.Input<ShaderFloat2>("uv");
        var caustic=gg.Sample(grade.Buffer("causticField",causticField,TextureFilter.Nearest),texel,gg.Constant(0f));
        var shaded=gg.Scale(gg.Rgb(sourceColor),gg.Add(gg.Constant(1f),gg.Component(caustic,0)));
        var sandDepth=gg.SampleDepth(grade.Depth("wetSandDepth",donor.Depth),texel);
        var sandValid=gg.Less(sandDepth,gg.Constant(1f));
        var sandPosition=RenderViewShader.Reconstruct(gg,texel,gg.Select(sandValid,sandDepth,gg.Constant(0f))).WorldPosition;
        var sandWet=shore.SampleWetness(grade,sandPosition,"wetSandReflectionField");
        var skyReflection=gg.Rgb(gg.Sample(grade.Color("wetSandSky",environment.Output),texel,gg.Constant(0f)));
        shaded=gg.Add(shaded,gg.Scale(skyReflection,gg.Scale(gg.Select(sandValid,sandWet,gg.Constant(0f)),gg.Constant(WetSkyReflection))));
        var causticColor=composer.Color("caustic-color",donor.Color,grade.Build("coastalCausticColor",gg.Compose(shaded,gg.Constant(1f))));
        var donorView=new LayerView(donor.Color,donor.Depth,view.Normal,view.Roughness,view.Motion);
        var skyBackground=AtmosphereSkyAuthoring.Build(composer,donorView,causticColor,"visible",sky).Output;
        var hits = composer.Resources.StorageBuffer("reflection-hits", RenderBufferExtent.Render);
        var trace = composer.CreateShaderBuilder(RenderShaderKind.Compute, "reflection-hits"); var g = trace.Graph;
        var uv = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        var waterDepth = g.SampleDepth(trace.Depth("coastalDepth", view.Depth), uv);
        var donorDepth = g.SampleDepth(trace.Depth("coastalDonorDepth", donor.Depth), uv);
        var waterNormal = g.SampleNormal(trace.Normal("coastalNormal", view.Normal), uv);
        var traceNormal = g.Select(g.Less(waterDepth, donorDepth), waterNormal, g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
        var hit = WaterSceneReflectionAuthoring.Trace(trace, view, donor, traceNormal, g.Constant(.14f));
        composer.Compute("reflection-hits", hits, trace.Build("coastalReflectionHit", ScreenReflectionHitRecord.Encode(g, hit)));
        var blend = composer.CreateShaderBuilder(RenderShaderKind.Color, "reflection"); var bg = blend.Graph;
        var blendUv=bg.Input<ShaderFloat2>("uv");
        var decoded = ScreenReflectionHitRecord.Decode(bg, blend.Buffer("coastalHits", hits, TextureFilter.Nearest),
            blend.Color("coastalDonor", donor.Color, TextureFilter.Nearest), blendUv);
        var skyIncident=bg.Rgb(bg.Sample(blend.Color("skyIncident",environment.Output),blendUv,bg.Constant(0f)));
        var reflected = WaterSceneReflectionAuthoring.BlendIncident(blend, decoded, skyIncident);
        var reflection = composer.Color("reflection", view.Color, blend.Build("coastalIncident", bg.Compose(reflected.Radiance, bg.Constant(1f))));
        RenderShaderParameter<ShaderFloat>? detailTime = null;
        var appearance=new WaterSurfaceAppearance{
            CompositeRejectedSurfaceWithBackground=true,
            FoamCoverage=(shader,position,normal,coverage)=>{
                var g=shader.Graph;
                detailTime=shader.HistoryClockUniform("shoreDetailTime",0f);
                // Compute has no implicit derivatives. Reconstruct adjacent visible pixels
                // and use their world-space separation to choose the pattern mips.
                g.EnsureNative(new("shoreNeighbourUv",ShaderValueType.Float2,ShaderSemantic.None,
                    [new("uv",ShaderValueType.Float2),new("texel",ShaderValueType.Float2),new("axis",ShaderValueType.Float2)],
                    "clamp(uv+texel*axis,texel*0.5,float2(1.0,1.0)-texel*0.5)",[ShaderStage.Compute],["float32"]));
                g.EnsureNative(new("shoreFoamFootprint",ShaderValueType.Float,ShaderSemantic.None,
                    [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("x",ShaderValueType.Float3,ShaderSemantic.WorldPosition),
                     new("y",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
                    "clamp(1.5*max(length(x-p),length(y-p)),0.04,100000.0)",[ShaderStage.Compute],["float32"]));
                var pixel=RenderViewShader.TexelUv(g,RenderViewShader.Project(g,position).Uv);var texel=RenderViewShader.TexelSize(g);
                var depth=shader.Depth("shoreFootprintDepth",view.Depth);
                ShaderExpr<ShaderFloat3> Neighbour(Vector2 axis) {
                    var p=g.Call<ShaderFloat2>("shoreNeighbourUv",null,ShaderValue.From(pixel),ShaderValue.From(texel),ShaderValue.From(g.Constant(axis)));
                    var d=g.SampleDepth(depth,p);var valid=g.Less(d,g.Constant(1f));
                    var reconstructed=RenderViewShader.Reconstruct(g,p,g.Select(valid,d,g.Constant(0f))).WorldPosition;
                    return g.Select(valid,reconstructed,position);
                }
                var footprint=g.Call<ShaderFloat>("shoreFoamFootprint",null,ShaderValue.From(position),
                    ShaderValue.From(Neighbour(Vector2.UnitX)),ShaderValue.From(Neighbour(Vector2.UnitY)));
                var flow=shore.SampleFlow(shader,position);
                var detail=WaterFoamDetailAuthoring.Bind(shader,FoamDetail);
                g.EnsureNative(new("shoreDetailWorldWarp",ShaderValueType.Float3,ShaderSemantic.WorldPosition,
                    [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
                    "float3(p.x+0.35*sin(p.z*0.37+p.x*0.11),p.y,p.z+0.3*sin(p.x*0.29-p.z*0.13))",[ShaderStage.Compute],["float32"]));
                g.EnsureNative(new("shoreDetailWorldDensity",ShaderValueType.Float,ShaderSemantic.None,
                    [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
                    "0.75+0.25*saturate(0.5+0.25*sin(p.x*0.19+p.z*0.11)+0.25*sin(p.z*0.27-p.x*0.07))",[ShaderStage.Compute],["float32"]));
                var warped=g.Call<ShaderFloat3>("shoreDetailWorldWarp",null,ShaderValue.From(position));
                var density=g.Call<ShaderFloat>("shoreDetailWorldDensity",null,ShaderValue.From(position));
                var localCoverage=g.Multiply(coverage,density);
                var first=detail.SampleCoverage(warped,localCoverage,flow,detailTime.Expression,footprint,DetailOptions);
                g.EnsureNative(new("shoreDetailRotatePosition",ShaderValueType.Float3,ShaderSemantic.WorldPosition,
                    [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
                    "float3(0.6*p.x-0.8*p.z+13.7,p.y,0.8*p.x+0.6*p.z-7.1)",[ShaderStage.Compute],["float32"]));
                g.EnsureNative(new("shoreDetailRotateFlow",ShaderValueType.Float2,ShaderSemantic.None,
                    [new("v",ShaderValueType.Float2)],"float2(0.6*v.x-0.8*v.y,0.8*v.x+0.6*v.y)",[ShaderStage.Compute],["float32"]));
                var rotated=g.Call<ShaderFloat3>("shoreDetailRotatePosition",null,ShaderValue.From(warped));
                var rotatedFlow=g.Call<ShaderFloat2>("shoreDetailRotateFlow",null,ShaderValue.From(flow));
                var second=detail.SampleCoverage(rotated,localCoverage,rotatedFlow,detailTime.Expression,footprint,DetailOptionsCross);
                return g.Max(first,second);
            },
            SurfaceCoverageFromPosition=(shader,position)=>{
                var graph=shader.Graph;
                return WaterFilmAuthoring.Coverage(shader,graph.Dot(position,graph.Constant(Vector3.UnitY)),TerrainExpression(graph,position).Height,filmOptions);
            },
            Normal=(shader,position,normal)=>{
                var graph=shader.Graph;
                graph.EnsureNative(new("coastalFineNormal",ShaderValueType.Float3,ShaderSemantic.WorldNormal,
                    [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],
                    "normalize(n+float3(0.025*sin(p.x*0.35+p.z*0.22)+0.01*sin(p.z*0.7),0.0,0.025*cos(p.z*0.4-p.x*0.2)))",
                    [ShaderStage.Compute],["float32"]));
                return graph.Call<ShaderFloat3>("coastalFineNormal",null,ShaderValue.From(position),ShaderValue.From(normal));
            }
        };
        var waterComposition=WaterSurfaceAuthoring.BuildAuthored(composer, view, donor, "water", appearance, shore.Foam,
            options:new WaterSurfaceOptions{Absorption=new(.12f,.045f,.025f),ScatteringColour=new(.008f,.055f,.075f),ShoreFoamDepth=.12f,FoamStrength=.7f,FoamColour=new(2f)},
            reflection: reflection, backgroundColour:skyBackground);
        capture?.Invoke(waves, shore, waterComposition, detailTime ?? throw new InvalidOperationException("SHORE_DETAIL_TIME_MISSING"));
        var water=waterComposition.Color;
        var visibleSky=AtmosphereSkyAuthoring.Build(composer,view,water,"display",sky).Output;
        var cloud=new VolumetricCloudOptions { Steps=8, MaxDistance=2000,
            Medium=new VolumetricCloudParameters { LayerMinimum=new(-350,35,-600), LayerMaximum=new(350,70,100),
                SunDirection=sunDirection, SolarIrradiance=new(3), ExtinctionPerWorldUnit=new(.02f), DetailFrequency=.04f, Coverage=.75f } };
        return VolumetricCloudAuthoring.Build(composer,view,visibleSky,"cloud",cloud,
            density:shader => position => {
                var graph=shader.Graph;
                graph.EnsureNative(new("coastalCloudDensity",ShaderValueType.Float,ShaderSemantic.None,
                    [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
                    "saturate((p.y-35.0)/8.0)*saturate((70.0-p.y)/12.0)*saturate((sin(p.x*0.022+p.z*0.013)+0.6*sin(p.z*0.033-p.x*0.011)+0.3*sin(p.x*0.051+p.z*0.043)-0.3)*1.3)",
                    [ShaderStage.Compute],["float32"]));
                return graph.Call<ShaderFloat>("coastalCloudDensity",null,ShaderValue.From(position));
            },
            ambientRadiance:shader => _ => shader.Graph.Constant(new Vector3(1.6f,1.7f,1.8f))).Output;
    }

    private sealed record LayerView(RenderColor Color,RenderDepth Depth,RenderNormal Normal,RenderRoughness Roughness,RenderMotion Motion) : IRenderScreenOutputs;

    private static (ShaderExpr<ShaderFloat> Height, ShaderExpr<ShaderFloat2> Gradient) TerrainExpression(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> world)
    {
        g.EnsureNative(new("coastalTerrain",ShaderValueType.Float4,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
            "float4(0.16*p.z+0.18*sin(0.06*p.x)*cos(0.06*p.z),0.0108*cos(0.06*p.x)*cos(0.06*p.z),0.16-0.0108*sin(0.06*p.x)*sin(0.06*p.z),1.0)",
            [ShaderStage.Compute],["float32"]));
        var terrain=g.Call<ShaderFloat4>("coastalTerrain",null,ShaderValue.From(world));
        return (g.Component(terrain,0),g.Components<ShaderFloat2>(terrain,1,2));
    }

    private static ForwardMesh Terrain()
    {
        const int n=180;var vertices=new ForwardVertex[(n+1)*(n+1)];var indices=new uint[n*n*6];
        for(int z=0;z<=n;z++)for(int x=0;x<=n;x++){
            float px=-256+512f*x/n,pz=-128+256f*z/n;
            float h=SandSlope*pz+.18f*MathF.Sin(.06f*px)*MathF.Cos(.06f*pz);
            float dx=.0108f*MathF.Cos(.06f*px)*MathF.Cos(.06f*pz),dz=SandSlope-.0108f*MathF.Sin(.06f*px)*MathF.Sin(.06f*pz);
            vertices[z*(n+1)+x]=new(new(px,h,pz),Vector3.Normalize(new(-dx,1,-dz)),new(px*.25f,pz*.25f));
        }
        int k=0;for(uint z=0;z<n;z++)for(uint x=0;x<n;x++){
            uint a=z*(n+1)+x,b=a+1,c=a+n+1,d=c+1;indices[k++]=a;indices[k++]=b;indices[k++]=d;indices[k++]=a;indices[k++]=d;indices[k++]=c;
        }
        return new("sand-mesh",vertices,indices,GameFormat.Hash("coastal-sand-v3"),"CoastalWaterParts.Terrain");
    }

    private static Texture2DAsset SandTexture()
    {
        const int n=256;var pixels=new byte[n*n*4];uint state=18273;
        for(int i=0;i<n*n;i++){state=1664525*state+1013904223;byte v=(byte)(205+(state>>27));pixels[i*4]=v;pixels[i*4+1]=v;pixels[i*4+2]=v;pixels[i*4+3]=255;}
        return new(n,n,pixels,TextureColorSpace.Srgb,TextureFilter.Linear,TextureAddress.Repeat,true);
    }

    // B's published camera values; view 3 is a separate close shoreline view.
    public static RenderSceneFrame Scene(OceanFftDefinition ocean, int view, float move = 0)
    {
        Vector3 eye = view == 1 ? new(-62,2.6f,9) : view == 3 ? new(-12,1.4f,1) : view == 9 ? new(4,1,3) : new(-12,1.25f,4); eye.X += move;
        float yaw = view == 1 ? .62f : view == 9 ? .10f : .35f, pitch = view == 1 ? -.10f : view == 9 ? -.42f : -.16f;
        var direction=new Vector3(MathF.Sin(yaw)*MathF.Cos(pitch),MathF.Sin(pitch),-MathF.Cos(yaw)*MathF.Cos(pitch));
        var camera = ForwardCamera.Create(eye, eye+direction, new(-3,8,4), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(view == 9 ? .90f : .95f, 16f/9, .1f, 1000); projection.M22 *= -1;
        camera = camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, eye+direction, Vector3.UnitY) * projection };
        var binding = new ForwardBinding("coastal-parts", GameFormat.Hash("coastal-build"), "{}", GameFormat.Hash("{}"), GameFormat.Hash("coastal-assets"), 0, 1, 1);
        return new RenderSceneBuilder().AddMesh(OceanGeometryAuthoring.CreateGeometry(WaterGrid(ocean),"water-mesh")).AddMesh(Terrain()).AddTexture("sand-grain",SandTexture())
            .AddOpaqueMaterial("water-material", new(.025f, .09f, .14f, 1), 0, .1f)
            .AddOpaqueMaterial("sand-material", new(.95f, .82f, .57f, 1), 0, .8f, "sand-grain")
            .BindMaterialProgram("sand-material", new MaterialProgramBinding("shoreSand").WithFields(
                new Dictionary<string, RenderMaterialFieldBinding> { ["coastWetness"] = new("user-buffer-shore-field", CoastResolution, CoastResolution) }))
            .AddInstance("water", "water-mesh", "water-material", Matrix4x4.Identity, 1, false)
            .AddInstance("sand", "sand-mesh", "sand-material", Matrix4x4.Identity, 2, false)
            .AddCamera("view", camera).BuildFrame(binding, "view", shadowEnabled: false, instanced: false);
    }
}
