using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Only successful static generation identity is retained. Current authoring locations,
/// generated diagnostic maps, programs, modules and callbacks never enter this receipt.</summary>
internal sealed record ShaderCookDependencyReceipt(string RequestKey, string Family,
    string DependencyKey, string SourceSha256, string BindingAbi)
{
    internal bool ScalarBuffers { get; init; }
    internal long PayloadBytes => ((long)RequestKey.Length + Family.Length + DependencyKey.Length
        + SourceSha256.Length + BindingAbi.Length) * sizeof(char);
}

public sealed partial class ShaderDevelopmentCooker
{
    public const int MaximumDependencyEntries = 32;
    public const long MaximumDependencyPayloadBytes = 4 * 1024 * 1024;
    // Separate from the existing on-disk Cook recipe: these in-process receipts are valid only
    // for the exact loaded generator binaries. Disk product compatibility remains unchanged.
    internal static string DependencyRecipe => DependencyGeneratorIdentity.Recipe;
    private static class DependencyGeneratorIdentity
    {
        // Static Generate does not need development snapshot identity. Initialize the binary
        // fingerprint only when an explicit development owner requests this service.
        internal static readonly string Recipe = string.Join('\n', "dependency-generation-v1",
            typeof(ShaderProgram).Assembly.ManifestModule.ModuleVersionId.ToString("N"),
            typeof(ShaderDevelopmentCooker).Assembly.ManifestModule.ModuleVersionId.ToString("N"),
            "slang-2026.19", PostShaderPackage.CompilerBinarySha256, VerifiedShaderCompiler.ArchiveSha256,
            "spirv", "spirv_1_3", "-O2");
    }
    private readonly Dictionary<string, ShaderCookDependencyReceipt> dependencyReceipts = new(StringComparer.Ordinal);
    private Dictionary<string, StartupMaterialDependency>? startupMaterialDependencies;
    private long dependencyPayloadBytes;
    private long dependencyBudgetFallbacks;

    private string DependencyRequest(string family, ShaderProgram program, string abi,
        string extra = "", ShaderProgram? vertex = null)
        => string.Join('\n', DependencyRecipe, CookRecipe, family, program.Stage.ToString(),
            program.IrSha256, vertex?.Stage.ToString() ?? "", vertex?.IrSha256 ?? "", abi, extra);

    private static string StartupMaterialRequestHash(string request) => PostShaderPackage.Hash(Encoding.UTF8.GetBytes(request));

    internal void ReadStartupMaterialDependencies()
    {
        Own();
        if (Profile == ShaderCookProfile.ProductParityIteration &&
            Environment.GetEnvironmentVariable("ENGINE_DEV_COOK_FULL_PACKAGE_VALIDATION") != "1")
            startupMaterialDependencies = persistentCache?.ReadStartupMaterialDependencies();
    }

    internal void WriteStartupMaterialDependencies()
    {
        Own();
        if (Profile != ShaderCookProfile.ProductParityIteration || persistentCache is null ||
            Environment.GetEnvironmentVariable("ENGINE_DEV_COOK_FULL_PACKAGE_VALIDATION") == "1")
            return;
        var entries = dependencyReceipts.Values
            .Where(receipt => receipt.Family == "material" && materialCache.ContainsKey(receipt.DependencyKey))
            .Select(receipt => new StartupMaterialDependency(StartupMaterialRequestHash(receipt.RequestKey), receipt.DependencyKey, receipt.SourceSha256))
            .OrderBy(entry => entry.RequestSha256, StringComparer.Ordinal).ToArray();
        if (entries.Length != 0 && (startupMaterialDependencies?.Count != entries.Length ||
            entries.Any(entry => !startupMaterialDependencies.TryGetValue(entry.RequestSha256, out var previous) || previous != entry)))
            persistentCache.WriteStartupMaterialDependencies(entries);
        startupMaterialDependencies = null;
    }

