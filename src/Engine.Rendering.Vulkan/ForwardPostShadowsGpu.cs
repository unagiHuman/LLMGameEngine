using System.Numerics;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed record ForwardPostShadow(int FirstLayer, int Count, byte[] Metadata);
    private readonly Dictionary<string, ForwardPostShadow> _forwardPostShadows = new(StringComparer.Ordinal);
    private bool UsesForwardPostShadows => _pipelinePaths?.ColorPipeline?.UsesForwardShadows == true;

    private void ValidateForwardPostShadows(ForwardScene scene)
    {
        if (!UsesForwardPostShadows) return;
        _forwardPostShadows.Clear();
        foreach (var sample in _pipelinePaths!.ColorPipeline!.Passes.SelectMany(pass => pass.Samples.Values)
                     .Where(sample => sample.ForwardShadowLightId is not null))
        {
            string lightId = sample.ForwardShadowLightId!;
            if (scene.Lighting is null || !scene.Lighting.LocalShadows.TryGetValue(lightId, out var shadow)
                || shadow.DirectionalProjection is null && shadow.CascadeCount == 0)
                throw new RenderContractException("COLOR_FORWARD_DIRECTIONAL_SHADOW_LIGHT",
                    $"Post requests '{lightId}'. Declare that sun with SceneDraw.DirectionalLight and a Directional or DirectionalCascades shadow.");
            if (shadow.PostCompatiblePcf && sample.Kind != RenderShadowSampling.InterpolatedCascadeKind)
                throw new RenderContractException("COLOR_FORWARD_DIRECTIONAL_POST_PCF",
                    $"Use the Interpolated filter to read '{lightId}' with WithPostCompatiblePcf.");
        }
    }

    private void SaveForwardPostShadow(string lightId, int firstLayer, int count, byte[] metadata)
        => _forwardPostShadows.Add(lightId, new(firstLayer, count, metadata));

    private static byte[] SingleForwardShadowMetadata(Matrix4x4 projection, ForwardLightShadow shadow)
    {
        var bytes = new byte[RenderDirectionalShadow.CascadeParameterBytes];
        var data = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
        Matrix(data, 0, projection);
        // The local single-map PCF adds bias. The typed post comparison subtracts it.
        float radius = shadow.PostCompatiblePcf ? shadow.Radius : shadow.Radius == 0 ? 0 : 1;
        Vector(data, 16, new(0, -shadow.Bias, radius, shadow.MapSize));
        // Zero view plane selects this map at every world position. Its clip volume supplies the coverage test.
        data[84] = 1;
        data[92] = 1;
        return bytes;
    }

    private static int ColorSampleMetadataBaseFloats(ColorPassDefinition pass)
        => checked(pass.UniformValues.Length + pass.Samples.Count * 16 + RenderViewInputs.RequiredUniformFloatCount(pass.Shader!.Program));

    private DescriptorImageInfo PostShadowDescriptor(ImageView[]? views, int index)
        => new() { ImageView = views is null ? _shadows[128].Image.View : views[index], ImageLayout = ImageLayout.DepthStencilReadOnlyOptimal };

    private void WriteForwardPostShadows()
    {
        if (!UsesForwardPostShadows) return;
        foreach (var step in _effectSteps)
        {
            if (step.Custom?.Samples.Values.SingleOrDefault(sample => sample.ForwardShadowLightId is not null)
                ?.ForwardShadowLightId is not { } lightId) continue;
            var pass = step.Custom;
            var shadow = _forwardPostShadows[lightId];
            var target = _activeLocalShadows!;
            var views = new ImageView[RenderDirectionalShadow.MaximumCascades];
            for (int index = 0; index < views.Length; index++)
                views[index] = target.Views[shadow.FirstLayer + Math.Min(index, shadow.Count - 1)];
            Write(_pipelineBuffers[ColorUniformId(pass.Id)], shadow.Metadata, (ulong)ColorSampleMetadataBaseFloats(pass) * sizeof(float));
            WriteColorSampleDescriptors(step, FrameEffectSet(step.Id), forwardShadowViews: views);
        }
    }
}
