#if SHADER_DEVELOPMENT_WORKER
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // Keep the original handles, descriptors and raster variants alive until
    // the normal combined transaction has validated its first frame.
    private Dictionary<ulong, Pipeline>? developmentSwap;

    public void BeginDevelopmentShaderSwap(IReadOnlyList<AuthorMaterialProgram> before, IReadOnlyList<AuthorMaterialProgram> after,
        IReadOnlyDictionary<string, DevelopmentHdrFragment> fragments)
    {
        Own();
        if (developmentSwap is not null || IsDeferred || UsesForwardSurfaceData || _pipelineSettings is null ||
            before.Count != after.Count) throw new RenderContractException("SHADER_DEV_SWAP_UNSUPPORTED");
        Wait();
        var replacements = new Dictionary<ulong, Pipeline>();
        try
        {
            for (int i = 0; i < before.Count; i++)
            {
                bool hdrOnly = fragments.ContainsKey(before[i].Id);
                if (!hdrOnly && ReferenceEquals(before[i], after[i])) continue;
                var next = after[i].Package;
                var old = before[i].Package;
                if (!_materialProgramPipelines.TryGetValue(before[i].Id, out var target) ||
                    target.Package.Manifest.CacheKey != old.Manifest.CacheKey ||
                    _materialProgramPipelines.Values.Any(p => p != target && p.Forward.Handle == target.Forward.Handle) ||
                    !SameShaderInterface(old, next))
                    throw new RenderContractException("SHADER_DEV_SWAP_INTERFACE");
                var hdr = fragments.GetValueOrDefault(before[i].Id)?.Asset;
                Replace(target.Forward, next, hdr);
                if (!hdrOnly) Replace(target.Shadow, next, null);
                foreach (var material in _materials.Values)
                {
                    if (material.Program != target) continue;
                    Replace(material.AdditivePipeline, next, hdr);
                    Replace(material.PremultipliedPipeline, next, hdr);
                }
            }
            if (replacements.Count == 0) throw new RenderContractException("SHADER_DEV_SWAP_EMPTY");
            developmentSwap = replacements;
            _rasterRecipeRevision++;
        }
        catch
        {
            foreach (var pipeline in replacements.Values) FreePipeline(pipeline);
            throw;
        }

        void Replace(Pipeline original, MaterialShaderPackage next, SpirvAsset? hdr)
        {
            if (original.Handle == 0) return;
            if (!_rasterRecipes.TryGetValue(original.Handle, out var r) || replacements.ContainsKey(original.Handle))
                throw new RenderContractException("SHADER_DEV_SWAP_RASTER");
            var vertex = next.Asset(r.Shadow ? "shadow" : "vertex");
            var fragment = r.Fragment is null ? null : hdr ?? next.Asset(r.Shadow ? "shadow-fragment" : "hdr");
            if (r.Shadow && vertex.Sha256 == r.Vertex.Sha256 && fragment?.Sha256 == r.Fragment?.Sha256) return;
            var pipeline = Pipeline(vertex, fragment, r.Pass, r.Layout, r.Shadow, false, true,
                r.SurfaceAttachments, r.Blend, r.TransparentTemporal, r.DeformationMotion,
                tangentInput: r.TangentInput, attributeOffsets: r.AttributeOffsets,
                sceneLightShader: r.SceneLightShader is null ? null : next, threeTransparent: r.ThreeTransparent);
            replacements.Add(original.Handle, pipeline);
        }
    }

    private static bool SameShaderInterface(MaterialShaderPackage old, MaterialShaderPackage next)
    {
        var a = old.Manifest;
        var b = next.Manifest;
        static bool SameInputs(ShaderProgram x, ShaderProgram y) =>
            x.Parameters.SequenceEqual(y.Parameters) && x.Resources.SequenceEqual(y.Resources) &&
            x.Stage == y.Stage && x.OutputSemantic == y.OutputSemantic && x.EntryPoint == y.EntryPoint;
        return a.BindingAbi == b.BindingAbi && a.SchemaVersion == b.SchemaVersion &&
            a.MaskedShadowVersion == b.MaskedShadowVersion && a.TextureSamplingVersion == b.TextureSamplingVersion &&
            a.RasterOutputNames is null && b.RasterOutputNames is null &&
            !old.HasSceneLights && !next.HasSceneLights && a.FacingSourceSha256 is null && b.FacingSourceSha256 is null &&
            SameInputs(old.Fragment, next.Fragment) && SameInputs(old.Vertex, next.Vertex) &&
            MaterialAttributeInputs.For(old.Vertex).SequenceEqual(MaterialAttributeInputs.For(next.Vertex)) &&
            a.Products.Length == b.Products.Length && a.Products.Zip(b.Products).All(pair =>
                pair.First.Name == pair.Second.Name && pair.First.ReflectionSha256 == pair.Second.ReflectionSha256);
    }

    public void EndDevelopmentShaderSwap()
    {
        Own();
        if (developmentSwap is null) return;
        Wait();
        FreeDevelopmentSwap();
    }

    private void FreeDevelopmentSwap()
    {
        if (developmentSwap is not { } pipelines) return;
        developmentSwap = null;
        foreach (var pipeline in pipelines.Values) FreePipeline(pipeline);
    }
}
#endif
