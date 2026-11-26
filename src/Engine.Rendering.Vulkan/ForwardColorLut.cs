using System.Globalization;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum ColorLutLayout { Volume, Stacked2D }

/// <summary>Immutable RGB grading table cooked from a bounded 3D .cube file.</summary>
public sealed class ColorLut
{
    public const int MaximumSize = 64;
    public const long MaximumSourceBytes = 16 * 1024 * 1024;
    public int Size { get; }
    public Vector3 DomainMin { get; }
    public Vector3 DomainMax { get; }
    internal float[] Values { get; }

    private ColorLut(int size, Vector3 domainMin, Vector3 domainMax, float[] values)
        => (Size, DomainMin, DomainMax, Values) = (size, domainMin, domainMax, values);

    /// <summary>Read finite RGB rows in .cube order (red varies fastest). Only 3D grading tables are supported.</summary>
    public static ColorLut Cook(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        if (stream.Length > MaximumSourceBytes) throw new RenderContractException("COLOR_LUT_SOURCE_BYTES");
        using var reader = new StreamReader(stream);
        int size = 0, count = 0, lineNumber = 0;
        float[]? data = null;
        Vector3 min = Vector3.Zero, max = Vector3.One;
        var headers = new HashSet<string>(StringComparer.Ordinal);
        RenderContractException Error(string code) => new(code, $"Line {lineNumber} in the .cube asset.");
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            var content = line.AsSpan();
            int comment = content.IndexOf('#');
            if (comment >= 0) content = content[..comment];
            content = content.Trim();
            if (content.IsEmpty) continue;
            var tokens = content.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var key = tokens[0];
            if (key is "TITLE" or "LUT_3D_SIZE" or "DOMAIN_MIN" or "DOMAIN_MAX")
            {
                if (count != 0 || !headers.Add(key)) throw Error("COLOR_LUT_HEADER");
                if (key == "TITLE") continue;
                if (key == "LUT_3D_SIZE")
                {
                    if (tokens.Length != 2 || !int.TryParse(tokens[1], NumberStyles.None, CultureInfo.InvariantCulture, out size) ||
                        size is < 2 or > MaximumSize) throw Error("COLOR_LUT_SIZE");
                    data = new float[4 * size * size * size];
                }
                else if (key == "DOMAIN_MIN") min = ReadRgb(tokens.AsSpan(1));
                else max = ReadRgb(tokens.AsSpan(1));
                continue;
            }
            if (key == "LUT_1D_SIZE") throw Error("COLOR_LUT_1D_UNSUPPORTED");
            if (data is null || count == data.Length) throw Error("COLOR_LUT_ROW_COUNT");
            var rgb = ReadRgb(tokens);
            data[count++] = rgb.X;
            data[count++] = rgb.Y;
            data[count++] = rgb.Z;
            data[count++] = 1f;
        }
        if (data is null || count != data.Length) throw Error("COLOR_LUT_ROW_COUNT");
        var range = max - min;
        if (!float.IsFinite(range.X) || !float.IsFinite(range.Y) || !float.IsFinite(range.Z) ||
            range.X <= 0 || range.Y <= 0 || range.Z <= 0) throw Error("COLOR_LUT_DOMAIN");
        return new(size, min, max, data);

        Vector3 ReadRgb(ReadOnlySpan<string> row)
        {
            float Read(string token) => float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
                float.IsFinite(value) ? value : throw Error("COLOR_LUT_NUMBER");
            if (row.Length != 3) throw Error("COLOR_LUT_RGB_ROW");
            return new(Read(row[0]), Read(row[1]), Read(row[2]));
        }
    }

    public Texture3DAsset ToTexture3D() => new(Size, Size, Size, [Values]);
}

public static class ForwardColorLut
{
    /// <summary>Grade scene-linear HDR, preserving input alpha. Out-of-domain coordinates clamp to the table edge.</summary>
    public static RenderColor Add(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, string id, RenderColor input,
        ColorLut lut, float intensity = 1f, ColorLutLayout layout = ColorLutLayout.Volume,
        CancellationToken cancellationToken = default)
    {
        ForwardLensEffects.RequireHdr(colors, cooker, input);
        ArgumentNullException.ThrowIfNull(lut);
        if (!float.IsFinite(intensity) || intensity is < 0 or > 1 || !Enum.IsDefined(layout))
            throw new RenderContractException("COLOR_LUT_SETTINGS");
        var shader = new RenderShaderBuilder();
        var g = shader.Graph;
        var glsl = GlslInputs.Post(g);
        glsl.Bind("lutSize", g.Constant((float)lut.Size));
        glsl.Bind("domainMin", g.Constant(lut.DomainMin));
        glsl.Bind("domainExtent", g.Constant(lut.DomainMax - lut.DomainMin));
        glsl.Bind("intensity", g.Constant(intensity));
        string lookup;
        if (layout == ColorLutLayout.Volume)
        {
            shader.BindGlslDataTexture(glsl, "gradingLut", colors.DataTexture(id + "-lut", lut.ToTexture3D()));
            lookup = "texture(gradingLut, (indexed + 0.5) / lutSize).rgb";
        }
        else
        {
            var table = colors.DataTexture(id + "-lut", lut.Size, lut.Size * lut.Size, lut.Values, TextureFilter.Linear);
            glsl.BindResource("gradingLut", shader.DataTexture("gradingLut", table));
            lookup = "sampleStack(indexed)";
        }
        string sampler = layout == ColorLutLayout.Volume ? "" : """
            vec3 sampleStack(vec3 p) {
                float lo = floor(p.z);
                float hi = min(lo + 1.0, lutSize - 1.0);
                vec2 center = p.xy + 0.5;
                vec2 a = vec2(center.x / lutSize, (lo * lutSize + center.y) / (lutSize * lutSize));
                vec2 b = vec2(a.x, (hi * lutSize + center.y) / (lutSize * lutSize));
                return mix(texture(gradingLut, a).rgb, texture(gradingLut, b).rgb, p.z - lo);
            }
            """;
        var source = shader.Color("source", input);
        glsl.BindResource("source", source);
        var rgba = glsl.CompilePost($$"""
            {{sampler}}
            void mainImage(out vec4 result, in vec2 fragCoord) {
                vec4 c = texture(source, vUv);
                vec3 indexed = clamp((c.rgb - domainMin) / domainExtent, 0.0, 1.0) * (lutSize - 1.0);
                vec3 mapped = {{lookup}};
                result = vec4(mix(c.rgb, mapped, intensity), c.a);
            }
            """, "<ForwardColorLut>");
        return ForwardLensEffects.Add(colors, cooker, id, input,
            shader.Build("forwardColorLut", GlslOutputs.Color(g, rgba)), cancellationToken);
    }
}

public sealed partial class RenderAuthoringComposer
{
    /// <summary>Append a cooked grading table in either the volume or stacked 2D layout.</summary>
    public RenderColor ColorLut(string id, RenderColor input, ColorLut lut, float intensity = 1f, ColorLutLayout layout = ColorLutLayout.Volume)
        => ForwardColorLut.Add(Resources, cooker, id, input, lut, intensity, layout, cancellation);
}
