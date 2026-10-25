using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Fixed closed shells evaluated from witnessed, same-frame water anchors.
/// This authors a small visual breaker group; it does not approximate FFT on the CPU,
/// solve fluid fracture, or infer a launch that was not captured by the GPU state pass.</summary>
internal static class BreakerFoamGeometry
{
    internal const string MeshId = "breaker-foam";
    internal const string InstanceId = "breaker-foam-front";
    internal const int GroupCount = 8, BodySlots = 9, BodyElements = 6;
    internal const int AttachedShells = BodySlots * BodyElements;
    internal const int PartsPerGroup = AttachedShells + 4, Sides = 12, Rings = 6;
    internal const int VerticesPerPart = Sides * Rings;
    internal const int VerticesPerGroup = PartsPerGroup * VerticesPerPart;
    internal const int RecordsPerGroup = VerticesPerGroup * 2;
    internal const int VertexCount = GroupCount * PartsPerGroup * VerticesPerPart;
    internal const int IndicesPerPart = (Rings - 1) * Sides * 6 + (Sides - 2) * 6;
    internal const int IndexCount = GroupCount * PartsPerGroup * IndicesPerPart;
    internal const float Gravity = 9.81f, MaximumFlightSeconds = .7f;
    internal const float MaximumBodyPeerSpan = .65f;
    internal static readonly RenderBufferExtent StreamExtent = new(256, 261);
    internal static readonly RenderBufferExtent PreviousWorldExtent = new(128, 261);

    private const string LayoutTableExpression =
        "slot<1.0||slot>=9.0?float4(0.0,0.0,1.0,0.0):"
        + "(slot<2.0?float4(-0.45,-0.10,0.88,-0.025):"
        + "(slot<3.0?float4(-0.15,-0.35,0.79,0.030):"
        + "(slot<4.0?float4(0.22,-0.18,1.12,0.075):"
        + "(slot<5.0?float4(0.48,0.12,0.86,0.120):"
        + "(slot<6.0?float4(-0.32,0.22,1.08,0.020):"
        + "(slot<7.0?float4(0.02,0.31,0.82,0.095):"
        + "(slot<8.0?float4(0.37,0.37,0.96,0.160):float4(0.04,-0.53,0.75,0.050))))))))";
    private static readonly float[] AnchorXs = [-7.9f, -6.45f, -5.30f, -3.65f, -2.20f, -1f, .5f, 1.60f];
    private static readonly int[] BirthOrder = [0, 3, 6, 1, 4, 7, 2, 5];
    private const string GroupSeedExpression =
        "group<1.0?0.17:(group<2.0?0.61:(group<3.0?0.34:(group<4.0?0.89:(group<5.0?0.46:(group<6.0?0.73:(group<7.0?0.28:0.95))))))";

    private static string BodySeedExpression(string group, string site)
        => "(" + site + "<1.0?(" + GroupSeedExpression.Replace("group", group, StringComparison.Ordinal)
            + "):frac(sin((" + group + "*13.0+" + site + ")*14.013+5.11)*53279.19))";

    // Long conditional tables must not reach Cook with unmatched parentheses.
    // This checks delimiter balance only; actual Slang validation still belongs to Cook.
    private static string CheckedExpression(string expression)
    {
        int depth = 0;
        foreach (char value in expression)
        {
            if (value == '(') depth++;
            else if (value == ')' && --depth < 0)
                throw new InvalidOperationException("BREAKER_FOAM_NATIVE_PARENTHESES");
        }
        if (depth != 0) throw new InvalidOperationException("BREAKER_FOAM_NATIVE_PARENTHESES");
        return expression;
    }

    private static void EnsureIdentity(RenderShaderBuilder b)
    {
        var g = b.Graph;
        void Native(string name, ShaderValueType type, ShaderNativeParameter[] parameters, string expression)
            => g.EnsureNative(new(name, type, ShaderSemantic.None, parameters, CheckedExpression(expression),
                [ShaderStage.Compute], ["float32"]) { Source = new("<BreakerFoamGeometry>", Symbol: name) });
        Native("breakerFoamTemplate", ShaderValueType.Float4, [new("i", ShaderValueType.Float)],
            "float4(floor((i-floor(i/72.0)*72.0)/12.0)/5.0,cos((i-floor(i/12.0)*12.0)*0.5235987755982988),sin((i-floor(i/12.0)*12.0)*0.5235987755982988),floor(i/72.0))");
        const string group = "floor(shell/58.0)";
        const string slot = "(shell-floor(shell/58.0)*58.0)";
        string site = "(" + slot + "<54.0?floor(" + slot + "/6.0):0.0)";
        Native("breakerFoamIdentity", ShaderValueType.Float4, [new("shell", ShaderValueType.Float)],
            "float4(" + group + ",(" + slot + "<54.0?0.0:" + slot + "-53.0),"
            + BodySeedExpression(group, site) + ","
            + "0.62+0.06*frac(sin(" + group + "*12.9898+4.1)*43758.5453))");
    }

    private static void EnsureBodyAddress(RenderShaderBuilder b)
    {
        const string slot = "(shell-floor(shell/58.0)*58.0)";
        string site = "(" + slot + "<54.0?floor(" + slot + "/6.0):0.0)";
        b.Graph.EnsureNative(new("breakerFoamBodyAddress", ShaderValueType.Float4, ShaderSemantic.None,
            [new("shell", ShaderValueType.Float)], CheckedExpression("float4(" + site + ",(" + slot
            + "<54.0?" + slot + "-floor(" + slot + "/6.0)*6.0:0.0),0.0,0.0)"),
            [ShaderStage.Compute], ["float32"]) { Source = new("<BreakerFoamGeometry>", Symbol: "breakerFoamBodyAddress") });
    }

    // Reuse the existing layout declaration for packed cap data. Signal already has
    // 32 native declarations; more cap families must not add another native/resource.
    // Query slot9 returns cap centre/count/axisCos; slot10 dimensions/axisSin.
    // Distinct fractional seed phases vary position, size and axis independently.
    private static string BubbleLayoutExpression()
    {
        const string x = "((cap<0.5?-0.052:(cap<1.5?0.051:(cap<2.5?0.019:-0.068)))+0.018*(frac(seed*19.73+cap*0.618)-0.5))";
        const string q = "((cap<0.5?-0.018:(cap<1.5?-0.039:(cap<2.5?0.057:0.048)))+0.018*(frac(seed*43.19+cap*0.731)-0.5))";
        const string angle = "seed*6.28318530718";
        const string count = "(seed<0.24?2.0:(seed<0.60?3.0:4.0))";
        string point = "float4(" + x + "*cos(" + angle + ")-" + q + "*sin(" + angle + "),"
            + x + "*sin(" + angle + ")+" + q + "*cos(" + angle + ")," + count + ",cos(seed*6.28318530718+cap*0.73))";
        const string dimensions = "float4((cap<0.5?1.0:(cap<1.5?0.86:(cap<2.5?0.74:0.64)))*(0.118+0.048*frac(seed*31.97+cap*0.417)),"
            + "0.116+0.040*frac(seed*47.11+cap*0.733),0.044+0.028*frac(seed*61.43+cap*0.283),sin(seed*6.28318530718+cap*0.73))";
        return "slot<9.0?(" + LayoutTableExpression + "):(slot<9.5?" + point + ":" + dimensions + ")";
    }

    private static void EnsureLayout(RenderShaderBuilder b)
        => b.Graph.EnsureNative(new("breakerFoamLayoutTable", ShaderValueType.Float4, ShaderSemantic.None,
            [new("slot", ShaderValueType.Float), new("cap", ShaderValueType.Float), new("seed", ShaderValueType.Float)],
            CheckedExpression(BubbleLayoutExpression()), [ShaderStage.Compute], ["float32"])
            { Source = new("<BreakerFoamGeometry>", Symbol: "breakerFoamLayoutTable") });

    private static ShaderExpr<ShaderFloat> SelectGroup(RenderShaderBuilder b, ShaderExpr<ShaderFloat> group, float[] values)
    {
        var g = b.Graph; var value = g.Constant(values[GroupCount - 1]);
        for (int i = GroupCount - 2; i >= 0; i--)
            value = g.Select(g.Less(group, g.Constant(i + .5f)), g.Constant(values[i]), value);
        return value;
    }

    public static ShaderExpr<ShaderFloat> GroupAnchorX(RenderShaderBuilder b, ShaderExpr<ShaderFloat> group)
        => SelectGroup(b, group, AnchorXs);

    public static ShaderExpr<ShaderFloat> BirthPhase(RenderShaderBuilder b, ShaderExpr<ShaderFloat> group)
    {
        var g = b.Graph;
        var permutation = new float[GroupCount];
        for (int i = 0; i < GroupCount; i++) permutation[i] = BirthOrder[i];
        return g.Add(g.Constant(3f), g.Scale(SelectGroup(b, group, permutation), g.Constant(.075f)));
    }

    private static (ShaderExpr<ShaderFloat> OffsetX, ShaderExpr<ShaderFloat> OffsetQ,
        ShaderExpr<ShaderFloat> Size, ShaderExpr<ShaderFloat> BirthOffset)
        TransformLayout(RenderShaderBuilder b, ShaderExpr<ShaderFloat> group, ShaderExpr<ShaderFloat4> table)
    {
        var g = b.Graph; var family = SelectGroup(b, group, [0, 1, 2, 0, 1, 2, 0, 1]);
        var first = g.Less(family, g.Constant(.5f)); var third = g.Less(g.Constant(1.5f), family);
        var x = g.Component(table, 0); var q = g.Component(table, 1);
        var dx = g.Multiply(x, g.Select(first, g.Constant(1f), g.Select(third, g.Constant(.83f), g.Constant(-.92f))));
        var dq = g.Add(g.Multiply(q, g.Select(third, g.Constant(-.82f), g.Constant(1f))),
            g.Multiply(x, g.Select(third, g.Constant(.22f), g.Constant(0f))));
        var birth = g.Multiply(g.Component(table, 3), g.Select(first, g.Constant(1f),
            g.Select(third, g.Constant(1.12f), g.Constant(.72f))));
        return (dx, dq, g.Component(table, 2), birth);
    }

