using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One logical payload, counted once even when several runtime gates charge it.
/// BudgetIds identify existing byte checks, not ownership or allocation aliases.</summary>
public sealed record RenderResourceBudgetEntry(string Resource, string Category, int Width, int Height,
    long LogicalBytes, IReadOnlyList<string> BudgetIds, string Scope);

/// <summary>An existing CPU-side runtime byte gate. Different gates can use the same author cap
/// with different inputs; their UsedBytes must never be summed into a replacement gate.</summary>
public sealed record RenderResourceBudgetCheck(string Id, string ContractCode, long UsedBytes, long LimitBytes,
    string Scope)
{
    public long ExcessBytes => Math.Max(0, UsedBytes - LimitBytes);
    public bool IsWithinLimit => UsedBytes <= LimitBytes;
}

/// <summary>CPU preflight of known logical Plan payloads and existing runtime byte gates.
/// This is not total GPU residency, Vk allocation size, or proof of device/graph compatibility.</summary>
public sealed record RenderResourceBudgetInspection(int RenderWidth, int RenderHeight, int DepthBytes,
    long KnownLogicalPayloadBytes, IReadOnlyList<RenderResourceBudgetEntry> Entries,
    IReadOnlyList<RenderResourceBudgetCheck> Budgets, IReadOnlyList<string> Assumptions,
    IReadOnlyList<string> Exclusions)
{
    public bool IsWithinKnownByteLimits => Budgets.All(b => b.IsWithinLimit);
}

public sealed partial class ColorPipelinePlan
{
    public const string DeclaredStorageBudgetId = "storage-declarations";
    public const string GeometryStorageBudgetId = "storage-geometry-validation";
    public const string DeferredOwnedBudgetId = "deferred-owned";

    /// <summary>Resolve declared extents without creating a Device, loading files, drawing, or changing caps.
    /// Pass the same Material library as ForwardRenderer to account for Material-owned shadow maps and
    /// exact Deferred shadow borrowing. Null explicitly models no supplied Material library; unknown
    /// external/default Material resources are excluded. Frame-transient payloads remain logical and
    /// are not reduced by possible native reuse. Output-resolution/UI/presentation resources are excluded.</summary>
    public RenderResourceBudgetInspection InspectResourceBudget(int renderWidth, int renderHeight,
        int depthBytes = 4, MaterialProgramLibrary? materialPrograms = null)
    {
        if (renderWidth < 1 || renderHeight < 1 || depthBytes is not (2 or 4))
            throw new RenderContractException("RESOURCE_BUDGET_EXTENT");
        try { return InspectResourceBudgetCore(renderWidth, renderHeight, depthBytes, materialPrograms); }
        catch (OverflowException) { throw new RenderContractException("RESOURCE_BUDGET_OVERFLOW"); }
    }

