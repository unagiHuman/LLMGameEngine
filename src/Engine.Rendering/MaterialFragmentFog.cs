using System.Numerics;

namespace Engine.Rendering;

/// <summary>Apply scene-linear fog to an authored Forward fragment's RGB before any alpha multiplication.</summary>
public static class MaterialFragmentFog
{
    public static ShaderExpr<ShaderFloat3> Apply(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> color, ForwardDepthFogSettings settings)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        var depth = graph.ReuseInput<ShaderFloat>(MaterialShaderAuthoring.ViewDepthInput, ShaderSemantic.None);
        string name = settings.Mode == ForwardDepthFogMode.Range ? "fragmentRangeFog" : "fragmentExponentialFog";
        string factor = settings.Mode == ForwardDepthFogMode.Range
            ? "smoothstep(parameters.x,parameters.y,depth)"
            : "1.0-exp(-pow(min(depth*parameters.y,16.0),2.0))";
        graph.EnsureNative(new(name, ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("fog", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("depth", ShaderValueType.Float), new("parameters", ShaderValueType.Float2)],
            $"lerp(color,fog,{factor})", [ShaderStage.Fragment], ["float32"]));
        var fog = graph.Constant(settings.ColorLinear, ShaderSemantic.LinearColor);
        var bounds = graph.Constant(settings.Mode == ForwardDepthFogMode.Range ? new Vector2(settings.Near, settings.Far) : new Vector2(0, settings.Density));
        return graph.Call<ShaderFloat3>(name, null, ShaderValue.From(color), ShaderValue.From(fog), ShaderValue.From(depth), ShaderValue.From(bounds));
    }
}

public static partial class MaterialShaderAuthoring
{
    internal const string OutputFogColor = "surfaceFogColor";
    internal const string OutputFogSettings = "surfaceFogSettings";
    internal const string OutputSrgbFogSuffix = "Srgb" + OutputFogSuffix;
    internal const string OutputFogSuffix = "_engineForwardFog";

    private static bool HasOutputFog(ShaderProgram program) => (program.EntryPoint.EndsWith(OutputFogSuffix, StringComparison.Ordinal) || ThreeForwardFog.HasEntry(program.EntryPoint))
        && program.Parameters.Any(p => p.Name == OutputFogColor || p.Name == OutputFogSettings);
    private static bool HasSrgbOutputFog(ShaderProgram program) => program.EntryPoint.EndsWith(OutputSrgbFogSuffix, StringComparison.Ordinal);

    private static void ValidateOutputFogValues(ShaderProgram program, IReadOnlyDictionary<string, float[]> values)
    {
        if (!HasOutputFog(program)) return;
        if (!values.TryGetValue(OutputFogColor, out var color) || color.Length != 3 || color.Any(channel => channel < 0) ||
            !values.TryGetValue(OutputFogSettings, out var settings) || settings.Length != 4 || settings[0] is not (0 or 1))
            throw new RenderContractException("FORWARD_DEPTH_FOG_SETTINGS");
        if (settings[0] == 0 && (settings[1] < 0 || settings[2] <= settings[1]))
            throw new RenderContractException("FORWARD_DEPTH_FOG_RANGE");
        if (settings[0] == 1 && settings[3] < 0)
            throw new RenderContractException("FORWARD_DEPTH_FOG_DENSITY");
    }

    private static string OutputFogExpression(ShaderProgram fragment, ShaderProgram vertex, bool displayFog)
    {
        if (!HasOutputFog(fragment)) return "";
        string Uniform(string name, ShaderValueType type)
        {
            var parameter = fragment.Parameters.SingleOrDefault(p => p.Kind == "uniform" && p.Name == name && p.Type == type);
            return parameter is { } value ? BoundArgument(fragment, value, vertex)
                : throw new RenderContractException("MATERIAL_FORWARD_FOG_PARAMETER", $"Material fog is missing {name}.");
        }
        string apply = displayFog ? ThreeForwardFog.ApplyFunction : HasSrgbOutputFog(fragment) ? "_engineApplyOutputFogSrgb" : "_engineApplyOutputFog";
        return $"linear={apply}(linear,i.world,{Uniform(OutputFogColor, ShaderValueType.Float3)},"
            + Uniform(OutputFogSettings, ShaderValueType.Float4) + ");\n";
    }

    private const string OutputFogSource = """
        float3 _engineApplyOutputFog(float3 color, float3 world, float3 fog, float4 settings)
        {
            float depth = max(dot(frame.eyeExposure.xyz - world, normalize(frame.viewDirectionOrtho.xyz)),0);
            float scaled = min(depth * settings.w, 16);
            float amount = settings.x == 0 ? smoothstep(settings.y, settings.z, depth) : 1 - exp(-scaled * scaled);
            return lerp(color, fog * frame.eyeExposure.w, amount);
        }
        """;

    private const string OutputSrgbFogSource = """
        float3 _engineApplyOutputFogSrgb(float3 color, float3 world, float3 fog, float4 settings)
        {
            float depth = max(dot(frame.eyeExposure.xyz - world, normalize(frame.viewDirectionOrtho.xyz)),0);
            float scaled = min(depth * settings.w, 16);
            float amount = settings.x == 0 ? smoothstep(settings.y, settings.z, depth) : 1 - exp(-scaled * scaled);
            if (amount == 0) return color;
            return decodeSrgb(lerp(encodeSrgb(max(color,0)), encodeSrgb(fog * frame.eyeExposure.w), amount));
        }
        """;
}
