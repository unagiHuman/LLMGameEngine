using Engine.Rendering;
using System.Numerics;

namespace Engine.Rendering.Vulkan;

public sealed partial class ColorPipelineBuilder
{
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
        if (output.Extent.Width == 0 || output.Extent.LayerRows != 0 || output.Lifetime != RenderResourceLifetime.Retained)
            throw new RenderContractException("GLSL_TARGET_LAYOUT", "Declare a fixed, retained 2D GLSL target. See ColorPipelineBuilder.GlslTarget.");
    }

    internal ColorSampleBinding? FindGlslPostSample(string name)
    {
        if (!buffers.TryGetValue(name, out var buffer)) return null;
        if (buffer.DataTexture is not null) return ColorSampleBinding.DataTexture(buffer);
        return passes.Any(p => p.Output == buffer.ResourceId && p.Shader?.Program.IsGlslPass == true)
            ? ColorSampleBinding.Buffer(buffer, buffer.GlslPostFilter, buffer.GlslPostAddress) : null;
    }
}

public sealed partial class ColorPipelinePlan
{
    private readonly HashSet<string> glslPrepassIds;
    internal IReadOnlySet<string> GlslPrepassIds => glslPrepassIds;
    internal bool UsesGlslPasses => glslPrepassIds.Count != 0;

    internal bool IsGlslVertexFieldSource(string resource)
        => buffers.Any(b=>b.Resource==resource&&b.DataTexture is not null) ||
            passes.Any(p=>p.Output==resource&&p.Shader?.Program.IsGlslPass==true);

    private (ColorPassDefinition[] Passes, HashSet<string> Prepasses) OrderGlslPasses(ColorPassDefinition[] definitions)
    {
        var shaders = definitions.Where(p => p.Shader?.Program.IsGlslPass == true).ToArray();
        var prepasses = new HashSet<string>(StringComparer.Ordinal);
        if (shaders.Length == 0) return (definitions, prepasses);

        var graphResources = new Dictionary<string, GraphResource>(StringComparer.Ordinal);
        var producers = shaders.ToDictionary(p => p.Output, StringComparer.Ordinal);
        var dataTextures = buffers.Where(b => b.DataTexture is not null).Select(b => b.Resource).ToHashSet(StringComparer.Ordinal);
        var graphPasses = new List<GraphPass>(shaders.Length);
        foreach (var pass in shaders)
        {
            prepasses.Add(pass.Id);
            graphResources.TryAdd(pass.Output, new(pass.Output, "buffer", "float32", false, null));
            var accesses = new List<GraphAccess> { new(pass.Output, "compute-write") };
            foreach (var sample in pass.Samples.Values.DistinctBy(s => s.Resource))
            {
                string resource = sample.Resource;
                if (sample.HistoryHandle is {} history)
                {
                    if (history.ColorSpace != ShaderSemantic.None || !histories.Any(h => h.Resource == resource && h.Source == pass.Output))
                        throw new RenderContractException("GLSL_PASS_HISTORY_OWNER", "A GLSL pass can sample only the NumericHistory stored from its own target.");
                    graphResources.TryAdd(resource, new(resource, "buffer", "float32", true, null) { InitialAccess = "transfer-write" });
                }
                else if (dataTextures.Contains(resource))
                    graphResources.TryAdd(resource, new(resource, "buffer", "float32", true, null) { InitialAccess = "transfer-write" });
                else if (producers.TryGetValue(resource, out var producer))
                {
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
        return (graph.Passes.Select(p => byId[p.Id]).Concat(definitions.Where(p => !prepasses.Contains(p.Id))).ToArray(), prepasses);
    }
}
