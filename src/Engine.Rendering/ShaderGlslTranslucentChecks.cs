namespace Engine.Rendering;

internal static class ShaderGlslTranslucentChecks
{
    // The premultiplied blend preserves opaque alpha. The writable RGB lanes
    // carry the invalid value, shader signature and source site instead.
    internal const int VertexTag=1<<22;
    internal static uint Signature(ShaderProgram program)=>ShaderGlslVertexChecks.Signature(program).Low;
    internal static string FragmentColor(ShaderProgram fragment)
        =>FormattableString.Invariant($"float4(asfloat(0x7fc00000u),-{Signature(fragment)+1}.0,-(float(_engineTranslucentFault)+1.0),1.0)");
    internal static string VertexColor(ShaderProgram vertex)
        =>FormattableString.Invariant($"float4(asfloat(0x7fc00000u),-{Signature(vertex)+VertexTag+1}.0,-(float(asuint(_engineVertexInvalidColor(i._engineVertexStatus).w)&0x3fffffu)+1.0),1.0)");

    internal static void EmitHelpers(List<string> source, ShaderProgram program)
    {
        // Slang O2 can inline graph callees as well as their fault checks into
        // the entry body. Count those bodies even when the entry alone is small.
        bool outline = program.DevelopmentCheckedFunction is not null ||
            program.NumericChecks == ShaderNumericChecks.PerNode && program.TotalNodeCount > ShaderGraphBuilder.MaximumNodes;
        ShaderGlslVertexChecks.EmitFiniteHelpers(source, program, "_engineTranslucent", outline);
    }
}
