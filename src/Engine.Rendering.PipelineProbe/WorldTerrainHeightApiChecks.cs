using System.Buffers.Binary;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>CPU signed-terrain contracts and source generation only. The caller owns GPU numeric validation.</summary>
internal static class WorldTerrainHeightApiChecks
{
    internal static PipelineCheck[] Run()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        {
            checks.Add(new("terrain-height-api-" + name, passed, detail));
            if (!passed) throw new RenderContractException("TERRAIN_HEIGHT_API_VERIFY_" + name);
        }
        void Reject(string name, string code, Action action)
        {
            try { action(); }
            catch (ShaderBuildException error) { Check(name, error.Diagnostic.Code == code, error.Message); return; }
            catch (RenderContractException error) { Check(name, error.Code == code, error.Message); return; }
            Check(name, false, "An invalid terrain operation was accepted.");
        }
        static bool Near(float a, float b) => MathF.Abs(a - b) < .00001f;
        static bool Near3(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < .00001f;

        var negativeZero = BitConverter.Int32BitsToSingle(int.MinValue);
        var signedValues = new[] { -2f, negativeZero, 1f, 4f };
        var signed = WorldTerrainHeight.Create(2, 2, signedValues,
            new() { Origin = new(-3, 5), Size = new(2, 4) });
        signedValues[0] = 999;
        Check("signed-owned-input", signed.Sample(new(-3, 0, 5)) == -2 && signed.Sample(new(-1, 999, 9)) == 4,
            "Dry-side positive heights and submerged negative heights are retained independently of the caller's mutable input and world Y.");
        Check("world-bounds", signed.MinimumHeight == -2 && signed.MaximumHeight == 4
            && signed.Bounds.Minimum == new Vector3(-3, -2, 5) && signed.Bounds.Maximum == new Vector3(-1, 4, 9),
            "The published bounds describe signed terrain in the fixed world X/Z domain.");
        Check("data-texture-contract", signed.Texture.ColorSpace == TextureColorSpace.Data
            && signed.Texture.Filter == TextureFilter.Nearest && signed.Texture.Address == TextureAddress.Clamp
            && signed.Texture.MipCount == 1 && signed.Texture.LogicalBytes == 16,
            "Exact f32 bytes have no color transform, byte filtering or mip generation.");
        var saved = signed.Save(); var restored = WorldTerrainHeight.Load(saved);
        Check("roundtrip-bits", saved.AsSpan(0, 4).SequenceEqual("WTH1"u8) && saved.SequenceEqual(restored.Save())
            && signed.ContentSha256 == restored.ContentSha256 && signed.Texture.ContentSha256 == restored.Texture.ContentSha256
            && signed.Domain == restored.Domain,
            "WTH1 preserves domain, boundary policy, payload hash and f32 bits including signed zero at a knot.");
        // Height interpolation can add +0 to -0, so the serialized knot is the authority for exact bits.
        Check("signed-zero-storage", BinaryPrimitives.ReadInt32LittleEndian(saved.AsSpan(WorldTerrainHeight.HeaderBytes + 4))
            == int.MinValue, "Negative zero remains exact in the stored knot bytes.");
        saved[WorldTerrainHeight.HeaderBytes] ^= 255;
        var textureCopy = signed.Texture.Rgba; textureCopy[0] ^= 255;
        Check("owned-export", signed.ContentSha256 == WorldTerrainHeight.Load(signed.Save()).ContentSha256
            && signed.Texture.Rgba.SequenceEqual(signed.Save().AsSpan(WorldTerrainHeight.HeaderBytes).ToArray()),
            "Save and Texture.Rgba return owned copies rather than mutable backing data.");

        var terrain = WorldTerrainHeight.Create(2, 2, new[] { 0f, 1f, 2f, 10f }, new() { Size = new(2, 4) });
        var first = terrain.SampleWithGradient(new(.5f, 0, 1));
        var second = terrain.SampleWithGradient(new(1.5f, 0, 3));
        Check("first-triangle", Near(first.Height, .75f) && Near3(first.WorldGradient, new(.5f, 0, .5f)),
            "The h00/h10/h01 triangle uses barycentric height and its constant plane gradient.");
        Check("second-triangle", Near(second.Height, 5.75f) && Near3(second.WorldGradient, new(4, 0, 2.25f)),
            "The h11/h10/h01 triangle matches the Geometry cell diagonal rather than bilinear interpolation.");
        var diagonal = terrain.SampleWithGradient(new(1, 0, 2));
        Check("diagonal-tie", Near(diagonal.Height, 1.5f) && Near3(diagonal.WorldGradient, first.WorldGradient),
            "tx+tz==1 consistently belongs to the first triangle; height is continuous across the diagonal.");
        var farCorner = terrain.SampleWithGradient(new(2, 0, 4));
        Check("outer-knot-one-sided", farCorner.Height == 10 && Near3(farCorner.WorldGradient, second.WorldGradient),
            "The final knot uses the inside last cell and its one-sided gradient.");
        var clampedX = terrain.SampleWithGradient(new(-1, 0, 1));
        var clampedBoth = terrain.SampleWithGradient(new(3, 0, 5));
        Check("clamp-derivatives", Near(clampedX.Height, .5f) && Near3(clampedX.WorldGradient, new(0, 0, .5f))
            && clampedBoth.Height == 10 && clampedBoth.WorldGradient == Vector3.Zero,
            "Clamping outside an axis suppresses its derivative without replacing terrain height.");
        var rejectTerrain = WorldTerrainHeight.Create(2, 2, new[] { -1f, 1f, -2f, 2f },
            new() { Boundary = WorldTerrainHeightBoundary.Reject });
        Reject("outside-rejected", "WORLD_TERRAIN_HEIGHT_OUTSIDE", () => rejectTerrain.Sample(new(-.01f, 0, 0)));
        Check("reject-roundtrip", WorldTerrainHeight.Load(rejectTerrain.Save()).Domain.Boundary == WorldTerrainHeightBoundary.Reject,
            "The explicit outside policy survives WTH1 save/load.");
        Reject("nonfinite-position", "WORLD_TERRAIN_HEIGHT_POSITION", () => terrain.Sample(new(0, float.NaN, 0)));
        Reject("overflow-position", "WORLD_TERRAIN_HEIGHT_POSITION", () => WorldTerrainHeight.Create(2, 2, new float[4],
            new() { Size = new(.001f) }).Sample(new(float.MaxValue, 0, 0)));
        Reject("shape-small", "WORLD_TERRAIN_HEIGHT_SHAPE", () => WorldTerrainHeight.Create(1, 2, new float[2]));
        Reject("shape-large", "WORLD_TERRAIN_HEIGHT_SHAPE", () => WorldTerrainHeight.Create(130, 2, new float[260]));
        Reject("shape-count", "WORLD_TERRAIN_HEIGHT_SHAPE", () => WorldTerrainHeight.Create(2, 2, new float[3]));
        Check("maximum-resolution", WorldTerrainHeight.Create(129, 129, new float[129 * 129]).Save().Length == WorldTerrainHeight.MaximumBytes,
            "The bounded 129 by 129 asset fits the declared payload maximum.");
        Reject("nonfinite-height", "WORLD_TERRAIN_HEIGHT_VALUE", () => WorldTerrainHeight.Create(2, 2, new[] { 0f, float.NaN, 0f, 0f }));
        Reject("infinite-height", "WORLD_TERRAIN_HEIGHT_VALUE", () => WorldTerrainHeight.Create(2, 2, new[] { 0f, float.PositiveInfinity, 0f, 0f }));
        Reject("height-range", "WORLD_TERRAIN_HEIGHT_VALUE", () => WorldTerrainHeight.Create(2, 2, new[] { 0f, -100001f, 0f, 0f }));
        Reject("domain-size", "WORLD_TERRAIN_HEIGHT_DOMAIN", () => WorldTerrainHeight.Create(2, 2, new float[4], new() { Size = new(0, 1) }));
        Reject("domain-origin", "WORLD_TERRAIN_HEIGHT_DOMAIN", () => WorldTerrainHeight.Create(2, 2, new float[4], new() { Origin = new(float.NaN, 0) }));
        Reject("payload-magic", "WORLD_TERRAIN_HEIGHT_PAYLOAD", () => WorldTerrainHeight.Load(new byte[32]));
        var truncated = terrain.Save()[..^1];
        Reject("payload-truncated", "WORLD_TERRAIN_HEIGHT_SHAPE", () => WorldTerrainHeight.Load(truncated));
        var invalidBoundary = terrain.Save(); BinaryPrimitives.WriteInt32LittleEndian(invalidBoundary.AsSpan(12), 99);
        Reject("payload-boundary", "WORLD_TERRAIN_HEIGHT_DOMAIN", () => WorldTerrainHeight.Load(invalidBoundary));
        var invalidHeight = terrain.Save(); BinaryPrimitives.WriteSingleLittleEndian(invalidHeight.AsSpan(WorldTerrainHeight.HeaderBytes), float.NaN);
        Reject("payload-height", "WORLD_TERRAIN_HEIGHT_VALUE", () => WorldTerrainHeight.Load(invalidHeight));

        var compute = new RenderShaderBuilder(RenderShaderKind.Compute); var g = compute.Graph;
        var point = g.Constant(new Vector3(.5f, 0, 1), ShaderSemantic.WorldPosition);
        var binding = WorldTerrainHeightAuthoring.Bind(compute, terrain);
        var read = binding.SampleWithGradient(point); var repeated = binding.SampleWithGradient(point);
        var definition = compute.Build("terrainCompute", g.Compose(g.Add(read.WorldGradient, repeated.WorldGradient), read.Height));
        var generated = ShaderCompiler.Generate(definition.Program, bindingAbi: ShaderGraphBuilder.SampledBindingAbi);
        Check("compute-generation", generated.Success, string.Join(";", generated.Diagnostics.Select(d => d.Code)));
        Check("shared-declarations", definition.Program.NativeFunctions.Length == 5 && definition.Program.Resources.Length == 1,
            "Repeated reads reuse five bounded Native functions and one owned texture declaration.");
        Check("typed-gradient", read.WorldGradient.Type == ShaderValueType.Float3 && read.WorldGradient.Semantic == ShaderSemantic.None,
            "Terrain gradient is a numerical covector rather than a unit direction or normal.");
        Check("supported-stages", definition.Program.NativeFunctions.All(f => f.Stages.SequenceEqual(new[] { ShaderStage.Compute, ShaderStage.Fragment })),
            "Terrain expressions explicitly permit Compute and Material Fragment, without enabling Vertex texture reads.");
        Check("source-provenance", generated.SourceMap.Any(s => s.Source.File == "<WorldTerrainHeightAuthoring>" && s.Source.Symbol == "terrainHeightTriangle"),
            "Compiler diagnostics identify the public terrain interpolation helper.");
        Check("decode-invalid-guard", definition.Program.NativeFunctions.Single(f => f.Name == "terrainHeightDecode").Expression.Contains("2139095040", StringComparison.Ordinal)
            && definition.Program.NativeFunctions.Single(f => f.Name == "terrainHeightTriangle").Expression.Contains("abs(float4(a,b,c,d))<=100000.0", StringComparison.Ordinal),
            "Nonfinite or out-of-range decoded knots produce an invalid sentinel even when their barycentric weight would be zero.");
        Check("safe-invalid-tap", definition.Program.NativeFunctions.Single(f => f.Name == "terrainHeightTapUv").Expression.Contains(":float2(0.5)/size", StringComparison.Ordinal),
            "Invalid positions read a safe texel before the height/gradient guard returns NaN; undefined NaN texture coordinates are avoided.");
        Check("shader-json-roundtrip", ShaderProgram.ParseJson(definition.Program.CanonicalJson).IrSha256 == definition.Program.IrSha256,
            "The helper uses the existing owned Shader serialization contracts.");

        var foreign = new RenderShaderBuilder(RenderShaderKind.Compute); var foreignBinding = WorldTerrainHeightAuthoring.Bind(foreign, terrain);
        Reject("foreign-position", "SHADER_GRAPH_OWNER", () => foreignBinding.Sample(point));
        Reject("position-meaning", "WORLD_TERRAIN_HEIGHT_MEANING", () => foreignBinding.Sample(foreign.Graph.Constant(Vector3.Zero)));
        Reject("normal-not-position", "WORLD_TERRAIN_HEIGHT_MEANING", () => foreignBinding.Sample(foreign.Graph.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal)));

        var material = new RenderShaderBuilder(RenderShaderKind.Material); var surface = material.MaterialSurface();
        var materialPoint = material.Graph.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var materialRead = WorldTerrainHeightAuthoring.Bind(material, terrain).SampleWithGradient(materialPoint);
        var materialScalar = material.Graph.Add(materialRead.Height, material.Graph.Dot(materialRead.WorldGradient, material.Graph.Constant(Vector3.One)));
        var fragment = material.BuildSurface("terrainSurface", surface with { Roughness = material.Graph.Saturate(materialScalar) });
        var fragmentGenerated = ShaderCompiler.Generate(fragment.Program, bindingAbi: MaterialShaderAuthoring.AbiFor(fragment.Program));
        Check("fragment-generation", fragmentGenerated.Success && fragment.Program.NativeFunctions.Length == 5,
            "The same typed terrain contract generates for Material Fragment without a sample-specific engine branch.");
        Check("fragment-owned-binding", fragment.Samples.Count == 1 && fragment.Samples.ContainsKey("worldTerrainHeight")
            && fragment.Program.Resources.Single().Semantic == ShaderSemantic.None,
            "Material textures retain the exact raw Data binding rather than sampling them as linear color.");
        return checks.ToArray();
    }
}
