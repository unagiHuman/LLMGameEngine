using Engine.Rendering;
namespace Engine.Rendering.Vulkan;

/// <summary>Owned named Cook products and optional stable Material-ID defaults for portable development pipelines.</summary>
public sealed class MaterialProgramLibrary
{
    public const int MaximumPrograms=8,MaximumMaterials=128;
    private readonly Dictionary<string,MaterialShaderPackage> programs;
    private readonly Dictionary<string,MaterialProgramBinding> defaults;
    private readonly Dictionary<string,RenderDirectionalShadow> shadows;
    public RenderBudgetPolicy? DeviceBudget {get;}
    internal bool IsAuthorComposition {get;}
    internal bool UsesCoverageShadowDepth { get; }
    internal Dictionary<string, MaterialShaderPackage>.ValueCollection Packages => programs.Values;
    internal bool RequiresOpaqueDepth { get; }
    internal bool UsesTransparentTemporal { get; }
    public IReadOnlyDictionary<string,MaterialShaderPackage> Programs=>new Dictionary<string,MaterialShaderPackage>(programs,StringComparer.Ordinal);
    public IReadOnlyDictionary<string,MaterialProgramBinding> Defaults=>new Dictionary<string,MaterialProgramBinding>(defaults,StringComparer.Ordinal);
    public IReadOnlyDictionary<string,RenderDirectionalShadow> DeclaredShadows=>new Dictionary<string,RenderDirectionalShadow>(shadows,StringComparer.Ordinal);
    public MaterialProgramLibrary(IReadOnlyDictionary<string,MaterialShaderPackage> programs,IReadOnlyDictionary<string,MaterialProgramBinding>? defaults=null,IReadOnlyDictionary<string,RenderDirectionalShadow>? shadows=null)
        :this(programs,defaults,shadows,null){}
    public MaterialProgramLibrary(IReadOnlyDictionary<string,MaterialShaderPackage> programs,IReadOnlyDictionary<string,MaterialProgramBinding>? defaults,IReadOnlyDictionary<string,RenderDirectionalShadow>? shadows,RenderBudgetPolicy? deviceBudget)
        :this(programs,defaults,shadows,deviceBudget,isAuthorComposition:false){}
    internal MaterialProgramLibrary(IReadOnlyDictionary<string,MaterialShaderPackage> programs,IReadOnlyDictionary<string,MaterialProgramBinding>? defaults,IReadOnlyDictionary<string,RenderDirectionalShadow>? shadows,RenderBudgetPolicy? deviceBudget,bool isAuthorComposition)
    {
        ArgumentNullException.ThrowIfNull(programs);
        DeviceBudget=deviceBudget;
        IsAuthorComposition=isAuthorComposition;
        ValidateCapacity(programs.Count, defaults?.Count ?? 0, deviceBudget);
        this.programs=new(StringComparer.Ordinal);this.defaults=new(StringComparer.Ordinal);this.shadows=new(StringComparer.Ordinal);
        if((shadows?.Count??0)>1)throw new RenderContractException("RENDER_SHADOW_CAPACITY");
        foreach(var p in shadows??new Dictionary<string,RenderDirectionalShadow>()){if(p.Value is null||p.Key!=p.Value.Id)throw new RenderContractException("RENDER_SHADOW_ID");this.shadows.Add(p.Key,p.Value);}
        foreach(var p in programs){if(string.IsNullOrWhiteSpace(p.Key)||p.Key.Length>64||p.Key.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_')||p.Value is null)throw new RenderContractException("MATERIAL_PROGRAM_ID");_=new MaterialProgramBinding(p.Key);this.programs.Add(p.Key,p.Value);}
        UsesTransparentTemporal = Packages.Any(static p => MaterialShaderAuthoring.IsTemporal(p.Fragment));
        RequiresOpaqueDepth = Packages.Any(static p => MaterialShaderAuthoring.RequiresOpaqueDepth(p.Fragment));
        UsesCoverageShadowDepth = this.programs.Values.Any(package => package.Manifest.ShadowDepth != ShadowDepthMode.Legacy);
        foreach(var p in defaults??new Dictionary<string,MaterialProgramBinding>()){if(string.IsNullOrWhiteSpace(p.Key)||p.Key.Length>128||p.Value is null)throw new RenderContractException("MATERIAL_PROGRAM_MATERIAL_ID");ValidateDefault(p.Value);this.defaults.Add(p.Key,p.Value);}
        if (IsAuthorComposition) ValidateAuthorComposition();
        long textureBytes=checked(this.defaults.Values.SelectMany(b=>b.Textures.Values).DistinctBy(t=>t.ContentSha256).Sum(t=>(long)t.LogicalBytes)+this.defaults.Values.SelectMany(b=>b.Cubes.Values).DistinctBy(t=>t.ContentSha256).Sum(t=>(long)t.LogicalBytes));
        if(textureBytes>(deviceBudget?.InputBytes??64*1024*1024))throw new RenderContractException("MATERIAL_TEXTURE_BUDGET");
    }

    internal const int DeclarationBytes = 256;

    /// <summary>Validate the program and material ID declaration counts before constructing the library.</summary>
    public static void ValidateCapacity(int programs, int materials, RenderBudgetPolicy? budget)
    {
        long limit = budget is null ? MaximumPrograms : Math.Max(0, budget.InputBytes / DeclarationBytes - materials);
        bool invalidCount = programs < 1 || materials < 0 ||
            budget is null && (programs > MaximumPrograms || materials > MaximumMaterials);
        long bytes = ((long)programs + materials) * DeclarationBytes;
        if (!invalidCount && (budget is null || bytes <= budget.InputBytes)) return;

        string detail = $"Declared {programs} material programs and {materials} material IDs. Current limit: {limit} programs"
            + (budget is null ? $" and {MaximumMaterials} material IDs." : " after accounting for material IDs.");
        string hint = detail + " In a skeleton, declare ISkeletonRenderBudget in PostModule and set RenderBudgetPolicy(inputBytes: ...) to cover 256 bytes per program and per material ID.";
        if (invalidCount) throw new RenderContractException("MATERIAL_PROGRAM_CAPACITY", detail) { Hint = hint };
        throw new RenderContractException("DEVICE_BUDGET_INPUT", $"{detail} Required {bytes} bytes, input budget {budget!.InputBytes} bytes.") { Hint = hint };
    }

    private void ValidateAuthorComposition()
    {
        if (shadows.Count != 0)
            throw new RenderContractException("AUTHOR_MATERIAL_LIBRARY_PROFILE", "Use the standard Forward profile for named author material programs.");

        foreach (var (id, package) in programs)
        {
            var fragment = package.Fragment;
            if (MaterialShaderAuthoring.IsTemporal(fragment) && MaterialShaderAuthoring.IsPremultiplied(fragment))
                throw new RenderContractException("MATERIAL_PREMULTIPLIED_AUTHOR_ORDERED_TEMPORAL_UNSUPPORTED");
            bool supportedCutout = MaterialShaderAuthoring.IsAlphaToCoverage(fragment) || MaterialShaderAuthoring.IsThreeAlphaTest(fragment) ||
                MaterialShaderAuthoring.IsGlslDiscard(fragment) &&
                    (MaterialShaderAuthoring.IsGlslLit(fragment) || ThreeVertexInputs.IsThreeProgram(fragment)) ||
                RenderGrassPopulation.IsMaterial(fragment);
            if (fragment.SurfaceOutputs is null || MaterialShaderAuthoring.IsMasked(fragment) && !supportedCutout ||
                MaterialShaderAuthoring.IsStraightAlpha(fragment) ||
                MaterialShaderAuthoring.IsPremultiplied(fragment) && !fragment.HasGlslTranslucentMaterial &&
                !MaterialShaderAuthoring.IsForwardPremultipliedEntry(fragment.EntryPoint))
                throw new RenderContractException("AUTHOR_MATERIAL_FRAGMENT",
                    $"Use an opaque or translucent GLSL material fragment for program '{id}'. For a named cutout, use discard with CompileLitMaterial or CompileLitPhysicalMaterial and keep its scene material opaque.");
            if (!package.Vertex.HasGlslVertex && package.Vertex.IrSha256 != MaterialShaderAuthoring.Vertex().IrSha256)
                throw new RenderContractException("AUTHOR_MATERIAL_VERTEX", $"Program '{id}' requires a GLSL vertex or the default identity vertex.");
            if (!defaults.TryGetValue(id, out var binding) || binding.ProgramId != id)
                throw new RenderContractException("AUTHOR_MATERIAL_ID_CONFLICT", $"Program '{id}' must claim the material with its own ID.");
        }
        foreach (var (id, binding) in defaults.ToArray())
        {
            var shared = defaults[binding.ProgramId];
            if (binding.ContentSha256 != shared.ContentSha256)
                throw new RenderContractException("AUTHOR_MATERIAL_BINDING_CONFLICT", $"Material '{id}' must use the shared binding of program '{binding.ProgramId}'.");
            defaults[id] = shared;
        }
    }
    /// <summary>Explicit Scene bindings take precedence over a registry's Material-ID defaults.</summary>
    public MaterialProgramBinding? Resolve(ForwardMaterial material)=>material.ProgramBinding??defaults.GetValueOrDefault(material.Id);
    public MaterialShaderPackage Package(string id)=>programs.TryGetValue(id,out var package)?package:throw new RenderContractException("MATERIAL_PROGRAM_MISSING");
    internal MaterialShaderPackage? FindPackage(string id)=>programs.GetValueOrDefault(id);
    // The author library is cooked before Describe supplies its RenderViews. Validate
    // the shape now; the unchanged frame validation requires the actual view bindings.
    internal void ValidateDefault(MaterialProgramBinding binding)
    {
        if (IsAuthorComposition)
        {
            var program = Package(binding.ProgramId).Fragment;
            var textures = new Dictionary<string, Texture2DAsset>(binding.Textures, StringComparer.Ordinal);
            var cubes = new Dictionary<string, TextureCubeAsset>(binding.Cubes, StringComparer.Ordinal);
            bool added = false;
            foreach (var resource in MaterialShaderAuthoring.TextureResources(program))
            {
                if (resource.Kind == "textureCube")
                {
                    added |= cubes.TryAdd(resource.Name, RenderViews.CubeSamplerLayout);
                    continue;
                }
                if (resource.Kind != "texture2D" || textures.ContainsKey(resource.Name)) continue;
                var plane = resource.Semantic == ShaderSemantic.LinearColor ? RenderViewPlane.Color : RenderViewPlane.Depth;
                textures.Add(resource.Name, RenderViews.SamplerLayout(plane));
                added = true;
            }
            if (added)
                binding = new(binding.ProgramId, binding.Uniforms, textures, binding.Lighting, cubes,
                    binding.Shadows, binding.Fields, binding.DeviceBudget, binding.FieldExtentBudget);
        }
        Validate(binding);
    }
    public void Validate(MaterialProgramBinding binding)
    {
        if(binding.DeviceBudget is not null&&DeviceBudget is null)throw new RenderContractException("MATERIAL_LIBRARY_BUDGET_REQUIRED");
        Package(binding.ProgramId).ValidateBinding(binding);
        foreach(var map in binding.Shadows.Values)
            if(!shadows.TryGetValue(map.Id,out var declared)||declared.ContentSha256!=map.ContentSha256)throw new RenderContractException("RENDER_SHADOW_PRODUCER_REQUIRED");
    }
    public byte[] UniformData(MaterialProgramBinding binding){var package=Package(binding.ProgramId);return MaterialShaderAuthoring.UniformData(package.Fragment,package.Vertex,binding,package.UsesShadowProjectedMip);}
}
