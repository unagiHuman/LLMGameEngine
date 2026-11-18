using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GlslTranslucentOldReader(string material,string payload)
    {
        _=ShaderProgram.ParseJson(File.ReadAllText(Path.Combine(material,"vertex.ir.json")));
        int rejected=0;
        try{_=ShaderProgram.ParseJson(File.ReadAllText(Path.Combine(material,"fragment.ir.json")));}
        catch(ShaderBuildException e) when(e.Diagnostic.Code=="SHADER_SCHEMA_UNSUPPORTED")
        {Console.WriteLine("Fragment IR: "+e.Diagnostic.Code);rejected++;}
        try{_=MaterialShaderPackage.Load(Path.Combine(material,"package.json"));}
        catch(RenderContractException e) when(e.Code=="MATERIAL_PACKAGE_CONTRACT")
        {Console.WriteLine("Material package: "+e.Code);rejected++;}
        try{_=DevelopmentPipelinePackage.Load(File.ReadAllBytes(payload));}
        catch(RenderContractException e) when(e.Code=="MATERIAL_PACKAGE_CONTRACT")
        {Console.WriteLine("Portable pipeline: "+e.Code);rejected++;}
        return rejected==3?0:1;
    }

    private static int GlslTranslucentCompatibility(string root,string shaders,string output)
    {
        if(Directory.Exists(output)||File.Exists(output))return 2;
        Directory.CreateDirectory(output);
        try
        {
            var paths=TranslucentPaths(shaders);
            var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
            using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));
            var settings=TranslucentSettings;
            var background=LegacyPlate("back",PlateBackground);
            var opaqueBuilder=new RenderShaderBuilder(RenderShaderKind.Material);
            var g=opaqueBuilder.Graph;
            var rgba=GlslInputs.Material(g,g.Constant(0f)).CompileMaterial("void main(){gl_FragColor=vec4(0.25 + vUv.x, 0.5, 0.125, 1.0);}","compat-opaque.glsl");
            var opaque=opaqueBuilder.BuildSurface("compatOpaque",GlslOutputs.Material(g,rgba));
            var premul=LegacyPlate("compatPremultiplied",new(1.25f,.25f,.125f),true);
            var premulDepth=LegacyPlate("compatPremultipliedDepth",new(.125f,.25f,1.5f),true,true);
            var alphaBuilder=new RenderShaderBuilder(RenderShaderKind.Material);
            var ga=alphaBuilder.Graph;
            var alphaSurface=alphaBuilder.MaterialSurface() with
            {
                BaseColor=ga.Constant(new Vector4(0,0,0,.625f),ShaderSemantic.LinearColor),
                Emission=ga.Constant(new Vector3(.5f,1.25f,.125f),ShaderSemantic.LinearColor)
            };
            var straight=alphaBuilder.BuildSurface(MaterialShaderAuthoring.StraightAlphaEntryPoint("compatStraight"),alphaSurface);
            var defaultPackage=cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(),screenData:true).Package;
            foreach(var (label,definition,blend) in new[]{
                ("opaque-glsl",opaque,ForwardMaterialBlend.Opaque),
                ("premultiplied",premul,ForwardMaterialBlend.Premultiplied),
                ("premultiplied-depth",premulDepth,ForwardMaterialBlend.Premultiplied),
                ("straight-alpha",straight,ForwardMaterialBlend.AlphaBlend)})
            {
                bool sorted=blend==ForwardMaterialBlend.AlphaBlend;
                var plate=cooker.CookMaterial(definition.Program,screenData:!sorted).Package;
                var named=sorted?null:new MaterialProgramLibrary(new Dictionary<string,MaterialShaderPackage>
                    {{PlateProgram,plate},{"backgroundProgram",cooker.CookMaterial(background.Program,screenData:true).Package}});
                var candidate=paths with{MaterialPackage=sorted?plate:defaultPackage,MaterialPrograms=named};
                var scene=TranslucentScene(definition,TranslucentQuad("plate",.25f,1),blend,defaults:sorted);
                var input=scene.ToForwardFrameInput();
                if(sorted)input=input with{Scene=input.Scene with{Instances=[input.Scene.Instances[1]]}};
                using var renderer=ForwardRenderer.CreatePipeline(candidate,settings,effects);
                var frame=renderer.CapturePipelineDevelopment(input);
                var hdr=renderer.ReadPipelineTensor("extracted");
                RequireTranslucent(hdr.All(float.IsFinite),"Legacy renderer produced non-finite data");
                var dir=Path.Combine(output,label);
                ExportTranslucentPackage(plate,dir);
                File.WriteAllBytes(Path.Combine(dir,"hdr.f32"),MemoryMarshal.AsBytes(hdr.AsSpan()).ToArray());
                File.WriteAllText(Path.Combine(dir,"passes.txt"),string.Join("\n",frame.Graph.Passes.Select(p=>p.Id)));
                PngCapture.Write(Path.Combine(dir,"frame.png"),frame.ColorRgba,TranslucentExtent,TranslucentExtent);
                renderer.Dispose();A2Reclaimed(renderer.Resources());
                Console.WriteLine(label+" legacy bytes captured");
            }
            return 0;
        }
        catch(Exception error)
        {
            File.WriteAllText(Path.Combine(output,"failure.txt"),error.ToString());
            Console.Error.WriteLine(error);return 1;
        }
    }
}
