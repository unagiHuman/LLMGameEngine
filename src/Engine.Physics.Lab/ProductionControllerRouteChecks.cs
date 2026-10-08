using System.Buffers.Binary;
using Engine.Development;
using Engine.Physics.Session;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static void VerifyProductionRouteLab(string build,string output,ControllerReplayHistory history)
    {
        LabSession create(){var result=new LabSession();result.SelectProductionController(PhysicsControllerProfile.Route25,false,history,true);return result;}
        var lab=create();var owner=lab.ProductionControllerOwner;
        var floor=ProductionControllerLocomotionAuthoring.Platform(owner.Game)!;
        PhysicsVector3 position(LabSession value)=>value.World.Bodies.Single(b=>b.State.Definition.Id==floor.ColliderId).State.Position;
        var source=position(lab);
        ProductionControllerRouteAuthoring.Queue(owner,169);
        var declared=owner.Game.Observe().PlatformRoutes.Single();
        Check("route-lab25-loop-declaration",lab.Save().AsSpan(0,8).SequenceEqual("PHYLAB25"u8)
            &&owner.Game.SupportsPlatformRoutes&&declared.Mode==PlatformRouteMode.Loop&&declared.Legs.Length==4
            &&declared.Legs[^1].TargetPosition==source&&declared.Handle==owner.Game.Handle(floor.Entity)
            &&owner.Game.RoutedSession.Routes.Length==1,
            "The square Loop is a full-handle raw declaration saved in the distinct PHYLAB25 owner.");

        for(int i=0;i<3;i++)lab.Step();
        var midRoute=lab.Save();var restored=new LabSession();restored.Load(midRoute);
        for(int i=0;i<2;i++){lab.Step();restored.Step();}
        var accepted=lab.Save();lab.Replay();
        var frame=new LabView(build,"route25").Initial(lab);frame.Scene.Validate();
        Check("route-lab-midroute-resume-replay",accepted.AsSpan().SequenceEqual(restored.Save())
            &&accepted.AsSpan().SequenceEqual(lab.Save())&&lab.Tick==lab.World.Tick
            &&frame.Binding.CanonicalState.StartsWith("PHYLAB25/",StringComparison.Ordinal)
            &&LabView.Hud(lab).Contains("Route Loop | legs 4 | start Tick 0",StringComparison.Ordinal),
            "An active route resumes and replays to the same complete Lab bytes, frame identity and saved route HUD.");
        File.WriteAllBytes(Path.Combine(output,"route-midplan.phylab"),midRoute);

        var shuttle=create();owner=shuttle.ProductionControllerOwner;
        ProductionControllerRouteAuthoring.Queue(owner,168);
        for(int i=0;i<16;i++)shuttle.Step();
        var destination=source+new PhysicsVector3(ControllerScene.S/16,0,0);
        var boundary=shuttle.Save();var boundaryCopy=new LabSession();boundaryCopy.Load(boundary);
        bool endpoint=position(shuttle)==destination;
        shuttle.Step();boundaryCopy.Step();
        Check("route-lab-shuttle-boundary",endpoint&&position(shuttle).XRaw<destination.XRaw
            &&owner.Game.Observe().PlatformRoutes.Single().Mode==PlatformRouteMode.PingPong
            &&shuttle.Save().AsSpan().SequenceEqual(boundaryCopy.Save()),
            "The accepted forward endpoint and next return plan survive a save at the exact 16 Tick boundary.");
        ProductionControllerLocomotionAuthoring.Queue(owner,165);var stopped=position(shuttle);
        for(int i=0;i<2;i++)shuttle.Step();
        Check("route-lab-stop-no-restart",position(shuttle)==stopped&&owner.Game.Observe().PlatformRoutes.Length==0
            &&owner.Game.Observe().PlatformMotions.Length==0,
            "The existing Floor Stop cancels the route and current subplan, so later Steps do not restart it.");

        var spin=create();owner=spin.ProductionControllerOwner;
        ProductionControllerRouteAuthoring.Queue(owner,170);
        for(int i=0;i<16;i++)spin.Step();
        var beforeRepeat=spin.World.Bodies.Single(b=>b.State.Definition.Id==floor.ColliderId).State.Orientation;
        spin.Step();var spinPlan=owner.Game.Observe().PlatformRoutes.Single();
        Check("route-lab-pure-yaw-loop",position(spin)==source&&spinPlan.Mode==PlatformRouteMode.Loop
            &&spinPlan.Legs.Length==1&&spinPlan.Legs[0].YawSpeedRaw==ControllerScene.S/4
            &&spin.World.Bodies.Single(b=>b.State.Definition.Id==floor.ColliderId).State.Orientation!=beforeRepeat,
            "The one-leg Spin Loop keeps its source position and continues the accepted pure-Y rotation after a boundary.");

        var held=spin.Save();bool mismatch=false,envelopeMismatch=false;
        try{_ = owner.Game.Load(new PhysicsControllerGame(PhysicsControllerProfile.Integrated24,history:history).Save());}
        catch(DevelopmentException){mismatch=true;}
        var mislabeled=held.ToArray();"PHYLAB24"u8.CopyTo(mislabeled);BinaryPrimitives.WriteUInt32LittleEndian(mislabeled.AsSpan(8),24);Rehash(mislabeled);
        try{spin.Load(mislabeled);}catch(InvalidDataException){envelopeMismatch=true;}
        Check("route-lab-strict-mode-held",mismatch&&envelopeMismatch&&held.AsSpan().SequenceEqual(spin.Save()),
            "Game profile and rehashed Lab envelope mismatches both retain the complete accepted Route25 owner.");
    }
}
