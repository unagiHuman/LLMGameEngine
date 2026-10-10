using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Conservative local-space bounds of every generated vertex, for all declared animation values.</summary>
public readonly record struct RenderGeometryBounds(Vector3 Minimum, Vector3 Maximum)
{
    internal void Validate()
    {
        static bool Finite(Vector3 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&float.IsFinite(v.Z);
        if(!Finite(Minimum)||!Finite(Maximum)||Minimum.X>Maximum.X||Minimum.Y>Maximum.Y||Minimum.Z>Maximum.Z)
            throw new RenderContractException("GEOMETRY_BUFFER_BOUNDS");
    }
}

/// <summary>Generated local Position/Normal/UV, using the published 32-byte ForwardVertex layout and existing Mesh indices.</summary>
public sealed record RenderGeometryBufferInput(string MeshId,string ResourceId,RenderGeometryBounds Bounds)
{public RenderGeometryWorldGrid? WorldGrid {get;init;}}

/// <summary>Opt-in correspondence contract: one identity-World instance and the published fixed indexed-grid topology / UV.</summary>
public sealed record RenderGeometryWorldGrid(int Width,int Height,uint ObjectId)
{
    internal void Validate()
    {
        if(Width is <2 or >256||Height is <2 or >512||(long)Width*Height>65536||6L*(Width-1)*(Height-1)>196608||ObjectId==0)
            throw new RenderContractException("GEOMETRY_WORLD_GRID_DOMAIN");
    }
}

public sealed partial class ColorPipelineBuilder
{
    private readonly List<RenderGeometryBufferInput> geometryInputs=[];
    /// <summary>Require exact indexed-grid UV and identity World for one generated Mesh / ObjectId. CPU preflight and the GPU guard enforce this on every frame.</summary>
    public void RequireWorldSpaceFixedGrid(string meshId,RenderStorageBuffer vertices,int width,int height,uint objectId)
    {
        OwnBuffer(vertices,RenderBufferUsage.VertexRead);
        var grid=new RenderGeometryWorldGrid(width,height,objectId);grid.Validate();
        int index=geometryInputs.FindIndex(g=>g.MeshId==meshId);if(index<0)throw new RenderContractException("GEOMETRY_WORLD_GRID_BINDING_REQUIRED");
        if(geometryInputs[index].ResourceId!=vertices.ResourceId)throw new RenderContractException("GEOMETRY_WORLD_GRID_RESOURCE");
        if(geometryInputs[index].WorldGrid is not null)throw new RenderContractException("GEOMETRY_WORLD_GRID_DUPLICATE");
        geometryInputs[index]=geometryInputs[index] with{WorldGrid=grid};
    }
    /// <summary>Bind a retained GPU buffer as the vertex stream of a named Mesh. Each vertex occupies two row-major float4 elements.</summary>
    public void GeometryVertices(string meshId,RenderStorageBuffer vertices,RenderGeometryBounds bounds)
    {
        if(string.IsNullOrWhiteSpace(meshId)||meshId.Length>128)throw new RenderContractException("GEOMETRY_BUFFER_MESH_ID");
        OwnBuffer(vertices,RenderBufferUsage.VertexRead);
        ReadBuffer(vertices,RenderBufferUsage.VertexRead);
        bounds.Validate();
        if(geometryInputs.Count>=16)throw new RenderContractException("GEOMETRY_BUFFER_CAPACITY");
        if(geometryInputs.Any(g=>g.MeshId==meshId))throw new RenderContractException("GEOMETRY_BUFFER_MESH_DUPLICATE");
        if(vertices.Lifetime!=RenderResourceLifetime.Retained||vertices.Format!=RenderBufferFormat.Rgba32Float||vertices.Extent.Width==0)
            throw new RenderContractException("GEOMETRY_BUFFER_LAYOUT");
        int elements=checked(vertices.Extent.Width*vertices.Extent.Height);
        if(elements%2!=0||elements/2 is <3 or >65536)throw new RenderContractException("GEOMETRY_BUFFER_VERTEX_COUNT");
        geometryInputs.Add(new(meshId,vertices.ResourceId,bounds));
    }
}

public sealed partial class ColorPipelinePlan
{
    public const string GeometryVertexAbi="engine-geometry-vertex-32-v1";
    private readonly RenderGeometryBufferInput[] geometryInputs;
    private readonly HashSet<string> geometryPrepassIds;
    internal IReadOnlyList<RenderGeometryBufferInput> GeometryInputs=>geometryInputs;
    internal IReadOnlySet<string> GeometryPrepassIds=>geometryPrepassIds;
    public bool UsesComputeGeometry=>geometryInputs.Length!=0;
    /// <summary>Previous-frame numerical state is read by a generated vertex producer, before Raster.</summary>
    public bool UsesGeometryHistory=>passes.Any(p=>geometryPrepassIds.Contains(p.Id)&&p.Samples.Values.Any(s=>s.HistoryHandle is not null));
    public bool UsesGeometryWorldGrid=>geometryInputs.Any(g=>g.WorldGrid is not null);
    public RenderGeometryBufferInput[] InspectGeometryInputs()=>geometryInputs.ToArray();

    private HashSet<string> ValidateGeometryInputs()
    {
        var required=new HashSet<string>(StringComparer.Ordinal);
        var visiting=new HashSet<string>(StringComparer.Ordinal);
        if(geometryInputs.Length>16||geometryInputs.Select(g=>g.MeshId).Distinct(StringComparer.Ordinal).Count()!=geometryInputs.Length)
            throw new RenderContractException("GEOMETRY_BUFFER_CAPACITY");
        foreach(var input in geometryInputs)
        {
            input.Bounds.Validate();
            input.WorldGrid?.Validate();
            var buffer=buffers.SingleOrDefault(b=>b.Resource==input.ResourceId)??throw new RenderContractException("GEOMETRY_BUFFER_RESOURCE");
            if((buffer.Usage&RenderBufferUsage.VertexRead)==0||buffer.Format!=RenderBufferFormat.Rgba32Float||buffer.Lifetime!=RenderResourceLifetime.Retained||buffer.Extent.Width==0)
                throw new RenderContractException("GEOMETRY_BUFFER_LAYOUT");
            int elements=checked(buffer.Extent.Width*buffer.Extent.Height);
            if(elements%2!=0||elements/2 is <3 or >65536)throw new RenderContractException("GEOMETRY_BUFFER_VERTEX_COUNT");
            if(input.WorldGrid is {} grid&&(elements/2!=grid.Width*grid.Height||buffer.Extent.Width!=grid.Width*2||buffer.Extent.Height!=grid.Height))
                throw new RenderContractException("GEOMETRY_WORLD_GRID_LAYOUT");
            RequireProducer(input.ResourceId);
        }
        if(buffers.Any(b=>(b.Usage&RenderBufferUsage.VertexRead)!=0&&!geometryInputs.Any(g=>g.ResourceId==b.Resource)))
            throw new RenderContractException("GEOMETRY_BUFFER_BINDING_REQUIRED");
        return required;

        void RequireProducer(string resource)
        {
            var pass=passes.SingleOrDefault(p=>p.Writes(resource))??throw new RenderContractException("GEOMETRY_BUFFER_PRODUCER_REQUIRED");
            if(required.Contains(pass.Id))return;
            if(!visiting.Add(pass.Id))throw new RenderContractException("GEOMETRY_BUFFER_CYCLE");
            if(pass.Kind is not("compute" or "copy")||pass.UpdateMode!=RenderComputeUpdateMode.EveryFrame)
                throw new RenderContractException("GEOMETRY_BUFFER_PREPASS_UNSUPPORTED");
            foreach(var output in pass.OutputResources)
                if(buffers.Single(b=>b.Resource==output).Lifetime!=RenderResourceLifetime.Retained)
                    throw new RenderContractException("GEOMETRY_BUFFER_RETAINED_REQUIRED");
            if(pass.Kind=="copy")RequireProducer(pass.Input);
            if(pass.Shader?.Program.Parameters.Any(p=>p.Kind=="input"&&p.Name!="uv")==true)
                throw new RenderContractException("GEOMETRY_BUFFER_FRAME_INPUT_UNSUPPORTED");
            foreach(var sample in pass.Samples.Values)
            {
                if(sample.BufferProducer is {} producer)RequireProducer(producer.ResourceId);
                else if(sample.HistoryHandle is {} history&&history.ColorSpace==ShaderSemantic.None&&histories.Any(h=>h.Resource==history.ResourceId))continue;
                else if(sample.Kind=="texture2D"&&sample.Asset is not null||sample.Kind=="textureCube"&&sample.CubeAsset is not null)continue;
                else throw new RenderContractException("GEOMETRY_BUFFER_SCENE_DEPENDENCY: "+sample.Kind);
            }
            visiting.Remove(pass.Id);required.Add(pass.Id);
        }
    }
}
