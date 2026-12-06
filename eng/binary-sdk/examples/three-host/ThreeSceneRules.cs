using Engine.Gameplay.Scene;
using Engine.Rendering;
using THREE = Engine.Three.THREE;

// Shared adapter for the generated game-skeleton's host types.
public abstract class ThreeSceneRules<TScene> : IRetainedSceneRules where TScene : THREE.IScene
{
    public sealed class StateData { public long Tick { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
    public void Step(in Input input) => State.Tick++;
    public void Hud(HudLines hud) { }

    private readonly THREE.WebGLRenderer renderer = THREE.WebGLRenderer.CreateScene<TScene>();
    private Engine.Rendering.Vulkan.AuthorShaderComposition composition = null!;

    public void SetupScene(SceneDraw draw)
    {
        renderer.SetViewport(draw.Width, draw.Height);
        draw.Camera = renderer.Setup(draw.Builder, draw.RenderBudget);
    }

    public void UpdateScene(SceneDraw draw)
    {
        renderer.SetViewport(draw.Width, draw.Height);
        composition = draw.ShaderComposition ?? throw new RenderContractException("THREE_SHADER_COMPOSITION", "Cook ThreeScene before drawing.");
        draw.Camera = renderer.Update(draw.Builder, State.Tick * (1000.0 / 64), SetUniform);
        draw.Views = renderer.SceneViews();
        renderer.UpdateTextures(SetDataTexture);
        renderer.UpdatePostValues(SetPostValue);
    }

    private void SetUniform(string program, string name, THREE.ThreeUniformValue value)
        => composition.QueueMaterialShaderValue(program, name, value.Type, value.Value);

    private void SetDataTexture(string id, float[] data) => composition.QueueDataTexture(id, data);

    private void SetPostValue(string? pass, string name, THREE.ThreeUniformValue value)
    {
        if (pass is null) composition.QueuePostShaderValue(name, value.Type, value.Value);
        else composition.QueueShaderValue(pass, name, value.Type, value.Value);
    }

    public void Describe(SceneDraw draw)
    {
        SetupScene(draw);
        UpdateScene(draw);
    }

    public void Inspect(JsonFields fields)
    {
        fields.Add("threeDeclarationRebuilds", renderer.declarationRebuilds);
        fields.Add("threeTopologyEdits", renderer.topologyEdits);
        if (renderer.lastDiagnostic is { } diagnostic) fields.Add("threeDiagnostic", diagnostic);
    }
}
