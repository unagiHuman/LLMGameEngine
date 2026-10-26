using System.Numerics;

namespace Engine.Rendering;

/// <summary>Same-view fixed-grid correspondence and its previous successfully completed vertex stream.</summary>
public sealed class RenderAuthoringGeometryMotionComposition
{
    public string MeshId { get; }
    public RenderAuthoringWorldGrid Grid { get; }
    public string PassId { get; }
    public RenderAuthoringHistory PreviousVertices { get; }
    /// <summary>RGBA32F render extent: previous UV, previous device depth and correspondence validity, without disocclusion testing.</summary>
    public RenderAuthoringStorageBuffer Motion { get; }
    public ShaderProgram Program { get; }
    internal RenderAuthoringGeometryMotionComposition(string meshId, RenderAuthoringWorldGrid grid, string passId,
        RenderAuthoringHistory previous, RenderAuthoringStorageBuffer motion, ShaderProgram program)
    { MeshId = meshId; Grid = grid; PassId = passId; PreviousVertices = previous; Motion = motion; Program = program; }
}

/// <summary>Common indexed-grid deformation Motion. Uses the existing Vulkan barycentric mathematics and saved fixed-grid contract.</summary>
public static class RenderAuthoringGeometryMotion
{
    /// <summary>Declare one generated mesh with identity World and fixed normalized UV/index topology. Previous vertices and Camera
    /// become a baseline only after the owning guard and frame completion succeed. Correspondence changes must cold-reset both;
    /// PreviousView validity is a global Camera contract and current SurfaceIdentity alone cannot establish previous object identity.</summary>
    public static RenderAuthoringGeometryMotionComposition Build(RenderAuthoringBuilder builder, RenderAuthoringGBuffer surface,
        string meshId, string id, RenderAuthoringStorageBuffer vertices, int width, int height, uint objectId,
        RenderAuthoringResourceLifetime motionLifetime = RenderAuthoringResourceLifetime.Retained)
    {
        ArgumentNullException.ThrowIfNull(builder); ArgumentNullException.ThrowIfNull(surface); ArgumentNullException.ThrowIfNull(vertices);
        if (!ReferenceEquals(surface.Owner, builder)) throw new RenderContractException("AUTHORING_GBUFFER_OWNER");
        if (!ReferenceEquals(vertices.Owner, builder)) throw new RenderContractException("AUTHORING_BUFFER_OWNER");
        var grid = new RenderAuthoringWorldGrid(width, height, objectId); grid.Validate(builder.SceneScaleBudget);
        if (!Enum.IsDefined(motionLifetime)) throw new RenderContractException("AUTHORING_BUFFER_LAYOUT");
        if (id is not { Length: > 0 and <= 32 } || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) throw new RenderContractException("GEOMETRY_MOTION_ID");
        if ((vertices.Extent.Width!=checked(width*2)||vertices.Extent.Height!=height) || vertices.Format != RenderAuthoringBufferFormat.Rgba32Float
            || vertices.Lifetime != RenderAuthoringResourceLifetime.Retained) throw new RenderContractException("AUTHORING_GEOMETRY_WORLD_GRID_LAYOUT");
        if (!surface.Layout.UsesSurfaceUv) throw new RenderContractException("GEOMETRY_MOTION_FULL_PRECISION_UV");
        var attachment = surface.Layout.Attachments.Single(a => a.Channels.Contains(RenderGBufferChannel.SurfaceUvX));
        if (attachment.Channel(0) != RenderGBufferChannel.SurfaceUvX || attachment.Channel(1) != RenderGBufferChannel.SurfaceUvY
            || attachment.StorageFormat == RenderGBufferAttachmentFormat.Rgba16Float) throw new RenderContractException("GEOMETRY_MOTION_FULL_PRECISION_UV");
        builder.RequireWorldSpaceFixedGrid(meshId, vertices, width, height, objectId);
        var history = builder.NumericHistory(id + "-vertices", vertices.Extent);
        var g = new ShaderGraphBuilder(); var screen = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        var uv = g.SampleSurfaceUv(g.SurfaceUvBuffer("currentSurfaceUv"), screen);
        var previous = g.StorageBuffer("previousVertices"); var motion = g.Motion2D("sceneMotion");
        void Native(string name, ShaderValueType type, ShaderSemantic semantic, ShaderNativeParameter[] parameters, string expression)
            => g.RegisterNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
            { Source = new("<RenderAuthoringGeometryMotion>", Symbol: name) });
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

