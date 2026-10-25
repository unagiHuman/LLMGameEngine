using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Eulerian foam. Current rendered water is ray queried in fixed world XZ;
/// coverage, volume/area and volume-weighted age advect independently of the front.
/// Conservative local supports sample the current state; the fragment reads
/// that same state to reconstruct pores and edges. No
/// photograph template, moving front anchor, readback, or retired-mesh stretching.</summary>
internal sealed class ShoreFoamIntegrationAuthoring
{
    internal const int TileCount = 6;
    internal const float TemplateClock = -1;
    internal const float MinimumX = -32, MaximumX = 32, MinimumZ = -6, MaximumZ = 24;
    internal const string FieldPass = "shore-foam-eulerian";
    internal const string CoordinateFieldFormat = "continuous-unweighted-v1";
    internal static readonly RenderBufferExtent FieldExtent = new(512, 256);
    internal static readonly RenderBufferExtent AtlasExtent = RenderBufferExtent.LayeredRows(512, 256, 4);
    // The coordinate/channel contract is scene data. The engine owns mapping,
    // half-texel placement and slice isolation, not the foam's physical model.
    internal static readonly RenderFieldLayout FieldLayout = new(
        new(new RenderFieldAxis(new(-32,0),new(-6,96),new(0,416),new(32,511)),
            new RenderFieldAxis(new(-6,0),new(-2,32),new(6,224),new(24,255))),
        [new("state",new RenderFieldChannel<ShaderFloat>("coverage",0),new RenderFieldChannel<ShaderFloat>("volume",1)),
         new("world",new RenderFieldChannel<ShaderFloat>("seat",0),new RenderFieldChannel<ShaderFloat2>("velocity",2,3)),
         new("chart0",new RenderFieldChannel<ShaderFloat2>("coordinate",0,1)),
         new("chart1",new RenderFieldChannel<ShaderFloat2>("coordinate",0,1))]);
    internal static readonly RenderBufferExtent VertexExtent = new(256, 504);
    internal const float CellSize = .0625f, DensityIso = .32f;
    // Variable name is part of this shared typed-Native expression contract.
    // Both compute height and fragment optics read the current advected state.
    internal const string ProfileThicknessExpression =
        "lerp(min(clamp(state.y/max(state.x,0.000001),0.0,0.022)*sqrt(saturate(state.x)),0.00015),"
        +"clamp(state.y/max(state.x,0.000001),0.0,0.022)*sqrt(saturate(state.x)),smoothstep(0.32,0.55,state.x))";
    internal static int TemplateVertexCount => ShoreFoamIntegrationGeometry.UsedVertices;
    internal static int StreamVertexCount => TemplateVertexCount;
    internal static int TemplateIndexCount => ShoreFoamIntegrationGeometry.UsedIndices;
    internal static string MeshId(int tile) => "shore-lab-foam-" + tile;
    internal static string InstanceId(int tile) => "shore-lab-foam-front-" + tile;
    internal static string GeometryPass(int tile) => "shore-lab-geometry-" + tile;
    internal static IEnumerable<ForwardMesh> CreateMeshes()
    {
        for (int tile=0;tile<TileCount;tile++) yield return ShoreFoamIntegrationGeometry.Create(MeshId(tile),tile);
    }

    internal RenderStorageBuffer State { get; }
    internal RenderStorageBuffer World { get; }
    internal IReadOnlyList<RenderStorageBuffer> VertexStreams { get; }
    internal RenderGeometryBounds Bounds { get; }
    private readonly RenderShaderDefinition stateShader;
    private readonly RenderShaderParameter<ShaderFloat> clock;
    private static ShaderNativeParameter F(string n) => new(n,ShaderValueType.Float);
    private static ShaderNativeParameter V(string n) => new(n,ShaderValueType.Float4);
    private static ShaderNativeParameter P(string n) => new(n,ShaderValueType.Float2);
    private static string Finite(string v) => "all((asuint("+v+")&2139095040)!=2139095040)";
    private static void Native(RenderShaderBuilder b,string name,ShaderValueType type,
        ShaderNativeParameter[] args,string expression)
        => b.Graph.EnsureNative(new(name,type,ShaderSemantic.None,args,expression,[ShaderStage.Compute],["float32"])
        { Source=new("assets/showcase/tidal-cove/ShoreFoamIntegrationAuthoring.cs",Symbol:name) });
    private static ShaderExpr<ShaderFloat3> Point(RenderShaderBuilder b,ShaderExpr<ShaderFloat> x,ShaderExpr<ShaderFloat> z)
        => b.Graph.Add(b.Graph.Scale(b.Graph.Constant(Vector3.UnitX,ShaderSemantic.WorldPosition),x),
            b.Graph.Scale(b.Graph.Constant(Vector3.UnitZ,ShaderSemantic.WorldPosition),z));
    private static ShaderExpr<ShaderFloat2> WorldUv(RenderShaderBuilder b,ShaderExpr<ShaderFloat2> p,int slot=0)
    {
        Native(b,"shoreFieldUv",ShaderValueType.Float2,[P("p"),F("slot")],
            "(clamp(float2(p.x< -6.0?(p.x+32.0)*(96.0/26.0):(p.x<0.0?96.0+(p.x+6.0)*(320.0/6.0):416.0+p.x*(95.0/32.0)),"
            +"p.y< -2.0?(p.y+6.0)*8.0:(p.y<6.0?32.0+(p.y+2.0)*24.0:224.0+(p.y-6.0)*(31.0/18.0))),float2(0.0,0.001),float2(511.0,254.999))+float2(0.5,0.5+256.0*slot))/float2(512.0,1024.0)");
        return b.Graph.Call<ShaderFloat2>("shoreFieldUv",null,ShaderValue.From(p),ShaderValue.From(b.Graph.Constant((float)slot)));
    }

