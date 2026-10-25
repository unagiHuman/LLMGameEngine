using System.Numerics;
using System.Globalization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using AppearanceAssets = Samples.TidalCove.TidalCoveAppearanceAssets;

namespace Samples.TidalCove;

internal enum TidalRefractionBoundary { Legacy, SurfaceMatched, DonorOnly, WorldOnly }
internal enum TidalFoamSubmersion { Legacy, Raster }

internal sealed partial class TidalCovePipeline
{
    // A static top-surface field from the exact authored stone meshes. It does not represent
    // overhangs, undersides, dynamic caustics, point lights or arbitrary screen-occluded objects.
    internal const int SeabedLookupResolution = 256;
    internal static readonly Vector2 SeabedLookupOrigin = new(-8, -8);
    internal static readonly Vector2 SeabedLookupSize = new(10, 10);
    internal const int WideSeabedWidth = 192, WideSeabedHeight = 96, WideSeabedTexelX = 320, WideSeabedTexelY = 0;
    internal static readonly Vector2 WideSeabedOrigin = new(-12, -16), WideSeabedSize = new(22, 9);
    internal const float WideSeabedMaximumLift = 2, WideSeabedRadianceScale = 4;
    internal static TidalRefractionBoundary RefractionBoundary => Environment.GetEnvironmentVariable("TIDAL_REFRACTION_BOUNDARY") switch
    {
        null or "" or "Legacy" => TidalRefractionBoundary.Legacy,
        "SurfaceMatched" => TidalRefractionBoundary.SurfaceMatched,
        "DonorOnly" => TidalRefractionBoundary.DonorOnly,
        "WorldOnly" => TidalRefractionBoundary.WorldOnly,
        _ => throw new InvalidOperationException("TIDAL_REFRACTION_BOUNDARY: Expected Legacy, SurfaceMatched, DonorOnly or WorldOnly.")
    };
    private static bool UsesWideSeabed => RefractionBoundary != TidalRefractionBoundary.Legacy;
    internal const int BakedSeabedResolution = 128, BakedSeabedTexelX = 384, BakedSeabedTexelY = 128;
    internal const float BakedSeabedMinimumHeight = -8, BakedSeabedMaximumHeight = 4;
    internal const float BakedSeabedBlendStart = .08f, BakedSeabedBlendEnd = .24f;
    internal static bool BakedRefractionHeight => Environment.GetEnvironmentVariable("TIDAL_REFRACTION_HEIGHT") switch
    {
        null or "" or "Exact" => false,
        "Baked" => true,
        _ => throw new InvalidOperationException("TIDAL_REFRACTION_HEIGHT: Expected Exact or Baked.")
    };
    private const float SeabedHeightScale = 1, SeabedRadianceScale = 4;
    private bool validatedBakedHeight;
    private readonly Dictionary<RenderShaderBuilder, ShaderSampled2D> seabedLookupBindings = [];
    private readonly Dictionary<RenderShaderBuilder, RefractedGround> refractedGround = [];
    private readonly record struct RefractedGround(ShaderExpr<ShaderFloat> Path,
        ShaderExpr<ShaderFloat3> End, ShaderSampled2D Lookup);
    internal const float DonorTopSurfaceAmbiguityFadeWidth = .24f;
    private readonly record struct DonorTopSurfaceBounds(Vector2 Minimum, Vector2 Maximum);
    private static readonly Lazy<DonorTopSurfaceBounds[]> donorTopSurfaceBounds = new(CreateDonorTopSurfaceBounds);
    private static readonly Lazy<string> donorTopSurfacePolicyExpression = new(CreateDonorTopSurfacePolicyExpression);
    private static readonly Lazy<string> foamDonorSurfacePolicyExpression = new(CreateFoamDonorSurfacePolicyExpression);

    internal static TidalFoamSubmersion ReadFoamSubmersion(bool opaqueShoreFoamClumps) =>
        Environment.GetEnvironmentVariable("TIDAL_FOAM_SUBMERSION") switch
        {
            null or "" or "Auto" => opaqueShoreFoamClumps ? TidalFoamSubmersion.Raster : TidalFoamSubmersion.Legacy,
            "Legacy" => TidalFoamSubmersion.Legacy,
            "Raster" when opaqueShoreFoamClumps => TidalFoamSubmersion.Raster,
            "Raster" => throw new InvalidOperationException("TIDAL_FOAM_SUBMERSION: Raster requires opaque shoreline foam."),
            _ => throw new InvalidOperationException("TIDAL_FOAM_SUBMERSION: Expected Auto, Raster or Legacy.")
        };

    private WaterSurfaceAppearance ConfigureRefractionBoundary(WaterSurfaceAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        var submersion = ReadFoamSubmersion(scene.OpaqueShoreFoamClumps||scene.ActiveBreakerFoam||scene.IntegratedShoreFoam);
        bool rasterFoam = (scene.OpaqueShoreFoamClumps||scene.ActiveBreakerFoam||scene.IntegratedShoreFoam)
            && submersion == TidalFoamSubmersion.Raster
            && RefractionBoundary == TidalRefractionBoundary.SurfaceMatched;
        var originalCoverage = appearance.SurfaceCoverageFromFoam;
        if (rasterFoam && originalCoverage is null)
            throw new RenderContractException("TIDAL_FOAM_DONOR_COVERAGE_REQUIRED");
        return RefractionBoundary == TidalRefractionBoundary.Legacy ? appearance : appearance with
        {
            ReadRefractionDonorIdentity = rasterFoam,
            SurfaceCoverageFromFoam = rasterFoam ? null : originalCoverage,
            SurfaceCoverageFromDonor = rasterFoam
                ? (b, donor, foamCoverage) => RasterFoamSurfaceCoverage(b, donor, foamCoverage,
                    originalCoverage!, scene.ShoreFoamObjectId,scene.BreakerFoamObjectId,scene.CoastalFoamSheetObjectId,
                    scene.IntegratedShoreFoam ? scene.IntegratedFoamObjectIds : null) : appearance.SurfaceCoverageFromDonor,
            RefractionDonorConfidence = null,
            RefractionDonorSurfaceConfidence = (b, donor) =>
            {
                if (!refractedGround.TryGetValue(b, out var hit))
                    throw new InvalidOperationException("The reference endpoint must be authored before donor surface matching.");
                return RefractionBoundary switch
                {
                    TidalRefractionBoundary.DonorOnly => b.Graph.Constant(1f),
                    TidalRefractionBoundary.WorldOnly => b.Graph.Constant(0f),
                    TidalRefractionBoundary.SurfaceMatched => HeightfieldSurfaceMatchConfidence(b, hit.End, donor,
                        rasterFoam ? donor.DonorIdentity
                            ?? throw new RenderContractException("TIDAL_FOAM_DONOR_IDENTITY_REQUIRED") : null,
                        rasterFoam ? scene.ShoreFoamObjectId : 0,rasterFoam ? scene.BreakerFoamObjectId : 0,
                        rasterFoam ? scene.CoastalFoamSheetObjectId : 0,
                        rasterFoam && scene.IntegratedShoreFoam ? scene.IntegratedFoamObjectIds : null),
                    _ => throw new InvalidOperationException("Refraction boundary selection changed after Scene construction.")
                };
            }
        };
    }

