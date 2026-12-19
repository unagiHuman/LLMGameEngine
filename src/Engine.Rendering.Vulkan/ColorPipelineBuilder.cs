using Engine.Rendering;
using System.Numerics;

namespace Engine.Rendering.Vulkan;

/// <summary>An opaque producer handle; color space and builder ownership are checked before creating native resources.</summary>
public sealed class RenderColor
{
    internal ColorPipelineBuilder Owner { get; }
    public string ResourceId { get; }
    public ShaderSemantic ColorSpace { get; }
    public ColorOutputEncoding OutputEncoding { get; }
    internal RenderColor(ColorPipelineBuilder owner, string id, ShaderSemantic space,ColorOutputEncoding encoding=ColorOutputEncoding.SceneLinear) { Owner = owner; ResourceId = id; ColorSpace = space; OutputEncoding=encoding; }
}
/// <summary>Previous completed render frame, separate from the authoritative simulation snapshot.</summary>
public sealed class RenderHistory
{
    internal ColorPipelineBuilder Owner { get; }
    internal string Id { get; }
    public string ResourceId => "user-history-read-"+Id;
    public ShaderSemantic ColorSpace { get; }
    public Vector4 InitialColor { get; }
    public RenderBufferExtent Extent { get; }
    public RenderBufferFormat Format { get; internal set; } = RenderBufferFormat.Rgba32Float;
    /// <summary>Declare a numerical previous-frame sampler. History exposes only level zero.</summary>
    public ShaderSampled2D Sampler(ShaderGraphBuilder graph, string name)
    {
        if (ColorSpace != ShaderSemantic.None) throw new RenderContractException("COLOR_HISTORY_SPACE");
        return graph.StorageBuffer(name, NumericTextureStorage.Layout(Format));
    }
    public RenderHistoryResetScope ResetScope { get; internal set; }
    public RenderHistoryAppearanceScope AppearanceScope { get; internal set; }
    internal bool PreserveTaaOnValueChange { get; set; }
    internal RenderHistory(ColorPipelineBuilder owner,string id,ShaderSemantic space,Vector4 initial,RenderBufferExtent extent)
    { Owner=owner;Id=id;ColorSpace=space;InitialColor=initial;Extent=extent; }
}
public sealed record ColorHistoryInspection(string Id,string Resource,string Source,ShaderSemantic Space,Vector4 Initial)
{[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]public RenderBufferExtent Extent {get;init;}
[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]public RenderHistoryResetScope ResetScope {get;init;}
[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]public RenderHistoryAppearanceScope AppearanceScope {get;init;}}
/// <summary>All authored scopes retain values across appearance edits. View participates in camera-only resets.
/// PreserveAppearance remains readable for existing plans. Run, owner, render identity and simulation discontinuities reset every scope.</summary>
public enum RenderHistoryResetScope { Shared=0, View=1, PreserveAppearance=2 }
public sealed record RenderComputeOutputInspection(string Name,string Resource);
internal sealed record ComputePairBindingDefinition(string FirstName,string SecondName,string SecondResource)
{
    internal RenderComputeOutputInspection[] Extras { get; init; } = [];
    internal RenderComputeOutputInspection[] Ordered(string firstResource) => [new(FirstName, firstResource), new(SecondName, SecondResource), ..Extras];
    internal IEnumerable<string> OtherResources() => Extras.Select(extra => extra.Resource).Prepend(SecondResource);
}
internal sealed record ColorHistoryDefinition(string Id,string Resource,string NextResource,string Source,ShaderSemantic Space,Vector4 Initial)
{public RenderBufferExtent Extent {get;init;}=RenderBufferExtent.Render;public RenderHistoryResetScope ResetScope {get;init;}public RenderHistoryAppearanceScope AppearanceScope {get;init;}public RenderBufferFormat Format {get;init;}=RenderBufferFormat.Rgba32Float;internal bool PreserveTaaOnValueChange {get;init;}}
public sealed record ColorPassInspection(string Id, string Kind, string Input, string? AuxiliaryInput, string Output,
    ShaderSemantic OutputSpace, string? ShaderCacheKey, bool ReadsDepth, Dictionary<string, float[]> Uniforms)
{ public ColorSampleInspection[] Samples { get; init; } = []; public uint[]? PremultipliedObjectIds {get;init;} public string[] ViewInputs {get;init;}=[]; public bool ReadsSurface {get;init;} public string[] ViewOperations {get;init;}=[]; public int ViewUniformFloats {get;init;} [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]public bool ReadsMotion {get;init;} [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]public RenderComputeUpdateMode UpdateMode {get;init;} [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public RenderComputeOutputInspection[]? ComputeOutputs {get;init;} [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public string[]? HistoryClockUniforms {get;init;} [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public string[]? NumericHistoryInputUniforms {get;init;} }
public sealed record ColorSampleInspection(string Name, string Kind, string Resource, ShaderSemantic Semantic, string? ContentSha256, TextureFilter Filter, TextureAddress Address);
/// <summary>Immutable sampled resource binding. Color handles must belong to the composing builder.</summary>
public sealed class ColorSampleBinding
{
    internal bool IsNarrowFloat => BufferProducer?.Format is RenderBufferFormat.R32Float or RenderBufferFormat.Rg32Float;
    internal void RequireNumericLayout(ShaderResourceBinding resource)
    {
        var expected = BufferProducer?.NumericLayout ?? NumericTextureStorage.Layout(HistoryHandle?.Format ?? RenderBufferFormat.Rgba32Float);
        if (resource.NumericTexture != expected)
            throw new RenderContractException("SHADER_NUMERIC_TEXTURE_BINDING",
                $"Sampler '{resource.Name}' must match the bound resource format and mip filter. Use the resource's Sampler declaration.");
    }
    internal RenderDirectionalShadow? ShadowProducer {get;private init;}
    internal string? ForwardShadowLightId { get; private init; }

    /// <summary>Read the named Forward directional light's actual depth maps in a post pass.
    /// Declare the matching resource with ShaderGraphBuilder.ShadowCascades2D for either a single map or cascades.</summary>
    public static ColorSampleBinding ForwardDirectionalShadow(string lightId, RenderShadowFilter filter = RenderShadowFilter.Interpolated)
    {
        RenderLight.ValidateId(lightId);
        string kind = filter switch
        {
            RenderShadowFilter.Nearest => RenderShadowSampling.CascadeKind,
            RenderShadowFilter.Interpolated => RenderShadowSampling.InterpolatedCascadeKind,
            _ => throw new RenderContractException("RENDER_SHADOW_FILTER")
        };
        return new(kind, null, null, null, TextureFilter.Nearest, TextureAddress.Clamp) { ForwardShadowLightId = lightId };
    }
    internal string? ContentSha256=>ForwardShadowLightId is { } id ? ShaderTypes.Hash("forward-shadow:" + id) : ShadowProducer?.ContentSha256??Asset?.ContentSha256??CubeAsset?.ContentSha256;
    public static ColorSampleBinding Shadow(RenderDirectionalShadow shadow)
    {ArgumentNullException.ThrowIfNull(shadow);RenderDirectionalShadow.RejectForwardDrawOptions(shadow,"a post or material shadow sample");return new(RenderShadowSampling.KindFor(shadow),null,null,null,TextureFilter.Nearest,TextureAddress.Clamp){ShadowProducer=shadow};}
    internal RenderImage? ImageProducer {get;private init;}
    internal RenderStorageBuffer? BufferProducer { get; private init; }
    internal RenderDepth? DepthProducer { get; private init; }
    internal RenderNormal? NormalProducer { get; private init; }
    internal RenderRoughness? RoughnessProducer { get; private init; }
    internal RenderMotion? MotionProducer { get; private init; }
    internal RenderIdentity? IdentityProducer { get; private init; }
    internal RenderColor? Producer { get; }
    internal RenderHistory? HistoryHandle { get; }
    internal Texture2DAsset? Asset { get; }
    internal TextureCubeAsset? CubeAsset {get;private init;}
    internal string? SourcePath { get; }
    internal string Kind { get; }
    public TextureFilter Filter { get; }
    public TextureAddress Address { get; }
    private ColorSampleBinding(string kind, RenderColor? producer, Texture2DAsset? asset, string? path, TextureFilter filter, TextureAddress address,RenderHistory? history=null)
    { Kind=kind; Producer=producer; Asset=asset; SourcePath=path; Filter=filter; Address=address;HistoryHandle=history; }
    public static ColorSampleBinding Texture(Texture2DAsset asset)
    { ArgumentNullException.ThrowIfNull(asset); return MaterialImage(asset); }
    /// <summary>Declare the image slot read by a scene's <see cref="RenderViewPostInput"/>.</summary>
    public static ColorSampleBinding RenderViewInput(RenderViewPlane plane = RenderViewPlane.Color)
        => Texture(RenderViews.SamplerLayout(plane));
    public static ColorSampleBinding RenderViewInput(RenderViewPlane plane, TextureFilter filter)
        => Texture(RenderViews.SamplerLayout(plane, filter));
    internal static ColorSampleBinding MaterialImage(Texture2DAsset asset)
        => new("texture2D", null, asset, null, asset.Sampler.MinFilter,
            asset.Sampler.WrapU == TextureWrap.Repeat ? TextureAddress.Repeat : TextureAddress.Clamp);

    internal void RequirePostImageSampler(string name, bool nativeImage)
    {
        if (nativeImage && Asset is not { IsBlockCompressed: false })
            throw new RenderContractException("COLOR_POST_TEXTURE2D_ASSET_REQUIRED", $"'{name}' requires an owned RGBA8 Texture2DAsset.");
        if (!nativeImage && Asset is { HasLegacySampler: false })
            throw new RenderContractException("COLOR_POST_TEXTURE2D_SAMPLER_REQUIRED", $"Declare '{name}' with ShaderGraphBuilder.PostTexture2D to use its TextureSampler.");
    }
    public static ColorSampleBinding Cube(TextureCubeAsset asset)
    {ArgumentNullException.ThrowIfNull(asset);return new("textureCube",null,null,null,TextureFilter.Linear,TextureAddress.Clamp){CubeAsset=asset};}
    public static ColorSampleBinding CubeFile(string path)
    {path=Path.GetFullPath(path);var file=new FileInfo(path);if(!file.Exists||file.Length is <=0 or >CubePayload.MaximumBytes)throw new RenderContractException("COLOR_SAMPLE_CUBE_SIZE");var bytes=File.ReadAllBytes(path);if(bytes.Length>CubePayload.MaximumBytes)throw new RenderContractException("COLOR_SAMPLE_CUBE_SIZE");return new("textureCube",null,null,path,TextureFilter.Linear,TextureAddress.Clamp){CubeAsset=CubePayload.Decode(bytes)};}
    public static ColorSampleBinding Image(RenderImage image,TextureFilter filter=TextureFilter.Nearest,TextureAddress address=TextureAddress.Clamp)
    {ArgumentNullException.ThrowIfNull(image);if(!Enum.IsDefined(filter)||!Enum.IsDefined(address))throw new RenderContractException("COLOR_SAMPLE_SAMPLER");if((image.DeferredAttachment is not null||image.ForwardTemporalAttachment is not null)&&(filter!=TextureFilter.Nearest||address!=TextureAddress.Clamp))throw new RenderContractException("DEFERRED_ATTACHMENT_SAMPLER");return new("texture2D",null,null,null,filter,address){ImageProducer=image};}
    public static ColorSampleBinding TextureFile(string path)
    { path=Path.GetFullPath(path); var file=new FileInfo(path); if(!file.Exists||file.Length is <=0 or >5000000)throw new RenderContractException("COLOR_SAMPLE_TEXTURE_SIZE"); var bytes=File.ReadAllBytes(path); if(bytes.Length>5000000)throw new RenderContractException("COLOR_SAMPLE_TEXTURE_SIZE"); var asset=ForwardTexturePayload.Decode(bytes); return new("texture2D",null,asset,path,asset.Filter,asset.Address); }
    public static ColorSampleBinding Color(RenderColor producer, TextureFilter filter=TextureFilter.Linear, TextureAddress address=TextureAddress.Clamp)
    { ArgumentNullException.ThrowIfNull(producer); if(producer.OutputEncoding==ColorOutputEncoding.DisplaySrgb)throw ColorOutputContract.DisplayMustBeFinal(); if(!Enum.IsDefined(filter)||!Enum.IsDefined(address))throw new RenderContractException("COLOR_SAMPLE_SAMPLER"); return new("colorBuffer",producer,null,null,filter,address); }
    public static ColorSampleBinding Depth()=>new("depth2D",null,null,null,TextureFilter.Nearest,TextureAddress.Clamp);
    public static ColorSampleBinding Buffer(RenderStorageBuffer producer,TextureFilter filter=TextureFilter.Linear,TextureAddress address=TextureAddress.Clamp)
    { ArgumentNullException.ThrowIfNull(producer);if(!Enum.IsDefined(filter)||!Enum.IsDefined(address))throw new RenderContractException("COLOR_SAMPLE_SAMPLER");producer.DataTexture?.RequireSampler(filter,address);return new("storageBuffer",null,null,null,filter,address){BufferProducer=producer}; }
    /// <summary>Sample a CPU data texture with its declared filter and address.</summary>
    public static ColorSampleBinding DataTexture(RenderStorageBuffer texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        var data=texture.DataTexture??throw new RenderContractException("DATA_TEXTURE_DECLARATION_REQUIRED");
        return Buffer(texture,data.Filter,data.Address);
    }
    public static ColorSampleBinding Depth(RenderDepth producer)
    { ArgumentNullException.ThrowIfNull(producer);return new("depth2D",null,null,null,TextureFilter.Nearest,TextureAddress.Clamp){DepthProducer=producer}; }
    public static ColorSampleBinding Identity(RenderIdentity producer)
    { ArgumentNullException.ThrowIfNull(producer);return new(RenderIdentitySampling.Kind,null,null,null,TextureFilter.Nearest,TextureAddress.Clamp){IdentityProducer=producer}; }
    public static ColorSampleBinding Normal(RenderNormal producer,TextureFilter filter=TextureFilter.Nearest,TextureAddress address=TextureAddress.Clamp)
    { ArgumentNullException.ThrowIfNull(producer);SurfaceSampler(filter,address);return new(RenderSurfaceSampling.NormalKind,null,null,null,filter,address){NormalProducer=producer}; }
    public static ColorSampleBinding Roughness(RenderRoughness producer,TextureFilter filter=TextureFilter.Nearest,TextureAddress address=TextureAddress.Clamp)
    { ArgumentNullException.ThrowIfNull(producer);SurfaceSampler(filter,address);return new(RenderSurfaceSampling.RoughnessKind,null,null,null,filter,address){RoughnessProducer=producer}; }
    public static ColorSampleBinding NormalBuffer(RenderNormal producer)
    {ArgumentNullException.ThrowIfNull(producer);return new(RenderSurfaceSampling.NormalBufferKind,null,null,null,TextureFilter.Nearest,TextureAddress.Clamp){NormalProducer=producer};}
    public static ColorSampleBinding RoughnessBuffer(RenderRoughness producer)
    {ArgumentNullException.ThrowIfNull(producer);return new(RenderSurfaceSampling.RoughnessBufferKind,null,null,null,TextureFilter.Nearest,TextureAddress.Clamp){RoughnessProducer=producer};}
    public static ColorSampleBinding Motion(RenderMotion producer)
    {ArgumentNullException.ThrowIfNull(producer);return new(RenderMotionSampling.Kind,null,null,null,TextureFilter.Nearest,TextureAddress.Clamp){MotionProducer=producer};}
    private static void SurfaceSampler(TextureFilter filter,TextureAddress address)
    {if(filter!=TextureFilter.Nearest||address!=TextureAddress.Clamp)throw new RenderContractException("COLOR_SURFACE_SAMPLER");}
    public static ColorSampleBinding History(RenderHistory history,TextureFilter filter=TextureFilter.Linear,TextureAddress address=TextureAddress.Clamp)
    { ArgumentNullException.ThrowIfNull(history);if(history.ColorSpace==ShaderSemantic.None)throw new RenderContractException("COLOR_HISTORY_SPACE");if(!Enum.IsDefined(filter)||!Enum.IsDefined(address))throw new RenderContractException("COLOR_SAMPLE_SAMPLER");return new("colorBuffer",null,null,null,filter,address,history); }
    public static ColorSampleBinding NumericHistory(RenderHistory history,TextureFilter filter=TextureFilter.Nearest,TextureAddress address=TextureAddress.Clamp)
    { ArgumentNullException.ThrowIfNull(history);if(history.ColorSpace!=ShaderSemantic.None)throw new RenderContractException("COLOR_HISTORY_SPACE");if(!Enum.IsDefined(filter)||!Enum.IsDefined(address))throw new RenderContractException("COLOR_SAMPLE_SAMPLER");return new("storageBuffer",null,null,null,filter,address,history); }
    // Every input of the name is fixed once construction (including init) completes. Descriptor
    // writes read it every frame, so the concatenated names are built once.
    private string? _resource;
    internal string Resource=>_resource??=ResourceName();
    private string ResourceName()=>ForwardShadowLightId is not null ? ForwardRenderer.LocalShadowResource : Kind switch { "depth2D"=>DepthProducer?.ResourceId??"depth", RenderIdentitySampling.Kind=>IdentityProducer!.DepthResourceId, RenderShadowSampling.Kind or RenderShadowSampling.CascadeKind or RenderShadowSampling.InterpolatedKind or RenderShadowSampling.InterpolatedCascadeKind=>"directional-shadow-"+ShadowProducer!.Id,"textureCube"=>"sample-cube-"+CubeAsset!.ContentSha256,"texture2D"=>ImageProducer?.ResourceId??"sample-texture-"+Asset!.ContentSha256,"colorBuffer"=>HistoryHandle?.ResourceId??Producer!.ResourceId,"storageBuffer"=>HistoryHandle?.ResourceId??BufferProducer!.ResourceId,RenderMotionSampling.Kind=>RenderMotionSampling.ResourceId,RenderSurfaceSampling.NormalKind or RenderSurfaceSampling.RoughnessKind=>RenderSurfaceSampling.ResourceId,RenderSurfaceSampling.NormalBufferKind or RenderSurfaceSampling.RoughnessBufferKind=>RenderSurfaceSampling.BufferResourceId,_=>"depth" };
    internal ShaderSemantic Semantic=>Kind switch { "textureCube"=>ShaderSemantic.LinearColor,"texture2D"=>ImageProducer?.Semantic??(Asset!.ColorSpace==TextureColorSpace.Srgb?ShaderSemantic.LinearColor:ShaderSemantic.None),"colorBuffer"=>HistoryHandle?.ColorSpace??Producer!.ColorSpace,RenderSurfaceSampling.NormalKind or RenderSurfaceSampling.NormalBufferKind=>ShaderSemantic.WorldNormal,_=>ShaderSemantic.None };
}
internal sealed record ColorPassDefinition(string Id, string Kind, string Input, string? AuxiliaryInput, string Output,
    ShaderSemantic OutputSpace, PostShaderPackage? Shader, float[] UniformValues, Dictionary<string, float[]> Uniforms)
{
    internal Dictionary<string,ColorSampleBinding> Samples { get; init; } = new(StringComparer.Ordinal);
    internal RenderComputeUpdateMode UpdateMode {get;init;}
    internal ComputePairBindingDefinition? ComputePair {get;init;}
    internal RenderPremultipliedLayerDefinition? PremultipliedLayer {get;init;} internal RenderSortedAlphaLayerDefinition? SortedAlphaLayer {get;init;}
    internal string[] HistoryClockUniforms {get;init;}=[];
    internal string[] NumericHistoryInputUniforms {get;init;}=[];
    internal string[] OutputResources=>ComputePair is {} pair?[Output, ..pair.OtherResources()]:[Output];
    internal bool Writes(string resource)=>Output==resource||ComputePair?.OtherResources().Contains(resource,StringComparer.Ordinal)==true;
    internal bool ReadsDepth => SortedAlphaLayer is not null || PremultipliedLayer is not null || Shader is not null&&(RenderViewInputs.RequiresImplicitDepth(Shader.Program)||Shader.Program.Parameters.Any(p => p.Kind == "input" && p.Name == "depth")) || Samples.Values.Any(s=>s.Kind is "depth2D" or RenderMotionSampling.Kind);
    internal bool ReadsIdentity => Samples.Values.Any(s=>s.Kind==RenderIdentitySampling.Kind);
    internal bool ReadsSurface => Samples.Values.Any(s=>RenderSurfaceSampling.IsSurfaceResource(s.Kind));
    internal bool ReadsMotion
    {
        get
        {
            foreach (var sample in Samples.Values)
                if (sample.Kind == RenderMotionSampling.Kind) return true;
            return false;
        }
    }
}
/// <summary>Owned color DAG at render extent. The final encoded color feeds the existing scale/UI/GPU output.</summary>
public sealed partial class ColorPipelinePlan
{
    public const string NumericHistoryInputCapability="numeric-history-input-v1";
    public const string ScopedHistoryCapability="scoped-temporal-history-v1";
    private readonly ColorPassDefinition[] passes;
    private readonly ColorHistoryDefinition[] histories;
    private readonly RenderStorageBufferDefinition[] buffers;
    public string OutputResource { get; }
    internal bool HasDisplaySrgbOutput { get; }
    /// <summary>Author-owned logical byte cap for numerical buffers; ordinary plans keep 64 MiB.</summary>
    public long StorageBufferBudget {get;}
    public RenderResourceProfile ResourceProfile {get;}
    internal bool UsesBufferGuides=>passes.Any(p=>p.Shader is not null&&RenderSurfaceSampling.RequiresBuffer(p.Shader.Program));
    internal bool UsesForwardShadows { get; }
    internal bool UsesView { get; }
    internal bool UsesGenericShadows=>passes.Any(p=>p.Samples.Values.Any(s=>s.ShadowProducer is not null));
    internal bool UsesCubes=>passes.Any(p=>p.Samples.Values.Any(s=>s.CubeAsset is not null));
    public bool UsesComputeReuse=>passes.Any(p=>p.UpdateMode==RenderComputeUpdateMode.WhenInputsChange);
    public bool UsesComputePairOutputs=>passes.Any(p=>p.ComputePair is not null);
    public bool UsesExtentHistory=>histories.Any(h=>h.Extent!=RenderBufferExtent.Render);
    public bool UsesHistoryClocks=>passes.Any(p=>p.HistoryClockUniforms.Length>0);
    public bool UsesNumericHistoryInputs=>passes.Any(p=>p.NumericHistoryInputUniforms.Length>0);
    public bool UsesTransparentTemporalInputs=>passes.SelectMany(p=>p.Samples.Values).Any(s=>s.ImageProducer?.ForwardTemporalAttachment is not null);
    public bool UsesViewHistory=>histories.Any(h=>h.ResetScope==RenderHistoryResetScope.View);
    public bool UsesAppearancePreservedHistory=>histories.Any(h=>h.ResetScope==RenderHistoryResetScope.PreserveAppearance);
    internal bool PreservesTaaOnValueChange=>histories.Any(h=>h.PreserveTaaOnValueChange);
    public bool UsesDeferredAttachments=>passes.Any(p=>p.Samples.Values.Any(s=>s.ImageProducer?.DeferredAttachment is not null));
    private readonly RenderImageDefinition[] images;
    internal IReadOnlyList<RenderImageDefinition> Images=>images;
    internal bool HasRasterOutputs => images.Any(image => image.RasterClear.HasValue);
    internal bool HasPackedImages => images.Any(image => !image.RasterClear.HasValue);
    internal bool UsesNewResources=>images.Length!=0||ResourceProfile!=RenderResourceProfile.Standard||buffers.Any(b=>b.Lifetime!=RenderResourceLifetime.Retained)||UsesPackedBuffers||UsesBufferGuides||UsesGenericShadows||UsesCubes||UsesComputeReuse||UsesComputePairOutputs||UsesExtentHistory;
    internal bool UsesPackedBuffers=>buffers.Any(b=>b.Format!=RenderBufferFormat.Rgba32Float);
    public bool UsesNumericTextures => buffers.Any(b => b.Format == RenderBufferFormat.Rgba16Float || b.MipFilter != TextureMipFilter.None);
    public RenderImageInspection[] InspectImages()=>images.Select(i=>new RenderImageInspection(i.Id,i.Resource,i.Source,i.Extent,i.Format,i.Semantic)).ToArray();
    public RenderCompositionDeclaration? Composition {get;internal init;}
    public RenderDeferredPipelineDefinition? Deferred {get;internal init;}
    internal IReadOnlyList<ColorPassDefinition> Passes => passes;
    internal IReadOnlyList<ColorHistoryDefinition> Histories => histories;
    internal IReadOnlyList<RenderStorageBufferDefinition> Buffers => buffers;
    internal ColorPipelinePlan(IEnumerable<ColorPassDefinition> definitions, string output,IEnumerable<ColorHistoryDefinition>? histories=null,IEnumerable<RenderStorageBufferDefinition>? buffers=null,long storageBufferBudget=ColorPipelineBuilder.DefaultStorageBufferBudget,IEnumerable<RenderImageDefinition>? images=null,RenderResourceProfile resourceProfile=RenderResourceProfile.Standard,IEnumerable<RenderGeometryBufferInput>? geometryInputs=null,IEnumerable<RenderMaterialFieldInput>? materialInputs=null,RenderBudgetPolicy? budgetPolicy=null)
    { BudgetPolicy=budgetPolicy??RenderBudgetPolicy.Compatibility; ColorPipelineBuilder.ValidateStorageBudget(storageBufferBudget,resourceProfile);StorageBufferBudget=storageBufferBudget;this.images=images?.ToArray()??[];ResourceProfile=resourceProfile;passes=definitions.ToArray();OutputResource=output;this.histories=histories?.ToArray()??[];this.buffers=buffers?.ToArray()??[];this.geometryInputs=geometryInputs?.ToArray()??[];this.materialInputs=materialInputs?.ToArray()??[];UsesExpandedThreeMaterialInputs=this.materialInputs.Length>32&&ResourceProfile==RenderResourceProfile.DeviceBudget&&this.materialInputs.All(input=>input.UsesThreeBudget);HasDisplaySrgbOutput=ValidateDisplayOutput();(passes, glslPrepassIds)=OrderGlslPasses(passes);ValidateNumericHistoryInputs();geometryPrepassIds=ValidateGeometryInputs();materialPrepassIds=ValidateMaterialInputs();transparentLayerAppearancePassIds=ValidateTransparentLayerHistoryAppearance();
        UsesView = passes.Any(p => p.Shader is not null && RenderViewInputs.RequiresView(p.Shader.Program));
        UsesForwardShadows = passes.Any(pass => pass.Samples.Values.Any(sample => sample.ForwardShadowLightId is not null));
    }
    private bool ValidateDisplayOutput()
    {
        int display = Array.FindIndex(passes, p => p.Shader?.Program.ColorOutputEncoding == ColorOutputEncoding.DisplaySrgb);
        if (display < 0) return false;
        var final = passes[^1];
        bool direct = display == passes.Length - 1;
        bool filtered = display == passes.Length - 2 && final is { Kind: "fxaa", Shader: null }
            && final.Input == passes[display].Output;
        if ((!direct && !filtered) || final.Output != OutputResource
            || histories.Any(h => h.Source == passes[display].Output || h.Source == final.Output))
            throw ColorOutputContract.DisplayMustBeFinal();
        return true;
    }
    private void ValidateNumericHistoryInputs()
    {
        if(!UsesNumericHistoryInputs)return;
        if(histories.Any(h=>h.Space!=ShaderSemantic.None&&h.ResetScope!=RenderHistoryResetScope.View))throw new RenderContractException("NUMERIC_HISTORY_INPUT_COLOR_HISTORY_UNSUPPORTED");
        foreach(var pass in passes.Where(p=>p.NumericHistoryInputUniforms.Length>0))
        {
            if(pass.Kind!="compute"||pass.OutputSpace!=ShaderSemantic.None||pass.Shader is null)
                throw new RenderContractException("NUMERIC_HISTORY_INPUT_COMPUTE_REQUIRED");
            _=ColorPipelineBuilder.ValidateNumericHistoryInputUniforms(pass.Shader.Program,pass.NumericHistoryInputUniforms,pass.Id);
            if(pass.NumericHistoryInputUniforms.Intersect(pass.HistoryClockUniforms,StringComparer.Ordinal).Any())
                throw new RenderContractException("NUMERIC_HISTORY_INPUT_CLOCK_OVERLAP");
            if(!pass.Samples.Values.Any(s=>s.Kind=="storageBuffer"&&s.HistoryHandle?.ColorSpace==ShaderSemantic.None
                &&histories.Any(h=>h.Resource==s.Resource&&h.Space==ShaderSemantic.None)))
                throw new RenderContractException("NUMERIC_HISTORY_INPUT_SAMPLE_REQUIRED");
            if(pass.Samples.Values.Any(s=>s.HistoryHandle is not null&&histories.Any(h=>h.Resource==s.Resource&&h.ResetScope==RenderHistoryResetScope.View)))
                throw new RenderContractException("NUMERIC_HISTORY_INPUT_VIEW_STATE_UNSUPPORTED");
        }
    }
    public bool UsesDataTextures => buffers.Any(b => b.DataTexture is not null);
    public RenderBufferInspection[] InspectBuffers()=>buffers.Select(b=>new RenderBufferInspection(b.Id,b.Resource,b.Extent,b.Usage){Lifetime=b.Lifetime,Format=b.Format,MipFilter=b.MipFilter}).ToArray();
    public PostShaderPackage ShaderPackage(string passId)=>passes.SingleOrDefault(p=>p.Id==passId)?.Shader??throw new RenderContractException("COLOR_PLAN_SHADER_PASS");
    /// <summary>Recover the immutable authored HDR Cube input from an accepted or restored owned Plan.</summary>
    public TextureCubeAsset SampleCubeAsset(string passId,string resourceName)=>passes.SingleOrDefault(p=>p.Id==passId)?.Samples.GetValueOrDefault(resourceName)?.CubeAsset??throw new RenderContractException("COLOR_PLAN_CUBE_SAMPLE");
    public ColorHistoryInspection[] InspectHistory()=>histories.Select(h=>new ColorHistoryInspection(h.Id,h.Resource,h.Source,h.Space,h.Initial){Extent=h.Extent,ResetScope=h.ResetScope,AppearanceScope=h.AppearanceScope}).ToArray();
    public ColorPassInspection[] Inspect() => passes.Select(p => new ColorPassInspection(p.Id, p.Kind, p.Kind=="compute"?string.Empty:p.Input, p.AuxiliaryInput,
        p.Output, p.OutputSpace, p.Shader?.Manifest.CacheKey, p.ReadsDepth, p.Uniforms.ToDictionary(v => v.Key, v => v.Value.ToArray(), StringComparer.Ordinal))
        { PremultipliedObjectIds=p.PremultipliedLayer?.Selection.ObjectIds.ToArray(),Samples=p.Samples.Select(s=>new ColorSampleInspection(s.Key,s.Value.Kind,s.Value.Resource,s.Value.Semantic,s.Value.ContentSha256,s.Value.Filter,s.Value.Address)).ToArray(),ViewInputs=p.Shader?.Program.Parameters.Where(v=>v.Kind=="input"&&RenderViewInputs.IsViewInput(v.Name)).Select(v=>v.Name).ToArray()??[],ReadsSurface=p.ReadsSurface,
            ViewOperations=p.Shader?.Program.NodeData.ToArray().Where(n=>RenderViewShader.IsOperation(n.Operation)).Select(n=>n.Operation.ToString()).Distinct(StringComparer.Ordinal).ToArray()??[],ViewUniformFloats=p.Shader is null?0:RenderViewInputs.RequiredUniformFloatCount(p.Shader.Program),ReadsMotion=p.ReadsMotion,UpdateMode=p.UpdateMode,ComputeOutputs=p.ComputePair?.Ordered(p.Output),HistoryClockUniforms=p.HistoryClockUniforms.Length==0?null:p.HistoryClockUniforms.ToArray(),NumericHistoryInputUniforms=p.NumericHistoryInputUniforms.Length==0?null:p.NumericHistoryInputUniforms.ToArray() }).ToArray();
}
/// <summary>Compose built-in and authored color passes without modifying the renderer's private pass list.</summary>
public sealed partial class ColorPipelineBuilder
{
    private readonly List<ColorPassDefinition> passes = [];
    private readonly HashSet<string> ids = new(StringComparer.Ordinal);
    private readonly Dictionary<string,RenderHistory> histories=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> historySources=new(StringComparer.Ordinal);
    public RenderColor SceneColor { get; }
    public RenderDepth SceneDepth { get; }
    public RenderNormal SceneNormal { get; }
    public RenderRoughness SceneRoughness { get; }
    public RenderIdentity SceneIdentity=>new(this,"depth","objectId");
    public RenderMotion SceneMotion {get;}
    public ColorPipelineBuilder(RenderResourceProfile resourceProfile=RenderResourceProfile.Standard) {if(!Enum.IsDefined(resourceProfile))throw new RenderContractException("RENDER_RESOURCE_PROFILE");ResourceProfile=resourceProfile;SceneColor = new(this, "extracted", ShaderSemantic.LinearColor);SceneDepth=new(this);SceneNormal=new(this);SceneRoughness=new(this);SceneMotion=new(this);}
    public RenderHistory History(string id,ShaderSemantic space=ShaderSemantic.LinearColor,Vector4 initial=default)
    {
        if(space is not(ShaderSemantic.LinearColor or ShaderSemantic.SrgbColor))throw new RenderContractException("COLOR_HISTORY_INITIAL");
        return CreateHistory(id,space,initial,RenderBufferExtent.Render);
    }
    /// <summary>Explicit color history extent. StoreColorHistory declares the color meaning of a retained Compute producer.</summary>
    public RenderHistory History(string id, RenderBufferExtent extent, ShaderSemantic space = ShaderSemantic.LinearColor, Vector4 initial = default)
    {
        if (space is not (ShaderSemantic.LinearColor or ShaderSemantic.SrgbColor)) throw new RenderContractException("COLOR_HISTORY_SPACE");
        return CreateHistory(id, space, initial, extent);
    }
    public RenderHistory NumericHistory(string id,Vector4 initial=default)=>CreateHistory(id,ShaderSemantic.None,initial,RenderBufferExtent.Render);
    /// <summary>Explicit same-extent RGBA32 numerical history. RenderLevel uses ceil(render/2^level); the matching retained producer is stored after a completed frame.</summary>
    public RenderHistory NumericHistory(string id,RenderBufferExtent extent,Vector4 initial=default)=>CreateHistory(id,ShaderSemantic.None,initial,extent);
    /// <summary>Select View for camera cuts. All authored scopes keep History across value changes.</summary>
    public void HistoryResetScope(RenderHistory history,RenderHistoryResetScope scope)
    {if(history is null||history.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");if(!Enum.IsDefined(scope))throw new RenderContractException("COLOR_HISTORY_RESET_SCOPE");history.ResetScope=scope;}
    private RenderHistory CreateHistory(string id,ShaderSemantic space,Vector4 initial,RenderBufferExtent extent)
    {
        extent=extent with{DeviceBudget=SceneScaleBudget is not null&&(extent.Width>512||extent.Height>512)?SceneScaleBudget:null};extent.Validate();
        ChargeDeclaration(id); if(histories.Count>=HistoryCapacity)throw new RenderContractException("COLOR_HISTORY_CAPACITY", "Standard supports 4 Histories. Pack compatible state into RGBA channels or use the DeviceBudget declaration and device limits.");
        if(!ValidId(id)||histories.ContainsKey(id))throw new RenderContractException("COLOR_HISTORY_ID");
        if(space is not(ShaderSemantic.None or ShaderSemantic.LinearColor or ShaderSemantic.SrgbColor)||!float.IsFinite(initial.X)||!float.IsFinite(initial.Y)||!float.IsFinite(initial.Z)||!float.IsFinite(initial.W))throw new RenderContractException("COLOR_HISTORY_INITIAL");
        var value=new RenderHistory(this,id,space,initial,extent);histories.Add(id,value);return value;
    }
    public void StoreHistory(RenderHistory history,RenderColor source)
    {
        if(history is null||history.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");Own(source);
        if(source.OutputEncoding==ColorOutputEncoding.DisplaySrgb)throw ColorOutputContract.DisplayMustBeFinal();
        if(history.ColorSpace!=source.ColorSpace)throw new RenderContractException("COLOR_PLAN_SPACE");
        if(history.Extent!=RenderBufferExtent.Render)throw new RenderContractException("COLOR_HISTORY_EXTENT");
        if(!historySources.TryAdd(history.Id,source.ResourceId))throw new RenderContractException("COLOR_HISTORY_STORE_DUPLICATE");
    }
    public RenderColor Bloom(string id, RenderColor input) => Builtin(id, input, "bloom", ShaderSemantic.LinearColor, ShaderSemantic.LinearColor);
    /// <summary>Mark an existing shader Pass's finite scalar Uniform as an animation clock.
    /// passId is its inspected ID including user-. The author validates elapsed time and correspondence;
    /// clock values keep History warm but still invalidate dispatch input reuse when they change.</summary>
    public void HistoryClock(string passId,string uniformName)
    {
        int index=passes.FindIndex(p=>p.Id==passId);
        if(index<0||passes[index].Shader is null||passes[index].Kind is not("shader" or "compute"))
        {
            string authorPassId = "user-" + passId;
            string hint = passes.Any(p => p.Id == authorPassId && p.Shader is not null && p.Kind is ("shader" or "compute"))
                ? $" Use '{authorPassId}', the ID shown by Inspect()."
                : " Declare the shader or compute pass first and use its ID shown by Inspect(), including the 'user-' prefix for author passes.";
            throw new RenderContractException("COLOR_HISTORY_CLOCK_PASS", $"'{passId}' is not an existing shader or compute pass ID.{hint}");
        }
        var pass=passes[index];
        if(pass.NumericHistoryInputUniforms.Contains(uniformName,StringComparer.Ordinal))
            throw OverlappingHistoryInput(passId,uniformName);
        var clocks=ValidateHistoryClockUniforms(pass.Shader!.Program,pass.HistoryClockUniforms.Append(uniformName),pass.Id);
        passes[index]=pass with{HistoryClockUniforms=clocks};
    }
    internal static void ValidateHistoryClockNames(string passId,IReadOnlyList<string> clocks)
    {
        var duplicates=clocks.GroupBy(name=>name,StringComparer.Ordinal).Where(group=>group.Count()>1).Select(group=>$"'{group.Key}'").ToArray();
        if(duplicates.Length!=0)
            throw new RenderContractException("COLOR_HISTORY_CLOCK_DUPLICATE",$"Pass '{passId}' declares {string.Join(", ",duplicates)} more than once. Declare each clock once.");
        if(clocks.Count>64)
            throw new RenderContractException("COLOR_HISTORY_CLOCK_DUPLICATE",$"Pass '{passId}' declares {clocks.Count} clocks. Declare at most 64 distinct clocks.");
    }
    internal static RenderContractException InvalidHistoryClock(string passId,string name,string reason,string bindingName)
        => new("COLOR_HISTORY_CLOCK_UNIFORM",
            $"Pass '{passId}', clock '{name}': {reason}. Remove HistoryClock(\"{passId}\", \"{name}\") to keep ordinary uniforms, including packed vectors. Authored History persists automatically. " +
            $"For an explicit clock, bind a separate scalar float with graph.Uniform<ShaderFloat>(\"{bindingName}\") (semantic None) and call targets.HistoryClock(\"{passId}\", \"{bindingName}\") after declaring the pass.");

    private static RenderContractException OverlappingHistoryInput(string passId,string name)
        => new("NUMERIC_HISTORY_INPUT_CLOCK_OVERLAP",
            $"Pass '{passId}', uniform '{name}': remove the duplicate role. Use HistoryClock for a scalar time or NumericHistoryInput for numeric state. Neither is needed to retain authored History.");

    internal static string[] ValidateHistoryClockUniforms(ShaderProgram program,IEnumerable<string> names,string passId)
    {
        var clocks=names.ToArray();
        ValidateHistoryClockNames(passId,clocks);
        foreach(var name in clocks)
        {
            var parameter=program.Parameters.SingleOrDefault(p=>p.Name==name);
            string? reason=parameter switch
            {
                null when program.Resources.Any(resource=>resource.Name==name) => "is a shader resource, not a uniform",
                null => "is missing from the shader program",
                { Kind: not "uniform" } => $"is a shader parameter of kind '{parameter.Kind}', not a uniform",
                { Type: not ShaderValueType.Float } => $"has type {HistoryClockTypeName(parameter.Type)}, expected float",
                { Semantic: not ShaderSemantic.None } => $"has semantic {parameter.Semantic}, expected None",
                _ => null
            };
            if(reason is not null)throw InvalidHistoryClock(passId,name,reason,parameter is null ? name : name+"Time");
        }
        return clocks.OrderBy(n=>n,StringComparer.Ordinal).ToArray();
    }
    private static string HistoryClockTypeName(ShaderValueType type) => type switch
    {
        ShaderValueType.Float2 => "vec2",
        ShaderValueType.Float3 => "vec3",
        ShaderValueType.Float4 => "vec4",
        ShaderValueType.Bool => "bool",
        _ => type.ToString()
    };
    /// <summary>Mark an existing Compute Pass's finite semantic-None Uniform as a numerical state input.
    /// passId includes user-. The Plan must contain only numerical Histories; the pass must sample one.</summary>
    public void NumericHistoryInput(string passId,string uniformName)
    {
        int index=passes.FindIndex(p=>p.Id==passId);
        if(index<0||passes[index].Shader is null||passes[index].Kind!="compute"||passes[index].OutputSpace!=ShaderSemantic.None)
            throw new RenderContractException("NUMERIC_HISTORY_INPUT_COMPUTE_REQUIRED",
                $"Remove NumericHistoryInput(\"{passId}\", \"{uniformName}\") for ordinary uniforms. This role requires the inspected user- ID of a declared numerical Compute pass.");
        var pass=passes[index];
        if(!pass.Samples.Values.Any(s=>s.Kind=="storageBuffer"&&s.HistoryHandle?.ColorSpace==ShaderSemantic.None))
            throw new RenderContractException("NUMERIC_HISTORY_INPUT_SAMPLE_REQUIRED",
                $"Pass '{passId}' must sample NumericHistory to mark '{uniformName}' as state. Remove NumericHistoryInput(\"{passId}\", \"{uniformName}\") to keep it as an ordinary uniform.");
        if(pass.NumericHistoryInputUniforms.Contains(uniformName,StringComparer.Ordinal))
            throw new RenderContractException("NUMERIC_HISTORY_INPUT_DUPLICATE",
                $"Declare NumericHistoryInput(\"{passId}\", \"{uniformName}\") at most once.");
        if(pass.HistoryClockUniforms.Contains(uniformName,StringComparer.Ordinal))
            throw OverlappingHistoryInput(passId,uniformName);
        passes[index]=pass with{NumericHistoryInputUniforms=ValidateNumericHistoryInputUniforms(pass.Shader!.Program,pass.NumericHistoryInputUniforms.Append(uniformName),passId)};
    }
    internal static string[] ValidateNumericHistoryInputUniforms(ShaderProgram program,IEnumerable<string> names,string passId)
    {
        var inputs=names.ToArray();
        if((program.Capacity!=ShaderCapacity.DeviceBudget&&inputs.Length>64)||inputs.Distinct(StringComparer.Ordinal).Count()!=inputs.Length)
            throw new RenderContractException("NUMERIC_HISTORY_INPUT_DUPLICATE");
        if(program.Capacity==ShaderCapacity.DeviceBudget)
            RenderDeclarationBudget.Check(inputs.Sum(RenderDeclarationBudget.TextBytes),program.InputBudgetBytes);
        foreach(var name in inputs)
        {
            var parameter=program.Parameters.SingleOrDefault(p=>p.Name==name);
            if(parameter is null||parameter.Kind!="uniform"||parameter.Type is not(ShaderValueType.Float or ShaderValueType.Float2 or ShaderValueType.Float3 or ShaderValueType.Float4)||parameter.Semantic!=ShaderSemantic.None)
                throw new RenderContractException("NUMERIC_HISTORY_INPUT_UNIFORM",
                    $"Pass '{passId}', uniform '{name}': remove NumericHistoryInput(\"{passId}\", \"{name}\") to keep ordinary inputs. " +
                    $"For explicit numerical state, bind '{name}' as float or vec2/3/4 with semantic None on a Compute pass sampling NumericHistory, or use builder.NumericHistoryInputUniform(\"{name}\", initialValue) when constructing that shader.");
        }
        return inputs.OrderBy(n=>n,StringComparer.Ordinal).ToArray();
    }
    public RenderColor ToneMap(string id, RenderColor input) => Builtin(id, input, "tone", ShaderSemantic.LinearColor, ShaderSemantic.SrgbColor);
    public RenderColor Fxaa(string id, RenderColor input) => Builtin(id, input, "fxaa", ShaderSemantic.SrgbColor, ShaderSemantic.SrgbColor);
    private RenderColor Builtin(string id, RenderColor input, string kind, ShaderSemantic expected, ShaderSemantic output)
    {
        Own(input);
        if (input.OutputEncoding == ColorOutputEncoding.DisplaySrgb)
        {
            if (kind != "fxaa") throw ColorOutputContract.DisplayMustBeFinal();
        }
        else if (input.ColorSpace != expected) throw new RenderContractException("COLOR_PLAN_SPACE");
        return Add(id, kind, input, null, output, null, [], new(StringComparer.Ordinal));
    }
    public RenderColor Shader(string id, RenderColor input, PostShaderPackage package,
        IReadOnlyDictionary<string, float[]>? uniforms = null, RenderColor? auxiliary = null, IReadOnlyDictionary<string,ColorSampleBinding>? samples=null)
    {
        Own(input); ArgumentNullException.ThrowIfNull(package);
        if(input.OutputEncoding==ColorOutputEncoding.DisplaySrgb||auxiliary?.OutputEncoding==ColorOutputEncoding.DisplaySrgb)throw ColorOutputContract.DisplayMustBeFinal();
        if (ComputeShaderAuthoring.WithoutPackedBuffers(package.Manifest.BindingAbi) != ColorShaderAuthoring.AbiFor(package.Program)
            ||samples?.Values.Any(s=>s?.IsNarrowFloat==true)==true&&!ComputeShaderAuthoring.UsesPackedBuffers(package.Manifest.BindingAbi)) throw new RenderContractException("COLOR_PLAN_ABI");
        var parameters = package.Program.Parameters;
        var color = parameters.FirstOrDefault(p => p.Kind == "input" && p.Name == "color");
        if (color is not null && color.Semantic != input.ColorSpace) throw new RenderContractException("COLOR_PLAN_SPACE");
        var aux = parameters.FirstOrDefault(p => p.Kind == "input" && p.Name == "auxColor");
        if ((aux is null) != (auxiliary is null)) throw new RenderContractException("COLOR_PLAN_AUXILIARY");
        if (auxiliary is not null) { Own(auxiliary); if (aux!.Semantic != auxiliary.ColorSpace) throw new RenderContractException("COLOR_PLAN_SPACE"); }
        var (values, owned) = ValidateUniforms(package.Program, uniforms);
        var bindings=new Dictionary<string,ColorSampleBinding>(StringComparer.Ordinal);
        var resources = package.Program.Resources;
        bool opaqueDepth = ShaderGlslPostView.ReadsOpaqueDepth(package.Program);
        bool bindOpaqueDepth = opaqueDepth && samples?.ContainsKey(ShaderGlslPostView.DepthResource) != true;
        var nativeImages = PostImageSampling.Names(package.Program);
        if((samples?.Count??0)+(bindOpaqueDepth?1:0)!=resources.Length)throw new RenderContractException("COLOR_SAMPLE_BINDINGS");
        foreach(var r in resources)
        {
            if (opaqueDepth && r.Name == ShaderGlslPostView.DepthResource)
            {
                if (!bindOpaqueDepth && (samples![r.Name] is not { Kind: "depth2D", DepthProducer: null }))
                    throw new RenderContractException("COLOR_GLSL_POST_DEPTH_BINDING", "opaqueViewDepth uses the current scene depth and camera.");
                bindings.Add(r.Name, ColorSampleBinding.Depth());
                continue;
            }
            if(samples is null||!samples.TryGetValue(r.Name,out var s)||s is null||r.Kind!=s.Kind)throw new RenderContractException("COLOR_SAMPLE_KIND");
            if (r.Kind == "texture2D" && r.Name.StartsWith(ShaderRasterOutputs.SamplerPrefix, StringComparison.Ordinal) &&
                (s.ImageProducer?.Definition is not { RasterClear: not null } raster ||
                 raster.Id != r.Name[ShaderRasterOutputs.SamplerPrefix.Length..]))
                throw new RenderContractException("COLOR_RASTER_MRT_SAMPLE_UNDECLARED", $"Bind '{r.Name}' to its declared RasterOutput.");
            s.RequirePostImageSampler(r.Name, nativeImages.Contains(r.Name, StringComparer.Ordinal));
            s.RequireNumericLayout(r);
            if(s.Producer is {} producer)Own(producer);
            if(s.BufferProducer is {} buffer)ReadBuffer(buffer,RenderBufferUsage.StorageRead);
            if(s.DepthProducer is {} depth&&depth.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");
            OwnSurface(s);
            if(s.HistoryHandle is {} history&&history.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");
            if(r.Semantic!=s.Semantic)throw new RenderContractException("COLOR_SAMPLE_SPACE");
            bindings.Add(r.Name,s);
        }
        if(passes.SelectMany(p=>p.Samples.Values).Concat(bindings.Values).Where(s=>s.Asset is not null||s.CubeAsset is not null).Select(s=>s.Resource).Distinct(StringComparer.Ordinal).Count()>14)
            throw new RenderContractException("COLOR_SAMPLE_CAPACITY", SampleCapacityHint);
        var result=Add(id, "shader", input, auxiliary, package.Program.OutputSemantic, package, values, owned);
        passes[^1]=passes[^1] with {Samples=bindings}; return result;
    }
    // Every uniform the pass program declares needs exactly one initial value; name both sides of the difference.
    internal static string UniformMismatch(IEnumerable<string> declared, IEnumerable<string>? supplied)
    {
        var want = declared.ToArray(); var have = supplied?.ToArray() ?? [];
        static string List(IEnumerable<string> names) { var all = names.ToArray(); return all.Length == 0 ? "none" : string.Join(", ", all); }
        return $"declared uniforms: {List(want)}; initial values: {List(have)}; missing: {List(want.Except(have, StringComparer.Ordinal))}; unexpected: {List(have.Except(want, StringComparer.Ordinal))}. Pass one initial value per declared uniform (for example the values dictionary of ColorPipelineBuilder.Compute/Shader), or remove the unused uniform.";
    }
    internal static (float[] Values, Dictionary<string, float[]> Owned) ValidateUniforms(ShaderProgram program, IReadOnlyDictionary<string, float[]>? uniforms)
    {
        var expected = program.Parameters.Where(p => p.Kind == "uniform").ToArray();
        if ((uniforms?.Count ?? 0) != expected.Length || expected.Any(p => uniforms?.ContainsKey(p.Name) != true))
            throw new RenderContractException("COLOR_PLAN_UNIFORMS", UniformMismatch(expected.Select(p => p.Name), uniforms?.Keys));
        var values = new List<float>(); var owned = new Dictionary<string, float[]>(StringComparer.Ordinal);
        foreach (var p in expected)
        {
            int size = p.Type switch { ShaderValueType.Float => 1, ShaderValueType.Float2 => 2, ShaderValueType.Float3 => 3, _ => 4 };
            if (uniforms is null || !uniforms.TryGetValue(p.Name, out var v) || v is null || v.Length != size || v.Any(f => !float.IsFinite(f)))
                throw new RenderContractException("COLOR_PLAN_UNIFORM_VALUE");
            owned.Add(p.Name, v.ToArray()); values.AddRange(v);
        }
        return (values.ToArray(), owned);
    }
    private RenderColor Add(string id, string kind, RenderColor input, RenderColor? auxiliary, ShaderSemantic output,
        PostShaderPackage? shader, float[] values, Dictionary<string, float[]> uniforms)
    {
        ChargeDeclaration(id,shader is null?0:System.Text.Encoding.UTF8.GetByteCount(shader.Program.CanonicalJson)); if (passes.Count >= PassCapacity) throw new RenderContractException("COLOR_PLAN_CAPACITY", PassCapacityHint);
        if (!ValidId(id) || !ids.Add(id))
            throw new RenderContractException("COLOR_PLAN_ID");
        string passId = "user-" + id, resource = "user-color-" + id;
        passes.Add(new(passId, kind, input.ResourceId, auxiliary?.ResourceId, resource, output, shader, values, uniforms));
        return new(this, resource, output, kind == "fxaa" ? input.OutputEncoding
            : shader?.Program.ColorOutputEncoding ?? ColorOutputEncoding.SceneLinear);
    }
    private void Own(RenderColor? value)
    { if (value is null || value.Owner != this) throw new RenderContractException("COLOR_PLAN_OWNER"); }
    private void OwnSurface(ColorSampleBinding value)
    {
        OwnImage(value);
        if(value.IdentityProducer is {} identity&&identity.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");
        if(value.Kind==RenderIdentitySampling.Kind&&(value.Filter!=TextureFilter.Nearest||value.Address!=TextureAddress.Clamp))throw new RenderContractException("COLOR_IDENTITY_SAMPLER");
        if(value.MotionProducer is {} motion&&motion.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");
        if(value.Kind==RenderMotionSampling.Kind&&(value.Filter!=TextureFilter.Nearest||value.Address!=TextureAddress.Clamp))throw new RenderContractException("COLOR_MOTION_SAMPLER");
        if(value.NormalProducer is {} normal&&normal.Owner!=this||value.RoughnessProducer is {} roughness&&roughness.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");
        if(RenderSurfaceSampling.IsSurfaceResource(value.Kind)&&(value.Filter!=TextureFilter.Nearest||value.Address!=TextureAddress.Clamp))throw new RenderContractException("COLOR_SURFACE_SAMPLER");
    }
    private static bool ValidId(string id)=>id is {Length:>0 and <=48}&&id!="scene"&&id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_');
    public ColorPipelinePlan Build(RenderColor output)
        => BuildChecked(output,ShaderSemantic.SrgbColor);
    internal ColorPipelinePlan BuildLinear(RenderColor output)
        => BuildChecked(output,ShaderSemantic.LinearColor);
    private ColorPipelinePlan BuildChecked(RenderColor output,ShaderSemantic space)
    {
        Own(output); if (output.ColorSpace != space && output.OutputEncoding!=ColorOutputEncoding.DisplaySrgb) throw new RenderContractException("COLOR_PLAN_OUTPUT_SPACE");
        if(historySources.Count!=histories.Count)throw new RenderContractException("COLOR_HISTORY_STORE_REQUIRED");
        if(buffers.Values.Any(b=>b.DataTexture is null&&!bufferWriters.Contains(b.Id)))throw new RenderContractException("RENDER_BUFFER_WRITER_REQUIRED");
        int shaders=passes.Count(p=>p.Shader is not null),textures=passes.SelectMany(p=>p.Samples.Values).Where(s=>s.Asset is not null||s.CubeAsset is not null).Select(s=>s.Resource).Distinct(StringComparer.Ordinal).Count();
        int combined=checked(passes.Count+images.Count+histories.Count+geometryInputs.Count*3);
        int pairs=passes.Count(p=>p.ComputePair is not null),previousWorld=geometryInputs.Any(g=>g.PreviousWorld is not null)?1:0;
        int extraOutputs=passes.Sum(pass=>pass.ComputePair?.Extras.Length??0);
        int surface=passes.Any(p=>p.ReadsSurface)?1:0,motion=passes.Any(p=>p.ReadsMotion)?1:0;
        int fixedResources=RenderResourceLimits.FixedResourceReservation(ResourceProfile);
        int estimatedResources=checked(fixedResources+passes.Count+pairs+extraOutputs+images.Count*2+shaders+2*histories.Count+textures+geometryInputs.Count*3+previousWorld+surface+motion);
        if(combined>CombinedCapacity||estimatedResources>RenderResourceLimits.GraphResources(ResourceProfile))
        {
            var error=new RenderContractException("COLOR_HISTORY_GRAPH_BUDGET");
            error.Data["phase"]="color-build";error.Data["profile"]=ResourceProfile.ToString();
            error.Data["combined"]=combined;error.Data["combinedLimit"]=CombinedCapacity;
            error.Data["estimatedResources"]=estimatedResources;error.Data["resourceLimit"]=RenderResourceLimits.GraphResources(ResourceProfile);
            error.Data["fixedResources"]=fixedResources;error.Data["passes"]=passes.Count;error.Data["passLimit"]=PassCapacity;
            error.Data["computePairs"]=pairs;error.Data["shaders"]=shaders;error.Data["textures"]=textures;
            error.Data["images"]=images.Count;error.Data["histories"]=histories.Count;error.Data["geometryInputs"]=geometryInputs.Count;
            error.Data["previousWorldFallback"]=previousWorld;error.Data["surface"]=surface;error.Data["motion"]=motion;error.Data["shadowMaps"]=0;
            throw error;
        }
        return new(passes, output.ResourceId,histories.Values.Select(h=>new ColorHistoryDefinition(h.Id,h.ResourceId,"user-history-write-"+h.Id,historySources[h.Id],h.ColorSpace,h.InitialColor){Extent=h.Extent,ResetScope=h.ResetScope,AppearanceScope=h.AppearanceScope,Format=h.Format,PreserveTaaOnValueChange=h.PreserveTaaOnValueChange}),buffers.Values.Select(b=>new RenderStorageBufferDefinition(b.Id,b.ResourceId,b.Extent,b.Usage,b.Lifetime,b.Format){DataTexture=b.DataTexture,MipFilter=b.MipFilter,PostRasterGlsl=b.PostRasterGlsl}),storageBufferBudget,images,ResourceProfile,geometryInputs,materialInputs,deviceBudget);
    }
}
