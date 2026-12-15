using Engine.Rendering;
using System.Numerics;

namespace Engine.Rendering.Vulkan;

public sealed partial class ColorPipelineBuilder
{
    public const int MaximumGlslStepsPerFrame = 8;
    internal const string FieldCapacityHint = "Standard supports 4 material fields per program and 32 per plan. Pack values into RGBA channels or use the supported DeviceBudget material ABI.";
    internal const string PassCapacityHint = "Pack compatible outputs into RGBA channels to reduce passes. DeviceBudget uses bounded declaration bytes and device limits.";
    internal const string SampleCapacityHint = "Pack compatible values into RGBA channels. The current sampled-asset limit also applies with DeviceBudget.";

    /// <summary>Declare a retained, fixed-size numerical target for a CompilePass Compute program.</summary>
    /// <remarks>The optional previous-frame sampler reads this target's own NumericHistory, cleared to the initial value on a cold frame.</remarks>
    public RenderStorageBuffer GlslTarget(string id, int width, int height, RenderBufferFormat format = RenderBufferFormat.Rgba32Float,
        string? previousFrame = null, Vector4 initial = default)
        => GlslTarget(id,width,height,TextureFilter.Nearest,TextureAddress.Clamp,format,previousFrame,initial);

    /// <summary>Declare a numerical target with a full mip chain.</summary>
    public RenderStorageBuffer GlslTarget(string id, int width, int height, TextureMipFilter mipFilter,
        RenderBufferFormat format = RenderBufferFormat.Rgba32Float, string? previousFrame = null, Vector4 initial = default)
        => GlslTarget(id,width,height,TextureFilter.Nearest,TextureAddress.Clamp,mipFilter,format,previousFrame,initial);

    /// <summary>Declare a target and its named skeleton post sampler's filter and address mode.</summary>
    public RenderStorageBuffer GlslTarget(string id, int width, int height, TextureFilter filter,
        TextureAddress address = TextureAddress.Clamp, RenderBufferFormat format = RenderBufferFormat.Rgba32Float,
        string? previousFrame = null, Vector4 initial = default)
        => GlslTarget(id,width,height,filter,address,TextureMipFilter.None,format,previousFrame,initial);

    public RenderStorageBuffer GlslTarget(string id, int width, int height, TextureFilter filter, TextureAddress address,
        TextureMipFilter mipFilter, RenderBufferFormat format = RenderBufferFormat.Rgba32Float,
        string? previousFrame = null, Vector4 initial = default)
    {
        if (!Enum.IsDefined(filter) || !Enum.IsDefined(address) || !Enum.IsDefined(mipFilter))
            throw new RenderContractException("GLSL_TARGET_SAMPLER", "Choose nearest or linear and clamp or repeat for GLSL target sampling.");
        if (format is not (RenderBufferFormat.Rgba32Float or RenderBufferFormat.Rgba16Float))
            throw new RenderContractException("GLSL_TARGET_FORMAT", "GLSL targets use RGBA32F or RGBA16F.");
        if (width < 1 || height < 1)
            throw new RenderContractException("RENDER_BUFFER_EXTENT", "Declare a positive fixed width and height for the GLSL target.");
        if (previousFrame is not null && !ShaderTypes.Identifier(previousFrame))
            throw new RenderContractException("GLSL_PASS_PREVIOUS_SAMPLER_NAME", "Declare a GLSL sampler identifier for the previous frame.");
        if (format == RenderBufferFormat.Rgba16Float && previousFrame is not null)
            RenderDataTextureDefinition.ValidateValues(1, 1, [initial.X, initial.Y, initial.Z, initial.W], format);
        if (mipFilter != TextureMipFilter.None)
            deviceBudget?.ValidateInput(NumericTextureStorage.Bytes(width,height,format,mipFilter));
        var output = DeclareStorageBuffer(id, new(width, height), RenderBufferUsage.All, RenderResourceLifetime.Retained, format, numericTexture:true);
        output.IsDeclaredGlslTarget = true;
        output.MipFilter = mipFilter;
        output.GlslPostFilter = filter;
        output.GlslPostAddress = address;
        if (previousFrame is not null)
        {
            output.PreviousFrame = NumericHistory(id, output.Extent, initial);
            output.PreviousFrame.Format = format;
            output.PreviousFrameSampler = previousFrame;
        }
        return output;
    }

