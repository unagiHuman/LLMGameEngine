using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Authored closed foam shells on the final generated water triangles.
/// Snapshot only a witnessed detach crossing; a cold late start does not invent a past launch.
/// This is a bounded visual crest model, not a fluid fracture or water collision solver.</summary>
internal sealed class BreakerFoamAuthoring
{
    private readonly RenderShaderDefinition stateShader, geometryShader, motionShader;
    internal RenderStorageBuffer CurrentWorlds { get; }
    private readonly RenderShaderParameter<ShaderFloat> stateTime, statePhase, geometryTime, geometryPhase, motionTime, motionPhase;
    internal const string StatePass = "breaker-foam-state", GeometryPass = "breaker-foam-geometry", MotionPass = "breaker-foam-motion";
    internal static RenderBufferExtent StateExtent => BreakerFoamLandingState.Extent;
    internal static RenderGeometryBounds Bounds(TidalCoveScene scene)
    {
        var water=ContinuousCrestRecipe.Bounds(TidalCovePipeline.CoastalBounds(scene));
        if(TidalCovePipeline.FoamLayerEnabled)
            return new(new(MathF.Min(-11,water.Minimum.X),MathF.Min(-5.02f,water.Minimum.Y-4),MathF.Min(-7,water.Minimum.Z)),
                new(MathF.Max(5,water.Maximum.X),water.Maximum.Y+2,MathF.Max(7,water.Maximum.Z)));
        return new(new(-11,MathF.Min(-5.02f,water.Minimum.Y-4),-7),new(5,water.Maximum.Y+2,7));
    }
    private static void Native(RenderShaderBuilder b,string name,ShaderValueType type,ShaderNativeParameter[] parameters,string expression)
        =>b.Graph.EnsureNative(new(name,type,ShaderSemantic.None,parameters,expression,[ShaderStage.Compute],["float32"])
        {Source=new("<BreakerFoamAuthoring>",Symbol:name)});
    private static ShaderExpr<ShaderFloat3> Xyz(RenderShaderBuilder b,ShaderExpr<ShaderFloat4> v)
    {
        Native(b,"breakerXyz",ShaderValueType.Float3,[new("v",ShaderValueType.Float4)],"v.xyz");
        return b.Graph.Call<ShaderFloat3>("breakerXyz",null,ShaderValue.From(v));
    }
    private static ShaderExpr<ShaderFloat> Group(RenderShaderBuilder b,ShaderExpr<ShaderFloat2> uv,int width,int height,bool stream)
    {
        Native(b,"breakerGroupIndex",ShaderValueType.Float,[new("uv",ShaderValueType.Float2),new("extent",ShaderValueType.Float2),new("stream",ShaderValueType.Float)],
            $"stream==1.0?floor((floor(uv.y*extent.y)*extent.x+floor(uv.x*extent.x))/{BreakerFoamGeometry.RecordsPerGroup}.0):floor(uv.x*{BreakerFoamGeometry.GroupCount}.0)");
        return b.Graph.Call<ShaderFloat>("breakerGroupIndex",null,ShaderValue.From(uv),ShaderValue.From(b.Graph.Constant(new Vector2(width,height))),ShaderValue.From(b.Graph.Constant(stream?1f:0f)));
    }
    private static ShaderExpr<ShaderFloat> Birth(RenderShaderBuilder b,ShaderExpr<ShaderFloat> group)
        =>BreakerFoamGeometry.BirthPhase(b,group);
    private static ShaderExpr<ShaderFloat> DetachAge(RenderShaderBuilder b,ShaderExpr<ShaderFloat> group)
    {
        Native(b,"breakerDetachAge",ShaderValueType.Float,[new("i",ShaderValueType.Float)],"0.62+0.06*frac(sin(i*12.9898+4.1)*43758.5453)");
        return b.Graph.Call<ShaderFloat>("breakerDetachAge",null,ShaderValue.From(group));
    }
    private static ShaderExpr<ShaderFloat> Life(RenderShaderBuilder b,ShaderExpr<ShaderFloat> age)
    {
        Native(b,"breakerLife",ShaderValueType.Float,[new("age",ShaderValueType.Float)],"smoothstep(0.0,0.16,age)*(1.0-smoothstep(1.05,1.50,age))");
        return b.Graph.Call<ShaderFloat>("breakerLife",null,ShaderValue.From(age));
    }
    private static ShaderOceanRenderedSurfaceSample Anchor(RenderShaderBuilder b,OceanGeometryComposition water,ShaderExpr<ShaderFloat> group,ShaderExpr<ShaderFloat> phase,ShaderExpr<ShaderFloat>? offsetX=null,ShaderExpr<ShaderFloat>? offsetQ=null,
        ShaderExpr<ShaderFloat2>? washParameter=null,ShaderExpr<ShaderFloat>? washMode=null)
    {
        var g=b.Graph;
        var x=BreakerFoamGeometry.GroupAnchorX(b,group);
        if(offsetX.HasValue)x=g.Add(x,offsetX.Value);
        var path=SurfPacketRecipe.CrestPath(b,x,phase);
        // This is the inverse of the undeformed REST map. Never invert the folded world XZ.
        var rest=g.Add(g.Scale(g.Constant(Vector3.UnitX),x),g.Scale(g.Constant(Vector3.UnitZ),g.Add(g.Add(path.Z,g.Constant(-.10f)),offsetQ??g.Constant(0f))));
        var parameter=ContinuousCrestRecipe.Parameter(b,rest);
        if(washParameter.HasValue&&washMode.HasValue)
            parameter=g.Select(g.Less(g.Constant(.5f),washMode.Value),washParameter.Value,parameter);
        return water.SampleRenderedSurface(b,parameter,"breakerWater");
    }
    private static ShaderExpr<ShaderFloat2> Texel(RenderShaderBuilder b,ShaderExpr<ShaderFloat> index,int row)
        =>b.Graph.Add(b.Graph.Scale(b.Graph.Constant(Vector2.UnitX),index),b.Graph.Constant(new Vector2(0,row)));
    private static (ShaderExpr<ShaderFloat3> Position,ShaderExpr<ShaderFloat3> Normal,ShaderExpr<ShaderFloat> Age,ShaderExpr<ShaderFloat> Valid) Landing(
        RenderShaderBuilder b,ShaderSampled2D state,ShaderExpr<ShaderFloat> group,ShaderExpr<ShaderFloat> kind,ShaderExpr<ShaderFloat> time,OceanGeometryComposition? water=null)
    {
        var g=b.Graph;
        Native(b,"breakerLandRow",ShaderValueType.Float,[new("kind",ShaderValueType.Float)],"kind<3.5?4.0:6.0");
        var row=g.Call<ShaderFloat>("breakerLandRow",null,ShaderValue.From(kind));
        var address=g.Add(g.Scale(g.Constant(Vector2.UnitX),group),g.Scale(g.Constant(Vector2.UnitY),row));
        var p=g.LoadBufferTexel(state,address);var n=g.LoadBufferTexel(state,g.Add(address,g.Constant(Vector2.UnitY)));
        var position=Xyz(b,p);var normal=Xyz(b,n);
        if(water is not null)
        {
            var chartAddress=g.Add(g.Scale(g.Constant(Vector2.UnitX),group),
                g.Scale(g.Constant(Vector2.UnitY),g.Select(g.Less(kind,g.Constant(3.5f)),g.Constant(10f),g.Constant(11f))));
            var chart=g.LoadBufferTexel(state,chartAddress);
            Native(b,"breakerWaterContactValid",ShaderValueType.Float,[new("normal",ShaderValueType.Float4),new("chart",ShaderValueType.Float4)],"normal.w==1.0&&chart.w==1.0?1.0:0.0");
            var follow=g.Less(g.Constant(.5f),g.Call<ShaderFloat>("breakerWaterContactValid",null,ShaderValue.From(n),ShaderValue.From(chart)));
            var safeUv=g.Select(follow,g.Components<ShaderFloat2>(chart,0,1),g.Constant(new Vector2(.5f)));
            var surface=water.SampleRenderedSurface(b,safeUv,"breakerLandedWater");
            position=g.Select(follow,surface.Position,position);normal=g.Select(follow,surface.Normal,normal);
        }
        return(position,normal,g.Max(g.Subtract(time,g.Component(p,3)),g.Constant(0f)),g.Component(n,3));
    }
    private static ShaderExpr<ShaderFloat> LandLife(RenderShaderBuilder b,ShaderExpr<ShaderFloat> raw,ShaderExpr<ShaderFloat> age,ShaderExpr<ShaderFloat> valid,ShaderExpr<ShaderFloat> kind)
    {
        Native(b,"breakerLandLife",ShaderValueType.Float,[new("raw",ShaderValueType.Float),new("age",ShaderValueType.Float),new("valid",ShaderValueType.Float),new("kind",ShaderValueType.Float)],
            "valid>0.5&&kind>2.5?max(raw,(raw+(1.0-raw)*smoothstep(0.0,0.10,age))*(1.0-smoothstep(0.60,1.40,age))):raw");
        return b.Graph.Call<ShaderFloat>("breakerLandLife",null,ShaderValue.From(raw),ShaderValue.From(age),ShaderValue.From(valid),ShaderValue.From(kind));
    }
    // Reuse only retired body shells between two witnessed water-contact charts.
    // Nine sites span each fixed neighbouring pair in REST, then each site samples
    // the current rendered water. This connected wash seat and its 0.8m/s drift
    // are authored proxies, not newly solved contacts or conserved material Flow.
    // Geometry and Motion use this identical witness, mode and C1 lifecycle.
    private readonly record struct BodyWashEndpoint(
        ShaderExpr<ShaderFloat4> Contact,ShaderExpr<ShaderFloat4> Normal,ShaderExpr<ShaderFloat4> Chart,
        ShaderExpr<ShaderFloat4> Epoch,ShaderExpr<ShaderFloat4> Detached,ShaderExpr<ShaderFloat4> Last,
        ShaderExpr<ShaderFloat3> Rest,ShaderExpr<ShaderFloat> Clock);
    private readonly record struct BodyWashContext(
        ShaderExpr<ShaderFloat> Group,ShaderExpr<ShaderFloat> Time,
        BodyWashEndpoint Own,BodyWashEndpoint Next,
        ShaderExpr<ShaderFloat> BirthRamp,ShaderExpr<ShaderFloat> CurveSide,ShaderExpr<ShaderFloat> SecondRow,
        ShaderExpr<ShaderFloat> BranchWeight,ShaderExpr<ShaderFloat> Spread,
        ShaderExpr<ShaderFloat3> ZDirection,ShaderExpr<ShaderFloat3> ShoreDirection);
    // This is a graph-local bundle of immutable expression references, not GPU
    // storage or a cross-frame cache. Both sites retain their two runtime witnesses.
    private static BodyWashContext CreateBodyWashContext(RenderShaderBuilder b,ShaderSampled2D state,
        ShaderExpr<ShaderFloat> group,ShaderExpr<ShaderFloat> time)
    {
        var g=b.Graph;ShaderExpr<ShaderFloat> F(float x)=>g.Constant(x);
        var neighbour=g.Select(g.Less(group,F(BreakerFoamGeometry.GroupCount-1)),g.Add(group,F(1)),g.Subtract(group,F(1)));
        // Use the same second-child endpoint on every segment. Switching children
        // per site would break the shared endpoint and reintroduce metre-wide gaps.
        var contact=g.LoadBufferTexel(state,Texel(b,group,6));
        var normal=g.LoadBufferTexel(state,Texel(b,group,7));
        var chart=g.LoadBufferTexel(state,Texel(b,group,11));
        var epoch=g.LoadBufferTexel(state,Texel(b,group,0));
        var detached=g.LoadBufferTexel(state,Texel(b,group,2));
        var last=g.LoadBufferTexel(state,Texel(b,group,3));
        var nextContact=g.LoadBufferTexel(state,Texel(b,neighbour,6));
        var nextNormal=g.LoadBufferTexel(state,Texel(b,neighbour,7));
        var nextChart=g.LoadBufferTexel(state,Texel(b,neighbour,11));
        var nextEpoch=g.LoadBufferTexel(state,Texel(b,neighbour,0));
        var nextDetached=g.LoadBufferTexel(state,Texel(b,neighbour,2));
        var nextLast=g.LoadBufferTexel(state,Texel(b,neighbour,3));
        var clock=g.Component(contact,3);var nextClock=g.Component(nextContact,3);
        var jointAge=g.Max(g.Subtract(time,g.Max(clock,nextClock)),F(0));
        var grow=ContinuousCrestRecipe.Smooth(b,jointAge,0,.60f).Value;
        var curveSide=g.Select(g.Less(group,F(3.5f)),F(-.035f),F(.035f));
        // The terminal segment is a second narrow row, not an exactly duplicated
        // reversed strip. Interior curves meet the same REST endpoint at t=0/1.
        var secondRow=g.Select(g.Less(group,F(BreakerFoamGeometry.GroupCount-1)),F(0),F(.10f));
        var branchWeight=g.Add(F(.60f),g.Scale(grow,F(.40f)));
        var shore=TidalCovePipeline.Runup.ShorewardDirection;
        var own=new BodyWashEndpoint(contact,normal,chart,epoch,detached,last,
            ContinuousCrestRecipe.RestFromRecord(b,chart),clock);
        var next=new BodyWashEndpoint(nextContact,nextNormal,nextChart,nextEpoch,nextDetached,nextLast,
            ContinuousCrestRecipe.RestFromRecord(b,nextChart),nextClock);
        var birthRamp=ContinuousCrestRecipe.Smooth(b,jointAge,0,.16f).Value;
        var spread=g.Add(F(1),g.Scale(grow,F(.30f)));
        return new(group,time,own,next,birthRamp,curveSide,secondRow,branchWeight,spread,
            g.Constant(Vector3.UnitZ,ShaderSemantic.WorldPosition),
            g.Constant(new Vector3(shore.X,0,shore.Y),ShaderSemantic.WorldPosition));
    }
    /// <summary>Coarse contact-envelope gate, shared with water body/rim/Film.
    /// It does not encode the closed shell's precise footprint or centimetre pores.</summary>
    public static ShaderExpr<ShaderFloat> ContactDensityGate(RenderShaderBuilder b,ShaderExpr<ShaderFloat> density)
    {
        ArgumentNullException.ThrowIfNull(b);
        if(b.Kind!=RenderShaderKind.Compute||density.Semantic!=ShaderSemantic.None)
            throw new InvalidOperationException("BREAKER_CONTACT_DENSITY_NUMERICAL_COMPUTE_REQUIRED");
        return ContinuousCrestRecipe.Smooth(b,density,.015f,.14f).Value;
    }
    private static ShaderExpr<ShaderFloat> ContactSupport(RenderShaderBuilder b,WaterCoastMaterialComposition coast,
        ShaderExpr<ShaderFloat3> rest,ShaderExpr<ShaderFloat> time)
    {
        var g=b.Graph;
        // SampleRecord validates the bounded coverage and Clear plane. Its clock
        // is sampled too: over supported elapsed [0,86400]s the current producer
        // must match this graph's clock within max(1e-4s,abs(time)*4 float epsilon).
        // This bounds interpolation roundoff, not arbitrary clock jumps.
        var record=coast.SampleRecord(b,rest,"breakerWashCoast");
        Native(b,"breakerWashCoastClock",ShaderValueType.Float,
            [new("clock",ShaderValueType.Float),new("time",ShaderValueType.Float)],
            "(asuint(clock)&2139095040)!=2139095040&&(asuint(time)&2139095040)!=2139095040"
            +"&&abs(clock-time)<=max(0.0001,abs(time)*4.76837158e-7)?1.0:asfloat(2143289344)");
        var clockValid=g.Call<ShaderFloat>("breakerWashCoastClock",null,
            ShaderValue.From(g.Component(record,1)),ShaderValue.From(time));
        return g.Multiply(ContactDensityGate(b,g.Component(record,0)),clockValid);
    }
    private static (ShaderExpr<ShaderFloat2> Parameter,ShaderExpr<ShaderFloat> Life,
        ShaderExpr<ShaderFloat> Age,ShaderExpr<ShaderFloat> Mode,ShaderExpr<ShaderFloat> Spread,
        ShaderExpr<ShaderFloat> PeerIndex,ShaderExpr<ShaderFloat> LinkKeep,ShaderExpr<ShaderFloat3> RestPosition) BodyWash(
        RenderShaderBuilder b,BodyWashContext context,WaterCoastMaterialComposition coast,ShaderExpr<ShaderFloat> index,
        ShaderExpr<ShaderFloat> kind,ShaderExpr<ShaderFloat> siteAge)
    {
        var g=b.Graph;ShaderExpr<ShaderFloat> F(float x)=>g.Constant(x);
        var group=context.Group;var time=context.Time;var own=context.Own;var next=context.Next;
        var template=g.Call<ShaderFloat4>("breakerFoamTemplate",null,ShaderValue.From(index));
        var address=g.Call<ShaderFloat4>("breakerFoamBodyAddress",null,ShaderValue.From(g.Component(template,3)));
        var site=g.Component(address,0);
        Native(b,"breakerWashSite",ShaderValueType.Float4,[new("site",ShaderValueType.Float),new("group",ShaderValueType.Float)],
            "float4((site<0.5?0.10:(site<2.5?0.23:(site<3.5?0.42:(site<5.5?0.56:(site<6.5?0.73:0.87)))))+0.012*sin(site*2.37+group*1.13),"
            +"(site<0.5?0.0:(site<1.5?-0.12:(site<2.5?0.12:(site<3.5?0.0:(site<4.5?-0.14:(site<5.5?0.14:(site<6.5?0.0:(site<7.5?-0.10:0.10))))))))*(group<3.5?1.0:-1.0)+0.025*sin(site*1.77+group*2.43),"
            +"site<0.5?1.0:(site<1.5?3.0:(site<2.5?0.0:(site<3.5?2.0:(site<4.5?3.0:(site<6.5?4.0:6.0))))),0.040*sin(site*1.93+group*4.79))");
        var placement=g.Call<ShaderFloat4>("breakerWashSite",null,ShaderValue.From(site),ShaderValue.From(group));
        var t=g.Component(placement,0);
        var peerIndex=g.Add(index,g.Scale(g.Subtract(g.Component(placement,2),site),F(BreakerFoamGeometry.BodyElements*BreakerFoamGeometry.VerticesPerPart)));
        var localClock=g.Lerp(own.Clock,next.Clock,t);
        var age=g.Max(g.Subtract(time,localClock),F(0));
        var boundedAge=g.Min(age,F(2.70f));
        var curve=g.Multiply(g.Scale(g.Multiply(t,g.Subtract(F(1),t)),F(4)),context.CurveSide);
        var branchOffset=g.Multiply(g.Component(placement,1),context.BranchWeight);
        var rest=g.Lerp(own.Rest,next.Rest,t);
        rest=g.Add(rest,g.Add(g.Scale(context.ZDirection,g.Add(g.Add(curve,context.SecondRow),branchOffset)),
            g.Scale(context.ShoreDirection,g.Scale(boundedAge,F(.80f)))));
        var parameter=ContinuousCrestRecipe.Parameter(b,rest);
        Native(b,"breakerBodyWashWitness",ShaderValueType.Float,
            [new("epoch",ShaderValueType.Float4),new("detach",ShaderValueType.Float4),new("last",ShaderValueType.Float4),
                new("contact",ShaderValueType.Float4),new("normal",ShaderValueType.Float4),new("chart",ShaderValueType.Float4),
                new("parameter",ShaderValueType.Float2),new("time",ShaderValueType.Float),new("kind",ShaderValueType.Float),new("age",ShaderValueType.Float)],
            "all((asuint(epoch)&2139095040)!=2139095040)&&all((asuint(detach)&2139095040)!=2139095040)"
            +"&&all((asuint(last)&2139095040)!=2139095040)&&all((asuint(contact)&2139095040)!=2139095040)"
            +"&&all((asuint(normal)&2139095040)!=2139095040)&&all((asuint(chart)&2139095040)!=2139095040)"
            +"&&all((asuint(parameter)&2139095040)!=2139095040)&&(asuint(time)&2139095040)!=2139095040"
            +"&&(normal.w==0.0||normal.w==1.0||normal.w==2.0)"
            +"&&(normal.w==1.0?(chart.w==1.0&&chart.z==0.0&&all(chart.xy>=0.0)&&all(chart.xy<=1.0)):chart.w==0.0)?"
            +"(kind<0.5&&age>=1.50&&epoch.w==floor(time/7.5)+1.0&&detach.w==1.0&&normal.w==1.0"
            +"&&time>=last.w&&time-last.w<=0.10&&contact.w>=7.5*floor(time/7.5)&&contact.w<=time"
            +"&&all(parameter>=0.0)&&all(parameter<=1.0)?1.0:0.0):asfloat(2143289344)");
        var ownMode=g.Call<ShaderFloat>("breakerBodyWashWitness",null,ShaderValue.From(own.Epoch),ShaderValue.From(own.Detached),ShaderValue.From(own.Last),
            ShaderValue.From(own.Contact),ShaderValue.From(own.Normal),ShaderValue.From(own.Chart),ShaderValue.From(parameter),ShaderValue.From(time),ShaderValue.From(kind),ShaderValue.From(siteAge));
        var nextMode=g.Call<ShaderFloat>("breakerBodyWashWitness",null,ShaderValue.From(next.Epoch),ShaderValue.From(next.Detached),ShaderValue.From(next.Last),
            ShaderValue.From(next.Contact),ShaderValue.From(next.Normal),ShaderValue.From(next.Chart),ShaderValue.From(parameter),ShaderValue.From(time),ShaderValue.From(kind),ShaderValue.From(siteAge));
        var mode=g.Multiply(ownMode,nextMode);
        var life=g.Scale(g.Multiply(mode,g.Multiply(ContinuousCrestRecipe.Smooth(b,siteAge,1.50f,1.65f).Value,
            g.Multiply(context.BirthRamp,
                g.Subtract(F(1),ContinuousCrestRecipe.Smooth(b,age,1.80f,2.70f).Value)))),F(.90f));
        // One site-constant factor enters Life once. Peer LinkLife uses the
        // already-supported endpoint Life; Shape and Motion do not apply it again.
        life=g.Multiply(life,ContactSupport(b,coast,rest,time));
        var youngAge=g.Add(g.Add(F(.36f),g.Scale(boundedAge,F(.50f))),g.Component(placement,3));
        var linkKeep=g.Subtract(F(1),ContinuousCrestRecipe.Smooth(b,age,.80f,1.85f).Value);
        // An out-of-chart proxy offset is inactive; do not Clamp it to a water edge.
        return(g.Select(g.Less(F(.5f),mode),parameter,g.Constant(new Vector2(.5f))),life,youngAge,mode,
            g.Select(g.Less(F(.5f),mode),context.Spread,F(1)),peerIndex,linkKeep,rest);
    }
    private static (ShaderExpr<ShaderFloat2> Parameter,ShaderExpr<ShaderFloat> Life,
        ShaderExpr<ShaderFloat> Age,ShaderExpr<ShaderFloat> Mode,ShaderExpr<ShaderFloat> Spread,
        ShaderExpr<ShaderFloat> PeerIndex,ShaderExpr<ShaderFloat> LinkKeep,ShaderExpr<ShaderFloat3> RestPosition)
        InactiveWash(RenderShaderBuilder b,ShaderExpr<ShaderFloat> index)
    {
        var g=b.Graph;var zero=g.Constant(0f);
        return(g.Constant(new Vector2(.5f)),zero,zero,zero,g.Constant(1f),index,zero,
            g.Constant(Vector3.Zero,ShaderSemantic.WorldPosition));
    }

