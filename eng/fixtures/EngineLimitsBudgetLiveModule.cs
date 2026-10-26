using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace EngineLimitsExample;

/// <summary>Liveの実GPU・Reload・保存確認用。画質・性能の評価ではない。</summary>
public sealed class BudgetModule : IRenderLiveBackgroundModule, IRenderLiveDeltaModule, IRenderLiveDeviceBudget, IRenderLiveTargetProfile
{
    private readonly RenderSceneBuilder scene=new();
    private readonly string identity;
    public string SceneId=>"world";
    public RenderTargetProfile Profile=>RenderTargetProfile.WindowsStandard;
    public RenderBudgetPolicy DeviceBudget=>new(nativeBytes:2L*1024*1024*1024,inputBytes:8L*1024*1024);
    public BudgetModule(string identity)
    {
        this.identity=identity;
        var mesh=scene.CreateGeometry(ForwardGeometry.Cube("cube"));
        var material=scene.CreateOpaqueMaterial("blue",new(.2f,.5f,.8f,1));
        scene.CreateInstance("cube",mesh,material,Matrix4x4.Identity,1,false);
        scene.AddCamera("main",ForwardCamera.Game);
    }
    public RenderSceneFrame Frame(float elapsed)
    {
        const string state="engine-limits-phase1d";
        string hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        return scene.BuildFrame(new("budget-live",identity,state,hash,hash,0,1,1),"main",shadowEnabled:false);
    }
    public RenderColor Compose(RenderAuthoringComposer c)
    {
        var shader=new RenderShaderBuilder(RenderShaderKind.Compute);
        var definition=shader.Build("constantData",shader.Graph.Constant(new Vector4(.25f)));
        RenderStorageBuffer? first=null;
        for(int i=0;i<65;i++)
        {
            var buffer=c.Resources.StorageBuffer("data"+i,new(2,2));
            c.Compute("write"+i,buffer,definition,RenderComputeUpdateMode.WhenInputsChange);
            first??=buffer;
        }
        var history=c.Resources.NumericHistory("warm",new RenderBufferExtent(2,2));
        c.Resources.StoreHistory(history,first!);
        return c.Forward("scene",SceneId,"main").Color;
    }
}
