using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Rendering;

/// <summary>A directional light for the current Forward profile. Ambient and exposure remain camera parameters.</summary>
public sealed record RenderDirectionalLight(Matrix4x4 ViewProjection, Vector3 DirectionToLight, Vector3 Color, float Intensity)
{
    public static RenderDirectionalLight FromCamera(ForwardCamera camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        return new(camera.LightViewProjection, camera.DirectionToLight, camera.LightColor, camera.LightIntensity);
    }

    public void Validate() => (ForwardCamera.Patch with
    {
        LightViewProjection = ViewProjection,
        DirectionToLight = DirectionToLight,
        LightColor = Color,
        LightIntensity = Intensity
    }).Validate();
}

/// <summary>
/// Build a single-view scene by stable IDs instead of mesh/material array indices. This is a CPU authoring
/// adapter to the current opaque Forward profile, whose capability is one directional light, one sRGB
/// base-color map per material, and rectangular opaque UI. Other renderer profiles can extend those
/// capabilities; this adapter does not imply that all light or material models are supported today.
/// </summary>
public sealed partial class RenderSceneBuilder
{
    private SortedDictionary<string, ForwardMesh> meshes = new(StringComparer.Ordinal);
    private SortedDictionary<string, MaterialEntry> materials = new(StringComparer.Ordinal);
    private Dictionary<string, Texture2DAsset> textures = new(StringComparer.Ordinal);
    private Dictionary<string, ForwardCamera> cameras = new(StringComparer.Ordinal);
    private Dictionary<string, RenderDirectionalLight> lights = new(StringComparer.Ordinal);
    private SortedDictionary<string, InstanceEntry> instances = new(StringComparer.Ordinal);
    private HashSet<uint> objectIds = [];
    private List<UiQuad> ui = [];

    private sealed record MaterialEntry(ForwardMaterial Material, string? TextureId, bool GeneratedIdentity);
    private sealed record InstanceEntry(string MeshId, string MaterialId, Matrix4x4 World, uint ObjectId, bool CastShadow);

    /// <summary>Registration takes a copy of vertex/index arrays; later caller mutation cannot change this builder.</summary>
    public RenderSceneBuilder AddMesh(ForwardMesh mesh)
    {
        BeginEdit(RenderSceneElementKind.Geometry, mesh?.Id);
        ArgumentNullException.ThrowIfNull(mesh);
        Id(mesh.Id); mesh.Validate(); Capacity(meshes.Count, 128);
        Add(meshes, mesh.Id, CopyMesh(mesh));
        Register(RenderSceneElementKind.Geometry, mesh.Id); Changed(RenderSceneChangeImpact.Resources | RenderSceneChangeImpact.Topology);
        return this;
    }

    /// <summary>Texture2DAsset already owns its pixels. The current profile accepts opaque sRGB RGBA8 base maps.</summary>
    public RenderSceneBuilder AddTexture(string id, Texture2DAsset texture)
    {
        BeginEdit(RenderSceneElementKind.Texture, id);
        Id(id); ArgumentNullException.ThrowIfNull(texture); Capacity(textures.Count, 128);
        if (texture.ColorSpace != TextureColorSpace.Srgb || !texture.Opaque)
            throw new RenderContractException("SCENE_BUILDER_TEXTURE_UNSUPPORTED");
        Add(textures, id, texture);
        Register(RenderSceneElementKind.Texture, id); Changed(RenderSceneChangeImpact.Resources | RenderSceneChangeImpact.Topology);
        return this;
    }

    /// <summary>Bind a registered base-color texture by ID, or preserve the existing material's owned base texture.</summary>
    public RenderSceneBuilder AddMaterial(ForwardMaterial material, string? textureId = null)
        => AddMaterialCore(material, textureId, false);

    /// <summary>Create an opaque PBR material with an owned white texel and a content-derived asset identity.</summary>
    public RenderSceneBuilder AddOpaqueMaterial(string id, Vector4 colorLinear, float metallic = 0, float roughness = .5f,
        string? textureId = null, string sourceSymbol = "RenderSceneBuilder.AddOpaqueMaterial")
    {
        Id(id);
        var material = new ForwardMaterial(id, colorLinear, metallic, roughness, [255, 255, 255, 255],
            new string('0', 64), sourceSymbol);
        return AddMaterialCore(material, textureId, true);
    }

