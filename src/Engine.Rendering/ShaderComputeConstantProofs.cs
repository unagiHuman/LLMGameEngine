namespace Engine.Rendering;

/// <summary>Reuses the validated declaration of an immutable finite float32 literal.
/// This is not a range analysis of runtime values or arithmetic results.</summary>
internal static class ShaderComputeConstantProofs
{
    // ShaderCompiler calls this only after ShaderValidation.Program has validated the
    // complete declaration. Keep the predicate fail closed as well: a malformed JSON
    // node must never acquire a proof merely because its remaining values are finite.
    // The emitter keeps the exact literal spelling, including -0.0; no folding,
    // substitution, input check or monotonic invalid flag is changed here.
    internal static bool ReusesFiniteConstant(ShaderProgram program, ShaderNode node)
    {
        if (!program.UsesComputeConstantProofs || program.Stage != ShaderStage.Compute
            || node.Operation != ShaderOperation.Constant || node.Name is not null
            || node.Arguments.Length != 0) return false;
        int components = node.Type switch
        {
            ShaderValueType.Float => 1,
            ShaderValueType.Float2 => 2,
            ShaderValueType.Float3 => 3,
            ShaderValueType.Float4 => 4,
            _ => 0
        };
        return components != 0 && node.Values.Length == components
            && node.Values.All(float.IsFinite);
    }
}
