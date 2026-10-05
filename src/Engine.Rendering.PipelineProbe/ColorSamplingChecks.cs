using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static ShaderProgram SamplingProgram(bool invalid=false,int component=0)
    {
        var b=new ShaderGraphBuilder();var uv=b.Input<ShaderFloat2>("uv");var coord=b.Add(uv,b.Uniform<ShaderFloat2>("offset"));
        if(invalid)coord=b.Divide(coord,b.Constant(Vector2.Zero));
        var lod=b.Uniform<ShaderFloat>("lod");var color=b.Sample(b.ColorBuffer("previous"),coord,b.Constant(0f));
        var texture=b.Sample(b.Texture2D("image"),coord,lod);var data=b.Sample(b.Texture2D("data",ShaderSemantic.None),coord,lod);
        var depth=b.SampleDepth(b.Depth2D("sceneDepth"),coord);
        var mixed=b.Multiply(b.Lerp(color,texture,b.Uniform<ShaderFloat>("weight")),data);
        var result=component switch{1=>texture,2=>b.Multiply(data,b.Constant(Vector4.One,ShaderSemantic.LinearColor)),3=>color,4=>b.Scale(b.Constant(Vector4.One,ShaderSemantic.LinearColor),depth),_=>b.Scale(mixed,b.Add(b.Constant(.5f),b.Multiply(depth,b.Constant(.5f))))};
        return b.Build("sampleColor",result);
    }
    private static ShaderProgram EncodedSamplingProgram()
    {var b=new ShaderGraphBuilder();var color=b.ColorBuffer("encoded",ShaderSemantic.SrgbColor);return b.Build("encodedCopy",b.Sample(color,b.Input<ShaderFloat2>("uv"),b.Constant(0f)));}
    private static PostShaderPackage CookSampling(string root,string output,string name,ShaderProgram program)
    {
        string ir=Path.Combine(output,name+".ir.json"),folder=Path.Combine(output,"cook-"+name);File.WriteAllText(ir,program.CanonicalJson,new UTF8Encoding(false));
        var saved=Console.Out;using var text=new StringWriter();int code;
        try{Console.SetOut(text);code=ShaderCommands.Run(["color","build","--graph",ir,"--output",folder,"--engine-root",root]);}finally{Console.SetOut(saved);}
        File.WriteAllText(Path.Combine(output,"cook-"+name+".json"),text.ToString(),new UTF8Encoding(false));Check("sampling-cook-"+name,code==0,text.ToString());return PostShaderPackage.Load(Path.Combine(folder,"package.json"));
    }
    private static Texture2DAsset SampleTexture(TextureColorSpace space,TextureFilter filter,TextureAddress address)
    {
        byte[] bytes=new byte[5*3*4];for(int i=0;i<15;i++){bytes[i*4]=(byte)(20+i*13);bytes[i*4+1]=(byte)(210-i*9);bytes[i*4+2]=(byte)(40+(i%5)*40);bytes[i*4+3]=(byte)(70+i*11);}
        return new(5,3,bytes,space,filter,address,true);
    }
    private static Dictionary<string,float[]> SamplingUniforms(Vector2 offset,float lod=.65f,float weight=.35f)=>new(){{"offset",[offset.X,offset.Y]},{"lod",[lod]},{"weight",[weight]}};
    private static ColorPipelinePlan SamplingPlan(PostShaderPackage package,ColorSampleBinding image,ColorSampleBinding data,Vector2 offset,TextureFilter filter=TextureFilter.Linear,TextureAddress address=TextureAddress.Repeat)
    {
        var b=new ColorPipelineBuilder();var samples=new Dictionary<string,ColorSampleBinding>{{"image",image},{"data",data},{"previous",ColorSampleBinding.Color(b.SceneColor,filter,address)},{"sceneDepth",ColorSampleBinding.Depth()}};
        var color=b.Shader("sample",b.SceneColor,package,SamplingUniforms(offset),samples:samples);return b.Build(b.ToneMap("encode",color));
    }
    private static void SamplingPlanCpuChecks(PostShaderPackage package,string output)
    {
        var texture=SampleTexture(TextureColorSpace.Srgb,TextureFilter.Linear,TextureAddress.Repeat);var data=SampleTexture(TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Repeat);
        string imagePath=Path.Combine(output,"sample-image.ftx2"),dataPath=Path.Combine(output,"sample-data.ftx2");File.WriteAllBytes(imagePath,ForwardTexturePayload.Encode(texture));File.WriteAllBytes(dataPath,ForwardTexturePayload.Encode(data));
        var image=ColorSampleBinding.TextureFile(imagePath);var values=ColorSampleBinding.TextureFile(dataPath);var plan=SamplingPlan(package,image,values,new(.17f,-.13f));
        string manifest=Path.Combine(output,"sample-plan.json");File.WriteAllText(manifest,ColorPipelineJson.Write(plan),new UTF8Encoding(false));
        Check("sampling-plan-roundtrip",ColorPipelineJson.Write(ColorPipelineJson.Load(manifest))==ColorPipelineJson.Write(plan),"Schema2 retains resource names, asset hashes, sampler policy and producer references.");
        var inspect=plan.Inspect();inspect[0].Samples[0]=inspect[0].Samples[0] with{Resource="bad"};Check("sampling-inspect-owned",plan.Inspect()[0].Samples.All(s=>s.Resource!="bad")&&plan.Inspect()[0].Samples.Length==4,"Sample inspection arrays cannot mutate the owned plan.");
        var b=new ColorPipelineBuilder();var samples=new Dictionary<string,ColorSampleBinding>{{"image",image},{"data",values},{"previous",ColorSampleBinding.Color(b.SceneColor)},{"sceneDepth",ColorSampleBinding.Depth()}};
        Reject("sampling-binding-missing",()=>b.Shader("missing",b.SceneColor,package,SamplingUniforms(Vector2.Zero)));
        samples["previous"]=ColorSampleBinding.Color(new ColorPipelineBuilder().SceneColor);Reject("sampling-binding-owner",()=>b.Shader("owner",b.SceneColor,package,SamplingUniforms(Vector2.Zero),samples:samples));samples["previous"]=ColorSampleBinding.Color(b.SceneColor);
        samples["data"]=image;Reject("sampling-binding-space",()=>b.Shader("space",b.SceneColor,package,SamplingUniforms(Vector2.Zero),samples:samples));samples["data"]=values;
        samples["sceneDepth"]=image;Reject("sampling-binding-kind",()=>b.Shader("kind",b.SceneColor,package,SamplingUniforms(Vector2.Zero),samples:samples));samples["sceneDepth"]=ColorSampleBinding.Depth();
        samples["extra"]=image;Reject("sampling-binding-extra",()=>b.Shader("extra",b.SceneColor,package,SamplingUniforms(Vector2.Zero),samples:samples));
        Reject("sampling-owned-texture-needs-manifest-reference",()=>ColorPipelineJson.Write(SamplingPlan(package,ColorSampleBinding.Texture(texture),values,Vector2.Zero)));
        string bad=Path.Combine(output,"bad-sample-plan.json");File.WriteAllText(bad,ColorPipelineJson.Write(plan).Replace(texture.ContentSha256,new string('0',64)));Reject("sampling-manifest-asset-identity",()=>ColorPipelineJson.Load(bad));
        File.WriteAllText(bad,ColorPipelineJson.Write(plan).Replace("\"schemaVersion\": 2","\"schemaVersion\": 1"));Reject("sampling-manifest-old-schema",()=>ColorPipelineJson.Load(bad));
        foreach(string name in new[]{"sampling","tint"})
        {
            string source=Path.Combine(output,"cook-"+name),folder=Path.Combine(output,"tampered-abi-"+name);Directory.CreateDirectory(folder);
            foreach(string file in Directory.EnumerateFiles(source))File.Copy(file,Path.Combine(folder,Path.GetFileName(file)));
            string fileName=Path.Combine(folder,"package.json");var abiManifest=JsonSerializer.Deserialize(File.ReadAllBytes(fileName),PostPackageJson.Default.PostShaderManifest)!;
            abiManifest=abiManifest with{BindingAbi=name=="sampling"?ColorShaderAuthoring.BindingAbi:ColorShaderAuthoring.SampledBindingAbi};abiManifest=abiManifest with{CacheKey=PostShaderPackage.ComputeKey(abiManifest)};
            File.WriteAllText(fileName,JsonSerializer.Serialize(abiManifest,PostPackageJson.Default.PostShaderManifest));Reject("sampling-manifest-abi-identity-"+name,()=>PostShaderPackage.Load(fileName));
        }
        var reserved=new ShaderGraphBuilder();var reservedProgram=reserved.Build("sampleResource0",reserved.Constant(Vector4.One,ShaderSemantic.LinearColor));Reject("sampling-wrapper-name-reserved",()=>ColorShaderAuthoring.Generate(reservedProgram));
        var strict=new ShaderGraphBuilder();strict.ColorBuffer("unused");var hidden=strict.Saturate(strict.Divide(strict.Constant(Vector4.One,ShaderSemantic.LinearColor),strict.Constant(Vector4.Zero)));var strictProgram=strict.Build("hiddenDivision",hidden);
        try{ShaderEvaluator.Evaluate(strictProgram,new Dictionary<string,Vector4>(),(_,_,_)=>Vector4.One);throw new RenderContractException("VERIFY_sampling-hidden-division");}
        catch(ShaderBuildException error){Check("sampling-hidden-division-strict",error.Diagnostic.Code=="SHADER_REFERENCE_NONFINITE","CPU reference matches the new GPU sticky invalid guard even when Saturate would hide zero division.");}
        var pure=new ShaderGraphBuilder();var pureProgram=pure.Build("pureHidden",pure.Saturate(pure.Divide(pure.Constant(Vector4.One,ShaderSemantic.LinearColor),pure.Constant(Vector4.Zero))));
        Check("sampling-pure-division-preserved",ShaderEvaluator.Evaluate(pureProgram,new Dictionary<string,Vector4>())==Vector4.One,"Existing resource-free CPU arithmetic semantics are preserved.");
    }
    private static Vector4 SampleBuffer(float[] buffer,int width,int height,Vector2 uv,TextureFilter filter,TextureAddress address)
    {
        float u=address==TextureAddress.Repeat?uv.X-MathF.Floor(uv.X):Math.Clamp(uv.X,0,1),v=address==TextureAddress.Repeat?uv.Y-MathF.Floor(uv.Y):Math.Clamp(uv.Y,0,1);
        int Index(int i,int extent)=>address==TextureAddress.Repeat?(i%extent+extent)%extent:Math.Clamp(i,0,extent-1);
        Vector4 At(int x,int y){int i=(Index(y,height)*width+Index(x,width))*4;return new(buffer[i],buffer[i+1],buffer[i+2],buffer[i+3]);}
        if(filter==TextureFilter.Nearest)return At((int)MathF.Floor(u*width),(int)MathF.Floor(v*height));
        float px=u*width-.5f,py=v*height-.5f;int x=(int)MathF.Floor(px),y=(int)MathF.Floor(py);return Vector4.Lerp(Vector4.Lerp(At(x,y),At(x+1,y),px-x),Vector4.Lerp(At(x,y+1),At(x+1,y+1),px-x),py-y);
    }
    private static void SamplingGpuChecks(ForwardShaderPaths paths,RenderPipelineShaderPaths effects,PostShaderPackage package,PostShaderPackage invalid,PostShaderPackage encoded,PipelineReport report,string output)
    {
        var settings=new RenderPipelineSettings(32,24,32,24);var input=SceneBuilderInput(report.BuildHash) with{Ui=[]};
        var parts=Enumerable.Range(1,4).Select(i=>CookSampling(Directory.GetCurrentDirectory(),output,"sampling-component-"+i,SamplingProgram(component:i))).ToArray();
        void Verify(string name,ColorPipelinePlan plan,Texture2DAsset texture,Texture2DAsset data,Vector2 offset,TextureFilter filter,TextureAddress address)
        {
            using var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=plan});var capture=renderer.CapturePipelineDevelopment(input);var hdr=renderer.ReadPipelineTensor("extracted");
            float[] Expected(Vector2 shift,float lod,float weight)
            {
                var expected=new float[hdr.Length];for(int y=0;y<24;y++)for(int x=0;x<32;x++)
                {
                    var uv=new Vector2((x+.5f)/32,(y+.5f)/24)+shift;int dx=Math.Min((int)(Math.Clamp(uv.X,0,1)*32),31),dy=Math.Min((int)(Math.Clamp(uv.Y,0,1)*24),23);
                    var value=Vector4.Lerp(SampleBuffer(hdr,32,24,uv,filter,address),texture.Sample(uv,lod),weight)*data.Sample(uv,lod)*(.5f+.5f*capture.Depth[dy*32+dx]);
                    int i=(y*32+x)*4;expected[i]=value.X;expected[i+1]=value.Y;expected[i+2]=value.Z;expected[i+3]=value.W;
                }return expected;
            }
            var expectedValues=Expected(offset,.65f,.35f);var actualValues=renderer.ReadPipelineTensor("user-color-sample");
            if(name=="linear-repeat")for(int component=1;component<=4;component++)
            {
                using var part=new ForwardRenderer(paths,settings,effects with{ColorPipeline=SamplingPlan(parts[component-1],ColorSampleBinding.Texture(texture),ColorSampleBinding.Texture(data),offset,filter,address)});
                part.CapturePipeline(input);var actual=part.ReadPipelineTensor("user-color-sample");var expected=new float[actual.Length];
                for(int y=0;y<24;y++)for(int x=0;x<32;x++)
                {
                    var uv=new Vector2((x+.5f)/32,(y+.5f)/24)+offset;int dx=Math.Min((int)(Math.Clamp(uv.X,0,1)*32),31),dy=Math.Min((int)(Math.Clamp(uv.Y,0,1)*24),23);
                    var value=component switch{1=>texture.Sample(uv,.65f),2=>data.Sample(uv,.65f),3=>SampleBuffer(hdr,32,24,uv,filter,address),_=>new Vector4(capture.Depth[dy*32+dx])};
                    int index=(y*32+x)*4;expected[index]=value.X;expected[index+1]=value.Y;expected[index+2]=value.Z;expected[index+3]=value.W;
                }
                File.WriteAllBytes(Path.Combine(output,"part-"+component+"-expected.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(expected.AsSpan()).ToArray());
                File.WriteAllBytes(Path.Combine(output,"part-"+component+"-actual.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(actual.AsSpan()).ToArray());
                Close("sampling-component-"+component,expected,actual);part.Dispose();report.Teardowns.Add(part.Resources());
            }
            File.WriteAllBytes(Path.Combine(output,"sampling-"+name+"-expected.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(expectedValues.AsSpan()).ToArray());
            File.WriteAllBytes(Path.Combine(output,"sampling-"+name+"-actual.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(actualValues.AsSpan()).ToArray());
            File.WriteAllBytes(Path.Combine(output,"sampling-"+name+"-hdr.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(hdr.AsSpan()).ToArray());
            File.WriteAllBytes(Path.Combine(output,"sampling-"+name+"-depth.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(capture.Depth.AsSpan()).ToArray());
            Close("sampling-gpu-"+name,expectedValues,actualValues);
            Check("sampling-graph-"+name,capture.Graph.Passes.Single(p=>p.Id=="user-sample").Accesses.Length==6&&capture.Graph.Resources.Count(r=>r.Imported&&r.Format is "RGBA8_SRGB" or "RGBA8_UNORM")==2,"All bound producer, texture, uniform and native depth resources are declared; repeated reads deduplicated.");
            long created=renderer.Resources().Created;renderer.SetColorUniforms("user-sample",SamplingUniforms(new(-.09f,.12f),1.25f,.8f));renderer.CapturePipeline(input);
            Close("sampling-update-"+name,Expected(new(-.09f,.12f),1.25f,.8f),renderer.ReadPipelineTensor("user-color-sample"));
            Check("sampling-update-metadata-"+name,renderer.Resources().Created==created,"Uniform prefix updates leave owned dimensions/filter/address metadata intact without native creation.");
            SaveCompositionCapture("sampling-"+name,renderer.CapturePipeline(input),report,output);renderer.Dispose();Check("sampling-dispose-"+name,renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0,"All sampled images, extra layouts/sets, pipelines and buffers reclaimed.");report.Teardowns.Add(renderer.Resources());
        }
        var linear=SampleTexture(TextureColorSpace.Srgb,TextureFilter.Linear,TextureAddress.Repeat);var linearData=SampleTexture(TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Repeat);
        Verify("linear-repeat",ColorPipelineJson.Load(Path.Combine(output,"sample-plan.json")),linear,linearData,new(.17f,-.13f),TextureFilter.Linear,TextureAddress.Repeat);
        var nearest=SampleTexture(TextureColorSpace.Srgb,TextureFilter.Nearest,TextureAddress.Clamp);var nearestData=SampleTexture(TextureColorSpace.Data,TextureFilter.Nearest,TextureAddress.Clamp);
        Verify("nearest-clamp",SamplingPlan(package,ColorSampleBinding.Texture(nearest),ColorSampleBinding.Texture(nearestData),new(-.7f,1.2f),TextureFilter.Nearest,TextureAddress.Clamp),nearest,nearestData,new(-.7f,1.2f),TextureFilter.Nearest,TextureAddress.Clamp);
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=SamplingPlan(package,ColorSampleBinding.Texture(linear),ColorSampleBinding.Texture(linearData),new(float.MaxValue,-float.MaxValue))}))
        {renderer.CapturePipelineDevelopment(input);Check("sampling-extreme-finite-uv",renderer.ReadPipelineTensor("user-color-sample").All(float.IsFinite),"Clamp/repeat precedes integer coordinates, including huge finite UV.");renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
        var b=new ColorPipelineBuilder();var tone=b.ToneMap("tone",b.SceneColor);var copy=b.Shader("copy",tone,encoded,samples:new Dictionary<string,ColorSampleBinding>{{"encoded",ColorSampleBinding.Color(tone)}});
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=b.Build(copy)}))
        {renderer.CapturePipeline(input);Close("sampling-encoded-color-no-decode",renderer.ReadPipelineTensor("user-color-tone"),renderer.ReadPipelineTensor("user-color-copy"));renderer.SetColorUniforms("user-copy",new Dictionary<string,float[]>());renderer.CapturePipeline(input);Close("sampling-zero-uniform-metadata",renderer.ReadPipelineTensor("user-color-tone"),renderer.ReadPipelineTensor("user-color-copy"));renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
        using(var session=new PipelineDevelopmentSession(paths,settings,effects))
        {
            var before=session.Capture(input);var bad=SamplingPlan(invalid,ColorSampleBinding.Texture(linear),ColorSampleBinding.Texture(linearData),Vector2.Zero);var rejected=session.TryApply(session.Revision,settings,effects with{ColorPipeline=bad},input);
            Check("sampling-nonfinite-candidate",!rejected.Applied&&rejected.CandidateTeardown?.Live==0&&rejected.CandidateTeardown.AllocationBytes==0,"Derived nonfinite UV is rejected after safe sampling guard; partial candidate native resources reclaimed.");
            Check("sampling-failure-retains",session.Capture(input).ColorRgba.SequenceEqual(before.ColorRgba),"Rejected sampled candidate preserves valid renderer.");if(rejected.CandidateTeardown is {} failed)report.Teardowns.Add(failed);session.Dispose();report.Teardowns.Add(session.Resources());
        }
    }
}
