using System.Numerics;

namespace Engine.Rendering;

/// <summary>A decoded numeric surface record. Cold zero and canonical background have Valid=false and ObjectId=0.</summary>
public readonly record struct PackedTemporalSurfaceSample(float DeviceDepth, Vector3 WorldNormal, uint ObjectId, bool Valid);

/// <summary>
/// One RGBA32F numeric History for device depth, a finite octahedral 12+12-bit normal,
/// and exact low/high 16-bit ObjectId. Packing is explicit and leaves the existing full-precision APIs unchanged.
/// </summary>
public static class PackedTemporalSurfaceHistory
{
    public const int NormalBitsPerAxis = 12;
    public const int MaximumPackedNormal = 16777215;
    /// <summary>
    /// Conservative Euclidean error bound for the decoded unit normal, including float arithmetic margin.
    /// The exact-arithmetic bound is 2*sqrt(18)/4095 &lt; .002073. Reprojection subtracts .003 from its
    /// normalized normal dot product, so quantization never silently relaxes the author's cosine threshold.
    /// </summary>
    public const float NormalVectorErrorBound = .003f;
    public static Vector4 BackgroundRecord => new(1, 0, 0, 0);
    public static Vector4 ColdRecord => Vector4.Zero;

    private const string Invalid = "asfloat(2143289344)";
    private static string Finite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    private static ShaderNativeParameter V(string name) => new(name, ShaderValueType.Float4);
    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    private static bool Finite(Vector4 v) => Finite(new Vector3(v.X, v.Y, v.Z)) && float.IsFinite(v.W);
    private static string GuideSurface(string v) => "(" + v + ".x>=0.0&&" + v + ".x<1.0&&dot(" + v + ".yzw," + v + ".yzw)>=0.99&&dot(" + v + ".yzw," + v + ".yzw)<=1.01)";
    private static string IdentitySurface(string v) => "(" + v + ".z==0.0&&" + v + ".w==1.0&&all(" + v + ".xy>=0.0)&&all(" + v + ".xy<=65535.0)&&all(floor(" + v + ".xy)==" + v + ".xy)&&(" + v + ".x!=0.0||" + v + ".y!=0.0))";
    private static string PackedSurface(string v) => "(" + v + ".x>=0.0&&" + v + ".x<1.0&&" + v + ".y>=0.0&&" + v + ".y<=16777215.0&&floor(" + v + ".y)==" + v + ".y&&all(" + v + ".zw>=0.0)&&all(" + v + ".zw<=65535.0)&&all(floor(" + v + ".zw)==" + v + ".zw)&&(" + v + ".z!=0.0||" + v + ".w!=0.0))";
    private static string PackedValid(string v) => "(" + Finite(v) + "&&(" + PackedSurface(v) + "||all(" + v + "==float4(1.0,0.0,0.0,0.0))||all(" + v + "==float4(0.0))))";
    private static void Function(ShaderGraphBuilder graph, string name, ShaderValueType type,
        ShaderNativeParameter[] parameters, string expression, ShaderSemantic semantic = ShaderSemantic.None)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = new("<PackedTemporalSurfaceHistory>", Symbol: name) });

    /// <summary>
    /// Pack a current full-precision SurfaceGuideRecord and exact SurfaceIdentity record.
    /// Stored channels are (deviceDepth, qx+4096*qy, low16ObjectId, high16ObjectId).
    /// A visible surface requires a nonzero uint ID and unit-normal squared length in [.99,1.01].
    /// Background must be guide (1,0,0,0) and identity zero. Malformed input fails the GPU candidate guard.
    /// Store in an RGBA32F numeric History. ReprojectMotion reads the same-render-extent record through
    /// a raw integer texel load, independently of a supplied binding's sampler filter or address mode.
    /// </summary>
    public static ShaderExpr<ShaderFloat4> Record(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat4> currentGuide, ShaderExpr<ShaderFloat4> currentIdentity)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Function(graph, "packedTemporalSurfaceOct", ShaderValueType.Float2, [V("guide")],
            "guide.yz/max(abs(guide.y)+abs(guide.z)+abs(guide.w),0.00000001)");
        var oct = graph.Call<ShaderFloat2>("packedTemporalSurfaceOct", null, ShaderValue.From(currentGuide));
        Function(graph, "packedTemporalSurfaceFold", ShaderValueType.Float2,
            [new("p", ShaderValueType.Float2), V("guide")],
            "guide.w<0.0?float2((p.x>=0.0?1.0:-1.0)*(1.0-abs(p.y)),(p.y>=0.0?1.0:-1.0)*(1.0-abs(p.x))):p");
        var folded = graph.Call<ShaderFloat2>("packedTemporalSurfaceFold", null, ShaderValue.From(oct), ShaderValue.From(currentGuide));
        Function(graph, "packedTemporalSurfaceQuantize", ShaderValueType.Float2, [new("p", ShaderValueType.Float2)],
            "floor(clamp(p*0.5+0.5,float2(0.0),float2(1.0))*4095.0+0.5)");
        var quantized = graph.Call<ShaderFloat2>("packedTemporalSurfaceQuantize", null, ShaderValue.From(folded));
        Function(graph, "packedTemporalSurfaceRecord", ShaderValueType.Float4,
            [V("guide"), V("identity"), new("q", ShaderValueType.Float2)],
            "(" + Finite("guide") + "&&" + Finite("identity") + "?(" + GuideSurface("guide") + "&&" + IdentitySurface("identity")
            + "?float4(guide.x,q.x+4096.0*q.y,identity.xy):(all(guide==float4(1.0,0.0,0.0,0.0))&&all(identity==float4(0.0))?float4(1.0,0.0,0.0,0.0):float4(" + Invalid + "))):float4(" + Invalid + "))");
        return graph.Call<ShaderFloat4>("packedTemporalSurfaceRecord", null, ShaderValue.From(currentGuide), ShaderValue.From(currentIdentity), ShaderValue.From(quantized));
    }

    private static ShaderExpr<ShaderFloat3> DecodeNormal(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat4> packed)
    {
        Function(graph, "packedTemporalSurfaceUnpackOct", ShaderValueType.Float2, [V("packed")],
            "float2(packed.y-floor(packed.y/4096.0)*4096.0,floor(packed.y/4096.0))*(2.0/4095.0)-1.0");
        var oct = graph.Call<ShaderFloat2>("packedTemporalSurfaceUnpackOct", null, ShaderValue.From(packed));
        Function(graph, "packedTemporalSurfaceUnfold", ShaderValueType.Float3, [new("p", ShaderValueType.Float2)],
            "1.0-abs(p.x)-abs(p.y)<0.0?float3((p.x>=0.0?1.0:-1.0)*(1.0-abs(p.y)),(p.y>=0.0?1.0:-1.0)*(1.0-abs(p.x)),1.0-abs(p.x)-abs(p.y)):float3(p,1.0-abs(p.x)-abs(p.y))");
        var unfolded = graph.Call<ShaderFloat3>("packedTemporalSurfaceUnfold", null, ShaderValue.From(oct));
        Function(graph, "packedTemporalSurfaceUnitNormal", ShaderValueType.Float3,
            [new("n", ShaderValueType.Float3)], "normalize(n)", ShaderSemantic.WorldNormal);
        return graph.Call<ShaderFloat3>("packedTemporalSurfaceUnitNormal", null, ShaderValue.From(unfolded));
    }

    /// <summary>Decode a stored guide. The normal is quantized; cold/background produce canonical (1,0,0,0).</summary>
    public static ShaderExpr<ShaderFloat4> DecodeGuide(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat4> packed)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var normal = DecodeNormal(graph, packed);
        Function(graph, "packedTemporalSurfaceGuide", ShaderValueType.Float4,
            [V("packed"), new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "(" + PackedValid("packed") + "?(" + PackedSurface("packed") + "?float4(packed.x,normal):float4(1.0,0.0,0.0,0.0)):float4(" + Invalid + "))");
        return graph.Call<ShaderFloat4>("packedTemporalSurfaceGuide", null, ShaderValue.From(packed), ShaderValue.From(normal));
    }

    /// <summary>Decode exact low16/high16 identity, zero, validity. Cold/background are all zero.</summary>
    public static ShaderExpr<ShaderFloat4> DecodeIdentity(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat4> packed)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Function(graph, "packedTemporalSurfaceIdentity", ShaderValueType.Float4, [V("packed")],
            "(" + PackedValid("packed") + "?(" + PackedSurface("packed") + "?float4(packed.zw,0.0,1.0):float4(0.0)):float4(" + Invalid + "))");
        return graph.Call<ShaderFloat4>("packedTemporalSurfaceIdentity", null, ShaderValue.From(packed));
    }

    /// <summary>
    /// Validate one nearest old packed donor against typed Motion, current full-precision guide and exact same-frame ID.
    /// previousPacked must have the current render extent. A raw integer texel load bypasses its sampler filter/address mode;
    /// HDR ResolveSurface still reads the identical nearest donor center.
    /// Depth and ID remain exact. Normal dot acceptance subtracts NormalVectorErrorBound; a cosine threshold above
    /// .997 conservatively rejects all History. Malformed finite records/configuration fail the GPU candidate guard.
    /// Feed this same-graph result to TemporalAntiAliasing.ResolveSurface; stores and History clocks remain explicit.
    /// </summary>
    public static ShaderTemporalSurface ReprojectMotion(ShaderGraphBuilder graph, ShaderMotionSample motion,
        ShaderSampled2D currentIdentity, ShaderExpr<ShaderFloat4> currentGuide, ShaderSampled2D previousPacked,
        ShaderExpr<ShaderFloat> deviceDepthThreshold, ShaderExpr<ShaderFloat> normalCosThreshold)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(motion);
        if (previousPacked is null || previousPacked.Kind != "storageBuffer" || previousPacked.Semantic != ShaderSemantic.None)
            throw new RenderContractException("PACKED_TEMPORAL_RESOURCE");
        var center = RenderViewShader.TexelUv(graph, graph.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None));
        var donor = RenderViewShader.TexelUv(graph, motion.PreviousUv);
        Function(graph, "packedTemporalSurfaceDonorTexel", ShaderValueType.Float2,
            [new("uv", ShaderValueType.Float2), new("texelSize", ShaderValueType.Float2)], "floor(uv/texelSize)");
        var texel = graph.Call<ShaderFloat2>("packedTemporalSurfaceDonorTexel", null,
            ShaderValue.From(donor), ShaderValue.From(RenderViewShader.TexelSize(graph)));
        var old = graph.LoadBufferTexel(previousPacked, texel);
        var oldGuide = DecodeGuide(graph, old);
        var identity = RenderMotionShader.SurfaceIdentity(graph, currentIdentity, center);
        string configuration = Finite("depthTolerance") + "&&depthTolerance>0.0&&depthTolerance<1.0&&" + Finite("normalCos") + "&&normalCos>=0.0&&normalCos<=1.0";
        string currentValid = "((" + GuideSurface("guide") + "&&" + IdentitySurface("identity") + ")||(all(guide==float4(1.0,0.0,0.0,0.0))&&all(identity==float4(0.0))))";
        Function(graph, "packedTemporalSurfaceStoredContract", ShaderValueType.Bool, [V("packed")], PackedValid("packed"));
        var storedContract = graph.Call<ShaderBool>("packedTemporalSurfaceStoredContract", null, ShaderValue.From(old));
        Function(graph, "packedTemporalSurfaceCurrentContract", ShaderValueType.Bool, [V("guide"), V("identity")],
            Finite("guide") + "&&" + Finite("identity") + "&&" + currentValid);
        var currentContract = graph.Call<ShaderBool>("packedTemporalSurfaceCurrentContract", null, ShaderValue.From(currentGuide), ShaderValue.From(identity));
        string accepted = "motionValid&&" + GuideSurface("guide") + "&&" + PackedSurface("old") + "&&all(identity.xy==old.zw)"
            + "&&abs(old.x-expectedDepth)<=depthTolerance&&dot(guide.yzw,oldGuide.yzw)/max(sqrt(dot(guide.yzw,guide.yzw)*dot(oldGuide.yzw,oldGuide.yzw)),0.00000001)-0.003>=normalCos";
        Function(graph, "packedTemporalSurfaceDecision", ShaderValueType.Float4,
            [new("uv", ShaderValueType.Float2), new("motionValid", ShaderValueType.Bool), new("expectedDepth", ShaderValueType.Float),
             V("guide"), V("identity"), V("old"), V("oldGuide"), new("depthTolerance", ShaderValueType.Float), new("normalCos", ShaderValueType.Float),
             new("storedContract", ShaderValueType.Bool), new("currentContract", ShaderValueType.Bool)],
            "(" + configuration + "&&" + Finite("expectedDepth") + "&&" + Finite("uv")
            + "&&storedContract&&currentContract?float4(uv,(" + accepted + "?1.0:0.0),1.0):float4(" + Invalid + "))");
        var decision = graph.Call<ShaderFloat4>("packedTemporalSurfaceDecision", null, ShaderValue.From(donor), ShaderValue.From(motion.Valid), ShaderValue.From(motion.PreviousDeviceDepth),
            ShaderValue.From(currentGuide), ShaderValue.From(identity), ShaderValue.From(old), ShaderValue.From(oldGuide), ShaderValue.From(deviceDepthThreshold), ShaderValue.From(normalCosThreshold),
            ShaderValue.From(storedContract), ShaderValue.From(currentContract));
        Function(graph, "packedTemporalSurfaceUv", ShaderValueType.Float2, [V("decision")], "decision.xy");
        Function(graph, "packedTemporalSurfaceAccepted", ShaderValueType.Bool, [V("decision")], "decision.z==1.0&&decision.w==1.0");
        return new(graph, decision, graph.Call<ShaderFloat2>("packedTemporalSurfaceUv", null, ShaderValue.From(decision)),
            graph.Call<ShaderBool>("packedTemporalSurfaceAccepted", null, ShaderValue.From(decision))) { PreviousGuide = oldGuide, CurrentIdentity = identity };
    }

    /// <summary>Independent double-precision diagnostic encoding; background uses depth=1/id=0. No normal bits are reinterpreted as float.</summary>
    public static Vector4 Encode(float deviceDepth, Vector3 worldNormal, uint objectId)
    {
        if (!float.IsFinite(deviceDepth) || deviceDepth is < 0 or > 1 || !Finite(worldNormal)) throw new RenderContractException("PACKED_TEMPORAL_INPUT");
        if (deviceDepth == 1)
        {
            if (objectId != 0) throw new RenderContractException("PACKED_TEMPORAL_IDENTITY");
            return BackgroundRecord;
        }
        double length2 = (double)worldNormal.X * worldNormal.X + (double)worldNormal.Y * worldNormal.Y + (double)worldNormal.Z * worldNormal.Z;
        if (objectId == 0 || length2 is < .99 or > 1.01) throw new RenderContractException("PACKED_TEMPORAL_INPUT");
        double l1 = Math.Abs((double)worldNormal.X) + Math.Abs((double)worldNormal.Y) + Math.Abs((double)worldNormal.Z);
        double x = worldNormal.X / l1, y = worldNormal.Y / l1;
        if (worldNormal.Z < 0) (x, y) = ((x >= 0 ? 1 : -1) * (1 - Math.Abs(y)), (y >= 0 ? 1 : -1) * (1 - Math.Abs(x)));
        int qx = (int)Math.Floor(Math.Clamp(x * .5 + .5, 0, 1) * 4095 + .5);
        int qy = (int)Math.Floor(Math.Clamp(y * .5 + .5, 0, 1) * 4095 + .5);
        return new(deviceDepth, qx + 4096 * qy, objectId & 65535u, objectId >> 16);
    }

    /// <summary>Independent diagnostic decode. Malformed integers, zero visible identity, and noncanonical sentinels are rejected.</summary>
    public static PackedTemporalSurfaceSample Decode(Vector4 packed)
    {
        if (!Finite(packed)) throw new RenderContractException("PACKED_TEMPORAL_RECORD");
        if (packed == Vector4.Zero || packed == BackgroundRecord) return new(packed.X, Vector3.Zero, 0, false);
        static bool Integer(float value, float maximum) => value >= 0 && value <= maximum && MathF.Floor(value) == value;
        if (packed.X is < 0 or >= 1 || !Integer(packed.Y, MaximumPackedNormal) || !Integer(packed.Z, 65535) || !Integer(packed.W, 65535)
            || packed.Z == 0 && packed.W == 0) throw new RenderContractException("PACKED_TEMPORAL_RECORD");
        int code = (int)packed.Y; double x = (code & 4095) * (2.0 / 4095) - 1, y = (code >> 12) * (2.0 / 4095) - 1;
        double z = 1 - Math.Abs(x) - Math.Abs(y);
        if (z < 0) (x, y) = ((x >= 0 ? 1 : -1) * (1 - Math.Abs(y)), (y >= 0 ? 1 : -1) * (1 - Math.Abs(x)));
        double inv = 1 / Math.Sqrt(x * x + y * y + z * z);
        return new(packed.X, new((float)(x * inv), (float)(y * inv), (float)(z * inv)), (uint)packed.Z | ((uint)packed.W << 16), true);
    }

    /// <summary>Diagnostic equivalent of donor acceptance. Input guide is exact current depth + unit world normal; ID remains an exact uint.</summary>
    public static bool Accept(Vector4 currentGuide, uint currentObjectId, Vector4 previousPacked, float expectedDepth, bool motionValid,
        float deviceDepthThreshold, float normalCosThreshold)
    {
        if (!Finite(currentGuide) || !float.IsFinite(expectedDepth) || !float.IsFinite(deviceDepthThreshold) || deviceDepthThreshold is <= 0 or >= 1
            || !float.IsFinite(normalCosThreshold) || normalCosThreshold is < 0 or > 1) throw new RenderContractException("PACKED_TEMPORAL_INPUT");
        var old = Decode(previousPacked); var currentNormal = new Vector3(currentGuide.Y, currentGuide.Z, currentGuide.W);
        if (currentGuide == BackgroundRecord && currentObjectId == 0) return false;
        double currentLength2 = (double)currentNormal.X * currentNormal.X + (double)currentNormal.Y * currentNormal.Y + (double)currentNormal.Z * currentNormal.Z;
        if (currentGuide.X is < 0 or >= 1 || currentObjectId == 0 || currentLength2 is < .99 or > 1.01) throw new RenderContractException("PACKED_TEMPORAL_INPUT");
        if (!motionValid || !old.Valid || currentObjectId != old.ObjectId || Math.Abs((double)old.DeviceDepth - expectedDepth) > deviceDepthThreshold) return false;
        double oldLength2 = (double)old.WorldNormal.X * old.WorldNormal.X + (double)old.WorldNormal.Y * old.WorldNormal.Y + (double)old.WorldNormal.Z * old.WorldNormal.Z;
        double cosine = ((double)currentNormal.X * old.WorldNormal.X + (double)currentNormal.Y * old.WorldNormal.Y + (double)currentNormal.Z * old.WorldNormal.Z) / Math.Sqrt(currentLength2 * oldLength2);
        return cosine - NormalVectorErrorBound >= normalCosThreshold;
    }
}
