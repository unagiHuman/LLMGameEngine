using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

[Flags]
public enum RenderBufferUsage { StorageRead=1,StorageWrite=2,TransferRead=4,TransferWrite=8,All=15 }
/// <summary>Tightly packed first N authored float4 channels. Sampling missing numerical components returns zero, including alpha.</summary>
public enum RenderBufferFormat { R32Float=1, Rg32Float=2, Rgba32Float=4 }
/// <summary>A two dimensional numerical domain. Zero/zero follows render extent; the buffer format determines channels per element.</summary>
public readonly record struct RenderBufferExtent(int Width,int Height)
{
    public const int MaximumRenderLevel=11;
    public static RenderBufferExtent Render => new(0,0);
    /// <summary>Ceil(render extent / 2^level), independently on each axis. Level zero is Render.</summary>
    public static RenderBufferExtent RenderLevel(int level)
    {var value=new RenderBufferExtent(0,0){RelativeLevel=level};value.Validate();return value;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int RelativeLevel {get;init;}
    public (int Width,int Height) Resolve(int width,int height)
    {
        Validate();if(Width!=0)return (Width,Height);
        if(width<1||height<1)throw new RenderContractException("RENDER_BUFFER_RENDER_EXTENT");
        int scale=1<<RelativeLevel;return (width/scale+(width%scale==0?0:1),height/scale+(height%scale==0?0:1));
    }
    internal void Validate()
    {
        if(RelativeLevel is <0 or >MaximumRenderLevel||RelativeLevel!=0&&(Width!=0||Height!=0))throw new RenderContractException("RENDER_BUFFER_RELATIVE_LEVEL");
        if((Width!=0||Height!=0)&&(Width is <1 or >512||Height is <1 or >512))throw new RenderContractException("RENDER_BUFFER_EXTENT");
    }
}
public sealed record RenderBufferInspection(string Id,string Resource,RenderBufferExtent Extent,RenderBufferUsage Usage)
{public RenderResourceLifetime Lifetime {get;init;}=RenderResourceLifetime.Retained;public RenderBufferFormat Format {get;init;}=RenderBufferFormat.Rgba32Float;}
internal sealed record RenderStorageBufferDefinition(string Id,string Resource,RenderBufferExtent Extent,RenderBufferUsage Usage,RenderResourceLifetime Lifetime=RenderResourceLifetime.Retained,RenderBufferFormat Format=RenderBufferFormat.Rgba32Float);
public sealed class RenderStorageBuffer
{
    internal ColorPipelineBuilder Owner {get;}
    internal string Id {get;}
    public string ResourceId=>"user-buffer-"+Id;
    public RenderBufferExtent Extent {get;}
    public RenderBufferUsage Usage {get;}
    public RenderResourceLifetime Lifetime {get;}
    public RenderBufferFormat Format {get;}
    internal RenderStorageBuffer(ColorPipelineBuilder owner,string id,RenderBufferExtent extent,RenderBufferUsage usage,RenderResourceLifetime lifetime,RenderBufferFormat format)
    {Owner=owner;Id=id;Extent=extent;Usage=usage;Lifetime=lifetime;Format=format;}
}
public sealed partial class ColorPipelineBuilder
{
    public const long DefaultStorageBufferBudget=64L*1024*1024;
    public const long MaximumStorageBufferBudget=256L*1024*1024;
    private long storageBufferBudget=DefaultStorageBufferBudget;
    /// <summary>Explicit logical byte budget for all numerical buffers after render-relative resolution.</summary>
    public void StorageBudget(long bytes)
    {ValidateStorageBudget(bytes);storageBufferBudget=bytes;}
    internal static void ValidateStorageBudget(long bytes)
    {if(bytes is <1 or >MaximumStorageBufferBudget)throw new RenderContractException("RENDER_BUFFER_BUDGET");}
    /// <summary>Store same-extent numeric float4 data for the next completed rendering frame.</summary>
    public void StoreHistory(RenderHistory history,RenderStorageBuffer source)
    {
        if(history is null||history.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");
        if(history.ColorSpace!=ShaderSemantic.None)throw new RenderContractException("COLOR_HISTORY_SPACE");
        OwnBuffer(source,RenderBufferUsage.TransferRead);
        if(source.Format!=RenderBufferFormat.Rgba32Float)throw new RenderContractException("COLOR_HISTORY_BUFFER_FORMAT_UNSUPPORTED");
        if(source.Extent!=RenderBufferExtent.Render)throw new RenderContractException("COLOR_HISTORY_EXTENT");
        if(source.Lifetime!=RenderResourceLifetime.Retained)throw new RenderContractException("COLOR_HISTORY_RETAINED_SOURCE_REQUIRED");
        ReadBuffer(source,RenderBufferUsage.TransferRead);
        if(!historySources.TryAdd(history.Id,source.ResourceId))throw new RenderContractException("COLOR_HISTORY_STORE_DUPLICATE");
    }
    private readonly Dictionary<string,RenderStorageBuffer> buffers=new(StringComparer.Ordinal);
    private readonly HashSet<string> bufferWriters=new(StringComparer.Ordinal);
    public RenderStorageBuffer StorageBuffer(string id,RenderBufferExtent extent,RenderBufferUsage usage=RenderBufferUsage.All,RenderResourceLifetime lifetime=RenderResourceLifetime.Retained,RenderBufferFormat format=RenderBufferFormat.Rgba32Float)
    {
        extent.Validate();if(usage==0||(usage&~RenderBufferUsage.All)!=0)throw new RenderContractException("RENDER_BUFFER_USAGE");
        if(!Enum.IsDefined(lifetime))throw new RenderContractException("RENDER_RESOURCE_LIFETIME");
        if(!Enum.IsDefined(format))throw new RenderContractException("RENDER_BUFFER_FORMAT");
        if(buffers.Count>=BufferCapacity)throw new RenderContractException("RENDER_BUFFER_CAPACITY");
        if(!ValidId(id)||buffers.ContainsKey(id))throw new RenderContractException("RENDER_BUFFER_ID");
        var value=new RenderStorageBuffer(this,id,extent,usage,lifetime,format);buffers.Add(id,value);return value;
    }
    private void OwnBuffer(RenderStorageBuffer buffer,RenderBufferUsage usage)
    {if(buffer is null||buffer.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");if((buffer.Usage&usage)!=usage)throw new RenderContractException("RENDER_BUFFER_USAGE");}
    private void ReadBuffer(RenderStorageBuffer buffer,RenderBufferUsage usage)
    {OwnBuffer(buffer,usage);if(!bufferWriters.Contains(buffer.Id))throw new RenderContractException("RENDER_BUFFER_PRODUCER_REQUIRED");}
    private void AddBufferPass(string id,string kind,string input,RenderStorageBuffer output,PostShaderPackage? shader,float[] values,Dictionary<string,float[]> uniforms,Dictionary<string,ColorSampleBinding> samples)
    {
        if(bufferWriters.Contains(output.Id))throw new RenderContractException("RENDER_BUFFER_WRITER_DUPLICATE");
        if(passes.Count>=PassCapacity)throw new RenderContractException("COLOR_PLAN_CAPACITY");
        if(!ValidId(id)||!ids.Add(id))throw new RenderContractException("COLOR_PLAN_ID");
        passes.Add(new("user-"+id,kind,input,null,output.ResourceId,ShaderSemantic.None,shader,values,uniforms){Samples=samples});bufferWriters.Add(output.Id);
    }
    public void Compute(string id,PostShaderPackage package,RenderStorageBuffer output,IReadOnlyDictionary<string,float[]>? uniforms=null,IReadOnlyDictionary<string,ColorSampleBinding>? samples=null)
    {
        OwnBuffer(output,RenderBufferUsage.StorageWrite);ArgumentNullException.ThrowIfNull(package);
        bool packed=output.Format!=RenderBufferFormat.Rgba32Float||samples?.Values.Any(s=>s?.BufferProducer?.Format is {} format&&format!=RenderBufferFormat.Rgba32Float)==true;
        string expected=ComputeShaderAuthoring.AbiFor(package.Program);
        if(ComputeShaderAuthoring.WithoutPackedBuffers(package.Manifest.BindingAbi)!=expected||packed&&!ComputeShaderAuthoring.UsesPackedBuffers(package.Manifest.BindingAbi)||package.Program.OutputSemantic!=ShaderSemantic.None)throw new RenderContractException("RENDER_COMPUTE_ABI");
        var (values,owned)=ValidateUniforms(package.Program,uniforms);var bindings=new Dictionary<string,ColorSampleBinding>(StringComparer.Ordinal);
        if((samples?.Count??0)!=package.Program.Resources.Length)throw new RenderContractException("COLOR_SAMPLE_BINDINGS");
        foreach(var r in package.Program.Resources)
        {
            if(samples is null||!samples.TryGetValue(r.Name,out var s)||s is null||r.Kind!=s.Kind)throw new RenderContractException("COLOR_SAMPLE_KIND");
            if(s.BufferProducer is {} b)ReadBuffer(b,RenderBufferUsage.StorageRead);
            OwnSurface(s);
            if(s.Producer is {} c)Own(c);if(s.DepthProducer is {} d&&d.Owner!=this||s.HistoryHandle is {} h&&h.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");
            if(r.Semantic!=s.Semantic)throw new RenderContractException("COLOR_SAMPLE_SPACE");bindings.Add(r.Name,s);
        }
        if(passes.SelectMany(p=>p.Samples.Values).Concat(bindings.Values).Where(s=>s.Asset is not null).Select(s=>s.Resource).Distinct(StringComparer.Ordinal).Count()>14)throw new RenderContractException("COLOR_SAMPLE_CAPACITY");
        AddBufferPass(id,"compute","dummy",output,package,values,owned,bindings);
    }
    public void Copy(string id,RenderStorageBuffer input,RenderStorageBuffer output)
    {
        ReadBuffer(input,RenderBufferUsage.TransferRead);OwnBuffer(output,RenderBufferUsage.TransferWrite);
        if(input.ResourceId==output.ResourceId)throw new RenderContractException("RENDER_BUFFER_FEEDBACK");
        if(input.Extent!=output.Extent)throw new RenderContractException("RENDER_BUFFER_COPY_EXTENT");
        if(input.Format!=output.Format)throw new RenderContractException("RENDER_BUFFER_COPY_FORMAT");
        AddBufferPass(id,"copy",input.ResourceId,output,null,[],new(StringComparer.Ordinal),new(StringComparer.Ordinal));
    }
}
