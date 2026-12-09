using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit current-frame numerical field read by a named Material program, before surface raster.</summary>
public sealed record RenderMaterialFieldInput(string ProgramId,string SampleName,string ResourceId,int Width,int Height,TextureFilter Filter,TextureAddress Address)
{
    /// <summary>Explicit row-atlas slice count; zero preserves the ordinary fixed extent contract.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int LayerRows {get;init;}
    /// <summary>Height of each contiguous row-atlas slice.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SliceHeight {get;init;}
    internal bool UsesThreeBudget { get; init; }
}

public sealed partial class ColorPipelineBuilder
{
    private readonly List<RenderMaterialFieldInput> materialInputs=[];
    internal bool HasMaterialFieldDeclarations => materialInputs.Count != 0;
    /// <summary>Register a fixed retained RGBA32Float Compute field for material sampling. Scene bindings must match this declaration.</summary>
    public void MaterialField(string programId,string sampleName,RenderStorageBuffer field,TextureFilter filter=TextureFilter.Linear,TextureAddress address=TextureAddress.Clamp)
        => RegisterMaterialField(programId, sampleName, field, filter, address, usesThreeBudget: false);

    internal void ThreeMaterialField(string programId, string sampleName, RenderStorageBuffer field, TextureFilter filter, TextureAddress address)
    {
        if (SceneScaleBudget is null) throw new RenderContractException("MATERIAL_FIELD_CAPACITY", FieldCapacityHint);
        RegisterMaterialField(programId, sampleName, field, filter, address, usesThreeBudget: true);
    }

    private void RegisterMaterialField(string programId, string sampleName, RenderStorageBuffer field,
        TextureFilter filter, TextureAddress address, bool usesThreeBudget)
    {
        OwnBuffer(field,RenderBufferUsage.StorageRead);ReadBuffer(field,RenderBufferUsage.StorageRead);
        if(!ShaderTypes.Identifier(programId)||!ShaderTypes.Identifier(sampleName))throw new RenderContractException("MATERIAL_FIELD_ID");
        if(!Enum.IsDefined(filter)||!Enum.IsDefined(address))throw new RenderContractException("MATERIAL_FIELD_SAMPLER");
        if(field.Lifetime!=RenderResourceLifetime.Retained||field.Format is not (RenderBufferFormat.Rgba32Float or RenderBufferFormat.Rgba16Float)||field.Extent.Width==0)
            throw new RenderContractException("MATERIAL_FIELD_LAYOUT");
        field.DataTexture?.RequireSampler(filter,address);
        ChargeDeclaration(sampleName, usesThreeBudget ? RenderDeclarationBudget.TextBytes(programId) : 0);if(SceneScaleBudget is null&&materialInputs.Count>=32||materialInputs.Any(i=>i.ProgramId==programId&&i.SampleName==sampleName))throw new RenderContractException("MATERIAL_FIELD_CAPACITY", ColorPipelineBuilder.FieldCapacityHint);
        materialInputs.Add(new(programId,sampleName,field.ResourceId,field.Extent.Width,field.Extent.Height,filter,address){LayerRows=field.Extent.LayerRows,SliceHeight=field.Extent.SliceHeight,UsesThreeBudget=usesThreeBudget});
    }
}

