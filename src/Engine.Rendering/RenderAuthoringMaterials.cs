namespace Engine.Rendering;

/// <summary>An owned, uncooked named Material program. Runtime bindings refer to Id; compiled products belong to adapters.</summary>
public sealed record RenderAuthoringMaterialProgram(string Id, ShaderProgram Fragment, ShaderProgram Vertex)
{
    /// <summary>Checks the bounded common Browser Material shape before compilation. Shader target capabilities are checked by the target adapter.</summary>
    public RenderingAuthoringDiagnostic[] CheckWebGpu()
    {
        var diagnostics = new List<RenderingAuthoringDiagnostic>(); string subject = "material-program:" + Id;
        void Reject(string code, string message, string expected, string actual) => diagnostics.Add(RenderingAuthoringDiagnostics.Create(code,
            message, subject, expected, actual, target: "webgpu", connectionPath: [subject]));
        if (Fragment.SurfaceOutputs?.Raster is not null)
            Reject("MATERIAL_RASTER_MRT_WEBGPU", "Raster MRT is available in opaque Windows Vulkan Forward.", "Windows Vulkan Forward", "WebGPU");
        if (Vertex.CanonicalJson != MaterialShaderAuthoring.Vertex().CanonicalJson)
            Reject("TARGET_MATERIAL_VERTEX_UNSUPPORTED", "The common Browser Material requires the identity Vertex program."
                +(Vertex.HasGlslVertex?" "+ShaderGlslVaryings.ForwardSupport:""), "identity Vertex", Vertex.EntryPoint);
        if (Fragment.SurfaceOutputs is null || MaterialShaderAuthoring.IsPremultiplied(Fragment) || MaterialShaderAuthoring.IsTemporal(Fragment))
            Reject("TARGET_MATERIAL_SURFACE_UNSUPPORTED", "The common Browser Material requires an opaque Surface program."+
                (MaterialSceneSampling.UsesScene(Fragment)?" "+MaterialSceneSampling.ForwardSupport:Fragment.HasGlslTranslucentMaterial?" "+MaterialShaderAuthoring.GlslTranslucentSupport:""), "opaque Surface", Fragment.EntryPoint);
        foreach (var resource in Fragment.Resources)
            if (resource.Kind != "texture2D" && resource.Kind != "storageBuffer" && !(resource.Kind == "sceneLights" && MaterialShaderAuthoring.IsStraightAlpha(Fragment)) && !RenderShadowSampling.IsShadow(resource.Kind))
                Reject("TARGET_MATERIAL_RESOURCE_UNSUPPORTED", "The common Browser Material supports Texture2D, retained RGBA32F fields and owned Shadow.", "texture2D, storageBuffer or owned Shadow", resource.Kind + ":" + resource.Name);
        if(MaterialShaderAuthoring.UsesDeviceAbi(Fragment))Reject("TARGET_MATERIAL_DEVICE_ABI_UNSUPPORTED","新Material ABIはVulkanの実device上限検査を必要とします。","Vulkan",MaterialShaderAuthoring.DeviceBindingAbi);
        // Material worldPosition/worldNormal inputs are raster varyings, not the Color/Compute implicit View inputs.
        if (Fragment.Nodes.Any(n => n.Operation.StartsWith("View", StringComparison.Ordinal) || n.Operation.StartsWith("PreviousView", StringComparison.Ordinal)))
            Reject("TARGET_MATERIAL_VIEW_UNSUPPORTED", "Material Surface does not provide the Color/Compute View reconstruction ABI.", "raster Material inputs", "View shader node");
        return diagnostics.ToArray();
    }
}

/// <summary>An explicit current retained RGBA32F field read before surface raster.</summary>
public sealed record RenderAuthoringMaterialFieldInput(string ProgramId, string SampleName, string ResourceId,
    int Width, int Height, TextureFilter Filter, TextureAddress Address);

public sealed partial class RenderAuthoringPlan
{
    private readonly RenderAuthoringMaterialProgram[] materialPrograms;
    private readonly RenderAuthoringMaterialFieldInput[] materialInputs;
    private readonly string[] materialPrepassIds;
    public RenderAuthoringMaterialProgram[] InspectMaterialPrograms() => materialPrograms.ToArray();
    public RenderAuthoringMaterialFieldInput[] InspectMaterialInputs() => materialInputs.ToArray();
    public string[] InspectMaterialPrepassIds() => materialPrepassIds.ToArray();
    public bool UsesMaterialFields => materialInputs.Length != 0;
}

public sealed partial class RenderAuthoringBuilder
{
    public const int MaximumMaterialPrograms = 8, MaximumMaterialInputs = 32;
    private readonly Dictionary<string, RenderAuthoringMaterialProgram> materialPrograms = new(StringComparer.Ordinal);
    private readonly List<RenderAuthoringMaterialFieldInput> materialInputs = [];

    /// <summary>Retain public Shader IR without compiling it. The existing Windows Material contract validates the pair.</summary>
    public void MaterialProgram(string id, ShaderProgram fragment, ShaderProgram? vertex = null)
    {
        if (!ShaderTypes.Identifier(id)) throw new RenderContractException("AUTHORING_MATERIAL_PROGRAM_ID");
        ArgumentNullException.ThrowIfNull(fragment); vertex ??= MaterialShaderAuthoring.Vertex();
        if (fragment.Nodes.Any(n => n.Operation.StartsWith("View", StringComparison.Ordinal) || n.Operation.StartsWith("PreviousView", StringComparison.Ordinal)))
            throw new RenderContractException("AUTHORING_MATERIAL_VIEW_UNSUPPORTED");
        MaterialShaderAuthoring.Validate(fragment, vertex);
        ChargeDeclaration(id);if (SceneScaleBudget is null&&materialPrograms.Count >= MaximumMaterialPrograms) throw new RenderContractException("AUTHORING_MATERIAL_PROGRAM_CAPACITY");
        if (!materialPrograms.TryAdd(id, new(id, fragment, vertex))) throw new RenderContractException("AUTHORING_MATERIAL_PROGRAM_DUPLICATE");
    }

