using System.Collections.ObjectModel;

namespace Engine.Rendering;

/// <summary>Linear color formats for an additional scene view.</summary>
public enum RenderViewColorFormat
{
    Rgba16Float,
    Rgba32Float,
    Rgba8Unorm
}

/// <summary>Size of the additional view, independent of the main view's internal rendering scale.</summary>
public readonly record struct RenderViewExtent
{
    public int Width { get; }
    public int Height { get; }
    public float OutputScale { get; }

    private RenderViewExtent(int width, int height, float outputScale)
    {
        Width = width;
        Height = height;
        OutputScale = outputScale;
    }

    public static RenderViewExtent Fixed(int width, int height)
    {
        if (width < 1 || height < 1) throw new RenderContractException("RENDER_VIEW_EXTENT", $"Fixed extent {width}x{height}; use positive pixel dimensions.");
        return new(width, height, 0);
    }

    public static RenderViewExtent RelativeToOutput(float scale)
    {
        if (!float.IsFinite(scale) || scale <= 0) throw new RenderContractException("RENDER_VIEW_EXTENT", $"Relative extent scale {scale}; use a finite positive scale.");
        return new(0, 0, scale);
    }

    public (int Width, int Height) Resolve(int outputWidth, int outputHeight)
    {
        if (Width > 0 && Height > 0) return (Width, Height);
        if (OutputScale <= 0 || outputWidth < 1 || outputHeight < 1)
            throw new RenderContractException("RENDER_VIEW_EXTENT", "Use RenderViewExtent.Fixed or RelativeToOutput with a valid extent and give the parent a positive size.");
        double width = Math.Ceiling((double)outputWidth * OutputScale);
        double height = Math.Ceiling((double)outputHeight * OutputScale);
        if (width > int.MaxValue || height > int.MaxValue) throw new RenderContractException("RENDER_VIEW_EXTENT", "Relative extent exceeds the pixel dimension range. Reduce the scale.");
        return ((int)width, (int)height);
    }
}

/// <summary>Draw a scene from an additional camera into independent color and depth attachments.</summary>
public sealed record RenderView2D(string Id, ForwardCamera Camera, RenderViewExtent Extent,
    RenderViewColorFormat ColorFormat = RenderViewColorFormat.Rgba16Float, bool RetainDepth = false,
    uint Layers = uint.MaxValue, bool ExcludeReaders = false)
{
    internal bool DepthOnly { get; init; }
    internal string? AttachmentGroup { get; init; }
    internal bool Resume { get; init; }
    internal int ColorCount { get; init; } = 1;
    internal ThreeAttachmentClear? Clear { get; init; }
    internal RenderMsaaSamples Msaa { get; init; }
    // A cooked Three target with no write this frame. Its extent and ownership still apply.
    internal bool Hold { get; init; }
    /// <summary>Optionally derive the view camera from the frame camera and a reflector plane.</summary>
    public RenderPlanarReflection? Reflection { get; init; }
    /// <summary>Four values materials read while this view is drawn (GLSL uniform vec4 uRenderView, or
    /// GlslInputs.RenderViewValues). The main view reads zero. Three.js: change a uniform before rendering this view,
    /// for example a cheaper material branch in reflections. Windows Forward only.</summary>
    public System.Numerics.Vector4 MaterialValues { get; init; }
    /// <summary>PCF radius, 0 to 4 texels, used for directional cascade shadows while this view is drawn; null keeps each
    /// cascade's own radius. 0 reads one bilinear 2x2 footprint per receiver, which suits small views such as planar
    /// reflections. Point, spot and single-map shadows keep their filters. Windows Forward only.</summary>
    public int? ShadowPcfRadius { get; init; }
}

public enum RenderViewPlane
{
    Color,
    Depth
}

// Extent and format are part of the ownership proof. A resized view cannot read its old attachment.
internal sealed record ThreeAttachmentClear(System.Numerics.Vector4?[] Colors, bool Depth);

internal readonly record struct PreviousRenderView(RenderViewExtent Extent, RenderViewColorFormat Format);

/// <summary>Connect a view image to a named shader sampler, or to standard base color when SampleName is null.</summary>
public sealed record RenderViewMaterialInput(string MaterialId, string? SampleName, string ViewId,
    RenderViewPlane Plane = RenderViewPlane.Color)
{
    internal int ColorIndex { get; init; }
    /// <summary>Optional filtering for a named sampler. Linear depth requires a comparison shader.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TextureFilter? Filter { get; init; }
    // A dormant cooked view uses the sampler's existing one-pixel layout texture until a producer is active.
    internal bool UseFallback { get; init; }
    internal PreviousRenderView? Previous { get; init; }
}

