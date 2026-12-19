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
    private readonly IReadOnlyDictionary<string,float[]> uniforms;
    // A value-only version owns just its value table and optional digest. All
    // layout data belongs to the original binding and is frozen after validation.
    private sealed class Declaration(MaterialProgramBinding root, string id, RenderLighting? lighting,
        RenderBudgetPolicy? budget, RenderBudgetPolicy? fieldBudget)
    {
        internal readonly MaterialProgramBinding Root = root;
        internal readonly string ProgramId = id;
        internal readonly RenderLighting? Lighting = lighting;
        internal readonly RenderBudgetPolicy? DeviceBudget = budget, FieldExtentBudget = fieldBudget;
        internal readonly Dictionary<string, Texture2DAsset> Textures = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, TextureCubeAsset> Cubes = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, RenderDirectionalShadow> Shadows = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, RenderMaterialFieldBinding> Fields = new(StringComparer.Ordinal);
        internal byte[] ContentTemplate = [];
        internal (string Name, int Offset)[] UniformSlots = [];
        internal string StaticHash = "";
    }
    private readonly Declaration declaration;
    private Dictionary<string,Texture2DAsset> textures => declaration.Textures;
    private Dictionary<string,TextureCubeAsset> cubes => declaration.Cubes;
    private Dictionary<string,RenderDirectionalShadow> shadows => declaration.Shadows;
    private Dictionary<string,RenderMaterialFieldBinding> fields => declaration.Fields;
    private byte[] contentTemplate => declaration.ContentTemplate;
    private (string Name, int Offset)[] uniformSlots => declaration.UniformSlots;
    public RenderBudgetPolicy? DeviceBudget => declaration.DeviceBudget;
    internal RenderBudgetPolicy? FieldExtentBudget => declaration.FieldExtentBudget;
    public string ProgramId => declaration.ProgramId;
    // A routed sampler replaces the original binding before its hash is read.
    // Both the template and uniform payload are immutable, even for concurrent readers.
    private volatile string? contentSha256;
    public string ContentSha256 => IsPresentationCopy ? UpdatedContentHash() : contentSha256 ??= UpdatedContentHash();
    public string StaticContentSha256 => declaration.StaticHash;
    public RenderLighting? Lighting => declaration.Lighting;
    public IReadOnlyDictionary<string,float[]> Uniforms=>uniforms.ToDictionary(p=>p.Key,p=>p.Value.ToArray(),StringComparer.Ordinal);
    public IReadOnlyDictionary<string,Texture2DAsset> Textures=>new Dictionary<string,Texture2DAsset>(textures,StringComparer.Ordinal);
    public IReadOnlyDictionary<string,TextureCubeAsset> Cubes=>new Dictionary<string,TextureCubeAsset>(cubes,StringComparer.Ordinal);
    public IReadOnlyDictionary<string,RenderDirectionalShadow> Shadows=>new Dictionary<string,RenderDirectionalShadow>(shadows,StringComparer.Ordinal);
    public IReadOnlyDictionary<string,RenderMaterialFieldBinding> Fields=>new Dictionary<string,RenderMaterialFieldBinding>(fields,StringComparer.Ordinal);
    // Read-only view for the renderer's per-frame checks. Fields copies for external callers.
    internal Dictionary<string,RenderMaterialFieldBinding> FieldBindings => fields;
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
        declaration = new(this, programId, lighting, deviceBudget, fieldExtentBudget);
        deviceBudget?.ValidateInput(checked((long)(uniforms?.Count??0)*96+(long)((textures?.Count??0)+(cubes?.Count??0)+(fields?.Count??0))*128));
        if(lighting?.DeviceBudget is not null&&deviceBudget is null)throw new RenderContractException("MATERIAL_DEVICE_ABI_REQUIRED");
        if(!ShaderTypes.Identifier(programId))throw new RenderContractException("MATERIAL_PROGRAM_ID");
        var initialUniforms = new Dictionary<string, float[]>(StringComparer.Ordinal);
        this.uniforms = initialUniforms;
        if((deviceBudget is null&&((uniforms?.Count??0)>MaximumUniforms||(textures?.Count??0)+(cubes?.Count??0)>MaximumTextures||(fields?.Count??0)>MaximumFields))||(shadows?.Count??0)>RenderDirectionalShadow.MaximumMaps)throw new RenderContractException("MATERIAL_BINDING_CAPACITY");
        foreach(var p in uniforms??new Dictionary<string,float[]>())
        {if(!ShaderTypes.Identifier(p.Key)||p.Value is not {Length:>=1 and <=4}||p.Value.Any(v=>!float.IsFinite(v)))throw new RenderContractException("MATERIAL_UNIFORM_VALUE");initialUniforms.Add(p.Key,p.Value.ToArray());}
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
        (declaration.ContentTemplate, declaration.UniformSlots) = CreateContentTemplate(contentIdentity);
        declaration.StaticHash=ShaderTypes.Hash(staticIdentity);
        contentSha256=Convert.ToHexStringLower(SHA256.HashData(contentTemplate));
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
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        WriteContentDigest(digest);
        return Convert.ToHexStringLower(digest);
    }

    internal void WriteContentDigest(Span<byte> digest)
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
            SHA256.HashData(bytes, digest);
        }
        finally
        {
            if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
        }
    }

    // All declaration inputs are privately owned and unchanged. Keep a single root
    // across updates, including when a view supplies a different set of samplers.
    private MaterialProgramBinding(MaterialProgramBinding layout, IReadOnlyDictionary<string,float[]> owned)
    {
        declaration = layout.declaration;
        uniforms = owned;
    }
    private RenderContractException InvalidTextureInput(string name, string kind, bool isNull)
    {
        var reason = !ShaderTypes.Identifier(name)
            ? "Invalid sampler name. Use a nonreserved ASCII shader identifier of at most 64 characters."
            : isNull ? "The image is null." : "The name is already bound as 2D. Bind each sampler once with its declared kind.";
        return new RenderContractException("MATERIAL_TEXTURE_BINDING",
            $"Material program '{ProgramId}'. Declared samplers are unavailable until shader validation. Supplied '{name}' ({kind}). {reason} {NamedDataTextureHint}");
    }
    public MaterialProgramBinding WithUniforms(IReadOnlyDictionary<string,float[]> values)=>new(ProgramId,values,textures,Lighting,cubes,shadows,fields,DeviceBudget,FieldExtentBudget);
    // Only the typed author update path may carry a layout proof across values.
    internal object AuthorUniformLayout => declaration.Root;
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

    // Camera columns and clocks are often identical in many programs. Intern
    // copies within one update only. Collisions simply evict an entry; compare
    // all bytes (including the sign of zero) before sharing immutable data.
    internal sealed class UniformCopies
    {
        private readonly float[]?[] slots = new float[1024][];
        internal float[] Copy(float[] value)
        {
            var bits = System.Runtime.InteropServices.MemoryMarshal.Cast<float, int>(value);
            uint hash = 2166136261;
            foreach (int part in bits) hash = unchecked((hash ^ (uint)part) * 16777619);
            int start = (int)(hash >> 22);
            for (int offset = 0; offset < 4; offset++)
            {
                ref var slot = ref slots[(start + offset) & 1023];
                if (slot is null) return slot = (float[])value.Clone();
                if (bits.SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.Cast<float, int>(slot))) return slot;
            }
            return slots[start] = (float[])value.Clone();
        }

        // Multiple passes often submit the same array (e.g. a skeleton). Compare
        // complete rows in slot order, including unchanged columns, before sharing.
        // Only the scratch array can be overwritten; snapshots escape to callers.
        private float[][] scratch = [];
        private readonly float[][]?[] tables = new float[64][][];
        internal float[][] Scratch(int count)
        {
            if (scratch.Length < count) scratch = new float[count][];
            return scratch;
        }

        internal float[][] Freeze(int count)
        {
            int hash = count;
            for (int i = 0; i < count; i++)
                hash = unchecked(hash * 31 + (scratch[i].Length == 0 ? 0 : BitConverter.SingleToInt32Bits(scratch[i][0])));
            ref var candidate = ref tables[(hash ^ (hash >> 16)) & 63];
            if (candidate is not null && candidate.Length == count)
            {
                int i = 0;
                for (; i < count; i++)
                    if (!ReferenceEquals(candidate[i], scratch[i]) &&
                        !System.Runtime.InteropServices.MemoryMarshal.AsBytes<float>(candidate[i]).SequenceEqual(
                            System.Runtime.InteropServices.MemoryMarshal.AsBytes<float>(scratch[i]))) break;
                if (i == count) return candidate;
            }
            return candidate = scratch.AsSpan(0, count).ToArray();
        }

        internal void Clear()
        {
            Array.Clear(slots);
            Array.Clear(tables);
            Array.Clear(scratch);
        }
    }

    // Preserve the original enumeration order and share the name index between
    // versions. Bindings (including ones exported to callers) can outlive a GPU
    // fence, so no writable buffer is shared with a previously published version.
    private sealed class UniformSnapshot : IReadOnlyDictionary<string, float[]>
    {
        private readonly IReadOnlyDictionary<string, float[]> original;
        private readonly Dictionary<string, int> indices;
        private readonly float[][] values;

        internal UniformSnapshot(IReadOnlyDictionary<string, float[]> source, Dictionary<string, float[]> changes, UniformCopies? copies)
        {
            var prior = source as UniformSnapshot;
            original = prior?.original ?? source;
            // Index only names which have changed since the initial declaration.
            // Grow a private index once for each newly animated name, never chain versions.
            indices = prior?.indices ?? new(changes.Count, StringComparer.Ordinal);
            foreach (var (key, value) in changes)
            {
                if (value is null || !original.TryGetValue(key, out var initial) || initial.Length != value.Length)
                    throw new RenderContractException("MATERIAL_UNIFORM_VALUE");
                foreach (float component in value)
                    if (!float.IsFinite(component)) throw new RenderContractException("MATERIAL_UNIFORM_VALUE");
                if (indices.ContainsKey(key)) continue;
                if (ReferenceEquals(prior?.indices, indices)) indices = new(indices, StringComparer.Ordinal);
                indices.Add(key, indices.Count);
            }
            var rows = copies?.Scratch(indices.Count) ?? new float[indices.Count][];
            prior?.values.CopyTo(rows, 0);
            foreach (var (key, value) in changes)
                rows[indices[key]] = copies?.Copy(value) ?? (float[])value.Clone();
            values = copies?.Freeze(indices.Count) ?? rows;
        }

        public int Count => original.Count;
        public IEnumerable<string> Keys => original.Keys;
        public IEnumerable<float[]> Values => this.Select(static pair => pair.Value);
        public bool ContainsKey(string key) => original.ContainsKey(key);
        public float[] this[string key] => indices.TryGetValue(key, out int slot) ? values[slot] : original[key];
        public bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out float[] value)
        {
            if (!indices.TryGetValue(key, out int slot)) return original.TryGetValue(key, out value);
            value = values[slot];
            return true;
        }
        public IEnumerator<KeyValuePair<string, float[]>> GetEnumerator()
        {
            foreach (var key in original.Keys) yield return new(key, this[key]);
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Unchanged arrays are private immutable snapshots. Copy only the edited values,
    // and never retain the mutable author buffers.
    internal MaterialProgramBinding WithAuthorUniformChanges(Dictionary<string, float[]> changes)
        => WithAuthorUniformChanges(changes, null);

    internal MaterialProgramBinding WithAuthorUniformChanges(Dictionary<string, float[]> changes, UniformCopies? copies)
        => new(this, new UniformSnapshot(uniforms, changes, copies));
    // Private to the window presenter's retired slots. Public snapshots always use UniformSnapshot.
    internal bool IsPresentationCopy { get; private init; }
    private MaterialProgramBinding? routedCopy;

    internal MaterialProgramBinding CopyForPresentation() => new(this, Uniforms) { IsPresentationCopy = true };

    internal Span<float> PresentationValue(string name) =>
        IsPresentationCopy ? uniforms[name] : throw new InvalidOperationException();

    internal MaterialProgramBinding WithAuthorUniforms(MaterialProgramBinding source)
    {
        if (ReferenceEquals(AuthorUniformLayout, source.AuthorUniformLayout)) return source;
        if (uniforms.Count != source.uniforms.Count) return WithUniforms(source.uniforms);
        foreach (var (name, _) in uniformSlots)
            if (!source.uniforms.TryGetValue(name, out var next) || uniforms[name].Length != next.Length)
                return WithUniforms(source.uniforms);
        if (!source.IsPresentationCopy) return new(this, source.uniforms);
        if (source.routedCopy is { } routed && ReferenceEquals(routed.AuthorUniformLayout, AuthorUniformLayout))
            return routed;
        return source.routedCopy = new(this, source.uniforms) { IsPresentationCopy = true };
    }
    internal ReadOnlySpan<float> AuthorUniformValue(string name) => uniforms[name];
    internal void ValidateAuthorUniformValues(ShaderProgram program) =>
        MaterialShaderAuthoring.ValidateAuthorUniformValues(program, uniforms, textures);
    internal MaterialProgramBinding WithSceneTextures(MaterialProgramBinding? sceneBinding)
        => sceneBinding is null || sceneBinding.textures.Count == 0
            ? this
            : new(ProgramId, uniforms, sceneBinding.textures, Lighting, cubes, shadows, fields, DeviceBudget, FieldExtentBudget);
    public MaterialProgramBinding WithLighting(RenderLighting? lighting)=>new(ProgramId,uniforms,textures,lighting,cubes,shadows,fields,DeviceBudget,FieldExtentBudget);
    public MaterialProgramBinding WithCubes(IReadOnlyDictionary<string,TextureCubeAsset> values)=>new(ProgramId,uniforms,textures,Lighting,values,shadows,fields,DeviceBudget,FieldExtentBudget);
    public MaterialProgramBinding WithShadows(IReadOnlyDictionary<string,RenderDirectionalShadow> values)=>new(ProgramId,uniforms,textures,Lighting,cubes,values,fields,DeviceBudget,FieldExtentBudget);
    public MaterialProgramBinding WithFields(IReadOnlyDictionary<string,RenderMaterialFieldBinding> values)=>new(ProgramId,uniforms,textures,Lighting,cubes,shadows,values,DeviceBudget,FieldExtentBudget);
}
