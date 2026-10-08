using System.Numerics;

namespace Engine.Rendering;

public sealed record ShaderAtmosphereSkyViewFrame(ShaderExpr<ShaderFloat3> Up, ShaderExpr<ShaderFloat3> SunTangent,
    ShaderExpr<ShaderFloat> AltitudeMetres, ShaderExpr<ShaderFloat> HorizonCosine);
public readonly record struct AtmosphereSkyViewFrame(Vector3 Up, Vector3 SunTangent, float AltitudeMetres, float HorizonCosine);
public sealed record ShaderAtmosphereSkyViewSample(ShaderExpr<ShaderFloat3> Radiance, ShaderExpr<ShaderBool> Valid);

/// <summary>Observer-centred, horizon-separated Sky grid. RGB is per-unit solar radiance; alpha is the exact ground-bank marker (0 or 1).
/// The solar disk is excluded. Four nearest taps are weighted only within the requested planet-occlusion class.</summary>
public static class AtmosphereSkyViewShader
{
    private static readonly ShaderSourceSpan Source = new("<AtmosphereSkyViewShader>");
    private const string NaN = "asfloat(2143289344)";
    public static void ValidateExtent(int width, int height)
    {
        if (width is < 8 or > 512 || height is < 8 or > 512 || height % 2 != 0)
            throw new RenderContractException("ATMOSPHERE_SKY_VIEW_EXTENT");
    }

