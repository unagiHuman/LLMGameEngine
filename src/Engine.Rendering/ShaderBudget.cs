namespace Engine.Rendering;

/// <summary>Standard bounds node counts; DeviceBudget uses an explicit bounded input-byte budget.</summary>
public enum ShaderCapacity { Standard, DeviceBudget }

/// <summary>Numerical validation policy. The Three renderer selects its own GLSL policy.</summary>
public enum ShaderNumericChecks { PerNode = 0, FinalOutput = 1, ThreeGpu = 2, ThreeDiagnostic = 3 }

public sealed partial class ShaderGraphBuilder
{
    public ShaderCapacity Capacity { get; }
    public long InputBudgetBytes { get; }
    public ShaderNumericChecks NumericChecks { get; }
    internal bool RenderBuilderOrigin { get; set; }
    internal bool GBufferBuilderOrigin { get; set; }
    private readonly HashSet<int> glslOutputs = [];
    private HashSet<int>? glslMaterialOutputs;
    internal void NoteGlslMaterialOutput(ShaderExpr<ShaderFloat4> output) => (glslMaterialOutputs ??= []).Add(output.NodeId);
    internal bool IsGlslMaterialOutput(ShaderExpr<ShaderFloat4> output) => glslMaterialOutputs?.Contains(Own(output).Id) == true;
    private readonly Dictionary<int, ShaderSourceSpan> glslPassOutputs = [];
    internal void NoteGlslPassOutput(ShaderExpr<ShaderFloat4> output, string module, ShaderSourceSpan lastStatement)
    {
        var source = Own(output).Source;
        glslPassOutputs[output.NodeId] = source.File == module && source.Line > 0 ? source : lastStatement;
    }
    private readonly Dictionary<int,ShaderSourceSpan> glslTranslucentOutputs = [];
    internal void NoteGlslTranslucentOutput(ShaderExpr<ShaderFloat4> output,string module)
    {
        var source=Own(output).Source;
        glslTranslucentOutputs[output.NodeId]=source.File==module&&source.Line>0?source:new(module,1,1);
    }
    internal ShaderSourceSpan RequireGlslTranslucentOutput(ShaderExpr<ShaderFloat4> output)
        =>glslTranslucentOutputs.TryGetValue(Own(output).Id,out var source)?source:
            throw new RenderContractException("MATERIAL_GLSL_TRANSLUCENT_OUTPUT_REQUIRED",
                "Compile straight RGBA with CompileTranslucentMaterial before calling GlslOutputs.TranslucentMaterial.");
    internal void NoteGlslOutput(ShaderExpr<ShaderFloat4> output) => glslOutputs.Add(output.NodeId);
    internal void NoteGlslColorOutput(ShaderExpr<ShaderFloat4> input, ShaderExpr<ShaderFloat4> output) { if(glslOutputs.Contains(input.NodeId)) glslOutputs.Add(output.NodeId); }
    private void RequireNumericScope(string output, bool allowed = false)
    { if (NumericChecks != ShaderNumericChecks.PerNode && !allowed) throw ShaderErrors.Fail("SHADER_NUMERIC_CHECKS_SCOPE", "FinalOutput requires a GLSL output; the selected output is " + output + ".", actual: output, hint: "Use a GLSL output or select ShaderNumericChecks.PerNode."); }
    internal int? GlslColorCheckCount(ShaderExpr<ShaderFloat4> output)
    {
        try
        {
            string entry="glslCost"; while(symbols.Contains(entry)) entry+="X";
            var program=new ShaderProgram(entry,output.NodeId,nodes.ToArray(),functions.Values.OrderBy(f=>f.Name,StringComparer.Ordinal).ToArray(),ShaderStage.Compute,resources.Values.ToArray(),usesOutlinedComputeValidation:usesOutlinedComputeValidation,usesComputeConstantProofs:usesComputeConstantProofs,outlinedComputeNativeFunctions:outlinedComputeNativeFunctions.ToArray(),capacity:Capacity,inputBudgetBytes:InputBudgetBytes,graphFunctions:graphFunctions.Values.ToArray());
            var result=ShaderCompiler.Generate(program,bindingAbi:ColorShaderAuthoring.AbiFor(program));
            if(!result.Success)return null;
            string source=result.GeneratedSource;
            int calls=System.Text.RegularExpressions.Regex.Matches(source,@"_engine(?:When|Compute)Check\(").Count;
            int declarations=System.Text.RegularExpressions.Regex.Matches(source,@"(?m)^(?:\[noinline\] )?float[234]? _engine(?:When|Compute)Check\(").Count;
            return calls-declarations;
        }
        catch(ShaderBuildException){return null;}
        catch(RenderContractException){return null;}
    }
    /// <summary>Number of nodes currently owned by this candidate graph.</summary>
    public int NodeCount => checked(nodes.Count + graphFunctions.Values.Sum(f => f.NodeData.Length));
    /// <summary>Node count limit; DeviceBudget instead bounds declaration bytes.</summary>
    public int MaximumNodeCount => NodeLimit;
    /// <summary>Declaration bytes charged to the DeviceBudget candidate.</summary>
    public long DeclarationBytes => declarationBytes;
    private long declarationBytes;
    internal long AttemptedDeclarationBytes { get; private set; }
    private int NativeLimit => Capacity == ShaderCapacity.DeviceBudget ? int.MaxValue : MaximumNativeFunctions;
    private int NodeLimit => Capacity == ShaderCapacity.DeviceBudget ? int.MaxValue : MaximumNodes;
    private int ResourceLimit => Capacity == ShaderCapacity.DeviceBudget ? int.MaxValue : MaximumResources;
    public ShaderGraphBuilder() : this(ShaderCapacity.Standard) { }
    private readonly bool automaticBudget;
    public ShaderGraphBuilder(ShaderCapacity capacity) : this(capacity, ShaderNumericChecks.PerNode) { }
    public ShaderGraphBuilder(ShaderCapacity capacity, long inputBudgetBytes)
        : this(capacity, ShaderNumericChecks.PerNode, inputBudgetBytes) { }
    public ShaderGraphBuilder(ShaderCapacity capacity, ShaderNumericChecks numericChecks)
        : this(capacity, numericChecks, DefaultBudget(capacity))
        => automaticBudget = InputBudgetBytes > ShaderProgram.LegacyInputBytes;

