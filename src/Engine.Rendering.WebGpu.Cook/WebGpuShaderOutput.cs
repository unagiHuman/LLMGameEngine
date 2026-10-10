using System.Globalization;
using System.Text.RegularExpressions;

namespace Engine.Rendering.WebGpu.Cook;

internal static class WebGpuShaderOutput
{
    public const string Recipe = "wgsl-runtime-float-bits-v1";
    private const string Helper = "_engineWebGpuRuntimeFloatBitsV1";

    // WGSL constant evaluation rejects NaN/Inf, including literal bitcasts. User-function
    // calls are runtime expressions, so preserve the exact float bits through a u32 argument.
    // This does not replace numerical guard results or turn failed candidates into valid data.
    public static string Lower(string source)
    {
        bool used = false;
        string output = Regex.Replace(source,
            @"bitcast<f32>\(\s*\(?\s*[iu]32\(\s*(?<bits>-?(?:0x[0-9a-fA-F]+|[0-9]+))\s*\)\s*\)?\s*\)",
            match =>
            {
                string literal = match.Groups["bits"].Value;
                uint bits = literal.StartsWith("0x", StringComparison.Ordinal)
                    ? uint.Parse(literal.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                    : unchecked((uint)long.Parse(literal, CultureInfo.InvariantCulture));
                if ((bits & 0x7f800000u) != 0x7f800000u) return match.Value;
                used = true;
                return Helper + "(" + bits.ToString(CultureInfo.InvariantCulture) + "u)";
            }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        if (!used) return source;
        if (source.Contains(Helper, StringComparison.Ordinal))
            throw new WebGpuShaderCookException("WEBGPU_OUTPUT_RESERVED", "Source uses the reserved runtime float-bit helper identifier.");
        return output + "\nfn " + Helper + "(bits : u32) -> f32 { return bitcast<f32>(bits); }\n";
    }
}