    public static ShaderAtmosphereSkyViewFrame Frame(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> eye,
        AtmosphereModel model, ShaderAtmosphereGpuFrame frame)
    {
        ArgumentNullException.ThrowIfNull(g); ArgumentNullException.ThrowIfNull(model);
        Native(g, "skyViewUp", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("reference", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
             new("R", ShaderValueType.Float), new("h", ShaderValueType.Float), new("scale", ShaderValueType.Float)],
            "normalize(float3((eye.x-reference.x)*scale,R+h+(eye.y-reference.y)*scale,(eye.z-reference.z)*scale))");
        var up = g.Call<ShaderFloat3>("skyViewUp", Source, ShaderValue.From(eye), ShaderValue.From(frame.ReferenceWorldPosition),
            ShaderValue.From(g.Constant(model.Parameters.PlanetRadiusMetres)), ShaderValue.From(frame.ObserverAltitudeMetres),
            ShaderValue.From(g.Constant(model.Parameters.MetresPerWorldUnit)));
        const string tangent = "(sun-up*dot(sun,up))";
        Native(g, "skyViewSunTangent", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("up", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("sun", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "normalize(dot(" + tangent + "," + tangent + ")>1e-10?" + tangent + ":cross(up,abs(up.y)<0.9?float3(0,1,0):float3(1,0,0)))");
        var solarTangent = g.Call<ShaderFloat3>("skyViewSunTangent", Source, ShaderValue.From(up), ShaderValue.From(frame.SunDirection));
        var height = AtmosphereGpuShader.Altitude(g, eye, model, frame);
        Native(g, "skyViewHorizon", ShaderValueType.Float, ShaderSemantic.None,
            [new("h", ShaderValueType.Float), new("R", ShaderValueType.Float), new("H", ShaderValueType.Float)],
            "((asuint(h)&2139095040)!=2139095040&&h>=0.0&&h<=H?-sqrt(h*(2.0*R+h))/(R+h):" + NaN + ")");
        var horizon = g.Call<ShaderFloat>("skyViewHorizon", Source, ShaderValue.From(height),
            ShaderValue.From(g.Constant(model.Parameters.PlanetRadiusMetres)),
            ShaderValue.From(g.Constant(model.Parameters.AtmosphereRadiusMetres - model.Parameters.PlanetRadiusMetres)));
        return new(up, solarTangent, height, horizon);
    }

    public static ShaderExpr<ShaderFloat3> Direction(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> uv,
        ShaderAtmosphereSkyViewFrame frame, int width, int height)
    {
        ValidateExtent(width, height);
        const string row = "(uv.y*extent.y-0.5)", half = "(extent.y*0.5)", angle = "acos(horizon)";
        string v = "(" + row + "<" + half + "?" + row + ":" + row + "-" + half + ")/(" + half + "-1.0)";
        string theta = "(" + row + "<" + half + "?" + angle + "*(1.0-pow(1.0-(" + v + "),2.0)):"
            + angle + "+(3.141592653589793-" + angle + ")*pow(" + v + ",2.0))";
        string phi = "(3.141592653589793*pow((uv.x*extent.x-0.5)/(extent.x-1.0),2.0))";
        Native(g, "skyViewAngles", ShaderValueType.Float2, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("extent", ShaderValueType.Float2), new("horizon", ShaderValueType.Float)],
            "(all((asuint(uv)&2139095040)!=2139095040)&&all(uv>=0.0)&&all(uv<=1.0)?float2(" + theta + "," + phi + "):float2(" + NaN + "))");
        var angles = g.Call<ShaderFloat2>("skyViewAngles", Source, ShaderValue.From(uv),
            ShaderValue.From(g.Constant(new Vector2(width, height))), ShaderValue.From(frame.HorizonCosine));
        const string mu = "(uv.y>=0.5?min(horizon-1e-6,cos(angles.x)):max(horizon+1e-6,cos(angles.x)))";
        Native(g, "skyViewDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("angles", ShaderValueType.Float2), new("uv", ShaderValueType.Float2), new("up", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("tangent", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("horizon", ShaderValueType.Float)],
            "normalize(up*" + mu + "+sqrt(max(0.0,1.0-" + mu + "*" + mu
            + "))*(tangent*cos(angles.y)+cross(up,tangent)*sin(angles.y)))");
        // Both banks approach the tangent from their own planet-occlusion class.
        return g.Call<ShaderFloat3>("skyViewDirection", Source, ShaderValue.From(angles), ShaderValue.From(uv),
            ShaderValue.From(frame.Up), ShaderValue.From(frame.SunTangent), ShaderValue.From(frame.HorizonCosine));
    }

    public static ShaderExpr<ShaderFloat4> Record(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> radiance, ShaderExpr<ShaderFloat2> uv)
    {
        Native(g, "skyViewRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("radiance", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("uv", ShaderValueType.Float2)],
            "(all((asuint(radiance)&2139095040)!=2139095040)&&all(radiance>=0.0)?float4(radiance,uv.y>=0.5?1.0:0.0):float4(" + NaN + "))");
        return g.Call<ShaderFloat4>("skyViewRecord", Source, ShaderValue.From(radiance), ShaderValue.From(uv));
    }

    public static ShaderAtmosphereSkyViewSample Sample(ShaderGraphBuilder g, ShaderSampled2D sky,
        ShaderExpr<ShaderFloat3> direction, ShaderAtmosphereSkyViewFrame frame, int width, int height)
    {
        ValidateExtent(width, height);
        const string mu = "clamp(dot(direction,up),-1.0,1.0)", angle = "acos(horizon)", theta = "acos(" + mu + ")";
        string cosPhi = "(dot(direction,tangent)/sqrt(max(1e-20,1.0-" + mu + "*" + mu + ")))";
        string x = "sqrt(acos(clamp(" + cosPhi + ",-1.0,1.0))/3.141592653589793)*(extent.x-1.0)";
        string y = "(" + mu + "<horizon?extent.y*0.5+sqrt(max(0.0,(" + theta + "-" + angle + ")/(3.141592653589793-" + angle + ")))*(extent.y*0.5-1.0):"
            + "(1.0-sqrt(max(0.0,1.0-" + theta + "/" + angle + ")))*(extent.y*0.5-1.0))";
        Native(g, "skyViewCoordinate", ShaderValueType.Float2, ShaderSemantic.None,
            [new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("up", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("tangent", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("horizon", ShaderValueType.Float), new("extent", ShaderValueType.Float2)],
            "(all((asuint(direction)&2139095040)!=2139095040)&&abs(dot(direction,direction)-1.0)<=0.0001?float2(" + x + "," + y + "):float2(" + NaN + "))");
        var extent = g.Constant(new Vector2(width, height));
        var coordinate = g.Call<ShaderFloat2>("skyViewCoordinate", Source, ShaderValue.From(direction), ShaderValue.From(frame.Up),
            ShaderValue.From(frame.SunTangent), ShaderValue.From(frame.HorizonCosine), ShaderValue.From(extent));
        Native(g, "skyViewTap", ShaderValueType.Float2, ShaderSemantic.None,
            [new("q", ShaderValueType.Float2), new("offset", ShaderValueType.Float2), new("extent", ShaderValueType.Float2)],
            "(clamp(floor(q)+offset,float2(0),extent-1.0)+0.5)/extent");
        Native(g, "skyViewWeight", ShaderValueType.Float, ShaderSemantic.None,
            [new("q", ShaderValueType.Float2), new("offset", ShaderValueType.Float2), new("extent", ShaderValueType.Float2), new("sample", ShaderValueType.Float4)],
            "(all((asuint(sample)&2139095040)!=2139095040)&&all(sample.xyz>=0.0)&&(sample.w==0.0||sample.w==1.0)?"
            + "(sample.w!=(q.y>=extent.y*0.5?1.0:0.0)?0.0:lerp(1.0-frac(q.x),frac(q.x),offset.x)*lerp(1.0-frac(q.y),frac(q.y),offset.y)):" + NaN + ")");
        var sum = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor); var total = g.Constant(0f);
        for (int dy = 0; dy < 2; dy++) for (int dx = 0; dx < 2; dx++)
        {
            var offset = g.Constant(new Vector2(dx, dy));
            var tap = g.Call<ShaderFloat2>("skyViewTap", Source, ShaderValue.From(coordinate), ShaderValue.From(offset), ShaderValue.From(extent));
            var sample = g.Sample(sky, tap, g.Constant(0f));
            var weight = g.Call<ShaderFloat>("skyViewWeight", Source, ShaderValue.From(coordinate), ShaderValue.From(offset), ShaderValue.From(extent), ShaderValue.From(sample));
            sum = g.Add(sum, g.Scale(VolumeFogShader.LinearRadiance(g, g.Rgb(sample)), weight)); total = g.Add(total, weight);
        }
        var valid = g.Less(g.Constant(1e-8f), total);
        return new(g.Select(valid, g.Scale(sum, g.Divide(g.Constant(1f), g.Max(total, g.Constant(1e-8f)))),
            g.Constant(Vector3.Zero, ShaderSemantic.LinearColor)), valid);
    }

    /// <summary>Double geometry reference for mapping tests and explicit author diagnostics; performs no atmosphere integration.</summary>
    public static AtmosphereSkyViewFrame ReferenceFrame(AtmosphereModel model, Vector3 eye, Vector3 reference)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!RenderMath.Finite(eye) || !RenderMath.Finite(reference)) throw new RenderContractException("ATMOSPHERE_SKY_VIEW_POSITION");
        var p = model.Parameters;
        double dx = ((double)eye.X - reference.X) * p.MetresPerWorldUnit;
        double dy = ((double)eye.Y - reference.Y) * p.MetresPerWorldUnit;
        double dz = ((double)eye.Z - reference.Z) * p.MetresPerWorldUnit;
        double radius = (double)p.PlanetRadiusMetres + p.ObserverAltitudeMetres;
        double x = dx, y = radius + dy, z = dz, length = Math.Sqrt(x * x + y * y + z * z);
        double altitude = p.ObserverAltitudeMetres + (2d * radius * dy + dx * dx + dy * dy + dz * dz) / (length + radius);
        if (!double.IsFinite(altitude) || length <= 0d || altitude < 0d || altitude > (double)p.AtmosphereRadiusMetres - p.PlanetRadiusMetres)
            throw new RenderContractException("ATMOSPHERE_SKY_VIEW_ALTITUDE");
        Vector3 up = Vector3.Normalize(new Vector3((float)(x / length), (float)(y / length), (float)(z / length)));
        Vector3 tangent = p.SunDirection - up * Vector3.Dot(p.SunDirection, up);
        tangent = Vector3.Normalize(tangent.LengthSquared() > 1e-10f ? tangent : Vector3.Cross(up, MathF.Abs(up.Y) < .9f ? Vector3.UnitY : Vector3.UnitX));
        float horizon = (float)(-Math.Sqrt(altitude * (2d * p.PlanetRadiusMetres + altitude)) / (p.PlanetRadiusMetres + altitude));
        return new(up, tangent, (float)altitude, horizon);
    }

