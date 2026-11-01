using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

[Flags]
public enum UnderwaterFeature
{
    PlanarExit = 1, RgbExtinction = 2, HomogeneousScattering = 4,
    DeformedExit = 8, SurfaceTotalInternalReflection = 16, MultipleWaterLayers = 32, PhysicalCaustics = 64
}

/// <summary>Bounded homogeneous water below an explicit mean plane, in Scene world units.
/// Extinction is nonnegative inverse-distance RGB. ScatteringColour is the nonnegative limiting linear HDR source;
/// it does not imply directional/multiple-scattering illumination or caustics. Transport begins at the near plane.</summary>
public sealed record UnderwaterOptions
{
    public Vector3 PlanePoint { get; init; }
    public Vector3 PlaneNormal { get; init; } = Vector3.UnitY;
    public Vector3 ExtinctionPerWorldUnit { get; init; } = new(.35f, .08f, .035f);
    public Vector3 ScatteringColour { get; init; } = new(.01f, .12f, .18f);
    public float MaximumDistanceWorldUnits { get; init; } = 30;
    /// <summary>Required capabilities are checked; unsupported surface physics is never silently dropped.</summary>
    public UnderwaterFeature RequiredFeatures { get; init; } = UnderwaterAuthoring.SupportedFeatures;
    public void Validate()
    {
        UnderwaterAuthoring.RequireFeatures(RequiredFeatures);
        static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
        if (!Finite(PlanePoint) || PlanePoint.Length() > 1000000 || !Finite(PlaneNormal)
            || MathF.Abs(PlaneNormal.LengthSquared() - 1) > .0001f)
            throw new RenderContractException("UNDERWATER_PLANE");
        if (!Finite(ExtinctionPerWorldUnit) || ExtinctionPerWorldUnit.X < 0 || ExtinctionPerWorldUnit.Y < 0 || ExtinctionPerWorldUnit.Z < 0
            || ExtinctionPerWorldUnit.X > 1000 || ExtinctionPerWorldUnit.Y > 1000 || ExtinctionPerWorldUnit.Z > 1000
            || !Finite(ScatteringColour) || ScatteringColour.X < 0 || ScatteringColour.Y < 0 || ScatteringColour.Z < 0
            || ScatteringColour.X > 1000000 || ScatteringColour.Y > 1000000 || ScatteringColour.Z > 1000000
            || !float.IsFinite(MaximumDistanceWorldUnits) || MaximumDistanceWorldUnits is <= 0 or > VolumeFogShader.MaximumDistance)
            throw new RenderContractException("UNDERWATER_OPTICS");
    }
}

/// <summary>One ordinary Color Pass with no History or CPU pixel work. Current View/Depth clips the ray;
/// the mean plane clips its exit. Camera above/on the plane is identity. The author selects input/Depth together:
/// use an explicitly excluded-water same-view Layer when an opaque water mesh would otherwise block the background.</summary>
public sealed class UnderwaterComposition
{
    public RenderColor Output { get; }
    public RenderShaderDefinition Shader { get; }
    public string PassId { get; }
    public UnderwaterOptions Options { get; }
    private readonly RenderShaderParameter<ShaderFloat3> extinction, scattering;
    private readonly RenderShaderParameter<ShaderFloat> maximum;
    internal UnderwaterComposition(RenderColor output, RenderShaderDefinition shader, string passId, UnderwaterOptions options,
        RenderShaderParameter<ShaderFloat3> extinction, RenderShaderParameter<ShaderFloat3> scattering, RenderShaderParameter<ShaderFloat> maximum)
    { Output = output; Shader = shader; PassId = passId; Options = options; this.extinction = extinction; this.scattering = scattering; this.maximum = maximum; }
    /// <summary>Change only the same optical declaration through the normal Uniform candidate path.
    /// A changed plane/required feature set requires one complete composition.</summary>
    public RenderShaderDefinition WithOptics(Vector3 extinctionPerWorldUnit, Vector3 scatteringColour, float maximumDistanceWorldUnits,
        RenderShaderDefinition? current = null)
    {
        (Options with { ExtinctionPerWorldUnit = extinctionPerWorldUnit, ScatteringColour = scatteringColour,
            MaximumDistanceWorldUnits = maximumDistanceWorldUnits }).Validate();
        return (current ?? Shader).WithParameter(extinction, extinctionPerWorldUnit).WithParameter(scattering, scatteringColour).WithParameter(maximum, maximumDistanceWorldUnits);
    }
}

