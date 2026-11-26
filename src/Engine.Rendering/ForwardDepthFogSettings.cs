using System.Numerics;

namespace Engine.Rendering;

public enum ForwardDepthFogMode { Range, ExponentialSquared }

/// <summary>Fog color in linear RGB. Range uses view depth in metres, and density is in inverse metres.</summary>
public sealed record ForwardDepthFogSettings(Vector3 ColorLinear,
    ForwardDepthFogMode Mode = ForwardDepthFogMode.Range, float Near = 1, float Far = 1000, float Density = .00025f)
{
    internal void Validate()
    {
        if (!Enum.IsDefined(Mode) || !RenderMath.Finite(ColorLinear) || Vector3.Min(ColorLinear, Vector3.Zero) != Vector3.Zero)
            throw new RenderContractException("FORWARD_DEPTH_FOG_SETTINGS");
        if (Mode == ForwardDepthFogMode.Range &&
            (!float.IsFinite(Near) || !float.IsFinite(Far) || Near < 0 || Far <= Near))
            throw new RenderContractException("FORWARD_DEPTH_FOG_RANGE", "Fog requires finite 0 <= Near < Far.");
        if (Mode == ForwardDepthFogMode.ExponentialSquared && (!float.IsFinite(Density) || Density < 0))
            throw new RenderContractException("FORWARD_DEPTH_FOG_DENSITY", "FogExp2 requires a finite nonnegative density.");
    }
}

public static partial class ColorShaderAuthoring
{
    /// <summary>Blend scene color by the first opaque surface's positive view depth. Background and alpha are retained.</summary>
    public static ShaderProgram SceneDepthFog(ForwardDepthFogSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        var graph = new ShaderGraphBuilder();
        var color = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var depth = graph.Input<ShaderFloat>(RenderViewInputs.ViewDepthInput);
        var valid = graph.Input<ShaderBool>(RenderViewInputs.SurfaceValidInput);
        var range = settings.Mode == ForwardDepthFogMode.Range;
        const string function = "sceneDepthFogAmount";
        graph.EnsureNative(new(function, ShaderValueType.Float, ShaderSemantic.None,
            [new("depth", ShaderValueType.Float), new("start", ShaderValueType.Float), new("end", ShaderValueType.Float)],
            range ? "smoothstep(start,end,depth)" : "1.0-exp(-pow(clamp(depth*end,0.0,16.0),2.0))",
            [ShaderStage.Compute], ["float32"]));
        var start = graph.Constant(range ? settings.Near : 0);
        var end = graph.Constant(range ? settings.Far : settings.Density);
        var amount = graph.Call<ShaderFloat>(function, null, ShaderValue.From(depth), ShaderValue.From(start), ShaderValue.From(end));
        const string blend = "sceneDepthFogBlend";
        graph.EnsureNative(new(blend, ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor),
             new("fog", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("amount", ShaderValueType.Float)],
            "float4(lerp(color.rgb,fog,amount),color.a)", [ShaderStage.Compute], ["float32"]));
        var fog = graph.Constant(settings.ColorLinear, ShaderSemantic.LinearColor);
        var result = graph.Call<ShaderFloat4>(blend, null, ShaderValue.From(color), ShaderValue.From(fog), ShaderValue.From(amount));
        return graph.Build("sceneDepthFog", graph.Select(valid, result, color));
    }
}
