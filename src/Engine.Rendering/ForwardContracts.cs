using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

[StructLayout(LayoutKind.Sequential)]
public struct ForwardVertex
{
    public Vector3 Position;public Vector3 Normal;public Vector2 Uv;
    public ForwardVertex(Vector3 position,Vector3 normal,Vector2 uv){Position=position;Normal=normal;Uv=uv;}
}
public sealed partial record ForwardMesh(string Id,ForwardVertex[] Vertices,uint[] Indices,string AssetSha256,string SourceSymbol)
{
    private readonly Vector4[]? tangents;
    /// <summary>Optional tangent XYZ and handedness (+1 or -1), one value per vertex. The mesh owns a copy.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Vector4[]? Tangents { get => tangents?.ToArray(); init => tangents = value?.ToArray(); }
    internal ReadOnlySpan<Vector4> TangentData => tangents;
    internal long LogicalBytes => (long)Vertices.Length * 32 + (long)Indices.Length * 4 + (long)TangentData.Length * 16 + VertexStreamBytes + (GpuSkinning?.LogicalBytes ?? 0) + (GpuMorph?.LogicalBytes ?? 0);
    /// <summary>Opt into Vulkan palette-driven deformation for this mesh's bind-pose vertices.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public RenderGpuSkinning? GpuSkinning { get; init; }
    /// <summary>Relative deltas applied before optional GPU skinning.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public RenderGpuMorph? GpuMorph { get; init; }
    internal bool UsesGpuDeformation => GpuSkinning is not null || GpuMorph is not null;
    /// <summary>Explicit CPU deformation correspondence. Vertex indices keep their logical identity across updates;
    /// the owner retains positions only after a successful frame. Exact index topology, instance incarnation and
    /// vertex program must still match. Change MotionIdentity or reset History when reassigning vertex identities.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool FixedTopologyMotion {get;init;}
    public void Validate()=>Validate(null);
    public void Validate(RenderBudgetPolicy? policy)=>ValidateForBounds(policy,null);
    internal ConservativeMeshProof.Bounds? ValidateForBounds(RenderBudgetPolicy? policy,Action<ForwardVertex>? observe)
    {
        using var diagnostic=RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.MeshValidation);
        if (string.IsNullOrEmpty(Id) || Vertices is null || Indices is null)
            throw new RenderContractException("MESH_SHAPE",
                $"Mesh id='{Id ?? "null"}', vertices={Vertices?.Length.ToString() ?? "null"}, indices={Indices?.Length.ToString() ?? "null"}. Supply a nonempty mesh id and both arrays.");
        RenderSceneBudget.Mesh(Vertices.Length, Indices.Length, policy, Id);
        if (GpuSkinning is { } skinning)
        {
            if (skinning.VertexCount != Vertices.Length || FixedTopologyMotion) throw new RenderContractException("GPU_SKIN_MESH_BINDING");
            (policy ?? RenderBudgetPolicy.Compatibility).ValidateInput(LogicalBytes);
        }
        if (GpuMorph is { } morph)
        {
            if (morph.VertexCount != Vertices.Length || FixedTopologyMotion || morph.HasTangentDeltas && tangents is null)
                throw new RenderContractException("GPU_MORPH_MESH_BINDING");
            (policy ?? RenderBudgetPolicy.Compatibility).ValidateInput(LogicalBytes);
        }
        if (tangents is not null)
        {
            if (tangents.Length != Vertices.Length) throw new RenderContractException("MESH_TANGENT_COUNT", $"Mesh '{Id}' needs one tangent per vertex.");
            policy?.ValidateInput(checked((long)Vertices.Length * 48 + (long)Indices.Length * 4));
            foreach (var tangent in tangents)
            {
                float length = new Vector3(tangent.X, tangent.Y, tangent.Z).LengthSquared();
                if (!RenderMath.Finite(tangent) || !float.IsFinite(length) || length < 1e-8f || tangent.W is not (-1 or 1))
                    throw new RenderContractException("MESH_TANGENT_VALUE", $"Mesh '{Id}' requires a finite, nonzero tangent and a handedness of +1 or -1.");
            }
        }
        ValidateVertexStreams(policy);
        var bounds=observe is null?VertexScreening.Mesh(Vertices,1e-8f):null;
        if(bounds is null)
        foreach(var vertex in Vertices){if(!RenderMath.Finite(vertex.Position)||!RenderMath.Finite(vertex.Normal)||!float.IsFinite(vertex.Normal.LengthSquared())||vertex.Normal.LengthSquared()<1e-8f||!float.IsFinite(vertex.Uv.X)||!float.IsFinite(vertex.Uv.Y))throw new RenderContractException("MESH_NONFINITE");observe?.Invoke(vertex);}
        if(!VertexScreening.Indices(Indices,Vertices.Length))
        foreach(uint index in Indices)if(index>=Vertices.Length)throw new RenderContractException("MESH_INDEX");
        if(!RenderMath.Hash(AssetSha256)||string.IsNullOrWhiteSpace(SourceSymbol)||SourceSymbol.Length>4096)throw new RenderContractException("ASSET_PROVENANCE");
        return bounds;
    }
}
/// <summary>Forward raster composition. Additive sums linear HDR RGB after opaque draws, preserves destination alpha and opaque depth/identity, and cannot cast shadows.</summary>
public enum ForwardMaterialBlend { Opaque=0,Additive=1,Premultiplied=2,AlphaBlend=3,AlphaAdditive=4 }
/// <summary>Metallic-roughness subset. Texture RGB is sRGB; factor and scalar parameters are linear. Mask and blend use base color alpha combined with the image alpha.</summary>
public sealed record ForwardMaterial(string Id,Vector4 BaseColorLinear,float Metallic,float Roughness,byte[] BaseColorSrgbRgba,string AssetSha256,string SourceSymbol)
{
    // A new program value does not change any of the surface inputs. Keep
    // them together so a binding-only clone can share the immutable record.
    private sealed record Surface(string Id, Vector4 BaseColorLinear, float Metallic, float Roughness,
        byte[] BaseColorSrgbRgba, string AssetSha256, string SourceSymbol)
    {
        public int? ShadowPcfRadius { get; init; }
        public bool CullWithVertexDisplacement { get; init; }
        public bool VertexColors { get; init; }
        public bool UsePremultipliedAttributeOffsets { get; init; }
        public string? ImportSourceSha256 { get; init; }
        public string? ImportTextureSha256 { get; init; }
        public string? ImportAdapter { get; init; }
        public Texture2DAsset? BaseTexture { get; init; }
        public ForwardPbrMaps? PbrMaps { get; init; }
        public float? EnvironmentIntensity { get; init; }
        public ForwardEnvironment? MaterialEnvironment { get; init; }
        public bool ThreeAlphaTest { get; init; }
        public float? AlphaCutoff { get; init; }
        public ForwardRasterState RasterState { get; init; }
        public ForwardClippingPlanes? ClippingPlanes { get; init; }
        public bool ClipIntersection { get; init; }
        public bool ClipShadows { get; init; }
        public bool ClippedGeometry { get; init; }
    }

