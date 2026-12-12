using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
namespace Engine.Rendering;

/// <summary>Owned instance inputs for a named cooked Material Program. Values may change without recooking.</summary>
public sealed class MaterialProgramBinding
{
    public const int MaximumUniforms=16,MaximumTextures=4,UniformBytes=320;
    public const int MaximumFields=4,FieldUniformBytes=384;
    internal const string NamedDataTextureHint =
        "For a Data sampler2D, use glsl.BindResource(name, graph.Texture2D(name, ShaderSemantic.None)) and pass a Data image with the same name in MaterialProgramBinding textures.";
    private readonly Dictionary<string,float[]> uniforms;
    private readonly Dictionary<string,Texture2DAsset> textures;
    private readonly Dictionary<string,TextureCubeAsset> cubes;
    private readonly Dictionary<string,RenderDirectionalShadow> shadows;
    private readonly Dictionary<string,RenderMaterialFieldBinding> fields;
    private readonly MaterialProgramBinding? authorUniformLayout;
    private readonly byte[] contentTemplate;
    private readonly (string Name, int Offset)[] uniformSlots;
    public RenderBudgetPolicy? DeviceBudget {get;}
    private readonly RenderBudgetPolicy? fieldExtentBudget;
    internal RenderBudgetPolicy? FieldExtentBudget => fieldExtentBudget;
    public string ProgramId{get;}
    public string ContentSha256{get;}
    public string StaticContentSha256{get;}
    public RenderLighting? Lighting {get;}
    public IReadOnlyDictionary<string,float[]> Uniforms=>uniforms.ToDictionary(p=>p.Key,p=>p.Value.ToArray(),StringComparer.Ordinal);
    public IReadOnlyDictionary<string,Texture2DAsset> Textures=>new Dictionary<string,Texture2DAsset>(textures,StringComparer.Ordinal);
    public IReadOnlyDictionary<string,TextureCubeAsset> Cubes=>new Dictionary<string,TextureCubeAsset>(cubes,StringComparer.Ordinal);
    public IReadOnlyDictionary<string,RenderDirectionalShadow> Shadows=>new Dictionary<string,RenderDirectionalShadow>(shadows,StringComparer.Ordinal);
    public IReadOnlyDictionary<string,RenderMaterialFieldBinding> Fields=>new Dictionary<string,RenderMaterialFieldBinding>(fields,StringComparer.Ordinal);
    internal bool HasShadowBindings => shadows.Count != 0;
    internal bool HasShadowOrFieldBindings => shadows.Count != 0 || fields.Count != 0;
    internal bool HasTexture(string name) => textures.ContainsKey(name);
    internal bool HasCube(string name) => cubes.ContainsKey(name);

    // Public accessors copy dictionaries and uniform arrays for callers. Budgeting only needs sizes.
    internal long SceneInputBytes()
    {
        checked
        {
            long bytes = uniforms.Count * 96L + fields.Count * 128L + (Lighting?.BufferBytes ?? 0);
            foreach (var texture in textures.Values) bytes += texture.LogicalBytes;
            foreach (var cube in cubes.Values) bytes += cube.LogicalBytes;
            return bytes;
        }
    }
    public MaterialProgramBinding(string programId,IReadOnlyDictionary<string,float[]>? uniforms=null,IReadOnlyDictionary<string,Texture2DAsset>? textures=null,RenderLighting? lighting=null,IReadOnlyDictionary<string,TextureCubeAsset>? cubes=null,IReadOnlyDictionary<string,RenderDirectionalShadow>? shadows=null)
        :this(programId,uniforms,textures,lighting,cubes,shadows,null){}
    public MaterialProgramBinding(string programId,IReadOnlyDictionary<string,float[]>? uniforms,IReadOnlyDictionary<string,Texture2DAsset>? textures,RenderLighting? lighting,IReadOnlyDictionary<string,TextureCubeAsset>? cubes,IReadOnlyDictionary<string,RenderDirectionalShadow>? shadows,IReadOnlyDictionary<string,RenderMaterialFieldBinding>? fields)
        :this(programId,uniforms,textures,lighting,cubes,shadows,fields,null){}
    public MaterialProgramBinding(string programId,IReadOnlyDictionary<string,float[]>? uniforms,IReadOnlyDictionary<string,Texture2DAsset>? textures,RenderLighting? lighting,IReadOnlyDictionary<string,TextureCubeAsset>? cubes,IReadOnlyDictionary<string,RenderDirectionalShadow>? shadows,IReadOnlyDictionary<string,RenderMaterialFieldBinding>? fields,RenderBudgetPolicy? deviceBudget)
        : this(programId, uniforms, textures, lighting, cubes, shadows, fields, deviceBudget, deviceBudget) { }

