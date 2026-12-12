using System.Runtime.CompilerServices;

namespace Engine.Rendering;

/// <summary>Scene容量の明示契約。旧presetのconst、保存形式、数値ABIは変更しない。</summary>
public static class RenderSceneBudget
{
    public const string Capability = "device-budget-scene-v1";
    public static long BufferBytes(int width,int height,int bytesPerElement,RenderBudgetPolicy policy)
    {
        try{long bytes=checked((long)width*height*bytesPerElement);policy.ValidateInput(bytes);return bytes;}
        catch(OverflowException){throw new RenderContractException("SCENE_CAPACITY_OVERFLOW");}
    }
    public static void Mesh(int vertices,int indices,RenderBudgetPolicy? policy) =>
        Mesh(vertices, indices, policy, null);

    internal static void Mesh(int vertices, int indices, RenderBudgetPolicy? policy, string? meshId)
    {
        ValidateMeshShape(vertices, indices, policy is not null, meshId);
        policy?.ValidateInput(checked((long)vertices*32+(long)indices*4));
    }

    internal static void ValidateMeshShape(int vertices, int indices, bool hasDeviceBudget, string? meshId = null, string source = "Mesh")
    {
        if (vertices < 3 || indices < 3)
            throw new RenderContractException("MESH_SHAPE",
                $"{MeshLabel(source, meshId)}: vertices={vertices}, indices={indices}; each needs at least 3. Supply at least one indexed triangle.");
        if (!hasDeviceBudget && (vertices > 65_536 || indices > 196_608))
            throw new RenderContractException("MESH_SHAPE",
                $"{MeshLabel(source, meshId)}: vertices={vertices} (maximum 65,536), indices={indices} (maximum 196,608) without a device budget. Split the mesh to stay within both limits, or use a scene RenderBudgetPolicy and a compatible DeviceBudget pipeline. {RenderBudgetPipelineDiagnostics.SkeletonDeclaration}");
        if (indices % 3 != 0)
            throw new RenderContractException("MESH_SHAPE",
                $"{MeshLabel(source, meshId)}: indices={indices}; the count must be a multiple of 3. Supply three indices for each triangle.");
    }

    private static string MeshLabel(string source, string? meshId) =>
        string.IsNullOrEmpty(meshId) ? source : $"{source} '{meshId}'";
    public static long TextureBytes(int width,int height,int layers,int bytesPerPixel,bool mipmaps,RenderBudgetPolicy? policy,int legacyDimension)
    {
        if(width<1||height<1||policy is null&&(width>legacyDimension||height>legacyDimension))throw new RenderContractException("TEXTURE_SHAPE");
        long total=0;int w=width,h=height;
        do{long level=checked((long)w*h*layers*bytesPerPixel);if(level>Array.MaxLength)throw new RenderContractException("TEXTURE_SHAPE");total=checked(total+level);if(!mipmaps||w==1&&h==1)break;w=Math.Max(1,w/2);h=Math.Max(1,h/2);}while(true);
        if(total>int.MaxValue)throw new RenderContractException("TEXTURE_SHAPE");
        policy?.ValidateInput(total);return total;
    }
    public static long InputBytes(ForwardScene scene)
        => checked(MeshBytes(scene.Meshes) + MaterialBytes(scene.Materials) + InstanceBytes(scene.Instances) + AttachmentBytes(scene));

    private sealed record Size(long Bytes);
    private static readonly ConditionalWeakTable<ForwardMesh[], Size> meshSizes = new();
    private static readonly ConditionalWeakTable<ForwardMaterial[], Size> materialSizes = new();
    private static readonly ConditionalWeakTable<ForwardInstance[], Size> instanceSizes = new();

    // Private frame arrays are immutable, even when bindings and camera values change.
    internal static long OwnedInputBytes(ForwardScene scene)
        => checked(meshSizes.GetValue(scene.Meshes, static meshes => new(MeshBytes(meshes))).Bytes
            + materialSizes.GetValue(scene.Materials, static materials => new(MaterialBytes(materials))).Bytes
            + instanceSizes.GetValue(scene.Instances, static rows => new(InstanceBytes(rows))).Bytes + AttachmentBytes(scene));

    private static long AttachmentBytes(ForwardScene scene)
        => checked((scene.GpuGrassPopulation?.GpuBytes ?? 0) + EnvironmentBytes(scene) + (scene.Views?.DeclarationBytes ?? 0));

    internal static long MeshInputBytes(ForwardMesh mesh)
        => checked(128L + mesh.LogicalBytes + RenderDeclarationBudget.TextBytes(mesh.Id) + RenderDeclarationBudget.TextBytes(mesh.SourceSymbol));