    private static void RequireGlslTargetLayout(RenderStorageBuffer output)
    {
        if (output.Format is not (RenderBufferFormat.Rgba32Float or RenderBufferFormat.Rgba16Float))
            throw new RenderContractException("GLSL_TARGET_FORMAT", "GLSL targets use RGBA32F or RGBA16F.");
        if (output.Extent.LayerRows != 0 || (output.PostRasterGlsl || output.Extent.Width == 0
            ? output.Lifetime != RenderResourceLifetime.FrameTransient : output.Lifetime != RenderResourceLifetime.Retained))
            throw new RenderContractException("GLSL_TARGET_LAYOUT", "Use a fixed retained GlslTarget or a frame-transient GlslScreenTarget.");
    }

    /// <summary>Declare a frame-transient GLSL target drawn after the main Forward raster.
    /// Each axis rounds up after division by 2^renderLevel. Level 1 is half resolution.</summary>
    public RenderStorageBuffer GlslScreenTarget(string id, int renderLevel,
        TextureFilter filter = TextureFilter.Nearest, RenderBufferFormat format = RenderBufferFormat.Rgba32Float)
    {
        if (!Enum.IsDefined(filter))
            throw new RenderContractException("GLSL_TARGET_SAMPLER", "Choose nearest or linear for GLSL target sampling.");
        if (format is not (RenderBufferFormat.Rgba32Float or RenderBufferFormat.Rgba16Float))
            throw new RenderContractException("GLSL_TARGET_FORMAT", "GLSL targets use RGBA32F or RGBA16F.");
        var output = DeclareStorageBuffer(id, RenderBufferExtent.RenderLevel(renderLevel), RenderBufferUsage.All,
            RenderResourceLifetime.FrameTransient, format, numericTexture: true);
        output.IsDeclaredGlslTarget = true;
        output.GlslPostFilter = filter;
        return output;
    }

    // A post-raster GLSL pass can also use a fixed destination or match a floor-divided viewport.
    internal RenderStorageBuffer GlslPostTarget(string id, RenderBufferExtent extent, RenderBufferFormat format,
        TextureMipFilter mipFilter = TextureMipFilter.None)
    {
        var output = DeclareStorageBuffer(id, extent with { RoundRenderLevelDown = extent.Width == 0 },
            RenderBufferUsage.All, RenderResourceLifetime.FrameTransient, format, numericTexture: true);
        output.PostRasterGlsl = output.IsDeclaredGlslTarget = true;
        output.MipFilter = mipFilter;
        if (mipFilter != TextureMipFilter.None && extent.Width > 0)
            deviceBudget?.ValidateInput(NumericTextureStorage.Bytes(extent.Width, extent.Height, format, mipFilter));
        RequireGlslTargetLayout(output);
        return output;
    }