    /// <summary>Bind a named Material Program and its owned per-material inputs. The renderer resolves the program registry.</summary>
    public RenderSceneBuilder BindMaterialProgram(string materialId,MaterialProgramBinding binding)
    {
        BeginEdit(RenderSceneElementKind.Material, materialId);
        ArgumentNullException.ThrowIfNull(binding);Id(materialId);
        if(!materials.TryGetValue(materialId,out var entry))throw new RenderContractException("SCENE_BUILDER_MATERIAL_MISSING");
        materials[materialId]=entry with{Material=entry.Material with{ProgramBinding=binding}};
        Changed(RenderSceneChangeImpact.Resources); return this;
    }

    private RenderSceneBuilder AddMaterialCore(ForwardMaterial material, string? textureId, bool generatedIdentity)
    {
        BeginEdit(RenderSceneElementKind.Material, material?.Id);
        ArgumentNullException.ThrowIfNull(material);
        Id(material.Id); if (textureId is not null) Id(textureId);
        if (textureId is not null && material.BaseTexture is not null)
            throw new RenderContractException("SCENE_BUILDER_TEXTURE_AMBIGUOUS");
        material.Validate(); Capacity(materials.Count, 128);
        Add(materials, material.Id, new(CopyMaterial(material), textureId, generatedIdentity));
        Register(RenderSceneElementKind.Material, material.Id); Changed(RenderSceneChangeImpact.Resources | RenderSceneChangeImpact.Topology);
        return this;
    }

    /// <summary>Register selectable cameras. BuildFrame chooses one; registering cameras does not create multiple views.</summary>
    public RenderSceneBuilder AddCamera(string id, ForwardCamera camera)
    {
        BeginEdit(RenderSceneElementKind.Camera, id);
        Id(id); ArgumentNullException.ThrowIfNull(camera); camera.Validate(); Capacity(cameras.Count, 128);
        Add(cameras, id, camera);
        Register(RenderSceneElementKind.Camera, id); Changed(RenderSceneChangeImpact.Topology);
        return this;
    }

    /// <summary>The current Forward profile supports one registered directional light. Additional lights are rejected.</summary>
    public RenderSceneBuilder AddDirectionalLight(string id, RenderDirectionalLight light)
    {
        BeginEdit(RenderSceneElementKind.DirectionalLight, id);
        Id(id); ArgumentNullException.ThrowIfNull(light); light.Validate();
        if (lights.ContainsKey(id)) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
        if (lights.Count != 0) throw new RenderContractException("SCENE_BUILDER_LIGHT_CAPABILITY");
        lights.Add(id, light);
        Register(RenderSceneElementKind.DirectionalLight, id); Changed(RenderSceneChangeImpact.Topology);
        return this;
    }

    /// <summary>References resolve at BuildFrame, so declarations can precede their mesh/material registrations.</summary>
    public RenderSceneBuilder AddInstance(string id, string meshId, string materialId, Matrix4x4 world, uint objectId,
        bool castShadow = true)
    {
        BeginEdit(RenderSceneElementKind.Instance, id);
        Id(id); Id(meshId); Id(materialId); Transform(world); Capacity(instances.Count, 4096);
        if (instances.ContainsKey(id)) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
        if (objectId == 0 || !objectIds.Add(objectId)) throw new RenderContractException("SCENE_BUILDER_OBJECT_ID");
        instances.Add(id, new(meshId, materialId, world, objectId, castShadow));
        Register(RenderSceneElementKind.Instance, id); Changed(RenderSceneChangeImpact.Topology);
        return this;
    }

    /// <summary>Change presentation transforms without changing previously built frames or authoritative simulation state.</summary>
    public RenderSceneBuilder SetTransform(string id, Matrix4x4 world)
    {
        BeginEdit(RenderSceneElementKind.Instance, id);
        Id(id); Transform(world);
        var instance = Find(instances, id);
        instances[id] = instance with { World = world };
        Changed(RenderSceneChangeImpact.Values);
        return this;
    }

    public RenderSceneBuilder SetCamera(string id, ForwardCamera camera)
    {
        BeginEdit(RenderSceneElementKind.Camera, id);
        Id(id); ArgumentNullException.ThrowIfNull(camera); camera.Validate();
        _ = Find(cameras, id); cameras[id] = camera;
        Changed(RenderSceneChangeImpact.Values);
        return this;
    }

