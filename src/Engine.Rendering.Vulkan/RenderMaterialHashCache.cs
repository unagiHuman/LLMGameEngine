using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Pure CPU native-input hash memoization, not a Draw/Fence/History or backend-validation receipt.
/// StorageBytes counts retained mutable fallback RGBA snapshots only, excluding metadata/native storage.</summary>
public sealed record RenderMaterialHashObservation(int OwnerThreadId,string Mode,int Count,long Hits,long Misses,
    long Builds,long CapacityFallbacks,long Pruned,long Failures,long StorageBytes,bool Closed);

internal interface IRenderMaterialHashContext
{
    object DeclaredShadowToken(RenderDirectionalShadow source);
    object CurrentShadowToken(RenderDirectionalShadow source,object declared,RenderDirectionalShadow? pending);
    object? CurrentFieldToken(RenderMaterialFieldBinding field);
    string BuildHash(ForwardMaterial material,MaterialProgramBinding? normalizedBinding);
}

// Used only on the renderer owner. Dependencies are engine-owned immutable declarations and native
// identity tokens, never user callbacks or borrowed arrays. Public mutable RGBA is compared every hit.
internal sealed class RenderMaterialHashCache
{
    internal const int MaximumEntries=128;
    // Entries are pruned to the validated scene's material ids, so the bound follows that scene:
    // a scene with more materials than the floor keeps one memo per material instead of rebuilding.
    private int capacity=MaximumEntries;
    internal int Capacity=>capacity;
    private sealed record ShadowDependency(RenderDirectionalShadow Source,object Declared,object Current);
    private sealed record FieldDependency(RenderMaterialFieldBinding Field,object? Current);
    private sealed record Entry(MaterialProgramBinding? SourceBinding,object? Program,Texture2DAsset? BaseTexture,ForwardPbrMaps? PbrMaps,
        byte[] FallbackRgba,string Hash,ShadowDependency[] Shadows,FieldDependency[] Fields);
    private readonly bool legacy;
    private readonly Dictionary<string,Entry> entries=new(StringComparer.Ordinal);
    private readonly List<string> removals=[];
    private long hits,misses,builds,capacityFallbacks,pruned,failures;
    private bool closed;
    internal RenderMaterialHashCache(bool? legacy=null)
        =>this.legacy=legacy??Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_MATERIAL_HASHES")=="1";

    internal string GetOrCompute(ForwardMaterial material,MaterialProgramBinding? sourceBinding,object? program,
        MaterialProgramBinding? normalizedBinding,RenderDirectionalShadow? pending,IRenderMaterialHashContext context)
    {
        if(closed)throw new RenderContractException("MATERIAL_HASH_CACHE_CLOSED");
        if(!legacy&&entries.TryGetValue(material.Id,out var found)
            &&SameNativeSource(found.SourceBinding,sourceBinding)&&ReferenceEquals(found.Program,program)
            &&ReferenceEquals(found.BaseTexture,material.BaseTexture)
            &&ReferenceEquals(found.PbrMaps,material.PbrMaps)
            &&(material.BaseTexture is not null||material.BaseColorSrgbRgba.AsSpan().SequenceEqual(found.FallbackRgba))
            &&DependenciesMatch(found,pending,context))
        {hits++;return found.Hash;}
        misses++;
        try
        {
            // The old complete hash is authoritative. Build every candidate before replacing a proof;
            // an exception retains the previous entry. A later GPU failure cannot commit native state here.
            string hash=context.BuildHash(material,normalizedBinding);builds++;
            if(legacy)return hash;
            // Never copy an unvalidated arbitrary public byte payload into the bounded cache.
            if(material.BaseTexture is null&&material.BaseColorSrgbRgba is not{Length:4})return hash;
            if(entries.Count>=capacity&&!entries.ContainsKey(material.Id)){capacityFallbacks++;return hash;}
            var shadowSources=sourceBinding?.Shadows.Values.ToArray()??[];
            var fieldSources=sourceBinding?.Fields.Values.ToArray()??[];
            var shadows=new ShadowDependency[shadowSources.Length];var fields=new FieldDependency[fieldSources.Length];
            for(int i=0;i<shadows.Length;i++)
            {
                object declared=context.DeclaredShadowToken(shadowSources[i]);
                shadows[i]=new(shadowSources[i],declared,context.CurrentShadowToken(shadowSources[i],declared,pending));
            }
            for(int i=0;i<fields.Length;i++)fields[i]=new(fieldSources[i],context.CurrentFieldToken(fieldSources[i]));
            var candidate=new Entry(sourceBinding,program,material.BaseTexture,material.PbrMaps,
                material.BaseTexture is null?material.BaseColorSrgbRgba.ToArray():[],hash,shadows,fields);
            entries[material.Id]=candidate;return hash;
        }
        catch{failures++;throw;}
    }

