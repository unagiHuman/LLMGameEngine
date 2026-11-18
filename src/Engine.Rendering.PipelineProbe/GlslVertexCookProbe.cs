using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GlslVertexCookProbe(string root,string output)
    {
        try
        {
            var graph=new ShaderGraphBuilder();
            var compiler=GlslInputs.Vertex(graph,graph.Uniform<ShaderFloat>("clock"));
            var vertex=graph.BuildVertex(compiler.CompileVertex("void main(){transformed=position+vec3(time,uv.x,0.0);objectNormal=normal;}",2,"vertex.glsl"));
            var fragment=MaterialShaderAuthoring.SurfaceFragment();
            var package=ShaderDevelopmentCooker.CookMaterialToDirectory(fragment,vertex,root,output);
            Console.WriteLine("Cooked vertex and shadow: "+package.Manifest.CacheKey);
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
