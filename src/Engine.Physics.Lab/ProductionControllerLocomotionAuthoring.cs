using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static class ProductionControllerLocomotionAuthoring
{
    internal static ControllerMirror? Platform(PhysicsControllerGame game)
    {
        var state=game.Observe();uint id=state.Physics.Bodies.Where(b=>b.IsKinematic&&!game.IsController(b.State.Definition.Id))
            .OrderByDescending(b=>b.State.Definition.Id==state.GroundId).ThenBy(b=>b.State.Definition.Id).Select(b=>b.State.Definition.Id).FirstOrDefault();
        return id==0?null:state.Mirror(id);
    }
    internal static bool CanYaw(PhysicsControllerGame game)
    {
        var selected=Platform(game);if(!game.Capabilities.YawPlatforms||selected is null)return false;
        var body=game.Observe().Physics.Bodies.Single(b=>b.State.Definition.Id==selected.ColliderId);
        return body.Geometry?.ShapeKind==RigidGeometryKind.Box&&(game.SupportsCoupledControllers||body.State.Orientation.XRaw==0&&body.State.Orientation.ZRaw==0);
    }
    internal static void Queue(ProductionControllerLabOwner owner,int action)
    {
        var game=owner.Game;if(!game.Capabilities.TranslationPlatforms)throw new InvalidDataException("LAB_LOCOMOTION_PROFILE");
        if(action==161){if(!game.Capabilities.Jump)throw new InvalidDataException("LAB_LOCOMOTION_JUMP_UNSUPPORTED");owner.Jump();return;}
        var selected=Platform(game)??throw new InvalidDataException("LAB_LOCOMOTION_NO_PLATFORM");
        var platform=game.Observe().Physics.Bodies.Single(b=>b.State.Definition.Id==selected.ColliderId);var entity=selected.Entity;
        if(action==165){owner.Execute(game.PlatformStopCommand(entity));return;}
        if(action is 166 or 167)
        {if(!CanYaw(game))throw new InvalidDataException("LAB_LOCOMOTION_YAW_UNSUPPORTED");long rate=action==166?ControllerScene.S/4:-ControllerScene.S/4;owner.Execute(game.SupportsCoupledControllers?game.PlatformAngularCommand(entity,game.Handle(entity),new(0,rate,0),16):game.PlatformYawCommand(entity,game.Handle(entity),rate,16));return;}
        long step=ControllerScene.S/16;
        var delta=action switch{162=>new PhysicsVector3(step,0,0),163=>new(-step,0,0),164=>new(0,step,0),_=>throw new InvalidDataException("LAB_LOCOMOTION_CONTROL")};
        owner.Execute(game.PlatformMotionCommand(entity,platform.State.Position+delta,16));
    }
}