    private void RetainDependency(ShaderCookDependencyReceipt receipt)
    {
        if (dependencyReceipts.ContainsKey(receipt.RequestKey)) return;
        if (dependencyReceipts.Count >= MaximumDependencyEntries
            || dependencyPayloadBytes + receipt.PayloadBytes > MaximumDependencyPayloadBytes)
        { dependencyBudgetFallbacks++; return; }
        dependencyReceipts.Add(receipt.RequestKey, receipt); dependencyPayloadBytes += receipt.PayloadBytes;
    }

    // Canonical IR includes all generator inputs except node/native source locations and fresh
    // component metadata. Components are inspected independently. Invalid current locations must
    // run ordinary generation for its original, fresh diagnostic; never hit a past success.
    private static bool ValidDependencySources(ShaderProgram program)
    {
        foreach (var node in program.NodeData) if (!ValidSource(node.Source)) return false;
        foreach (var native in program.NativeData) if (native.Source is { } source && !ValidSource(source)) return false;
        return true;
    }
    private static bool ValidSource(ShaderSourceSpan? source) => source is not null
        && source.File is { Length: > 0 and <= 4096 } && source.Symbol is { Length: <= 4096 }
        && source.Line >= 0 && source.Column >= 0;

    private ShaderCookDependencyReceipt ResolveDependency(string request, bool currentSourcesValid,
        Func<ShaderCookDependencyReceipt> generate)
    {
        ShaderCookDependencyReceipt? reused;
        if (currentSourcesValid && (dependencyReceipts.TryGetValue(request, out reused)
            || restoredCookCache is not null && restoredCookCache.TryDependency(request, out reused)))
        {
            using var measurement = MeasureCpu(CookCpuStage.DependencyReuse);
            RetainDependency(reused!); return reused!;
        }
        using var generation = MeasureCpu(CookCpuStage.DependencyGenerate);
        var receipt = generate(); RetainDependency(receipt); return receipt;
    }

    private ShaderCookDependencyReceipt ResolvePostDependency(ShaderProgram program, RenderShaderKind kind, bool packedBuffers)
    {
        if (packedBuffers && kind is not (RenderShaderKind.Color or RenderShaderKind.Compute))
            throw new RenderContractException("AUTHORING_PACKED_BUFFER_KIND");
        if (kind is not (RenderShaderKind.Color or RenderShaderKind.Compute or RenderShaderKind.Post))
            throw new RenderContractException("AUTHORING_SHADER_KIND");
        ArgumentNullException.ThrowIfNull(program);
        string abi = kind switch
        {
            RenderShaderKind.Color => ColorShaderAuthoring.AbiFor(program),
            RenderShaderKind.Compute => ComputeShaderAuthoring.AbiFor(program),
            RenderShaderKind.Post => PostShaderAuthoring.BindingAbi,
            _ => throw new RenderContractException("AUTHORING_SHADER_KIND")
        };
        if (packedBuffers) abi = ComputeShaderAuthoring.WithPackedBuffers(abi);
        bool scalar = (kind is RenderShaderKind.Color or RenderShaderKind.Compute) && ColorShaderAuthoring.LegacyScalarBufferSampling;
        string request = DependencyRequest("post", program, abi, kind + "\npacked=" + packedBuffers + "\nscalar=" + scalar);
        return ResolveDependency(request, ValidDependencySources(program), () =>
        {
            var generated = Generate(program, kind, packedBuffers); Require(generated);
            // Capture the live scalar policy once for both request and actual wrapped bytes.
            string source = kind switch
            {
                RenderShaderKind.Color => ColorShaderAuthoring.Wrap(program, generated, scalar, sceneImage: true),
                RenderShaderKind.Compute => ComputeShaderAuthoring.Wrap(program, generated, scalar),
                _ => PostShaderAuthoring.Wrap(program, generated)
            };
            string sourceHash = PostShaderPackage.Hash(Encoding.UTF8.GetBytes(source));
            string generatedAbi = generated.Manifest!.BindingAbi;
            return new(request, "post", Key(program.IrSha256, sourceHash, generatedAbi, "", program.UsesGlslNoiseLibrary,
                GlslSpirvInlining.UsesPostShadow(program, kind)), sourceHash, generatedAbi) { ScalarBuffers = scalar };
        });
    }

