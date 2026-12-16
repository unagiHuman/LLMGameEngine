#if SHADER_DEVELOPMENT_WORKER
using Engine.Rendering.Vulkan;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Live;

internal interface IDevelopmentThreePrograms
{
    IReadOnlyList<THREE.ThreeMaterialRecipe>? Recipes { get; }
}

internal static class DevelopmentShaderStrings
{
    internal readonly record struct Edit(string Before, string After);

    // Compare all tokens including directives and trivia. In particular, the
    // expression and alignment/format inside a hole must stay unchanged.
    internal static List<Edit>? Changes(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after)
    {
        if (before.Count != after.Count) return null;
        var edits = new List<Edit>();
        foreach (var (file, source) in before)
        {
            if (!after.TryGetValue(file, out var next)) return null;
            if (source == next) continue;
            if (!file.StartsWith("AuthorShaders/", StringComparison.Ordinal) || !file.EndsWith(".cs", StringComparison.Ordinal)) return null;
            var left = SyntaxFactory.ParseCompilationUnit(source);
            var right = SyntaxFactory.ParseCompilationUnit(next);
            if (left.ContainsDiagnostics || right.ContainsDiagnostics) return null;
            using var tokens = right.DescendantTokens().GetEnumerator();
            foreach (var a in left.DescendantTokens())
            {
                if (!tokens.MoveNext()) return null;
                var b = tokens.Current;
                if (a.RawKind != b.RawKind || a.LeadingTrivia.ToFullString() != b.LeadingTrivia.ToFullString() ||
                    a.TrailingTrivia.ToFullString() != b.TrailingTrivia.ToFullString()) return null;
                if (a.Text == b.Text) continue;
                if (a.Parent?.AncestorsAndSelf().Any(n => n is InterpolationSyntax) != false ||
                    a.Kind() is not (SyntaxKind.StringLiteralToken or SyntaxKind.SingleLineRawStringLiteralToken
                        or SyntaxKind.MultiLineRawStringLiteralToken or SyntaxKind.InterpolatedStringTextToken)) return null;
                string oldText = Value(a), newText = Value(b);
                if (oldText.Length == 0 || oldText == newText) return null;
                edits.Add(new(oldText, newText));
            }
            if (tokens.MoveNext()) return null;
        }
        return edits.Count == 0 ? null : edits;
    }

    private static string Value(SyntaxToken token)
    {
        if (token.Parent is InterpolatedStringTextSyntax { Parent: InterpolatedStringExpressionSyntax s } &&
            !s.StringStartToken.Text.Contains("\"\"\"", StringComparison.Ordinal))
            return token.ValueText.Replace("{{", "{").Replace("}}", "}");
        return token.ValueText;
    }

    // Use the unexpanded literal whenever possible. For an expanded include
    // retain only the unchanged boundaries and edited lines between directives.
    private static Edit? BetweenIncludes(Edit edit)
    {
        var a = edit.Before.Split('\n');
        var b = edit.After.Split('\n');
        if (a.Length != b.Length) return null;
        int start = 0;
        Edit? part = null;
        for (int i = 0; i <= a.Length; i++)
        {
            if (i < a.Length && !a[i].TrimStart().StartsWith("#include", StringComparison.Ordinal)) continue;
            if (i < a.Length && a[i] != b[i]) return null;
            string old = string.Join('\n', a[start..i]), next = string.Join('\n', b[start..i]);
            if (old != next)
            {
                if (part is not null || old.Trim().Length == 0) return null;
                part = new(old, next);
            }
            start = i + 1;
        }
        return part;
    }

