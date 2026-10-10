using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit caster/material selection over an accepted scene. No shader stripping or GI feedback inference.</summary>
public sealed class DynamicGiSceneCapture
{
    private readonly DevelopmentPipelinePackage package;
    private readonly uint[] objects;
    private readonly Dictionary<string, string> materialRoles;
    private readonly IReadOnlyDictionary<string, MaterialProgramBinding> defaults;
    private readonly ForwardCamera? captureCamera;
    private readonly string[]? meshDependencies;
    public string CameraId { get; }
    public string CaptureSceneId { get; }
    public DynamicGiSceneCapture(DevelopmentPipelinePackage capturePackage, IReadOnlyList<uint> objectIds,
        IReadOnlyDictionary<string, string> materialRoles, string cameraId = "view", ForwardCamera? captureCamera = null, IReadOnlyList<string>? meshDependencies = null)
    {
        ArgumentNullException.ThrowIfNull(capturePackage); ArgumentNullException.ThrowIfNull(objectIds);
        ArgumentNullException.ThrowIfNull(materialRoles);
        package = capturePackage; objects = objectIds.Order().ToArray(); this.materialRoles = new(materialRoles, StringComparer.Ordinal);
        defaults = package.MaterialPrograms?.Defaults ?? throw new RenderContractException("DYNAMIC_GI_CAPTURE_MATERIALS");
        CameraId = cameraId; this.captureCamera = captureCamera; this.meshDependencies = meshDependencies?.Order(StringComparer.Ordinal).ToArray(); CaptureSceneId = package.ColorPipeline?.Composition?.SceneId ?? throw new RenderContractException("DYNAMIC_GI_CAPTURE_COMPOSITION");
        if (objects.Length is 0 or > 4096 || this.meshDependencies is { Length: 0 }
            || this.meshDependencies is not null && (this.meshDependencies.Distinct().Count() != this.meshDependencies.Length || this.meshDependencies.Any(string.IsNullOrWhiteSpace)) || objects.Distinct().Count() != objects.Length || objects.Contains(0u)
            || this.materialRoles.Count == 0 || this.materialRoles.Values.Distinct().Count() != this.materialRoles.Count
            || this.materialRoles.Values.Any(role => !defaults.ContainsKey(role))) throw new RenderContractException("DYNAMIC_GI_CAPTURE_SELECTION");
    }
    /// <summary>Capture product and immutable asset dependencies, excluding display TPB/epoch. A null mesh list conservatively includes all accepted meshes.</summary>
    public string AcceptedDependencyKey(ForwardFrameInput accepted)
    {
        ValidateBlend(accepted);
        if (meshDependencies is not null && meshDependencies.Any(id => !accepted.Scene.Meshes.Any(m => m.Id == id))) throw new RenderContractException("DYNAMIC_GI_CAPTURE_MESH_DEPENDENCY");
        var text = new StringBuilder(package.PayloadSha256);
        foreach (var mesh in accepted.Scene.Meshes.Where(m => meshDependencies is null || meshDependencies.Contains(m.Id)).OrderBy(m => m.Id, StringComparer.Ordinal))
            text.Append('|').Append(mesh.Id).Append('/').Append(mesh.AssetSha256);
        foreach (var material in accepted.Scene.Materials.Where(m => materialRoles.ContainsKey(m.Id)).OrderBy(m => m.Id, StringComparer.Ordinal))
        {
            text.Append('|').Append(material.Id).Append('/').Append(material.AssetSha256).Append('/').Append(material.BaseTexture?.ContentSha256);
            foreach (byte channel in material.BaseColorSrgbRgba) text.Append('/').Append(channel);
        }
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
    /// <summary>Cheap semantic key for owner-held immutable assets whose SHA values were validated at acceptance.
    /// Callers that mutate arrays in place must notify and recreate a Source explicitly instead.</summary>
    public string AcceptedChangeKey(ForwardFrameInput accepted)
    {
        ValidateBlend(accepted);
        var text = new StringBuilder(package.PayloadSha256);
        void F(float value) => text.Append('/').Append(BitConverter.SingleToInt32Bits(value));
        foreach (var item in accepted.Scene.Instances.Where(i => objects.Contains(i.ObjectId)).OrderBy(i => i.ObjectId))
        {
            var mesh = accepted.Scene.Meshes[item.MeshIndex]; var material = accepted.Scene.Materials[item.MaterialIndex];
            text.Append('|').Append(item.ObjectId).Append('/').Append(item.SourceEntityId).Append('/').Append(item.MotionIdentity)
                .Append('/').Append(mesh.Id).Append('/').Append(mesh.AssetSha256).Append('/').Append(material.Id).Append('/').Append(material.AssetSha256).Append('/').Append(material.BaseTexture?.ContentSha256);
            foreach (byte channel in material.BaseColorSrgbRgba) text.Append('/').Append(channel);
            foreach (float v in new[] { item.World.M11,item.World.M12,item.World.M13,item.World.M14,item.World.M21,item.World.M22,item.World.M23,item.World.M24,
                item.World.M31,item.World.M32,item.World.M33,item.World.M34,item.World.M41,item.World.M42,item.World.M43,item.World.M44,
                material.BaseColorLinear.X,material.BaseColorLinear.Y,material.BaseColorLinear.Z,material.BaseColorLinear.W,material.Metallic,material.Roughness }) F(v);
        }
        var camera = captureCamera ?? accepted.Scene.Camera;
        foreach (float v in new[] { camera.DirectionToLight.X,camera.DirectionToLight.Y,camera.DirectionToLight.Z,
            camera.LightColor.X,camera.LightColor.Y,camera.LightColor.Z,camera.LightIntensity,camera.Ambient,camera.Exposure,
            camera.JitterPixels.X,camera.JitterPixels.Y }) F(v);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
    public DynamicGiSource CreateSource(ForwardFrameInput accepted, StaticSpecularProbeCaptureOptions recipe,
        long revision, DynamicGiScope scope)
    {
        ValidateBlend(accepted);
        if (recipe.IncludeDeclaredShadows) throw new RenderContractException("DYNAMIC_GI_SCENE_CAPTURE_SHADOW_UNSUPPORTED");
        if (scope.CaptureSceneId != CaptureSceneId) throw new RenderContractException("DYNAMIC_GI_SCOPE");
        var b = new RenderSceneBuilder();
        // Keep author-declared resources stable when selected instances disappear. Device reuse
        // depends on resource identity, while instance membership remains part of the Source hash.
        foreach(var mesh in accepted.Scene.Meshes.Where(m=>meshDependencies is null||meshDependencies.Contains(m.Id)))b.AddMesh(mesh);
        foreach(var pair in materialRoles)
        {
            var material=accepted.Scene.Materials.SingleOrDefault(m=>m.Id==pair.Key)
                ??throw new RenderContractException("DYNAMIC_GI_CAPTURE_MATERIAL_ROLE");
            b.AddMaterial(material with {Id=pair.Value,ProgramBinding=defaults[pair.Value]});
        }
        foreach (var item in accepted.Scene.Instances.Where(i => objects.Contains(i.ObjectId)))
        {
            var mesh = accepted.Scene.Meshes[item.MeshIndex]; var material = accepted.Scene.Materials[item.MaterialIndex];
            if (meshDependencies is not null && !meshDependencies.Contains(mesh.Id)) throw new RenderContractException("DYNAMIC_GI_CAPTURE_MESH_DEPENDENCY");
            if (!materialRoles.TryGetValue(material.Id, out var role)) throw new RenderContractException("DYNAMIC_GI_CAPTURE_MATERIAL_ROLE");
            b.AddInstance("capture-" + item.ObjectId, mesh.Id, role, item.World, item.ObjectId, false);
        }
        // Camera pose is used only as a valid owner declaration; Capture supplies its six explicit views.
        b.AddCamera(CameraId, captureCamera ?? accepted.Scene.Camera);
        var binding = accepted.Binding with { AssetHash = AcceptedDependencyKey(accepted), RenderEpoch = 1 };
        var scene = b.BuildFrame(binding, CameraId, shadowEnabled: false);
        return DynamicGiSource.Create(package, scene, recipe, revision, scope);
    }
    private void ValidateBlend(ForwardFrameInput accepted)
    {if(accepted.Scene.Materials.Any(m=>materialRoles.ContainsKey(m.Id)&&m.Blend!=ForwardMaterialBlend.Opaque))throw new RenderContractException("DYNAMIC_GI_CAPTURE_BLEND_UNSUPPORTED");}
}
