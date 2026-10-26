namespace Engine.Rendering;

public sealed partial class RenderAuthoringPlan
{
    public string[] InspectScaleWarnings()=>RenderDeclarationBudget.AuthoringWarnings(passes.Length,buffers.Length,histories.Length,checked(passes.Length+histories.Length+geometryInputs.Length*3),4);
}

public sealed partial class RenderAuthoringBuilder
{
    private readonly RenderBudgetPolicy deviceBudget;
    private long declarationBytes;
    internal RenderBudgetPolicy? SceneScaleBudget=>resourceProfile==RenderAuthoringResourceProfile.DeviceBudget?deviceBudget:null;
    private void ChargeDeclaration(string id, long additionalBytes = 0)
    {
        if (resourceProfile != RenderAuthoringResourceProfile.DeviceBudget) return;
        long candidate = checked(declarationBytes + 512 + RenderDeclarationBudget.TextBytes(id) + additionalBytes);
        deviceBudget.ValidateInput(candidate); declarationBytes = candidate;
    }
}