    internal MaterialProgramBinding(string programId, IReadOnlyDictionary<string,float[]>? uniforms, IReadOnlyDictionary<string,Texture2DAsset>? textures, RenderLighting? lighting,
        IReadOnlyDictionary<string,TextureCubeAsset>? cubes, IReadOnlyDictionary<string,RenderDirectionalShadow>? shadows,
        IReadOnlyDictionary<string,RenderMaterialFieldBinding>? fields, RenderBudgetPolicy? deviceBudget, RenderBudgetPolicy? fieldExtentBudget)
    {
        DeviceBudget=deviceBudget;
        this.fieldExtentBudget=fieldExtentBudget;
        deviceBudget?.ValidateInput(checked((long)(uniforms?.Count??0)*96+(long)((textures?.Count??0)+(cubes?.Count??0)+(fields?.Count??0))*128));
        if(lighting?.DeviceBudget is not null&&deviceBudget is null)throw new RenderContractException("MATERIAL_DEVICE_ABI_REQUIRED");
        if(!ShaderTypes.Identifier(programId))throw new RenderContractException("MATERIAL_PROGRAM_ID");ProgramId=programId;
        this.uniforms=new(StringComparer.Ordinal);this.textures=new(StringComparer.Ordinal);this.cubes=new(StringComparer.Ordinal);this.shadows=new(StringComparer.Ordinal);this.fields=new(StringComparer.Ordinal);
        if((deviceBudget is null&&((uniforms?.Count??0)>MaximumUniforms||(textures?.Count??0)+(cubes?.Count??0)>MaximumTextures||(fields?.Count??0)>MaximumFields))||(shadows?.Count??0)>RenderDirectionalShadow.MaximumMaps)throw new RenderContractException("MATERIAL_BINDING_CAPACITY");
        foreach(var p in uniforms??new Dictionary<string,float[]>())
        {if(!ShaderTypes.Identifier(p.Key)||p.Value is not {Length:>=1 and <=4}||p.Value.Any(v=>!float.IsFinite(v)))throw new RenderContractException("MATERIAL_UNIFORM_VALUE");this.uniforms.Add(p.Key,p.Value.ToArray());}
        foreach(var p in textures??new Dictionary<string,Texture2DAsset>())
        {
            if(!ShaderTypes.Identifier(p.Key)||p.Value is null)
                throw InvalidTextureInput(p.Key, "2D", p.Value is null);
            this.textures.Add(p.Key,p.Value);
        }
        foreach(var p in cubes??new Dictionary<string,TextureCubeAsset>())
        {
            if(!ShaderTypes.Identifier(p.Key)||p.Value is null||this.textures.ContainsKey(p.Key))
                throw InvalidTextureInput(p.Key, "cube", p.Value is null);
            this.cubes.Add(p.Key,p.Value);
        }
        foreach(var p in shadows??new Dictionary<string,RenderDirectionalShadow>())
        {if(!ShaderTypes.Identifier(p.Key)||p.Value is null||this.textures.ContainsKey(p.Key)||this.cubes.ContainsKey(p.Key))throw new RenderContractException("MATERIAL_SHADOW_BINDING");this.shadows.Add(p.Key,p.Value);}
        foreach(var p in fields??new Dictionary<string,RenderMaterialFieldBinding>())
        {
            if(!ShaderTypes.Identifier(p.Key)||p.Value is null||this.textures.ContainsKey(p.Key)||this.cubes.ContainsKey(p.Key)||this.shadows.ContainsKey(p.Key))throw new RenderContractException("MATERIAL_FIELD_BINDING");
            p.Value.Validate(fieldExtentBudget);this.fields.Add(p.Key,p.Value);
        }
        Lighting=lighting;
        string staticIdentity=string.Join('\n',programId,string.Join('\n',this.textures.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+p.Value.ContentSha256)));
        string contentIdentity=string.Join('\n',this.textures.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+p.Value.ContentSha256));
        if(lighting is not null){staticIdentity+=deviceBudget is null?"\nlighting=v1":"\nlighting-device-bytes="+lighting.BufferBytes.ToString(CultureInfo.InvariantCulture);contentIdentity+="\nlighting="+lighting.ContentSha256;}
        if(this.cubes.Count>0)
        {
            string cubeIdentity="\ncubes=v1\n"+string.Join('\n',this.cubes.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+p.Value.ContentSha256));
            staticIdentity+=cubeIdentity;contentIdentity+=cubeIdentity;
        }
        if(this.shadows.Count>0)
        {
            string shadowIdentity="\nshadows=v1\n"+string.Join('\n',this.shadows.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+p.Value.ContentSha256));
            staticIdentity+=shadowIdentity;contentIdentity+=shadowIdentity;
        }
        if(this.fields.Count>0)
        {
            string fieldIdentity="\nfields=v1\n"+string.Join('\n',this.fields.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+p.Value.ResourceId+"|"+p.Value.Width.ToString(CultureInfo.InvariantCulture)+"|"+p.Value.Height.ToString(CultureInfo.InvariantCulture)+"|"+p.Value.Filter+"|"+p.Value.Address+(p.Value.LayerRows!=0?"|layeredRows="+p.Value.LayerRows.ToString(CultureInfo.InvariantCulture)+"|sliceHeight="+p.Value.SliceHeight.ToString(CultureInfo.InvariantCulture):"")));
            staticIdentity+=fieldIdentity;contentIdentity+=fieldIdentity;
        }
        if(deviceBudget is not null){staticIdentity+="\n"+MaterialShaderAuthoring.DeviceMaterialCapability;contentIdentity+="\n"+MaterialShaderAuthoring.DeviceMaterialCapability;}
        (contentTemplate, uniformSlots) = CreateContentTemplate(contentIdentity);
        StaticContentSha256=ShaderTypes.Hash(staticIdentity);
        ContentSha256=Convert.ToHexStringLower(SHA256.HashData(contentTemplate));
    }

    // The identity is UTF-8, with ordinal names and eight lower-case hex digits per
    // float. Only the digits can change during a layout-preserving author update.
    private (byte[], (string, int)[]) CreateContentTemplate(string suffix)
    {
        var slots = new (string, int)[uniforms.Count];
        var result = new StringBuilder(ProgramId).Append('\n');
        int offset = Encoding.UTF8.GetByteCount(ProgramId) + 1;
        int slot = 0;
        foreach (var (name, components) in uniforms.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (slot != 0) result.Append('\n');
            result.Append(name).Append('=');
            offset = checked(offset + Encoding.UTF8.GetByteCount(name) + 1);
            slots[slot++] = (name, offset);
            for (int i = 0; i < components.Length; i++)
            {
                if (i != 0) result.Append(',');
                result.Append(CultureInfo.InvariantCulture, $"{BitConverter.SingleToInt32Bits(components[i]):x8}");
            }
            offset = checked(offset + components.Length * 9); // last separator is a newline
        }
        return (Encoding.UTF8.GetBytes(result.Append('\n').Append(suffix).ToString()), slots);
    }

    private string UpdatedContentHash()
    {
        byte[]? rented = null;
        Span<byte> bytes = contentTemplate.Length <= 2048 ? stackalloc byte[contentTemplate.Length]
            : (rented = ArrayPool<byte>.Shared.Rent(contentTemplate.Length)).AsSpan(0, contentTemplate.Length);
        try
        {
            contentTemplate.CopyTo(bytes);
            foreach (var (name, offset) in uniformSlots)
            {
                var components = uniforms[name];
                for (int i = 0; i < components.Length; i++)
                {
                    uint bits = BitConverter.SingleToUInt32Bits(components[i]);
                    if (!bits.TryFormat(bytes.Slice(offset + i * 9, 8), out _, "x8", CultureInfo.InvariantCulture))
                        throw new InvalidOperationException("MATERIAL_UNIFORM_IDENTITY");
                }
            }
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(bytes, digest);
            return Convert.ToHexStringLower(digest);
        }
        finally
        {
            if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
        }
    }

    // All declaration inputs are privately owned and unchanged. Keep a single root
    // across updates, including when a view supplies a different set of samplers.
    private MaterialProgramBinding(MaterialProgramBinding layout, Dictionary<string,float[]> owned)
    {
        authorUniformLayout = layout.authorUniformLayout ?? layout;
        ProgramId = layout.ProgramId;
        DeviceBudget = layout.DeviceBudget;
        fieldExtentBudget = layout.fieldExtentBudget;
        Lighting = layout.Lighting;
        textures = layout.textures;
        cubes = layout.cubes;
        shadows = layout.shadows;
        fields = layout.fields;
        uniforms = owned;
        uniformSlots = layout.uniformSlots;
        contentTemplate = layout.contentTemplate;
        StaticContentSha256 = layout.StaticContentSha256;
        ContentSha256 = UpdatedContentHash();
    }
    private RenderContractException InvalidTextureInput(string name, string kind, bool isNull)
    {
        var reason = !ShaderTypes.Identifier(name)
            ? "Invalid sampler name. Use a nonreserved ASCII shader identifier of at most 64 characters."
            : isNull ? "The image is null." : "The name is already bound as 2D. Bind each sampler once with its declared kind.";
        return new RenderContractException("MATERIAL_TEXTURE_BINDING",
            $"Material program '{ProgramId}'. Declared samplers are unavailable until shader validation. Supplied '{name}' ({kind}). {reason} {NamedDataTextureHint}");
    }
    public MaterialProgramBinding WithUniforms(IReadOnlyDictionary<string,float[]> values)=>new(ProgramId,values,textures,Lighting,cubes,shadows,fields,DeviceBudget,fieldExtentBudget);
    // Only the typed author update path may carry a layout proof across values.
    internal object AuthorUniformLayout => authorUniformLayout ?? this;
    internal MaterialProgramBinding WithAuthorUniforms(IReadOnlyDictionary<string, float[]> values)
    {
        if (values.Count != uniforms.Count) return WithUniforms(values);
        var owned = new Dictionary<string,float[]>(values.Count, StringComparer.Ordinal);
        foreach (var (key, value) in values)
        {
            if (value is null || !uniforms.TryGetValue(key, out var prior) || prior.Length != value.Length)
                return WithUniforms(values);
            foreach (float component in value)
                if (!float.IsFinite(component)) throw new RenderContractException("MATERIAL_UNIFORM_VALUE");
            owned.Add(key, (float[])value.Clone());
        }
        return new(this, owned);
    }

    // Unchanged arrays are private immutable snapshots. Copy only the edited values,
    // and never retain the mutable author buffers.
    internal MaterialProgramBinding WithAuthorUniformChanges(Dictionary<string, float[]> changes)
    {
        var owned = new Dictionary<string, float[]>(uniforms, StringComparer.Ordinal);
        foreach (var (key, value) in changes)
        {
            if (value is null || !uniforms.TryGetValue(key, out var prior) || prior.Length != value.Length)
                throw new RenderContractException("MATERIAL_UNIFORM_VALUE");
            foreach (float component in value)
                if (!float.IsFinite(component)) throw new RenderContractException("MATERIAL_UNIFORM_VALUE");
            owned[key] = (float[])value.Clone();
        }
        return new(this, owned);
    }
    internal MaterialProgramBinding WithAuthorUniforms(MaterialProgramBinding source)
    {
        if (ReferenceEquals(AuthorUniformLayout, source.AuthorUniformLayout)) return source;
        if (uniforms.Count != source.uniforms.Count) return WithUniforms(source.uniforms);
        foreach (var (name, prior) in uniforms)
            if (!source.uniforms.TryGetValue(name, out var next) || prior.Length != next.Length)
                return WithUniforms(source.uniforms);
        return new(this, source.uniforms);
    }
    internal ReadOnlySpan<float> AuthorUniformValue(string name) => uniforms[name];
    internal void ValidateAuthorUniformValues(ShaderProgram program) =>
        MaterialShaderAuthoring.ValidateAuthorUniformValues(program, uniforms, textures);
    internal MaterialProgramBinding WithSceneTextures(MaterialProgramBinding? sceneBinding)
        => sceneBinding is null || sceneBinding.textures.Count == 0
            ? this
            : new(ProgramId, uniforms, sceneBinding.textures, Lighting, cubes, shadows, fields, DeviceBudget, fieldExtentBudget);
    public MaterialProgramBinding WithLighting(RenderLighting? lighting)=>new(ProgramId,uniforms,textures,lighting,cubes,shadows,fields,DeviceBudget,fieldExtentBudget);
    public MaterialProgramBinding WithCubes(IReadOnlyDictionary<string,TextureCubeAsset> values)=>new(ProgramId,uniforms,textures,Lighting,values,shadows,fields,DeviceBudget,fieldExtentBudget);
    public MaterialProgramBinding WithShadows(IReadOnlyDictionary<string,RenderDirectionalShadow> values)=>new(ProgramId,uniforms,textures,Lighting,cubes,values,fields,DeviceBudget,fieldExtentBudget);
    public MaterialProgramBinding WithFields(IReadOnlyDictionary<string,RenderMaterialFieldBinding> values)=>new(ProgramId,uniforms,textures,Lighting,cubes,shadows,values,DeviceBudget,fieldExtentBudget);
}
