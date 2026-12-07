using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

// Renderer-owner private snapshots only. A candidate never changes the committed set
// until its frame succeeds; mutable public FrameInput never enters this cache.
internal sealed class RenderOwnedMaterialCopyCache
{
    private const int MaximumEntries=128;
    private readonly int owner=Environment.CurrentManagedThreadId;
    private readonly Dictionary<string,(ForwardMaterial Source,ForwardMaterial Copy)> entries=new(StringComparer.Ordinal);
    private long generation,nextSequence,committedSequence;
    internal long Hits {get;private set;}
    internal sealed record Batch(RenderOwnedMaterialCopyCache Owner,long Generation,long Sequence,
        ForwardMaterial[] Sources,ForwardMaterial[] Copies,bool Eligible)
    {internal bool Resolved {get;set;}}

    internal Batch Prepare(ForwardMaterial[] sources)
    {
        Own();ArgumentNullException.ThrowIfNull(sources);
        var owned=sources.ToArray();var copies=new ForwardMaterial[owned.Length];
        var ids=new HashSet<string>(StringComparer.Ordinal);
        bool eligible=owned.Length<=MaximumEntries;
        foreach(var material in owned)
            if(material is null||string.IsNullOrEmpty(material.Id)||!ids.Add(material.Id))eligible=false;
        for(int i=0;i<owned.Length;i++)
        {
            var material=owned[i];
            if(eligible&&entries.TryGetValue(material.Id,out var entry)&&Same(entry.Source,material))
            {copies[i]=entry.Copy;Hits++;}
            else copies[i]=material with{BaseColorSrgbRgba=material.BaseColorSrgbRgba.ToArray()};
        }
        return new(this,generation,++nextSequence,owned,copies,eligible);
    }
    internal void Commit(Batch batch)
    {
        Own();Require(batch);if(batch.Sequence<=committedSequence)throw new RenderContractException("OWNED_MATERIAL_COPY_COMMIT_ORDER");
        entries.Clear();
        if(batch.Eligible)for(int i=0;i<batch.Sources.Length;i++)entries.Add(batch.Sources[i].Id,(batch.Sources[i],batch.Copies[i]));
        batch.Resolved=true;committedSequence=batch.Sequence;
    }
    internal void Discard(Batch batch){Own();Require(batch);batch.Resolved=true;}
    internal void Clear(){Own();entries.Clear();generation++;}
    private void Require(Batch batch)
    {if(!ReferenceEquals(batch.Owner,this)||batch.Generation!=generation||batch.Resolved)throw new RenderContractException("OWNED_MATERIAL_COPY_BATCH");}
    private void Own(){if(Environment.CurrentManagedThreadId!=owner)throw new RenderContractException("OWNED_MATERIAL_COPY_OWNER_THREAD");}
    private static bool Same(ForwardMaterial a,ForwardMaterial b)
    {
        static bool Bits(float x,float y)=>BitConverter.SingleToInt32Bits(x)==BitConverter.SingleToInt32Bits(y);
        var x=a.BaseColorLinear;var y=b.BaseColorLinear;
        return ReferenceEquals(a,b)||(a.Id==b.Id&&a.AssetSha256==b.AssetSha256&&a.SourceSymbol==b.SourceSymbol
            &&a.Blend==b.Blend&&a.AuthorOrderedPremultiplied==b.AuthorOrderedPremultiplied
            &&a.UsePremultipliedAttributeOffsets==b.UsePremultipliedAttributeOffsets
            &&a.ShadowPcfRadius==b.ShadowPcfRadius
            &&a.CullWithVertexDisplacement==b.CullWithVertexDisplacement
            &&a.ImportSourceSha256==b.ImportSourceSha256&&a.ImportTextureSha256==b.ImportTextureSha256&&a.ImportAdapter==b.ImportAdapter
            &&Bits(x.X,y.X)&&Bits(x.Y,y.Y)&&Bits(x.Z,y.Z)&&Bits(x.W,y.W)&&Bits(a.Metallic,b.Metallic)&&Bits(a.Roughness,b.Roughness)
            &&ReferenceEquals(a.BaseTexture,b.BaseTexture)&&ReferenceEquals(a.ProgramBinding,b.ProgramBinding)
            &&a.BaseColorSrgbRgba.AsSpan().SequenceEqual(b.BaseColorSrgbRgba));
    }
}
