using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static class HullControllerLabAuthoring
{
    internal const int SpawnId=186;
    internal static void Spawn(ProductionControllerLabOwner owner)
    {
        if(!owner.Game.SupportsHullBodies||owner.Game.StructuralPendingCount!=0)throw new InvalidDataException("LAB_HULL_AUTHORING_PROFILE");
        long s=ControllerScene.S;uint id=checked(owner.World.Bodies.Select(b=>b.State.Definition.Id).Concat(owner.World.Planes.Select(p=>p.Id)).Concat(owner.World.Meshes.Select(m=>m.Id)).Max()+1);
        foreach(bool compound in new[]{false,true})
        {var body=RigidShapeMassProperties.CreateBody(id,s,PhysicsControllerGame.HullPresetGeometry(compound),new(compound?2*s:s,s,s),isStatic:true);owner.Execute(PhysicsControllerGame.CreateBodyCommand(ControllerScene.Entity(id),body));id++;}
    }
}

internal static partial class Program
{
    private static void VerifyHullControllerLab(string build)
    {
        var lab=new LabSession();lab.SelectProductionController(PhysicsControllerProfile.Coupled26,false,ControllerReplayHistory.Recent1Second,true);
        HullControllerLabAuthoring.Spawn(lab.ProductionControllerOwner);var pending=lab.Save();var loaded=new LabSession();loaded.Load(pending);
        Check("hull-controller-lab-pending30",pending.AsSpan(0,8).SequenceEqual("PHYLAB30"u8)&&loaded.Save().AsSpan().SequenceEqual(pending),"Complete Hull and Compound pending generation is owned by Lab30.");
        lab.Step();loaded.Step();Check("hull-controller-lab-single-tick",lab.Tick==1&&loaded.Save().AsSpan().SequenceEqual(lab.Save()),"Two owned shapes enter the same authority Tick.");
        var frame=new LabView(build,"hull-controller").Initial(lab);frame.Scene.Validate();
        Check("hull-controller-lab-real-triangles",frame.Scene.Instances.Count(i=>frame.Scene.Meshes[i.MeshIndex].Id.Contains("/hull/",StringComparison.Ordinal))==3,"Standalone Hull and both Compound children use actual triangle meshes.");
        var bytes=lab.Save();lab.Replay();Check("hull-controller-lab-replay",lab.Save().AsSpan().SequenceEqual(bytes),"Ordinary production Lab replay retains complete geometry.");
    }
}

internal sealed unsafe partial class LabWindow
{
    internal LabWindowObservation SmokeHullController()
    {
        Pump();ClickMutable(HullControllerLabAuthoring.SpawnId);ClickMutable(SaveId);var pending=session.Save();ClickMutable(StepId);ClickMutable(LoadId);
        if(!session.Save().AsSpan().SequenceEqual(pending))throw new InvalidDataException("LAB_HULL_PENDING_RESTORE");
        for(int i=0;i<8;i++)ClickMutable(StepId);
        var bytes=session.Save();ClickMutable(ReplayId);if(!session.Save().AsSpan().SequenceEqual(bytes))throw new InvalidDataException("LAB_HULL_REPLAY");
        Capture("hull-controller-window.png");Capture("gpu-final.png");NativeLab.Send(window,0x10,0,0);Pump();Dispose();return Observation();
    }
}
