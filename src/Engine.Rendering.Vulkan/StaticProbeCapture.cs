using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

// One private Source and one six-camera selection are shared by the independent radiance and Depth consumers.
// No captured data or renderer escapes to Simulation. The public jobs retain their author-thread checks.
internal sealed record StaticProbeCaptureInput(DevelopmentPipelinePackage Package, ForwardFrameInput Source,
    StaticDiffuseProbeCaptureOptions Options, ForwardCamera[] Cameras, RenderViewInputs[] Views,
    string SourceInputSha256, RenderDirectionalShadow? Shadow)
{
    internal StaticDiffuseProbeProvenance Provenance(TextureCubeAsset radiance) => new(SourceInputSha256,
        Source.Binding.StateSha256, Package.PayloadSha256, radiance.ContentSha256, Options.CaptureSize,
        Options.DiffuseSize, Options.Samples, Options.NearPlane, Options.FarPlane, Options.BackgroundRadiance,
        Shadows: Options.IncludeDeclaredShadows, ShadowDeclarationSha256: Shadow?.ContentSha256 ?? "",
        ShadowSelectionSha256: Shadow is null ? "" : StaticDiffuseProbeBakeJob.SelectionHash(
            Source.Scene.DirectionalShadowSelectionCamera ?? Source.Scene.Camera));
}

internal sealed record StaticProbeCaptureResult(StaticProbeCaptureInput Input, TextureCubeAsset? Radiance,
    float[][]? Depth, ForwardNativeResources Teardown, double Milliseconds);

internal static class StaticProbeCapture
{
    internal static StaticProbeCaptureInput Prepare(DevelopmentPipelinePackage package, ForwardFrameInput source,
        StaticDiffuseProbeCaptureOptions options, CancellationToken cancellation)
    {
        StaticDiffuseProbeBakeJob.ValidateCaptureInput(package, source, options); cancellation.ThrowIfCancellationRequested();
        var owned = StaticDiffuseProbeBakeJob.CopySource(source);
        StaticDiffuseProbeBakeJob.ValidateCaptureInput(package, owned, options);
        var shadow = StaticDiffuseProbeBakeJob.ValidateSource(package, owned, options);
        if (options.IncludeDeclaredShadows) owned = owned with { Scene = owned.Scene with {
            DirectionalShadowSelectionCamera = owned.Scene.DirectionalShadowSelectionCamera ?? owned.Scene.Camera } };
        string hash = StaticDiffuseProbeBakeJob.SourceHash(package, owned, options);
        var cameras = Enumerable.Range(0, 6).Select(i => StaticDiffuseProbeBakeJob.CameraForFace(owned.Scene.Camera, options, (CubeFace)i)).ToArray();
        var views = cameras.Select(RenderViewInputs.Create).ToArray(); cancellation.ThrowIfCancellationRequested();
        return new(package, owned, options, cameras, views, hash, shadow);
    }

    // Depth diagnostics are already returned by the radiance capture. Retaining them does not perform another Draw/readback.
    // Depth-only standalone visibility deliberately does not call ReadPipelineTensor.
    internal static StaticProbeCaptureResult Run(StaticProbeCaptureInput input, bool radiance, bool depth,
        CancellationToken cancellation, Action<ForwardNativeResources, double>? teardownObserved = null)
    {
        long started = Stopwatch.GetTimestamp(); int size = input.Options.CaptureSize;
        var radianceFaces = radiance ? new float[6][] : null; var depthFaces = depth ? new float[6][] : null;
        ForwardRenderer? renderer = null; TextureCubeAsset? capturedRadiance = null;
        try
        {
            cancellation.ThrowIfCancellationRequested(); renderer = input.Package.CreateRenderer();
            for (int face = 0; face < 6; face++)
            {
                cancellation.ThrowIfCancellationRequested();
                var frame = renderer.CapturePipelineDevelopment(input.Source with { Scene = input.Source.Scene with { Camera = input.Cameras[face] } });
                if (frame.Width != size || frame.Height != size || frame.Depth.Length != size * size)
                    throw new RenderContractException(radiance ? "PROBE_CAPTURE_EXTENT" : "PROBE_VISIBILITY_CAPTURE_EXTENT");
                if (depth) depthFaces![face] = frame.Depth;
                if (!radiance) continue;
                var rgba = renderer.ReadPipelineTensor("extracted");
                if (rgba.Length != size * size * 4) throw new RenderContractException("PROBE_CAPTURE_EXTENT");
                for (int pixel = 0; pixel < frame.Depth.Length; pixel++)
                {
                    int offset = pixel * 4;
                    if (frame.Depth[pixel] == 1)
                    { rgba[offset] = input.Options.BackgroundRadiance.X; rgba[offset + 1] = input.Options.BackgroundRadiance.Y; rgba[offset + 2] = input.Options.BackgroundRadiance.Z; }
                    rgba[offset + 3] = 1;
                }
                radianceFaces![face] = rgba;
            }
            cancellation.ThrowIfCancellationRequested();
            if (radiance) capturedRadiance = new(size, radianceFaces!);
        }
        finally
        {
            if (renderer is not null)
            {
                try { renderer.Dispose(); }
                finally { teardownObserved?.Invoke(renderer.Resources(), Stopwatch.GetElapsedTime(started).TotalMilliseconds); }
            }
        }
        cancellation.ThrowIfCancellationRequested();
        return new(input, capturedRadiance, depthFaces, renderer!.Resources(), Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }
}
