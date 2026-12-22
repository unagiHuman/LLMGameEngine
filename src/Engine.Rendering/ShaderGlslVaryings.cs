namespace Engine.Rendering;

/// <summary>A GLSL interface value and the source declaration that introduced it.</summary>
public sealed record ShaderGlslVarying(string Name, ShaderValueType Type, int? NodeId, ShaderSourceSpan Source)
{
    /// <summary>Use the provoking vertex value instead of perspective interpolation.</summary>
    public bool Flat { get; init; }
    /// <summary>Sample within the covered region of a multisampled pixel.</summary>
    public bool Centroid { get; init; }
}

internal static class ShaderGlslVaryings
{
    // Vulkan core guarantees 64 components for both vertex outputs and fragment inputs.
    // Forward uses locations 0–5. Location 6 carries the vertex numeric diagnostic.
    internal const int StatusLocation = 6;
    internal const int FirstLocation = StatusLocation + 1;
    internal const int MaximumCount = 64 / 4 - FirstLocation;
    internal const string ForwardSupport = "The Forward opaque material path supports GLSL vertex.";

    internal static bool BoundName(string name) => name is
        "vUv" or "vNormal" or "vWorldPosition" or "vViewDirection" or "uv" or "time" or "iTime" or
        "position" or "normal" or "transformed" or "objectNormal" or "gl_FragColor";

    internal static string GlslType(ShaderValueType type) => type switch
    {
        ShaderValueType.Float => "float",
        ShaderValueType.Float2 => "vec2",
        ShaderValueType.Float3 => "vec3",
        ShaderValueType.Float4 => "vec4",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    internal static ShaderValueType Type(string type, ShaderSourceSpan source) => type switch
    {
        "float" => ShaderValueType.Float,
        "vec2" => ShaderValueType.Float2,
        "vec3" => ShaderValueType.Float3,
        "vec4" => ShaderValueType.Float4,
        _ => throw ShaderErrors.Fail("SHADER_GLSL_VARYING_TYPE", "A varying must be float, vec2, vec3 or vec4.", source: source, actual: type)
    };

    internal static ShaderBuildException Mismatch(ShaderGlslVarying fragment, ShaderGlslVarying? vertex, ShaderSourceSpan source)
    {
        static string Declaration(ShaderGlslVarying value) => (value.Flat ? "flat " : value.Centroid ? "centroid " : "") + GlslType(value.Type);
        string written = vertex is null ? "no vertex declaration" :
            $"vertex {Declaration(vertex)} at {vertex.Source.File}:{vertex.Source.Line}" + (vertex.NodeId is null ? " (not written)" : "");
        return ShaderErrors.Fail("SHADER_GLSL_VARYING_MISMATCH",
            $"Varying '{fragment.Name}': fragment {Declaration(fragment)} at {fragment.Source.File}:{fragment.Source.Line}, {written}.",
            source: source, expected: Declaration(fragment), actual: written);
    }

    /// <summary>
    /// User locations for a program. A device-budget program may use every location of the device it is cooked on
    /// (without a device, playback checks the finished interface). One location stays free for gl_Position.
    /// </summary>
    internal static int Capacity(ShaderCapacity capacity) => capacity != ShaderCapacity.DeviceBudget ? MaximumCount
        : Three.THREE.CurrentLimits is { Varyings: > 0 } limits ? Math.Max(MaximumCount, (int)Math.Min(limits.Varyings, 32) - 1 - FirstLocation)
        : 32 - 1 - FirstLocation;

    /// <summary>TEXCOORD16–18 name the attribute offsets, vColor and the volume scale.</summary>
    internal static int SemanticIndex(int index) => index < 10 ? 6 + index : 10 + index;

    internal static void CheckCapacity(int count, ShaderSourceSpan source, ShaderCapacity capacity)
    {
        int maximum = Capacity(capacity);
        if (count > maximum)
            throw ShaderErrors.Fail("MATERIAL_GLSL_VARYING_CAPACITY",
                $"The current Forward VertexOutput needs {count} user locations with {maximum} free (0–5 fixed, 6 numeric diagnostic, {maximum + FirstLocation} available).",
                source: source, expected: maximum.ToString(System.Globalization.CultureInfo.InvariantCulture),
                actual: count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
