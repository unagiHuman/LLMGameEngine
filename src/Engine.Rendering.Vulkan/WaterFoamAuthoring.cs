using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum WaterFoamBoundary { Clear, Repeat }

/// <summary>An explicitly anchored planar world domain. Rates and flow use seconds and Scene world units.
/// Changing these values or the source expression requires a complete candidate; only the absolute clock advances at runtime.</summary>
public sealed record WaterFoamOptions
{
    public const int MaximumResolution = 256;
    public int Resolution { get; init; } = 64;
    public Vector3 Origin { get; init; }
    public Vector3 AxisU { get; init; } = Vector3.UnitX;
    public Vector3 AxisV { get; init; } = Vector3.UnitZ;
    public Vector2 Size { get; init; } = new(8);
    public Vector2 Flow { get; init; }
    /// <summary>Component-wise metres/second envelope for an explicitly supplied per-texel flow callback.
    /// The fixed Flow path does not consume this value and retains its previous shader declaration.</summary>
    public float MaximumFlowSpeed { get; init; } = 1000;
    public float ProductionRate { get; init; } = 4;
    public float DecayRate { get; init; } = .5f;
    public float MaximumDeltaSeconds { get; init; } = .25f;
    /// <summary>Explicit first-frame integration. Zero starts empty and waits for the next distinct completed clock.</summary>
    public float InitialDeltaSeconds { get; init; }
    public WaterFoamBoundary Boundary { get; init; } = WaterFoamBoundary.Repeat;
    /// <summary>One retained field and two numerical History buffers, excluding declared source resources.</summary>
    public long LogicalBufferBytes => 3L * Resolution * Resolution * 16;
    public void Validate()
    {
        static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
        static bool Range(float v, float lo, float hi) => float.IsFinite(v) && v >= lo && v <= hi;
        if (Resolution is < 8 or > MaximumResolution || !Finite(Origin) || Origin.Length() > 1000000
            || !Finite(AxisU) || !Finite(AxisV) || MathF.Abs(AxisU.LengthSquared() - 1) > .0001f
            || MathF.Abs(AxisV.LengthSquared() - 1) > .0001f || MathF.Abs(Vector3.Dot(AxisU, AxisV)) > .0001f
            || !Range(Size.X, .001f, 100000) || !Range(Size.Y, .001f, 100000)
            || !Range(Flow.X, -1000, 1000) || !Range(Flow.Y, -1000, 1000)
            || !Range(MaximumFlowSpeed, 0, 1000)
            || !Range(ProductionRate, 0, 100) || !Range(DecayRate, 0, 100)
            || !Range(MaximumDeltaSeconds, .0001f, 1) || !Range(InitialDeltaSeconds, 0, MaximumDeltaSeconds)
            || !Enum.IsDefined(Boundary)) throw new RenderContractException("WATER_FOAM_OPTIONS");
    }
}

/// <summary>Build-time expressions for a bounded [0,1] injection source, using the field's own UV and anchored world point.
/// A screen-space shore signal cannot be treated as a world-grid signal without an explicit conversion.
/// Apply Saturate to the source expression to enforce [0,1], because out-of-range values can propagate through History and corrupt the entire image.</summary>
public delegate ShaderExpr<ShaderFloat> WaterFoamSource(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat2> fieldUv, ShaderExpr<ShaderFloat3> worldPosition);

/// <summary>Same-frame, same-owner numerical Float2 velocity at the current field texel, in metres/second
/// along the explicitly declared WaterFoamOptions.AxisU/AxisV plane. World XZ flow needs an explicit basis conversion
/// when that plane differs. Each component must be finite and within Options.MaximumFlowSpeed.</summary>
public delegate ShaderExpr<ShaderFloat2> WaterFoamFlowSource(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat2> fieldUv, ShaderExpr<ShaderFloat3> worldPosition);

