using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Bounded sorted sprite consumer for the finite emitter. No hidden per-particle CPU work.</summary>
public sealed record GpuBillboardParticleOptions
{
    public const int MaximumSortedCapacity=128;
    /// <summary>Opt into the GPU sort network above the default capacity. Composition also requires DeviceBudget.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public RenderBudgetPolicy? DeviceBudget { get; init; }
    public GpuParticleEmitterOptions Emitter {get;init;}=new(){Capacity=64,Rate=12,LifetimeSeconds=6,Radius=.6f,
        Origin=new(0,.15f,0),OriginMinimum=new(-2,0,-2),OriginMaximum=new(2,3,2),
        Velocity=new(0,.4f,0),VelocitySpread=new(.2f,.1f,.2f),Gravity=Vector3.Zero};
    public int AtlasColumns {get;init;}=4;
    public int AtlasRows {get;init;}=4;
    public float InitialSizeFraction {get;init;}=.4f;
    public float FadeInFraction {get;init;}=.08f;
    public float FadeOutFraction {get;init;}=.25f;
    /// <summary>Opt-in age-driven interpolated atlas and coverage. UV explicitly carries sorted rank/local corner;
    /// use the matching field-backed SpriteMaterial overload. The default retains the original vertex/atlas contract.</summary>
    public bool InterpolatedAppearance {get;init;}
    /// <summary>Generate prior stable-slot shape/correspondence for explicit transparent Temporal. Requires packed emitter state.</summary>
    public bool TemporalAppearance {get;init;}
    /// <summary>Explicit analytic life shape. The matching GpuBillboardAppearanceAuthoring material reconstructs its previous rotated point.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GpuBillboardShapeOptions? Shape {get;init;}
    /// <summary>Conservative all-Camera bounds, including aspect/rotation and twice the absolute sway amplitude.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public RenderGeometryBounds GeometryBounds
    {
        get
        {
            Validate();var bounds=Emitter.Bounds;if(Shape is not{} shape)return bounds;
            float sphere=Emitter.Radius*.707106781f*shape.SizeOverLife.MaximumValue*shape.Aspect.Length();
            var extra=new Vector3(MathF.Max(0,sphere-Emitter.Radius))+2*Vector3.Abs(shape.SwayAmplitude);
            if(shape.CurlFlow is{} flow)extra+=flow.MaximumDisplacement(Emitter.LifetimeSeconds);
            var pad=extra*.00001f+new Vector3(.0001f);var lo=bounds.Minimum-extra-pad;var hi=bounds.Maximum+extra+pad;
            return new(new(MathF.BitDecrement(lo.X),MathF.BitDecrement(lo.Y),MathF.BitDecrement(lo.Z)),
                new(MathF.BitIncrement(hi.X),MathF.BitIncrement(hi.Y),MathF.BitIncrement(hi.Z)));
        }
    }
    public void Validate()
    {
        if(Emitter is null)throw new RenderContractException("GPU_BILLBOARD_OPTIONS");Emitter.Validate();
        if(Emitter.Capacity>MaximumSortedCapacity&&DeviceBudget is null||AtlasColumns is <1 or >8||AtlasRows is <1 or >8
            ||!float.IsFinite(InitialSizeFraction)||InitialSizeFraction is <.01f or >1
            ||!float.IsFinite(FadeInFraction)||FadeInFraction is <.001f or >.25f
            ||!float.IsFinite(FadeOutFraction)||FadeOutFraction is <.001f or >.5f)
            throw new RenderContractException("GPU_BILLBOARD_OPTIONS");
        if (Emitter.Capacity > MaximumSortedCapacity) DeviceBudget!.ValidateInput(Emitter.Capacity * (4 * 32L + 6 * 4L));
        if(TemporalAppearance&&(!InterpolatedAppearance||!Emitter.PackStateHistory))throw new RenderContractException("GPU_BILLBOARD_TEMPORAL_OPTIONS");
        Shape?.Validate();if(Shape is not null&&!InterpolatedAppearance)throw new RenderContractException("GPU_BILLBOARD_SHAPE_APPEARANCE_REQUIRED");
        if(Emitter.BirthPath is{} path&&Shape?.CurlFlow is not null)
        {
            // The new combined recipe must keep every translated/noisy birth inside the published curl-flow domain.
            // OffsetBounds includes control-hull arithmetic padding; no new restriction is applied to either legacy path.
            var offsets=path.OffsetBounds;
            var lo=Emitter.OriginMinimum+offsets.Minimum-Emitter.SpawnExtent;
            var hi=Emitter.OriginMaximum+offsets.Maximum+Emitter.SpawnExtent;
            if(lo.X< -1e6f||lo.Y< -1e6f||lo.Z< -1e6f||hi.X>1e6f||hi.Y>1e6f||hi.Z>1e6f)
                throw new RenderContractException("GPU_BILLBOARD_BIRTH_PATH_FLOW_RANGE");
        }
    }
}

public sealed class GpuBillboardParticleComposition
{
    public GpuParticleEmitterComposition Emitter {get;}
    public RenderStorageBuffer Centers {get;}
    public RenderStorageBuffer Keys {get;}
    public RenderStorageBuffer Ranks {get;}
    public RenderStorageBuffer SortedSlots {get;}
    public RenderStorageBuffer? PreviousShape {get;internal init;}
    public RenderStorageBuffer? Correspondence {get;internal init;}
    internal GpuBillboardParticleComposition(GpuParticleEmitterComposition emitter,RenderStorageBuffer centers,
        RenderStorageBuffer keys,RenderStorageBuffer ranks,RenderStorageBuffer slots)
    {Emitter=emitter;Centers=centers;Keys=keys;Ranks=ranks;SortedSlots=slots;}
    public RenderShaderDefinition WithFrame(GpuParticleEmitterFrame frame)=>Emitter.WithFrame(frame);
}

