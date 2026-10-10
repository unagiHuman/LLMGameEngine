using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static class ProductionControllerCoupledAuthoring
{
    internal static ControllerMirror? DynamicSupport(PhysicsControllerGame game)
    {
        var state=game.Observe();var ground=state.CoupledControllers.Select(c=>c.State.GroundId).ToHashSet();
        uint id=state.Physics.Bodies.Where(b=>!b.IsStatic&&!b.IsKinematic&&!game.IsController(b.State.Definition.Id))
            .OrderByDescending(b=>ground.Contains(b.State.Definition.Id)).ThenBy(b=>b.State.Definition.Id).Select(b=>b.State.Definition.Id).FirstOrDefault();
        return id==0?null:state.Mirror(id);
    }
    internal static void Queue(ProductionControllerLabOwner owner,int action)
    {
        var game=owner.Game;if(!game.SupportsCoupledControllers)throw new InvalidDataException("LAB_COUPLED_PROFILE");
        if(action==171){owner.SelectNextController();return;}
        long rate=ControllerScene.S/4;
        if(action is 176 or 177)
        {
            var body=DynamicSupport(game)??throw new InvalidDataException("LAB_COUPLED_NO_DYNAMIC_BODY");
            owner.Execute(game.BodyImpulseCommand(body.Entity,game.Handle(body.Entity),new(action==176?rate:-rate,0,0)));return;
        }
        if(action is <172 or >175)throw new InvalidDataException("LAB_COUPLED_CONTROL");
        if(!ProductionControllerLocomotionAuthoring.CanYaw(game))throw new InvalidDataException("LAB_COUPLED_ANGULAR_UNSUPPORTED");
        var platform=ProductionControllerLocomotionAuthoring.Platform(game)??throw new InvalidDataException("LAB_COUPLED_NO_PLATFORM");
        var omega=action switch{172=>new PhysicsVector3(rate,0,0),173=>new(-rate,0,0),174=>new(0,0,rate),175=>new(0,0,-rate),_=>default};
        owner.Execute(game.PlatformAngularCommand(platform.Entity,game.Handle(platform.Entity),omega,16));
    }
}
