using System.Globalization;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal sealed record WebGpuComputeValueAlias(int NodeId, int EarlierNodeId);
internal sealed record WebGpuComputeValueReuseResult(string Source, WebGpuComputeValueAlias[] Aliases);

/// <summary>Reuse dominating pure values while retaining every eager node and numeric check.</summary>
internal static class WebGpuComputeValueReuse
{
    public const string Recipe = "webgpu-typed-pure-compute-reuse-v1";

    public static WebGpuComputeValueReuseResult Lower(ShaderProgram program, ShaderBuildResult generated,
        WebGpuSampleReadReuseResult sampleReuse)
    {
        if (!generated.Success || generated.Manifest!.IrSha256 != program.IrSha256)
            throw Fail("The exact validated generated program is required.");
        if (program.Stage != ShaderStage.Compute) return new(sampleReuse.Source, []);
        var nodes = program.Nodes;
        var sampleAliases = sampleReuse.Aliases.ToDictionary(alias => alias.NodeId, alias => alias.EarlierNodeId);
        var classes = new Dictionary<string, int>(StringComparer.Ordinal);
        var identities = new int[nodes.Length];
        foreach (var node in nodes)
        {
            // Only fetches proven to dominate by the readonly-read recipe may share an identity.
            if (sampleAliases.TryGetValue(node.Id, out int sample)) { identities[node.Id] = identities[sample]; continue; }
            string key = Pure(node.Operation) || node.Operation is "Input" or "Uniform" or "Constant"
                ? string.Join("|", node.Operation, node.Type, node.Semantic, node.Name ?? "",
                    string.Join(",", node.Values.Select(value => BitConverter.SingleToUInt32Bits(value).ToString("x8", CultureInfo.InvariantCulture))),
                    string.Join(",", node.Arguments.Select(argument => identities[argument].ToString(CultureInfo.InvariantCulture))))
                : "opaque:" + node.Id.ToString(CultureInfo.InvariantCulture);
            if (!classes.TryGetValue(key, out int identity)) classes.Add(key, identity = classes.Count);
            identities[node.Id] = identity;
        }

        var regions = nodes.Where(node => node.Operation is "When" or "FoldRange")
            .Select(node => (Start: checked((int)node.Values[node.Operation == "FoldRange" ? 1 : 0]), Node: node)).ToArray();
        var lines = sampleReuse.Source.Split('\n');
        var aliases = new List<WebGpuComputeValueAlias>();
        void Visit(ShaderNodeInspection node, Dictionary<int, int> values)
        {
            if (!Pure(node.Operation)) return;
            int identity = identities[node.Id];
            if (!values.TryGetValue(identity, out int earlier)) { values.Add(identity, node.Id); return; }
            string marker = $" _engineN{node.Id} = ";
            // A Native's first call also maps its function definition. Select only the exact declaration.
            var maps = generated.SourceMap.Where(entry => entry.NodeId == node.Id
                && entry.GeneratedLineStart == entry.GeneratedLineEnd
                && lines[entry.GeneratedLineStart - 1].Contains(marker, StringComparison.Ordinal)).ToArray();
            if (maps.Length != 1) throw Fail("A pure value must have one exact mapped declaration.");
            int index = maps[0].GeneratedLineStart - 1;
            string line = lines[index];
            int begin = line.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
            if (!line.EndsWith(';')) throw Fail("A pure declaration must end with a semicolon.");
            string expression = line[begin..^1], prefix = "", suffix = "";
            // These guards set monotonic invalid flags. Keep each invocation at its original position.
            while (expression.StartsWith("_engineComputeCheck(", StringComparison.Ordinal)
                || expression.StartsWith("_engineWhenCheck(", StringComparison.Ordinal))
            {
                int length = expression.IndexOf('(') + 1;
                if (!expression.EndsWith(')')) throw Fail("A numeric check must retain its exact wrapper.");
                prefix += expression[..length]; suffix += ")";
                expression = expression[length..^1];
            }
            if (expression.Length == 0 || expression.Contains(';')) throw Fail("A pure value must have one expression.");
            lines[index] = line[..begin] + prefix + "_engineN" + earlier.ToString(CultureInfo.InvariantCulture) + suffix + ";";
            aliases.Add(new(node.Id, earlier));
        }
        bool Range(int start, int end, Dictionary<int, int> values)
        {
            bool containsFold = false;
            for (int index = start; index < end; index++)
            {
                var region = regions.Where(region => region.Start == index && region.Node.Id < end)
                    .OrderByDescending(region => region.Node.Id).FirstOrDefault();
                if (region.Node is not null)
                {
                    bool fold = region.Node.Operation == "FoldRange";
                    // Branch-local values never escape; loop-local values never cross an iteration boundary.
                    bool childFold = Range(fold ? region.Start + 2 : region.Start, region.Node.Id,
                        fold ? new() : new(values));
                    if (fold || childFold) { values.Clear(); containsFold = true; }
                    index = region.Node.Id;
                    continue;
                }
                Visit(nodes[index], values);
            }
            return containsFold;
        }
        Range(0, nodes.Length, new());
        return new(aliases.Count == 0 ? sampleReuse.Source : string.Join('\n', lines), aliases.ToArray());
    }

    public static string ReplacePrefix(string wrapped, ShaderBuildResult generated, WebGpuComputeValueReuseResult reused)
    {
        string prefix = generated.GeneratedSource + "\n";
        if (!wrapped.StartsWith(prefix, StringComparison.Ordinal)) throw Fail("The authoring wrapper must retain the exact original typed-function prefix.");
        return reused.Source + "\n" + wrapped[prefix.Length..];
    }

    // Divide/Exp call helpers that also validate their inputs; leave their execution and identity opaque.
    // Native definitions are validated single value expressions; only the same function name is shared.
    private static bool Pure(string operation) => operation is "Add" or "Subtract" or "Multiply" or "Scale"
        or "Broadcast" or "Rgb" or "Compose" or "Max" or "Min" or "Dot" or "Lerp" or "Saturate"
        or "Pow" or "Less" or "Select" or "LinearToSrgb" or "Native" or "Components";
    private static WebGpuShaderCookException Fail(string message) => new("WEBGPU_COMPUTE_REUSE_ABI", message);
}