/// <summary>Connect one named post-process image input to a view produced by the same frame.</summary>
public sealed record RenderViewPostInput(string PassId, string SampleName, string ViewId, RenderViewPlane Plane = RenderViewPlane.Color)
{
    internal int ColorIndex { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TextureFilter? Filter { get; init; }
    internal bool UseFallback { get; init; }
    internal PreviousRenderView? Previous { get; init; }
}

/// <summary>Associate an instance with a layer mask. Unlisted instances use the mask 1 (bit zero).</summary>
public readonly record struct RenderViewInstanceLayers(uint ObjectId, uint Layers);

/// <summary>Immutable additional views drawn in declaration order, followed by the main view.</summary>
public sealed class RenderViews
{
    private sealed class LayoutValidation { }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<RetainedSceneLayout, LayoutValidation> validatedLayouts = new();
    public const int DefaultViewCount = 4;
    public const int DefaultMaxDimension = 2048;
    public const long DefaultAttachmentBytes = 128L * 1024 * 1024;
    internal const string Capability = "render-views-v1";

    public IReadOnlyList<RenderView2D> Views { get; private set; }
    public IReadOnlyList<RenderViewMaterialInput> MaterialInputs { get; }
    public IReadOnlyList<RenderViewInstanceLayers> InstanceLayers { get; }
    public IReadOnlyList<RenderViewPostInput> PostInputs { get; }
    public RenderCubeCapture? CubeCapture { get; }
    public IReadOnlyList<RenderCubeMaterialInput> CubeMaterialInputs { get; }
    public IReadOnlyList<RenderOutputView> OutputViews { get; }
    /// <summary>Layer mask for the main camera. Null preserves the legacy selection of every instance.
    /// Additional cameras and shadow maps use their own masks.</summary>
    public uint? MainLayers { get; }
    internal bool RetainInactiveViews { get; }
    internal RenderColorSchedule? ColorSchedule { get; }
    private object? inheritedContract;
    internal object ContractIdentity => inheritedContract ?? this;
    private readonly Dictionary<uint, uint> layers;
    private readonly Dictionary<string, int> viewOrder;
    private readonly ILookup<string, RenderViewMaterialInput> readsByMaterial;
    internal long DeclarationBytes { get; }
    private static readonly Texture2DAsset LinearColorSlot = new(1, 1, [0, 0, 0, 255], TextureColorSpace.Srgb,
        TextureSampler.Legacy(TextureFilter.Nearest, TextureAddress.Clamp, false));
    private static readonly Texture2DAsset FilteredColorSlot = new(1, 1, [0, 0, 0, 255], TextureColorSpace.Srgb,
        TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
    private static readonly Texture2DAsset DepthSlot = new(1, 1, [0, 0, 0, 255], TextureColorSpace.Data,
        TextureSampler.Legacy(TextureFilter.Nearest, TextureAddress.Clamp, false));
    private static readonly Texture2DAsset FilteredDepthSlot = new(1, 1, [0, 0, 0, 255], TextureColorSpace.Data,
        TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
    private static readonly Lazy<TextureCubeAsset> CubeSlot = new(() =>
        new TextureCubeAsset(1, Enumerable.Range(0, 6).Select(_ => new float[] { 0, 0, 0, 1 }).ToArray()));

    public RenderViews(IEnumerable<RenderView2D> views, IEnumerable<RenderViewMaterialInput>? materialInputs = null,
        IEnumerable<RenderViewInstanceLayers>? instanceLayers = null, IEnumerable<RenderViewPostInput>? postInputs = null)
        : this(views, materialInputs, instanceLayers, postInputs, null, null, null) { }

    internal static RenderViews ForThree(IEnumerable<RenderView2D> views, IEnumerable<RenderViewMaterialInput> materials,
        IEnumerable<RenderViewInstanceLayers> layers, IEnumerable<RenderViewPostInput> post, uint? mainLayers, bool retainInactive,
        RenderColorSchedule? colorSchedule, RenderCubeCapture? cube = null, RenderCubeMaterialInput[]? cubeInputs = null,
        object? inheritedContract = null, IEnumerable<RenderOutputView>? outputViews = null)
        => new(views, materials, layers, post, cube, cubeInputs, outputViews, mainLayers, retainInactive, colorSchedule)
            { inheritedContract = inheritedContract };

    internal RenderViews CopyPresentationCameras()
    {
        var copy = (RenderViews)MemberwiseClone();
        copy.Views = Array.AsReadOnly(Views.Select(view => view with { Camera = view.Camera with { } }).ToArray());
        return copy;
    }

    // Only a pose may change here. In particular, keep all visibility, attachment
    // and sampler declarations immutable for cached validation and queued frames.
    internal RenderViews? WithThreeCameras(ReadOnlySpan<RenderView2D> next)
    {
        if (next.Length != Views.Count || OutputViews.Count != 0) return null;
        for (int i = 0; i < next.Length; i++)
        {
            var before = Views[i];
            var after = next[i];
            if (ReferenceEquals(before, after)) continue;
            if (before != (after with { Camera = before.Camera }) ||
                after.DepthOnly && after.Camera.ThreeCamera?.OrthographicOffset is null) return null;
            after.Camera.Validate();
        }
        var copy = (RenderViews)MemberwiseClone();
        copy.inheritedContract = ContractIdentity;
        copy.Views = Array.AsReadOnly(next.ToArray());
        return copy;
    }

    /// <summary>Declare a GPU cube followed by optional 2D views of the same scene.</summary>
    public static RenderViews ForCube(RenderCubeCapture cubeCapture, IEnumerable<RenderCubeMaterialInput>? cubeMaterialInputs = null,
        IEnumerable<RenderView2D>? views = null, IEnumerable<RenderViewMaterialInput>? materialInputs = null,
        IEnumerable<RenderViewInstanceLayers>? instanceLayers = null, IEnumerable<RenderViewPostInput>? postInputs = null)
    {
        ArgumentNullException.ThrowIfNull(cubeCapture);
        return new(views ?? [], materialInputs, instanceLayers, postInputs, cubeCapture, cubeMaterialInputs, null);
    }

    /// <summary>Draw ordered cameras into output rectangles above the ordinary main view.</summary>
    public static RenderViews ForOutput(IEnumerable<RenderOutputView> outputViews,
        IEnumerable<RenderViewInstanceLayers>? instanceLayers = null)
    {
        ArgumentNullException.ThrowIfNull(outputViews);
        return new([], null, instanceLayers, null, null, null, outputViews);
    }

    /// <summary>Set the output camera declarations while retaining the offscreen views.</summary>
    public RenderViews WithOutputViews(IEnumerable<RenderOutputView> outputViews)
    {
        ArgumentNullException.ThrowIfNull(outputViews);
        return new(Views, MaterialInputs, InstanceLayers, PostInputs, CubeCapture, CubeMaterialInputs, outputViews, MainLayers,
            RetainInactiveViews, ColorSchedule);
    }

    /// <summary>Select main-camera layers using the same object IDs as the additional views.</summary>
    public RenderViews WithMainLayers(uint layers)
        => new(Views, MaterialInputs, InstanceLayers, PostInputs, CubeCapture, CubeMaterialInputs, OutputViews, layers,
            RetainInactiveViews, ColorSchedule);

    /// <summary>Select main-camera layers when no additional cameras are needed. Shadow casters are unaffected.</summary>
    public static RenderViews ForMainLayers(uint layers, IEnumerable<RenderViewInstanceLayers> instanceLayers)
        => new([], null, instanceLayers, null, null, null, null, layers);

    /// <summary>Select main camera layers using retained-set masks and the default layer.</summary>
    public static RenderViews ForMainLayers(uint layers) => ForMainLayers(layers, []);

    internal RenderViews(IEnumerable<RenderView2D> views, IEnumerable<RenderViewMaterialInput>? materialInputs,
        IEnumerable<RenderViewInstanceLayers>? instanceLayers, IEnumerable<RenderViewPostInput>? postInputs,
        RenderCubeCapture? cubeCapture, IEnumerable<RenderCubeMaterialInput>? cubeMaterialInputs,
        IEnumerable<RenderOutputView>? outputViews, uint? mainLayers = null, bool retainInactiveViews = false,
        RenderColorSchedule? colorSchedule = null)
    {
        ArgumentNullException.ThrowIfNull(views);
        Views = new ReadOnlyCollection<RenderView2D>(views.ToArray());
        MaterialInputs = new ReadOnlyCollection<RenderViewMaterialInput>(materialInputs?.ToArray() ?? []);
        InstanceLayers = new ReadOnlyCollection<RenderViewInstanceLayers>(instanceLayers?.ToArray() ?? []);
        PostInputs = new ReadOnlyCollection<RenderViewPostInput>(postInputs?.ToArray() ?? []);
        CubeCapture = cubeCapture;
        CubeMaterialInputs = new ReadOnlyCollection<RenderCubeMaterialInput>(cubeMaterialInputs?.ToArray() ?? []);
        OutputViews = new ReadOnlyCollection<RenderOutputView>(outputViews?.ToArray() ?? []);
        if (mainLayers == 0)
            throw new RenderContractException("RENDER_VIEW_MAIN_LAYERS",
                "Use a nonzero main camera layer mask. Instances without a layer entry use bit 1.");
        MainLayers = mainLayers;
        RetainInactiveViews = retainInactiveViews;
        ColorSchedule = colorSchedule;
        if (Views.Count == 0 && CubeCapture is null && OutputViews.Count == 0 && MainLayers is null && !retainInactiveViews && colorSchedule is null &&
            !MaterialInputs.Any(input => input?.UseFallback == true) && !PostInputs.Any(input => input?.UseFallback == true))
            throw new RenderContractException("RENDER_VIEW_COUNT");
        CubeCapture?.Validate();
        if (CubeCapture?.AfterViews is { } after && (after < 0 || after > Views.Count + 1 + OutputViews.Count))
            throw new RenderContractException("RENDER_CUBE_ORDER", $"Invalid view boundary {after}.");

        viewOrder = new(StringComparer.Ordinal);
        long bytes = checked(256L + InstanceLayers.Count * 32L);
        for (int index = 0; index < Views.Count; index++)
        {
            var view = Views[index];
            if (view is null || view.Camera is null) throw new RenderContractException("RENDER_VIEW_DECLARATION", "Declare a RenderView2D and supply its camera; omit unused entries.");
            RenderLight.ValidateId(view.Id);
            if (!viewOrder.TryAdd(view.Id, index)) throw new RenderContractException("RENDER_VIEW_DUPLICATE", view.Id);
            if (!Enum.IsDefined(view.ColorFormat)) throw new RenderContractException("RENDER_VIEW_FORMAT", view.Id);
            if (view.DepthOnly && (!view.RetainDepth || view.Camera.ThreeCamera?.OrthographicOffset is null))
                throw new RenderContractException("THREE_TARGET_DEPTH_ONLY", "Use a depth texture and an offscreen OrthographicCamera.");
            view.Camera.Validate();
            _ = view.Reflection?.Plane();
            if (view.ShadowPcfRadius is < 0 or > RenderDirectionalShadow.MaximumCascadePcfRadius)
                throw new RenderContractException("RENDER_VIEW_SHADOW_PCF", $"View '{view.Id}' sets ShadowPcfRadius {view.ShadowPcfRadius}; use 0 to {RenderDirectionalShadow.MaximumCascadePcfRadius} or null.");
            if (!RenderMath.Finite(view.MaterialValues)) throw new RenderContractException("RENDER_VIEW_MATERIAL_VALUES", view.Id);
            view.Extent.Resolve(1, 1);
            bytes = checked(bytes + 512 + RenderDeclarationBudget.TextBytes(view.Id));
        }

        if (CubeCapture is { } capture && viewOrder.ContainsKey(capture.Id))
            throw new RenderContractException("RENDER_VIEW_DUPLICATE", capture.Id);
        if (OutputViews.Count != 0)
        {
            var outputIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var output in OutputViews)
            {
                if (output is null) throw new RenderContractException("RENDER_VIEWPORT_CAMERA");
                output.Validate();
                if (viewOrder.ContainsKey(output.Id) || output.Id == CubeCapture?.Id || !outputIds.Add(output.Id))
                    throw new RenderContractException("RENDER_VIEW_DUPLICATE", output.Id);
                bytes = checked(bytes + 512 + RenderDeclarationBudget.TextBytes(output.Id));
            }
        }
        var slots = new HashSet<(string, string?)>();
        if (CubeCapture is not null)
        {
            bytes = checked(bytes + 512 + RenderDeclarationBudget.TextBytes(CubeCapture.Id));
            foreach (var input in CubeMaterialInputs)
            {
                if (input is null) throw new RenderContractException("RENDER_CUBE_MATERIAL_INPUT");
                RenderLight.ValidateId(input.MaterialId);
                if (!ShaderTypes.Identifier(input.SampleName) || !slots.Add((input.MaterialId, input.SampleName)))
                    throw new RenderContractException("RENDER_CUBE_SAMPLE_NAME", input.SampleName);
                bytes = checked(bytes + 128 + RenderDeclarationBudget.TextBytes(input.MaterialId) + RenderDeclarationBudget.TextBytes(input.SampleName));
            }
        }
        else if (CubeMaterialInputs.Count != 0) throw new RenderContractException("RENDER_CUBE_SOURCE");
        foreach (var input in MaterialInputs)
        {
            if (input is null) throw new RenderContractException("RENDER_VIEW_MATERIAL_INPUT",
                "Remove the empty material input or supply a RenderViewMaterialInput with a material and producer view.");
            RenderLight.ValidateId(input.MaterialId);
            RenderLight.ValidateId(input.ViewId);
            if (input.SampleName is not null && !ShaderTypes.Identifier(input.SampleName))
                throw new RenderContractException("RENDER_VIEW_SAMPLE_NAME", input.SampleName);
            if (!slots.Add((input.MaterialId, input.SampleName)))
                throw new RenderContractException("RENDER_VIEW_MATERIAL_SLOT", input.MaterialId);
            bool hasProducer = viewOrder.TryGetValue(input.ViewId, out int producer);
            if (input.UseFallback ? input.SampleName is null || hasProducer : !hasProducer)
                throw new RenderContractException("RENDER_VIEW_SOURCE", input.ViewId);
            CheckPrevious(input.ViewId, input.UseFallback, input.Previous);
            if (!Enum.IsDefined(input.Plane) || !input.UseFallback && !StoresPlane(Views[producer], input.Plane))
                throw new RenderContractException("RENDER_VIEW_PLANE", input.ViewId);
            if (input.SampleName is null && input.Plane != RenderViewPlane.Color)
                throw new RenderContractException("RENDER_VIEW_BASE_COLOR_PLANE", input.ViewId);
            if (input.Filter is not null && (input.SampleName is null || !SupportsFilter(input.Plane, input.Filter.Value)))
                throw new RenderContractException("RENDER_VIEW_SAMPLE_FILTER", input.ViewId);
            bytes = checked(bytes + 128 + RenderDeclarationBudget.TextBytes(input.MaterialId)
                + RenderDeclarationBudget.TextBytes(input.SampleName) + RenderDeclarationBudget.TextBytes(input.ViewId));
        }
        readsByMaterial = MaterialInputs.ToLookup(input => input.MaterialId, StringComparer.Ordinal);

        var postSlots = new HashSet<(string, string)>();
        foreach (var input in PostInputs)
        {
            if (input is null) throw new RenderContractException("RENDER_VIEW_POST_INPUT",
                "Remove the empty post input or supply a RenderViewPostInput with a pass, sampler name and producer view.");
            RenderLight.ValidateId(input.PassId);
            if (!ShaderTypes.Identifier(input.SampleName) || !postSlots.Add((input.PassId, input.SampleName)))
                throw new RenderContractException("RENDER_VIEW_POST_SAMPLE", input.SampleName);
            if (viewOrder.TryGetValue(input.ViewId, out int producer) == input.UseFallback)
                throw new RenderContractException("RENDER_VIEW_SOURCE", input.ViewId);
            CheckPrevious(input.ViewId, input.UseFallback, input.Previous);
            if (!Enum.IsDefined(input.Plane) || !input.UseFallback && !StoresPlane(Views[producer], input.Plane))
                throw new RenderContractException("RENDER_VIEW_PLANE", input.ViewId);
            if (input.Filter is { } filter && !SupportsFilter(input.Plane, filter))
                throw new RenderContractException("RENDER_VIEW_SAMPLE_FILTER", input.ViewId);
            bytes = checked(bytes + 128 + RenderDeclarationBudget.TextBytes(input.PassId)
                + RenderDeclarationBudget.TextBytes(input.SampleName) + RenderDeclarationBudget.TextBytes(input.ViewId));
        }

        layers = new();
        foreach (var instance in InstanceLayers)
            if (instance.ObjectId == 0 || !layers.TryAdd(instance.ObjectId, instance.Layers))
                throw new RenderContractException("RENDER_VIEW_INSTANCE_LAYERS",
                    $"Object ID {instance.ObjectId}. Give each instance a nonzero object ID and list it at most once in RenderViews.InstanceLayers.");
        DeclarationBytes = bytes;
    }

    private void CheckPrevious(string id, bool fallback, PreviousRenderView? previous)
    {
        if (previous is not { } source) return;
        if (!RetainInactiveViews || !fallback || !Enum.IsDefined(source.Format) || source.Extent.OutputScale != 0)
            throw new RenderContractException("RENDER_VIEW_HISTORY_SOURCE", id);
        source.Extent.Resolve(1, 1);
    }

    private bool ReadsLaterView(int index, string? excluded)
    {
        for (int i = 0; i < MaterialInputs.Count; i++)
        {
            var input = MaterialInputs[i];
            if (!input.UseFallback && viewOrder[input.ViewId] >= index && input.ViewId != excluded) return true;
        }
        return false;
    }

    internal void ValidateScene(ForwardScene scene)
    {
        var retained = scene.RetainedVersion is { } version && ReferenceEquals(scene.Instances, version.LayoutRows)
            ? version.Layout : null;
        var materials = retained?.MaterialSlots(scene.Materials) ?? RetainedSceneLayout.IndexMaterials(scene.Materials);
        for (int i = 0; i < MaterialInputs.Count; i++)
        {
            var input = MaterialInputs[i];
            if (!materials.TryGetValue(input.MaterialId, out int slot))
                throw new RenderContractException("RENDER_VIEW_MATERIAL", input.MaterialId);
            var material = scene.Materials[slot];
            if (input.SampleName is null && (material.BaseTexture is not null || material.ProgramBinding is not null))
                throw new RenderContractException("RENDER_VIEW_BASE_COLOR_CONFLICT", input.MaterialId);
            if (input.SampleName is { } sample && material.ProgramBinding is { } program && program.HasTexture(sample))
                throw new RenderContractException("RENDER_VIEW_SAMPLE_BINDING", input.MaterialId + "/" + sample);
        }
        bool knownLayout = retained is not null && validatedLayouts.TryGetValue(retained, out _);
        var objectIds = retained is null ? scene.Instances.Select(instance => instance.ObjectId).ToHashSet() : null;
        bool ContainsObject(uint id) => retained?.Objects.ContainsKey(id) ?? objectIds!.Contains(id);
        if (!knownLayout && CubeCapture?.ExcludeObjectId is { } excluded && !ContainsObject(excluded))
            throw new RenderContractException("RENDER_CUBE_EXCLUDE_OBJECT", excluded.ToString());
        scene.ValidateEnvironmentView();
        for (int i = 0; i < CubeMaterialInputs.Count; i++)
        {
            var input = CubeMaterialInputs[i];
            if (!materials.TryGetValue(input.MaterialId, out int slot))
                throw new RenderContractException("RENDER_CUBE_MATERIAL", input.MaterialId);
            var material = scene.Materials[slot];
            if (material.ProgramBinding?.HasCube(input.SampleName) == true)
                throw new RenderContractException("RENDER_CUBE_SAMPLE_BINDING", input.MaterialId + "/" + input.SampleName);
        }
        if (!knownLayout)
        {
            foreach (var entry in InstanceLayers)
                if (!ContainsObject(entry.ObjectId)) throw new RenderContractException("RENDER_VIEW_INSTANCE", entry.ObjectId.ToString());
            if (CubeCapture is { AfterViews: { } after } ordered &&
                ReadsLaterView(after, null))
                foreach (var instance in scene.Instances)
                {
                    string id = scene.Materials[instance.MaterialIndex].Id;
                    if (!IncludesCube(ordered, id, instance)) continue;
                    foreach (var input in readsByMaterial[id])
                        if (!input.UseFallback && viewOrder[input.ViewId] >= after)
                            throw new RenderContractException("THREE_CUBE_READ_ORDER",
                                $"CubeCamera.update reads {input.ViewId} via {id}/{input.SampleName}. Render that view before capture.");
                }
            for (int index = 0; index < Views.Count; index++)
            {
                var view = Views[index];
                if (view.Reflection is { } plane && !ContainsObject(plane.ObjectId))
                    throw new RenderContractException("RENDER_REFLECTOR_OBJECT", view.Id);
                if (!ReadsLaterView(index, view.ExcludeReaders ? view.Id : null))
                    continue;
                foreach (var instance in scene.Instances)
                {
                    string materialId = scene.Materials[instance.MaterialIndex].Id;
                    if (!readsByMaterial[materialId].Any()) continue;
                    if (!Includes(view, materialId, instance)) continue;
                    foreach (var input in readsByMaterial[materialId])
                        if (!input.UseFallback && viewOrder[input.ViewId] >= index)
                            throw new RenderContractException("RENDER_VIEW_READ_ORDER", $"{view.Id} samples {input.ViewId} via {materialId}");
                }
            }
            if (retained is not null) validatedLayouts.GetValue(retained, static _ => new());
        }
        var policy = scene.DeviceBudget;
        if (policy is null && Views.Count + OutputViews.Count + (CubeCapture is null ? 0 : 1) > DefaultViewCount)
            throw new RenderContractException("RENDER_VIEW_COUNT", $"Maximum {DefaultViewCount} without DeviceBudget.");
        RenderDeclarationBudget.Check(DeclarationBytes, policy?.InputBytes ?? RenderBudgetPolicy.DefaultInputBytes);
    }

    private uint LayersOf(ForwardInstance instance) =>
        layers.GetValueOrDefault(instance.ObjectId, instance.RetainedLayers ?? 1u);

    internal bool Includes(RenderView2D view, string materialId, ForwardInstance instance)
    {
        if (view.Reflection?.ObjectId == instance.ObjectId || (view.Layers & LayersOf(instance)) == 0) return false;
        if (view.ExcludeReaders && readsByMaterial.Contains(materialId))
            foreach (var input in readsByMaterial[materialId])
                if (input.ViewId == view.Id) return false;
        return true;
    }

    internal bool IncludesCube(RenderCubeCapture capture, string materialId, ForwardInstance instance)
    {
        if (capture.ExcludeObjectId == instance.ObjectId || (capture.Layers & LayersOf(instance)) == 0) return false;
        if (capture.AfterViews is not null) return true;
        if (readsByMaterial.Contains(materialId)) return false;
        for (int i = 0; i < CubeMaterialInputs.Count; i++)
            if (CubeMaterialInputs[i].MaterialId == materialId) return false;
        return true;
    }

    internal bool IncludesOutput(RenderOutputView output, ForwardInstance instance)
        => (output.Layers & LayersOf(instance)) != 0;

    internal bool IncludesMain(ForwardInstance instance)
        => MainLayers is not { } mask || (mask & LayersOf(instance)) != 0;

    // MaterialSamplerLayout reads only these fields of the material's view and cube inputs, in this
    // order. Equal routes give the same layout and the same sampler-resource checks for one binding.
    internal bool SameMaterialSamplerRoutes(string materialId, RenderViews other)
    {
        if (ReferenceEquals(this, other)) return true;
        using (var mine = readsByMaterial[materialId].GetEnumerator())
        using (var theirs = other.readsByMaterial[materialId].GetEnumerator())
        {
            while (mine.MoveNext())
            {
                if (!theirs.MoveNext()) return false;
                var a = mine.Current; var b = theirs.Current;
                if (a.SampleName != b.SampleName || a.Plane != b.Plane || a.Filter != b.Filter) return false;
            }
            if (theirs.MoveNext()) return false;
        }
        int index = 0;
        foreach (var input in CubeMaterialInputs)
        {
            if (input.MaterialId != materialId) continue;
            while (index < other.CubeMaterialInputs.Count && other.CubeMaterialInputs[index].MaterialId != materialId) index++;
            if (index == other.CubeMaterialInputs.Count || other.CubeMaterialInputs[index].SampleName != input.SampleName) return false;
            index++;
        }
        for (; index < other.CubeMaterialInputs.Count; index++)
            if (other.CubeMaterialInputs[index].MaterialId == materialId) return false;
        return true;
    }

    internal MaterialProgramBinding MaterialSamplerLayout(string materialId, ShaderProgram program, MaterialProgramBinding binding)
    {
        var cubeReaders = CubeMaterialInputs.Where(input => input.MaterialId == materialId).ToArray();
        if (!readsByMaterial[materialId].Any(input => input.SampleName is not null) && cubeReaders.Length == 0) return binding;
        var textures = new Dictionary<string, Texture2DAsset>(binding.Textures, StringComparer.Ordinal);
        var resources = MaterialShaderAuthoring.TextureResources(program);
        foreach (var input in readsByMaterial[materialId])
        {
            if (input.SampleName is not { } sample) continue;
            var semantic = input.Plane == RenderViewPlane.Color ? ShaderSemantic.LinearColor : ShaderSemantic.None;
            if (!resources.Any(resource => resource.Name == sample && resource.Kind == "texture2D" && resource.Semantic == semantic)
                || !textures.TryAdd(sample, SamplerLayout(input.Plane, input.Filter)))
                throw new RenderContractException("RENDER_VIEW_SAMPLE_BINDING", $"{materialId}/{sample} requires an unbound {semantic} sampler2D.");
            ValidateDepthFilter(program, sample, input.Plane, input.Filter);
        }
        // The standard descriptor ABI includes texture metadata. The native renderer overrides
        // these image descriptors with the produced images before recording any reader.
        var cubes = new Dictionary<string, TextureCubeAsset>(binding.Cubes, StringComparer.Ordinal);
        foreach (var input in cubeReaders)
            if (!resources.Any(resource => resource.Name == input.SampleName && resource.Kind == "textureCube" && resource.Semantic == ShaderSemantic.LinearColor)
                || !cubes.TryAdd(input.SampleName, CubeSamplerLayout))
                throw new RenderContractException("RENDER_CUBE_SAMPLE_BINDING", $"{materialId}/{input.SampleName} requires an unbound linear-color samplerCube.");
        return new MaterialProgramBinding(binding.ProgramId, binding.Uniforms, textures, binding.Lighting, cubes,
            binding.Shadows, binding.Fields, binding.DeviceBudget, binding.FieldExtentBudget);
    }

    private static bool SupportsFilter(RenderViewPlane plane, TextureFilter filter)
        => filter == TextureFilter.Nearest || (plane is RenderViewPlane.Color or RenderViewPlane.Depth) && filter == TextureFilter.Linear;

    internal static void ValidateDepthFilter(ShaderProgram program, string name, RenderViewPlane plane, TextureFilter? filter)
    {
        if (plane == RenderViewPlane.Depth && filter == TextureFilter.Linear && !ThreeDepthCompareSampling.Uses(program, name))
            throw new RenderContractException("THREE_DEPTH_COMPARE_SOURCE", $"Linear depth sampler '{name}' requires a comparison shader.")
                { Hint = "Use nearest for a raw depth read, or bind LessEqualCompare and read it with sampler2DShadow." };
    }

    private static bool StoresPlane(RenderView2D view, RenderViewPlane plane)
        => plane == RenderViewPlane.Depth ? view.RetainDepth : !view.DepthOnly;

    internal static Texture2DAsset SamplerLayout(RenderViewPlane plane, TextureFilter? filter = null) => plane switch
    {
        RenderViewPlane.Color when filter == TextureFilter.Linear => FilteredColorSlot,
        RenderViewPlane.Color => LinearColorSlot,
        RenderViewPlane.Depth when filter == TextureFilter.Linear => FilteredDepthSlot,
        RenderViewPlane.Depth => DepthSlot,
        _ => throw new RenderContractException("RENDER_VIEW_PLANE")
    };

    internal static TextureCubeAsset CubeSamplerLayout => CubeSlot.Value;

    internal static bool IsPostSamplerLayout(Texture2DAsset? asset)
        => asset is not null && (asset.ContentSha256 == DepthSlot.ContentSha256 || IsFilteredDepthSlot(asset) ||
            asset.ContentSha256 == LinearColorSlot.ContentSha256 || asset.ContentSha256 == FilteredColorSlot.ContentSha256);

    internal static bool IsFilteredDepthSlot(Texture2DAsset? asset)
        => asset?.ContentSha256 == FilteredDepthSlot.ContentSha256;

    internal static int AttachmentPixelBytes(RenderViewColorFormat format, RenderMsaaSamples msaa)
    {
        // Preserve the single-sample reservation (including possible HDR conversion and IDs).
        // MSAA adds exact-format raster color and depth. Only resolved images are sampled.
        int single = format switch
        {
            RenderViewColorFormat.Rgba16Float => 32,
            RenderViewColorFormat.Rgba8Unorm => 12,
            _ => 24
        };
        int color = format == RenderViewColorFormat.Rgba8Unorm ? 4 : format == RenderViewColorFormat.Rgba16Float ? 8 : 16;
        return single + (int)msaa * (color + 4);
    }

    internal long ValidateAttachments(int outputWidth, int outputHeight, int maxDimension, RenderBudgetPolicy? policy)
    {
        int maximum = policy is null ? Math.Min(DefaultMaxDimension, maxDimension) : maxDimension;
        long limit = policy is null ? DefaultAttachmentBytes : policy.NativeBytes - policy.ReservedInFlightBytes - policy.ReservedUploadBytes;
        long bytes = 0;
        foreach (var view in Views)
        {
            var (width, height) = view.Extent.Resolve(outputWidth, outputHeight);
            if (width > maximum || height > maximum)
                throw new RenderContractException("RENDER_VIEW_DIMENSION", $"{view.Id}: {width}x{height}, maximum {maximum}");
            int pixelBytes = checked(view.ColorCount * AttachmentPixelBytes(view.ColorFormat, view.Msaa));
            if ((long)width * height > (limit - bytes) / pixelBytes)
                throw new RenderContractException("RENDER_VIEW_ATTACHMENT_BUDGET", $"{view.Id}: maximum {limit} bytes");
            bytes += (long)width * height * pixelBytes;
        }
        if (CubeCapture is { } capture)
        {
            if (policy is null && (capture.FaceSize > RenderCubeCapture.DefaultMaximumFaceSize || !System.Numerics.BitOperations.IsPow2(capture.FaceSize)))
                throw new RenderContractException("RENDER_CUBE_FACE_SIZE", $"{capture.Id}: use a power of two up to {RenderCubeCapture.DefaultMaximumFaceSize} without a device budget.");
            long cubeBytes = capture.AttachmentBytes();
            if (cubeBytes > limit - bytes)
                throw new RenderContractException("RENDER_CUBE_ATTACHMENT_BUDGET", $"{capture.Id}: {cubeBytes}, remaining {limit - bytes}");
            bytes += cubeBytes;
        }
        return bytes;
    }
}
