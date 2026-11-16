namespace Engine.Rendering;

/// <summary>Standard node bounds or an explicitly bounded declaration-byte budget.</summary>
/// <summary>Standard bounds node counts; DeviceBudget uses an explicit bounded input-byte budget.</summary>
public enum ShaderCapacity { Standard, DeviceBudget }

public sealed partial class ShaderGraphBuilder
{
    public ShaderCapacity Capacity { get; }
    public long InputBudgetBytes { get; }
    /// <summary>Number of nodes currently owned by this candidate graph.</summary>
    public int NodeCount => nodes.Count;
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
    public ShaderGraphBuilder(ShaderCapacity capacity, long inputBudgetBytes = 2L * 1024 * 1024)
    {
        if (!Enum.IsDefined(capacity) || inputBudgetBytes is < 1 or > 2097152) throw new RenderContractException("SHADER_INPUT_BUDGET");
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
    public static string[] Warnings(ShaderProgram program) => RenderDeclarationBudget.Warnings(program.Resources.Length, 0, 0, program.NativeFunctions.Length, program.Nodes.Length);
}
