using System.Globalization;
using Engine.Contracts;
using Engine.Development;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal enum ProductionSceneAction
{
    Sphere=146, Box=147, Capsule=148, DeleteBody=149,
    Shape=150, Size=151, Mass=152, Plane=153,
    Flat=154, Ramp=155, DeleteTerrain=156, Ball=157,
    Hinge=158, DeleteJoint=159, ClearCommands=160
}

/// <summary>The visible controls and CPU integration checks use the same public full-handle commands.</summary>
internal static class ProductionControllerSceneAuthoring
{
    private const long S=ControllerScene.S;
    internal static ControllerMirror? Body(PhysicsControllerGame game)
    {
        var state=game.Observe();var world=state.Physics;var connected=world.Joints.SelectMany(j=>new[]{j.BodyA,j.BodyB}).ToHashSet();
        var supports=state.CoupledControllers.Select(c=>c.State.GroundId).Append(state.GroundId).ToHashSet();
        uint body=world.Bodies.Where(b=>(!b.IsStatic||game.Capabilities.TranslationPlatforms)&&!game.IsController(b.State.Definition.Id)&&!supports.Contains(b.State.Definition.Id)&&!connected.Contains(b.State.Definition.Id)).OrderByDescending(b=>b.State.Definition.Id).Select(b=>b.State.Definition.Id).FirstOrDefault();
        return body==0?null:state.Mirror(body);
    }
    internal static ControllerMirror? Terrain(PhysicsControllerGame game)
    {
        var state=game.Observe();var supports=state.CoupledControllers.Select(c=>c.State.GroundId).Append(state.GroundId).ToHashSet();return state.Entities.Where(m=>(m.Kind is "Plane" or "Mesh")&&!supports.Contains(m.ColliderId)).OrderByDescending(m=>m.ColliderId).FirstOrDefault();
    }
    internal static (ControllerMirror A,ControllerMirror B)? JointEndpoints(PhysicsControllerGame game)
    {
        var selected=Body(game);if(selected is null)return null;var state=game.Observe();
        if(!state.Physics.Bodies.Any(b=>b.State.Definition.Id==selected.ColliderId&&!b.IsStatic&&!b.IsKinematic))return null;
        uint other=state.Physics.Bodies.Where(b=>!game.IsController(b.State.Definition.Id)&&b.State.Definition.Id!=selected.ColliderId&&!b.IsStatic&&!b.IsKinematic).OrderBy(b=>b.State.Definition.Id).Select(b=>b.State.Definition.Id).FirstOrDefault();
        return other==0?null:(state.Mirror(other),selected);
    }
    private static EntityId Entity(PhysicsControllerGame game)
    {
        ulong sequence=checked((ulong)game.AcceptedCommandSequence+1);
        return EntityId.Parse("7d220000-0000-4000-"+(sequence>>48).ToString("x4",CultureInfo.InvariantCulture)+"-"+(sequence&0x0000ffffffffffffUL).ToString("x12",CultureInfo.InvariantCulture));
    }
    private static uint Collider(PhysicsControllerGame game)=>checked(game.Observe().Entities.Select(e=>e.ColliderId).DefaultIfEmpty().Max()+1);
    private static RigidPrimitiveDefinition Definition(RigidGeometryKind kind,long mass)=>new(kind,kind switch
    {
        RigidGeometryKind.Sphere=>new(S/8,0,0),RigidGeometryKind.Box=>new(S/8,S/8,S/8),
        RigidGeometryKind.Capsule=>new(S/8,S/4,0),_=>throw new InvalidDataException("LAB_PRODUCTION_BODY_SHAPE")
    },mass);
    internal static void Queue(ProductionControllerLabOwner owner,ProductionSceneAction action)
    {
        var game=owner.Game;if(!game.SceneEditing)throw new InvalidDataException("LAB_PRODUCTION_SCENE_DISABLED");
        if(action==ProductionSceneAction.ClearCommands){owner.Execute("clear-commands");return;}
        if(game.StructuralPendingCount!=0)throw new InvalidDataException("LAB_PRODUCTION_SCENE_PENDING_STEP_OR_CLEAR");
        switch(action)
        {
            case ProductionSceneAction.Sphere:
            case ProductionSceneAction.Box:
            case ProductionSceneAction.Capsule:
                uint collider=Collider(game);var kind=action==ProductionSceneAction.Sphere?RigidGeometryKind.Sphere:action==ProductionSceneAction.Box?RigidGeometryKind.Box:RigidGeometryKind.Capsule;
                var spawn=PhysicsControllerGame.BodyPresetCommand(Entity(game),collider,kind,new(-S,3*S/8+S/4096,checked((collider-100L)*S/2)));if(!game.Capabilities.DynamicPush)spawn.Arguments[10]="static";owner.Execute(spawn);break;
            case ProductionSceneAction.DeleteBody:
                owner.Execute(game.BodyDestroyCommand((Body(game)??throw new InvalidDataException("LAB_PRODUCTION_NO_FREE_BODY")).Entity));break;
            case ProductionSceneAction.Shape:
            case ProductionSceneAction.Size:
            case ProductionSceneAction.Mass:
                var selected=Body(game)??throw new InvalidDataException("LAB_PRODUCTION_NO_FREE_BODY");var expected=game.BodyDefinition(selected.Entity);
                var replacement=action==ProductionSceneAction.Shape?Definition(expected.Kind==RigidGeometryKind.Sphere?RigidGeometryKind.Box:expected.Kind==RigidGeometryKind.Box?RigidGeometryKind.Capsule:RigidGeometryKind.Sphere,expected.MassRaw)
                    :action==ProductionSceneAction.Mass?expected with{MassRaw=expected.MassRaw==S?2*S:S}
                    :expected with{Dimensions=expected.Dimensions.XRaw<=S/8?new(checked(expected.Dimensions.XRaw*2),checked(expected.Dimensions.YRaw*2),checked(expected.Dimensions.ZRaw*2)):new(expected.Dimensions.XRaw/2,expected.Dimensions.YRaw/2,expected.Dimensions.ZRaw/2)};
                owner.Execute(game.BodyEditCommand(selected.Entity,replacement));break;
            case ProductionSceneAction.Plane:
            case ProductionSceneAction.Flat:
            case ProductionSceneAction.Ramp:
                if(action!=ProductionSceneAction.Plane&&game.Stabilized)throw new DevelopmentException("EDITCTL_STABILIZED_MESH_UNSUPPORTED");
                owner.Execute(new DevelopmentCommand("terrain-preset",[Entity(game).ToString(),Collider(game).ToString(CultureInfo.InvariantCulture),action==ProductionSceneAction.Plane?"Wall":action==ProductionSceneAction.Flat?"Flat":"Ramp"]));break;
            case ProductionSceneAction.DeleteTerrain:
                owner.Execute(game.TerrainDestroyCommand((Terrain(game)??throw new InvalidDataException("LAB_PRODUCTION_NO_EXTRA_TERRAIN")).Entity));break;
            case ProductionSceneAction.Ball:
            case ProductionSceneAction.Hinge:
                if(!game.Capabilities.Joints)throw new DevelopmentException("EDITCTL_JOINT_UNSUPPORTED");
                var state=game.Observe();var world=state.Physics;var endpoints=JointEndpoints(game)??throw new InvalidDataException("LAB_PRODUCTION_NO_JOINT_ENDPOINTS");
                // Controller Capsule endpoints are unsupported; use two owned, non-kinematic Rigid Bodies.
                uint joint=checked(world.Joints.Select(j=>j.Id).DefaultIfEmpty().Max()+1);
                owner.Execute(new DevelopmentCommand("joint-preset",[joint.ToString(CultureInfo.InvariantCulture),action==ProductionSceneAction.Ball?"BallSocket":"Hinge",endpoints.A.Entity.ToString(),endpoints.B.Entity.ToString()]));break;
            case ProductionSceneAction.DeleteJoint:
                uint id=game.Observe().JointBindings.OrderByDescending(j=>j.Handle.Id).FirstOrDefault().Handle.Id;
                if(id==0)throw new InvalidDataException("LAB_PRODUCTION_NO_JOINT");owner.Execute(game.JointDestroyCommand(id));break;
            default:throw new InvalidDataException("LAB_PRODUCTION_SCENE_CONTROL");
        }
    }
}
