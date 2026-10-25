using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal sealed record WebGpuZeroIntervalAlias(int NodeId, int EarlierNodeId, int BaseNodeId,
    string Operation, string Predicate, string Scope);
internal sealed record WebGpuZeroIntervalDomain(int BaseNodeId, int AliasCount, int PredicateCount);
internal sealed record WebGpuZeroIntervalReuseResult(string Source, bool Applied, int AliasCount,
    WebGpuZeroIntervalDomain[] Domains, WebGpuZeroIntervalAlias[] Aliases, string ProofSha256);

/// <summary>Reuse dominating pure calls only in an exactly zero scalar domain. No integral or guard is removed.</summary>
internal static class WebGpuZeroIntervalReuse
{
    public const string Recipe = "zir1";
    public const int ProofSchemaVersion = 1;
    private const string Reserved = "_engineZir";
    private const int MaximumDomains = 8;
    private sealed record Region(int Start, ShaderNodeInspection Node);
    private sealed record Candidate(int NodeId, int EarlierNodeId, int BaseNodeId, string Scope, int Line,
        string Declaration, string Expression, string CheckPrefix, string CheckSuffix);

    public static WebGpuZeroIntervalReuseResult Lower(ShaderProgram program, ShaderBuildResult generated, string source)
    {
        if (!generated.Success || generated.Manifest!.IrSha256 != program.IrSha256)
            throw Fail("The exact validated generated program is required.");
        WebGpuZeroIntervalReuseResult Unchanged() => new(source, false, 0, [], [], "");
        // Fold placeholders and helper flags cannot acquire an identity across iterations. Fragment
        // derivatives, raw source and source-symbol collisions are outside this exact Compute recipe.
        if (program.Stage != ShaderStage.Compute || source.Contains(Reserved, StringComparison.Ordinal)
            || program.Nodes.Any(node => node.Operation is "FoldRange" or "FoldIndex" or "FoldAccumulator"))
            return Unchanged();
        var nodes = program.Nodes;
        var lines = source.Split('\n');
        if (lines.Length != generated.GeneratedSource.Split('\n').Length)
            throw Fail("Every original generated source-map line must be retained.");
        var exactPrefix = WebGpuComputeValueReuse.Lower(program, generated, WebGpuSampleReadReuse.Lower(program, generated)).Source;
        if (source != exactPrefix)
            throw Fail("The source must be the exact validated readonly-sample and pure-value prefix, before other lowerings.");
        var resources = program.Resources.ToDictionary(resource => resource.Name, StringComparer.Ordinal);
        var regions = nodes.Where(node => node.Operation == "When")
            .Select(node => new Region(checked((int)node.Values[0]), node)).ToArray();
        var baseline = Fingerprints(nodes, resources, -1);
        int Root(int id)
        {
            while (PositiveScale(nodes[id], nodes)) id = nodes[id].Arguments[0];
            return id;
        }
        // A root must feed at least two literal Scale nodes. A finite positive coefficient
        // preserves both +0 and -0 exactly; do not substitute a literal +0 for the root.
        var bases = nodes.Where(node => PositiveScale(node, nodes)).GroupBy(node => Root(node.Id))
            .Where(group => group.Count() > 1 && nodes[group.Key].Operation != "Constant")
            .Select(group => group.Key).Order().ToArray();
        var candidates = new List<Candidate>();
        foreach (int basis in bases)
        {
            var identities = Fingerprints(nodes, resources, basis);
            void Visit(ShaderNodeInspection node, Dictionary<string, int> values, string scope)
            {
                if (!Value(node.Operation)) return;
                string identity = identities[node.Id];
                if (!values.TryGetValue(identity, out int earlier)) { values.Add(identity, node.Id); return; }
                if (baseline[node.Id] == baseline[earlier]
                    || node.Operation is not ("Native" or "Sample2D" or "SampleBufferTexel")) return;
                string marker = " _engineN" + N(node.Id) + " = ";
                var maps = generated.SourceMap.Where(map => map.NodeId == node.Id
                    && map.GeneratedLineStart == map.GeneratedLineEnd
                    && lines[map.GeneratedLineStart - 1].Contains(marker, StringComparison.Ordinal)).ToArray();
                if (maps.Length != 1) throw Fail("A pure call must have one exact mapped declaration.");
                int lineIndex = maps[0].GeneratedLineStart - 1;
                string line = lines[lineIndex];
                int markerIndex = line.IndexOf(marker, StringComparison.Ordinal);
                int begin = markerIndex + marker.Length;
                if (!line.EndsWith(';')) throw Fail("A pure declaration must end in a semicolon.");
                string expression = line[begin..^1], prefix = "", suffix = "";
                while (expression.StartsWith("_engineComputeCheck(", StringComparison.Ordinal)
                    || expression.StartsWith("_engineWhenCheck(", StringComparison.Ordinal))
                {
                    int length = expression.IndexOf('(') + 1;
                    if (!expression.EndsWith(')')) throw Fail("A numeric guard must retain its original wrapper.");
                    prefix += expression[..length]; suffix += ")";
                    expression = expression[length..^1];
                }
                string call = node.Operation switch
                {
                    "Native" => node.Name + "(" + string.Join(',', node.Arguments.Select(id => "_engineN" + N(id))) + ")",
                    "Sample2D" => "_engineSample_" + node.Name + "(_engineN" + N(node.Arguments[0]) + ", _engineN" + N(node.Arguments[1]) + ")",
                    _ => "_engineLoadBufferTexel_" + node.Name + "(_engineN" + N(node.Arguments[0]) + ")"
                };
                int occurrences = expression.Split(call, StringSplitOptions.None).Length - 1;
                // An earlier exact-value recipe may have replaced this call already. Reusing
                // that scalar again would add a branch without removing any GPU computation.
                if (occurrences == 0) return;
                if (occurrences != 1 || expression != call) throw Fail("A mapped call must retain exactly its expected expression.");
                candidates.Add(new(node.Id, earlier, basis, scope, lineIndex, line[..markerIndex], expression, prefix, suffix));
            }
            void Range(int start, int end, Dictionary<string, int> values, string scope)
            {
                for (int index = start; index < end; index++)
                {
                    var region = regions.Where(region => region.Start == index && region.Node.Id < end)
                        .OrderByDescending(region => region.Node.Id).FirstOrDefault();
                    if (region is not null)
                    {
                        // Inherit dominating parent values, but never export a branch-local
                        // value. The When result itself remains opaque in both fingerprints.
                        Range(region.Start, region.Node.Id, new(values, StringComparer.Ordinal), scope + "/" + N(region.Node.Id));
                        index = region.Node.Id; continue;
                    }
                    Visit(nodes[index], values, scope);
                }
            }
            Range(0, nodes.Length, new(StringComparer.Ordinal), "root");
        }
        if (candidates.Count == 0) return Unchanged();
        // Prefer actual readonly fetch reuse when a node is eligible in multiple independent
        // zero domains. One node receives one condition, and the recipe has a bounded scope.
        var chosen = new List<Candidate>(); var claimed = new HashSet<int>();
        foreach (var group in candidates.GroupBy(candidate => candidate.BaseNodeId)
            .OrderByDescending(group => group.Sum(candidate => nodes[candidate.NodeId].Operation is "Sample2D" or "SampleBufferTexel" ? 100 : 1))
            .ThenBy(group => group.Key).Take(MaximumDomains))
            foreach (var candidate in group.OrderBy(candidate => candidate.NodeId))
                if (claimed.Add(candidate.NodeId)) chosen.Add(candidate);
        var aliases = new List<WebGpuZeroIntervalAlias>();
        var predicates = new Dictionary<(int Base, string Scope), string>();
        foreach (var candidate in chosen.OrderBy(candidate => candidate.NodeId))
        {
            string variable = "_engineN" + N(candidate.NodeId);
            string predicatePrefix = "";
            if (!predicates.TryGetValue((candidate.BaseNodeId, candidate.Scope), out string? predicate))
            {
                predicate = Reserved + N(predicates.Count);
                predicates.Add((candidate.BaseNodeId, candidate.Scope), predicate);
                // A floating comparison can classify a nonzero subnormal as zero on an FTZ
                // GPU. Mask only the sign bit so this domain admits precisely +0 and -0.
                predicatePrefix = "bool " + predicate + " = ((asuint(_engineN" + N(candidate.BaseNodeId) + ") & 0x7fffffffu) == 0u); ";
            }
            string check = candidate.CheckPrefix.Length == 0 ? ";"
                : " " + variable + " = " + candidate.CheckPrefix + variable + candidate.CheckSuffix + ";";
            // All declarations, argument computations, accumulation order and each monotonic
            // numeric check stay in place. Only the inner pure call is conditional. Explicit
            // control flow avoids relying on eager ternary lowering to remove costly work.
            lines[candidate.Line] = "    " + predicatePrefix + candidate.Declaration.TrimStart() + " " + variable + "; [branch] if (" + predicate
                + ") { " + variable + " = _engineN" + N(candidate.EarlierNodeId) + "; } else { " + variable + " = "
                + candidate.Expression + "; }" + check;
            aliases.Add(new(candidate.NodeId, candidate.EarlierNodeId, candidate.BaseNodeId, nodes[candidate.NodeId].Operation, predicate, candidate.Scope));
        }
        var domains = aliases.GroupBy(alias => alias.BaseNodeId).OrderBy(group => group.Key)
            .Select(group => new WebGpuZeroIntervalDomain(group.Key, group.Count(), group.Select(alias => alias.Predicate).Distinct().Count())).ToArray();
        string lowered = string.Join('\n', lines);
        string proof = string.Join('\n', "webgpu-zero-interval-proof-v" + N(ProofSchemaVersion), Recipe, program.IrSha256,
            Hash(source), Hash(lowered), string.Join('\n', aliases.Select(alias => string.Join('|', N(alias.NodeId), N(alias.EarlierNodeId),
                N(alias.BaseNodeId), alias.Operation, alias.Predicate, alias.Scope))));
        return new(lowered, true, aliases.Count, domains, aliases.ToArray(), Hash(proof));
    }

