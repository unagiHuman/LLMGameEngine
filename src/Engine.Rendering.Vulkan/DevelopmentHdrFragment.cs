#if SHADER_DEVELOPMENT_WORKER
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One provisional HDR stage. Cannot be exported as a material package.</summary>
public sealed class DevelopmentHdrFragment
{
    internal readonly SpirvAsset Asset;
    private readonly string source;
    private readonly string ir;
    internal DevelopmentHdrFragment(SpirvAsset asset, string source, string ir)
        => (Asset, this.source, this.ir) = (asset, source, ir);

    public bool Matches(MaterialShaderPackage full) => full.Fragment.IrSha256 == ir &&
        full.Manifest.SourceSha256 == source && full.Asset("hdr").Sha256 == Asset.Sha256;
}

public sealed partial class ShaderDevelopmentCooker
{
    // The preview never uses the LDR entry. For a color-only edit require the
    // same vertex IR, raster interface and shadow compiler input before borrowing
    // the accepted pipelines. A cache miss in the full Cook still follows the
    // usual package checks, including the stage linkage and source manifest.
    internal DevelopmentHdrFragment? TryPreviewHdr(MaterialShaderPackage previous, ShaderProgram fragment, ShaderProgram vertex)
    {
        Own();
        var old = previous.Fragment;
        var manifest = previous.Manifest;
        if (Profile != ShaderCookProfile.ProductParityIteration || stages is null ||
            previous.Vertex.IrSha256 != vertex.IrSha256 || previous.HasScreenData || previous.HasSceneLights ||
            manifest.RasterOutputNames is not null || manifest.FacingSourceSha256 is not null ||
            MaterialShaderPackage.SchemaFor(fragment, vertex, false) != manifest.SchemaVersion ||
            MaterialShaderAuthoring.AbiFor(fragment, vertex) != manifest.BindingAbi ||
            MaterialShaderAuthoring.CastsMaskedShadow(fragment) != previous.HasMaskedShadow ||
            MaterialShaderAuthoring.IsGlslLit(fragment) || fragment.EntryPoint != old.EntryPoint ||
            !old.Parameters.SequenceEqual(fragment.Parameters) || !old.Resources.SequenceEqual(fragment.Resources))
            return null;
        MaterialShaderAuthoring.Validate(fragment, vertex);
        var (forward, hdr) = FixedMaterialSources(engineRoot);
        string Source(ShaderProgram f) => MaterialShaderPackage.CookedMaterialSource(f, vertex,
            MaterialShaderAuthoring.Wrap(f, vertex, forward, hdr), previous.HasMaskedShadow, manifest.ShadowDepth);
        string source = Source(fragment);
        if (previous.HasMaskedShadow && manifest.ShadowDepth == ShadowDepthMode.Legacy) return null;
        // These comparisons read immutable graphs and never call the compiler
        // or its cache. Join them before returning a shader to the renderer.
        bool SameCoverage()
        {
            (string Shadow, string? Depth) Coverage(ShaderProgram f, string text)
            {
                string shadow = MaterialShaderPackage.EagerCoverageSource(f, vertex, forward, hdr, manifest.ShadowDepth, text);
                var coverage = f.ThreeShadowCoverage ?? f;
                string? depth = manifest.ColorDepthSourceSha256 is null ? null :
                    StageSource(MaterialShaderAuthoring.WrapColorDepthCoverage(shadow, coverage), coverage, false);
                if (manifest.ShadowDepth == ShadowDepthMode.CoverageProjectedMip)
                    shadow = MaterialShaderAuthoring.ShadowDepthMipSource(shadow, coverage, vertex);
                return (StageSource(shadow, coverage, false), depth);
            }
            return Coverage(old, old.ThreeShadowCoverage is null ? Source(old) : "") == Coverage(fragment, source);
        }
        int maximum = Math.Min(ShaderProductLimits.For(fragment, vertex), CacheBudget.FileBytes);
        ShaderProductLimits.CheckFile(Encoding.UTF8.GetByteCount(source), maximum, "material.slang", fragment.EntryPoint);
        string folder = Path.Combine(outputRoot, "preview-" + (++attempt).ToString("D4", System.Globalization.CultureInfo.InvariantCulture));
        Destination(folder, "hdr.spv");
        string path = Path.Combine(folder, "material.slang");
        string binary = Path.Combine(folder, "hdr.spv");
        string reflection = Path.Combine(folder, "hdr.reflection.json");
        File.WriteAllText(path, source, new UTF8Encoding(false));
        var comparison = previous.HasMaskedShadow ? Task.Run(SameCoverage) : null;
        bool sameCoverage;
        try
        {
            Compile(CompilerForJob(), path, binary, "fragmentHdrMain", "fragment", Path.Combine(folder, "hdr.compiler.log"),
                default, (log, _) => new("MATERIAL_COMPILER", "error", log), reflection, CompilerStarted, CompilerCompleted,
                ReflectionEncoding, maximum, Profile, developmentCompiler, stages, program: fragment);
        }
        finally { sameCoverage = comparison?.GetAwaiter().GetResult() ?? true; }
        if (!sameCoverage) return null;
        MaterialShaderAuthoring.ValidateReflection(File.ReadAllText(reflection), fragment, vertex, false);
        if (HashFile(reflection) != manifest.Products.Single(p => p.Name == "hdr").ReflectionSha256) return null;
        var asset = SpirvAsset.Read(binary, 4, maximum);
        var accepted = previous.Asset("hdr");
        if (!asset.RasterLocations(inputs: true).SetEquals(accepted.RasterLocations(inputs: true)) ||
            !asset.RasterLocations(inputs: false).SetEquals(accepted.RasterLocations(inputs: false))) return null;
        return new(asset, HashFile(path), fragment.IrSha256);
    }
}
#endif
