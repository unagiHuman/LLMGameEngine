namespace Engine.Rendering;

// Explicit marker on a sampled node. Older resource declarations and ordinary texture2D
// reads keep the same serialized shape and the same default sampling helper.
internal static class PostImageSampling
{
    internal const string TargetDiagnostic = "TARGET_POST_TEXTURE2D_VULKAN_REQUIRED";
    internal static bool IsNative(ShaderNode node) => node.Operation == ShaderOperation.Sample2D && node.Values is [1f];
    internal static string[] Names(ShaderProgram program)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in program.NodeData)
            if (IsNative(node) || node.Operation == ShaderOperation.ThreeDepthCompare ||
                program.FullscreenFragment && node.Operation is ShaderOperation.SampleImageImplicit or ShaderOperation.SampleBufferTexel or ShaderOperation.BufferExtent &&
                program.Resources.Any(resource => resource.Name == node.Name && resource.Kind == "texture2D")) used.Add(node.Name!);
        return program.Resources.Where(resource => used.Contains(resource.Name)).Select(resource => resource.Name).ToArray();
    }
    internal static int FirstSamplerBinding(ShaderProgram program)
        => RenderCubeSampling.SamplerBinding(program) + (RenderCubeSampling.RequiresCube(program) ? 1 : 0);
    internal static string Sampler(string name) => "_enginePostImageSampler_" + name;
}