    // The native hash reads no uniform values. Bindings that share AuthorUniformLayout differ only
    // in those values (MaterialProgramBinding.WithAuthorUniforms), so they have the same hash inputs.
    private static bool SameNativeSource(MaterialProgramBinding? cached,MaterialProgramBinding? current)
        =>ReferenceEquals(cached,current)||cached is not null&&current is not null&&
            ReferenceEquals(cached.AuthorUniformLayout,current.AuthorUniformLayout);

    private static bool DependenciesMatch(Entry entry,RenderDirectionalShadow? pending,IRenderMaterialHashContext context)
    {
        foreach(var shadow in entry.Shadows)
            if(!ReferenceEquals(shadow.Current,context.CurrentShadowToken(shadow.Source,shadow.Declared,pending)))return false;
        foreach(var field in entry.Fields)
            if(!ReferenceEquals(field.Current,context.CurrentFieldToken(field.Field)))return false;
        return true;
    }

    // Called only after current scene validation succeeds. Existing backend resources have separate
    // lifetimes and are not freed by removing a CPU hash memo.
    internal void Prune(IReadOnlySet<string> active)
    {
        if(closed)throw new RenderContractException("MATERIAL_HASH_CACHE_CLOSED");
        removals.Clear();foreach(var pair in entries)if(!active.Contains(pair.Key))removals.Add(pair.Key);
        foreach(string id in removals){entries.Remove(id);pruned++;}removals.Clear();
        capacity=Math.Max(MaximumEntries,active.Count);
    }

    internal void Clear(){entries.Clear();removals.Clear();removals.Capacity=0;closed=true;}
    internal RenderMaterialHashObservation Inspect(int ownerThreadId)
    {
        long bytes=0;foreach(var entry in entries.Values)bytes+=entry.FallbackRgba.Length;
        return new(ownerThreadId,legacy?"legacy-hash":"exact-input-cache",entries.Count,hits,misses,builds,
            capacityFallbacks,pruned,failures,bytes,closed);
    }

    // Byte-for-byte legacy identity: current projection/Uniform/Lighting values belong to the
    // separate value hash and upload route; native Shadow identity uses its original declaration.
    internal static string BuildLegacy(ForwardMaterial material,MaterialProgramBinding? binding,string? programCacheKey,
        Func<RenderDirectionalShadow,string> declaredShadowHash)
    {
        string texture=material.BaseTexture?.ContentSha256??ForwardReloadPayload.Hash(material.BaseColorSrgbRgba);
        if (material.PbrMaps is { } maps) texture = maps.NativeHash(texture);
        if(binding is null)return texture;
        string values=texture+"\n"+binding.ProgramId+"\n"+programCacheKey+"\n"+
            string.Join('\n',binding.Textures.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+p.Value.ContentSha256))
            +(binding.Cubes.Count>0?"\ncubes="+string.Join('\n',binding.Cubes.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+p.Value.ContentSha256)):"")
            +(binding.Shadows.Count>0?"\nshadows="+string.Join('\n',binding.Shadows.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+declaredShadowHash(p.Value))):"");
        if(binding.Fields.Count>0)values+="\nfields="+string.Join('\n',binding.Fields.OrderBy(p=>p.Key,StringComparer.Ordinal)
            .Select(p=>p.Key+"="+p.Value.ResourceId+"|"+p.Value.Width+"|"+p.Value.Height+"|"+p.Value.Filter+"|"+p.Value.Address+(p.Value.LayerRows!=0?"|layeredRows="+p.Value.LayerRows+"|sliceHeight="+p.Value.SliceHeight:"")));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(values)));
    }
}

public sealed unsafe partial class ForwardRenderer
{
    private readonly RenderMaterialHashCache _materialHashes=new();
    private MaterialHashContext? _materialHashContext;
    private sealed class MaterialHashContext(ForwardRenderer owner):IRenderMaterialHashContext
    {
        private Func<RenderDirectionalShadow,string>? declaredHash;
        public object DeclaredShadowToken(RenderDirectionalShadow source)=>owner.DeclaredDirectionalShadow(source.Id);
        public object CurrentShadowToken(RenderDirectionalShadow source,object declared,RenderDirectionalShadow? pending)
            =>pending is not null&&pending.Id==source.Id?pending:owner._directionalShadowValues.GetValueOrDefault(source.Id)??declared;
        public object? CurrentFieldToken(RenderMaterialFieldBinding field)=>owner._pipelineBuffers.GetValueOrDefault(field.ResourceId);
        private string DeclaredHash(RenderDirectionalShadow source)=>owner.DeclaredDirectionalShadow(source.Id).ContentSha256;
        public string BuildHash(ForwardMaterial material,MaterialProgramBinding? binding)
            =>RenderMaterialHashCache.BuildLegacy(material,binding,
                binding is null?null:owner._materialProgramLibrary!.Package(binding.ProgramId).Manifest.CacheKey,declaredHash??=DeclaredHash);
    }

    /// <summary>Owner-affine pure managed observation, including after normal or resource-retaining Dispose.</summary>
    public RenderMaterialHashObservation InspectMaterialHashes()
    {
        if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");
        return _materialHashes.Inspect(_ownerThread);
    }
}
