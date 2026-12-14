using System.Globalization;
using Engine.Three;

namespace Engine.Rendering;

internal readonly record struct ThreeForwardFog(THREE.ThreeDisplay Display, bool PerView)
{
    private const string Marker = "_threeFog_";
    private const string Function = "threeFogDisplay";
    private const int SettingsLength = 11;

    // Keep the static display configuration in the cooked entry identity, like the other
    // Forward material variants. This lets material IR rebuild without the scene factory.
    internal static string EntrySuffix(THREE.ThreeDisplay display, bool perView)
    {
        if (!perView && !display.BlendOnScreen && display.Tone == ToneMapOperator.None)
            return display.Srgb ? MaterialShaderAuthoring.OutputSrgbFogSuffix : MaterialShaderAuthoring.OutputFogSuffix;
        char mode = display.BlendOnScreen ? (perView ? 'V' : 'M') : (perView ? 'v' : 'm');
        return FormattableString.Invariant($"{Marker}{(int)display.Tone}{(display.Srgb ? 's' : 'l')}{mode}{BitConverter.SingleToUInt32Bits(display.Exposure):X8}");
    }

    internal static bool HasEntry(string entry)
        => entry.Length >= Marker.Length + SettingsLength &&
            entry.AsSpan(entry.Length - Marker.Length - SettingsLength).StartsWith(Marker, StringComparison.Ordinal);

    internal static ThreeForwardFog? Read(string entry)
    {
        if (!HasEntry(entry)) return null;
        ReadOnlySpan<char> settings = entry.AsSpan(entry.Length - SettingsLength);
        int tone = settings[0] - '0';
        if (settings[0] is < '0' or > '9' ||
            !Enum.IsDefined((ToneMapOperator)tone) || (ToneMapOperator)tone == ToneMapOperator.AcesFilmic ||
            settings[1] is not ('s' or 'l') || settings[2] is not ('v' or 'm' or 'V' or 'M') ||
            !uint.TryParse(settings[3..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint bits) ||
            BitConverter.UInt32BitsToSingle(bits) is not (>= .0001f and <= 10000f))
            throw new RenderContractException("THREE_DISPLAY_LAYOUT_CHANGED", "Invalid cooked Forward display fog settings.");
        return new(new((ToneMapOperator)tone, BitConverter.UInt32BitsToSingle(bits), settings[1] == 's')
            { BlendOnScreen = settings[2] is 'V' or 'M' }, settings[2] is 'v' or 'V');
    }

    internal const string ApplyFunction = "_engineApplyThreeDisplayFog";

    internal string BuildSource()
    {
        var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
        var rgb = graph.Input<ShaderFloat3>("rgb");
        var fog = graph.Input<ShaderFloat3>("fogRgb");
        var amount = graph.Input<ShaderFloat>("amount");
        var sceneDisplay = Display.Encode(graph, Display.ApplyTone(graph, rgb));
        var mixed = graph.Lerp(sceneDisplay, Display.Encode(graph, fog), amount);
        var compensated = Display.BlendOnScreen ? mixed : Display.UndoTone(graph, Display.Decode(graph, mixed));
        var output = graph.Compose(compensated, graph.Constant(1f));
        graph.NoteGlslOutput(output);
        var program = graph.Build(Function, output);
        var generated = ShaderCompiler.Generate(program);
        if (!generated.Success) throw new RenderContractException("MATERIAL_SHADER_GENERATION", "Could not generate Three display fog.");

        // A shared material still writes ordinary linear fog in its texture views.
        string viewGuard = PerView
            ? "if (frame.viewDirectionOrtho.w >= 0) return _engineApplyOutputFog(color, world, fog, settings);" : "";
        return generated.GeneratedSource + "\n" + $$"""
            float3 {{ApplyFunction}}(float3 color, float3 world, float3 fog, float4 settings)
            {
                {{viewGuard}}
                float depth = max(dot(frame.eyeExposure.xyz - world, normalize(frame.viewDirectionOrtho.xyz)), 0);
                float scaled = min(depth * settings.w, 16);
                float amount = settings.x == 0 ? smoothstep(settings.y, settings.z, depth) : 1 - exp(-scaled * scaled);
                {{(Display.BlendOnScreen ? "" : "if (amount == 0) return color;")}}
                return {{Function}}(color, fog, amount).rgb;
            }
            """;
    }
}
