using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit height-field derivatives in world X/Z. DerivativeX is (d²h/dx²,d²h/dxdz),
/// DerivativeZ is (d²h/dzdx,d²h/dz²), in inverse scene units. These must come from the same current
/// wave surface as Height and Slope; a folded or overhanging surface requires another recipe.</summary>
public readonly record struct ShaderWaterCausticsSurfaceSample(ShaderExpr<ShaderFloat> Height,
    ShaderExpr<ShaderFloat2> Slope, ShaderExpr<ShaderFloat2> DerivativeX, ShaderExpr<ShaderFloat2> DerivativeZ);

public readonly record struct WaterCausticsSurfaceSample(float Height, Vector2 Slope,
    Vector2 DerivativeX, Vector2 DerivativeZ);

/// <summary>A bounded local Snell-footprint enhancement. This is a shading approximation, not
/// a conserved light transport solver. World dimensions use scene units and angles use radians.</summary>
public sealed record WaterCausticsOptions
{
    public float RefractiveIndex { get; init; } = 1.333f;
    public float Strength { get; init; } = .6f;
    /// <summary>Maximum additive irradiance multiplier. Flat water returns zero; callers keep their normal lighting.</summary>
    public float MaximumEnhancement { get; init; } = 3f;
    public float SunAngularRadius { get; init; } = .00465f;
    /// <summary>Scalar extinction applied to the refracted path. RGB water transport remains a separate declared operation.</summary>
    public float Extinction { get; init; } = .25f;
    public float ContactFadeDepth { get; init; } = .12f;
    public float DepthFadeStart { get; init; } = 8f;
    public float MaximumDepth { get; init; } = 12f;
    public float MaximumSlope { get; init; } = 32f;
    public float MaximumCurvature { get; init; } = 128f;
    public void Validate()
    {
        if (!float.IsFinite(RefractiveIndex) || RefractiveIndex is < 1.001f or > 2f
            || !float.IsFinite(Strength) || Strength is < 0 or > 4f
            || !float.IsFinite(MaximumEnhancement) || MaximumEnhancement is < 0 or > 16f
            || !float.IsFinite(SunAngularRadius) || SunAngularRadius is <= 0 or > .25f
            || !float.IsFinite(Extinction) || Extinction is < 0 or > 20f
            || !float.IsFinite(ContactFadeDepth) || ContactFadeDepth is < .001f or > 10f
            || !float.IsFinite(DepthFadeStart) || DepthFadeStart < ContactFadeDepth
            || !float.IsFinite(MaximumDepth) || MaximumDepth is > 10000f
            || MaximumDepth - DepthFadeStart < .01f
            || !float.IsFinite(MaximumSlope) || MaximumSlope is <= 0 or > 128f
            || !float.IsFinite(MaximumCurvature) || MaximumCurvature is <= 0 or > 1024f)
            throw new RenderContractException("WATER_CAUSTICS_OPTIONS");
    }
}

/// <summary>CPU diagnostic values for the same local receiver plane and refracted differential.
/// Jacobian is the signed XZ area mapping; FlatJacobian removes receiver-plane inclination alone.</summary>
public readonly record struct WaterCausticsEvaluation(float Enhancement, float Jacobian,
    float FlatJacobian, float OpticalPath, Vector3 RefractedDirection);

