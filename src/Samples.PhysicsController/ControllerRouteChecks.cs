using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

/// <summary>Short route scheduling, lifetime and restart checks; numeric24 remains unchanged.</summary>
internal static class ControllerRouteChecks
{
    private const long S=Fix64.Scale;
    private static readonly List<string> results=[];
    private static EntityId Floor=>ControllerScene.Entity(220);
    private static void Check(bool ok,string name){if(!ok)throw new InvalidOperationException(name);results.Add(name);}
    private static void Do(PhysicsControllerGame game,DevelopmentCommand command)=>game.Execute(command,(score,delta)=>checked(score+delta));
    private static void Step(PhysicsControllerGame game,int count=1){for(int i=0;i<count;i++)Do(game,new("step",[]));}
    private static PhysicsVector3 Position(PhysicsControllerGame game)=>game.Observe().Physics.Bodies.Single(b=>b.State.Definition.Id==220).State.Position;
    private static void Held(PhysicsControllerGame game,Action action,string name)
    {
        var before=game.Save();bool refused=false;
        try{action();}catch(Exception e)when(e is EcsException or RigidBodyException or DevelopmentException){refused=true;}
        Check(refused&&before.AsSpan().SequenceEqual(game.Save()),name);
    }
    private static RigidDynamicsWorld World()
    {
        var actor=RigidShapeMassProperties.CreateKinematicBody(17,S,RigidGeometry.Capsule(S/8,S/4),new(S/4,S/2+S/4096,0));
        var floor=RigidShapeMassProperties.CreateKinematicBody(220,S,RigidGeometry.Box(new(2*S,S/8,2*S)),default);
        return new([actor,floor],settings:new(default,0,0,true),kinematicBodies:[17,220],contactManifoldCcd:true);
    }
    private static RoutedControllerSession Session(EcsSystemDefinition[]? systems=null)
    {var world=World();return new(world,ControllerScene.Bindings(world),ControllerScene.Entity(17),new(17),systems:systems);}
    private static PhysicsControllerGame Game()=>new(Session());
    private static PlatformRouteLeg[] Outward()=>[new(new(S/32+1,0,0),3),new(new(S/16+1,0,S/32+1),5)];
    public static int Run(string[] args)
    {
        string output=args.SkipWhile(a=>a!="--output").Skip(1).FirstOrDefault()??throw new ArgumentException("--output required");
        if(Path.Exists(output))throw new ArgumentException("new output required");Directory.CreateDirectory(output);string? failure=null;
        try
        {
            if(args.Contains("--resume-routes",StringComparer.Ordinal))
            {
                var path=args.SkipWhile(a=>a!="--resume-routes").Skip(1).First();var game=PhysicsControllerGame.FromSave(File.ReadAllBytes(path));
                Check(game.ControllerProfile==PhysicsControllerProfile.Route25,"resume-route-profile");Step(game,8);File.WriteAllBytes(Path.Combine(output,"resumed.game"),game.Save());Check(game.Replay(),"resume-route-replay");
            }
            else Verify(output);
        }
        catch(Exception e){failure=e.ToString();}
        using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream,new(){Indented=true}))
        {
            writer.WriteStartObject();writer.WriteString("status",failure is null?"passed":"failed");writer.WriteNumber("processId",Environment.ProcessId);writer.WriteNumber("checks",results.Count);
            writer.WriteStartArray("results");foreach(var result in results)writer.WriteStringValue(result);writer.WriteEndArray();if(failure is null)writer.WriteNull("failure");else writer.WriteString("failure",failure);
            writer.WriteString("scope","Route25 saved Tick scheduler over one unchanged Integrated24 authority. Windows CoreCLR, focused boundaries only.");writer.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(output,"report.json"),stream.ToArray());Console.WriteLine($"Route25: {results.Count} checks; {failure??"passed"}");return failure is null?0:1;
    }
    private static void Verify(string output)
    {
        var game=Game();var handle=game.Handle(Floor);var legs=Outward();
        Check(game.SupportsPlatformRoutes&&game.Capabilities is {Jump:true,DynamicPush:true,Joints:true,YawPlatforms:true},"route-profile-capabilities");
        Do(game,game.PlatformRouteCommand(Floor,handle,legs,PlatformRouteMode.PingPong));Step(game,3);
        Check(Position(game)==legs[0].TargetPosition&&game.Tick==game.RoutedSession.World.Tick,"first-leg-exact-single-tick");
        Check(game.RoutedSession.PlatformMotions.Single().StartTick==3&&game.RoutedSession.PlatformMotions.Single().DurationTicks==5,"boundary-next-leg-saved");
        Do(game,PhysicsControllerGame.InputCommand(new(new(0,0,S/512))));var pending=game.Save();File.WriteAllBytes(Path.Combine(output,"pending.game"),pending);
        Check(PhysicsControllerGame.FromSave(pending).Save().AsSpan().SequenceEqual(pending),"pending-route-input-canonical");
        var expected=PhysicsControllerGame.FromSave(pending);Step(expected,8);File.WriteAllBytes(Path.Combine(output,"expected.game"),expected.Save());
        File.WriteAllText(Path.Combine(output,"expected.sha256"),Convert.ToHexStringLower(SHA256.HashData(expected.Save())));
        Step(game,5);Check(Position(game)==legs[1].TargetPosition,"outbound-end-exact");Step(game,5);Check(Position(game)==legs[0].TargetPosition,"reverse-leg-exact");Step(game,3);
        Check(Position(game)==default&&game.RoutedSession.PlatformMotions.Single().StartTick==16,"pingpong-origin-next-cycle");
        Check(game.Replay(),"route-replay");var observation=game.Observe();observation.PlatformRoutes[0].Legs[0]=new(new(S,0,0),1);
        Check(game.RoutedSession.Routes.Single().Legs[0]==legs[0],"route-observation-isolation");
        var stopped=Position(game);Do(game,game.PlatformStopCommand(Floor));Step(game,4);Check(game.RoutedSession.Routes.Length==0&&game.RoutedSession.PlatformMotions.Length==0&&Position(game)==stopped,"stop-does-not-restart");
        var once=Game();Do(once,once.PlatformRouteCommand(Floor,once.Handle(Floor),legs,PlatformRouteMode.Once));Step(once,8);
        Check(Position(once)==legs[1].TargetPosition&&once.RoutedSession.Routes.Length==0&&once.RoutedSession.PlatformMotions.Length==0,"once-terminal-removal");
        var loop=Game();PlatformRouteLeg[] square=[new(new(S/32,0,0),2),new(new(S/32,0,S/32),2),new(new(0,0,S/32),2),new(default,2)];
        Do(loop,loop.PlatformRouteCommand(Floor,loop.Handle(Floor),square,PlatformRouteMode.Loop));Step(loop,8);
        Check(Position(loop)==default&&loop.RoutedSession.Routes.Length==1&&loop.RoutedSession.PlatformMotions.Single().StartTick==8,"closed-loop-wrap");
        Check(loop.StateInspectJson().Contains("platformRoutesEnabled\":true",StringComparison.Ordinal)&&loop.Observe().PlatformRoutes.Single().Mode==PlatformRouteMode.Loop,"route-inspect-declaration");
        var yaw=Game();Do(yaw,yaw.PlatformRouteCommand(Floor,yaw.Handle(Floor),[new(default,3,S/4)],PlatformRouteMode.Loop));Step(yaw,6);
        Check(yaw.Observe().Physics.Bodies.Single(b=>b.State.Definition.Id==220).State.Orientation!=PhysicsQuaternion.Identity&&yaw.RoutedSession.PlatformMotions.Single().StartTick==6,"continuous-yaw-real-pose");
        var reverse=Game();Do(reverse,reverse.PlatformRouteCommand(Floor,reverse.Handle(Floor),[new(default,3,S/4)],PlatformRouteMode.PingPong));Step(reverse,3);
        Check(reverse.RoutedSession.PlatformMotions.Single().YawSpeedRaw==-S/4,"pingpong-reverse-yaw-rate");
        var held=Game();Do(held,held.PlatformRouteCommand(Floor,held.Handle(Floor),legs,PlatformRouteMode.PingPong));
        Held(held,()=>Do(held,held.PlatformMotionCommand(Floor,new(S/64,0,0),8)),"single-motion-route-conflict-held");
        Held(held,()=>Do(held,held.PlatformTargetCommand(Floor,default,PhysicsQuaternion.Identity)),"manual-target-route-conflict-held");
        Held(held,()=>Do(held,held.PlatformRouteCommand(Floor,new(handle.Index,handle.Generation+1),legs,PlatformRouteMode.PingPong)),"stale-route-owner-held");
        Held(held,()=>Do(held,held.PlatformRouteCommand(Floor,held.Handle(Floor),legs,PlatformRouteMode.Loop)),"open-loop-held");
        Held(held,()=>Do(held,held.PlatformRouteCommand(Floor,held.Handle(Floor),[new(new(S,0,0),1)],PlatformRouteMode.Once)),"excess-route-speed-held");
        Held(held,()=>Do(held,new("platform-route",[Floor.ToString(),handle.Index.ToString(),handle.Generation.ToString(),"loop","0,0,0,01,0"])),"noncanonical-route-raw-held");
        Do(held,held.BodyDestroyCommand(Floor));Held(held,()=>Step(held),"delete-active-route-held");Do(held,new("clear-commands",[]));
        Do(held,held.PlatformStopCommand(Floor));Do(held,held.PlatformTargetCommand(Floor,new(S/64,0,0),PhysicsQuaternion.Identity));Do(held,new("clear-target",[]));
        Check(held.RoutedSession.Routes.Length==0&&held.RoutedSession.PendingKinematicTargets.Length==0,"clear-target-removes-route-and-manual");
        var rolling=Game();Do(rolling,rolling.PlatformRouteCommand(Floor,rolling.Handle(Floor),legs,PlatformRouteMode.PingPong));Step(rolling,129);
        Check(rolling.HistoryStartTick==64&&rolling.RetainedHistoryTicks==65&&rolling.RoutedSession.Routes.Length==1&&rolling.Replay(),"rolling-history-keeps-route-phase");
        LateFailure();
        var old=File.ReadAllBytes("artifacts/integrated24/evidence/cpu-pending.game");Check(PhysicsControllerGame.FromSave(old).Save().AsSpan().SequenceEqual(old),"prior24-saved-bytes-unchanged");
        var legacy=new PhysicsControllerGame(PhysicsControllerProfile.Integrated24);var legacyFloor=ControllerScene.Entity(100);
        Held(legacy,()=>Do(legacy,legacy.PlatformRouteCommand(legacyFloor,legacy.Handle(legacyFloor),[new(default,3)],PlatformRouteMode.Loop)),"old-profile-route-refusal");
    }
    private static void LateFailure()
    {
        var session=Session([new("late",usesRandom:true)]);var handle=session.Get(Floor).Handle;
        session.SetPlatformRoute(Floor,handle,[new(default,1)],PlatformRouteMode.Loop);session.SetInput(session.ControllerHandle,new(new(S/512,0,0)));
        var before=session.Save();bool refused=false;try{session.Step([new("late",c=>{_=c.NextRandomUInt32();throw new EcsException("TEST_LATE");})]);}catch(EcsException){refused=true;}
        Check(refused&&session.Save().AsSpan().SequenceEqual(before),"boundary-late-ecs-rng-held");
        var loaded=RoutedControllerSession.Load(before);EcsSystemInvocation[] invocation=[new("late",c=>_=c.NextRandomUInt32())];session.Step(invocation);loaded.Step(invocation);
        Check(session.Save().AsSpan().SequenceEqual(loaded.Save())&&session.PlatformMotions.Single().StartTick==1,"boundary-retry-exact");
        session.Restore(before);Check(session.Save().AsSpan().SequenceEqual(before),"route-restore-pending-exact");
    }
}