    private readonly Surface surface = new(Id, BaseColorLinear, Metallic, Roughness, BaseColorSrgbRgba, AssetSha256, SourceSymbol);
    internal bool SameExceptProgramBinding(ForwardMaterial other) =>
        surface == other.surface && Blend == other.Blend && AuthorOrderedPremultiplied == other.AuthorOrderedPremultiplied;

    public string Id { get => surface.Id; init => surface = surface with { Id = value }; }
    public Vector4 BaseColorLinear { get => surface.BaseColorLinear; init => surface = surface with { BaseColorLinear = value }; }
    public float Metallic { get => surface.Metallic; init => surface = surface with { Metallic = value }; }
    public float Roughness { get => surface.Roughness; init => surface = surface with { Roughness = value }; }
    public byte[] BaseColorSrgbRgba { get => surface.BaseColorSrgbRgba; init => surface = surface with { BaseColorSrgbRgba = value }; }
    public string AssetSha256 { get => surface.AssetSha256; init => surface = surface with { AssetSha256 = value }; }
    public string SourceSymbol { get => surface.SourceSymbol; init => surface = surface with { SourceSymbol = value }; }

    public const string ShadowPcfRadiusRangeCode = "MATERIAL_SHADOW_PCF";
    public const string ShadowPcfRadiusUnsupportedCode = "MATERIAL_SHADOW_PCF_UNSUPPORTED";

    /// <summary>Windows Forward directional cascade PCF radius (0–4 texels) while drawing this material.
    /// Zero uses one 2×2 lookup per cascade sample. Null uses the cascade radius unless the view supplies a radius.
    /// When the view also supplies a radius, the smaller value wins. Local point, spot and single-map filters are unaffected.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ShadowPcfRadius { get => surface.ShadowPcfRadius; init => surface = surface with { ShadowPcfRadius = value }; }

    /// <summary>Use this material's GLSL vertex displacement bound for Windows Forward view and shadow culling.
    /// Declare the maximum local-space distance with ShaderGlslCompiler.CompileVertex. A zero bound is valid.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool CullWithVertexDisplacement { get => surface.CullWithVertexDisplacement; init => surface = surface with { CullWithVertexDisplacement = value }; }

