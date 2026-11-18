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
    public IReadOnlyDictionary<string,MaterialShaderPackage> Programs=>new Dictionary<string,MaterialShaderPackage>(programs,StringComparer.Ordinal);
    public IReadOnlyDictionary<string,MaterialProgramBinding> Defaults=>new Dictionary<string,MaterialProgramBinding>(defaults,StringComparer.Ordinal);
    public IReadOnlyDictionary<string,RenderDirectionalShadow> DeclaredShadows=>new Dictionary<string,RenderDirectionalShadow>(shadows,StringComparer.Ordinal);
    public MaterialProgramLibrary(IReadOnlyDictionary<string,MaterialShaderPackage> programs,IReadOnlyDictionary<string,MaterialProgramBinding>? defaults=null,IReadOnlyDictionary<string,RenderDirectionalShadow>? shadows=null)
        :this(programs,defaults,shadows,null){}
    public MaterialProgramLibrary(IReadOnlyDictionary<string,MaterialShaderPackage> programs,IReadOnlyDictionary<string,MaterialProgramBinding>? defaults,IReadOnlyDictionary<string,RenderDirectionalShadow>? shadows,RenderBudgetPolicy? deviceBudget)
    {
        ArgumentNullException.ThrowIfNull(programs);
        DeviceBudget=deviceBudget;
        if(programs.Count<1||deviceBudget is null&&(programs.Count>MaximumPrograms||(defaults?.Count??0)>MaximumMaterials))throw new RenderContractException("MATERIAL_PROGRAM_CAPACITY");
        deviceBudget?.ValidateInput(checked((long)((defaults?.Count??0)+programs.Count)*256));
        this.programs=new(StringComparer.Ordinal);this.defaults=new(StringComparer.Ordinal);this.shadows=new(StringComparer.Ordinal);
        if((shadows?.Count??0)>1)throw new RenderContractException("RENDER_SHADOW_CAPACITY");
        foreach(var p in shadows??new Dictionary<string,RenderDirectionalShadow>()){if(p.Value is null||p.Key!=p.Value.Id)throw new RenderContractException("RENDER_SHADOW_ID");this.shadows.Add(p.Key,p.Value);}
        foreach(var p in programs){if(string.IsNullOrWhiteSpace(p.Key)||p.Key.Length>64||p.Key.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_')||p.Value is null)throw new RenderContractException("MATERIAL_PROGRAM_ID");_=new MaterialProgramBinding(p.Key);this.programs.Add(p.Key,p.Value);}
        foreach(var p in defaults??new Dictionary<string,MaterialProgramBinding>()){if(string.IsNullOrWhiteSpace(p.Key)||p.Key.Length>128||p.Value is null)throw new RenderContractException("MATERIAL_PROGRAM_MATERIAL_ID");Validate(p.Value);this.defaults.Add(p.Key,p.Value);}
        long textureBytes=checked(this.defaults.Values.SelectMany(b=>b.Textures.Values).DistinctBy(t=>t.ContentSha256).Sum(t=>(long)t.LogicalBytes)+this.defaults.Values.SelectMany(b=>b.Cubes.Values).DistinctBy(t=>t.ContentSha256).Sum(t=>(long)t.LogicalBytes));
        if(textureBytes>(deviceBudget?.InputBytes??64*1024*1024))throw new RenderContractException("MATERIAL_TEXTURE_BUDGET");
    }
    /// <summary>Explicit Scene bindings take precedence over a registry's Material-ID defaults.</summary>
    public MaterialProgramBinding? Resolve(ForwardMaterial material)=>material.ProgramBinding??defaults.GetValueOrDefault(material.Id);
    public MaterialShaderPackage Package(string id)=>programs.TryGetValue(id,out var package)?package:throw new RenderContractException("MATERIAL_PROGRAM_MISSING");
    internal bool UsesGlslVertex(string id)=>programs.TryGetValue(id,out var package)&&package.Vertex.HasGlslVertex;
    public void Validate(MaterialProgramBinding binding)
    {
        if(binding.DeviceBudget is not null&&DeviceBudget is null)throw new RenderContractException("MATERIAL_LIBRARY_BUDGET_REQUIRED");
        var package=Package(binding.ProgramId);MaterialShaderAuthoring.ValidateBinding(package.Fragment,package.Vertex,binding);
        foreach(var map in binding.Shadows.Values)
            if(!shadows.TryGetValue(map.Id,out var declared)||declared.ContentSha256!=map.ContentSha256)throw new RenderContractException("RENDER_SHADOW_PRODUCER_REQUIRED");
    }
    public byte[] UniformData(MaterialProgramBinding binding){var package=Package(binding.ProgramId);return MaterialShaderAuthoring.UniformData(package.Fragment,package.Vertex,binding);}
}