    private static long MeshBytes(ForwardMesh[] meshes)
    {
        long bytes = 0;
        foreach(var mesh in meshes)
        {
            if (mesh.Vertices is null || mesh.Indices is null)
                throw new RenderContractException("MESH_SHAPE",
                    $"Mesh '{mesh.Id}': vertices={mesh.Vertices?.Length.ToString() ?? "null"}, indices={mesh.Indices?.Length.ToString() ?? "null"}. Supply both arrays with at least one indexed triangle.");
            bytes=checked(bytes+MeshInputBytes(mesh));
        }
        return bytes;
    }

    private static long MaterialBytes(ForwardMaterial[] materials)
    {
        long bytes = (long)materials.Length * 256;
        foreach(var material in materials)
        {
            bytes=checked(bytes+RenderDeclarationBudget.TextBytes(material.Id)+RenderDeclarationBudget.TextBytes(material.SourceSymbol)+material.StandardTextureBytes);
            if (material.ProgramBinding is { } binding) bytes = checked(bytes + binding.SceneInputBytes());
        }
        return bytes;
    }

    private static long InstanceBytes(ForwardInstance[] instances)
    {
        long bytes = (long)instances.Length * 256;
        foreach(var instance in instances)
            bytes = checked(bytes + VariableInstanceBytes(instance));
        return bytes;
    }

    private static long VariableInstanceBytes(ForwardInstance row) =>
        checked(row.InstanceAttributeBytes + RenderDeclarationBudget.TextBytes(row.SourceEntityId)
            + RenderDeclarationBudget.TextBytes(row.MotionIdentity));

    // The retained builder cloned the private array and replaced only these distinct rows.
    // The fixed charge is unchanged. A cold cache falls through to the ordinary full count.
    internal static void CachePatchedInstanceBytes(ForwardInstance[] previous, ForwardInstance[] clone, HashSet<int> changed)
    {
        if (!instanceSizes.TryGetValue(previous, out var size)) return;
        long bytes = size.Bytes;
        foreach (int index in changed)
            bytes = checked(bytes - VariableInstanceBytes(previous[index]) + VariableInstanceBytes(clone[index]));
        instanceSizes.Add(clone, new(bytes));
    }

    internal static void CacheTransformBytes(ForwardInstance[] previous, ForwardInstance[] clone)
    {
        // Only fixed-width matrices changed. All strings and attributes are shared.
        if (instanceSizes.TryGetValue(previous, out var size)) instanceSizes.Add(clone, size);
    }

    private static long EnvironmentBytes(ForwardScene scene)
        => scene.Environment is null && scene.EnvironmentBackground is null ? 0
            : scene.EnvironmentCubes().DistinctBy(cube => cube.ContentSha256).Sum(cube => (long)cube.LogicalBytes)
                + (scene.Environment is null ? 0 : EnvironmentDfg.LogicalBytes);

    public static void Validate(ForwardScene scene) => Validate(scene, 0);

    internal static void Validate(ForwardScene scene, long additionalInputBytes)
    {
        scene.Environment?.Validate();
        scene.EnvironmentBackground?.Validate();
        if (scene.DeviceBudget is null)
        {
            RenderBudgetPolicy.Compatibility.ValidateInput(EnvironmentBytes(scene));
            if (scene.EnvironmentCubes().Any(cube => cube.Size > TextureCubeAsset.MaximumSize))
                throw new RenderContractException("ENVIRONMENT_CUBE_BUDGET_REQUIRED");
        }
        if(scene.DeviceBudget is{} policy){policy.ValidateInput(checked((scene.RetainedVersion is null ? InputBytes(scene) : OwnedInputBytes(scene)) + additionalInputBytes));return;}
        foreach(var material in scene.Materials)
        {
            if(material.BaseTexture is{} texture&&(texture.Width>1024||texture.Height>1024))throw new RenderContractException("TEXTURE_SHAPE");
            if (material.PbrMaps is { } maps && maps.Images().Any(row => row.Map.Texture is { } map && (map.Width > 1024 || map.Height > 1024)))
                throw new RenderContractException("MATERIAL_PBR_TEXTURE_SHAPE");
            if(material.ProgramBinding?.DeviceBudget is not null)throw new RenderContractException("SCENE_MATERIAL_DEVICE_BUDGET_REQUIRED");
            if(material.ProgramBinding is{} binding&&(binding.Textures.Values.Any(t=>t.Width>1024||t.Height>1024)||binding.Cubes.Values.Any(c=>c.Size>64)))throw new RenderContractException("TEXTURE_SHAPE");
        }
    }
}