    private RenderResourceBudgetInspection InspectResourceBudgetCore(int width, int height, int depthBytes,
        MaterialProgramLibrary? materialPrograms)
    {
        var entries = new List<RenderResourceBudgetEntry>();
        var checks = new List<RenderResourceBudgetCheck>();
        var assumptions = new List<string>
        {
            "Logical payload bytes before Vulkan alignment. Every declared FrameTransient buffer is counted; physical reuse is not predicted.",
            "History owns two RGBA32Float buffers in addition to its producer; current storage/deferred gates do not charge History.",
            "The two storage checks retain their existing separate input sets and share the declared cap; they are not merged."
        };
        if (materialPrograms is null) assumptions.Add("No MaterialProgramLibrary supplied: external/default Material shadow owners and temporal resources are not inferred.");
        else assumptions.Add("Material shadow ownership is modeled from the explicitly supplied MaterialProgramLibrary; per-Scene Material textures/uniforms remain excluded.");
        long Bytes(int w, int h, int stride) => checked((long)w * h * stride);
        void Add(string resource, string category, int w, int h, long bytes, string scope, params string[] budgets)
        {
            if (bytes < 0) throw new RenderContractException("RESOURCE_BUDGET_OVERFLOW");
            entries.Add(new(resource, category, w, h, bytes, Array.AsReadOnly(budgets), scope));
        }
        long Charged(string id) => entries.Where(e => e.BudgetIds.Contains(id)).Aggregate(0L, (sum, e) => checked(sum + e.LogicalBytes));
        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var buffer in buffers)
        {
            var e = buffer.Extent.Resolve(width, height);
            long bytes = Bytes(e.Width, e.Height, checked((int)buffer.Format * 4));
            sizes.Add(buffer.Resource, bytes);
            Add(buffer.Resource, "declared-storage", e.Width, e.Height, bytes,
                buffer.Format + "; " + buffer.Lifetime + "; declared logical bytes, without transient alias subtraction.",
                geometryInputs.Length == 0 ? [DeclaredStorageBudgetId] : [DeclaredStorageBudgetId, GeometryStorageBudgetId]);
        }
        foreach (var image in images)
        {
            var e = image.Extent.Resolve(width, height);
            if (image.RasterClear.HasValue)
            {
                Add(image.Resource, "raster-output", e.Width, e.Height, Bytes(e.Width, e.Height, image.RasterBytesPerPixel),
                    "Sampled Forward color attachment.", DeclaredStorageBudgetId);
                continue;
            }
            long bytes = Bytes(e.Width, e.Height, checked((int)image.Format * 4));
            Add(image.Resource, "authored-image", e.Width, e.Height, bytes, "Owned sampled image; source buffer remains separately owned.", DeclaredStorageBudgetId);
            Add("image-packing-buffer-" + image.Id, "image-packing", e.Width, e.Height, bytes, "Packing buffer has the image's channel count; no source alias.", DeclaredStorageBudgetId);
        }
        foreach (var history in histories)
        {
            var e = history.Extent.Resolve(width, height); long bytes = Bytes(e.Width, e.Height, 16);
            Add(history.Resource, "history-read", e.Width, e.Height, bytes, "Retained previous-completed RGBA32Float; no existing storage/deferred byte charge.");
            Add(history.NextResource, "history-write", e.Width, e.Height, bytes, "Independent next-completed RGBA32Float; swaps handles, not ownership.");
        }
        int index = 0;
        foreach (var input in geometryInputs)
        {
            var buffer = buffers.Single(b => b.Resource == input.ResourceId); var e = buffer.Extent.Resolve(width, height);
            Add("geometry-safe-vertices-" + index, "geometry-safe", e.Width, e.Height, sizes[input.ResourceId], "One safe copy per Mesh binding, even when producer resources match.", GeometryStorageBudgetId);
            Add("geometry-validation-flag-" + index, "geometry-guard", 0, 0, 16, "Existing device validation receipt.", GeometryStorageBudgetId);
            Add("geometry-validation-readback-" + index, "geometry-guard-readback", 0, 0, 16, "Existing host-visible receipt; included by the runtime's +32 byte check.", GeometryStorageBudgetId);
            index++;
        }
        if (UsesGeometryPreviousWorld)
            Add("geometry-previous-world-invalid", "geometry-previous-fallback", 0, 0,
                geometryInputs.Where(g => g.PreviousWorld is not null).Max(g => sizes[g.PreviousWorld!.ResourceId]),
                "One largest-PreviousWorld-sized invalid fallback shared across bindings.", GeometryStorageBudgetId);
        var latePass = passes.SingleOrDefault(p => p.PremultipliedLayer is not null||p.SortedAlphaLayer is not null);
        if (latePass is not null)
        {
            long bytes = Bytes(width, height, 16);
            Add("premultiplied-layer-scratch", "late-raster-image", width, height, bytes, "RGBA32Float scratch; borrows primary Depth/ObjectId with zero extra attachment bytes.", DeclaredStorageBudgetId);
            Add(latePass.Output, "late-raster-output", width, height, bytes, "Independent RGBA32Float output, counted once rather than again as a Color Pass.", DeclaredStorageBudgetId);
        }
        foreach (var pass in passes.Where(p => p.Kind != "image" && p.PremultipliedLayer is null && p.SortedAlphaLayer is null))
            foreach (string resource in pass.OutputResources.Where(r => !sizes.ContainsKey(r)))
                Add(resource, "color-pass-output", width, height, Bytes(width, height, 16), "RGBA32Float authored Color output; not charged by the existing storage/deferred byte gates.");
        checks.Add(new(DeclaredStorageBudgetId, "RENDER_BUFFER_MEMORY_BUDGET", Charged(DeclaredStorageBudgetId), StorageBufferBudget,
            "ForwardRenderer constructor: declared storage + authored image and packing + late scratch/output. Excludes Geometry validation and History."));
        if (geometryInputs.Length != 0)
            checks.Add(new(GeometryStorageBudgetId, "RENDER_GEOMETRY_MEMORY_BUDGET", Charged(GeometryStorageBudgetId), StorageBufferBudget,
                "ConfigureGeometryCompute: declared storage + safe copy and 32 bytes per Mesh + largest PreviousWorld fallback. Excludes authored images, late scratch/output and History."));

