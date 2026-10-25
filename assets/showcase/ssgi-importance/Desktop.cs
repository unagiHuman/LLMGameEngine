#if !BROWSER_SCENE_WASM
using System.Numerics;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.BrowserSurface;
internal static class Desktop
{
    private static Dictionary<string,float[]> offscreenValues=new(){{"ssgiOffscreenSampling",[1]},{"ssgiOffscreenStrength",[1]},{"ssgiOffscreenOcclusion",[1]},{"ssgiOffscreenTint",[1,1,1]},{"ssgiPhase",[0]}};
    private static void SetOffscreen(ForwardRenderer r,float strength,float occlusion=1,Vector3? tint=null,float sampling=1)
    {
        var t=tint??Vector3.One;
        offscreenValues=new Dictionary<string,float[]>{{"ssgiOffscreenSampling",[sampling]},{"ssgiOffscreenStrength",[strength]},{"ssgiOffscreenOcclusion",[occlusion]},{"ssgiOffscreenTint",[t.X,t.Y,t.Z]},{"ssgiPhase",[0]}};r.SetColorUniforms("user-gi-offscreen",offscreenValues);
    }
    private static void VerifyOffscreen(ForwardRenderer r,ForwardFrameInput original,DevelopmentPipelinePackage package,string output)
    {
        var checks=new List<string>();void Check(bool ok,string label){if(!ok)throw new Exception("SSGI_OFFSCREEN: "+label);checks.Add(label);}
        var views=new[]{("near",new Vector3(6,4,8),-.55f,-.3f), ("far",new Vector3(16,10,24),-.55f,-.3f),("mouse",new Vector3(5,4,7),-.4f,-.2f)};
        float[]? nearScreen=null,nearExternal=null,nearHybrid=null,nearHdr=null,nearBaseline=null;ForwardFrameInput? nearFrame=null;int addedPixels=0,hitPixels=0,blockedChannels=0;float blendError=0,linearityError=0;
        void Prepare(float strength,float occlusion=1,Vector3? tint=null){SetOffscreen(r,strength,occlusion,tint);r.SetColorUniforms("user-gi-trace",new Dictionary<string,float[]>{{"ssgiPhase",[0]},{"ssgiTraversal",[1]},{"ssgiDepthSkip",[2]}});var cold=Enumerable.Range(0,32).ToDictionary(i=>"ssgiR"+i,i=>new[]{0f});cold.Add("ssgiReuse",[0]);r.SetColorUniforms("user-gi-temporal",cold);r.ResetTemporalHistory("offscreen-compare");}
        foreach(var (label,eye,yaw,pitch) in views)
        {
            var camera=new SceneDemo().Frame(eye,yaw,pitch,16f/9,0).ToForwardFrameInput().Scene.Camera;var f=original with{Scene=original.Scene with{Camera=camera}};
            Prepare(0);var off=r.CapturePipelineDevelopment(f);var screen=r.ReadPipelineTensor("user-buffer-gi-raw");var baseline=r.ReadPipelineTensor("user-color-gi-composite");
            Prepare(1);var on=r.CapturePipelineDevelopment(f);var external=r.ReadPipelineTensor("user-buffer-gi-offscreen");var hybrid=r.ReadPipelineTensor("user-buffer-gi-hybrid");var hdr=r.ReadPipelineTensor("user-color-gi-composite");
            int sources=on.ObjectIds.Count(id=>id==5);
            Check(label=="far"?sources>0:sources==0,label+" emitter visibility is measured in actual GPU ObjectIds");
            Check(off.Depth.SequenceEqual(on.Depth)&&off.ObjectIds.SequenceEqual(on.ObjectIds)&&screen.SequenceEqual(r.ReadPipelineTensor("user-buffer-gi-raw")),label+" complement preserves exact Depth ID and screen GI");
            int positive=0;bool nonnegative=true;for(int i=0;i<hdr.Length;i++)if(i%4!=3){float delta=hdr[i]-baseline[i];if(delta>1e-6f)positive++;nonnegative&=delta>=-1e-6f;}
            Check(label=="far"?external.All(v=>v==0):positive>100&&nonnegative,label=="far"?"visible emitter has zero offscreen contribution":"offscreen emitter illuminates visible receivers in "+label);
            Png.Write(Path.Combine(output,"offscreen-"+label+"-off.png"),off.ColorRgba,off.Width,off.Height);Png.Write(Path.Combine(output,"offscreen-"+label+"-on.png"),on.ColorRgba,on.Width,on.Height);
            if(label=="near"){nearFrame=f;nearScreen=screen;nearExternal=external;nearHybrid=hybrid;nearHdr=hdr;nearBaseline=baseline;addedPixels=positive;hitPixels=Enumerable.Range(0,external.Length/4).Count(i=>external[i*4+3]>0);}
        }
        for(int i=0;i<nearHybrid!.Length;i++){float expected=i%4==3?nearScreen![i]:nearScreen![i]+(1-nearScreen[i/4*4+3])*nearExternal![i];blendError=Math.Max(blendError,Math.Abs(expected-nearHybrid[i]));}
        Check(blendError<.00003f&&hitPixels>0,"confidence blend matches CPU formula without reapplying receiver response");
        Prepare(1,0);r.CapturePipelineDevelopment(nearFrame!);var clear=r.ReadPipelineTensor("user-buffer-gi-offscreen");bool monotonic=true;for(int i=0;i<clear.Length;i++)if(i%4!=3){monotonic&=clear[i]+1e-6f>=nearExternal![i];if(clear[i]-nearExternal![i]>1e-6f)blockedChannels++;}
        Check(monotonic&&blockedChannels>0,"world proxy occlusion reduces offscreen energy");
        Prepare(1,tint:Vector3.Zero);r.CapturePipelineDevelopment(nearFrame!);Check(r.ReadPipelineTensor("user-color-gi-composite").SequenceEqual(nearBaseline!),"zero offscreen energy restores exact screen-only HDR");
        Prepare(1,tint:new Vector3(2));r.CapturePipelineDevelopment(nearFrame!);var doubled=r.ReadPipelineTensor("user-buffer-gi-offscreen");for(int i=0;i<doubled.Length;i++)if(i%4!=3)linearityError=Math.Max(linearityError,Math.Abs(doubled[i]-nearExternal![i]*2));Check(linearityError<.00001f,"offscreen source energy is linear");
        Prepare(1,tint:new Vector3(0,1,0));r.CapturePipelineDevelopment(nearFrame!);var green=r.ReadPipelineTensor("user-buffer-gi-offscreen");Check(green.Where((v,i)=>i%4 is 0 or 2).All(v=>v==0)&&green.Where((v,i)=>i%4==1).Any(v=>v>0),"offscreen source colour follows its radiance binding");
        var held=r.ReadPipelineTensor("user-color-gi-composite");bool rejected=false;string? rejectionCode=null;var candidate=package.CreateRenderer();try{SetOffscreen(candidate,1,tint:new Vector3(-1,1,1));candidate.CapturePipelineDevelopment(nearFrame!);}catch(RenderContractException ex){rejectionCode=ex.Code;rejected=ex.Code.StartsWith("PIPELINE_NONFINITE_RESULT",StringComparison.Ordinal);}finally{candidate.Dispose();}
        using(var proofStream=File.Create(Path.Combine(output,"offscreen-rejection.json")))using(var proof=new System.Text.Json.Utf8JsonWriter(proofStream)){proof.WriteStartObject();proof.WriteBoolean("rejected",rejected);proof.WriteString("code",rejectionCode);proof.WriteNumber("resources",candidate.Resources().Live);proof.WriteBoolean("hdrPreserved",held.SequenceEqual(r.ReadPipelineTensor("user-color-gi-composite")));proof.WriteEndObject();}Check(rejected&&candidate.Resources().Live==0&&held.SequenceEqual(r.ReadPipelineTensor("user-color-gi-composite")),"invalid offscreen candidate rejects on GPU, releases resources and retains completed HDR");
        Prepare(1);r.CapturePipelineDevelopment(original);
        using var stream=File.Create(Path.Combine(output,"offscreen-quality.json"));using var w=new System.Text.Json.Utf8JsonWriter(stream);w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("litHdrChannels",addedPixels);w.WriteNumber("proxyHitPixels",hitPixels);w.WriteNumber("blockedChannels",blockedChannels);w.WriteNumber("blendMaximumError",blendError);w.WriteNumber("energyMaximumError",linearityError);w.WriteStartArray("checks");foreach(var check in checks)w.WriteStringValue(check);w.WriteEndArray();w.WriteEndObject();
    }