    private static long DefaultBudget(ShaderCapacity capacity) =>
        capacity == ShaderCapacity.DeviceBudget && Engine.Three.THREE.CurrentDataBudget is { ThreeCapabilities: not null } policy
            ? Math.Min(policy.InputBytes, Array.MaxLength) : ShaderProgram.LegacyInputBytes;
    public ShaderGraphBuilder(ShaderCapacity capacity, long inputBudgetBytes, ShaderNumericChecks numericChecks) : this(capacity, numericChecks, inputBudgetBytes) { }
    public ShaderGraphBuilder(ShaderCapacity capacity, ShaderNumericChecks numericChecks, long inputBudgetBytes)
    {
        if (!Enum.IsDefined(numericChecks)) throw new ArgumentOutOfRangeException(nameof(numericChecks));
        NumericChecks = numericChecks;
        ShaderProgram.ValidateInputBudget(capacity, inputBudgetBytes);
        Capacity = capacity; InputBudgetBytes = inputBudgetBytes;
    }
    private void ChargeDeclaration(long bytes)
    {
        if (Capacity != ShaderCapacity.DeviceBudget) return;
        long candidate = checked(declarationBytes + bytes); AttemptedDeclarationBytes = candidate; RenderDeclarationBudget.Check(candidate, InputBudgetBytes); declarationBytes = candidate;
    }
}

public sealed partial class ShaderBudgetInspection
{
    public static string[] Warnings(ShaderProgram program) => RenderDeclarationBudget.Warnings(program.Resources.Length, 0, 0, program.NativeFunctions.Length, program.TotalNodeCount);
}
