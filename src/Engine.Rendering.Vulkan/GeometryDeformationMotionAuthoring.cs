using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Public indexed-grid correspondence using the last successfully completed vertex stream.
/// The world-space identity-instance contract is declared in the saved Plan and enforced on CPU and GPU.</summary>
public sealed class GeometryDeformationMotionComposition
{
    public string MeshId { get; }
    public RenderGeometryWorldGrid Grid { get; }
    public string PassId { get; }
    public RenderHistory PreviousVertices { get; }
    /// <summary>Render-extent RGBA32F: previous UV, previous device depth, correspondence validity (not a disocclusion test).</summary>
    public RenderStorageBuffer Motion { get; }
    public RenderShaderDefinition Shader { get; }
    internal GeometryDeformationMotionComposition(string meshId,RenderGeometryWorldGrid grid,string passId,
        RenderHistory previousVertices,RenderStorageBuffer motion,RenderShaderDefinition shader)
    { MeshId=meshId;Grid=grid;PassId=passId;PreviousVertices=previousVertices;Motion=motion;Shader=shader; }
}

/// <summary>General generated indexed-grid Motion. Fixed UV retains the triangle's perspective-correct barycentric point;
/// the three previous GPU vertices determine its true prior deformation. No rigid approximation is made for the declared object.</summary>
public static class GeometryDeformationMotionAuthoring
{
    /// <summary>Register correspondence for one identity-World generated Mesh / ObjectId. Layout must expose full-precision SurfaceUvX/Y
    /// in the first two components of the supplied attachment. The current vertex producer is stored into NumericHistory;
    /// the existing owner Fence and geometry guard must succeed before that History or previous Camera becomes a baseline.
    /// Other visible objects use the existing rigid Motion contract. Rotating/translating instances, arbitrary topology and UV seams are rejected.
    /// motionLifetime explicitly permits transient same-frame Motion; the prior vertex source remains Retained. The default preserves the old declaration.</summary>
    public static GeometryDeformationMotionComposition Build(RenderAuthoringComposer composer,RenderDeferredOutputs view,
        string meshId,string id,RenderStorageBuffer vertices,int width,int height,uint objectId,string surfaceUvAttachment="surface-uv")
        => Build(composer,view,meshId,id,vertices,width,height,objectId,RenderResourceLifetime.Retained,surfaceUvAttachment);