public sealed partial class ColorPipelinePlan
{
    /// <summary>Explicit retained numerical fields sampled by the completed Forward GPU1 frame.</summary>
    public const string ForwardMaterialFieldCapability="forward-material-field-v1";
    private readonly RenderMaterialFieldInput[] materialInputs;
    private readonly HashSet<string> materialPrepassIds;
    internal IReadOnlyList<RenderMaterialFieldInput> MaterialInputs=>materialInputs;
    internal RenderBudgetPolicy? MaterialFieldExtentBudget => ResourceProfile == RenderResourceProfile.DeviceBudget ? BudgetPolicy : null;
    internal IReadOnlySet<string> MaterialPrepassIds=>materialPrepassIds;
    public bool UsesMaterialFields=>materialInputs.Length!=0;
    internal bool UsesExpandedThreeMaterialInputs { get; }
    internal void ValidateThreeMaterialFieldProgram(RenderMaterialFieldInput input, ShaderProgram fragment)
    {
        if (UsesExpandedThreeMaterialInputs && (!fragment.UsesThreeNumericPolicy || !MaterialShaderAuthoring.UsesDeviceAbi(fragment)))
            throw new RenderContractException("MATERIAL_FIELD_PROGRAM_DECLARATION",
                $"Expanded Three material inputs require a Three DeviceBudget program. '{input.ProgramId}/{input.SampleName}' does not use that ABI.");
    }
    public RenderMaterialFieldInput[] InspectMaterialInputs()=>materialInputs.ToArray();
    private HashSet<string> ValidateMaterialInputs()
    {
        var required=new HashSet<string>(StringComparer.Ordinal);var visiting=new HashSet<string>(StringComparer.Ordinal);
        if(ResourceProfile!=RenderResourceProfile.DeviceBudget&&materialInputs.Length>32||materialInputs.Select(i=>(i.ProgramId,i.SampleName)).Distinct().Count()!=materialInputs.Length
            ||ResourceProfile!=RenderResourceProfile.DeviceBudget&&materialInputs.GroupBy(i=>i.ProgramId).Any(g=>g.Count()>4))throw new RenderContractException("MATERIAL_FIELD_CAPACITY", ColorPipelineBuilder.FieldCapacityHint);
        foreach(var input in materialInputs)
        {
            if(!ShaderTypes.Identifier(input.ProgramId)||!ShaderTypes.Identifier(input.SampleName)||!Enum.IsDefined(input.Filter)||!Enum.IsDefined(input.Address))throw new RenderContractException("MATERIAL_FIELD_ID");
            var buffer=buffers.SingleOrDefault(b=>b.Resource==input.ResourceId)??throw new RenderContractException("MATERIAL_FIELD_RESOURCE");
            if((buffer.Usage&RenderBufferUsage.StorageRead)==0||buffer.Format is not (RenderBufferFormat.Rgba32Float or RenderBufferFormat.Rgba16Float)||buffer.Lifetime!=RenderResourceLifetime.Retained
                ||buffer.Extent.Width==0||input.Width!=buffer.Extent.Width||input.Height!=buffer.Extent.Height
                ||input.LayerRows!=buffer.Extent.LayerRows||input.SliceHeight!=buffer.Extent.SliceHeight)throw new RenderContractException("MATERIAL_FIELD_LAYOUT");
            new RenderMaterialFieldBinding(input.ResourceId, input.Width, input.Height, input.Filter, input.Address)
                { LayerRows = input.LayerRows, SliceHeight = input.SliceHeight }.Validate(MaterialFieldExtentBudget);
            RequireProducer(input.ResourceId);
        }
        return required;
        void RequireProducer(string resource)
        {
            if(buffers.Any(b=>b.Resource==resource&&b.DataTexture is not null))return;
            var pass=passes.SingleOrDefault(p=>p.Writes(resource))??throw new RenderContractException("MATERIAL_FIELD_PRODUCER_REQUIRED");
            if(required.Contains(pass.Id))return;
            if(!visiting.Add(pass.Id))throw new RenderContractException("MATERIAL_FIELD_CYCLE");
            if(pass.Kind is not("compute" or "copy"))throw new RenderContractException("MATERIAL_FIELD_PREPASS_UNSUPPORTED");
            foreach(var output in pass.OutputResources)
                if(buffers.Single(b=>b.Resource==output).Lifetime!=RenderResourceLifetime.Retained)throw new RenderContractException("MATERIAL_FIELD_RETAINED_REQUIRED");
            if(pass.Kind=="copy")RequireProducer(pass.Input);
            if(pass.Shader?.Program.Parameters.Any(p=>p.Kind=="input"&&p.Name!="uv"&&!(pass.Shader.Program.IsGlslPass&&ShaderProgram.IsGlslPassDispatchInput(p)))==true)throw new RenderContractException("MATERIAL_FIELD_FRAME_INPUT_UNSUPPORTED");
            foreach(var sample in pass.Samples.Values)
            {
                if(sample.BufferProducer is {} producer)RequireProducer(producer.ResourceId);
                else if(sample.HistoryHandle is {} history&&history.ColorSpace==ShaderSemantic.None&&histories.Any(h=>h.Resource==history.ResourceId))continue;
                else if(sample.Kind=="texture2D"&&sample.Asset is not null||sample.Kind=="textureCube"&&sample.CubeAsset is not null)continue;
                else throw new RenderContractException("MATERIAL_FIELD_SCENE_DEPENDENCY: "+sample.Kind);
            }
            visiting.Remove(pass.Id);required.Add(pass.Id);
        }
    }
}
