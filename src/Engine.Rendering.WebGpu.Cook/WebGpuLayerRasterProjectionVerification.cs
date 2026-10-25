using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>CPU-only provenance checks; no Slang process, browser, or GPU is opened.</summary>
internal static class WebGpuLayerRasterProjectionVerification
{
    internal static async Task RunAsync(string outputDirectory)
    {
        string output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output) || File.Exists(output)) throw new ArgumentException("Verification output must be new.");
        var checks = new List<(string Name, bool Passed)>();
        void Check(string name, bool passed)
        {
            checks.Add((name, passed));
            if (!passed) throw new InvalidOperationException("Layer projection verification failed: " + name);
        }
        void Reject(string name, Func<string?> action)
        {
            bool rejected = false;
            try { action(); } catch (WebGpuShaderCookException error) { rejected = error.Code == "WEBGPU_LAYER_RASTER_PROJECTION"; }
            Check(name, rejected);
        }
        string H(char c) => new(c, 64);
        var defaultRow = new WebGpuLayerRasterProjectionProgram(":default", MaterialShaderAuthoring.SurfaceFragment().IrSha256,
            MaterialShaderAuthoring.Vertex().IrSha256, H('2'), H('3'), H('4'));
        var material = new WebGpuLayerRasterProjectionProgram("fixture-material", H('5'), H('6'), H('7'), H('8'), H('9'));
        string? Make(IEnumerable<WebGpuLayerRasterProjectionProgram> rows, string plan = "", string vertex = "")
            => WebGpuLayerRasterProjection.Create(RenderGBufferLayout.StandardHalfWithSurfaceUvAndDeformation,
                RenderGBufferLayout.StandardHalf, plan.Length == 0 ? H('0') : plan, H('1'), vertex.Length == 0 ? H('a') : vertex, rows);
        string receipt = Make([material, defaultRow])!;
        using var parsed = JsonDocument.Parse(receipt); var root = parsed.RootElement;
        Check("fixed-schema-and-key-order", root.EnumerateObject().Select(p => p.Name).SequenceEqual(new[] {
            "schemaVersion", "abi", "authorPlanSha256", "primaryLayoutSha256", "targetLayoutSha256",
            "primaryVertexWgslSha256", "targetVertexWgslSha256", "planeMappings", "copyObjectIds", "programs", "proofSha256" }));
        Check("stock-default-explicit-and-first", root.GetProperty("programs")[0].GetProperty("id").GetString() == ":default"
            && root.GetProperty("programs")[0].GetProperty("sharedFragmentSha256").GetString() == defaultRow.SharedFragmentSha256);
        Check("all-three-planes-and-identity", root.GetProperty("planeMappings").EnumerateArray().Select(p => p.GetInt32()).SequenceEqual(new[] { 0, 1, 2 })
            && root.GetProperty("copyObjectIds").GetBoolean() && root.GetProperty("programs").GetArrayLength() == 2);
        Check("input-enumeration-order-independent", receipt == Make([defaultRow, material]));
        string payload = receipt[..receipt.LastIndexOf(",\"proofSha256\":", StringComparison.Ordinal)] + "}";
        Check("proof-binds-fixed-canonical-payload", root.GetProperty("proofSha256").GetString()
            == WebGpuShaderCooker.Hash(Encoding.UTF8.GetBytes(WebGpuLayerRasterProjection.Abi + "\n" + payload)));
        Check("author-plan-change-invalidates-proof", receipt != Make([defaultRow, material], H('b')));
        Check("vertex-change-invalidates-proof", receipt != Make([defaultRow, material], vertex: H('c')));
        Check("shared-fragment-change-invalidates-proof", receipt != Make([defaultRow, material with { SharedFragmentSha256 = H('d') }]));
        Check("shared-vertex-change-invalidates-proof", receipt != Make([defaultRow, material with { SharedVertexSha256 = H('e') }]));
        Check("primary-full-change-invalidates-proof", receipt != Make([defaultRow, material with { PrimaryFullWgslSha256 = H('f') }]));
        Check("layer-artifact-change-invalidates-proof", receipt != Make([defaultRow, material with { TargetBaseWgslSha256 = H('a') }]));
        var baseRows = new[] { defaultRow with { PrimaryFullWgslSha256 = null }, material with { PrimaryFullWgslSha256 = null } };
        string baseReceipt = WebGpuLayerRasterProjection.Create(RenderGBufferLayout.StandardHalf, RenderGBufferLayout.StandardHalf,
            H('0'), H('1'), H('a'), baseRows)!;
        using var baseParsed = JsonDocument.Parse(baseReceipt);
        Check("base-primary-has-explicit-null-full", baseParsed.RootElement.GetProperty("programs").EnumerateArray()
            .All(p => p.GetProperty("primaryFullWgslSha256").ValueKind == JsonValueKind.Null));
        Check("unsupported-target-omits-receipt", WebGpuLayerRasterProjection.Create(RenderGBufferLayout.StandardHalfWithSurfaceUv,
            RenderGBufferLayout.StandardHalfWithSurfaceUv, H('0'), H('1'), H('a'), [defaultRow]) is null);
        Reject("missing-default-rejected", () => Make([material]));
        Reject("duplicate-material-rejected", () => Make([defaultRow, material, material]));
        Reject("non-ascii-id-rejected", () => Make([defaultRow, material with { Id = "素材" }]));
        Reject("malformed-hash-rejected", () => Make([defaultRow, material], "bad"));
        Reject("missing-full-product-rejected", () => Make([defaultRow, material with { PrimaryFullWgslSha256 = null }]));
        Directory.CreateDirectory(output);
        await File.WriteAllTextAsync(Path.Combine(output, "projection-schema-sample.json"), receipt);
        using var bytes = new MemoryStream();
        using (var writer = new Utf8JsonWriter(bytes))
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("scope", "CPU-only Cook provenance schema and dependency binding; not raster equality or GPU timing.");
            writer.WriteNumber("checkCount", checks.Count); writer.WriteNumber("passedCount", checks.Count);
            writer.WriteStartArray("checks"); foreach (var check in checks) { writer.WriteStartObject(); writer.WriteString("name", check.Name); writer.WriteBoolean("passed", check.Passed); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        await File.WriteAllBytesAsync(Path.Combine(output, "verification.json"), bytes.ToArray());
    }
}
