using System.Numerics;
using System.Runtime.CompilerServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Bounded mass-weighted foam age and material coordinates over the existing explicitly anchored Coast plane.
/// Coordinates are metres relative to Foam.Origin, in AxisU/AxisV, not the current clock multiplied by velocity.</summary>
public sealed record WaterCoastMaterialOptions
{
    /// <summary>Initial material transport supports Clear domains. Periodic seam reconstruction is a separate extension.</summary>
    public WaterCoastOptions Coast { get; init; } = new() { Foam = new() { Boundary = WaterFoamBoundary.Clear } };
    public float MaximumAgeSeconds { get; init; } = 64;
    public float MaximumMaterialCoordinateMagnitude { get; init; } = 2048;
    /// <summary>Explicit expiry: completed coverage at or below this threshold and its moments become zero.
    /// Zero keeps every positive represented mass. Repeated completed clocks still copy all state bits unchanged.</summary>
    public float MinimumLiveCoverage { get; init; } = 1e-6f;
    /// <summary>One 2R-by-R field, two History buffers, and optionally one same-extent flow output. Source resources excluded.</summary>
    public long LogicalBufferBytes => checked(2 * Coast.LogicalBufferBytes);
    public void Validate()
    {
        if (Coast is null) throw new RenderContractException("WATER_COAST_MATERIAL_OPTIONS");
        Coast.Validate();
        if (Coast.Foam.Boundary != WaterFoamBoundary.Clear)
            throw new RenderContractException("WATER_COAST_MATERIAL_BOUNDARY");
        static bool Range(float value, float lo, float hi) => float.IsFinite(value) && value >= lo && value <= hi;
        if (!Range(MaximumAgeSeconds, .0001f, 86400) || !Range(MaximumMaterialCoordinateMagnitude, .001f, 1000000)
            || MaximumMaterialCoordinateMagnitude < MathF.Max(Coast.Foam.Size.X, Coast.Foam.Size.Y)
            || !Range(MinimumLiveCoverage, 0, 1))
            throw new RenderContractException("WATER_COAST_MATERIAL_OPTIONS");
    }
}

/// <summary>Mass-averaged age in seconds and transported material coordinates in plane metres.
/// Empty/expired foam returns zero age/coordinates. This is not individual-particle identity, strain or physical velocity.</summary>
public sealed record ShaderWaterFoamMaterialSample(ShaderExpr<ShaderFloat> Coverage, ShaderExpr<ShaderFloat> Age,
    ShaderExpr<ShaderFloat2> MaterialCoordinate);