    private static string[] Fingerprints(ShaderNodeInspection[] nodes, Dictionary<string, ShaderResourceBinding> resources, int basis)
    {
        var identities = new string[nodes.Length]; var zero = new bool[nodes.Length];
        foreach (var node in nodes)
        {
            zero[node.Id] = node.Id == basis || (PositiveScale(node, nodes) && zero[node.Arguments[0]]);
            if (zero[node.Id]) { identities[node.Id] = "zero-domain:" + N(basis); continue; }
            if (!Value(node.Operation)) { identities[node.Id] = "opaque:" + N(node.Id); continue; }
            string resourceKey = "";
            if (node.Operation is "Sample2D" or "SampleBufferTexel")
            {
                if (node.Name is null || !resources.TryGetValue(node.Name, out var resource)) throw Fail("A typed readonly sample must have its exact resource binding.");
                resourceKey = string.Join("|", resource.Name, resource.Kind, resource.Type, resource.Semantic);
            }
            identities[node.Id] = Hash(string.Join("|", node.Operation, node.Type, node.Semantic, node.Name ?? "", resourceKey,
                string.Join(',', node.Values.Select(value => BitConverter.SingleToUInt32Bits(value).ToString("x8", CultureInfo.InvariantCulture))),
                string.Join(',', node.Arguments.Select(argument => identities[argument]))));
        }
        return identities;
    }
    private static bool PositiveScale(ShaderNodeInspection node, ShaderNodeInspection[] nodes)
        => node.Operation == "Scale" && node.Type == ShaderValueType.Float && node.Arguments.Length == 2
            && nodes[node.Arguments[0]].Type == ShaderValueType.Float
            && nodes[node.Arguments[1]] is { Operation: "Constant", Type: ShaderValueType.Float, Values.Length: 1 } coefficient
            && float.IsFinite(coefficient.Values[0]) && coefficient.Values[0] > 0f;
    // Divide/Exp and control/helper operations may set invalid flags, and remain opaque.
    private static bool Value(string operation) => operation is "Input" or "Uniform" or "Constant" or "Add" or "Subtract"
        or "Multiply" or "Scale" or "Broadcast" or "Rgb" or "Compose" or "Max" or "Min" or "Dot" or "Lerp"
        or "Saturate" or "Pow" or "Less" or "Select" or "LinearToSrgb" or "Native" or "Components" or "Sample2D" or "SampleBufferTexel";
    private static string Hash(string source) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static WebGpuShaderCookException Fail(string message) => new("WEBGPU_ZERO_INTERVAL_ABI", message);
}