    private static ShaderExpr<ShaderFloat> RasterFoamSurfaceCoverage(RenderShaderBuilder b,
        WaterSurfaceRefractionDonorContext donor, ShaderExpr<ShaderFloat> foamCoverage,
        WaterSurfaceCoverageFromFoam originalCoverage, uint foamObjectId,uint breakerObjectId=0,uint sheetObjectId=0,
        IReadOnlyList<uint>? integratedFoamObjectIds=null)
    {
        ValidateIntegratedFoamDonorIds(integratedFoamObjectIds);
        if (foamObjectId == 0 && breakerObjectId==0&&sheetObjectId==0 && (integratedFoamObjectIds is null || integratedFoamObjectIds.Count==0)) throw new RenderContractException("TIDAL_FOAM_DONOR_OBJECT_ID");
        var g = b.Graph;
        // Evaluate the original Film/foam coverage eagerly. A zero denominator
        // preserves its finite [0,1] failure when the foam branch returns one;
        // Select is eager, so an invalid original candidate cannot be hidden.
        var original = originalCoverage(b, donor.WaterWorldPosition, foamCoverage);
        var zero = g.Constant(0f); var one = g.Constant(1f);
        var denominator = g.Select(g.Less(original, zero), zero,
            g.Select(g.Less(one, original), zero, one));
        var coverage = g.Divide(original, denominator);
        var identity = g.Divide(donor.SameUvIdentity
            ?? throw new RenderContractException("TIDAL_FOAM_SAME_UV_IDENTITY_REQUIRED"), g.Constant(Vector4.One));
        var no = g.Constant(false); var yes = g.Constant(true);
        ShaderExpr<ShaderBool> Equal(ShaderExpr<ShaderFloat> value, float expected)
        {
            var target = g.Constant(expected);
            return g.Select(g.Less(value, target), no,
                g.Select(g.Less(target, value), no, yes));
        }
        ShaderExpr<ShaderBool> Match(uint objectId)=>objectId==0?no:g.Select(Equal(g.Component(identity,0),objectId&65535u),Equal(g.Component(identity,1),objectId>>16),no);
        var sameFoam=g.Select(Equal(g.Component(identity,3),1f),g.Select(Match(foamObjectId),yes,Match(breakerObjectId)),no);
        if(sheetObjectId!=0)
        {
            // The masked sheet is a real RGB donor too. Keep the old graph
            // unchanged when absent, and require exact low/high/valid identity.
            sameFoam=g.Select(Equal(g.Component(identity,3),1f),
                g.Select(Match(sheetObjectId),yes,sameFoam),no);
        }
        if(integratedFoamObjectIds is not null) foreach(uint objectId in integratedFoamObjectIds)
        {
            // Integrated masked Geometry is a real donor, with its own declared IDs.
            // Add no graph nodes when absent; retain exact low/high/valid matching.
            sameFoam=g.Select(Equal(g.Component(identity,3),1f),
                g.Select(Match(objectId),yes,sameFoam),no);
        }
        // Same-UV background foam must pass wholly through the optical colour,
        // rather than re-enter as unattenuated white via the thin Film blend.
        // The engine applies this result only to already-active water pixels;
        // foreground/dry foam cannot be made submerged by this callback.
        return g.Select(sameFoam, one, coverage);
    }

