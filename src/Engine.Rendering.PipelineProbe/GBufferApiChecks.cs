using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Declaration/source checks. Cook, native Reflection and GPU field pixels are checked by the producer integration fixture.</summary>
internal static class GBufferApiChecks
{
    internal static PipelineCheck[] Run(string engineRoot)
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool pass, string detail)
        { checks.Add(new("gbuffer-api-" + name, pass, detail)); if (!pass) throw new RenderContractException("GBUFFER_API_VERIFY_" + name); }
        void Reject(string name, string code, Action action)
        {
            try { action(); }
            catch (RenderContractException error) { Check(name, error.Code == code, error.Message); return; }
            catch (ShaderBuildException error) { Check(name, error.Diagnostic.Code == code, error.Message); return; }
            Check(name, false, "An invalid declaration was accepted.");
        }
        var standard = RenderGBufferLayout.Standard;
        Check("standard-locations", standard.ColorAttachmentCount == 3 && standard.ObjectIdLocation == 3 && standard.Find(RenderGBufferChannel.Metallic) == (0, 3) && standard.Find(RenderGBufferChannel.Roughness) == (1, 3) && standard.Find(RenderGBufferChannel.Coverage) == (2, 3), "Three named float4 planes precede the separate uint ObjectId output.");
        Check("standard-logical-bytes", standard.LogicalBytes(1920, 1080) == 116121600 && standard.LogicalBytes(1920, 1080, 2) == 111974400, "Logical attachments include all color planes, uint ID and the selected two/four-byte depth.");
        var restored = RenderGBufferLayout.ParseJson(standard.CanonicalJson);
        Check("layout-roundtrip", restored.ContentSha256 == standard.ContentSha256 && restored.CanonicalJson == standard.CanonicalJson, "Canonical field placement, fixed zero clears and Depth/ID meanings survive owned JSON.");
        var channels = new[] { RenderGBufferChannel.BaseColorR, RenderGBufferChannel.BaseColorG, RenderGBufferChannel.BaseColorB, RenderGBufferChannel.Metallic };
        var first = new RenderGBufferAttachment("first", channels); channels[0] = RenderGBufferChannel.Zero;
        var planes = new[] { first, standard.Attachments[1], standard.Attachments[2] }; var isolated = new RenderGBufferLayout("isolated", planes); planes[0] = standard.Attachments[2];
        var exported = isolated.Attachments; exported[0] = standard.Attachments[2]; var exportedChannels = first.Channels; exportedChannels[0] = RenderGBufferChannel.Zero;
        Check("copy-isolation", isolated.Attachments[0].Id == "first" && first.Channel(0) == RenderGBufferChannel.BaseColorR, "Constructor and getter arrays cannot mutate the accepted layout or attachment.");
        var repacked = new RenderGBufferLayout("swizzled", [
            new("surface-a", RenderGBufferChannel.Coverage, RenderGBufferChannel.NormalZ, RenderGBufferChannel.BaseColorB, RenderGBufferChannel.Roughness),
            new("surface-b", RenderGBufferChannel.Metallic, RenderGBufferChannel.EmissionR, RenderGBufferChannel.NormalX, RenderGBufferChannel.BaseColorR),
            new("surface-c", RenderGBufferChannel.EmissionB, RenderGBufferChannel.NormalY, RenderGBufferChannel.EmissionG, RenderGBufferChannel.BaseColorG)]);
        Check("author-packing", repacked.Find(RenderGBufferChannel.Coverage) == (0, 0) && repacked.Find(RenderGBufferChannel.BaseColorR) == (1, 3) && repacked.ContentSha256 != standard.ContentSha256, "Fields can cross conventional RGB/alpha channels while preserving individual semantics.");
        var padded = new RenderGBufferLayout("padded", [..standard.Attachments, new("padding", RenderGBufferChannel.Zero, RenderGBufferChannel.Zero, RenderGBufferChannel.Zero, RenderGBufferChannel.Zero)]);
        Check("padding-repeat", padded.ColorAttachmentCount == 4 && padded.Find(RenderGBufferChannel.Coverage) == (2, 3), "Only zero padding may repeat.");
        Check("semantics", RenderGBufferLayout.Meaning(RenderGBufferChannel.BaseColorR) == "linear-base-color" && RenderGBufferLayout.Meaning(RenderGBufferChannel.Metallic) == "metallic-zero-to-one" && RenderGBufferLayout.Meaning(RenderGBufferChannel.Roughness).Contains("before-lighting-floor", StringComparison.Ordinal), "Mixed color/data packing retains meaning per field and authored Roughness.");
        Reject("channel-count", "GBUFFER_CHANNEL_TYPE", () => new RenderGBufferAttachment("bad", RenderGBufferChannel.Zero));
        Reject("channel-enum", "GBUFFER_CHANNEL_TYPE", () => new RenderGBufferAttachment("bad", (RenderGBufferChannel)255, RenderGBufferChannel.Zero, RenderGBufferChannel.Zero, RenderGBufferChannel.Zero));
        Reject("id", "GBUFFER_ID", () => new RenderGBufferAttachment("objectId", RenderGBufferChannel.Zero, RenderGBufferChannel.Zero, RenderGBufferChannel.Zero, RenderGBufferChannel.Zero));
        Reject("attachment-duplicate", "GBUFFER_ATTACHMENT_ID_DUPLICATE", () => new RenderGBufferLayout("bad", [standard.Attachments[0], standard.Attachments[0], standard.Attachments[2]]));
        Reject("field-duplicate", "GBUFFER_FIELD_DUPLICATE", () => new RenderGBufferLayout("bad", [..standard.Attachments, new("duplicate", RenderGBufferChannel.Coverage, RenderGBufferChannel.Zero, RenderGBufferChannel.Zero, RenderGBufferChannel.Zero)]));
        Reject("field-missing", "GBUFFER_FIELD_MISSING", () => new RenderGBufferLayout("bad", [standard.Attachments[0], standard.Attachments[1]]));
        Reject("capacity", "GBUFFER_ATTACHMENTS", () => new RenderGBufferLayout("bad", Enumerable.Range(0, 9).Select(i => new RenderGBufferAttachment("plane" + i, RenderGBufferChannel.Zero, RenderGBufferChannel.Zero, RenderGBufferChannel.Zero, RenderGBufferChannel.Zero))));
        Reject("wrong-depth-bytes", "GBUFFER_EXTENT", () => standard.LogicalBytes(1, 1, 3));
        Reject("bytes-overflow", "GBUFFER_MEMORY_BUDGET", () => standard.LogicalBytes(int.MaxValue, int.MaxValue));
        Reject("duplicate-json", "GBUFFER_JSON_SCHEMA", () => RenderGBufferLayout.ParseJson(standard.CanonicalJson.Replace("\"schemaVersion\":1", "\"schemaVersion\":1,\"schemaVersion\":1", StringComparison.Ordinal)));
        Reject("format-json", "GBUFFER_FORMAT", () => RenderGBufferLayout.ParseJson(standard.CanonicalJson.Replace("RGBA32_SFLOAT", "RGBA8_SRGB", StringComparison.Ordinal)));
        Reject("clear-json", "GBUFFER_JSON_SCHEMA", () => RenderGBufferLayout.ParseJson(standard.CanonicalJson.Replace("\"clear\":[0,0,0,0]", "\"clear\":[0,0,0,1]", StringComparison.Ordinal)));
        Reject("id-location-json", "GBUFFER_JSON_SCHEMA", () => RenderGBufferLayout.ParseJson(standard.CanonicalJson.Replace("\"objectIdLocation\":3", "\"objectIdLocation\":1", StringComparison.Ordinal)));
        Reject("numeric-enum-json", "GBUFFER_CHANNEL_TYPE", () => RenderGBufferLayout.ParseJson(standard.CanonicalJson.Replace("\"BaseColorR\"", "\"1\"", StringComparison.Ordinal)));
        var fragment = MaterialShaderAuthoring.SurfaceFragment(); var vertex = MaterialShaderAuthoring.Vertex();
        string fixedSource = File.ReadAllText(Path.Combine(engineRoot, "assets/shaders/w66-forward/forward.slang"));
        string oldSource = MaterialShaderAuthoring.Wrap(fragment, vertex, fixedSource);
        string source = MaterialShaderAuthoring.WrapGBuffer(fragment, vertex, fixedSource, standard);
        int entry = source.IndexOf("_engineGBufferOutput " + MaterialShaderAuthoring.GBufferFragmentEntry + "(", StringComparison.Ordinal);
        string body = source[entry..];
        Check("lighting-free-entry", !body.Contains("visibility(", StringComparison.Ordinal) && !body.Contains("frame.light", StringComparison.Ordinal) && !body.Contains("frame.eyeExposure.w", StringComparison.Ordinal) && !body.Contains("encodeSrgb(", StringComparison.Ordinal), "The G-buffer entry evaluates Surface values without Light, Shadow, exposure or Tone.");
        Check("surface-evaluation", body.Contains("_engineAuthoredSurface=", StringComparison.Ordinal) && body.Contains("_engineSurfaceValid(_engineAuthoredSurface)", StringComparison.Ordinal) && body.Contains("rsqrt(dot(_engineAuthoredSurface.normal", StringComparison.Ordinal), "Owned Surface validation runs before field storage and final world-normal normalization.");
        Check("source-locations", source.Contains("float4 plane2:SV_Target2;uint objectId:SV_Target3;", StringComparison.Ordinal) && body.Contains("o.plane0=float4(_engineAuthoredSurface.baseColor.r,_engineAuthoredSurface.baseColor.g,_engineAuthoredSurface.baseColor.b,_engineAuthoredSurface.metallic);", StringComparison.Ordinal), "Float4 planes and exact uint ID occupy only their declared locations.");
        Check("invalid-sentinel", body.Contains("o.plane0=asfloat(uint4(0x7fc00000u));", StringComparison.Ordinal) && body.Contains("o.objectId=i.objectId;", StringComparison.Ordinal), "Invalid Surface fields produce NaN witnesses while preserving exact ObjectId.");
        string swizzled = MaterialShaderAuthoring.WrapGBuffer(fragment, vertex, fixedSource, repacked);
        Check("source-author-packing", swizzled.Contains("o.plane0=float4(1.0,_engineGBufferNormal.z,_engineAuthoredSurface.baseColor.b,_engineAuthoredSurface.roughness);", StringComparison.Ordinal), "Source is generated from the author layout rather than a fixed G-buffer column order.");
        Check("old-wrapper-unchanged", MaterialShaderAuthoring.Wrap(fragment, vertex, fixedSource) == oldSource, "New producer generation leaves the old Material wrapper route unchanged.");
        Reject("identity-vertex-required", "GBUFFER_VERTEX_UNSUPPORTED", () => MaterialShaderAuthoring.ValidateGBuffer(fragment, MaterialShaderAuthoring.Vertex("stretch"), standard));
        Reject("surface-required", "GBUFFER_SURFACE_REQUIRED", () => MaterialShaderAuthoring.ValidateGBuffer(MaterialShaderAuthoring.Fragment(), vertex, standard));
        var lit = new ShaderGraphBuilder(); var litSurface = Surface(lit); var litProgram = lit.BuildSurface("litSurface", MaterialLighting.Lit(lit, litSurface));
        Reject("lighting-recipe", "GBUFFER_LIGHTING_RECIPE_UNSUPPORTED", () => MaterialShaderAuthoring.ValidateGBuffer(litProgram, vertex, standard));
        var cube = new ShaderGraphBuilder(); var cubeSurface = Surface(cube); var cubeResource = cube.TextureCube("environment");
        var cubeProgram = cube.BuildSurface("cubeSurface", cubeSurface with { Emission = cube.Rgb(cube.SampleCube(cubeResource, cube.Constant(Vector3.UnitZ, ShaderSemantic.WorldDirection), cube.Constant(0f))) });
        Reject("cube-stage", "GBUFFER_RESOURCE_STAGE_UNSUPPORTED", () => MaterialShaderAuthoring.ValidateGBuffer(cubeProgram, vertex, standard));
        var shadow = new ShaderGraphBuilder(); var shadowSurface = Surface(shadow); var shadowMap = shadow.ShadowMap2D("shadow");
        var shadowProgram = shadow.BuildSurface("shadowSurface", shadowSurface with { Roughness = shadow.ShadowVisibility(shadowMap, shadow.Constant(Vector3.Zero, ShaderSemantic.WorldPosition)) });
        MaterialShaderAuthoring.ValidateGBuffer(shadowProgram, vertex, standard);
        string shadowSource=MaterialShaderAuthoring.WrapGBuffer(shadowProgram,vertex,fixedSource,standard);
        Check("shadow-stage-explicit",shadowSource.Contains("shadow",StringComparison.Ordinal)&&shadowProgram.Resources.Any(r=>RenderShadowSampling.IsShadow(r.Kind)),"Explicit Shadow resources retain their sampling expression and descriptor ABI in the Surface product; the backend must produce that map before raster.");
        return checks.ToArray();
    }
    private static ShaderMaterialSurface Surface(ShaderGraphBuilder b) => new(b.Constant(Vector4.One, ShaderSemantic.LinearColor),
        b.Constant(0f), b.Constant(.5f), b.Constant(Vector3.Zero, ShaderSemantic.LinearColor), b.Constant(Vector3.UnitZ, ShaderSemantic.WorldNormal));
}