    internal static Dictionary<int, string>? Replace(IReadOnlyList<string> sources, List<Edit> edits)
    {
        var hits = new List<(int Stage, int Start, Edit Edit)>();
        int Locate(string text, out int offset)
        {
            int index = -1;
            offset = -1;
            for (int i = 0; i < sources.Count; i++)
            {
                int at = sources[i].IndexOf(text, StringComparison.Ordinal);
                if (at < 0) continue;
                if (index >= 0 || sources[i].IndexOf(text, at + 1, StringComparison.Ordinal) >= 0) return -2;
                index = i;
                offset = at;
            }
            return index;
        }
        foreach (var original in edits)
        {
            var edit = original;
            int index = Locate(edit.Before, out int at);
            if (index == -1 && edit.Before.Contains("#include", StringComparison.Ordinal) && BetweenIncludes(edit) is { } segment)
            {
                edit = segment;
                index = Locate(edit.Before, out at);
            }
            if (index < 0) return null;
            hits.Add((index, at, edit));
        }
        var result = new Dictionary<int, string>();
        foreach (var group in hits.GroupBy(h => h.Stage))
        {
            string value = sources[group.Key];
            int end = value.Length;
            foreach (var (_, at, edit) in group.OrderByDescending(h => h.Start))
            {
                if (at + edit.Before.Length > end) return null;
                value = string.Concat(value.AsSpan(0, at), edit.After, value.AsSpan(at + edit.Before.Length));
                end = at;
            }
            result.Add(group.Key, value);
        }
        return result;
    }
}

public sealed partial class ShaderDevelopmentReload
{
    private sealed record SwapInput(ShaderDevelopmentResult Accepted, Dictionary<int, string> Stages);

    public Task<ShaderDevelopmentResult>? TrySwapThreeAsync(ShaderDevelopmentResult accepted, ShaderDevelopmentResult post,
        IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after)
    {
        if (kind != ShaderDevelopmentKind.Material || accepted.ThreePrograms is not { } recipes ||
            accepted.SkeletonMaterials?.Count != recipes.Count || post.ThreeAssets is not null || post.ThreeImageInputs?.Count != 0 ||
            !DevelopmentThreeDeclaration.StandardAdapters(file, post.File) ||
            DevelopmentShaderStrings.Changes(before, after) is not { } edits) return null;
        var sources = recipes.SelectMany(r => new[] { r.Material.vertexShader, r.Material.fragmentShader }).ToArray();
        var stages = DevelopmentShaderStrings.Replace(sources, edits);
        return stages is null ? null : Enqueue(file, default, false, post.SkeletonDeviceBudget, swap: new(accepted, stages));
    }

    private ShaderDevelopmentResult PrepareSwap(ShaderDevelopmentCooker cooker, SwapInput input)
    {
        var programs = input.Accepted.SkeletonMaterials!.ToArray();
        var fragments = new Dictionary<string, DevelopmentHdrFragment>(StringComparer.Ordinal);
        foreach (int i in input.Stages.Keys.Select(k => k / 2).Distinct())
        {
            var recipe = input.Accepted.ThreePrograms![i];
            var (fragment, vertex) = recipe.DevelopmentShaders(
                input.Stages.GetValueOrDefault(2 * i, recipe.Material.vertexShader),
                input.Stages.GetValueOrDefault(2 * i + 1, recipe.Material.fragmentShader));
            AuthorShaderComposition.ValidateSkeletonMaterialShadows(fragment, recipe.Id);
            RejectExplicitNativeNonfinite(fragment, file);
            RejectExplicitNativeNonfinite(vertex, file);
            if (cooker.TryPreviewHdr(programs[i].Package, fragment, vertex) is { } hdr)
            {
                fragments.Add(recipe.Id, hdr);
                continue;
            }
            var cooked = cooker.CookMaterial(fragment, default, sceneLighting: true, localShadows: true,
                vertex: vertex, cancellation: default, screenData: false, authorMaterial: recipe.Material.DiagnosticLabel(recipe.Id));
            programs[i] = programs[i] with { Package = cooked.Package.WithDevelopmentSource(fragment, vertex) };
        }
        return input.Accepted with { SkeletonMaterials = programs, PreviewFragments = fragments };
    }
}
#endif