    private static IReadOnlyDictionary<string, ColorSampleBinding>? GlslHistorySamples(ShaderProgram program, RenderStorageBuffer target,
        IReadOnlyDictionary<string, ColorSampleBinding>? samples, bool expanded)
    {
        if (target.PreviousFrameSampler is not { } name) return samples;
        if (!program.Resources.Any(resource => resource.Name == name && resource.Kind == "storageBuffer"))
            throw new RenderContractException("GLSL_PASS_PREVIOUS_SAMPLER_REQUIRED", "Bind and sample " + name + " in CompilePass.");
        if (samples?.TryGetValue(name, out var binding) == true)
        {
            if (!expanded && !ReferenceEquals(binding?.HistoryHandle, target.PreviousFrame))
                throw new RenderContractException("GLSL_PASS_PREVIOUS_SAMPLER_OWNED", "The GLSL target owns the previous-frame binding " + name + ".");
            return samples;
        }
        var supplied = samples?.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal) ?? new(StringComparer.Ordinal);
        supplied.Add(name, ColorSampleBinding.NumericHistory(target.PreviousFrame!));
        return supplied;
    }

    public void ComputeGlslSteps(string id, PostShaderPackage package, RenderStorageBuffer output, int steps,
        IReadOnlyDictionary<string, float[]>? uniforms = null, IReadOnlyDictionary<string, ColorSampleBinding>? samples = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        OwnBuffer(output, RenderBufferUsage.StorageWrite);
        if (steps is < 1 or > MaximumGlslStepsPerFrame)
            throw new RenderContractException("GLSL_PASS_STEP_LIMIT", $"Choose 1–{MaximumGlslStepsPerFrame} dispatches per frame.");
        if (!package.Program.IsGlslPass || package.Program.ComputePairOutputs is not null || !output.IsDeclaredGlslTarget
            || output.PreviousFrame is not { } history || output.PreviousFrameSampler is not { } sampler
            || !package.Program.Resources.Any(resource => resource.Name == sampler && resource.Kind == "storageBuffer"))
            throw new RenderContractException("GLSL_PASS_STEP_TARGET", "Use a single-output CompilePass and a GlslTarget with its previous-frame sampler.");
        if (steps == 1) { Compute(id, package, output, uniforms, samples); return; }
        if (output.MipFilter != TextureMipFilter.None)
            throw new RenderContractException("GLSL_PASS_STEP_MIP", "Use a numerical target without mipmaps for repeated steps.");
        var bindings = samples?.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal) ?? new(StringComparer.Ordinal);
        if (!bindings.TryGetValue(sampler, out var prior)) prior = ColorSampleBinding.NumericHistory(history);
        if (!ReferenceEquals(prior.HistoryHandle, history))
            throw new RenderContractException("GLSL_PASS_PREVIOUS_SAMPLER_OWNED", "Bind the target's own history or omit its binding.");
        var ids = Enumerable.Range(1, steps - 1).Select(step => GlslStepId(id, step)).ToArray();
        if (!ValidId(id) || ids.Any(step => !ValidId(step) || buffers.ContainsKey(step) || this.ids.Contains(step)) || this.ids.Contains(id))
            throw new RenderContractException("GLSL_PASS_STEP_ID", "Choose a short unique pass identifier with room for the -step-N suffix.");
        if (buffers.Count + ids.Length > BufferCapacity || passes.Count + steps > PassCapacity)
            throw new RenderContractException("GLSL_PASS_STEP_CAPACITY", "Reduce the dispatch count or use an explicit device budget; intermediate targets and dispatches count toward the plan.");
        for (int iteration = 0; iteration < steps; iteration++)
        {
            bool final = iteration == steps - 1;
            string passId = final ? id : ids[iteration];
            var destination = final ? output : GlslTarget(passId, output.Extent.Width, output.Extent.Height, output.Format);
            bindings[sampler] = prior;
            ComputeCore(passId, package, destination, RenderComputeUpdateMode.EveryFrame, uniforms, bindings, null, expandedHistoryStep: true);
            if (!final) prior = ColorSampleBinding.Buffer(destination, prior.Filter, prior.Address);
        }
    }

    internal static string GlslStepId(string id, int step) => FormattableString.Invariant($"{id}-step-{step}");

    public void ComputeGlslSteps(string id, PostShaderPackage package, RenderComputeOutputBinding first, RenderComputeOutputBinding second, int steps,
        IReadOnlyDictionary<string, float[]>? uniforms = null, IReadOnlyDictionary<string, ColorSampleBinding>? samples = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        if (steps is < 1 or > MaximumGlslStepsPerFrame)
            throw new RenderContractException("GLSL_PASS_STEP_LIMIT", $"Choose 1–{MaximumGlslStepsPerFrame} dispatches per frame.");
        if (!package.Program.IsGlslPass || package.Program.ComputePairOutputs is null || !first.Buffer.IsDeclaredGlslTarget || !second.Buffer.IsDeclaredGlslTarget
            || first.Buffer.PreviousFrameSampler is not { } firstSampler || second.Buffer.PreviousFrameSampler is not { } secondSampler || firstSampler == secondSampler
            || first.Buffer.NumericLayout.IsExtended || second.Buffer.NumericLayout.IsExtended)
            throw new RenderContractException("GLSL_PASS_STEP_TARGET", "Use CompilePassPair and two RGBA32F GLSL targets, each with a differently named previous-frame sampler.");
        if (steps == 1) { ComputePair(id, package, first, second, uniforms: uniforms, samples: samples); return; }
        var prepared = GlslHistorySamples(package.Program, first.Buffer, samples, false);
        var bindings = GlslHistorySamples(package.Program, second.Buffer, prepared, false)!.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var ids = Enumerable.Range(1, steps - 1).Select(step => GlslStepId(id, step)).ToArray();
        if (!ValidId(id) || this.ids.Contains(id) || ids.Any(step => !ValidId(step + "-aux") || buffers.ContainsKey(step) || buffers.ContainsKey(step + "-aux") || this.ids.Contains(step)))
            throw new RenderContractException("GLSL_PASS_STEP_ID", "Choose a short unique pass identifier with room for the -step-N-aux suffix.");
        if (buffers.Count + ids.Length * 2 > BufferCapacity || passes.Count + steps > PassCapacity)
            throw new RenderContractException("GLSL_PASS_STEP_CAPACITY", "Each intermediate dispatch requires two storage targets; reduce the count or use an explicit device budget.");
        for (int iteration = 0; iteration < steps; iteration++)
        {
            bool final = iteration == steps - 1;
            string passId = final ? id : ids[iteration];
            var lead = final ? first : first with { Buffer = GlslTarget(passId, first.Buffer.Extent.Width, first.Buffer.Extent.Height) };
            var trail = final ? second : second with { Buffer = GlslTarget(passId + "-aux", second.Buffer.Extent.Width, second.Buffer.Extent.Height) };
            ComputePairCore(passId, package, lead, trail, RenderComputeUpdateMode.EveryFrame, uniforms, bindings, true);
            if (final) continue;
            bindings[firstSampler] = ColorSampleBinding.Buffer(lead.Buffer, bindings[firstSampler].Filter, bindings[firstSampler].Address);
            bindings[secondSampler] = ColorSampleBinding.Buffer(trail.Buffer, bindings[secondSampler].Filter, bindings[secondSampler].Address);
        }
    }

    internal ColorSampleBinding? FindGlslPostSample(string name)
    {
        if (!buffers.TryGetValue(name, out var buffer)) return null;
        if (buffer.DataTexture is not null) return ColorSampleBinding.DataTexture(buffer);
        return passes.Any(p => p.Writes(buffer.ResourceId) && p.Shader?.Program.IsGlslPass == true)
            ? ColorSampleBinding.Buffer(buffer, buffer.GlslPostFilter, buffer.GlslPostAddress) : null;
    }
}