    private static ShaderExpr<ShaderFloat> HeightfieldSurfaceMatchConfidence(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> reference, WaterSurfaceRefractionDonorContext donor,
        ShaderExpr<ShaderFloat4>? foamIdentity = null, uint foamObjectId = 0,uint breakerObjectId=0,uint sheetObjectId=0,
        IReadOnlyList<uint>? integratedFoamObjectIds=null)
    {
        ValidateIntegratedFoamDonorIds(integratedFoamObjectIds);
        if (b.Kind != RenderShaderKind.Color)
            throw new RenderContractException("TIDAL_DONOR_TOP_SURFACE_POLICY_STAGE");
        // A top field cannot establish the first side/underside hit of these exact meshes.
        // Keep the existing strict donor checks there instead of testing a mismatched reference.
        // The original match still runs eagerly, so its invalid inputs cannot be masked by 1.
        var confidence = WaterRefractionSurfaceMatchAuthoring.Confidence(b, reference, donor);
        var g = b.Graph;
        if (foamIdentity is { } identity)
        {
            if (foamObjectId == 0&&breakerObjectId==0&&sheetObjectId==0 && (integratedFoamObjectIds is null || integratedFoamObjectIds.Count==0)) throw new RenderContractException("TIDAL_FOAM_DONOR_OBJECT_ID");
            // Both donor Depth and identity use the same snapped texel. Only the
            // declared closed foam may skip the static seabed correspondence test;
            // strict water depth/ray/edge confidence remains the outer multiplier.
            var expected=g.Constant(new Vector2(foamObjectId & 65535u,foamObjectId >> 16));
            if(breakerObjectId!=0)
            {
                // Keep the already-bounded Native policy unchanged. Choose its exact
                // identity input in typed C#, rather than lengthening a near-limit expression.
                var dx=g.Subtract(g.Component(identity,0),g.Constant((float)(breakerObjectId&65535u)));
                var dy=g.Subtract(g.Component(identity,1),g.Constant((float)(breakerObjectId>>16)));
                var match=g.Less(g.Add(g.Multiply(dx,dx),g.Multiply(dy,dy)),g.Constant(.25f));
                expected=g.Select(match,g.Constant(new Vector2(breakerObjectId&65535u,breakerObjectId>>16)),expected);
            }
            if(sheetObjectId!=0)
            {
                // Reuse the original finite/accepted/depth/ray Native policy.
                // Only select its exact expected ID here; the final policy still
                // compares all identity.xy to that ID before accepting a donor.
                var low=g.Component(identity,0);var high=g.Component(identity,1);
                var lowId=g.Constant((float)(sheetObjectId&65535u));var highId=g.Constant((float)(sheetObjectId>>16));
                var no=g.Constant(false);var yes=g.Constant(true);
                var lowMatch=g.Select(g.Less(low,lowId),no,g.Select(g.Less(lowId,low),no,yes));
                var highMatch=g.Select(g.Less(high,highId),no,g.Select(g.Less(highId,high),no,yes));
                var match=g.Select(lowMatch,highMatch,no);
                expected=g.Select(match,g.Constant(new Vector2(sheetObjectId&65535u,sheetObjectId>>16)),expected);
            }
            if(integratedFoamObjectIds is not null) foreach(uint objectId in integratedFoamObjectIds)
            {
                // The existing Native policy still checks finite integer identity,
                // accepted/valid and exact low/high components before bypassing the seabed.
                var low=g.Component(identity,0);var high=g.Component(identity,1);
                var lowId=g.Constant((float)(objectId&65535u));var highId=g.Constant((float)(objectId>>16));
                var no=g.Constant(false);var yes=g.Constant(true);
                var lowMatch=g.Select(g.Less(low,lowId),no,g.Select(g.Less(lowId,low),no,yes));
                var highMatch=g.Select(g.Less(high,highId),no,g.Select(g.Less(highId,high),no,yes));
                expected=g.Select(g.Select(lowMatch,highMatch,no),
                    g.Constant(new Vector2(objectId&65535u,objectId>>16)),expected);
            }
            Native(g, "tidalTopSurfaceMatchPolicy", ShaderValueType.Float, ShaderSemantic.None,
                [new("a", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                    new("b", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("c", ShaderValueType.Float),
                    new("identity", ShaderValueType.Float4), new("foam", ShaderValueType.Float2),
                    new("accepted", ShaderValueType.Bool)], foamDonorSurfacePolicyExpression.Value, [ShaderStage.Compute]);
            return g.Divide(g.Call<ShaderFloat>("tidalTopSurfaceMatchPolicy", null, ShaderValue.From(reference),
                ShaderValue.From(donor.DonorWorldPosition), ShaderValue.From(confidence), ShaderValue.From(identity),
                ShaderValue.From(expected),
                ShaderValue.From(donor.DonorValid)), g.Constant(1f));
        }
        Native(g, "tidalTopSurfaceMatchPolicy", ShaderValueType.Float, ShaderSemantic.None,
            [new("a", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("b", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("c", ShaderValueType.Float)],
            donorTopSurfacePolicyExpression.Value, [ShaderStage.Compute]);
        return g.Divide(g.Call<ShaderFloat>("tidalTopSurfaceMatchPolicy", null, ShaderValue.From(reference),
            ShaderValue.From(donor.DonorWorldPosition), ShaderValue.From(confidence)), g.Constant(1f));
    }

    private static void ValidateIntegratedFoamDonorIds(IReadOnlyList<uint>? ids)
    {
        if(ids is null) return;
        if(ids.Count>ShoreFoamIntegrationAuthoring.TileCount || ids.Any(id=>id==0) || ids.Distinct().Count()!=ids.Count)
            throw new RenderContractException("TIDAL_INTEGRATED_FOAM_DONOR_OBJECT_IDS");
    }

    private static DonorTopSurfaceBounds[] CreateDonorTopSurfaceBounds()
    {
        if (TidalCoveScene.SubmergedStones.Count != 5)
            throw new InvalidOperationException("The top-surface donor policy requires the authored five-rock snapshot.");
        return TidalCoveScene.SubmergedStones.Select(stone =>
        {
            var mesh = AppearanceAssets.CreateRock("donor-policy-rock-" + stone.Variant, stone.Variant);
            var minimum = new Vector2(float.PositiveInfinity); var maximum = new Vector2(float.NegativeInfinity);
            foreach (var vertex in mesh.Vertices)
            {
                var point = Vector3.Transform(vertex.Position, stone.World);
                if (!RenderMath.Finite(point) || MathF.Abs(point.X) > 1000000
                    || MathF.Abs(point.Y) > 1000000 || MathF.Abs(point.Z) > 1000000)
                    throw new InvalidOperationException("The donor-policy mesh has an invalid world vertex.");
                var xz = new Vector2(point.X, point.Z);
                minimum = Vector2.Min(minimum, xz); maximum = Vector2.Max(maximum, xz);
            }
            if (!float.IsFinite(minimum.X) || !float.IsFinite(minimum.Y)
                || !float.IsFinite(maximum.X) || !float.IsFinite(maximum.Y)
                || minimum.X >= maximum.X || minimum.Y >= maximum.Y)
                throw new InvalidOperationException("The donor-policy mesh has an invalid XZ bound.");
            return new DonorTopSurfaceBounds(minimum, maximum);
        }).ToArray();
    }

    private static string CreateDonorTopSurfacePolicyExpression()
    {
        static string F(float value)
        {
            var text = value.ToString("R", CultureInfo.InvariantCulture);
            return text.IndexOfAny(['.', 'E', 'e']) < 0 ? text + ".0" : text;
        }
        static string FromMinimum(string coordinate, float minimum)
            => coordinate + (minimum < 0 ? "+" : "-") + F(MathF.Abs(minimum));
        string Distance(string p) => donorTopSurfaceBounds.Value.Select(bound =>
            "min(min(" + FromMinimum(p + ".x", bound.Minimum.X) + "," + FromMinimum(p + ".z", bound.Minimum.Y)
            + "),min(" + F(bound.Maximum.X) + "-" + p + ".x," + F(bound.Maximum.Y) + "-" + p + ".z))")
            .Aggregate((left, right) => "max(" + left + "," + right + ")");
        // Either endpoint can reveal a side hit missing from the top approximation. The 0.24m
        // outside band is model-confidence continuity, not a widened surface-match tolerance.
        var expression = "all((asuint(a)&2139095040)!=2139095040)&&all((asuint(b)&2139095040)!=2139095040)"
            + "&&all(abs(a)<=1000000.0)&&all(abs(b)<=1000000.0)&&(asuint(c)&2139095040)!=2139095040&&c>=0.0&&c<=1.0"
            + "?lerp(c,1.0,smoothstep(-" + F(DonorTopSurfaceAmbiguityFadeWidth) + ",0.0,max("
            + Distance("a") + "," + Distance("b") + "))):asfloat(2143289344)";
        if (expression.Length > 4096 || expression.Count(character => character == '(') > 64)
            throw new InvalidOperationException("The top-surface donor policy exceeds the existing Native expression bounds.");
        return expression;
    }

    private static string CreateFoamDonorSurfacePolicyExpression()
    {
        string previous = donorTopSurfacePolicyExpression.Value;
        int question = previous.IndexOf('?'), colon = previous.LastIndexOf(':');
        if (question <= 0 || colon <= question)
            throw new InvalidOperationException("The existing donor policy has no bounded conditional result.");
        string identityGuard = "&&all((asuint(identity)&2139095040)!=2139095040)"
            + "&&all(identity.xy>=0.0)&&all(identity.xy<=65535.0)&&all(identity.xy==floor(identity.xy))"
            + "&&identity.z==0.0&&(identity.w==0.0||identity.w==1.0)";
        // The target is a finite literal split directly from the checked nonzero
        // uint ObjectId. Dynamic donor values retain the full eager guard above.
        string expression = previous[..question] + identityGuard
            + "?(accepted&&identity.w==1.0&&all(identity.xy==foam)?1.0:"
            + previous[(question + 1)..colon] + "):" + previous[(colon + 1)..];
        if (expression.Length > 4096 || expression.Count(character => character == '(') > 64)
            throw new InvalidOperationException("The foam donor policy exceeds the existing Native expression bounds.");
        return expression;
    }

    private ShaderExpr<ShaderFloat4> WideSeabedRecord(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point)
    {
        var g = b.Graph;
        Native(g, "tidalWideSeabedRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
            "all((asuint(p)&2139095040)!=2139095040)&&all(abs(p)<=1000000.0)?float4("
            + "(320.0+clamp((p.x+12.0)*192.0/22.0,0.5,191.5))/512.0,"
            + "clamp((p.z+16.0)*96.0/9.0,0.5,95.5)/256.0,"
            + "smoothstep(0.0,0.24,min(min(p.x+12.0,p.z+16.0),min(10.0-p.x,-7.0-p.z))),0.0):float4(asfloat(2143289344))");
        return g.Divide(g.Call<ShaderFloat4>("tidalWideSeabedRecord", null, ShaderValue.From(point)), g.Constant(Vector4.One));
    }

    private ShaderSampled2D SeabedLookup(RenderShaderBuilder b)
    {
        // OpticalGround already validates and binds this exact atlas. Reuse that same
        // owner/filter when authored foam illumination needs the freed Shadow resource.
        if ((usesFoamLighting || usesWaterLighting) && b.Kind == RenderShaderKind.Color) return OpticalGround(b).SampledTexture;
        if (!seabedLookupBindings.TryGetValue(b, out var binding))
            seabedLookupBindings.Add(b, binding = b.Texture("fallbackSeabed", scene.SeabedLookup));
        return binding;
    }
    private static ShaderExpr<ShaderFloat2> ContinuousSeabedUv(RenderShaderBuilder b,ShaderExpr<ShaderFloat3> point)
    {
        var g=b.Graph;
        ShaderExpr<ShaderFloat> ClampUv(ShaderExpr<ShaderFloat> v)=>g.Min(g.Max(
            g.Divide(g.Add(v,g.Constant(8f)),g.Constant(10f)),g.Constant(.001953125f)),g.Constant(.998046875f));
        return g.Add(g.Scale(g.Constant(Vector2.UnitX),g.Scale(ClampUv(g.Dot(point,g.Constant(Vector3.UnitX))),g.Constant(.5f))),
            g.Scale(g.Constant(Vector2.UnitY),ClampUv(g.Dot(point,g.Constant(Vector3.UnitZ)))));
    }

    internal ShaderExpr<ShaderFloat> SeabedHeight(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point)
    {
        var g = b.Graph;
        if(!scene.ContinuousCrest) Native(g, "tidalSeabedUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
            "float2(clamp((p.x+8.0)/10.0,0.001953125,0.998046875)*0.5,clamp((p.z+8.0)/10.0,0.001953125,0.998046875))");
        Native(g, "tidalSeabedDomainWeight", ShaderValueType.Float, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
            "smoothstep(0.0,0.12,min(min(p.x+8.0,p.z+8.0),min(2.0-p.x,2.0-p.z)))");
        var uv = scene.ContinuousCrest ? ContinuousSeabedUv(b,point)
            : g.Call<ShaderFloat2>("tidalSeabedUv", null, ShaderValue.From(point));
        if (!UsesWideSeabed)
        {
            // Preserve the original declarations and checkpoint order for the default reader.
            var stone = g.Multiply(g.Component(g.Sample(SeabedLookup(b), uv, g.Constant(0f)), 3), g.Constant(SeabedHeightScale));
            var legacyDomain = g.Call<ShaderFloat>("tidalSeabedDomainWeight", null, ShaderValue.From(point));
            var legacyTerrainHeight = OpticalGround(b).Sample(point);
            return g.Add(legacyTerrainHeight, g.Multiply(stone, legacyDomain));
        }
        var fineSample = g.Sample(SeabedLookup(b), uv, g.Constant(0f));
        var domain = g.Call<ShaderFloat>("tidalSeabedDomainWeight", null, ShaderValue.From(point));
        var terrainHeight = OpticalGround(b).SampleHeightOnly(point);
        var wide = WideSeabedRecord(b, point);
        var sample = g.Sample(SeabedLookup(b), g.Components<ShaderFloat2>(wide, 0, 1), g.Constant(0f));
        // This read occurs at every caustic march/refinement point. The immutable RGBA8 Data
        // atlas is CPU-validated, so normalized samples are finite [0,1]. The record is eagerly
        // checked above, and its edge/domain smoothsteps are [0,1]. Terrain/fine inputs retain
        // their own guards; the generated Native check and this scalar Divide check its result.
        // Repeating those proven range checks here would duplicate them at every height read.
        Native(g, "tidalWideSeabedHeight", ShaderValueType.Float, ShaderSemantic.None,
            [new("h", ShaderValueType.Float), new("f", ShaderValueType.Float4),
                new("s", ShaderValueType.Float4), new("r", ShaderValueType.Float4),
                new("d", ShaderValueType.Float)],
            "h+f.a*d+s.a*2.0*r.z*(1.0-d)");
        return g.Divide(g.Call<ShaderFloat>("tidalWideSeabedHeight", null, ShaderValue.From(terrainHeight),
            ShaderValue.From(fineSample), ShaderValue.From(sample), ShaderValue.From(wide), ShaderValue.From(domain)), g.Constant(1f));
    }

    // Only fallback ray correction uses this lossy opt-in. Caustic receivers and radiance gradients
    // retain the exact triangle/stone reader. When fallbacks are eager, so neither fallback reads height.
    internal ShaderExpr<ShaderFloat> RefractionHeight(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point)
    {
        if (!BakedRefractionHeight) return SeabedHeight(b, point);
        if (b.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute))
            throw new RenderContractException("TIDAL_BAKED_HEIGHT_STAGE: Baked refraction height requires Color or Compute.");
        if (!validatedBakedHeight) { ValidateBakedSeabedAtlas(scene.SeabedLookup); validatedBakedHeight = true; }
        var g = b.Graph; var lookup = SeabedLookup(b);
        Native(g, "tidalBakedHeightRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
            "all((asuint(p)&2139095040)!=2139095040)&&all(abs(p)<=1000000.0)?"
            + "float4(min(min(p.x+8.0,p.z+8.0),min(2.0-p.x,2.0-p.z)),"
            + "smoothstep(0.08,0.24,min(min(p.x+8.0,p.z+8.0),min(2.0-p.x,2.0-p.z))),"
            + "(384.0+clamp((p.x+8.0)*12.8,0.5,127.5))/512.0,"
            + "(128.0+clamp((p.z+8.0)*12.8,0.5,127.5))/256.0):float4(asfloat(2143289344))");
        // Validate all p-derived values before Bool reduction, including outside/inactive pixels.
        var record = g.Divide(g.Call<ShaderFloat4>("tidalBakedHeightRecord", null, ShaderValue.From(point)), g.Constant(Vector4.One));
        var edge = g.Component(record, 0); var weight = g.Component(record, 1);
        var uv = g.Components<ShaderFloat2>(record, 2, 3);
        var zero = g.Constant(0f);
        var exact = g.When(g.Less(edge, g.Constant(BakedSeabedBlendEnd)), zero, () => SeabedHeight(b, point));
        var baked = g.When(g.Less(g.Constant(BakedSeabedBlendStart), edge), zero, () =>
        {
            var texel = g.Sample(lookup, uv, g.Constant(0f));
            var code = g.Dot(g.Rgb(texel), g.Constant(new Vector3(256, 1, 0)));
            return g.Add(g.Multiply(code, g.Constant(255f / 65535 * (BakedSeabedMaximumHeight - BakedSeabedMinimumHeight))),
                g.Constant(BakedSeabedMinimumHeight));
        });
        return g.Lerp(exact, baked, weight);
    }

    private ShaderExpr<ShaderFloat> RefractedGroundOpticalPath(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat3> incident,
        ShaderExpr<ShaderFloat3> shadingNormal, ShaderExpr<ShaderFloat3> direction,
        ShaderExpr<ShaderFloat> maximum)
    {
        if (refractedGround.TryGetValue(b, out var existing)) return existing.Path;
        var g = b.Graph;
        var lookup = SeabedLookup(b);
        Native(g, "tidalGroundRayPoint", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("t", ShaderValueType.Float)],
            "p+r*t");
        Native(g, "tidalGroundRayPath", ShaderValueType.Float, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("h", ShaderValueType.Float),
                new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("maximum", ShaderValueType.Float)],
            "r.y< -0.02?min(max(p.y-h,0.0)/max(-r.y,0.02),maximum):maximum");
        ShaderExpr<ShaderFloat> Path(ShaderExpr<ShaderFloat3> p) => g.Call<ShaderFloat>("tidalGroundRayPath", null,
            ShaderValue.From(point), ShaderValue.From(RefractionHeight(b, p)), ShaderValue.From(direction), ShaderValue.From(maximum));
        var end = point; var path = Path(end);
        // Four bounded corrections use the ray's actual X/Z, rather than the water receiver X/Z.
        // The filtered top field is an appearance fallback; this is not general triangle ray tracing.
        for (int i = 0; i < 4; i++)
        {
            end = g.Call<ShaderFloat3>("tidalGroundRayPoint", null, ShaderValue.From(point), ShaderValue.From(direction), ShaderValue.From(path));
            path = Path(end);
        }
        end = g.Call<ShaderFloat3>("tidalGroundRayPoint", null, ShaderValue.From(point), ShaderValue.From(direction), ShaderValue.From(path));
        refractedGround.Add(b, new(path, end, lookup));
        return path;
    }

    private ShaderExpr<ShaderFloat4> RefractedGroundRadiance(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat3> incident)
    {
        if (!refractedGround.TryGetValue(b, out var hit))
            throw new InvalidOperationException("The refracted ground path must be declared before its radiance on the same builder.");
        var g = b.Graph;
        var atlas = g.Sample(hit.Lookup, scene.ContinuousCrest ? ContinuousSeabedUv(b,hit.End)
            : g.Call<ShaderFloat2>("tidalSeabedUv", null, ShaderValue.From(hit.End)), g.Constant(0f));
        Native(g, "tidalSeabedSandUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
            "float2((256.5+frac(p.x*2.0)*63.0)/512.0,(0.5+frac(-p.z*2.0)*63.0)/256.0)");
        var sand = g.Sample(hit.Lookup, g.Call<ShaderFloat2>("tidalSeabedSandUv", null, ShaderValue.From(hit.End)), g.Constant(0f));
        var ground = OpticalGround(b).SampleWithGradient(hit.End);
        var irradiance = scene.Environment.DiffuseCube.Sample(Vector3.UnitY);
        Native(g, "tidalSeabedGroundRadiance", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("atlas", ShaderValueType.Float4), new("sand", ShaderValueType.Float4), new("gradient", ShaderValueType.Float3),
                new("weight", ShaderValueType.Float), new("sun", ShaderValueType.Float3),
                new("solar", ShaderValueType.Float3), new("sky", ShaderValueType.Float3)],
            "float4(lerp(sand.rgb*float3(0.76,0.69,0.51)*0.62*(solar*max(dot(normalize(float3(-gradient.x,1.0,-gradient.z)),sun),0.0)/3.14159265+sky),atlas.rgb*4.0,weight),1.0)");
        var colour = g.Call<ShaderFloat4>("tidalSeabedGroundRadiance", null, ShaderValue.From(atlas), ShaderValue.From(sand),
            ShaderValue.From(ground.WorldGradient), ShaderValue.From(g.Call<ShaderFloat>("tidalSeabedDomainWeight", null, ShaderValue.From(hit.End))),
            ShaderValue.From(g.Constant(scene.Sky.Model.Parameters.SunDirection)), ShaderValue.From(g.Constant(scene.Sky.Model.DirectSunIrradiance)),
            ShaderValue.From(g.Constant(new Vector3(irradiance.X, irradiance.Y, irradiance.Z))));
        if (!UsesWideSeabed) return colour;
        var wide = WideSeabedRecord(b, hit.End);
        var value = g.Sample(hit.Lookup, g.Components<ShaderFloat2>(wide, 0, 1), g.Constant(0f));
        // The fine 256ﾂｲ reference wins throughout its interior; the wider field fills only its edge/outside.
        var weight = g.Multiply(g.Component(wide, 2), g.Subtract(g.Constant(1f),
            g.Call<ShaderFloat>("tidalSeabedDomainWeight", null, ShaderValue.From(hit.End))));
        // Reuse the declared LinearColor conversion with a fully selected atlas value; no new Native is required.
        var radiance = g.Call<ShaderFloat4>("tidalSeabedGroundRadiance", null, ShaderValue.From(value), ShaderValue.From(sand),
            ShaderValue.From(ground.WorldGradient), ShaderValue.From(g.Constant(1f)),
            ShaderValue.From(g.Constant(scene.Sky.Model.Parameters.SunDirection)), ShaderValue.From(g.Constant(scene.Sky.Model.DirectSunIrradiance)),
            ShaderValue.From(g.Constant(new Vector3(irradiance.X, irradiance.Y, irradiance.Z))));
        return g.Lerp(colour, radiance, weight);
    }