    public RenderSceneBuilder AddUi(UiQuad quad)
    {
        BeginEdit(null, "ui");
        ArgumentNullException.ThrowIfNull(quad); Capacity(ui.Count, 512);
        if (!float.IsFinite(quad.X) || !float.IsFinite(quad.Y) || !float.IsFinite(quad.Width) || !float.IsFinite(quad.Height) ||
            quad.X < 0 || quad.Y < 0 || quad.Width <= 0 || quad.Height <= 0 || quad.X + quad.Width > 1 || quad.Y + quad.Height > 1 ||
            !RenderMath.Finite(quad.ColorLinear) || quad.ColorLinear.X is < 0 or > 1 || quad.ColorLinear.Y is < 0 or > 1 ||
            quad.ColorLinear.Z is < 0 or > 1 || quad.ColorLinear.W != 1)
            throw new RenderContractException("UI_QUAD_INVALID");
        ui.Add(quad);
        Changed(RenderSceneChangeImpact.Topology);
        return this;
    }

    /// <summary>
    /// Freeze an owned, validated frame. Asset indices are ordered by ordinal IDs, independent of registration
    /// order. A null lightId preserves the camera's existing light fields. Caller-supplied simulation/build
    /// identity is validated unchanged; it is not inferred from presentation data.
    /// </summary>
    public RenderSceneFrame BuildFrame(ForwardBinding binding, string cameraId, string? lightId = null,
        string profile = "Desktop", bool shadowEnabled = true, bool instanced = true)
    {
        ArgumentNullException.ThrowIfNull(binding); Id(cameraId);
        var camera = Find(cameras, cameraId);
        if (lightId is not null)
        {
            Id(lightId); var light = Find(lights, lightId);
            camera = camera with { LightViewProjection = light.ViewProjection, DirectionToLight = light.DirectionToLight,
                LightColor = light.Color, LightIntensity = light.Intensity };
        }
        var meshArray = meshes.Values.Select(CopyMesh).ToArray();
        var materialArray = materials.Values.Select(entry =>
        {
            var material = CopyMaterial(entry.Material);
            if (entry.TextureId is not null) material = material with
            {
                BaseTexture = Find(textures, entry.TextureId), BaseColorSrgbRgba = [255, 255, 255, 255],
                ImportTextureSha256 = Find(textures, entry.TextureId).ContentSha256
            };
            if (entry.GeneratedIdentity) material = material with { AssetSha256 = MaterialHash(material) };
            return material;
        }).ToArray();
        var meshIndices = meshArray.Select((mesh, index) => (mesh.Id, index)).ToDictionary(item => item.Id, item => item.index, StringComparer.Ordinal);
        var materialIndices = materialArray.Select((material, index) => (material.Id, index)).ToDictionary(item => item.Id, item => item.index, StringComparer.Ordinal);
        var instanceArray = instances.Select(pair => new ForwardInstance(pair.Value.ObjectId,
            Find(meshIndices, pair.Value.MeshId), Find(materialIndices, pair.Value.MaterialId), pair.Value.World,
            pair.Value.CastShadow, pair.Key){MotionIdentity=owner.MotionId+":"+Generation(RenderSceneElementKind.Instance,pair.Key).ToString(System.Globalization.CultureInfo.InvariantCulture)}).ToArray();
        var input = new ForwardFrameInput(binding, new(meshArray, materialArray, instanceArray, camera), profile,
            shadowEnabled, instanced, ui.ToArray());
        ForwardFrameValidation.Validate(input);
        return new(input, cameraId, lightId, Revision, LastChange?.Impact ?? RenderSceneChangeImpact.None);
    }

    private static void Id(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 4096) throw new RenderContractException("SCENE_BUILDER_ID");
    }
    private static void Capacity(int count, int maximum)
    {
        if (count >= maximum) throw new RenderContractException("SCENE_BUILDER_CAPACITY");
    }
    private static void Transform(Matrix4x4 world)
    {
        if (!RenderMath.Finite(world) || !Matrix4x4.Invert(world, out var inverse) || !RenderMath.Finite(inverse))
            throw new RenderContractException("INSTANCE_INVALID");
    }
    private static void Add<T>(IDictionary<string, T> items, string id, T value)
    {
        if (items.ContainsKey(id)) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
        items.Add(id, value);
    }
    private static T Find<T>(IDictionary<string, T> items, string id)
        => items.TryGetValue(id, out var value) ? value : throw new RenderContractException("SCENE_BUILDER_REFERENCE");

    internal static ForwardMesh CopyMesh(ForwardMesh mesh) => mesh with { Vertices = mesh.Vertices.ToArray(), Indices = mesh.Indices.ToArray() };
    internal static ForwardMaterial CopyMaterial(ForwardMaterial material) => material with { BaseColorSrgbRgba = material.BaseColorSrgbRgba.ToArray() };
    private static string MaterialHash(ForwardMaterial material)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write("render-scene-opaque-material-v1"); writer.Write(material.Id);
            writer.Write(material.BaseColorLinear.X); writer.Write(material.BaseColorLinear.Y);
            writer.Write(material.BaseColorLinear.Z); writer.Write(material.BaseColorLinear.W);
            writer.Write(material.Metallic); writer.Write(material.Roughness); writer.Write(material.BaseColorSrgbRgba);
            writer.Write(material.BaseTexture?.ContentSha256 ?? "");
            if(material.ProgramBinding is {} binding)writer.Write(binding.StaticContentSha256);
        }
        return Convert.ToHexStringLower(SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length))));
    }
}