/// <summary>Public typed near-plane transport through one half-space. This provides bulk RGB absorption/scattering;
/// deformed exits, surface refraction/TIR, overlapping media and physical caustics require different public contracts.</summary>
public static class UnderwaterAuthoring
{
    public const UnderwaterFeature SupportedFeatures = UnderwaterFeature.PlanarExit | UnderwaterFeature.RgbExtinction | UnderwaterFeature.HomogeneousScattering;
    public static void RequireFeatures(UnderwaterFeature required)
    {
        if ((required & UnderwaterFeature.DeformedExit) != 0) throw new RenderContractException("UNDERWATER_DEFORMED_EXIT_UNSUPPORTED");
        if ((required & UnderwaterFeature.SurfaceTotalInternalReflection) != 0) throw new RenderContractException("UNDERWATER_TIR_UNSUPPORTED");
        if ((required & UnderwaterFeature.MultipleWaterLayers) != 0) throw new RenderContractException("UNDERWATER_MULTIPLE_LAYERS_UNSUPPORTED");
        if ((required & UnderwaterFeature.PhysicalCaustics) != 0) throw new RenderContractException("UNDERWATER_PHYSICAL_CAUSTICS_UNSUPPORTED");
        if ((required & ~SupportedFeatures) != 0) throw new RenderContractException("UNDERWATER_FEATURE_UNKNOWN");
    }
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<UnderwaterAuthoring>");
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => graph.RegisterNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });

    public static UnderwaterComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source, string id, UnderwaterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source); return Build(composer, source.Color, source.Depth, id, options);
    }
    public static UnderwaterComposition Build(RenderAuthoringComposer composer, RenderColor input, RenderDepth depth, string id, UnderwaterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(depth);
        RenderCompositionDeclaration.Id(id); if (id.Length > 32) throw new RenderContractException("UNDERWATER_ID");
        if (input.Owner != composer.Resources || depth.Owner != composer.Resources) throw new RenderContractException("COLOR_PLAN_OWNER");
        if (input.ColorSpace != ShaderSemantic.LinearColor) throw new RenderContractException("COLOR_PLAN_SPACE");
        options ??= new(); options.Validate();
        var shader = composer.CreateShaderBuilder(RenderShaderKind.Color, id); var graph = shader.Graph;
        var uv = graph.Input<ShaderFloat2>("uv"); var color = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var maximum = shader.Uniform("underwaterMaximumDistance", options.MaximumDistanceWorldUnits);
        var extinction = shader.Uniform("underwaterExtinction", options.ExtinctionPerWorldUnit);
        var scattering = shader.Uniform("underwaterScattering", options.ScatteringColour, ShaderSemantic.LinearColor);
        var ray = VolumeFogShader.Ray(graph, uv, graph.SampleDepth(shader.Depth("underwaterDepth", depth), uv), graph.Constant(0f), maximum.Expression);
        string height = "dot(origin-plane,normal)", eyeHeight = "dot(eye-plane,normal)", towards = "dot(direction,normal)";
        Native(graph, "underwaterLength", ShaderValueType.Float, ShaderSemantic.None,
            [new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
             new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("distance", ShaderValueType.Float),
             new("plane", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "(" + Finite("eye") + "&&" + Finite("origin") + "&&" + Finite("direction") + "&&abs(dot(direction,direction)-1.0)<=0.0001"
            + "&&" + Finite("distance") + "&&distance>=0.0&&distance<=1000000.0&&" + Finite("plane") + "&&" + Finite("normal")
            + "&&abs(dot(normal,normal)-1.0)<=0.0001&&" + Finite(height) + "&&" + Finite(eyeHeight) + "&&" + Finite(towards)
            + "?(" + eyeHeight + ">=0.0||" + height + ">=0.0?0.0:(" + towards + ">0.0?min(distance,max(0.0,-(" + height + ")/" + towards + ")):distance)):" + Invalid + ")");
        var distance = graph.Call<ShaderFloat>("underwaterLength", Source, ShaderValue.From(RenderViewShader.Eye(graph)), ShaderValue.From(ray.Origin),
            ShaderValue.From(ray.Direction), ShaderValue.From(ray.Distance), ShaderValue.From(graph.Constant(options.PlanePoint, ShaderSemantic.WorldPosition)),
            ShaderValue.From(graph.Constant(options.PlaneNormal, ShaderSemantic.WorldNormal)));
        string Tau(string component) => "min(extinction." + component + "*distance,80.0)";
        string Opacity(string tau) => "(" + tau + "<0.001?" + tau + "*(1.0+" + tau + "*(-0.5+" + tau + "*(0.16666666666666667-" + tau + "*0.041666666666666667))):1.0-exp(-" + tau + "))";
        Native(graph, "underwaterOpticalColour", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("distance", ShaderValueType.Float),
             new("extinction", ShaderValueType.Float3), new("scatter", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
            "(" + Finite("color") + "&&" + Finite("distance") + "&&distance>=0.0&&distance<=1000000.0&&" + Finite("extinction")
            + "&&all(extinction>=0.0)&&all(extinction<=1000.0)&&" + Finite("scatter") + "&&all(scatter>=0.0)&&all(scatter<=1000000.0)"
            + "?float4(color.rgb*exp(-min(extinction*distance,float3(80.0)))+scatter*float3(" + Opacity(Tau("x")) + "," + Opacity(Tau("y")) + "," + Opacity(Tau("z")) + "),color.a):float4(" + Invalid + "))");
        var output = graph.Call<ShaderFloat4>("underwaterOpticalColour", Source, ShaderValue.From(color), ShaderValue.From(distance),
            ShaderValue.From(extinction.Expression), ShaderValue.From(scattering.Expression));
        var definition = shader.Build("underwaterColour", output);
        return new(composer.Color(id, input, definition), definition, "user-" + id, options, extinction, scattering, maximum);
    }

    /// <summary>Independent CPU scalar transport for an explicit near-plane ray, used only for diagnostics.</summary>
    public static Vector4 Evaluate(Vector4 color, Vector3 eye, Vector3 rayOrigin, Vector3 rayDirection, float distance, UnderwaterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options); options.Validate();
        static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
        if (!float.IsFinite(color.X) || !float.IsFinite(color.Y) || !float.IsFinite(color.Z) || !float.IsFinite(color.W)
            || !Finite(eye) || !Finite(rayOrigin) || !Finite(rayDirection) || MathF.Abs(rayDirection.LengthSquared() - 1) > .0001f
            || !float.IsFinite(distance) || distance is < 0 or > VolumeFogShader.MaximumDistance)
            throw new RenderContractException("UNDERWATER_REFERENCE_INPUT");
        double h = Vector3.Dot(rayOrigin - options.PlanePoint, options.PlaneNormal), eh = Vector3.Dot(eye - options.PlanePoint, options.PlaneNormal);
        double toward = Vector3.Dot(rayDirection, options.PlaneNormal), length = Math.Min(distance, options.MaximumDistanceWorldUnits);
        if (!double.IsFinite(h) || !double.IsFinite(eh) || !double.IsFinite(toward)) throw new RenderContractException("UNDERWATER_REFERENCE_INPUT");
        if (eh >= 0 || h >= 0) length = 0; else if (toward > 0) length = Math.Min(length, Math.Max(0, -h / toward));
        float Channel(float inputValue, float extinction, float scattering)
        {
            double tau = Math.Min(80, extinction * length), transmission = Math.Exp(-tau);
            double opacity = tau < .001 ? tau * (1 + tau * (-.5 + tau * (1d / 6 - tau / 24))) : 1 - transmission;
            return (float)(inputValue * transmission + scattering * opacity);
        }
        return new(Channel(color.X, options.ExtinctionPerWorldUnit.X, options.ScatteringColour.X),
            Channel(color.Y, options.ExtinctionPerWorldUnit.Y, options.ScatteringColour.Y),
            Channel(color.Z, options.ExtinctionPerWorldUnit.Z, options.ScatteringColour.Z), color.W);
    }
}
