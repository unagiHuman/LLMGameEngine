using System.Globalization;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    /// <summary>Diagnostic CPU checks and a game-authorable Shader example; this does not certify GPU execution.</summary>
    private static void PackedSurfaceHistoryCpuChecks()
    {
        Vector3[] axes = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];
        uint[] ids = [1, 65535, 65536, 16777216, 16777217, 0x80000001, uint.MaxValue];
        bool exact = true; double maximum = 0;
        foreach (var normal in axes) foreach (uint id in ids)
        {
            var packed = PackedTemporalSurfaceHistory.Encode(.375f, normal, id);
            var decoded = PackedTemporalSurfaceHistory.Decode(packed);
            exact &= decoded.Valid && decoded.ObjectId == id && BitConverter.SingleToInt32Bits(decoded.DeviceDepth) == BitConverter.SingleToInt32Bits(.375f)
                && packed.Y >= 0 && packed.Y <= PackedTemporalSurfaceHistory.MaximumPackedNormal && MathF.Floor(packed.Y) == packed.Y;
            maximum = Math.Max(maximum, Vector3.Distance(normal, decoded.WorldNormal));
        }
        // Deterministic directions cross every octant and the fold seams. The bound is analytical; this finite scan is evidence only.
        for (int latitude = 0; latitude <= 96; latitude++) for (int longitude = 0; longitude < 192; longitude++)
        {
            double theta = Math.PI * latitude / 96, phi = 2 * Math.PI * longitude / 192;
            var n = Vector3.Normalize(new Vector3((float)(Math.Sin(theta) * Math.Cos(phi)), (float)(Math.Sin(theta) * Math.Sin(phi)), (float)Math.Cos(theta)));
            var packed = PackedTemporalSurfaceHistory.Encode(.8123457f, n, 0xfffe8001);
            var d = PackedTemporalSurfaceHistory.Decode(packed);
            maximum = Math.Max(maximum, Vector3.Distance(n, d.WorldNormal));
            exact &= d.Valid && d.ObjectId == 0xfffe8001 && BitConverter.SingleToInt32Bits(d.DeviceDepth) == BitConverter.SingleToInt32Bits(.8123457f)
                && Math.Abs(d.WorldNormal.LengthSquared() - 1) < .000001;
        }
        Check("packed-surface-exact-id-depth", exact, "Depth float bits and all 32 ObjectId bits are preserved, including IDs above the exact single-float integer range.");
        Check("packed-surface-oct-error", maximum < PackedTemporalSurfaceHistory.NormalVectorErrorBound,
            "Independent double oct encode/decode axes/seams/lattice maximum Euclidean error=" + maximum.ToString("R", CultureInfo.InvariantCulture) + "; public bound=.003.");
        Check("packed-surface-cold-background", !PackedTemporalSurfaceHistory.Decode(Vector4.Zero).Valid
            && !PackedTemporalSurfaceHistory.Decode(PackedTemporalSurfaceHistory.Encode(1, Vector3.Zero, 0)).Valid
            && PackedTemporalSurfaceHistory.Encode(1, Vector3.Zero, 0) == PackedTemporalSurfaceHistory.BackgroundRecord,
            "Cold zero and canonical depth-one background have invalid surface identity.");

        var old = PackedTemporalSurfaceHistory.Encode(.5f, Vector3.UnitY, 0x80000001);
        var guide = new Vector4(.5f, 0, 1, 0);
        Check("packed-surface-acceptance", PackedTemporalSurfaceHistory.Accept(guide, 0x80000001, old, .5f, true, .002f, .9f)
            && !PackedTemporalSurfaceHistory.Accept(guide, 0x80000000, old, .5f, true, .002f, .9f)
            && !PackedTemporalSurfaceHistory.Accept(guide, 0x80000001, old, .51f, true, .002f, .9f)
            && !PackedTemporalSurfaceHistory.Accept(guide, 0x80000001, old, .5f, false, .002f, .9f)
            && !PackedTemporalSurfaceHistory.Accept(guide, 0x80000001, Vector4.Zero, .5f, true, .002f, .9f),
            "The same donor requires matching exact ID, previous depth, typed Motion validity and noncold surface.");
        Check("packed-surface-strict-normal-cold", !PackedTemporalSurfaceHistory.Accept(guide, 0x80000001, old, .5f, true, .002f, 1),
            "An exact cosine threshold cannot be satisfied by a lossy normal History; no silent tolerance relaxation.");
        bool conservative = true; int accepted = 0;
        foreach (float threshold in new[] { .8f, .9f, .99f }) for (int i = 0; i < 1024; i++)
        {
            double z = -1 + 2.0 * i / 1023, phi = i * 2.399963229728653;
            var n = Vector3.Normalize(new Vector3((float)(Math.Sqrt(1 - z * z) * Math.Cos(phi)), (float)(Math.Sqrt(1 - z * z) * Math.Sin(phi)), (float)z));
            var tangent = Vector3.Normalize(Vector3.Cross(n, Math.Abs(n.X) < .8f ? Vector3.UnitX : Vector3.UnitY));
            double cosine = threshold + (i % 9 - 4) * .001;
            var current = Vector3.Normalize(n * (float)cosine + tangent * (float)Math.Sqrt(1 - cosine * cosine));
            var currentGuide = new Vector4(.5f, current.X, current.Y, current.Z);
            if (PackedTemporalSurfaceHistory.Accept(currentGuide, 13, PackedTemporalSurfaceHistory.Encode(.5f, n, 13), .5f, true, .002f, threshold))
            {
                accepted++;
                double trueCosine = ((double)n.X * current.X + (double)n.Y * current.Y + (double)n.Z * current.Z) / Math.Sqrt((double)n.LengthSquared() * current.LengthSquared());
                conservative &= trueCosine >= threshold;
            }
        }
        Check("packed-surface-no-quantization-false-accept", conservative && accepted > 0,
            "Directions at either side of each original cosine boundary only accept when the original unquantized test also accepts; accepted=" + accepted + ".");
        Reject("packed-surface-record-fractional-normal", () => PackedTemporalSurfaceHistory.Decode(old with { Y = .5f }));
        Reject("packed-surface-record-normal-overflow", () => PackedTemporalSurfaceHistory.Decode(old with { Y = 16777216 }));
        Reject("packed-surface-record-fractional-id", () => PackedTemporalSurfaceHistory.Decode(old with { Z = .5f }));
        Reject("packed-surface-record-id-overflow", () => PackedTemporalSurfaceHistory.Decode(old with { W = 65536 }));
        Reject("packed-surface-record-nonfinite", () => PackedTemporalSurfaceHistory.Decode(old with { X = float.NaN }));
        Reject("packed-surface-record-zero-visible-id", () => PackedTemporalSurfaceHistory.Decode(new(.5f, old.Y, 0, 0)));
        Reject("packed-surface-record-noncanonical-background", () => PackedTemporalSurfaceHistory.Decode(new(1, old.Y, 0, 0)));
        Reject("packed-surface-zero-normal", () => PackedTemporalSurfaceHistory.Encode(.5f, Vector3.Zero, 1));
        Reject("packed-surface-zero-visible-id", () => PackedTemporalSurfaceHistory.Encode(.5f, Vector3.UnitY, 0));
        Reject("packed-surface-invalid-threshold", () => PackedTemporalSurfaceHistory.Accept(guide, 0x80000001, old, .5f, true, 0, .9f));

        var recordGraph = new ShaderGraphBuilder();
        var record = PackedTemporalSurfaceHistory.Record(recordGraph, recordGraph.Input<ShaderFloat4>("currentGuide"), recordGraph.Input<ShaderFloat4>("currentIdentity"));
        var program = recordGraph.Build("packedSurfaceMinimal", record);
        var oldNativeGraph = new ShaderGraphBuilder();
        oldNativeGraph.RegisterNative(new("oldNativeNumeric", ShaderValueType.Float4, ShaderSemantic.None, [new("value", ShaderValueType.Float4)],
            "value", [ShaderStage.Compute], ["float32"]));
        var oldNativeProgram = oldNativeGraph.Build("oldNativeMinimal", oldNativeGraph.Call<ShaderFloat4>("oldNativeNumeric", null,
            ShaderValue.From(oldNativeGraph.Input<ShaderFloat4>("value"))));
        Check("packed-surface-public-shader-json", ShaderProgram.ParseJson(program.CanonicalJson).IrSha256 == program.IrSha256
            && program.IrSchemaVersion == oldNativeProgram.IrSchemaVersion && program.OutputSemantic == ShaderSemantic.None,
            "Game-side C# creates a numeric packed producer through existing native expression contracts and unchanged IR/schema machinery.");
        var reprojectionGraph = new ShaderGraphBuilder();
        var uv = reprojectionGraph.Input<ShaderFloat2>("uv");
        var identity = reprojectionGraph.Motion2D("sameViewIdentity");
        var motion = new ShaderMotionSample(uv, reprojectionGraph.Constant(.5f), reprojectionGraph.Constant(true), reprojectionGraph.Constant(Vector2.Zero));
        var surface = PackedTemporalSurfaceHistory.ReprojectMotion(reprojectionGraph, motion, identity, reprojectionGraph.Input<ShaderFloat4>("currentGuide"),
            reprojectionGraph.StorageBuffer("oldPackedSurface"), reprojectionGraph.Constant(.002f), reprojectionGraph.Constant(.8f));
        var resolve = TemporalAntiAliasing.ResolveSurface(reprojectionGraph, reprojectionGraph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor),
            reprojectionGraph.ColorBuffer("currentColor", ShaderSemantic.LinearColor), reprojectionGraph.ColorBuffer("oldColor", ShaderSemantic.LinearColor), surface, reprojectionGraph.Constant(.8f));
        var resolveProgram = reprojectionGraph.Build("packedSurfaceResolveMinimal", resolve.Color);
        Check("packed-surface-public-resolve-json", ShaderProgram.ParseJson(resolveProgram.CanonicalJson).IrSha256 == resolveProgram.IrSha256
            && resolveProgram.Resources.Count(r => r.Kind == "storageBuffer") == 1
            && resolveProgram.Nodes.Any(n => n.Operation == "SampleBufferTexel" && n.Name == "oldPackedSurface")
            && !resolveProgram.Nodes.Any(n => n.Operation == "Sample2D" && n.Name == "oldPackedSurface")
            && resolveProgram.IrSchemaVersion == 20,
            "One numeric Surface History supplies depth, quantized normal and exact ID through existing IR20 raw texel load; sampler filter/address cannot mix records.");
    }
}