        var materialShadows = materialPrograms?.DeclaredShadows.Values.ToArray() ?? [];
        var genericShadows = passes.SelectMany(p => p.Samples.Values).Select(s => s.ShadowProducer).OfType<RenderDirectionalShadow>().ToArray();
        var shadowGroups = materialShadows.Concat(genericShadows).GroupBy(s => s.Id, StringComparer.Ordinal).ToArray();
        if (shadowGroups.Length > 1) throw new RenderContractException("RENDER_SHADOW_CAPACITY");
        if (shadowGroups.Any(g => g.Select(s => s.ContentSha256).Distinct(StringComparer.Ordinal).Count() != 1))
            throw new RenderContractException("COLOR_SHADOW_PRODUCER_REQUIRED");
        bool lateMaterialShadows = (UsesPremultipliedLayer||UsesSortedAlphaLayer) && materialPrograms?.Programs.Values.Any(p =>
            (MaterialShaderAuthoring.IsPremultiplied(p.Fragment)||MaterialShaderAuthoring.IsStraightAlpha(p.Fragment)) && MaterialShaderAuthoring.ShadowResources(p.Fragment).Length > 0) == true;
        void ShadowMaps(string prefix, RenderDirectionalShadow shadow, string? budget)
        {
            for (int i = 0; i < shadow.CascadeCount; i++)
            {
                int size = shadow.IsCascaded ? shadow.Cascades[i].Size : shadow.Size;
                string id = prefix + (shadow.IsCascaded ? "-cascade-" + shadow.Cascades[i].Id : "");
                Add(id, "shadow-depth", size, size, Bytes(size, size, depthBytes), "Owned depth map; exact borrowed maps are not counted again.", budget is null ? [] : [budget]);
                Add(id + "-frame", "shadow-frame", 0, 0, 208, "Existing per-map frame uniform.", budget is null ? [] : [budget]);
            }
        }
        bool BorrowsMaterialShadow(IReadOnlyDictionary<string, RenderGBufferPackage> programs, RenderGBufferLightingBinding binding, string sceneId)
        {
            if (binding.Shadows.Count == 0 || !(lateMaterialShadows || programs.Values.Any(p => MaterialShaderAuthoring.ShadowResources(p.Fragment).Length > 0))) return false;
            var shadow = binding.Shadows.Values.Single(); var owner = materialShadows.SingleOrDefault(s => s.Id == shadow.Id);
            if (owner is null) return false;
            if (shadow.SceneId != sceneId || !owner.HasSameLayout(shadow) || owner.ContentSha256 != shadow.ContentSha256)
                throw new RenderContractException("GBUFFER_LIGHTING_MATERIAL_SHADOW_SHARED_REQUIRED");
            return true;
        }
        void Raster(string prefix, RenderGBufferLayout layout)
        {
            foreach (var attachment in layout.Attachments)
                Add(prefix + "-" + attachment.Id, "deferred-attachment", width, height, Bytes(width, height, attachment.BytesPerPixel), attachment.Format, DeferredOwnedBudgetId);
            Add(prefix + "-objectId", "deferred-object-id", width, height, Bytes(width, height, 4), "R32_UINT.", DeferredOwnedBudgetId);
            Add(prefix + "-depth", "deferred-depth", width, height, Bytes(width, height, depthBytes), "Caller-selected 2/4-byte depth contract.", DeferredOwnedBudgetId);
        }
        void Lighting(string prefix, string output, RenderGBufferLightingBinding binding, bool ownMaps)
        {
            Add(output, "deferred-hdr", width, height, Bytes(width, height, 16), "Owned lighting output; extracted/output/layer handles are aliases of this one buffer.", DeferredOwnedBudgetId);
            Add(prefix + "-view", "deferred-view", 0, 0, 176, "Existing lighting View uniform.", DeferredOwnedBudgetId);
            Add(prefix + "-parameters", "deferred-parameters", 0, 0, 320, "Existing lighting parameters.", DeferredOwnedBudgetId);
            if (binding.Lighting is not null) Add(prefix + "-lights", "deferred-lights", 0, 0, 1040, "Existing Light uniform.", DeferredOwnedBudgetId);
            foreach (var cube in binding.Cubes)
                Add(prefix + "-cube-" + cube.Key, "deferred-cube", cube.Value.Size, cube.Value.Size, cube.Value.LogicalBytes, "Per-producer owned Cube including its declared mips/faces; no cross-producer deduplication.", DeferredOwnedBudgetId);
            foreach (var shadow in binding.Shadows.Values)
            {
                Add(prefix + "-shadow-metadata-" + shadow.Id, "shadow-metadata", 0, 0, shadow.MetadataBytes, "Metadata remains owned even when maps are borrowed.", DeferredOwnedBudgetId);
                if (ownMaps) ShadowMaps(prefix + "-shadow-" + shadow.Id, shadow, DeferredOwnedBudgetId);
            }
        }
        if (Deferred is { } deferred)
        {
            Raster("gbuffer-" + deferred.Id, deferred.Layout);
            Lighting("gbuffer-lighting-" + deferred.Id, "extracted", deferred.Binding,
                !BorrowsMaterialShadow(deferred.GeometryPrograms, deferred.Binding, deferred.SceneId));
            foreach (var output in deferred.Outputs.Values.OrderBy(o => o.Id, StringComparer.Ordinal))
                Lighting(output.ProducerId, output.ResourceId, output.Binding, false); // maps shared with primary lighting
            foreach (var layer in deferred.Layers.Values.OrderBy(l => l.Id, StringComparer.Ordinal))
            {
                Raster("gbuffer-" + layer.ProducerId, layer.Package.Layout);
                Lighting(layer.ProducerId, layer.ColorResourceId, layer.Binding,
                    !BorrowsMaterialShadow(layer.GeometryPrograms ?? deferred.GeometryPrograms, layer.Binding, deferred.SceneId));
            }
            if (deferred.Layers.Count != 0) Add("deferred-layer-frame", "deferred-layer-frame", 0, 0, 208, "Existing shared layer frame uniform.", DeferredOwnedBudgetId);
            bool temporal = UsesTransparentTemporalInputs || materialPrograms?.Programs.Values.Any(p => MaterialShaderAuthoring.IsTemporal(p.Fragment)) == true;
            bool surface = temporal || passes.Any(p => p.Shader is not null && RenderSurfaceSampling.RequiresSurface(p.Shader.Program));
            bool guideImage = temporal || passes.Any(p => p.Shader is not null && RenderSurfaceSampling.RequiresImage(p.Shader.Program));
            if (surface && deferred.GuideStorage == RenderDeferredGuideStorage.Decoded)
            {
                Add("deferred-guide-buffer", "deferred-guide-buffer", width, height, Bytes(width, height, 16), "Decoded guide producer output.", DeferredOwnedBudgetId);
                Add("deferred-guide-view", "deferred-guide-view", 0, 0, 176, "Guide producer View uniform.", DeferredOwnedBudgetId);
                Add("deferred-guide-parameters", "deferred-guide-parameters", 0, 0, 320, "Guide producer parameters.", DeferredOwnedBudgetId);
                if (guideImage) Add("surface-data", "deferred-guide-image", width, height, Bytes(width, height, 16), "Optional decoded guide image copy.", DeferredOwnedBudgetId);
            }
            else if (surface) assumptions.Add("GBufferImage guides alias one primary G-buffer attachment; no decoded guide buffer/image bytes added.");
            foreach (var shadow in materialShadows) ShadowMaps("directional-shadow-" + shadow.Id, shadow, DeferredOwnedBudgetId);
            checks.Add(new(DeferredOwnedBudgetId, "DEFERRED_MEMORY_BUDGET", Charged(DeferredOwnedBudgetId), deferred.MemoryBudget,
                "Dedicated G-buffer/HDR, lighting uniforms/Cubes/shadows, outputs, layers and requested decoded guides; exact Material-owned shadow borrowing is applied from supplied context. Post, History and generated-geometry safe copies are separate."));
        }
        else
        {
            Add("extracted", "forward-extracted", width, height, Bytes(width, height, 16), "Forward HDR extraction buffer; Forward attachments and frame resources are excluded.");
            foreach (var group in shadowGroups) ShadowMaps("directional-shadow-" + group.Key, group.First(), null);
        }
        long total = entries.Aggregate(0L, (sum, e) => checked(sum + e.LogicalBytes));
        if(ResourceProfile==RenderResourceProfile.DeviceBudget)checks.Add(new("device-budget-logical","DEVICE_BUDGET_LOGICAL",total,checked(BudgetPolicy.NativeBytes-BudgetPolicy.ReservedInFlightBytes-BudgetPolicy.ReservedUploadBytes),"重複を除いた既知の論理payload。実native確保、旧owner、stagingは実行時に別検査する。"));
        string[] exclusions =
        [
            "Not total GPU residency: Vulkan allocation alignment/padding, driver memory, pipelines, descriptor/command/query pools, allocator overhead and shared-memory backing are unknown.",
            "Scene mesh/index/instance data, Material textures/Cubes/uniforms, default Material temporal resources, motion tables and finite-validation products not enumerated above are excluded.",
            "Output-resolution scale/UI/packed buffers, presentation/Swapchain/shared-image slots, base Forward attachments, neural inference and upload staging are excluded.",
            "History seed/reset staging, diagnostic Capture/readback, candidate/reload overlap and any runtime high-water retained scratch are excluded.",
            "Physical transient-buffer sharing is not subtracted. KnownLogicalPayloadBytes is a logical inventory, not an allocated or resident byte total.",
            "Device limits, pass/resource graph capacity, shader products, Scene correspondence and numeric validity require their existing separate preflights."
        ];
        return new(width, height, depthBytes, total, entries.AsReadOnly(), checks.AsReadOnly(), assumptions.AsReadOnly(), Array.AsReadOnly(exclusions));
    }
}
