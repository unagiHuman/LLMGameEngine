using Engine.Gameplay.Scene;
using Engine.Rendering;
using THREE = Engine.Three;

public sealed class GameRules : IRetainedSceneRules
{
    public sealed class StateData { public long Tick { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
    public void Step(in Input input) => State.Tick++;
    public void Hud(HudLines hud) { }

    private readonly (THREE.WebGLRenderer Renderer, THREE.PerspectiveCamera Camera) scene = ThreeScene.Create();
    private SceneDraw draw = null!;

    public void SetupScene(SceneDraw draw)
    {
        scene.Camera.aspect = (float)draw.Width / draw.Height;
        scene.Camera.updateProjectionMatrix();
        draw.Camera = scene.Renderer.Setup(draw.Builder, draw.RenderBudget);
    }

    public void UpdateScene(SceneDraw draw)
    {
        this.draw = draw;
        draw.Camera = scene.Renderer.Update(draw.Builder, State.Tick * (1000.0 / 64), SetUniform);
    }

    private void SetUniform(string program, string name, THREE.ThreeUniformValue value)
    {
        var v = value.Value;
        switch (value.Type)
        {
            case ShaderValueType.Float: draw.SetMaterialShaderValue(program, name, v.X); break;
            case ShaderValueType.Float2: draw.SetMaterialShaderValue(program, name, new System.Numerics.Vector2(v.X, v.Y)); break;
            case ShaderValueType.Float3: draw.SetMaterialShaderValue(program, name, new System.Numerics.Vector3(v.X, v.Y, v.Z)); break;
            case ShaderValueType.Float4: draw.SetMaterialShaderValue(program, name, v); break;
            case ShaderValueType.Bool: draw.SetMaterialShaderValue(program, name, v.X != 0); break;
        }
    }

    public void Describe(SceneDraw draw)
    {
        SetupScene(draw);
        UpdateScene(draw);
    }

    public void Inspect(JsonFields fields)
    {
        fields.Add("threeDeclarationRebuilds", scene.Renderer.declarationRebuilds);
        fields.Add("threeTopologyEdits", scene.Renderer.topologyEdits);
        if (scene.Renderer.lastDiagnostic is { } diagnostic) fields.Add("threeDiagnostic", diagnostic);
    }
}
