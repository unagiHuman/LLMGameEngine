using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class ColorPipelineBuilder
{
    private RenderBudgetPolicy deviceBudget = RenderBudgetPolicy.Compatibility;
    private long declarationBytes;
    internal RenderBudgetPolicy? SceneScaleBudget=>ResourceProfile==RenderResourceProfile.DeviceBudget?deviceBudget:null;
    public void UseDeviceBudget(RenderBudgetPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (passes.Count != 0 || buffers.Count != 0 || histories.Count != 0 || images.Count != 0)
            throw new RenderContractException("RENDER_RESOURCE_PROFILE_BEFORE_DECLARATIONS");
        UseResourceProfile(RenderResourceProfile.DeviceBudget); deviceBudget = policy;
    }
    private void ChargeDeclaration(string id, long additionalBytes = 0)
    {
        if (ResourceProfile != RenderResourceProfile.DeviceBudget) return;
        long candidate = checked(declarationBytes + 512 + RenderDeclarationBudget.TextBytes(id) + additionalBytes);
        deviceBudget.ValidateInput(candidate); declarationBytes = candidate;
    }
}

public sealed partial class ColorPipelinePlan
{
    public RenderBudgetPolicy BudgetPolicy { get; }
    public string[] InspectScaleWarnings() => [..RenderDeclarationBudget.Warnings(
        checked(buffers.Length + images.Length * 2 + histories.Length * 2 + passes.Length), passes.Length, histories.Length),
        ..RenderDeclarationBudget.AuthoringWarnings(passes.Length,buffers.Length,histories.Length,checked(passes.Length+images.Length+histories.Length+geometryInputs.Length*3))];
}
