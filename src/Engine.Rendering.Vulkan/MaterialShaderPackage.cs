using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record MaterialShaderProduct(string Name,string Entry,string Stage,string BinarySha256,string ReflectionSha256);
public sealed record MaterialShaderManifest(int SchemaVersion,string CompilerSha256,string BindingAbi,string FragmentIrSha256,string VertexIrSha256,string SourceSha256,MaterialShaderProduct[] Products,string CacheKey)
{
 internal bool ExtendedBudget => SchemaVersion is >= 33 and <= 64;
 private int LegacySchema => ExtendedBudget ? SchemaVersion - 32 : SchemaVersion;
 internal int BaseSchema=>LegacySchema is >=1 and <=32?1+(LegacySchema-1)%4:LegacySchema;
 [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int MaskedShadowVersion {get;init;}
 [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public ShadowDepthMode ShadowDepth {get;init;}
 [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public ColorShadowReceiver ColorShadowReceiver {get;init;}
 [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? ColorDepthSourceSha256 {get;init;}
 [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? SurfaceSourceSha256 {get;init;}
 [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int TextureSamplingVersion {get;init;}
 [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? FacingSourceSha256 {get;init;}
 [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string[]? SceneLightSourceSha256 {get;init;}
 [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string[]? RasterOutputNames {get;init;}
 [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool LargeProductFiles { get; init; }
}

/// <summary>Validated owned graphics products. Cooked developer shaders are not a hostile-code GPU sandbox.</summary>
public sealed class MaterialShaderPackage
{
    public const string FixedHdrSha256="ac84eebf3306e69bfa7b0d4c64dc83ff00172c01be703016d6edd5455f9eab36";
    // Existing owned packages remain readable; new Cook always uses the current fixed HDR source.
    internal static bool KnownHdrHash(string hash)=>hash is FixedHdrSha256 or "7af887944784298428b33b3ed28b6c481da88f4c9519073be4ddcb314c47e32a";
    private readonly MaterialShaderManifest manifest;
    private readonly Dictionary<string,SpirvAsset> assets;
    private readonly Dictionary<string,byte[]> ownedFiles;
    internal (long Bytes,int Largest,int Count) ProductSize=>DeclarationOnly?throw new RenderContractException("AUTHORING_DECLARATION_NOT_PUBLISHABLE"):(ownedFiles.Values.Sum(v=>(long)v.Length),ownedFiles.Values.Max(v=>v.Length),ownedFiles.Count);
    /// <summary>Independent owned files suitable for portable storage; editing the returned bytes cannot change this package.</summary>
    public Dictionary<string,byte[]> ExportFiles()=>DeclarationOnly?throw new RenderContractException("AUTHORING_DECLARATION_NOT_PUBLISHABLE"):ownedFiles.ToDictionary(p=>p.Key,p=>p.Value.ToArray(),StringComparer.Ordinal);
    public string PackagePath { get; }
    public ShaderProgram Fragment { get; }
    public ShaderProgram Vertex { get; }

    // Both programs are immutable. Keep the first-use validation order, including
    // short-circuiting and errors for malformed attribute names.
    private volatile int attributeUsage;
    internal bool UsesVertexAttributes
    {
        get
        {
            int usage = attributeUsage;
            if (usage == 0)
                attributeUsage = usage = MaterialAttributeInputs.Required(Vertex, Fragment) ? 1 : -1;
            return usage > 0;
        }
    }
    internal bool HasMaskedShadow => manifest.MaskedShadowVersion == 1;
    public bool HasScreenData=>manifest.BaseSchema is 2 or 4;
    public bool SupportsIndependentBaseSampler=>manifest.TextureSamplingVersion==IndependentTextureSampling.Version;
    public MaterialShaderManifest Manifest=>manifest with{Products=manifest.Products.ToArray(),SceneLightSourceSha256=manifest.SceneLightSourceSha256?.ToArray(),RasterOutputNames=manifest.RasterOutputNames?.ToArray()};
    /// <summary>Repair guidance when an authored cutout still uses the legacy complete-Surface shadow shader.</summary>
    public ShaderDiagnostic? ShadowDepthDiagnostic => manifest.MaskedShadowVersion == 1 && manifest.ShadowDepth == ShadowDepthMode.Legacy
        ? new("MATERIAL_SHADOW_DEPTH_LEGACY", "warning", "This cutout uses the legacy shadow shader.",
            Hint: "Re-Cook with ShaderDevelopmentCooker.ShadowDepth = ShadowDepthMode.Coverage. In a game skeleton set Coverage or CoverageProjectedMip in skeleton-shadow-depth.txt.")
        : null;
    internal string Reflection { get; }
    internal bool DeclarationOnly { get; private init; }
    internal SpirvAsset Asset(string name)=>DeclarationOnly?throw new RenderContractException("AUTHORING_DECLARATION_NOT_GPU_PRODUCT"):assets[name];
    internal SpirvAsset? FacingAsset(string name) => assets.GetValueOrDefault(name + "-facing");
    internal SpirvAsset? ColorDepthAsset => assets.GetValueOrDefault("color-depth");
    internal bool HasSceneLights => manifest.SceneLightSourceSha256 is not null;
    internal bool HasLocalShadows => manifest.SceneLightSourceSha256?.Length == 4;
    internal bool UsesShadowProjectedMip => manifest.ShadowDepth == ShadowDepthMode.CoverageProjectedMip;
    internal (string Name, int Binding)[] ImageSamplers()
        => MaterialShaderAuthoring.ImageSamplers(Fragment, Vertex, UsesShadowProjectedMip);
    internal void ValidateBinding(MaterialProgramBinding binding, string? materialId = null)
        => MaterialShaderAuthoring.ValidateBindingForMaterial(Fragment, Vertex, binding, materialId, UsesShadowProjectedMip);
    internal bool HasRectAreaLights { get; private init; }
    internal SpirvAsset? SceneLightAsset(bool facing, bool localShadows) => assets.GetValueOrDefault(SceneLightProductName(facing, localShadows));
    internal static string SceneLightProductName(bool facing, bool localShadows) =>
        (facing ? "hdr-facing" : "hdr") + (localShadows ? "-local-shadows" : "-scene-lights");
    internal static MaterialShaderPackage Capture(ShaderProgram fragment,ShaderProgram vertex,bool screenData)
    {
        MaterialShaderAuthoring.Validate(fragment,vertex);
        return new("<uncooked-declaration>",new(SchemaFor(fragment,vertex,screenData),"",MaterialShaderAuthoring.AbiFor(fragment,vertex),fragment.IrSha256,vertex.IrSha256,"",[],fragment.IrSha256)
            { RasterOutputNames = RasterNames(fragment) },fragment,vertex,new(),"",new()) {DeclarationOnly=true};
    }
    internal static int SchemaFor(ShaderProgram fragment,ShaderProgram vertex,bool screenData)
        =>(MaterialShaderAuthoring.UsesDeviceAbi(fragment)?(screenData?4:3):(screenData?2:1))+(MaterialSceneSampling.UsesScene(fragment)?12:fragment.HasGlslTranslucentMaterial?8:vertex.HasMaterialVertexInterface||fragment.HasMaterialVertexInterface?4:0)+(fragment.SurfaceOutputs?.Raster is null?0:16)+(fragment.ExtendedBudget||vertex.ExtendedBudget?32:0);
    internal static string[]? RasterNames(ShaderProgram fragment) => fragment.SurfaceOutputs?.Raster is { } raster
        ? [raster.Color, ..raster.Additional().Select(output => output.Name)] : null;
    private MaterialShaderPackage(string path,MaterialShaderManifest m,ShaderProgram fragment,ShaderProgram vertex,Dictionary<string,SpirvAsset> binaries,string reflection,Dictionary<string,byte[]> files)
    {PackagePath=path;manifest=m;Fragment=fragment;Vertex=vertex;assets=binaries;Reflection=reflection;ownedFiles=files;}
#if SHADER_DEVELOPMENT_WORKER
    internal ShaderProgram? DevelopmentFragment { get; private init; }
    internal ShaderProgram? DevelopmentVertex { get; private init; }

    // Load(path) and LoadFiles validate the same owned bytes. Give only the cache
    // the latter's provenance, keeping the original paths on the cold result.
    internal MaterialShaderPackage PortableDevelopmentCopy()
    {
        string path = Path.GetFullPath("portable-material/package.json");
        var binaries = assets.ToDictionary(p => p.Key, p => p.Value with { Path = path }, StringComparer.Ordinal);
        return new(path, manifest, Fragment, Vertex, binaries, Reflection, ownedFiles)
        {
            HasRectAreaLights = HasRectAreaLights
        };
    }

    /// <summary>Retain the authored source spans for a dev-session proof. Saved material IR keeps its existing format.</summary>
    public MaterialShaderPackage WithDevelopmentSource(ShaderProgram fragment, ShaderProgram? vertex)
    {
        if (!fragment.CanDiagnoseGlslResult && vertex?.CanDiagnoseGlslResult != true)
            return this;
        if (Fragment.ExtendedBudget && fragment.CanExpand) fragment = fragment.ExpandForCook();
        if (Vertex.ExtendedBudget && vertex?.CanExpand == true) vertex = vertex.ExpandForCook();
        if (fragment.IrSha256 != Fragment.IrSha256 || vertex is not null && vertex.IrSha256 != Vertex.IrSha256)
            throw new RenderContractException("SHADER_DEV_MATERIAL_DIAGNOSTIC_SOURCE");
        return new(PackagePath, manifest, Fragment, Vertex, assets, Reflection, ownedFiles)
        {
            HasRectAreaLights = HasRectAreaLights,
            DevelopmentFragment = fragment.CanDiagnoseGlslResult ? fragment : null,
            DevelopmentVertex = vertex?.CanDiagnoseGlslResult == true ? vertex : null
        };
    }
#endif
    public static MaterialShaderPackage Load(string path)
    {
        try{return LoadCore(path,null);}
        catch(Exception error)when(error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException){throw new RenderContractException("MATERIAL_PACKAGE_SCHEMA");}
    }
    internal static MaterialShaderPackage LoadFiles(IReadOnlyDictionary<string,byte[]> files)
    {
        try{return LoadCore("portable-material/package.json",files);}
        catch(Exception error)when(error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException){throw new RenderContractException("MATERIAL_PACKAGE_SCHEMA");}
    }
    internal static MaterialShaderPackage LoadPreviouslyValidatedFiles(IReadOnlyDictionary<string, byte[]> files,
        bool hasRectAreaLights, IReadOnlyDictionary<string, string>? checkedHashes = null)
        => LoadCore("portable-material/package.json", files, verifiedRectAreaLights: hasRectAreaLights, checkedHashes: checkedHashes);
    internal static MaterialShaderPackage LoadDevelopmentDiagnostic(string path, ShaderProgram fragment, ShaderProgram vertex)
        => LoadCore(path, null, fragment, vertex);

    private static MaterialShaderPackage LoadCore(string path,IReadOnlyDictionary<string,byte[]>? files,
        ShaderProgram? diagnosticFragment = null, ShaderProgram? diagnosticVertex = null, bool? verifiedRectAreaLights = null,
        IReadOnlyDictionary<string, string>? checkedHashes = null)
    {
        path=Path.GetFullPath(path);string folder=Path.GetDirectoryName(path)!;
        var owned=new Dictionary<string,byte[]>(StringComparer.Ordinal);int productLimit=1048576;
        byte[] ReadOwned(string file,int maximum=1048576)
        {
            string name=Path.GetFileName(file);byte[] value=files is null?Read(file,maximum):files.TryGetValue(name,out var supplied)&&supplied.Length<=maximum
                ? checkedHashes is not null ? supplied : supplied.ToArray()
                : throw new RenderContractException("MATERIAL_PACKAGE_FILE");
            if(value.Length is <=0||value.Length>maximum)throw new RenderContractException("MATERIAL_PACKAGE_SIZE");owned.Add(name,value);return value;
        }
        // The startup disk reader owns the arrays and has already checked each byte
        // against this digest. Still compare the digest with the package contract.
        string HashOwned(string name, byte[] value) => checkedHashes is null ? PostShaderPackage.Hash(value) : checkedHashes[name];
        var m=JsonSerializer.Deserialize(ReadOwned(path,65536),MaterialPackageJson.Default.MaterialShaderManifest)??throw new RenderContractException("MATERIAL_PACKAGE_SCHEMA");
        bool screenData = m.BaseSchema is 2 or 4;
        int facingProducts = m.FacingSourceSha256 is null ? 0 : 2;
        int sceneLightProducts = m.SceneLightSourceSha256?.Length ?? 0;
        int depthProducts = m.ColorDepthSourceSha256 is null ? 0 : 1;
        if (!Enum.IsDefined(m.ColorShadowReceiver) || m.ColorShadowReceiver != ColorShadowReceiver.Legacy && sceneLightProducts != 4)
            throw new RenderContractException("MATERIAL_PACKAGE_CONTRACT");
        if (m.SceneLightSourceSha256 is { } lightHashes && (lightHashes.Length is not (2 or 4) || lightHashes.Any(hash => !RenderMath.Hash(hash))))
            throw new RenderContractException("MATERIAL_PACKAGE_CONTRACT");
        if(m.MaskedShadowVersion is not(0 or 1)||m.TextureSamplingVersion is not(0 or 2)||m.BaseSchema is not(1 or 2 or 3 or 4)||m.CompilerSha256!=PostShaderPackage.CompilerBinarySha256||m.BindingAbi is not(MaterialShaderAuthoring.DeviceBindingAbi or MaterialShaderAuthoring.BindingAbi or MaterialShaderAuthoring.StraightAlphaSurfaceBindingAbi or MaterialShaderAuthoring.SurfaceBindingAbi or MaterialShaderAuthoring.BoundSurfaceBindingAbi or MaterialShaderAuthoring.ResourceSurfaceBindingAbi or MaterialShaderAuthoring.ShadowSurfaceBindingAbi or MaterialShaderAuthoring.CascadeShadowSurfaceBindingAbi or MaterialShaderAuthoring.FieldSurfaceBindingAbi or MaterialShaderAuthoring.MaskedSurfaceBindingAbi or MaterialShaderAuthoring.PremultipliedSurfaceBindingAbi or MaterialShaderAuthoring.PremultipliedTemporalBindingAbi)||m.Products is null||m.Products.Length!=(screenData?5:4)+m.MaskedShadowVersion+facingProducts+sceneLightProducts+depthProducts||!screenData&&m.SurfaceSourceSha256 is not null||screenData&&!RenderMath.Hash(m.SurfaceSourceSha256??""))throw new RenderContractException("MATERIAL_PACKAGE_CONTRACT");
        if(!RenderMath.Hash(m.FragmentIrSha256)||!RenderMath.Hash(m.VertexIrSha256)||!RenderMath.Hash(m.SourceSha256)||!RenderMath.Hash(m.CacheKey)||m.Products.Any(p=>p is null||!RenderMath.Hash(p.BinarySha256)||!RenderMath.Hash(p.ReflectionSha256)))throw new RenderContractException("MATERIAL_PACKAGE_HASH");
        int irLimit = m.ExtendedBudget ? ShaderProductLimits.MaximumIrBytes : ShaderProgram.LegacyInputBytes;
        byte[] fragmentBytes=ReadOwned(Path.Combine(folder,"fragment.ir.json"),irLimit),vertexBytes=ReadOwned(Path.Combine(folder,"vertex.ir.json"),irLimit);
        if(HashOwned("fragment.ir.json",fragmentBytes)!=m.FragmentIrSha256||HashOwned("vertex.ir.json",vertexBytes)!=m.VertexIrSha256)throw new RenderContractException("MATERIAL_PACKAGE_HASH");
        var fragment=diagnosticFragment??ReadIr(fragmentBytes);
        var vertex=diagnosticVertex??ReadIr(vertexBytes);
        productLimit=ShaderProductLimits.For(fragment,vertex);ShaderProductLimits.Check(fragmentBytes.Length,fragment);ShaderProductLimits.Check(vertexBytes.Length,vertex);
        int fileLimit = ShaderProductLimits.LegacyMaterialFileBytes;
        if (m.LargeProductFiles)
        {
            if (productLimit <= fileLimit) throw new RenderContractException("MATERIAL_PACKAGE_CONTRACT");
            fileLimit = productLimit;
        }
        byte[] source=ReadOwned(Path.Combine(folder,"material.slang"),fileLimit),fixedSource=ReadOwned(Path.Combine(folder,"fixed-forward.slang")),hdrSource=ReadOwned(Path.Combine(folder,"fixed-hdr.slang"));
        if(HashOwned("fixed-forward.slang",fixedSource)!=ForwardReloadPayload.OriginalSourceSha256||
            !KnownHdrHash(HashOwned("fixed-hdr.slang",hdrSource))||HashOwned("material.slang",source)!=m.SourceSha256||ComputeKey(m)!=m.CacheKey)
            throw new RenderContractException("MATERIAL_PACKAGE_HASH");

        if(m.MaskedShadowVersion==1&&!MaterialShaderAuthoring.CastsMaskedShadow(fragment))throw new RenderContractException("MATERIAL_PACKAGE_CONTRACT");
        if (!Enum.IsDefined(m.ShadowDepth) || m.ShadowDepth != ShadowDepthMode.Legacy &&
            (m.MaskedShadowVersion != 1 || m.TextureSamplingVersion != IndependentTextureSampling.Version))
            throw new RenderContractException("MATERIAL_PACKAGE_CONTRACT");
        if((MaterialShaderAuthoring.IsGlslDiscard(fragment)||MaterialShaderAuthoring.IsAlphaToCoverage(fragment)||MaterialShaderAuthoring.IsThreeAlphaTest(fragment))&&m.MaskedShadowVersion!=1)throw new RenderContractException("MATERIAL_PACKAGE_CONTRACT");
        if(m.SchemaVersion!=SchemaFor(fragment,vertex,m.BaseSchema is 2 or 4)||m.BindingAbi!=MaterialShaderAuthoring.AbiFor(fragment,vertex))throw new RenderContractException("MATERIAL_PACKAGE_CONTRACT");
        var rasterNames = RasterNames(fragment);
        if (rasterNames is null ? m.RasterOutputNames is not null :
            m.RasterOutputNames is null || !rasterNames.SequenceEqual(m.RasterOutputNames, StringComparer.Ordinal))
            throw new RenderContractException("MATERIAL_PACKAGE_RASTER_OUTPUTS");
        if(fragment.IrSha256!=m.FragmentIrSha256||vertex.IrSha256!=m.VertexIrSha256||verifiedRectAreaLights is null &&
            !MatchesMaterialSource(m, fragment, vertex, Encoding.UTF8.GetString(fixedSource), Encoding.UTF8.GetString(hdrSource),
                Encoding.UTF8.GetString(source)))
            throw new RenderContractException("MATERIAL_PACKAGE_SOURCE");
        if(m.BaseSchema is 2 or 4)
        {
            byte[] surface=ReadOwned(Path.Combine(folder,"surface.slang"),fileLimit);
            if(HashOwned("surface.slang",surface)!=m.SurfaceSourceSha256||verifiedRectAreaLights is null && Encoding.UTF8.GetString(surface)!=MaterialSource(m,MaterialShaderAuthoring.WrapScreenData(fragment,vertex,Encoding.UTF8.GetString(fixedSource),Encoding.UTF8.GetString(hdrSource))))throw new RenderContractException("MATERIAL_PACKAGE_SOURCE");
        }
        var assets=new Dictionary<string,SpirvAsset>(StringComparer.Ordinal);string reflection="";
        var expected=new[]{("vertex","vertexMain","vertex",0u),("fragment","fragmentMain","fragment",4u),("shadow",m.MaskedShadowVersion==1?"maskedShadowMain":"shadowMain","vertex",0u),("hdr","fragmentHdrMain","fragment",4u)};
        if(m.BaseSchema is 2 or 4)expected=[..expected,("surface","fragmentSurfaceMain","fragment",4u)];
        if(m.MaskedShadowVersion==1)expected=[..expected,("shadow-fragment","maskedShadowFragmentMain","fragment",4u)];
        if (m.FacingSourceSha256 is { } facingHash)
        {
            if (!MaterialShaderAuthoring.IsGlslLit(fragment)) throw new RenderContractException("MATERIAL_PACKAGE_CONTRACT");
            var facingSource = ReadOwned(Path.Combine(folder, "facing.slang"), productLimit);
            if (HashOwned("facing.slang", facingSource) != facingHash ||
                verifiedRectAreaLights is null && Encoding.UTF8.GetString(facingSource) != FacingSource(fragment, vertex, Encoding.UTF8.GetString(fixedSource), Encoding.UTF8.GetString(hdrSource)))
                throw new RenderContractException("MATERIAL_PACKAGE_SOURCE");
            expected = [.. expected, ("fragment-facing", "fragmentMain", "fragment", 4u),
                ("hdr-facing", "fragmentHdrMain", "fragment", 4u)];
        }
        bool hasRectArea = verifiedRectAreaLights ?? false, hasShadowGather = false, hasShadowCompare = false;
        if (m.SceneLightSourceSha256 is { } sceneLighting)
        {
            if (!MaterialShaderAuthoring.IsGlslLit(fragment)) throw new RenderContractException("MATERIAL_PACKAGE_CONTRACT");
            for (int i = 0; i < sceneLighting.Length; i++)
            {
                bool facing = (i & 1) != 0, shadows = i >= 2;
                string name = SceneLightProductName(facing, shadows);
                var lightSource = ReadOwned(Path.Combine(folder, name + ".slang"), productLimit);
                if (HashOwned(name + ".slang", lightSource) != sceneLighting[i])
                    throw new RenderContractException("MATERIAL_PACKAGE_SOURCE");
                expected = [.. expected, (name, "fragmentHdrMain", "fragment", 4u)];
                if (verifiedRectAreaLights is not null) continue;
                string actual = Encoding.UTF8.GetString(lightSource);
                string forward = Encoding.UTF8.GetString(fixedSource), hdr = Encoding.UTF8.GetString(hdrSource);
                if (i == 0) hasRectArea = actual == SceneLightSource(fragment, vertex, forward, hdr, facing, shadows);
                // Local-shadow products cooked before Gather keep their exact source and their per-texel Loads.
                if (i == 2)
                {
                    hasShadowCompare = hasRectArea && actual == SceneLightSource(fragment, vertex, forward, hdr, facing, shadows,
                        receiver: m.ColorShadowReceiver);
                    hasShadowGather = hasShadowCompare || hasRectArea && actual == SceneLightSource(fragment, vertex, forward, hdr, facing, shadows, true, true, false);
                }
                if (actual != SceneLightSource(fragment, vertex, forward, hdr, facing, shadows, hasRectArea, hasShadowGather, hasShadowCompare,
                        m.ColorShadowReceiver) ||
                    shadows && m.ColorShadowReceiver == ColorShadowReceiver.SelectedCascade && !hasShadowCompare)
                    throw new RenderContractException("MATERIAL_PACKAGE_SOURCE");
            }
        }
        if (m.ColorDepthSourceSha256 is { } depthHash)
        {
            if (!MaterialShaderAuthoring.CanCookColorDepthCoverage(fragment)) throw new RenderContractException("MATERIAL_PACKAGE_CONTRACT");
            byte[] depthSource = ReadOwned(Path.Combine(folder, "color-depth.slang"), productLimit);
            if (HashOwned("color-depth.slang", depthSource) != depthHash ||
                verifiedRectAreaLights is null && Encoding.UTF8.GetString(depthSource) != MaterialShaderAuthoring.WrapColorDepthCoverage(
                    EagerCoverageSource(fragment, vertex, Encoding.UTF8.GetString(fixedSource), Encoding.UTF8.GetString(hdrSource),
                        m.ShadowDepth, Encoding.UTF8.GetString(source)), fragment.ThreeShadowCoverage ?? fragment))
                throw new RenderContractException("MATERIAL_PACKAGE_SOURCE");
            expected = [.. expected, ("color-depth", "colorDepthCoverageMain", "fragment", 4u)];
        }
        for(int i=0;i<expected.Length;i++)
        {
            var (name,entry,stage,execution)=expected[i];var product=m.Products[i];
            if(product is null||product.Name!=name||product.Entry!=entry||product.Stage!=stage)throw new RenderContractException("MATERIAL_PACKAGE_CONTRACT");
            string binaryName = name + ".spv", layoutName = name + ".reflection.json";
            byte[] binary=ReadOwned(Path.Combine(folder,binaryName),fileLimit),layout=ReadOwned(Path.Combine(folder,layoutName),fileLimit);
            if(HashOwned(binaryName,binary)!=product.BinarySha256||HashOwned(layoutName,layout)!=product.ReflectionSha256)throw new RenderContractException("MATERIAL_PACKAGE_HASH");
            string layoutText=Encoding.UTF8.GetString(layout);
            bool localShadows = name.EndsWith("-local-shadows", StringComparison.Ordinal);
            if (verifiedRectAreaLights is null)
                MaterialShaderAuthoring.ValidateReflection(localShadows || name.EndsWith("-scene-lights", StringComparison.Ordinal)
                    ? RemoveSceneLightBinding(layoutText, localShadows) : layoutText,
                    name is "shadow" or "shadow-fragment" or "color-depth" ? fragment.ThreeShadowCoverage ?? fragment : fragment, vertex,
                    m.ShadowDepth == ShadowDepthMode.CoverageProjectedMip && name == "shadow-fragment",
                    threeColorVertex: name == "vertex" && MaterialShaderAuthoring.LinksThreeColorVertex(fragment, vertex));
            using var doc=JsonDocument.Parse(layout);var entries=doc.RootElement.GetProperty("entryPoints");
            if(entries.GetArrayLength()!=1||entries[0].GetProperty("name").GetString()!=entry||entries[0].GetProperty("stage").GetString()!=stage)throw new RenderContractException("MATERIAL_PACKAGE_ENTRY");
            var asset = SpirvAsset.Decode(binary,execution,path,productLimit,
                checkedHashes is not null ? product.BinarySha256 : null);
            if (rasterNames is not null && stage == "fragment" && name is not ("shadow-fragment" or "color-depth"))
            {
                var locations = asset.RasterLocations(inputs: false);
                int builtinCount = name == "surface" ? 3 : 2;
                if (locations.Count != builtinCount + rasterNames.Length - 1 ||
                    Enumerable.Range(0, builtinCount).Any(location => !locations.Contains((uint)location)) ||
                    Enumerable.Range(ShaderRasterOutputs.VulkanLocationBase, rasterNames.Length - 1)
                        .Any(location => !locations.Contains((uint)location)))
                    throw new RenderContractException("MATERIAL_PACKAGE_RASTER_LOCATIONS",
                        $"'{name}' must preserve the declared Vulkan raster output locations.");
            }
            assets.Add(name,asset);if(name=="fragment")reflection=layoutText;
        }
        if (m.ShadowDepth != ShadowDepthMode.Legacy &&
            !assets["shadow"].RasterLocations(inputs: false).SetEquals(assets["shadow-fragment"].RasterLocations(inputs: true)))
            throw new RenderContractException("MATERIAL_SHADOW_VERTEX_INTERFACE");
        if (MaterialShaderAuthoring.LinksThreeColorVertex(fragment, vertex) &&
            !assets["vertex"].RasterLocations(inputs: false).SetEquals(expected
                .Where(product => product.Item3 == "fragment" && product.Item1 != "shadow-fragment")
                .SelectMany(product => assets[product.Item1].RasterLocations(inputs: true))))
            throw new RenderContractException("MATERIAL_THREE_VERTEX_INTERFACE");
        return new(path,m,fragment,vertex,assets,reflection,owned) { HasRectAreaLights = hasRectArea };

        ShaderProgram ReadIr(byte[] bytes) => checkedHashes is null
            ? ShaderProgram.ParseJson(Encoding.UTF8.GetString(bytes))
            : ShaderJson.ReadPreviouslyValidated(Encoding.UTF8.GetString(bytes));
    }
    private static byte[] Read(string path,int maximum=1048576)=>ShaderProductLimits.Read(path,maximum);
    private static bool MatchesMaterialSource(MaterialShaderManifest manifest, ShaderProgram fragment, ShaderProgram vertex,
        string forward, string hdr, string actual)
    {
        string raw = MaterialShaderAuthoring.Wrap(fragment, vertex, forward, hdr);
        bool masked = manifest.MaskedShadowVersion == 1;
        if (MaterialShaderAuthoring.UsesThreeRasterFrame(fragment, vertex))
            return actual == CookedMaterialSource(fragment, vertex, raw, masked, manifest.ShadowDepth);
        if (fragment.ThreeShadowCoverage is not null)
            return masked && actual == CookedMaterialSource(fragment, vertex, raw, masked, manifest.ShadowDepth);
        if (manifest.ShadowDepth != ShadowDepthMode.Legacy)
            return actual == CookedMaterialSource(fragment, vertex, raw, masked, manifest.ShadowDepth) ||
                ThreeVertexInputs.IsThreeProgram(fragment) &&
                actual == CookedMaterialSource(fragment, vertex, raw, masked, manifest.ShadowDepth, threeCamera: false);
        string legacy = masked ? MaterialShaderAuthoring.WrapMaskedShadow(raw, fragment, vertex, threeCamera: false) : raw;
        return actual == MaterialSource(manifest, legacy) || masked && manifest.TextureSamplingVersion == IndependentTextureSampling.Version &&
            actual == CookedMaterialSource(fragment, vertex, raw, masked);
    }

    internal static string CookedMaterialSource(ShaderProgram fragment, ShaderProgram vertex, string raw, bool masked,
        ShadowDepthMode shadowDepth = ShadowDepthMode.Legacy, bool threeCamera = true)
    {
        if (!masked) return IndependentTextureSampling.UpgradeMaterialSource(raw);
        if (fragment.ThreeShadowCoverage is not null)
            return IndependentTextureSampling.UpgradeMaterialSource(raw) + "\n// ShadowDepth " + shadowDepth + "\n";
        if (shadowDepth != ShadowDepthMode.Legacy)
            return IndependentTextureSampling.UpgradeMaterialSource(MaterialShaderAuthoring.WrapShadowDepth(raw, fragment, threeCamera))
                + "\n// ShadowDepth " + shadowDepth + "\n";
        string legacy = MaterialShaderAuthoring.WrapMaskedShadow(raw, fragment, vertex, threeCamera);
        if (MaterialShaderAuthoring.MaskedShadowAlpha(fragment) is { } alpha)
        {
            string projected = IndependentTextureSampling.UpgradeMaterialSource(
                MaterialShaderAuthoring.WrapProjectedMaskedShadow(legacy, fragment, vertex, alpha));
            if (Encoding.UTF8.GetByteCount(projected) <= ShaderProductLimits.For(fragment, vertex)) return projected;
        }
        return IndependentTextureSampling.UpgradeMaterialSource(legacy);
    }

    internal static string EagerCoverageSource(ShaderProgram fragment, ShaderProgram vertex, string forward, string hdr,
        ShadowDepthMode shadowDepth, string materialSource) =>
        fragment.ThreeShadowCoverage is { } coverage
            ? CookedMaterialSource(coverage, vertex, MaterialShaderAuthoring.Wrap(coverage, vertex, forward, hdr), true, shadowDepth)
            : materialSource;
    private static string MaterialSource(MaterialShaderManifest m,string source)=>m.TextureSamplingVersion==2?IndependentTextureSampling.UpgradeMaterialSource(source):source;
    internal static string FacingSource(ShaderProgram fragment, ShaderProgram vertex, string forward, string hdr)
        => IndependentTextureSampling.UpgradeMaterialSource(MaterialShaderAuthoring.WrapFacingSurface(fragment, vertex, forward, hdr));
    internal static string SceneLightSource(ShaderProgram fragment, ShaderProgram vertex, string forward, string hdr,
        bool facing, bool localShadows = false, bool rectArea = true, bool shadowGather = true, bool shadowCompare = true,
        ColorShadowReceiver receiver = ColorShadowReceiver.Legacy)
        => IndependentTextureSampling.UpgradeMaterialSource(MaterialShaderAuthoring.WrapLitSceneLights(fragment, vertex, forward,
            hdr, facing, localShadows, rectArea, shadowGather, shadowCompare, receiver));

    private static string RemoveSceneLightBinding(string json, bool localShadows)
    {
        using var parsed = JsonDocument.Parse(json);
        using var stream = new MemoryStream();
        uint found = 0;
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("parameters");
            foreach (var parameter in parsed.RootElement.GetProperty("parameters").EnumerateArray())
            {
                string? name = parameter.GetProperty("name").GetString();
                int index = name switch { "forwardLightData" => 0, "forwardLightDfg" => 1, "forwardShadowDepth" when localShadows => 2,
                    "forwardShadowData" when localShadows => 3, "forwardShadowGatherSampler" when localShadows => 4, "forwardShadowCompareSampler" when localShadows => 5, _ => -1 };
                if (index < 0)
                {
                    parameter.WriteTo(writer);
                    continue;
                }
                var binding = parameter.GetProperty("binding");
                var type = parameter.GetProperty("type");
                var element = index >= 4 ? default : type.GetProperty("resultType");
                uint bit = 1u << index;
                bool validType = index switch
                {
                    0 or 3 => type.GetProperty("baseShape").GetString() == "structuredBuffer" &&
                        element.GetProperty("elementCount").GetInt32() == 4 && element.GetProperty("elementType").GetProperty("scalarType").GetString() == "float32",
                    1 => type.GetProperty("baseShape").GetString() == "structuredBuffer" && element.GetProperty("scalarType").GetString() == "uint32",
                    4 or 5 => type.GetProperty("kind").GetString() == "samplerState",
                    _ => type.GetProperty("baseShape").GetString() == "texture2D" && type.GetProperty("array").GetBoolean() &&
                        element.GetProperty("scalarType").GetString() == "float32"
                };
                if ((found & bit) != 0 || binding.GetProperty("space").GetInt32() != (index < 2 ? 4 : 5) ||
                    binding.GetProperty("index").GetInt32() != (index >= 4 ? index - 2 : index & 1) || !validType)
                    throw new RenderContractException("FORWARD_LIGHT_REFLECTION");
                found |= bit;
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        // The Gather (bit 4) and comparison (bit 5) samplers are absent from scene-light products cooked before they existed.
        if ((found & 15u) != (localShadows ? 15u : 3u)) throw new RenderContractException("FORWARD_LIGHT_REFLECTION");
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    public static string ComputeKey(MaterialShaderManifest m)=>PostShaderPackage.Hash(Encoding.UTF8.GetBytes(string.Join('\n',m.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),m.CompilerSha256,m.BindingAbi,m.FragmentIrSha256,m.VertexIrSha256,m.SourceSha256,string.Join('\n',m.Products.Select(p=>p.Name+":"+p.Entry+":"+p.Stage+":"+p.BinarySha256+":"+p.ReflectionSha256)))+(m.BaseSchema is 2 or 4?"\n"+m.SurfaceSourceSha256:"")+(m.MaskedShadowVersion==0?"":"\nmasked-shadow-v1")+(m.TextureSamplingVersion==0?"":"\ntexture-sampling-v"+m.TextureSamplingVersion.ToString(System.Globalization.CultureInfo.InvariantCulture))+(m.FacingSourceSha256 is null?"":"\n"+m.FacingSourceSha256)+(m.SceneLightSourceSha256 is null?"":"\n"+string.Join('\n',m.SceneLightSourceSha256)) + (m.ColorShadowReceiver == ColorShadowReceiver.Legacy ? "" : "\ncolor-shadow-receiver=selected-cascade") + (m.ColorDepthSourceSha256 is null ? "" : "\ncolor-depth=" + m.ColorDepthSourceSha256) + (m.LargeProductFiles ? "\nlarge-product-files" : "")));
}

[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(MaterialShaderManifest))]
public partial class MaterialPackageJson:JsonSerializerContext;
