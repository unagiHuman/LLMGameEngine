using Engine.Rendering;
using Engine.Rendering.Vulkan;
using T = Engine.Three.THREE;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int ThreeClipShadowCookProbe(string root, string output)
    {
        const string flag = "ENGINE_THREE_GLSL_CHECK_NONFINITE";
        string? previous = Environment.GetEnvironmentVariable(flag);
        try
        {
            foreach (string mode in new[] { "0", "1" })
            {
                Environment.SetEnvironmentVariable(flag, mode);
                var renderer = new T.WebGLRenderer();
                var camera = new T.PerspectiveCamera();
                camera.position.z = 3;
                var scene = new T.Scene();
                var material = new T.ShaderMaterial(new()
                {
                    vertexShader = "void main(){vec4 clip=projectionMatrix*modelViewMatrix*vec4(position,1.0);clip.y+=0.2*clip.w;gl_Position=clip;}",
                    fragmentShader = "void main(){gl_FragColor=vec4(1.0);}"
                });
                scene.add(new T.Mesh(new T.PlaneGeometry(), material) { castShadow = true });
                renderer.setAnimationLoop(() => renderer.render(scene, camera));
                var program = renderer.CapturePrograms().Single().Cook();
                if (program.Vertex.UsesThreeGpuMath != (mode == "0") || ThreeVertexInputs.ClipOutputIndex(program.Vertex) < 0)
                    throw new InvalidOperationException($"Unexpected {program.Vertex.NumericChecks} or missing clip position for {flag}={mode}.");
                var package = ShaderDevelopmentCooker.CookMaterialToDirectory(program.Fragment, program.Vertex,
                    root, Path.Combine(output, mode));
                Console.WriteLine($"{flag}={mode} vertex and shadow cooked: {package.Manifest.CacheKey}");
            }
            return 0;
        }
        finally { Environment.SetEnvironmentVariable(flag, previous); }
    }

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
