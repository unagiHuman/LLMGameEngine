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
    private SceneDraw draw = null!;

    public void SetupScene(SceneDraw draw)
    {
        renderer.SetViewport(draw.Width, draw.Height);
        draw.Camera = renderer.Setup(draw.Builder, draw.RenderBudget);
        draw.SceneLighting = renderer.SceneLighting;
    }

    public void UpdateScene(SceneDraw draw)
    {
        // Values go through SceneDraw's public setters: a development session compiles this file apart from SceneDraw.
        this.draw = draw;
        renderer.SetViewport(draw.Width, draw.Height);
        draw.Camera = renderer.Update(draw.Builder, State.Tick * (1000.0 / 64), SetUniform);
        draw.SceneLighting = renderer.SceneLighting;
        draw.Views = renderer.SceneViews();
        renderer.UpdateTextures(SetDataTexture);
        renderer.UpdatePostValues(SetPostValue);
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
            default: throw Unsupported(name, value.Type);
        }
    }

    private void SetDataTexture(string id, float[] data) => draw.SetDataTexture(id, data);

    private void SetPostValue(string? pass, string name, THREE.ThreeUniformValue value)
    {
        var v = value.Value;
        if (pass is null)
        {
            switch (value.Type)
            {
                case ShaderValueType.Float: draw.SetPostShaderValue(name, v.X); break;
                case ShaderValueType.Float2: draw.SetPostShaderValue(name, new System.Numerics.Vector2(v.X, v.Y)); break;
                case ShaderValueType.Float3: draw.SetPostShaderValue(name, new System.Numerics.Vector3(v.X, v.Y, v.Z)); break;
                case ShaderValueType.Float4: draw.SetPostShaderValue(name, v); break;
                case ShaderValueType.Bool: draw.SetPostShaderValue(name, v.X != 0); break;
                default: throw Unsupported(name, value.Type);
            }
            return;
        }
        switch (value.Type)
        {
            case ShaderValueType.Float: draw.SetShaderValue(pass, name, v.X); break;
            case ShaderValueType.Float2: draw.SetShaderValue(pass, name, new System.Numerics.Vector2(v.X, v.Y)); break;
            case ShaderValueType.Float3: draw.SetShaderValue(pass, name, new System.Numerics.Vector3(v.X, v.Y, v.Z)); break;
            case ShaderValueType.Float4: draw.SetShaderValue(pass, name, v); break;
            case ShaderValueType.Bool: draw.SetShaderValue(pass, name, v.X != 0); break;
            default: throw Unsupported(name, value.Type);
        }
    }

    private static RenderContractException Unsupported(string name, ShaderValueType type)
        => new("THREE_UNIFORM_TYPE", $"Uniform '{name}' has type {type}; ThreeScene values support float, vec2, vec3, vec4 and bool.");

    public void Describe(SceneDraw draw)
    {
        SetupScene(draw);
        UpdateScene(draw);
    }

    public void Inspect(JsonFields fields)
    {
        fields.Add("threeDeclarationRebuilds", renderer.declarationRebuilds);
        fields.Add("threeTopologyEdits", renderer.topologyEdits);
        fields.Add("threeReplans", renderer.threeReplans);
        fields.Add("threePlanCacheHits", renderer.threePlanCacheHits);
        fields.Add("threeLastReplanMilliseconds", renderer.threeLastReplanMilliseconds);
        if (renderer.lastDiagnostic is { } diagnostic) fields.Add("threeDiagnostic", diagnostic);
    }
}