public sealed partial class ColorPipelinePlan
{
    private readonly HashSet<string> glslPrepassIds;
    internal IReadOnlySet<string> GlslPrepassIds => glslPrepassIds;
    internal bool UsesGlslPasses => glslPrepassIds.Count != 0 || UsesGlslScreenPasses;
    internal bool UsesGlslScreenPasses { get; private set; }
    internal HashSet<string> ViewReaderPasses { get; } = new(StringComparer.Ordinal);
    internal HashSet<string> ViewDependentResources { get; } = new(StringComparer.Ordinal);
    internal bool UsesOrderedGlslPostPasses => buffers.Any(buffer => buffer.PostRasterGlsl);

    internal void ValidateGlslScreenTarget(string target, RenderMsaaSamples msaa, bool deferred)
    {
        if (UsesGlslScreenPasses && (target != "windows" || deferred))
            throw new RenderContractException("GLSL_SCREEN_TARGET_UNSUPPORTED",
                "GlslScreenTarget requires Windows Vulkan Forward. Current target: " + target
                + (deferred ? " Deferred" : " Forward") + ", MSAA " + msaa + ".");
    }

    internal bool IsGlslVertexFieldSource(string resource)
        => buffers.Any(b=>b.Resource==resource&&b.DataTexture is not null) ||
            passes.Any(p=>p.Writes(resource)&&glslPrepassIds.Contains(p.Id));

