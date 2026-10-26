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
    public static void Mesh(int vertices,int indices,RenderBudgetPolicy? policy)
    {
        if(vertices<3||indices<3||indices%3!=0||policy is null&&(vertices>65536||indices>196608))
            throw new RenderContractException("MESH_SHAPE");
        policy?.ValidateInput(checked((long)vertices*32+(long)indices*4));
    }
    public static long TextureBytes(int width,int height,int layers,int bytesPerPixel,bool mipmaps,RenderBudgetPolicy? policy,int legacyDimension)
    {
        if(width<1||height<1||policy is null&&(width>legacyDimension||height>legacyDimension))throw new RenderContractException("TEXTURE_SHAPE");
        long total=0;int w=width,h=height;
        do{long level=checked((long)w*h*layers*bytesPerPixel);if(level>Array.MaxLength)throw new RenderContractException("TEXTURE_SHAPE");total=checked(total+level);if(!mipmaps||w==1&&h==1)break;w=Math.Max(1,w/2);h=Math.Max(1,h/2);}while(true);
        if(total>int.MaxValue)throw new RenderContractException("TEXTURE_SHAPE");
        policy?.ValidateInput(total);return total;
    }
    public static long InputBytes(ForwardScene scene)
    {
        long bytes=checked((long)scene.Instances.Length*256+(long)scene.Materials.Length*256+(long)scene.Meshes.Length*128);
        foreach(var mesh in scene.Meshes)
        {
            if(mesh.Vertices is null||mesh.Indices is null)throw new RenderContractException("MESH_SHAPE");
            bytes=checked(bytes+(long)mesh.Vertices.Length*32+(long)mesh.Indices.Length*4+RenderDeclarationBudget.TextBytes(mesh.Id)+RenderDeclarationBudget.TextBytes(mesh.SourceSymbol));
        }
        foreach(var material in scene.Materials)
        {
            bytes=checked(bytes+RenderDeclarationBudget.TextBytes(material.Id)+RenderDeclarationBudget.TextBytes(material.SourceSymbol)+(material.BaseTexture?.LogicalBytes??4));
            if(material.ProgramBinding is{} binding){bytes=checked(bytes+(long)binding.Uniforms.Count*96+(long)binding.Fields.Count*128+(binding.Lighting?.BufferBytes??0));foreach(var texture in binding.Textures.Values)bytes=checked(bytes+texture.LogicalBytes);foreach(var cube in binding.Cubes.Values)bytes=checked(bytes+cube.LogicalBytes);}
        }
        foreach(var instance in scene.Instances)bytes=checked(bytes+RenderDeclarationBudget.TextBytes(instance.SourceEntityId)+RenderDeclarationBudget.TextBytes(instance.MotionIdentity));
        return checked(bytes+(scene.GpuGrassPopulation?.GpuBytes??0));
    }
    public static void Validate(ForwardScene scene)
    {
        if(scene.DeviceBudget is{} policy){policy.ValidateInput(InputBytes(scene));return;}
        foreach(var material in scene.Materials)
        {
            if(material.BaseTexture is{} texture&&(texture.Width>1024||texture.Height>1024))throw new RenderContractException("TEXTURE_SHAPE");
            if(material.ProgramBinding?.DeviceBudget is not null)throw new RenderContractException("SCENE_MATERIAL_DEVICE_BUDGET_REQUIRED");
            if(material.ProgramBinding is{} binding&&(binding.Textures.Values.Any(t=>t.Width>1024||t.Height>1024)||binding.Cubes.Values.Any(c=>c.Size>64)))throw new RenderContractException("TEXTURE_SHAPE");
        }
    }
}
