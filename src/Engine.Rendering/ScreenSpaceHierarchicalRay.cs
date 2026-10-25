using System.Numerics;
namespace Engine.Rendering;

public sealed record ShaderHierarchicalRay(ShaderScreenReflection Reflection,ShaderExpr<ShaderFloat4> Statistics)
{ public ShaderExpr<ShaderFloat4>? IntervalStatistics {get;init;} }

/// <summary>Bounded dyadic traversal of the reference march lattice. Only proven-empty same-cell spans are skipped.
/// Endpoints are valid in a convex frustum with positive clip W; their projected segment remains inside the cell.
/// Occupied intervals are opt-in and require conservative corner depth bounds including the preceding lattice point.
/// Fine candidates and first-bracket refinement stay unchanged.</summary>
public static class ScreenSpaceHierarchicalRay
{
    public static ShaderHierarchicalRay Trace(ShaderGraphBuilder g,ShaderSampled2D donor,ShaderSampled2D depth,
        ShaderViewSurface receiver,ShaderExpr<ShaderFloat3> normal,ShaderExpr<ShaderFloat3> direction,
        ShaderExpr<ShaderFloat> maximum,ShaderExpr<ShaderFloat> thickness,IReadOnlyList<ShaderScreenDepthLevel> levels,
        int steps=16,int refinements=4,bool occupiedDepthSkip=false,ShaderExpr<ShaderBool>? occupiedEnabled=null,ShaderExpr<ShaderBool>? hierarchyEnabled=null,ShaderExpr<ShaderBool>? precomputedEnabled=null)
    {
        if(steps is not(8 or 16)||refinements is <1 or >8||levels.Count<1||levels.Any(l=>!l.IsRenderRelative))throw new RenderContractException("SCREEN_RAY_TRAVERSAL_SETTINGS");
        var precomputed=levels[0].HasViewDepthBounds;
        if(levels.Any(l=>l.HasViewDepthBounds!=precomputed)||precomputed&&!occupiedDepthSkip)throw new RenderContractException("SCREEN_RAY_TRAVERSAL_DEPTH_SPACE");
        void F(string n,ShaderValueType type,ShaderSemantic semantic,ShaderNativeParameter[] args,string expr)
            =>g.EnsureNative(new(n,type,semantic,args,expr,[ShaderStage.Compute],["float32"]){Source=new("<ScreenSpaceWorldRay>",Symbol:n)});
        F("worldRayOrigin",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),new("t",ShaderValueType.Float)],"p+n*t*.5");
        F("worldRayPoint",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection),new("t",ShaderValueType.Float)],"p+d*t");
        F("worldRayHit",ShaderValueType.Bool,ShaderSemantic.None,[new("ray",ShaderValueType.Float),new("scene",ShaderValueType.Float),new("t",ShaderValueType.Float),new("thickness",ShaderValueType.Float)],"t>thickness*2&&ray>=scene&&ray-scene<=thickness");
        F("worldRaySettings",ShaderValueType.Float,ShaderSemantic.None,[new("maximum",ShaderValueType.Float),new("thickness",ShaderValueType.Float)],"maximum>0&&thickness>0&&thickness<maximum?1.0:asfloat(2143289344)");
        F("worldRaySpanCell",ShaderValueType.Bool,ShaderSemantic.None,[new("a",ShaderValueType.Float2),new("b",ShaderValueType.Float2),new("s",ShaderValueType.Float2),new("scale",ShaderValueType.Float)],"all(floor(a*round(1/s)/scale)==floor(b*round(1/s)/scale))&&all(frac(a*round(1/s)/scale)*scale>1)&&all(frac(a*round(1/s)/scale)*scale<scale-1)&&all(frac(b*round(1/s)/scale)*scale>1)&&all(frac(b*round(1/s)/scale)*scale<scale-1)");
        maximum=g.Multiply(maximum,g.Divide(g.Call<ShaderFloat>("worldRaySettings",null,ShaderValue.From(maximum),ShaderValue.From(thickness)),g.Constant(1f)));
        var origin=g.Call<ShaderFloat3>("worldRayOrigin",null,ShaderValue.From(receiver.WorldPosition),ShaderValue.From(normal),ShaderValue.From(thickness));
        ShaderViewDepthProjection Project(ShaderExpr<ShaderFloat> t)=>RenderViewShader.ProjectWithDepth(g,g.Call<ShaderFloat3>("worldRayPoint",null,ShaderValue.From(origin),ShaderValue.From(direction),ShaderValue.From(t)));
        ShaderExpr<ShaderFloat> Distance(int i)=>g.Scale(maximum,g.Constant((float)i/steps));
        // One projection per lattice point, shared across dyadic tests and fine candidates.
        var lattice=Enumerable.Range(0,steps+1).Select(i=>Project(Distance(i))).ToArray();
        ShaderExpr<ShaderFloat> C(ShaderExpr<ShaderFloat4> s,int i)=>g.Component(s,i);
        ShaderExpr<ShaderBool> Hit(ShaderViewDepthProjection r,ShaderViewSurface s,ShaderExpr<ShaderFloat> t)=>g.And(r.Valid,g.And(s.Valid,g.Call<ShaderBool>("worldRayHit",null,ShaderValue.From(r.ViewDepth),ShaderValue.From(s.ViewDepth),ShaderValue.From(t),ShaderValue.From(thickness))));
        ShaderExpr<ShaderFloat4> Visit(int start,int count,int depthLevel,ShaderExpr<ShaderFloat4> state)
        {
            var active=g.And(receiver.Valid,g.Equal(C(state,0),g.Constant(0f)));
            return g.When(active,state,()=>
            {
                if(count==1)
                {
                    var t=Distance(start);var r=lattice[start];
                    return g.When(r.Valid,state,()=>
                    {
                        var surface=RenderViewShader.Reconstruct(g,RenderViewShader.TexelUv(g,r.Uv),g.SampleDepth(depth,r.Uv));
                        return g.When(surface.Valid,state,()=>{
                        var prev=lattice[start-1];var crossing=g.And(prev.Valid,g.And(surface.Valid,g.And(g.Less(prev.ViewDepth,surface.ViewDepth),g.Not(g.Less(r.ViewDepth,surface.ViewDepth)))));
                        var bracket=g.And(g.Less(C(state,1),g.Constant(0f)),crossing);
                        return g.Vector4(g.Select(Hit(r,surface,t),t,C(state,0)),g.Select(bracket,Distance(start-1),C(state,1)),g.Select(bracket,t,C(state,2)),C(state,3));});
                    });
                }
                var next=state;ShaderExpr<ShaderBool> skip=g.Constant(false);
                if(count>=4)
                {
                    var a=lattice[start];var z=lattice[start+count-1];var size=RenderViewShader.TexelSize(g);
                    ShaderExpr<ShaderBool> Same(ShaderScreenDepthLevel level)=>g.Call<ShaderBool>("worldRaySpanCell",null,ShaderValue.From(a.Uv),ShaderValue.From(z.Uv),ShaderValue.From(size),ShaderValue.From(g.Constant((float)(1<<level.Level))));
                    var allowed=g.And(a.Valid,g.And(z.Valid,Same(levels[0])));
                    if(occupiedDepthSkip&&hierarchyEnabled is {} enabled)allowed=g.And(enabled,allowed);
                    var query=g.When(allowed,g.Constant(0f),()=>
                    {
                        if(occupiedDepthSkip)
                        {
                            var chosenDepth=levels[Math.Min(count>=8?1:2,levels.Count-1)];var fine=Same(chosenDepth);
                            ShaderExpr<ShaderFloat4> Read(ShaderScreenDepthLevel l)=>precomputed?ScreenDepthViewHierarchy.SampleView(g,l.Resource,a.Uv,l.Level):ScreenDepthHierarchy.SampleView(g,l.Resource,a.Uv,l.Level).Record;
                            var r=g.When(fine,g.Constant(new Vector4(1,1,0,0)),()=>Read(chosenDepth));
                            r=g.When(g.Not(fine),r,()=>Read(levels[0]));
                            var any=precomputed?g.Less(C(r,0),g.Constant(1f)):g.Less(g.Constant(.5f),C(r,2));
                            var range=new ShaderDepthRange(r,C(r,0),C(r,1),any,precomputed?g.Less(C(r,1),g.Constant(1f)):g.Less(g.Constant(.5f),C(r,3)));
                            // Cheap rejection only: every accepted skip still needs the full corner/linear-depth proof.
                            var outside=g.Or(g.Less(g.Max(a.DeviceDepth,z.DeviceDepth),range.Minimum),g.Less(range.Maximum,g.Min(a.DeviceDepth,z.DeviceDepth)));
                            ShaderExpr<ShaderBool>? cached=precomputed?(precomputedEnabled??g.Constant(true)):null;
                            var legacyCondition=g.And(outside,g.And(any,occupiedEnabled??g.Constant(true)));
                            if(precomputed)legacyCondition=g.And(g.Not(cached!.Value),legacyCondition);
                            var separated=g.When(legacyCondition,g.Constant(false),()=>ScreenSpaceRayDepthInterval.CanSkip(g,a.Uv,g.Select(fine,g.Constant((float)(1<<chosenDepth.Level)),g.Constant((float)(1<<levels[0].Level))),range,a,z,thickness,lattice[start-1]));
                            if(precomputed){var old=separated;separated=g.When(g.And(cached!.Value,g.And(any,occupiedEnabled??g.Constant(true))),old,()=>ScreenSpaceRayDepthInterval.CanSkipView(g,C(r,2),C(r,3),a,z,thickness,lattice[start-1]));}
                            var interval=g.Select(separated,g.Constant((float)count),g.Constant(0f));
                            var totalSkipped=g.Select(g.Not(any),g.Constant((float)count),interval);
                            return g.Add(g.Constant(64f),g.Add(totalSkipped,g.Scale(interval,g.Constant(1024f))));
                        }
                        var q=g.Constant(0f);
                        // Two choices per span keep the bounded shader below the package cap.
                        // Longer spans prefer the middle grid, four-point spans prefer the fine grid.
                        var preferred=levels[Math.Min(count>=8?1:2,levels.Count-1)];
                        foreach(var level in new[]{preferred,levels[0]})
                        {
                            var prior=q;
                            q=g.When(g.Equal(prior,g.Constant(0f)),prior,()=>
                            {
                                var contained=level==levels[0]?g.Constant(true):Same(level);
                                return g.When(contained,g.Constant(0f),()=>
                                {
                                    var range=ScreenDepthHierarchy.SampleView(g,level.Resource,a.Uv,level.Level);
                                    return g.Add(g.Constant(64f),g.Select(range.AnySurface,g.Constant(0f),g.Constant((float)count)));
                                });
                            });
                        }
                        return q;
                    });
                    next=g.Vector4(C(state,0),C(state,1),C(state,2),g.Add(C(state,3),query));skip=g.Less(g.Constant(64f),query);
                }
                var held=next;
                return g.When(g.Not(skip),held,()=>Visit(start+count/2,count/2,depthLevel+1,Visit(start,count/2,depthLevel+1,held)));
            });
        }
        var result=Visit(1,steps,0,g.Constant(new Vector4(0,-1,0,0)));
        var coarse=C(result,0);var bracket=g.Not(g.Less(C(result,1),g.Constant(0f)));
        var bounds=g.When(bracket,g.Vector2(C(result,1),C(result,2)),()=>
        {
            var lo=C(result,1);var hi=C(result,2);
            for(int i=0;i<refinements;i++)
            {
                var mid=g.Scale(g.Add(lo,hi),g.Constant(.5f));var r=Project(mid);
                var front=g.When(r.Valid,g.Constant(true),()=>{var s=RenderViewShader.Reconstruct(g,RenderViewShader.TexelUv(g,r.Uv),g.SampleDepth(depth,r.Uv));return g.Or(g.Not(s.Valid),g.Less(r.ViewDepth,s.ViewDepth));});
                lo=g.Select(front,mid,lo);hi=g.Select(front,hi,mid);
            }
            return g.Vector2(lo,hi);
        });
        var finalDistance=g.When(bracket,coarse,()=>
        {
            var t=g.Component(bounds,1);var r=Project(t);
            return g.When(r.Valid,coarse,()=>{var s=RenderViewShader.Reconstruct(g,RenderViewShader.TexelUv(g,r.Uv),g.SampleDepth(depth,r.Uv));return g.Select(g.And(Hit(r,s,t),g.Or(g.Equal(coarse,g.Constant(0f)),g.Less(t,coarse))),t,coarse);});
        });
        var found=g.Less(g.Constant(0f),finalDistance);var uv=Project(finalDistance).Uv;
        var rgb=g.Rgb(g.SampleWhen(donor,uv,g.Constant(0f),found,g.Constant(Vector4.Zero,ShaderSemantic.LinearColor)));
        var packed=C(result,3);ShaderExpr<ShaderFloat>? occupied=null;
        if(occupiedDepthSkip){occupied=g.Floor(g.Scale(packed,g.Constant(1f/1024)));packed=g.Subtract(packed,g.Scale(occupied.Value,g.Constant(1024f)));}
        var queries=g.Floor(g.Scale(packed,g.Constant(1f/64)));var skipped=g.Subtract(occupiedDepthSkip?packed:C(result,3),g.Scale(queries,g.Constant(64f)));
        var last=g.Select(g.Less(g.Constant(0f),coarse),g.Floor(g.Add(g.Scale(g.Divide(coarse,maximum),g.Constant((float)steps)),g.Constant(.5f))),g.Constant((float)steps));
        var stats=g.Select(receiver.Valid,g.Vector4(skipped,g.Subtract(last,skipped),queries,g.Subtract(g.Constant((float)steps),last)),g.Constant(Vector4.Zero));
        var answer=new ShaderHierarchicalRay(new(rgb,found,g.Select(found,g.Constant(1f),g.Constant(0f)),uv,finalDistance),stats);
        return occupiedDepthSkip?answer with{IntervalStatistics=g.Select(receiver.Valid,g.Vector4(occupied!.Value,g.Subtract(skipped,occupied.Value),queries,g.Subtract(g.Constant((float)steps),last)),g.Constant(Vector4.Zero))}:answer;
    }
}