/// <summary>Public Compute/Buffer composition. Sort uses ranking up to 128 slots and an explicit DeviceBudget bitonic network above that.
/// Camera basis and depth are runtime-owned View inputs, including Camera roll.</summary>
public static partial class GpuBillboardParticleAuthoring
{
    private static readonly ShaderSourceSpan Source=new("<GpuBillboardParticleAuthoring>");
    private static ShaderNativeParameter P(string name,ShaderValueType type,ShaderSemantic semantic=ShaderSemantic.None)=>new(name,type,semantic);
    private static void Native(ShaderGraphBuilder g,string name,ShaderValueType type,ShaderNativeParameter[] args,
        string expression,ShaderSemantic semantic=ShaderSemantic.None,ShaderStage stage=ShaderStage.Compute)
        =>g.EnsureNative(new(name,type,semantic,args,expression,[stage],["float32"]){Source=Source with{Symbol=name}});
    private static Vector2 Texel(int index,RenderBufferExtent extent)=>new((index%extent.Width+.5f)/extent.Width,(index/extent.Width+.5f)/extent.Height);
    private static ShaderExpr<ShaderFloat> Element(ShaderGraphBuilder g,ShaderExpr<ShaderFloat2> uv,RenderBufferExtent extent)
    {
        Native(g,"spriteElement",ShaderValueType.Float,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2)],
            "floor(uv.x*extent.x)+floor(uv.y*extent.y)*extent.x");
        return g.Call<ShaderFloat>("spriteElement",Source,ShaderValue.From(uv),ShaderValue.From(g.Constant(new Vector2(extent.Width,extent.Height))));
    }
    private static (ShaderExpr<ShaderFloat3> Right,ShaderExpr<ShaderFloat3> Up,ShaderExpr<ShaderFloat3> Normal) Basis(ShaderGraphBuilder g)
    {
        var center=RenderViewShader.Reconstruct(g,g.Constant(new Vector2(.5f)),g.Constant(.5f)).WorldPosition;
        var rightPoint=RenderViewShader.Reconstruct(g,g.Constant(new Vector2(.75f,.5f)),g.Constant(.5f)).WorldPosition;
        var upPoint=RenderViewShader.Reconstruct(g,g.Constant(new Vector2(.5f,.25f)),g.Constant(.5f)).WorldPosition;
        Native(g,"spriteBasisDirection",ShaderValueType.Float3,[P("a",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("b",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
            "normalize(a-b)",ShaderSemantic.WorldDirection);
        var right=g.Call<ShaderFloat3>("spriteBasisDirection",Source,ShaderValue.From(rightPoint),ShaderValue.From(center));
        var uncorrectedUp=g.Call<ShaderFloat3>("spriteBasisDirection",Source,ShaderValue.From(upPoint),ShaderValue.From(center));
        Native(g,"spriteOrthonormalUp",ShaderValueType.Float3,[P("up",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("right",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],
            "normalize(up-right*dot(up,right))",ShaderSemantic.WorldDirection);
        var up=g.Call<ShaderFloat3>("spriteOrthonormalUp",Source,ShaderValue.From(uncorrectedUp),ShaderValue.From(right));
        Native(g,"spriteFacing",ShaderValueType.Float3,[P("right",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("up",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("incident",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],
            "dot(cross(right,up),incident)<0.0?normalize(cross(right,up)):-normalize(cross(right,up))",ShaderSemantic.WorldNormal);
        var normal=g.Call<ShaderFloat3>("spriteFacing",Source,ShaderValue.From(right),ShaderValue.From(up),ShaderValue.From(RenderViewShader.IncidentDirection(g,center)));
        return(right,up,normal);
    }
    public static ForwardMesh CreateMesh(string meshId,GpuBillboardParticleOptions options)
    {
        options.Validate();var vertices=new ForwardVertex[options.Emitter.Capacity*4];var indices=new uint[options.Emitter.Capacity*6];
        Vector2[] corners=[new(0,0),new(1,0),new(1,1),new(0,1)];
        for(int slot=0;slot<options.Emitter.Capacity;slot++)
        {
            for(int i=0;i<4;i++)vertices[slot*4+i]=new(options.Emitter.Origin,Vector3.UnitZ,corners[i]);
            uint first=(uint)(slot*4);uint[] triangles=[first,first+1,first+2,first,first+2,first+3];triangles.CopyTo(indices,slot*6);
        }
        string hash=Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(vertices.AsSpan()).ToArray().Concat(MemoryMarshal.AsBytes(indices.AsSpan()).ToArray()).ToArray()));
        return new(meshId,vertices,indices,hash,"GpuBillboardParticleAuthoring.CreateMesh");
    }
    public static GpuBillboardParticleComposition BuildEmitter(RenderAuthoringComposer composer,string id,string meshId,
        GpuBillboardParticleOptions options,GpuParticleEmitterFrame initialFrame)
    {
        ArgumentNullException.ThrowIfNull(composer);
        options.Validate();RenderStorageBuffer? centers=null,keys=null,ranks=null,slots=null,previousShape=null,correspondence=null;
        bool useBitonic = options.Emitter.Capacity > GpuBillboardParticleOptions.MaximumSortedCapacity;
        if (useBitonic)
        {
            var budget = composer.Resources.SceneScaleBudget ?? throw new RenderContractException("GPU_BILLBOARD_DEVICE_BUDGET_REQUIRED");
            budget.ValidateInput(options.Emitter.Capacity * (4 * 32L + 6 * 4L));
        }
        var emitter=GpuParticleEmitterAuthoring.BuildEmitterWithGeometry(composer,id,meshId,options.Emitter,initialFrame,(c,state)=>
        {
            var e=state.Options.StateExtent;var r=c.Resources;
            centers=r.StorageBuffer(id+"-centers",e);keys=r.StorageBuffer(id+"-keys",e);
            ranks=r.StorageBuffer(id+"-ranks",e);slots=r.StorageBuffer(id+"-sorted-slots",e);
            var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");
            var birth=g.Sample(b.Buffer("births",state.Births,TextureFilter.Nearest),uv,g.Constant(0f));
            var velocity=g.Sample(b.Buffer("velocities",state.Velocities,TextureFilter.Nearest),uv,g.Constant(0f));
            var header=g.Sample(b.Buffer("packet",state.Packet,TextureFilter.Nearest),g.Constant(new Vector2(.5f/8)),g.Constant(0f));
            Native(g,"spriteAge",ShaderValueType.Float,[P("birth",ShaderValueType.Float4),P("velocity",ShaderValueType.Float4),P("header",ShaderValueType.Float4),P("life",ShaderValueType.Float)],
                "velocity.w>0.0?clamp((header.x-birth.w)/life,0.0,1.0):1.0");
            var age=g.Call<ShaderFloat>("spriteAge",Source,ShaderValue.From(birth),ShaderValue.From(velocity),ShaderValue.From(header),ShaderValue.From(g.Constant(state.Options.LifetimeSeconds)));
            Native(g,"spriteCenter",ShaderValueType.Float3,[P("birth",ShaderValueType.Float4),P("velocity",ShaderValueType.Float4),P("age",ShaderValueType.Float),P("life",ShaderValueType.Float),P("gravity",ShaderValueType.Float3),P("origin",ShaderValueType.Float3)],
                "velocity.w>0.0?birth.xyz+velocity.xyz*(age*life)+gravity*(0.5*age*age*life*life):origin",ShaderSemantic.WorldPosition);
            var center=g.Call<ShaderFloat3>("spriteCenter",Source,ShaderValue.From(birth),ShaderValue.From(velocity),ShaderValue.From(age),
                ShaderValue.From(g.Constant(state.Options.LifetimeSeconds)),ShaderValue.From(g.Constant(state.Options.Gravity)),ShaderValue.From(g.Constant(state.Options.Origin)));
            if(options.Shape is not null)center=GpuBillboardShapeAuthoring.Center(g,center,age,GpuBillboardShapeAuthoring.Generation(g,velocity),options,birth);
            Native(g,"spriteCenterRecord",ShaderValueType.Float4,[P("center",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("age",ShaderValueType.Float)],"float4(center,age)");
            var record=g.Call<ShaderFloat4>("spriteCenterRecord",Source,ShaderValue.From(center),ShaderValue.From(age));
            Native(g,"spriteKey",ShaderValueType.Float4,[P("center",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("eye",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("slot",ShaderValueType.Float),P("velocity",ShaderValueType.Float4),P("age",ShaderValueType.Float)],
                "float4(dot(center-eye,-normal),slot,velocity.w,velocity.w>0.0&&age<1.0?1.0:0.0)");
            var key=g.Call<ShaderFloat4>("spriteKey",Source,ShaderValue.From(center),ShaderValue.From(RenderViewShader.Eye(g)),ShaderValue.From(Basis(g).Normal),
                ShaderValue.From(Element(g,uv,e)),ShaderValue.From(velocity),ShaderValue.From(age));
            c.ComputePair(id+"-keys",b.BuildComputePair("spriteKeys",new("centers",record),new("keys",key)),new("centers",centers),new("keys",keys));

            if(options.TemporalAppearance)
            {
                previousShape=r.StorageBuffer(id+"-previous-shape",e);correspondence=r.StorageBuffer(id+"-correspondence",e);
                b=new(RenderShaderKind.Compute);g=b.Graph;uv=g.Input<ShaderFloat2>("uv");
                var currentBirth=g.Sample(b.Buffer("currentBirths",state.Births,TextureFilter.Nearest),uv,g.Constant(0f));
                var currentVelocity=g.Sample(b.Buffer("currentVelocities",state.Velocities,TextureFilter.Nearest),uv,g.Constant(0f));
                var currentHeader=g.Sample(b.Buffer("currentPacket",state.Packet,TextureFilter.Nearest),g.Constant(new Vector2(.5f/8)),g.Constant(0f));
                var previousHeader=g.Sample(b.NumericHistory("previousPacket",state.PreviousPacket!,TextureFilter.Nearest),g.Constant(new Vector2(.5f/8)),g.Constant(0f));
                var prior=b.NumericHistory("previousState",state.PreviousState!,TextureFilter.Nearest);
                Native(g,"spritePriorTexel",ShaderValueType.Float2,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2),P("channel",ShaderValueType.Float)],
                    "floor(uv*extent)*float2(2.0,1.0)+float2(channel,0.0)");
                ShaderExpr<ShaderFloat4> Previous(float channel)=>g.LoadBufferTexel(prior,g.Call<ShaderFloat2>("spritePriorTexel",Source,
                    ShaderValue.From(uv),ShaderValue.From(g.Constant(new Vector2(e.Width,e.Height))),ShaderValue.From(g.Constant(channel))));
                var oldBirth=Previous(0);var oldVelocity=Previous(1);
                Native(g,"spritePriorAge",ShaderValueType.Float,[P("birth",ShaderValueType.Float4),P("header",ShaderValueType.Float4),P("life",ShaderValueType.Float)],
                    "clamp((header.x-birth.w)/life,0.0,1.0)");
                var oldAge=g.Call<ShaderFloat>("spritePriorAge",Source,ShaderValue.From(oldBirth),ShaderValue.From(previousHeader),ShaderValue.From(g.Constant(state.Options.LifetimeSeconds)));
                Native(g,"spritePriorShape",ShaderValueType.Float4,[P("birth",ShaderValueType.Float4),P("velocity",ShaderValueType.Float4),P("age",ShaderValueType.Float),P("life",ShaderValueType.Float),P("gravity",ShaderValueType.Float3),P("size",ShaderValueType.Float2),P("origin",ShaderValueType.Float3)],
                    "velocity.w>0.0?float4(birth.xyz+velocity.xyz*(age*life)+gravity*(0.5*age*age*life*life),size.x*0.707106781*(size.y+(1.0-size.y)*age)):float4(origin,0.0)");
                var shape=g.Call<ShaderFloat4>("spritePriorShape",Source,ShaderValue.From(oldBirth),ShaderValue.From(oldVelocity),ShaderValue.From(oldAge),ShaderValue.From(g.Constant(state.Options.LifetimeSeconds)),
                    ShaderValue.From(g.Constant(state.Options.Gravity)),ShaderValue.From(g.Constant(new Vector2(state.Options.Radius,options.InitialSizeFraction))),ShaderValue.From(g.Constant(state.Options.Origin)));
                if(options.Shape is not null)
                {
                    var displacement=GpuBillboardShapeAuthoring.Sway(g,oldAge,GpuBillboardShapeAuthoring.Generation(g,oldVelocity),options);
                    var priorRadius=GpuBillboardShapeAuthoring.Radius(g,oldAge,options);
                    Native(g,"spriteAnalyticPriorShape",ShaderValueType.Float4,[P("shape",ShaderValueType.Float4),P("sway",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("radius",ShaderValueType.Float)],
                        "float4(shape.xyz+sway,shape.w>0.0?radius:0.0)");
                    shape=g.Call<ShaderFloat4>("spriteAnalyticPriorShape",Source,ShaderValue.From(shape),ShaderValue.From(displacement),ShaderValue.From(priorRadius));
                    if(options.Shape.CurlFlow is not null)
                    {
                        var flow=GpuParticleCurlFlowAuthoring.Displacement(g,oldBirth,oldAge,options);
                        Native(g,"spriteFlowPriorShape",ShaderValueType.Float4,[P("shape",ShaderValueType.Float4),P("flow",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],
                            "float4(shape.xyz+(shape.w>0.0?flow:float3(0.0)),shape.w)");
                        shape=g.Call<ShaderFloat4>("spriteFlowPriorShape",Source,ShaderValue.From(shape),ShaderValue.From(flow));
                    }
                }
                Native(g,"spriteCorrespondence",ShaderValueType.Float4,[P("birth",ShaderValueType.Float4),P("velocity",ShaderValueType.Float4),P("oldBirth",ShaderValueType.Float4),P("oldVelocity",ShaderValueType.Float4),P("header",ShaderValueType.Float4),P("oldHeader",ShaderValueType.Float4),P("age",ShaderValueType.Float),P("limits",ShaderValueType.Float2)],
                    "float4(velocity.w>0.0&&velocity.w==oldVelocity.w&&birth.w==oldBirth.w&&header.y==oldHeader.y&&header.x>=oldHeader.x&&header.x-oldHeader.x<=limits.y&&oldHeader.x>=oldBirth.w&&age<1.0&&header.x-birth.w<limits.x?1.0:0.0,velocity.w,age,oldHeader.x)");
                var valid=g.Call<ShaderFloat4>("spriteCorrespondence",Source,ShaderValue.From(currentBirth),ShaderValue.From(currentVelocity),ShaderValue.From(oldBirth),ShaderValue.From(oldVelocity),ShaderValue.From(currentHeader),ShaderValue.From(previousHeader),
                    ShaderValue.From(oldAge),ShaderValue.From(g.Constant(new Vector2(state.Options.LifetimeSeconds,state.Options.MaximumDeltaSeconds))));
                c.ComputePair(id+"-previous",b.BuildComputePair("spritePrevious",new("shape",shape),new("correspondence",valid)),new("shape",previousShape),new("correspondence",correspondence));
            }

            if (useBitonic) BuildBitonicSort(c, id, keys, ranks, slots);
            else
            {
                b=new(RenderShaderKind.Compute);g=b.Graph;g.OutlineComputeValidation();uv=g.Input<ShaderFloat2>("uv");var sampled=b.Buffer("keys",keys,TextureFilter.Nearest);
                Native(g,"spriteOwnTexel",ShaderValueType.Float2,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2)],"floor(uv*extent)");
                var ownTexel=g.Call<ShaderFloat2>("spriteOwnTexel",Source,ShaderValue.From(uv),ShaderValue.From(g.Constant(new Vector2(e.Width,e.Height))));
                var own=g.LoadBufferTexel(sampled,ownTexel);var rank=g.Constant(0f);
                Native(g,"spriteBefore",ShaderValueType.Float,[P("a",ShaderValueType.Float4),P("other",ShaderValueType.Float4)],
                    "other.w>a.w||(other.w==a.w&&(a.w>0.0?(other.x>a.x||(other.x==a.x&&other.y<a.y)):other.y<a.y))?1.0:0.0");
                for(int i=0;i<state.Options.Capacity;i++)rank=g.Add(rank,g.Call<ShaderFloat>("spriteBefore",Source,ShaderValue.From(own),
                    ShaderValue.From(g.LoadBufferTexel(sampled,g.Constant(new Vector2(i%e.Width,i/e.Width))))));
                Native(g,"spriteRankRecord",ShaderValueType.Float4,[P("rank",ShaderValueType.Float),P("key",ShaderValueType.Float4)],"float4(rank,key.yzw)");
                c.Compute(id+"-rank",ranks,b.Build("spriteRank",g.Call<ShaderFloat4>("spriteRankRecord",Source,ShaderValue.From(rank),ShaderValue.From(own))));

                b=new(RenderShaderKind.Compute);g=b.Graph;g.OutlineComputeValidation();uv=g.Input<ShaderFloat2>("uv");sampled=b.Buffer("ranks",ranks,TextureFilter.Nearest);
                var wanted=Element(g,uv,e);var selected=g.Constant(new Vector4(-1,0,0,0));
                Native(g,"spriteInvert",ShaderValueType.Float4,[P("wanted",ShaderValueType.Float),P("rank",ShaderValueType.Float4),P("previous",ShaderValueType.Float4)],
                    "rank.x==wanted?float4(rank.y,rank.z,rank.w,1.0):previous");
                for(int i=0;i<state.Options.Capacity;i++)selected=g.Call<ShaderFloat4>("spriteInvert",Source,ShaderValue.From(wanted),
                    ShaderValue.From(g.LoadBufferTexel(sampled,g.Constant(new Vector2(i%e.Width,i/e.Width)))),ShaderValue.From(selected));
                c.Compute(id+"-order",slots,b.Build("spriteOrder",selected));
            }

            var vertices=r.StorageBuffer(id+"-vertices",state.Options.VertexExtent,RenderBufferUsage.All|RenderBufferUsage.VertexRead);
            b=new(RenderShaderKind.Compute);g=b.Graph;uv=g.Input<ShaderFloat2>("uv");var element=Element(g,uv,state.Options.VertexExtent);
            Native(g,"spriteSourceUv",ShaderValueType.Float2,[P("element",ShaderValueType.Float),P("extent",ShaderValueType.Float2)],
                "(float2(floor(element/8.0)-extent.x*floor(floor(element/8.0)/extent.x),floor(floor(element/8.0)/extent.x))+0.5)/extent");
            var orderUv=g.Call<ShaderFloat2>("spriteSourceUv",Source,ShaderValue.From(element),ShaderValue.From(g.Constant(new Vector2(e.Width,e.Height))));
            var order=g.Sample(b.Buffer("order",slots,TextureFilter.Nearest),orderUv,g.Constant(0f));
            Native(g,"spriteOriginalUv",ShaderValueType.Float2,[P("order",ShaderValueType.Float4),P("extent",ShaderValueType.Float2)],
                "(float2(order.x-extent.x*floor(order.x/extent.x),floor(order.x/extent.x))+0.5)/extent");
            var sourceUv=g.Call<ShaderFloat2>("spriteOriginalUv",Source,ShaderValue.From(order),ShaderValue.From(g.Constant(new Vector2(e.Width,e.Height))));
            var data=g.Sample(b.Buffer("centers",centers,TextureFilter.Nearest),sourceUv,g.Constant(0f));var basis=Basis(g);
            Native(g,"spriteCorner",ShaderValueType.Float2,[P("element",ShaderValueType.Float)],
                "float2(frac(floor(element/2.0)/4.0)*4.0==1.0||frac(floor(element/2.0)/4.0)*4.0==2.0?1.0:0.0,frac(floor(element/2.0)/4.0)*4.0>=2.0?1.0:0.0)");
            var corner=g.Call<ShaderFloat2>("spriteCorner",Source,ShaderValue.From(element));
            Native(g,"spriteRadius",ShaderValueType.Float,[P("data",ShaderValueType.Float4),P("options",ShaderValueType.Float4)],
                options.InterpolatedAppearance
                    ? "data.w<1.0?options.x*0.707106781*(options.y+(1.0-options.y)*data.w):0.0"
                    : "options.x*0.707106781*(options.y+(1.0-options.y)*data.w)*smoothstep(0.0,options.z,data.w)*(1.0-smoothstep(1.0-options.w,1.0,data.w))");
            var radius=g.Call<ShaderFloat>("spriteRadius",Source,ShaderValue.From(data),ShaderValue.From(g.Constant(new Vector4(state.Options.Radius,options.InitialSizeFraction,options.FadeInFraction,options.FadeOutFraction))));
            var positionCorner=corner;
            if(options.Shape is not null)
            {
                Native(g,"spriteShapeAge",ShaderValueType.Float,[P("data",ShaderValueType.Float4)],"data.w");
                Native(g,"spriteShapeGeneration",ShaderValueType.Float,[P("order",ShaderValueType.Float4)],"order.y");
                var shapeAge=g.Call<ShaderFloat>("spriteShapeAge",Source,ShaderValue.From(data));
                var generation=g.Call<ShaderFloat>("spriteShapeGeneration",Source,ShaderValue.From(order));
                radius=GpuBillboardShapeAuthoring.Radius(g,shapeAge,options);
                positionCorner=GpuBillboardShapeAuthoring.Corner(g,corner,GpuBillboardShapeAuthoring.Rotation(g,shapeAge,generation,options),options);
            }
            Native(g,"spriteVertex",ShaderValueType.Float4,[P("element",ShaderValueType.Float),P("data",ShaderValueType.Float4),P("corner",ShaderValueType.Float2),P("radius",ShaderValueType.Float),
                P("right",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("up",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("atlas",ShaderValueType.Float2)],
                options.InterpolatedAppearance
                    ? "frac(element/2.0)*2.0<0.5?float4(data.xyz+((corner.x*2.0-1.0)*right+(corner.y*2.0-1.0)*up)*radius,normal.x):float4(normal.yz,float2(floor(element/8.0)*2.0+corner.x,corner.y))"
                    : "frac(element/2.0)*2.0<0.5?float4(data.xyz+((corner.x*2.0-1.0)*right+(corner.y*2.0-1.0)*up)*radius,normal.x):float4(normal.yz,(float2(frac(min(floor(data.w*atlas.x*atlas.y),atlas.x*atlas.y-1.0)/atlas.x)*atlas.x,floor(min(floor(data.w*atlas.x*atlas.y),atlas.x*atlas.y-1.0)/atlas.x))+corner)/atlas)");
            ShaderExpr<ShaderFloat4> vertex;
            if(options.Shape is not null)
            {
                Native(g,"spriteAnalyticVertex",ShaderValueType.Float4,[P("element",ShaderValueType.Float),P("data",ShaderValueType.Float4),P("corner",ShaderValueType.Float2),P("positionCorner",ShaderValueType.Float2),P("radius",ShaderValueType.Float),
                    P("right",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("up",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],
                    "frac(element/2.0)*2.0<0.5?float4(data.xyz+(positionCorner.x*right+positionCorner.y*up)*radius,normal.x):float4(normal.yz,float2(floor(element/8.0)*2.0+corner.x,corner.y))");
                vertex=g.Call<ShaderFloat4>("spriteAnalyticVertex",Source,ShaderValue.From(element),ShaderValue.From(data),ShaderValue.From(corner),ShaderValue.From(positionCorner),ShaderValue.From(radius),
                    ShaderValue.From(basis.Right),ShaderValue.From(basis.Up),ShaderValue.From(basis.Normal));
            }
            else vertex=g.Call<ShaderFloat4>("spriteVertex",Source,ShaderValue.From(element),ShaderValue.From(data),ShaderValue.From(corner),ShaderValue.From(radius),
                ShaderValue.From(basis.Right),ShaderValue.From(basis.Up),ShaderValue.From(basis.Normal),ShaderValue.From(g.Constant(new Vector2(options.AtlasColumns,options.AtlasRows))));
            c.Compute(id+"-billboards",vertices,b.Build("spriteVertices",vertex));
            return vertices;
        },options.Shape is null?null:options.GeometryBounds);
        return new(emitter,centers!,keys!,ranks!,slots!){PreviousShape=previousShape,Correspondence=correspondence};
    }
    /// <summary>Unlit tint and sampled coverage. RGB is unassociated here; the explicit material ABI premultiplies once.</summary>
    public static RenderShaderDefinition SpriteMaterial(Texture2DAsset atlas,Vector3 tint,float opacity=.35f,float softDeviceDepth=.002f)
        => SpriteMaterial(atlas, tint, ForwardMaterialBlend.Premultiplied, opacity, softDeviceDepth);

    /// <summary>Build the basic billboard surface for the matching premultiplied or additive Forward draw.</summary>
    public static RenderShaderDefinition SpriteMaterial(Texture2DAsset atlas, Vector3 tint, ForwardMaterialBlend blend,
        float opacity = .35f, float softDeviceDepth = .002f)
        => SpriteMaterial(atlas, tint, blend, opacity, softDeviceDepth, null);

    /// <summary>Opt a basic billboard into fog at its own fragment depth, before opacity is applied.</summary>
    public static RenderShaderDefinition SpriteMaterial(Texture2DAsset atlas, Vector3 tint, ForwardMaterialBlend blend,
        float opacity, float softDeviceDepth, ForwardDepthFogSettings? fog)
    {
        if (blend is not (ForwardMaterialBlend.Premultiplied or ForwardMaterialBlend.Additive))
            throw new RenderContractException("GPU_SPRITE_BLEND_UNSUPPORTED");
        if(atlas is null||atlas.ColorSpace!=TextureColorSpace.Data||!GpuParticleEmitterOptions.Finite(tint)
            ||tint.X is <0 or >1||tint.Y is <0 or >1||tint.Z is <0 or >1||!float.IsFinite(opacity)||opacity is <0 or >1
            ||!float.IsFinite(softDeviceDepth)||softDeviceDepth is <.000001f or >1)throw new RenderContractException("GPU_SPRITE_MATERIAL");
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");
        var sample=g.Sample(b.Texture("spriteAtlas",atlas),uv,g.Constant(0f));
        if (blend == ForwardMaterialBlend.Additive)
        {
            var coverage = g.Scale(g.Component(sample, 3), g.Constant(opacity));
            var tintLinear = g.Constant(tint, ShaderSemantic.LinearColor);
            if (fog is not null) tintLinear = MaterialFragmentFog.Apply(g, tintLinear, fog);
            var zero = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor);
            return b.BuildSurface("spriteAdditiveSurface", new(g.Compose(zero, g.Constant(1f)), g.Constant(0f),
                g.Constant(1f), g.Scale(tintLinear, coverage), g.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal))
            { LightingRadiance = zero });
        }
        Native(g,"spriteCoverage",ShaderValueType.Float,[P("sample",ShaderValueType.Float4),P("opacity",ShaderValueType.Float),P("opaqueDepth",ShaderValueType.Float),P("fragmentDepth",ShaderValueType.Float),P("softness",ShaderValueType.Float)],
            "saturate(sample.w)*opacity*saturate((opaqueDepth-fragmentDepth)/softness)",stage:ShaderStage.Fragment);
        var alpha=g.Call<ShaderFloat>("spriteCoverage",Source,ShaderValue.From(sample),ShaderValue.From(g.Constant(opacity)),
            ShaderValue.From(b.MaterialOpaqueDeviceDepth()),ShaderValue.From(b.MaterialFragmentDeviceDepth()),ShaderValue.From(g.Constant(softDeviceDepth)));
        var color=g.Constant(tint,ShaderSemantic.LinearColor);
        if (fog is not null) color = MaterialFragmentFog.Apply(g, color, fog);
        var normal=g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
        return b.BuildPremultipliedSurface("spriteSurface",new(g.Compose(color,alpha),g.Constant(0f),g.Constant(1f),g.Constant(Vector3.Zero,ShaderSemantic.LinearColor),normal){LightingRadiance=color});
    }
    /// <summary>Same-owner field-backed continuous appearance. Two atlas frames are sampled within half-texel tile borders.
    /// Coverage fades with age; softDistanceMetres is distance along the current camera ray to opaque Geometry.
    /// No age is hidden in normals, and the public 32-byte vertex ABI is unchanged.</summary>
    public static RenderShaderDefinition SpriteMaterial(Texture2DAsset atlas,Vector3 tint,GpuBillboardParticleOptions options,
        RenderStorageBuffer centers,RenderStorageBuffer sortedSlots,float opacity=.35f,float softDistanceMetres=.15f,
        RenderStorageBuffer? previousShape=null,RenderStorageBuffer? correspondence=null)
        => SpriteMaterial(atlas, tint, options, centers, sortedSlots, opacity, softDistanceMetres, previousShape, correspondence, null);

    /// <summary>Opt interpolated billboard radiance into fog before opacity is applied.</summary>
    public static RenderShaderDefinition SpriteMaterial(Texture2DAsset atlas, Vector3 tint, GpuBillboardParticleOptions options,
        RenderStorageBuffer centers, RenderStorageBuffer sortedSlots, float opacity, float softDistanceMetres,
        RenderStorageBuffer? previousShape, RenderStorageBuffer? correspondence, ForwardDepthFogSettings? fog)
    {
        options.Validate();
        if(options.Shape is not null)throw new RenderContractException("GPU_SPRITE_SHAPE_MATERIAL_REQUIRED");
        if(!options.InterpolatedAppearance||atlas is null||atlas.ColorSpace!=TextureColorSpace.Data
            ||atlas.Width%options.AtlasColumns!=0||atlas.Height%options.AtlasRows!=0
            ||centers is null||sortedSlots is null||centers.Extent!=options.Emitter.StateExtent||sortedSlots.Extent!=options.Emitter.StateExtent
            ||!GpuParticleEmitterOptions.Finite(tint)||tint.X is <0 or >1||tint.Y is <0 or >1||tint.Z is <0 or >1
            ||!float.IsFinite(opacity)||opacity is <0 or >1||!float.IsFinite(softDistanceMetres)||softDistanceMetres is <.00001f or >1000)
            throw new RenderContractException("GPU_SPRITE_MATERIAL");
        if(options.TemporalAppearance&&(previousShape is null||correspondence is null||previousShape.Extent!=centers.Extent||correspondence.Extent!=centers.Extent))
            throw new RenderContractException("GPU_SPRITE_TEMPORAL_MATERIAL");
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");
        Native(g,"spriteRankTexel",ShaderValueType.Float2,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2)],
            "float2(floor(uv.x*0.5)-extent.x*floor(floor(uv.x*0.5)/extent.x),floor(floor(uv.x*0.5)/extent.x))",stage:ShaderStage.Fragment);
        var extent=g.Constant(new Vector2(centers.Extent.Width,centers.Extent.Height));
        ShaderExpr<ShaderFloat2> TexelUv(ShaderExpr<ShaderFloat2> texel)=>g.Divide(g.Add(texel,g.Constant(new Vector2(.5f))),extent);
        var order=g.Sample(b.Buffer("spriteOrder",sortedSlots,TextureFilter.Nearest),
            TexelUv(g.Call<ShaderFloat2>("spriteRankTexel",Source,ShaderValue.From(uv),ShaderValue.From(extent))),g.Constant(0f));
        Native(g,"spriteAgeTexel",ShaderValueType.Float2,[P("order",ShaderValueType.Float4),P("extent",ShaderValueType.Float2)],
            "float2(order.x-extent.x*floor(order.x/extent.x),floor(order.x/extent.x))",stage:ShaderStage.Fragment);
        var sourceTexel=g.Call<ShaderFloat2>("spriteAgeTexel",Source,ShaderValue.From(order),ShaderValue.From(extent));
        var data=g.Sample(b.Buffer("spriteCenters",centers,TextureFilter.Nearest),TexelUv(sourceTexel),g.Constant(0f));
        var layout=g.Constant(new Vector4(options.AtlasColumns,options.AtlasRows,atlas.Width/options.AtlasColumns,atlas.Height/options.AtlasRows));
        Native(g,"spriteInterpolatedUv",ShaderValueType.Float2,[P("uv",ShaderValueType.Float2),P("data",ShaderValueType.Float4),P("atlas",ShaderValueType.Float4),P("next",ShaderValueType.Float)],
            "(float2(frac(min(floor(saturate(data.w)*(atlas.x*atlas.y-1.0))+next,atlas.x*atlas.y-1.0)/atlas.x)*atlas.x,floor(min(floor(saturate(data.w)*(atlas.x*atlas.y-1.0))+next,atlas.x*atlas.y-1.0)/atlas.x))+(saturate(float2(uv.x-floor(uv.x*0.5)*2.0,uv.y))*(atlas.zw-1.0)+0.5)/atlas.zw)/atlas.xy",stage:ShaderStage.Fragment);
        var texture=b.Texture("spriteAtlas",atlas);
        ShaderExpr<ShaderFloat4> Frame(float next)=>g.Sample(texture,g.Call<ShaderFloat2>("spriteInterpolatedUv",Source,
            ShaderValue.From(uv),ShaderValue.From(data),ShaderValue.From(layout),ShaderValue.From(g.Constant(next))),g.Constant(0f));
        var firstFrame=Frame(0);var secondFrame=Frame(1);
        Native(g,"spriteInterpolatedCoverage",ShaderValueType.Float,[P("first",ShaderValueType.Float4),P("second",ShaderValueType.Float4),P("data",ShaderValueType.Float4),P("order",ShaderValueType.Float4),P("atlas",ShaderValueType.Float4),P("fade",ShaderValueType.Float2),P("opacity",ShaderValueType.Float),P("gap",ShaderValueType.Float),P("softness",ShaderValueType.Float)],
            "order.z>0.0?saturate(lerp(first.w,second.w,frac(saturate(data.w)*(atlas.x*atlas.y-1.0))))*opacity*smoothstep(0.0,fade.x,data.w)*(1.0-smoothstep(1.0-fade.y,1.0,data.w))*saturate(gap/softness):0.0",stage:ShaderStage.Fragment);
        var alpha=g.Call<ShaderFloat>("spriteInterpolatedCoverage",Source,ShaderValue.From(firstFrame),ShaderValue.From(secondFrame),ShaderValue.From(data),ShaderValue.From(order),ShaderValue.From(layout),
            ShaderValue.From(g.Constant(new Vector2(options.FadeInFraction,options.FadeOutFraction))),ShaderValue.From(g.Constant(opacity)),
            ShaderValue.From(b.MaterialOpaqueRayDistanceGap()),ShaderValue.From(g.Constant(softDistanceMetres)));
        Native(g,"spriteInterpolatedTint",ShaderValueType.Float3,[P("first",ShaderValueType.Float4),P("second",ShaderValueType.Float4),P("data",ShaderValueType.Float4),P("atlas",ShaderValueType.Float4),P("tint",ShaderValueType.Float3,ShaderSemantic.LinearColor)],
            "lerp(first.rgb,second.rgb,frac(saturate(data.w)*(atlas.x*atlas.y-1.0)))*tint",ShaderSemantic.LinearColor,ShaderStage.Fragment);
        var color=g.Call<ShaderFloat3>("spriteInterpolatedTint",Source,ShaderValue.From(firstFrame),ShaderValue.From(secondFrame),ShaderValue.From(data),ShaderValue.From(layout),ShaderValue.From(g.Constant(tint,ShaderSemantic.LinearColor)));
        if (fog is not null) color = MaterialFragmentFog.Apply(g, color, fog);
        var normal=g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
        var surface=new ShaderMaterialSurface(g.Compose(color,alpha),g.Constant(0f),g.Constant(1f),g.Constant(Vector3.Zero,ShaderSemantic.LinearColor),normal){LightingRadiance=color};
        if(!options.TemporalAppearance)return b.BuildPremultipliedSurface("spriteInterpolatedSurface",surface);
        var oldShape=g.Sample(b.Buffer("spritePreviousShape",previousShape!,TextureFilter.Nearest),TexelUv(sourceTexel),g.Constant(0f));
        var prior=g.Sample(b.Buffer("spriteCorrespondence",correspondence!,TextureFilter.Nearest),TexelUv(sourceTexel),g.Constant(0f));
        Native(g,"spritePriorPoint",ShaderValueType.Float3,[P("uv",ShaderValueType.Float2),P("shape",ShaderValueType.Float4),
            P("right",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("up",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],
            "shape.xyz+((saturate(uv.x-floor(uv.x*0.5)*2.0)*2.0-1.0)*right+(saturate(uv.y)*2.0-1.0)*up)*shape.w",ShaderSemantic.WorldPosition,ShaderStage.Fragment);
        var previousPoint=g.Call<ShaderFloat3>("spritePriorPoint",Source,ShaderValue.From(uv),ShaderValue.From(oldShape),
            ShaderValue.From(b.MaterialPreviousCameraRight()),ShaderValue.From(b.MaterialPreviousCameraUp()));
        Native(g,"spritePriorValid",ShaderValueType.Bool,[P("prior",ShaderValueType.Float4),P("cameraValid",ShaderValueType.Bool)],
            "prior.x==1.0&&cameraValid",stage:ShaderStage.Fragment);
        var valid=g.Call<ShaderBool>("spritePriorValid",Source,ShaderValue.From(prior),ShaderValue.From(b.MaterialPreviousCameraValid()));
        Native(g,"spriteTemporalIdentity",ShaderValueType.Float,[P("prior",ShaderValueType.Float4)],"prior.y",stage:ShaderStage.Fragment);
        var identity=g.Call<ShaderFloat>("spriteTemporalIdentity",Source,ShaderValue.From(prior));
        Native(g,"spriteTemporalReactive",ShaderValueType.Float,[P("data",ShaderValueType.Float4),P("prior",ShaderValueType.Float4),P("frames",ShaderValueType.Float)],
            "prior.x==1.0?saturate(abs(data.w-prior.z)*max(1.0,frames-1.0)*2.0):1.0",stage:ShaderStage.Fragment);
        var reactive=g.Call<ShaderFloat>("spriteTemporalReactive",Source,ShaderValue.From(data),ShaderValue.From(prior),ShaderValue.From(g.Constant((float)(options.AtlasColumns*options.AtlasRows))));
        return b.BuildPremultipliedTemporalSurface("spriteTemporalSurface",surface,new(previousPoint,valid,identity,reactive));
    }
}