    /// <summary>Explicit same-frame Motion lifetime. Previous vertices remain retained; the legacy overload retains its binary signature.</summary>
    public static GeometryDeformationMotionComposition Build(RenderAuthoringComposer composer,RenderDeferredOutputs view,
        string meshId,string id,RenderStorageBuffer vertices,int width,int height,uint objectId,
        RenderResourceLifetime motionLifetime,string surfaceUvAttachment="surface-uv")
    {
        ArgumentNullException.ThrowIfNull(composer);ArgumentNullException.ThrowIfNull(view);ArgumentNullException.ThrowIfNull(vertices);
        var grid=new RenderGeometryWorldGrid(width,height,objectId);grid.Validate(composer.Resources.SceneScaleBudget);
        (width,height)=OceanGeometryGridLod.ResolveMotionShape(vertices,width,height);
        grid=new RenderGeometryWorldGrid(width,height,objectId);grid.Validate(composer.Resources.SceneScaleBudget);
        if(!Enum.IsDefined(motionLifetime))throw new RenderContractException("RENDER_RESOURCE_LIFETIME");
        if(id is not{Length:>0 and <=32}||!id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_'))throw new RenderContractException("GEOMETRY_MOTION_ID");
        if((vertices.Extent.Width!=checked(width*2)||vertices.Extent.Height!=height)||vertices.Format!=RenderBufferFormat.Rgba32Float||vertices.Lifetime!=RenderResourceLifetime.Retained)
            throw new RenderContractException("GEOMETRY_WORLD_GRID_LAYOUT");
        var attachment=view.Layout.Attachments.SingleOrDefault(a=>a.Id==surfaceUvAttachment)??throw new RenderContractException("GEOMETRY_MOTION_UV_ATTACHMENT");
        if(attachment.Channel(0)!=RenderGBufferChannel.SurfaceUvX||attachment.Channel(1)!=RenderGBufferChannel.SurfaceUvY
            ||attachment.StorageFormat==RenderGBufferAttachmentFormat.Rgba16Float)
            throw new RenderContractException("GEOMETRY_MOTION_FULL_PRECISION_UV");
        composer.Resources.RequireWorldSpaceFixedGrid(meshId,vertices,width,height,objectId);
        var history=composer.Resources.NumericHistory(id+"-vertices",vertices.Extent);
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;
        var screen=RenderViewShader.TexelUv(g,g.Input<ShaderFloat2>("uv"));
        var parameterRecord=g.Sample(b.Image("currentSurfaceUv",view.Attachment(surfaceUvAttachment)),screen,g.Constant(0f));
        var previous=b.NumericHistory("previousVertices",history);var motion=b.Motion("sceneMotion",view.Motion);
        void Native(string name,ShaderValueType type,ShaderSemantic semantic,ShaderNativeParameter[] parameters,string expression)
            =>g.RegisterNative(new(name,type,semantic,parameters,expression,[ShaderStage.Compute],["float32"])
            {Source=new("<GeometryDeformationMotionAuthoring>",Symbol:name)});
        Native("geometryMotionParameter",ShaderValueType.Float2,ShaderSemantic.None,[new("value",ShaderValueType.Float4)],"value.xy");
        var uv=g.Call<ShaderFloat2>("geometryMotionParameter",null,ShaderValue.From(parameterRecord));
        var cells=g.Constant(new Vector2(width-1,height-1));
        Native("geometryMotionCell",ShaderValueType.Float2,ShaderSemantic.None,[new("uv",ShaderValueType.Float2),new("cells",ShaderValueType.Float2)],
            "floor(clamp(uv*cells,float2(0.0),cells-1.0))");
        var cell=g.Call<ShaderFloat2>("geometryMotionCell",null,ShaderValue.From(uv),ShaderValue.From(cells));
        Native("geometryMotionFraction",ShaderValueType.Float2,ShaderSemantic.None,[new("uv",ShaderValueType.Float2),new("cells",ShaderValueType.Float2),new("cell",ShaderValueType.Float2)],
            "clamp(uv*cells-cell,float2(0.0),float2(1.0))");
        var f=g.Call<ShaderFloat2>("geometryMotionFraction",null,ShaderValue.From(uv),ShaderValue.From(cells),ShaderValue.From(cell));
        Native("geometryMotionTexel",ShaderValueType.Float2,ShaderSemantic.None,[new("cell",ShaderValueType.Float2),new("f",ShaderValueType.Float2),new("corner",ShaderValueType.Float)],
            "(cell+(corner==1.0?float2(0.0,1.0):(f.x+f.y<=1.0?(corner==0.0?float2(0.0):float2(1.0,0.0)):(corner==0.0?float2(1.0,0.0):float2(1.0)))))*float2(2.0,1.0)");
        ShaderExpr<ShaderFloat4> Read(int corner)=>g.LoadBufferTexel(previous,g.Call<ShaderFloat2>("geometryMotionTexel",null,
            ShaderValue.From(cell),ShaderValue.From(f),ShaderValue.From(g.Constant((float)corner))));
        Native("geometryMotionWeights",ShaderValueType.Float3,ShaderSemantic.None,[new("f",ShaderValueType.Float2)],
            "f.x+f.y<=1.0?float3(1.0-f.x-f.y,f.y,f.x):float3(1.0-f.y,1.0-f.x,f.x+f.y-1.0)");
        var weights=g.Call<ShaderFloat3>("geometryMotionWeights",null,ShaderValue.From(f));
        Native("geometryMotionPreviousWorld",ShaderValueType.Float3,ShaderSemantic.WorldPosition,
            [new("a",ShaderValueType.Float4),new("b",ShaderValueType.Float4),new("c",ShaderValueType.Float4),new("weights",ShaderValueType.Float3)],
            "a.xyz*weights.x+b.xyz*weights.y+c.xyz*weights.z");
        var position=g.Call<ShaderFloat3>("geometryMotionPreviousWorld",null,ShaderValue.From(Read(0)),ShaderValue.From(Read(1)),ShaderValue.From(Read(2)),ShaderValue.From(weights));
        var projection=RenderPreviousViewShader.Project(g,motion,position);
        var identity=RenderMotionShader.SurfaceIdentity(g,motion,screen);var rigid=RenderMotionShader.Sample(g,motion,screen);
        Native("geometryMotionRecord",ShaderValueType.Float4,ShaderSemantic.None,
            [new("identity",ShaderValueType.Float4),new("target",ShaderValueType.Float2),new("parameter",ShaderValueType.Float2),
                new("previousUv",ShaderValueType.Float2),new("depth",ShaderValueType.Float),new("valid",ShaderValueType.Bool),
                new("rigidUv",ShaderValueType.Float2),new("rigidDepth",ShaderValueType.Float),new("rigidValid",ShaderValueType.Bool)],
            "identity.w==1.0&&all(identity.xy==target)?(all(parameter>=0.0)&&all(parameter<=1.0)?float4(previousUv,depth,valid?1.0:0.0):float4(0.0)):float4(rigidUv,rigidDepth,rigidValid?1.0:0.0)");
        var record=g.Call<ShaderFloat4>("geometryMotionRecord",null,ShaderValue.From(identity),ShaderValue.From(g.Constant(new Vector2(objectId&65535u,objectId>>16))),ShaderValue.From(uv),
            ShaderValue.From(projection.Uv),ShaderValue.From(projection.DeviceDepth),ShaderValue.From(projection.Valid),
            ShaderValue.From(rigid.PreviousUv),ShaderValue.From(rigid.PreviousDeviceDepth),ShaderValue.From(rigid.Valid));
        var shader=b.Build("geometryDeformationMotion",CpuDeformationMotionAuthoring.Merge(b,view,screen,motion,record));
        var output=composer.Resources.StorageBuffer(id+"-motion",RenderBufferExtent.Render,lifetime:motionLifetime);
        composer.Compute(id,output,shader);composer.Resources.StoreHistory(history,vertices);
        return new(meshId,grid,id,history,output,shader);
    }

    /// <summary>Independent CPU triangle interpolation for diagnostic comparisons. UV uses the published a,b,a+1 / a+1,b,b+1 grid indices.</summary>
    public static Vector3 InterpolatePrevious(IReadOnlyList<ForwardVertex> previous,int width,int height,Vector2 uv)
    {
        ArgumentNullException.ThrowIfNull(previous);new RenderGeometryWorldGrid(width,height,1).Validate();
        if(previous.Count!=width*height||!float.IsFinite(uv.X)||!float.IsFinite(uv.Y)||uv.X is <0 or >1||uv.Y is <0 or >1)throw new RenderContractException("GEOMETRY_MOTION_REFERENCE_INPUT");
        double x=(double)uv.X*(width-1),z=(double)uv.Y*(height-1);int cellX=Math.Min((int)Math.Floor(x),width-2),cellZ=Math.Min((int)Math.Floor(z),height-2);
        double fx=x-cellX,fz=z-cellZ;int a=cellZ*width+cellX,b=a+width;
        int ia,ib,ic;double wa,wb,wc;
        if(fx+fz<=1){ia=a;ib=b;ic=a+1;wa=1-fx-fz;wb=fz;wc=fx;}
        else{ia=a+1;ib=b;ic=b+1;wa=1-fz;wb=1-fx;wc=fx+fz-1;}
        var pa=previous[ia].Position;var pb=previous[ib].Position;var pc=previous[ic].Position;
        static bool Finite(Vector3 p)=>float.IsFinite(p.X)&&float.IsFinite(p.Y)&&float.IsFinite(p.Z);
        if(!Finite(pa)||!Finite(pb)||!Finite(pc))throw new RenderContractException("GEOMETRY_MOTION_REFERENCE_INPUT");
        return new((float)(wa*pa.X+wb*pb.X+wc*pc.X),(float)(wa*pa.Y+wb*pb.Y+wc*pc.Y),(float)(wa*pa.Z+wb*pb.Z+wc*pc.Z));
    }
}

/// <summary>Consume any explicit numeric GPU Motion producer with the same previous UV / device-depth / validity contract.</summary>
public static class RenderMotionBufferShader
{
    public static ShaderMotionSample Sample(RenderShaderBuilder shader,RenderStorageBuffer buffer,ShaderExpr<ShaderFloat2> uv,string bindingPrefix="bufferMotion")
    {
        ArgumentNullException.ThrowIfNull(shader);ArgumentNullException.ThrowIfNull(buffer);
        if(shader.Kind is not(RenderShaderKind.Compute or RenderShaderKind.Color)||buffer.Format!=RenderBufferFormat.Rgba32Float||buffer.Extent!=RenderBufferExtent.Render)
            throw new RenderContractException("MOTION_BUFFER_LAYOUT");
        if(bindingPrefix is not{Length:>0 and <=24}||!(char.IsAsciiLetter(bindingPrefix[0])||bindingPrefix[0]=='_')||!bindingPrefix.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_'))throw new RenderContractException("MOTION_BUFFER_PREFIX");
        var g=shader.Graph;var center=RenderViewShader.TexelUv(g,uv);var value=g.Sample(shader.Buffer(bindingPrefix,buffer,TextureFilter.Nearest),center,g.Constant(0f));
        void Native(string suffix,ShaderValueType type,string expression)=>g.RegisterNative(new(bindingPrefix+suffix,type,ShaderSemantic.None,[new("v",ShaderValueType.Float4)],expression,[ShaderStage.Compute],["float32"])
            {Source=new("<RenderMotionBufferShader>",Symbol:bindingPrefix+suffix)});
        Native("Uv",ShaderValueType.Float2,"v.xy");Native("Depth",ShaderValueType.Float,"v.z");
        Native("Valid",ShaderValueType.Bool,"v.w==1.0&&all(v.xy>=0.0)&&all(v.xy<=1.0)&&v.z>=0.0&&v.z<1.0");
        var previous=g.Call<ShaderFloat2>(bindingPrefix+"Uv",null,ShaderValue.From(value));
        return new(previous,g.Call<ShaderFloat>(bindingPrefix+"Depth",null,ShaderValue.From(value)),g.Call<ShaderBool>(bindingPrefix+"Valid",null,ShaderValue.From(value)),g.Subtract(previous,center));
    }
}
