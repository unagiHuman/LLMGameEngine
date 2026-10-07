using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static class ProductionControllerLocomotionAuthoring
{
    internal static void Queue(ProductionControllerLabOwner owner,int action)
    {
        var game=owner.Game;if(!game.Capabilities.TranslationPlatforms)throw new InvalidDataException("LAB_LOCOMOTION_PROFILE");
        if(action==161){owner.Execute(PhysicsControllerGame.InputCommand(new(default,true)));return;}
        var state=game.Observe();var platforms=state.Physics.Bodies.Where(b=>b.IsKinematic&&b.State.Definition.Id!=state.ActorId)
            .OrderByDescending(b=>b.State.Definition.Id==state.GroundId).ThenBy(b=>b.State.Definition.Id).ToArray();if(platforms.Length==0)throw new InvalidDataException("LAB_LOCOMOTION_NO_PLATFORM");var platform=platforms[0];
        var entity=state.Mirror(platform.State.Definition.Id).Entity;
        if(action==165){owner.Execute(game.PlatformStopCommand(entity));return;}
        long step=ControllerScene.S/16;
        var delta=action switch{162=>new PhysicsVector3(step,0,0),163=>new(-step,0,0),164=>new(0,step,0),_=>throw new InvalidDataException("LAB_LOCOMOTION_CONTROL")};
        owner.Execute(game.PlatformMotionCommand(entity,platform.State.Position+delta,16));
    }
}
