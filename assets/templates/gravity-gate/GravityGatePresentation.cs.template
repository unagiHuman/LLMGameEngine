using System.Numerics;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
namespace Samples.GravityGate;
/// <summary>The sample alone converts readonly Q32 state to presentation float. No float value is returned to GameSession.</summary>
public sealed class GravityGatePresentation:IDisposable
{
    private readonly ForwardRenderer renderer; private readonly ForwardMesh[] meshes; private readonly ForwardMaterial[] materials; private readonly string runId,buildHash;
    public ForwardFrameCapture? LastCapture{get;private set;}
    public GravityGatePresentation(GravityGateModule module,string shaderDirectory,string runId)
    {
        this.runId=runId;buildHash=GameEvidence.Identity().BuildHash;
        renderer=new(new(Path.Combine(shaderDirectory,"forward.vert.spv"),Path.Combine(shaderDirectory,"forward.frag.spv"),Path.Combine(shaderDirectory,"shadow.vert.spv"),Path.Combine(shaderDirectory,"ui.vert.spv"),Path.Combine(shaderDirectory,"ui.frag.spv"),Path.Combine(shaderDirectory,"forward.frag.spv.reflection.json")));
        meshes=[ForwardGeometry.Sphere("game-sphere"),ForwardGeometry.Cube("game-cube"),ForwardGeometry.Ground("game-ground")]; string json=File.ReadAllText(Path.Combine(module.ContentRoot,"gravity-gate-material.gltf"));materials=Enumerable.Range(0,4).Select(i=>ForwardGltfMaterial.MaterialFromGltfJson(json,i)).ToArray();
    }
    private static float Float(long raw)=>(float)((double)raw/4294967296.0);
    public ForwardFrameCapture Capture(GameSession session)
    {
        var state=session.State; var scene=session.Scene;var p=state.Body.Position;float radius=Float(state.Body.RadiusRaw);var instances=new List<ForwardInstance>
        {
            new(1,0,0,Matrix4x4.CreateScale(radius)*Matrix4x4.CreateTranslation(Float(p.XRaw),Float(p.YRaw),Float(p.ZRaw)),true,GravityGateModule.SphereId),
            new(2,2,1,Matrix4x4.CreateScale(2,1,1),false,"65000000-0000-4000-8000-000000000005"),
            new(4,1,3,Matrix4x4.CreateScale(.2f,.05f,1)*Matrix4x4.CreateTranslation(3.3f,.026f,0),false,"65000000-0000-4000-8000-000000000006")
        };
        foreach(var box in scene.Boxes)if(box.Enabled&&!state.GateOpen)instances.Add(new(3,1,2,Matrix4x4.CreateScale(Float(box.Half.XRaw),Float(box.Half.YRaw),Float(box.Half.ZRaw))*Matrix4x4.CreateTranslation(Float(box.Center.XRaw),Float(box.Center.YRaw),Float(box.Center.ZRaw)),true,box.Id));
        string canonical=GameFormat.Canonical(state);var binding=new ForwardBinding(runId,buildHash,canonical,GameFormat.Hash(canonical),scene.AssetManifestSha256,(int)state.Tick,1,1);
        UiQuad[] ui=state.Phase is "title" or "paused" or "options"?[new(.02f,.02f,.3f,.04f,new(.08f,.12f,.2f,1))]:state.Phase=="goal"?[new(.02f,.02f,.3f,.04f,new(.05f,.8f,.12f,1))]:[];
        LastCapture=renderer.Capture(new(binding,new(meshes,materials,instances.ToArray(),ForwardCamera.Game),state.Settings.QualityProfile,true,true,ui));return LastCapture;
    }
    public void Dispose()=>renderer.Dispose();
}