/// <summary>Left tile is the original Coast RGBA=(coverage,completed clock,wetness,valid).
/// Right tile is premultiplied (coverage*age,coverage*material U,coverage*material V,0).
/// Both share one completed History, one Compute, and the same event clock/donor reconstruction.</summary>
public sealed class WaterCoastMaterialComposition
{
    public WaterCoastMaterialOptions Options { get; }
    public RenderStorageBuffer Field { get; }
    public RenderStorageBuffer? FlowField { get; }
    public RenderHistory History { get; }
    public string PassId { get; }
    public RenderShaderDefinition Shader { get; }
    public RenderShaderParameter<ShaderFloat> Time { get; }
    internal WaterCoastMaterialComposition(WaterCoastMaterialOptions options, RenderStorageBuffer field,
        RenderStorageBuffer? flow, RenderHistory history, string passId, RenderShaderDefinition shader, RenderShaderParameter<ShaderFloat> time)
    { Options = options; Field = field; FlowField = flow; History = history; PassId = passId; Shader = shader; Time = time; }
    public RenderShaderDefinition WithTime(float seconds)
    { WaterFoamAuthoring.ValidateTime(seconds); return Shader.WithParameter(Time, seconds); }
    public ShaderExpr<ShaderFloat> Sample(RenderShaderBuilder shader, ShaderExpr<ShaderFloat3> worldPosition,
        string bindingName = "waterCoastMaterial")
        => WaterFoamAuthoring.SampleMaterialCoverage(shader, this, worldPosition, bindingName);
    /// <summary>Ground wetness is zero outside the declared Clear plane rectangle.</summary>
    public ShaderExpr<ShaderFloat> SampleWetness(RenderShaderBuilder shader, ShaderExpr<ShaderFloat3> worldPosition,
        string bindingName = "waterCoastMaterial")
        => WaterFoamAuthoring.SampleMaterialWetness(shader, this, worldPosition, bindingName);
    public ShaderExpr<ShaderFloat2> SampleFlow(RenderShaderBuilder shader, ShaderExpr<ShaderFloat3> worldPosition,
        string bindingName = "waterCoastMaterialFlow")
        => WaterFoamAuthoring.SampleMaterialFlow(shader, this, worldPosition, bindingName);
    public ShaderWaterFoamMaterialSample SampleMaterial(RenderShaderBuilder shader, ShaderExpr<ShaderFloat3> worldPosition,
        string bindingName = "waterCoastMaterial")
        => WaterFoamAuthoring.SampleMaterialState(shader, this, worldPosition, bindingName);
    /// <summary>Read the same four taps' mass quotient and its apparent plane deformation.
    /// Finite unsupported footprints use identity with confidence zero; corrupt state is rejected.</summary>
    public ShaderWaterFoamMaterialDeformationSample SampleDeformation(RenderShaderBuilder shader, ShaderExpr<ShaderFloat3> worldPosition,
        WaterCoastMaterialDeformationOptions? options = null, string bindingName = "waterCoastMaterial")
        => WaterFoamAuthoring.SampleMaterialDeformation(shader, Field, worldPosition, Options, options, bindingName);
    /// <summary>Validated Coast RGBA. Clock remains the clamped edge's completed clock outside the Clear domain;
    /// coverage and ground wetness are zero there.</summary>
    public ShaderExpr<ShaderFloat4> SampleRecord(RenderShaderBuilder shader, ShaderExpr<ShaderFloat3> worldPosition,
        string bindingName = "waterCoastMaterial")
        => WaterFoamAuthoring.SampleMaterialRecord(shader, this, worldPosition, bindingName);
}

public static partial class WaterFoamAuthoring
{
    private static readonly ShaderSourceSpan MaterialSource = new("<WaterCoastMaterialAuthoring>");
    private sealed record MaterialFieldBinding(RenderStorageBuffer Field, ShaderSampled2D Resource);
    private static readonly ConditionalWeakTable<RenderShaderBuilder, Dictionary<string, MaterialFieldBinding>> MaterialBindings = new();
    private static void MaterialNative(ShaderGraphBuilder g, string name, ShaderValueType result,
        ShaderNativeParameter[] parameters, string expression, bool reader = false)
        => g.EnsureNative(new(name, result, ShaderSemantic.None, parameters, expression,
            reader ? [ShaderStage.Compute, ShaderStage.Fragment] : [ShaderStage.Compute], ["float32"])
        { Source = MaterialSource with { Symbol = name } });
    // Weighted f32 moments permit only relative 1e-5 reconstruction roundoff at their declared age/coordinate envelope.
    // Mean-coordinate clamp below corrects that checked margin; anything beyond it returns the rejection sentinel.
    private static string MaterialMomentsValid(string meta, string moment, string bounds)
        => CoastRecordValid(meta) + "&&" + Finite(moment) + "&&" + moment + ".w==0.0&&" + moment + ".x>=0.0&&"
            + moment + ".x<=" + meta + ".x*(" + bounds + ".x+max(" + bounds + ".x,1.0)*0.00001)&&all(abs("
            + moment + ".yz)<=" + meta + ".x*(" + bounds + ".y+max(" + bounds + ".y,1.0)*0.00001))";

