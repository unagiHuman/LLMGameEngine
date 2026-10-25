using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;

internal static class Physics2DSamples
{
    internal const long S=Fix64.Scale;
    internal static EntityId Id(int n)=>EntityId.Parse("8d876700-0000-4000-8000-"+n.ToString("D12"));
    internal static PhysicsVector2 V(string x,string y)=>PhysicsVector2.From(Fix64.Parse(x),Fix64.Parse(y));
    internal static Physics2DCollider[] Definitions()=>[
        new(Id(1),Physics2DShape.Capsule(Fix64.Parse("0.25"),Fix64.Parse("0.25")),new(-5*S/2,3*S/4+S/4096)){Mode=Physics2DBodyMode.Character},
        new(Id(2),Physics2DShape.Box(V("4","0.5")),V("0","-0.5")){Layer=8},
        new(Id(3),Physics2DShape.Box(V("0.75","0.125")),V("-2.5","0.125")){Mode=Physics2DBodyMode.Kinematic,Layer=8},
        new(Id(4),Physics2DShape.Box(V("0.25","0.75")),V("-1","0.75")){IsTrigger=true,Layer=2,Mask=1},
        new(Id(5),Physics2DShape.Box(V("0.25","0.75")),V("1.5","0.75")){Layer=8},
        new(Id(6),Physics2DShape.Circle(Fix64.Parse("0.5")),V("2.75","0.5")){Layer=8},
        new(Id(7),Physics2DShape.Capsule(Fix64.Parse("0.25"),Fix64.Parse("0.5")),V("-3.5","2.5")){IsTrigger=true,Layer=4,Mask=1}
    ];
    internal static Physics2DScene Create()=>Physics2DScene.Create(Definitions());
}