    private static ShaderExpr<ShaderFloat4> Identity(RenderShaderBuilder b, ShaderExpr<ShaderFloat> index)
    {
        EnsureIdentity(b);
        var template = b.Graph.Call<ShaderFloat4>("breakerFoamTemplate", null, ShaderValue.From(index));
        return b.Graph.Call<ShaderFloat4>("breakerFoamIdentity", null,
            ShaderValue.From(b.Graph.Component(template, 3)));
    }

    public static ShaderExpr<ShaderFloat> GroupIndex(RenderShaderBuilder b, ShaderExpr<ShaderFloat> index)
        => b.Graph.Component(Identity(b, index), 0);

    /// <summary>Each of nine body sites owns six shells (kind0); neck54/55 are kind1/2,
    /// child56/57 are kind3/4. This numeric kind contract is independent of mesh count.</summary>
    public static ShaderExpr<ShaderFloat> PartKind(RenderShaderBuilder b, ShaderExpr<ShaderFloat> index)
        => b.Graph.Component(Identity(b, index), 1);

    /// <summary>Shared authoring placement contract. The caller samples each body slot's
    /// own final water triangle at central REST X+OffsetX and CrestPath(X)+baseQ+OffsetQ.
    /// Size scales that body's shell; BirthOffset is applied to its own life and Motion.
    /// Central body and all neck/child slots return (0,0,1,0).</summary>
    public static (ShaderExpr<ShaderFloat> OffsetX, ShaderExpr<ShaderFloat> OffsetQ,
        ShaderExpr<ShaderFloat> Size, ShaderExpr<ShaderFloat> BirthOffset)
        LocalLayout(RenderShaderBuilder b, ShaderExpr<ShaderFloat> index)
    {
        var g = b.Graph; var identity = Identity(b, index); var group = g.Component(identity, 0);
        EnsureLayout(b); EnsureBodyAddress(b);
        var template = g.Call<ShaderFloat4>("breakerFoamTemplate", null, ShaderValue.From(index));
        var address = g.Call<ShaderFloat4>("breakerFoamBodyAddress", null,
            ShaderValue.From(g.Component(template, 3)));
        var table = g.Call<ShaderFloat4>("breakerFoamLayoutTable", null,
            ShaderValue.From(g.Component(address, 0)), ShaderValue.From(g.Constant(0f)), ShaderValue.From(g.Constant(0f)));
        return TransformLayout(b, group, table);
    }

    private static (ShaderExpr<ShaderFloat> X, ShaderExpr<ShaderFloat> Q, ShaderExpr<ShaderFloat> Count, ShaderExpr<ShaderFloat> AxisCos)
        BubblePoint(RenderShaderBuilder b, ShaderExpr<ShaderFloat> cap, ShaderExpr<ShaderFloat> seed)
    {
        EnsureLayout(b); var g = b.Graph;
        var point = g.Call<ShaderFloat4>("breakerFoamLayoutTable", null,
            ShaderValue.From(g.Constant(9f)), ShaderValue.From(cap), ShaderValue.From(seed));
        return (g.Component(point, 0), g.Component(point, 1), g.Component(point, 2), g.Component(point, 3));
    }

    private static (ShaderExpr<ShaderFloat> Length, ShaderExpr<ShaderFloat> Width,
        ShaderExpr<ShaderFloat> Height, ShaderExpr<ShaderFloat> AxisSin)
        BubbleDimensions(RenderShaderBuilder b, ShaderExpr<ShaderFloat> cap, ShaderExpr<ShaderFloat> seed)
    {
        EnsureLayout(b); var g = b.Graph;
        var size = g.Call<ShaderFloat4>("breakerFoamLayoutTable", null,
            ShaderValue.From(g.Constant(10f)), ShaderValue.From(cap), ShaderValue.From(seed));
        return (g.Component(size, 0), g.Component(size, 1), g.Component(size, 2), g.Component(size, 3));
    }

    // Crest shells retain their two unequal shoulders. A wash cap uses a single
    // regularized round section with a gentle seeded skew: six axial rings cannot
    // resolve two deep saddles without a stone-like polygonal silhouette. Shape
    // uses the exact product derivative; nominal active REST support is unchanged.
    private static (ShaderExpr<ShaderFloat> Width,ShaderExpr<ShaderFloat> WidthDerivative,
        ShaderExpr<ShaderFloat> Height,ShaderExpr<ShaderFloat> HeightDerivative,
        ShaderExpr<ShaderFloat> Bend,ShaderExpr<ShaderFloat> BendDerivative) CellProfile(
        RenderShaderBuilder b,ShaderExpr<ShaderFloat> u,ShaderExpr<ShaderFloat> seed,
        ShaderExpr<ShaderFloat>? washMode=null)
    {
        var g=b.Graph;ShaderExpr<ShaderFloat> F(float x)=>g.Constant(x);
        ShaderExpr<ShaderFloat> Scale(ShaderExpr<ShaderFloat> x,float a)=>g.Scale(x,F(a));
        (ShaderExpr<ShaderFloat> V,ShaderExpr<ShaderFloat> D) Bell(float center,float radius,float shift)
        {
            var t=g.Divide(g.Subtract(u,g.Add(F(center),Scale(seed,shift))),F(radius));
            var h=g.Max(g.Subtract(F(1),g.Multiply(t,t)),F(0));var h2=g.Multiply(h,h);
            return(g.Multiply(h2,h),Scale(g.Multiply(t,h2),-6/radius));
        }
        var a=Bell(.22f,.27f,.11f);var c=Bell(.75f,.25f,-.09f);
        var arch=Scale(g.Multiply(u,g.Subtract(F(1),u)),4);
        var archD=g.Subtract(F(4),Scale(u,8));
        var root=g.Pow(g.Add(arch,F(.0064f)),F(.5f));
        var round=g.Subtract(root,F(.08f));var roundD=Scale(g.Divide(archD,root),.5f);
        var widthMix=g.Add(F(.52f),g.Add(Scale(a.V,.36f),Scale(c.V,.22f)));
        var widthMixD=g.Add(Scale(a.D,.36f),Scale(c.D,.22f));
        // Active REST support keeps the original 1.0-bounded height mix. Wash
        // uses two lower unequal shoulders and a deeper saddle, with the same du.
        var heightMix=g.Add(F(.70f),g.Add(Scale(a.V,.21f),Scale(c.V,.09f)));
        var heightMixD=g.Add(Scale(a.D,.21f),Scale(c.D,.09f));
        if(washMode.HasValue)
        {
            var wash=g.Less(F(.5f),washMode.Value);
            var bias=Scale(g.Subtract(seed,F(.5f)),.16f);
            var washSkew=g.Multiply(bias,g.Subtract(Scale(u,2),F(1)));
            widthMix=g.Select(wash,g.Add(F(.96f),washSkew),widthMix);
            widthMixD=g.Select(wash,Scale(bias,2),widthMixD);
            heightMix=g.Select(wash,g.Subtract(F(.94f),washSkew),heightMix);
            heightMixD=g.Select(wash,Scale(bias,-2),heightMixD);
        }
        var width=Scale(g.Multiply(round,widthMix),1/1.10f);
        var widthD=Scale(g.Add(g.Multiply(roundD,widthMix),g.Multiply(round,widthMixD)),1/1.10f);
        var height=g.Multiply(round,heightMix);
        var heightD=g.Add(g.Multiply(roundD,heightMix),g.Multiply(round,heightMixD));
        var bow=g.Subtract(Scale(seed,.024f),F(.012f));
        var skew=g.Add(F(.75f),Scale(u,.5f));
        return(width,widthD,height,heightD,g.Multiply(bow,g.Multiply(arch,skew)),
            g.Multiply(bow,g.Add(g.Multiply(archD,skew),Scale(arch,.5f))));
    }

    private static ShaderExpr<ShaderFloat> BodyKeep(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat> age, ShaderExpr<ShaderFloat> element, ShaderExpr<ShaderFloat> seed,
        ShaderExpr<ShaderFloat> capCount)
    {
        var g = b.Graph; ShaderExpr<ShaderFloat> F(float n) => g.Constant(n);
        var cap = g.Less(element, g.Subtract(capCount, F(.5f)));
        var beginning = g.Select(cap,
            g.Add(g.Add(F(1.07f), g.Scale(seed, F(.19f))), g.Scale(element, F(.055f))),
            g.Add(g.Add(F(.72f), g.Scale(seed, F(.26f))), g.Scale(g.Subtract(element, capCount), F(.09f))));
        var t = g.Saturate(g.Divide(g.Subtract(age, beginning), F(.34f)));
        return g.Subtract(F(1), g.Multiply(g.Multiply(t, t), g.Subtract(F(3), g.Scale(t, F(2)))));
    }

