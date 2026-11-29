namespace Engine.Rendering;

/// <summary>Finds texture samples that feed an arm of a GLSL if/else or ?: selection.</summary>
/// <remarks>GLSL evaluates only the chosen operand of ?:, but this compiler lowers both forms to an eager Select.
/// Both arms therefore run, and a sample's input check (zero or non-finite direction, non-finite coordinate,
/// out-of-range LOD) in the arm that is not chosen still invalidates the pixel. The hint names those samples.</remarks>
internal static class ShaderGlslBranchSamples
{
    internal const int MaximumListed = 4;

    internal static string Hint(IEnumerable<ShaderProgram> programs)
    {
        var sites = programs.SelectMany(Sites).Distinct().ToArray();
        if (sites.Length == 0) return "";
        string listed = string.Join(", ", sites.Take(MaximumListed)) + (sites.Length > MaximumListed ? $" and {sites.Length - MaximumListed} more" : "");
        return " Texture samples inside if/else or ?: run for both arms here: " + listed + ". " +
            "A zero or non-finite direction, a non-finite coordinate or an out-of-range LOD in the arm that is not chosen " +
            "still invalidates the pixel; for example refract() returns vec3(0.0) at total internal reflection. " +
            "Choose the direction or coordinate before sampling, or give the unused arm a valid direction.";
    }

    internal static string[] Sites(ShaderProgram program)
    {
        var nodes = program.NodeData.ToArray();
        var inArm = new bool[nodes.Length];
        var pending = new Stack<int>();
        foreach (var node in nodes)
            if (node.Operation == ShaderOperation.Select && node.Arguments.Length == 3)
            {
                pending.Push(node.Arguments[1]);
                pending.Push(node.Arguments[2]);
            }
        while (pending.Count > 0)
        {
            int id = pending.Pop();
            if (id < 0 || id >= nodes.Length || inArm[id]) continue;
            inArm[id] = true;
            foreach (int argument in nodes[id].Arguments) pending.Push(argument);
        }
        var sites = new List<string>();
        for (int i = 0; i < nodes.Length; i++)
        {
            var node = nodes[i];
            if (!inArm[i] || node.Operation is not (ShaderOperation.SampleCube or ShaderOperation.Sample2D or ShaderOperation.SampleImageImplicit)) continue;
            var source = node.Source;
            string at = source.Line > 0 ? $" at {source.File}:{source.Line}:{source.Column}" : "";
            sites.Add($"'{node.Name}'{at}");
        }
        return sites.ToArray();
    }
}
