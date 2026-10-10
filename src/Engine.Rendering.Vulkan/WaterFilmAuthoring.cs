using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A continuous render-only wet/dry transition. It does not integrate water or alter simulation state.</summary>
public sealed record WaterFilmOptions
{
    public float TransitionThickness { get; init; } = .03f;
    public float DrySeparation { get; init; } = .025f;
    public float CoverageThickness { get; init; } = .025f;
    public void Validate()
    {
        if (!float.IsFinite(TransitionThickness) || TransitionThickness is < .0001f or > 1
            || !float.IsFinite(DrySeparation) || DrySeparation is < .0001f or > 1
            || !float.IsFinite(CoverageThickness) || CoverageThickness is < .0001f or > 1)
            throw new RenderContractException("WATER_FILM_OPTIONS");
    }
}

public readonly record struct ShaderWaterFilmSurface(ShaderExpr<ShaderFloat> Height, ShaderExpr<ShaderFloat2> HeightGradient);
public readonly record struct WaterFilmSurface(float Height, Vector2 HeightGradient);

/// <summary>Blend a declared surface into the same terrain continuously, then fade radiance at its intersection.
/// The author supplies height and gradients in the same world X/Z basis; no extra field, pass or History is allocated.</summary>
public static partial class WaterFilmAuthoring
{
    public const float MaximumAbsoluteHeight = 1000000, MaximumAbsoluteGradient = 10000;
    private const string Invalid = "asfloat(2143289344)";
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    public static ShaderWaterFilmSurface Surface(RenderShaderBuilder shader, ShaderExpr<ShaderFloat> surfaceHeight,
        ShaderExpr<ShaderFloat2> surfaceGradient, ShaderExpr<ShaderFloat> terrainHeight,
        ShaderExpr<ShaderFloat2> terrainGradient, WaterFilmOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(shader); options ??= new(); options.Validate();
        if (shader.Kind != RenderShaderKind.Compute) throw new RenderContractException("WATER_FILM_GEOMETRY_KIND");
        var g = shader.Graph;
        string valid = Finite("water") + "&&" + Finite("ground") + "&&" + Finite("wg") + "&&" + Finite("gg")
            + "&&abs(water)<=1000000.0&&abs(ground)<=1000000.0&&all(abs(wg)<=10000.0)&&all(abs(gg)<=10000.0)";
        ShaderNativeParameter[] args = [new("water", ShaderValueType.Float),new("wg", ShaderValueType.Float2),
            new("ground", ShaderValueType.Float),new("gg", ShaderValueType.Float2),new("transition", ShaderValueType.Float),new("separation", ShaderValueType.Float)];
        // With t=water-ground, H=ground-separation+w(t)*(t+separation).
        // Its analytic derivative is gg+[w+w'*(t+separation)]*(wg-gg), including the wet/dry branch.
        string t = "max(water-ground,0.0)", u = "saturate((water-ground)/transition)";
        string w = "(" + u + "*" + u + "*(3.0-2.0*" + u + "))";
        string derivative = "(water>ground&&water-ground<transition?6.0*" + u + "*(1.0-" + u + ")/transition:0.0)";
        Native(g,"waterFilmHeight",ShaderValueType.Float,args,"(" + valid + "?ground-separation+" + w + "*(" + t + "+separation):" + Invalid + ")");
        Native(g,"waterFilmGradient",ShaderValueType.Float2,args,"(" + valid + "?gg+(" + w + "+" + derivative + "*(" + t + "+separation))*(wg-gg):float2(" + Invalid + "))");
        ShaderValue[] values = [ShaderValue.From(surfaceHeight),ShaderValue.From(surfaceGradient),ShaderValue.From(terrainHeight),
            ShaderValue.From(terrainGradient),ShaderValue.From(g.Constant(options.TransitionThickness)),ShaderValue.From(g.Constant(options.DrySeparation))];
        return new(g.Call<ShaderFloat>("waterFilmHeight",null,values),g.Call<ShaderFloat2>("waterFilmGradient",null,values));
    }