    /// <summary>Opt-in material state in the same History as Coast. Donor coverage and premultiplied moments use identical
    /// slot-local linear taps; source newborns start at age zero and the current point's origin-relative plane coordinates.
    /// Rewind/long gap resets empty; repeated clocks hold all Coast/material bits while current flow is still published.</summary>
    public static WaterCoastMaterialComposition BuildCoastMaterial(RenderAuthoringComposer composer, string id,
        WaterFoamSource foamSource, WaterFoamSource groundContact, WaterCoastMaterialOptions? options = null,
        float initialTime = 0, WaterFoamFlowSource? flowSource = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(foamSource); ArgumentNullException.ThrowIfNull(groundContact);
        options ??= new(); options.Validate(); ValidateTime(initialTime); RenderCompositionDeclaration.Id(id);
        if (id.Length > 32) throw new RenderContractException("WATER_FOAM_ID");
        if (options.Coast.ExportFlowField && flowSource is null) throw new RenderContractException("WATER_COAST_FLOW_SOURCE_REQUIRED");
        var foam = options.Coast.Foam; var extent = new RenderBufferExtent(2 * foam.Resolution, foam.Resolution);
        var history = composer.Resources.NumericHistory(id + "-history", extent);
        var field = composer.Resources.StorageBuffer(id + "-field", extent);
        var flowField = options.Coast.ExportFlowField ? composer.Resources.StorageBuffer(id + "-flow", extent) : null;
        var shader = composer.CreateShaderBuilder(RenderShaderKind.Compute, id + "-field"); var g = shader.Graph;
        var atlasUv = g.Input<ShaderFloat2>("uv");
        MaterialNative(g, "waterCoastMaterialLocalUv", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)],
            "(" + Finite("uv") + "&&all(uv>=0.0)&&all(uv<=1.0)?float2(frac(uv.x*2.0),uv.y):float2(" + Invalid + "))");
        var uv = g.Call<ShaderFloat2>("waterCoastMaterialLocalUv", MaterialSource, ShaderValue.From(atlasUv));
        var time = shader.HistoryClockUniform("waterFoamTime", initialTime);
        var world = PlaneWorld(g, uv, foam);
        var source = foamSource(shader, uv, world);
        var wet = groundContact(shader, uv, world);
        var flow = flowSource is null ? g.Constant(foam.Flow) : flowSource(shader, uv, world);
        var bounds = g.Constant(new Vector4(options.MaximumAgeSeconds, options.MaximumMaterialCoordinateMagnitude,
            options.MinimumLiveCoverage, foam.MaximumDeltaSeconds));
        var currentBinding = shader.NumericHistory("waterCoastMaterialPrevious", history, TextureFilter.Nearest, TextureAddress.Clamp);
        ShaderExpr<ShaderFloat4> Current(int slot) => g.Sample(currentBinding, MaterialAtlasUv(g, uv, foam.Resolution, slot, false), g.Constant(0f));
        var current = Current(0); var currentMoments = Current(1);
        MaterialNative(g, "waterCoastMaterialDelta", ShaderValueType.Float,
            [V("v"), V("moments"), F("time"), F("initial"), V("bounds")],
            "(" + MaterialMomentsValid("v", "moments", "bounds") + "&&" + Finite("time") + "&&abs(time)<=86400.0?"
            + "(v.w==0.0?initial:(time>=v.y&&time-v.y<=bounds.w?time-v.y:0.0)):" + Invalid + ")");
        var delta = g.Call<ShaderFloat>("waterCoastMaterialDelta", MaterialSource, ShaderValue.From(current), ShaderValue.From(currentMoments),
            ShaderValue.From(time.Expression), ShaderValue.From(g.Constant(foam.InitialDeltaSeconds)), ShaderValue.From(bounds));
        var donorUv = PerTexelDonorUv(shader, uv, flow, delta, foam);
        // Clamp the linear footprint inside each selected tile, so History metadata and moments can never mix.
        var donorBinding = shader.NumericHistory("waterCoastMaterialAdvected", history, TextureFilter.Linear, TextureAddress.Clamp);
        ShaderExpr<ShaderFloat4> Donor(int slot) => g.Sample(donorBinding,
            MaterialAtlasUv(g, donorUv, foam.Resolution, slot, foam.Boundary == WaterFoamBoundary.Repeat), g.Constant(0f));
        var donor = Donor(0); var donorMoments = Donor(1);
        string eligible = "((repeat==1.0||all(uv>=0.0)&&all(uv<1.0))&&donor.w==1.0&&donor.x>bounds.z)";
        string a = "(" + eligible + "?donor.x*exp(-rates.y*dt):0.0)";
        string injection = "((1.0-" + a + ")*(1.0-exp(-source*rates.x*dt)))";
        string q = "(" + a + "+" + injection + ")";
        string wetness = "(1.0-(1.0-current.z*exp(-rates.w*dt))*exp(-wet*rates.z*dt))";
        // Keep the validation and recurrence independently inside the public Native expression bound.
        // This predicate is evaluated for every candidate, including same-clock holds and cold resets.
        // A successful StoreHistory completes the entire atlas at one clock/validity epoch. The nearest
        // current record is its clock authority; do not compare a linearly reconstructed donor clock bit-for-bit.
        MaterialNative(g, "waterCoastMaterialMassValid", ShaderValueType.Bool,
            [V("current"), V("donor"), new("uv", ShaderValueType.Float2), F("time"), F("dt"), F("source"), F("wet"), V("bounds")],
            "(" + CoastRecordValid("current") + "&&" + CoastRecordValid("donor") + "&&" + Finite("uv")
            + "&&" + Finite("time") + "&&abs(time)<=86400.0&&"
            + Finite("dt") + "&&dt>=0.0&&dt<=bounds.w&&" + Finite("source") + "&&source>=0.0&&source<=1.0&&"
            + Finite("wet") + "&&wet>=0.0&&wet<=1.0)");
        var massValid = g.Call<ShaderBool>("waterCoastMaterialMassValid", MaterialSource,
            ShaderValue.From(current), ShaderValue.From(donor), ShaderValue.From(donorUv), ShaderValue.From(time.Expression), ShaderValue.From(delta),
            ShaderValue.From(source), ShaderValue.From(wet), ShaderValue.From(bounds));
        MaterialNative(g, "waterCoastMaterialMass", ShaderValueType.Float4,
            [V("current"), V("donor"), new("uv", ShaderValueType.Float2), F("dt"), F("source"), F("wet"),
                V("rates"), V("bounds"), F("repeat"), new("valid", ShaderValueType.Bool)],
            "(valid?float4(" + a + "," + injection + "," + q + "," + wetness + "):float4(" + Invalid + "))");
        var mass = g.Call<ShaderFloat4>("waterCoastMaterialMass", MaterialSource,
            ShaderValue.From(current), ShaderValue.From(donor), ShaderValue.From(donorUv), ShaderValue.From(delta),
            ShaderValue.From(source), ShaderValue.From(wet), ShaderValue.From(g.Constant(new Vector4(foam.ProductionRate, foam.DecayRate,
                options.Coast.WettingRate, options.Coast.DryingRate))), ShaderValue.From(bounds),
            ShaderValue.From(g.Constant(foam.Boundary == WaterFoamBoundary.Repeat ? 1f : 0f)), ShaderValue.From(massValid));
        string hold = "(current.w==1.0&&time==current.y)";
        string reset = "(current.w==1.0&&(time<current.y||time-current.y>bounds.w))";
        string meanDenominator = "(donor.x>bounds.z?donor.x:1.0)";
        string moments = "float4(mass.x*min(donorMoments.x/" + meanDenominator + "+dt,bounds.x),"
            + "mass.x*clamp(donorMoments.yz/" + meanDenominator + ",-bounds.y,bounds.y)+mass.y*birth,0.0)";
        MaterialNative(g, "waterCoastMaterialAdvance", ShaderValueType.Float4,
            [V("current"), V("currentMoments"), V("donor"), V("donorMoments"), V("mass"), F("time"), F("dt"),
                new("atlasUv", ShaderValueType.Float2), new("birth", ShaderValueType.Float2), V("bounds")],
            "(" + MaterialMomentsValid("current", "currentMoments", "bounds") + "&&"
            + MaterialMomentsValid("donor", "donorMoments", "bounds") + "&&" + Finite("mass") + "&&mass.x>=0.0&&mass.y>=0.0"
            + "&&mass.z>=0.0&&mass.z<=1.0&&mass.w>=0.0&&mass.w<=1.0&&" + Finite("birth") + "&&all(abs(birth)<=bounds.y)?"
            + "(" + hold + "?(atlasUv.x<0.5?current:currentMoments):(" + reset + "?(atlasUv.x<0.5?float4(0.0,time,0.0,1.0):float4(0.0)):"
            + "(atlasUv.x<0.5?float4(mass.z>bounds.z?mass.z:0.0,time,mass.w,1.0):(mass.z>bounds.z?" + moments + ":float4(0.0))))):float4(" + Invalid + "))");
        var result = g.Call<ShaderFloat4>("waterCoastMaterialAdvance", MaterialSource, ShaderValue.From(current), ShaderValue.From(currentMoments),
            ShaderValue.From(donor), ShaderValue.From(donorMoments), ShaderValue.From(mass), ShaderValue.From(time.Expression), ShaderValue.From(delta),
            ShaderValue.From(atlasUv), ShaderValue.From(g.Multiply(uv, g.Constant(foam.Size))), ShaderValue.From(bounds));
        var definition = flowField is null ? shader.Build("waterCoastMaterialFieldMain", result)
            : shader.BuildComputePair("waterCoastMaterialFieldMain", new("coast", result), new("flow", PackFlow(shader, flow, foam.MaximumFlowSpeed)));
        if (flowField is null) composer.Compute(id + "-field", field, definition);
        else composer.ComputePair(id + "-field", definition, new("coast", field), new("flow", flowField));
        composer.Resources.StoreHistory(history, field);
        return new(options, field, flowField, history, "user-" + id + "-field", definition, time);
    }

    private static ShaderExpr<ShaderFloat2> MaterialAtlasUv(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> uv,
        int resolution, int slot, bool repeat)
    {
        MaterialNative(g, "waterCoastMaterialAtlasUv", ShaderValueType.Float2,
            [new("uv", ShaderValueType.Float2), F("n"), F("slot"), F("repeat")],
            "(" + Finite("uv") + "?float2(clamp(repeat==1.0?frac(uv.x):uv.x,0.5/n,1.0-0.5/n)*0.5+slot*0.5,"
            + "clamp(repeat==1.0?frac(uv.y):uv.y,0.5/n,1.0-0.5/n)):float2(" + Invalid + "))", reader: true);
        return g.Call<ShaderFloat2>("waterCoastMaterialAtlasUv", MaterialSource, ShaderValue.From(uv), ShaderValue.From(g.Constant((float)resolution)),
            ShaderValue.From(g.Constant((float)slot)), ShaderValue.From(g.Constant(repeat ? 1f : 0f)));
    }

    private static ShaderExpr<ShaderFloat2> MaterialWorldUv(RenderShaderBuilder shader, WaterCoastMaterialComposition composition,
        ShaderExpr<ShaderFloat3> world)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(composition);
        if (shader.Kind is not (RenderShaderKind.Compute or RenderShaderKind.Color or RenderShaderKind.Material))
            throw new RenderContractException("WATER_COAST_MATERIAL_SHADER_KIND");
        if (!ReferenceEquals(world.Builder, shader.Graph) || world.Semantic != ShaderSemantic.WorldPosition)
            throw new RenderContractException("WATER_COAST_MATERIAL_WORLD");
        var foam = composition.Options.Coast.Foam; var g = shader.Graph;
        MaterialNative(g, "waterCoastMaterialWorldUv", ShaderValueType.Float2,
            [new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("origin", ShaderValueType.Float3),
                new("u", ShaderValueType.Float3), new("v", ShaderValueType.Float3), new("size", ShaderValueType.Float2)],
            "(" + Finite("world") + "?float2(dot(world-origin,u),dot(world-origin,v))/size:float2(" + Invalid + "))", reader: true);
        return g.Call<ShaderFloat2>("waterCoastMaterialWorldUv", MaterialSource, ShaderValue.From(world), ShaderValue.From(g.Constant(foam.Origin)),
            ShaderValue.From(g.Constant(foam.AxisU)), ShaderValue.From(g.Constant(foam.AxisV)), ShaderValue.From(g.Constant(foam.Size)));
    }

    private static ShaderSampled2D MaterialBind(RenderShaderBuilder shader, WaterCoastMaterialComposition composition,
        RenderStorageBuffer field, string bindingName)
    {
        int n = composition.Options.Coast.Foam.Resolution;
        if (field.Extent != new RenderBufferExtent(2 * n, n) || field.Format != RenderBufferFormat.Rgba32Float
            || field.Lifetime != RenderResourceLifetime.Retained || !ReferenceEquals(field.Owner, composition.Field.Owner))
            throw new RenderContractException("WATER_COAST_MATERIAL_FIELD");
        var bindings = MaterialBindings.GetOrCreateValue(shader);
        if (bindings.TryGetValue(bindingName, out var existing))
        {
            if (!ReferenceEquals(existing.Field, field)) throw new RenderContractException("WATER_COAST_MATERIAL_BINDING_CONFLICT");
            return existing.Resource;
        }
        var resource = shader.Buffer(bindingName, field, TextureFilter.Linear, TextureAddress.Clamp);
        bindings.Add(bindingName, new(field, resource)); return resource;
    }

    private static ShaderExpr<ShaderFloat4> MaterialReadTile(RenderShaderBuilder shader, WaterCoastMaterialComposition composition,
        ShaderExpr<ShaderFloat2> uv, int slot, string bindingName, RenderStorageBuffer? selectedField = null)
    {
        var foam = composition.Options.Coast.Foam; var g = shader.Graph;
        return g.Sample(MaterialBind(shader, composition, selectedField ?? composition.Field, bindingName),
            MaterialAtlasUv(g, uv, foam.Resolution, slot, foam.Boundary == WaterFoamBoundary.Repeat), g.Constant(0f));
    }

    internal static ShaderExpr<ShaderFloat4> SampleMaterialRecord(RenderShaderBuilder shader, WaterCoastMaterialComposition composition,
        ShaderExpr<ShaderFloat3> world, string bindingName)
    {
        var uv = MaterialWorldUv(shader, composition, world); var g = shader.Graph;
        var value = MaterialReadTile(shader, composition, uv, 0, bindingName);
        MaterialNative(g, "waterCoastMaterialRecord", ShaderValueType.Float4, [V("v"), new("uv", ShaderValueType.Float2), F("repeat")],
            "(" + CoastRecordValid("v") + "&&" + Finite("uv") + "?float4((repeat==1.0||all(uv>=0.0)&&all(uv<1.0))&&v.w==1.0?v.x:0.0,"
            + "v.y,all(uv>=0.0)&&all(uv<1.0)&&v.w==1.0?v.z:0.0,v.w):float4(" + Invalid + "))", reader: true);
        return g.Call<ShaderFloat4>("waterCoastMaterialRecord", MaterialSource, ShaderValue.From(value), ShaderValue.From(uv),
            ShaderValue.From(g.Constant(composition.Options.Coast.Foam.Boundary == WaterFoamBoundary.Repeat ? 1f : 0f)));
    }

    private static ShaderExpr<ShaderFloat> MaterialReadScalar(RenderShaderBuilder shader, ShaderExpr<ShaderFloat4> value, int component)
    {
        if (shader.Kind != RenderShaderKind.Material) return shader.Graph.Component(value, component);
        MaterialNative(shader.Graph, "waterCoastMaterialScalar", ShaderValueType.Float, [V("v"), F("channel")],
            "(channel==0.0?v.x:(channel==1.0?v.y:(channel==2.0?v.z:v.w)))", reader: true);
        return shader.Graph.Call<ShaderFloat>("waterCoastMaterialScalar", MaterialSource, ShaderValue.From(value), ShaderValue.From(shader.Graph.Constant((float)component)));
    }
    internal static ShaderExpr<ShaderFloat> SampleMaterialCoverage(RenderShaderBuilder shader, WaterCoastMaterialComposition composition,
        ShaderExpr<ShaderFloat3> world, string bindingName)
        => MaterialReadScalar(shader, SampleMaterialRecord(shader, composition, world, bindingName), 0);
    internal static ShaderExpr<ShaderFloat> SampleMaterialWetness(RenderShaderBuilder shader, WaterCoastMaterialComposition composition,
        ShaderExpr<ShaderFloat3> world, string bindingName)
        => MaterialReadScalar(shader, SampleMaterialRecord(shader, composition, world, bindingName), 2);

    internal static ShaderWaterFoamMaterialSample SampleMaterialState(RenderShaderBuilder shader, WaterCoastMaterialComposition composition,
        ShaderExpr<ShaderFloat3> world, string bindingName)
    {
        var uv = MaterialWorldUv(shader, composition, world); var g = shader.Graph;
        var value = MaterialReadTile(shader, composition, uv, 0, bindingName);
        var moment = MaterialReadTile(shader, composition, uv, 1, bindingName);
        var o = composition.Options;
        MaterialNative(g, "waterCoastMaterialDecode", ShaderValueType.Float4,
            [V("v"), V("moments"), new("uv", ShaderValueType.Float2), V("bounds"), F("repeat")],
            "(" + MaterialMomentsValid("v", "moments", "bounds") + "&&" + Finite("uv") + "?"
            + "((repeat==1.0||all(uv>=0.0)&&all(uv<1.0))&&v.w==1.0&&v.x>bounds.z?"
            + "float4(v.x,min(moments.x/v.x,bounds.x),clamp(moments.yz/v.x,-bounds.y,bounds.y)):float4(0.0)):float4(" + Invalid + "))", reader: true);
        var decoded = g.Call<ShaderFloat4>("waterCoastMaterialDecode", MaterialSource, ShaderValue.From(value), ShaderValue.From(moment), ShaderValue.From(uv),
            ShaderValue.From(g.Constant(new Vector4(o.MaximumAgeSeconds, o.MaximumMaterialCoordinateMagnitude, o.MinimumLiveCoverage, 0))),
            ShaderValue.From(g.Constant(o.Coast.Foam.Boundary == WaterFoamBoundary.Repeat ? 1f : 0f)));
        ShaderExpr<ShaderFloat2> coordinate;
        if (shader.Kind != RenderShaderKind.Material) coordinate = g.Components<ShaderFloat2>(decoded, 2, 3);
        else
        {
            MaterialNative(g, "waterCoastMaterialCoordinate", ShaderValueType.Float2, [V("v")], "v.zw", reader: true);
            coordinate = g.Call<ShaderFloat2>("waterCoastMaterialCoordinate", MaterialSource, ShaderValue.From(decoded));
        }
        return new(MaterialReadScalar(shader, decoded, 0), MaterialReadScalar(shader, decoded, 1), coordinate);
    }

    internal static ShaderExpr<ShaderFloat2> SampleMaterialFlow(RenderShaderBuilder shader, WaterCoastMaterialComposition composition,
        ShaderExpr<ShaderFloat3> world, string bindingName)
    {
        var field = composition.FlowField ?? throw new RenderContractException("WATER_COAST_FLOW_NOT_EXPORTED");
        var uv = MaterialWorldUv(shader, composition, world); var g = shader.Graph;
        var value = MaterialReadTile(shader, composition, uv, 0, bindingName, field);
        MaterialNative(g, "waterCoastMaterialFlowRead", ShaderValueType.Float2,
            [V("v"), new("uv", ShaderValueType.Float2), F("maximum"), F("repeat")],
            "(" + Finite("v") + "&&all(abs(v.xy)<=maximum)&&v.z==0.0&&v.w==1.0&&" + Finite("uv")
            + "?(repeat==1.0||all(uv>=0.0)&&all(uv<1.0)?v.xy:float2(0.0)):float2(" + Invalid + "))", reader: true);
        return g.Call<ShaderFloat2>("waterCoastMaterialFlowRead", MaterialSource, ShaderValue.From(value), ShaderValue.From(uv),
            ShaderValue.From(g.Constant(composition.Options.Coast.Foam.MaximumFlowSpeed)),
            ShaderValue.From(g.Constant(composition.Options.Coast.Foam.Boundary == WaterFoamBoundary.Repeat ? 1f : 0f)));
    }
}