    /// <summary>Multiply the standard surface base color by the mesh's linear RGBA vertex colors.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool VertexColors { get => surface.VertexColors; init => surface = surface with { VertexColors = value }; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ForwardMaterialBlend Blend {get;init;}
    /// <summary>Explicit named, non-temporal premultiplied batches. Compatible AddInstances rows draw
    /// in declaration order with local-to-world transforms. False preserves the single-instance contract.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool AuthorOrderedPremultiplied {get;init;}
    internal bool UsePremultipliedAttributeOffsets { get => surface.UsePremultipliedAttributeOffsets; init => surface = surface with { UsePremultipliedAttributeOffsets = value }; }
    public string? ImportSourceSha256 { get => surface.ImportSourceSha256; init => surface = surface with { ImportSourceSha256 = value }; }
    public string? ImportTextureSha256 { get => surface.ImportTextureSha256; init => surface = surface with { ImportTextureSha256 = value }; }
    public string? ImportAdapter { get => surface.ImportAdapter; init => surface = surface with { ImportAdapter = value }; }
    public Texture2DAsset? BaseTexture { get => surface.BaseTexture; init => surface = surface with { BaseTexture = value }; }
    /// <summary>Optional maps for the standard Forward PBR surface.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ForwardPbrMaps? PbrMaps { get => surface.PbrMaps; init => surface = surface with { PbrMaps = value }; }
    internal long StandardTextureBytes => (BaseTexture?.LogicalBytes ?? 4) + (PbrMaps?.TextureBytes ?? 0);
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MaterialProgramBinding? ProgramBinding {get;init;}
    /// <summary>Multiplier for standard Forward scene environment lighting; null selects one.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public float? EnvironmentIntensity { get => surface.EnvironmentIntensity; init => surface = surface with { EnvironmentIntensity = value }; }
    // The Three scene factory owns these environments and reconstructs them with each cooked scene.
    [System.Text.Json.Serialization.JsonIgnore]
    internal ForwardEnvironment? MaterialEnvironment { get => surface.MaterialEnvironment; init => surface = surface with { MaterialEnvironment = value }; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool ThreeAlphaTest { get => surface.ThreeAlphaTest; init => surface = surface with { ThreeAlphaTest = value }; }

    /// <summary>Alpha cutout for a standard scene environment material.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public float? AlphaCutoff { get => surface.AlphaCutoff; init => surface = surface with { AlphaCutoff = value }; }

    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ForwardRasterState RasterState { get => surface.RasterState; init => surface = surface with { RasterState = value }; }

    /// <summary>World-space planes that cut this material's meshes (Three.js <c>material.clippingPlanes</c>). A point is kept
    /// where <c>Vector3.Dot(plane.Normal, p) + plane.D &gt;= 0</c>. At most <see cref="ForwardClippingPlanes.Maximum"/> planes.
    /// <see cref="RenderSceneBuilder"/> cuts the triangles on the CPU when it builds a frame, so the cut applies to every
    /// Forward pipeline and view. Meshes moved on the GPU (skinning, morph, GLSL vertex programs) are rejected.
    /// Three.js <c>renderer.localClippingEnabled</c> has no counterpart: the planes always apply.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<Plane>? ClippingPlanes { get => surface.ClippingPlanes; init => surface = surface with { ClippingPlanes = ForwardClippingPlanes.From(value, $"Material '{Id}'") }; }
    /// <summary>Remove only the points that are outside every plane (Three.js <c>material.clipIntersection</c>).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ClipIntersection { get => surface.ClipIntersection; init => surface = surface with { ClipIntersection = value }; }
    /// <summary>Also cut the shadow this material casts (Three.js <c>material.clipShadows</c>). The cut is made on the
    /// mesh, so a shadow-casting instance needs true here; false with castShadow is rejected with MATERIAL_CLIPPING_SHADOW.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ClipShadows { get => surface.ClipShadows; init => surface = surface with { ClipShadows = value }; }
    /// <summary>Set by RenderSceneBuilder on frame materials whose meshes it already cut.</summary>
    [System.Text.Json.Serialization.JsonIgnore] internal bool ClippedGeometry { get => surface.ClippedGeometry; init => surface = surface with { ClippedGeometry = value }; }

    /// <summary>Three.js <c>new ShadowMaterial({ color, opacity })</c>: a transparent surface that shows only the shadows it
    /// receives, for example an invisible floor under a model. The color is linear; alpha = opacity * (1 - shadow).
    /// Windows HDR Forward (in a game skeleton with author shaders, Stencil or MSAA); draw it with castShadow: false.</summary>
    public static ForwardMaterial Shadow(string id, Vector3 colorLinear, float opacity = 1)
        => new(id, new(colorLinear, opacity), 0, 1, [255, 255, 255, 255], new string('0', 64), "ForwardMaterial.Shadow")
        { Blend = ForwardMaterialBlend.AlphaBlend, PbrMaps = new() { ShadowOnly = true } };

    public void Validate()
    {
        if (ShadowPcfRadius is < 0 or > RenderDirectionalShadow.MaximumCascadePcfRadius)
            throw new RenderContractException(ShadowPcfRadiusRangeCode,
                $"Material '{Id}' sets ShadowPcfRadius {ShadowPcfRadius}; use 0 to {RenderDirectionalShadow.MaximumCascadePcfRadius} or null.");
        RasterState.Validate(Id);
        if (PbrMaps?.ShadowOnly == true && Blend != ForwardMaterialBlend.AlphaBlend)
            throw new RenderContractException("MATERIAL_SHADOW_ONLY_BLEND", $"Shadow-only material '{Id}' needs Blend = AlphaBlend; ForwardMaterial.Shadow sets it.");
        if (surface.ClippingPlanes is null && (ClipIntersection || ClipShadows))
            throw new RenderContractException("MATERIAL_CLIPPING_PLANES",
                $"Material '{Id}' sets ClipIntersection or ClipShadows without ClippingPlanes.");
        if (RasterState.AlphaToCoverage && Blend != ForwardMaterialBlend.Opaque)
            throw new RenderContractException("MATERIAL_ALPHA_TO_COVERAGE_BLEND",
                $"Material '{Id}' must use Opaque blend for alpha-to-coverage.");
        if (PbrMaps is { } maps)
        {
            if (ProgramBinding is not null || Blend is not (ForwardMaterialBlend.Opaque or ForwardMaterialBlend.AlphaBlend))
                throw new RenderContractException("MATERIAL_PBR_MAP_FORWARD", $"Material '{Id}' requires the standard opaque, mask or alpha-blended Forward surface.");
            maps.Validate();
        }
        if (EnvironmentIntensity is { } environmentIntensity) ForwardEnvironment.ValidateIntensity(environmentIntensity);
        MaterialEnvironment?.Validate();
        if (AlphaCutoff is { } cutoff && (!float.IsFinite(cutoff) || cutoff is < 0 or > 1
            || Blend != ForwardMaterialBlend.Opaque || ProgramBinding is not null))
            throw new RenderContractException("ENVIRONMENT_ALPHA_CUTOFF");
        if(!Enum.IsDefined(Blend))throw new RenderContractException("MATERIAL_BLEND_UNSUPPORTED");
        bool alpha=AlphaCutoff is not null||Blend is ForwardMaterialBlend.AlphaBlend or ForwardMaterialBlend.AlphaAdditive;

        if(AuthorOrderedPremultiplied&&(Blend!=ForwardMaterialBlend.Premultiplied||ProgramBinding is null))
            throw new RenderContractException("MATERIAL_PREMULTIPLIED_AUTHOR_ORDERED_NAMED_REQUIRED",
                "Set Blend to Premultiplied and bind the cooked named program with MaterialProgramBinding when using AuthorOrderedPremultiplied. " +
                MaterialShaderAuthoring.GlslTranslucentSupport);
        if(string.IsNullOrEmpty(Id)||!RenderMath.Finite(BaseColorLinear)||!float.IsFinite(Metallic)||!float.IsFinite(Roughness))throw new RenderContractException("MATERIAL_NONFINITE");
        if(BaseColorLinear.X is <0 or >1||BaseColorLinear.Y is <0 or >1||BaseColorLinear.Z is <0 or >1||(alpha?BaseColorLinear.W is <0 or >1:BaseColorLinear.W!=1)||Metallic is <0 or >1||Roughness is <.045f or >1||BaseColorSrgbRgba is not {Length:4}||!alpha&&BaseColorSrgbRgba[3]!=255)throw new RenderContractException("MATERIAL_UNSUPPORTED");
        if(!RenderMath.Hash(AssetSha256)||string.IsNullOrWhiteSpace(SourceSymbol)||SourceSymbol.Length>4096)throw new RenderContractException("ASSET_PROVENANCE");
        if(BaseTexture is not null&&(BaseTexture.ColorSpace!=TextureColorSpace.Srgb||!alpha&&!BaseTexture.Opaque))
            throw new RenderContractException("MATERIAL_TEXTURE_COLOR", $"Material '{Id}' requires an sRGB base image and explicit mask or blend for image alpha. " +
                MaterialProgramBinding.NamedDataTextureHint);
    }
}
public sealed partial record ForwardInstance(uint ObjectId,int MeshIndex,int MaterialIndex,Matrix4x4 World,bool CastShadow,string SourceEntityId)
{
    private Matrix4x4 world = World;
    public Matrix4x4 World { get => world; init => world = value; }
    internal void SetPresentationWorld(Matrix4x4 value) => world = value;

