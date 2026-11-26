using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public static partial class GpuParticleEffectAuthoring
{
    private static (ShaderExpr<ShaderFloat3> Right,ShaderExpr<ShaderFloat3> Up,ShaderExpr<ShaderFloat3> Normal) Basis(ShaderGraphBuilder g)
    {
        var center=RenderViewShader.Reconstruct(g,g.Constant(new Vector2(.5f)),g.Constant(.5f)).WorldPosition;
        var rightPoint=RenderViewShader.Reconstruct(g,g.Constant(new Vector2(.75f,.5f)),g.Constant(.5f)).WorldPosition;
        var upPoint=RenderViewShader.Reconstruct(g,g.Constant(new Vector2(.5f,.25f)),g.Constant(.5f)).WorldPosition;
        Native(g,"effectBasisDirection",ShaderValueType.Float3,[P("a",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("b",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"normalize(a-b)",ShaderSemantic.WorldDirection);
        var right=g.Call<ShaderFloat3>("effectBasisDirection",Source,ShaderValue.From(rightPoint),ShaderValue.From(center));
        var uncorrected=g.Call<ShaderFloat3>("effectBasisDirection",Source,ShaderValue.From(upPoint),ShaderValue.From(center));
        Native(g,"effectBasisUp",ShaderValueType.Float3,[P("up",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("right",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],"normalize(up-right*dot(up,right))",ShaderSemantic.WorldDirection);
        var up=g.Call<ShaderFloat3>("effectBasisUp",Source,ShaderValue.From(uncorrected),ShaderValue.From(right));
        Native(g,"effectFacing",ShaderValueType.Float3,[P("right",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("up",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("incident",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],"dot(cross(right,up),incident)<0.0?normalize(cross(right,up)):-normalize(cross(right,up))",ShaderSemantic.WorldNormal);
        var normal=g.Call<ShaderFloat3>("effectFacing",Source,ShaderValue.From(right),ShaderValue.From(up),ShaderValue.From(RenderViewShader.IncidentDirection(g,center)));return(right,up,normal);
    }
    private static ShaderExpr<ShaderFloat> Age(ShaderGraphBuilder g,ShaderExpr<ShaderFloat4> birth,ShaderExpr<ShaderFloat4> velocity,ShaderExpr<ShaderFloat4> header,float lifetime)
    {
        Native(g,"effectAge",ShaderValueType.Float,[P("birth",ShaderValueType.Float4),P("velocity",ShaderValueType.Float4),P("header",ShaderValueType.Float4),P("life",ShaderValueType.Float)],"velocity.w>0.0?clamp((header.x-birth.w)/life,0.0,1.0):1.0");
        return g.Call<ShaderFloat>("effectAge",Source,ShaderValue.From(birth),ShaderValue.From(velocity),ShaderValue.From(header),ShaderValue.From(g.Constant(lifetime)));
    }
    private static ShaderExpr<ShaderFloat3> Center(ShaderGraphBuilder g,ShaderExpr<ShaderFloat4> birth,ShaderExpr<ShaderFloat4> velocity,
        ShaderExpr<ShaderFloat> age,GpuBillboardParticleOptions options,int count,Vector3 dead)
    {
        Native(g,"effectCenter",ShaderValueType.Float3,[P("birth",ShaderValueType.Float4),P("velocity",ShaderValueType.Float4),P("age",ShaderValueType.Float),P("life",ShaderValueType.Float),P("gravity",ShaderValueType.Float3),P("dead",ShaderValueType.Float3)],
            "velocity.w>0.0?birth.xyz+velocity.xyz*(age*life)+gravity*(0.5*age*age*life*life):dead",ShaderSemantic.WorldPosition);
        var center=g.Call<ShaderFloat3>("effectCenter",Source,ShaderValue.From(birth),ShaderValue.From(velocity),ShaderValue.From(age),ShaderValue.From(g.Constant(options.Emitter.LifetimeSeconds)),ShaderValue.From(g.Constant(options.Emitter.Gravity)),ShaderValue.From(g.Constant(dead)));
        if(options.Shape is not null)
        {
            var generation=LocalGeneration(g,Lane(g,velocity,3),count);center=GpuBillboardShapeAuthoring.Center(g,center,age,generation,options,birth);
            Native(g,"effectDeadCenter",ShaderValueType.Float3,[P("center",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("velocity",ShaderValueType.Float4),P("dead",ShaderValueType.Float3)],"velocity.w>0.0?center:dead",ShaderSemantic.WorldPosition);
            center=g.Call<ShaderFloat3>("effectDeadCenter",Source,ShaderValue.From(center),ShaderValue.From(velocity),ShaderValue.From(g.Constant(dead)));
        }
        return center;
    }
    private static ShaderExpr<ShaderFloat> Radius(ShaderGraphBuilder g,ShaderExpr<ShaderFloat> age,GpuBillboardParticleOptions options)
    {
        if(options.Shape is not null)return GpuBillboardShapeAuthoring.Radius(g,age,options);
        Native(g,"effectRadius",ShaderValueType.Float,[P("age",ShaderValueType.Float),P("size",ShaderValueType.Float2)],"age<1.0?size.x*0.707106781*(size.y+(1.0-size.y)*age):0.0");
        return g.Call<ShaderFloat>("effectRadius",Source,ShaderValue.From(age),ShaderValue.From(g.Constant(new Vector2(options.Emitter.Radius,options.InitialSizeFraction))));
    }
    private static void BuildGeometry(RenderAuthoringComposer c,string id,string meshId,GpuParticleEffectComposition effect,RenderHistory previousPacket,RenderHistory previousState)
    {
        var options=effect.Options;var r=c.Resources;var extent=options.StateExtent;effect.Centers=r.StorageBuffer(id+"-centers",extent);effect.Keys=r.StorageBuffer(id+"-keys",extent);
        effect.PreviousShape=r.StorageBuffer(id+"-previous-shape",extent);effect.Correspondence=r.StorageBuffer(id+"-correspondence",extent);
        effect.Ranks=r.StorageBuffer(id+"-ranks",extent);effect.SortedSlots=r.StorageBuffer(id+"-sorted-slots",extent);
        effect.Vertices=r.StorageBuffer(id+"-vertices",options.VertexExtent,RenderBufferUsage.All|RenderBufferUsage.VertexRead);
        var b=EffectShader(options,RenderShaderKind.Compute);var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");var slot=Element(g,uv,extent);
        var birth=g.Sample(b.Buffer("effectBirths",effect.Births,TextureFilter.Nearest),uv,g.Constant(0f));var velocity=g.Sample(b.Buffer("effectVelocities",effect.Velocities,TextureFilter.Nearest),uv,g.Constant(0f));
        var packet=b.Buffer("effectPacket",effect.Packet,TextureFilter.Nearest);var age=g.Constant(1f);var center=g.Constant(options.DeadPosition,ShaderSemantic.WorldPosition);
        for(int e=0;e<options.Emitters.Count;e++)
        {
            var geometry=options.Emitters[e].Geometry;var header=g.Sample(packet,g.Constant(PacketUv((e+1)*32,options.PacketExtent)),g.Constant(0f));var currentAge=Age(g,birth,velocity,header,geometry.Emitter.LifetimeSeconds);
            var value=Center(g,birth,velocity,currentAge,geometry,options.Emitters.Count,options.DeadPosition);
            age=Pick(g,slot,options.SlotOffset(e),geometry.Emitter.Capacity,currentAge,age,ShaderValueType.Float);
            center=Pick(g,slot,options.SlotOffset(e),geometry.Emitter.Capacity,value,center,ShaderValueType.Float3,ShaderSemantic.WorldPosition);
        }
        Native(g,"effectCenterRecord",ShaderValueType.Float4,[P("center",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("age",ShaderValueType.Float)],"float4(center,age)");
        Native(g,"effectKey",ShaderValueType.Float4,[P("center",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("eye",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("slot",ShaderValueType.Float),P("velocity",ShaderValueType.Float4),P("age",ShaderValueType.Float)],"float4(dot(center-eye,-normal),slot,velocity.w,velocity.w>0.0&&age<1.0?1.0:0.0)");
        var key=g.Call<ShaderFloat4>("effectKey",Source,ShaderValue.From(center),ShaderValue.From(RenderViewShader.Eye(g)),ShaderValue.From(Basis(g).Normal),ShaderValue.From(slot),ShaderValue.From(velocity),ShaderValue.From(age));
        c.ComputePair(id+"-keys",b.BuildComputePair("sharedEffectKeys",new("centers",g.Call<ShaderFloat4>("effectCenterRecord",Source,ShaderValue.From(center),ShaderValue.From(age))),new("keys",key)),new("centers",effect.Centers),new("keys",effect.Keys));

        b=EffectShader(options,RenderShaderKind.Compute);g=b.Graph;uv=g.Input<ShaderFloat2>("uv");slot=Element(g,uv,extent);
        birth=g.Sample(b.Buffer("effectBirths",effect.Births,TextureFilter.Nearest),uv,g.Constant(0f));velocity=g.Sample(b.Buffer("effectVelocities",effect.Velocities,TextureFilter.Nearest),uv,g.Constant(0f));
        packet=b.Buffer("effectPacket",effect.Packet,TextureFilter.Nearest);var oldPacket=b.NumericHistory("effectOldPacket",previousPacket,TextureFilter.Nearest);var oldState=b.NumericHistory("effectOldState",previousState,TextureFilter.Nearest);
        var common=g.Sample(packet,g.Constant(PacketUv(0,options.PacketExtent)),g.Constant(0f));var oldCommon=g.Sample(oldPacket,g.Constant(PacketUv(0,options.PacketExtent)),g.Constant(0f));
        Native(g,"effectPackedTexel",ShaderValueType.Float2,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2),P("lane",ShaderValueType.Float)],"floor(uv*extent)*float2(2.0,1.0)+float2(lane,0.0)");
        ShaderExpr<ShaderFloat4> Previous(float lane)=>g.LoadBufferTexel(oldState,g.Call<ShaderFloat2>("effectPackedTexel",Source,ShaderValue.From(uv),ShaderValue.From(g.Constant(new Vector2(extent.Width,extent.Height))),ShaderValue.From(g.Constant(lane))));
        var oldBirth=Previous(0);var oldVelocity=Previous(1);var shape=g.Constant(new Vector4(options.DeadPosition,0));var correspondence=g.Constant(Vector4.Zero);
        Native(g,"effectPreviousShape",ShaderValueType.Float4,[P("center",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("radius",ShaderValueType.Float),P("velocity",ShaderValueType.Float4)],"float4(center,velocity.w>0.0?radius:0.0)");
        Native(g,"effectCorrespondence",ShaderValueType.Float4,[P("birth",ShaderValueType.Float4),P("velocity",ShaderValueType.Float4),P("oldBirth",ShaderValueType.Float4),P("oldVelocity",ShaderValueType.Float4),P("header",ShaderValueType.Float4),P("oldHeader",ShaderValueType.Float4),P("common",ShaderValueType.Float4),P("oldCommon",ShaderValueType.Float4),P("age",ShaderValueType.Float),P("limits",ShaderValueType.Float2)],
            "float4(velocity.w>0.0&&velocity.w==oldVelocity.w&&birth.w==oldBirth.w&&header.y==oldHeader.y&&common.y==oldCommon.y&&header.x>=oldHeader.x&&header.x-oldHeader.x<=limits.y&&oldHeader.x>=oldBirth.w&&age<1.0&&header.x-birth.w<limits.x?1.0:0.0,velocity.w,age,oldHeader.x)");
        for(int e=0;e<options.Emitters.Count;e++)
        {
            var geometry=options.Emitters[e].Geometry;var header=g.Sample(packet,g.Constant(PacketUv((e+1)*32,options.PacketExtent)),g.Constant(0f));var oldHeader=g.Sample(oldPacket,g.Constant(PacketUv((e+1)*32,options.PacketExtent)),g.Constant(0f));
            var oldAge=Age(g,oldBirth,oldVelocity,oldHeader,geometry.Emitter.LifetimeSeconds);var oldCenter=Center(g,oldBirth,oldVelocity,oldAge,geometry,options.Emitters.Count,options.DeadPosition);
            var value=g.Call<ShaderFloat4>("effectPreviousShape",Source,ShaderValue.From(oldCenter),ShaderValue.From(Radius(g,oldAge,geometry)),ShaderValue.From(oldVelocity));
            var corr=g.Call<ShaderFloat4>("effectCorrespondence",Source,ShaderValue.From(birth),ShaderValue.From(velocity),ShaderValue.From(oldBirth),ShaderValue.From(oldVelocity),ShaderValue.From(header),ShaderValue.From(oldHeader),ShaderValue.From(common),ShaderValue.From(oldCommon),ShaderValue.From(oldAge),ShaderValue.From(g.Constant(new Vector2(geometry.Emitter.LifetimeSeconds,geometry.Emitter.MaximumDeltaSeconds))));
            shape=Pick(g,slot,options.SlotOffset(e),geometry.Emitter.Capacity,value,shape,ShaderValueType.Float4);
            correspondence=Pick(g,slot,options.SlotOffset(e),geometry.Emitter.Capacity,corr,correspondence,ShaderValueType.Float4);
        }
        c.ComputePair(id+"-previous",b.BuildComputePair("sharedEffectPrevious",new("shape",shape),new("correspondence",correspondence)),new("shape",effect.PreviousShape),new("correspondence",effect.Correspondence));

        if(options.Blend==ForwardMaterialBlend.Additive)
        {
            b=EffectShader(options,RenderShaderKind.Compute);g=b.Graph;uv=g.Input<ShaderFloat2>("uv");
            var original=g.Sample(b.Buffer("effectKeys",effect.Keys,TextureFilter.Nearest),uv,g.Constant(0f));
            Native(g,"effectAdditiveOrder",ShaderValueType.Float4,[P("key",ShaderValueType.Float4)],"float4(key.yzw,1.0)");
            Native(g,"effectAdditiveRank",ShaderValueType.Float4,[P("key",ShaderValueType.Float4)],"float4(key.y,key.yzw)");
            c.ComputePair(id+"-order",b.BuildComputePair("sharedEffectAdditiveOrder",
                new("ranks",g.Call<ShaderFloat4>("effectAdditiveRank",Source,ShaderValue.From(original))),
                new("slots",g.Call<ShaderFloat4>("effectAdditiveOrder",Source,ShaderValue.From(original)))),
                new("ranks",effect.Ranks),new("slots",effect.SortedSlots));
        }
        else if(options.TotalCapacity>GpuParticleEffectOptions.MaximumCapacity)
            GpuBillboardParticleAuthoring.BuildBitonicSort(c,id,effect.Keys,effect.Ranks,effect.SortedSlots);
        else
            BuildCompatibilitySort(c,id,effect,extent);

        b=EffectShader(options,RenderShaderKind.Compute);g=b.Graph;uv=g.Input<ShaderFloat2>("uv");var element=Element(g,uv,options.VertexExtent);
        var orderTexture=b.Buffer("effectOrder",effect.SortedSlots,TextureFilter.Nearest);
        var centerTexture=b.Buffer("effectCenters",effect.Centers,TextureFilter.Nearest);
        ShaderExpr<ShaderFloat4> order,data;
        if(extent.Height==1)
        {
            Native(g,"effectOrderUv",ShaderValueType.Float2,[P("element",ShaderValueType.Float),P("width",ShaderValueType.Float)],"float2((floor(element/8.0)+0.5)/width,0.5)");
            order=g.Sample(orderTexture,g.Call<ShaderFloat2>("effectOrderUv",Source,ShaderValue.From(element),ShaderValue.From(g.Constant((float)extent.Width))),g.Constant(0f));
            Native(g,"effectSourceUv",ShaderValueType.Float2,[P("order",ShaderValueType.Float4),P("width",ShaderValueType.Float)],"float2((order.x+0.5)/width,0.5)");
            data=g.Sample(centerTexture,g.Call<ShaderFloat2>("effectSourceUv",Source,ShaderValue.From(order),ShaderValue.From(g.Constant((float)extent.Width))),g.Constant(0f));
        }
        else
        {
            Native(g,"effectRankAtVertex",ShaderValueType.Float,[P("element",ShaderValueType.Float)],"floor(element/8.0)");
            var rank=g.Call<ShaderFloat>("effectRankAtVertex",Source,ShaderValue.From(element));
            order=g.Sample(orderTexture,SlotUv(g,rank,extent,ShaderStage.Compute),g.Constant(0f));
            data=g.Sample(centerTexture,SlotUv(g,Lane(g,order,0),extent,ShaderStage.Compute),g.Constant(0f));
        }
        Native(g,"effectCorner",ShaderValueType.Float2,[P("element",ShaderValueType.Float)],"float2(frac(floor(element/2.0)/4.0)*4.0==1.0||frac(floor(element/2.0)/4.0)*4.0==2.0?1.0:0.0,frac(floor(element/2.0)/4.0)*4.0>=2.0?1.0:0.0)");
        var corner=g.Call<ShaderFloat2>("effectCorner",Source,ShaderValue.From(element));var ageNow=Lane(g,data,3);var originalSlot=Lane(g,order,0);var generationNow=LocalGeneration(g,Lane(g,order,1),options.Emitters.Count);
        var radius=g.Constant(0f);var shapeCorner=g.Constant(Vector2.Zero);
        Native(g,"effectDefaultCorner",ShaderValueType.Float2,[P("corner",ShaderValueType.Float2)],"corner*2.0-1.0");
        for(int e=0;e<options.Emitters.Count;e++)
        {
            var geometry=options.Emitters[e].Geometry;var currentRadius=Radius(g,ageNow,geometry);
            var currentCorner=geometry.Shape is not null?GpuBillboardShapeAuthoring.Corner(g,corner,GpuBillboardShapeAuthoring.Rotation(g,ageNow,generationNow,geometry),geometry):g.Call<ShaderFloat2>("effectDefaultCorner",Source,ShaderValue.From(corner));
            radius=Pick(g,originalSlot,options.SlotOffset(e),geometry.Emitter.Capacity,currentRadius,radius,ShaderValueType.Float);
            shapeCorner=Pick(g,originalSlot,options.SlotOffset(e),geometry.Emitter.Capacity,currentCorner,shapeCorner,ShaderValueType.Float2);
        }
        var basis=Basis(g);
        Native(g,"effectVertex",ShaderValueType.Float4,[P("element",ShaderValueType.Float),P("data",ShaderValueType.Float4),P("corner",ShaderValueType.Float2),P("shapeCorner",ShaderValueType.Float2),P("radius",ShaderValueType.Float),P("right",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("up",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],
            "frac(element/2.0)*2.0<0.5?float4(data.xyz+(shapeCorner.x*right+shapeCorner.y*up)*radius,normal.x):float4(normal.yz,float2(floor(element/8.0)*2.0+corner.x,corner.y))");
        c.Compute(id+"-billboards",effect.Vertices,b.Build("sharedEffectVertices",g.Call<ShaderFloat4>("effectVertex",Source,ShaderValue.From(element),ShaderValue.From(data),ShaderValue.From(corner),ShaderValue.From(shapeCorner),ShaderValue.From(radius),ShaderValue.From(basis.Right),ShaderValue.From(basis.Up),ShaderValue.From(basis.Normal))));
        r.GeometryVertices(meshId,effect.Vertices,options.GeometryBounds);
    }

    private static ShaderExpr<ShaderFloat2> SlotUv(ShaderGraphBuilder g,ShaderExpr<ShaderFloat> slot,RenderBufferExtent extent,ShaderStage stage)
    {
        Native(g,"effectSlotUv",ShaderValueType.Float2,[P("slot",ShaderValueType.Float),P("extent",ShaderValueType.Float2)],
            "(float2(slot-extent.x*floor(slot/extent.x),floor(slot/extent.x))+0.5)/extent",stage:stage);
        return g.Call<ShaderFloat2>("effectSlotUv",Source,ShaderValue.From(slot),
            ShaderValue.From(g.Constant(new Vector2(extent.Width,extent.Height))));
    }

    private static void BuildCompatibilitySort(RenderAuthoringComposer c,string id,GpuParticleEffectComposition effect,RenderBufferExtent extent)
    {
        var options=effect.Options;
        var b=EffectShader(options,RenderShaderKind.Compute);var g=b.Graph;g.OutlineComputeValidation();var uv=g.Input<ShaderFloat2>("uv");var sampled=b.Buffer("effectKeys",effect.Keys,TextureFilter.Nearest);
        Native(g,"effectOwnTexel",ShaderValueType.Float2,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2)],"floor(uv*extent)");
        var own=g.LoadBufferTexel(sampled,g.Call<ShaderFloat2>("effectOwnTexel",Source,ShaderValue.From(uv),ShaderValue.From(g.Constant(new Vector2(extent.Width,extent.Height)))));var rank=g.Constant(0f);
        Native(g,"effectBefore",ShaderValueType.Float,[P("a",ShaderValueType.Float4),P("other",ShaderValueType.Float4)],"other.w>a.w||(other.w==a.w&&(a.w>0.0?(other.x>a.x||(other.x==a.x&&other.y<a.y)):other.y<a.y))?1.0:0.0");
        for(int i=0;i<options.TotalCapacity;i++)rank=g.Add(rank,g.Call<ShaderFloat>("effectBefore",Source,ShaderValue.From(own),ShaderValue.From(g.LoadBufferTexel(sampled,g.Constant(new Vector2(i,0))))));
        Native(g,"effectRankRecord",ShaderValueType.Float4,[P("rank",ShaderValueType.Float),P("key",ShaderValueType.Float4)],"float4(rank,key.yzw)");
        c.Compute(id+"-rank",effect.Ranks,b.Build("sharedEffectRank",g.Call<ShaderFloat4>("effectRankRecord",Source,ShaderValue.From(rank),ShaderValue.From(own))));
        b=EffectShader(options,RenderShaderKind.Compute);g=b.Graph;g.OutlineComputeValidation();uv=g.Input<ShaderFloat2>("uv");sampled=b.Buffer("effectRanks",effect.Ranks,TextureFilter.Nearest);var wanted=Element(g,uv,extent);var selected=g.Constant(new Vector4(-1,0,0,0));
        Native(g,"effectInvert",ShaderValueType.Float4,[P("wanted",ShaderValueType.Float),P("rank",ShaderValueType.Float4),P("previous",ShaderValueType.Float4)],"rank.x==wanted?float4(rank.y,rank.z,rank.w,1.0):previous");
        for(int i=0;i<options.TotalCapacity;i++)selected=g.Call<ShaderFloat4>("effectInvert",Source,ShaderValue.From(wanted),ShaderValue.From(g.LoadBufferTexel(sampled,g.Constant(new Vector2(i,0)))),ShaderValue.From(selected));
        c.Compute(id+"-order",effect.SortedSlots,b.Build("sharedEffectOrder",selected));
    }
}
