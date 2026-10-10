using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed record WaterTimePoint(float Water, float Ground, Vector2 WaterGradient, Vector2 GroundGradient,
        Vector4 Current, Vector4 Previous, float Reactive);
    private static readonly WaterTimePoint[] WaterTimePoints = Enumerable.Range(0,16).Select(i =>
        new WaterTimePoint(new[] { -.04f,-.001f,0,.0001f,.001f,.004f,.008f,.012f,.016f,.020f,.024f,.0299f,.03f,.0301f,.05f,.1f }[i], 0,
            new(.1f+i*.02f,-.04f), new(-.07f,.03f),
            new(.04f+i*.035f,.1f+i*.01f,.15f,1),
            new(.04f+i*.035f+(i%4)*.1f,.1f+i*.01f,.15f,1), (i%4)/3f)).ToArray();

    /// <summary>Small same-device diagnostic of continuous film, explicit appearance confidence,
    /// geometry-accepted bright-to-dark temporal change and failed-candidate old-owner retention.</summary>
    private static int WaterTimeQualityGpuRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<args.Length;i++)
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;
        if(options.Count!=3)return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);
            string shaders=options["--shaders"];
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(16,16,16,16);
            var material=Input(report.BuildHash).Scene.Materials[0];
            var scene=new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddMaterial(material)
                .AddInstance("time-quality","quad",material.Id,Matrix4x4.Identity,1,false).AddCamera("view",ForwardCamera.Patch)
                .BuildFrame(Input(report.BuildHash).Binding,"view",shadowEnabled:false);
            var input=scene.ToForwardFrameInput();var filmOptions=new WaterFilmOptions();var appearanceOptions=new TemporalAppearanceOptions
            {AbsoluteColorTolerance=.02f,RelativeColorTolerance=.1f,RejectionMultiplier=3};
            RenderStorageBuffer? filmField=null,appearanceField=null;TemporalSurfaceHistoryComposition? baseline=null,adaptive=null;
            RenderShaderDefinition? sourceShader=null;RenderShaderParameter<ShaderFloat>? sourceClock=null;
            RenderColor Compose(RenderAuthoringComposer c,bool invalid=false)
            {
                c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
                var view=c.Deferred("time-view","world","view",WaterBaseLighting("timeLighting"),guideStorage:RenderDeferredGuideStorage.GBufferImage);
                filmField=c.Resources.StorageBuffer("time-film",new RenderBufferExtent(16,1));
                appearanceField=c.Resources.StorageBuffer("time-appearance",new RenderBufferExtent(16,1));
                var nb=new RenderShaderBuilder(RenderShaderKind.Compute);var ng=nb.Graph;var uv=ng.Input<ShaderFloat2>("uv");
                string F(float value)=>value.ToString("R",CultureInfo.InvariantCulture);
                string V2(Vector2 value)=>"float2("+F(value.X)+","+F(value.Y)+")";
                string V4(Vector4 value)=>"float4("+F(value.X)+","+F(value.Y)+","+F(value.Z)+","+F(value.W)+")";
                ShaderExpr<T> Pick<T>(string name,ShaderValueType kind,ShaderSemantic meaning,Func<WaterTimePoint,string> value)where T:struct
                {
                    string result=value(WaterTimePoints[^1]);
                    for(int i=WaterTimePoints.Length-2;i>=0;i--)result="(uv.x<"+F((i+1f)/WaterTimePoints.Length)+"?"+value(WaterTimePoints[i])+":"+result+")";
                    ng.EnsureNative(new(name,kind,meaning,[new("uv",ShaderValueType.Float2)],result,[ShaderStage.Compute],["float32"]));
                    return ng.Call<T>(name,null,ShaderValue.From(uv));
                }
                var water=Pick<ShaderFloat>("timeWater",ShaderValueType.Float,ShaderSemantic.None,p=>F(p.Water));
                var ground=Pick<ShaderFloat>("timeGround",ShaderValueType.Float,ShaderSemantic.None,p=>F(p.Ground));
                var wg=Pick<ShaderFloat2>("timeWaterGradient",ShaderValueType.Float2,ShaderSemantic.None,p=>V2(p.WaterGradient));
                var gg=Pick<ShaderFloat2>("timeGroundGradient",ShaderValueType.Float2,ShaderSemantic.None,p=>V2(p.GroundGradient));
                var film=WaterFilmAuthoring.Surface(nb,water,wg,ground,gg,filmOptions);
                var coverage=WaterFilmAuthoring.Coverage(nb,film.Height,ground,filmOptions);
                var current=Pick<ShaderFloat4>("timeCurrent",ShaderValueType.Float4,ShaderSemantic.LinearColor,p=>V4(p.Current));
                var previous=Pick<ShaderFloat4>("timePrevious",ShaderValueType.Float4,ShaderSemantic.LinearColor,p=>V4(p.Previous));
                var reactive=Pick<ShaderFloat>("timeReactive",ShaderValueType.Float,ShaderSemantic.None,p=>F(p.Reactive));
                var confidence=TemporalAppearanceAuthoring.ColorConfidence(nb,current,previous,appearanceOptions);
                var reactiveConfidence=TemporalAppearanceAuthoring.ReactiveConfidence(nb,reactive);
                var weight=TemporalAppearanceAuthoring.ScaleHistoryWeight(nb,ng.Constant(.8f),ng.Multiply(confidence,reactiveConfidence));
                ng.EnsureNative(new("timeFilmRecord",ShaderValueType.Float4,ShaderSemantic.None,
                    [new("height",ShaderValueType.Float),new("gradient",ShaderValueType.Float2),new("coverage",ShaderValueType.Float)],
                    "float4(height,gradient,coverage)",[ShaderStage.Compute],["float32"]));
                ng.EnsureNative(new("timeAppearanceRecord",ShaderValueType.Float4,ShaderSemantic.None,
                    [new("confidence",ShaderValueType.Float),new("reactive",ShaderValueType.Float),new("weight",ShaderValueType.Float)],
                    "float4(confidence,reactive,weight,1.0)",[ShaderStage.Compute],["float32"]));
                var numeric=nb.BuildComputePair("waterTimeNumeric",new("film",ng.Call<ShaderFloat4>("timeFilmRecord",null,ShaderValue.From(film.Height),ShaderValue.From(film.HeightGradient),ShaderValue.From(coverage))),
                    new("appearance",ng.Call<ShaderFloat4>("timeAppearanceRecord",null,ShaderValue.From(confidence),ShaderValue.From(reactiveConfidence),ShaderValue.From(weight))));
                c.ComputePair("time-numeric",numeric,new("film",filmField),new("appearance",appearanceField),RenderComputeUpdateMode.WhenInputsChange);
                var sb=new RenderShaderBuilder();var sg=sb.Graph;sourceClock=sb.HistoryClockUniform("timeAppearanceClock",0);
                sg.EnsureNative(new("timeChangingPatch",ShaderValueType.Float4,ShaderSemantic.LinearColor,
                    [new("uv",ShaderValueType.Float2),new("clock",ShaderValueType.Float)],
                    "float4(((uv.x>=0.5&&uv.x<0.5625)?(clock<0.5?0.8:0.04):0.8).xxx,1.0)",[ShaderStage.Compute],["float32"]));
                sourceShader=sb.Build("timeAppearanceSource",sg.Call<ShaderFloat4>("timeChangingPatch",null,
                    ShaderValue.From(sg.Input<ShaderFloat2>("uv")),ShaderValue.From(sourceClock.Expression)));
                var source=c.Color("time-source",view.Color,sourceShader);
                baseline=TemporalSurfaceHistoryAuthoring.Build(c,view,source,"time-baseline",options:new(){HistoryWeight=.8f});
                adaptive=TemporalSurfaceHistoryAuthoring.Build(c,view,source,"time-adaptive",options:new(){HistoryWeight=.8f},
                    appearanceConfidence:(b,a)=>invalid?b.Uniform("invalidConfidence",-1f).Expression
                        :TemporalAppearanceAuthoring.ColorConfidence(b,a.CurrentColor,a.PreviousColor,appearanceOptions));
                var db=new RenderShaderBuilder();var dg=db.Graph;var duv=dg.Input<ShaderFloat2>("uv");
                var oldStyle=dg.Sample(db.Color("baseline",baseline.Color,TextureFilter.Nearest),duv,dg.Constant(0f));
                var filmRead=dg.Sample(db.Buffer("film",filmField,TextureFilter.Nearest),duv,dg.Constant(0f));
                var appearanceRead=dg.Sample(db.Buffer("appearance",appearanceField,TextureFilter.Nearest),duv,dg.Constant(0f));
                dg.EnsureNative(new("timeDisplay",ShaderValueType.Float4,ShaderSemantic.LinearColor,
                    [new("adaptive",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("baseline",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("film",ShaderValueType.Float4),new("appearance",ShaderValueType.Float4)],
                    "float4(adaptive.r,baseline.r,film.w*appearance.x,1.0)",[ShaderStage.Compute],["float32"]));
                return c.Color("time-display",adaptive.Color,db.Build("waterTimeDisplay",dg.Call<ShaderFloat4>("timeDisplay",null,
                    ShaderValue.From(dg.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor)),ShaderValue.From(oldStyle),ShaderValue.From(filmRead),ShaderValue.From(appearanceRead))));
            }
            using var session=job.CreateSession(paths,settings,effects);
            try
            {
                report.Device=session.DeviceInfo;
                var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c),RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(applied,report);Check("water-time-public-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var activeAdaptive=adaptive!;var activeBaseline=baseline!;var activeSource=sourceShader!;var activeClock=sourceClock!;
                var activeFilm=filmField!;var activeAppearance=appearanceField!;
                int cooks=cooker.CookCount;long created=session.Resources().Created;long[] generations=session.InspectColorHistory().Select(h=>h.Generation).ToArray();
                Check("water-time-history-capacity",generations.Length==4,"Baseline and adaptive controls each use packed Surface+HDR; no appearance History was allocated.");
                ForwardFrameInput Frame(int tick)=>input with{Binding=input.Binding with{Tick=tick}};
                void Ordinary(int tick,string label)
                {
                    var result=session.Draw(Frame(tick));
                    Check("water-time-normal-transfer-zero-"+label,result.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},
                        "Ordinary rendering has no image transfer. Small subsequent tensor reads are explicit fixture diagnostics.");
                }
                Ordinary(1,"cold");
                var filmData=session.ReadPipelineTensor(activeFilm.ResourceId);var appearanceData=session.ReadPipelineTensor(activeAppearance.ResourceId);
                double filmError=0,appearanceError=0;var expectedFilm=new Vector4[16];var expectedAppearance=new Vector4[16];
                for(int i=0;i<WaterTimePoints.Length;i++)
                {
                    var point=WaterTimePoints[i];var evaluated=WaterFilmAuthoring.Evaluate(point.Water,point.WaterGradient,point.Ground,point.GroundGradient,filmOptions);
                    var cover=WaterFilmAuthoring.EvaluateCoverage(evaluated.Height,point.Ground,filmOptions);
                    expectedFilm[i]=new(evaluated.Height,evaluated.HeightGradient.X,evaluated.HeightGradient.Y,cover);
                    float confidence=TemporalAppearanceAuthoring.EvaluateColorConfidence(point.Current,point.Previous,appearanceOptions);
                    expectedAppearance[i]=new(confidence,1-point.Reactive,.8f*confidence*(1-point.Reactive),1);
                    for(int channel=0;channel<4;channel++)
                    {
                        filmError=Math.Max(filmError,Math.Abs(filmData[i*4+channel]-expectedFilm[i][channel]));
                        appearanceError=Math.Max(appearanceError,Math.Abs(appearanceData[i*4+channel]-expectedAppearance[i][channel]));
                    }
                }
                Check("water-time-numeric-finite",filmData.Length==64&&appearanceData.Length==64&&filmData.All(float.IsFinite)&&appearanceData.All(float.IsFinite),"Sixteen current-film and explicit confidence records are finite on the actual GPU.");
                Check("water-time-film-cpu-reference",filmError<.000015,"GPU height/analytic gradient/coverage matches independent double-precision CPU diagnostics; max error="+filmError.ToString("R",CultureInfo.InvariantCulture));
                Check("water-time-appearance-cpu-reference",appearanceError<.00002,"GPU discrepancy confidence/reactive/history weight matches independent double-precision CPU diagnostics; max error="+appearanceError.ToString("R",CultureInfo.InvariantCulture));
                WriteWaterTimeSamples(Path.Combine(output,"numeric-samples.json"),filmData,appearanceData,expectedFilm,expectedAppearance,filmError,appearanceError);
                var cold=session.ReadPipelineTensor(activeAdaptive.Color.ResourceId);
                Ordinary(2,"warm");var warm=session.ReadPipelineTensor(activeAdaptive.Color.ResourceId);
                Check("water-time-same-clock-hold",cold.SequenceEqual(warm),"Stable appearance at the same explicit clock is bit-identical across cold and warm resolves.");
                job.SetParameters(session,session.Revision,"user-time-source",activeSource.WithParameter(activeClock,1f));
                Ordinary(3,"change");var changed=session.ReadPipelineTensor(activeAdaptive.Color.ResourceId);var oldStyle=session.ReadPipelineTensor(activeBaseline.Color.ResourceId);
                int sample=(8*16+8)*4;
                Check("water-time-disappearing-patch-rejection",Math.Abs(changed[sample]-.04f)<.00002&&oldStyle[sample]>.55f
                    &&oldStyle[sample]-changed[sample]>.5f,
                    "Same geometry/id/depth and a bright 3x3 neighborhood accept the old donor in the control; appearance confidence rejects its disappearing bright patch. adaptive="+changed[sample]+", baseline="+oldStyle[sample]);
                Check("water-time-clock-keeps-generations",session.InspectColorHistory().Select(h=>h.Generation).SequenceEqual(generations),"An accepted declared clock edit changes appearance without resetting either control's surface/HDR History.");
                Ordinary(4,"changed-hold");var held=session.ReadPipelineTensor(activeAdaptive.Color.ResourceId);
                Check("water-time-changed-same-clock-hold",changed.SequenceEqual(held),"The rejected old patch becomes stable current appearance on the next same-clock completion.");
                Check("water-time-updates-reuse-owner",cooker.CookCount==cooks&&session.Resources().Created==created,"Accepted clock edits and focused diagnostic reads require no new Cook/native owner allocation.");
                byte[] owned=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"water-time.dpv"),owned);long revision=session.Revision,bytes=session.Resources().AllocationBytes;
                var package=DevelopmentPipelinePackage.Load(owned);
                Check("water-time-owned-clock",package.ColorPipeline!.UsesHistoryClocks,"The owned declaration persists appearance clock and public confidence IR, excluding runtime History pixels.");
                var rejected=job.TryApply(session,revision,scene,"world",settings,effects,c=>Compose(c,true),RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(rejected,report);
                Check("water-time-invalid-confidence-old-owner",!rejected.Applied&&rejected.Build is {Succeeded:true}
                    &&rejected.Diagnostics.Any(d=>d.Code=="COLOR_PASS_NONFINITE_RESULT")
                    &&rejected.Application?.CandidateTeardown is {Live:0,AllocationBytes:0}
                    &&session.Revision==revision&&session.Resources().AllocationBytes==bytes
                    &&owned.SequenceEqual(job.SaveCurrent(session)),"A finite out-of-range dynamic confidence fails candidate GPU validation and retains the exact old declaration/owner/revision.");
                Ordinary(5,"after-failure");
                Check("water-time-failed-candidate-keeps-warm",held.SequenceEqual(session.ReadPipelineTensor(activeAdaptive.Color.ResourceId))
                    &&session.InspectColorHistory().Select(h=>h.Generation).SequenceEqual(generations),"Rejected confidence does not reset or corrupt the accepted appearance History.");
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
            Check("water-time-native-reclaimed",report.Teardowns.Count>0&&report.Teardowns.All(t=>t.Created==t.Destroyed&&t.Live==0&&t.AllocationBytes==0),"Initial, failed candidate and final accepted GPU owner reclaim tracked resources and allocations.");
            report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
    private static void WriteWaterTimeSamples(string path,float[] film,float[] appearance,Vector4[] expectedFilm,Vector4[] expectedAppearance,double filmError,double appearanceError)
    {
        using var stream=File.Create(path);using var writer=new Utf8JsonWriter(stream,new(){Indented=true});writer.WriteStartObject();writer.WriteNumber("schemaVersion",1);
        writer.WriteString("scope","16 explicit film/gradient/coverage and linear HDR confidence/reactive/weight samples; actual tensor reads are fixture diagnostics");
        writer.WriteNumber("filmMaximumError",filmError);writer.WriteNumber("appearanceMaximumError",appearanceError);writer.WriteStartArray("samples");
        for(int i=0;i<16;i++)
        {
            writer.WriteStartObject();writer.WriteNumber("index",i);writer.WriteNumber("surfaceHeight",WaterTimePoints[i].Water);writer.WriteNumber("terrainHeight",WaterTimePoints[i].Ground);
            void Values(string key,IEnumerable<float> values){writer.WriteStartArray(key);foreach(float value in values)writer.WriteNumberValue(value);writer.WriteEndArray();}
            Values("expectedFilm",Enumerable.Range(0,4).Select(c=>expectedFilm[i][c]));Values("actualFilm",film.Skip(i*4).Take(4));
            Values("expectedAppearance",Enumerable.Range(0,4).Select(c=>expectedAppearance[i][c]));Values("actualAppearance",appearance.Skip(i*4).Take(4));writer.WriteEndObject();
        }
        writer.WriteEndArray();writer.WriteEndObject();
    }
}
