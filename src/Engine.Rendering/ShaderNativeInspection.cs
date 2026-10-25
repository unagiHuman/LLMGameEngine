namespace Engine.Rendering;

/// <summary>Actual bounded pure-expression declaration costs, not GPU execution costs.
/// OpeningParentheses is the total number of '(' characters, not the maximum nesting depth.</summary>
public sealed record ShaderNativeExpressionInspection(string Name, ShaderSourceSpan? Source,
    int ExpressionCharacters, int MaximumExpressionCharacters, int OpeningParentheses, int MaximumOpeningParentheses,
    int MaximumObservedParenthesisDepth, int Parameters, int MaximumParameters,
    int CallSites, int MaximumCallArguments, bool WithinExpressionAndSignatureBounds);
public sealed record ShaderNativeBudgetInspection(int DeclaredFunctions, int MaximumDeclaredFunctions,
    int RemainingFunctionSlots, ShaderNativeExpressionInspection[] Functions);

public static partial class ShaderAuthoringInspection
{
    public const int MaximumNativeExpressionCharacters = 4096;
    public const int MaximumNativeOpeningParentheses = 64;
    public const int MaximumNativeParameters = 16;
    /// <summary>Inspect even a rejected declaration before RegisterNative. This does not execute or validate its expression grammar.</summary>
    public static ShaderNativeExpressionInspection InspectNative(ShaderNativeFunction function)
    {
        ArgumentNullException.ThrowIfNull(function);
        int opening = 0, depth = 0, maximumDepth = 0;
        foreach (char character in function.Expression ?? "")
        {
            if (character == '(') { opening++; depth++; maximumDepth = Math.Max(maximumDepth, depth); }
            else if (character == ')') depth--;
        }
        int characters = function.Expression?.Length ?? 0, parameters = function.Parameters?.Length ?? 0;
        return new(function.Name, function.Source, characters, MaximumNativeExpressionCharacters, opening, MaximumNativeOpeningParentheses,
            maximumDepth, parameters, MaximumNativeParameters, 0, 0,
            characters is > 0 and <= MaximumNativeExpressionCharacters && opening <= MaximumNativeOpeningParentheses
            && function.Parameters is not null && parameters <= MaximumNativeParameters);
    }
    /// <summary>Return isolated declaration costs and actual argument counts, including unreachable/eager Native call sites.
    /// The existing declaration and IR argument limit is 16; individual explicit signatures may be smaller.
    /// Missing Native provenance is marked &lt;native-inspection&gt; only in these DTOs; program metadata and compiler Source maps are unchanged.</summary>
    public static ShaderNativeBudgetInspection InspectNative(ShaderProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        var nodes = program.NodeData.ToArray();
        var functions = program.NativeData.ToArray().Select(function =>
        {
            var calls = nodes.Where(node => node.Operation == ShaderOperation.Native && node.Name == function.Name).ToArray();
            return InspectNative(function) with { Source = function.Source ?? new("<native-inspection>", Symbol: program.EntryPoint + "/native/" + function.Name),
                CallSites = calls.Length, MaximumCallArguments = calls.Length == 0 ? 0 : calls.Max(call => call.Arguments.Length) };
        }).ToArray();
        return new(functions.Length, ShaderGraphBuilder.MaximumNativeFunctions,
            Math.Max(0, ShaderGraphBuilder.MaximumNativeFunctions - functions.Length), functions);
    }
}