    internal ShoreFoamIntegrationAuthoring(RenderAuthoringComposer c,TidalCoveScene scene,
        OceanGeometryComposition water,OceanGeometryVertexField contact)
    {
        // These are the explicit conditions which make a 12-row exact world ray
        // query valid: X is identity and only Fold offsets Z by [0,.88] metres.
        // Other targets/geometry recipes must provide a different world query.
        if (!scene.ContinuousCrest || water.Grid!=ContinuousCrestRecipe.Grid || contact.Grid!=water.Grid)
            throw new InvalidOperationException("SHORE_EULERIAN_WORLD_QUERY_REQUIRES_CONTINUOUS_IDENTITY_X_GRID");
        float requiredRows=MathF.Ceiling(ContinuousCrestRecipe.MaximumLean/ContinuousCrestRecipe.NearCell.Y)+3;
        if (!float.IsFinite(ContinuousCrestRecipe.MaximumLean) || ContinuousCrestRecipe.MaximumLean<0
            || !float.IsFinite(requiredRows) || requiredRows>12)
            throw new InvalidOperationException("SHORE_EULERIAN_WORLD_QUERY_DISPLACEMENT_EXCEEDS_12_ROW_CAPACITY");
        Bounds=new(new(MinimumX,water.Bounds.Minimum.Y-.1f,MinimumZ),
            new(MaximumX,water.Bounds.Maximum.Y+.04f,MaximumZ));
        State=c.Resources.StorageBuffer("shore-foam-field",AtlasExtent);
        World=State;
        // State=(coverage,volume/area,volume*age,completed clock).
        // World=(topmost rendered height,signed physical depth,velocityX,velocityZ).
        // Each coordinate field=(materialX,materialZ,featureWeight,originTime).
        // Coordinates persist through empty foam and share one global renewal
        // epoch, so C-normalization and cell-local phase choices cannot mix q.
        // Upper State.clock owns cold/completed validity for all atlas slots.
        // One atlas / one History: State, World, raft0, raft1 in four row slots.
        // Explicit half-texel addresses never interpolate across slot borders.
        var history=c.Resources.NumericHistory("shore-foam-field",AtlasExtent,new(0,0,0,-1));
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;
        g.OutlineComputeValidation();g.ReuseComputeConstantProofs();
        clock=b.HistoryClockUniform("shoreEulerianTime",0);
        var uv=g.Input<ShaderFloat2>("uv");
        Native(b,"shoreFieldPoint",ShaderValueType.Float2,[P("uv")],
            "float2(floor(uv.x*512.0)<96.0?-32.0+floor(uv.x*512.0)*(26.0/96.0):"
            +"(floor(uv.x*512.0)<416.0?-6.0+(floor(uv.x*512.0)-96.0)*(6.0/320.0):(floor(uv.x*512.0)-416.0)*(32.0/95.0)),"
            +"floor(uv.y*1024.0)-256.0*floor(uv.y*4.0)<32.0?-6.0+(floor(uv.y*1024.0)-256.0*floor(uv.y*4.0))*0.125:"
            +"(floor(uv.y*1024.0)-256.0*floor(uv.y*4.0)<224.0?-2.0+(floor(uv.y*1024.0)-256.0*floor(uv.y*4.0)-32.0)/24.0:"
            +"6.0+(floor(uv.y*1024.0)-256.0*floor(uv.y*4.0)-224.0)*(18.0/31.0)))");
        var point=g.Call<ShaderFloat2>("shoreFieldPoint",null,ShaderValue.From(uv));
        Native(b,"shoreRaftContext",ShaderValueType.Float4,[P("p"),F("time"),P("from")],
            Finite("p")+"&&"+Finite("time")+"&&"+Finite("from")+"?float4(p,time,"
            +"from.x>=-32.0&&from.x<=32.0&&from.y>=-6.0&&from.y<=24.0?1.0:0.0):float4(asfloat(2143289344))");
        var pointRecord=g.Call<ShaderFloat4>("shoreRaftContext",null,ShaderValue.From(point),ShaderValue.From(clock.Expression),ShaderValue.From(point));
        var position=Point(b,g.Component(pointRecord,0),g.Component(pointRecord,1));
        var ground=WorldTerrainHeightAuthoring.Bind(b,scene.Ground,"shoreWorldGround").SampleHeightOnly(position);
        var hit=WorldQuery(b,water,contact,point,position);
        Native(b,"shoreWorldRecord",ShaderValueType.Float4,[V("hit"),F("ground")],
            Finite("hit")+"&&hit.z==1.0&&"+Finite("ground")+"?float4(max(hit.x,ground),min(hit.x-ground,hit.y),0.0,0.0):float4(asfloat(2143289344))");
        var geometricWorld=g.Call<ShaderFloat4>("shoreWorldRecord",null,ShaderValue.From(hit),ShaderValue.From(ground));
        var prior=b.NumericHistory("shoreFoamPrevious",history,TextureFilter.Nearest,TextureAddress.Clamp);
        var donorBinding=b.NumericHistory("shoreFoamDonor",history,TextureFilter.Linear,TextureAddress.Clamp);
        var current=g.Sample(prior,WorldUv(b,point),g.Constant(0f));
        var old=g.Sample(prior,WorldUv(b,point,1),g.Constant(0f));
        var priorRaft0=g.Sample(prior,WorldUv(b,point,2),g.Constant(0f));
        var priorRaft1=g.Sample(prior,WorldUv(b,point,3),g.Constant(0f));
        Native(b,"shoreFieldStep",ShaderValueType.Float2,[P("p")],
            "float2(p.x< -6.0?26.0/96.0:(p.x<0.0?6.0/320.0:32.0/95.0),p.y< -2.0?0.125:(p.y<6.0?1.0/24.0:18.0/31.0))");
        var steps=g.Call<ShaderFloat2>("shoreFieldStep",null,ShaderValue.From(point));
        ShaderExpr<ShaderFloat4> Neighbour(Vector2 offset)=>g.Sample(prior,WorldUv(b,g.Add(point,
            g.Multiply(g.Constant(offset),steps)),1),g.Constant(0f));
        Native(b,"shoreFoamDelta",ShaderValueType.Float,[V("s"),F("time")],
            Finite("s")+"&&"+Finite("time")+"&&time>=0.0&&time<=86400.0&&s.x>=0.0&&s.x<=1.00001&&s.y>=0.0&&s.y<=0.022*s.x+0.00000001&&s.z>=0.0&&s.z<=64.0*s.y+0.00000001?"
            +"(s.w<0.0?0.0:(time>=s.w&&time-s.w<=0.25?time-s.w:0.0)):asfloat(2143289344)");
        var dt=g.Call<ShaderFloat>("shoreFoamDelta",null,ShaderValue.From(current),ShaderValue.From(clock.Expression));
        // Previous successful depths drive birth gates; previous surface heights
        // drive pressure acceleration. Their distinct gradients must not be
        // conflated with a moving wet/dry boundary's level-set normal speed.
        Native(b,"shoreFoamGradient",ShaderValueType.Float4,[V("l"),V("r"),V("d"),V("u"),P("steps")],
            "float4((r.y-l.y)/(2.0*steps.x),(u.y-d.y)/(2.0*steps.y),(r.x-l.x)/(2.0*steps.x),(u.x-d.x)/(2.0*steps.y))");
        var leftWorld=Neighbour(-Vector2.UnitX);var rightWorld=Neighbour(Vector2.UnitX);
        var downWorld=Neighbour(-Vector2.UnitY);var upWorld=Neighbour(Vector2.UnitY);
        var gradient=g.Call<ShaderFloat4>("shoreFoamGradient",null,ShaderValue.From(leftWorld),
            ShaderValue.From(rightWorld),ShaderValue.From(downWorld),ShaderValue.From(upWorld),ShaderValue.From(steps));
        Native(b,"shoreFoamVelocityDivergence",ShaderValueType.Float,[V("l"),V("r"),V("d"),V("u"),P("steps")],
            Finite("l")+"&&"+Finite("r")+"&&"+Finite("d")+"&&"+Finite("u")+"&&"+Finite("steps")+"&&all(steps>0.0)?"
            +"(r.z-l.z)/(2.0*steps.x)+(u.w-d.w)/(2.0*steps.y):asfloat(2143289344)");
        var divergence=g.Call<ShaderFloat>("shoreFoamVelocityDivergence",null,ShaderValue.From(leftWorld),
            ShaderValue.From(rightWorld),ShaderValue.From(downWorld),ShaderValue.From(upWorld),ShaderValue.From(steps));
        var momentumPoint=g.Subtract(point,g.Scale(g.Components<ShaderFloat2>(old,2,3),dt));
        var momentumDonor=g.Sample(donorBinding,WorldUv(b,momentumPoint,1),g.Constant(0f));
        // Bounded forced shore momentum on prescribed waves. Previous velocity
        // advects, then pressure and exponential wet/dry friction advance it.
        // This is not a full shallow-water depth/momentum or fluid solve.
        const string momentumWet="smoothstep(0.0005,0.025,world.y)";
        const string momentumOld="(p.x>=-32.0&&p.x<=32.0&&p.y>=-6.0&&p.y<=24.0?donor.zw:float2(0.0))";
        string momentumStep="("+momentumOld+"-9.81*gradient.zw*dt*"+momentumWet+")*exp(-(0.6+5.4*(1.0-"+momentumWet+"))*dt)";
        Native(b,"shoreWorldMotionNative",ShaderValueType.Float4,[V("gradient"),V("world"),V("old"),V("current"),V("donor"),P("p"),F("time"),F("dt")],
            Finite("gradient")+"&&"+Finite("world")+"&&"+Finite("old")+"&&"+Finite("donor")+"&&length(old.zw)<=2.00002&&length(donor.zw)<=2.00002?"
            // A newly dry film retains bounded carrier inertia. Dry pressure
            // is already zero and the existing exp(-6*dt) friction damps it.
            // Abruptly zeroing at depth=0 compressed a raft into the last wet
            // texel and folded its labels. This does not solve film-water mass.
            +"(current.w==time?float4(world.xy,old.zw):(current.w<0.0||time<current.w||time-current.w>0.25||dt<=0.0?float4(world.xy,0.0,0.0):"
            +"float4(world.xy,("+momentumStep+")/max(1.0,length("+momentumStep+")/2.0)))):float4(asfloat(2143289344))");
        var world=g.Call<ShaderFloat4>("shoreWorldMotionNative",null,ShaderValue.From(gradient),ShaderValue.From(geometricWorld),ShaderValue.From(old),
            ShaderValue.From(current),ShaderValue.From(momentumDonor),ShaderValue.From(momentumPoint),ShaderValue.From(clock.Expression),ShaderValue.From(dt));
        var flow=g.Components<ShaderFloat2>(world,2,3);
        // Trace through the previous successful velocity field in eight bounded
        // steps. One long departure jump could cross a steep carrier gradient
        // and fold the raft labels. All transported quantities use this same
        // final departure point. This reduces integration error; it is not a
        // conservative solve or a proof of invertibility for every dt/gradient.
        Native(b,"shoreFoamTraceStep",ShaderValueType.Float2,[P("p"),V("w"),F("dt")],
            Finite("p")+"&&"+Finite("w")+"&&"+Finite("dt")+"&&dt>=0.0&&dt<=0.25&&length(w.zw)<=2.00002?"
            +"p-w.zw*(dt*0.125):float2(asfloat(2143289344))");
        var donorPoint=g.FoldRange(8,point,(_,from)=>g.Call<ShaderFloat2>("shoreFoamTraceStep",null,
            ShaderValue.From(from),ShaderValue.From(g.Sample(donorBinding,WorldUv(b,from,1),g.Constant(0f))),ShaderValue.From(dt)));
        // Linear donor reconstruction is a convex combination of accepted
        // coverage/volume/age moments. The higher-order trial remains frozen
        // separately until its GPU rejection is explained.
        var donor=g.Sample(donorBinding,WorldUv(b,donorPoint),g.Constant(0f));
        var donorRaft0=g.Sample(donorBinding,WorldUv(b,donorPoint,2),g.Constant(0f));
        var donorRaft1=g.Sample(donorBinding,WorldUv(b,donorPoint,3),g.Constant(0f));
        Native(b,"shoreFoamBirthHash",ShaderValueType.Float4,[P("p")],
            "frac(sin(float4(dot(floor(p),float2(127.1,311.7)),dot(floor(p)+float2(1,0),float2(127.1,311.7)),"
            +"dot(floor(p)+float2(0,1),float2(127.1,311.7)),dot(floor(p)+float2(1,1),float2(127.1,311.7))))*43758.5453)");
        // The same two corner-hash queries return value and exact local-q
        // derivatives. A metric-width level set supplies birth only; the old
        // density/volume/age field keeps its own transported shape afterwards.
        Native(b,"shoreFoamBirthNoise",ShaderValueType.Float4,[P("p"),V("v")],
            "float4(lerp(lerp(v.x,v.y,frac(p).x*frac(p).x*(3.0-2.0*frac(p).x)),"
            +"lerp(v.z,v.w,frac(p).x*frac(p).x*(3.0-2.0*frac(p).x)),frac(p).y*frac(p).y*(3.0-2.0*frac(p).y)),"
            +"6.0*frac(p).x*(1.0-frac(p).x)*lerp(v.y-v.x,v.w-v.z,frac(p).y*frac(p).y*(3.0-2.0*frac(p).y)),"
            +"6.0*frac(p).y*(1.0-frac(p).y)*(lerp(v.z,v.w,frac(p).x*frac(p).x*(3.0-2.0*frac(p).x))"
            +"-lerp(v.x,v.y,frac(p).x*frac(p).x*(3.0-2.0*frac(p).x))),0.0)");
        ShaderExpr<ShaderFloat4> Noise(ShaderExpr<ShaderFloat2> p)=>g.Call<ShaderFloat4>("shoreFoamBirthNoise",null,ShaderValue.From(p),
            ShaderValue.From(g.Call<ShaderFloat4>("shoreFoamBirthHash",null,ShaderValue.From(p))));
        var coarse=Noise(g.Scale(point,g.Constant(2.3f)));
        var fine=Noise(g.Add(g.Scale(point,g.Constant(5.0f)),g.Constant(new Vector2(23.71f,-17.31f))));
        Native(b,"shoreFoamBirthNetwork",ShaderValueType.Float,[V("c"),V("f")],
            "max(1.0-smoothstep(0.035,0.065,abs(0.75*c.x+0.25*f.x-0.5)/max(length(0.75*2.3*c.yz+0.25*5.0*f.yz),0.35)),"
            +"0.75*(1.0-smoothstep(0.04,0.065,abs(f.x-0.5)/max(5.0*length(f.yz),0.35))))");
        var network=g.Call<ShaderFloat>("shoreFoamBirthNetwork",null,ShaderValue.From(coarse),ShaderValue.From(fine));
        // This is a per-second wetting dose, not a [0,1] appearance weight.
        // Injection multiplies by dt, preserving one crossing's total dose.
        // Wetting is the birth opportunity, while network is its target packing.
        // Do not put the network inside the exponential: even a low ridge skirt
        // would otherwise saturate above the geometry's occupancy threshold.
        Native(b,"shoreFoamSource",ShaderValueType.Float,[V("w"),V("old"),V("gradient"),F("oldClock"),F("dt")],
            "oldClock>=0.0&&dt>0.0?max(smoothstep(0.0015,0.008,w.y)-smoothstep(0.0015,0.008,old.y),0.0)/max(dt,0.0001)"
            +"*(1.0-smoothstep(0.018,0.06,w.y))*smoothstep(0.012,0.06,length(gradient.xy)):0.0");
        var source=g.Call<ShaderFloat>("shoreFoamSource",null,ShaderValue.From(world),ShaderValue.From(old),ShaderValue.From(gradient),
            ShaderValue.From(g.Component(current,3)),ShaderValue.From(dt));
        Native(b,"shoreFoamDonorClear",ShaderValueType.Float4,[V("d"),P("p")],
            "p.x>=-32.0&&p.x<=32.0&&p.y>=-6.0&&p.y<=24.0?d:float4(0.0,0.0,0.0,d.w)");
        donor=g.Call<ShaderFloat4>("shoreFoamDonorClear",null,ShaderValue.From(donor),ShaderValue.From(donorPoint));
        // The same departure-area correction packs C, volume and its age moment.
        // Positive divergence opens a transported layer; convergence packs it.
        // This bounded semi-Lagrange correction is not exact mass conservation:
        // bilinear reconstruction diffuses, log strain is limited to +/-0.7,
        // and the C=1 compression cap discards excess packet amount. The shared
        // scale preserves occupied H=M/C and age; it does not model piling up.
        Native(b,"shoreFoamPackingTransport",ShaderValueType.Float4,[V("d"),F("divergence"),F("dt")],
            Finite("d")+"&&"+Finite("divergence")+"&&"+Finite("dt")+"&&dt>=0.0&&dt<=0.25"
            +"&&d.x>=0.0&&d.x<=1.00001&&d.y>=0.0&&d.y<=0.022*d.x+0.00000001&&d.z>=0.0&&d.z<=64.0*d.y+0.00000001?"
            +"float4(d.xyz*min(exp(clamp(-dt*divergence,-0.7,0.7)),1.0/max(d.x,0.000001)),d.w):float4(asfloat(2143289344))");
        donor=g.Call<ShaderFloat4>("shoreFoamPackingTransport",null,ShaderValue.From(donor),ShaderValue.From(divergence),ShaderValue.From(dt));
        // Bounded semi-Lagrange transport; the same donor and decay multiply
        // volume and its age moment. Newborn volume has age zero.
        // Thin old branches lose occupancy together with their volume/moments.
        // This uses transported H/age/C, never a new stationary pore mask.
        const string thinOldBranch="1.4*(1.0-smoothstep(0.0008,0.0028,d.y/max(d.x,0.000001)))"
            +"*smoothstep(0.5,2.0,d.z/max(d.y,0.00000001))*(1.0-smoothstep(0.28,0.65,d.x))";
        Native(b,"shoreFoamDrainRates",ShaderValueType.Float2,[V("d"),V("w")],
            "float2(0.08+0.12*(1.0-smoothstep(0.0015,0.025,w.y))+0.35*(1.0-smoothstep(0.18,0.72,d.x)),"
            +"0.18+0.72*(1.0-smoothstep(0.0015,0.025,w.y))+0.35*(1.0-smoothstep(0.18,0.72,d.x)))+float2("+thinOldBranch+")");
        var drainRates=g.Call<ShaderFloat2>("shoreFoamDrainRates",null,ShaderValue.From(donor),ShaderValue.From(world));
        Native(b,"shoreFoamSurvival",ShaderValueType.Float4,[V("d"),F("dt"),P("rates")],
            "float4(d.x*exp(-rates.x*dt),d.y*exp(-rates.y*dt),min(d.z+dt*d.y,64.0*d.y)*exp(-rates.y*dt),0.0)");
        var survival=g.Call<ShaderFloat4>("shoreFoamSurvival",null,ShaderValue.From(donor),ShaderValue.From(dt),ShaderValue.From(drainRates));
        Native(b,"shoreFoamInjection",ShaderValueType.Float,[V("survival"),F("source"),F("dt"),F("network")],
            "max(0.90*network-survival.x,0.0)*(1.0-exp(-8.0*source*dt))");
        var injection=g.Call<ShaderFloat>("shoreFoamInjection",null,ShaderValue.From(survival),ShaderValue.From(source),ShaderValue.From(dt),ShaderValue.From(network));
        Native(b,"shoreFoamAdvance",ShaderValueType.Float4,[V("current"),V("donor"),V("s"),F("birth"),F("time"),F("dt"),F("pattern")],
            Finite("donor")+"&&"+Finite("s")+"&&"+Finite("birth")+"&&"+Finite("dt")
            +"&&donor.x>=0.0&&donor.x<=1.00001&&donor.y>=0.0&&donor.y<=0.022*donor.x+0.00000001&&donor.z>=0.0&&donor.z<=64.0*donor.y+0.00000001?"
            +"(current.w==time?current:(current.w<0.0||time<current.w||time-current.w>0.25?float4(0.0,0.0,0.0,time):"
            +"float4(s.x+birth,s.y+birth*(0.002+0.010*pow(smoothstep(0.55,0.95,pattern),2.0)),s.z,time))):float4(asfloat(2143289344))");
        var state=g.Call<ShaderFloat4>("shoreFoamAdvance",null,ShaderValue.From(current),ShaderValue.From(donor),ShaderValue.From(survival),
            ShaderValue.From(injection),ShaderValue.From(clock.Expression),ShaderValue.From(dt),ShaderValue.From(network));
        // Two smooth coordinate fields advect even where physical C is zero.
        // A shared 0.75s epoch resets only the currently zero-weight recipient;
        // its feature weight then rises continuously. The other map keeps its
        // advected coordinates, without C*q normalization or local phase swaps.
        // This reorganizes finite-resolution microstructure, not physical foam
        // mass or bubble lifetimes. C/M/age, packing and thickness stay unchanged.
        // Global periodic renewal and in-epoch strain remain model limitations.
        // Four-row format requires cold History. Pause returns exact prior data.
        Native(b,"shoreRaftWeights",ShaderValueType.Float4,[F("time"),F("previous")],
            Finite("float2(time,previous)")+"&&time>=0.0&&time<=86400.0&&previous>=-1.0&&previous<=86400.0?"
            +"float4(floor(time/0.75),floor(time/0.75)-2.0*floor(0.5*floor(time/0.75)),"
            +"smoothstep(0.04,0.35,time-0.75*floor(time/0.75)),floor(time/0.75)!=floor(previous/0.75)?1.0:0.0):float4(asfloat(2143289344))");
        var raftWeights=g.Call<ShaderFloat4>("shoreRaftWeights",null,ShaderValue.From(clock.Expression),ShaderValue.From(g.Component(current,3)));
        var raftContext=g.Call<ShaderFloat4>("shoreRaftContext",null,ShaderValue.From(point),ShaderValue.From(clock.Expression),ShaderValue.From(donorPoint));
        const string featureWeight="(which==weights.y?weights.z:1.0-weights.z)";
        const string inheritRaft="(current.w>=0.0&&context.z>current.w&&context.z-current.w<=0.25&&context.w>0.5&&!(weights.w>0.5&&which==weights.y))";
        Native(b,"shoreRaftAdvance",ShaderValueType.Float4,[V("current"),V("prior"),V("donor"),V("weights"),V("context"),F("which")],
            Finite("current")+"&&"+Finite("prior")+"&&"+Finite("donor")+"&&"+Finite("weights")+"&&"+Finite("context")+"&&"+Finite("which")
            +"&&(which==0.0||which==1.0)&&context.z>=0.0&&context.z<=86400.0&&donor.z>=0.0&&donor.z<=1.00001"
            +"&&weights.x>=0.0&&floor(weights.x)==weights.x&&(weights.y==0.0||weights.y==1.0)&&weights.z>=0.0&&weights.z<=1.0&&(weights.w==0.0||weights.w==1.0)"
            +"&&(!"+inheritRaft+"||(all(donor.xy>=float2(-32.0001,-6.0001))&&all(donor.xy<=float2(32.0001,24.0001))"
            +"&&donor.w>=-0.0001&&donor.w<=max(context.z,current.w)+max(0.0001,0.0000005*max(context.z,current.w))))?"
            +"(current.w==context.z?prior:float4("+inheritRaft+"?donor.xy:context.xy,"+featureWeight+","+inheritRaft+"?donor.w:context.z)):float4(asfloat(2143289344))");
        ShaderExpr<ShaderFloat4> AdvanceRaft(ShaderExpr<ShaderFloat4> previous,ShaderExpr<ShaderFloat4> from,int which)
            =>g.Call<ShaderFloat4>("shoreRaftAdvance",null,ShaderValue.From(current),ShaderValue.From(previous),ShaderValue.From(from),
                ShaderValue.From(raftWeights),ShaderValue.From(raftContext),ShaderValue.From(g.Constant((float)which)));
        var raft0=AdvanceRaft(priorRaft0,donorRaft0,0);
        var raft1=AdvanceRaft(priorRaft1,donorRaft1,1);
        Native(b,"shoreAtlasResult",ShaderValueType.Float4,[P("uv"),V("state"),V("world"),V("raft0"),V("raft1")],
            "uv.y<0.25?state:(uv.y<0.5?world:(uv.y<0.75?raft0:raft1))");
        stateShader=b.Build("shoreFoamEulerian",g.Call<ShaderFloat4>("shoreAtlasResult",null,
            ShaderValue.From(uv),ShaderValue.From(state),ShaderValue.From(world),ShaderValue.From(raft0),ShaderValue.From(raft1)));
        c.Compute(FieldPass,State,stateShader);c.Resources.StoreHistory(history,State);

        var streams=new List<RenderStorageBuffer>();
        for(int tile=0;tile<TileCount;tile+=2)
        {
            var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var graph=shader.Graph;
            graph.OutlineComputeValidation();graph.ReuseComputeConstantProofs();
            var input=graph.Input<ShaderFloat2>("uv");
            var stateInput=shader.Buffer("shoreCurrentState",State,TextureFilter.Linear,TextureAddress.Clamp);
            ShaderExpr<ShaderFloat4> ReadState(ShaderExpr<ShaderFloat2> p)=>graph.Sample(stateInput,WorldUv(shader,p),graph.Constant(0f));
            ShaderExpr<ShaderFloat4> ReadWorld(ShaderExpr<ShaderFloat2> p)=>graph.Sample(stateInput,WorldUv(shader,p,1),graph.Constant(0f));
            Native(shader,"shoreVertexDecode",ShaderValueType.Float4,[P("uv")],
                "float4(floor((floor(uv.y*504.0)*128.0+floor(uv.x*128.0))/12.0),"
                +"floor(frac((floor(uv.y*504.0)*128.0+floor(uv.x*128.0))/12.0)*2.0+0.001),"
                +"floor(uv.y*504.0)*128.0+floor(uv.x*128.0)-6.0*floor((floor(uv.y*504.0)*128.0+floor(uv.x*128.0))/6.0),0.0)");
            var decoded=graph.Call<ShaderFloat4>("shoreVertexDecode",null,ShaderValue.From(input));
            ShaderExpr<ShaderFloat4> Packed(int tile)
            {
                var grid=ShoreFoamIntegrationGeometry.Grid(tile);
                var bounds=graph.Constant(new Vector4(grid.Minimum,grid.Size.X,grid.Size.Y));
                var cells=graph.Constant(new Vector2(grid.CellsX,grid.CellsZ));
                Native(shader,"shoreGridCorner",ShaderValueType.Float2,[V("index"),V("bounds"),P("cells"),F("corner"),F("tile")],
                    "float2(bounds.x+(index.x-cells.x*floor(index.x/cells.x)+(corner==2.0?1.0:0.0)+(index.y>0.5&&corner==1.0?1.0:0.0))*bounds.z/cells.x,"
                    +"tile<4.0?(floor(index.x/cells.x)+(corner==1.0?1.0:0.0)+(index.y<0.5&&corner==2.0?1.0:0.0)<8.0?"
                    +"-6.0+0.5*(floor(index.x/cells.x)+(corner==1.0?1.0:0.0)+(index.y<0.5&&corner==2.0?1.0:0.0)):"
                    +"(floor(index.x/cells.x)+(corner==1.0?1.0:0.0)+(index.y<0.5&&corner==2.0?1.0:0.0)<32.0?"
                    +"-2.0+(floor(index.x/cells.x)+(corner==1.0?1.0:0.0)+(index.y<0.5&&corner==2.0?1.0:0.0)-8.0)/3.0:"
                    +"6.0+0.75*(floor(index.x/cells.x)+(corner==1.0?1.0:0.0)+(index.y<0.5&&corner==2.0?1.0:0.0)-32.0))):"
                    +"bounds.y+(floor(index.x/cells.x)+(corner==1.0?1.0:0.0)+(index.y<0.5&&corner==2.0?1.0:0.0))*bounds.w/cells.y)");
                ShaderExpr<ShaderFloat2> Corner(int corner)=>graph.Call<ShaderFloat2>("shoreGridCorner",null,
                    ShaderValue.From(decoded),ShaderValue.From(bounds),ShaderValue.From(cells),ShaderValue.From(graph.Constant((float)corner)),ShaderValue.From(graph.Constant((float)tile)));
                // A height-field shorewash layer cannot represent the distinct
                // branches of an overturning wave. Reject steep/deep triangles
                // before extraction instead of spanning the topmost-hit jump
                // with a vertical foam curtain. The retained state stays intact.
                Native(shader,"shoreShallowApplication",ShaderValueType.Float,
                    [V("a"),V("b"),V("c"),P("pa"),P("pb"),P("pc")],
                    "(1.0-smoothstep(0.45,0.9,max(abs(a.x-b.x)/max(length(pa-pb),0.00001),"
                    +"max(abs(b.x-c.x)/max(length(pb-pc),0.00001),abs(c.x-a.x)/max(length(pc-pa),0.00001)))))"
                    +"*(1.0-smoothstep(0.08,0.18,max(a.y,max(b.y,c.y))))");
                var application=graph.Call<ShaderFloat>("shoreShallowApplication",null,
                    ShaderValue.From(ReadWorld(Corner(0))),ShaderValue.From(ReadWorld(Corner(1))),ShaderValue.From(ReadWorld(Corner(2))),
                    ShaderValue.From(Corner(0)),ShaderValue.From(Corner(1)),ShaderValue.From(Corner(2)));
                Native(shader,"shoreParentExclude",ShaderValueType.Float,[V("index"),V("bounds"),P("cells"),F("tile")],
                    "tile==1.0&&index.x-cells.x*floor(index.x/cells.x)>=60.0&&floor(index.x/cells.x)>=8.0&&floor(index.x/cells.x)<32.0?1.0:0.0");
                var exclude=graph.Call<ShaderFloat>("shoreParentExclude",null,ShaderValue.From(decoded),ShaderValue.From(bounds),ShaderValue.From(cells),ShaderValue.From(graph.Constant((float)tile)));
                // Conservative support: the source triangle is never rho-clipped.
                // Its complete area is available to the fragment reconstruction,
                // so a curved pore is not quantised to a 5x8cm triangle edge.
                // Six slots are A/B/C/knotAB/knotBC/knotCA. A crossing edge
                // places its shared knot near the current density boundary;
                // homogeneous edges retain the midpoint. Canonical endpoints
                // keep neighboring supports joined without changing topology.
                // Four upward faces remain local to this source triangle.
                var knotAB=ShoreFoamIntegrationGeometry.SharedContourKnot(shader,Corner(0),Corner(1),ReadState,DensityIso);
                var knotBC=ShoreFoamIntegrationGeometry.SharedContourKnot(shader,Corner(1),Corner(2),ReadState,DensityIso);
                var knotCA=ShoreFoamIntegrationGeometry.SharedContourKnot(shader,Corner(2),Corner(0),ReadState,DensityIso);
                Native(shader,"shoreSupportPoint",ShaderValueType.Float2,
                    [F("slot"),P("a"),P("b"),P("c"),P("ab"),P("bc"),P("ca")],
                    "slot<0.5?a:(slot<1.5?b:(slot<2.5?c:(slot<3.5?ab:(slot<4.5?bc:ca))))");
                var slot=graph.Component(decoded,2);
                ShaderExpr<ShaderFloat2> Support(ShaderExpr<ShaderFloat> n)
                    =>graph.Call<ShaderFloat2>("shoreSupportPoint",null,ShaderValue.From(n),
                        ShaderValue.From(Corner(0)),ShaderValue.From(Corner(1)),ShaderValue.From(Corner(2)),
                        ShaderValue.From(knotAB),ShaderValue.From(knotBC),ShaderValue.From(knotCA));
                var center=graph.Scale(graph.Add(graph.Add(Corner(0),Corner(1)),Corner(2)),graph.Constant(1f/3));
                var supportPoints=new ShaderExpr<ShaderFloat2>[6];
                var supportWorld=new ShaderExpr<ShaderFloat4>[6];
                for(int v=0;v<6;v++)
                {
                    supportPoints[v]=Support(graph.Constant((float)v));
                    supportWorld[v]=ReadWorld(supportPoints[v]);
                }
                ShaderExpr<ShaderFloat> FinalApplication(int a,int b,int d)
                    =>graph.Call<ShaderFloat>("shoreShallowApplication",null,
                        ShaderValue.From(supportWorld[a]),ShaderValue.From(supportWorld[b]),ShaderValue.From(supportWorld[d]),
                        ShaderValue.From(supportPoints[a]),ShaderValue.From(supportPoints[b]),ShaderValue.From(supportPoints[d]));
                var finalApplication=graph.Min(application,graph.Min(FinalApplication(0,3,5),
                    graph.Min(FinalApplication(3,1,4),graph.Min(FinalApplication(5,4,2),FinalApplication(3,4,5)))));
                Native(shader,"shoreSupportGuard",ShaderValueType.Float2,
                    [P("p"),P("center"),F("application"),F("exclude")],
                    "application>0.0&&exclude<0.5?p:center");
                var p=graph.Call<ShaderFloat2>("shoreSupportGuard",null,ShaderValue.From(Support(slot)),
                    ShaderValue.From(center),ShaderValue.From(finalApplication),ShaderValue.From(exclude));
                var w=ReadWorld(p);
                // The same current field/profile is used by the pixel material.
                // Intermediate support vertices sample curvature, never invent
                // per-triangle ridges or a separate white optical body.
                Native(shader,"shoreContinuousProfile",ShaderValueType.Float4,[V("state")],
                    "float4("+ProfileThicknessExpression+",state.x,0.0,0.0)");
                ShaderExpr<ShaderFloat4> Profile(ShaderExpr<ShaderFloat2> pos)
                    =>graph.Call<ShaderFloat4>("shoreContinuousProfile",null,ShaderValue.From(ReadState(pos)));
                Native(shader,"shoreSupportShape",ShaderValueType.Float4,
                    [P("p"),V("profile"),F("application"),F("exclude")],
                    "float4(p,application>0.0&&exclude<0.5?profile.x:0.0,application>0.0&&exclude<0.5?profile.y:0.0)");
                var clipped=graph.Call<ShaderFloat4>("shoreSupportShape",null,ShaderValue.From(p),
                    ShaderValue.From(Profile(p)),ShaderValue.From(finalApplication),ShaderValue.From(exclude));
                Native(shader,"shoreDisplayRecord",ShaderValueType.Float4,[V("profile"),V("world")],
                    "float4(world.x+profile.x,profile.y,0.0,0.0)");
                // A normal probe follows the actual nonuniform field scale.
                // The old fixed +/-6.25cm probe averaged a narrow near rim
                // across several density texels into a broad plastic band.
                Native(shader,"shoreNormalProbeStep",ShaderValueType.Float2,[P("p")],
                    "0.5*float2(p.x< -6.0?26.0/96.0:(p.x<0.0?6.0/320.0:32.0/95.0),p.y< -2.0?0.125:(p.y<6.0?1.0/24.0:18.0/31.0))");
                var normalStep=graph.Call<ShaderFloat2>("shoreNormalProbeStep",null,ShaderValue.From(p));
                ShaderExpr<ShaderFloat4> Display(Vector2 offset)
                {
                    var pos=graph.Add(p,graph.Multiply(graph.Constant(offset),normalStep));
                    return graph.Call<ShaderFloat4>("shoreDisplayRecord",null,ShaderValue.From(Profile(pos)),ShaderValue.From(ReadWorld(pos)));
                }
                Native(shader,"shoreShapeNormal",ShaderValueType.Float3,
                    [V("l"),V("r"),V("d"),V("u"),P("step")],
                    "normalize(float3(clamp(-(r.x-l.x)/(2.0*step.x),-1.25,1.25),1.0,clamp(-(u.x-d.x)/(2.0*step.y),-1.25,1.25)))");
                var n=graph.Call<ShaderFloat3>("shoreShapeNormal",null,ShaderValue.From(Display(-Vector2.UnitX)),ShaderValue.From(Display(Vector2.UnitX)),
                    ShaderValue.From(Display(-Vector2.UnitY)),ShaderValue.From(Display(Vector2.UnitY)),ShaderValue.From(normalStep));
                Native(shader,"shoreShapePack",ShaderValueType.Float4,[P("uv"),V("shape"),V("world"),new("n",ShaderValueType.Float3)],
                    "frac(floor(uv.x*256.0)*0.5)<0.25?float4(shape.x,world.x+shape.z,shape.y,n.x):float4(n.yz,max(shape.z,0.0),shape.w)");
                return graph.Call<ShaderFloat4>("shoreShapePack",null,ShaderValue.From(input),ShaderValue.From(clipped),ShaderValue.From(w),ShaderValue.From(n));
            }
            var first=c.Resources.StorageBuffer("shore-lab-vertices-"+tile,VertexExtent,RenderBufferUsage.All|RenderBufferUsage.VertexRead);
            var second=c.Resources.StorageBuffer("shore-lab-vertices-"+(tile+1),VertexExtent,RenderBufferUsage.All|RenderBufferUsage.VertexRead);
            var definition=shader.BuildComputePair("shoreEulerianGeometry"+tile,new("tile0",Packed(tile)),new("tile1",Packed(tile+1)));
            c.ComputePair(GeometryPass(tile),definition,new("tile0",first),new("tile1",second));
            c.Resources.GeometryVertices(MeshId(tile),first,Bounds);c.Resources.GeometryVertices(MeshId(tile+1),second,Bounds);
            streams.Add(first);streams.Add(second);
        }
        VertexStreams=streams.AsReadOnly();
    }

