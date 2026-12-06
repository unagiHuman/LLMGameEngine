using System.Numerics;

namespace Engine.Rendering;

/// <summary>Storage format of the main HDR color attachment in Windows Vulkan Forward.</summary>
public enum RenderHdrColorFormat { Rgba32Float = 0, Rgba16Float = 1, Rgba8Unorm = 2 }

/// <summary>Opt-in presentation settings. Render/output extents are independent of authoritative simulation.</summary>
public sealed record RenderPipelineSettings(int RenderWidth = 256, int RenderHeight = 256,
    int OutputWidth = 256, int OutputHeight = 256, bool Bloom = false, float BloomThreshold = 1,
    float BloomIntensity = .2f, float Exposure = 1, float Contrast = 1, float Saturation = 1, bool Fxaa = false)
{
    /// <summary>Optional Windows Forward MSAA. FXAA and MSAA cannot be enabled together.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public RenderMsaaSamples Msaa { get; init; }

    /// <summary>Optional half-float storage for the main HDR color and its MSAA attachment.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public RenderHdrColorFormat HdrColor { get; init; } = RenderHdrColorFormat.Rgba32Float;

    /// <summary>Give the main Windows Forward view an 8-bit stencil buffer, cleared to 0 each frame (Three.js
    /// <c>new WebGLRenderer({ stencil: true })</c>). The depth becomes D32_SFLOAT_S8_UINT; false keeps the original depth format.
    /// Materials use it through the stencil fields of <see cref="ForwardRasterState"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Stencil { get; init; }

    public void Validate()
    {
        if (!Enum.IsDefined(HdrColor))
            throw new RenderContractException("RENDER_HDR_COLOR_FORMAT", "Select Rgba32Float, Rgba16Float or Rgba8Unorm.");
        if (!Enum.IsDefined(Msaa))
            throw new RenderContractException("FORWARD_MSAA_SAMPLE_COUNT", "Select 2, 4, or 8 samples.");
        if (Stencil && Msaa != RenderMsaaSamples.Disabled)
            throw new RenderContractException("FORWARD_STENCIL_MSAA_UNSUPPORTED", "The stencil buffer is available without MSAA. Use FXAA or no anti-aliasing with Stencil.");
        if (Msaa != RenderMsaaSamples.Disabled && Fxaa)
            throw new RenderContractException("FORWARD_MSAA_FXAA_CONFLICT", "Omit FXAA when selecting MSAA.");
        if (RenderWidth is < 16 or > 512 || RenderHeight is < 16 or > 512 || OutputWidth is < 16 or > 512 || OutputHeight is < 16 or > 512 ||
            (long)RenderWidth * RenderHeight > 262144 || (long)OutputWidth * OutputHeight > 262144)
            throw new RenderContractException("PIPELINE_EXTENT", $"requested render={RenderWidth}x{RenderHeight}, output={OutputWidth}x{OutputHeight}; each axis=16..512 px; each area<=262144 pixels; render/output independent; gpuPresentation uses fixed 1920x1080 (query ForwardRenderer.QueryExtentLimits).");
        if (!float.IsFinite(BloomThreshold) || !float.IsFinite(BloomIntensity) || !float.IsFinite(Exposure) || !float.IsFinite(Contrast) || !float.IsFinite(Saturation))
            throw new RenderContractException("PIPELINE_SETTINGS_NONFINITE");
        if (BloomThreshold is < 0 or > 100 || BloomIntensity is < 0 or > 4 || Exposure is < .01f or > 16 || Contrast is < 0 or > 4 || Saturation is < 0 or > 4)
            throw new RenderContractException("PIPELINE_SETTINGS_RANGE");
    }
}

/// <summary>Owned final color and explicit identity/evidence for an opt-in pipeline, separate from full diagnostic captures.</summary>
public sealed record PipelineFrameCapture(int RenderWidth, int RenderHeight, int OutputWidth, int OutputHeight,
    byte[] ColorRgba, ForwardBinding Binding, RenderPipelineSettings Settings, CompiledRenderGraph Graph,
    ForwardPassTiming[] PassTimings, ForwardNativeResources Resources, string Origin, string Scope)
{
    public ForwardBarrierExecution[] ExecutedBarriers { get; init; } = [];
    public ForwardGpuTimestamp[] GpuTimestamps { get; init; } = [];
    public string? ModelHash { get; init; }
    public string? PostShaderHash { get; init; }
}

