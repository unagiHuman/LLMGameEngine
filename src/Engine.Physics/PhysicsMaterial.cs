using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>The greater authored mode wins: Average, Minimum, Multiply, Maximum.</summary>
public enum PhysicsMaterialCombine : uint { Average, Minimum, Multiply, Maximum }

/// <summary>Immutable isotropic contact coefficients in Q32.32 raw units.</summary>
public readonly record struct PhysicsMaterial(long StaticFrictionRaw, long DynamicFrictionRaw,
    long RestitutionRaw = 0, PhysicsMaterialCombine FrictionCombine = PhysicsMaterialCombine.Average,
    PhysicsMaterialCombine RestitutionCombine = PhysicsMaterialCombine.Average)
{
    public const string ContractId = "physics-material27-fixedrne-staticdynamic-proposal-cone-modepriority-average-min-multiply-saturate2-max-v1";
    public void Validate()
    {
        long s = Fix64.Scale;
        if (StaticFrictionRaw < 0 || StaticFrictionRaw > 2 * s || DynamicFrictionRaw < 0
            || DynamicFrictionRaw > StaticFrictionRaw) throw new RigidBodyException("MATERIAL_FRICTION");
        if (RestitutionRaw < 0 || RestitutionRaw > s) throw new RigidBodyException("MATERIAL_RESTITUTION");
        if ((uint)FrictionCombine > 3 || (uint)RestitutionCombine > 3) throw new RigidBodyException("MATERIAL_COMBINE");
    }
    public static PhysicsMaterial Combine(PhysicsMaterial a, PhysicsMaterial b)
    {
        a.Validate(); b.Validate();
        var friction = (PhysicsMaterialCombine)Math.Max((uint)a.FrictionCombine, (uint)b.FrictionCombine);
        var restitution = (PhysicsMaterialCombine)Math.Max((uint)a.RestitutionCombine, (uint)b.RestitutionCombine);
        static long Value(long x, long y, PhysicsMaterialCombine mode, long limit) => mode switch
        {
            PhysicsMaterialCombine.Average => DynamicsMath.Divide(checked((Int128)x + y), 2),
            PhysicsMaterialCombine.Minimum => Math.Min(x, y),
            PhysicsMaterialCombine.Multiply => Math.Min(limit, (Fix64.FromRaw(x) * Fix64.FromRaw(y)).Raw),
            PhysicsMaterialCombine.Maximum => Math.Max(x, y),
            _ => throw new RigidBodyException("MATERIAL_COMBINE")
        };
        return new(Value(a.StaticFrictionRaw, b.StaticFrictionRaw, friction, 2 * Fix64.Scale),
            Value(a.DynamicFrictionRaw, b.DynamicFrictionRaw, friction, 2 * Fix64.Scale),
            Value(a.RestitutionRaw, b.RestitutionRaw, restitution, Fix64.Scale), friction, restitution);
    }
}

public readonly record struct ColliderMaterialBinding(uint ColliderId, PhysicsMaterial Material);
/// <summary>Null means the collider inherits the World coefficients, rather than an explicit zero material.</summary>
public readonly record struct ColliderMaterialChange(uint ColliderId, PhysicsMaterial? Expected, PhysicsMaterial? Replacement);
