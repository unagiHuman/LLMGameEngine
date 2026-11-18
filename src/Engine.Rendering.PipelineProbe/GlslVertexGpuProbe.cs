using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const string VertexGlsl="void main(){transformed=position+vec3(time,uv.x,0.0);objectNormal=normal+vec3(uv.x,0.0,time);}";
    private static ShaderProgram NumericVertex()
    {
        var g=new ShaderGraphBuilder();var c=GlslInputs.Vertex(g,g.Uniform<ShaderFloat>("clock"));
        return g.BuildVertex(c.CompileVertex(VertexGlsl,2));
    }
    private static RenderColor VertexNumericComposition(RenderAuthoringComposer c,bool clipForm=false)
    {
        var scene=c.Forward("scene","world","view");var first=c.Resources.StorageBuffer("vertexPosition",new(8,1));var second=c.Resources.StorageBuffer("vertexNormal",first.Extent);
        var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var g=shader.Graph;var uv=g.Input<ShaderFloat2>("uv");var x=g.Component(uv,0);
        var compiler=new ShaderGlslCompiler(g);compiler.Bind("position",g.Vector3(x,g.Multiply(x,g.Constant(2f)),g.Constant(.5f)));compiler.Bind("normal",g.Constant(Vector3.UnitY));compiler.Bind("uv",uv);compiler.Bind("time",g.Constant(.25f));
        var result=compiler.CompileVertex(clipForm?"void main(){gl_Position=projectionMatrix*modelViewMatrix*vec4(position+vec3(time,uv.x,0.0),1.0);objectNormal=normal+vec3(uv.x,0.0,time);}":VertexGlsl,2);var pair=shader.BuildComputePair("vertexNumerics",new("position",g.Compose(result.Transformed,g.Constant(1f))),new("normal",g.Compose(result.ObjectNormal,g.Constant(0f))));
        c.ComputePair("vertexNumerics",pair,new("position",first),new("normal",second));
        var display=new RenderShaderBuilder();var d=display.Graph;var sample=d.Sample(display.Buffer("data",first,TextureFilter.Nearest),d.Input<ShaderFloat2>("uv"),d.Constant(0f));
        return c.Color("display",scene.Color,display.Build("vertexNumericsDisplay",d.Compose(VolumeFogShader.LinearRadiance(d,d.Abs(d.Rgb(sample))),d.Constant(1f))));
    }
    private static int GlslVertexGpuProbe(string root,string shaders,string output)
    {
        if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        try
        {
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(256,192,256,192);
            using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);using var session=job.CreateSession(paths,settings,effects);
            var scene=AtmosphereScene(new string('a',64));
            var numeric=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>VertexNumericComposition(c),RenderTargetProfile.WindowsLight);
            if(!numeric.Applied)throw new Exception("numeric apply: "+string.Join("; ",numeric.Diagnostics.Select(d=>d.ToString())));
            var pos=session.ReadPipelineTensor("user-buffer-vertexPosition");var nor=session.ReadPipelineTensor("user-buffer-vertexNormal");var cpu=NumericVertex();float max=0;
            if(pos.Length!=32||nor.Length!=32)throw new Exception("unexpected tensor size");
            for(int i=0;i<8;i++)
            {
                float x=(i+.5f)/8;var expected=ShaderEvaluator.EvaluateVertex(cpu,new Dictionary<string,Vector4>{{"clock",new(.25f,0,0,0)},{"position",new(x,2*x,.5f,0)},{"normal",new(0,1,0,0)},{"uv",new(x,.5f,0,0)}});
                float[] values=[expected.Position.X,expected.Position.Y,expected.Position.Z,expected.Normal.X,expected.Normal.Y,expected.Normal.Z];float[] actual=[pos[4*i],pos[4*i+1],pos[4*i+2],nor[4*i],nor[4*i+1],nor[4*i+2]];
                for(int j=0;j<values.Length;j++){max=Math.Max(max,Math.Abs(values[j]-actual[j]));if(values[j]!=actual[j])throw new Exception($"numeric mismatch at {i}/{j}: {values[j]} != {actual[j]}");}
            }
            var clip=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>VertexNumericComposition(c,true),RenderTargetProfile.WindowsLight);
            if(!clip.Applied||!pos.SequenceEqual(session.ReadPipelineTensor("user-buffer-vertexPosition"))||!nor.SequenceEqual(session.ReadPipelineTensor("user-buffer-vertexNormal")))throw new Exception("gl_Position and transformed GPU values differ");
            long acceptedRevision=session.Revision;
            foreach(string invalid in new[]{"void main(){gl_Position=vec4(position,1.0);}","void main(){transformed=modelMatrix*position;}","void main(){transformed=viewMatrix*position;}","void main(){transformed=normalMatrix*position;}","void main(){transformed=projectionMatrix*position;}","void main(){transformed=modelViewMatrix*position;}","uniform mat4 projectionMatrix;void main(){}","void main(){gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.0);gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.0);}"})
            {
                var rejected=job.TryApply(session,acceptedRevision,scene,"world",settings,effects,c=>{var g=new ShaderGraphBuilder();var compiler=GlslInputs.Vertex(g,g.Constant(.25f));_=compiler.CompileVertex(invalid,0);return VertexNumericComposition(c);},RenderTargetProfile.WindowsLight);
                if(rejected.Applied||!rejected.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_VERTEX_POSITION_FORM")||session.Revision!=acceptedRevision||!pos.SequenceEqual(session.ReadPipelineTensor("user-buffer-vertexPosition")))throw new Exception("invalid vertex form did not retain accepted GPU program");
            }
            using(var stream=File.Create(Path.Combine(output,"numeric.json")))using(var writer=new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();writer.WriteNumber("count",48);writer.WriteNumber("maxAbsoluteError",max);writer.WriteBoolean("positionFormsEqual",true);writer.WriteBoolean("invalidRetainedOld",true);writer.WriteNumber("rejectedForms",8);
                writer.WriteString("device",session.DeviceInfo.ToString());
                writer.WriteStartArray("position");foreach(float value in pos)writer.WriteNumberValue(value);writer.WriteEndArray();
                writer.WriteStartArray("normal");foreach(float value in nor)writer.WriteNumberValue(value);writer.WriteEndArray();writer.WriteEndObject();
            }
            var vertexGraph=new ShaderGraphBuilder();var vertexCompiler=GlslInputs.Vertex(vertexGraph,vertexGraph.Uniform<ShaderFloat>("clock"));
            var vertex=vertexGraph.BuildVertex(vertexCompiler.CompileVertex("void main(){transformed=position+vec3(time,0.0,0.0);objectNormal=normal;}",.5f));
            var sun=RenderLight.Directional("sun",Vector3.Normalize(new Vector3(1,0,1)),Vector3.UnitX,2,true);var fill=RenderLight.Directional("fill",Vector3.UnitZ,Vector3.UnitY,1.5f);var lighting=new RenderLighting([sun,fill]);
            var angledProjection=new Matrix4x4(.5f,0,-.25f,0,0,1,0,0,-.5f,0,-.25f,0,0,0,.75f,1);
            RenderShaderDefinition? receiver=null;MaterialProgramBinding? caster=null,reference=null;RenderDirectionalShadow? map=null;
            var casterBuilder=new RenderShaderBuilder(RenderShaderKind.Material);var casterShader=casterBuilder.BuildSurface("casterSurface",casterBuilder.MaterialSurface());
            var build=job.Build(c=>{map=c.DirectionalShadow("sunMap","world",sun,angledProjection,128,.001f,0);receiver=ShadowMaterial(map,lighting,true);c.Material("receiver",receiver);caster=c.Material("caster",casterShader,vertex,new Dictionary<string,float[]>{{"clock",[.5f]}});reference=c.Material("reference",casterShader);return c.Forward("scene","world","view").Color;},RenderTargetProfile.WindowsLight,session.Capabilities);
            if(!build.Succeeded)throw new Exception("shadow build: "+string.Join("; ",build.Diagnostics.Select(d=>d.ToString())));
            RenderSceneFrame Frame(bool displaced,bool castShadow=true,bool includeCaster=true)
            {
                var input=Input(new string('a',64));var b=new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad());
                b.AddMaterial(input.Scene.Materials[0] with{Id="receiver",BaseColorLinear=new(ShadowBase,1),Metallic=.1f,Roughness=.6f,ProgramBinding=receiver!.MaterialBinding("receiver")});
                b.AddMaterial(input.Scene.Materials[0] with{Id="caster",ProgramBinding=displaced?caster:reference});
                b.AddInstance("receiver","quad","receiver",Matrix4x4.CreateScale(1.6f,1.6f,1),1,false);
                if(includeCaster)b.AddInstance("caster","quad","caster",Matrix4x4.CreateScale(.4f,.4f,1)*Matrix4x4.CreateTranslation(displaced?0:.2f,0,.35f),2,castShadow);
                return b.AddCamera("view",ForwardCamera.Patch with{ViewProjection=ShadowProjection,LightViewProjection=Matrix4x4.CreateTranslation(.7f,-.2f,.1f),Ambient=9,LightIntensity=7}).BuildFrame(input.Binding,"view",shadowEnabled:false);
            }
            var displacedScene=Frame(true);var applied=session.TryApplyAuthoring(session.Revision,build.RequirePlan(),settings,effects,displacedScene,"world",build.MaterialPrograms);
            if(!applied.Applied)throw new Exception("shadow apply: "+applied.Code);
            var moved=session.Capture(displacedScene.ToForwardFrameInput()).ColorRgba;var movedDepth=session.ReadDirectionalShadow("sunMap");
            long materialRevision=session.Revision;
            var materialRejected=job.TryApply(session,materialRevision,displacedScene,"world",settings,effects,c=>{var badGraph=new ShaderGraphBuilder();var badCompiler=GlslInputs.Vertex(badGraph,badGraph.Constant(0f));_=badCompiler.CompileVertex("void main(){gl_Position=vec4(position,1.0);}",0);return c.Forward("scene","world","view").Color;},RenderTargetProfile.WindowsLight);
            if(materialRejected.Applied||!materialRejected.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_VERTEX_POSITION_FORM")||session.Revision!=materialRevision||!session.Capture(displacedScene.ToForwardFrameInput()).ColorRgba.SequenceEqual(moved)||!session.ReadDirectionalShadow("sunMap").SequenceEqual(movedDepth))throw new Exception("invalid vertex material did not retain its accepted image and shadow");
            var fixedImage=session.Capture(Frame(false).ToForwardFrameInput()).ColorRgba;var fixedDepth=session.ReadDirectionalShadow("sunMap");
            var unshadowed=session.Capture(Frame(true,false).ToForwardFrameInput()).ColorRgba;
            var receiverOnly=session.Capture(Frame(true,false,false).ToForwardFrameInput()).ColorRgba;
            PngCapture.Write(Path.Combine(output,"displaced-shadow.png"),moved,256,192);PngCapture.Write(Path.Combine(output,"reference-shadow.png"),fixedImage,256,192);
            PngCapture.Write(Path.Combine(output,"no-shadow.png"),unshadowed,256,192);
            PngCapture.Write(Path.Combine(output,"receiver-only.png"),receiverOnly,256,192);
            File.WriteAllBytes(Path.Combine(output,"displaced-depth.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(movedDepth.AsSpan()).ToArray());
            File.WriteAllBytes(Path.Combine(output,"reference-depth.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(fixedDepth.AsSpan()).ToArray());
            int imageDiff=moved.Zip(fixedImage,(a,b)=>a==b?0:1).Sum(),depthDiff=movedDepth.Zip(fixedDepth,(a,b)=>a==b?0:1).Sum();
            int shadowPixels=Enumerable.Range(0,moved.Length/4).Count(i=>!moved.AsSpan(i*4,4).SequenceEqual(unshadowed.AsSpan(i*4,4)));
            int meshPixels=Enumerable.Range(0,moved.Length/4).Count(i=>!receiverOnly.AsSpan(i*4,4).SequenceEqual(unshadowed.AsSpan(i*4,4)));
            if(imageDiff!=0||depthDiff!=0)throw new Exception($"displaced mesh differs from equivalently translated mesh or shadow: image bytes={imageDiff}, depth texels={depthDiff}");
            if(shadowPixels==0)throw new Exception("caster has no visible shadow on the receiver");
            if(meshPixels==0)throw new Exception("displaced caster is not visible in the image");
            using(var stream=File.Create(Path.Combine(output,"image.json")))using(var writer=new Utf8JsonWriter(stream))
            {writer.WriteStartObject();writer.WriteBoolean("identicalImage",true);writer.WriteBoolean("identicalShadow",true);writer.WriteBoolean("materialRetainedOld",true);writer.WriteNumber("pixels",moved.Length/4);writer.WriteNumber("shadowTexels",movedDepth.Length);writer.WriteNumber("visibleShadowPixels",shadowPixels);writer.WriteNumber("visibleMeshPixels",meshPixels);writer.WriteEndObject();}
            var device=session.DeviceInfo;session.Dispose();var resources=session.Resources();
            using(var stream=File.Create(Path.Combine(output,"resources.json")))using(var writer=new Utf8JsonWriter(stream))
            {writer.WriteStartObject();writer.WriteNumber("live",resources.Live);writer.WriteNumber("allocationBytes",resources.AllocationBytes);writer.WriteEndObject();}
            if(resources.Live!=0||resources.AllocationBytes!=0)throw new Exception("GPU resources were not reclaimed");
            Console.WriteLine("passed: 48 numeric values, displaced mesh and shadow match reference; "+device);return 0;
        }
        catch(Exception e){File.WriteAllText(Path.Combine(output,"failure.txt"),e.ToString());Console.Error.WriteLine(e);return 1;}
    }
}