        var program = g.Build("geometryDeformationMotion", record);
        var output = builder.StorageBuffer(id + "-motion", RenderAuthoringBufferExtent.Render, lifetime: motionLifetime);
        builder.Compute(id, program, output, samples: new Dictionary<string, RenderAuthoringSample>
        { ["currentSurfaceUv"] = RenderAuthoringSample.SurfaceUv(surface), ["previousVertices"] = RenderAuthoringSample.NumericHistory(history), ["sceneMotion"] = RenderAuthoringSample.Motion() });
        builder.StoreHistory(history, vertices);
        return new(meshId, grid, id, history, output, program);
    }

    /// <summary>Shared fixed indexed-grid CPU contract; dynamic generated positions are checked by the owning GPU guard.</summary>
    internal static void ValidateWorldGridScene(ForwardScene scene, ForwardMesh mesh, RenderAuthoringWorldGrid grid)
    {
        grid.Validate(scene.DeviceBudget);
        if (mesh.Vertices.Length != grid.Width * grid.Height || mesh.Indices.Length != 6 * (grid.Width - 1) * (grid.Height - 1)) throw new RenderContractException("GEOMETRY_WORLD_GRID_TOPOLOGY");
        for (int z = 0; z < grid.Height; z++) for (int x = 0; x < grid.Width; x++)
            if (mesh.Vertices[z * grid.Width + x].Uv != new Vector2((float)x / (grid.Width - 1), (float)z / (grid.Height - 1))) throw new RenderContractException("GEOMETRY_WORLD_GRID_UV");
        int offset = 0;
        for (int z = 0; z < grid.Height - 1; z++) for (int x = 0; x < grid.Width - 1; x++)
        {
            uint a = (uint)(z * grid.Width + x), b = a + (uint)grid.Width;
            if (mesh.Indices[offset] != a || mesh.Indices[offset + 1] != b || mesh.Indices[offset + 2] != a + 1
                || mesh.Indices[offset + 3] != a + 1 || mesh.Indices[offset + 4] != b || mesh.Indices[offset + 5] != b + 1) throw new RenderContractException("GEOMETRY_WORLD_GRID_TOPOLOGY");
            offset += 6;
        }
        var instances = scene.Instances.Where(i => scene.Meshes[i.MeshIndex].Id == mesh.Id).ToArray();
        if (instances.Length != 1 || instances[0].ObjectId != grid.ObjectId || instances[0].World != Matrix4x4.Identity) throw new RenderContractException("GEOMETRY_WORLD_GRID_IDENTITY_INSTANCE");
    }

    /// <summary>CPU diagnostic interpolation with the same a,b,a+1 / a+1,b,b+1 topology as the existing Vulkan helper.</summary>
    public static Vector3 InterpolatePrevious(IReadOnlyList<ForwardVertex> previous,int width,int height,Vector2 uv)
    {
        ArgumentNullException.ThrowIfNull(previous);new RenderAuthoringWorldGrid(width,height,1).Validate();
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

/// <summary>Consume an explicit common numeric Motion buffer without depending on a backend package.</summary>
public static class RenderAuthoringMotionBufferShader
{
    public static ShaderMotionSample Sample(ShaderGraphBuilder graph, RenderAuthoringStorageBuffer buffer, ShaderExpr<ShaderFloat2> uv,
        IDictionary<string, RenderAuthoringSample> samples, string bindingPrefix = "bufferMotion")
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(buffer); ArgumentNullException.ThrowIfNull(samples);
        if (buffer.Format != RenderAuthoringBufferFormat.Rgba32Float || buffer.Extent != RenderAuthoringBufferExtent.Render) throw new RenderContractException("MOTION_BUFFER_LAYOUT");
        if (bindingPrefix is not { Length: > 0 and <= 24 } || !(char.IsAsciiLetter(bindingPrefix[0]) || bindingPrefix[0] == '_')
            || !bindingPrefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') || samples.ContainsKey(bindingPrefix)) throw new RenderContractException("MOTION_BUFFER_PREFIX");
        var g = graph; var center = RenderViewShader.TexelUv(g, uv);
        var value = g.Sample(g.StorageBuffer(bindingPrefix), center, g.Constant(0f));
        samples.Add(bindingPrefix, RenderAuthoringSample.Buffer(buffer, TextureFilter.Nearest));
        void Native(string suffix,ShaderValueType type,string expression)=>g.RegisterNative(new(bindingPrefix+suffix,type,ShaderSemantic.None,[new("v",ShaderValueType.Float4)],expression,[ShaderStage.Compute],["float32"])
            {Source=new("<RenderAuthoringMotionBufferShader>",Symbol:bindingPrefix+suffix)});
        Native("Uv",ShaderValueType.Float2,"v.xy");Native("Depth",ShaderValueType.Float,"v.z");
        Native("Valid",ShaderValueType.Bool,"v.w==1.0&&all(v.xy>=0.0)&&all(v.xy<=1.0)&&v.z>=0.0&&v.z<1.0");
        var previous=g.Call<ShaderFloat2>(bindingPrefix+"Uv",null,ShaderValue.From(value));
        return new(previous,g.Call<ShaderFloat>(bindingPrefix+"Depth",null,ShaderValue.From(value)),g.Call<ShaderBool>(bindingPrefix+"Valid",null,ShaderValue.From(value)),g.Subtract(previous,center));
    }
}
