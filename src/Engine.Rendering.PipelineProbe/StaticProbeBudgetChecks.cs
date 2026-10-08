using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static void StaticProbeBudgetCpuChecks()
    {
        var diffuse = new StaticDiffuseProbeCaptureOptions("room", Vector3.Zero, 8, 16,
            StaticDiffuseProbeSource.DirectAndEmissionOnly) { DiffuseSize = 3, Samples = 32 };
        var estimate = StaticProbeBakePlanning.Estimate(diffuse);
        Check("probe-budget-diffuse-known-cost", estimate.CaptureFaces == 6 && estimate.CapturePixels == 1536
            && estimate.CaptureRadianceTensorBytes == 24576 && estimate.DiffuseTexels == 54
            && estimate.DiffuseCubeLogicalBytes == 864 && estimate.ConvolutionIterations == 1728
            && estimate.DirectSourceSampleTexels == 6 && estimate.SpecularMipCount == 0 && estimate.SavedAssetBytes == 1470,
            "16-face-axis/3-diffuse-axis/32-samples; tensor readback is distinct from full Capture diagnostics.");
        var specular = new StaticSpecularProbeCaptureOptions("room", Vector3.Zero, 8, 16,
            StaticDiffuseProbeSource.DirectAndEmissionOnly) { DiffuseSize = 3, SpecularSize = 8, Samples = 32 };
        var reflection = StaticProbeBakePlanning.Estimate(specular);
        Check("probe-budget-specular-known-cost", reflection.SpecularMipCount == 4 && reflection.SpecularTexels == 510
            && reflection.SpecularCubeLogicalBytes == 8160 && reflection.DiffuseConvolutionIterations == 1728
            && reflection.GgxConvolutionIterations == 4032 && reflection.ConvolutionIterations == 5760
            && reflection.DirectSourceSampleTexels == 384 && reflection.SpecularMip0CopiedTexels == 0
            && reflection.SavedAssetBytes == 10003,
            "One diffuse integral supplies the specular job; GGX counts loop iterations rather than accepted lookups.");
        var equalAxis = StaticProbeBakePlanning.Estimate(specular with { SpecularSize = 16 });
        Check("probe-budget-mip-zero-copy", equalAxis.SpecularMipCount == 5 && equalAxis.DirectSourceSampleTexels == 0
            && equalAxis.SpecularMip0CopiedTexels == 1536 && equalAxis.SpecularCubeLogicalBytes == 32736,
            "Matching capture/specular axis copies mip zero; no unused preliminary specular samples remain.");
        var nonPower = StaticProbeBakePlanning.Estimate(specular with { CaptureSize = 17, SpecularSize = 7 });
        Check("probe-budget-non-power-mips", nonPower.SpecularMipCount == 3 && nonPower.SpecularTexels == 354
            && nonPower.GgxConvolutionIterations == 1920 && nonPower.SpecularCubeLogicalBytes == 5664,
            "Integer mip axes are 7,3,1; non-power-of-two sizes keep the existing Cube contract.");
        var one = StaticProbeBakePlanning.Estimate(specular with { SpecularSize = 1 });
        Check("probe-budget-one-mip-no-ggx", one.SpecularMipCount == 1 && one.SpecularTexels == 6
            && one.GgxConvolutionIterations == 0 && one.DirectSourceSampleTexels == 6,
            "A one-texel reflection has direct resampling and no roughness convolution.");
        var maximum = StaticProbeBakePlanning.Estimate(specular with { Id = new string('a', 32), CaptureSize = 64,
            DiffuseSize = 16, SpecularSize = 64, Samples = 256, IncludeDeclaredShadows = true,
            ParallaxBox = new(-Vector3.One, Vector3.One) });
        Check("probe-budget-maximum-shape", maximum.CaptureRadianceTensorBytes == 393216
            && maximum.ConvolutionIterations == 2489856 && maximum.SavedAssetBytes == 549991,
            "Existing maximum axes/sample count remain bounded independently of TPB1's smaller aggregate archive.");
        var exact = new StaticProbeBakeBudget(reflection.CaptureRadianceTensorBytes, reflection.ConvolutionIterations, reflection.SavedAssetBytes);
        reflection.RequireWithin(exact);
        Check("probe-budget-inclusive-limits", true, "Exact byte and iteration limits are accepted.");
        StaticProbeReject("budget-readback", () => reflection.RequireWithin(exact with { MaximumCaptureRadianceTensorBytes = exact.MaximumCaptureRadianceTensorBytes - 1 }), "PROBE_BAKE_BUDGET_READBACK");
        StaticProbeReject("budget-convolution", () => reflection.RequireWithin(exact with { MaximumConvolutionIterations = exact.MaximumConvolutionIterations - 1 }), "PROBE_BAKE_BUDGET_CONVOLUTION");
        StaticProbeReject("budget-asset", () => reflection.RequireWithin(exact with { MaximumSavedAssetBytes = exact.MaximumSavedAssetBytes - 1 }), "PROBE_BAKE_BUDGET_ASSET");
        foreach (var invalid in new[] { exact with { MaximumCaptureRadianceTensorBytes = -1 }, exact with { MaximumConvolutionIterations = -1 },
            exact with { MaximumSavedAssetBytes = -1 }, exact with { MaximumSavedAssetBytes = StaticProbeAsset.MaximumBytes + 1 } })
            StaticProbeReject("budget-invalid-" + invalid, () => reflection.RequireWithin(invalid), "PROBE_BAKE_BUDGET_VALUES");
        StaticProbeReject("budget-source-intent", () => StaticProbeBakePlanning.Estimate(diffuse with { Source = StaticDiffuseProbeSource.Unspecified }), "PROBE_CAPTURE_SOURCE_INTENT");
        StaticProbeReject("budget-capture-axis", () => StaticProbeBakePlanning.Estimate(diffuse with { CaptureSize = 15 }), "PROBE_CAPTURE_BOUNDS");
        StaticProbeReject("budget-diffuse-axis", () => StaticProbeBakePlanning.Estimate(diffuse with { DiffuseSize = 17 }), "PROBE_CAPTURE_BOUNDS");
        StaticProbeReject("budget-samples", () => StaticProbeBakePlanning.Estimate(diffuse with { Samples = 0 }), "PROBE_CAPTURE_BOUNDS");
        StaticProbeReject("budget-specular-axis", () => StaticProbeBakePlanning.Estimate(specular with { SpecularSize = 65 }), "PROBE_SPECULAR_BOUNDS");
        StaticProbeReject("budget-parallax", () => StaticProbeBakePlanning.Estimate(specular with { ParallaxBox = new(Vector3.Zero, Vector3.One) }), "PROBE_PARALLAX_BOX");
        foreach (bool shadows in new[] { false, true })
        {
            foreach (bool hasSpecular in new[] { false, true })
            {
                var fixtureOptions = specular with { IncludeDeclaredShadows = shadows, ParallaxBox = new(-Vector3.One * 3, Vector3.One * 3) };
                // Synthetic owned receipts verify serialization size only. They are not evidence of a GPU capture or a current Source.
                var asset = ProbeBudgetSyntheticAsset(fixtureOptions, hasSpecular);
                var planned = StaticProbeBakePlanning.Estimate(asset);
                Check("probe-budget-encoded-spb-size-" + shadows + "-" + hasSpecular,
                    planned.SavedAssetBytes == asset.Save().Length && planned.SavedAssetBytes == asset.Inspect().SavedBytes,
                    "GPU-free independently assembled SPB1 is loaded/canonicalized and compared with its exact predicted size.");
                try { _ = StaticProbeBakePlanning.AssessUpdate(asset, null!, null!); throw new RenderContractException("VERIFY_PROBE_BUDGET_NULL_SOURCE"); }
                catch (ArgumentNullException) { Check("probe-budget-invalid-assessment-" + shadows + "-" + hasSpecular, true, "Invalid current input is propagated instead of classified as stale."); }
            }
        }
        Check("probe-budget-existing-save-caps", StaticProbeAsset.MaximumBytes == 1048576 && StaticProbePipelineAsset.MaximumBytes == 524288,
            "Estimate and author limits do not raise standalone SPB1 or aggregate TPB1 archive limits.");
    }

    private static StaticProbeAsset ProbeBudgetSyntheticAsset(StaticSpecularProbeCaptureOptions options, bool specular)
    {
        TextureCubeAsset Cube(int size, bool mips)
        {
            var levels = new List<float[][]>();
            for (int mip = 0; mip < (mips ? TextureCubeAsset.FullMipCount(size) : 1); mip++)
            {
                int axis = Math.Max(1, size >> mip); var faces = new float[6][];
                for (int face = 0; face < 6; face++)
                {
                    var data = new float[axis * axis * 4];
                    for (int p = 0; p < axis * axis; p++) { data[p * 4] = .125f; data[p * 4 + 1] = .25f; data[p * 4 + 2] = .5f; data[p * 4 + 3] = 1; }
                    faces[face] = data;
                }
                levels.Add(faces);
            }
            return TextureCubeAsset.FromMips(size, levels);
        }
        string BinaryHash(Action<BinaryWriter> write)
        {
            using var hashStream = new MemoryStream(); using (var w = new BinaryWriter(hashStream, Encoding.UTF8, true)) write(w);
            return Hash(hashStream.ToArray());
        }
        void Vector(BinaryWriter w, Vector3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        void Box(BinaryWriter w) { w.Write(options.ParallaxBox is not null); if (options.ParallaxBox is { } b) { Vector(w, b.Minimum); Vector(w, b.Maximum); } }
        var diffuse = Cube(options.DiffuseSize, false); var reflection = Cube(options.SpecularSize, true);
        string receipt = Hash("synthetic-probe-budget-creation-receipt"u8);
        string diffuseHash = BinaryHash(w => { w.Write("static-diffuse-probe-v1"); w.Write(options.Id); Vector(w, options.Position); w.Write(options.InfluenceRadius); w.Write(diffuse.ContentSha256); w.Write(receipt); });
        var environment = EnvironmentLighting.FromBaked(diffuse, reflection, receipt, options.Samples);
        string sourceHash = BinaryHash(w => { w.Write("static-specular-probe-source-v1"); w.Write(receipt); w.Write(options.SpecularSize); Box(w); });
        string specularHash = BinaryHash(w => { w.Write("static-specular-probe-v1"); w.Write(diffuseHash); w.Write(environment.ContentSha256); w.Write(sourceHash); Box(w); });
        using var body = new MemoryStream();
        using (var w = new BinaryWriter(body, Encoding.UTF8, true))
        {
            void String(string value) { var bytes = Encoding.UTF8.GetBytes(value); w.Write(bytes.Length); w.Write(bytes); }
            void Payload(TextureCubeAsset cube) { var bytes = CubePayload.Encode(cube); w.Write(bytes.Length); w.Write(bytes); }
            String(options.Id); Vector(w, options.Position); w.Write(options.InfluenceRadius); w.Write(options.CaptureSize); w.Write(options.DiffuseSize); w.Write(options.Samples);
            w.Write(options.NearPlane); w.Write(options.FarPlane); Vector(w, options.BackgroundRadiance); w.Write((int)options.Source); w.Write(options.IncludeDeclaredShadows);
            if (specular) { w.Write(options.SpecularSize); Box(w); }
            for (int i = 0; i < 4; i++) String(receipt);
            w.Write(options.CaptureSize); w.Write(options.DiffuseSize); w.Write(options.Samples); w.Write(options.NearPlane); w.Write(options.FarPlane); Vector(w, options.BackgroundRadiance);
            String("direct-and-emission-only"); w.Write(options.IncludeDeclaredShadows); String(options.IncludeDeclaredShadows ? receipt : ""); String(options.IncludeDeclaredShadows ? receipt : "");
            String(diffuseHash); String(diffuse.ContentSha256); Payload(diffuse);
            if (specular) { String(sourceHash); w.Write(options.SpecularSize); String(reflection.ContentSha256); String(environment.ContentSha256); String(specularHash); String(receipt); w.Write(options.Samples); Payload(reflection); }
        }
        var payload = body.ToArray(); var archive = new byte[48 + payload.Length]; "SPB1"u8.CopyTo(archive);
        BinaryPrimitives.WriteUInt32LittleEndian(archive.AsSpan(4), 1); BinaryPrimitives.WriteUInt32LittleEndian(archive.AsSpan(8), specular ? 1u : 0u);
        BinaryPrimitives.WriteUInt32LittleEndian(archive.AsSpan(12), (uint)payload.Length);
        System.Security.Cryptography.SHA256.HashData(payload, archive.AsSpan(16, 32)); payload.CopyTo(archive, 48);
        return StaticProbeAsset.Load(archive);
    }
}
