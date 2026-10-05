using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    /// <summary>CPU-only owned-closure checks. Production SaveCurrent and GPU restore are separate integration checks.</summary>
    private static void DeferredOwnedCpuChecks(byte[] payload)
    {
        var package = DevelopmentPipelinePackage.Load(payload); var plan = package.ColorPipeline ?? throw new RenderContractException("DEFERRED_OWNED_PLAN_REQUIRED"); var deferred = package.Deferred ?? throw new RenderContractException("DEFERRED_OWNED_REQUIRED");
        Check("deferred-owned-version", payload.AsSpan(0, 4).SequenceEqual("DPV5"u8) && package.PayloadVersion == 4 && package.PostCacheKey is null && payload.Length <= DevelopmentPipelinePackage.MaximumBytes, "DPV5 identifies the complete Deferred closure and keeps the 512KiB wire budget.");
        var frame = DeferredOwnedReadFrame(payload); var savedPlan = JsonNode.Parse(frame.Files["color/plan.json"])!.AsObject(); var savedDeferred = savedPlan["deferred"]!.AsObject(); var savedBinding = savedDeferred["binding"]!.AsObject();
        Check("deferred-owned-plan-binding", savedPlan["schemaVersion"]!.GetValue<int>() == 10 && savedBinding["hash"]!.GetValue<string>() == deferred.Binding.ContentSha256 && savedDeferred["layoutHash"]!.GetValue<string>() == deferred.Layout.ContentSha256 && savedDeferred["lighting"]!["hash"]!.GetValue<string>() == deferred.Lighting.Manifest.CacheKey, "Plan10 stores the accepted packing, lighting product and current owned binding.");
        bool currentValues = true;
        foreach (var pair in deferred.Binding.Uniforms)
        {
            var values = savedBinding["uniforms"]![pair.Key]!.AsArray(); currentValues &= values.Count == pair.Value.Length;
            for (int i = 0; i < pair.Value.Length; i++) currentValues &= BitConverter.SingleToInt32Bits(values[i]!.GetValue<float>()) == BitConverter.SingleToInt32Bits(pair.Value[i]);
        }
        Check("deferred-owned-current-values", currentValues, "Every serialized current Uniform has the exact accepted float32 bits.");
        Check("deferred-owned-wire-reserialize", DeferredOwnedWriteFrame(frame).SequenceEqual(payload), "CPU decode and deterministic compression preserve every complete closure byte; production SaveCurrent is verified separately.");
        byte[] mutable = payload.ToArray(); var isolated = DevelopmentPipelinePackage.Load(mutable); Array.Clear(mutable);
        Check("deferred-owned-payload-copy", isolated.PayloadSha256 == package.PayloadSha256 && isolated.Deferred!.Binding.ContentSha256 == deferred.Binding.ContentSha256, "Mutation of supplied payload bytes cannot reach accepted declarations or products.");
        string bindingHash = deferred.Binding.ContentSha256; foreach (var values in deferred.Binding.Uniforms.Values) Array.Fill(values, 123f);
        var geometryFiles = deferred.DefaultGeometry.ExportFiles(); foreach (var bytes in geometryFiles.Values) Array.Fill(bytes, (byte)0);
        var lightingFiles = deferred.Lighting.ExportFiles(); foreach (var bytes in lightingFiles.Values) Array.Fill(bytes, (byte)0);
        var beforeInspection = plan.Inspect(); var inspected = plan.Inspect(); foreach (var pass in inspected) foreach (var values in pass.Uniforms.Values) Array.Fill(values, 456f);
        var afterInspection = plan.Inspect(); bool colorIsolated = beforeInspection.Length == afterInspection.Length && beforeInspection.Zip(afterInspection).All(pair => pair.First.Id == pair.Second.Id && pair.First.Uniforms.Count == pair.Second.Uniforms.Count && pair.First.Uniforms.All(u => pair.Second.Uniforms.TryGetValue(u.Key, out var values) && values.Select(BitConverter.SingleToInt32Bits).SequenceEqual(u.Value.Select(BitConverter.SingleToInt32Bits))));
        Check("deferred-owned-public-copies", colorIsolated && deferred.Binding.ContentSha256 == bindingHash && RenderGBufferPackage.LoadFiles(deferred.DefaultGeometry.ExportFiles()).Manifest.CacheKey == deferred.DefaultGeometry.Manifest.CacheKey && RenderGBufferLightingPackage.LoadFiles(deferred.Lighting.ExportFiles()).Manifest.CacheKey == deferred.Lighting.Manifest.CacheKey, "Public Uniform, Color inspection and product exports return independent data.");
        var geometry = deferred.GeometryPrograms.Values.Append(deferred.DefaultGeometry).DistinctBy(p => p.Manifest.CacheKey).ToDictionary(p => p.Manifest.CacheKey, StringComparer.Ordinal);
        var cubes = deferred.Binding.Cubes.Values.DistinctBy(c => c.ContentSha256).ToDictionary(c => c.ContentSha256, StringComparer.Ordinal);
        string json = RenderDeferredPipelineJson.Write(deferred, p => p.Manifest.CacheKey, p => p.Manifest.CacheKey, c => c.ContentSha256);
        var restored = RenderDeferredPipelineJson.Read(Encoding.UTF8.GetBytes(json), "", key => geometry[key], key => key == deferred.Lighting.Manifest.CacheKey ? deferred.Lighting : throw new RenderContractException("DEFERRED_OWNED_LIGHTING_REFERENCE"), key => cubes[key]);
        Check("deferred-owned-declaration-roundtrip", RenderDeferredPipelineJson.Write(restored, p => p.Manifest.CacheKey, p => p.Manifest.CacheKey, c => c.ContentSha256) == json && restored.Binding.ContentSha256 == bindingHash && restored.Binding.Shadows.All(p => deferred.Binding.Shadows[p.Key].ContentSha256 == p.Value.ContentSha256), "Public declaration JSON roundtrips current Light, Cube and full Shadow declarations without a filesystem or compiler.");
        Reject("deferred-owned-wire-budget", () => DevelopmentPipelinePackage.Load(new byte[DevelopmentPipelinePackage.MaximumBytes + 1]));
        Reject("deferred-owned-truncated", () => DevelopmentPipelinePackage.Load(payload[..^1]));
        var invalid = payload.ToArray(); invalid[0] ^= 1; Reject("deferred-owned-header", () => DevelopmentPipelinePackage.Load(invalid));
        invalid = payload.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(12), 2); Reject("deferred-owned-encoding", () => DevelopmentPipelinePackage.Load(invalid));
        invalid = payload.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(4), DevelopmentPipelinePackage.MaximumExpandedBytes + 1); Reject("deferred-owned-expanded-budget", () => DevelopmentPipelinePackage.Load(invalid));
        invalid = payload.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(4), BinaryPrimitives.ReadInt32LittleEndian(invalid.AsSpan(4)) - 1); Reject("deferred-owned-expanded-length", () => DevelopmentPipelinePackage.Load(invalid));
        invalid = payload.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(8), BinaryPrimitives.ReadInt32LittleEndian(invalid.AsSpan(8)) + 1); Reject("deferred-owned-compressed-length", () => DevelopmentPipelinePackage.Load(invalid));
        Reject("deferred-owned-outer-tail", () => DevelopmentPipelinePackage.Load(payload.Concat(new byte[] { 0 }).ToArray()));
        Reject("deferred-owned-expanded-tail", () => DevelopmentPipelinePackage.Load(DeferredOwnedWriteFrame(frame, appendTail: true)));
        var unused = DeferredOwnedCloneFrame(frame); unused.Files.Add("zzz/unused.json", "{}"u8.ToArray());
        DeferredOwnedRejectCode("deferred-owned-unused-file", "DEV_PIPELINE_DEFERRED_UNUSED_FILE", () => DevelopmentPipelinePackage.Load(DeferredOwnedWriteFrame(unused)));
        var outside = DeferredOwnedCloneFrame(frame); var declaration = JsonNode.Parse(outside.Files["color/plan.json"])!.AsObject(); declaration["deferred"]!["lighting"]!["path"] = "../../outside/package.json"; outside.Files["color/plan.json"] = Encoding.UTF8.GetBytes(declaration.ToJsonString());
        DeferredOwnedRejectCode("deferred-owned-external-reference", "DEV_PIPELINE_DEFERRED_REFERENCE", () => DevelopmentPipelinePackage.Load(DeferredOwnedWriteFrame(outside)));
        var budget = DeferredOwnedCloneFrame(frame); declaration = JsonNode.Parse(budget.Files["color/plan.json"])!.AsObject(); declaration["deferred"]!["memoryBudget"] = 0; budget.Files["color/plan.json"] = Encoding.UTF8.GetBytes(declaration.ToJsonString());
        DeferredOwnedRejectCode("deferred-owned-declaration-budget", "DEFERRED_MEMORY_BUDGET", () => DevelopmentPipelinePackage.Load(DeferredOwnedWriteFrame(budget)));
        var wrongBinding = DeferredOwnedCloneFrame(frame); declaration = JsonNode.Parse(wrongBinding.Files["color/plan.json"])!.AsObject(); declaration["deferred"]!["binding"]!["hash"] = new string('0', 64); wrongBinding.Files["color/plan.json"] = Encoding.UTF8.GetBytes(declaration.ToJsonString());
        DeferredOwnedRejectCode("deferred-owned-binding-hash", "GBUFFER_LIGHTING_BINDING_HASH", () => DevelopmentPipelinePackage.Load(DeferredOwnedWriteFrame(wrongBinding)));
        var wrongLayout = DeferredOwnedCloneFrame(frame); declaration = JsonNode.Parse(wrongLayout.Files["color/plan.json"])!.AsObject(); declaration["deferred"]!["layoutHash"] = new string('0', 64); wrongLayout.Files["color/plan.json"] = Encoding.UTF8.GetBytes(declaration.ToJsonString());
        DeferredOwnedRejectCode("deferred-owned-layout-hash", "DEFERRED_PIPELINE_LAYOUT_HASH", () => DevelopmentPipelinePackage.Load(DeferredOwnedWriteFrame(wrongLayout)));
    }
    private static void DeferredOwnedRejectCode(string name, string code, Action action)
    {
        try { action(); } catch (RenderContractException error) { Check(name, error.Code == code, "Expected " + code + "; observed " + error.Code); return; }
        Check(name, false, "An invalid owned closure was accepted.");
    }
    private sealed record DeferredOwnedFrame(byte[] Settings, SortedDictionary<string, byte[]> Files, int Encoding);
    private static DeferredOwnedFrame DeferredOwnedCloneFrame(DeferredOwnedFrame frame)
        => new(frame.Settings.ToArray(), new(frame.Files.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal), StringComparer.Ordinal), frame.Encoding);
    private static DeferredOwnedFrame DeferredOwnedReadFrame(byte[] payload)
    {
        int length = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(4)); var data = new byte[length];
        using (var decoder = new BrotliDecoder()) if (decoder.Decompress(payload.AsSpan(16), data, out int consumed, out int written) != OperationStatus.Done || consumed != payload.Length - 16 || written != length) throw new RenderContractException("DEFERRED_OWNED_FIXTURE_COMPRESSION");
        using var stream = new MemoryStream(data, false); using var reader = new BinaryReader(stream, Encoding.UTF8, true); byte[] settings = reader.ReadBytes(reader.ReadInt32()); int count = reader.ReadInt32(); var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++) { string name = Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadUInt16())); files.Add(name, reader.ReadBytes(reader.ReadInt32())); }
        if (stream.Position != stream.Length) throw new RenderContractException("DEFERRED_OWNED_FIXTURE_FRAMING"); return new(settings, files, BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(12)));
    }
    private static byte[] DeferredOwnedWriteFrame(DeferredOwnedFrame frame, bool appendTail = false)
    {
        using var stream = new MemoryStream(); using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(frame.Settings.Length); writer.Write(frame.Settings); writer.Write(frame.Files.Count);
            foreach (var file in frame.Files) { byte[] name = Encoding.UTF8.GetBytes(file.Key); writer.Write((ushort)name.Length); writer.Write(name); writer.Write(file.Value.Length); writer.Write(file.Value); }
            if (appendTail) writer.Write((byte)0);
        }
        byte[] data = stream.ToArray(), compressed = new byte[BrotliEncoder.GetMaxCompressedLength(data.Length)];
        if (!BrotliEncoder.TryCompress(data, compressed, out int count, quality: 5, window: 22)) throw new RenderContractException("DEFERRED_OWNED_FIXTURE_COMPRESSION");
        if (count + 16 > DevelopmentPipelinePackage.MaximumBytes && !BrotliEncoder.TryCompress(data, compressed, out count, quality: 9, window: 22)) throw new RenderContractException("DEFERRED_OWNED_FIXTURE_COMPRESSION");
        var result = new byte[count + 16]; "DPV5"u8.CopyTo(result); BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4), data.Length); BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8), count); BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12), frame.Encoding); compressed.AsSpan(0, count).CopyTo(result.AsSpan(16)); return result;
    }
}
