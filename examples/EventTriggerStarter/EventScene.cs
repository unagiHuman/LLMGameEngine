using System.Numerics;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Rendering;
using Engine.Simulation;

internal static class EventScene
{
    internal static EntityId Id(int id) => EntityId.Parse("00000000-0000-0000-0000-" + id.ToString("D12", System.Globalization.CultureInfo.InvariantCulture));
    internal static PrimitiveScene Create()
    {
        Fix64 F(string s) => Fix64.Parse(s);
        PhysicsVector3 P(string x, string y, string z = "0") => new(F(x).Raw, F(y).Raw, F(z).Raw);
        EcsEntityDefinition E(int id, string name) => new(Id(id), name, []);
        ForwardMaterial M(string name, Vector4 color) => new(name, color, 0, .45f, [255,255,255,255], new string('0',64), "EventScene.Create");
        return PrimitiveScene.CreateWithCollision([
            new(E(1,"mover"),PrimitiveFactory.Sphere("mover",F("0.25")),M("blue",new(.06f,.32f,.9f,1)),P("-3","1"),velocity:P("4","0")),
            new(E(2,"sensor"),PrimitiveFactory.Box("sensor",F("8"),F("0.25"),F("3")),M("yellow",new(.8f,.55f,.04f,1)),P("0","0.75"),isStatic:true),
            new(E(3,"door"),PrimitiveFactory.Box("door",F("1"),F("2"),F("2")),M("red",new(.7f,.09f,.04f,1)),P("3","1"),isStatic:true),
            new(E(4,"floor"),PrimitiveFactory.Plane("floor",F("10"),F("8")),M("floor",new(.3f,.35f,.4f,1)),default,isStatic:true)
        ], new([new(2,1,uint.MaxValue,true)]), settings:new(default));
    }
}