    internal IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {
        yield return new("user-"+FieldPass,stateShader.WithParameter(clock,elapsed));
    }

    private static ShaderExpr<ShaderFloat4> WorldQuery(RenderShaderBuilder b,OceanGeometryComposition water,
        OceanGeometryVertexField contact,ShaderExpr<ShaderFloat2> point,ShaderExpr<ShaderFloat3> position)
    {
        var g=b.Graph;
        var low=ContinuousCrestRecipe.Parameter(b,g.Subtract(position,g.Constant(new Vector3(0,0,ContinuousCrestRecipe.MaximumLean),ShaderSemantic.WorldPosition)));
        var high=ContinuousCrestRecipe.Parameter(b,position);
        Native(b,"shoreRayCells",ShaderValueType.Float4,[P("low"),P("high")],
            "float4(floor(clamp(high.x*168.0,0.0,167.0)),max(0.0,floor(low.y*192.0)-1.0),min(191.0,floor(high.y*192.0)+1.0),0.0)");
        var cells=g.Call<ShaderFloat4>("shoreRayCells",null,ShaderValue.From(low),ShaderValue.From(high));
        var vertices=b.Buffer("shoreRayWater",water.Vertices,TextureFilter.Nearest,TextureAddress.Clamp);
        var physical=b.Buffer("shoreRayContact",contact.Buffer,TextureFilter.Nearest,TextureAddress.Clamp);
        Native(b,"shoreRayTexel",ShaderValueType.Float2,[V("cells"),F("i"),F("corner")],
            "float2(2.0*(cells.x+(corner>=2.0?1.0:0.0)),clamp(cells.y+i+(corner==1.0||corner==3.0?1.0:0.0),0.0,192.0))");
        Native(b,"shoreRayNumerator",ShaderValueType.Float4,[P("p"),V("a"),V("b"),V("c")],
            "float4((p.x-a.x)*(c.z-a.z)-(p.y-a.z)*(c.x-a.x),"
            +"(b.x-a.x)*(p.y-a.z)-(b.z-a.z)*(p.x-a.x),"
            +"(b.x-a.x)*(c.z-a.z)-(b.z-a.z)*(c.x-a.x),0.0)");
        Native(b,"shoreRayWeights",ShaderValueType.Float4,[V("v")],
            "abs(v.z)>0.000000001?float4(1.0-(v.x+v.y)/v.z,v.x/v.z,v.y/v.z,1.0):float4(0.0)");
        Native(b,"shoreRayHit",ShaderValueType.Float4,[V("old"),V("weights"),V("heights"),V("physical"),F("enabled")],
            "enabled>0.5&&weights.w==1.0&&all(weights.xyz>=-0.00001)&&dot(weights.xyz,heights.xyz)>=old.x?"
            +"float4(dot(weights.xyz,heights.xyz),dot(weights.xyz,physical.xyz),1.0,0.0):old");
        var result=g.FoldRange(12,g.Constant(new Vector4(-10000,0,0,0)),(i,old)=>
        {
            ShaderExpr<ShaderFloat2> Address(int corner)=>g.Call<ShaderFloat2>("shoreRayTexel",null,ShaderValue.From(cells),ShaderValue.From(i),ShaderValue.From(g.Constant((float)corner)));
            var a=g.LoadBufferTexel(vertices,Address(0));var d=g.LoadBufferTexel(vertices,Address(1));
            var e=g.LoadBufferTexel(vertices,Address(2));var f=g.LoadBufferTexel(vertices,Address(3));
            var pa=g.LoadBufferTexel(physical,Address(0));var pd=g.LoadBufferTexel(physical,Address(1));
            var pe=g.LoadBufferTexel(physical,Address(2));var pf=g.LoadBufferTexel(physical,Address(3));
            ShaderExpr<ShaderFloat4> Values(ShaderExpr<ShaderFloat> x,ShaderExpr<ShaderFloat> y,ShaderExpr<ShaderFloat> z)
                =>g.Compose(g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX),x),g.Scale(g.Constant(Vector3.UnitY),y)),g.Scale(g.Constant(Vector3.UnitZ),z)),g.Constant(0f));
            var enabled=g.Select(g.Less(g.Add(g.Component(cells,1),i),g.Add(g.Component(cells,2),g.Constant(.5f))),g.Constant(1f),g.Constant(0f));
            ShaderExpr<ShaderFloat4> Triangle(ShaderExpr<ShaderFloat4> previous,ShaderExpr<ShaderFloat4> p0,ShaderExpr<ShaderFloat4> p1,ShaderExpr<ShaderFloat4> p2,
                ShaderExpr<ShaderFloat4> f0,ShaderExpr<ShaderFloat4> f1,ShaderExpr<ShaderFloat4> f2)
            {
                var numer=g.Call<ShaderFloat4>("shoreRayNumerator",null,ShaderValue.From(point),ShaderValue.From(p0),ShaderValue.From(p1),ShaderValue.From(p2));
                var weights=g.Call<ShaderFloat4>("shoreRayWeights",null,ShaderValue.From(numer));
                return g.Call<ShaderFloat4>("shoreRayHit",null,ShaderValue.From(previous),ShaderValue.From(weights),
                    ShaderValue.From(Values(g.Component(p0,1),g.Component(p1,1),g.Component(p2,1))),
                    ShaderValue.From(Values(g.Component(f0,0),g.Component(f1,0),g.Component(f2,0))),ShaderValue.From(enabled));
            }
            return Triangle(Triangle(old,a,d,e,pa,pd,pe),e,d,f,pe,pd,pf);
        });
        return result;
    }
}
