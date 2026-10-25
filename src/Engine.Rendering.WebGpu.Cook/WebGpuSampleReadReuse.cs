using System.Globalization;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal sealed record WebGpuSampleReadAlias(int NodeId, int EarlierNodeId);
internal sealed record WebGpuSampleReadReuseResult(string Source, WebGpuSampleReadAlias[] Aliases);

/// <summary>Reuse an already executed readonly fetch without changing expression evaluation or its checks.</summary>
internal static class WebGpuSampleReadReuse
{
    public const string Recipe = "webgpu-typed-readonly-sample-reuse-v1";

    public static WebGpuSampleReadReuseResult Lower(ShaderProgram program, ShaderBuildResult generated)
    {
        if (!generated.Success || generated.Manifest!.IrSha256 != program.IrSha256) throw Fail("The exact validated generated program is required.");
        // Compute has explicit LOD and pure Native expressions. Fragment derivatives and raw source are outside this recipe.
        if (program.Stage != ShaderStage.Compute) return new(generated.GeneratedSource, []);
        var nodes = program.Nodes;
        var resources = program.Resources.ToDictionary(resource => resource.Name, StringComparer.Ordinal);
        var identityClasses = new Dictionary<string, int>(StringComparer.Ordinal);
        var identities = new int[nodes.Length];
        foreach (var node in nodes)
        {
            // Opaque identities prevent looking through control results, varying Fold placeholders, or stateful helpers.
            string key = PureValue(node.Operation)
                ? string.Join("|", node.Operation, node.Type, node.Semantic, node.Name ?? "",
                    string.Join(",", node.Values.Select(value => BitConverter.SingleToUInt32Bits(value).ToString("x8", CultureInfo.InvariantCulture))),
                    string.Join(",", node.Arguments.Select(argument => identities[argument].ToString(CultureInfo.InvariantCulture))))
                : "opaque:" + node.Id.ToString(CultureInfo.InvariantCulture);
            if (!identityClasses.TryGetValue(key, out int identity))
                identityClasses.Add(key, identity = identityClasses.Count);
            identities[node.Id] = identity;
        }

        var regions = nodes.Where(node => node.Operation is "When" or "FoldRange")
            .Select(node => (Start: checked((int)node.Values[node.Operation == "FoldRange" ? 1 : 0]), Node: node)).ToArray();
        var lines = generated.GeneratedSource.Split('\n');
        var aliases = new List<WebGpuSampleReadAlias>();
        void Visit(ShaderNodeInspection node, Dictionary<string, int> reads)
        {
            if (node.Operation is not ("Sample2D" or "SampleBufferTexel")) return;
            if (node.Name is null || !resources.TryGetValue(node.Name, out var resource)) throw Fail("A typed sample has no declared resource.");
            string key = string.Join("|", node.Operation, node.Type, node.Semantic, resource.Kind, resource.Type,
                resource.Semantic, resource.Name, string.Join(",", node.Arguments.Select(argument => identities[argument].ToString(CultureInfo.InvariantCulture))));
            if (!reads.TryGetValue(key, out int earlier)) { reads.Add(key, node.Id); return; }
            string call = node.Operation == "Sample2D"
                ? $"_engineSample_{node.Name}(_engineN{node.Arguments[0]}, _engineN{node.Arguments[1]})"
                : $"_engineLoadBufferTexel_{node.Name}(_engineN{node.Arguments[0]})";
            var map = generated.SourceMap.Where(entry => entry.NodeId == node.Id).ToArray();
            if (map.Length != 1 || map[0].GeneratedLineStart != map[0].GeneratedLineEnd) throw Fail("A sample declaration must have one exact source-map line.");
            int line = map[0].GeneratedLineStart - 1;
            if (!lines[line].Contains($" _engineN{node.Id} = ", StringComparison.Ordinal)
                || lines[line].Split(call, StringSplitOptions.None).Length != 2)
                throw Fail("The generated sample declaration does not contain exactly its expected fetch.");
            // Keep every original check, declaration, eager upstream node and source-map line.
            lines[line] = lines[line].Replace(call, "_engineN" + earlier.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            aliases.Add(new(node.Id, earlier));
        }
        bool Range(int start, int end, Dictionary<string, int> reads)
        {
            bool containsFold = false;
            for (int index = start; index < end; index++)
            {
                var region = regions.Where(region => region.Start == index && region.Node.Id < end)
                    .OrderByDescending(region => region.Node.Id).FirstOrDefault();
                if (region.Node is not null)
                {
                    bool fold = region.Node.Operation == "FoldRange";
                    // A branch inherits dominating parent reads but cannot export its own reads to siblings or its parent.
                    // A Fold gets a fresh table; no fetch is hoisted or reused across an iteration/loop boundary.
                    bool childFold = Range(fold ? region.Start + 2 : region.Start, region.Node.Id,
                        fold ? new(StringComparer.Ordinal) : new(reads, StringComparer.Ordinal));
                    if (fold || childFold) { reads.Clear(); containsFold = true; }
                    index = region.Node.Id;
                    continue;
                }
                Visit(nodes[index], reads);
            }
            return containsFold;
        }
        Range(0, nodes.Length, new(StringComparer.Ordinal));
        return new(aliases.Count == 0 ? generated.GeneratedSource : string.Join('\n', lines), aliases.ToArray());
    }

    public static string ReplacePrefix(string wrapped, ShaderBuildResult generated, WebGpuSampleReadReuseResult reused)
    {
        string prefix = generated.GeneratedSource + "\n";
        if (!wrapped.StartsWith(prefix, StringComparison.Ordinal)) throw Fail("The authoring wrapper must retain the exact original typed-function prefix.");
        return reused.Source + "\n" + wrapped[prefix.Length..];
    }

    private static bool PureValue(string operation) => operation is "Input" or "Uniform" or "Constant"
        or "Add" or "Subtract" or "Multiply" or "Divide" or "Scale" or "Broadcast" or "Rgb" or "Compose"
        or "Max" or "Min" or "Dot" or "Lerp" or "Saturate" or "Exp" or "Pow" or "Less" or "Select"
        or "LinearToSrgb" or "Native" or "Components";
    private static WebGpuShaderCookException Fail(string message) => new("WEBGPU_SAMPLE_REUSE_ABI", message);
}
