using Engine.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.PhysicsController;

public sealed record PhysicsControllerCaptureObservation(int Generation,string AssetHash,bool Accepted,ForwardNativeResources Resources);

/// <summary>Asset-changing candidates use an independent Renderer. Stable-asset draws retain the shared capture poison boundary.</summary>
public sealed class PhysicsControllerCapture(ForwardShaderPaths paths,string build):IDevelopmentCapture,IDisposable
{
    private readonly ForwardShaderPaths shaderPaths=paths;
    private readonly PhysicsControllerPresentation presentation=new(build);
    private RagdollGamePresentation? ragdollPresentation;
    private ForwardRenderer? accepted;
    private string assets="";
    private int generation;
    private bool leased,disposed;
    private readonly List<PhysicsControllerCaptureObservation> retired=[];
    private long peak;
    private VulkanDeviceInfo? lastDevice;
    public int Generation=>generation;
    public string AssetHash=>assets;
    public VulkanDeviceInfo DeviceInfo=>accepted?.DeviceInfo??lastDevice??throw new InvalidOperationException("CONTROLLER_GAME_RENDERER_NOT_READY");
    public PhysicsControllerCaptureObservation[] Observations=>retired.ToArray();
    public IDevelopmentCaptureCandidate Prepare(IDevelopmentGame game,string canonical,long epoch)
    {
        var frame=game switch {PhysicsControllerGame typed=>presentation.Frame(typed),RagdollGame ragdoll=>(ragdollPresentation??=new()).Frame(ragdoll,build),_=>throw new DevelopmentException("PHYSICS_CAPTURE_GAME_PROFILE")};
        return PrepareFrame(frame with{Binding=frame.Binding with{CanonicalState=canonical,StateSha256=DevelopmentFormat.Hash(canonical),SimEpoch=checked((uint)epoch)}});
    }
    public IDevelopmentCaptureCandidate PrepareFrame(ForwardFrameInput frame)
    {
        ObjectDisposedException.ThrowIf(disposed,this);if(leased)throw new InvalidOperationException("CONTROLLER_GAME_CAPTURE_LEASE");
        var owned=frame with{Scene=frame.Scene with{Meshes=frame.Scene.Meshes.Select(m=>m with{Vertices=m.Vertices.ToArray(),Indices=m.Indices.ToArray()}).ToArray(),
            Materials=frame.Scene.Materials.Select(m=>m with{BaseColorSrgbRgba=m.BaseColorSrgbRgba.ToArray()}).ToArray(),Instances=frame.Scene.Instances.ToArray()},Ui=frame.Ui.ToArray()};
        ForwardFrameValidation.Validate(owned);leased=true;return new Candidate(this,owned,accepted is null||assets!=frame.Binding.AssetHash);
    }
    public ForwardNativeResources Resources()
    {
        var all=retired.Select(x=>x.Resources).Concat(accepted is null?[]:[accepted.Resources()]).ToArray();
        return new(all.Sum(r=>r.Created),all.Sum(r=>r.Destroyed),all.Sum(r=>r.Live),all.Sum(r=>r.AllocationBytes),peak,
            all.Sum(r=>r.SubmittedSerial),all.Sum(r=>r.CompletedSerial),all.Any(r=>r.Poisoned),all.FirstOrDefault(r=>r.Poisoned)?.PoisonReason);
    }
    private void Retire(ForwardRenderer renderer,int id,string hash,bool committed)
    {try{renderer.Dispose();}finally{retired.Add(new(id,hash,committed,renderer.Resources()));}}
    public void Dispose()
    {if(disposed)return;disposed=true;if(accepted is {} renderer){try{Retire(renderer,generation,assets,true);}finally{accepted=null;}}}
    private sealed class Candidate(PhysicsControllerCapture owner,ForwardFrameInput frame,bool isolated):IDevelopmentCaptureCandidate
    {
        private ForwardRenderer? renderer,previous;
        private int oldGeneration;private string oldAssets="";
        private bool attempted,captured,committed,disposed;
        public bool Isolated=>isolated;
        public byte[] Capture()
        {
            ObjectDisposedException.ThrowIf(disposed,this);if(attempted)throw new InvalidOperationException("CONTROLLER_GAME_CAPTURE_ONCE");attempted=true;
            renderer=isolated?new ForwardRenderer(owner.shaderPaths):owner.accepted!;
            try{var result=renderer.CaptureDevelopment(frame);captured=true;return result.ColorRgba;}
            finally{owner.peak=Math.Max(owner.peak,renderer.Resources().PeakAllocationBytes+(isolated?(owner.accepted?.Resources().AllocationBytes??0):0));}
        }
        public void Commit()
        {
            ObjectDisposedException.ThrowIf(disposed,this);if(!captured||committed)throw new InvalidOperationException("CONTROLLER_GAME_CAPTURE_COMMIT");
            if(isolated){previous=owner.accepted;oldGeneration=owner.generation;oldAssets=owner.assets;owner.accepted=renderer;owner.lastDevice=renderer!.DeviceInfo;owner.assets=frame.Binding.AssetHash;owner.generation++;}
            committed=true;
        }
        public void Dispose()
        {
            if(disposed)return;disposed=true;
            try{if(isolated&&!committed&&renderer is not null)owner.Retire(renderer,owner.generation+1,frame.Binding.AssetHash,false);
                if(previous is not null)owner.Retire(previous,oldGeneration,oldAssets,true);}
            finally{owner.leased=false;}
        }
    }
}
