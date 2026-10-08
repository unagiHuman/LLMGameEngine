using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static void GBufferHalfCpuChecks()
    {
        // Immutable v1 witness from water-surface/gpu-v3/cook/cook-0021, before half storage was added.
        const string legacyJson = "{\"schemaVersion\":1,\"id\":\"surface-standard\",\"attachments\":[{\"id\":\"base-metal\",\"format\":\"RGBA32_SFLOAT\",\"channels\":[\"BaseColorR\",\"BaseColorG\",\"BaseColorB\",\"Metallic\"],\"clear\":[0,0,0,0]},{\"id\":\"normal-rough\",\"format\":\"RGBA32_SFLOAT\",\"channels\":[\"NormalX\",\"NormalY\",\"NormalZ\",\"Roughness\"],\"clear\":[0,0,0,0]},{\"id\":\"emission-coverage\",\"format\":\"RGBA32_SFLOAT\",\"channels\":[\"EmissionR\",\"EmissionG\",\"EmissionB\",\"Coverage\"],\"clear\":[0,0,0,0]}],\"objectIdLocation\":3,\"objectIdFormat\":\"R32_UINT\",\"objectIdClear\":0,\"depthMeaning\":\"device-depth-zero-to-one\",\"depthClear\":1}";
        const string legacyHash = "fd2a36d72110a9d1e3b393cd7ff45e47c64e94b9ce917ee7fe309522cad2f1bf";
        var standard = RenderGBufferLayout.Standard;
        Check("gbuffer-half-legacy-witness", standard.Version == 1 && standard.CanonicalJson == legacyJson
            && standard.ContentSha256 == legacyHash && standard.LogicalBytes(1920, 1080) == 116121600,
            "The previous GPU product's immutable Standard v1 JSON/hash and full-float logical bytes remain exact.");
        var explicit32 = new RenderGBufferLayout("surface-standard", standard.Attachments.Select(a =>
            new RenderGBufferAttachment(a.Id, RenderGBufferAttachmentFormat.Rgba32Float, a.Channels)));
        Check("gbuffer-half-explicit-full-float", explicit32.CanonicalJson == legacyJson && explicit32.ContentSha256 == legacyHash,
            "Explicit Rgba32Float produces the same declaration as the existing constructor/default.");
        var half = RenderGBufferLayout.StandardHalf;
        Check("gbuffer-half-storage", half.Version == 2 && half.Attachments.All(a => a.StorageFormat == RenderGBufferAttachmentFormat.Rgba16Float
            && a.Format == "RGBA16_SFLOAT" && a.BytesPerPixel == 8) && half.ObjectIdFormat == "R32_UINT",
            "Half is explicit per attachment, keeps float32 shader values, and leaves the exact uint identity separate.");
        var restored = RenderGBufferLayout.ParseJson(half.CanonicalJson);
        Check("gbuffer-half-roundtrip", restored.CanonicalJson == half.CanonicalJson && restored.ContentSha256 == half.ContentSha256
            && restored.Version == 2 && half.ContentSha256 != standard.ContentSha256,
            "Owned v2 retains the actual format/field placement and cannot alias the v1 full-float product identity.");
        var mixed = new RenderGBufferLayout("surface-mixed", [standard.Attachments[0], half.Attachments[1], standard.Attachments[2]]);
        Check("gbuffer-half-mixed-layout", mixed.Version == 2 && mixed.LogicalBytes(1920, 1080) == 99532800
            && RenderGBufferLayout.ParseJson(mixed.CanonicalJson).CanonicalJson == mixed.CanonicalJson,
            "A general declaration can select half for one plane while preserving full precision elsewhere.");
        long pixels = 1920L * 1080, halfBytes = 2 * half.LogicalBytes(1920, 1080) + 2 * pixels * 16;
        Check("gbuffer-half-1080-budget", half.LogicalBytes(1920, 1080) == 66355200 && halfBytes == 199065600
            && halfBytes / (1024d * 1024) == 189.84375 && halfBytes < 256L * 1024 * 1024
            && 2 * standard.LogicalBytes(1920, 1080) + 2 * pixels * 16 > 256L * 1024 * 1024,
            "Two actual half G-buffers plus two float32 HDR outputs use 189.84375 MiB at1080p without changing the 256MiB ceiling.");
        void RejectHalf(string name, string code, Action action)
        {
            try { action(); }
            catch (RenderContractException error) { Check("gbuffer-half-" + name, error.Code == code, error.Message); return; }
            Check("gbuffer-half-" + name, false, "An invalid storage declaration was accepted.");
        }
        RejectHalf("format-enum", "GBUFFER_FORMAT", () => new RenderGBufferAttachment("bad", (RenderGBufferAttachmentFormat)255, standard.Attachments[0].Channels));
        RejectHalf("unsupported-format", "GBUFFER_FORMAT", () => RenderGBufferLayout.ParseJson(half.CanonicalJson.Replace("RGBA16_SFLOAT", "RGBA16_UNORM", StringComparison.Ordinal)));
        RejectHalf("v1-half-rejected", "GBUFFER_FORMAT", () => RenderGBufferLayout.ParseJson(half.CanonicalJson.Replace("\"schemaVersion\":2", "\"schemaVersion\":1", StringComparison.Ordinal)));
        RejectHalf("empty-v2-rejected", "GBUFFER_JSON_VERSION", () => RenderGBufferLayout.ParseJson(legacyJson.Replace("\"schemaVersion\":1", "\"schemaVersion\":2", StringComparison.Ordinal)));
        RejectHalf("unknown-version", "GBUFFER_JSON_VERSION", () => RenderGBufferLayout.ParseJson(half.CanonicalJson.Replace("\"schemaVersion\":2", "\"schemaVersion\":3", StringComparison.Ordinal)));
        float component = (float)(Half)(1 / Math.Sqrt(3));
        float diagonalSquared = 3 * component * component;
        Check("gbuffer-half-diagonal-normal", component == .5771484375f && Math.Abs(diagonalSquared - 1) > .0005f
            && Math.Abs(diagonalSquared - 1) < .002f && Math.Abs(Vector3.Normalize(new(component)).LengthSquared() - 1) < 1e-6f,
            "A quantized normalized diagonal lies outside the old full-float guard; the explicit half envelope accepts it before re-normalization.");
        string LightingSource(RenderGBufferLayout layout)
        {
            var b = new RenderGBufferLightingBuilder(layout);
            var definition = b.BuildRadiance("halfNormalWitness", b.Graph.Rgb(b.Surface.BaseColor), addEmission: false);
            return GBufferLightingShaderAuthoring.Wrap(definition.Program, layout, GBufferLightingShaderAuthoring.Generate(definition.Program));
        }
        string halfSource = LightingSource(half), oldSource = LightingSource(standard);
        Check("gbuffer-half-normal-source", halfSource.Contains("abs(normSquared-1)>.002", StringComparison.Ordinal)
            && halfSource.Contains("gbufferNormal/=sqrt(normSquared);", StringComparison.Ordinal)
            && oldSource.Contains("abs(normSquared-1)>.0005", StringComparison.Ordinal)
            && !oldSource.Contains("gbufferNormal/=sqrt(normSquared);", StringComparison.Ordinal),
            "Only a layout storing Normal in half uses its precision-specific envelope and unit-normal decode; the existing float32 route keeps its guard.");
        Check("gbuffer-half-all-plane-finite", Enumerable.Range(0, half.ColorAttachmentCount).All(i =>
            halfSource.Contains("!_engineSurfaceFinite(plane" + i + ")", StringComparison.Ordinal)),
            "Every actual half plane is checked before authored Lighting, including finite-float32 Emission that becomes half Inf even when unused by Lighting.");
    }
}