    public static Vector3 ReferenceDirection(AtmosphereSkyViewFrame frame, int x, int y, int width, int height)
    {
        ValidateExtent(width, height); ValidateFrame(frame);
        if ((uint)x >= (uint)width || (uint)y >= (uint)height) throw new RenderContractException("ATMOSPHERE_SKY_VIEW_TEXEL");
        double angle = Math.Acos(frame.HorizonCosine), v = (y % (height / 2)) / (double)(height / 2 - 1);
        double theta = y < height / 2 ? angle * (1d - (1d - v) * (1d - v)) : angle + (Math.PI - angle) * v * v;
        double mu = y < height / 2 ? Math.Max(frame.HorizonCosine + 1e-6, Math.Cos(theta)) : Math.Min(frame.HorizonCosine - 1e-6, Math.Cos(theta));
        double phi = Math.PI * x * x / ((double)(width - 1) * (width - 1));
        return Vector3.Normalize(frame.Up * (float)mu + (frame.SunTangent * (float)Math.Cos(phi)
            + Vector3.Cross(frame.Up, frame.SunTangent) * (float)Math.Sin(phi)) * (float)Math.Sqrt(Math.Max(0d, 1d - mu * mu)));
    }

    public static Vector2 ReferenceCoordinate(AtmosphereSkyViewFrame frame, Vector3 direction, int width, int height)
    {
        ValidateExtent(width, height); ValidateFrame(frame);
        if (!RenderMath.Finite(direction) || MathF.Abs(direction.LengthSquared() - 1f) > .0001f)
            throw new RenderContractException("ATMOSPHERE_SKY_VIEW_DIRECTION");
        double mu = Math.Clamp(Vector3.Dot(direction, frame.Up), -1d, 1d), angle = Math.Acos(frame.HorizonCosine), theta = Math.Acos(mu);
        double phi = Math.Acos(Math.Clamp(Vector3.Dot(direction, frame.SunTangent) / Math.Sqrt(Math.Max(1e-20, 1d - mu * mu)), -1d, 1d));
        double y = mu < frame.HorizonCosine ? height * .5d + Math.Sqrt(Math.Max(0d, (theta - angle) / (Math.PI - angle))) * (height * .5d - 1d)
            : (1d - Math.Sqrt(Math.Max(0d, 1d - theta / angle))) * (height * .5d - 1d);
        return new((float)(Math.Sqrt(phi / Math.PI) * (width - 1)), (float)y);
    }

    private static void ValidateFrame(AtmosphereSkyViewFrame frame)
    {
        if (!RenderMath.Finite(frame.Up) || !RenderMath.Finite(frame.SunTangent)
            || MathF.Abs(frame.Up.LengthSquared() - 1f) > .0001f || MathF.Abs(frame.SunTangent.LengthSquared() - 1f) > .0001f
            || MathF.Abs(Vector3.Dot(frame.Up, frame.SunTangent)) > .0001f || !float.IsFinite(frame.AltitudeMetres) || frame.AltitudeMetres < 0f
            || !float.IsFinite(frame.HorizonCosine) || frame.HorizonCosine is < -1f or > 0f)
            throw new RenderContractException("ATMOSPHERE_SKY_VIEW_FRAME");
    }

    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => g.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"]) { Source = Source });
}