    private ShaderExpr<ShaderFloat> RefractedGroundDonorConfidence(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat3> direction, ShaderExpr<ShaderFloat> path)
    {
        if (!refractedGround.TryGetValue(b, out var hit))
            throw new InvalidOperationException("The refracted ground path must be declared before its donor confidence on the same builder.");
        var g = b.Graph; var projected = RenderViewShader.Project(g, hit.End);
        Native(g, "tidalGroundDonorEdge", ShaderValueType.Float, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("valid", ShaderValueType.Bool)],
            "valid?smoothstep(0.0,0.035,min(min(uv.x,uv.y),min(1.0-uv.x,1.0-uv.y))):0.0");
        return g.Call<ShaderFloat>("tidalGroundDonorEdge", null,
            ShaderValue.From(projected.Uv), ShaderValue.From(projected.Valid));
    }

    internal static Texture2DAsset BakeSeabedLookup(TidalCoveScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        int n = SeabedLookupResolution;
        var top = new float[n * n]; var baseHeight = new float[top.Length];
        var normals = new Vector3[top.Length]; var colours = new Vector3[top.Length];
        var stonePixel = new bool[top.Length];
        Vector3 Position(int x, int z, float y = 0) => new(SeabedLookupOrigin.X + (x + .5f) / n * SeabedLookupSize.X,
            y, SeabedLookupOrigin.Y + (z + .5f) / n * SeabedLookupSize.Y);
        for (int z = 0; z < n; z++) for (int x = 0; x < n; x++)
        {
            int i = z * n + x; var p = Position(x, z); var ground = scene.Ground.SampleWithGradient(p);
            baseHeight[i] = top[i] = ground.Height;
            normals[i] = Vector3.Normalize(new(-ground.WorldGradient.X, 1, -ground.WorldGradient.Z));
            colours[i] = TidalCoveScene.SandBaseColor;
        }
        var meshes = Enumerable.Range(0, 3).Select(i => AppearanceAssets.CreateRock("fallback-rock-" + i, i)).ToArray();
        foreach (var stone in TidalCoveScene.SeabedStones)
        {
            var mesh = meshes[stone.Variant]; var world = stone.World;
            if (!Matrix4x4.Invert(world, out var inverse)) throw new InvalidOperationException("Seabed stone has a singular transform.");
            var normalMatrix = Matrix4x4.Transpose(inverse);
            var points = mesh.Vertices.Select(v => Vector3.Transform(v.Position, world)).ToArray();
            var smooth = mesh.Vertices.Select(v => Vector3.Normalize(Vector3.TransformNormal(v.Normal, normalMatrix))).ToArray();
            foreach (var p in points)
                if (!RenderMath.Finite(p) || p.X < -7.9f || p.Z < -7.9f || p.X > 1.9f || p.Z > 1.9f)
                    throw new InvalidOperationException("The static seabed stone lies outside its explicitly authored lookup domain.");
            for (int t = 0; t < mesh.Indices.Length; t += 3)
            {
                int ia = (int)mesh.Indices[t], ib = (int)mesh.Indices[t + 1], ic = (int)mesh.Indices[t + 2];
                var a = points[ia]; var bb = points[ib]; var c = points[ic];
                float determinant = (bb.Z - c.Z) * (a.X - c.X) + (c.X - bb.X) * (a.Z - c.Z);
                if (MathF.Abs(determinant) < 1e-10f) continue;
                int X(float value) => Math.Clamp((int)MathF.Floor((value - SeabedLookupOrigin.X) / SeabedLookupSize.X * n), 0, n - 1);
                int Z(float value) => Math.Clamp((int)MathF.Floor((value - SeabedLookupOrigin.Y) / SeabedLookupSize.Y * n), 0, n - 1);
                int x0 = X(MathF.Min(a.X, MathF.Min(bb.X, c.X))), x1 = X(MathF.Max(a.X, MathF.Max(bb.X, c.X)));
                int z0 = Z(MathF.Min(a.Z, MathF.Min(bb.Z, c.Z))), z1 = Z(MathF.Max(a.Z, MathF.Max(bb.Z, c.Z)));
                for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++)
                {
                    var p = Position(x, z);
                    float wa = ((bb.Z - c.Z) * (p.X - c.X) + (c.X - bb.X) * (p.Z - c.Z)) / determinant;
                    float wb = ((c.Z - a.Z) * (p.X - c.X) + (a.X - c.X) * (p.Z - c.Z)) / determinant;
                    float wc = 1 - wa - wb;
                    if (wa < 0 || wb < 0 || wc < 0) continue;
                    int i = z * n + x; float h = wa * a.Y + wb * bb.Y + wc * c.Y;
                    if (h <= top[i]) continue;
                    top[i] = h; normals[i] = Vector3.Normalize(smooth[ia] * wa + smooth[ib] * wb + smooth[ic] * wc);
                    colours[i] = stone.BaseColor; stonePixel[i] = true;
                }
            }
        }
        float Height(Vector3 p)
        {
            var uv = (new Vector2(p.X, p.Z) - SeabedLookupOrigin) / SeabedLookupSize;
            if (uv.X < 0 || uv.X > 1 || uv.Y < 0 || uv.Y > 1) return scene.Ground.Sample(p);
            float fx = uv.X * n - .5f, fz = uv.Y * n - .5f;
            int x = (int)MathF.Floor(fx), z = (int)MathF.Floor(fz);
            float At(int px, int pz) => top[Math.Clamp(pz, 0, n - 1) * n + Math.Clamp(px, 0, n - 1)];
            float Lerp(float a, float b, float t) => a + (b - a) * t;
            return Lerp(Lerp(At(x, z), At(x + 1, z), fx - x), Lerp(At(x, z + 1), At(x + 1, z + 1), fx - x), fz - z);
        }
        var sun = scene.Sky.Model.Parameters.SunDirection; var solar = scene.Sky.Model.DirectSunIrradiance;
        var skyValue = scene.Environment.DiffuseCube.Sample(Vector3.UnitY); var sky = new Vector3(skyValue.X, skyValue.Y, skyValue.Z);
        var rgba = new byte[n * 2 * n * 4];
        byte Byte(float value)
        {
            if (!float.IsFinite(value) || value < 0 || value > 1) throw new InvalidOperationException("Seabed lookup exceeds its declared finite encoding range.");
            return (byte)Math.Clamp((int)MathF.Round(value * 255), 0, 255);
        }
        for (int z = 0; z < n; z++) for (int x = 0; x < n; x++)
        {
            int i = z * n + x; var p = Position(x, z, top[i]);
            float visibility = 1;
            for (int step = 1; step <= 32; step++)
            {
                var q = p + sun * (step * .08f);
                if (Height(q) > q.Y + .012f) { visibility = 0; break; }
            }
            var kind = stonePixel[i] ? AppearanceAssets.Kind.Rock : AppearanceAssets.Kind.Sand;
            var albedo = AppearanceAssets.SampleGroundAlbedo(p, normals[i], kind, colours[i], stonePixel[i] ? 0 : 1);
            var radiance = albedo * (solar * (MathF.Max(Vector3.Dot(normals[i], sun), 0) * visibility / MathF.PI) + sky);
            int at = (z * n * 2 + x) * 4;
            rgba[at] = Byte(radiance.X / SeabedRadianceScale); rgba[at + 1] = Byte(radiance.Y / SeabedRadianceScale);
            rgba[at + 2] = Byte(radiance.Z / SeabedRadianceScale); rgba[at + 3] = Byte((top[i] - baseHeight[i]) / SeabedHeightScale);
        }
        // The atlas's other half owns the same linear sand tile used outside the static stone domain.
        // It replaces fallbackSand, so the Color shader keeps its eight-resource contract.
        for (int z = 0; z < 64; z++) for (int x = 0; x < 64; x++)
        {
            var value = AppearanceAssets.SandAlbedo.Sample(new((x + .5f) / 64, (z + .5f) / 64), 2);
            int at = (z * n * 2 + n + x) * 4;
            rgba[at] = Byte(value.X); rgba[at + 1] = Byte(value.Y); rgba[at + 2] = Byte(value.Z); rgba[at + 3] = 0;
        }
        // The exact terrain knots share this same immutable texture. Atlas readers snap to each
        // knot's centre before byte decoding; they never interpolate packed float byte channels.
        const int terrainX = 256, terrainY = 96;
        if (scene.Ground.Width > 129 || scene.Ground.Height > 129
            || terrainX + scene.Ground.Width > n * 2 || terrainY + scene.Ground.Height > n)
            throw new InvalidOperationException("The terrain knot block does not fit the declared seabed atlas.");
        var terrain = scene.Ground.Save();
        int rowBytes = checked(scene.Ground.Width * 4);
        for (int row = 0; row < scene.Ground.Height; row++)
            terrain.AsSpan(WorldTerrainHeight.HeaderBytes + row * rowBytes, rowBytes)
                .CopyTo(rgba.AsSpan(((terrainY + row) * n * 2 + terrainX) * 4, rowBytes));
        if (BakedRefractionHeight)
        {
            if (scene.Ground.Width > BakedSeabedTexelX - terrainX)
                throw new InvalidOperationException("Baked seabed height would overlap the exact terrain knot block.");
            if (!float.IsFinite(scene.Ground.MinimumHeight) || !float.IsFinite(scene.Ground.MaximumHeight)
                || scene.Ground.MinimumHeight < BakedSeabedMinimumHeight || scene.Ground.MaximumHeight > BakedSeabedMaximumHeight)
                throw new InvalidOperationException("The complete immutable terrain exceeds the Baked [-8,4]m range.");
            // Validate the entire owned source field, not only pixels reached by the runtime branch.
            for (int i = 0; i < top.Length; i++)
                if (!float.IsFinite(baseHeight[i]) || !float.IsFinite(top[i])
                    || baseHeight[i] < BakedSeabedMinimumHeight || top[i] > BakedSeabedMaximumHeight)
                    throw new InvalidOperationException("Baked seabed source exceeds its declared finite [-8,4]m height range.");
            for (int z = 0; z < BakedSeabedResolution; z++) for (int x = 0; x < BakedSeabedResolution; x++)
            {
                double sum = 0;
                for (int dz = 0; dz < 2; dz++) for (int dx = 0; dx < 2; dx++)
                {
                    int px = x * 2 + dx, pz = z * 2 + dz, index = pz * n + px;
                    var p = Position(px, pz); float edge = SeabedEdge(p);
                    float lift = rgba[(pz * n * 2 + px) * 4 + 3] / 255f * SeabedHeightScale;
                    sum += baseHeight[index] + lift * SeabedBlend(edge, 0, .12f);
                }
                ushort encoded = EncodeBakedSeabedHeight((float)(sum * .25));
                int at = ((BakedSeabedTexelY + z) * n * 2 + BakedSeabedTexelX + x) * 4;
                rgba[at] = (byte)(encoded >> 8); rgba[at + 1] = (byte)encoded;
                rgba[at + 2] = 75; rgba[at + 3] = 255; // immutable encoding marker, checked before Shader declaration
            }
        }
        if (UsesWideSeabed) BakeWideSeabed(scene, rgba);
        return new(n * 2, n, rgba, TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Clamp);
    }

    private static void BakeWideSeabed(TidalCoveScene scene, byte[] rgba)
    {
        const int width = WideSeabedWidth, height = WideSeabedHeight, atlasWidth = 512;
        if (rgba.Length != 512 * 256 * 4 || WideSeabedTexelX < 320 || WideSeabedTexelX + width > atlasWidth
            || WideSeabedTexelY != 0 || height > 96)
            throw new InvalidOperationException("The wide seabed rectangle overlaps an existing atlas tile.");
        var top = new float[width * height]; var baseHeight = new float[top.Length];
        var normal = new Vector3[top.Length]; var colour = new Vector3[top.Length]; var rock = new bool[top.Length];
        Vector3 Position(int x, int z, float y = 0) => new(WideSeabedOrigin.X + (x + .5f) / width * WideSeabedSize.X,
            y, WideSeabedOrigin.Y + (z + .5f) / height * WideSeabedSize.Y);
        for (int z = 0; z < height; z++) for (int x = 0; x < width; x++)
        {
            int index = z * width + x; var ground = scene.Ground.SampleWithGradient(Position(x, z));
            if (!float.IsFinite(ground.Height) || !RenderMath.Finite(ground.WorldGradient))
                throw new InvalidOperationException("Wide seabed terrain must be finite throughout the complete owned rectangle.");
            baseHeight[index] = top[index] = ground.Height;
            normal[index] = Vector3.Normalize(new(-ground.WorldGradient.X, 1, -ground.WorldGradient.Z));
            colour[index] = TidalCoveScene.SandBaseColor;
        }
        var meshes = Enumerable.Range(0, 3).Select(i => AppearanceAssets.CreateRock("wide-reference-rock-" + i, i)).ToArray();
        // Both fields read immutable definitions used by the actual Scene instances. No geometry is invented here.
        foreach (var stone in TidalCoveScene.SubmergedStones.Concat(TidalCoveScene.SeabedStones))
        {
            var mesh = meshes[stone.Variant]; mesh.Validate();
            if (!Matrix4x4.Invert(stone.World, out var inverse) || !RenderMath.Finite(inverse))
                throw new InvalidOperationException("Wide seabed stone requires a finite nonsingular World transform.");
            var matrix = Matrix4x4.Transpose(inverse);
            var points = mesh.Vertices.Select(v => Vector3.Transform(v.Position, stone.World)).ToArray();
            var normals = mesh.Vertices.Select(v => Vector3.Normalize(Vector3.TransformNormal(v.Normal, matrix))).ToArray();
            if (points.Any(p => !RenderMath.Finite(p)) || normals.Any(p => !RenderMath.Finite(p)))
                throw new InvalidOperationException("Wide seabed geometry and normals must be finite, including clipped vertices.");
            if (TidalCoveScene.SubmergedStones.Contains(stone) && points.Any(p => p.X < -11.76f || p.X > 9.76f || p.Z < -15.76f || p.Z > -7.24f))
                throw new InvalidOperationException("A submerged stone exceeds the declared complete wide lookup domain.");
            for (int t = 0; t < mesh.Indices.Length; t += 3)
            {
                int ia = (int)mesh.Indices[t], ib = (int)mesh.Indices[t + 1], ic = (int)mesh.Indices[t + 2];
                var a = points[ia]; var b = points[ib]; var c = points[ic];
                if (MathF.Max(a.X, MathF.Max(b.X, c.X)) < -12 || MathF.Min(a.X, MathF.Min(b.X, c.X)) > 10
                    || MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) < -16 || MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) > -7) continue;
                float det = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
                if (!float.IsFinite(det)) throw new InvalidOperationException("Wide seabed triangle determinant is nonfinite.");
                if (MathF.Abs(det) < 1e-10f) continue;
                int X(float v) => Math.Clamp((int)MathF.Floor((v + 12) / 22 * width), 0, width - 1);
                int Z(float v) => Math.Clamp((int)MathF.Floor((v + 16) / 9 * height), 0, height - 1);
                int x0 = X(MathF.Min(a.X, MathF.Min(b.X, c.X))), x1 = X(MathF.Max(a.X, MathF.Max(b.X, c.X)));
                int z0 = Z(MathF.Min(a.Z, MathF.Min(b.Z, c.Z))), z1 = Z(MathF.Max(a.Z, MathF.Max(b.Z, c.Z)));
                for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++)
                {
                    var p = Position(x, z);
                    float wa = ((b.Z - c.Z) * (p.X - c.X) + (c.X - b.X) * (p.Z - c.Z)) / det;
                    float wb = ((c.Z - a.Z) * (p.X - c.X) + (a.X - c.X) * (p.Z - c.Z)) / det, wc = 1 - wa - wb;
                    if (wa < 0 || wb < 0 || wc < 0) continue;
                    int i = z * width + x; float y = wa * a.Y + wb * b.Y + wc * c.Y;
                    if (!float.IsFinite(y)) throw new InvalidOperationException("Wide seabed triangle height is nonfinite.");
                    if (y <= top[i]) continue;
                    top[i] = y; normal[i] = Vector3.Normalize(normals[ia] * wa + normals[ib] * wb + normals[ic] * wc);
                    colour[i] = stone.BaseColor; rock[i] = true;
                }
            }
        }
        float Height(Vector3 p)
        {
            float fx = (p.X + 12) / 22 * width - .5f, fz = (p.Z + 16) / 9 * height - .5f;
            if (fx < -.5f || fx > width - .5f || fz < -.5f || fz > height - .5f) return scene.Ground.Sample(p);
            int x = (int)MathF.Floor(fx), z = (int)MathF.Floor(fz);
            float At(int px, int pz) => top[Math.Clamp(pz, 0, height - 1) * width + Math.Clamp(px, 0, width - 1)];
            float Lerp(float a, float b, float t) => a + (b - a) * t;
            return Lerp(Lerp(At(x, z), At(x + 1, z), fx - x), Lerp(At(x, z + 1), At(x + 1, z + 1), fx - x), fz - z);
        }
        byte Byte(float value)
        {
            if (!float.IsFinite(value) || value < 0 || value > 1)
                throw new InvalidOperationException("Wide seabed exceeds its finite nonnegative radiance/lift encoding.");
            return (byte)Math.Clamp((int)MathF.Round(value * 255), 0, 255);
        }
        var sun = scene.Sky.Model.Parameters.SunDirection; var solar = scene.Sky.Model.DirectSunIrradiance;
        var cube = scene.Environment.DiffuseCube.Sample(Vector3.UnitY); var sky = new Vector3(cube.X, cube.Y, cube.Z);
        for (int z = 0; z < height; z++) for (int x = 0; x < width; x++)
        {
            int i = z * width + x; var p = Position(x, z, top[i]);
            if (!float.IsFinite(top[i]) || !RenderMath.Finite(normal[i]) || !RenderMath.Finite(colour[i]))
                throw new InvalidOperationException("Wide seabed source is nonfinite, including unreached runtime cells.");
            float visibility = 1;
            for (int step = 1; step <= 32; step++)
            {
                var q = p + sun * (step * .08f);
                if (Height(q) > q.Y + .012f) { visibility = 0; break; }
            }
            var albedo = AppearanceAssets.SampleGroundAlbedo(p, normal[i], rock[i] ? AppearanceAssets.Kind.Rock : AppearanceAssets.Kind.Sand,
                colour[i], rock[i] ? 0 : 1);
            var radiance = albedo * (solar * (MathF.Max(Vector3.Dot(normal[i], sun), 0) * visibility / MathF.PI) + sky);
            int at = ((WideSeabedTexelY + z) * atlasWidth + WideSeabedTexelX + x) * 4;
            rgba[at] = Byte(radiance.X / WideSeabedRadianceScale); rgba[at + 1] = Byte(radiance.Y / WideSeabedRadianceScale);
            rgba[at + 2] = Byte(radiance.Z / WideSeabedRadianceScale); rgba[at + 3] = Byte((top[i] - baseHeight[i]) / WideSeabedMaximumLift);
        }
    }

    internal static ushort EncodeBakedSeabedHeight(float height)
    {
        if (!float.IsFinite(height) || height < BakedSeabedMinimumHeight || height > BakedSeabedMaximumHeight)
            throw new ArgumentOutOfRangeException(nameof(height));
        return (ushort)Math.Round((height - (double)BakedSeabedMinimumHeight)
            / (BakedSeabedMaximumHeight - BakedSeabedMinimumHeight) * 65535, MidpointRounding.ToEven);
    }
    internal static void ValidateBakedSeabedAtlas(Texture2DAsset atlas)
    {
        ArgumentNullException.ThrowIfNull(atlas);
        if (atlas.Width != 512 || atlas.Height != 256 || atlas.ColorSpace != TextureColorSpace.Data
            || atlas.Filter != TextureFilter.Linear || atlas.Address != TextureAddress.Clamp || atlas.MipCount != 1)
            throw new InvalidOperationException("Baked seabed height requires the immutable 512x256 Data/Linear/Clamp atlas without mipmaps.");
        var bytes = atlas.CopyMip(0);
        for (int z = 0; z < BakedSeabedResolution; z++) for (int x = 0; x < BakedSeabedResolution; x++)
        {
            int at = ((BakedSeabedTexelY + z) * atlas.Width + BakedSeabedTexelX + x) * 4;
            if (bytes[at + 2] != 75 || bytes[at + 3] != 255)
                throw new InvalidOperationException("Baked seabed height encoding marker is missing or invalid.");
        }
    }
    private static float SeabedEdge(Vector3 p)
    {
        if (!RenderMath.Finite(p) || MathF.Abs(p.X) > 1000000 || MathF.Abs(p.Y) > 1000000 || MathF.Abs(p.Z) > 1000000)
            throw new ArgumentOutOfRangeException(nameof(p));
        return MathF.Min(MathF.Min(p.X + 8, p.Z + 8), MathF.Min(2 - p.X, 2 - p.Z));
    }
    private static float SeabedBlend(float edge, float start, float end)
    { float t = Math.Clamp((edge - start) / (end - start), 0, 1); return t * t * (3 - 2 * t); }
    internal static float EvaluateExactSeabedHeight(TidalCoveScene scene, Texture2DAsset atlas, Vector3 p)
    {
        float edge = SeabedEdge(p);
        var uv = Vector2.Clamp((new Vector2(p.X, p.Z) - SeabedLookupOrigin) / SeabedLookupSize,
            new(1f / 512), new(1 - 1f / 512)); uv.X *= .5f;
        return scene.Ground.Sample(p) + atlas.Sample(uv).W * SeabedHeightScale * SeabedBlend(edge, 0, .12f);
    }
    internal static float EvaluateBakedSeabedHeight(TidalCoveScene scene, Texture2DAsset atlas, Vector3 p)
    {
        float edge = SeabedEdge(p);
        if (edge <= BakedSeabedBlendStart) return EvaluateExactSeabedHeight(scene, atlas, p);
        var cells = Vector2.Clamp((new Vector2(p.X, p.Z) - SeabedLookupOrigin) / SeabedLookupSize * BakedSeabedResolution,
            new(.5f), new(BakedSeabedResolution - .5f));
        var value = atlas.Sample(new((BakedSeabedTexelX + cells.X) / atlas.Width, (BakedSeabedTexelY + cells.Y) / atlas.Height));
        float height = (value.X * 256 + value.Y) * 255 / 65535 * (BakedSeabedMaximumHeight - BakedSeabedMinimumHeight) + BakedSeabedMinimumHeight;
        if (edge >= BakedSeabedBlendEnd) return height;
        float exact = EvaluateExactSeabedHeight(scene, atlas, p);
        return exact + (height - exact) * SeabedBlend(edge, BakedSeabedBlendStart, BakedSeabedBlendEnd);
    }
}