    internal BreakerFoamAuthoring(RenderAuthoringComposer c,TidalCoveScene scene,OceanGeometryComposition water,
        RenderHistory predeclaredHistory,WaterCoastMaterialComposition coast,CoastalFoamLayerField? foamLayer=null)
    {
        ArgumentNullException.ThrowIfNull(coast);
        // The coast source reads this completed history before generating water.
        // Contact writes its next value after final water; the delay breaks that
        // real dependency cycle without inventing a current-frame contact.
        var history=predeclaredHistory ?? throw new ArgumentNullException(nameof(predeclaredHistory));
        var state=c.Resources.StorageBuffer("breaker-detach",StateExtent);
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;
        var builtState=BreakerFoamLandingState.Build(c,scene,water,history,state);
        stateShader=builtState.Shader;stateTime=builtState.Time;statePhase=builtState.Phase;
        c.Compute(StatePass,state,stateShader);c.Resources.StoreHistory(history,state);
        ShaderExpr<ShaderFloat2> uv;ShaderExpr<ShaderFloat> group;
        ShaderOceanRenderedSurfaceSample anchor;ShaderExpr<ShaderFloat4> p,v,n;

        b=new(RenderShaderKind.Compute);g=b.Graph;uv=g.Input<ShaderFloat2>("uv");
        geometryTime=b.HistoryClockUniform("breakerTime",0);geometryPhase=b.HistoryClockUniform("breakerPhase",0);
        var stream=BreakerFoamGeometry.StreamExtent;
        var worldStream=BreakerFoamGeometry.PreviousWorldExtent;
        group=Group(b,uv,stream.Width,stream.Height,true);
        var currentState=b.Buffer("breakerState",state,TextureFilter.Nearest);
        p=g.LoadBufferTexel(currentState,Texel(b,group,0));v=g.LoadBufferTexel(currentState,Texel(b,group,1));n=g.LoadBufferTexel(currentState,Texel(b,group,2));
        var rawAge=g.Subtract(geometryPhase.Expression,Birth(b,group));
        Native(b,"breakerVertexIndex",ShaderValueType.Float,[new("uv",ShaderValueType.Float2)],$"floor((floor(uv.y*{stream.Height}.0)*{stream.Width}.0+floor(uv.x*{stream.Width}.0))/2.0)");
        var index=g.Call<ShaderFloat>("breakerVertexIndex",null,ShaderValue.From(uv));
        var layout=BreakerFoamGeometry.LocalLayout(b,index);var kind=BreakerFoamGeometry.PartKind(b,index);
        var siteAge=g.Subtract(rawAge,layout.BirthOffset);
        var geometryWashContext=foamLayer is null?CreateBodyWashContext(b,currentState,group,geometryTime.Expression):default;
        var wash=foamLayer is null
            ? BodyWash(b,geometryWashContext,coast,index,kind,siteAge)
            : InactiveWash(b,index);
        anchor=Anchor(b,water,group,geometryPhase.Expression,layout.OffsetX,layout.OffsetQ,wash.Parameter,wash.Mode);
        var peerLayout=BreakerFoamGeometry.LocalLayout(b,wash.PeerIndex);
        var peerSiteAge=g.Subtract(rawAge,peerLayout.BirthOffset);
        var peerWash=foamLayer is null
            ? BodyWash(b,geometryWashContext,coast,wash.PeerIndex,kind,peerSiteAge)
            : InactiveWash(b,index);
        var peerSurface=foamLayer is null?water.SampleRenderedSurface(b,peerWash.Parameter,"breakerPeerWater"):anchor;
        var linkLife=g.Multiply(g.Min(wash.Life,peerWash.Life),g.Min(wash.LinkKeep,peerWash.LinkKeep));
        var land=Landing(b,currentState,group,kind,geometryTime.Expression,water);
        var life=LandLife(b,Life(b,siteAge),land.Age,land.Valid,kind);
        life=g.Select(g.Less(g.Constant(.5f),wash.Mode),wash.Life,life);
        var effectiveAge=g.Select(g.Less(g.Constant(.5f),g.Component(n,3)),g.Add(DetachAge(b,group),g.Max(g.Subtract(geometryTime.Expression,g.Component(v,3)),g.Constant(0f))),rawAge);
        effectiveAge=g.Select(g.Less(g.Constant(.5f),wash.Mode),wash.Age,effectiveAge);
        var shape=foamLayer is null
            ? BreakerFoamGeometry.Shape(b,index,effectiveAge,life,anchor.Position,anchor.Normal,Xyz(b,p),Xyz(b,v),Xyz(b,n),land.Position,land.Normal,land.Age,land.Valid,
                wash.Spread,peerSurface.Position,peerSurface.Normal,wash.Mode,linkLife)
            : BreakerFoamGeometry.Shape(b,index,effectiveAge,life,anchor.Position,anchor.Normal,Xyz(b,p),Xyz(b,v),Xyz(b,n),land.Position,land.Normal,land.Age,land.Valid);
        Native(b,"breakerVertexPack",ShaderValueType.Float4,
            [new("uv",ShaderValueType.Float2),new("index",ShaderValueType.Float),new("p",ShaderValueType.Float3),new("n",ShaderValueType.Float3),new("life",ShaderValueType.Float),new("detach",ShaderValueType.Float),new("age",ShaderValueType.Float),new("detachAge",ShaderValueType.Float)],
            $"(floor(uv.x*{stream.Width}.0)-floor(floor(uv.x*{stream.Width}.0)/2.0)*2.0)<1.0?float4((life>0.0001&&((floor(index/{BreakerFoamGeometry.VerticesPerPart}.0)-floor(index/{BreakerFoamGeometry.VerticesPerGroup}.0)*{BreakerFoamGeometry.PartsPerGroup}.0)<{BreakerFoamGeometry.PartsPerGroup-2}.0||age<detachAge||detach==1.0))?p:float3(0.0,-5.0,0.0)+n*0.003,n.x):"
            +$"float4(n.yz,frac(index/{BreakerFoamGeometry.Sides}.0)+frac(floor(index/{BreakerFoamGeometry.VerticesPerPart}.0)*0.61803398875),floor((index-floor(index/{BreakerFoamGeometry.VerticesPerPart}.0)*{BreakerFoamGeometry.VerticesPerPart}.0)/{BreakerFoamGeometry.Sides}.0)/{BreakerFoamGeometry.Rings-1}.0+frac(floor(index/{BreakerFoamGeometry.VerticesPerPart}.0)*0.754877666))");
        // Literal proofs are checked by the builder; runtime values, arithmetic,
        // division and buffer loads keep their eager inline checks.
        ShaderExpr<ShaderFloat4> Pack(ShaderExpr<ShaderFloat3> position,ShaderExpr<ShaderFloat3> normal,ShaderExpr<ShaderFloat> visibleLife)
            =>g.Call<ShaderFloat4>("breakerVertexPack",null,ShaderValue.From(uv),ShaderValue.From(index),ShaderValue.From(position),ShaderValue.From(normal),ShaderValue.From(visibleLife),ShaderValue.From(g.Component(n,3)),ShaderValue.From(rawAge),ShaderValue.From(DetachAge(b,group)));
        var packed=Pack(shape.Position,shape.Normal,life);
        if(foamLayer is not null)
        {
            // Density wash now has its own water-indexed sheet. Retire the old
            // closed body cells after their crest lifecycle; children remain.
            var layerMode=g.Less(g.Constant(.5f),g.Select(g.Less(kind,g.Constant(.5f)),
                g.Select(g.Less(siteAge,g.Constant(1.50f)),g.Constant(0f),g.Constant(1f)),g.Constant(0f)));
            packed=g.When(layerMode,packed,()=>Pack(g.Add(g.Constant(new Vector3(0,-5,0)),g.Scale(shape.Normal,g.Constant(.003f))),shape.Normal,g.Constant(0f)));
        }
        g.ReuseComputeConstantProofs();
        geometryShader=b.Build("breakerFoamGeometry",packed);
        var vertices=c.Resources.StorageBuffer("breaker-vertices",BreakerFoamGeometry.StreamExtent,RenderBufferUsage.All|RenderBufferUsage.VertexRead);
        c.Compute(GeometryPass,vertices,geometryShader);c.Resources.GeometryVertices(BreakerFoamGeometry.MeshId,vertices,Bounds(scene));

        // Pair writes the current position history and the actual previous-world VS input.
        // Author epoch, birth support and completed-time continuity determine w; the
        // renderer also requires its completed camera/owner baseline before binding this.
        var worlds=c.Resources.NumericHistory("breaker-worlds",BreakerFoamGeometry.PreviousWorldExtent,new(0,0,0,-1));
        var current=c.Resources.StorageBuffer("breaker-worlds",BreakerFoamGeometry.PreviousWorldExtent);
        CurrentWorlds=current;
        var correspondence=c.Resources.StorageBuffer("breaker-previous-world",BreakerFoamGeometry.PreviousWorldExtent,RenderBufferUsage.All|RenderBufferUsage.VertexRead);
        b=new(RenderShaderKind.Compute);g=b.Graph;uv=g.Input<ShaderFloat2>("uv");
        motionTime=b.HistoryClockUniform("breakerTime",0);motionPhase=b.HistoryClockUniform("breakerPhase",0);
        Native(b,"breakerMotionIndex",ShaderValueType.Float,[new("uv",ShaderValueType.Float2)],$"floor(uv.y*{worldStream.Height}.0)*{worldStream.Width}.0+floor(uv.x*{worldStream.Width}.0)");
        index=g.Call<ShaderFloat>("breakerMotionIndex",null,ShaderValue.From(uv));
        Native(b,"breakerMotionGroup",ShaderValueType.Float,[new("i",ShaderValueType.Float)],$"floor(i/{BreakerFoamGeometry.VerticesPerGroup}.0)");
        group=g.Call<ShaderFloat>("breakerMotionGroup",null,ShaderValue.From(index));
        Native(b,"breakerVertexTexel",ShaderValueType.Float2,[new("i",ShaderValueType.Float)],$"float2((i*2.0-floor(i*2.0/{stream.Width}.0)*{stream.Width}.0),floor(i*2.0/{stream.Width}.0))");
        var position=g.LoadBufferTexel(b.Buffer("breakerVertices",vertices,TextureFilter.Nearest),g.Call<ShaderFloat2>("breakerVertexTexel",null,ShaderValue.From(index)));
        // Use exact integer addressing (normalised Sample would introduce rounding at row seams).
        Native(b,"breakerWorldTexel",ShaderValueType.Float2,[new("i",ShaderValueType.Float)],$"float2((i-floor(i/{worldStream.Width}.0)*{worldStream.Width}.0),floor(i/{worldStream.Width}.0))");
        var old=g.LoadBufferTexel(b.NumericHistory("breakerPreviousWorlds",worlds),g.Call<ShaderFloat2>("breakerWorldTexel",null,ShaderValue.From(index)));
        var priorState=b.NumericHistory("breakerPriorState",history);
        var priorAnchor=g.LoadBufferTexel(priorState,Texel(b,group,3));
        var priorEpoch=g.LoadBufferTexel(priorState,Texel(b,group,0));
        var nowDetach=g.LoadBufferTexel(b.Buffer("breakerMotionState",state,TextureFilter.Nearest),Texel(b,group,2));
        var age=g.Subtract(motionPhase.Expression,Birth(b,group));
        layout=BreakerFoamGeometry.LocalLayout(b,index);kind=BreakerFoamGeometry.PartKind(b,index);
        var motionState=b.Buffer("breakerLandingState",state,TextureFilter.Nearest);
        land=Landing(b,motionState,group,kind,motionTime.Expression);
        siteAge=g.Subtract(age,layout.BirthOffset);
        var motionWashContext=foamLayer is null?CreateBodyWashContext(b,motionState,group,motionTime.Expression):default;
        wash=foamLayer is null?BodyWash(b,motionWashContext,coast,index,kind,siteAge):InactiveWash(b,index);
        peerLayout=BreakerFoamGeometry.LocalLayout(b,wash.PeerIndex);
        peerSiteAge=g.Subtract(age,peerLayout.BirthOffset);
        peerWash=foamLayer is null?BodyWash(b,motionWashContext,coast,wash.PeerIndex,kind,peerSiteAge):InactiveWash(b,index);
        linkLife=g.Multiply(g.Min(wash.Life,peerWash.Life),g.Min(wash.LinkKeep,peerWash.LinkKeep));
        life=LandLife(b,Life(b,siteAge),land.Age,land.Valid,kind);
        life=g.Select(g.Less(g.Constant(.5f),wash.Mode),wash.Life,life);
        var motionTemplate=g.Call<ShaderFloat4>("breakerFoamTemplate",null,ShaderValue.From(index));
        var motionAddress=g.Call<ShaderFloat4>("breakerFoamBodyAddress",null,ShaderValue.From(g.Component(motionTemplate,3)));
        var linkPart=g.Less(g.Constant(4.5f),g.Component(motionAddress,1));
        var worldLife=g.Select(g.Less(g.Constant(.5f),wash.Mode),g.Select(linkPart,linkLife,life),life);
        if(foamLayer is not null)
        {
            var layerMode=g.Less(g.Constant(.5f),g.Select(g.Less(kind,g.Constant(.5f)),
                g.Select(g.Less(siteAge,g.Constant(1.50f)),g.Constant(0f),g.Constant(1f)),g.Constant(0f)));
            worldLife=g.Select(layerMode,g.Constant(0f),worldLife);
        }
        // Integer mode tags separate the crest and wash location generations. A new
        // wash anchor rejects the first Motion frame; following completed worlds match.
        Native(b,"breakerWorldRecord",ShaderValueType.Float4,[new("p",ShaderValueType.Float4),new("time",ShaderValueType.Float),new("life",ShaderValueType.Float),new("index",ShaderValueType.Float),new("detach",ShaderValueType.Float4),new("age",ShaderValueType.Float),new("detachAge",ShaderValueType.Float),new("wash",ShaderValueType.Float)],
            $"float4(p.xyz,life>0.0001&&((floor(index/{BreakerFoamGeometry.VerticesPerPart}.0)-floor(index/{BreakerFoamGeometry.VerticesPerGroup}.0)*{BreakerFoamGeometry.PartsPerGroup}.0)<{BreakerFoamGeometry.PartsPerGroup-2}.0||age<detachAge||detach.w==1.0)?2.0*(floor(time/7.5)+1.0)+wash:-1.0)");
        var record=g.Call<ShaderFloat4>("breakerWorldRecord",null,ShaderValue.From(position),ShaderValue.From(motionTime.Expression),ShaderValue.From(worldLife),ShaderValue.From(index),ShaderValue.From(nowDetach),ShaderValue.From(age),ShaderValue.From(DetachAge(b,group)),ShaderValue.From(wash.Mode));
        Native(b,"breakerMotionRecord",ShaderValueType.Float4,[new("old",ShaderValueType.Float4),new("current",ShaderValueType.Float4),new("last",ShaderValueType.Float4),new("epoch",ShaderValueType.Float4),new("time",ShaderValueType.Float)],
            "float4(old.xyz,old.w==current.w&&current.w>0.0&&epoch.w==floor(current.w*0.5)&&time>=last.w&&time-last.w<=0.10"
                +(foamLayer is null?"":"&&(current.w-floor(current.w*0.5)*2.0<0.5||(old.y>-4.0&&current.y>-4.0))")+"?1.0:-1.0)");
        var prior=g.Call<ShaderFloat4>("breakerMotionRecord",null,ShaderValue.From(old),ShaderValue.From(record),ShaderValue.From(priorAnchor),ShaderValue.From(priorEpoch),ShaderValue.From(motionTime.Expression));
        g.ReuseComputeConstantProofs();
        motionShader=b.BuildComputePair("breakerFoamMotion",new("world",record),new("previous",GeometryPreviousWorldAuthoring.CheckedRecord(b,prior)));
        c.ComputePair(MotionPass,motionShader,new("world",current),new("previous",correspondence));
        c.Resources.StoreHistory(worlds,current);
        c.Resources.GeometryPreviousWorld(BreakerFoamGeometry.MeshId,correspondence,scene.BreakerFoamObjectId);
    }
    internal IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {
        var phase=SurfPacketRecipe.PhaseSeconds(elapsed);
        yield return new("user-"+StatePass,stateShader.WithParameter(stateTime,elapsed).WithParameter(statePhase,phase));
        yield return new("user-"+GeometryPass,geometryShader.WithParameter(geometryTime,elapsed).WithParameter(geometryPhase,phase));
        yield return new("user-"+MotionPass,motionShader.WithParameter(motionTime,elapsed).WithParameter(motionPhase,phase));
    }
}
