using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GlslVertexCompatProbe(string root,string output)
    {
        if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        try
        {
            void Write(string name,ShaderProgram p,string abi)
            {
                var compiled=ShaderCompiler.Generate(p,bindingAbi:abi);if(!compiled.Success)throw new Exception(name+" generation failed");
                File.WriteAllText(Path.Combine(output,name+".ir.json"),p.CanonicalJson);File.WriteAllText(Path.Combine(output,name+".slang"),compiled.GeneratedSource);File.WriteAllText(Path.Combine(output,name+".manifest.json"),compiled.ManifestJson);
            }
            var identity=MaterialShaderAuthoring.Vertex();var stretch=MaterialShaderAuthoring.Vertex("stretch");
            Write("identity",identity,MaterialShaderAuthoring.SurfaceBindingAbi);Write("stretch",stretch,MaterialShaderAuthoring.SurfaceBindingAbi);
            var g=new ShaderGraphBuilder();var compiler=GlslInputs.Material(g,g.Constant(.25f));
            var rgba=compiler.CompileMaterial("varying vec2 vUv;void main(){gl_FragColor=vec4(vUv,0.5,1.0);}");
            var material=g.BuildSurface("glslSurface",GlslOutputs.Material(g,rgba));Write("glsl-material",material,MaterialShaderAuthoring.AbiFor(material));
            string originals=Path.GetFullPath(Path.Combine(root,"..","..","..","artifacts","engine-threejs-map-1","glsl-probe"));
            foreach(string name in new[]{"material","texture"})
            {
                var builder=new RenderShaderBuilder(RenderShaderKind.Material);var shaderGraph=builder.Graph;ShaderSampled2D? map=null;
                if(name=="texture")map=builder.Texture("colorMap",new Texture2DAsset(2,2,new byte[]{255,0,0,255,0,255,0,255,0,0,255,255,255,255,255,255},TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Clamp,false));
                var input=GlslInputs.Material(shaderGraph,shaderGraph.Constant(0f),map);var color=input.CompileMaterial(File.ReadAllText(Path.Combine(originals,name+".frag")),name+".frag");
                var program=builder.BuildSurface("glslImageMaterial",GlslOutputs.Material(shaderGraph,color)).Program;
                Write("glsl-existing-"+name,program,MaterialShaderAuthoring.AbiFor(program));
            }
            var grass=new ShaderGraphBuilder();var baseColor=grass.Constant(Vector4.One,ShaderSemantic.LinearColor);var zero=grass.Constant(0f);
            var normal=grass.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
            var grassProgram=grass.BuildSurface(RenderGrassWind.MaterialEntryPoint("probe"),new ShaderMaterialSurface(baseColor,zero,grass.Constant(1f),grass.Constant(Vector3.Zero,ShaderSemantic.LinearColor),normal));
            Write("grass",grassProgram,MaterialShaderAuthoring.AbiFor(grassProgram));
            // Copied from the existing nature-gpu-grass SurfaceRecipe.Foliage(true).
            var existingGrass=new ShaderGraphBuilder();var grassUv=existingGrass.Input<ShaderFloat2>("uv");var grassNormal=existingGrass.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
            var factor=existingGrass.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor);
            existingGrass.RegisterNative(new("foliageCoverage",ShaderValueType.Float,ShaderSemantic.None,[new("uv",ShaderValueType.Float2)],"(abs(frac(uv.x*5+uv.y*uv.y*0.3)-0.5)<(1-uv.y)*0.17&&uv.y<0.7+0.3*sin(floor(uv.x*5)*7+1))?1:0",[ShaderStage.Fragment],["float32"]));
            var alpha=existingGrass.Constant(1f);
            var mask=VegetationCoverage.Mask(existingGrass,grassUv,existingGrass.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition),existingGrass.Input<ShaderFloat3>("surfaceObserver",ShaderSemantic.WorldPosition),existingGrass.Uniform<ShaderFloat4>("fade"),existingGrass.Uniform<ShaderFloat>("coverage"));
            alpha=existingGrass.Min(alpha,mask);
            existingGrass.RegisterNative(new("foliageColor",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("c",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("uv",ShaderValueType.Float2),new("a",ShaderValueType.Float)],"float4(c.rgb*(0.65+uv.y*0.35),a)",[ShaderStage.Fragment],["float32"]));
            var grassColor=existingGrass.Call<ShaderFloat4>("foliageColor",null,ShaderValue.From(factor),ShaderValue.From(grassUv),ShaderValue.From(alpha));
            var existingGrassProgram=existingGrass.BuildSurface(RenderGrassWind.MaterialEntryPoint("natureGrass"),new(grassColor,existingGrass.Constant(0f),existingGrass.Constant(.88f),existingGrass.Scale(existingGrass.Rgb(grassColor),existingGrass.Constant(.16f)),grassNormal));
            Write("grass-existing",existingGrassProgram,MaterialShaderAuthoring.AbiFor(existingGrassProgram));
            var fixedSource=File.ReadAllText(Path.Combine(root,"assets/shaders/w66-forward/forward.slang"));var hdr=File.ReadAllText(Path.Combine(root,"assets/shaders/pipeline/hdr.slang"));
            File.WriteAllText(Path.Combine(output,"glsl-wrapper.slang"),MaterialShaderAuthoring.Wrap(material,identity,fixedSource,hdr));
            File.WriteAllText(Path.Combine(output,"grass-wrapper.slang"),MaterialShaderAuthoring.Wrap(grassProgram,identity,fixedSource,hdr));
            File.WriteAllText(Path.Combine(output,"grass-existing-wrapper.slang"),MaterialShaderAuthoring.Wrap(existingGrassProgram,identity,fixedSource,hdr));
            Console.WriteLine("compatibility products written: "+output);return 0;
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
