using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int InterpolationWidth=65,InterpolationHeight=49;
    private const float InterpolationBias=1f/128;
    private static int ShadowInterpolationRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool gpu=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not ("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            ShadowInterpolationCpu();
            if(gpu){using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));ShadowInterpolationGpu(cooker,options["--shaders"],output,report);report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }

    private static void ShadowInterpolationCpu()
    {
        var sun=RenderLight.Directional("sun",new(0,0,-1),Vector3.One,2,true);
        var legacy=new RenderDirectionalShadow("sunMap","scene",sun,Matrix4x4.Identity,65,.001f,1);
        const string oldJson="{\"schemaVersion\":1,\"id\":\"sunMap\",\"sceneId\":\"scene\",\"lightId\":\"sun\",\"directionToLight\":[0,0,-1],\"viewProjection\":[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1],\"size\":65,\"depthBias\":0.001,\"pcfRadius\":1}";
        Check("shadow-interpolation-legacy-json-hash",legacy.Filter==RenderShadowFilter.Nearest&&legacy.ToJson()==oldJson&&legacy.ContentSha256==Hash(Encoding.UTF8.GetBytes("render-directional-shadow-v1\n"+oldJson)),"Default Nearest preserves the original schema1 canonical declaration and its versioned content hash byte for byte.");
        var interpolated=legacy.WithFilter(RenderShadowFilter.Interpolated);
        var restored=RenderDirectionalShadow.ParseJson(interpolated.ToJson());
        Check("shadow-interpolation-owned-filter",restored.Filter==RenderShadowFilter.Interpolated&&restored.ContentSha256==interpolated.ContentSha256&&restored.ViewProjection==legacy.ViewProjection&&restored.Size==legacy.Size&&restored.DepthBias==legacy.DepthBias&&restored.PcfRadius==legacy.PcfRadius&&interpolated.ContentSha256!=legacy.ContentSha256,"A changed comparison filter is explicit owned identity; all projection and sampling values are retained.");
        var changed=interpolated.WithProjection(Matrix4x4.CreateTranslation(.1f,0,0),.002f,0);
        Check("shadow-interpolation-value-layout",changed.Filter==RenderShadowFilter.Interpolated&&interpolated.HasSameLayout(changed)&&!interpolated.HasSameLayout(legacy),"Projection/bias/radius values preserve the filter; filter changes require a replacement Cook product.");
        VolumeFogReject("shadow-interpolation-invalid-owner-filter",()=>legacy.WithFilter((RenderShadowFilter)99),"RENDER_SHADOW_FILTER");
        VolumeFogReject("shadow-interpolation-invalid-graph-filter",()=>new ShaderGraphBuilder().ShadowMap2D("depth",(RenderShadowFilter)99),"SHADER_SHADOW_FILTER");

        // This is the exact old public Color graph accepted in 10.66 cook-0008.
        // Recorded product hashes are immutable evidence, rather than the new generator's own expectation.
        var old=new ShaderGraphBuilder();var depth=old.Depth2D("sceneDepth");var map=old.ShadowMap2D("sunDepth");
        var uv=old.Input<ShaderFloat2>("uv");var incoming=old.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        var position=RenderViewShader.Reconstruct(old,uv,old.SampleDepth(depth,uv));var visibility=old.ShadowVisibility(map,position.WorldPosition);
        old.EnsureNative(new("materialShadowPost",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("color",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("visibility",ShaderValueType.Float)],"float4(color.rgb*lerp(1.0,visibility,0.125),color.a)",[ShaderStage.Compute],["float32"]));
        var program=old.Build("materialShadowPostMain",old.Call<ShaderFloat4>("materialShadowPost",null,ShaderValue.From(incoming),ShaderValue.From(visibility)));
        var generated=ShaderCompiler.Generate(program,bindingAbi:ColorShaderAuthoring.AbiFor(program));
        Check("shadow-interpolation-legacy-ir-source",generated.Success&&program.IrSha256=="365d8c4c1601b17e5e5f6e28dcc2a5363acfe347b9965fd6b812f3b25b916311"&&Hash(Encoding.UTF8.GetBytes(ColorShaderAuthoring.Wrap(program,generated)))=="3a7a9a4c35f52b10a0ee55bc943ceb6e8595ce6a06862109540ce8c834352dc5","The default graph retains the prior accepted IR17 hash and full wrapped nearest-PCF source hash; no broad oracle or threshold was changed.");

        var material=new RenderShaderBuilder(RenderShaderKind.Material);var handle=material.Shadow("sunDepth",interpolated);var surface=material.MaterialSurface();
        var definition=material.BuildSurface("interpolatedMaterial",surface with{Emission=material.Graph.Scale(material.Graph.Constant(Vector3.One,ShaderSemantic.LinearColor),material.Graph.ShadowVisibility(handle,material.Graph.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition)))});
        Check("shadow-interpolation-typed-kind",handle.Filter==RenderShadowFilter.Interpolated&&RenderShadowSampling.RequiresInterpolated(definition.Program)&&ShaderProgram.ParseJson(definition.Program.CanonicalJson).IrSha256==definition.Program.IrSha256,"The Shader resource carries the declared filter and canonical IR restores it explicitly.");
        VolumeFogReject("shadow-interpolation-material-kind-mismatch",()=>MaterialShaderAuthoring.ValidateBinding(definition.Program,definition.MaterialBinding("material").WithShadows(new Dictionary<string,RenderDirectionalShadow>{{"sunDepth",legacy}})),"MATERIAL_SHADOW_KIND");
        var lighting=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);var lm=lighting.Shadow("sunDepth",interpolated);
        var lightingDefinition=lighting.BuildRadiance("interpolationLighting",lighting.Graph.Scale(lighting.Graph.Constant(Vector3.One,ShaderSemantic.LinearColor),lighting.Graph.ShadowVisibility(lm,lighting.Pixel.WorldPosition)),false);
        VolumeFogReject("shadow-interpolation-gbuffer-kind-mismatch",()=>lightingDefinition.WithShadows(new Dictionary<string,RenderDirectionalShadow>{{"sunDepth",legacy}}),"GBUFFER_LIGHTING_SHADOW_KIND");
        Check("shadow-interpolation-catalog-bounded",Encoding.UTF8.GetByteCount(ShaderCommands.AuthoringCatalogJson())<32768&&RenderingAuthoringCatalog.Get("material.directional-shadow").ResourceKinds.Contains(RenderShadowSampling.InterpolatedKind),"Discovery names the new comparison contract inside the unchanged catalog byte limit.");
        var cascaded=new RenderDirectionalShadow("maps","scene",sun,Matrix4x4.Identity,[new("near",Matrix4x4.Identity,32,.1f,2),new("far",Matrix4x4.Identity,64,2,8)],.1f).WithFilter(RenderShadowFilter.Interpolated);
        var fitCamera=ForwardCamera.Create(new(4,3,6),Vector3.Zero,new(5,9,4),Vector3.Zero);
        Check("shadow-interpolation-cascade-owned-values",RenderDirectionalShadow.ParseJson(cascaded.ToJson()).Filter==RenderShadowFilter.Interpolated&&cascaded.WithCascades(cascaded.SelectionView,cascaded.Cascades).Filter==RenderShadowFilter.Interpolated&&cascaded.Refit(fitCamera).Filter==RenderShadowFilter.Interpolated&&!cascaded.HasSameLayout(cascaded.WithFilter(RenderShadowFilter.Nearest)),"Cascade parse, explicit values and valid perspective-Camera refit preserve the filter; layouts reject a mode change.");

        float result=InterpolationNaiveMap(Matrix4x4.Identity,2,0,0,new(0,0,.9f),(x,y)=>x==0&&y==0?0:1);
        Check("shadow-interpolation-comparisons-not-depth",MathF.Abs(result-.75f)<1e-7f&&result!=0,"The independent oracle interpolates four binary comparisons (.75), whereas comparing the bilinear depth (.75) against receiver .9 gives zero.");
    }

    private static RenderSceneFrame InterpolationScene(string hash,RenderShaderDefinition? shader,float shift=0,bool caster=true)
    {
        var b=new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("quad",0));var template=Input(hash).Scene.Materials[0];
        b.AddMaterial(template with{Id="receiver",ProgramBinding=shader?.MaterialBinding("interpolationMaterial")});b.AddMaterial(template with{Id="caster",ProgramBinding=null});
        // Forward HDR is RGBA32F. Align the receiver's projected vertices to exact
        // viewport coordinates (x=6.5/58.5, y=5/44), so fixed subpixel rasterization
        // does not perturb its interpolated WorldPosition relative to the oracle.
        b.AddInstance("receiver","quad","receiver",Matrix4x4.CreateScale(1.6f,78f/InterpolationHeight,1)*Matrix4x4.CreateTranslation(0,0,.25f),1,false);
        b.AddInstance("caster","quad","caster",Matrix4x4.CreateScale(.4f,.4f,1)*Matrix4x4.CreateTranslation(shift,0,.5f),2,caster);
        return b.AddCamera("view",ForwardCamera.Patch).BuildFrame(Input(hash).Binding,"view",shadowEnabled:false);
    }
    private static readonly Vector3[] InterpolationSpecialPoints=[
        new(-1,0,.25f),new(1,0,.25f),new(-1.00001f,0,.25f),new(.99999f,0,.25f),
        new(0,-1,.25f),new(0,1,.25f),new(0,0,.4921875f),new(0,0,.4920875f),new(0,0,.4922875f),
        new(-.18751f,0,.25f),new(-.1875f,0,.25f),new(-.18749f,0,.25f),
        new(-.21875f,0,.25f),new(-.15625f,0,.25f),new(-.99f,0,.25f),new(-.999f,0,.25f),
        new(0,0,-.201f),new(0,0,3.901f),new(.05f,0,.62f),new(.05f,0,.48f),
        new(.05f,0,.61999f),new(.05f,0,.62001f),new(.05f,0,.47999f),new(.05f,0,.48001f)];
    private static Vector3 InterpolationPoint(int x,int y,bool cascades)
    {
        if(y==0&&x<InterpolationSpecialPoints.Length)return InterpolationSpecialPoints[x];
        float px=(x+.5f)/InterpolationWidth*2.4f-1.2f,py=(y+.5f)/InterpolationHeight*2.4f-1.2f;
        return new(px,py,cascades?.55f+.35f*px:.25f);
    }
    private static ShaderExpr<ShaderFloat3> InterpolationPointShader(ShaderGraphBuilder g,ShaderExpr<ShaderFloat2> uv,bool cascades)
    {
        string points="float3(uv.x*2.4-1.2,uv.y*2.4-1.2,"+(cascades?".55+.35*(uv.x*2.4-1.2)":".25")+")";
        g.EnsureNative(new("interpolationPoint",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[new("uv",ShaderValueType.Float2)],points,[ShaderStage.Compute],["float32"]));
        g.EnsureNative(new("interpolationU",ShaderValueType.Float,ShaderSemantic.None,[new("uv",ShaderValueType.Float2)],"uv.x",[ShaderStage.Compute],["float32"]));
        g.EnsureNative(new("interpolationV",ShaderValueType.Float,ShaderSemantic.None,[new("uv",ShaderValueType.Float2)],"uv.y",[ShaderStage.Compute],["float32"]));
        var ordinary=g.Call<ShaderFloat3>("interpolationPoint",null,ShaderValue.From(uv));
        var u=g.Call<ShaderFloat>("interpolationU",null,ShaderValue.From(uv));var v=g.Call<ShaderFloat>("interpolationV",null,ShaderValue.From(uv));
        var special=ordinary;
        for(int i=InterpolationSpecialPoints.Length-1;i>=0;i--)
            special=g.Select(g.Less(u,g.Constant((i+1f)/InterpolationWidth)),g.Constant(InterpolationSpecialPoints[i],ShaderSemantic.WorldPosition),special);
        return g.Select(g.Less(v,g.Constant(1f/InterpolationHeight)),special,ordinary);
    }

    private static void ShadowInterpolationGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(InterpolationWidth,InterpolationHeight,InterpolationWidth,InterpolationHeight);var job=new RenderAuthoringJob(cooker);using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        var sun=RenderLight.Directional("sun",Vector3.UnitZ,Vector3.One,1,true);
        foreach(bool cascades in new[]{false,true})foreach(int radius in new[]{0,1})
        {
            string mode=(cascades?"cascade":"single")+"-r"+radius;RenderDirectionalShadow? declaration=null;RenderShaderDefinition? material=null;string witnessId="";
            var built=job.Build(c=>
            {
                var maps=Enumerable.Range(0,3).Select(i=>new RenderShadowCascade("split"+i,Matrix4x4.CreateScale(1f/(1+i*.4f),1f/(1+i*.4f),-1)*Matrix4x4.CreateTranslation(0,0,1),32+i*16,i==0?.1f:CascadeEnds[i-1],CascadeEnds[i],InterpolationBias,radius)).ToArray();
                declaration=c.DirectionalShadow((cascades?new RenderDirectionalShadow("interpolationMap","world",sun,ForwardCamera.Patch,maps,.25f):new RenderDirectionalShadow("interpolationMap","world",sun,ShadowProjection,32,InterpolationBias,radius)).WithFilter(RenderShadowFilter.Interpolated));
                material=ShadowMaterial(declaration,new([sun]),true);c.Material("interpolationMaterial",material);var view=c.Forward("geometry","world","view");
                var compute=new RenderShaderBuilder(RenderShaderKind.Compute);var cg=compute.Graph;var cuv=cg.Input<ShaderFloat2>("uv");var cm=compute.Shadow("sunDepth",declaration);var cv=cg.ShadowVisibility(cm,InterpolationPointShader(cg,cuv,cascades));
                var witness=c.Resources.StorageBuffer("interpolation-witness",RenderBufferExtent.Render);witnessId=witness.ResourceId;
                c.Compute("interpolation-witness",witness,compute.Build("interpolationCompute",cg.Compose(cg.Broadcast(cv),cg.Constant(1f))));
                var color=new RenderShaderBuilder(RenderShaderKind.Color);var g=color.Graph;var uv=g.Input<ShaderFloat2>("uv");var sm=color.Shadow("sunDepth",declaration);var visibility=g.ShadowVisibility(sm,InterpolationPointShader(g,uv,cascades));
                var previous=g.Sample(color.Buffer("witness",witness,TextureFilter.Nearest),uv,g.Constant(0f));var incoming=g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
                g.EnsureNative(new("interpolationChannels",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("visibility",ShaderValueType.Float),new("witness",ShaderValueType.Float4),new("incoming",ShaderValueType.Float4,ShaderSemantic.LinearColor)],"float4(visibility,witness.r,incoming.r,1)",[ShaderStage.Compute],["float32"]));
                return c.Color("interpolation-color",view.Color,color.Build("interpolationColor",g.Call<ShaderFloat4>("interpolationChannels",null,ShaderValue.From(visibility),ShaderValue.From(previous),ShaderValue.From(incoming))));
            },RenderTargetProfile.WindowsLight,session.Capabilities);
            Check("shadow-interpolation-build-"+mode,built.Succeeded,string.Join(';',built.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var initial=InterpolationScene(report.BuildHash,material);var applied=session.TryApplyAuthoring(session.Revision,built.RequirePlan(),settings,effects,initial,"world",built.MaterialPrograms);
            Check("shadow-interpolation-apply-"+mode,applied.Applied,applied.Code??"Applied");if(applied.PreviousTeardown is{} old)report.Teardowns.Add(old);
            foreach(float shift in new[]{0f,-.9f})
            {
                var scene=InterpolationScene(report.BuildHash,material,shift);var frame=session.Capture(scene.ToForwardFrameInput());var actual=session.ReadPipelineTensor(built.RequirePlan().Passes.Single(p=>p.Id=="user-interpolation-color").Output);var compute=session.ReadPipelineTensor(witnessId);
                float maximum=0,materialMax=0,materialWorstExpected=0,materialWorstActual=0;int partial=0,different=0,borders=0,materialWorstX=0,materialWorstY=0;
                for(int y=0;y<InterpolationHeight;y++)for(int x=0;x<InterpolationWidth;x++)
                {
                    var p=InterpolationPoint(x,y,cascades);float expected=InterpolationVisibility(declaration!,p,shift,true,true),nearest=InterpolationVisibility(declaration!,p,shift,true,false);int offset=(y*InterpolationWidth+x)*4;
                    maximum=MathF.Max(maximum,MathF.Abs(actual[offset]-expected));maximum=MathF.Max(maximum,MathF.Abs(actual[offset+1]-expected));maximum=MathF.Max(maximum,MathF.Abs(compute[offset]-expected));maximum=MathF.Max(maximum,MathF.Abs(actual[offset+3]-1));
                    if(expected>0&&expected<1)partial++;if(MathF.Abs(expected-nearest)>.01f)different++;if(y==0&&x<6&&expected>0&&expected<1)borders++;
                    var world=new Vector3((x+.5f)/InterpolationWidth*2-1,(y+.5f)/InterpolationHeight*2-1,.25f);
                    if(MathF.Abs(world.X)<.79f&&MathF.Abs(world.Y)<.79f)
                    {
                        float expectedMaterial=InterpolationVisibility(declaration!,world,shift,true,true),error=MathF.Abs(actual[offset+2]-expectedMaterial);
                        if(error>materialMax){materialMax=error;materialWorstExpected=expectedMaterial;materialWorstActual=actual[offset+2];materialWorstX=x;materialWorstY=y;}
                    }
                }
                Check("shadow-interpolation-naive-color-compute-"+mode+"-"+shift,maximum<.00008f&&partial>0&&different>0,"Independent brute four comparisons per PCF tap match public Color + Compute, including fractional texels, bias ties, half-open borders and cascade blend. Max="+maximum+"; partial="+partial+"; differsFromNearest="+different+".");
                Check("shadow-interpolation-material-"+mode+"-"+shift,materialMax<.00008f,"RGBA32F Fragment Material visibility matches the independent projected-caster oracle on a viewport-aligned receiver; max="+materialMax+" at ("+materialWorstX+","+materialWorstY+"); expected="+materialWorstExpected+", actual="+materialWorstActual+".");
                if(!cascades&&shift==0)
                {
                    float left=actual[9*4],middle=actual[10*4],right=actual[11*4];
                    Check("shadow-interpolation-texel-seam-continuity-"+radius,MathF.Abs(right-left)<.001f&&MathF.Abs(middle-left)<.001f&&middle>0&&middle<1,"Crossing an integer uv*size texel boundary remains continuous; left="+left+", center="+middle+", right="+right+".");
                    Check("shadow-interpolation-gpu-bias-tie-"+radius,actual[6*4]==1&&actual[7*4]==0&&actual[8*4]==1,"An exact binary-float depth-bias tie is lit (<=); receivers on either side give the independently expected binary comparisons.");
                }
                var maps=session.InspectDirectionalShadows();
                Check("shadow-interpolation-one-owner-"+mode+"-"+shift,maps.Length==declaration!.CascadeCount&&frame.Graph.Resources.Count(r=>maps.Any(m=>m.ResourceId==r.Id))==maps.Length&&maps.All(m=>frame.Graph.Passes.Count(p=>p.Accesses.Any(a=>a.ResourceId==m.ResourceId&&a.Access=="depth-write"))==1),"Material and general Color/Compute share each exact map; no duplicate depth producer.");
                if(!cascades&&shift<0)Check("shadow-interpolation-gpu-border-"+radius,borders>0,"The caster intersects the lower map border; outside comparison taps contribute lit weight rather than clamped depth.");
            }
            var exactScene=InterpolationScene(report.BuildHash,material);var exact=session.Capture(exactScene.ToForwardFrameInput());var exactWitness=session.ReadPipelineTensor(witnessId);var payload=job.SaveCurrent(session);var owned=DevelopmentPipelinePackage.Load(payload);
            Check("shadow-interpolation-owned-closure-"+mode,owned.MaterialPrograms!.DeclaredShadows[declaration!.Id].Filter==RenderShadowFilter.Interpolated&&owned.ColorPipeline!.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ShadowProducer is not null).All(s=>s.ShadowProducer!.Filter==RenderShadowFilter.Interpolated)&&payload.Length<=DevelopmentPipelinePackage.MaximumBytes,"Material, general consumers and the complete owned pipeline preserve the explicit filter inside the unchanged DPV budget.");
            using(var cold=owned.CreateRenderer())
            {
                var coldFrame=cold.CaptureComposition(InterpolationScene(report.BuildHash,null),"world");
                Check("shadow-interpolation-owned-cold-"+mode,coldFrame.ColorRgba.SequenceEqual(exact.ColorRgba)&&cold.ReadPipelineTensor(witnessId).SequenceEqual(exactWitness),"Compiler-free owned reconstruction reproduces all final pixels and numerical comparison results exactly.");cold.Dispose();report.Teardowns.Add(cold.Resources());
            }
            long revision=session.Revision,submitted=session.Resources().SubmittedSerial;
            VolumeFogReject("shadow-interpolation-live-filter-change-"+mode,()=>job.SetDirectionalShadowValues(session,revision,declaration.WithFilter(RenderShadowFilter.Nearest)),"RENDER_SHADOW_VALUES_LAYOUT");
            Check("shadow-interpolation-rejected-values-retain-"+mode,session.Revision==revision&&session.Resources().SubmittedSerial==submitted&&session.ReadPipelineTensor(witnessId).SequenceEqual(exactWitness),"A filter change is rejected before submission; old revision and successful numerical output remain intact.");
            _=session.Draw(exactScene.ToForwardFrameInput());Check("shadow-interpolation-no-normal-transfer-"+mode,session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Filtering remains on GPU; ordinary Draw adds no image readback.");
            File.WriteAllBytes(Path.Combine(output,mode+".dpv"),payload);
        }
        session.Dispose();report.Teardowns.Add(session.Resources());Check("shadow-interpolation-native-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0&&t.Created==t.Destroyed),"Every accepted, replaced and cold owner reclaims its native maps, descriptors and buffers.");
    }

    // Intentionally naive: four independent binary depth comparisons for each
    // 1x1/3x3 tap, then bilinear interpolation. Do not copy optimized combined weights.
    private static float InterpolationNaiveMap(Matrix4x4 projection,int size,int radius,float bias,Vector3 world,Func<int,int,float> depth,bool interpolated=true)
    {
        var clip=Vector4.Transform(new Vector4(world,1),projection);float u=clip.X/clip.W*.5f+.5f,v=clip.Y/clip.W*.5f+.5f,z=clip.Z/clip.W;
        if(u<0||u>=1||v<0||v>=1||z<0||z>1)return 1;
        float Compare(int x,int y)=>x<0||y<0||x>=size||y>=size||z-bias<=depth(x,y)?1:0;
        float sum=0;int taps=0;
        for(int dy=-radius;dy<=radius;dy++)for(int dx=-radius;dx<=radius;dx++)
        {
            taps++;
            if(!interpolated){sum+=Compare((int)MathF.Floor(u*size)+dx,(int)MathF.Floor(v*size)+dy);continue;}
            float tx=u*size-.5f+dx,ty=v*size-.5f+dy;int x0=(int)MathF.Floor(tx),y0=(int)MathF.Floor(ty);float fx=tx-x0,fy=ty-y0;
            float lower=Compare(x0,y0)*(1-fx)+Compare(x0+1,y0)*fx,upper=Compare(x0,y0+1)*(1-fx)+Compare(x0+1,y0+1)*fx;
            sum+=lower*(1-fy)+upper*fy;
        }
        return sum/taps;
    }
    private static float InterpolationVisibility(RenderDirectionalShadow shadow,Vector3 world,float shift,bool caster,bool interpolated)
    {
        float Sample(int index)
        {
            var map=shadow.Cascades[index];var projection=map.ViewProjection;
            float Depth(int x,int y)
            {
                if(!caster)return 1;
                float wx=(2f*(x+.5f)/map.Size-1-projection.M41)/projection.M11,wy=(2f*(y+.5f)/map.Size-1-projection.M42)/projection.M22;
                return MathF.Abs(wx-shift)<.2f&&MathF.Abs(wy)<.2f?.5f:1;
            }
            return InterpolationNaiveMap(projection,map.Size,map.PcfRadius,map.DepthBias,world,Depth,interpolated);
        }
        if(!shadow.IsCascaded)return Sample(0);
        var plane=shadow.ViewDepthPlane;float depth=world.X*plane.X+world.Y*plane.Y+world.Z*plane.Z+plane.W;var maps=shadow.Cascades;
        if(depth<maps[0].NearDepth||depth>maps[^1].FarDepth)return 1;
        for(int i=0;i+1<maps.Length;i++)
        {
            float width=shadow.BlendFraction*MathF.Min(maps[i].FarDepth-maps[i].NearDepth,maps[i+1].FarDepth-maps[i+1].NearDepth),start=maps[i].FarDepth-width*.5f;
            if(width>0&&depth>=start&&depth<=start+width){float t=(depth-start)/width;return Sample(i)*(1-t)+Sample(i+1)*t;}
        }
        int selected=0;while(selected+1<maps.Length&&depth>=maps[selected].FarDepth)selected++;return Sample(selected);
    }
}