    /// <summary>Pre-landing child centre shared by the state pass and Shape. It is a
    /// trajectory reference point, not a proof of the complete shell's first contact.
    /// kind is 3 or 4; all arguments/result use numerical Generated semantics.</summary>
    public static ShaderExpr<ShaderFloat3> ChildCenter(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat> group, ShaderExpr<ShaderFloat> kind,
        ShaderExpr<ShaderFloat> age, ShaderExpr<ShaderFloat> life,
        ShaderExpr<ShaderFloat3> anchorPosition, ShaderExpr<ShaderFloat3> anchorNormal,
        ShaderExpr<ShaderFloat3> detachPosition, ShaderExpr<ShaderFloat3> detachVelocity,
        ShaderExpr<ShaderFloat3> detachNormal)
    {
        ArgumentNullException.ThrowIfNull(b);
        if (b.Kind != RenderShaderKind.Compute || group.Semantic != ShaderSemantic.None
            || kind.Semantic != ShaderSemantic.None || age.Semantic != ShaderSemantic.None
            || life.Semantic != ShaderSemantic.None || anchorPosition.Semantic != ShaderSemantic.None
            || anchorNormal.Semantic != ShaderSemantic.None || detachPosition.Semantic != ShaderSemantic.None
            || detachVelocity.Semantic != ShaderSemantic.None || detachNormal.Semantic != ShaderSemantic.None)
            throw new InvalidOperationException("BREAKER_CHILD_NUMERICAL_COMPUTE_REQUIRED");
        var g = b.Graph; EnsureIdentity(b);
        var identity = g.Call<ShaderFloat4>("breakerFoamIdentity", null,
            ShaderValue.From(g.Scale(group, g.Constant((float)PartsPerGroup))));
        var seed = g.Component(identity, 2); var detachAge = g.Component(identity, 3);
        var xAxis = g.Constant(Vector3.UnitX); var yAxis = g.Constant(Vector3.UnitY); var zAxis = g.Constant(Vector3.UnitZ);
        ShaderExpr<ShaderFloat> F(float v) => g.Constant(v);
        ShaderExpr<ShaderFloat3> Unit(ShaderExpr<ShaderFloat3> v, ShaderExpr<ShaderFloat3> fallback)
        {
            var square = g.Dot(v, v);
            return g.Select(g.Less(F(1e-10f), square), g.Scale(v, g.Pow(g.Max(square, F(1e-10f)), F(-.5f))), fallback);
        }
        ShaderExpr<ShaderFloat3> Cross(ShaderExpr<ShaderFloat3> a, ShaderExpr<ShaderFloat3> c)
        {
            var ax = g.Dot(a, xAxis); var ay = g.Dot(a, yAxis); var az = g.Dot(a, zAxis);
            var cx = g.Dot(c, xAxis); var cy = g.Dot(c, yAxis); var cz = g.Dot(c, zAxis);
            return g.Add(g.Add(g.Scale(xAxis, g.Subtract(g.Multiply(ay, cz), g.Multiply(az, cy))),
                g.Scale(yAxis, g.Subtract(g.Multiply(az, cx), g.Multiply(ax, cz)))),
                g.Scale(zAxis, g.Subtract(g.Multiply(ax, cy), g.Multiply(ay, cx))));
        }
        (ShaderExpr<ShaderFloat3> N, ShaderExpr<ShaderFloat3> T, ShaderExpr<ShaderFloat3> A)
            Frame(ShaderExpr<ShaderFloat3> normal)
        {
            var n = Unit(normal, yAxis);
            var projectedX = g.Subtract(xAxis, g.Scale(n, g.Dot(n, xAxis)));
            var projectedZ = g.Subtract(zAxis, g.Scale(n, g.Dot(n, zAxis)));
            var t = Unit(g.Select(g.Less(F(1e-6f), g.Dot(projectedX, projectedX)), projectedX, projectedZ), xAxis);
            return (n, t, Unit(Cross(t, n), zAxis));
        }
        var live = g.Saturate(life); var side = g.Select(g.Less(kind, F(3.5f)), F(-1), F(1));
        var fullLength = g.Add(g.Scale(seed, F(.24f)), F(.42f));
        var length = g.Add(g.Multiply(fullLength, live), F(.04f));
        var reach = g.Saturate(g.Divide(g.Subtract(age, F(.32f)), g.Subtract(detachAge, F(.32f))));
        reach = g.Multiply(g.Multiply(reach, reach), g.Subtract(F(3), g.Scale(reach, F(2))));
        ShaderExpr<ShaderFloat3> Offset(
            (ShaderExpr<ShaderFloat3> N, ShaderExpr<ShaderFloat3> T, ShaderExpr<ShaderFloat3> A) frame,
            ShaderExpr<ShaderFloat> r, ShaderExpr<ShaderFloat> extent, ShaderExpr<ShaderFloat> grow)
            => g.Add(g.Scale(frame.T, g.Multiply(g.Multiply(extent, side), g.Add(g.Scale(r, F(.045f)), F(.18f)))),
                g.Add(g.Scale(frame.A, g.Multiply(side, g.Multiply(g.Multiply(g.Add(g.Scale(seed, F(.09f)), F(.14f)), r), grow))),
                    g.Scale(frame.N, g.Multiply(g.Add(g.Multiply(g.Add(g.Scale(seed, F(.035f)), F(.04f)), r), F(.025f)), grow))));
        var attached = g.Add(anchorPosition, Offset(Frame(anchorNormal), reach, length, live));
        var flight = g.Min(g.Max(g.Subtract(age, detachAge), F(0)), F(MaximumFlightSeconds));
        var detached = g.Add(g.Add(detachPosition, Offset(Frame(detachNormal), F(1), g.Add(fullLength, F(.04f)), F(1))),
            g.Add(g.Scale(detachVelocity, flight), g.Scale(yAxis, g.Scale(g.Multiply(flight, flight), F(-.5f * Gravity)))));
        return g.Select(g.Less(age, detachAge), attached, detached);
    }

    /// <summary>Bounded author REST support for the attached body slots. This is not
    /// an exact raster coverage or inverse of the folded water. It shares layout,
    /// births and lifecycle and uses conservative nominal maximum body extents.
    /// Exactly nearest group plus its neighbours (3*9 sites, up to four caps/site)
    /// are considered. The same seeded cap families leave real gaps between shells;
    /// closed bridges use their own material rather than filling it optically.</summary>
    public static ShaderExpr<ShaderFloat> BodyDomainCoverage(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> restPoint, ShaderExpr<ShaderFloat> phase)
    {
        ArgumentNullException.ThrowIfNull(b);
        if (b.Kind != RenderShaderKind.Compute || restPoint.Semantic is not (ShaderSemantic.None or ShaderSemantic.WorldPosition)
            || phase.Semantic != ShaderSemantic.None)
            throw new InvalidOperationException("BREAKER_DOMAIN_NUMERICAL_COMPUTE_REQUIRED");
        var g = b.Graph; EnsureLayout(b);
        g.EnsureNative(new("breakerFoamDomainIdentity", ShaderValueType.Float4, ShaderSemantic.None,
            [new("x", ShaderValueType.Float), new("group", ShaderValueType.Float), new("site", ShaderValueType.Float)],
            CheckedExpression("float4((x<-7.175?0.0:(x<-5.875?1.0:(x<-4.475?2.0:(x<-2.925?3.0:(x<-1.6?4.0:(x<-0.25?5.0:(x<1.05?6.0:7.0))))))),"
            + BodySeedExpression("group", "site") + ",0.0,0.0)"),
            [ShaderStage.Compute], ["float32"]) { Source = new("<BreakerFoamGeometry.BodyDomainCoverage>") });
        ShaderExpr<ShaderFloat> F(float v) => g.Constant(v);
        ShaderExpr<ShaderFloat> Smooth(ShaderExpr<ShaderFloat> value, float begin, float end)
        {
            var t = g.Saturate(g.Divide(g.Subtract(value, F(begin)), F(end - begin)));
            return g.Multiply(g.Multiply(t, t), g.Subtract(F(3), g.Scale(t, F(2))));
        }
        var x = g.Dot(restPoint, g.Constant(Vector3.UnitX, restPoint.Semantic));
        var z = g.Dot(restPoint, g.Constant(Vector3.UnitZ, restPoint.Semantic));
        var nearest = g.Component(g.Call<ShaderFloat4>("breakerFoamDomainIdentity", null,
            ShaderValue.From(x), ShaderValue.From(F(0)), ShaderValue.From(F(0))), 0);
        return g.FoldRange(3 * BodySlots, F(0), (index, accumulated) =>
        {
            var block = g.Select(g.Less(index, F(BodySlots)), F(0),
                g.Select(g.Less(index, F(2 * BodySlots)), F(1), F(2)));
            var group = g.Add(nearest, g.Subtract(block, F(1)));
            var slot = g.Subtract(index, g.Scale(block, F(BodySlots)));
            var table = g.Call<ShaderFloat4>("breakerFoamLayoutTable", null, ShaderValue.From(slot),
                ShaderValue.From(F(0)), ShaderValue.From(F(0)));
            var layout = TransformLayout(b, group, table);
            var bornAge = g.Subtract(phase, g.Add(BirthPhase(b, group), layout.BirthOffset));
            var live = g.Multiply(Smooth(bornAge, 0, .16f), g.Subtract(F(1), Smooth(bornAge, 1.05f, 1.5f)));
            live = g.Select(g.Less(group, F(-.5f)), F(0), g.Select(g.Less(F(7.5f), group), F(0), live));
            var centerX = g.Add(GroupAnchorX(b, group), layout.OffsetX);
            var dx = g.Subtract(x, centerX);
            // This is only an outer rejection envelope. Full seeded site rotation
            // needs the same conservative extent along both REST axes.
            var rx = g.Add(F(.02f), g.Scale(g.Multiply(layout.Size, live), F(.33f)));
            var rq = g.Add(F(.012f), g.Scale(g.Multiply(layout.Size, live), F(.26f)));
            return g.When(g.Less(F(.00001f), live), accumulated, () =>
                g.When(g.Less(g.Multiply(dx, dx), g.Multiply(rx, rx)), accumulated, () =>
                {
                    var path = SurfPacketRecipe.CrestPath(b, centerX, phase);
                    var q = g.Subtract(z, g.Add(g.Add(path.Z, F(-.1f)), layout.OffsetQ));
                    return g.When(g.Less(g.Multiply(q, q), g.Multiply(rq, rq)), accumulated, () =>
                    {
                        var seed = g.Component(g.Call<ShaderFloat4>("breakerFoamDomainIdentity", null,
                        ShaderValue.From(x), ShaderValue.From(group), ShaderValue.From(slot)), 1);
                    var siteScale = g.Multiply(layout.Size, live);
                    var covered = accumulated;
                    // Shader Fold cannot be nested. Four fixed author-time cap
                    // expressions are expanded; absent family caps have zero support.
                    for (int capIndex = 0; capIndex < 4; capIndex++)
                    {
                        var cap = F(capIndex);
                        var point = BubblePoint(b, cap, seed); var size = BubbleDimensions(b, cap, seed);
                        var keep = g.Select(g.Less(cap, g.Subtract(point.Count, F(.5f))),
                            BodyKeep(b, bornAge, cap, seed, point.Count), F(0));
                        var capScale = g.Multiply(siteScale, keep);
                        var px = g.Subtract(dx, g.Multiply(point.X, siteScale));
                        var pq = g.Subtract(q, g.Multiply(point.Q, siteScale));
                        // Full local-axis rotation matches the closed shell tangent.
                        var cx=g.Add(g.Multiply(px,point.AxisCos),g.Multiply(pq,size.AxisSin));
                        var cq=g.Subtract(g.Multiply(pq,point.AxisCos),g.Multiply(px,size.AxisSin));
                        var capLength=g.Add(F(.006f),g.Multiply(size.Length,capScale));
                        var localU=g.Saturate(g.Add(F(.5f),g.Divide(cx,capLength)));
                        var cell=CellProfile(b,localU,g.Add(F(.5f),g.Scale(size.AxisSin,F(.5f))));
                        cq=g.Subtract(cq,g.Multiply(cell.Bend,capScale));
                        var capRq=g.Add(F(.002f),g.Scale(g.Multiply(g.Multiply(size.Width,capScale),cell.Width),F(.5f)));
                        var nq=g.Divide(cq,capRq);
                        var remaining=g.Subtract(F(1),g.Multiply(nq,nq));
                        var alongSupport=Smooth(g.Scale(g.Multiply(localU,g.Subtract(F(1),localU)),F(4)),0,.36f);
                        var support=g.Multiply(g.Multiply(live,keep),g.Multiply(Smooth(remaining,0,.65f),alongSupport));
                        covered = g.Add(covered, g.Multiply(g.Subtract(F(1), covered), support));
                    }
                    return covered;
                    });
                }));
        });
    }

