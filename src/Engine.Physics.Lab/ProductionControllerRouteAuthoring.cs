using Engine.Physics.Session;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

/// <summary>Saved raw route declarations for the currently supported kinematic floor.</summary>
internal static class ProductionControllerRouteAuthoring
{
    internal static bool Active(PhysicsControllerGame game)
    {
        var selected=ProductionControllerLocomotionAuthoring.Platform(game);
        return selected is not null&&game.SupportsPlatformRoutes&&game.Observe().PlatformRoutes.Any(r=>r.Entity==selected.Entity);
    }
    internal static void Queue(ProductionControllerLabOwner owner,int action)
    {
        var game=owner.Game;if(!game.SupportsPlatformRoutes)throw new InvalidDataException("LAB_ROUTE_PROFILE");
        var selected=ProductionControllerLocomotionAuthoring.Platform(game)??throw new InvalidDataException("LAB_ROUTE_NO_PLATFORM");
        if(Active(game))throw new InvalidDataException("LAB_ROUTE_STOP_FIRST");
        var source=game.Observe().Physics.Bodies.Single(b=>b.State.Definition.Id==selected.ColliderId).State.Position;
        long distance=ControllerScene.S/16;PlatformRouteLeg[] legs;PlatformRouteMode mode;
        switch(action)
        {
            case 168:
                legs=[new(source+new PhysicsVector3(distance,0,0),16)];mode=PlatformRouteMode.PingPong;break;
            case 169:
                legs=[new(source+new PhysicsVector3(distance,0,0),16),new(source+new PhysicsVector3(distance,0,distance),16),
                    new(source+new PhysicsVector3(0,0,distance),16),new(source,16)];mode=PlatformRouteMode.Loop;break;
            case 170:
                if(!ProductionControllerLocomotionAuthoring.CanYaw(game))throw new InvalidDataException("LAB_ROUTE_YAW_UNSUPPORTED");
                legs=[new(source,16,ControllerScene.S/4)];mode=PlatformRouteMode.Loop;break;
            default:throw new InvalidDataException("LAB_ROUTE_CONTROL");
        }
        owner.Execute(game.PlatformRouteCommand(selected.Entity,game.Handle(selected.Entity),legs,mode));
    }
}