/// <summary>A camera-independent numerical field. RGBA=(coverage, absolute completed clock, reserved zero, valid).
/// GPU cache contents are not persisted; owned plans restart cold. Repeating the same clock copies coverage exactly.</summary>
public sealed class WaterFoamComposition
{
    public WaterFoamOptions Options { get; }
    public RenderStorageBuffer Field { get; }
    /// <summary>Optional current instantaneous velocity, RG=(AxisU,AxisV metres/second), B=0, A=1.
    /// This same-pass output is not History; repeated clocks hold coverage but still publish the current supplied flow.</summary>
    public RenderStorageBuffer? FlowField { get; }
    public RenderHistory History { get; }
    public string PassId { get; }
    public RenderShaderDefinition Shader { get; }
    public RenderShaderParameter<ShaderFloat> Time { get; }
    public bool ContainsWetness { get; }
    internal WaterFoamComposition(WaterFoamOptions options, RenderStorageBuffer field, RenderHistory history,
        string passId, RenderShaderDefinition shader, RenderShaderParameter<ShaderFloat> time, bool containsWetness=false,
        RenderStorageBuffer? flowField=null)
    { Options = options; Field = field; History = history; PassId = passId; Shader = shader; Time = time; ContainsWetness=containsWetness; FlowField=flowField; }
    public RenderShaderDefinition WithTime(float seconds)
    { WaterFoamAuthoring.ValidateTime(seconds); return Shader.WithParameter(Time, seconds); }
    /// <summary>Sample the resolved world field at a current surface point; no Camera or rigid/deformed Motion is consulted.</summary>
    public ShaderExpr<ShaderFloat> Sample(RenderShaderBuilder shader, ShaderExpr<ShaderFloat3> worldPosition,
        string bindingName = "waterAccumulatedFoam")
        => WaterFoamAuthoring.Sample(shader, this, worldPosition, bindingName);
    /// <summary>Sample the same completed pass's current instantaneous flow in the declared AxisU/AxisV basis.
    /// Clear domains return zero outside; repeat domains wrap. A WorldPosition from the receiving shader is required.</summary>
    public ShaderExpr<ShaderFloat2> SampleFlow(RenderShaderBuilder shader, ShaderExpr<ShaderFloat3> worldPosition,
        string bindingName = "waterFoamFlow")
        => WaterFoamAuthoring.SampleFlow(shader, this, worldPosition, bindingName);
}

