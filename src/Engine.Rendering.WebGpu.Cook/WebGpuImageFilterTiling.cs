using System.Globalization;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal sealed record WebGpuImageFilterTilingResult(string Source, bool Applied, int Radius, int SampleCount, int SharedBytes);

/// <summary>Share raw neighbourhood texels without changing the authored coordinates, arithmetic or guards.</summary>
internal static class WebGpuImageFilterTiling
{
    public const string Recipe = "webgpu-image-filter-tile-v1";
    public const int MaximumRadius = 10;
    private const int WorkgroupWidth = 8, MinimumSamples = 8, MaximumSharedBytes = 16384;

    public static WebGpuImageFilterTilingResult Lower(RenderAuthoringPass pass, ShaderBuildResult generated,
        WebGpuRenderResourceLayout layout, string source)
    {
        var program = pass.Program;
        if (program is null || !generated.Success || generated.Manifest!.IrSha256 != program.IrSha256)
            throw new WebGpuShaderCookException("WEBGPU_IMAGE_FILTER_ABI", "The exact validated generated program is required.");
        WebGpuImageFilterTilingResult Unchanged() => new(source, false, 0, 0, 0);
        // The retained Colour input supplies the same full-resolution image as the sampled resource.
        // Other resources, control scopes and auxiliary inputs require a different proof/ABI.
        if (pass.Kind != "shader" || program.Stage != ShaderStage.Compute || pass.AuxiliaryInput is not null
            || program.ComputePairOutputs is not null || program.Resources.Length != 1 || layout.Samples.Length != 1
            || layout.ReadOnlyArenaBinding is not null || layout.MotionTableBinding is not null
            || source.Contains("groupshared", StringComparison.Ordinal)) return Unchanged();
        var resource = program.Resources[0];
        if (resource.Kind != "colorBuffer" || resource.Type != ShaderValueType.Float4
            || resource.Semantic != ShaderSemantic.LinearColor || !pass.Samples.TryGetValue(resource.Name, out var binding)
            || binding.ResourceId != pass.Input || binding.Kind != "colorBuffer"
            || binding.Filter != TextureFilter.Nearest || binding.Address != TextureAddress.Clamp) return Unchanged();
        var nodes = program.Nodes;
        if (nodes.Any(node => node.Operation is "When" or "FoldRange" or "FoldIndex" or "FoldAccumulator"
            || node.Operation.StartsWith("Sample", StringComparison.Ordinal) && node.Operation != "Sample2D"
            || node.Operation.StartsWith("View", StringComparison.Ordinal) && node.Operation != "ViewTexelSize"
            || node.Operation == "Input" && !((node.Name == "uv" && node.Type == ShaderValueType.Float2 && node.Semantic == ShaderSemantic.None)
                || (node.Name == "color" && node.Type == ShaderValueType.Float4 && node.Semantic == ShaderSemantic.LinearColor)))) return Unchanged();
        var samples = nodes.Where(node => node.Operation == "Sample2D").ToArray();
        if (samples.Length is < MinimumSamples or > 64) return Unchanged();
        var offsets = new HashSet<(int X, int Y)>();
        int radius = 0;
        foreach (var sample in samples)
        {
            if (sample.Name != resource.Name || sample.Type != ShaderValueType.Float4 || sample.Arguments.Length != 2
                || !ZeroLod(nodes[sample.Arguments[1]])
                || !TryOffset(program, nodes, nodes[sample.Arguments[0]], out var offset)) return Unchanged();
            offsets.Add(offset); radius = Math.Max(radius, Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y)));
        }
        if (offsets.Count < MinimumSamples) return Unchanged();
        // One extra texel accommodates float coordinate rounding. The lookup still falls back when
        // the original nearest/floor mapping lies outside the tile; integer tid-offset is never assumed.
        int halo = radius + 1, tileWidth = WorkgroupWidth + 2 * halo, area = tileWidth * tileWidth, sharedBytes = area * 16;
        if (sharedBytes > MaximumSharedBytes || area >= offsets.Count * WorkgroupWidth * WorkgroupWidth) return Unchanged();

        const string rawRead = "return sampleResource0[y*width+x];";
        const string levelFunction = "float4 _engineSampleLevel0(float2 uv,int level){";
        const string main = "void authoredMain(uint3 tid:SV_DispatchThreadID)";
        const string bounds = "if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;";
        if (Count(source, rawRead) != 1 || Count(source, levelFunction) != 1 || Count(source, main) != 1 || Count(source, bounds) != 1
            || !source.Contains("StructuredBuffer<float4> sampleResource0;", StringComparison.Ordinal)
            || !source.Contains("float2 _engineViewTexelSize()", StringComparison.Ordinal)
            || source.Contains("_engineImageFilter", StringComparison.Ordinal)) return Unchanged();
        string N(int number) => number.ToString(CultureInfo.InvariantCulture);
        string U(int index) => "uniformValues.blocks[" + N(index / 4) + "][" + N(index % 4) + "]";
        int metadata = layout.Samples[0].UniformOffset;
        string helper = $$"""
        // {{Recipe}}; raw f32 tile, {{N(sharedBytes)}} bytes. Used texels retain the original sample/author guards.
        groupshared float4 _engineImageFilterTile[{{N(area)}}];
        static int2 _engineImageFilterOrigin;
        static bool _engineImageFilterActive;
        float4 _engineImageFilterRead(int x,int y,int width)
        {
            int2 local=int2(x,y)-_engineImageFilterOrigin;
            if(_engineImageFilterActive&&all(local>=0)&&all(local<{{N(tileWidth)}}))
                return _engineImageFilterTile[local.y*{{N(tileWidth)}}+local.x];
            return sampleResource0[y*width+x];
        }
        """ + "\n";
        string preparation = $$"""
        // All lanes, including the partial edge group, participate before the original bounds return.
        _engineImageFilterOrigin=int2(tid.xy/8u)*8-{{N(halo)}};
        _engineImageFilterActive={{U(metadata)}}==float(p.outWidth)&&{{U(metadata + 1)}}==float(p.outHeight)
            &&p.outWidth>0u&&p.outHeight>0u&&{{U(metadata + 2)}}==1.0
            &&{{U(metadata + 3)}}==0.0&&{{U(metadata + 4)}}==0.0
            &&all(_engineViewTexelSize()==1.0/float2(p.outWidth,p.outHeight));
        if(_engineImageFilterActive)
        {
            for(uint tileIndex=groupIndex;tileIndex<{{N(area)}}u;tileIndex+=64u)
            {
                int2 pixel=clamp(_engineImageFilterOrigin+int2(tileIndex%{{N(tileWidth)}}u,tileIndex/{{N(tileWidth)}}u),
                    int2(0),int2(p.outWidth,p.outHeight)-1);
                // No finite/HDR flag here: unused halo texels are not authored sample evaluations.
                _engineImageFilterTile[tileIndex]=sampleResource0[pixel.y*int(p.outWidth)+pixel.x];
            }
        }
        GroupMemoryBarrierWithGroupSync();
        """ + "\n        ";
        string lowered = source.Replace(rawRead, "return _engineImageFilterRead(x,y,width);", StringComparison.Ordinal)
            .Replace(levelFunction, helper + levelFunction, StringComparison.Ordinal)
            .Replace(main, "void authoredMain(uint3 tid:SV_DispatchThreadID,uint groupIndex:SV_GroupIndex)", StringComparison.Ordinal)
            .Replace(bounds, preparation + bounds, StringComparison.Ordinal);
        return new(lowered, true, radius, samples.Length, sharedBytes);
    }

    private static int Count(string source, string token) => source.Split(token, StringSplitOptions.None).Length - 1;
    private static bool ZeroLod(ShaderNodeInspection node) => node.Operation == "Constant" && node.Type == ShaderValueType.Float
        && node.Values.Length == 1 && node.Values[0] == 0;
    private static bool Uv(ShaderNodeInspection node) => node.Operation == "Input" && node.Name == "uv"
        && node.Type == ShaderValueType.Float2 && node.Semantic == ShaderSemantic.None;
    private static bool Texel(ShaderNodeInspection node) => node.Operation == "ViewTexelSize"
        && node.Type == ShaderValueType.Float2 && node.Semantic == ShaderSemantic.None;
    private static bool ConstantOffset(ShaderNodeInspection node, out (int X, int Y) offset)
    {
        offset = default;
        if (node.Operation != "Constant" || node.Type != ShaderValueType.Float2 || node.Semantic != ShaderSemantic.None
            || node.Values.Length != 2 || node.Values.Any(value => !float.IsFinite(value) || value != MathF.Truncate(value) || MathF.Abs(value) > MaximumRadius)) return false;
        offset = ((int)node.Values[0], (int)node.Values[1]); return true;
    }
    private static bool TryOffset(ShaderProgram program, ShaderNodeInspection[] nodes, ShaderNodeInspection coordinate, out (int X, int Y) offset)
    {
        offset = default;
        if (coordinate.Type != ShaderValueType.Float2 || coordinate.Semantic != ShaderSemantic.None) return false;
        if (coordinate.Operation == "Saturate" && coordinate.Arguments.Length == 1)
        {
            var subtract = nodes[coordinate.Arguments[0]];
            if (subtract.Operation != "Subtract" || subtract.Arguments.Length != 2 || !Uv(nodes[subtract.Arguments[0]])) return false;
            var multiply = nodes[subtract.Arguments[1]];
            if (multiply.Operation != "Multiply" || multiply.Arguments.Length != 2) return false;
            return Texel(nodes[multiply.Arguments[0]]) && ConstantOffset(nodes[multiply.Arguments[1]], out offset)
                || Texel(nodes[multiply.Arguments[1]]) && ConstantOffset(nodes[multiply.Arguments[0]], out offset);
        }
        if (coordinate.Operation != "Native" || coordinate.Arguments.Length != 3
            || !Uv(nodes[coordinate.Arguments[0]]) || !Texel(nodes[coordinate.Arguments[1]])
            || !ConstantOffset(nodes[coordinate.Arguments[2]], out offset)) return false;
        var function = program.NativeFunctions.SingleOrDefault(function => function.Name == coordinate.Name);
        if (function is null || function.ReturnType != ShaderValueType.Float2 || function.ReturnSemantic != ShaderSemantic.None
            || function.Parameters.Length != 3 || function.Parameters.Any(parameter => parameter.Type != ShaderValueType.Float2 || parameter.Semantic != ShaderSemantic.None)) return false;
        // Match a known finite coordinate expression by parameter roles, never by author/function/resource name.
        var roles = function.Parameters.Select((parameter, index) => (parameter.Name, Role: "v" + index.ToString(CultureInfo.InvariantCulture)))
            .ToDictionary(value => value.Name, value => value.Role, StringComparer.Ordinal);
        string normalized = Regex.Replace(function.Expression, @"\b[A-Za-z_][A-Za-z0-9_]*\b",
            match => roles.GetValueOrDefault(match.Value, match.Value), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        normalized = Regex.Replace(normalized, @"\s+", "", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        return normalized == "(all((asuint(v0)&2139095040)!=2139095040)&&all(v0>=0.0)&&all(v0<1.0)&&all((asuint(v1)&2139095040)!=2139095040)&&all(v1>0.0)&&all(v1<=1.0)?saturate(v0-v2*v1):float2(0.5))";
    }
}
