namespace Engine.Rendering;

/// <summary>Diagnostics shared by the renderer and the CPU first-frame check when an input declares a
/// <see cref="RenderBudgetPolicy"/> but the active pipeline is not DeviceBudget.</summary>
public static class RenderBudgetPipelineDiagnostics
{
    /// <summary>The single game-skeleton declaration that aligns the scene builder, the author pipeline and UI budgets.</summary>
    public const string SkeletonDeclaration =
        "In a game-skeleton, implement ISkeletonRenderBudget in AuthorShaders/PostModule.cs.txt; the skeleton then uses that one policy for SceneDraw.Builder, the author pipeline and SceneDraw.RenderBudget.";

    /// <summary>Create the rejection for a budgeted input that reached a pipeline without a DeviceBudget.</summary>
    public static RenderContractException PipelineRequired(string code, string subject) => new(code,
        $"{subject} declares a RenderBudgetPolicy, but the active pipeline is not DeviceBudget. Call ColorPipelineBuilder.UseDeviceBudget(policy) with the same policy before any pipeline declaration and create the renderer with ForwardRenderer.CreatePipeline. {SkeletonDeclaration}");

    /// <summary>A short description of the scene named in a rejection.</summary>
    public static string DescribeScene(ForwardScene scene) =>
        $"Scene (meshes={scene.Meshes.Length}, materials={scene.Materials.Length}, instances={scene.Instances.Length})";

    /// <summary>The CPU part of the renderer's first-frame budget pairing: a budgeted scene or UI layer needs a DeviceBudget pipeline.
    /// Pass the active pipeline's policy, or null for a Standard pipeline. The renderer applies the same rules before GPU work.</summary>
    public static void ValidateFrame(ForwardFrameInput input, RenderBudgetPolicy? pipelineBudget)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (pipelineBudget is not null) return;
        if (input.Scene.DeviceBudget is not null)
            throw PipelineRequired("SCENE_DEVICE_BUDGET_PIPELINE_REQUIRED", DescribeScene(input.Scene));
        if (input.Overlay is { DeviceBudget: not null } layer && layer.Quads.Count > 0)
            throw PipelineRequired("UI_DEVICE_BUDGET_PIPELINE_REQUIRED", $"UI overlay layer (quads={layer.Quads.Count})");
    }
}