/// <summary>One public Compute Pass, one retained field and one numerical History.
/// Backward semi-Lagrangian advection, exponential decay and source production use the difference of explicit completed clocks.
/// Rewinds and gaps beyond MaximumDeltaSeconds start empty; they do not integrate an unbounded missing interval.</summary>
public static partial class WaterFoamAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<WaterFoamAuthoring>");
    private static string Finite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    private static ShaderNativeParameter F(string n) => new(n, ShaderValueType.Float);
    private static ShaderNativeParameter V(string n) => new(n, ShaderValueType.Float4);
    private static string RecordValid(string v) => Finite(v) + "&&" + v + ".x>=0.0&&" + v + ".x<=1.0&&abs(" + v + ".y)<=86400.0&&"
        + v + ".z==0.0&&(" + v + ".w==0.0||" + v + ".w==1.0)";
    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType result,
        ShaderNativeParameter[] parameters, string expression, ShaderSemantic semantic = ShaderSemantic.None)
        => g.EnsureNative(new(name, result, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });
    internal static void ValidateTime(float seconds)
    { if (!float.IsFinite(seconds) || MathF.Abs(seconds) > OceanWaveAuthoring.MaximumTimeSeconds) throw new RenderContractException("WATER_FOAM_TIME"); }

    public static WaterFoamComposition Build(RenderAuthoringComposer composer, string id, WaterFoamSource source,
        WaterFoamOptions? options = null, float initialTime = 0)
        =>BuildCore(composer,id,source,options,initialTime);
    /// <summary>Explicit per-texel flow replaces the fixed Flow velocity while retaining the same completed-clock and History rules.</summary>
    public static WaterFoamComposition Build(RenderAuthoringComposer composer, string id, WaterFoamSource source,
        WaterFoamOptions? options, float initialTime, WaterFoamFlowSource flowSource)
    {
        ArgumentNullException.ThrowIfNull(flowSource);
        return BuildCore(composer,id,source,options,initialTime,flowSource:flowSource);
    }
    private static WaterFoamComposition BuildCore(RenderAuthoringComposer composer,string id,WaterFoamSource source,
        WaterFoamOptions? options,float initialTime,WaterFoamSource? wetSource=null,float wettingRate=0,float dryingRate=0,
        WaterFoamFlowSource? flowSource=null,bool exportFlowField=false)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source);
        options ??= new(); options.Validate(); ValidateTime(initialTime); RenderCompositionDeclaration.Id(id);
        if (id.Length > 32) throw new RenderContractException("WATER_FOAM_ID");
        if(exportFlowField&&flowSource is null)throw new RenderContractException("WATER_COAST_FLOW_SOURCE_REQUIRED");
        var extent = new RenderBufferExtent(options.Resolution, options.Resolution);
        var history = composer.Resources.NumericHistory(id + "-history", extent);
        var field = composer.Resources.StorageBuffer(id + "-field", extent);
        var flowField=exportFlowField?composer.Resources.StorageBuffer(id+"-flow",extent):null;
        var shader = composer.CreateShaderBuilder(RenderShaderKind.Compute, id + "-field"); var g = shader.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        var time = shader.HistoryClockUniform("waterFoamTime", initialTime);
        var world = PlaneWorld(g, uv, options);
        var injection = source(shader, uv, world);
        var wetting=wetSource is null?default:wetSource(shader,uv,world);
        var flow=flowSource is null?default:flowSource(shader,uv,world);
        string Valid(string v)=>wetSource is null?RecordValid(v):CoastRecordValid(v);
        var old = shader.NumericHistory("waterFoamPrevious", history, TextureFilter.Nearest);
        var current = g.Sample(old, uv, g.Constant(0f));
        Native(g, "waterFoamDelta", ShaderValueType.Float, [V("v"), F("time"), F("maximum"), F("initial")],
            "(" + Valid("v") + "&&" + Finite("time") + "&&abs(time)<=86400.0?"
            + "(v.w==0.0?initial:(time>=v.y&&time-v.y<=maximum?time-v.y:0.0)):" + Invalid + ")");
        var delta = g.Call<ShaderFloat>("waterFoamDelta", Source, ShaderValue.From(current), ShaderValue.From(time.Expression),
            ShaderValue.From(g.Constant(options.MaximumDeltaSeconds)), ShaderValue.From(g.Constant(options.InitialDeltaSeconds)));
        ShaderExpr<ShaderFloat2> donorUv;
        if(flowSource is null)
        {
            Native(g, "waterFoamDonorUv", ShaderValueType.Float2,
                [new("uv", ShaderValueType.Float2), new("flow", ShaderValueType.Float2), new("size", ShaderValueType.Float2), F("dt")], "uv-flow*dt/size");
            donorUv = g.Call<ShaderFloat2>("waterFoamDonorUv", Source, ShaderValue.From(uv), ShaderValue.From(g.Constant(options.Flow)),
                ShaderValue.From(g.Constant(options.Size)), ShaderValue.From(delta));
        }
        else
        {
            donorUv=PerTexelDonorUv(shader,uv,flow,delta,options);
        }
        var advected = shader.NumericHistory("waterFoamAdvected", history, TextureFilter.Linear,
            options.Boundary == WaterFoamBoundary.Repeat ? TextureAddress.Repeat : TextureAddress.Clamp);
        var donor = g.Sample(advected, donorUv, g.Constant(0f));
        Native(g, "waterFoamAdvance", ShaderValueType.Float4,
            [V("current"), V("donor"), new("uv", ShaderValueType.Float2), F("time"), F("dt"), F("source"), F("production"), F("decay"), F("maximum"), F("repeat")],
            "(" + Valid("current") + "&&" + Valid("donor") + "&&" + Finite("uv") + "&&" + Finite("time") + "&&abs(time)<=86400.0&&"
            + Finite("dt") + "&&dt>=0.0&&dt<=maximum&&" + Finite("source") + "&&source>=0.0&&source<=1.0?float4("
            + "(current.w==1.0&&time==current.y?current.x:"
            + "(current.w==1.0&&(time<current.y||time-current.y>maximum)?0.0:"
            + "1.0-(1.0-((repeat==1.0||all(uv>=0.0)&&all(uv<1.0))&&donor.w==1.0?donor.x:0.0)*exp(-decay*dt))*exp(-source*production*dt))),time,0.0,1.0):float4(" + Invalid + "))");
        var result = g.Call<ShaderFloat4>("waterFoamAdvance", Source, ShaderValue.From(current), ShaderValue.From(donor), ShaderValue.From(donorUv),
            ShaderValue.From(time.Expression), ShaderValue.From(delta), ShaderValue.From(injection), ShaderValue.From(g.Constant(options.ProductionRate)),
            ShaderValue.From(g.Constant(options.DecayRate)), ShaderValue.From(g.Constant(options.MaximumDeltaSeconds)),
            ShaderValue.From(g.Constant(options.Boundary == WaterFoamBoundary.Repeat ? 1f : 0f)));
        if(wetSource is not null)
        {
            Native(g,"waterCoastAdvance",ShaderValueType.Float4,[V("current"),V("foam"),F("wet"),F("time"),F("dt"),F("maximum"),F("wetting"),F("drying")],
                "("+CoastRecordValid("current")+"&&"+RecordValid("foam")+"&&"+Finite("wet")+"&&wet>=0.0&&wet<=1.0?float4(foam.xy,"
                +"(current.w==1.0&&time==current.y?current.z:(current.w==1.0&&(time<current.y||time-current.y>maximum)?0.0:"
                +"1.0-(1.0-current.z*exp(-drying*dt))*exp(-wet*wetting*dt))),1.0):float4("+Invalid+"))");
            result=g.Call<ShaderFloat4>("waterCoastAdvance",Source,ShaderValue.From(current),ShaderValue.From(result),ShaderValue.From(wetting),
                ShaderValue.From(time.Expression),ShaderValue.From(delta),ShaderValue.From(g.Constant(options.MaximumDeltaSeconds)),ShaderValue.From(g.Constant(wettingRate)),ShaderValue.From(g.Constant(dryingRate)));
        }
        string entry=wetSource is null?"waterFoamFieldMain":"waterCoastFieldMain";
        var definition=flowField is null?shader.Build(entry,result):shader.BuildComputePair(entry,
            new("coast",result),new("flow",PackFlow(shader,flow,options.MaximumFlowSpeed)));
        if(flowField is null)composer.Compute(id+"-field",field,definition);
        else composer.ComputePair(id+"-field",definition,new("coast",field),new("flow",flowField));
        composer.Resources.StoreHistory(history, field);
        return new(options, field, history, "user-" + id + "-field", definition, time,wetSource is not null,flowField);
    }

    internal static ShaderExpr<ShaderFloat4> PackFlow(RenderShaderBuilder shader,ShaderExpr<ShaderFloat2> flow,float maximumFlowSpeed)
    {
        ArgumentNullException.ThrowIfNull(shader);
        if(shader.Kind!=RenderShaderKind.Compute)throw new RenderContractException("WATER_FOAM_SHADER_KIND");
        if(!float.IsFinite(maximumFlowSpeed)||maximumFlowSpeed is <0 or >1000)throw new RenderContractException("WATER_FOAM_FLOW_ENVELOPE");
        var g=shader.Graph;
        Native(g,"waterCoastFlowRecord",ShaderValueType.Float4,[new("flow",ShaderValueType.Float2),F("maximumFlow")],
            "("+Finite("flow")+"&&all(abs(flow)<=maximumFlow)?float4(flow,0.0,1.0):float4("+Invalid+"))");
        return g.Call<ShaderFloat4>("waterCoastFlowRecord",Source,ShaderValue.From(flow),ShaderValue.From(g.Constant(maximumFlowSpeed)));
    }

    internal static ShaderExpr<ShaderFloat2> PerTexelDonorUv(RenderShaderBuilder shader,ShaderExpr<ShaderFloat2> uv,
        ShaderExpr<ShaderFloat2> flow,ShaderExpr<ShaderFloat> delta,WaterFoamOptions options)
    {
        ArgumentNullException.ThrowIfNull(shader);ArgumentNullException.ThrowIfNull(options);options.Validate();
        if(shader.Kind!=RenderShaderKind.Compute)throw new RenderContractException("WATER_FOAM_SHADER_KIND");
        var g=shader.Graph;
        Native(g,"waterFoamDonorUv",ShaderValueType.Float2,
            [new("uv",ShaderValueType.Float2),new("flow",ShaderValueType.Float2),new("size",ShaderValueType.Float2),F("dt"),F("maximumFlow")],
            "("+Finite("flow")+"&&all(abs(flow)<=maximumFlow)?uv-flow*dt/size:float2("+Invalid+"))");
        return g.Call<ShaderFloat2>("waterFoamDonorUv",Source,ShaderValue.From(uv),ShaderValue.From(flow),
            ShaderValue.From(g.Constant(options.Size)),ShaderValue.From(delta),ShaderValue.From(g.Constant(options.MaximumFlowSpeed)));
    }

    /// <summary>Use the completed FFT height/slope producer as a world-grid crest source. RGBA must be height real/imaginary, slope X/Z.</summary>
    public static ShaderExpr<ShaderFloat> SlopeSource(RenderShaderBuilder shader, RenderStorageBuffer spatial,
        ShaderExpr<ShaderFloat2> uv, float threshold = .08f, float width = .08f, string bindingName = "waterFoamSlope")
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(spatial);
        if (!float.IsFinite(threshold) || threshold is < 0 or > 100 || !float.IsFinite(width) || width is < .0001f or > 100)
            throw new RenderContractException("WATER_FOAM_SLOPE");
        if (spatial.Format != RenderBufferFormat.Rgba32Float) throw new RenderContractException("WATER_FOAM_SOURCE_FORMAT");
        if (spatial.Extent.Width < 1 || spatial.Extent.Height < 1) throw new RenderContractException("WATER_FOAM_SOURCE_EXTENT");
        var g = shader.Graph;
        Native(g, "waterFoamSlopeCoverage", ShaderValueType.Float, [V("v"), F("threshold"), F("width")],
            "(" + Finite("v") + "?saturate((length(v.zw)-threshold)/width):" + Invalid + ")");
        // FFT values describe lattice positions x/N, whereas generic buffer sampling addresses texel centres (x+.5)/N.
        var sampleUv = g.Add(uv, g.Constant(new Vector2(.5f / spatial.Extent.Width, .5f / spatial.Extent.Height)));
        return g.Call<ShaderFloat>("waterFoamSlopeCoverage", Source,
            ShaderValue.From(g.Sample(shader.Buffer(bindingName, spatial, TextureFilter.Linear, TextureAddress.Repeat), sampleUv, g.Constant(0f))),
            ShaderValue.From(g.Constant(threshold)), ShaderValue.From(g.Constant(width)));
    }

    /// <summary>Compression on the undeformed periodic FFT parameter grid. Metrics are
    /// RGBA=(det(J), Jxx, Jzz, Jxz*Jzx), including the producer's Choppiness scale.
    /// Coverage is saturate((threshold-det(J))/width); negative determinants are allowed and indicate a fold.
    /// The caller must supply parameter UV. Displaced world X/Z cannot be passed as the same UV without an explicit inverse.</summary>
    public static ShaderExpr<ShaderFloat> JacobianSource(RenderShaderBuilder shader, RenderStorageBuffer metrics,
        ShaderExpr<ShaderFloat2> parameterUv, float threshold = .9f, float width = .15f, string bindingName = "waterFoamJacobian")
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(metrics);
        if (!float.IsFinite(threshold) || threshold is < 0 or > 10 || !float.IsFinite(width) || width is < .0001f or > 10)
            throw new RenderContractException("WATER_FOAM_JACOBIAN");
        if (metrics.Format != RenderBufferFormat.Rgba32Float) throw new RenderContractException("WATER_FOAM_SOURCE_FORMAT");
        if (metrics.Extent.Width < 1 || metrics.Extent.Height < 1) throw new RenderContractException("WATER_FOAM_SOURCE_EXTENT");
        var g = shader.Graph;
        Native(g, "waterFoamJacobianCoverage", ShaderValueType.Float, [V("v"), F("threshold"), F("width")],
            "(" + Finite("v") + "?saturate((threshold-v.x)/width):" + Invalid + ")");
        // Metrics use the same periodic x/N knots as FFT displacement, rather than generic texel centres.
        var sampleUv = g.Add(parameterUv, g.Constant(new Vector2(.5f / metrics.Extent.Width, .5f / metrics.Extent.Height)));
        return g.Call<ShaderFloat>("waterFoamJacobianCoverage", Source,
            ShaderValue.From(g.Sample(shader.Buffer(bindingName, metrics, TextureFilter.Linear, TextureAddress.Repeat), sampleUv, g.Constant(0f))),
            ShaderValue.From(g.Constant(threshold)), ShaderValue.From(g.Constant(width)));
    }

    /// <summary>Convert a current Eulerian world X/Z point to the periodic FFT parameter grid before reading compression.
    /// The complete recipe must prove global contraction and convergence within the declared texel tolerance for every clock.
    /// Folds and insufficient bounded iteration budgets are rejected at authoring; nonfinite data or excessive GPU residuals
    /// remain invalid output rather than silently creating source holes. This is not a Lagrangian foam simulation.</summary>
    public static ShaderExpr<ShaderFloat> WorldJacobianSource(RenderShaderBuilder shader, OceanFftComposition ocean,
        ShaderExpr<ShaderFloat3> worldPosition, float threshold = .9f, float width = .15f,
        int inverseIterations = 12, float maximumResidualTexels = .05f, string bindingName = "waterFoamWorldJacobian")
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(ocean);
        if (ocean.SpatialLayout != OceanFftSpatialLayout.HeightAndHorizontalDisplacement || ocean.ChoppyMetrics is null)
            throw new RenderContractException("WATER_FOAM_WORLD_JACOBIAN_LAYOUT");
        if (!float.IsFinite(threshold) || threshold is < 0 or > 10 || !float.IsFinite(width) || width is < .0001f or > 10
            || inverseIterations is < 1 or > 16 || !float.IsFinite(maximumResidualTexels) || maximumResidualTexels is < .001f or > .25f)
            throw new RenderContractException("WATER_FOAM_WORLD_JACOBIAN_OPTIONS");
        var recipe = ocean.Recipe; var settings = recipe.Settings;
        double contraction = recipe.HorizontalDisplacementLipschitzBound;
        double residualBound = contraction is >= 0 and < 1
            ? (1 + contraction) * settings.Choppiness * recipe.HeightBound * Math.Sqrt(2) * Math.Pow(contraction, inverseIterations) / (1 - contraction)
            : double.PositiveInfinity;
        double worldTolerance = maximumResidualTexels * Math.Min(settings.Size.X, settings.Size.Y) / settings.Resolution;
        // Reserve half the tolerance for the measured float FFT and buffer interpolation residual.
        if (!double.IsFinite(residualBound) || residualBound > worldTolerance * .5)
            throw new RenderContractException("WATER_FOAM_WORLD_JACOBIAN_CONVERGENCE");
        var g = shader.Graph;
        Native(g, "waterFoamWorldParameterUv", ShaderValueType.Float2,
            [new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("origin", ShaderValueType.Float3), new("size", ShaderValueType.Float2)],
            "(world.xz-origin.xz)/size+0.5");
        var worldUv = g.Call<ShaderFloat2>("waterFoamWorldParameterUv", Source, ShaderValue.From(worldPosition),
            ShaderValue.From(g.Constant(settings.Origin)), ShaderValue.From(g.Constant(settings.Size)));
        var spatial = shader.Buffer(bindingName + "Spatial", ocean.SpatialBuffer, TextureFilter.Linear, TextureAddress.Repeat);
        var centre = g.Constant(new Vector2(.5f / settings.Resolution));
        var inverseSize = g.Constant(new Vector2(1 / settings.Size.X, 1 / settings.Size.Y));
        var lambda = g.Constant(settings.Choppiness);
        Native(g, "waterFoamWorldInverseStep", ShaderValueType.Float2,
            [new("worldUv", ShaderValueType.Float2), V("v"), new("inverseSize", ShaderValueType.Float2), F("lambda")],
            "(" + Finite("worldUv") + "&&" + Finite("v") + "?worldUv-lambda*v.yz*inverseSize:float2(" + Invalid + "))");
        var parameterUv = worldUv;
        for (int step = 0; step < inverseIterations; step++)
        {
            var value = g.Sample(spatial, g.Add(parameterUv, centre), g.Constant(0f));
            parameterUv = g.Call<ShaderFloat2>("waterFoamWorldInverseStep", Source, ShaderValue.From(worldUv),
                ShaderValue.From(value), ShaderValue.From(inverseSize), ShaderValue.From(lambda));
        }
        var resolvedSpatial = g.Sample(spatial, g.Add(parameterUv, centre), g.Constant(0f));
        var metrics = g.Sample(shader.Buffer(bindingName + "Metrics", ocean.ChoppyMetrics, TextureFilter.Linear, TextureAddress.Repeat),
            g.Add(parameterUv, centre), g.Constant(0f));
        Native(g, "waterFoamWorldInverseCheckedMetrics", ShaderValueType.Float4,
            [V("metrics"), V("spatial"), new("parameterUv", ShaderValueType.Float2), new("worldUv", ShaderValueType.Float2),
             new("inverseSize", ShaderValueType.Float2), F("lambda"), F("resolution"), F("tolerance")],
            "(" + Finite("metrics") + "&&" + Finite("spatial") + "&&" + Finite("parameterUv") + "&&" + Finite("worldUv")
            + "&&metrics.x>0.0&&all(abs((parameterUv+lambda*spatial.yz*inverseSize-worldUv)"
            + "-round(parameterUv+lambda*spatial.yz*inverseSize-worldUv))*resolution<=tolerance)?metrics:float4(" + Invalid + "))");
        var checkedMetrics = g.Call<ShaderFloat4>("waterFoamWorldInverseCheckedMetrics", Source, ShaderValue.From(metrics),
            ShaderValue.From(resolvedSpatial), ShaderValue.From(parameterUv), ShaderValue.From(worldUv), ShaderValue.From(inverseSize),
            ShaderValue.From(lambda), ShaderValue.From(g.Constant((float)settings.Resolution)), ShaderValue.From(g.Constant(maximumResidualTexels)));
        Native(g, "waterFoamJacobianCoverage", ShaderValueType.Float, [V("v"), F("threshold"), F("width")],
            "(" + Finite("v") + "?saturate((threshold-v.x)/width):" + Invalid + ")");
        return g.Call<ShaderFloat>("waterFoamJacobianCoverage", Source, ShaderValue.From(checkedMetrics),
            ShaderValue.From(g.Constant(threshold)), ShaderValue.From(g.Constant(width)));
    }

    internal static ShaderExpr<ShaderFloat> Sample(RenderShaderBuilder shader, WaterFoamComposition foam,
        ShaderExpr<ShaderFloat3> worldPosition, string bindingName)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(foam);
        var g = shader.Graph; var uv = PlaneUv(g, worldPosition, foam.Options);
        var value = g.Sample(shader.Buffer(bindingName, foam.Field, TextureFilter.Linear,
            foam.Options.Boundary == WaterFoamBoundary.Repeat ? TextureAddress.Repeat : TextureAddress.Clamp), uv, g.Constant(0f));
        string readName=foam.ContainsWetness?"waterCoastFoamRead":"waterFoamRead";
        Native(g, readName, ShaderValueType.Float, [V("v"), new("uv", ShaderValueType.Float2), F("repeat")],
            "(" + (foam.ContainsWetness?CoastRecordValid("v"):RecordValid("v")) + "&&" + Finite("uv") + "?((repeat==1.0||all(uv>=0.0)&&all(uv<1.0))&&v.w==1.0?v.x:0.0):" + Invalid + ")");
        return g.Call<ShaderFloat>(readName, Source, ShaderValue.From(value), ShaderValue.From(uv),
            ShaderValue.From(g.Constant(foam.Options.Boundary == WaterFoamBoundary.Repeat ? 1f : 0f)));
    }
    private static ShaderExpr<ShaderFloat3> PlaneWorld(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> uv, WaterFoamOptions options)
    {
        Native(g, "waterFoamWorld", ShaderValueType.Float3,
            [new("uv", ShaderValueType.Float2), new("origin", ShaderValueType.Float3), new("u", ShaderValueType.Float3), new("v", ShaderValueType.Float3), new("size", ShaderValueType.Float2)],
            "origin+u*(uv.x*size.x)+v*(uv.y*size.y)", ShaderSemantic.WorldPosition);
        return g.Call<ShaderFloat3>("waterFoamWorld", Source, ShaderValue.From(uv), ShaderValue.From(g.Constant(options.Origin)),
            ShaderValue.From(g.Constant(options.AxisU)), ShaderValue.From(g.Constant(options.AxisV)), ShaderValue.From(g.Constant(options.Size)));
    }
    private static ShaderExpr<ShaderFloat2> PlaneUv(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> world, WaterFoamOptions options)
    {
        Native(g, "waterFoamWorldUv", ShaderValueType.Float2,
            [new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("origin", ShaderValueType.Float3), new("u", ShaderValueType.Float3), new("v", ShaderValueType.Float3), new("size", ShaderValueType.Float2)],
            "float2(dot(world-origin,u),dot(world-origin,v))/size");
        return g.Call<ShaderFloat2>("waterFoamWorldUv", Source, ShaderValue.From(world), ShaderValue.From(g.Constant(options.Origin)),
            ShaderValue.From(g.Constant(options.AxisU)), ShaderValue.From(g.Constant(options.AxisV)), ShaderValue.From(g.Constant(options.Size)));
    }

    /// <summary>Independent double scalar integration for diagnostics. Flow sampling is supplied separately by the caller.</summary>
    public static float EvaluateCoverage(float previous, float source, float deltaSeconds, WaterFoamOptions options)
    {
        ArgumentNullException.ThrowIfNull(options); options.Validate();
        if (!float.IsFinite(previous) || previous is < 0 or > 1 || !float.IsFinite(source) || source is < 0 or > 1
            || !float.IsFinite(deltaSeconds) || deltaSeconds < 0 || deltaSeconds > options.MaximumDeltaSeconds)
            throw new RenderContractException("WATER_FOAM_REFERENCE_INPUT");
        double retained = previous * Math.Exp(-options.DecayRate * (double)deltaSeconds);
        return (float)(1 - (1 - retained) * Math.Exp(-source * options.ProductionRate * (double)deltaSeconds));
    }
}
