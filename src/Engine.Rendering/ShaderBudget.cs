namespace Engine.Rendering;

public enum ShaderCapacity { Standard, DeviceBudget }

public sealed partial class ShaderGraphBuilder
{
    public ShaderCapacity Capacity { get; }
    public long InputBudgetBytes { get; }
    private long declarationBytes;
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
        long candidate = checked(declarationBytes + bytes); RenderDeclarationBudget.Check(candidate, InputBudgetBytes); declarationBytes = candidate;
    }
}

public sealed partial class ShaderBudgetInspection
{
    public static string[] Warnings(ShaderProgram program) => RenderDeclarationBudget.Warnings(program.Resources.Length, 0, 0, program.NativeFunctions.Length, program.Nodes.Length);
}