    /// <summary>Bind one named numerical shader resource to an owned fixed retained field. The Scene supplies matching metadata.</summary>
    public void MaterialField(string programId, string sampleName, RenderAuthoringStorageBuffer field,
        TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Clamp)
    {
        ReadBuffer(field, RenderAuthoringBufferUsage.StorageRead);
        if (!ShaderTypes.Identifier(programId) || !ShaderTypes.Identifier(sampleName)) throw new RenderContractException("AUTHORING_MATERIAL_FIELD_ID");
        if (!Enum.IsDefined(filter) || !Enum.IsDefined(address)) throw new RenderContractException("AUTHORING_MATERIAL_FIELD_SAMPLER");
        ValidateMaterialFieldBuffer(field);
        ChargeDeclaration(sampleName);if (SceneScaleBudget is null&&(materialInputs.Count >= MaximumMaterialInputs || materialInputs.Count(i => i.ProgramId == programId) >= MaterialProgramBinding.MaximumFields))
            throw new RenderContractException("AUTHORING_MATERIAL_FIELD_CAPACITY");
        if (materialInputs.Any(i => i.ProgramId == programId && i.SampleName == sampleName)) throw new RenderContractException("AUTHORING_MATERIAL_FIELD_DUPLICATE");
        materialInputs.Add(new(programId, sampleName, field.ResourceId, field.Extent.Width, field.Extent.Height, filter, address));
    }

    private static void ValidateMaterialFieldBuffer(RenderAuthoringStorageBuffer field)
    {
        if (field.Lifetime != RenderAuthoringResourceLifetime.Retained || field.Format != RenderAuthoringBufferFormat.Rgba32Float
            || field.Extent.Width is < 1 or > 512 || field.Extent.Height is < 1 or > 512)
            throw new RenderContractException("AUTHORING_MATERIAL_FIELD_LAYOUT");
    }

    private string[] ValidateMaterialResources()
    {
        foreach (var program in materialPrograms.Values)
            foreach (var resource in MaterialShaderAuthoring.FieldResources(program.Fragment))
                if (!materialInputs.Any(i => i.ProgramId == program.Id && i.SampleName == resource.Name))
                    throw new RenderContractException("AUTHORING_MATERIAL_FIELD_DECLARATION_REQUIRED");
        var required = new HashSet<string>(StringComparer.Ordinal); var visiting = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in materialInputs)
        {
            if (!materialPrograms.TryGetValue(input.ProgramId, out var program)
                || !MaterialShaderAuthoring.FieldResources(program.Fragment).Any(r => r.Name == input.SampleName))
                throw new RenderContractException("AUTHORING_MATERIAL_FIELD_PROGRAM_DECLARATION");
            var field = buffers.Values.Single(b => b.ResourceId == input.ResourceId); ValidateMaterialFieldBuffer(field);
            RequireProducer(input.ResourceId);
        }
        return passes.Where(p => required.Contains(p.Id)).Select(p => p.Id).ToArray();

        void RequireProducer(string resource)
        {
            var pass = passes.SingleOrDefault(p => p.Writes(resource)) ?? throw new RenderContractException("AUTHORING_MATERIAL_FIELD_PRODUCER_REQUIRED");
            if (required.Contains(pass.Id)) return;
            if (!visiting.Add(pass.Id)) throw new RenderContractException("AUTHORING_MATERIAL_FIELD_CYCLE");
            if (pass.Kind is not ("compute" or "copy")) throw new RenderContractException("AUTHORING_MATERIAL_FIELD_PREPASS_UNSUPPORTED");
            if (pass.OutputResources.Any(r => buffers.Values.Single(b => b.ResourceId == r).Lifetime != RenderAuthoringResourceLifetime.Retained))
                throw new RenderContractException("AUTHORING_MATERIAL_FIELD_RETAINED_REQUIRED");
            if (pass.Kind == "copy") RequireProducer(pass.Input);
            if (pass.Program is { } motionProgram && RenderMotionSampling.RequiresMotion(motionProgram))
                throw new RenderContractException("AUTHORING_MATERIAL_FIELD_MOTION_PREPASS_UNSUPPORTED");
            if (pass.Program is { } shader && (RenderViewInputs.RequiresImplicitDepth(shader)
                || shader.Parameters.Any(p => p.Kind == "input" && p.Name != "uv")))
                throw new RenderContractException("AUTHORING_MATERIAL_FIELD_FRAME_INPUT_UNSUPPORTED");
            foreach (var sample in pass.Samples.Values)
            {
                if (buffers.Values.Any(b => b.ResourceId == sample.ResourceId)) RequireProducer(sample.ResourceId);
                else if (histories.Values.Any(h => h.ResourceId == sample.ResourceId && h.ColorSpace == ShaderSemantic.None)) continue;
                else if (sample.Kind == "texture2D" && textures.Values.Any(t => t.ResourceId == sample.ResourceId)) continue;
                else if (sample.Kind == "textureCube" && cubes.Values.Any(c => c.ResourceId == sample.ResourceId)) continue;
                else throw new RenderContractException("AUTHORING_MATERIAL_FIELD_SCENE_DEPENDENCY");
            }
            visiting.Remove(pass.Id); required.Add(pass.Id);
        }
    }
}