    /// <summary>Keep this instance in view and shadow submissions even when its bounds are outside the frustum.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool DisableFrustumCulling { get; init; }
    public bool ReceiveShadow { get; init; } = true;
    /// <summary>Ascending draw priority within a queue. Equal priorities keep the original ordering.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float RenderOrder { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool GpuGrassWind {get;init;}
    /// <summary>Runtime instance incarnation. Change when reusing an ObjectId; authoring builders supply an owner/generation identity.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? MotionIdentity {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RenderLodCrossfade? LodCrossfade {get;init;}
}
public sealed record ForwardCamera(Matrix4x4 ViewProjection,Vector3 Eye,Vector3 ViewDirection,bool Orthographic,
    Matrix4x4 LightViewProjection,Vector3 DirectionToLight,Vector3 LightColor,float LightIntensity,float Ambient,float Exposure)
{
    private Matrix4x4 viewProjection = ViewProjection;
    private Vector3 eye = Eye, viewDirection = ViewDirection;
    public Matrix4x4 ViewProjection { get => viewProjection; init => viewProjection = value; }
    public Vector3 Eye { get => eye; init => eye = value; }
    public Vector3 ViewDirection { get => viewDirection; init => viewDirection = value; }
    private ThreeCameraFrame? pose;
    internal void SetPresentationPose(Matrix4x4 matrix, Vector3 position, Vector3 direction, ThreeCameraFrame? frame)
        => (viewProjection, eye, viewDirection, pose) = (matrix, position, direction, frame);

    [System.Text.Json.Serialization.JsonIgnore] public Vector2 JitterPixels {get;init;}
    /// <summary>Optional per-frame Forward clear color in linear RGB. Omission preserves the standard clear.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Vector4? ClearColor { get; init; }
    /// <summary>RenderView2D.MaterialValues of the view this camera draws; zero for the main view.</summary>
    [System.Text.Json.Serialization.JsonIgnore] internal Vector4 ViewMaterialValues {get;init;}
    /// <summary>RenderView2D.ShadowPcfRadius of the view this camera draws; null for the main view.</summary>
    [System.Text.Json.Serialization.JsonIgnore] internal int? ViewShadowPcfRadius {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] internal ThreeCameraFrame? ThreeCamera { get => pose; init => pose = value; }
    [System.Text.Json.Serialization.JsonIgnore] internal Three.THREE.TextureType? ThreeDepthType { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal bool ThreeDisplay { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal bool ThreeRenderOrder { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal ThreeRasterSequence? ThreeSequence { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal Three.Addons.ThreeSampleFrame? ThreeSamples { get; set; }
    public static ForwardCamera Patch {get;}=new(Matrix4x4.Identity,new(0,0,4),Vector3.UnitZ,true,Matrix4x4.Identity,Vector3.UnitZ,Vector3.One,1,0,1);
    public static ForwardCamera Game {get;}
        =Create(new(8,7,10),new(0,1,0),new(5,9,4),Vector3.Zero);
    public static ForwardCamera Create(Vector3 eye,Vector3 target,Vector3 lightEye,Vector3 lightTarget)
    {
        var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/4,1,.1f,100);projection.M22=-projection.M22;
        var lightProjection=Matrix4x4.CreateOrthographic(12,12,.1f,30);lightProjection.M22=-lightProjection.M22;
        return new(Matrix4x4.CreateLookAt(eye,target,Vector3.UnitY)*projection,eye,Vector3.Normalize(eye-target),false,
            Matrix4x4.CreateLookAt(lightEye,lightTarget,Vector3.UnitY)*lightProjection,Vector3.Normalize(lightEye-lightTarget),Vector3.One,2,.08f,1);
    }
    public void Validate()
    {
        if (ClearColor is { } clear && (!RenderMath.Finite(clear) || clear.W is < 0 or > 1))
            throw new RenderContractException("CAMERA_CLEAR_COLOR");
        if(!float.IsFinite(JitterPixels.X)||!float.IsFinite(JitterPixels.Y)||MathF.Abs(JitterPixels.X)>1||MathF.Abs(JitterPixels.Y)>1)throw new RenderContractException("CAMERA_JITTER_INPUT");
        if(!RenderMath.Finite(ViewProjection)||!RenderMath.Finite(LightViewProjection)||!RenderMath.Finite(Eye)||!RenderMath.Finite(ViewDirection)||!RenderMath.Finite(DirectionToLight)||!RenderMath.Finite(LightColor)||!float.IsFinite(ViewDirection.LengthSquared())||!float.IsFinite(DirectionToLight.LengthSquared())||ViewDirection.LengthSquared()<1e-8||DirectionToLight.LengthSquared()<1e-8||LightColor.X is <0 or >10000||LightColor.Y is <0 or >10000||LightColor.Z is <0 or >10000||!float.IsFinite(LightIntensity)||LightIntensity is <0 or >10000||!float.IsFinite(Ambient)||Ambient is <0 or >10000||!float.IsFinite(Exposure)||Exposure is <=0 or >10000)throw new RenderContractException("CAMERA_LIGHT_INVALID");
    }
}

// PerspectiveOffset: the off-center terms (M31, M32) of a perspective projection (Three.js filmOffset / setViewOffset).
internal readonly record struct ThreeCameraFrame(Matrix4x4 View, Vector4 Projection, Vector2? OrthographicOffset = null, Vector2? PerspectiveOffset = null);
internal sealed record ThreeRasterSequence(uint[] Masks, IReadOnlyDictionary<uint, uint> Layers)
{
    internal ThreeAttachmentClear?[]? Clears { get; init; }
    internal bool Includes(uint mask, ForwardInstance instance)
        => (mask & (Layers.Count == 0 ? 1u : Layers[instance.ObjectId])) != 0;
}
public sealed record ForwardScene(ForwardMesh[] Meshes,ForwardMaterial[] Materials,ForwardInstance[] Instances,ForwardCamera Camera)
{
    internal bool HasRetainedInstances { get; init; }
    internal RetainedSceneVersion? RetainedVersion { get; init; }

    // Only attribute payloads may differ from the shared rows. Geometry, tint,
    // sort keys and attribute names/types remain identical for every consumer.
    internal IReadOnlyList<ForwardInstanceAttribute>? AttributesFor(ForwardInstance row) =>
        RetainedVersion?.AttributeRows?.GetValueOrDefault(row.ObjectId) ?? row.InstanceAttributes;

    internal ForwardInstance[] CopyRows()
    {
        var copy = (ForwardInstance[])Instances.Clone();
        if (RetainedVersion is { AttributeRows: { } changes } version)
            foreach (var (id, attributes) in changes)
            {
                int index = version.Layout.Objects[id];
                copy[index] = copy[index] with { OwnedInstanceAttributes = attributes };
            }
        return copy;
    }

    internal ForwardScene WithoutRetainedVersion() => this with
    {
        Instances = RetainedVersion?.AttributeRows is null ? Instances : CopyRows(),
        RetainedVersion = null
    };
    /// <summary>Additional Forward lights. Omission preserves camera and environment lighting.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ForwardSceneLighting? Lighting { get; init; }

    /// <summary>Optional additional scene views in current-frame draw order.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public RenderViews? Views { get; init; }

    /// <summary>Immutable Forward environment, supplied by the frame author.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ForwardEnvironment? Environment { get; init; }
    /// <summary>Immutable background cube, independent of the scene lighting.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ForwardEnvironmentBackground? EnvironmentBackground { get; init; }
    internal IEnumerable<TextureCubeAsset> EnvironmentCubes()
    {
        if (Environment is { } environment)
        {
            yield return environment.Lighting.DiffuseCube;
            yield return environment.Lighting.SpecularCube;
        }
        if (EnvironmentBackground is { } background) yield return background.Cube;
        foreach (var material in Materials)
            if (material.MaterialEnvironment is { ViewCaptureId: null } reference)
            {
                yield return reference.Lighting.DiffuseCube;
                yield return reference.Lighting.SpecularCube;
            }
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RenderBudgetPolicy? DeviceBudget {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? GpuGrassWindTick {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RenderGrassPopulation? GpuGrassPopulation {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool LodCrossfadeEnabled {get;init;}
    /// <summary>Explicit directional Cascade selection view for multi-view rendering. Null selects the raster Camera; map projections and outside-as-lit sampling remain declared separately.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ForwardCamera? DirectionalShadowSelectionCamera {get;init;}
    public void Validate()
        =>ValidateWithVertexReuse(null);
    internal void ValidateWithVertexReuse(Func<ForwardInstance,bool>? reuseVertices,Func<ForwardMesh,bool>? reuseMesh=null,
        Func<ForwardInstance,Matrix4x4,Matrix4x4,Matrix4x4,bool>? proveBounds=null)
    {
        using(RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.SceneAssetsValidation)){ValidateShape();RenderSceneBudget.Validate(this);
            // Without a caller's own proof, take the reach of each mesh from this very pass over its vertices.
            var bounds=reuseVertices is null&&reuseMesh is null&&proveBounds is null?new ConservativeMeshProof.Bounds?[Meshes.Length]:null;
            for(int i=0;i<Meshes.Length;i++)
            {
                if(reuseMesh?.Invoke(Meshes[i])==true)continue;
                var reach=Meshes[i].ValidateForBounds(DeviceBudget,null);
                if(bounds is not null)bounds[i]=reach;
            }
            if(bounds is not null)proveBounds=(instance,clip,lightClip,normal)=>instance.LodCrossfade is null
                &&bounds[instance.MeshIndex] is {} reach&&ConservativeMeshProof.Proves(reach,instance.World,Camera,clip,lightClip,normal);
            ValidateMaterials();}
        ValidateDynamicCore(true,reuseVertices,proveBounds);
    }
    internal void ValidateMaterials()
    {
        foreach (var material in Materials) material.Validate();
        if (Materials.FirstOrDefault(m => m.ClippingPlanes is not null) is { } clipped)
            throw new RenderContractException("MATERIAL_CLIPPING_BUILDER_REQUIRED",
                $"Material '{clipped.Id}' has ClippingPlanes in a directly constructed ForwardScene. RenderSceneBuilder applies clipping when it builds a frame: register the mesh, material and instance on a RenderSceneBuilder (SceneDraw.Mesh does this) and render its BuildFrame result.");
        if (DeviceBudget is null && Materials.Sum(m => m.StandardTextureBytes) > 64 * 1024 * 1024)
            throw new RenderContractException("TEXTURE_SCENE_BUDGET");
    }

    internal void ValidateViewReferences()
    {
        if (Views is null && Environment?.ViewCaptureId is { } captureId)
            throw new RenderContractException("RENDER_CUBE_ENVIRONMENT_SOURCE", captureId);
        Views?.ValidateScene(this);
    }

    internal void ValidateEnvironmentView()
    {
        if (Environment?.ViewCaptureId is { } captureId &&
            (Views?.CubeCapture is not { Prefilter: not null } cube || cube.Id != captureId))
            throw new RenderContractException("RENDER_CUBE_ENVIRONMENT_SOURCE", captureId);
    }
    private void ValidateShape()
    {
        if (Meshes is not { Length: >= 1 } || Materials is not { Length: >= 1 } || Instances is not { Length: >= 1 }
            || DeviceBudget is null && (Meshes.Length > 128 || Materials.Length > 128 || Instances.Length > 4096))
            throw SceneBoundsError(Meshes, Materials, Instances, DeviceBudget);
        if(Camera is null||Meshes.Any(m=>m is null)||Materials.Any(m=>m is null)||Instances.Any(i=>i is null))throw new RenderContractException("SCENE_NULL");
    }
    internal void ValidateDynamic()
    {
        // Static arrays here belong to ForwardPreviewAssets and were validated when its private copy was prepared.
        if (Instances is not { Length: >= 1 } || DeviceBudget is null && Instances.Length > 4096)
            throw InstanceBoundsError(Instances?.Length, DeviceBudget);
        if(DeviceBudget is not null)RenderSceneBudget.Validate(this);
        if(Camera is null||Instances.Any(i=>i is null))throw new RenderContractException("SCENE_NULL");
        ValidateDynamicCore(false);
    }
    internal static RenderContractException SceneBoundsError(ForwardMesh[]? meshes, ForwardMaterial[]? materials, ForwardInstance[]? instances, RenderBudgetPolicy? policy) =>
        new("SCENE_BOUNDS", $"Scene meshes={meshes?.Length.ToString() ?? "null"}, materials={materials?.Length.ToString() ?? "null"}, instances={instances?.Length.ToString() ?? "null"}. "
            + (policy is null
                ? "Allowed without a device budget: meshes 1..128, materials 1..128, instances 1..4096. Keep each count in range or use a scene RenderBudgetPolicy and compatible DeviceBudget pipeline. " + RenderBudgetPipelineDiagnostics.SkeletonDeclaration
                : "Supply at least one mesh, material and instance within the scene budget."));

    internal static RenderContractException InstanceBoundsError(int? count, RenderBudgetPolicy? policy) =>
        new("SCENE_BOUNDS", $"Scene instances={count?.ToString() ?? "null"}. "
            + (policy is null ? "Supply 1..4096 instances in this fixed-capacity scene." : "Supply at least one instance within the scene budget."));
    private void ValidateDynamicCore(bool validateAssetIds,Func<ForwardInstance,bool>? reuseVertices=null,
        Func<ForwardInstance,Matrix4x4,Matrix4x4,Matrix4x4,bool>? proveBounds=null)
    {
        using var diagnostic=RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.SceneInstancesValidation);
        Camera.Validate();DirectionalShadowSelectionCamera?.Validate();Lighting?.ValidateBudget(DeviceBudget);
        RenderLodCrossfade.Validate(this);
        RenderGrassWind.Validate(this);
        if(validateAssetIds&&(Meshes.Select(mesh=>mesh.Id).Distinct(StringComparer.Ordinal).Count()!=Meshes.Length||Materials.Select(material=>material.Id).Distinct(StringComparer.Ordinal).Count()!=Materials.Length))throw new RenderContractException("ASSET_DUPLICATE_ID");
        var ids=new HashSet<uint>();int premultipliedInstances=0;foreach(var instance in Instances)
        {
            instance.ValidateInstanceValues(DeviceBudget is not null);
            if (!float.IsFinite(instance.RenderOrder))
                throw new RenderContractException("INSTANCE_RENDER_ORDER", $"Instance '{instance.SourceEntityId}' requires a finite RenderOrder.");
            Matrix4x4 inverse=default;
            string? reason=instance.ObjectId==0?"zero objectId":!ids.Add(instance.ObjectId)?"duplicate objectId":
                instance.MeshIndex<0||instance.MeshIndex>=Meshes.Length?$"meshIndex={instance.MeshIndex}; allowed=0..{Meshes.Length-1}":
                instance.MaterialIndex<0||instance.MaterialIndex>=Materials.Length?$"materialIndex={instance.MaterialIndex}; allowed=0..{Materials.Length-1}":
                instance.RetainedGeometry is null ? RenderInstanceDiagnostics.TransformReason(instance.World,out inverse) : null;
            if(reason is null&&string.IsNullOrWhiteSpace(instance.SourceEntityId))reason="empty sourceEntityId";
            if(reason is not null)throw new RenderContractException("INSTANCE_INVALID",$"instance={instance.SourceEntityId}; objectId={instance.ObjectId}; reason={reason}; world={instance.World}");
            ValidateInstanceMaterial(instance, ref premultipliedInstances);
            ValidateInstanceVertices(instance, Meshes[instance.MeshIndex],
                instance.LodCrossfade is { } fade ? Meshes[fade.PreviousMeshIndex] : null,
                Camera, inverse, reuseVertices, proveBounds);
            if (instance.RetainedShadow is { } caster)
            {
                if ((uint)caster.MeshIndex >= Meshes.Length || (uint)caster.MaterialIndex >= Materials.Length)
                    throw new RenderContractException("RETAINED_SHADOW_REFERENCE", instance.SourceEntityId);
                if (caster.MeshIndex != instance.MeshIndex)
                    ValidateInstanceVertices(instance, Meshes[caster.MeshIndex], null, Camera, inverse);
            }
        }
        ValidateViewReferences();
    }

    internal static void ValidateInstanceVertices(ForwardInstance instance, ForwardMesh mesh, ForwardMesh? previousLod,
        ForwardCamera camera, Matrix4x4 inverse, Func<ForwardInstance, bool>? reuseVertices = null,
        Func<ForwardInstance, Matrix4x4, Matrix4x4, Matrix4x4, bool>? proveBounds = null)
    {
        var clip = instance.World * camera.ViewProjection;
        var lightClip = instance.World * camera.LightViewProjection;
        var normal = instance.RetainedGeometry?.Normal(instance.ObjectId) ?? Matrix4x4.Transpose(inverse);
        if (!RenderMath.Finite(clip) || !RenderMath.Finite(lightClip)) throw NonfiniteInstance(instance);
        if (reuseVertices?.Invoke(instance) == true || proveBounds?.Invoke(instance, clip, lightClip, normal) == true) return;
        ValidateVertices(mesh.Vertices, instance, camera, clip, lightClip, normal);
        if (previousLod is not null) ValidateVertices(previousLod.Vertices, instance, camera, clip, lightClip, normal);
    }

    private static void ValidateVertices(ForwardVertex[] vertices, ForwardInstance instance, ForwardCamera camera,
        Matrix4x4 clip, Matrix4x4 lightClip, Matrix4x4 normal)
    {
        if (VertexScreening.Derived(vertices, instance.World, clip, lightClip, normal, camera.Eye, camera.Orthographic, MinimumWorldNormalSquared)) return;
        foreach (var vertex in vertices)
        {
            var position = new Vector4(vertex.Position, 1);
            var world = Vector4.Transform(position, instance.World);
            var n = Vector3.TransformNormal(vertex.Normal, normal);
            var eyeDirection = camera.Eye - new Vector3(world.X, world.Y, world.Z);
            if (!RenderMath.Finite(world) || !RenderMath.Finite(Vector4.Transform(position, clip)) ||
                !RenderMath.Finite(Vector4.Transform(position, lightClip)) || !RenderMath.Finite(n) ||
                !float.IsFinite(n.LengthSquared()) || n.LengthSquared() < MinimumWorldNormalSquared ||
                !camera.Orthographic && (!RenderMath.Finite(eyeDirection) || !float.IsFinite(eyeDirection.LengthSquared())))
                throw NonfiniteInstance(instance);
        }
    }

    // The world normal is normalized after the inverse-transpose transform, so a uniform
    // scale s only shortens it by 1/s. Reject only lengths whose squared value leaves
    // the normal float range, where normalization is no longer finite.
    internal const float MinimumWorldNormalSquared = 1e-30f;

    private static RenderContractException NonfiniteInstance(ForwardInstance instance)
        => new("INSTANCE_NONFINITE",
            $"instance={instance.SourceEntityId}; objectId={instance.ObjectId}; reason=non-finite derived clip/vertex/normal; world={instance.World}");

    internal void ValidateInstanceMaterials()
    {
        if (LodCrossfadeEnabled) RenderLodCrossfade.Validate(this);
        if (GpuGrassWindTick is not null) RenderGrassWind.Validate(this);
        int premultipliedInstances = 0;
        if (RetainedVersion is { } version && ReferenceEquals(Instances, version.LayoutRows))
        {
            // Only non-opaque blends have per-row rules. Always check the current values,
            // including shadow flags, affine transforms and the ordered blend count.
            foreach (int index in version.Layout.BlendedRows(Instances, Materials))
                ValidateInstanceMaterial(Instances[index], ref premultipliedInstances);
            return;
        }
        foreach (var instance in Instances) ValidateInstanceMaterial(instance, ref premultipliedInstances);
    }

    internal void ValidateInstanceMaterial(ForwardInstance instance, ref int premultipliedInstances)
    {
        var material = Materials[instance.MaterialIndex];
        var blend = material.Blend;
        if(instance.CastShadow&&blend==ForwardMaterialBlend.Additive)throw new RenderContractException("MATERIAL_ADDITIVE_CAST_SHADOW_UNSUPPORTED");
        if(blend is ForwardMaterialBlend.AlphaBlend or ForwardMaterialBlend.AlphaAdditive)
        {
            if(instance.CastShadow)throw new RenderContractException("MATERIAL_ALPHA_CAST_SHADOW_UNSUPPORTED");
            if(instance.World.M14!=0||instance.World.M24!=0||instance.World.M34!=0||instance.World.M44!=1)throw new RenderContractException("MATERIAL_ALPHA_AFFINE_WORLD_REQUIRED");
        }
        if(instance.CastShadow&&blend==ForwardMaterialBlend.Premultiplied&&!material.ThreeAlphaTest)throw new RenderContractException("MATERIAL_PREMULTIPLIED_CAST_SHADOW_UNSUPPORTED",
            $"Instance '{instance.SourceEntityId}' has a premultiplied material. Set castShadow: false for this draw. For a silhouette, use a separate opaque or alpha-cutout caster. " +
            MaterialShaderAuthoring.GlslTranslucentSupport);
        if (blend == ForwardMaterialBlend.Premultiplied &&
            (instance.World.M14 != 0 || instance.World.M24 != 0 || instance.World.M34 != 0 || instance.World.M44 != 1))
            throw new RenderContractException("MATERIAL_PREMULTIPLIED_AFFINE_WORLD_REQUIRED",
                $"Instance '{instance.SourceEntityId}' needs an affine local-to-world matrix. Use scale, rotation and translation; put projection on the camera. " +
                MaterialShaderAuthoring.GlslTranslucentSupport);
        // The second such row is the first violation. The material table stays
        // fixed for this traversal, so later rows only need their own checks.
        if(blend==ForwardMaterialBlend.Premultiplied&&++premultipliedInstances==2
            &&Materials.Any(m=>m.Blend==ForwardMaterialBlend.Premultiplied&&!m.AuthorOrderedPremultiplied))
            throw new RenderContractException("MATERIAL_PREMULTIPLIED_SINGLE_INSTANCE_REQUIRED","Use AuthorOrderedPremultiplied to draw multiple premultiplied instances in author order. "+MaterialShaderAuthoring.GlslTranslucentSupport);
    }
}

// One bounded link: a missed frame can fall back to the ordinary comparisons without retaining its scene.
internal sealed record RetainedSceneVersion(object Identity, object? Previous, RetainedSceneLayout Layout,
    ForwardInstance[] LayoutRows, int[] MeshChanges, int[] RowStorage,
    Dictionary<uint, IReadOnlyList<ForwardInstanceAttribute>>? AttributeRows = null)
{
    private object? prior = Previous;
    public object? Previous { get => prior; init => prior = value; }
    private int rowCount = RowStorage.Length;
    internal ReadOnlySpan<int> RowChanges => RowStorage.AsSpan(0, rowCount);
    internal void SetPresentationDelta(object previous, ReadOnlySpan<int> indices)
    {
        prior = previous;
        indices.CopyTo(RowStorage);
        rowCount = indices.Length;
    }
    internal bool TransformsOnly { get; init; }
}

internal sealed class RetainedSceneLayout(ForwardInstance[] rows)
{
    private sealed record BlendSelection(bool[] Blended, int[] Indices);
    private BlendSelection? blendSelection;
    private Dictionary<string, int>? materialSlots;

    internal static Dictionary<string, int> IndexMaterials(ForwardMaterial[] materials)
    {
        var slots = new Dictionary<string, int>(materials.Length, StringComparer.Ordinal);
        for (int i = 0; i < materials.Length; i++) slots.Add(materials[i].Id, i);
        return slots;
    }

    internal Dictionary<string, int> MaterialSlots(ForwardMaterial[] materials)
    {
        var slots = Volatile.Read(ref materialSlots);
        if (slots?.Count == materials.Length)
        {
            int i = 0;
            while (i < materials.Length && slots.TryGetValue(materials[i].Id, out int slot) && slot == i) i++;
            if (i == materials.Length) return slots;
        }
        slots = IndexMaterials(materials);
        Volatile.Write(ref materialSlots, slots);
        return slots;
    }

    // Retained patches preserve row order and material indices. Keep just one selection
    // per layout, in original diagnostic order, even when several snapshots share it.
    internal ReadOnlySpan<int> BlendedRows(ForwardInstance[] instances, ForwardMaterial[] materials)
    {
        var previous = Volatile.Read(ref blendSelection);
        if (previous is not null && previous.Blended.Length == materials.Length)
        {
            int i = 0;
            while (i < materials.Length && previous.Blended[i] == (materials[i].Blend != ForwardMaterialBlend.Opaque)) i++;
            if (i == materials.Length) return previous.Indices;
        }
        var blended = Array.ConvertAll(materials, static m => m.Blend != ForwardMaterialBlend.Opaque);
        var indices = new List<int>();
        for (int i = 0; i < instances.Length; i++)
            if (blended[instances[i].MaterialIndex]) indices.Add(i);
        var selection = new BlendSelection(blended, indices.ToArray());
        Volatile.Write(ref blendSelection, selection);
        return selection.Indices;
    }

    internal readonly Dictionary<uint, int> Objects = rows.Select((row, index) => (row.ObjectId, index))
        .ToDictionary(p => p.ObjectId, p => p.index);
    internal readonly ILookup<int, int> MeshUsers = rows.Select((row, index) => (row.MeshIndex, index))
        .ToLookup(p => p.MeshIndex, p => p.index);
    internal readonly int[] ProgramUsers = rows.Select((row, index) => (row, index))
        .DistinctBy(p => (p.row.MeshIndex, p.row.MaterialIndex, p.row.GpuGrassWind, p.row.CastShadow, p.row.RetainedShadow))
        .Select(p => p.index).ToArray();
    internal readonly int[] MeshMaterialUsers = rows.Select((row, index) => (row, index))
        .DistinctBy(p => (p.row.MeshIndex, p.row.MaterialIndex))
        .Select(p => p.index).ToArray();
}
public sealed record UiQuad(float X,float Y,float Width,float Height,Vector4 ColorLinear);
public sealed record ForwardBinding(string RunId,string BuildHash,string CanonicalState,string StateSha256,string AssetHash,int Tick,uint SimEpoch,uint RenderEpoch)
{
    private int tick = Tick;
    public int Tick { get => tick; init => tick = value; }
    internal void SetPresentationTick(int value)
    {
        if (value < 0) throw new RenderContractException("FRAME_BINDING");
        tick = value;
    }
}
public sealed record ForwardFrameInput(ForwardBinding Binding,ForwardScene Scene,string Profile,bool ShadowEnabled,bool Instanced,UiQuad[] Ui)
{
    /// <summary>Group depth-pass draws by program and mesh. An unset override uses the authored cutout Cook policy.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? GroupShadowDraws { get; init; }
    /// <summary>Compact compatible instances into one draw per group and map in Windows Vulkan Forward. Null follows the Coverage default.</summary>
    public bool? MergeShadowInstances { get; init; }
    /// <summary>Allow an optional device-local copy for eligible Windows Vulkan Forward shadow draws whose static mesh buffers remain host-side.</summary>
    public bool PreferDeviceLocalShadowGeometry { get; init; }
    /// <summary>Limit the PCF radius for cascaded scene shadows in Windows Vulkan Forward color views.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int? ColorShadowPcfRadiusLimit
    {
        get => _colorShadowPcfRadiusLimit;
        init
        {
            if (value is < 0 or > RenderDirectionalShadow.MaximumCascadePcfRadius)
                throw new RenderContractException("RENDER_COLOR_SHADOW_PCF_LIMIT",
                    $"Color shadow PCF radius limit {value} must be 0 to {RenderDirectionalShadow.MaximumCascadePcfRadius} or null.");
            _colorShadowPcfRadiusLimit = value;
        }
    }
    private readonly int? _colorShadowPcfRadiusLimit;
    /// <summary>Use a depth prepass on eligible Windows Vulkan Forward main-view geometry.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool DepthPrepass { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ThreeDepthPrepass { get; init; }
    /// <summary>Optional image/text overlay after color processing. Independent of the legacy opaque rectangle list.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public UiLayer? Overlay {get;init;}
    /// <summary>Complete numeric values for declared Color/Compute passes, applied after frame validation. No IR or resource changes.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyDictionary<string,IReadOnlyDictionary<string,float[]>>? ColorUniforms {get;init;}
    /// <summary>A cut/discontinuity resets derived Color History and previous poses together after input validation.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? TemporalResetReason {get;init;}
}
/// <summary>Dynamic preview input. Static mesh/material arrays are supplied only by the renderer's private prepared assets.</summary>
public sealed record ForwardPreviewFrameInput(ForwardBinding Binding,ForwardCamera Camera,ForwardInstance[] Instances,string Profile,bool ShadowEnabled,bool Instanced,UiQuad[] Ui)
{
    [System.Text.Json.Serialization.JsonIgnore] public UiLayer? Overlay {get;init;}
    [System.Text.Json.Serialization.JsonIgnore]public string? TemporalResetReason {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ForwardCamera? DirectionalShadowSelectionCamera {get;init;}
}
public sealed record ForwardPassTiming(string PassId,double CpuRecordMilliseconds,double? GpuMilliseconds,string? GpuUnavailableReason);
public sealed record ForwardObjectProvenance(uint ObjectId,string SourceEntityId,string MeshId,string MaterialId,string MeshAssetSha256,string MaterialAssetSha256,string SourceSymbol);
public sealed record ForwardNativeResources(long Created,long Destroyed,long Live,long AllocationBytes,long PeakAllocationBytes,long SubmittedSerial,long CompletedSerial,bool Poisoned,string? PoisonReason);
public sealed record ForwardBarrierExecution(GraphBarrier Plan,ulong ImageHandle,ulong BufferHandle,uint SourceStage,uint DestinationStage,uint SourceAccess,uint DestinationAccess,string Execution);
public sealed record ForwardSubmission(long Serial,ulong FenceHandle,int WaitResult,bool Completed);
public sealed record ForwardGpuTimestamp(string PassId,ulong QueryPoolHandle,uint StartQuery,uint EndQuery,ulong? StartTicks,ulong? EndTicks,float PeriodNanoseconds,uint ValidBits,int? QueryResult);
public sealed record ForwardAssetNativeBinding(string AssetId,string Kind,string ContentSha256,ulong PrimaryHandle,ulong SecondaryHandle,ulong DescriptorPoolHandle,ulong DescriptorSetHandle,ulong LogicalBytes);
public sealed record ForwardReadbackCopy(string ResourceId,ulong BufferOffset,ulong Bytes);
/// <summary>The most recent completed attachment copies and the actual host mapping range; no submission history is retained here.</summary>
public sealed record ForwardReadbackObservation(ForwardReadbackCopy[] Copies,ulong HostMappedBytes,long SubmittedSerial,long CompletedSerial);
/// <summary>Color-only preview capture. Depth, object IDs and shadow depth remain GPU attachments and are not diagnostic readback planes.</summary>
public sealed record ForwardColorCapture(int Width,int Height,byte[] ColorRgba,ForwardBinding Binding,string Profile,
    CompiledRenderGraph Graph,ForwardPassTiming[] PassTimings,int VisibleCount,int CulledCount,int DrawCalls,int InstanceDrawCalls,
    ForwardNativeResources Resources,ForwardReadbackObservation Readback,string Origin,string Scope)
{
    public ForwardBarrierExecution[] ExecutedBarriers{get;init;}=[];
    public ForwardGpuTimestamp[] GpuTimestamps{get;init;}=[];
}
public sealed record ForwardFrameCapture(int Width,int Height,byte[] ColorRgba,float[] Depth,uint[] ObjectIds,float[] ShadowDepth,string DepthFormat,
    ForwardBinding Binding,string Profile,CompiledRenderGraph Graph,ForwardPassTiming[] PassTimings,ForwardObjectProvenance[] Objects,int VisibleCount,int CulledCount,int DrawCalls,int InstanceDrawCalls,ForwardNativeResources Resources,
    string Origin,string Scope)
{
    public ForwardBarrierExecution[] ExecutedBarriers{get;init;}=[];
    public ForwardSubmission[] Submissions{get;init;}=[];
    public ForwardAssetNativeBinding[] NativeBindings{get;init;}=[];
    public ForwardGpuTimestamp[] GpuTimestamps{get;init;}=[];
}
public sealed class RenderContractException : Exception
{
    public string Code { get; }
    public string? Hint { get; init; }
    public ShaderSourceSpan? ShaderSource { get; }
    public int? ShaderNodeId { get; }
    public RenderContractException(string code) : this(code, null) { }
    public RenderContractException(string code, string? detail) : base(detail is null ? code : code + ": " + detail) { Code = code; }
    internal RenderContractException(string code,string detail,ShaderSourceSpan source,int? nodeId) : this(code,detail)
    {ShaderSource=source;ShaderNodeId=nodeId;}
}
public static class RenderMath
{
    public static bool Hash(string value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    public static bool Finite(Vector3 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&float.IsFinite(v.Z);
    public static bool Finite(Vector4 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&float.IsFinite(v.Z)&&float.IsFinite(v.W);
    public static bool Finite(Matrix4x4 m)=>Finite(new Vector4(m.M11,m.M12,m.M13,m.M14))&&Finite(new Vector4(m.M21,m.M22,m.M23,m.M24))&&Finite(new Vector4(m.M31,m.M32,m.M33,m.M34))&&Finite(new Vector4(m.M41,m.M42,m.M43,m.M44));
    public static float DecodeSrgb(float s)=>s<=.04045f?s/12.92f:MathF.Pow((s+.055f)/1.055f,2.4f);
    public static float EncodeSrgb(float l)=>l<=.0031308f?l*12.92f:1.055f*MathF.Pow(l,1/2.4f)-.055f;
}
