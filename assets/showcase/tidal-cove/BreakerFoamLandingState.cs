using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Completed detach and two independently witnessed child landings.
/// Rows0..3 retain the original snapshot contract; rows4..7 hold contact P/time
/// and N/mode, rows8/9 retain ballistic child centres/time for the next segment.
/// Rows10/11 hold the corresponding water ParameterUv with w=1, or zero for ground/miss.
/// This samples the current water mesh and static ground, not a moving-mesh sweep.</summary>
internal static class BreakerFoamLandingState
{
    internal static readonly RenderBufferExtent Extent = new(8, 12);

    internal static (RenderShaderDefinition Shader, RenderShaderParameter<ShaderFloat> Time,
        RenderShaderParameter<ShaderFloat> Phase) Build(RenderAuthoringComposer c,
        TidalCoveScene scene, OceanGeometryComposition water, RenderHistory history, RenderStorageBuffer state)
    {
        ArgumentNullException.ThrowIfNull(c); ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(water); ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(state);
        if (history.Extent != Extent || history.ColorSpace != ShaderSemantic.None
            || state.Extent != Extent || state.Format != RenderBufferFormat.Rgba32Float
            || state.Lifetime != RenderResourceLifetime.Retained)
            throw new InvalidOperationException("BREAKER_LANDING_STATE_LAYOUT");
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        g.OutlineComputeValidation(); g.ReuseComputeConstantProofs();
        var time = b.HistoryClockUniform("breakerTime", 0); var phase = b.HistoryClockUniform("breakerPhase", 0);
        var uv = g.Input<ShaderFloat2>("uv"); var source = new ShaderSourceSpan("<BreakerFoamLandingState.Build>");
        void Native(string name, ShaderValueType type, ShaderNativeParameter[] parameters, string expression)
            => g.EnsureNative(new(name, type, ShaderSemantic.None, parameters, expression,
                [ShaderStage.Compute], ["float32"]) { Source = source with { Symbol = name } });
        ShaderExpr<ShaderFloat> F(float value) => g.Constant(value);
        var xAxis = g.Constant(Vector3.UnitX); var yAxis = g.Constant(Vector3.UnitY); var zAxis = g.Constant(Vector3.UnitZ);
        ShaderExpr<ShaderFloat3> Xyz(ShaderExpr<ShaderFloat4> value) => g.Components<ShaderFloat3>(value, 0, 1, 2);
        ShaderExpr<ShaderFloat3> World(ShaderExpr<ShaderFloat3> value)
            => g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX, ShaderSemantic.WorldPosition), g.Dot(value, xAxis)),
                g.Scale(g.Constant(Vector3.UnitY, ShaderSemantic.WorldPosition), g.Dot(value, yAxis))),
                g.Scale(g.Constant(Vector3.UnitZ, ShaderSemantic.WorldPosition), g.Dot(value, zAxis)));
        ShaderExpr<ShaderBool> Flag(ShaderExpr<ShaderFloat4> value, int index) => g.Less(F(.5f), g.Component(value, index));
        Native("breakerLandingIndex", ShaderValueType.Float4, [new("uv", ShaderValueType.Float2)],
            "float4(floor(uv.x*8.0),floor(uv.y*12.0),"
            + "floor(uv.y*12.0)<6.0||floor(uv.y*12.0)==8.0||floor(uv.y*12.0)==10.0?3.0:4.0,"
            + "floor(uv.y*12.0)-floor(floor(uv.y*12.0)/2.0)*2.0)");
        var index = g.Call<ShaderFloat4>("breakerLandingIndex", source, ShaderValue.From(uv));
        var group = g.Component(index, 0); var row = g.Component(index, 1); var kind = g.Component(index, 2);
        Native("breakerDetachAge", ShaderValueType.Float, [new("i", ShaderValueType.Float)],
            "0.62+0.06*frac(sin(i*12.9898+4.1)*43758.5453)");
        Native("breakerLife", ShaderValueType.Float, [new("age", ShaderValueType.Float)],
            "smoothstep(0.0,0.16,age)*(1.0-smoothstep(1.05,1.50,age))");
        var birth = BreakerFoamGeometry.BirthPhase(b, group);
        var detachAge = g.Call<ShaderFloat>("breakerDetachAge", source, ShaderValue.From(group));
        var rawAge = g.Subtract(phase.Expression, birth);
        var life = g.Call<ShaderFloat>("breakerLife", source, ShaderValue.From(rawAge));
        var anchorX = BreakerFoamGeometry.GroupAnchorX(b, group);
        ShaderExpr<ShaderFloat3> Rest(ShaderExpr<ShaderFloat> atPhase)
        {
            var path = SurfPacketRecipe.CrestPath(b, anchorX, atPhase);
            return g.Add(g.Scale(xAxis, anchorX), g.Scale(zAxis, g.Add(path.Z, F(-.10f))));
        }
        var anchor = water.SampleRenderedSurface(b, ContinuousCrestRecipe.Parameter(b, Rest(phase.Expression)), "breakerLandingWater");
        var previous = b.NumericHistory("breakerPreviousState", history);
        ShaderExpr<ShaderFloat4> Old(ShaderExpr<ShaderFloat> atRow)
            => g.LoadBufferTexel(previous, g.Add(g.Scale(g.Constant(Vector2.UnitX), group),
                g.Scale(g.Constant(Vector2.UnitY), atRow)));
        var oldP = Old(F(0)); var oldV = Old(F(1)); var oldN = Old(F(2)); var oldLast = Old(F(3));
        Native("breakerLandingDetachRecord", ShaderValueType.Float4,
            [new("row", ShaderValueType.Float), new("time", ShaderValueType.Float), new("phase", ShaderValueType.Float),
                new("birth", ShaderValueType.Float), new("detach", ShaderValueType.Float),
                new("current", ShaderValueType.Float3), new("normal", ShaderValueType.Float3),
                new("p", ShaderValueType.Float4), new("v", ShaderValueType.Float4),
                new("n", ShaderValueType.Float4), new("last", ShaderValueType.Float4)],
            "row==3.0?float4(current,time):"
            + "(p.w==floor(time/7.5)+1.0&&n.w==1.0&&time>=last.w&&time-last.w<=0.10?"
            + "(row==0.0?p:(row==1.0?v:n)):"
            + "(p.w==floor(time/7.5)+1.0&&time>last.w&&time-last.w<=0.10&&phase-birth>=detach"
            + "&&(last.w-7.5*floor(time/7.5))-birth<detach?"
            + "(row==0.0?float4(current,floor(time/7.5)+1.0):(row==1.0?"
            + "float4(clamp((current-last.xyz)/max(time-last.w,0.0001),float3(-2.0),float3(2.0))"
            + "+normal*0.45+float3(0.0,0.65,0.6),time):float4(normal,1.0))):"
            + "(row==0.0?float4(current,floor(time/7.5)+1.0):(row==1.0?"
            + "float4(0.0,0.0,0.0,time):float4(normal,0.0)))))");
        ShaderExpr<ShaderFloat4> Current(int slot) => g.Call<ShaderFloat4>("breakerLandingDetachRecord", source,
            ShaderValue.From(F(slot)), ShaderValue.From(time.Expression), ShaderValue.From(phase.Expression),
            ShaderValue.From(birth), ShaderValue.From(detachAge), ShaderValue.From(anchor.Position), ShaderValue.From(anchor.Normal),
            ShaderValue.From(oldP), ShaderValue.From(oldV), ShaderValue.From(oldN), ShaderValue.From(oldLast));
        var nowP = Current(0); var nowV = Current(1); var nowN = Current(2);
        var effectiveAge = g.Select(Flag(nowN, 3), g.Add(detachAge,
            g.Max(g.Subtract(time.Expression, g.Component(nowV, 3)), F(0))), rawAge);
        var child = BreakerFoamGeometry.ChildCenter(b, group, kind, effectiveAge, life,
            anchor.Position, anchor.Normal, Xyz(nowP), Xyz(nowV), Xyz(nowN));
        var isChild3 = g.Less(kind, F(3.5f));
        var oldLandP = Old(g.Select(isChild3, F(4), F(6)));
        var oldLandN = Old(g.Select(isChild3, F(5), F(7)));
        var oldChild = Old(g.Select(isChild3, F(8), F(9)));
        var oldLandUv = Old(g.Select(isChild3, F(10), F(11)));
        const string continuous = "p.w==floor(time/7.5)+1.0&&oldN.w==1.0&&nowN.w==1.0&&time>=last.w&&time-last.w<=0.10";
        Native("breakerLandingFlags", ShaderValueType.Float4,
            [new("row", ShaderValueType.Float), new("time", ShaderValueType.Float),
                new("p", ShaderValueType.Float4), new("oldN", ShaderValueType.Float4), new("nowN", ShaderValueType.Float4),
                new("last", ShaderValueType.Float4), new("oldChild", ShaderValueType.Float4),
                new("child", ShaderValueType.Float3), new("capture", ShaderValueType.Float4),
                new("land", ShaderValueType.Float4), new("life", ShaderValueType.Float), new("chart", ShaderValueType.Float4)],
            "land.w==0.0||land.w==1.0||land.w==2.0?float4("
            + "((row>=4.0&&row<=7.0)||(row>=10.0&&row<=11.0))&&" + continuous
            + "&&time>last.w&&oldChild.w==last.w&&time>oldChild.w&&time-oldChild.w<=0.10"
            + "&&land.w==0.0&&time-capture.w>0.12&&life>0.0001&&child.y<oldChild.y?1.0:0.0,"
            + continuous + "&&(land.w==1.0||land.w==2.0)?1.0:0.0,"
            + "p.w==floor(time/7.5)+1.0&&time==last.w?1.0:0.0,"
            + continuous + "&&time>last.w&&land.w==1.0&&chart.w==1.0?1.0:0.0):float4(asfloat(2143289344))");
        var flags = g.Call<ShaderFloat4>("breakerLandingFlags", source,
            ShaderValue.From(row), ShaderValue.From(time.Expression), ShaderValue.From(oldP), ShaderValue.From(oldN),
            ShaderValue.From(nowN), ShaderValue.From(oldLast), ShaderValue.From(oldChild), ShaderValue.From(child),
            ShaderValue.From(nowV), ShaderValue.From(oldLandN), ShaderValue.From(life), ShaderValue.From(oldLandUv));
        var active = Flag(flags, 0); var keep = Flag(flags, 1); var pause = Flag(flags, 2);
        var followWater = Flag(flags, 3);
        var start = g.Subtract(Xyz(oldChild), g.Constant(new Vector3(0, .035f, 0)));
        var end = g.Subtract(child, g.Constant(new Vector3(0, .035f, 0)));
        Native("breakerLandingCapturePhase", ShaderValueType.Float,
            [new("capture", ShaderValueType.Float), new("time", ShaderValueType.Float)], "capture-7.5*floor(time/7.5)");
        var capturePhase = g.Call<ShaderFloat>("breakerLandingCapturePhase", source,
            ShaderValue.From(g.Component(nowV, 3)), ShaderValue.From(time.Expression));
        var waterContact = BreakerFoamContact.Sample(b, water,
            ContinuousCrestRecipe.Parameter(b, Rest(capturePhase)), start, end, active);

        var terrain = WorldTerrainHeightAuthoring.BindAtlas(b, scene.Ground, scene.SeabedLookup, 256, 96);
        var noHit = g.Constant(new Vector4(0, 1, 0, 2));
        Native("breakerLandingGroundCross", ShaderValueType.Bool,
            [new("start", ShaderValueType.Float3), new("end", ShaderValueType.Float3),
                new("startHeight", ShaderValueType.Float), new("endHeight", ShaderValueType.Float),
                new("minimum", ShaderValueType.Float2), new("maximum", ShaderValueType.Float2)],
            "all(start.xz>=minimum)&&all(start.xz<=maximum)&&all(end.xz>=minimum)&&all(end.xz<=maximum)"
            + "&&start.y>=startHeight&&end.y<=endHeight&&end.y<start.y");
        Native("breakerLandingGroundBracket", ShaderValueType.Float4,
            [new("range", ShaderValueType.Float4), new("middle", ShaderValueType.Float), new("gap", ShaderValueType.Float)],
            "gap>0.0?float4(middle,range.y,0.0,0.0):float4(range.x,middle,0.0,0.0)");
        // Sequential conditional folds: the water gather has completed before
        // the independent ground bisection is declared. Neither loop nests another.
        var groundContact = g.When(active, noHit, () =>
        {
            var startHeight = terrain.SampleHeightOnly(World(start)); var endHeight = terrain.SampleHeightOnly(World(end));
            var crossing = g.Call<ShaderBool>("breakerLandingGroundCross", source,
                ShaderValue.From(start), ShaderValue.From(end), ShaderValue.From(startHeight), ShaderValue.From(endHeight),
                ShaderValue.From(g.Constant(scene.Ground.Domain.Origin)),
                ShaderValue.From(g.Constant(scene.Ground.Domain.Origin + scene.Ground.Domain.Size)));
            return g.When(crossing, noHit, () =>
            {
                var bracket = g.FoldRange(7, g.Constant(new Vector4(0, 1, 0, 0)), (_, range) =>
                {
                    var middle = g.Scale(g.Add(g.Component(range, 0), g.Component(range, 1)), F(.5f));
                    var point = g.Lerp(start, end, middle);
                    var gap = g.Subtract(g.Dot(point, yAxis), terrain.SampleHeightOnly(World(point)));
                    return g.Call<ShaderFloat4>("breakerLandingGroundBracket", source,
                        ShaderValue.From(range), ShaderValue.From(middle), ShaderValue.From(gap));
                }, source);
                var t = g.Component(bracket, 1); var point = g.Lerp(start, end, t);
                var gradient = terrain.SampleWithGradient(World(point)).WorldGradient;
                var normal = g.Add(g.Add(g.Scale(xAxis, g.Scale(g.Dot(gradient, xAxis), F(-1))), yAxis),
                    g.Scale(zAxis, g.Scale(g.Dot(gradient, zAxis), F(-1))));
                normal = g.Scale(normal, g.Pow(g.Max(g.Dot(normal, normal), F(1e-12f)), F(-.5f)));
                return g.Compose(normal, t);
            }, source);
        }, source);
        var useGround = g.Less(g.Component(groundContact, 3), g.Component(waterContact.NormalAndT, 3));
        var nearest = g.Select(useGround, groundContact, waterContact.NormalAndT);
        var hit = g.Less(g.Component(nearest, 3), F(2));
        var tHit = g.Min(g.Component(nearest, 3), F(1));
        var pointHit = g.Lerp(start, end, tHit);
        var timeHit = g.Add(g.Component(oldChild, 3),
            g.Multiply(g.Subtract(time.Expression, g.Component(oldChild, 3)), tHit));
        var newLandP = g.Select(hit, g.Compose(pointHit, timeHit), g.Constant(Vector4.Zero));
        var newLandN = g.Select(hit, g.Compose(Xyz(nearest), g.Select(useGround, F(2), F(1))), g.Constant(Vector4.Zero));
        Native("breakerLandingWaterUv", ShaderValueType.Float4,
            [new("uv", ShaderValueType.Float2), new("valid", ShaderValueType.Float)],
            "valid==1.0?float4(uv,0.0,1.0):float4(0.0)");
        var waterHit = g.Select(useGround, F(0), g.Select(hit, F(1), F(0)));
        var newLandUv = g.Call<ShaderFloat4>("breakerLandingWaterUv", source,
            ShaderValue.From(waterContact.ParameterUv), ShaderValue.From(waterHit));
        // Keep the witnessed UV and contact clock, while publishing a completed
        // current surface position for next frame's Coast source. This avoids
        // emitting repeatedly from the original fixed world contact point.
        var heldUv = g.Select(followWater, g.Components<ShaderFloat2>(oldLandUv, 0, 1), g.Constant(new Vector2(.5f)));
        var heldWater = water.SampleRenderedSurface(b, heldUv, "breakerHeldWater");
        var heldP = g.Select(followWater, g.Compose(heldWater.Position, g.Component(oldLandP, 3)), oldLandP);
        var heldN = g.Select(followWater, g.Compose(heldWater.Normal, g.Component(oldLandN, 3)), oldLandN);
        var landP = g.Select(keep, heldP, newLandP); var landN = g.Select(keep, heldN, newLandN);
        var landUv = g.Select(keep, oldLandUv, newLandUv);
        var childRecord = g.Select(pause, oldChild, g.Compose(child, time.Expression));
        var baseRecord = g.Select(g.Less(row, F(.5f)), nowP,
            g.Select(g.Less(row, F(1.5f)), nowV,
                g.Select(g.Less(row, F(2.5f)), nowN, g.Compose(anchor.Position, time.Expression))));
        var contactRecord = g.Select(g.Less(g.Component(index, 3), F(.5f)), landP, landN);
        var result = g.Select(g.Less(row, F(4)), baseRecord,
            g.Select(g.Less(row, F(8)), contactRecord,
                g.Select(g.Less(row, F(10)), childRecord, landUv)));
        return (b.Build("breakerDetachState", result), time, phase);
    }
}