    private static void VerifyImportance(ForwardRenderer r,ForwardFrameInput original,DevelopmentPipelinePackage package,RenderLighting lights,string output)
    {
        var checks=new List<string>();void Check(bool ok,string label){if(!ok)throw new Exception("SSGI_IMPORTANCE: "+label);checks.Add(label);}
        var results=new List<(string Name,double Legacy,double Importance,double LegacyVariance,double ImportanceVariance,double LegacyTemporal,double ImportanceTemporal)>();
        var definition=package.Deferred!;var originalDonor=definition.Outputs["donor"];var donor=new Dictionary<string,float[]>{{"donorConstant",[0,0,0]},{"constantMode",[1]}};
        void UploadDonor()=>r.SetDeferredLightingBatch(outputs:new Dictionary<string,RenderGBufferLightingDefinition>{{"donor",RenderGBufferLightingDefinition.FromProgram(originalDonor.Package.Program,definition.Layout,new(donor,lights,shadows:originalDonor.Binding.Shadows))}});
        UploadDonor();
        static double[] Thin(float[] data)=>Enumerable.Range(0,data.Length/4).Where(i=>i%17==0).SelectMany(i=>new[]{(double)data[i*4],data[i*4+1],data[i*4+2]}).ToArray();
        static double Error(double[] a,double[] b)=>a.Zip(b,(x,y)=>(x-y)*(x-y)).Average();
        foreach(var (name,eye,yaw,pitch) in new[]{("near",new Vector3(6,4,8),-.55f,-.3f),("mouse",new Vector3(5,4,7),-.4f,-.2f)})
        {
            var camera=new SceneDemo().Frame(eye,yaw,pitch,16f/9,0).ToForwardFrameInput().Scene.Camera;var f=original with{Scene=original.Scene with{Camera=camera}};
            var first=new double[2][];var means=new double[2][];var variances=new double[2];var temporal=new double[2][];double[]? reference=null;float[]? screen=null;float[]? depth=null;uint[]? identity=null;(byte[] Color,int Width,int Height) image=default;
            void Draw(int mode,int phase,bool reuse){SetOffscreen(r,1,sampling:mode);offscreenValues["ssgiPhase"]=[phase];r.SetColorUniforms("user-gi-offscreen",offscreenValues);r.SetColorUniforms("user-gi-trace",new Dictionary<string,float[]>{{"ssgiPhase",[0]},{"ssgiTraversal",[1]},{"ssgiDepthSkip",[2]}});var clocks=Enumerable.Range(0,32).ToDictionary(i=>"ssgiR"+i,i=>new[]{0f});clocks.Add("ssgiReuse",[reuse?1:0]);r.SetColorUniforms("user-gi-temporal",clocks);var shot=r.CapturePipelineDevelopment(f);image=(shot.ColorRgba,shot.Width,shot.Height);if(depth is null){depth=shot.Depth;identity=shot.ObjectIds;screen=r.ReadPipelineTensor("user-buffer-gi-raw");}else if(!depth.SequenceEqual(shot.Depth)||!identity!.SequenceEqual(shot.ObjectIds))throw new Exception("SSGI_IMPORTANCE_GUIDES");}
            for(int mode=0;mode<=1;mode++){
                r.ResetTemporalHistory("importance-mode");double[]? sum=null,squares=null;
                for(int phase=0;phase<8;phase++){
                    Draw(mode,phase,phase>0);var signal=Thin(r.ReadPipelineTensor("user-buffer-gi-filtered"));sum??=new double[signal.Length];squares??=new double[signal.Length];
                    if(phase==0){first[mode]=signal;Png.Write(Path.Combine(output,"importance-"+name+"-"+(mode==0?"reference":"adaptive")+".png"),image.Color!,image.Width,image.Height);}
                    for(int i=0;i<signal.Length;i++){sum[i]+=signal[i];squares[i]+=signal[i]*signal[i];}
                }
                means[mode]=sum!.Select(v=>v/8).ToArray();variances[mode]=squares!.Select((v,i)=>Math.Max(0,v/8-means[mode][i]*means[mode][i])).Average();temporal[mode]=Thin(r.ReadPipelineTensor("user-buffer-gi-temporal"));
            }
            r.ResetTemporalHistory("importance-reference");for(int phase=32;phase<40;phase++){Draw(1,phase,false);var signal=Thin(r.ReadPipelineTensor("user-buffer-gi-filtered"));reference??=new double[signal.Length];for(int i=0;i<signal.Length;i++)reference[i]+=signal[i]/8;}
            double a=Error(first[0],reference!),b=Error(first[1],reference!),ta=Error(temporal[0],reference!),tb=Error(temporal[1],reference!);
            Check(a>0&&b<a*.5,name+" importance single-frame MSE improves against separate 64-ray phase reference");
            Check(variances[0]>0&&variances[1]<variances[0]*.5,name+" importance phase variance falls without increasing rays");
            Check(tb<ta,name+" accumulated importance error improves after eight successful frames");
            Check(screen!.SequenceEqual(r.ReadPipelineTensor("user-buffer-gi-raw")),name+" sampling modes preserve original screen signal and exact Depth/ID");
            results.Add((name,a,b,variances[0],variances[1],ta,tb));
        }
        donor["constantMode"]=[0];UploadDonor();SetOffscreen(r,1);r.ResetTemporalHistory("importance-complete");r.CapturePipelineDevelopment(original);
        using var stream=File.Create(Path.Combine(output,"importance-quality.json"));using var w=new System.Text.Json.Utf8JsonWriter(stream);w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("raysPerEmitter",8);w.WriteNumber("phasesPerMode",8);w.WriteNumber("referencePhases",8);w.WriteStartArray("cameras");foreach(var q in results){w.WriteStartObject();w.WriteString("name",q.Name);w.WriteNumber("legacyMse",q.Legacy);w.WriteNumber("importanceMse",q.Importance);w.WriteNumber("mseRatio",q.Importance/q.Legacy);w.WriteNumber("legacyVariance",q.LegacyVariance);w.WriteNumber("importanceVariance",q.ImportanceVariance);w.WriteNumber("varianceRatio",q.ImportanceVariance/q.LegacyVariance);w.WriteNumber("legacyTemporalMse",q.LegacyTemporal);w.WriteNumber("importanceTemporalMse",q.ImportanceTemporal);w.WriteEndObject();}w.WriteEndArray();w.WriteStartArray("checks");foreach(var c in checks)w.WriteStringValue(c);w.WriteEndArray();w.WriteString("scope","Fixed donor black, fixed screen phase; filtered irradiance and eight-frame temporal HDR before receiver response. Separate phases32..39 approximate reference; independent analytic/area CPU energy oracles are in Scene verification.");w.WriteEndObject();
    }