/// <summary>Public Material/Color/Compute expressions with no owned Pass, Resource or History.
/// The author supplies one current wave height/gradient/Hessian, terrain receiver and Sun visibility.
/// A differential Snell ray map to the receiver's local tangent plane supplies bounded focusing.
/// It evaluates at the supplied wave coordinate; it does not invert a displaced light footprint,
/// integrate a solar disk, accumulate multiple emitters, model spray, or conserve global energy.</summary>
public static class WaterCausticsAuthoring
{
    public const float MaximumWorldCoordinate = 1000000f;
    public const float MaximumWorldFootprint = 100000f;
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<WaterCausticsAuthoring>");
    private static string Finite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    private static ShaderNativeParameter F(string n) => new(n, ShaderValueType.Float);
    private static ShaderNativeParameter V2(string n) => new(n, ShaderValueType.Float2);
    private static ShaderNativeParameter V3(string n, ShaderSemantic semantic = ShaderSemantic.None) => new(n, ShaderValueType.Float3, semantic);
    private static ShaderNativeParameter V4(string n) => new(n, ShaderValueType.Float4);
    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type,
        ShaderNativeParameter[] parameters, string expression, ShaderSemantic semantic = ShaderSemantic.None)
        => g.EnsureNative(new(name, type, semantic, parameters, expression,
            [ShaderStage.Compute, ShaderStage.Fragment], ["float32"]) { Source = Source with { Symbol = name } });
    private static void Stage(RenderShaderBuilder shader)
    {
        ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind is not (RenderShaderKind.Material or RenderShaderKind.Color or RenderShaderKind.Compute))
            throw new RenderContractException("WATER_CAUSTICS_STAGE");
    }
    private static void Require<T>(ShaderGraphBuilder g, ShaderExpr<T> value, ShaderValueType type,
        ShaderSemantic semantic) where T : struct
    {
        if (!ReferenceEquals(value.Builder, g))
            throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Caustics expressions must belong to the supplied Shader builder.");
        var node = g.Node(value.NodeId);
        if (node.Type != type || node.Semantic != semantic)
            throw ShaderErrors.Fail("WATER_CAUSTICS_MEANING", "Caustics requires explicit WorldPosition, WorldNormal, WorldDirection and numerical wave derivatives.", node);
    }

    /// <summary>Additive multiplier for direct solar irradiance at the receiver. Multiply this value by
    /// the same Sun's irradiance and receiver albedo/BRDF, rather than modifying albedo or baked Sky.
    /// Visibility is an explicit [0,1] factor for cloud/occlusion/shadow. Nonfinite or out-of-domain
    /// runtime inputs produce an invalid sentinel and reject the candidate even when visually masked.</summary>
    public static ShaderExpr<ShaderFloat> SampleEnhancement(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat3> receiverWorld, ShaderExpr<ShaderFloat3> receiverNormal,
        ShaderWaterCausticsSurfaceSample surface, ShaderExpr<ShaderFloat3> sunDirection,
        ShaderExpr<ShaderFloat> sunVisibility, ShaderExpr<ShaderFloat> worldFootprint,
        WaterCausticsOptions? options = null)
    {
        Stage(shader); options ??= new(); options.Validate(); var g = shader.Graph;
        Require(g, receiverWorld, ShaderValueType.Float3, ShaderSemantic.WorldPosition);
        Require(g, receiverNormal, ShaderValueType.Float3, ShaderSemantic.WorldNormal);
        Require(g, surface.Height, ShaderValueType.Float, ShaderSemantic.None);
        Require(g, surface.Slope, ShaderValueType.Float2, ShaderSemantic.None);
        Require(g, surface.DerivativeX, ShaderValueType.Float2, ShaderSemantic.None);
        Require(g, surface.DerivativeZ, ShaderValueType.Float2, ShaderSemantic.None);
        Require(g, sunDirection, ShaderValueType.Float3, ShaderSemantic.WorldDirection);
        Require(g, sunVisibility, ShaderValueType.Float, ShaderSemantic.None);
        Require(g, worldFootprint, ShaderValueType.Float, ShaderSemantic.None);
        ConstantInputs(g, receiverWorld, receiverNormal, surface, sunDirection, sunVisibility, worldFootprint, options);
        string valid = Finite("p") + "&&all(abs(p)<=1000000.0)&&" + Finite("n")
            + "&&abs(dot(n,n)-1.0)<=0.01&&" + Finite("h") + "&&abs(h)<=1000000.0&&"
            + Finite("slope") + "&&all(abs(slope)<=bounds.x)&&" + Finite("dx") + "&&all(abs(dx)<=bounds.y)&&"
            + Finite("dz") + "&&all(abs(dz)<=bounds.y)&&" + Finite("sun") + "&&abs(dot(sun,sun)-1.0)<=0.01&&"
            + Finite("visibility") + "&&visibility>=0.0&&visibility<=1.0&&" + Finite("footprint")
            + "&&footprint>=0.0&&footprint<=100000.0";
        Native(g, "waterCausticsValid", ShaderValueType.Bool,
            [V3("p", ShaderSemantic.WorldPosition), V3("n", ShaderSemantic.WorldNormal), F("h"), V2("slope"),
                V2("dx"), V2("dz"), V3("sun", ShaderSemantic.WorldDirection), F("visibility"), F("footprint"), V2("bounds")], valid);
        var accepted = g.Call<ShaderBool>("waterCausticsValid", Source, ShaderValue.From(receiverWorld), ShaderValue.From(receiverNormal),
            ShaderValue.From(surface.Height), ShaderValue.From(surface.Slope), ShaderValue.From(surface.DerivativeX), ShaderValue.From(surface.DerivativeZ),
            ShaderValue.From(sunDirection), ShaderValue.From(sunVisibility), ShaderValue.From(worldFootprint),
            ShaderValue.From(g.Constant(new Vector2(options.MaximumSlope, options.MaximumCurvature))));
        // Sanitizing the local algebra keeps eager intermediates finite; the final validity guard still rejects bad inputs.
        Native(g, "waterCausticsNormal", ShaderValueType.Float3, [V2("s"), new("valid", ShaderValueType.Bool)],
            "valid?normalize(float3(-s.x,1.0,-s.y)):float3(0.0,1.0,0.0)");
        var normal = g.Call<ShaderFloat3>("waterCausticsNormal", Source, ShaderValue.From(surface.Slope), ShaderValue.From(accepted));
        Native(g, "waterCausticsRay", ShaderValueType.Float3,
            [V3("sun", ShaderSemantic.WorldDirection), V3("n"), F("eta"), new("valid", ShaderValueType.Bool)],
            "valid?(-eta*sun-(eta*dot(n,-sun)+sqrt(max(1.0-eta*eta*(1.0-dot(n,-sun)*dot(n,-sun)),1e-6)))*n):float3(0.0,-1.0,0.0)");
        var eta = g.Constant(1f / options.RefractiveIndex);
        ShaderExpr<ShaderFloat3> Ray(ShaderExpr<ShaderFloat3> n) => g.Call<ShaderFloat3>("waterCausticsRay", Source,
            ShaderValue.From(sunDirection), ShaderValue.From(n), ShaderValue.From(eta), ShaderValue.From(accepted));
        var direction = Ray(normal); var flatDirection = Ray(g.Constant(Vector3.UnitY));
        Native(g, "waterCausticsNormalDerivative", ShaderValueType.Float3,
            [V3("n"), V2("slope"), V2("curvature"), new("valid", ShaderValueType.Bool)],
            "valid?(float3(-curvature.x,0.0,-curvature.y)-n*dot(n,float3(-curvature.x,0.0,-curvature.y)))/sqrt(1.0+dot(slope,slope)):float3(0.0)");
        Native(g, "waterCausticsRayDerivative", ShaderValueType.Float3,
            [V3("n"), V3("dn"), V3("sun", ShaderSemantic.WorldDirection), F("eta")],
            "-(eta+eta*eta*dot(n,-sun)/sqrt(max(1.0-eta*eta*(1.0-dot(n,-sun)*dot(n,-sun)),1e-6)))*dot(dn,-sun)*n"
            + "-(eta*dot(n,-sun)+sqrt(max(1.0-eta*eta*(1.0-dot(n,-sun)*dot(n,-sun)),1e-6)))*dn");
        ShaderExpr<ShaderFloat3> Derivative(ShaderExpr<ShaderFloat2> curvature)
        {
            var dn = g.Call<ShaderFloat3>("waterCausticsNormalDerivative", Source, ShaderValue.From(normal),
                ShaderValue.From(surface.Slope), ShaderValue.From(curvature), ShaderValue.From(accepted));
            return g.Call<ShaderFloat3>("waterCausticsRayDerivative", Source, ShaderValue.From(normal),
                ShaderValue.From(dn), ShaderValue.From(sunDirection), ShaderValue.From(eta));
        }
        var dx = Derivative(surface.DerivativeX); var dz = Derivative(surface.DerivativeZ);
        Native(g, "waterCausticsDepth", ShaderValueType.Float,
            [V3("p", ShaderSemantic.WorldPosition), F("h"), new("valid", ShaderValueType.Bool)], "valid?h-p.y:0.0");
        var depth = g.Call<ShaderFloat>("waterCausticsDepth", Source, ShaderValue.From(receiverWorld), ShaderValue.From(surface.Height), ShaderValue.From(accepted));
        // q' = surface' + t*direction' - direction*(dot(surface',N)+t*dot(direction',N))/dot(direction,N).
        // The receiver is locally at the same XZ as the supplied surface derivative. The recipe does not invert this map.
        const string denominator = "min(dot(d,n),-0.001)";
        string path = "(-depth*n.y/" + denominator + ")";
        Native(g, "waterCausticsProjectedDerivative", ShaderValueType.Float2,
            [V3("d"), V3("dd"), V2("slope"), V2("axis"), V3("n", ShaderSemantic.WorldNormal), F("depth")],
            "axis+dd.xz*" + path + "-d.xz*(dot(float3(axis.x,dot(slope,axis),axis.y),n)+" + path + "*dot(dd,n))/" + denominator);
        ShaderExpr<ShaderFloat2> Project(ShaderExpr<ShaderFloat3> d, ShaderExpr<ShaderFloat3> dd,
            ShaderExpr<ShaderFloat2> slope, Vector2 axis) => g.Call<ShaderFloat2>("waterCausticsProjectedDerivative", Source,
                ShaderValue.From(d), ShaderValue.From(dd), ShaderValue.From(slope), ShaderValue.From(g.Constant(axis)), ShaderValue.From(receiverNormal), ShaderValue.From(depth));
        Native(g, "waterCausticsJacobian", ShaderValueType.Float2, [V2("x"), V2("z"), V2("flatX"), V2("flatZ")],
            "float2(x.x*z.y-x.y*z.x,flatX.x*flatZ.y-flatX.y*flatZ.x)");
        var jacobian = g.Call<ShaderFloat2>("waterCausticsJacobian", Source,
            ShaderValue.From(Project(direction, dx, surface.Slope, Vector2.UnitX)), ShaderValue.From(Project(direction, dz, surface.Slope, Vector2.UnitY)),
            ShaderValue.From(Project(flatDirection, g.Constant(Vector3.Zero), g.Constant(Vector2.Zero), Vector2.UnitX)),
            ShaderValue.From(Project(flatDirection, g.Constant(Vector3.Zero), g.Constant(Vector2.Zero), Vector2.UnitY)));
        const string curvature = "sqrt(dot(hx,hx)+dot(hz,hz))";
        const string opticalPath = "(depth*n.y/max(-dot(d,n),0.001))";
        string blur = "((footprint+depth*q.z/max(-d.y,0.05))*" + curvature + ")";
        string focusing = "max(abs(j.y)/max(sqrt(j.x*j.x+" + blur + "*" + blur + "),0.05)-1.0,0.0)";
        Native(g, "waterCausticsEnhancement", ShaderValueType.Float,
            [new("valid", ShaderValueType.Bool), V2("j"), F("depth"), V3("d"), V3("n", ShaderSemantic.WorldNormal), V3("surfaceN"),
                V3("sun", ShaderSemantic.WorldDirection), F("visibility"), F("footprint"), V2("hx"), V2("hz"), V4("q"), V4("depths")],
            "valid&&" + Finite("j") + "?"
            + "(depth>0.0&&depth<depths.z&&n.y>0.0&&dot(d,n)<-0.001&&d.y<-0.001&&dot(surfaceN,sun)>0.0?"
            + "min(q.y,q.x*" + focusing + ")*visibility*smoothstep(0.0,depths.x,depth)*(1.0-smoothstep(depths.y,depths.z,depth))"
            + "*smoothstep(0.02,0.12,sun.y)*clamp(dot(n,-d),0.0,1.0)*exp(-q.w*" + opticalPath + "):0.0):" + Invalid);
        return g.Call<ShaderFloat>("waterCausticsEnhancement", Source, ShaderValue.From(accepted), ShaderValue.From(jacobian), ShaderValue.From(depth),
            ShaderValue.From(direction), ShaderValue.From(receiverNormal), ShaderValue.From(normal), ShaderValue.From(sunDirection),
            ShaderValue.From(sunVisibility), ShaderValue.From(worldFootprint), ShaderValue.From(surface.DerivativeX), ShaderValue.From(surface.DerivativeZ),
            ShaderValue.From(g.Constant(new Vector4(options.Strength, options.MaximumEnhancement, options.SunAngularRadius, options.Extinction))),
            ShaderValue.From(g.Constant(new Vector4(options.ContactFadeDepth, options.DepthFadeStart, options.MaximumDepth, 0))));
    }

    /// <summary>Six explicit height reads construct a local slope and Hessian. Sample spacing must match
    /// the source's resolved world lattice; smaller spacing does not invent missing curvature detail.
    /// The mixed derivative uses a forward cross difference, while axial derivatives are central.
    /// A callback reads the same current wave field, with its own filtering/domain contract.</summary>
    public static ShaderWaterCausticsSurfaceSample SampleHeightPatch(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat3> world, float spacing,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, ShaderExpr<ShaderFloat>> height)
    {
        Stage(shader); ArgumentNullException.ThrowIfNull(height); Spacing(spacing); var g = shader.Graph;
        Require(g, world, ShaderValueType.Float3, ShaderSemantic.WorldPosition);
        ShaderExpr<ShaderFloat> Read(Vector2 offset)
        {
            // A numerical displacement inherits WorldPosition through the public arithmetic contract.
            var point = offset == Vector2.Zero ? world : g.Add(world,
                g.Constant(new Vector3(offset.X, 0, offset.Y), source: Source), Source);
            var value = height(shader, point); Require(g, value, ShaderValueType.Float, ShaderSemantic.None); return value;
        }
        var center = Read(Vector2.Zero); var xp = Read(new(spacing, 0)); var xm = Read(new(-spacing, 0));
        var zp = Read(new(0, spacing)); var zm = Read(new(0, -spacing)); var diagonal = Read(new(spacing, spacing));
        Native(g, "waterCausticsHeightSlope", ShaderValueType.Float2, [F("xp"), F("xm"), F("zp"), F("zm"), F("e")],
            "float2(xp-xm,zp-zm)/(2.0*e)");
        Native(g, "waterCausticsHeightHessian", ShaderValueType.Float2,
            [F("h"), F("xp"), F("xm"), F("zp"), F("zm"), F("diagonal"), F("e"), F("axis")],
            "axis==0.0?float2(xp+xm-2.0*h,diagonal-xp-zp+h)/(e*e):float2(diagonal-xp-zp+h,zp+zm-2.0*h)/(e*e)");
        var slope = g.Call<ShaderFloat2>("waterCausticsHeightSlope", Source, ShaderValue.From(xp), ShaderValue.From(xm),
            ShaderValue.From(zp), ShaderValue.From(zm), ShaderValue.From(g.Constant(spacing)));
        ShaderExpr<ShaderFloat2> Hessian(float axis) => g.Call<ShaderFloat2>("waterCausticsHeightHessian", Source,
            ShaderValue.From(center), ShaderValue.From(xp), ShaderValue.From(xm), ShaderValue.From(zp), ShaderValue.From(zm), ShaderValue.From(diagonal),
            ShaderValue.From(g.Constant(spacing)), ShaderValue.From(g.Constant(axis)));
        return new(center, slope, Hessian(0), Hessian(1));
    }

    public static WaterCausticsSurfaceSample EvaluateHeightPatch(Vector2 worldXZ, float spacing, Func<Vector2, float> height)
    {
        ArgumentNullException.ThrowIfNull(height); Spacing(spacing);
        if (!float.IsFinite(worldXZ.X) || !float.IsFinite(worldXZ.Y) || MathF.Abs(worldXZ.X) > MaximumWorldCoordinate || MathF.Abs(worldXZ.Y) > MaximumWorldCoordinate)
            throw new RenderContractException("WATER_CAUSTICS_INPUT");
        double h = height(worldXZ), xp = height(worldXZ + new Vector2(spacing, 0)), xm = height(worldXZ + new Vector2(-spacing, 0)),
            zp = height(worldXZ + new Vector2(0, spacing)), zm = height(worldXZ + new Vector2(0, -spacing)), diagonal = height(worldXZ + new Vector2(spacing, spacing));
        if (new[] { h, xp, xm, zp, zm, diagonal }.Any(v => !double.IsFinite(v) || Math.Abs(v) > MaximumWorldCoordinate))
            throw new RenderContractException("WATER_CAUSTICS_INPUT");
        double e = spacing, mixed = (diagonal - xp - zp + h) / (e * e);
        return new((float)h, new((float)((xp - xm) / (2 * e)), (float)((zp - zm) / (2 * e))),
            new((float)((xp + xm - 2 * h) / (e * e)), (float)mixed), new((float)mixed, (float)((zp + zm - 2 * h) / (e * e))));
    }

    private static void Spacing(float value)
    {
        if (!float.IsFinite(value) || value is < .001f or > 1000f) throw new RenderContractException("WATER_CAUSTICS_SPACING");
    }
    private static void ConstantInputs(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> p, ShaderExpr<ShaderFloat3> n,
        ShaderWaterCausticsSurfaceSample s, ShaderExpr<ShaderFloat3> sun, ShaderExpr<ShaderFloat> visibility,
        ShaderExpr<ShaderFloat> footprint, WaterCausticsOptions options)
    {
        var values = new[] { g.Node(p.NodeId), g.Node(n.NodeId), g.Node(s.Height.NodeId), g.Node(s.Slope.NodeId),
            g.Node(s.DerivativeX.NodeId), g.Node(s.DerivativeZ.NodeId), g.Node(sun.NodeId), g.Node(visibility.NodeId), g.Node(footprint.NodeId) };
        bool Bad(int i, Func<float[], bool> reject) => values[i].Operation == ShaderOperation.Constant && reject(values[i].Values);
        bool Unit(float[] v) => v.All(float.IsFinite) && MathF.Abs(v.Sum(x => x * x) - 1) <= .01f;
        if (Bad(0, v => v.Any(x => !float.IsFinite(x) || MathF.Abs(x) > MaximumWorldCoordinate))
            || Bad(1, v => !Unit(v)) || Bad(2, v => v.Any(x => !float.IsFinite(x) || MathF.Abs(x) > MaximumWorldCoordinate))
            || Bad(3, v => v.Any(x => !float.IsFinite(x) || MathF.Abs(x) > options.MaximumSlope))
            || Bad(4, v => v.Any(x => !float.IsFinite(x) || MathF.Abs(x) > options.MaximumCurvature))
            || Bad(5, v => v.Any(x => !float.IsFinite(x) || MathF.Abs(x) > options.MaximumCurvature))
            || Bad(6, v => !Unit(v)) || Bad(7, v => v[0] is < 0 or > 1 || !float.IsFinite(v[0]))
            || Bad(8, v => v[0] is < 0 or > MaximumWorldFootprint || !float.IsFinite(v[0])))
            throw new RenderContractException("WATER_CAUSTICS_INPUT");
    }

    /// <summary>Independent double algebra for CPU diagnostics. Camera/time is not an input: changes
    /// must arrive through the current surface/Sun values. No mutable cache or fluid state is retained.</summary>
    public static WaterCausticsEvaluation Evaluate(Vector3 receiverWorld, Vector3 receiverNormal,
        WaterCausticsSurfaceSample surface, Vector3 sunDirection, float sunVisibility, float worldFootprint,
        WaterCausticsOptions? options = null)
    {
        options ??= new(); options.Validate();
        static bool FiniteVector(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
        static bool Pair(Vector2 p, float bound) => float.IsFinite(p.X) && float.IsFinite(p.Y) && MathF.Abs(p.X) <= bound && MathF.Abs(p.Y) <= bound;
        if (!FiniteVector(receiverWorld) || MathF.Abs(receiverWorld.X) > MaximumWorldCoordinate || MathF.Abs(receiverWorld.Y) > MaximumWorldCoordinate
            || MathF.Abs(receiverWorld.Z) > MaximumWorldCoordinate || !FiniteVector(receiverNormal) || MathF.Abs(receiverNormal.LengthSquared() - 1) > .01f
            || !float.IsFinite(surface.Height) || MathF.Abs(surface.Height) > MaximumWorldCoordinate || !Pair(surface.Slope, options.MaximumSlope)
            || !Pair(surface.DerivativeX, options.MaximumCurvature) || !Pair(surface.DerivativeZ, options.MaximumCurvature)
            || !FiniteVector(sunDirection) || MathF.Abs(sunDirection.LengthSquared() - 1) > .01f
            || !float.IsFinite(sunVisibility) || sunVisibility is < 0 or > 1 || !float.IsFinite(worldFootprint) || worldFootprint is < 0 or > MaximumWorldFootprint)
            throw new RenderContractException("WATER_CAUSTICS_INPUT");
        double eta = 1d / options.RefractiveIndex, depth = (double)surface.Height - receiverWorld.Y;
        var sun = D3.From(sunDirection); var ground = D3.From(receiverNormal); var r = new D3(-surface.Slope.X, 1, -surface.Slope.Y);
        var normal = r / r.Length; var incident = sun * -1;
        D3 Refract(D3 n) { double c = D3.Dot(n, incident); return incident * eta - n * (eta * c + Math.Sqrt(Math.Max(1 - eta * eta * (1 - c * c), 1e-6))); }
        var direction = Refract(normal); var flatDirection = Refract(new(0, 1, 0));
        D3 DirectionDerivative(Vector2 curvature)
        {
            var dr = new D3(-curvature.X, 0, -curvature.Y); var dn = (dr - normal * D3.Dot(normal, dr)) / r.Length;
            double c = D3.Dot(normal, incident), dc = D3.Dot(dn, incident), k = Math.Sqrt(Math.Max(1 - eta * eta * (1 - c * c), 1e-6));
            return normal * (-(eta + eta * eta * c / k) * dc) - dn * (eta * c + k);
        }
        (double X, double Z) Project(D3 d, D3 dd, double slope, double x, double z)
        {
            double denominator = Math.Min(D3.Dot(d, ground), -.001), path = -depth * ground.Y / denominator;
            double dt = -(D3.Dot(new(x, slope, z), ground) + path * D3.Dot(dd, ground)) / denominator;
            return (x + dd.X * path + d.X * dt, z + dd.Z * path + d.Z * dt);
        }
        var x = Project(direction, DirectionDerivative(surface.DerivativeX), surface.Slope.X, 1, 0);
        var z = Project(direction, DirectionDerivative(surface.DerivativeZ), surface.Slope.Y, 0, 1);
        var fx = Project(flatDirection, default, 0, 1, 0); var fz = Project(flatDirection, default, 0, 0, 1);
        double jacobian = x.X * z.Z - x.Z * z.X, flatJacobian = fx.X * fz.Z - fx.Z * fz.X;
        double pathLength = depth * ground.Y / Math.Max(-D3.Dot(direction, ground), .001), enhancement = 0;
        if (depth > 0 && depth < options.MaximumDepth && ground.Y > 0 && D3.Dot(direction, ground) < -.001
            && direction.Y < -.001 && D3.Dot(normal, sun) > 0)
        {
            double curvature = Math.Sqrt((double)surface.DerivativeX.LengthSquared() + surface.DerivativeZ.LengthSquared());
            double blur = (worldFootprint + depth * options.SunAngularRadius / Math.Max(-direction.Y, .05)) * curvature;
            double focus = Math.Max(Math.Abs(flatJacobian) / Math.Max(Math.Sqrt(jacobian * jacobian + blur * blur), .05) - 1, 0);
            static double Smooth(double low, double high, double value)
            { double t = Math.Clamp((value - low) / (high - low), 0, 1); return t * t * (3 - 2 * t); }
            enhancement = Math.Min(options.MaximumEnhancement, options.Strength * focus) * sunVisibility
                * Smooth(0, options.ContactFadeDepth, depth) * (1 - Smooth(options.DepthFadeStart, options.MaximumDepth, depth))
                * Smooth(.02, .12, sun.Y) * Math.Clamp(D3.Dot(ground, direction * -1), 0, 1) * Math.Exp(-options.Extinction * pathLength);
        }
        return new((float)enhancement, (float)jacobian, (float)flatJacobian, (float)pathLength, direction.Float);
    }
    private readonly record struct D3(double X, double Y, double Z)
    {
        internal static D3 From(Vector3 v) => new(v.X, v.Y, v.Z);
        internal double Length => Math.Sqrt(Dot(this, this));
        internal Vector3 Float => new((float)X, (float)Y, (float)Z);
        internal static double Dot(D3 a, D3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static D3 operator +(D3 a, D3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static D3 operator -(D3 a, D3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static D3 operator *(D3 a, double b) => new(a.X * b, a.Y * b, a.Z * b);
        public static D3 operator /(D3 a, double b) => new(a.X / b, a.Y / b, a.Z / b);
    }
}
