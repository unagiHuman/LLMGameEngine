using Engine.Contracts;
using Engine.Physics.SoftStep;
using Engine.Physics.SoftStep.Session;
using Engine.Simulation;

namespace Engine.Physics.SoftStep.SessionProbe;

/// <summary>The minimal SoftRigidSession example of the SDK's docs/softstep.md (game code only): a box falls onto the
/// floor and sleeps.</summary>
internal static class Example
{
    internal static int Run()
    {
        // Physics: a floor plane (id 1) at y = 0. ECS: the physics binding and pose components are added by the session.
        var session = new SoftRigidSession(new SoftWorldSettings(), [new SoftPlane(1, SoftVector3.UnitY, 0f, SoftMaterial.Default)]);

        // One 0.5 m box of 1 kg, 2 m above the floor: an entity (gameplay components only) and its body.
        var crate = EntityId.Parse("c0000000-0000-4000-8000-000000000001");
        uint id = session.AllocateColliderIds(1)[0];   // the smallest free id: 2
        session.QueueCreateBody(new EcsEntityDefinition(crate, "crate", []),
            SoftBodyDefinition.Box(id, new(0.25f, 0.25f, 0.25f), 1f, SoftMaterial.Default), SoftBodyState.At(new(0f, 2f, 0f)));

        // Step until it sleeps (0.5 s below 0.01 m/s); StepChanges() feeds EcsRenderBridge.Apply the same way.
        while (session.AwakeBodyCount > 0 || session.Tick == 0)
        {
            session.StepChanges();
            if (session.Tick > 640) return 4;
        }
        SoftPose pose = session.GetPose(crate);
        SoftBodySleep sleep = session.SleepStates[0];
        byte[] save = session.Save();                          // SOFTSES1: ECS save + SoftStep save (sleep included)
        SoftRigidSession again = SoftRigidSession.Load(save);   // continues bit for bit
        Console.WriteLine($"asleep at tick {session.Tick}: y {pose.Position.Y:F4}, collider {sleep.ColliderId} asleep {sleep.Asleep}, save {save.Length} bytes, reloaded tick {again.Tick}");
        return sleep.Asleep && pose.Position.Y is > 0.24f and < 0.26f ? 0 : 4;
    }
}