    private (ColorPassDefinition[] Passes, HashSet<string> Prepasses) OrderGlslPasses(ColorPassDefinition[] definitions)
    {
        var ordered = buffers.Where(buffer => buffer.PostRasterGlsl).Select(buffer => buffer.Resource).ToHashSet(StringComparer.Ordinal);
        var shaders = definitions.Where(p => p.Shader?.Program.IsGlslPass == true && !ordered.Contains(p.Output)).ToArray();
        var prepasses = new HashSet<string>(StringComparer.Ordinal);
        UsesGlslScreenPasses = ordered.Count != 0;
        if (shaders.Length == 0) return (definitions, prepasses);

        var graphResources = new Dictionary<string, GraphResource>(StringComparer.Ordinal);
        var producers = shaders.SelectMany(pass => pass.OutputResources.Select(resource => (resource, pass)))
            .ToDictionary(pair => pair.resource, pair => pair.pass, StringComparer.Ordinal);
        var screenPasses = buffers.Where(buffer => buffer.Extent.Width == 0 && producers.ContainsKey(buffer.Resource))
            .Select(buffer => producers[buffer.Resource].Id).ToHashSet(StringComparer.Ordinal);
        UsesGlslScreenPasses |= screenPasses.Count != 0;
        var dataTextures = buffers.Where(b => b.DataTexture is not null).Select(b => b.Resource).ToHashSet(StringComparer.Ordinal);
        var graphPasses = new List<GraphPass>(shaders.Length);
        foreach (var pass in shaders)
        {
            bool screen = screenPasses.Contains(pass.Id);
            if (!screen) prepasses.Add(pass.Id);
            var accesses = new List<GraphAccess>();
            foreach (var output in pass.OutputResources)
            {
                graphResources.TryAdd(output, new(output, "buffer", "float32", false, null));
                accesses.Add(new(output, "compute-write"));
            }
            foreach (var (sampleName, sample) in pass.Samples.DistinctBy(binding => binding.Value.Resource))
            {
                string resource = sample.Resource;
                if (!screen && RenderViews.IsPostSamplerLayout(sample.Asset))
                {
                    if (pass.UpdateMode != RenderComputeUpdateMode.EveryFrame)
                        throw new RenderContractException("RENDER_COMPUTE_REUSE_FRAME_RESOURCE", pass.Id + "/" + sampleName);
                    ViewReaderPasses.Add(pass.Id);
                    continue; // RenderViews binds this slot and publishes its attachment before the dispatch.
                }
                if (screen && (sample is { Kind: "depth2D", DepthProducer: null } || sample.ForwardShadowLightId is not null))
                    continue; // The final render graph owns dependencies on main depth and the Forward shadow maps.
                if (sample.HistoryHandle is {} history)
                {
                    // 2026-12-09 (user decision): a GLSL pass may read the previous frame of any retained GLSL target
                    // written by a GLSL pass of this plan, not only its own. StoreHistory keeps format and extent equal.
                    if (history.ColorSpace != ShaderSemantic.None || !histories.Any(h => h.Resource == resource
                        && (pass.Writes(h.Source) || IsOwnedStepChain(shaders, pass, sampleName, sample, h)
                            || shaders.Any(writer => writer.Writes(h.Source) && !screenPasses.Contains(writer.Id)))))
                        throw new RenderContractException("GLSL_PASS_HISTORY_OWNER", "A GLSL pass can sample only the NumericHistory stored from a fixed GLSL target written in the same plan.");
                    graphResources.TryAdd(resource, new(resource, "buffer", "float32", true, null) { InitialAccess = "transfer-write" });
                }
                else if (dataTextures.Contains(resource))
                    graphResources.TryAdd(resource, new(resource, "buffer", "float32", true, null) { InitialAccess = "transfer-write" });
                else if (producers.TryGetValue(resource, out var producer))
                {
                    if (!screen && screenPasses.Contains(producer.Id))
                        throw new RenderContractException("GLSL_SCREEN_TARGET_STAGE", "A GLSL prepass cannot read the post-raster target " + resource + ".");
                    if (pass.UpdateMode == RenderComputeUpdateMode.WhenInputsChange && producer.UpdateMode != RenderComputeUpdateMode.WhenInputsChange)
                        throw new RenderContractException("RENDER_COMPUTE_REUSE_FRAME_RESOURCE: " + resource + "/storageBuffer");
                    graphResources.TryAdd(resource, new(resource, "buffer", "float32", false, null));
                }
                else
                    throw new RenderContractException("GLSL_PASS_SAMPLE_RESOURCE", "GLSL prepasses read other GLSL targets, CPU data textures or their own previous frame. Invalid source " + resource + ".");
                accesses.Add(new(resource, "compute-read"));
            }
            graphPasses.Add(new(pass.Id, pass.Id, accesses.ToArray(), [], "CompilePass", pass.Shader!.Manifest.BinarySha256));
        }

        var capacity = RenderResourceLimits.GraphCapacity(ResourceProfile);
        var graph = RenderGraphCompiler.Compile(new(graphResources.Values.ToArray(), graphPasses.ToArray()),
            capacity, BudgetPolicy.InputBytes, allowForwardReads:true);
        var byId = shaders.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var sorted = graph.Passes.Select(p => byId[p.Id]).ToArray();
        if (ViewReaderPasses.Count != 0)
            foreach (var pass in sorted)
                if (prepasses.Contains(pass.Id) && (ViewReaderPasses.Contains(pass.Id) ||
                    pass.Samples.Values.Any(sample => ViewDependentResources.Contains(sample.Resource))))
                    ViewDependentResources.UnionWith(pass.OutputResources);
        return (sorted.Concat(definitions.Where(p => !byId.ContainsKey(p.Id))).ToArray(), prepasses);
    }

