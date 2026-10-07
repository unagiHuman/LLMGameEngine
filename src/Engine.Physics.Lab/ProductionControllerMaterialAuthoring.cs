using Engine.Physics;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static class ProductionControllerMaterialAuthoring
{
    internal static ControllerMirror? Target(ProductionControllerLabOwner owner)
    {
        var game=owner.Game;if(!game.SupportsMaterials)return null;var state=game.Observe();uint ground=owner.SelectedController.State.GroundId;
        if(ground!=0)return state.Mirror(ground);
        return ProductionControllerCoupledAuthoring.DynamicSupport(game)??ProductionControllerLocomotionAuthoring.Platform(game)??state.Entities.FirstOrDefault(e=>e.Kind is "Plane" or "Mesh");
    }
    internal static PhysicsMaterial? Preset(int action)
    {
        const long s=ControllerScene.S;return action switch
        {
            178=>new(0,0,0,PhysicsMaterialCombine.Minimum),
            179=>new(s,s/2,0,PhysicsMaterialCombine.Maximum),
            180=>new(s/2,s/4,3*s/4,RestitutionCombine:PhysicsMaterialCombine.Maximum),
            181=>null,_=>throw new InvalidDataException("LAB_MATERIAL_ACTION")
        };
    }
    internal static void Queue(ProductionControllerLabOwner owner,int action)
    {
        if(!owner.Game.SupportsMaterials)throw new InvalidDataException("LAB_MATERIAL_PROFILE");
        var target=Target(owner)??throw new InvalidDataException("LAB_MATERIAL_NO_SUPPORT");owner.Execute(owner.Game.MaterialEditCommand(target.Entity,Preset(action)));
    }
    internal static string Summary(ProductionControllerLabOwner owner)
    {
        var target=Target(owner);if(target is null)return "Material target none";
        var world=owner.Game.Observe().Physics;var authored=owner.Game.MaterialOf(target.Entity);
        var effective=authored??new PhysicsMaterial(world.Settings.FrictionRaw,world.Settings.FrictionRaw,world.Settings.RestitutionRaw);
        return $"Material support {target.ColliderId} [{target.Index}:{target.Generation}]\r\nAuthored {PhysicsControllerGame.MaterialDescriptor(authored)}\r\nEffective {PhysicsControllerGame.MaterialDescriptor(effective)} | pending {owner.Game.CoupledSession.PendingMaterialEdits.Length}";
    }
}