    private ShaderCookDependencyReceipt ResolveMaterialDependency(ShaderProgram fragment, ShaderProgram vertex, bool screenData, bool facing, bool sceneLights, bool localShadows,
        ShadowDepthMode shadowDepth, ColorShadowReceiver receiver, bool colorDepth, bool useStartupReceipt, out bool fromStartup)
    {
        MaterialShaderAuthoring.Validate(fragment, vertex);
        // Read and verify both real files on EVERY request. A missing or modified wrapper must
        // retain the existing failure, even when this owner's successful descriptor is cached.
        var (fixedBytes, hdrBytes) = FixedMaterialSourceBytes(engineRoot);
        string abi = MaterialShaderAuthoring.AbiFor(fragment,vertex);
        string threeVertex = MaterialShaderAuthoring.LinksThreeColorVertex(fragment, vertex)
            ? "\n" + MaterialShaderAuthoring.ThreeColorVertexRevision : "";
        string request = DependencyRequest("material", fragment, abi, "texture-sampling-v2\nscreen=" + screenData + "\n"
            + ForwardReloadPayload.OriginalSourceSha256 + "\n" + MaterialShaderPackage.FixedHdrSha256+(RenderGrassPopulation.IsMaterial(fragment)?"\n"+PostShaderPackage.Hash(Encoding.UTF8.GetBytes(RenderGrassPopulationShader.Source)):"")
            + (facing ? "\nfacing-normals-v1" : "") + (sceneLights ? "\nscene-lights-v1" : "") + (localShadows ? "\nlocal-shadows-v1" : "")
            + (MaterialShaderAuthoring.MaskedShadowAlpha(fragment) is null ? "" : "\nmasked-shadow-alpha-first-v1")
            + (shadowDepth == ShadowDepthMode.Legacy ? "" : "\nshadow-depth-v1=" + shadowDepth)
            + (receiver == ColorShadowReceiver.Legacy ? "" : "\ncolor-shadow-receiver=" + receiver)
            + (colorDepth ? "\ncolor-depth-v1" : "")
            + (ShaderGlslVertexChecks.AuditsDisplacement(vertex) ? "\nvertex-displacement-audit-v1" : "") + threeVertex, vertex);
        bool validSources = ValidDependencySources(fragment) && ValidDependencySources(vertex);
        StartupMaterialDependency? saved = null;
        fromStartup = useStartupReceipt && validSources && startupMaterialDependencies is not null
            && startupMaterialDependencies.TryGetValue(StartupMaterialRequestHash(request), out saved);
        if (fromStartup && saved is not null)
            return new(request, "material", saved.DependencyKey, saved.SourceSha256, abi);
        return ResolveDependency(request, validSources, () =>
        {
            string fixedSource = Encoding.UTF8.GetString(fixedBytes), hdrSource = Encoding.UTF8.GetString(hdrBytes);
            string raw=MaterialShaderAuthoring.Wrap(fragment, vertex, fixedSource, hdrSource);
            string source = MaterialShaderPackage.CookedMaterialSource(fragment, vertex, raw, MaterialShaderAuthoring.CastsMaskedShadow(fragment), shadowDepth);
            string hash = PostShaderPackage.Hash(Encoding.UTF8.GetBytes(source));
            // The lit wrappers replace only the environment section. Emit each
            // orientation once and use the same transformations and hash order.
            string? facingRaw = facing || sceneLights
                ? MaterialShaderAuthoring.WrapFacingSurface(fragment, vertex, fixedSource, hdrSource) : null;
            string facingHash = facing
                ? "\n" + PostShaderPackage.Hash(Encoding.UTF8.GetBytes(IndependentTextureSampling.UpgradeMaterialSource(facingRaw!))) : "";
            string lightingHash = sceneLights ? "\n" + LitSourceHash(false, ColorShadowReceiver.Legacy) : "";
            string shadowHash = localShadows ? "\n" + LitSourceHash(true, receiver) : "";

            string LitSourceHash(bool shadows, ColorShadowReceiver selectedReceiver)
            {
                string first = MaterialShaderAuthoring.ApplyLitSceneLights(fragment, raw, shadows, receiver: selectedReceiver);
                string second = MaterialShaderAuthoring.ApplyLitSceneLights(fragment, facingRaw!, shadows, receiver: selectedReceiver);
                string pair = IndependentTextureSampling.UpgradeMaterialSource(first) + IndependentTextureSampling.UpgradeMaterialSource(second);
                return PostShaderPackage.Hash(Encoding.UTF8.GetBytes(pair));
            }

            string depthHash = colorDepth
                ? "\n" + PostShaderPackage.Hash(Encoding.UTF8.GetBytes(MaterialShaderAuthoring.WrapColorDepthCoverage(
                    MaterialShaderPackage.EagerCoverageSource(fragment, vertex, fixedSource, hdrSource, shadowDepth, source),
                    fragment.ThreeShadowCoverage ?? fragment))) : "";
            return new(request, "material", Key(fragment.IrSha256, hash, abi,
                vertex.IrSha256 + (screenData ? "\nscreen-data-v1" : "") + facingHash + lightingHash + shadowHash + depthHash + threeVertex,
                fragment.UsesGlslNoiseLibrary || vertex.UsesGlslNoiseLibrary), hash, abi);
        });
    }

