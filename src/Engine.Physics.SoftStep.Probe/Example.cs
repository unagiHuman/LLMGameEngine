using Engine.Physics.SoftStep;

namespace Engine.Physics.SoftStep.Probe;

/// <summary>The minimal public C# example of spec/physics-softstep-world-v1.md (game code only).</summary>
internal static class Example
{
    internal static int Run()
    {
        // A world with a floor plane (id 1) at y = 0.
        var world = new SoftWorld(new SoftWorldSettings { Gravity = new(0f, -9.81f, 0f) },
            [new SoftPlane(1, SoftVector3.UnitY, 0f, SoftMaterial.Default)]);

        // A 0.5 m cube of 2 kg, dropped from 3 m with a little spin, and a static step.
        world.AddBody(SoftBodyDefinition.Box(10, new(0.25f, 0.25f, 0.25f), 2f, SoftMaterial.Default),
            new SoftBodyState(new(0f, 3f, 0f), SoftQuaternion.FromAxisAngle(new(0f, 0f, 1f), 0.3f), default, new(0f, 1f, 0f)));
        world.AddBody(SoftBodyDefinition.StaticBox(11, new(1f, 0.1f, 1f), SoftMaterial.Default), SoftBodyState.At(new(2.5f, 0.1f, 0f)));

        // Two seconds at 64 Hz; push once at 1 s.
        for (int tick = 0; tick < 128; tick++)
        {
            if (tick == 64) world.ApplyLinearImpulse(10, new(1f, 0f, 0f));
            world.Step();
        }
        SoftPose pose = world.GetPose(10);
        byte[] save = world.Save();                 // PHYSOFT1 + contract fingerprint
        SoftWorld again = SoftWorld.Load(save);      // continues bit for bit
        Console.WriteLine($"cube at ({pose.Position.X:F3}, {pose.Position.Y:F3}, {pose.Position.Z:F3}), save {save.Length} bytes");
        Console.WriteLine(again.Describe());
        return pose.Position.Y is > 0.2f and < 0.3f ? 0 : 4;
    }
}
