using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Convenience construction exclusively through public numerical resources and Compute declarations.</summary>
public static class ScreenDepthHierarchyAuthoring
{
    /// <summary>Declare full-resolution depth and ceil-divided levels that follow the actual render extent.</summary>
    public static RenderStorageBuffer[] BuildRender(RenderAuthoringComposer composer,string id,RenderDepth depth,int levels)
    {
        ArgumentNullException.ThrowIfNull(composer);
        if(levels<1||levels>RenderBufferExtent.MaximumRenderLevel+1)throw new RenderContractException("SCREEN_DEPTH_LEVEL");
        var result=new RenderStorageBuffer[levels];
        for(int level=0;level<levels;level++)
        {
            string name=id+"-"+level;result[level]=composer.Resources.StorageBuffer(name,RenderBufferExtent.RenderLevel(level));
            var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var g=shader.Graph;var uv=g.Input<ShaderFloat2>("uv");
            var value=level==0?ScreenDepthHierarchy.SeedView(g,shader.Depth("depth",depth),uv):
                ScreenDepthHierarchy.ReduceView(g,shader.Buffer("previous",result[level-1],TextureFilter.Nearest,TextureAddress.Clamp),uv,level-1);
            composer.Compute(name,result[level],shader.Build(name.Replace('-','_'),value));
        }
        return result;
    }
    public static ShaderScreenDepthLevel BindRender(RenderShaderBuilder shader,string name,RenderStorageBuffer buffer,int level)
    {
        ArgumentNullException.ThrowIfNull(shader);ArgumentNullException.ThrowIfNull(buffer);
        if(buffer.Extent!=RenderBufferExtent.RenderLevel(level))throw new RenderContractException("SCREEN_DEPTH_BINDING_EXTENT");
        return new(shader.Buffer(name,buffer,TextureFilter.Nearest,TextureAddress.Clamp),level);
    }
    public static RenderStorageBuffer[] Build(RenderAuthoringComposer composer,string id,RenderDepth depth,ScreenDepthExtent extent,int levels)
    {
        ArgumentNullException.ThrowIfNull(composer);_=extent.AtLevel(levels-1);var result=new RenderStorageBuffer[levels];
        for(int level=0;level<levels;level++)
        {
            var size=extent.AtLevel(level);string name=id+"-"+level;result[level]=composer.Resources.StorageBuffer(name,new(size.Width,size.Height));
            var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var g=shader.Graph;var uv=g.Input<ShaderFloat2>("uv");
            var value=level==0?ScreenDepthHierarchy.Seed(g,shader.Depth("depth",depth),uv,extent):
                ScreenDepthHierarchy.Reduce(g,shader.Buffer("previous",result[level-1],TextureFilter.Nearest),uv,extent.AtLevel(level-1));
            composer.Compute(name,result[level],shader.Build(name.Replace('-','_'),value));
        }
        return result;
    }
    public static ShaderScreenDepthLevel Bind(RenderShaderBuilder shader,string name,RenderStorageBuffer buffer,ScreenDepthExtent baseExtent,int level)
    {
        ArgumentNullException.ThrowIfNull(shader);ArgumentNullException.ThrowIfNull(buffer);var size=baseExtent.AtLevel(level);
        if(buffer.Extent!=new RenderBufferExtent(size.Width,size.Height))throw new RenderContractException("SCREEN_DEPTH_BINDING_EXTENT");
        return new(shader.Buffer(name,buffer,TextureFilter.Nearest,TextureAddress.Clamp),baseExtent,level);
    }
}
