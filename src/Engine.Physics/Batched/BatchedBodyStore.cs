using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Batched;

/// <summary>One owner of persistent numerical body buffers; ContactBody is a phase-boundary adapter.</summary>
internal sealed class BatchedBodyStore
{
    internal ContactBody[] Templates { get; }
    internal ContactBody[] Adapter { get; }
    internal PhysicsVector3[] Position { get; }
    internal PhysicsQuaternion[] Orientation { get; }
    internal PhysicsVector3[] Velocity { get; }
    internal PhysicsVector3[] Momentum { get; }
    internal PhysicsVector3[] Omega { get; }
    internal Fix64[] InverseMass { get; }
    internal PhysicsVector3[] ResponseX { get; }
    internal PhysicsVector3[] ResponseY { get; }
    internal PhysicsVector3[] ResponseZ { get; }
    internal int Count => Templates.Length;

    internal BatchedBodyStore(ContactBody[] canonical)
    {
        Templates = (ContactBody[])canonical.Clone(); Adapter = (ContactBody[])canonical.Clone();
        int count = canonical.Length;
        Position = new PhysicsVector3[count]; Orientation = new PhysicsQuaternion[count];
        Velocity = new PhysicsVector3[count]; Momentum = new PhysicsVector3[count]; Omega = new PhysicsVector3[count];
        InverseMass = new Fix64[count]; ResponseX = new PhysicsVector3[count];
        ResponseY = new PhysicsVector3[count]; ResponseZ = new PhysicsVector3[count];
        for (int i = 0; i < count; i++)
        {
            var state = canonical[i].State;
            Position[i] = state.Position; Orientation[i] = state.Orientation;
            Velocity[i] = state.Velocity; Momentum[i] = state.AngularMomentum;
        }
        Prepare();
    }

    internal void ResetFrom(BatchedBodyStore accepted)
    {
        if (ReferenceEquals(this, accepted) || Count != accepted.Count) throw new RigidBodyException("BATCHED_STORE_OWNER");
        for (int i = 0; i < Count; i++)
            if (Templates[i].State.Definition != accepted.Templates[i].State.Definition
                || Templates[i].IsStatic != accepted.Templates[i].IsStatic
                || !ReferenceEquals(Templates[i].Geometry, accepted.Templates[i].Geometry))
                throw new RigidBodyException("BATCHED_STORE_TOPOLOGY");
        accepted.Position.CopyTo(Position, 0); accepted.Orientation.CopyTo(Orientation, 0);
        accepted.Velocity.CopyTo(Velocity, 0); accepted.Momentum.CopyTo(Momentum, 0); accepted.Omega.CopyTo(Omega, 0);
        accepted.InverseMass.CopyTo(InverseMass, 0); accepted.ResponseX.CopyTo(ResponseX, 0);
        accepted.ResponseY.CopyTo(ResponseY, 0); accepted.ResponseZ.CopyTo(ResponseZ, 0);
        RefreshAdapter();
    }

    internal void Prepare()
    {
        RefreshAdapter();
        for (int i = 0; i < Count; i++)
        {
            var body = Adapter[i];
            InverseMass[i] = RigidContactSolver.InverseMass(body);
            Omega[i] = RigidContactSolver.AngularVelocity(body);
            ResponseX[i] = RigidContactSolver.WorldInverseInertia(body, PhysicsVector3.UnitX);
            ResponseY[i] = RigidContactSolver.WorldInverseInertia(body, PhysicsVector3.UnitY);
            ResponseZ[i] = RigidContactSolver.WorldInverseInertia(body, PhysicsVector3.UnitZ);
        }
    }

    internal void RefreshAdapter()
    {
        for (int i = 0; i < Count; i++)
        {
            var template = Templates[i];
            Adapter[i] = template with { State = template.State with
            {
                Position = Position[i], Orientation = Orientation[i], Velocity = Velocity[i], AngularMomentum = Momentum[i]
            } };
        }
    }

    internal ContactBody[] Export()
    {
        RefreshAdapter(); return (ContactBody[])Adapter.Clone();
    }

    internal PhysicsVector3 Response(int index, PhysicsVector3 angularJacobian) => index < 0 ? default
        : ResponseX[index] * Fix64.FromRaw(angularJacobian.XRaw)
            + ResponseY[index] * Fix64.FromRaw(angularJacobian.YRaw)
            + ResponseZ[index] * Fix64.FromRaw(angularJacobian.ZRaw);

    internal void Apply(int index, PhysicsVector3 linearJacobian, PhysicsVector3 angularJacobian,
        PhysicsVector3 angularResponse, long delta)
    {
        if (index < 0 || Templates[index].IsStatic || delta == 0) return;
        var impulse = Fix64.FromRaw(delta);
        Velocity[index] += linearJacobian * InverseMass[index] * impulse;
        Momentum[index] += angularJacobian * impulse;
        Omega[index] += angularResponse * impulse;
    }
}
