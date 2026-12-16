using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

[Flags]
public enum RenderBufferUsage { StorageRead=1,StorageWrite=2,TransferRead=4,TransferWrite=8,VertexRead=16,All=15 }
/// <summary>Tightly packed first N authored float4 channels. Sampling missing numerical components returns zero, including alpha.</summary>
public enum RenderBufferFormat { R32Float=1, Rg32Float=2, Rgba32Float=4, Rgba16Float=5 }
/// <summary>Retained numerical Compute may reuse a completed result while all declared inputs are identical.</summary>
public enum RenderComputeUpdateMode { EveryFrame, WhenInputsChange }
/// <summary>A named numerical destination. Paired Compute writes both destinations in one dispatch.</summary>
public sealed record RenderComputeOutputBinding(string Name,RenderStorageBuffer Buffer);
/// <summary>A two dimensional numerical domain. Zero/zero follows render extent; the buffer format determines channels per element.</summary>
public readonly record struct RenderBufferExtent(int Width,int Height)
{
    [System.Text.Json.Serialization.JsonIgnore] internal RenderBudgetPolicy? DeviceBudget {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] internal int StorageTexelBytes {get;init;}
    public const int MaximumRenderLevel=11;
    public static RenderBufferExtent Render => new(0,0);
    /// <summary>Ceil(render extent / 2^level), independently on each axis. Level zero is Render.</summary>
    public static RenderBufferExtent RenderLevel(int level)
    {var value=new RenderBufferExtent(0,0){RelativeLevel=level};value.Validate();return value;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int RelativeLevel {get;init;}
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool RoundRenderLevelDown { get; init; }
    /// <summary>Explicit row-atlas slice count; zero preserves the ordinary fixed extent contract.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int LayerRows {get;init;}
    /// <summary>Height of each contiguous row-atlas slice.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SliceHeight {get;init;}
    /// <summary>Explicit contiguous row atlas: 2..4 slices, each at most 512 by 512, total height at most 1024. This does not change ordinary fixed extents or storage budgets.</summary>
    public static RenderBufferExtent LayeredRows(int width,int sliceHeight,int layers)
    {
        if(width is <1 or >512||sliceHeight is <1 or >512||layers is <2 or >4||sliceHeight*layers>1024)
            throw new RenderContractException("RENDER_BUFFER_LAYERED_ROWS");
        var value=new RenderBufferExtent(width,sliceHeight*layers){LayerRows=layers,SliceHeight=sliceHeight};value.Validate();return value;
    }
    public (int Width,int Height) Resolve(int width,int height)
    {
        Validate();if(Width!=0)return (Width,Height);
        if(width<1||height<1)throw new RenderContractException("RENDER_BUFFER_RENDER_EXTENT");
        int scale=1<<RelativeLevel;
        if (RoundRenderLevelDown) return (Math.Max(1, width / scale), Math.Max(1, height / scale));
        return (width/scale+(width%scale==0?0:1),height/scale+(height%scale==0?0:1));
    }
    internal void Validate()
    {
        if(RelativeLevel is <0 or >MaximumRenderLevel||RelativeLevel!=0&&(Width!=0||Height!=0))throw new RenderContractException("RENDER_BUFFER_RELATIVE_LEVEL");
        if(LayerRows!=0||SliceHeight!=0)
        {
            if(RelativeLevel!=0||Width is <1 or >512||SliceHeight is <1 or >512||LayerRows is <2 or >4
                ||Height!=SliceHeight*LayerRows||Height>1024)throw new RenderContractException("RENDER_BUFFER_LAYERED_ROWS");
        }
        else if((Width!=0||Height!=0)&&(Width<1||Height<1||DeviceBudget is null&&(Width>512||Height>512)))throw new RenderContractException("RENDER_BUFFER_EXTENT", "Standard fixed buffers allow up to 512 texels per side. Pack values into RGBA channels or use DeviceBudget for larger device-backed extents."); if(DeviceBudget is not null)RenderSceneBudget.BufferBytes(Width,Height,StorageTexelBytes==0?16:StorageTexelBytes,DeviceBudget);
    }
}
public sealed record RenderBufferInspection(string Id,string Resource,RenderBufferExtent Extent,RenderBufferUsage Usage)
{
    public RenderResourceLifetime Lifetime {get;init;}=RenderResourceLifetime.Retained;
    public RenderBufferFormat Format {get;init;}=RenderBufferFormat.Rgba32Float;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public TextureMipFilter MipFilter {get;init;}
}
internal sealed record RenderStorageBufferDefinition(string Id,string Resource,RenderBufferExtent Extent,RenderBufferUsage Usage,RenderResourceLifetime Lifetime=RenderResourceLifetime.Retained,RenderBufferFormat Format=RenderBufferFormat.Rgba32Float)
{
    internal bool PostRasterGlsl { get; init; }
    internal RenderDataTextureDefinition? DataTexture { get; init; }
    internal TextureMipFilter MipFilter { get; init; }
    internal long Bytes(int width, int height)
    {
        var extent = Extent.Resolve(width, height);
        return NumericTextureStorage.Bytes(extent.Width, extent.Height, Format, MipFilter);
    }
}
public sealed class RenderStorageBuffer
{
    internal ColorPipelineBuilder Owner {get;}
    internal string Id {get;}
    public string ResourceId { get; }
    public RenderBufferExtent Extent {get;}
    public RenderBufferUsage Usage {get;}
    public RenderResourceLifetime Lifetime {get;}
    public RenderBufferFormat Format {get;}
    public TextureMipFilter MipFilter { get; internal set; }
    internal NumericTextureLayout NumericLayout => NumericTextureStorage.Layout(Format, MipFilter);
    /// <summary>Declare this buffer's numerical sampler in a shader graph.</summary>
    public ShaderSampled2D Sampler(ShaderGraphBuilder graph, string name) => graph.StorageBuffer(name, NumericLayout);
    /// <summary>Build the Compute program for this target, including its storage format and mip update kernel.</summary>
    public ShaderProgram BuildGlslPass(ShaderGraphBuilder graph, string entry, ShaderExpr<ShaderFloat4> output)
    {
        var program = graph.Build(entry, output);
        if (!program.IsGlslPass)
            throw new RenderContractException("GLSL_TARGET_PASS_REQUIRED", "Use CompilePass to write a GLSL target.");
        return NumericLayout.IsExtended ? program.WithNumericTextures(program.Resources, NumericLayout) : program;
    }
    internal RenderDataTextureDefinition? DataTexture { get; init; }
    /// <summary>The NumericHistory owned by a GLSL target that declares a previous-frame sampler.</summary>
    public RenderHistory? PreviousFrame { get; internal set; }
    internal string? PreviousFrameSampler { get; set; }
    internal bool IsDeclaredGlslTarget { get; set; }
    internal bool PostRasterGlsl { get; set; }
    internal TextureFilter GlslPostFilter { get; set; } = TextureFilter.Nearest;
    internal TextureAddress GlslPostAddress { get; set; } = TextureAddress.Clamp;
    internal RenderStorageBuffer(ColorPipelineBuilder owner,string id,RenderBufferExtent extent,RenderBufferUsage usage,RenderResourceLifetime lifetime,RenderBufferFormat format)
    {Owner=owner;Id=id;ResourceId="user-buffer-"+id;Extent=extent;Usage=usage;Lifetime=lifetime;Format=format;}
}
public sealed partial class ColorPipelineBuilder
{
    public const long DefaultStorageBufferBudget=64L*1024*1024;
    public const long MaximumStorageBufferBudget=256L*1024*1024;
    private long storageBufferBudget=DefaultStorageBufferBudget;
    /// <summary>Explicit logical byte budget for all numerical buffers after render-relative resolution.</summary>
    public void StorageBudget(long bytes)
    {ValidateStorageBudget(bytes,ResourceProfile);storageBufferBudget=bytes;}
    internal static void ValidateStorageBudget(long bytes,RenderResourceProfile profile=RenderResourceProfile.Standard)
    {if(bytes<1||profile!=RenderResourceProfile.DeviceBudget&&bytes>MaximumStorageBufferBudget)throw new RenderContractException("RENDER_BUFFER_BUDGET");}
    /// <summary>Store same-extent numeric float4 data for the next completed rendering frame.</summary>
    public void StoreHistory(RenderHistory history,RenderStorageBuffer source)
    {
        if(history is null||history.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");
        if(history.ColorSpace!=ShaderSemantic.None)throw new RenderContractException("COLOR_HISTORY_SPACE");
        StoreBufferHistory(history,source);
    }
    public void StoreColorHistory(RenderHistory history,RenderStorageBuffer source,ShaderSemantic sourceSpace)
    {
        if(history is null||history.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");
        if(sourceSpace is not (ShaderSemantic.LinearColor or ShaderSemantic.SrgbColor)||history.ColorSpace!=sourceSpace)throw new RenderContractException("COLOR_HISTORY_SPACE");
        StoreBufferHistory(history,source);
    }
    private void StoreBufferHistory(RenderHistory history,RenderStorageBuffer source)
    {
        OwnBuffer(source,RenderBufferUsage.TransferRead);
        if(source.Format!=history.Format)throw new RenderContractException("COLOR_HISTORY_BUFFER_FORMAT_UNSUPPORTED");
        if(source.Extent!=history.Extent)throw new RenderContractException("COLOR_HISTORY_EXTENT");
        if(source.Lifetime!=RenderResourceLifetime.Retained)throw new RenderContractException("COLOR_HISTORY_RETAINED_SOURCE_REQUIRED");
        ReadBuffer(source,RenderBufferUsage.TransferRead);
        if(!historySources.TryAdd(history.Id,source.ResourceId))throw new RenderContractException("COLOR_HISTORY_STORE_DUPLICATE");
    }
    private readonly Dictionary<string,RenderStorageBuffer> buffers=new(StringComparer.Ordinal);
    private readonly HashSet<string> bufferWriters=new(StringComparer.Ordinal);
    public RenderStorageBuffer StorageBuffer(string id,RenderBufferExtent extent,RenderBufferUsage usage=RenderBufferUsage.All,RenderResourceLifetime lifetime=RenderResourceLifetime.Retained,RenderBufferFormat format=RenderBufferFormat.Rgba32Float)
        => DeclareStorageBuffer(id, extent, usage, lifetime, format);
    internal RenderStorageBuffer DeclareStorageBuffer(string id, RenderBufferExtent extent, RenderBufferUsage usage, RenderResourceLifetime lifetime,
        RenderBufferFormat format, bool numericTexture = false)
    {
        extent=extent with{DeviceBudget=ResourceProfile==RenderResourceProfile.DeviceBudget&&(extent.Width>512||extent.Height>512)?deviceBudget:null,StorageTexelBytes=format==RenderBufferFormat.Rgba16Float?8:0}; extent.Validate();if(usage==0||(usage&~(RenderBufferUsage.All|RenderBufferUsage.VertexRead))!=0)throw new RenderContractException("RENDER_BUFFER_USAGE");
        if(!Enum.IsDefined(lifetime))throw new RenderContractException("RENDER_RESOURCE_LIFETIME");
        if(!Enum.IsDefined(format)||format==RenderBufferFormat.Rgba16Float&&!numericTexture)throw new RenderContractException("RENDER_BUFFER_FORMAT");
        ChargeDeclaration(id); if(buffers.Count>=BufferCapacity)throw new RenderContractException("RENDER_BUFFER_CAPACITY", PassCapacityHint);
        if(!ValidId(id)||buffers.ContainsKey(id))throw new RenderContractException("RENDER_BUFFER_ID");
        var value=new RenderStorageBuffer(this,id,extent,usage,lifetime,format);buffers.Add(id,value);return value;
    }
    private void OwnBuffer(RenderStorageBuffer buffer,RenderBufferUsage usage)
    {if(buffer is null||buffer.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");if(buffer.DataTexture is not null&&(usage&(RenderBufferUsage.StorageWrite|RenderBufferUsage.TransferWrite))!=0)throw new RenderContractException("DATA_TEXTURE_CPU_WRITER_REQUIRED");if((buffer.Usage&usage)!=usage)throw new RenderContractException("RENDER_BUFFER_USAGE");}
    private void ReadBuffer(RenderStorageBuffer buffer,RenderBufferUsage usage)
    {OwnBuffer(buffer,usage);if(buffer.DataTexture is null&&!bufferWriters.Contains(buffer.Id))throw new RenderContractException("RENDER_BUFFER_PRODUCER_REQUIRED");}
    private void AddBufferPass(string id,string kind,string input,RenderStorageBuffer output,PostShaderPackage? shader,float[] values,Dictionary<string,float[]> uniforms,Dictionary<string,ColorSampleBinding> samples,RenderComputeUpdateMode updateMode=RenderComputeUpdateMode.EveryFrame,ComputePairBindingDefinition? pair=null)
    {
        if(bufferWriters.Contains(output.Id)||pair is {} additional&&additional.OtherResources().Any(resource=>bufferWriters.Contains(resource["user-buffer-".Length..])))throw new RenderContractException("RENDER_BUFFER_WRITER_DUPLICATE");
        ChargeDeclaration(id,shader is null?0:System.Text.Encoding.UTF8.GetByteCount(shader.Program.CanonicalJson)); if(passes.Count>=PassCapacity)throw new RenderContractException("COLOR_PLAN_CAPACITY", PassCapacityHint);
        if(!ValidId(id)||!ids.Add(id))throw new RenderContractException("COLOR_PLAN_ID");
        passes.Add(new("user-"+id,kind,input,null,output.ResourceId,ShaderSemantic.None,shader,values,uniforms){Samples=samples,UpdateMode=updateMode,ComputePair=pair});bufferWriters.Add(output.Id);
        if(pair is {} paired) foreach (string resource in paired.OtherResources()) bufferWriters.Add(resource["user-buffer-".Length..]);
    }
    public void Compute(string id,PostShaderPackage package,RenderStorageBuffer output,IReadOnlyDictionary<string,float[]>? uniforms=null,IReadOnlyDictionary<string,ColorSampleBinding>? samples=null)
        =>Compute(id,package,output,RenderComputeUpdateMode.EveryFrame,uniforms,samples);
    /// <summary>Opt-in reuse accepts immutable textures, runtime View values and preceding retained WhenInputsChange Compute buffers.</summary>
    public void Compute(string id,PostShaderPackage package,RenderStorageBuffer output,RenderComputeUpdateMode updateMode,IReadOnlyDictionary<string,float[]>? uniforms=null,IReadOnlyDictionary<string,ColorSampleBinding>? samples=null)
    {
        ArgumentNullException.ThrowIfNull(package);
        if(package.Program.ComputePairOutputs is not null)throw new RenderContractException("RENDER_COMPUTE_PAIR_BINDINGS_REQUIRED");
        ComputeCore(id,package,output,updateMode,uniforms,samples,null);
    }
    /// <summary>Atomically declare two named Float4/None outputs with the same RGBA32Float extent and lifetime.</summary>
    public void ComputePair(string id,PostShaderPackage package,RenderComputeOutputBinding first,RenderComputeOutputBinding second,RenderComputeUpdateMode updateMode=RenderComputeUpdateMode.EveryFrame,IReadOnlyDictionary<string,float[]>? uniforms=null,IReadOnlyDictionary<string,ColorSampleBinding>? samples=null)
        => ComputePairCore(id, package, first, second, updateMode, uniforms, samples, false);

    private void ComputePairCore(string id, PostShaderPackage package, RenderComputeOutputBinding first, RenderComputeOutputBinding second,
        RenderComputeUpdateMode updateMode, IReadOnlyDictionary<string,float[]>? uniforms, IReadOnlyDictionary<string,ColorSampleBinding>? samples, bool expandedHistoryStep)
        => ComputeOutputsCore(id, package, [first, second], updateMode, uniforms, samples, expandedHistoryStep);

    /// <summary>Declare all ordered outputs of a numerical MRT program with matching RGBA32Float destinations.</summary>
    public void ComputeOutputs(string id, PostShaderPackage package, IReadOnlyList<RenderComputeOutputBinding> outputs,
        RenderComputeUpdateMode updateMode = RenderComputeUpdateMode.EveryFrame, IReadOnlyDictionary<string,float[]>? uniforms = null,
        IReadOnlyDictionary<string,ColorSampleBinding>? samples = null)
        => ComputeOutputsCore(id, package, outputs, updateMode, uniforms, samples, false);

    private void ComputeOutputsCore(string id, PostShaderPackage package, IReadOnlyList<RenderComputeOutputBinding> outputs,
        RenderComputeUpdateMode updateMode, IReadOnlyDictionary<string,float[]>? uniforms, IReadOnlyDictionary<string,ColorSampleBinding>? samples, bool expandedHistoryStep)
    {
        ArgumentNullException.ThrowIfNull(package); ArgumentNullException.ThrowIfNull(outputs);
        if (package.Program.ComputePairOutputs is not { } pair || outputs.Count is < 2 or > 4
            || outputs.Any(output => output is null) || !outputs.Select(output => output.Name).SequenceEqual(pair.Ordered().Select(output => output.Name)))
            throw new RenderContractException("RENDER_COMPUTE_PAIR_NAMES", "List each declared output once, in GLSL layout location order.");
        var first = outputs[0]; var second = outputs[1];
        foreach (var output in outputs) OwnBuffer(output.Buffer, RenderBufferUsage.StorageWrite);
        if(outputs.Select(output=>output.Buffer.ResourceId).Distinct(StringComparer.Ordinal).Count()!=outputs.Count)throw new RenderContractException("RENDER_COMPUTE_PAIR_DESTINATIONS");
        if(outputs.Any(output=>output.Buffer.Format!=RenderBufferFormat.Rgba32Float))throw new RenderContractException("RENDER_COMPUTE_PAIR_FORMAT");
        if(outputs.Any(output=>output.Buffer.Extent!=first.Buffer.Extent))throw new RenderContractException("RENDER_COMPUTE_PAIR_EXTENT");
        if(outputs.Any(output=>output.Buffer.Lifetime!=first.Buffer.Lifetime))throw new RenderContractException("RENDER_COMPUTE_PAIR_LIFETIME");
        var samplers = new HashSet<string>(StringComparer.Ordinal);
        if (first.Buffer.PreviousFrameSampler is { } initial) samplers.Add(initial);
        foreach (var output in outputs.Skip(1))
        {
            if (package.Program.IsGlslPass)
            {
                RequireGlslTargetLayout(output.Buffer);
                if (output.Buffer.NumericLayout != package.Program.NumericTarget || output.Buffer.PreviousFrameSampler is { } sampler && !samplers.Add(sampler))
                    throw new RenderContractException("GLSL_PASS_PAIR_TARGET", "Use matching RGBA32F GLSL targets with distinct previous-frame sampler names.");
                samples = GlslHistorySamples(package.Program, output.Buffer, samples, expandedHistoryStep);
            }
            else if (output.Buffer.IsDeclaredGlslTarget) throw new RenderContractException("GLSL_TARGET_PASS_REQUIRED", "Use CompilePassOutputs to write GLSL targets.");
        }
        var bindings = new ComputePairBindingDefinition(first.Name, second.Name, second.Buffer.ResourceId)
        { Extras = outputs.Skip(2).Select(output => new RenderComputeOutputInspection(output.Name, output.Buffer.ResourceId)).ToArray() };
        ComputeCore(id,package,first.Buffer,updateMode,uniforms,samples,bindings,expandedHistoryStep);
        foreach (var output in outputs.Skip(1)) if (output.Buffer.PreviousFrame is { } previous) StoreHistory(previous, output.Buffer);
    }
    private void ComputeCore(string id,PostShaderPackage package,RenderStorageBuffer output,RenderComputeUpdateMode updateMode,IReadOnlyDictionary<string,float[]>? uniforms,IReadOnlyDictionary<string,ColorSampleBinding>? samples,ComputePairBindingDefinition? pair,bool expandedHistoryStep = false)
    {
        OwnBuffer(output,RenderBufferUsage.StorageWrite);ArgumentNullException.ThrowIfNull(package);
        if(!Enum.IsDefined(updateMode))throw new RenderContractException("RENDER_COMPUTE_UPDATE_MODE");
        bool glsl = package.Program.IsGlslPass;
        bool screen = glsl && (output.PostRasterGlsl || output.Extent.Width == 0);
        if (glsl)
        {
            RequireGlslTargetLayout(output);
            if (package.Program.NumericTarget != output.NumericLayout)
                throw new RenderContractException("GLSL_TARGET_PROGRAM_LAYOUT", "Build an extended GLSL pass with the destination's BuildGlslPass.");
            samples = GlslHistorySamples(package.Program, output, samples, expandedHistoryStep);
        }
        else if (output.IsDeclaredGlslTarget)
            throw new RenderContractException("GLSL_TARGET_PASS_REQUIRED", "Use CompilePass to write a GLSL target.");
        if(updateMode==RenderComputeUpdateMode.WhenInputsChange&&output.Lifetime!=RenderResourceLifetime.Retained)
            throw new RenderContractException("RENDER_COMPUTE_REUSE_RETAINED_REQUIRED");
        bool packed=output.Format is RenderBufferFormat.R32Float or RenderBufferFormat.Rg32Float||samples?.Values.Any(s=>s?.IsNarrowFloat==true)==true;
        string expected=ComputeShaderAuthoring.AbiFor(package.Program);
        if(ComputeShaderAuthoring.WithoutPackedBuffers(package.Manifest.BindingAbi)!=expected||packed&&!ComputeShaderAuthoring.UsesPackedBuffers(package.Manifest.BindingAbi)||package.Program.OutputSemantic!=ShaderSemantic.None)throw new RenderContractException("RENDER_COMPUTE_ABI");
        var (values,owned)=ValidateUniforms(package.Program,uniforms);var bindings=new Dictionary<string,ColorSampleBinding>(StringComparer.Ordinal);
        if((samples?.Count??0)!=package.Program.Resources.Length)throw new RenderContractException("COLOR_SAMPLE_BINDINGS");
        foreach(var r in package.Program.Resources)
        {
            if(samples is null||!samples.TryGetValue(r.Name,out var s)||s is null||r.Kind!=s.Kind)throw new RenderContractException("COLOR_SAMPLE_KIND");
            s.RequireNumericLayout(r);
            s.RequirePostImageSampler(r.Name, PostImageSampling.Names(package.Program).Contains(r.Name, StringComparer.Ordinal));
            if (screen && s.Kind != "storageBuffer" &&
                !(output.PostRasterGlsl && s is { Kind: "colorBuffer", Producer: not null }) &&
                !(output.PostRasterGlsl && (RenderViews.IsPostSamplerLayout(s.Asset) || s.ImageProducer?.Definition.RasterClear.HasValue == true)) &&
                s is not { Kind: "depth2D", DepthProducer: null }
                && s.ForwardShadowLightId is null)
                throw new RenderContractException("GLSL_SCREEN_TARGET_SAMPLE", "A GlslScreenTarget can read main depth, a named Forward sun, and numerical textures: " + r.Name + ".");
            if (glsl && !screen && s.Kind != "storageBuffer" && !RenderViews.IsPostSamplerLayout(s.Asset))
                throw new RenderContractException("GLSL_PASS_SAMPLE_RESOURCE", "GLSL prepasses require a numerical target, data texture, previous frame or earlier Forward view: " + r.Name + ".");
            if(s.BufferProducer is {} b){if(pair is not null&&(b.ResourceId==output.ResourceId||pair.OtherResources().Contains(b.ResourceId,StringComparer.Ordinal)))throw new RenderContractException("RENDER_COMPUTE_PAIR_INPUT_ALIAS");if(glsl&&!output.PostRasterGlsl)OwnBuffer(b,RenderBufferUsage.StorageRead);else ReadBuffer(b,RenderBufferUsage.StorageRead);}
            OwnImage(s);
            OwnSurface(s);
            if(s.Producer is {} c)Own(c);if(s.DepthProducer is {} d&&d.Owner!=this||s.HistoryHandle is {} h&&h.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");
            if(r.Semantic!=s.Semantic)throw new RenderContractException("COLOR_SAMPLE_SPACE");bindings.Add(r.Name,s);
        }
        if(updateMode==RenderComputeUpdateMode.WhenInputsChange)
        {
            if(package.Program.Parameters.Any(p=>p.Kind=="input"&&p.Name!="uv"&&!(glsl&&ShaderProgram.IsGlslPassDispatchInput(p))))throw new RenderContractException("RENDER_COMPUTE_REUSE_FRAME_INPUT");
            foreach(var binding in bindings)
            {
                var sample=binding.Value;
                if(sample.Kind=="texture2D"&&sample.Asset is not null||sample.Kind=="textureCube"&&sample.CubeAsset is not null)continue;
                if(sample.Kind=="storageBuffer"&&sample.BufferProducer is {} producer&&producer.Lifetime==RenderResourceLifetime.Retained
                    &&(glsl||producer.DataTexture is not null||passes.Any(p=>p.Writes(producer.ResourceId)&&p.Kind=="compute"&&p.UpdateMode==RenderComputeUpdateMode.WhenInputsChange)))continue;
                throw new RenderContractException("RENDER_COMPUTE_REUSE_FRAME_RESOURCE: "+binding.Key+"/"+sample.Kind);
            }
        }
        if(passes.SelectMany(p=>p.Samples.Values).Concat(bindings.Values).Where(s=>s.Asset is not null||s.CubeAsset is not null).Select(s=>s.Resource).Distinct(StringComparer.Ordinal).Count()>14)throw new RenderContractException("COLOR_SAMPLE_CAPACITY", SampleCapacityHint);
        AddBufferPass(id,"compute","dummy",output,package,values,owned,bindings,updateMode,pair);
        if (output.PreviousFrame is {} previous) StoreHistory(previous, output);
    }
    public void Copy(string id,RenderStorageBuffer input,RenderStorageBuffer output)
    {
        ReadBuffer(input,RenderBufferUsage.TransferRead);OwnBuffer(output,RenderBufferUsage.TransferWrite);
        if(input.ResourceId==output.ResourceId)throw new RenderContractException("RENDER_BUFFER_FEEDBACK");
        if(input.Extent!=output.Extent)throw new RenderContractException("RENDER_BUFFER_COPY_EXTENT");
        if(input.Format!=output.Format)throw new RenderContractException("RENDER_BUFFER_COPY_FORMAT");
        if (output.IsDeclaredGlslTarget) throw new RenderContractException("GLSL_TARGET_PASS_REQUIRED", "Use CompilePass to write a GLSL target.");
        AddBufferPass(id,"copy",input.ResourceId,output,null,[],new(StringComparer.Ordinal),new(StringComparer.Ordinal));
    }
}