    private static bool IsOwnedStepChain(ColorPassDefinition[] shaders, ColorPassDefinition first, string sampler,
        ColorSampleBinding historyBinding, ColorHistoryDefinition history)
    {
        var final = shaders.SingleOrDefault(pass => pass.Writes(history.Source));
        if (final is null || first.Id != ColorPipelineBuilder.GlslStepId(final.Id, 1) || first.UpdateMode != RenderComputeUpdateMode.EveryFrame) return false;
        int channel = Array.IndexOf(final.OutputResources, history.Source);
        int count = final.OutputResources.Length;
        if (first.OutputResources.Length != count || first.Samples.Count(binding => binding.Value.HistoryHandle is not null) != count) return false;
        var previous = first;
        for (int step = 2; step <= ColorPipelineBuilder.MaximumGlslStepsPerFrame; step++)
        {
            var candidates = shaders.Where(pass => pass.Samples.TryGetValue(sampler, out var binding) && binding.BufferProducer is { } buffer
                && buffer.ResourceId == previous.OutputResources[channel] && buffer.Extent == history.Extent && buffer.Format == history.Format
                && binding.Filter == historyBinding.Filter && binding.Address == historyBinding.Address).ToArray();
            if (candidates.Length != 1) return false;
            var next = candidates[0];
            if (next.Id != ColorPipelineBuilder.GlslStepId(final.Id, step) && next != final
                || next.OutputResources.Length != count || next.UpdateMode != RenderComputeUpdateMode.EveryFrame
                || next.Shader!.Program.IrSha256 != first.Shader!.Program.IrSha256) return false;
            if (next == final) return true;
            previous = next;
        }
        return false;
    }
}

public sealed partial class RenderAuthoringComposer
{
    public void ComputeGlslSteps(string id, RenderStorageBuffer output, RenderShaderDefinition shader, int steps)
    {
        Subject = "pass:user-" + id;
        ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind != RenderShaderKind.Compute || shader.HistoryClockUniforms.Count != 0 || shader.NumericHistoryInputUniforms.Count != 0)
            throw new RenderContractException("GLSL_PASS_STEP_UNIFORMS", "Use authored values shared by all steps, without automatic frame-history uniforms.");
        CaptureShader(Subject, shader.Program, shader.Samples, shader.BudgetSource);
        ValidateSampleShadows(shader);
        var package = cooker.Cook(shader, output, cancellation).Package;
        Resources.ComputeGlslSteps(id, package, output, steps, shader.Uniforms, shader.Samples);
    }

    public void ComputeGlslSteps(string id, RenderComputeOutputBinding first, RenderComputeOutputBinding second, RenderShaderDefinition shader, int steps)
    {
        Subject = "pass:user-" + id;
        ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind != RenderShaderKind.Compute || shader.HistoryClockUniforms.Count != 0 || shader.NumericHistoryInputUniforms.Count != 0)
            throw new RenderContractException("GLSL_PASS_STEP_UNIFORMS", "Use authored values shared by all steps, without automatic frame-history uniforms.");
        CaptureShader(Subject, shader.Program, shader.Samples, shader.BudgetSource);
        ValidateSampleShadows(shader);
        var package = cooker.Cook(shader, RenderBufferFormat.Rgba32Float, cancellation).Package;
        Resources.ComputeGlslSteps(id, package, first, second, steps, shader.Uniforms, shader.Samples);
    }
}
