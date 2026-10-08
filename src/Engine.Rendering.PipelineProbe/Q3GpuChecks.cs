using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed record Q3DetailPoint(Vector3 World, float Coverage, Vector2 Flow, float Time, float Footprint);
    private static readonly Q3DetailPoint[] Q3DetailPoints =
    [
        new(new(.031f,0,.147f),0,Vector2.Zero,.25f,.002f),
        new(new(.031f,0,.147f),1,Vector2.Zero,.25f,.002f),
        new(new(.231f,0,.447f),.2f,Vector2.Zero,.25f,.002f),
        new(new(.231f,0,.447f),.7f,Vector2.Zero,.25f,.002f),
        new(new(.631f,0,.347f),.6f,Vector2.Zero,.25f,.002f),
        new(new(.631f,0,.347f),.6f,new(2.5f,.5f),.25f,.002f),
        new(new(.631f,0,.347f),.6f,new(2.5f,.5f),1.25f,.002f),
        new(new(.631f,0,.347f),.6f,new(-2f,.5f),1.25f,.002f),
        new(new(.041f,0,.247f),.6f,new(1.5f,.25f),.75f,.002f),
        new(new(1.341f,0,2.247f),.6f,new(1.5f,.25f),.75f,.002f),
        new(new(.041f,0,.247f),.6f,new(1.5f,.25f),.75f,8),
        new(new(1.341f,0,2.247f),.6f,new(1.5f,.25f),.75f,8),
        new(new(-.241f,0,-.447f),.35f,new(-.5f,2),3.99f,.04f),
        new(new(-.241f,0,-.447f),.35f,new(-.5f,2),4.01f,.04f),
        new(new(2.131f,0,-1.147f),.8f,new(.25f,-2),.75f,.12f),
        new(new(2.131f,0,-1.147f),.8f,new(.25f,-2),.75f,.4f)
    ];

    /// <summary>A small numerical Q3 fixture. It compares public texture/detail sampling with an independent CPU
    /// sampler, and uses an exactly one-texel banded flow to separate foam transport from ground wetness.
    /// It deliberately does not certify a complete FFT ocean, conserved fluid, physical breaking or transparent spray.</summary>
    private static int FoamDetailGpuRun(string[] args)
    {
        var options = new Dictionary<string,string>(StringComparer.Ordinal);
        for (int i=0;i<args.Length;i++)
            if(i+1>=args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i],args[++i]))return 2;
        if(options.Count!=3)return 2;
        string output=Path.GetFullPath(options["--output"]);
        if(Directory.Exists(output)||File.Exists(output))return 2;
        Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            var texture=FoamDetailTexture.Create(128,0x51f15e5du);
            var detailOptions=new WaterFoamDetailOptions();
            SelectQ3ContrastPoints(texture,detailOptions);
            File.WriteAllBytes(Path.Combine(output,"detail.ftx"),ForwardTexturePayload.Encode(texture.Texture));
            var coastOptions=new WaterCoastOptions
            {
                ExportFlowField=true,WettingRate=4,DryingRate=.2f,
                Foam=new(){Resolution=16,Size=new(8),MaximumFlowSpeed=5,ProductionRate=2,DecayRate=.5f,Boundary=WaterFoamBoundary.Repeat}
            };
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
            var job=new RenderAuthoringJob(cooker);string shaders=options["--shaders"];
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),
                Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
            var settings=new RenderPipelineSettings(16,16,16,16);
            var inputScene=Input(report.BuildHash).Scene;var material=inputScene.Materials[0];
            var scene=new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddMaterial(material)
                .AddInstance("q3-test","quad",material.Id,Matrix4x4.Identity,1,false).AddCamera("view",ForwardCamera.Patch)
                .BuildFrame(Input(report.BuildHash).Binding,"view",shadowEnabled:false);
            var input=scene.ToForwardFrameInput();
            WaterCoastComposition? coast=null;RenderStorageBuffer? detailField=null,flowReadField=null;RenderShaderDefinition? detailDefinition=null;
            RenderColor Compose(RenderAuthoringComposer c)
            {
                var view=c.Forward("scene","world","view");
                coast=WaterFoamAuthoring.BuildCoast(c,"q3",(b,uv,world)=>
                {
                    var g=b.Graph;
                    g.EnsureNative(new("q3StripeSource",ShaderValueType.Float,ShaderSemantic.None,
                        [new("uv",ShaderValueType.Float2),new("time",ShaderValueType.Float)],
                        "(time<0.1&&uv.x>=0.375&&uv.x<0.625?1.0:0.0)",[ShaderStage.Compute],["float32"]));
                    return g.Call<ShaderFloat>("q3StripeSource",null,ShaderValue.From(uv),ShaderValue.From(b.RequireParameter<ShaderFloat>("waterFoamTime").Expression));
                },(b,uv,world)=>
                {
                    var g=b.Graph;
                    g.EnsureNative(new("q3GroundContact",ShaderValueType.Float,ShaderSemantic.None,[new("uv",ShaderValueType.Float2)],
                        "(uv.x<0.5?1.0:0.0)",[ShaderStage.Compute],["float32"]));
                    return g.Call<ShaderFloat>("q3GroundContact",null,ShaderValue.From(uv));
                },coastOptions,0,(b,uv,world)=>
                {
                    var g=b.Graph;
                    g.EnsureNative(new("q3BandedFlow",ShaderValueType.Float2,ShaderSemantic.None,
                        [new("uv",ShaderValueType.Float2),new("time",ShaderValueType.Float)],
                        "float2((uv.y<0.5?5.0:-5.0)*(time<0.5?1.0:-1.0),0.0)",[ShaderStage.Compute],["float32"]));
                    return g.Call<ShaderFloat2>("q3BandedFlow",null,ShaderValue.From(uv),ShaderValue.From(b.RequireParameter<ShaderFloat>("waterFoamTime").Expression));
                });
                flowReadField=c.Resources.StorageBuffer("q3-flow-read",new(16,16));
                var flowReader=new RenderShaderBuilder(RenderShaderKind.Compute);var fg=flowReader.Graph;
                fg.EnsureNative(new("q3FlowReaderWorld",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[new("uv",ShaderValueType.Float2)],
                    "float3(uv.x*8.0,0.0,uv.y*8.0)",[ShaderStage.Compute],["float32"]));
                var flowWorld=fg.Call<ShaderFloat3>("q3FlowReaderWorld",null,ShaderValue.From(fg.Input<ShaderFloat2>("uv")));
                var sampledFlow=coast.SampleFlow(flowReader,flowWorld);
                fg.EnsureNative(new("q3FlowReaderPack",ShaderValueType.Float4,ShaderSemantic.None,[new("flow",ShaderValueType.Float2)],
                    "float4(flow,0.0,1.0)",[ShaderStage.Compute],["float32"]));
                c.Compute("q3-flow-read",flowReadField,flowReader.Build("q3FlowReader",fg.Call<ShaderFloat4>("q3FlowReaderPack",null,ShaderValue.From(sampledFlow))));
                detailField=c.Resources.StorageBuffer("q3-detail-samples",new(Q3DetailPoints.Length,1));
                var numeric=new RenderShaderBuilder(RenderShaderKind.Compute);var ng=numeric.Graph;var nuv=ng.Input<ShaderFloat2>("uv");
                string F(float v)=>v.ToString("R",CultureInfo.InvariantCulture);
                string Select(Func<Q3DetailPoint,string> value)
                {
                    string selected=value(Q3DetailPoints[^1]);
                    for(int i=Q3DetailPoints.Length-2;i>=0;i--)
                        selected="(uv.x<"+F((i+1f)/Q3DetailPoints.Length)+"?"+value(Q3DetailPoints[i])+":"+selected+")";
                    return selected;
                }
                ShaderExpr<T> Pick<T>(string name,ShaderValueType type,ShaderSemantic meaning,Func<Q3DetailPoint,string> value)where T:struct
                {
                    ng.EnsureNative(new(name,type,meaning,[new("uv",ShaderValueType.Float2)],Select(value),[ShaderStage.Compute],["float32"]));
                    return ng.Call<T>(name,null,ShaderValue.From(nuv));
                }
                var worldPoint=Pick<ShaderFloat3>("q3DetailWorld",ShaderValueType.Float3,ShaderSemantic.WorldPosition,p=>"float3("+F(p.World.X)+",0.0,"+F(p.World.Z)+")");
                var coverage=Pick<ShaderFloat>("q3DetailCoverage",ShaderValueType.Float,ShaderSemantic.None,p=>F(p.Coverage));
                var flow=Pick<ShaderFloat2>("q3DetailFlow",ShaderValueType.Float2,ShaderSemantic.None,p=>"float2("+F(p.Flow.X)+","+F(p.Flow.Y)+")");
                var time=Pick<ShaderFloat>("q3DetailTime",ShaderValueType.Float,ShaderSemantic.None,p=>F(p.Time));
                var footprint=Pick<ShaderFloat>("q3DetailFootprint",ShaderValueType.Float,ShaderSemantic.None,p=>F(p.Footprint));
                var detailed=WaterFoamDetailAuthoring.SampleCoverage(numeric,texture,worldPoint,coverage,flow,time,footprint,detailOptions);
                ng.EnsureNative(new("q3DetailPack",ShaderValueType.Float4,ShaderSemantic.None,
                    [new("detail",ShaderValueType.Float),new("coverage",ShaderValueType.Float),new("footprint",ShaderValueType.Float)],
                    "float4(detail,coverage,footprint,1.0)",[ShaderStage.Compute],["float32"]));
                detailDefinition=numeric.Build("q3FoamDetailNumeric",ng.Call<ShaderFloat4>("q3DetailPack",null,ShaderValue.From(detailed),ShaderValue.From(coverage),ShaderValue.From(footprint)));
                c.Compute("q3-detail",detailField,detailDefinition,RenderComputeUpdateMode.WhenInputsChange);
                var display=new RenderShaderBuilder();var dg=display.Graph;var duv=dg.Input<ShaderFloat2>("uv");
                var detailValue=dg.Sample(display.Buffer("detailSamples",detailField,TextureFilter.Nearest),duv,dg.Constant(0f));
                var coastValue=dg.Sample(display.Buffer("coastSamples",coast.Field,TextureFilter.Nearest),duv,dg.Constant(0f));
                var flowValue=dg.Sample(display.Buffer("flowSamples",flowReadField,TextureFilter.Nearest),duv,dg.Constant(0f));
                dg.EnsureNative(new("q3Display",ShaderValueType.Float4,ShaderSemantic.LinearColor,
                    [new("detail",ShaderValueType.Float4),new("coast",ShaderValueType.Float4),new("flow",ShaderValueType.Float4)],
                    "float4(detail.x,coast.x,coast.z+abs(flow.x)*0.02,1.0)",[ShaderStage.Compute],["float32"]));
                return c.Color("q3-display",view.Color,display.Build("q3FoamDisplay",dg.Call<ShaderFloat4>("q3Display",null,
                    ShaderValue.From(detailValue),ShaderValue.From(coastValue),ShaderValue.From(flowValue))));
            }
            using var session=job.CreateSession(paths,settings,effects);
            try
            {
                report.Device=session.DeviceInfo;
                var apply=job.TryApply(session,session.Revision,scene,"world",settings,effects,Compose,RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(apply,report);
                Check("q3-public-combined-apply",apply.Applied,string.Join(';',apply.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var acceptedCoast=coast!;int cooks=cooker.CookCount;long created=session.Resources().Created;
                Check("q3-detail-camera-independent-contract",detailDefinition!.Program.Parameters.All(p=>p.Name=="uv")
                    &&detailDefinition.Program.NativeFunctions.Length<=ShaderGraphBuilder.MaximumNativeFunctions,
                    "The numerical detail recipe declares only field UV and immutable data texture; all world position/flow/time/footprint probes are explicit authored values.");
                void Ordinary(string label)
                {
                    var frame=session.Draw(input);
                    Check("q3-normal-transfer-zero-"+label,frame.ColorRgba.Length==0&&session.LastReadbackObservation() is {HostMappedBytes:0,Copies.Length:0},
                        "Ordinary execution performs no image/tensor readback; subsequent tiny field reads are explicit diagnostics.");
                }
                void Time(float seconds)=>job.SetParameters(session,session.Revision,acceptedCoast.Foam.PassId,acceptedCoast.WithTime(seconds));
                Ordinary("cold");
                var initial=session.ReadPipelineTensor(acceptedCoast.Field.ResourceId);
                var detail=session.ReadPipelineTensor(detailField!.ResourceId);
                var numericReferences=Q3DetailPoints.Select(p=>WaterFoamDetailAuthoring.Evaluate(texture,p.World,p.Coverage,p.Flow,p.Time,p.Footprint,detailOptions)).ToArray();
                double maximumError=0;bool withinBounds=true;
                var tolerances=Q3DetailPoints.Select(p=>Q3SamplerTolerance(texture,p,detailOptions,session.DeviceInfo)).ToArray();
                for(int i=0;i<Q3DetailPoints.Length;i++)
                {
                    double error=Math.Abs(detail[4*i]-numericReferences[i]);maximumError=Math.Max(maximumError,error);withinBounds&=error<=tolerances[i];
                }
                WriteQ3DetailSamples(Path.Combine(output,"detail-samples.json"),texture,detail,numericReferences,maximumError,tolerances,session.DeviceInfo);
                Check("q3-detail-native-finite",detail.Length==Q3DetailPoints.Length*4&&detail.All(float.IsFinite)
                    &&detail.Where((_,i)=>i%4==0).All(v=>v>=0&&v<=1),"Every actual native detail sample is finite bounded coverage, including signed world positions and flow directions.");
                Check("q3-detail-cpu-reference",withinBounds,"Sixteen multiscale/time/velocity samples match the independent CPU texture/LOD reference within a precomputed device-fractional-filter plus erosion-slope bound; max raw error="
                    +maximumError.ToString("R",CultureInfo.InvariantCulture)+", max bound="+tolerances.Max().ToString("R",CultureInfo.InvariantCulture));
                Check("q3-detail-zero-production-zero",detail[0]==0,"Detail cannot create foam where the authored accumulation has zero coverage.");
                Check("q3-detail-flow-and-time-response",Math.Abs(detail[4*4]-detail[5*4])>.001&&Math.Abs(detail[5*4]-detail[6*4])>.001,
                    "The actual GPU detail changes under controlled flow stretching/transport and later phase, rather than remaining a fixed white mask.");
                Check("q3-detail-filtered-far-coverage",Math.Abs(detail[10*4]-detail[11*4])<.00002&&Math.Abs(detail[8*4]-detail[9*4])>.001,
                    "A footprint exceeding all periodic scales reaches mean mip coverage independently of world location, while close samples retain variation.");
                Check("q3-coast-cold-empty",initial.Where((_,i)=>i%4 is 0 or 2).All(v=>v==0),"Both accumulated foam and fixed-ground wetness start cold without an implicit first integration.");
                long generation=session.InspectColorHistory().Single().Generation;
                Time(.05f);Ordinary("production");
                var first=session.ReadPipelineTensor(acceptedCoast.Field.ResourceId);
                float produced=WaterFoamAuthoring.EvaluateCoverage(0,1,.05f,coastOptions.Foam);
                float wet=(float)(1-Math.Exp(-coastOptions.WettingRate*.05));double productionError=0;
                for(int y=0;y<16;y++)for(int x=0;x<16;x++)
                {
                    int index=(y*16+x)*4;
                    productionError=Math.Max(productionError,Math.Abs(first[index]-(x is >=6 and <10?produced:0)));
                    productionError=Math.Max(productionError,Math.Abs(first[index+2]-(x<8?wet:0)));
                }
                Check("q3-coast-production-reference",productionError<.00001&&session.InspectColorHistory().Single().Generation==generation,
                    "The stripe injection and left-half ground contact independently match exponential references while completed-clock edits retain History.");
                Time(.15f);Ordinary("transport");
                var transported=session.ReadPipelineTensor(acceptedCoast.Field.ResourceId);double transportError=0;
                float retainedWet=(float)(1-(1-wet*Math.Exp(-coastOptions.DryingRate*.1))*Math.Exp(-coastOptions.WettingRate*.1));
                for(int y=0;y<16;y++)for(int x=0;x<16;x++)
                {
                    int index=(y*16+x)*4;int donor=(x+(y<8?-1:1)+16)%16;
                    float expected=WaterFoamAuthoring.EvaluateCoverage(first[(y*16+donor)*4],0,.1f,coastOptions.Foam);
                    transportError=Math.Max(transportError,Math.Abs(transported[index]-expected));
                    transportError=Math.Max(transportError,Math.Abs(transported[index+2]-(x<8?retainedWet:0)));
                }
                Check("q3-coast-flow-deformation-reference",transportError<.000015&&transported[6*4]<.000001&&transported[(8*16+5)*4]>0,
                    "Opposite current flow bands move the same stripe exactly one texel in opposite directions; scalar coverage deforms/splits while wetness stays at its ground texel. max="+transportError.ToString("R",CultureInfo.InvariantCulture));
                CheckFlow("transport",.15f);
                Ordinary("same-clock");
                Check("q3-coast-same-clock-bit-hold",transported.SequenceEqual(session.ReadPipelineTensor(acceptedCoast.Field.ResourceId)),"Repeated completion of the same clock holds all coverage/clock/wetness/valid channels bit for bit.");
                var moved=input with{Scene=input.Scene with{Camera=input.Scene.Camera with{Eye=new(.5f,0,4),ViewProjection=Matrix4x4.CreateTranslation(-.25f,0,0)}}};
                var movedFrame=session.Draw(moved);
                Check("q3-coast-camera-independent-hold",transported.SequenceEqual(session.ReadPipelineTensor(acceptedCoast.Field.ResourceId))
                    &&session.InspectColorHistory().Single().Generation==generation&&movedFrame.ColorRgba.Length==0,
                    "Camera changes do not advect/reset the world field or inject foam twice at the same clock.");
                Time(.05f);Ordinary("rewind");
                CheckEmpty("rewind",.05f);
                Time(.08f);Ordinary("after-rewind");
                Check("q3-coast-after-rewind-progress",session.ReadPipelineTensor(acceptedCoast.Field.ResourceId).Where((_,i)=>i%4==0).Any(v=>v>.02f),"A subsequent bounded clock step produces foam again after rewind.");
                Time(1);Ordinary("gap");
                CheckEmpty("gap",1);CheckFlow("gap",1);
                Check("q3-coast-updates-reuse-owner",cooker.CookCount==cooks&&session.Resources().Created==created,
                    "Clock stepping, camera changes, hold/rewind/gap and current flow export reuse the accepted owner without Cook or native allocation.");
                var owned=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"q3.dpv"),owned);
                var package=DevelopmentPipelinePackage.Load(owned);
                Check("q3-owned-clock-and-pair-contract",package.ColorPipeline!.UsesHistoryClocks
                    &&package.ColorPipeline.Inspect().Single(p=>p.Id==acceptedCoast.Foam.PassId).HistoryClockUniforms!.Contains("waterFoamTime"),
                    "The owned declaration persists the paired current flow, immutable detail texture and completed-clock role; runtime GPU History contents are excluded.");

                void CheckEmpty(string label,float clock)
                {
                    var field=session.ReadPipelineTensor(acceptedCoast.Field.ResourceId);
                    Check("q3-coast-"+label+"-empty",field.Where((_,i)=>i%4 is 0 or 2).All(v=>v==0)
                        &&field.Where((_,i)=>i%4==1).All(v=>v==clock)&&field.Where((_,i)=>i%4==3).All(v=>v==1),
                        "Clock reversal or excessive missing interval starts foam/wetness empty at the explicit new completed clock rather than integrating backward or unbounded time.");
                }
                void CheckFlow(string label,float clock)
                {
                    var field=session.ReadPipelineTensor(acceptedCoast.FlowField!.ResourceId);bool correct=field.All(float.IsFinite);
                    for(int y=0;y<16;y++)for(int x=0;x<16;x++)
                    {
                        int index=(y*16+x)*4;float expected=(y<8?5:-5)*(clock<.5f?1:-1);
                        correct&=field[index]==expected&&field[index+1]==0&&field[index+2]==0&&field[index+3]==1;
                    }
                    Check("q3-current-flow-"+label,correct&&field.SequenceEqual(session.ReadPipelineTensor(flowReadField!.ResourceId)),
                        "The paired RGBA numerical output preserves current signed AxisU/AxisV flow even when a long gap resets accumulated History.");
                }
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
            Check("q3-native-reclaimed",report.Teardowns.Count>0&&report.Teardowns.All(t=>t.Created==t.Destroyed&&t.Live==0&&t.AllocationBytes==0),
                "Initial and accepted GPU owners reclaim every tracked resource/allocation; no independent lifetime total is inferred by summing overlapping observations.");
            report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static void SelectQ3ContrastPoints(FoamDetailTexture texture,WaterFoamDetailOptions options)
    {
        // Select deterministic nondegenerate probe locations from the owned seed before execution. Coverage erosion can
        // legitimately flatten an arbitrary location; this selects contrast, records the coordinates, and then compares
        // actual GPU output with the unchanged CPU recipe. No expected output or acceptance baseline is modified.
        float best=-1;Vector3 world=default;
        float low=float.MaxValue,high=float.MinValue;Vector3 lowWorld=default,highWorld=default;
        for(int y=0;y<32;y++)for(int x=0;x<32;x++)
        {
            var p=new Vector3((x+.31f)*.113f,0,(y+.47f)*.117f);
            float a=WaterFoamDetailAuthoring.Evaluate(texture,p,.6f,Vector2.Zero,.25f,.002f,options);
            float b=WaterFoamDetailAuthoring.Evaluate(texture,p,.6f,new(2.5f,.5f),.25f,.002f,options);
            float c=WaterFoamDetailAuthoring.Evaluate(texture,p,.6f,new(2.5f,.5f),1.25f,.002f,options);
            float contrast=Math.Min(MathF.Abs(a-b),MathF.Abs(b-c));if(contrast>best){best=contrast;world=p;}
            float value=WaterFoamDetailAuthoring.Evaluate(texture,p,.6f,new(1.5f,.25f),.75f,.002f,options);
            if(value<low){low=value;lowWorld=p;}if(value>high){high=value;highWorld=p;}
        }
        if(best<.01f||high-low<.01f)throw new InvalidOperationException("Q3 owned texture has no controlled flow/time or near-field coverage contrast.");
        for(int i=4;i<=7;i++)Q3DetailPoints[i]=Q3DetailPoints[i] with{World=world};
        Q3DetailPoints[8]=Q3DetailPoints[8] with{World=lowWorld};Q3DetailPoints[9]=Q3DetailPoints[9] with{World=highWorld};
        Q3DetailPoints[10]=Q3DetailPoints[10] with{World=lowWorld};Q3DetailPoints[11]=Q3DetailPoints[11] with{World=highWorld};
    }

    private static double Q3SamplerTolerance(FoamDetailTexture source,Q3DetailPoint point,WaterFoamDetailOptions options,VulkanDeviceInfo device)
    {
        if(device.SubTexelPrecisionBits is not uint subBits||device.MipmapPrecisionBits is not uint mipBits)
            throw new InvalidOperationException("Q3 numeric fixture requires the renderer's queried subtexel and mip fractional precision.");
        double fractionStep=Math.Pow(2,-Math.Min(subBits,24)),mipStep=Math.Pow(2,-Math.Min(mipBits,24));
        var coordinates=WaterFoamDetailAuthoring.Coordinates(source,point.World,point.Flow,point.Time,point.Footprint,options);
        double TextureError(Vector2 uv,float lod,int channel,float scale)
        {
            // At most 32 rounded mapping arithmetic operations, with a conservative four-times bound on
            // position/advection/projection terms. This is local to the recorded small fixture coordinates.
            double amplitude=(new Vector2(point.World.X,point.World.Z).Length()+point.Flow.Length()*options.FlowPeriodSeconds)/scale;
            double arithmeticFraction=32*Math.Pow(2,-24)*4*Math.Max(1,amplitude)*source.Texture.Width;
            double fraction=fractionStep+arithmeticFraction,horizontal=0,vertical=0;
            int lower=(int)MathF.Floor(lod),upper=Math.Min(lower+1,source.Texture.MipCount-1);
            foreach(int level in new[]{lower,upper}.Distinct())
            {
                var bytes=source.Texture.CopyMip(level);var extent=source.Texture.Extent(level);
                for(int y=0;y<extent.Height;y++)for(int x=0;x<extent.Width;x++)
                {
                    int index=(y*extent.Width+x)*4+channel;
                    horizontal=Math.Max(horizontal,Math.Abs(bytes[index]-bytes[(y*extent.Width+(x+1)%extent.Width)*4+channel])/255d);
                    vertical=Math.Max(vertical,Math.Abs(bytes[index]-bytes[(((y+1)%extent.Height)*extent.Width+x)*4+channel])/255d);
                }
            }
            double mipDifference=0;
            if(lod>0&&lod<source.Texture.MipCount-1)
                for(int level=0;level<source.Texture.MipCount-1;level++)
                    if(Math.Abs(level-lod)<1+mipStep)
                    {
                        var a=source.Texture.Sample(uv,level);var b=source.Texture.Sample(uv,level+1);
                        mipDifference=Math.Max(mipDifference,Math.Abs((channel==0?a.X:a.Y)-(channel==0?b.X:b.Y)));
                    }
            return fraction*(horizontal+vertical)+mipStep*mipDifference+2e-6;
        }
        double patchError=Math.Max(TextureError(coordinates.PatchUvA,coordinates.PatchLod,0,options.PatchWorldSize),
            TextureError(coordinates.PatchUvB,coordinates.PatchLod,0,options.PatchWorldSize));
        double bubbleError=Math.Max(TextureError(coordinates.BubbleUvA,coordinates.BubbleLod,1,options.BubbleWorldSize),
            TextureError(coordinates.BubbleUvB,coordinates.BubbleLod,1,options.BubbleWorldSize));
        float fade=Math.Clamp((point.Footprint-options.PatchWorldSize*.125f)/(options.PatchWorldSize*.375f),0,1);fade=fade*fade*(3-2*fade);
        // Smoothstep's maximum slope is 1.5/0.25=6; the footprint fade lerps that erosion back to unit slope.
        // Both texture channels and downstream multipliers lie in [0,1], so product error is bounded by the sum.
        // RGBA8 and mip-generation quantization are shared CPU/GPU owned data and therefore do not add another error.
        return point.Coverage*(options.BreakupStrength*(6*(1-fade)+fade)*patchError
            +options.BubbleStrength*(1-coordinates.BubbleAverageBlend)*bubbleError)+2e-5;
    }

    private static void WriteQ3DetailSamples(string path,FoamDetailTexture texture,float[] actual,float[] expected,double maximumError,double[] tolerances,VulkanDeviceInfo device)
    {
        using var stream=File.Create(path);using var writer=new Utf8JsonWriter(stream,new(){Indented=true});
        writer.WriteStartObject();writer.WriteNumber("schemaVersion",1);writer.WriteString("textureSha256",texture.ContentSha256);
        writer.WriteNumber("subTexelPrecisionBits",device.SubTexelPrecisionBits!.Value);writer.WriteNumber("mipmapPrecisionBits",device.MipmapPrecisionBits!.Value);
        writer.WriteString("toleranceBasis","queried full-LSB coordinate/mip fractions, owned adjacent-texel slopes, adjacent-mip difference, conservative local mapping arithmetic, erosion smoothstep Lipschitz6 and bounded multiplier propagation");
        writer.WriteNumber("maximumTolerance",tolerances.Max());
        writer.WriteString("channels","filteredCoverage,sourceCoverage,worldFootprint,valid");writer.WriteNumber("maximumError",maximumError);writer.WriteStartArray("samples");
        for(int i=0;i<Q3DetailPoints.Length;i++)
        {
            var point=Q3DetailPoints[i];writer.WriteStartObject();writer.WriteNumber("index",i);
            writer.WriteStartArray("world");writer.WriteNumberValue(point.World.X);writer.WriteNumberValue(point.World.Y);writer.WriteNumberValue(point.World.Z);writer.WriteEndArray();
            writer.WriteNumber("sourceCoverage",point.Coverage);writer.WriteStartArray("worldXZFlow");writer.WriteNumberValue(point.Flow.X);writer.WriteNumberValue(point.Flow.Y);writer.WriteEndArray();
            writer.WriteNumber("time",point.Time);writer.WriteNumber("worldFootprint",point.Footprint);writer.WriteNumber("expected",expected[i]);
            writer.WriteStartArray("actual");for(int channel=0;channel<4;channel++)writer.WriteNumberValue(actual[4*i+channel]);writer.WriteEndArray();
            writer.WriteNumber("error",Math.Abs(actual[4*i]-expected[i]));writer.WriteNumber("tolerance",tolerances[i]);writer.WriteEndObject();
        }
        writer.WriteEndArray();writer.WriteEndObject();
    }
}
