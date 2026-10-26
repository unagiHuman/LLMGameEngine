using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int EngineLimitsPhase1DProbeArchive(string legacy,string root,string shaders,string output)
    {
        if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        try
        {
            using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));
            var old=StaticProbePipelineAsset.Load(File.ReadAllBytes(legacy));var current=old.Package.ColorPipeline!;
            var geometry=current.Deferred?.DefaultGeometry;
            var material=cooker.CookMaterial(geometry?.Fragment??MaterialShaderAuthoring.SurfaceFragment(),geometry?.Vertex,screenData:true).Package;
            string S(string name)=>Path.Combine(shaders,name);
            var paths=new ForwardShaderPaths(S("forward.vert.spv"),S("hdr.frag.spv"),S("shadow.vert.spv"),S("ui.vert.spv"),S("ui.frag.spv"),S("forward.frag.spv.reflection.json"));
            var policy=new RenderBudgetPolicy(nativeBytes:2L<<30,inputBytes:64L<<20);
            var plan=new ColorPipelinePlan(current.Passes,current.OutputResource,current.Histories,current.Buffers,current.StorageBufferBudget,
                current.Images,RenderResourceProfile.DeviceBudget,current.GeometryInputs,current.MaterialInputs,policy){Deferred=current.Deferred};
            if(current.Composition is {} d)plan=new(plan.Passes,plan.OutputResource,plan.Histories,plan.Buffers,plan.StorageBufferBudget,
                plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs,policy){Deferred=plan.Deferred,
                Composition=new(d.GeometryId,d.SceneId,d.ViewId,d.Profile,d.CompiledAgainst,d.Requirements,plan)};
            var inner=DevelopmentPipelinePackage.Create(material,null,old.Package.Settings,paths,S("effects.comp.spv"),plan,old.Package.MaterialPrograms);
            var result=StaticProbePipelineAsset.Create(inner,old.Probes,old.Visibilities,old.Bindings,PhaseCArchive);
            File.WriteAllBytes(Path.Combine(output,"budget.tpb"),result.Save());
            Console.WriteLine("TPB3のConsole代表を生成しました。");return 0;
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
    private static int EngineLimitsPhase1DRestore(string archive,long inputBytes,string output,string color)
    {
        if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport();
        try
        {
            var package=RenderPipelineArchive.Load(RenderPipelineArchive.Read(archive,inputBytes),inputBytes);
            var scene=new RenderSceneBuilder();var mesh=scene.CreateGeometry(ForwardGeometry.Cube("cube"));
            var rgb=color=="red"?new System.Numerics.Vector4(.8f,.2f,.1f,1):new System.Numerics.Vector4(.2f,.5f,.8f,1);
            var material=scene.CreateOpaqueMaterial("blue",rgb);
            scene.CreateInstance("cube",mesh,material,System.Numerics.Matrix4x4.Identity,1,false);scene.AddCamera("main",ForwardCamera.Game);
            string hash=new('a',64);var input=scene.BuildFrame(new("budget-live",hash,"engine-limits-phase1d",Hash(System.Text.Encoding.UTF8.GetBytes("engine-limits-phase1d")),hash,0,1,1),"main",shadowEnabled:false);
            var renderer=package.CreateRenderer();
            try
            {
                var frame=renderer.CaptureComposition(input,"world");
                Check("phase1d-restored-graph-over128",frame.Graph.Resources.Length>128,"完成Graph資源="+frame.Graph.Resources.Length);
                Check("phase1d-restored-history",renderer.InspectColorHistory().Single().Frames>0,"別processの新しいHistoryで描画する。");
                var support=RenderBudgetSupport.Query(renderer);
                Check("phase1d-device-budget-query",support.Ownership.ApplicationLimitBytes==2L*1024*1024*1024&&support.DeviceLimits.MaxBoundDescriptorSets>0,"保存された予算と選択実deviceを取得。");
                File.WriteAllBytes(Path.Combine(output,"color.rgba"),frame.ColorRgba);
            }
            finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            Check("phase1d-restore-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"全回収。");report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception e){report.Status="failed";report.Failure=e.ToString();Console.Error.WriteLine(e);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),System.Text.Json.JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        return report.Status=="passed"?0:1;
    }
    private static void EngineLimitsPhase1DApiChecks()
    {
        AuthoringCatalogCpuChecks();
        var policy=new RenderBudgetPolicy(nativeBytes:128L<<20,inputBytes:8L<<20);
        var author=new RenderAuthoringBuilder(RenderAuthoringResourceProfile.DeviceBudget,policy);
        var plan=author.Build(author.ToneMap("tone",author.SceneColor));
        var web=RenderTargetSupport.Check(plan,"webgpu",RenderTargetSupport.RenderAuthoringWebGpuProfile);
        Check("phase1d-web-explicit-rejection",!web.CanExecute&&web.Diagnostics.Any(d=>d.Code=="WEBGPU_DEVICE_BUDGET_UNSUPPORTED"),"WebGPUにVulkanの予算を流用しない。");
        var shader=new ShaderGraphBuilder(ShaderCapacity.DeviceBudget);
        var program=shader.Build("budgetConstant",shader.Constant(new System.Numerics.Vector4(.25f)));
        var shaderWeb=RenderTargetSupport.Check(new RenderTargetCheckRequest([new("compute","compute",[],program)]),"webgpu");
        Check("phase1d-web-shader-rejection",!shaderWeb.ShaderCompileCompatible&&shaderWeb.Diagnostics.Any(d=>d.Code=="WEBGPU_DEVICE_BUDGET_UNSUPPORTED"),"Shaderだけの新予算指定も明示拒否する。");
        try{policy.ValidateInput(policy.InputBytes+1);throw new InvalidOperationException("予算超過を受理しました。");}
        catch(RenderContractException error){Check("phase1d-budget-diagnostic-values",error.Code=="DEVICE_BUDGET_INPUT"&&error.Message.Contains("8388609")&&error.Message.Contains("8388608"),error.Message);}
        Check("phase1d-legacy-limits-labelled",RenderingAuthoringCatalog.Get("shader.numeric").Limits.All(l=>l.Unit.StartsWith("旧preset:",StringComparison.Ordinal))&&!RenderingAuthoringCatalog.Write("shader.numeric").Contains("旧preset: 旧preset:",StringComparison.Ordinal),"旧presetの数値をdevice上限と混同せず、詳細でも注記を重複させない。");
        using var catalog=JsonDocument.Parse(RenderingAuthoringCatalog.Write("device.budget"));
        Check("phase1d-local-details",catalog.RootElement.GetProperty("declarationsComplete").GetBoolean()&&catalog.RootElement.GetProperty("entries")[0].GetProperty("inputs").GetArrayLength()>0,"概要で省いた入力・出力はid指定で完全取得できる。");
        var standard=new ColorPipelineBuilder();
        Check("phase1d-default-unchanged",standard.ResourceProfile==RenderResourceProfile.Standard&&RenderBudgetPolicy.Compatibility.NativeBytes==64L<<20,"既定と旧constは変更しない。");
    }
}
