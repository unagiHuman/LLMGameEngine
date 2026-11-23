using System.Numerics;
using Engine.Rendering;

internal static class StudioFurnace
{
    internal const float Exposure = .5f;
    internal const float Tolerance = .02f;

    internal static void Verify(PipelineFrameCapture capture, ForwardCamera camera)
    {
        ReadOnlySpan<Vector3> offsets = [Vector3.Zero, new(.61f, 0, 0), new(-.61f, 0, 0), new(0, .61f, 0), new(0, -.61f, 0)];
        for (int column = 0; column < 6; column++)
        {
            var center = new Vector3((column - 2.5f) * 1.62f, -.45f, 0);
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var offset in offsets)
            {
                var clip = Vector4.Transform(new Vector4(center + offset, 1), camera.ViewProjection);
                int x = (int)((clip.X / clip.W * .5f + .5f) * capture.OutputWidth);
                int y = (int)((clip.Y / clip.W * .5f + .5f) * capture.OutputHeight);
                for (int channel = 0; channel < 3; channel++)
                {
                    float srgb = capture.ColorRgba[(y * capture.OutputWidth + x) * 4 + channel] / 255f;
                    float linear = (srgb <= .04045f ? srgb / 12.92f : MathF.Pow((srgb + .055f) / 1.055f, 2.4f)) / Exposure;
                    min = Math.Min(min, linear);
                    max = Math.Max(max, linear);
                }
            }
            float roughness = Math.Max(.045f, column / 5f);
            Console.WriteLine(FormattableString.Invariant($"furnace roughness={roughness:F3} linearMin={min:F6} linearMax={max:F6} tolerance={Tolerance:F3}"));
            if (min < 1 - Tolerance || max > 1 + Tolerance)
                throw new InvalidOperationException(FormattableString.Invariant($"White furnace failed at roughness {roughness:F3}."));
        }
    }
}