/// <summary>CPU image oracles, float4 AoS/pixel, top-left row order. No image is mutated or fed back to physics.</summary>
public static class RenderPipelineReference
{
    /// <summary>Linear HDR bright-pass, clamped 5x5 box blur and additive RGB blend. The caller selects whether to run this stage.</summary>
    public static float[] Bloom(float[] input, int width, int height, RenderPipelineSettings settings)
    {
        settings.Validate(); Input(input, width, height);
        var result = new float[input.Length];
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            float red = 0, green = 0, blue = 0;
            for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++)
            {
                int source = (Math.Clamp(y + dy, 0, height - 1) * width + Math.Clamp(x + dx, 0, width - 1)) * 4;
                red += MathF.Max(input[source] - settings.BloomThreshold, 0);
                green += MathF.Max(input[source + 1] - settings.BloomThreshold, 0);
                blue += MathF.Max(input[source + 2] - settings.BloomThreshold, 0);
            }
            int target = (y * width + x) * 4;
            result[target] = input[target] + settings.BloomIntensity * (red / 25f);
            result[target + 1] = input[target + 1] + settings.BloomIntensity * (green / 25f);
            result[target + 2] = input[target + 2] + settings.BloomIntensity * (blue / 25f);
            result[target + 3] = input[target + 3];
        }
        return Result(result);
    }

    /// <summary>Exposure, Rec.709 saturation, contrast around .18, nonnegative Reinhard and sRGB encoding; alpha becomes one.</summary>
    public static float[] ToneColor(float[] input, int width, int height, RenderPipelineSettings settings)
    {
        settings.Validate(); Input(input, width, height);
        var result = new float[input.Length];
        for (int i = 0; i < input.Length; i += 4)
        {
            float red = input[i] * settings.Exposure, green = input[i + 1] * settings.Exposure, blue = input[i + 2] * settings.Exposure;
            float luminance = red * .2126f + green * .7152f + blue * .0722f;
            result[i] = Tone(luminance + (red - luminance) * settings.Saturation, settings.Contrast);
            result[i + 1] = Tone(luminance + (green - luminance) * settings.Saturation, settings.Contrast);
            result[i + 2] = Tone(luminance + (blue - luminance) * settings.Saturation, settings.Contrast);
            result[i + 3] = 1;
        }
        return Result(result);
    }

    private static float Tone(float value, float contrast)
    {
        float linear = MathF.Max((value - .18f) * contrast + .18f, 0);
        return Math.Clamp(RenderMath.EncodeSrgb(linear / (1 + linear)), 0, 1);
    }

    /// <summary>FXAA basic directional filter on encoded RGB. Corner/center luma rejection and +/-8 pixel search; not a full FXAA 3.11 quality preset.</summary>
    public static float[] Fxaa(float[] input, int width, int height)
    {
        Input(input, width, height); var result = new float[input.Length];
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            Vector4 center = Pixel(input, width, height, x, y);
            float nw = Luma(Pixel(input, width, height, x - 1, y - 1));
            float ne = Luma(Pixel(input, width, height, x + 1, y - 1));
            float sw = Luma(Pixel(input, width, height, x - 1, y + 1));
            float se = Luma(Pixel(input, width, height, x + 1, y + 1));
            float middle = Luma(center);
            float minimum = MathF.Min(middle, MathF.Min(MathF.Min(nw, ne), MathF.Min(sw, se)));
            float maximum = MathF.Max(middle, MathF.Max(MathF.Max(nw, ne), MathF.Max(sw, se)));
            Vector4 filtered = center;
            if (maximum - minimum >= MathF.Max(.0312f, maximum * .125f))
            {
                float directionX = -((nw + ne) - (sw + se));
                float directionY = (nw + sw) - (ne + se);
                float reduce = MathF.Max((nw + ne + sw + se) * (.25f * .125f), 1f / 128f);
                float reciprocal = 1 / (MathF.Min(MathF.Abs(directionX), MathF.Abs(directionY)) + reduce);
                directionX = Math.Clamp(directionX * reciprocal, -8, 8);
                directionY = Math.Clamp(directionY * reciprocal, -8, 8);
                const float innerA = 1f / 3f - .5f, innerB = 2f / 3f - .5f;
                Vector4 colorA = (Sample(input, width, height, x + directionX * innerA, y + directionY * innerA) +
                    Sample(input, width, height, x + directionX * innerB, y + directionY * innerB)) * .5f;
                Vector4 colorB = colorA * .5f + (Sample(input, width, height, x - directionX * .5f, y - directionY * .5f) +
                    Sample(input, width, height, x + directionX * .5f, y + directionY * .5f)) * .25f;
                float lumaB = Luma(colorB); filtered = lumaB < minimum || lumaB > maximum ? colorA : colorB;
            }
            Store(result, (y * width + x) * 4, filtered);
        }
        return Result(result);
    }

    /// <summary>Clamped bilinear float4 rescale, matching texel-center coordinates.</summary>
    public static float[] Bilinear(float[] input, int width, int height, int outputWidth, int outputHeight)
    {
        Input(input, width, height); Shape(outputWidth, outputHeight);
        var result = new float[checked(outputWidth * outputHeight * 4)];
        for (int y = 0; y < outputHeight; y++) for (int x = 0; x < outputWidth; x++)
        {
            float sourceX = (x + .5f) * width / outputWidth - .5f;
            float sourceY = (y + .5f) * height / outputHeight - .5f;
            Store(result, (y * outputWidth + x) * 4, Sample(input, width, height, sourceX, sourceY));
        }
        return Result(result);
    }

    /// <summary>Clamp and round nonnegative encoded RGBA to nearest byte, ties upward.</summary>
    public static byte[] ToRgba8(float[] input, int width, int height)
    {
        Input(input, width, height); var result = new byte[input.Length];
        for (int i = 0; i < input.Length; i++) result[i] = (byte)MathF.Floor(Math.Clamp(input[i], 0, 1) * 255 + .5f);
        return result;
    }

    private static void Shape(int width, int height)
    {
        if (width is < 1 or > 512 || height is < 1 or > 512 || (long)width * height > 262144) throw new RenderContractException("PIPELINE_INPUT_SHAPE");
    }

    private static void Input(float[] input, int width, int height)
    {
        Shape(width, height);
        if (input is null || input.Length != checked(width * height * 4)) throw new RenderContractException("PIPELINE_INPUT_SHAPE");
        foreach (float value in input) if (!float.IsFinite(value)) throw new RenderContractException("PIPELINE_INPUT_NONFINITE");
    }

    private static float[] Result(float[] result)
    {
        foreach (float value in result) if (!float.IsFinite(value)) throw new RenderContractException("PIPELINE_NONFINITE_RESULT");
        return result;
    }

    private static float Luma(Vector4 value) => value.X * .299f + value.Y * .587f + value.Z * .114f;
    private static Vector4 Pixel(float[] input, int width, int height, int x, int y)
    {
        int offset = (Math.Clamp(y, 0, height - 1) * width + Math.Clamp(x, 0, width - 1)) * 4;
        return new(input[offset], input[offset + 1], input[offset + 2], input[offset + 3]);
    }

    private static Vector4 Sample(float[] input, int width, int height, float x, float y)
    {
        x = Math.Clamp(x, 0, width - 1); y = Math.Clamp(y, 0, height - 1);
        int left = (int)MathF.Floor(x), top = (int)MathF.Floor(y); float horizontal = x - left, vertical = y - top;
        Vector4 a = Pixel(input, width, height, left, top), b = Pixel(input, width, height, left + 1, top);
        Vector4 c = Pixel(input, width, height, left, top + 1), d = Pixel(input, width, height, left + 1, top + 1);
        Vector4 upper = a + (b - a) * horizontal, lower = c + (d - c) * horizontal;
        return upper + (lower - upper) * vertical;
    }

    private static void Store(float[] output, int offset, Vector4 value)
    { output[offset] = value.X; output[offset + 1] = value.Y; output[offset + 2] = value.Z; output[offset + 3] = value.W; }
}
