using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class LiveShowcaseProgram
{
    // A bounded end-of-run diagnostic. It runs after the presentation queue drains;
    // no normal frame requests a numerical readback or writes a tensor file.
    private static string[] RequestedTensorCaptures(Dictionary<string, string> options)
    {
        if (!options.TryGetValue("--capture-tensors", out var selection)) return [];
        var ids = selection.Split(',', StringSplitOptions.None);
        if (ids.Length is < 1 or > 2 || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length ||
            ids.Any(id => id.Length is < 1 or > 128 || id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))))
            throw new RenderContractException("LIVE_TENSOR_SELECTION: one or two unique resource IDs required");
        return ids;
    }

    private static void CaptureRequestedTensors(LiveRenderOwner owner, string[] ids,
        RenderPipelineSettings settings, string output, LiveShowcaseReport report)
    {
        if (ids.Length == 0) return;
        const long maximumBytes = 16L * 1024 * 1024;
        var buffers = owner.ExportColorPipeline().InspectBuffers();
        var selected = ids.Select(id => buffers.SingleOrDefault(b => b.Resource == id)
            ?? throw new RenderContractException("LIVE_TENSOR_ID: " + id)).ToArray();
        long totalBytes = 0;
        // Validate all requests before allocating or transferring any tensor.
        foreach (var buffer in selected)
        {
            if (buffer.Lifetime != RenderResourceLifetime.Retained)
                throw new RenderContractException("PIPELINE_RESOURCE_TRANSIENT: " + buffer.Resource);
            var extent = buffer.Extent.Resolve(settings.RenderWidth, settings.RenderHeight);
            totalBytes = checked(totalBytes + (long)extent.Width * extent.Height * (int)buffer.Format * sizeof(float));
            if (totalBytes > maximumBytes) throw new RenderContractException("LIVE_TENSOR_CAPTURE_BUDGET: 16 MiB total");
        }
        var captures = new List<LiveTensorCapture>();
        foreach (var buffer in selected)
        {
            var extent = buffer.Extent.Resolve(settings.RenderWidth, settings.RenderHeight);
            var values = owner.ReadPipelineTensor(buffer.Resource);
            if (values.Length != checked(extent.Width * extent.Height * (int)buffer.Format))
                throw new RenderContractException("LIVE_TENSOR_CAPTURE_EXTENT: " + buffer.Resource);
            var bytes = MemoryMarshal.AsBytes(values.AsSpan());
            var path = Path.Combine(output, buffer.Resource + ".f32le");
            if (!BitConverter.IsLittleEndian) throw new RenderContractException("LIVE_TENSOR_CAPTURE_ENDIAN");
            using (var file = File.Create(path)) file.Write(bytes);
            captures.Add(new(buffer.Resource, path, extent.Width, extent.Height, (int)buffer.Format,
                bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
                values.All(float.IsFinite), report.CompletedGpuFrames, report.Frames, report.Revision,
                owner.LastPipelineTensorReadbackObservation()));
        }
        report.TensorCaptures = captures.ToArray();
    }
}

internal sealed record LiveTensorCapture(string ResourceId, string Path, int Width, int Height,
    int Channels, int Bytes, string Sha256, bool Finite, long CompletedGpuFrameCount, long PresentedSequence, long Revision,
    ForwardReadbackObservation? Readback);