    /// <summary>Current geometric film height minus the same terrain height; smooth [0,1] radiance coverage.
    /// This is a declared colour composition, not transparent depth or a substitute for matching geometry.</summary>
    public static ShaderExpr<ShaderFloat> Coverage(RenderShaderBuilder shader, ShaderExpr<ShaderFloat> geometricHeight,
        ShaderExpr<ShaderFloat> terrainHeight, WaterFilmOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(shader); options ??= new(); options.Validate();
        if (shader.Kind is not (RenderShaderKind.Compute or RenderShaderKind.Color or RenderShaderKind.Material))
            throw new RenderContractException("WATER_FILM_SHADER_KIND");
        var g=shader.Graph;
        Native(g,"waterFilmCoverage",ShaderValueType.Float,
            [new("water",ShaderValueType.Float),new("ground",ShaderValueType.Float),new("thickness",ShaderValueType.Float)],
            "(" + Finite("water") + "&&" + Finite("ground") + "&&abs(water)<=1000000.0&&abs(ground)<=1000000.0?smoothstep(0.0,thickness,water-ground):" + Invalid + ")");
        return g.Call<ShaderFloat>("waterFilmCoverage",null,ShaderValue.From(geometricHeight),ShaderValue.From(terrainHeight),
            ShaderValue.From(g.Constant(options.CoverageThickness)));
    }

    public static WaterFilmSurface Evaluate(float surfaceHeight, Vector2 surfaceGradient, float terrainHeight,
        Vector2 terrainGradient, WaterFilmOptions? options = null)
    {
        options ??= new(); options.Validate();
        if (!float.IsFinite(surfaceHeight) || !float.IsFinite(terrainHeight)
            || MathF.Abs(surfaceHeight)>MaximumAbsoluteHeight || MathF.Abs(terrainHeight)>MaximumAbsoluteHeight
            || !ValidGradient(surfaceGradient) || !ValidGradient(terrainGradient))
            throw new RenderContractException("WATER_FILM_INPUT");
        double thickness=Math.Max((double)surfaceHeight-terrainHeight,0),u=Math.Clamp(thickness/options.TransitionThickness,0,1);
        double weight=u*u*(3-2*u),dw=thickness>0 && thickness<options.TransitionThickness ? 6*u*(1-u)/options.TransitionThickness : 0;
        return new((float)(terrainHeight-options.DrySeparation+weight*(thickness+options.DrySeparation)),
            terrainGradient+(float)(weight+dw*(thickness+options.DrySeparation))*(surfaceGradient-terrainGradient));
    }
    public static float EvaluateCoverage(float geometricHeight,float terrainHeight,WaterFilmOptions? options=null)
    {
        options ??=new(); options.Validate();
        if(!float.IsFinite(geometricHeight)||!float.IsFinite(terrainHeight)||MathF.Abs(geometricHeight)>MaximumAbsoluteHeight||MathF.Abs(terrainHeight)>MaximumAbsoluteHeight)
            throw new RenderContractException("WATER_FILM_INPUT");
        double u=Math.Clamp(((double)geometricHeight-terrainHeight)/options.CoverageThickness,0,1);
        return (float)(u*u*(3-2*u));
    }
    private static void Native(ShaderGraphBuilder g,string name,ShaderValueType type,ShaderNativeParameter[] args,string expression)
        =>g.EnsureNative(new(name,type,ShaderSemantic.None,args,expression,[ShaderStage.Compute,ShaderStage.Fragment],["float32"])
        {Source=new("<WaterFilmAuthoring>",Symbol:name)});
    private static bool ValidGradient(Vector2 value)=>float.IsFinite(value.X)&&float.IsFinite(value.Y)
        &&MathF.Abs(value.X)<=MaximumAbsoluteGradient&&MathF.Abs(value.Y)<=MaximumAbsoluteGradient;
}