/// <summary>
/// Immutable owned CPU frame. Exports are fresh copies for the existing Renderer API, which uses mutable
/// arrays. Texture2DAsset safely remains shared because it exposes only copied mip pixels. This is an
/// authoring snapshot, not a GPU resource owner, Simulation checkpoint, or per-Tick allocation optimization.
/// </summary>
public sealed class RenderSceneFrame
{
    private readonly ForwardFrameInput input;
    public string CameraId { get; }
    public string? LightId { get; }
    public ForwardBinding Binding => input.Binding;
    public string Profile => input.Profile;
    public int MeshCount => input.Scene.Meshes.Length;
    public int MaterialCount => input.Scene.Materials.Length;
    public int InstanceCount => input.Scene.Instances.Length;
    public long AuthoringRevision { get; }
    public RenderSceneChangeImpact ChangeImpact { get; }

    internal RenderSceneFrame(ForwardFrameInput ownedInput, string cameraId, string? lightId, long authoringRevision,
        RenderSceneChangeImpact changeImpact)
    { input = ownedInput; CameraId = cameraId; LightId = lightId; AuthoringRevision = authoringRevision; ChangeImpact = changeImpact; }

    public ForwardFrameInput ToForwardFrameInput() => input with
    {
        Scene = input.Scene with
        {
            Meshes = input.Scene.Meshes.Select(RenderSceneBuilder.CopyMesh).ToArray(),
            Materials = input.Scene.Materials.Select(RenderSceneBuilder.CopyMaterial).ToArray(),
            Instances = input.Scene.Instances.ToArray()
        },
        Ui = input.Ui.ToArray()
    };
    public RenderSceneFrame WithTemporalReset(string reason)
    {var next=input with{TemporalResetReason=reason};ForwardFrameValidation.Validate(next);return new(next,CameraId,LightId,AuthoringRevision,ChangeImpact);}
    /// <summary>Keep a declared Cascade selection view separate from this snapshot's raster camera. Null restores the raster-camera contract.</summary>
    public RenderSceneFrame WithDirectionalShadowSelectionCamera(ForwardCamera? camera)
    {var next=input with{Scene=input.Scene with{DirectionalShadowSelectionCamera=camera}};ForwardFrameValidation.Validate(next);return new(next,CameraId,LightId,AuthoringRevision,ChangeImpact);}

    /// <summary>Replace the known explicit Material Shadow bindings with validated values of the same producer layout.
    /// A frame using only library-default bindings is unchanged. Camera and Simulation identity remain caller-owned.
    /// This CPU snapshot helper does not update a live renderer or silently accept a different producer.</summary>
    public RenderSceneFrame WithDirectionalShadowValues(RenderDirectionalShadow values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var known=input.Scene.Materials.SelectMany(m=>m.ProgramBinding?.Shadows.Values??Enumerable.Empty<RenderDirectionalShadow>()).ToArray();
        if(known.Length==0)return this;
        if(known.Any(s=>!s.HasSameLayout(values)))throw new RenderContractException("RENDER_SHADOW_VALUES_LAYOUT");
        if(known.Select(s=>s.ContentSha256).Distinct(StringComparer.Ordinal).Count()!=1)throw new RenderContractException("RENDER_SHADOW_VALUES_BINDINGS");
        if(known[0].ContentSha256==values.ContentSha256)return this;
        var materials=input.Scene.Materials.Select(m=>m.ProgramBinding is not{} binding||binding.Shadows.Count==0?m:m with
        {ProgramBinding=binding.WithShadows(binding.Shadows.ToDictionary(p=>p.Key,_=>values,StringComparer.Ordinal))}).ToArray();
        var next=input with{Scene=input.Scene with{Materials=materials}};ForwardFrameValidation.Validate(next);
        return new(next,CameraId,LightId,checked(AuthoringRevision+1),RenderSceneChangeImpact.Values);
    }
}
