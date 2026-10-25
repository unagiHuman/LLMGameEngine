#if !BROWSER_SCENE_WASM
using System.Numerics;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.BrowserSurface;
internal static class Desktop
{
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
        foreach(var i in frame.Scene.Instances)value+="/"+i.ObjectId+"/"+i.SourceEntityId+"/"+i.MotionIdentity+"/"+frame.Scene.Meshes[i.MeshIndex].Id+"/"+i.MaterialIndex+"/"+i.World+"/"+i.LodCrossfade+"/"+i.CastShadow;
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
    }
    private static void ApplyTemporal(ForwardRenderer renderer,ScreenGlobalIlluminationTemporalFrame frame)
    {
        renderer.SetColorUniforms("user-gi-trace",new Dictionary<string,float[]>{{"ssgiPhase",[frame.Phase]}});
        renderer.SetColorUniforms("user-gi-temporal",frame.Uniforms);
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
    public static void Run(string[] args)
    {
        if(args.Length<2)throw new Exception("shaders new-output [--self-test] [--reload directory] [--reload-test changed invalid] [--resume checkpoint]");
        string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);bool test=args.Contains("--self-test");
        string? reload=null,changed=null,invalid=null,resume=null;
        for(int a=2;a<args.Length;a++){if(args[a]=="--self-test")continue;if(args[a]=="--reload")reload=Path.GetFullPath(args[++a]);else if(args[a]=="--reload-test"){changed=Path.GetFullPath(args[++a]);invalid=Path.GetFullPath(args[++a]);}else if(args[a]=="--resume")resume=Path.GetFullPath(args[++a]);else throw new Exception("WINDOW_ARGUMENT");}
        if(Directory.Exists(output))throw new Exception("OUTPUT_EXISTS");Directory.CreateDirectory(output);
        InputActionBinding[] bindings=[new("temporal",InputSource.Keyboard,"t"),new("forward",InputSource.Keyboard,"w"),new("forward",InputSource.Keyboard,"s",Polarity:-1),new("move",InputSource.Keyboard,"d"),new("move",InputSource.Keyboard,"a",Polarity:-1),new("up",InputSource.Keyboard,"e"),new("up",InputSource.Keyboard,"q",Polarity:-1),new("look",InputSource.Mouse,"right"),new("look.x",InputSource.Mouse,"dx",InputActionMode.Delta,-10000,10000),new("look.y",InputSource.Mouse,"dy",InputActionMode.Delta,-10000,10000),new("lights",InputSource.Keyboard,"l"),new("detail",InputSource.Keyboard,"k"),new("gi",InputSource.Keyboard,"g"),new("reload",InputSource.Keyboard,"r"),new("app.exit",InputSource.Keyboard,"key-79")];
        var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("SSGI | G: ON/OFF | RMB + WASD/QE | F10",1280,720));
        string S(string p)=>Path.Combine(shaders,p);
        var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(S("browser-surface/surface.dpv")));
        if(!Directory.Exists(Path.Combine(AppContext.BaseDirectory,"render"))&&(package.MaterialPrograms?.Programs["surface"].Fragment.IrSha256!=SurfaceRecipe.Fragment().IrSha256||package.Deferred?.Lighting.Program.IrSha256!=SurfaceRecipe.LightingProgram().IrSha256))throw new Exception("SURFACE_SHADER_PRODUCTS_OUTDATED");
        var demo=new SceneDemo();Vector3 eye=new(6,4,8);float yaw=-.55f,pitch=-.3f;long baseTick=0;
        if(resume is not null){using var saved=System.Text.Json.JsonDocument.Parse(File.ReadAllText(resume));var s=saved.RootElement;baseTick=s.GetProperty("tick").GetInt64();var e=s.GetProperty("eye").EnumerateArray().Select(v=>v.GetSingle()).ToArray();eye=new(e[0],e[1],e[2]);yaw=s.GetProperty("yaw").GetSingle();pitch=s.GetProperty("pitch").GetSingle();if(baseTick<0||baseTick>long.MaxValue-180||e.Any(v=>!float.IsFinite(v))||!float.IsFinite(yaw)||!float.IsFinite(pitch))throw new Exception("RESUME_STATE");}
        string initial=reload??Path.Combine(AppContext.BaseDirectory,"render");SceneReloadCandidate? accepted=Directory.Exists(initial)?SceneReloadCandidate.Load(initial):null;
        var renderer=(accepted is null?package:DevelopmentPipelinePackage.Load(accepted.PipelinePayload())).CreateGpuPresentationRenderer();
        var temporal=new ScreenGlobalIlluminationTemporalState();long lastTemporalTick=long.MinValue;
        var presenter=renderer.CreateWindowPresenter(window.Handle);long size=window.SizeRevision;int count=0,moves=0;var cameras=new HashSet<string>();
        bool giEnabled=true,temporalEnabled=true;long retiredPresents=0;var retirements=new List<(long Created,long Destroyed,long PresentCreated,long PresentDestroyed,long Opened,long Closed)>();var reloadEvents=new List<(string Result,string Generation,string Code,long Tick)>();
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
                renderer=next;presenter=nextPresenter;accepted=candidate;committed=true;temporal.Reset();lastTemporalTick=long.MinValue;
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
            demo.Web.Update(demo.Input(frame).Scene);
            var live=demo.Input(frame);
            if(test&&count==120)nearHistory=demo.CrossfadeState.Save();if(test&&count==123)middleHistory=demo.CrossfadeState.Save();if(test&&count==127)heldHistory=demo.CrossfadeState.Save();
            if(test&&count is >=132 and <=171){string mesh=live.Scene.Meshes[live.Scene.Instances.Single(i=>i.ObjectId==2).MeshIndex].Id;jitter.Add(mesh);if(mesh!="sphere")throw new Exception("LOD_JITTER");}
            if(snapshot["reload"].Pressed&&reload is not null)TryReload(reload,live);
            if(test&&changed is not null){string priorGeneration=accepted!.Generation;if(count==45&&!TryReload(changed,live))throw new Exception("RELOAD_VALID_FAILED");if(count==50&&(TryReload(invalid!,live)||accepted!.Generation!=priorGeneration))throw new Exception("RELOAD_BAD_REPLACED_ACCEPTED");if(count==55&&!TryReload(initial,live))throw new Exception("RELOAD_RETURN_FAILED");if(count==70&&(TryReload(changed,live,true)||accepted!.Generation!=priorGeneration))throw new Exception("RELOAD_GPU_FAILURE_REPLACED_ACCEPTED");if(count==80&&(TryReload(changed,live,false,true)||accepted!.Generation!=priorGeneration))throw new Exception("RELOAD_CONNECTION_FAILURE_REPLACED_ACCEPTED");}
            var drawing=accepted?.Frame(live,drawTick,demo.CastShadows,demo.Polished)??live;var currentLights=demo.LightValues(drawTick,(accepted?.Plan??demo.Plan).InspectLightingBindings().First().Lighting);renderer.SetDeferredSceneLights(currentLights,includeOutputs:true);if(test&&count==22){bool rejected=false;try{renderer.SetDeferredSceneLights(new(currentLights.Lights.Select(l=>l.Id=="sun"?RenderLight.Directional("sun",Vector3.UnitY,Vector3.One,3,true):l)));}catch(RenderContractException){rejected=true;}if(!rejected)throw new Exception("INVALID_SHADOW_LIGHT_ACCEPTED");}
            if(test&&count==128){bool refused=false;var bad=drawing with{Scene=drawing.Scene with{Instances=drawing.Scene.Instances.Select(i=>i.ObjectId==2?i with{LodCrossfade=i.LodCrossfade! with{Weight=float.NaN}}:i).ToArray()}};try{renderer.DrawPipeline(bad);}catch(RenderContractException){refused=true;}if(!refused)throw new Exception("LOD_INVALID_GPU_FRAME_ACCEPTED");}
            string? capture=test?count switch{10=>"near",20=>"lights-off",21=>"lights-on",22=>"lights-rejected",25=>"no-shadow",35=>"matte",46=>"reloaded",50=>"middle",51=>"rejected",65=>"far",66=>"far-detail",73=>"gpu-rejected",115=>"mouse-move",120=>"cf-high",121=>"cf-0",122=>"cf-25",123=>"cf-50",124=>"cf-75",125=>"cf-100",127=>"cf-restored",128=>"cf-rejected",129=>"cf-reversed",131=>"cf-return",171=>"cf-jitter",180=>"final",_=>null}:null;
            var temporalFrame=temporal.Prepare(drawing.Scene.Camera,1920,1080,Revision(drawing,currentLights)+(giEnabled?"1":"0"),drawing.Binding.Tick<lastTemporalTick||!temporalEnabled||capture is not null||drawing.TemporalResetReason is not null);ApplyTemporal(renderer,temporalFrame);
            var shown=presenter.Present(drawing,capture is not null);renderer.CompletePendingFrames();temporal.Commit(temporalFrame);lastTemporalTick=drawing.Binding.Tick;
            if(shown.ImageReadbackBytes!=0||shown.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_READBACK");
            if(capture is not null){var diagnostic=presenter.DiagnosticObservation();Png.Write(Path.Combine(output,capture+".png"),presenter.CaptureDiagnosticRgba(),(int)diagnostic.Width,(int)diagnostic.Height);var captured=new RenderWebScene(drawing.Scene,accepted?.Plan??demo.Plan,accepted?.Document.ShadowSceneId??SurfaceRecipe.SceneId);File.WriteAllText(Path.Combine(output,capture+".json"),captured.FrameJson);File.WriteAllText(Path.Combine(output,capture+"-lights.json"),currentLights.ToJson());}
            if(test&&count is 120 or 123 or 125){var planes=renderer.CapturePipelineDevelopment(drawing);if(count==120){highDepth=planes.Depth;highIds=planes.ObjectIds;}else if(count==123){midDepth=planes.Depth;midIds=planes.ObjectIds;}else{int common=0,mismatch=0,holes=0;int width=1920;for(int k=0;k<planes.Depth.Length;k++)if(highIds![k]==2&&planes.ObjectIds[k]==2){common++;float expected=RenderLodCrossfade.Rank(k%width,k/width)<.5f?planes.Depth[k]:highDepth![k];if(BitConverter.SingleToInt32Bits(expected)!=BitConverter.SingleToInt32Bits(midDepth![k]))mismatch++;if(midIds![k]!=2)holes++;}if(common<100||mismatch!=0||holes!=0)throw new Exception("LOD_DEPTH_MASK_MISMATCH:"+common+"/"+mismatch+"/"+holes);File.WriteAllText(Path.Combine(output,"crossfade-quality.json"),"{\"status\":\"passed\",\"commonPixels\":"+common+",\"depthMaskMismatches\":"+mismatch+",\"identityHoles\":"+holes+"}");}}
            if(test&&count==10){var depth=renderer.ReadDeferredShadow();if(!depth.Any(d=>d<.99f)||renderer.InspectDeferredShadows().Single().CasterDraws!=3)throw new Exception("SHADOW_PRODUCER");File.WriteAllBytes(Path.Combine(output,"shadow-depth.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(depth.AsSpan()).ToArray());}
            if(test&&count==10){VerifyGi(renderer,drawing,accepted is null?package:DevelopmentPipelinePackage.Load(accepted.PipelinePayload()),currentLights,output);VerifyTemporal(renderer,drawing,output);temporal.Reset();}
            if(test&&count==25&&renderer.ReadDeferredShadow().Any(d=>d!=1))throw new Exception("SHADOW_CLEAR");
            if(test&&count==180)break;
            if(!test)Thread.Sleep(1);
        }}finally{presenter.Dispose();renderer.Dispose();}
        var gpu=renderer.Resources();var present=presenter.Resources();
        if(test)File.WriteAllText(Path.Combine(output,"lod.json"),"{\"status\":\"passed\",\"jitterFrames\":"+jitter.Count+",\"topologyChanges\":0,\"save\":\""+Convert.ToBase64String(nearHistory!)+"\"}");
        if(test&&(count!=180||moves<16||cameras.Count<18)||gpu.Live!=0||present.Live!=0||present.NtHandlesOpened!=present.NtHandlesClosed)throw new Exception("SCENE_WINDOW_VERIFICATION");
        using var stream=File.Create(Path.Combine(output,"window.json"));using var w=new System.Text.Json.Utf8JsonWriter(stream);
        w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("presents",present.PresentCount+retiredPresents);w.WriteNumber("cameraCount",cameras.Count);w.WriteNumber("movementFrames",moves);w.WriteNumber("rendererCreated",gpu.Created);w.WriteNumber("rendererDestroyed",gpu.Destroyed);w.WriteNumber("presenterCreated",present.Created);w.WriteNumber("presenterDestroyed",present.Destroyed);w.WriteNumber("handlesOpened",present.NtHandlesOpened);w.WriteNumber("handlesClosed",present.NtHandlesClosed);w.WriteNumber("ordinaryReadbacks",0);w.WriteEndObject();
        using(var log=File.Create(Path.Combine(output,"reload.json")))using(var r=new System.Text.Json.Utf8JsonWriter(log)){r.WriteStartObject();r.WriteString("status","passed");r.WriteString("generation",accepted?.Generation);r.WriteNumber("tick",baseTick+count);r.WriteNumber("resumedTick",baseTick);r.WriteStartArray("events");foreach(var e in reloadEvents){r.WriteStartObject();r.WriteString("result",e.Result);r.WriteString("generation",e.Generation);r.WriteString("code",e.Code);r.WriteNumber("tick",e.Tick);r.WriteEndObject();}r.WriteEndArray();r.WriteStartArray("retired");foreach(var g in retirements){r.WriteStartObject();r.WriteNumber("created",g.Created);r.WriteNumber("destroyed",g.Destroyed);r.WriteNumber("presenterCreated",g.PresentCreated);r.WriteNumber("presenterDestroyed",g.PresentDestroyed);r.WriteNumber("handlesOpened",g.Opened);r.WriteNumber("handlesClosed",g.Closed);r.WriteEndObject();}r.WriteEndArray();r.WriteEndObject();}
        using(var save=File.Create(Path.Combine(output,"restart.json")))using(var r=new System.Text.Json.Utf8JsonWriter(save)){r.WriteStartObject();r.WriteNumber("tick",baseTick+count);r.WriteNumber("yaw",yaw);r.WriteNumber("pitch",pitch);r.WriteStartArray("eye");r.WriteNumberValue(eye.X);r.WriteNumberValue(eye.Y);r.WriteNumberValue(eye.Z);r.WriteEndArray();r.WriteEndObject();}
    }
}
#endif
