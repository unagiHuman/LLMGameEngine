#if SHADER_DEVELOPMENT_WORKER
using System.Text;

namespace Engine.Rendering.Vulkan;

public sealed partial class ShaderDevelopmentCooker
{
    // The package keeps the complete combined source. For the development compiler
    // only, specialize the copy *before* hashing it. Never infer a hit from a partial
    // hash of a different compiler input.
    private static string StageSource(string source, ShaderProgram fragment, bool vertex)
    {
        if (!fragment.UsesThreeGpuMath || fragment.SurfaceOutputs is not { } surface) return source;
        int signature = source.IndexOf("\n_engineSurface " + fragment.EntryPoint + "(", StringComparison.Ordinal);
        if (signature < 0) return source;
        int start = source.IndexOf("\n{\n", signature, StringComparison.Ordinal);
        if (start < 0) return source;
        start += 3;
        int end = source.IndexOf("\n}\n// Generated Shader IR schema 40. Forward material vertex interface.", start, StringComparison.Ordinal);
        if (end < 0) return source;
        // Neither generated vertex entry calls the surface evaluator.
        if (vertex) return source[..start] + "    return (_engineSurface)0;" + source[end..];

        // The eager Three coverage wrappers read only baseColor.w. Never prune
        // validity checks, structured flow or an unrecognized emission layout.
        if (fragment.UsesGlslRuntimeControl || fragment.UsesFoldRanges || fragment.UsesConditionalRegions ||
            surface.FragmentDepth is not null ||
            !source.Contains("bool _engineSurfaceValid(_engineSurface s){return true;}", StringComparison.Ordinal))
            return source;
        var nodes = fragment.NodeData;
        var color = nodes[surface.BaseColor];
        if (color.Operation != ShaderOperation.Compose || color.Arguments is not [_, int alpha] ||
            nodes[alpha].Type != ShaderValueType.Float) return source;
        var required = new bool[nodes.Length];
        required[alpha] = true;
        for (int i = alpha; i >= 0; --i)
            if (required[i])
                foreach (int arg in nodes[i].Arguments) required[arg] = true;
        var text = new StringBuilder(source, 0, start, source.Length);
        int id = 0;
        foreach (var line in source.AsSpan(start, end - start).EnumerateLines())
        {
            if (id == nodes.Length)
            {
                if (!line.StartsWith("    _engineSurface _engineSurfaceResult;") ||
                    !line.EndsWith("return _engineSurfaceResult;")) return source;
            }
            else if (id < nodes.Length && line.StartsWith($"    {ShaderTypes.Slang(nodes[id].Type)} _engineN{id} = ") &&
                line.EndsWith(";"))
            {
                if (required[id]) text.Append(line).Append('\n');
            }
            else return source;
            id++;
        }
        if (id != nodes.Length + 1) return source;
        return text.Append("    _engineSurface s=(_engineSurface)0; s.baseColor.w=_engineN").Append(alpha)
            .Append("; return s;").Append(source.AsSpan(end)).ToString();
    }

    // Scoped to one cooker and its verified toolchain. Only generated, self-contained
    // Slang enters this cache. Directory and output paths change with each attempt.
    private sealed class DevelopmentStageCache(long limit)
    {
        private sealed record Output(byte[] Binary, byte[] Reflection)
        {
            public long Bytes => Binary.LongLength + Reflection.LongLength;
        }

        private readonly Dictionary<string, Output> products = new(StringComparer.Ordinal);
        private readonly Queue<string> order = new();
        private long bytes;
        public int Hits { get; private set; }

        public string Key(string source, string[] options) =>
            string.Join('\0', PostShaderPackage.CompilerBinarySha256, Path.GetFileName(source),
                HashFile(source), string.Join('\0', options));

        public bool Restore(string key, string binary, string reflection, int maximum, string? subject)
        {
            Output? output;
            lock (products)
            {
                if (!products.TryGetValue(key, out output)) return false;
                Hits++;
            }
            ShaderProductLimits.CheckFile(output.Binary.Length, maximum, binary, subject);
            ShaderProductLimits.CheckFile(output.Reflection.Length, maximum, reflection, subject);
            File.WriteAllBytes(binary, output.Binary);
            File.WriteAllBytes(reflection, output.Reflection);
            return true;
        }

        public void Store(string key, string binary, string reflection)
        {
            if (new FileInfo(binary).Length + new FileInfo(reflection).Length > limit) return;
            var output = new Output(File.ReadAllBytes(binary), File.ReadAllBytes(reflection));
            lock (products)
            {
                if (products.ContainsKey(key) || output.Bytes > limit) return;
                while (bytes + output.Bytes > limit)
                {
                    string oldest = order.Dequeue();
                    bytes -= products[oldest].Bytes;
                    products.Remove(oldest);
                }
                products.Add(key, output);
                order.Enqueue(key);
                bytes += output.Bytes;
            }
        }
    }
}
#endif
