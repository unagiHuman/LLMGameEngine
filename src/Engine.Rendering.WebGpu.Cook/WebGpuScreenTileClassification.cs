using System.Globalization;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

public sealed record WebGpuScreenTileProof(string Recipe, int PredicateNodeId, int[] WhenNodeIds,
    int BodyNodeCount, int ControlGroup, int ControlBinding, int HeaderWords, int TileWords,
    int WorkgroupWidth, int WorkgroupHeight, int MaximumDispatchDimension, string ValidationContract);
public sealed record WebGpuScreenTileProducts(WebGpuScreenTileProof Proof, WebGpuShaderResult Classifier,
    WebGpuShaderResult Active, WebGpuShaderResult Finalizer);
internal sealed record WebGpuScreenTileLowering(WebGpuScreenTileProof? Proof, string DirectSource,
    string? ClassifierSource = null, string? ActiveSource = null, string? FinalizerSource = null);

/// <summary>Classify an existing outer When; no eager value or authored sampling contract is removed.</summary>
internal static class WebGpuScreenTileClassification
{
    public const string Recipe = "webgpu-screen-active-tile-v1";
    public const string Abi = "st1";
    private const int MinimumBodyNodes = 32;
    private const string Main = "void authoredMain(uint3 tid:SV_DispatchThreadID)";
    private const string Bounds = "if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;";
    private const string TileDeclaration = "[[vk::binding(0,1)]] RWStructuredBuffer<Atomic<uint>> _engineScreenTileControl;\n";
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);

    public static WebGpuScreenTileLowering Lower(RenderAuthoringPass pass, ShaderBuildResult generated,
        WebGpuRenderResourceLayout layout, string source)
    {
        ShaderProgram program = pass.Program ?? throw Fail("An authored program is required.");
        if (!generated.Success || generated.Manifest!.IrSha256 != program.IrSha256)
            throw Fail("The exact validated generated program is required.");
        WebGpuScreenTileLowering Unchanged() => new(null, source);
        if (pass.Kind != "shader" || program.Stage != ShaderStage.Compute || pass.AuxiliaryInput is not null
            || program.ComputePairOutputs is not null || program.SurfaceOutputs is not null
            || layout.MotionTableBinding is not null || source.Contains("groupshared", StringComparison.Ordinal)
            || source.Contains("_engineScreenTile", StringComparison.Ordinal) || Count(source, Main) != 1
            || Count(source, Bounds) != 1 || program.Nodes.Any(n => n.Operation.StartsWith("Fold", StringComparison.Ordinal)
                || n.Operation == "Input" && !((n.Name == "uv" && n.Type == ShaderValueType.Float2)
                    || (n.Name == "color" && n.Type == ShaderValueType.Float4)))) return Unchanged();
        var nodes = program.Nodes;
        var regions = nodes.Where(n => n.Operation == "When")
            .Select(n => (Node: n, Start: checked((int)n.Values[0]))).ToArray();
        var outer = regions.Where(r => !regions.Any(parent => parent.Start <= r.Start
            && parent.Node.Id > r.Node.Id)).ToArray();
        // A single outer region makes the false specialization independent of other control scopes.
        if (outer.Length != 1) return Unchanged();
        var region = outer[0]; var when = region.Node; int predicate = when.Arguments[0];
        if (when.Id - region.Start < MinimumBodyNodes || predicate >= region.Start
            || nodes[predicate].Type != ShaderValueType.Bool || nodes.Take(region.Start).Any(n => n.Operation == "When"))
            return Unchanged();
        string[] lines = source.Split('\n');
        var maps = generated.SourceMap.Where(m => m.NodeId == when.Id && m.GeneratedLineEnd > m.GeneratedLineStart
            && lines[m.GeneratedLineStart - 1].Contains(" _engineN" + when.Id + " = ", StringComparison.Ordinal)).ToArray();
        if (maps.Length != 1) return Unchanged();
        int branchLine = maps[0].GeneratedLineStart;
        string branch = "[branch] if (_engineN" + predicate.ToString(CultureInfo.InvariantCulture) + ") {";
        if (branchLine >= lines.Length || lines[branchLine].Trim() != branch) return Unchanged();
        var functionMatches = Regex.Matches(source, @"(?m)^float4 " + Regex.Escape(program.EntryPoint) + @"\([^\r\n]*\)\r?$",
            RegexOptions.CultureInvariant, RegexTimeout);
        if (functionMatches.Count != 1) return Unchanged();
        int functionLine = source[..functionMatches[0].Index].Count(c => c == '\n');
        if (functionLine >= branchLine || lines[functionLine + 1].Trim() != "{") return Unchanged();
        int mainAt = source.IndexOf(Main, StringComparison.Ordinal), brace = source.IndexOf('{', mainAt);
        int attributesAt = source.LastIndexOf("[shader(\"compute\")]", mainAt, StringComparison.Ordinal);
        if (brace < 0 || attributesAt < 0 || !source.TrimEnd().EndsWith('}')) return Unchanged();
        string attributes = source[attributesAt..mainAt];
        if (attributes.Trim() != "[shader(\"compute\")]\n[numthreads(8,8,1)]") return Unchanged();
        string body = source[(brace + 1)..source.LastIndexOf('}')];
        var call = Regex.Match(body, @"(?m)^\s*float4 result=" + Regex.Escape(program.EntryPoint) + @"\([^\r\n]*\);\r?$",
            RegexOptions.CultureInvariant, RegexTimeout);
        if (!call.Success || Count(body, "float4 result=") != 1 || Count(body, "return;") != 1
            || Count(source, "static bool _engineWhenInvalid;") != 1) return Unchanged();
        string flags = "_engineWhenInvalid";
        foreach (string flag in new[] { "_engineSampleInvalid", "_engineViewInvalid" })
            if (source.Contains("static bool " + flag + ";", StringComparison.Ordinal)) flags += "||" + flag;
        // Capture the original condition and eager invalid flags inside the false-specialized
        // function. Keeping the capture on the mapped branch line preserves all node positions.
        // Its original prefix, fallback, suffix and finite/store wrapper run only once per lane.
        string capture = "_engineScreenTileLaneRequiresBody=_engineN" + predicate.ToString(CultureInfo.InvariantCulture)
            + "||" + flags + "; [branch] if (false) {";
        var inactive = lines.ToArray(); inactive[branchLine] = inactive[branchLine].Replace(branch, capture, StringComparison.Ordinal);
        string inactiveSource = string.Join('\n', inactive).Replace("static bool _engineWhenInvalid;",
            "static bool _engineWhenInvalid; static bool _engineScreenTileLaneRequiresBody;", StringComparison.Ordinal);
        int inactiveAttributesAt = inactiveSource.LastIndexOf("[shader(\"compute\")]", StringComparison.Ordinal);
        string classifier = inactiveSource[..inactiveAttributesAt] + TileDeclaration + "groupshared uint _engineScreenTileAny;\ngroupshared uint _engineScreenTileLaneFlags[64];\n" + attributes + Main
            .Replace(")", ",uint groupIndex:SV_GroupIndex,uint3 groupId:SV_GroupID)", StringComparison.Ordinal) + "\n{\n"
            + "    bool _engineScreenTileLaneActive=false;\n    if(tid.x<p.outWidth&&tid.y<p.outHeight)\n    {\n"
            + "    _engineScreenTileLaneRequiresBody=false;\n" + body.Replace(Bounds, "", StringComparison.Ordinal)
            + "\n    _engineScreenTileLaneActive=_engineScreenTileLaneRequiresBody;\n    }\n"
            + "    _engineScreenTileLaneFlags[groupIndex]=_engineScreenTileLaneActive?1u:0u;\n"
            + "    GroupMemoryBarrierWithGroupSync();\n"
            + "    if(groupIndex==0u){uint active=0u;for(uint lane=0u;lane<64u;lane++)active|=_engineScreenTileLaneFlags[lane];_engineScreenTileAny=active;}\n"
            + "    GroupMemoryBarrierWithGroupSync();\n    if(_engineScreenTileAny!=0u)\n    {\n"
            + "        if(groupIndex==0u){uint slot=_engineScreenTileControl[3].add(1u);"
            + "_engineScreenTileControl[4u+slot].store(groupId.y*((p.outWidth+7u)/8u)+groupId.x);}\n        return;\n    }\n"
            + "}\n";
        string active = source[..attributesAt] + TileDeclaration.Replace("RWStructuredBuffer<Atomic<uint>>", "StructuredBuffer<uint>", StringComparison.Ordinal) + attributes + Main.Replace(")", ",uint3 groupId:SV_GroupID,uint3 localId:SV_GroupThreadID)", StringComparison.Ordinal)
            + "\n{\n    uint _engineScreenTileIndex=groupId.y*_engineScreenTileControl[0]+groupId.x;\n"
            + "    if(_engineScreenTileIndex>=_engineScreenTileControl[3])return;\n"
            + "    uint _engineScreenTileId=_engineScreenTileControl[4u+_engineScreenTileIndex];\n"
            + "    uint _engineScreenTileColumns=(p.outWidth+7u)/8u;\n"
            + "    tid=uint3(uint2(_engineScreenTileId%_engineScreenTileColumns,_engineScreenTileId/_engineScreenTileColumns)*8u+localId.xy,0u);\n"
            + body + "\n}\n";
        const string finalizer = """
        [[vk::binding(0,0)]] RWStructuredBuffer<uint> _engineScreenTileControl;
        [shader("compute")]
        [numthreads(1,1,1)]
        void finalizeScreenTiles(uint3 tid:SV_DispatchThreadID)
        {
            uint count=_engineScreenTileControl[3];
            uint width=min(count,65535u);
            _engineScreenTileControl[0]=width;
            uint denominator=max(width,1u);
            _engineScreenTileControl[1]=count==0u?1u:(count+denominator-1u)/denominator;
            _engineScreenTileControl[2]=1u;
        }
        """;
        var proof = new WebGpuScreenTileProof(Recipe, predicate, [when.Id], when.Id - region.Start,
            1, 0, 4, 1, 8, 8, 65535,
            "single-original-When-eager-prefix-fallback-and-suffix-evaluation;invalid-prefix-conservatively-active;all-valid-provisional-inactive-pixels-written-before-barriers;active-overwrites-before-original-output-guard-and-transaction;partial-lanes-participate-in-barriers");
        return new(proof, source, classifier, active, finalizer + "\n");
    }

    public static long ControlBytes(int width, int height)
    {
        if (width is < 1 or > 4096 || height is < 1 or > 4096) throw new ArgumentOutOfRangeException(nameof(width));
        return checked(16L + ((width + 7L) / 8) * ((height + 7L) / 8) * 4);
    }
    private static int Count(string source, string token) => source.Split(token, StringSplitOptions.None).Length - 1;
    private static WebGpuShaderCookException Fail(string detail) => new("WEBGPU_SCREEN_TILE_ABI", detail);
}