    /// <summary>Six rings and twelve sides, closed by fans using existing end-ring vertices.
    /// The material UV is independent of water parameter UV and remains index-stable.
    /// GPU streams own deformation and previous-successful World positions.</summary>
    internal static ForwardMesh CreateMesh()
    {
        var vertices = new ForwardVertex[VertexCount];
        var indices = new uint[IndexCount];
        int next = 0;
        for (int part = 0; part < GroupCount * PartsPerGroup; part++)
        {
            int first = part * VerticesPerPart;
            for (int ring = 0; ring < Rings; ring++)
            for (int side = 0; side < Sides; side++)
            {
                float u = (float)ring / (Rings - 1);
                float angle = side * (2 * MathF.PI / Sides);
                float c = MathF.Cos(angle), s = MathF.Sin(angle);
                // Finite, nonzero-volume inactive template below the beach.
                var position = new Vector3((u - .5f) * .04f, -5 + .012f * s, .012f * c);
                var normal = ring == 0 ? -Vector3.UnitX : ring == Rings - 1
                    ? Vector3.UnitX : new Vector3(0, s, c);
                vertices[first + ring * Sides + side] = new(position, normal,
                    new((float)side / Sides, u));
            }
            for (int ring = 0; ring < Rings - 1; ring++)
            for (int side = 0; side < Sides; side++)
            {
                uint a = (uint)(first + ring * Sides + side);
                uint an = (uint)(first + ring * Sides + (side + 1) % Sides);
                uint b = a + Sides, bn = an + Sides;
                indices[next++] = a; indices[next++] = b; indices[next++] = an;
                indices[next++] = an; indices[next++] = b; indices[next++] = bn;
            }
            // Outward -X and +X cap winding; no duplicate poles or seam vertices.
            for (int side = 1; side < Sides - 1; side++)
            {
                indices[next++] = (uint)first;
                indices[next++] = (uint)(first + side);
                indices[next++] = (uint)(first + side + 1);
                int end = first + (Rings - 1) * Sides;
                indices[next++] = (uint)end;
                indices[next++] = (uint)(end + side + 1);
                indices[next++] = (uint)(end + side);
            }
        }
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(vertices.AsSpan()));
        hash.AppendData(MemoryMarshal.AsBytes(indices.AsSpan()));
        return new(MeshId, vertices, indices, Convert.ToHexStringLower(hash.GetHashAndReset()),
            "BreakerFoamGeometry.CreateMesh") { FixedTopologyMotion = false };
    }

    /// <summary>Numerical Generated-space input/output. Nine body sites each own
    /// two, three or four round caps and short partial adjacency in six fixed shells;
    /// neck54/55 attach centrally; child56/57 use the captured detach anchor.
    /// age after detach is detachAge + elapsed since capture, supplied by GPU state.
    /// life is the caller's bounded lifecycle, never a fabricated water-contact test.
    /// Optional bodySpread scales only the body's surface-plane footprint, within
    /// [1,1.55]; nominal active Domain support remains at its default spread1.
    /// The four optional peer inputs must be supplied together. Mode1 replaces body
    /// element5 with a low closed neck between actual rendered-surface endpoints;
    /// Mode0 retains its old shape. LinkLife is unit, supported by both site lives.
    /// An active link is shorter than MaximumBodyPeerSpan; invalid mode/life/normal
    /// or an excessive active span enters the existing numeric rejection path.
    /// Wash caps/local bridges shrink above the water until Keep is at most .0001;
    /// peer links retain their endpoint lift until LinkLife is at most .0001. Then
    /// each keeps a finite short shell centred at (0,-5,0), without visible sinking.
    /// No cross-site solid union, contact solve or active Domain extension is implied.</summary>
    public static (ShaderExpr<ShaderFloat3> Position, ShaderExpr<ShaderFloat3> Normal) Shape(
        RenderShaderBuilder b, ShaderExpr<ShaderFloat> vertexIndex,
        ShaderExpr<ShaderFloat> age, ShaderExpr<ShaderFloat> life,
        ShaderExpr<ShaderFloat3> anchorPosition, ShaderExpr<ShaderFloat3> anchorNormal,
        ShaderExpr<ShaderFloat3> detachPosition, ShaderExpr<ShaderFloat3> detachVelocity,
        ShaderExpr<ShaderFloat3> detachNormal,
        ShaderExpr<ShaderFloat3> landingPosition, ShaderExpr<ShaderFloat3> landingNormal,
        ShaderExpr<ShaderFloat> landingAge, ShaderExpr<ShaderFloat> landingValid,
        ShaderExpr<ShaderFloat>? bodySpread=null,
        ShaderExpr<ShaderFloat3>? bodyPeerPosition=null,
        ShaderExpr<ShaderFloat3>? bodyPeerNormal=null,
        ShaderExpr<ShaderFloat>? bodyPeerMode=null,
        ShaderExpr<ShaderFloat>? bodyLinkLife=null)
    {
        ArgumentNullException.ThrowIfNull(b);
        if (b.Kind != RenderShaderKind.Compute || vertexIndex.Semantic != ShaderSemantic.None
            || age.Semantic != ShaderSemantic.None || life.Semantic != ShaderSemantic.None
            || anchorPosition.Semantic != ShaderSemantic.None || anchorNormal.Semantic != ShaderSemantic.None
            || detachPosition.Semantic != ShaderSemantic.None || detachVelocity.Semantic != ShaderSemantic.None
            || detachNormal.Semantic != ShaderSemantic.None || landingPosition.Semantic != ShaderSemantic.None
            || landingNormal.Semantic != ShaderSemantic.None || landingAge.Semantic != ShaderSemantic.None
            || landingValid.Semantic != ShaderSemantic.None
            || bodySpread.HasValue&&bodySpread.Value.Semantic != ShaderSemantic.None
            || bodyPeerPosition.HasValue&&bodyPeerPosition.Value.Semantic != ShaderSemantic.None
            || bodyPeerNormal.HasValue&&bodyPeerNormal.Value.Semantic != ShaderSemantic.None
            || bodyPeerMode.HasValue&&bodyPeerMode.Value.Semantic != ShaderSemantic.None
            || bodyLinkLife.HasValue&&bodyLinkLife.Value.Semantic != ShaderSemantic.None)
            throw new InvalidOperationException("BREAKER_FOAM_NUMERICAL_COMPUTE_REQUIRED");
        bool hasPeerInputs=bodyPeerPosition.HasValue;
        if(bodyPeerNormal.HasValue!=hasPeerInputs||bodyPeerMode.HasValue!=hasPeerInputs
            ||bodyLinkLife.HasValue!=hasPeerInputs)
            throw new InvalidOperationException("BREAKER_FOAM_PEER_INPUTS_REQUIRED_TOGETHER");
        var g = b.Graph;
        var source = new ShaderSourceSpan("<BreakerFoamGeometry.Shape>");
        EnsureIdentity(b); EnsureBodyAddress(b);
        var template = g.Call<ShaderFloat4>("breakerFoamTemplate", source, ShaderValue.From(vertexIndex));
        var identity = g.Call<ShaderFloat4>("breakerFoamIdentity", source,
            ShaderValue.From(g.Component(template, 3)));
        var u = g.Component(template, 0); var cosine = g.Component(template, 1);
        var sine = g.Component(template, 2); var part = g.Component(identity, 1);
        var seed = g.Component(identity, 2); var detachAge = g.Component(identity, 3);
        var address = g.Call<ShaderFloat4>("breakerFoamBodyAddress", source,
            ShaderValue.From(g.Component(template, 3)));
        var element = g.Component(address, 1);
        var layout = LocalLayout(b, vertexIndex);
        var zero = g.Constant(0f); var one = g.Constant(1f);
        var xAxis = g.Constant(Vector3.UnitX); var yAxis = g.Constant(Vector3.UnitY);
        var zAxis = g.Constant(Vector3.UnitZ);
        ShaderExpr<ShaderFloat> F(float x) => g.Constant(x);
        ShaderExpr<ShaderFloat> Mul(ShaderExpr<ShaderFloat> a, float s) => g.Scale(a, F(s));
        ShaderExpr<ShaderFloat> Add(ShaderExpr<ShaderFloat> a, float s) => g.Add(a, F(s));
        ShaderExpr<ShaderFloat3> Vector(ShaderExpr<ShaderFloat> x, ShaderExpr<ShaderFloat> y, ShaderExpr<ShaderFloat> z)
            => g.Add(g.Add(g.Scale(xAxis, x), g.Scale(yAxis, y)), g.Scale(zAxis, z));
        ShaderExpr<ShaderFloat3> Cross(ShaderExpr<ShaderFloat3> a, ShaderExpr<ShaderFloat3> c)
        {
            var ax = g.Dot(a, xAxis); var ay = g.Dot(a, yAxis); var az = g.Dot(a, zAxis);
            var cx = g.Dot(c, xAxis); var cy = g.Dot(c, yAxis); var cz = g.Dot(c, zAxis);
            return Vector(g.Subtract(g.Multiply(ay, cz), g.Multiply(az, cy)),
                g.Subtract(g.Multiply(az, cx), g.Multiply(ax, cz)),
                g.Subtract(g.Multiply(ax, cy), g.Multiply(ay, cx)));
        }
        ShaderExpr<ShaderFloat3> Unit(ShaderExpr<ShaderFloat3> value, ShaderExpr<ShaderFloat3> fallback)
        {
            var d = g.Dot(value, value);
            return g.Select(g.Less(F(1e-10f), d),
                g.Scale(value, g.Pow(g.Max(d, F(1e-10f)), F(-.5f))), fallback);
        }
        (ShaderExpr<ShaderFloat3> N, ShaderExpr<ShaderFloat3> T, ShaderExpr<ShaderFloat3> A)
            Frame(ShaderExpr<ShaderFloat3> normal)
        {
            var n = Unit(normal, yAxis);
            var projectedX = g.Subtract(xAxis, g.Scale(n, g.Dot(n, xAxis)));
            var projectedZ = g.Subtract(zAxis, g.Scale(n, g.Dot(n, zAxis)));
            var t = Unit(g.Select(g.Less(F(1e-6f), g.Dot(projectedX, projectedX)),
                projectedX, projectedZ), xAxis);
            return (n, t, Unit(Cross(t, n), zAxis));
        }
        ShaderExpr<ShaderFloat> Smooth(ShaderExpr<ShaderFloat> value,
            ShaderExpr<ShaderFloat> begin, ShaderExpr<ShaderFloat> end)
        {
            var t = g.Saturate(g.Divide(g.Subtract(value, begin), g.Subtract(end, begin)));
            return g.Multiply(g.Multiply(t, t), g.Subtract(F(3), Mul(t, 2)));
        }
        // Compact C2 lobes with their exact longitudinal derivatives.
        (ShaderExpr<ShaderFloat> Value, ShaderExpr<ShaderFloat> Derivative) Bell(
            ShaderExpr<ShaderFloat> center, float radius)
        {
            var t = g.Divide(g.Subtract(u, center), F(radius));
            var h = g.Max(g.Subtract(one, g.Multiply(t, t)), zero);
            var h2 = g.Multiply(h, h);
            return (g.Multiply(h2, h), Mul(g.Multiply(t, h2), -6 / radius));
        }
        var attachedFrame = Frame(anchorNormal); var detachedFrame = Frame(detachNormal);
        var live = g.Saturate(life);
        var side = g.Select(g.Less(part, F(2)), F(-1), one);
        // Fragment 3 connects to neck 1; fragment 4 connects to neck 2.
        side = g.Select(g.Less(part, F(2.5f)), side, g.Select(g.Less(part, F(3.5f)), F(-1), one));
        var reach = Smooth(age, F(.32f), detachAge);
        // Shared central neck/child trajectory length is unchanged by body refinement.
        var fullLength = g.Multiply(Add(Mul(seed, .24f), .42f), layout.Size);
        var arch = Mul(g.Multiply(u, g.Subtract(one, u)), 4);
        var archDerivative = g.Subtract(F(4), Mul(u, 8));
        var bellA = Bell(Add(Mul(seed, .15f), .23f), .34f);
        var bellB = Bell(g.Subtract(F(.75f), Mul(seed, .12f)), .29f);
        var lobeProfile = Add(g.Add(Mul(bellA.Value, .4f), Mul(bellB.Value, .28f)), .32f);
        var lobeProfileDerivative = g.Add(Mul(bellA.Derivative, .4f), Mul(bellB.Derivative, .28f));
        // End fans close a small finite section rather than a broad sliced pillow.
        // Body/fragment radii retain their .012/.006m floors. Their Normal uses
        // the exact product derivative; the independent neck profile is unchanged.
        var profile = g.Multiply(lobeProfile, arch);
        var profileDerivative = g.Add(g.Multiply(lobeProfileDerivative, arch),
            g.Multiply(lobeProfile, archDerivative));
        // Broaden the rounded upper/lower cross-section without shifting its real
        // surface anchor or widening its footprint. H=P*(2-P), H'=2*(1-P)*P'.
        // The same authored remap and derivative apply to body and detached pieces.
        var heightProfile = g.Multiply(profile, g.Subtract(F(2), profile));
        var heightProfileDerivative = g.Multiply(Mul(g.Subtract(one, profile), 2), profileDerivative);

        var length = Add(g.Multiply(fullLength, live), .04f);
        var washShapeMode=hasPeerInputs?bodyPeerMode!.Value:zero;
        var washShapeOn=g.Less(F(.5f),washShapeMode);
        // A site has a pair, a bent three-cap chain/fan or two unequal short pairs.
        // All six fixed shells share one water anchor and deterministic site rotation.
        // Unused bridge slots remain finite below the water; no index topology changes.
        var p0 = BubblePoint(b, zero, seed);
        // The retained wash uses four smaller unequal closed caps in the existing
        // six-shell site. Crest keeps its original two/three/four-cap families.
        // Age still retires each cap separately; slot5 remains the peer neck.
        var capCount=g.Select(washShapeOn,F(4),p0.Count);
        var capElement = g.Less(element, Add(capCount, -.5f));
        var capIndex = g.Min(element, Add(capCount, -1));
        var capPoint = BubblePoint(b, capIndex, seed);
        var capSize = BubbleDimensions(b, capIndex, seed);
        var bridgeIndex = g.Subtract(element, capCount);
        var firstBridge = g.Less(bridgeIndex, F(.5f));
        var fourCaps = g.Less(F(3.5f), capCount);
        var bridgeCount = g.Select(g.Less(capCount, F(2.5f)), one, F(2));
        var present = g.Less(element, Add(g.Add(capCount, bridgeCount), -.5f));
        var startIndex = g.Select(firstBridge, zero,
            g.Select(fourCaps, F(2), g.Select(g.Less(seed, F(.48f)), one, zero)));
        var endIndex = g.Select(firstBridge, one, g.Select(fourCaps, F(3), F(2)));
        var bridgeStartPoint = BubblePoint(b, startIndex, seed);
        var bridgeEndPoint = BubblePoint(b, endIndex, seed);
        var startX = bridgeStartPoint.X; var startQ = bridgeStartPoint.Q;
        var endX = bridgeEndPoint.X; var endQ = bridgeEndPoint.Q;
        var siteScale = g.Multiply(layout.Size, live);
        var planarSpread=bodySpread.HasValue?g.Min(g.Max(bodySpread.Value,one),F(1.55f)):one;
        var planarSiteScale=g.Multiply(siteScale,planarSpread);
        ShaderExpr<ShaderFloat3> SitePoint(ShaderExpr<ShaderFloat> x, ShaderExpr<ShaderFloat> q)
            => g.Add(g.Scale(attachedFrame.T, g.Multiply(x, planarSiteScale)),
                g.Scale(attachedFrame.A, g.Multiply(q, planarSiteScale)));
        var capT=Unit(g.Add(g.Scale(attachedFrame.T,capPoint.AxisCos),g.Scale(attachedFrame.A,capSize.AxisSin)),attachedFrame.T);
        var capA = Unit(Cross(capT, attachedFrame.N), attachedFrame.A);
        var bridgeStart = SitePoint(startX, startQ); var bridgeEnd = SitePoint(endX, endQ);
        var bridgeAxis = g.Subtract(bridgeEnd, bridgeStart);
        var bridgeT = Unit(bridgeAxis, attachedFrame.T);
        var bridgeA = Unit(Cross(bridgeT, attachedFrame.N), attachedFrame.A);
        var bodyT = g.Select(capElement, capT, bridgeT);
        var bodyA = g.Select(capElement, capA, bridgeA);
        var ownKeep = g.Select(present, BodyKeep(b, age, element, seed, capCount), zero);
        var elementScale = g.Multiply(siteScale, ownKeep);
        var planarElementScale=g.Multiply(elementScale,planarSpread);
        // A regularized spherical cross-section has finite endpoint derivatives;
        // its two 2mm cap fans have nonzero area and are still closed at all clocks.
        var roundedRoot = g.Pow(Add(arch, .0064f), F(.5f));
        var roundedProfile = Add(roundedRoot, -.08f);
        var roundedDerivative = g.Scale(g.Divide(archDerivative, roundedRoot), F(.5f));
        // Wash caps are short rounded cells. Their increased transverse support
        // overlaps the existing local bridges without filling the real inter-site
        // pores. Active crest dimensions and default REST support remain unchanged.
        var capLength=g.Multiply(Add(g.Multiply(g.Multiply(capSize.Length,elementScale),
            g.Select(washShapeOn,F(.48f),one)),.006f),planarSpread);
        var capWidthAmplitude=g.Multiply(Mul(g.Multiply(capSize.Width,elementScale),.5f),
            g.Select(washShapeOn,F(.72f),one));
        var capHeightAmplitude=g.Multiply(Mul(g.Multiply(capSize.Height,elementScale),.5f),
            g.Select(washShapeOn,F(.60f),one));
        var cell=CellProfile(b,u,Add(Mul(capSize.AxisSin,.5f),.5f),washShapeMode);
        var bridgeThin = g.Multiply(ownKeep, ownKeep);
        var bridgeScale = g.Multiply(siteScale, bridgeThin);
        var bridgeWidthAmplitude = g.Multiply(Add(Mul(seed, .012f), .016f), bridgeScale);
        var bridgeHeightAmplitude = g.Multiply(Add(Mul(seed, .007f), .010f), bridgeScale);
        var bridgeProfile = Add(Mul(arch, .55f), .45f);
        var bodyWidth=g.Multiply(Add(g.Select(capElement,g.Multiply(capWidthAmplitude,cell.Width),
            g.Multiply(bridgeWidthAmplitude,bridgeProfile)),.002f),planarSpread);
        var bodyHeight = Add(g.Select(capElement, g.Multiply(capHeightAmplitude, cell.Height),
            g.Multiply(bridgeHeightAmplitude, bridgeProfile)), .002f);
        var bodyWidthDerivative=g.Multiply(g.Select(capElement,g.Multiply(capWidthAmplitude,cell.WidthDerivative),
            g.Multiply(bridgeWidthAmplitude,Mul(archDerivative,.55f))),planarSpread);
        var bodyHeightDerivative = g.Select(capElement, g.Multiply(capHeightAmplitude, cell.HeightDerivative),
            g.Multiply(bridgeHeightAmplitude, Mul(archDerivative, .55f)));
        var burial=g.Select(washShapeOn,zero,g.Multiply(Mul(g.Subtract(one,ownKeep),-.045f),live));
        var capLift = Add(Mul(seed, .003f), .015f);
        // A contact Wash shell has a low, slightly immersed foot instead of a
        // detached air gap. Its upper volume survives as Keep shrinks. Crest
        // shapes retain their original seat; Motion uses this same derivative.
        float washSeatGain=BreakerFoamFootprintField.ContactSeatEnabled?.70f:1.10f;
        float washSeatLift=BreakerFoamFootprintField.ContactSeatEnabled?.001f:.003f;
        var bodySeat=g.Select(washShapeOn,Add(Mul(bodyHeight,washSeatGain),washSeatLift),
            g.Add(g.Multiply(capLift,g.Multiply(live,ownKeep)),burial));
        var bridgeBow=g.Multiply(Add(Mul(seed,.016f),-.008f),planarSiteScale);
        var minimumBridgeAxis=Mul(planarSpread,.006f);
        var capCenter = g.Add(SitePoint(capPoint.X, capPoint.Q),
            g.Add(g.Scale(capT, g.Multiply(g.Subtract(u, F(.5f)), capLength)),
                g.Scale(capA, g.Multiply(cell.Bend, planarElementScale))));
        var bridgeCenter = g.Add(g.Add(g.Lerp(bridgeStart, bridgeEnd, u),
            g.Scale(bridgeT,g.Multiply(g.Subtract(u,F(.5f)),minimumBridgeAxis))),
            g.Scale(bridgeA, g.Multiply(arch, bridgeBow)));
        var bodyCenter = g.Add(anchorPosition, g.Add(g.Select(capElement, capCenter, bridgeCenter),
            g.Scale(attachedFrame.N,bodySeat)));
        var capDerivative = g.Add(g.Scale(capT, capLength), g.Scale(capA, g.Multiply(cell.BendDerivative, planarElementScale)));
        var bridgeDerivative = g.Add(g.Add(bridgeAxis, g.Scale(bridgeT,minimumBridgeAxis)),
            g.Scale(bridgeA, g.Multiply(archDerivative, bridgeBow)));
        var bodyDerivative=g.Add(g.Select(capElement,capDerivative,bridgeDerivative),
            g.Scale(attachedFrame.N,g.Select(washShapeOn,Mul(bodyHeightDerivative,washSeatGain),zero)));
        var bodyNormal=attachedFrame.N;
        var bodyAngular=g.Select(capElement,g.Select(washShapeOn,F(.12f),one),F(.4f));
        var peerOutputFactor=one;
        if(hasPeerInputs)
        {
            // Fixed slot5 becomes a cross-site authored neck only in wash mode.
            // Its endpoint samples belong to the caller's actual current water.
            // The frame is constant in u; endpoint lift, arch, radii and angular
            // ripple therefore share exact du/da without an omitted frame derivative.
            var peerPositionInput=bodyPeerPosition!.Value;
            var peerNormalInput=bodyPeerNormal!.Value;
            var peerMode=bodyPeerMode!.Value;
            var peerLife=bodyLinkLife!.Value;
            var peerModeOn=g.Select(g.Less(F(.5f),peerMode),one,zero);
            var peerOverride=g.Less(F(.5f),g.Select(g.Less(part,F(.5f)),
                g.Select(g.Less(F(4.5f),element),peerModeOn,zero),zero));
            var peerActive=g.Less(F(.5f),g.Multiply(peerModeOn,
                g.Select(g.Less(F(.0001f),peerLife),one,zero)));
            var peerRawAxis=g.Subtract(peerPositionInput,anchorPosition);
            var peerSpanSquared=g.Dot(peerRawAxis,peerRawAxis);
            // One Geometry-only declaration uses the same float32 exponent-mask
            // finite test as CoastalSpray. Its factor reaches the final outputs,
            // so Mode0 cannot hide a nonfinite optional author input via Select.
            string PeerFinite(string value)=>"all((asuint("+value+")&2139095040)!=2139095040)";
            var peerMaximumSquared=(MaximumBodyPeerSpan*MaximumBodyPeerSpan)
                .ToString("R",System.Globalization.CultureInfo.InvariantCulture);
            var peerValidationExpression="("+PeerFinite("peerPosition")+"&&"+PeerFinite("ownPosition")
                +"&&"+PeerFinite("peerNormal")+"&&"+PeerFinite("ownNormal")
                +"&&"+PeerFinite("mode")+"&&"+PeerFinite("linkLife")+"&&"+PeerFinite("spanSquared")
                +"&&(mode==0.0||mode==1.0)&&linkLife>=0.0&&linkLife<=1.0"
                +"&&"+PeerFinite("dot(peerNormal,peerNormal)")+"&&dot(peerNormal,peerNormal)>1e-8"
                +"&&"+PeerFinite("dot(ownNormal,ownNormal)")+"&&dot(ownNormal,ownNormal)>1e-8"
                +"&&spanSquared>=0.0&&(mode==0.0||linkLife<=0.0001||spanSquared<"+peerMaximumSquared+")"
                +"?1.0:asfloat(2143289344))";
            g.EnsureNative(new("breakerFoamPeerValidity",ShaderValueType.Float,ShaderSemantic.None,
                [new("peerPosition",ShaderValueType.Float3),new("ownPosition",ShaderValueType.Float3),
                    new("peerNormal",ShaderValueType.Float3),new("ownNormal",ShaderValueType.Float3),
                    new("mode",ShaderValueType.Float),new("linkLife",ShaderValueType.Float),
                    new("spanSquared",ShaderValueType.Float)],CheckedExpression(peerValidationExpression),
                [ShaderStage.Compute],["float32"]){Source=new("<BreakerFoamGeometry.Shape>",Symbol:"breakerFoamPeerValidity")});
            peerOutputFactor=g.Call<ShaderFloat>("breakerFoamPeerValidity",source,
                ShaderValue.From(peerPositionInput),ShaderValue.From(anchorPosition),
                ShaderValue.From(peerNormalInput),ShaderValue.From(anchorNormal),
                ShaderValue.From(peerMode),ShaderValue.From(peerLife),ShaderValue.From(peerSpanSquared));
            var peerN=Unit(peerNormalInput,attachedFrame.N);
            var peerStart=g.Add(anchorPosition,g.Scale(attachedFrame.N,F(.012f)));
            var peerEnd=g.Add(peerPositionInput,g.Scale(peerN,F(.012f)));
            var peerAxis=g.Select(peerActive,g.Subtract(peerEnd,peerStart),g.Scale(attachedFrame.T,F(.006f)));
            var peerT=Unit(peerAxis,attachedFrame.T);
            var peerMeanNormal=Unit(g.Add(attachedFrame.N,peerN),attachedFrame.N);
            var peerA=Unit(Cross(peerT,peerMeanNormal),attachedFrame.A);
            var peerFrameN=Unit(Cross(peerA,peerT),attachedFrame.N);
            var peerThin=g.Multiply(peerLife,peerLife);
            var peerArch=g.Multiply(Add(Mul(seed,.002f),.003f),peerThin);
            var peerMinimumAxis=g.Scale(peerT,F(.004f));
            var peerLiveCenter=g.Add(g.Add(peerStart,g.Scale(peerAxis,u)),
                g.Add(g.Scale(peerMinimumAxis,g.Subtract(u,F(.5f))),
                    g.Scale(peerFrameN,g.Multiply(arch,peerArch))));
            var peerLiveDerivative=g.Add(g.Add(peerAxis,peerMinimumAxis),
                g.Scale(peerFrameN,g.Multiply(archDerivative,peerArch)));
            // Visible links keep their actual endpoint lift as LinkLife squared
            // shrinks the section. Only an inactive link uses the -5m short shell.
            var peerInactiveCenter=Vector(Mul(g.Subtract(u,F(.5f)),.006f),F(-5),zero);
            var peerCenter=g.Select(peerActive,peerLiveCenter,peerInactiveCenter);
            var peerDerivative=g.Select(peerActive,peerLiveDerivative,g.Scale(xAxis,F(.006f)));
            var peerShapeT=g.Select(peerActive,peerT,xAxis);
            var peerShapeA=g.Select(peerActive,peerA,zAxis);
            var peerShapeN=g.Select(peerActive,peerFrameN,yAxis);
            // One unequal broad taper and finite endpoint fans.
            // Width dies quadratically before the site's caps; height stays small.
            var peerShoulder=Add(Mul(arch,.64f),.36f);
            var peerSlope=Add(Mul(seed,.28f),-.14f);
            var peerSkew=Add(g.Multiply(peerSlope,g.Subtract(u,F(.5f))),1);
            var peerWidthProfile=g.Multiply(peerShoulder,peerSkew);
            var peerWidthProfileD=g.Add(g.Multiply(Mul(archDerivative,.64f),peerSkew),
                g.Multiply(peerShoulder,peerSlope));
            var peerHeightProfile=Add(Mul(arch,.45f),.55f);
            var peerWidthAmplitude=g.Multiply(g.Multiply(Add(Mul(seed,.010f),.022f),peerThin),planarSpread);
            var peerHeightAmplitude=g.Multiply(Add(Mul(seed,.004f),.008f),peerThin);
            var peerFanRadius=g.Select(peerActive,Add(Mul(Smooth(peerLife,zero,F(.08f)),.0017f),.0003f),F(.002f));
            var peerWidth=g.Add(g.Multiply(peerWidthAmplitude,peerWidthProfile),peerFanRadius);
            var peerHeight=g.Add(g.Multiply(peerHeightAmplitude,peerHeightProfile),peerFanRadius);
            var peerWidthD=g.Multiply(peerWidthAmplitude,peerWidthProfileD);
            var peerHeightD=g.Multiply(peerHeightAmplitude,Mul(archDerivative,.45f));
            bodyCenter=g.Select(peerOverride,peerCenter,bodyCenter);
            bodyDerivative=g.Select(peerOverride,peerDerivative,bodyDerivative);
            bodyT=g.Select(peerOverride,peerShapeT,bodyT);
            bodyA=g.Select(peerOverride,peerShapeA,bodyA);
            bodyNormal=g.Select(peerOverride,peerShapeN,bodyNormal);
            bodyWidth=g.Select(peerOverride,peerWidth,bodyWidth);
            bodyHeight=g.Select(peerOverride,peerHeight,bodyHeight);
            bodyWidthDerivative=g.Select(peerOverride,peerWidthD,bodyWidthDerivative);
            bodyHeightDerivative=g.Select(peerOverride,peerHeightD,bodyHeightDerivative);
            bodyAngular=g.Select(peerOverride,F(.2f),bodyAngular);
        }

        // Retire wash caps/local bridges only after their retained section is
        // exhausted. Slot5 follows its independent peer LinkLife above. The tiny
        // closed shell stays at the absolute VertexPack retirement plane.
        var washRetired=g.Less(F(.5f),g.Select(washShapeOn,
            g.Select(g.Less(part,F(.5f)),g.Select(g.Less(element,F(4.5f)),
                g.Select(g.Less(F(.0001f),ownKeep),zero,one),zero),zero),zero));
        bodyCenter=g.Select(washRetired,Vector(Mul(g.Subtract(u,F(.5f)),.006f),F(-5),zero),bodyCenter);
        bodyDerivative=g.Select(washRetired,g.Scale(xAxis,F(.006f)),bodyDerivative);
        bodyT=g.Select(washRetired,xAxis,bodyT);
        bodyA=g.Select(washRetired,zAxis,bodyA);
        bodyNormal=g.Select(washRetired,yAxis,bodyNormal);
        bodyWidth=g.Select(washRetired,F(.002f),bodyWidth);
        bodyHeight=g.Select(washRetired,F(.002f),bodyHeight);
        bodyWidthDerivative=g.Select(washRetired,zero,bodyWidthDerivative);
        bodyHeightDerivative=g.Select(washRetired,zero,bodyHeightDerivative);
        bodyAngular=g.Select(washRetired,zero,bodyAngular);

        ShaderExpr<ShaderFloat3> ChildOffset(
            (ShaderExpr<ShaderFloat3> N, ShaderExpr<ShaderFloat3> T, ShaderExpr<ShaderFloat3> A) frame,
            ShaderExpr<ShaderFloat> r, ShaderExpr<ShaderFloat> extent, ShaderExpr<ShaderFloat> grow)
            => g.Add(g.Scale(frame.T, g.Multiply(g.Multiply(extent, side), Add(Mul(r, .045f), .18f))),
                g.Add(g.Scale(frame.A, g.Multiply(side, g.Multiply(g.Multiply(Add(Mul(seed, .09f), .14f), r), grow))),
                    g.Scale(frame.N, g.Multiply(Add(g.Multiply(Add(Mul(seed, .035f), .04f), r), .025f), grow))));
        // The neck starts inside the growing parent but has a positive .02*length
        // axis even before extension, so early rings never collapse onto one plane.
        var root = g.Add(anchorPosition, g.Add(g.Scale(attachedFrame.T,
            g.Multiply(g.Multiply(length, side), F(.16f))), g.Scale(attachedFrame.N, Mul(live, .025f))));
        var attachedChild = g.Add(anchorPosition, ChildOffset(attachedFrame, reach, length, live));
        var flight = g.Min(g.Max(g.Subtract(age, detachAge), zero), F(MaximumFlightSeconds));
        var landed = g.Less(F(.5f), landingValid);
        var contactAge = g.Max(landingAge, zero);
        // A witnessed contact fixes the pre-impact centre. Its stored surface point
        // may differ from that centre; C1 convergence starts at the exact old centre.
        var impactFlight = g.Select(landed, g.Min(g.Max(g.Subtract(g.Subtract(age, detachAge), contactAge), zero),
            F(MaximumFlightSeconds)), flight);
        var fragmentCenter = g.Add(g.Add(detachPosition, ChildOffset(detachedFrame, one, Add(fullLength, .04f), one)),
            g.Add(g.Scale(detachVelocity, impactFlight), g.Scale(yAxis, Mul(g.Multiply(impactFlight, impactFlight), -.5f * Gravity))));
        var isAttached = g.Less(age, detachAge);
        var fragmentN = g.Select(isAttached, attachedFrame.N, detachedFrame.N);
        var fragmentT = g.Select(isAttached, attachedFrame.T, detachedFrame.T);
        var fragmentA = g.Select(isAttached, attachedFrame.A, detachedFrame.A);
        fragmentCenter = g.Select(isAttached, attachedChild, fragmentCenter);
        var contactFrame = Frame(landingNormal);
        var orient = Smooth(contactAge, zero, F(.18f));
        var spread = Smooth(contactAge, zero, F(.45f));
        var landedN = Unit(g.Lerp(fragmentN, contactFrame.N, orient), contactFrame.N);
        var landedT0 = g.Lerp(fragmentT, contactFrame.T, orient);
        var landedT = Unit(g.Subtract(landedT0, g.Scale(landedN, g.Dot(landedT0, landedN))), contactFrame.T);
        var landedA = Unit(Cross(landedT, landedN), contactFrame.A);
        var contactCenter = g.Add(landingPosition, g.Add(g.Scale(contactFrame.N, F(.035f)),
            g.Add(g.Scale(contactFrame.T, g.Multiply(g.Multiply(side, Add(Mul(seed, .02f), .05f)), spread)),
                g.Scale(contactFrame.A, g.Multiply(Add(Mul(seed, .04f), .13f), spread)))));
        fragmentCenter = g.Select(landed, g.Lerp(fragmentCenter, contactCenter, orient), fragmentCenter);
        fragmentN = g.Select(landed, landedN, fragmentN);
        fragmentT = g.Select(landed, landedT, fragmentT);
        fragmentA = g.Select(landed, landedA, fragmentA);
        var landingBlend = g.Select(landed, spread, zero);

        // Neck reaches the same child center with a C1 authored offset. After release it
        // thins, then withdraws into its parent rather than leaving a rigid hanging tube.
        var withdraw = Smooth(age, detachAge, Add(detachAge, .16f));
        var neckEnd = g.Lerp(attachedChild, g.Add(root,
            g.Scale(attachedFrame.T, g.Multiply(side, F(.025f)))), withdraw);
        var neckAxis = g.Subtract(neckEnd, root);
        var neckT = Unit(neckAxis, attachedFrame.T);
        var neckA = Unit(Cross(neckT, attachedFrame.N), attachedFrame.A);
        var neckN = Unit(Cross(neckA, neckT), attachedFrame.N);
        var neckArch = g.Multiply(Add(Mul(seed, .012f), .008f), g.Multiply(live, g.Subtract(one, withdraw)));
        var neckCenter = g.Add(g.Lerp(root, neckEnd, u), g.Scale(neckN, g.Multiply(arch, neckArch)));
        var neckDerivative = g.Add(neckAxis, g.Scale(neckN, g.Multiply(archDerivative, neckArch)));
        var thin = Smooth(age, F(.35f), detachAge);
        var neckRadius = Add(g.Multiply(g.Multiply(Add(Mul(seed, .012f), .024f), live),
            g.Multiply(g.Subtract(one, Mul(thin, .88f)), g.Subtract(one, Mul(withdraw, .96f)))), .003f);
        var neckProfile = Add(Mul(arch, .25f), .75f);
        var neckWidth = g.Multiply(neckRadius, neckProfile);
        var neckWidthDerivative = g.Multiply(neckRadius, Mul(archDerivative, .25f));
        var neckHeight = Mul(neckWidth, .8f); var neckHeightDerivative = Mul(neckWidthDerivative, .8f);

        var fragmentShrink = g.Subtract(one, Mul(Smooth(impactFlight, F(.4f), F(MaximumFlightSeconds)), .95f));
        var fragmentLive = g.Multiply(live, fragmentShrink);
        var childScale = g.Select(g.Less(part, F(3.5f)), F(1), F(.72f));
        var childLength = Add(g.Multiply(g.Multiply(g.Multiply(Add(Mul(seed, .1f), .13f), fragmentLive), childScale),
            Add(Mul(landingBlend, .1f), 1)), .024f);
        var childWidthAmplitude = g.Multiply(g.Multiply(g.Multiply(Add(Mul(seed, .025f), .034f), fragmentLive), childScale),
            Add(Mul(landingBlend, .1f), 1));
        var flightHeightAmplitude = g.Multiply(g.Multiply(Add(Mul(seed, .038f), .035f), fragmentLive), childScale);
        // Compact landed lobes keep the same maximum 35mm radius/contact-centre
        // contract. Broad XZ amplification at fixed Y made the previous plate.
        // Two unequal C2 lobes progressively expose a thin connecting neck; this is
        // bounded shape deformation, not a solved or topological fluid fracture.
        var childHeightAmplitude = g.Lerp(flightHeightAmplitude, Mul(live, .029f), landingBlend);
        var landingLobeA = Bell(Add(Mul(seed, .08f), .28f), .25f);
        var landingLobeB = Bell(g.Subtract(F(.73f), Mul(seed, .06f)), .23f);
        var fracture = Smooth(contactAge, Add(Mul(seed, .1f), .18f), Add(Mul(seed, .1f), .65f));
        var neckFloor = g.Subtract(F(.30f), Mul(fracture, .17f));
        var twinLobes = g.Add(landingLobeA.Value, Mul(landingLobeB.Value, .8f));
        var twinDerivative = g.Add(landingLobeA.Derivative, Mul(landingLobeB.Derivative, .8f));
        var lobeWeight = g.Subtract(one, neckFloor);
        var landedProfile = g.Multiply(roundedProfile, g.Add(neckFloor, g.Multiply(lobeWeight, twinLobes)));
        var landedDerivative = g.Add(g.Multiply(roundedDerivative, g.Add(neckFloor, g.Multiply(lobeWeight, twinLobes))),
            g.Multiply(roundedProfile, g.Multiply(lobeWeight, twinDerivative)));
        var childWidthProfile = g.Lerp(profile, landedProfile, landingBlend);
        var childWidthProfileDerivative = g.Lerp(profileDerivative, landedDerivative, landingBlend);
        // Widen the rounded vertical arc while keeping its maximum amplitude at
        // 29mm plus the 6mm fan radius. H=P*(2-P) stays <=1, and its exact
        // derivative keeps the lobe shoulders round instead of thin sliced pieces.
        var landedHeightProfile = g.Multiply(landedProfile, g.Subtract(F(2), landedProfile));
        var landedHeightDerivative = g.Multiply(Mul(g.Subtract(one, landedProfile), 2), landedDerivative);
        var childHeightProfile = g.Lerp(heightProfile, landedHeightProfile, landingBlend);
        var childHeightProfileDerivative = g.Lerp(heightProfileDerivative, landedHeightDerivative, landingBlend);
        var childWidth = Add(g.Multiply(childWidthAmplitude, childWidthProfile), .006f);
        var childHeight = Add(g.Multiply(childHeightAmplitude, childHeightProfile), .006f);
        var childArch = g.Multiply(fragmentLive, g.Subtract(one, landingBlend));
        var childCenter = g.Add(fragmentCenter, g.Add(g.Scale(fragmentT,
            g.Multiply(g.Subtract(u, F(.5f)), childLength)),
            g.Scale(fragmentN, Mul(g.Multiply(arch, childArch), .014f))));
        var childDerivative = g.Add(g.Scale(fragmentT, childLength),
            g.Scale(fragmentN, Mul(g.Multiply(archDerivative, childArch), .014f)));

        var bodyPart = g.Less(part, F(.5f)); var attachedPart = g.Less(part, F(2.5f));
        ShaderExpr<T> Pick<T>(ShaderExpr<T> body, ShaderExpr<T> neck, ShaderExpr<T> fragment) where T : struct
            => g.Select(bodyPart, body, g.Select(attachedPart, neck, fragment));
        var center = Pick(bodyCenter, neckCenter, childCenter);
        var centerDerivative = Pick(bodyDerivative, neckDerivative, childDerivative);
        var across = Pick(bodyA, neckA, fragmentA);
        var normalAxis = Pick(bodyNormal, neckN, fragmentN);
        var tangent = Pick(bodyT, neckT, fragmentT);
        var radiusWidth = Pick(bodyWidth, neckWidth, childWidth);
        var radiusHeight = Pick(bodyHeight, neckHeight, childHeight);
        var widthDerivative = Pick(bodyWidthDerivative, neckWidthDerivative,
            g.Multiply(childWidthAmplitude, childWidthProfileDerivative));
        var heightDerivative = Pick(bodyHeightDerivative, neckHeightDerivative,
            g.Multiply(childHeightAmplitude, childHeightProfileDerivative));
        // Angular ripple is an unequal continuous cross-section, not repeated balls.
        var c2 = g.Multiply(cosine, cosine); var s2 = g.Multiply(sine, sine);
        var c3 = g.Subtract(Mul(g.Multiply(c2, cosine), 4), Mul(cosine, 3));
        var s3 = g.Subtract(Mul(sine, 3), Mul(g.Multiply(s2, sine), 4));
        var signedSeed = Add(Mul(seed, 2), -1);
        var cellAngular=g.Select(bodyPart,bodyAngular,zero);
        var tripleAmplitude=Add(Mul(cellAngular,.08f),.05f);
        var skewAmplitude=Add(Mul(cellAngular,.04f),.05f);
        var ripple = Add(g.Add(g.Multiply(c3,tripleAmplitude),g.Multiply(g.Multiply(signedSeed,g.Multiply(sine,cosine)),skewAmplitude)),1);
        var rippleDerivative=g.Add(g.Multiply(s3,Mul(tripleAmplitude,-3)),
            g.Multiply(g.Multiply(signedSeed,g.Subtract(c2,s2)),skewAmplitude));
        var verticalRipple=Add(g.Multiply(cellAngular,g.Add(Mul(cosine,.10f),Mul(g.Multiply(signedSeed,c3),.08f))),1);
        var verticalRippleD=g.Multiply(cellAngular,g.Add(Mul(sine,-.10f),Mul(g.Multiply(signedSeed,s3),-.24f)));
        var radialCosine = g.Multiply(cosine, ripple);
        var radialSine=g.Multiply(sine,verticalRipple);
        var radialSineD=g.Add(g.Multiply(cosine,verticalRipple),g.Multiply(sine,verticalRippleD));
        var position = g.Add(center, g.Add(g.Scale(across, g.Multiply(radiusWidth, radialCosine)),
            g.Scale(normalAxis, g.Multiply(radiusHeight, radialSine))));
        var du = g.Add(centerDerivative, g.Add(g.Scale(across, g.Multiply(widthDerivative, radialCosine)),
            g.Scale(normalAxis, g.Multiply(heightDerivative, radialSine))));
        var da = g.Add(g.Scale(across, g.Multiply(radiusWidth,
                g.Add(g.Scale(g.Multiply(sine, ripple), F(-1)), g.Multiply(cosine, rippleDerivative)))),
            g.Scale(normalAxis, g.Multiply(radiusHeight, radialSineD)));
        var normal = Unit(Cross(du, da), normalAxis);
        normal = g.Select(g.Less(u, F(.001f)), g.Scale(tangent, F(-1)),
            g.Select(g.Less(F(.999f), u), tangent, normal));
        return hasPeerInputs?(g.Scale(position,peerOutputFactor),g.Scale(normal,peerOutputFactor))
            :(position,normal);
    }
}