    private ShaderCookDependencyReceipt ResolveGBufferDependency(ShaderProgram fragment, ShaderProgram vertex, RenderGBufferLayout layout)
    {
        MaterialShaderAuthoring.ValidateGBuffer(fragment, vertex, layout);
        var (fixedSource, _) = FixedMaterialSources(engineRoot);
        string abi = MaterialShaderAuthoring.AbiFor(fragment);
        string request = DependencyRequest("gbuffer", fragment, abi, layout.ContentSha256 + "\n"
            + ForwardReloadPayload.OriginalSourceSha256 + "\n" + MaterialShaderPackage.FixedHdrSha256+(RenderGrassPopulation.IsMaterial(fragment)?"\n"+PostShaderPackage.Hash(Encoding.UTF8.GetBytes(RenderGrassPopulationShader.Source)):""), vertex);
        return ResolveDependency(request, ValidDependencySources(fragment) && ValidDependencySources(vertex), () =>
        {
            string source = RenderGrassPopulationShader.SourceIdentity(MaterialShaderAuthoring.WrapGBuffer(fragment, vertex, fixedSource, layout),fragment);
            string hash = PostShaderPackage.Hash(Encoding.UTF8.GetBytes(source));
            return new(request, "gbuffer", Key(fragment.IrSha256, hash, abi,
                vertex.IrSha256 + "\ngbuffer-v1\n" + layout.ContentSha256,
                fragment.UsesGlslNoiseLibrary || vertex.UsesGlslNoiseLibrary), hash, abi);
        });
    }

    private ShaderCookDependencyReceipt ResolveLightingDependency(ShaderProgram program, RenderGBufferLayout layout)
    {
        // Layout is an owned immutable validated contract. Ordinary validation still runs on a
        // miss. No Generate failures are cached, so their current C# locations remain available.
        ArgumentNullException.ThrowIfNull(program);
        if (layout is null) GBufferLightingShaderAuthoring.Validate(program, layout);
        var declaredLayout = layout!;
        string abi = GBufferLightingShaderAuthoring.AbiFor(program);
        string request = DependencyRequest("gbuffer-lighting", program, abi, declaredLayout.ContentSha256);
        return ResolveDependency(request, ValidDependencySources(program), () =>
        {
            GBufferLightingShaderAuthoring.Validate(program, declaredLayout);
            var generated = GBufferLightingShaderAuthoring.Generate(program); Require(generated);
            string source = GBufferLightingShaderAuthoring.Wrap(program, declaredLayout, generated);
            string hash = PostShaderPackage.Hash(Encoding.UTF8.GetBytes(source));
            return new(request, "gbuffer-lighting", Key(program.IrSha256, hash, abi,
                "gbuffer-lighting-v1\n" + declaredLayout.ContentSha256, program.UsesGlslNoiseLibrary), hash, abi);
        });
    }
}