    private static void VerifyHiZ(ForwardRenderer renderer,ForwardFrameInput frame,string output)
    {
        SetOffscreen(renderer,0);var checks=new List<string>();var samples=new List<(string Label,int Mode,double Cpu,double Gpu)>();
        void Check(bool ok,string name){if(!ok)throw new Exception("SSGI_HIZ: "+name);checks.Add(name);}
        void Mode(int mode,int depthSkip=2){renderer.SetColorUniforms("user-gi-trace",new Dictionary<string,float[]>{{"ssgiPhase",[0]},{"ssgiTraversal",[mode]},{"ssgiDepthSkip",[depthSkip]}});}
        var current=new ScreenGlobalIlluminationTemporalState();ApplyTemporal(renderer,current.Prepare(frame.Scene.Camera,1920,1080,"hiz",true));
        foreach(string name in new[]{"near","far","rotation","orthographic","near-plane"})
        {
            Vector3 eye=name=="far"?new(16,10,24):name=="rotation"?new(-7,4,7):name=="near-plane"?new(0,1.1f,2.05f):new(6,4,8);
            var target=new Vector3(0,1,0);var camera=ForwardCamera.Create(eye,target,new(-6,10,7),Vector3.Zero);
            var projection=name=="orthographic"?Matrix4x4.CreateOrthographic(18,10,.1f,100):Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/4,1920f/1080,.1f,100);projection.M22=-projection.M22;
            camera=camera with{ViewProjection=Matrix4x4.CreateLookAt(eye,target,Vector3.UnitY)*projection,Orthographic=name=="orthographic"};
            var f=frame with{Scene=frame.Scene with{Camera=camera}};
            Mode(0);var timer=System.Diagnostics.Stopwatch.StartNew();var a=renderer.CapturePipelineDevelopment(f);timer.Stop();
            var raw=renderer.ReadPipelineTensor("user-buffer-gi-raw");var hdr=renderer.ReadPipelineTensor("user-color-gi-composite");
            samples.Add((name,0,timer.Elapsed.TotalMilliseconds,a.PassTimings.Sum(p=>p.GpuMilliseconds??0)));
            Mode(1);timer.Restart();var b=renderer.CapturePipelineDevelopment(f);timer.Stop();
            samples.Add((name,1,timer.Elapsed.TotalMilliseconds,b.PassTimings.Sum(p=>p.GpuMilliseconds??0)));
            Check(raw.SequenceEqual(renderer.ReadPipelineTensor("user-buffer-gi-raw"))&&hdr.SequenceEqual(renderer.ReadPipelineTensor("user-color-gi-composite"))&&a.Depth.SequenceEqual(b.Depth)&&a.ObjectIds.SequenceEqual(b.ObjectIds),name+" Hi-Z/reference exact raw HDR Depth and ID");
            Mode(1,0);var empty=renderer.CapturePipelineDevelopment(f);Check(raw.SequenceEqual(renderer.ReadPipelineTensor("user-buffer-gi-raw"))&&hdr.SequenceEqual(renderer.ReadPipelineTensor("user-color-gi-composite"))&&a.Depth.SequenceEqual(empty.Depth)&&a.ObjectIds.SequenceEqual(empty.ObjectIds),name+" empty-only baseline exact raw HDR Depth and ID");
            Mode(1,1);var legacy=renderer.CapturePipelineDevelopment(f);Check(raw.SequenceEqual(renderer.ReadPipelineTensor("user-buffer-gi-raw"))&&hdr.SequenceEqual(renderer.ReadPipelineTensor("user-color-gi-composite"))&&a.Depth.SequenceEqual(legacy.Depth)&&a.ObjectIds.SequenceEqual(legacy.ObjectIds),name+" cached/query intervals exact raw HDR Depth and ID");
            Mode(1);
            if(name=="near")
            {
                int width=a.Width,height=a.Height;var expected=new float[a.Depth.Length*4];var oracle=RenderViewInputs.Create(camera);for(int i=0;i<a.Depth.Length;i++){float d=a.Depth[i];expected[i*4]=expected[i*4+1]=d;var s=oracle.Sample(new((i%width+.5f)/width,(i/width+.5f)/height),d);expected[i*4+2]=s.SurfaceValid?s.ViewDepth:0;expected[i*4+3]=d<1?(s.SurfaceValid?s.ViewDepth:float.MaxValue):0;}
                bool match=true;long bytes=0;
                for(int level=0;level<7;level++){
                    if(level>0){var actual=renderer.ReadPipelineTensor("user-buffer-gi-hiz-"+level);for(int k=0;k<actual.Length;k++)match&=k%4<2?actual[k]==expected[k]:MathF.Abs(actual[k]-expected[k])<=.0003f+.0001f*MathF.Max(MathF.Abs(actual[k]),MathF.Abs(expected[k]));bytes+=actual.Length*4L;}
                    int nw=(width+1)/2,nh=(height+1)/2;var next=new float[nw*nh*4];
                    for(int y=0;y<nh;y++)for(int x=0;x<nw;x++){int at=(y*nw+x)*4;next[at]=1;next[at+2]=float.MaxValue;for(int dy=0;dy<2;dy++)for(int dx=0;dx<2;dx++){int k=(Math.Min(y*2+dy,height-1)*width+Math.Min(x*2+dx,width-1))*4;next[at]=Math.Min(next[at],expected[k]);next[at+1]=Math.Max(next[at+1],expected[k+1]);if(expected[k]<1)next[at+2]=Math.Min(next[at+2],expected[k+2]);next[at+3]=Math.Max(next[at+3],expected[k+3]);}}
                    for(int k=0;k<next.Length;k+=4)if(next[k]==1)next[k+2]=0;expected=next;width=nw;height=nh;
                }
                Check(match,"all six device/View minmax hierarchy levels match CPU reduction");
                File.WriteAllText(Path.Combine(output,"hiz-memory.json"),"{\"hierarchyLogicalBytes\":"+bytes+"}");
                Mode(2);renderer.CapturePipelineDevelopment(f);var statistics=renderer.ReadPipelineTensor("user-buffer-gi-raw");double skipped=0,visits=0,queries=0,early=0;bool bounded=true;
                for(int k=0;k<statistics.Length;k+=4){double total=statistics[k]+statistics[k+1]+statistics[k+3];bounded&=(total==0||total==16)&&statistics[k]>=0&&statistics[k+1]>=0&&statistics[k+2]>=0&&statistics[k+2]<=7&&statistics[k+3]>=0;skipped+=statistics[k];visits+=statistics[k+1];queries+=statistics[k+2];early+=statistics[k+3];}
                Check(bounded&&skipped>0&&queries>0,"GPU traversal skips proven empty multi-point spans with bounded candidate accounting");
                using(var st=File.Create(Path.Combine(output,"traversal-statistics.json")))using(var sw=new System.Text.Json.Utf8JsonWriter(st)){sw.WriteStartObject();sw.WriteNumber("skippedCandidates",skipped);sw.WriteNumber("leafVisits",visits);sw.WriteNumber("hierarchyQueries",queries);sw.WriteNumber("earlyExitCandidates",early);sw.WriteEndObject();}

            }
        }
        Mode(3);renderer.CapturePipelineDevelopment(frame);var intervalStats=renderer.ReadPipelineTensor("user-buffer-gi-raw");double occupied=0;for(int i=0;i<intervalStats.Length;i+=4)occupied+=intervalStats[i];Check(occupied>0,"occupied depth intervals actually skip candidates");File.WriteAllText(Path.Combine(output,"interval-statistics.json"),"{\"occupiedSkipped\":"+occupied.ToString(System.Globalization.CultureInfo.InvariantCulture)+"}");
        Mode(1);renderer.ResetTemporalHistory("hiz-diagnostic-complete");
        using var log=File.Create(Path.Combine(output,"hiz-quality.json"));using var w=new System.Text.Json.Utf8JsonWriter(log);w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("maximumRawDifference",0);w.WriteStartArray("checks");foreach(var c in checks)w.WriteStringValue(c);w.WriteEndArray();w.WriteStartArray("samples");foreach(var s in samples){w.WriteStartObject();w.WriteString("label",s.Label);w.WriteNumber("mode",s.Mode);w.WriteNumber("captureWallMilliseconds",s.Cpu);if(s.Gpu>0)w.WriteNumber("gpuStageSumMilliseconds",s.Gpu);else w.WriteNull("gpuStageSumMilliseconds");w.WriteEndObject();}w.WriteEndArray();w.WriteString("scope","Camera comparisons are diagnostic captures; zero metadata timings are unavailable. GPU comparison comes from actual Present profiler rows 140..155 / 156..171, each 4 warmup + 12 samples, frozen frame/phase, reuse=0 and identical hierarchy. No compositor timing.");w.WriteEndObject();
    }
    private static void VerifyGi(ForwardRenderer renderer,ForwardFrameInput frame,DevelopmentPipelinePackage package,RenderLighting lights,string output)
    {
        var checks=new List<string>();void Check(bool ok,string label){if(!ok)throw new Exception("SSGI_GPU: "+label);checks.Add(label);}
        const string composite="user-color-gi-composite",rawId="user-buffer-gi-raw";
        void Strength(float value)=>renderer.SetColorUniforms("user-gi-composite",new Dictionary<string,float[]>{{"ssgiStrength",[value]}});
        var definition=package.Deferred!;var donor=definition.Outputs["donor"];
        void Donor(Vector3? value)=>renderer.SetDeferredLightingBatch(outputs:new Dictionary<string,RenderGBufferLightingDefinition>{{"donor",RenderGBufferLightingDefinition.FromProgram(donor.Package.Program,definition.Layout,
            new(new Dictionary<string,float[]>{{"donorConstant",[value?.X??0,value?.Y??0,value?.Z??0]},{"constantMode",[value.HasValue?1:0]}},lights,shadows:donor.Binding.Shadows))}});
        var on=renderer.CapturePipelineDevelopment(frame);var raw=renderer.ReadPipelineTensor(rawId);var hdr=renderer.ReadPipelineTensor(composite);
        int hits=0,lit=0;float peak=0;for(int i=0;i<raw.Length;i+=4){if(raw[i+3]>0)hits++;if(raw[i]+raw[i+1]+raw[i+2]>0)lit++;peak=Math.Max(peak,Math.Max(raw[i],Math.Max(raw[i+1],raw[i+2])));}
        Check(raw.All(float.IsFinite)&&hits>0&&lit>0&&peak>0,"actual finite nonzero indirect diffuse rays");
        Strength(0);var off=renderer.CapturePipelineDevelopment(frame);var disabled=renderer.ReadPipelineTensor(composite);var direct=renderer.ReadPipelineTensor("extracted");
        Check(disabled.SequenceEqual(direct),"zero strength preserves exact direct HDR");
        Check(on.Depth.SequenceEqual(off.Depth)&&on.ObjectIds.SequenceEqual(off.ObjectIds),"GI does not alter opaque depth or identity");
        int changed=0,darker=0;float maximum=0;for(int i=0;i<hdr.Length;i++)if(i%4!=3){float delta=hdr[i]-disabled[i];if(delta>1e-6)changed++;if(delta< -1e-6)darker++;maximum=Math.Max(maximum,delta);}
        Check(changed>0&&darker==0,"GI adds light without an AO darkening substitute");
        Png.Write(Path.Combine(output,"gi-on.png"),on.ColorRgba,on.Width,on.Height);Png.Write(Path.Combine(output,"gi-off.png"),off.ColorRgba,off.Width,off.Height);
        Strength(1);Donor(Vector3.Zero);renderer.CapturePipelineDevelopment(frame);var black=renderer.ReadPipelineTensor(rawId);
        Check(black.Where((v,i)=>i%4!=3).All(v=>v==0),"black donor contributes exact zero");
        Donor(new(2,1,.5f));renderer.CapturePipelineDevelopment(frame);var constant=renderer.ReadPipelineTensor(rawId);float pdfError=0;int constantHits=0;bool coverage=true;
        for(int i=0;i<constant.Length;i+=4){float a=constant[i+3];if(a>0)constantHits++;pdfError=Math.Max(pdfError,Math.Max(Math.Abs(constant[i]-2*a),Math.Max(Math.Abs(constant[i+1]-a),Math.Abs(constant[i+2]-.5f*a))));coverage&=a>=0&&a<=1&&Math.Abs(a*8-MathF.Round(a*8))<1e-6;}
        Check(coverage,"all coverage values are exact multiples of one eighth");
        Check(constantHits>0&&pdfError<1e-5,"constant HDR irradiance divided by all rays including misses");
        Donor(null);var metallic=frame with{Scene=frame.Scene with{Materials=frame.Scene.Materials.Select(m=>m with{Metallic=1}).ToArray()}};
        var metalRenderer=package.CreateRenderer();
        try{metalRenderer.CapturePipelineDevelopment(metallic);var metalHdr=metalRenderer.ReadPipelineTensor(composite);var metalDirect=metalRenderer.ReadPipelineTensor("extracted");
            Check(metalHdr.SequenceEqual(metalDirect),"fully metallic receivers have zero diffuse GI response");}
        finally{metalRenderer.Dispose();}
        Check(metalRenderer.Resources().Live==0,"independent material diagnostic renderer releases every GPU resource");
        renderer.CapturePipelineDevelopment(frame);var restored=renderer.ReadPipelineTensor(rawId);
        Check(restored.SequenceEqual(raw),"current-frame GI restores without stale object material or light history");
        using var log=File.Create(Path.Combine(output,"ssgi-quality.json"));using var w=new System.Text.Json.Utf8JsonWriter(log);w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("hitPixels",hits);w.WriteNumber("litSignalPixels",lit);w.WriteNumber("maximumSignal",peak);w.WriteNumber("addedHdrChannels",changed);w.WriteNumber("maximumAddedHdr",maximum);w.WriteNumber("constantHdrMaximumError",pdfError);w.WriteNumber("darkerChannels",darker);w.WriteStartArray("checks");foreach(var c in checks)w.WriteStringValue(c);w.WriteEndArray();w.WriteEndObject();
    }
    private static string Revision(ForwardFrameInput frame,RenderLighting lights)
    {
        string value=frame.Binding.RunId+frame.Binding.BuildHash+frame.Binding.AssetHash+frame.Binding.SimEpoch+"/"+frame.Binding.RenderEpoch+"/"+lights.ToJson();
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
    }
    private static void ApplyTemporal(ForwardRenderer renderer,ScreenGlobalIlluminationTemporalFrame frame,ScreenGlobalIlluminationReactiveFrame? reactive=null)
    {
        offscreenValues["ssgiPhase"]=[frame.Phase];renderer.SetColorUniforms("user-gi-offscreen",offscreenValues);
        renderer.SetColorUniforms("user-gi-trace",new Dictionary<string,float[]>{{"ssgiPhase",[frame.Phase]},{"ssgiTraversal",[1]},{"ssgiDepthSkip",[2]}});
        var values=Enumerable.Range(0,32).ToDictionary(i=>"ssgiR"+i,i=>new[]{0f});values.Add("ssgiReuse",frame.Uniforms["ssgiReuse"]);
        if(reactive is not null)foreach(var p in reactive.Uniforms)values[p.Key]=p.Value;
        renderer.SetColorUniforms("user-gi-temporal",values);
    }
    private static void VerifyTemporal(ForwardRenderer renderer,ForwardFrameInput frame,string output)
    {
        var state=new ScreenGlobalIlluminationTemporalState();var checks=new List<string>();void Check(bool ok,string label){if(!ok)throw new Exception("SSGI_TEMPORAL_GPU: "+label);checks.Add(label);}
        renderer.ResetTemporalHistory("temporal-quality");var info=renderer.InspectColorHistory();int width=info[0].Width,height=info[0].Height;
        Check(info.Length==2&&info.All(h=>h.Width==width&&h.Height==height)&&width==960&&height==540,"two ceil-half typed histories at 1080p");
        double[]? mean=null;float[]? first=null,last=null,prior=null;int accepted=0;float oracleError=0;byte[]? finalPng=null;
        for(int n=0;n<16;n++)
        {
            var step=state.Prepare(frame.Scene.Camera,1920,1080,"static");ApplyTemporal(renderer,step);
            var image=renderer.CapturePipelineDevelopment(frame);state.Commit(step);
            var current=renderer.ReadPipelineTensor("user-buffer-gi-filtered");var result=renderer.ReadPipelineTensor("user-buffer-gi-temporal");
            mean??=new double[result.Length];for(int i=0;i<result.Length;i++)mean[i]+=current[i]/16.0;
            if(n==0){first=current;Check(result.Where((v,i)=>i%4!=3).SequenceEqual(current.Where((v,i)=>i%4!=3)),"cold first frame equals current spatial GI");}
            if(n==1)
            {
                var guide=renderer.ReadPipelineTensor("user-buffer-gi-surface");
                for(int y=0;y<height;y++)for(int x=0;x<width;x++)
                {
                    int at=(y*width+x)*4;if(result[at+3]!=2)continue;accepted++;
                    for(int c=0;c<3;c++)
                    {
                        float lo=current[at+c],hi=lo;
                        for(int yy=-1;yy<=1;yy++)for(int xx=-1;xx<=1;xx++)
                        {
                            int near=(Math.Clamp(y+yy,0,height-1)*width+Math.Clamp(x+xx,0,width-1))*4;
                            if(guide[at]<1&&guide[near]<1&&guide[at+2]==guide[near+2]&&guide[at+3]==guide[near+3]&&Math.Abs(guide[at]-guide[near])<.00025f){lo=Math.Min(lo,current[near+c]);hi=Math.Max(hi,current[near+c]);}
                        }
                        float expected=(current[at+c]+Math.Clamp(prior![at+c],lo,hi))*.5f;oracleError=Math.Max(oracleError,Math.Abs(expected-result[at+c]));
                    }
                }
            }
            prior=result;last=current;
            if(n==0)Png.Write(Path.Combine(output,"temporal-cold.png"),image.ColorRgba,image.Width,image.Height);
            if(n==15){finalPng=image.ColorRgba;Png.Write(Path.Combine(output,"temporal-warm.png"),finalPng,image.Width,image.Height);}
        }
        Check(accepted>100&&oracleError<.00002f,"second-frame half-weight clamped history agrees with CPU oracle");
        Check(prior!.Where((v,i)=>i%4==3&&v>=16).Count()>100,"static geometry accumulates bounded history age");
        double rawError=0,temporalError=0;for(int i=0;i<last!.Length;i++)if(i%4!=3){rawError+=Math.Pow(last[i]-mean![i],2);temporalError+=Math.Pow(prior![i]-mean![i],2);}
        Check(temporalError<rawError,"temporal signal reduces error against deterministic 16-phase mean");
        var shifted=frame with{Scene=frame.Scene with{Camera=frame.Scene.Camera with{Eye=frame.Scene.Camera.Eye+new Vector3(.1f,0,0),ViewProjection=Matrix4x4.CreateTranslation(-.1f,0,0)*frame.Scene.Camera.ViewProjection}}};
        var moving=state.Prepare(shifted.Scene.Camera,1920,1080,"static");ApplyTemporal(renderer,moving);renderer.CapturePipelineDevelopment(shifted);state.Commit(moving);
        Check(renderer.ReadPipelineTensor("user-buffer-gi-temporal").Where((v,i)=>i%4==3&&v>1).Count()>100,"small camera translation reprojects static-world surface history");
        var held=renderer.InspectColorHistory();var failed=state.Prepare(frame.Scene.Camera,1920,1080,"static");ApplyTemporal(renderer,failed);
        bool rejected=false;try{renderer.DrawPipeline(frame with{Scene=frame.Scene with{Camera=frame.Scene.Camera with{Eye=new(float.NaN,0,0)}}});}catch(RenderContractException){rejected=true;}
        Check(rejected&&state.Frames==17&&renderer.InspectColorHistory().Select(h=>(h.ReadBuffer,h.Frames)).SequenceEqual(held.Select(h=>(h.ReadBuffer,h.Frames))),"invalid frame leaves history buffers and successful metadata untouched");
        var cut=state.Prepare(frame.Scene.Camera,1920,1080,"changed-light-or-geometry",true);ApplyTemporal(renderer,cut);renderer.CapturePipelineDevelopment(frame);state.Commit(cut);
        var reset=renderer.ReadPipelineTensor("user-buffer-gi-temporal");Check(reset.Where((v,i)=>i%4==3).All(v=>v is 0 or 1),"cut scene or LOD revision discards every old GI age");
        renderer.ResetTemporalHistory("cold-restart");state.Reset();var cold=state.Prepare(frame.Scene.Camera,1920,1080,"static");ApplyTemporal(renderer,cold);renderer.CapturePipelineDevelopment(frame);state.Commit(cold);
        Check(renderer.ReadPipelineTensor("user-buffer-gi-filtered").SequenceEqual(first!),"cold restore restarts the deterministic sampling sequence");
        renderer.ResetTemporalHistory("diagnostic-complete");
        using var log=File.Create(Path.Combine(output,"temporal-quality.json"));using var w=new System.Text.Json.Utf8JsonWriter(log);w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("acceptedPixels",accepted);w.WriteNumber("oracleMaximumError",oracleError);w.WriteNumber("rawSquaredError",rawError);w.WriteNumber("temporalSquaredError",temporalError);w.WriteNumber("errorRatio",temporalError/rawError);w.WriteStartArray("checks");foreach(var c in checks)w.WriteStringValue(c);w.WriteEndArray();w.WriteEndObject();
    }
    private static void VerifyMotion(ForwardRenderer renderer,ForwardFrameInput frame,string output)
    {
        var checks=new List<string>();void Check(bool ok,string label){if(!ok)throw new Exception("SSGI_MOTION_GPU: "+label);checks.Add(label);}
        void Draw(ForwardFrameInput f,int phase=0,float reuse=1,ScreenGlobalIlluminationReactiveFrame? reactive=null){
            var values=Enumerable.Range(0,32).ToDictionary(i=>"ssgiR"+i,i=>new[]{0f});values.Add("ssgiReuse",[reuse]);
            if(reactive is not null)foreach(var p in reactive.Uniforms)values[p.Key]=p.Value;
            renderer.SetColorUniforms("user-gi-temporal",values);renderer.SetColorUniforms("user-gi-trace",new Dictionary<string,float[]>{{"ssgiPhase",[phase]},{"ssgiTraversal",[1]},{"ssgiDepthSkip",[2]}});renderer.CapturePipelineDevelopment(f);
        }
        renderer.ResetTemporalHistory("motion-quality");Draw(frame,0,0);Draw(frame,1);
        var prior=renderer.ReadPipelineTensor("user-buffer-gi-temporal");var priorGuide=renderer.ReadPipelineTensor("user-buffer-gi-surface");
        var moved=frame with{Scene=frame.Scene with{Instances=frame.Scene.Instances.Select(i=>i.ObjectId==1?i with{World=i.World*Matrix4x4.CreateTranslation(.12f,0,0)}:i).ToArray()}};
        Draw(moved,2);var current=renderer.ReadPipelineTensor("user-buffer-gi-filtered");var result=renderer.ReadPipelineTensor("user-buffer-gi-temporal");var guide=renderer.ReadPipelineTensor("user-buffer-gi-surface");
        int width=960,height=540,movingAccepted=0,donorShifted=0,ambiguous=0;float maximum=0;var table=RenderMotionTable.Create(moved,frame,1920,1080);
        for(int y=0;y<height;y++)for(int x=0;x<width;x++){
            int at=(y*width+x)*4;if(guide[at+2]!=1||guide[at+3]!=0||result[at+3]<=1)continue;
            var uv=new Vector2((Math.Min(2*x+1,1919)+.5f)/1920,(Math.Min(2*y+1,1079)+.5f)/1080);var sample=table.Sample(uv,guide[at],1);CheckSample(sample.Valid);
            float fx=sample.PreviousUv.X*width,fy=sample.PreviousUv.Y*height;const float tie=1f/64;
            int[] xs=new[]{Math.Clamp((int)MathF.Floor(fx-tie),0,width-1),Math.Clamp((int)MathF.Floor(fx+tie),0,width-1)}.Distinct().ToArray();
            int[] ys=new[]{Math.Clamp((int)MathF.Floor(fy-tie),0,height-1),Math.Clamp((int)MathF.Floor(fy+tie),0,height-1)}.Distinct().ToArray();
            if(xs.Length*ys.Length>1)ambiguous++;movingAccepted++;if((int)fx!=x||(int)fy!=y)donorShifted++;
            float[] lows=new float[3],highs=new float[3];
            for(int c=0;c<3;c++){
                float lo=current[at+c],hi=lo;
                for(int yy=-1;yy<=1;yy++)for(int xx=-1;xx<=1;xx++){int near=(Math.Clamp(y+yy,0,height-1)*width+Math.Clamp(x+xx,0,width-1))*4;if(guide[at]<1&&guide[near]<1&&guide[at+2]==guide[near+2]&&guide[at+3]==guide[near+3]&&Math.Abs(guide[at]-guide[near])<.00025f){lo=Math.Min(lo,current[near+c]);hi=Math.Max(hi,current[near+c]);}}
                lows[c]=lo;highs[c]=hi;
            }
            float best=float.PositiveInfinity;
            foreach(int py in ys)foreach(int px in xs){int old=(py*width+px)*4;if(priorGuide[old+2]!=1||priorGuide[old+3]!=0||prior[old+3]<1||Math.Min(32,prior[old+3]+1)!=result[at+3])continue;float error=0;
                for(int c=0;c<3;c++){float weight=Math.Min(.9f,prior[old+3]/(prior[old+3]+1));float expected=current[at+c]+(Math.Clamp(prior[old+c],lows[c],highs[c])-current[at+c])*weight;error=Math.Max(error,Math.Abs(expected-result[at+c]));}best=Math.Min(best,error);}
            maximum=Math.Max(maximum,best);
        }
        void CheckSample(bool ok){if(!ok)throw new Exception("SSGI_MOTION_CPU_DONOR");}
        Check(movingAccepted>100&&donorShifted>100&&maximum<.00003f,"moving rigid receiver reprojects to shifted donor and agrees with CPU blend oracle");
        Check(renderer.InspectRenderMotion() is{ReprojectionValid:true,MatchedObjects:6},"successful rigid table retains all six current incarnations");
        var reactive=new ScreenGlobalIlluminationReactiveState();var first=reactive.Prepare(frame.Scene);reactive.Commit(first);var changed=reactive.Prepare(moved.Scene);
        renderer.ResetTemporalHistory("reactive-quality");Draw(frame,0,0);Draw(frame,1);Draw(moved,2,1,changed);
        result=renderer.ReadPipelineTensor("user-buffer-gi-temporal");current=renderer.ReadPipelineTensor("user-buffer-gi-filtered");guide=renderer.ReadPipelineTensor("user-buffer-gi-surface");
        int localRejected=0,farRetained=0,violations=0;var view=RenderViewInputs.Create(moved.Scene.Camera);
        for(int y=0;y<height;y++)for(int x=0;x<width;x++){int at=(y*width+x)*4;if(guide[at]>=1)continue;var pos=view.Sample(new Vector2((Math.Min(2*x+1,1919)+.5f)/1920,(Math.Min(2*y+1,1079)+.5f)/1080),guide[at]).WorldPosition;
            bool inside=changed.Regions.Any(r=>r.Contains(pos));if(inside){localRejected++;if(result[at+3]!=1||!result.AsSpan(at,3).SequenceEqual(current.AsSpan(at,3)))violations++;}else if(result[at+3]>1)farRetained++;
        }
        Check(localRejected>100&&farRetained>100&&violations==0,"changed geometry rejects exact current GI locally while unaffected floor retains history");
        reactive.Commit(changed);Draw(moved,3,1,reactive.Prepare(moved.Scene));Check(renderer.ReadPipelineTensor("user-buffer-gi-temporal").Where((v,i)=>i%4==3&&v>1).Count()>100,"unchanged geometry resumes accumulation after local reactive frame");
        var incarnated=moved with{Scene=moved.Scene with{Instances=moved.Scene.Instances.Select(i=>i.ObjectId==1?i with{MotionIdentity="new-life"}:i).ToArray()}};Draw(incarnated,4);
        result=renderer.ReadPipelineTensor("user-buffer-gi-temporal");guide=renderer.ReadPipelineTensor("user-buffer-gi-surface");Check(Enumerable.Range(0,result.Length/4).Where(i=>guide[i*4+2]==1&&guide[i*4+3]==0).All(i=>result[i*4+3]==1),"same ID new incarnation never reuses old moving receiver GI");
        int sphere=frame.Scene.Instances.Single(i=>i.ObjectId==2).MeshIndex;
        Draw(frame,0,0);Draw(frame,1);
        foreach(float weight in new[]{0f,.25f,.5f,.75f,1f}){
            var fade=frame with{Scene=frame.Scene with{Instances=frame.Scene.Instances.Select(i=>i.ObjectId==2?i with{MeshIndex=6,LodCrossfade=new(sphere,weight)}:i).ToArray()}};Draw(fade,5);
            result=renderer.ReadPipelineTensor("user-buffer-gi-temporal");guide=renderer.ReadPipelineTensor("user-buffer-gi-surface");Check(renderer.InspectRenderMotion()!.MatchedObjects==5&&Enumerable.Range(0,result.Length/4).Where(i=>guide[i*4+2]==2&&guide[i*4+3]==0).All(i=>result[i*4+3]==1),"LOD coverage "+weight+" rejects transitioning identity and retains stable Motion");
        }
        var held=renderer.InspectColorHistory();var motionHeld=renderer.InspectRenderMotion();bool refused=false;
        try{renderer.DrawPipeline(frame with{Scene=frame.Scene with{Instances=frame.Scene.Instances.Select(i=>i.ObjectId==1?i with{World=Matrix4x4.CreateScale(0)}:i).ToArray()}});}catch(RenderContractException){refused=true;}
        Check(refused&&renderer.InspectRenderMotion()!.Frames==motionHeld!.Frames&&renderer.InspectColorHistory().Select(h=>(h.ReadBuffer,h.Frames)).SequenceEqual(held.Select(h=>(h.ReadBuffer,h.Frames))),"failed world transform commits neither Motion nor GI history");
        renderer.ResetTemporalHistory("motion-diagnostic-complete");Draw(frame,0,0);
        using var log=File.Create(Path.Combine(output,"motion-quality.json"));using var w=new System.Text.Json.Utf8JsonWriter(log);w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("nearestTieRadiusHalfTexels",1f/64);w.WriteNumber("ambiguousDonors",ambiguous);w.WriteNumber("movingAcceptedPixels",movingAccepted);w.WriteNumber("shiftedDonorPixels",donorShifted);w.WriteNumber("oracleMaximumError",maximum);w.WriteNumber("localRejectedPixels",localRejected);w.WriteNumber("farRetainedPixels",farRetained);w.WriteNumber("reactiveViolations",violations);w.WriteStartArray("checks");foreach(var c in checks)w.WriteStringValue(c);w.WriteEndArray();w.WriteEndObject();
    }
    public static void Run(string[] args)
    {
        if(args.Length<2)throw new Exception("shaders new-output [--self-test] [--reload directory] [--reload-test changed invalid] [--resume checkpoint]");
        string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);bool test=args.Contains("--self-test");
        string? reload=null,changed=null,invalid=null,resume=null;
        for(int a=2;a<args.Length;a++){if(args[a]=="--self-test")continue;if(args[a]=="--reload")reload=Path.GetFullPath(args[++a]);else if(args[a]=="--reload-test"){changed=Path.GetFullPath(args[++a]);invalid=Path.GetFullPath(args[++a]);}else if(args[a]=="--resume")resume=Path.GetFullPath(args[++a]);else throw new Exception("WINDOW_ARGUMENT");}
        if(Directory.Exists(output))throw new Exception("OUTPUT_EXISTS");Directory.CreateDirectory(output);
        InputActionBinding[] bindings=[new("sampling",InputSource.Keyboard,"i"),new("offscreen",InputSource.Keyboard,"f"),new("temporal",InputSource.Keyboard,"t"),new("forward",InputSource.Keyboard,"w"),new("forward",InputSource.Keyboard,"s",Polarity:-1),new("move",InputSource.Keyboard,"d"),new("move",InputSource.Keyboard,"a",Polarity:-1),new("up",InputSource.Keyboard,"e"),new("up",InputSource.Keyboard,"q",Polarity:-1),new("look",InputSource.Mouse,"right"),new("look.x",InputSource.Mouse,"dx",InputActionMode.Delta,-10000,10000),new("look.y",InputSource.Mouse,"dy",InputActionMode.Delta,-10000,10000),new("lights",InputSource.Keyboard,"l"),new("detail",InputSource.Keyboard,"k"),new("gi",InputSource.Keyboard,"g"),new("reload",InputSource.Keyboard,"r"),new("app.exit",InputSource.Keyboard,"key-79")];
        var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("SSGI | G: ON/OFF | RMB + WASD/QE | F10",1280,720));
        string S(string p)=>Path.Combine(shaders,p);
        var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(S("browser-surface/surface.dpv")));
        if(!Directory.Exists(Path.Combine(AppContext.BaseDirectory,"render"))&&(package.MaterialPrograms?.Programs["surface"].Fragment.IrSha256!=SurfaceRecipe.Fragment().IrSha256||package.Deferred?.Lighting.Program.IrSha256!=SurfaceRecipe.LightingProgram().IrSha256))throw new Exception("SURFACE_SHADER_PRODUCTS_OUTDATED");
        var demo=new SceneDemo(){AnimateLights=test};Vector3 eye=new(6,4,8);float yaw=-.55f,pitch=-.3f;long baseTick=0;
        if(resume is not null){using var saved=System.Text.Json.JsonDocument.Parse(File.ReadAllText(resume));var s=saved.RootElement;baseTick=s.GetProperty("tick").GetInt64();var e=s.GetProperty("eye").EnumerateArray().Select(v=>v.GetSingle()).ToArray();eye=new(e[0],e[1],e[2]);yaw=s.GetProperty("yaw").GetSingle();pitch=s.GetProperty("pitch").GetSingle();if(baseTick<0||baseTick>long.MaxValue-180||e.Any(v=>!float.IsFinite(v))||!float.IsFinite(yaw)||!float.IsFinite(pitch))throw new Exception("RESUME_STATE");}
        string initial=reload??Path.Combine(AppContext.BaseDirectory,"render");SceneReloadCandidate? accepted=Directory.Exists(initial)?SceneReloadCandidate.Load(initial):null;
        var renderer=(accepted is null?package:DevelopmentPipelinePackage.Load(accepted.PipelinePayload())).CreateGpuPresentationRenderer();
        var temporal=new ScreenGlobalIlluminationTemporalState();var reactive=new ScreenGlobalIlluminationReactiveState();long lastTemporalTick=long.MinValue;ForwardFrameInput? benchmarkFrame=null;
        var presenter=renderer.CreateWindowPresenter(window.Handle);long size=window.SizeRevision;int count=0,moves=0;var cameras=new HashSet<string>();
        bool giEnabled=true,temporalEnabled=true,offscreenEnabled=true,importanceEnabled=true;long retiredPresents=0;var retirements=new List<(long Created,long Destroyed,long PresentCreated,long PresentDestroyed,long Opened,long Closed)>();var reloadEvents=new List<(string Result,string Generation,string Code,long Tick)>();
        void Retired(ForwardRenderer old,ForwardWindowPresenter? oldPresenter){oldPresenter?.Dispose();old.Dispose();var g=old.Resources();var p=oldPresenter?.Resources();retiredPresents+=p?.PresentCount??0;if(g.Live!=0||p?.Live>0||p?.NtHandlesOpened!=p?.NtHandlesClosed)throw new Exception("RELOAD_RESOURCE_LEAK");retirements.Add((g.Created,g.Destroyed,p?.Created??0,p?.Destroyed??0,p?.NtHandlesOpened??0,p?.NtHandlesClosed??0));}
        bool TryReload(string path,ForwardFrameInput live,bool failGpu=false,bool failConnection=false)
        {
            ForwardRenderer? next=null;ForwardWindowPresenter? nextPresenter=null;bool committed=false;
            try{
                var candidate=SceneReloadCandidate.Load(path);var candidateFrame=candidate.Frame(live,baseTick+count,demo.CastShadows,demo.Polished);
                var candidatePackage=DevelopmentPipelinePackage.Load(candidate.PipelinePayload());
                if(candidate.Plan.InspectMaterialPrograms().Any(p=>candidatePackage.MaterialPrograms?.Programs[p.Id].Fragment.IrSha256!=p.Fragment.IrSha256)||candidatePackage.Deferred?.Lighting.Program.IrSha256!=candidate.Plan.InspectPasses()[0].Program?.IrSha256)throw new Exception("RELOAD_PLAN_PRODUCT_MISMATCH");
                next=candidatePackage.CreateGpuPresentationRenderer();
                if(failGpu)candidateFrame=candidateFrame with{Scene=candidateFrame.Scene with{Camera=candidateFrame.Scene.Camera with{Exposure=float.NaN}}};
                next.DrawPipeline(candidateFrame);
                var old=renderer;var oldPresenter=presenter;oldPresenter.Dispose();
                try{if(failConnection)throw new Exception("RELOAD_TEST_CONNECTION_FAILURE");nextPresenter=next.CreateWindowPresenter(window.Handle);}
                catch{var p=oldPresenter.Resources();retiredPresents+=p.PresentCount;retirements.Add((0,0,p.Created,p.Destroyed,p.NtHandlesOpened,p.NtHandlesClosed));presenter=old.CreateWindowPresenter(window.Handle);throw;}
                renderer=next;presenter=nextPresenter;accepted=candidate;committed=true;temporal.Reset();reactive.Reset();lastTemporalTick=long.MinValue;
                reloadEvents.Add(("accepted",candidate.Generation,"",baseTick+count));Retired(old,oldPresenter);return true;
            }catch(Exception e){if(committed)throw;Console.Error.WriteLine("Reload candidate rejected: "+e);reloadEvents.Add(("rejected",accepted?.Generation??"sdk",e.Message,baseTick+count));return false;}
            finally{if(!committed&&next is not null)Retired(next,nextPresenter);}
        }
        byte[]? nearHistory=null,middleHistory=null,heldHistory=null;var jitter=new List<string>();var lodWatch=System.Diagnostics.Stopwatch.StartNew();
        float[]? highDepth=null,midDepth=null;uint[]? highIds=null,midIds=null;
        try{while(window.IsOpen)
        {
            var snapshot=window.PumpEvents();if(!window.IsOpen)break;count++;
            if(test)
            {
                if(count==60)eye=new(16,10,24);if(count==90)eye=new(6,4,8);
                if(count is >=40 and <=60)eye=Vector3.Lerp(new(6,4,8),new(16,10,24),(count-40)/20f);
                if(count is >=70 and <=90)eye=Vector3.Lerp(new(16,10,24),new(6,4,8),(count-70)/20f);
                if(count is >=120 and <=171){eye=new(0,1,count>=132?(count%2==0?15.1f:14.9f):15);yaw=0;pitch=0;}
                if(count is >=100 and <=115){input.Submit(new(InputSource.Mouse,"test","right",1));input.Submit(new(InputSource.Mouse,"test","dx",5));input.Submit(new(InputSource.Keyboard,"test","w",1));}
                else {input.Release(InputSource.Mouse,"test");input.Release(InputSource.Keyboard,"test");}snapshot=input.TakeSnapshot();
            }
            if(!test&&snapshot["sampling"].Pressed){importanceEnabled=!importanceEnabled;SetOffscreen(renderer,offscreenEnabled?1:0,sampling:importanceEnabled?1:0);temporal.Reset();renderer.ResetTemporalHistory("sampling-toggle");}
            if(!test&&snapshot["offscreen"].Pressed){offscreenEnabled=!offscreenEnabled;SetOffscreen(renderer,offscreenEnabled?1:0,sampling:importanceEnabled?1:0);temporal.Reset();renderer.ResetTemporalHistory("offscreen-toggle");}
            if(!test&&snapshot["gi"].Pressed){giEnabled=!giEnabled;renderer.SetColorUniforms("user-gi-composite",new Dictionary<string,float[]>{{"ssgiStrength",[giEnabled?1:0]}});}
            if(!test&&snapshot["temporal"].Pressed)temporalEnabled=!temporalEnabled;
            Vector3 before=eye;
            if(test){demo.CastShadows=count!=25;demo.Polished=count!=35;demo.LocalLights=count!=20;demo.ForceDetail=count==66;}else{if(snapshot["lights"].Pressed)demo.LocalLights=!demo.LocalLights;if(snapshot["detail"].Pressed)demo.ForceDetail=!demo.ForceDetail;}long drawTick=test&&count is 20 or 21 or 22?10:test&&count==66?baseTick+65:baseTick+count;
            if(snapshot["look"].Active){yaw+=snapshot["look.x"].Value*.003f;pitch=Math.Clamp(pitch-snapshot["look.y"].Value*.003f,-1.3f,1.3f);}
            Vector3 forward=new(MathF.Sin(yaw),0,-MathF.Cos(yaw)),right=new(MathF.Cos(yaw),0,MathF.Sin(yaw));eye+=(forward*snapshot["forward"].Value+right*snapshot["move"].Value+Vector3.UnitY*snapshot["up"].Value)*(.016f*8);
            if(before!=eye)moves++;cameras.Add(eye+"/"+yaw+"/"+pitch);
            if(window.Width<1||window.Height<1){Thread.Sleep(10);continue;}
            if(size!=window.SizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);size=window.SizeRevision;}
            demo.LodTimestampMicroseconds=test?count*15625L+(count>=64?250000:0):(long)(lodWatch.Elapsed.TotalSeconds*1_000_000);
            if(test&&count is >=120 and <=171){drawTick=120;demo.LodTimestampMicroseconds=count switch{120 or 121=>0,122=>62500,123=>125000,124=>187500,125 or 126 or 127 or 128 or 129=>250000,130=>312500,_=>375000+Math.Max(0,count-132)*15625L};}
            if(test&&count==120){demo.CrossfadeState.Clear();demo.Input(demo.Frame(new(0,1,1),0,0,window.Width/(float)window.Height,120));}
            if(test&&count==121)demo.Input(demo.Frame(new(0,1,16),0,0,window.Width/(float)window.Height,120));
            var frame=demo.Frame(eye,yaw,pitch,window.Width/(float)window.Height,drawTick);
            if(test&&count==127)demo.CrossfadeState.Restore(middleHistory!,frame.ToForwardFrameInput().Scene,demo.LodGroups,demo.LodTimestampMicroseconds);
            if(test&&count==128){bool refused=false;try{demo.CrossfadeState.Restore([0,1,2],frame.ToForwardFrameInput().Scene,demo.LodGroups,demo.LodTimestampMicroseconds);}catch(RenderContractException){refused=true;}if(!refused||!demo.CrossfadeState.Save().SequenceEqual(heldHistory!))throw new Exception("LOD_BAD_RESTORE");}
            if(test&&count==129)demo.Input(demo.Frame(new(0,1,13.9f),0,0,window.Width/(float)window.Height,120));
            demo.Web.Update(demo.Input(frame));
            var live=demo.Input(frame);
            if(test&&count==120)nearHistory=demo.CrossfadeState.Save();if(test&&count==123)middleHistory=demo.CrossfadeState.Save();if(test&&count==127)heldHistory=demo.CrossfadeState.Save();
            if(test&&count is >=132 and <=171){string mesh=live.Scene.Meshes[live.Scene.Instances.Single(i=>i.ObjectId==2).MeshIndex].Id;jitter.Add(mesh);if(mesh!="sphere")throw new Exception("LOD_JITTER");}
            if(snapshot["reload"].Pressed&&reload is not null)TryReload(reload,live);
            if(test&&changed is not null){string priorGeneration=accepted!.Generation;if(count==45&&!TryReload(changed,live))throw new Exception("RELOAD_VALID_FAILED");if(count==50&&(TryReload(invalid!,live)||accepted!.Generation!=priorGeneration))throw new Exception("RELOAD_BAD_REPLACED_ACCEPTED");if(count==55&&!TryReload(initial,live))throw new Exception("RELOAD_RETURN_FAILED");if(count==70&&(TryReload(changed,live,true)||accepted!.Generation!=priorGeneration))throw new Exception("RELOAD_GPU_FAILURE_REPLACED_ACCEPTED");if(count==80&&(TryReload(changed,live,false,true)||accepted!.Generation!=priorGeneration))throw new Exception("RELOAD_CONNECTION_FAILURE_REPLACED_ACCEPTED");}
            var drawing=accepted?.Frame(live,drawTick,demo.CastShadows,demo.Polished)??live;var currentLights=demo.LightValues(drawTick,(accepted?.Plan??demo.Plan).InspectLightingBindings().First().Lighting);renderer.SetDeferredSceneLights(currentLights,includeOutputs:true);if(test&&count==22){bool rejected=false;try{renderer.SetDeferredSceneLights(new(currentLights.Lights.Select(l=>l.Id=="sun"?RenderLight.Directional("sun",Vector3.UnitY,Vector3.One,3,true):l)));}catch(RenderContractException){rejected=true;}if(!rejected)throw new Exception("INVALID_SHADOW_LIGHT_ACCEPTED");}
            if(test&&count==128){bool refused=false;var bad=drawing with{Scene=drawing.Scene with{Instances=drawing.Scene.Instances.Select(i=>i.ObjectId==2?i with{LodCrossfade=i.LodCrossfade! with{Weight=float.NaN}}:i).ToArray()}};try{renderer.DrawPipeline(bad);}catch(RenderContractException){refused=true;}if(!refused)throw new Exception("LOD_INVALID_GPU_FRAME_ACCEPTED");}
            string? capture=test?count switch{10=>"near",20=>"lights-off",21=>"lights-on",22=>"lights-rejected",25=>"no-shadow",35=>"matte",46=>"reloaded",50=>"middle",51=>"rejected",65=>"far",66=>"far-detail",73=>"gpu-rejected",115=>"mouse-move",120=>"cf-high",121=>"cf-0",122=>"cf-25",123=>"cf-50",124=>"cf-75",125=>"cf-100",127=>"cf-restored",128=>"cf-rejected",129=>"cf-reversed",131=>"cf-return",144=>"benchmark-reference",160=>"benchmark-adaptive",171=>"cf-jitter",180=>"final",_=>null}:null;
            bool benchmark=test&&count is >=140 and <=171;
            if(benchmark){benchmarkFrame??=drawing with{Scene=drawing.Scene with{Camera=demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0).ToForwardFrameInput().Scene.Camera}};drawing=benchmarkFrame;}
            var regionFrame=reactive.Prepare(drawing.Scene);
            var temporalFrame=temporal.Prepare(drawing.Scene.Camera,1920,1080,Revision(drawing,currentLights)+(giEnabled?"1":"0"),benchmark||regionFrame.Reset||drawing.Binding.Tick<lastTemporalTick||!temporalEnabled||capture is not null||drawing.TemporalResetReason is not null);ApplyTemporal(renderer,temporalFrame,regionFrame);if(benchmark){SetOffscreen(renderer,1,sampling:count<156?0:1);renderer.SetColorUniforms("user-gi-trace",new Dictionary<string,float[]>{{"ssgiPhase",[0]},{"ssgiTraversal",[1]},{"ssgiDepthSkip",[2]}});}
            var shown=presenter.Present(drawing,capture is not null);renderer.CompletePendingFrames();temporal.Commit(temporalFrame);reactive.Commit(regionFrame);lastTemporalTick=drawing.Binding.Tick;
            if(shown.ImageReadbackBytes!=0||shown.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_READBACK");
            if(capture is not null){var diagnostic=presenter.DiagnosticObservation();Png.Write(Path.Combine(output,capture+".png"),presenter.CaptureDiagnosticRgba(),(int)diagnostic.Width,(int)diagnostic.Height);var captured=new RenderWebScene(drawing,accepted?.Plan??demo.Plan,accepted?.Document.ShadowSceneId??SurfaceRecipe.SceneId);File.WriteAllText(Path.Combine(output,capture+".json"),captured.FrameJson);File.WriteAllText(Path.Combine(output,capture+"-lights.json"),currentLights.ToJson());}
            if(test&&count is 120 or 123 or 125){var planes=renderer.CapturePipelineDevelopment(drawing);if(count==120){highDepth=planes.Depth;highIds=planes.ObjectIds;}else if(count==123){midDepth=planes.Depth;midIds=planes.ObjectIds;}else{int common=0,mismatch=0,holes=0;int width=1920;for(int k=0;k<planes.Depth.Length;k++)if(highIds![k]==2&&planes.ObjectIds[k]==2){common++;float expected=RenderLodCrossfade.Rank(k%width,k/width)<.5f?planes.Depth[k]:highDepth![k];if(BitConverter.SingleToInt32Bits(expected)!=BitConverter.SingleToInt32Bits(midDepth![k]))mismatch++;if(midIds![k]!=2)holes++;}if(common<100||mismatch!=0||holes!=0)throw new Exception("LOD_DEPTH_MASK_MISMATCH:"+common+"/"+mismatch+"/"+holes);File.WriteAllText(Path.Combine(output,"crossfade-quality.json"),"{\"status\":\"passed\",\"commonPixels\":"+common+",\"depthMaskMismatches\":"+mismatch+",\"identityHoles\":"+holes+"}");}}
            if(test&&count==10){var depth=renderer.ReadDeferredShadow();if(!depth.Any(d=>d<.99f)||renderer.InspectDeferredShadows().Single().CasterDraws!=drawing.Scene.Instances.Count(i=>i.CastShadow))throw new Exception("SHADOW_PRODUCER");File.WriteAllBytes(Path.Combine(output,"shadow-depth.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(depth.AsSpan()).ToArray());}
            if(test&&count==10){VerifyHiZ(renderer,drawing,output);VerifyGi(renderer,drawing,accepted is null?package:DevelopmentPipelinePackage.Load(accepted.PipelinePayload()),currentLights,output);VerifyTemporal(renderer,drawing,output);VerifyMotion(renderer,drawing,output);VerifyOffscreen(renderer,drawing,accepted is null?package:DevelopmentPipelinePackage.Load(accepted.PipelinePayload()),output);VerifyImportance(renderer,drawing,accepted is null?package:DevelopmentPipelinePackage.Load(accepted.PipelinePayload()),currentLights,output);temporal.Reset();reactive.Reset();}
            if(test&&count==25&&renderer.ReadDeferredShadow().Any(d=>d!=1))throw new Exception("SHADOW_CLEAR");
            if(test&&count==180)break;
            if(!test)Thread.Sleep(1);
        }}finally{presenter.Dispose();renderer.Dispose();}
        var gpu=renderer.Resources();var present=presenter.Resources();
        if(test)File.WriteAllText(Path.Combine(output,"benchmark-modes.json"),"{\"reference\":[140,155],\"adaptive\":[156,171],\"warmup\":4,\"samplesPerMode\":12,\"frozenFrame\":true,\"phase\":0,\"reuse\":0,\"presentOrdinalBase\":1,\"referenceDepthSkip\":2,\"adaptiveDepthSkip\":2,\"referenceOffscreenStrength\":1,\"adaptiveOffscreenStrength\":1,\"referenceSampling\":0,\"adaptiveSampling\":1}");
        if(test)File.WriteAllText(Path.Combine(output,"lod.json"),"{\"status\":\"passed\",\"jitterFrames\":"+jitter.Count+",\"topologyChanges\":0,\"save\":\""+Convert.ToBase64String(nearHistory!)+"\"}");
        if(test&&(count!=180||moves<16||cameras.Count<18)||gpu.Live!=0||present.Live!=0||present.NtHandlesOpened!=present.NtHandlesClosed)throw new Exception("SCENE_WINDOW_VERIFICATION");
        using var stream=File.Create(Path.Combine(output,"window.json"));using var w=new System.Text.Json.Utf8JsonWriter(stream);
        w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("presents",present.PresentCount+retiredPresents);w.WriteNumber("cameraCount",cameras.Count);w.WriteNumber("movementFrames",moves);w.WriteNumber("rendererCreated",gpu.Created);w.WriteNumber("rendererDestroyed",gpu.Destroyed);w.WriteNumber("presenterCreated",present.Created);w.WriteNumber("presenterDestroyed",present.Destroyed);w.WriteNumber("handlesOpened",present.NtHandlesOpened);w.WriteNumber("handlesClosed",present.NtHandlesClosed);w.WriteNumber("ordinaryReadbacks",0);w.WriteEndObject();
        using(var log=File.Create(Path.Combine(output,"reload.json")))using(var r=new System.Text.Json.Utf8JsonWriter(log)){r.WriteStartObject();r.WriteString("status","passed");r.WriteString("generation",accepted?.Generation);r.WriteNumber("tick",baseTick+count);r.WriteNumber("resumedTick",baseTick);r.WriteStartArray("events");foreach(var e in reloadEvents){r.WriteStartObject();r.WriteString("result",e.Result);r.WriteString("generation",e.Generation);r.WriteString("code",e.Code);r.WriteNumber("tick",e.Tick);r.WriteEndObject();}r.WriteEndArray();r.WriteStartArray("retired");foreach(var g in retirements){r.WriteStartObject();r.WriteNumber("created",g.Created);r.WriteNumber("destroyed",g.Destroyed);r.WriteNumber("presenterCreated",g.PresentCreated);r.WriteNumber("presenterDestroyed",g.PresentDestroyed);r.WriteNumber("handlesOpened",g.Opened);r.WriteNumber("handlesClosed",g.Closed);r.WriteEndObject();}r.WriteEndArray();r.WriteEndObject();}
        using(var save=File.Create(Path.Combine(output,"restart.json")))using(var r=new System.Text.Json.Utf8JsonWriter(save)){r.WriteStartObject();r.WriteNumber("tick",baseTick+count);r.WriteNumber("yaw",yaw);r.WriteNumber("pitch",pitch);r.WriteStartArray("eye");r.WriteNumberValue(eye.X);r.WriteNumberValue(eye.Y);r.WriteNumberValue(eye.Z);r.WriteEndArray();r.WriteEndObject();}
    }
}
#endif
