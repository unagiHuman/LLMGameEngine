using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Silk.NET.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int EngineLimitsRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||!options.TryAdd(args[i],args[++i]))return 2;}
        string output=Path.GetFullPath(options["--output"]),root=Path.GetFullPath(options["--engine-root"]);
        if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")))};
        try
        {
            EngineLimitsCpu(output);
            using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));
            var scalar=EngineLimitsScalar();var native=EngineLimitsNative(ShaderCapacity.DeviceBudget);var nodes=EngineLimitsNodes(ShaderCapacity.DeviceBudget);
            var samples=EngineLimitsSamples(ShaderCapacity.DeviceBudget,9);
            var packages=new[]{scalar,native,nodes,samples}.Select(p=>cooker.Cook(p,RenderShaderKind.Compute).Package).ToArray();
            CompositionInspectBudgetChecks(packages[0],output);
            CompositionInspectLegacyBoundary(packages[0],cooker.Cook(EngineLimitsSamples(ShaderCapacity.Standard,8),RenderShaderKind.Compute).Package,output);
            Check("limits-cook-boundaries",packages[1].Program.NativeFunctions.Length==33&&packages[2].Program.Nodes.Length==4097&&packages[3].Program.Resources.Length==9,"Native33、nodes4097、資源9を実Cookし、既存1MiB製品契約を維持。");
            var large=EngineLimitsPlan(packages,RenderResourceProfile.DeviceBudget);
            File.WriteAllText(Path.Combine(output,"large-color.json"),ColorPipelineJson.Write(large));
            var restored=ColorPipelineJson.Load(Path.Combine(output,"large-color.json"));
            Check("limits-color-json-roundtrip",ColorPipelineJson.Write(restored)==ColorPipelineJson.Write(large)&&restored.InspectHistory().Length==7,"新schema36を同byteで往復。");
            EngineLimitsReject("limits-old-color-schema",()=>ColorPipelineJson.Load(EngineLimitsDowngrade(Path.Combine(output,"large-color.json"),35,"ComposedGeometry")));
            foreach(var profile in new[]{RenderResourceProfile.Standard,RenderResourceProfile.Extended,RenderResourceProfile.ExtendedGeometry,RenderResourceProfile.ComposedGeometry})
                EngineLimitsReject("limits-old-author-passes-"+profile,()=>EngineLimitsPlan(packages,profile));
            var common=EngineLimitsCommon(scalar,output);
            var commonBuild=VulkanRenderAuthoring.Compile(common,cooker);
            Check("limits-common-lowering",commonBuild.Succeeded,string.Join(";",commonBuild.Diagnostics.Select(d=>d.Code)));
            if(gpu)
            {
                string shaders=Path.GetFullPath(options["--shaders"]);
                var devices=EngineLimitsDevices(output);
                EngineLimitsDefaultDevice(shaders,devices.Single(d=>d.VendorId==0x10de),report,output);
                foreach(var device in devices)EngineLimitsGpu(packages,commonBuild.RequirePlan(),shaders,device,report,output);
                report.GpuStatus="passed";
            }
            Check("limits-all-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"全ownerと失敗候補のnative回収。");
            report.Status="passed";
        }
        catch(Exception e){report.Status="failed";report.Failure=e.ToString();Console.Error.WriteLine(e);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
    private static void CompositionInspectLegacyBoundary(PostShaderPackage scalar,PostShaderPackage sampled,string output)
    {
        var names=Enumerable.Range(0,15).Select(i=>"alternative"+i.ToString("D2")+new string('x',35)).Concat(["omit"]).ToArray();
        var requests=new List<RenderRequirement>{new("geometry",true,["forward-v1"])};
        for(int i=0;i<15;i++)requests.Add(new("optional"+i.ToString("D2"),false,names));
        ColorPipelinePlan Make(bool device)
        {
            var b=new RenderTargetCompositionBuilder();if(device)b.Colors.UseDeviceBudget(new RenderBudgetPolicy());else b.Colors.UseResourceProfile(RenderResourceProfile.ComposedGeometry);
            var f=b.Forward("geometry","scene","view");var buffers=new List<RenderStorageBuffer>();
            for(int i=0;i<31;i++)
            {
                string suffix=i.ToString("D2")+new string('x',45);var buffer=b.Colors.StorageBuffer("b"+suffix,new(2,2));
                if(i<8)b.Colors.Compute("p"+suffix,scalar,buffer,RenderComputeUpdateMode.WhenInputsChange,new Dictionary<string,float[]>{{"gain",[.25f]}});
                else b.Colors.Compute("p"+suffix,sampled,buffer,samples:Enumerable.Range(0,8).ToDictionary(n=>"sample"+n,n=>ColorSampleBinding.Buffer(buffers[n],TextureFilter.Nearest)));
                buffers.Add(buffer);
            }
            return b.Compile(f.Color,RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities(),requests);
        }
        var devicePlan=Make(true);var legacyPlan=Make(false);string full=RenderTargetCompositionJson.Write(devicePlan.Composition!);
        var a=devicePlan.Composition!;var b=legacyPlan.Composition!;var ap=a.InspectPasses();var bp=b.InspectPasses();var ar=a.InspectResources();var br=b.InspectResources();
        Check("inspect-legacy-boundary-equivalent",a.Identity!=b.Identity&&ap.Length==bp.Length&&ar.Length==br.Length&&
            ap.Zip(bp).All(x=>x.First.Id==x.Second.Id&&x.First.Kind==x.Second.Kind&&x.First.Inputs.SequenceEqual(x.Second.Inputs)&&x.First.Outputs.SequenceEqual(x.Second.Outputs)&&x.First.RequiredImplementations.SequenceEqual(x.Second.RequiredImplementations)&&x.First.LoweredPasses.SequenceEqual(x.Second.LoweredPasses)&&x.First.ShaderCacheKey==x.Second.ShaderCacheKey)&&
            ar.Zip(br).All(x=>x.First.Id==x.Second.Id&&x.First.Kind==x.Second.Kind&&x.First.Format==x.Second.Format&&x.First.Meaning==x.Second.Meaning&&x.First.Extent==x.Second.Extent&&x.First.Usage.SequenceEqual(x.Second.Usage)&&x.First.Ownership==x.Second.Ownership&&x.First.Producer==x.Second.Producer&&x.First.LoweredResource==x.Second.LoweredResource),"両profileのPass／Resourceは一致。Identityは既存どおりresource profileを含むため異なる。");
        long bytes=Encoding.UTF8.GetByteCount(full);File.WriteAllText(Path.Combine(output,"composition-legacy-boundary.json"),full);
        Check("inspect-legacy-boundary-large",bytes>65536,$"同じ旧件数内の宣言：DeviceBudget全文 {bytes} byte。");
        try{_=RenderTargetCompositionJson.Write(legacyPlan.Composition!);throw new InvalidOperationException("旧presetのInspect上限で拒否されなかった");}
        catch(RenderContractException e){Check("inspect-legacy-boundary-reject",e.Code=="TARGET_INSPECT_BOUNDS"&&e.Message.Contains("65536",StringComparison.Ordinal)&&e.Message.Contains("legacy-profile",StringComparison.Ordinal),e.Message);}
    }
    private static void CompositionInspectBudgetChecks(PostShaderPackage scalar,string output)
    {
        ColorPipelinePlan Make(long budget)
        {
            var b=new RenderTargetCompositionBuilder();b.Colors.UseDeviceBudget(new RenderBudgetPolicy().WithCompositionInspectBudget(budget));
            var forward=b.Forward("geometry","scene","view");
            for(int i=0;i<350;i++)
            {
                var buffer=b.Colors.StorageBuffer("inspection-buffer-"+i,new(2,2));
                b.Colors.Compute("inspection-compute-"+i,scalar,buffer,RenderComputeUpdateMode.WhenInputsChange,new Dictionary<string,float[]>{{"gain",[.25f]}});
            }
            return b.Compile(forward.Color,RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities());
        }
        var plan=Make(RenderBudgetPolicy.DefaultCompositionInspectBytes);var composition=plan.Composition!;
        string full=RenderTargetCompositionJson.Write(composition);long bytes=Encoding.UTF8.GetByteCount(full);
        var passes=composition.InspectPasses();var resources=composition.InspectResources();string summary=RenderTargetCompositionJson.WriteSummary(composition);string detail=RenderTargetCompositionJson.WriteDetail(composition,"pass",passes[0].Id);string resource=RenderTargetCompositionJson.WriteDetail(composition,"resource",resources[0].Id);
        using var summaryDoc=JsonDocument.Parse(summary);using var detailDoc=JsonDocument.Parse(detail);using var resourceDoc=JsonDocument.Parse(resource);
        Check("inspect-large-full-summary-detail",bytes>65536&&summaryDoc.RootElement.GetProperty("passCount").GetInt32()==passes.Length&&summaryDoc.RootElement.GetProperty("resourceCount").GetInt32()==resources.Length&&detailDoc.RootElement.GetProperty("id").GetString()==passes[0].Id&&resourceDoc.RootElement.GetProperty("id").GetString()==resources[0].Id,$"全文 {bytes} byte、要約と指定Pass／Resource詳細。");
        EngineLimitsReject("inspect-missing-id",()=>RenderTargetCompositionJson.WriteDetail(composition,"pass","not-present"));
        File.WriteAllText(Path.Combine(output,"composition-large.json"),full);
        string serialized=ColorPipelineJson.Write(plan);File.WriteAllText(Path.Combine(output,"composition-large-plan.json"),serialized);
        Check("inspect-budget-roundtrip",RenderTargetCompositionJson.Write(ColorPipelineJson.Load(Path.Combine(output,"composition-large-plan.json")).Composition!)==full,"保存復元後も全文同byte。");
        var limited=Make(65536);File.WriteAllText(Path.Combine(output,"composition-limited-plan.json"),ColorPipelineJson.Write(limited));
        var restoredLimited=ColorPipelineJson.Load(Path.Combine(output,"composition-limited-plan.json"));
        Check("inspect-explicit-budget-roundtrip",restoredLimited.BudgetPolicy.CompositionInspectBytes==65536,"明示した Inspect 予算を保存復元。");
        try{_=RenderTargetCompositionJson.Write(restoredLimited.Composition!);throw new InvalidOperationException("予算超過を拒否しなかった");}
        catch(RenderContractException e){Check("inspect-declared-budget-reject",e.Code=="TARGET_INSPECT_BOUNDS"&&e.Message.Contains("65536",StringComparison.Ordinal)&&e.Message.Contains("DeviceBudget.CompositionInspectBytes",StringComparison.Ordinal),e.Message);}
        EngineLimitsReject("inspect-budget-maximum",()=>new RenderBudgetPolicy().WithCompositionInspectBudget(RenderBudgetPolicy.MaximumCompositionInspectBytes+1));
    }
    private static void EngineLimitsReject(string name,Action action)
    {
        try{action();}catch(Exception e)when(e is RenderContractException or ShaderBuildException){Check(name,true,e.Message);return;}
        throw new InvalidOperationException("拒否されなかった："+name);
    }
    private static void EngineLimitsCpu(string output)
    {
        RenderGraphDefinition Definition(int resources,int passes)=>new(Enumerable.Range(0,resources).Select(i=>new GraphResource("r"+i,"buffer","float32",false,null)).ToArray(),
            Enumerable.Range(0,passes).Select(i=>new GraphPass("p"+i,"境界fixture",Enumerable.Range(i*resources/passes,(i+1)*resources/passes-i*resources/passes).Select(r=>new GraphAccess("r"+r,"compute-write")).ToArray(),[],"fixture","")).ToArray());
        var boundary=Definition(129,65);var graph=RenderGraphCompiler.Compile(boundary,RenderGraphCapacity.DeviceBudget);
        Check("limits-graph-129-65",graph.Resources.Length==129&&graph.Passes.Length==65,"件数で拒否せず、CPU宣言予算内で受理。");
        EngineLimitsReject("limits-old-graph-129",()=>RenderGraphCompiler.Compile(Definition(129,64),RenderGraphCapacity.ExtendedGeometry));
        EngineLimitsReject("limits-old-graph-65",()=>RenderGraphCompiler.Compile(Definition(128,65),RenderGraphCapacity.ExtendedGeometry));
        EngineLimitsReject("limits-graph-input-budget",()=>RenderGraphCompiler.Compile(boundary,RenderGraphCapacity.DeviceBudget,100));
        var large=Definition(600,300);var timer=Stopwatch.StartNew();var compiled=RenderGraphCompiler.Compile(large,RenderGraphCapacity.DeviceBudget);timer.Stop();
        Check("limits-graph-hundreds",compiled.Passes.Length==300,"600資源／300Pass："+timer.Elapsed.TotalMilliseconds.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+"ms。性能認証ではない。");
        var cycle=new RenderGraphDefinition([new("r","buffer","float32",true,null){InitialAccess="host-write"}],
            [new("a","",[new("r","compute-read")],["b"],"",""),new("b","",[new("r","compute-read")],["a"],"","")]);
        EngineLimitsReject("limits-cycle-safe",()=>RenderGraphCompiler.Compile(cycle,RenderGraphCapacity.DeviceBudget));
        EngineLimitsReject("limits-old-native33",()=>EngineLimitsNative(ShaderCapacity.Standard));
        EngineLimitsReject("limits-old-nodes4097",()=>EngineLimitsNodes(ShaderCapacity.Standard));
        EngineLimitsReject("limits-old-shader-resources9",()=>EngineLimitsSamples(ShaderCapacity.Standard,9));
        var input=new ShaderGraphBuilder(ShaderCapacity.DeviceBudget,128);EngineLimitsReject("limits-shader-input-budget",()=>input.Constant(Vector4.One));
        foreach(var item in new[]{("native",EngineLimitsNative(ShaderCapacity.DeviceBudget)),("nodes",EngineLimitsNodes(ShaderCapacity.DeviceBudget)),("samples",EngineLimitsSamples(ShaderCapacity.DeviceBudget,9))})
        {
            File.WriteAllText(Path.Combine(output,item.Item1+".ir.json"),item.Item2.CanonicalJson);
            Check("limits-shader-roundtrip-"+item.Item1,ShaderProgram.ParseJson(item.Item2.CanonicalJson).CanonicalJson==item.Item2.CanonicalJson,"schema34と宣言予算を同byteで往復。");
            using var json=JsonDocument.Parse(item.Item2.CanonicalJson);
            EngineLimitsReject("limits-old-shader-decoder-"+item.Item1,()=>ShaderProgram.ParseJson(json.RootElement.GetProperty("program").GetRawText()));
        }
    }
    private static ShaderProgram EngineLimitsScalar()
    {
        var g=new ShaderGraphBuilder();var gain=g.Uniform<ShaderFloat>("gain");return g.Build("limitsScalar",g.Compose(g.Broadcast(gain),gain));
    }
    private static ShaderProgram EngineLimitsNative(ShaderCapacity capacity)
    {
        var g=new ShaderGraphBuilder(capacity);var sum=g.Constant(0f);
        for(int i=0;i<33;i++){string name="limitsNative"+i;g.RegisterNative(new(name,ShaderValueType.Float,ShaderSemantic.None,[],"0.01",[ShaderStage.Compute],["float32"]));sum=g.Add(sum,g.Call<ShaderFloat>(name));}
        return g.Build("limitsNativeBoundary",g.Compose(g.Broadcast(sum),sum));
    }
    private static ShaderProgram EngineLimitsNodes(ShaderCapacity capacity)
    {
        var g=new ShaderGraphBuilder(capacity);g.ReuseComputeConstantProofs();for(int i=0;i<4096;i++)g.Constant(0f,source:new("fixture",1));
        return g.Build("limitsNodeBoundary",g.Constant(new Vector4(.125f),source:new("fixture",1)));
    }
    private static ShaderProgram EngineLimitsSamples(ShaderCapacity capacity,int count)
    {
        var g=new ShaderGraphBuilder(capacity);var uv=g.Input<ShaderFloat2>("uv");var lod=g.Constant(0f);var sum=g.Constant(Vector4.Zero);
        for(int i=0;i<count;i++)sum=g.Add(sum,g.Sample(g.StorageBuffer("sample"+i),uv,lod));
        return g.Build("limitsResourceBoundary",sum);
    }
    private static ColorPipelinePlan EngineLimitsPlan(PostShaderPackage[] packages,RenderResourceProfile profile,RenderBudgetPolicy? policy=null)
    {
        var b=new ColorPipelineBuilder(profile);if(profile==RenderResourceProfile.DeviceBudget)b.UseDeviceBudget(policy??new(128L*1024*1024));
        var buffers=new List<RenderStorageBuffer>();
        for(int i=0;i<161;i++)
        {
            var buffer=b.StorageBuffer("b"+i,new(2,2));buffers.Add(buffer);
            b.Compute("c"+i,packages[0],buffer,RenderComputeUpdateMode.WhenInputsChange,new Dictionary<string,float[]>{{"gain",[.25f]}});
        }
        for(int i=0;i<7;i++){var h=b.NumericHistory("h"+i,new RenderBufferExtent(2,2));b.StoreHistory(h,buffers[i]);}
        for(int i=1;i<3;i++){var buffer=b.StorageBuffer("extra"+i,new(2,2));b.Compute("extra"+i,packages[i],buffer);}
        var sampled=b.StorageBuffer("sampled",new(2,2));b.Compute("sampled",packages[3],sampled,samples:Enumerable.Range(0,9).ToDictionary(i=>"sample"+i,i=>ColorSampleBinding.Buffer(buffers[i],TextureFilter.Nearest)));
        return b.Build(b.ToneMap("tone",b.SceneColor));
    }
    private static RenderAuthoringPlan EngineLimitsCommon(ShaderProgram scalar,string output)
    {
        var b=new RenderAuthoringBuilder(RenderAuthoringResourceProfile.DeviceBudget,new(128L*1024*1024));
        var buffers=new List<RenderAuthoringStorageBuffer>();
        for(int i=0;i<33;i++){var buffer=b.StorageBuffer("b"+i,new(2,2));buffers.Add(buffer);b.Compute("c"+i,scalar,buffer,uniforms:new Dictionary<string,float[]>{{"gain",[.5f]}});}
        for(int i=0;i<7;i++){var h=b.NumericHistory("h"+i,new RenderAuthoringBufferExtent(2,2));b.StoreHistory(h,buffers[i]);}
        var plan=b.Build(b.ToneMap("tone",b.SceneColor));File.WriteAllText(Path.Combine(output,"large-common.json"),plan.CanonicalJson);
        Check("limits-common-33-7",plan.InspectBuffers().Length==33&&plan.InspectHistories().Length==7&&plan.InspectPasses().Length==34&&RenderAuthoringPlanJson.Parse(plan.CanonicalJson).Sha256==plan.Sha256,"共通作者の33Buffer／34Pass／7History、schema13のhash往復。");
        EngineLimitsReject("limits-old-common-schema",()=>RenderAuthoringPlanJson.Load(EngineLimitsDowngrade(Path.Combine(output,"large-common.json"),12,"BoundedComposition")));
        foreach(var profile in new[]{RenderAuthoringResourceProfile.Standard,RenderAuthoringResourceProfile.Extended,RenderAuthoringResourceProfile.BoundedComposition})
        {
            EngineLimitsReject("limits-old-common-buffers-"+profile,()=>{var old=new RenderAuthoringBuilder(profile);for(int i=0;i<33;i++)old.StorageBuffer("b"+i,new(2,2));});
            EngineLimitsReject("limits-old-common-histories-"+profile,()=>{var old=new RenderAuthoringBuilder(profile);for(int i=0;i<7;i++)old.NumericHistory("h"+i,new RenderAuthoringBufferExtent(2,2));});
        }
        return plan;
    }
    private static string EngineLimitsDowngrade(string path,int schema,string profile)
    {
        var value=JsonNode.Parse(File.ReadAllText(path))!.AsObject();value["schemaVersion"]=schema;value["resourceProfile"]=profile;value.Remove("deviceBudget");value.Remove("capability");
        string next=path+".legacy.json";File.WriteAllText(next,value.ToJsonString());return next;
    }
    private static void EngineLimitsGpu(PostShaderPackage[] packages,ColorPipelinePlan common,string shaders,LimitsDevice device,PipelineReport report,string output)
    {
        string id=device.VendorId==0x8086?"limits-intel":"limits-nvidia";
        var paths=EngineLimitsPaths(shaders) with{PhysicalDeviceIndex=device.Index};
        var settings=new RenderPipelineSettings(16,16,16,16);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var input=Input(report.BuildHash);
        var plan=EngineLimitsPlan(packages,RenderResourceProfile.DeviceBudget);
        using var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=plan});
        try
        {
            var caps=renderer.Capabilities;var limits=caps.Limits!;report.Device=renderer.DeviceInfo;
            File.WriteAllText(Path.Combine(output,id+"-capabilities.json"),RenderTargetCompositionJson.WriteCapabilities(caps));
            bool intel=device.VendorId==0x8086;
            Check(id+"-facts",renderer.DeviceInfo.VendorId==device.VendorId&&renderer.DeviceInfo.DeviceId==device.DeviceId&&renderer.DeviceInfo.Name==device.Name&&renderer.DeviceInfo.DeviceType==device.Type.ToString()&&!VulkanDeviceSelection.IsTranslationLayer(renderer.DeviceInfo.Name)&&limits.MaxImageDimension2D==(intel?16384u:32768u)&&limits.MaxUniformBufferRange==(intel?134217724u:65536u)&&limits.MaxStorageBufferRange==(intel?1073741820u:uint.MaxValue)&&limits.MaxPushConstantsSize==256&&limits.MaxBoundDescriptorSets==32&&limits.MaxPerStageDescriptorStorageBuffers==(intel?200u:1048576u)&&limits.MaxPerStageDescriptorStorageImages==(intel?16u:1048576u),"選択した実deviceの識別と設計書3章の安定値を照合。heap budgetは瞬間値として保存。");
            Check(id+"-all-table-limits",limits.MaxImageDimensionCube==limits.MaxImageDimension2D
                &&limits.MaxPerStageDescriptorSamplers==(intel?64u:1048576u)&&limits.MaxPerStageDescriptorUniformBuffers==(intel?200u:1048576u)
                &&limits.MaxPerStageDescriptorSampledImages==(intel?200u:1048576u)&&limits.MaxPerStageDescriptorInputAttachments==(intel?7u:1048576u)
                &&limits.MaxPerStageResources==(intel?200u:uint.MaxValue)&&limits.MaxDescriptorSetSamplers==(intel?576u:1048576u)
                &&limits.MaxDescriptorSetUniformBuffers==(intel?1800u:1048576u)&&limits.MaxDescriptorSetStorageBuffers==(intel?1800u:1048576u)
                &&limits.MaxDescriptorSetSampledImages==(intel?1800u:1048576u)&&limits.MaxDescriptorSetStorageImages==(intel?144u:1048576u)
                &&limits.MaxDescriptorSetInputAttachments==(intel?7u:1048576u)&&limits.MaxDescriptorSetUniformBuffersDynamic==(intel?16u:15u)&&limits.MaxDescriptorSetStorageBuffersDynamic==16
                &&limits.MaxColorAttachments==8&&limits.MaxFragmentOutputAttachments==8&&limits.MaxVertexInputAttributes==32&&limits.MaxVertexInputBindings==32
                &&limits.MaxVertexInputBindingStride==(intel?4095u:2048u)&&limits.MaxComputeWorkGroupInvocations==1024
                &&limits.MaxComputeWorkGroupSize==new RenderLimit3(1024,1024,64)&&limits.MaxComputeWorkGroupCount==(intel?new RenderLimit3(65536,65536,65536):new RenderLimit3(2147483647,65535,65535))
                &&limits.MaxComputeSharedMemorySize==(intel?32768u:49152u)&&limits.MaxFramebufferWidth==limits.MaxImageDimension2D&&limits.MaxFramebufferHeight==limits.MaxImageDimension2D
                &&limits.MaxMemoryAllocationCount==(intel?4189118u:uint.MaxValue),"設計表の全descriptor／workgroup／画像／framebuffer／allocation上限を照合。");
            Check(id+"-memory",caps.Memory!.Heaps.All(h=>h.Size>0)&&caps.Memory.HasMemoryBudget,"選択deviceのheap size/budget/usageを取得。");
            Check(id+"-heap-size",caps.Memory.Heaps.Single(h=>h.DeviceLocal).Size==(intel?17024409600UL:8334082048UL),"heap sizeを設計書と照合。budget/usageの一致は瞬間値のため要求しない。");
            var auto=caps.Memory.CreateConservativeAutomaticPolicy();Check(id+"-automatic-policy",auto.NativeBytes>0&&auto.NativeBytes<=256L*1024*1024,"自動presetの暫定値を取得。代表Sceneでの最適値認証ではない。");
            var capture=renderer.CapturePipeline(input);
            Check(id+"-large-exec",capture.Graph.Resources.Length>129&&capture.Graph.Passes.Length>128&&capture.ColorRgba.Length==16*16*4&&capture.GpuTimestamps.Length==capture.Graph.Passes.Length,
                $"完成Graph {capture.Graph.Resources.Length}資源／{capture.Graph.Passes.Length}Passを実行。timestamp配列のpool経路も使用。");
            Check(id+"-native33-output",renderer.ReadPipelineTensor("user-buffer-extra1").All(v=>Math.Abs(v-.33f)<.00001f),"33Native呼出しのGPU値を独立した定数和と比較。");
            Check(id+"-nodes4097-output",renderer.ReadPipelineTensor("user-buffer-extra2").All(v=>v==.125f),"4097nodesを持つShaderのGPU結果。");
            Check(id+"-resources9-output",renderer.ReadPipelineTensor("user-buffer-sampled").All(v=>v==2.25f),"自動binding4buffer＋1imageを含む最終ABIで資源9の結果を比較。");
            _=renderer.CapturePipeline(input);
            int change=0;foreach(int changed in new[]{0,32,64,0})
            {
                renderer.SetColorUniforms("user-c"+changed,new Dictionary<string,float[]>{{"gain",[.5f+changed/128f+(change++)/16f]}});
                var frame=renderer.CapturePipeline(input);
                Check(id+"-reuse-index-"+changed+"-"+Checks.Count,frame.Graph.Passes.Single(p=>p.Id=="user-c"+changed).SourceSymbol!="ForwardRenderer.ReuseComputeResult"&&frame.Graph.Passes.Where(p=>p.Id.StartsWith("user-c",StringComparison.Ordinal)&&p.Id!="user-c"+changed).All(p=>p.SourceSymbol=="ForwardRenderer.ReuseComputeResult"),"全skip集合を比較し、index0/32/64を区別。");
            }
            var before=renderer.InspectResourceBudget();
            Check(id+"-budget-inspection",before.NativeAllocationBytes==renderer.Resources().AllocationBytes&&before.OtherOwnerNativeBytes==0&&before.KnownLogicalPayloadBytes>0&&before.ApplicationCommittedBytes==before.NativeAllocationBytes,"論理payloadをnativeと重複加算しない。全History両面を論理一覧に含む。");
            uint excessive=checked(limits.MaxPerStageDescriptorStorageBuffers+1);
            var bindings=new[]{new RenderDescriptorBinding(0,0,DescriptorType.StorageBuffer,excessive,ShaderStageFlags.ComputeBit)};
            var forged=limits with{MaxPerStageDescriptorStorageBuffers=uint.MaxValue,MaxDescriptorSetStorageBuffers=uint.MaxValue,MaxPerStageResources=uint.MaxValue};
            RenderDescriptorBudget.Validate(forged,bindings,1);
            EngineLimitsReject(id+"-offline-cannot-override",()=>renderer.ValidateDeviceBindings(bindings,1));
            EngineLimitsReject(id+"-device-bound-sets",()=>renderer.ValidateDeviceBindings([],checked(limits.MaxBoundDescriptorSets+1)));
            EngineLimitsReject(id+"-device-push",()=>renderer.ValidateDeviceBindings([],0,checked(limits.MaxPushConstantsSize+1)));
        }
        finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
        using(var commonRenderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=common}))
        {
            try
            {
                var frame=commonRenderer.CapturePipeline(input);
                Check(id+"-common-gpu",common.InspectBuffers().Length==33&&common.InspectHistory().Length==7
                    &&commonRenderer.ReadPipelineTensor("user-buffer-b0").All(v=>v==.5f)&&frame.ColorRgba.Length==16*16*4,
                    "共通作者33Buffer／7HistoryをVulkanへ変換し、GPU値と描画を確認。");
            }
            finally{commonRenderer.Dispose();report.Teardowns.Add(commonRenderer.Resources());}
        }
        EngineLimitsBudgetFailure(packages,paths,settings,effects,input,report,id);
    }
    private static void EngineLimitsBudgetFailure(PostShaderPackage[] packages,ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,ForwardFrameInput input,PipelineReport report,string id)
    {
        var plan=EngineLimitsPlan(packages,RenderResourceProfile.DeviceBudget);
        using var session=new PipelineDevelopmentSession(paths,settings,effects with{ColorPipeline=plan});
        try
        {
            _=session.Capture(input);var warm=session.Capture(input);var histories=session.InspectColorHistory();var resources=session.Resources();long revision=session.Revision;
            var deniedPlan=EngineLimitsPlan(packages,RenderResourceProfile.DeviceBudget,new(resources.AllocationBytes+resources.AllocationBytes/2));
            var denied=session.TryApply(revision,settings,effects with{ColorPipeline=deniedPlan},input);
            Check(id+"-budget-reject",!denied.Applied&&denied.Code=="DEVICE_BUDGET_MEMORY"&&session.Revision==revision,"旧ownerと新候補の重複中に実native予算で拒否。");
            Check(id+"-candidate-cleanup",denied.CandidateTeardown is{Live:0,AllocationBytes:0}&&session.Resources().Live==resources.Live&&session.Resources().AllocationBytes==resources.AllocationBytes,"部分確保した失敗候補の全handleとメモリを回収。");
            if(denied.CandidateTeardown is {} teardown)report.Teardowns.Add(teardown);
            Check(id+"-history-kept",session.InspectColorHistory().SequenceEqual(histories)&&session.Capture(input).ColorRgba.SequenceEqual(warm.ColorRgba),"拒否前のHistory世代と旧描画を保持。");
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }
}
