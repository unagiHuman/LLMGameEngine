using Engine.Rendering;
using Engine.Three.Addons;

namespace Engine.Three;

public static partial class THREE
{
    public sealed partial class WebGLRenderer
    {
        private ThreeSampleFrame? pendingSamples, acceptedSamples;
        private int sampleGeneration;
        private ForwardCamera? sampledSource, sampledCamera;

        private void RecordSamples(Pass active)
        {
            if (active is RenderPass plain)
            {
                AddDraw(plain.scene, plain.camera, null);
                pendingSamples = null;
                return;
            }
            var pass = (SSAARenderPass)active;
            var frame = pass.Capture() with { Srgb = outputColorSpace == SRGBColorSpace };
            var saved = clearValue;
            clearValue = frame.LinearClear;
            try { AddDraw(pass.scene, pass.camera as PerspectiveCamera, null, pass.camera as OrthographicCamera); }
            finally { clearValue = saved; }
            pendingSamples = frame;
        }

        private ForwardCamera AcceptSamples(ForwardCamera camera)
        {
            if (pendingSamples is not { } samples)
            {
                acceptedSamples = null;
                return SampleCamera(camera, null);
            }
            if (samples.Index == -1) ++sampleGeneration;
            samples = samples with { Generation = sampleGeneration };
            acceptedSamples = samples;
            // Declaration and rejected updates never consume temporal samples.
            if (composer!.SamplingPass is TAARenderPass taa)
                taa.accumulateIndex = samples.Index.HasValue ? samples.End : -1;
            return SampleCamera(camera, samples);
        }

        private ForwardCamera SampleCamera(ForwardCamera camera, ThreeSampleFrame? samples)
        {
            if (presentation is not null)
            {
                camera.ThreeSamples = samples;
                return camera;
            }
            if (samples is null) return camera;
            if (!ReferenceEquals(camera, sampledSource) || sampledCamera?.ThreeSamples != samples)
            {
                sampledSource = camera;
                sampledCamera = camera with { ThreeSamples = samples };
            }
            return sampledCamera!;
        }
    }
}
