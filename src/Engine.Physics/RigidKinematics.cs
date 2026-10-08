using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public readonly record struct KinematicTarget(uint BodyId, PhysicsVector3 Position, PhysicsQuaternion Orientation);
internal readonly record struct KinematicBodyMode(uint Id, PhysicsQuaternion Orientation);

public sealed partial class RigidDynamicsWorld
{
    public const string KinematicContractId = "physics-kinematic-translation-target64-infinitemass-delta1over8-fixedq-pending-fullsave-v8";
    private readonly uint[] _kinematicBodies;
    private KinematicTarget[] _pendingKinematicTargets = [];
    public uint[] KinematicBodies => (uint[])_kinematicBodies.Clone();
    public KinematicTarget[] PendingKinematicTargets => (KinematicTarget[])_pendingKinematicTargets.Clone();
    public bool KinematicProfile => _kinematicBodies.Length != 0;
    // Candidate-only drift cursor. A new Step overwrites it even after a failed Tick.
    private PhysicsVector3[] _kinematicStarts = [], _kinematicDeltas = [];
    private long _kinematicElapsed;
    private HashSet<uint>? _kinematicStepMoving;
    private HashSet<uint>? _kinematicCcdResponders;
    private static ContactBody[] PrepareKinematicBodies(IEnumerable<ContactBody> bodies, IEnumerable<uint>? ids, out uint[] modes, int bodyCapacity = RigidContactWorld.MaximumBodies)
    {
        ArgumentNullException.ThrowIfNull(bodies);
        modes=(ids??[]).Take(bodyCapacity+1).Order().ToArray();
        if(modes.Length>bodyCapacity || modes.Any(id=>id==0) || modes.Distinct().Count()!=modes.Length) throw new RigidBodyException("KINEMATIC_ID");
        var authored=bodies.Take(bodyCapacity+1).ToArray();
        foreach(uint id in modes)
        {
            int i=Array.FindIndex(authored,b=>b.State.Definition.Id==id);
            if(i<0 || !authored[i].IsStatic || authored[i].Geometry is null || authored[i].State.AngularMomentum!=default) throw new RigidBodyException("KINEMATIC_BODY");
            authored[i]=authored[i] with { IsKinematic=true };
            DynamicsMath.Bound(authored[i].State.Velocity,8*S);
            long norm=authored[i].State.Orientation.SquaredNormRaw();
            if(Int128.Abs((Int128)norm-S)>8) throw new RigidBodyException("KINEMATIC_ORIENTATION");
        }
        foreach(var b in authored)if(b.IsKinematic&&!modes.Contains(b.State.Definition.Id))throw new RigidBodyException("KINEMATIC_ID");
        return authored;
    }
    public void SetKinematicTargets(IEnumerable<KinematicTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var pending=targets.Take(BodyCapacity+1).OrderBy(t=>t.BodyId).ToArray();
        ValidateKinematicTargets(pending); _pendingKinematicTargets=pending;
        ClearIdleTickProof();
    }
    private void ValidateKinematicTargets(KinematicTarget[] targets)
    {
        if(targets.Length>BodyCapacity) throw new RigidBodyException("KINEMATIC_TARGET_COUNT");
        uint prior=0;
        foreach(var t in targets)
        {
            if(t.BodyId<=prior || !_kinematicBodies.Contains(t.BodyId)) throw new RigidBodyException("KINEMATIC_TARGET_ID"); prior=t.BodyId;
            var b=_bodies[_indices[t.BodyId]];
            if(t.Orientation!=b.State.Orientation) throw new RigidBodyException("KINEMATIC_ROTATION_UNSUPPORTED");
            DynamicsMath.Bound(t.Position,1024*S);
            var d=t.Position-b.State.Position;
            if(Int128.Abs((Int128)d.XRaw)>S/8 || Int128.Abs((Int128)d.YRaw)>S/8 || Int128.Abs((Int128)d.ZRaw)>S/8) throw new RigidBodyException("KINEMATIC_TARGET_DISTANCE");
        }
    }
    private void PrepareKinematicStep(ContactBody[] candidate)
    {
        ValidateKinematicTargets(_pendingKinematicTargets);
        _kinematicStepMoving=[];
        _kinematicCcdResponders=[];
        _kinematicStarts=new PhysicsVector3[candidate.Length];_kinematicDeltas=new PhysicsVector3[candidate.Length];_kinematicElapsed=0;
        if (_controllerExecutionPolicy == ControllerExecutionPolicy.Coupled26)
            for (int i = 0; i < candidate.Length; i++) candidate[i] = candidate[i] with { CoupledControllerContext = true };
        foreach(uint id in _kinematicBodies)
        {
            int i=_indices[id];var b=candidate[i];_kinematicStarts[i]=b.State.Position;
            var target=_pendingKinematicTargets.FirstOrDefault(t=>t.BodyId==id);
            var delta=target.BodyId==0?default:target.Position-b.State.Position;_kinematicDeltas[i]=delta;
            long yaw = _integratedYawRates.FirstOrDefault(r => r.BodyId == id).YawRateRaw;
            var angular = _coupledAngularRates.FirstOrDefault(r => r.BodyId == id).AngularVelocity;
            if(delta!=default || yaw!=0 || angular!=default)_kinematicStepMoving.Add(id);
            candidate[i]=b with { KinematicYawRateRaw=yaw, KinematicAngularVelocity=angular, State=b.State with { Velocity=new(checked(delta.XRaw*64),checked(delta.YRaw*64),checked(delta.ZRaw*64)) } };
            if(yaw!=0 || angular!=default)RigidContactSolver.Validate(candidate[i]);
        }
    }
    private void AdvanceKinematic(ContactBody[] bodies,long duration)
    {
        if(!KinematicProfile)return;
        _kinematicElapsed=checked(_kinematicElapsed+duration);
        if(_kinematicElapsed>S/64)throw new RigidBodyException("KINEMATIC_DRIFT_TIME");
        var fraction=Fix64.FromRaw(checked(_kinematicElapsed*64));
        foreach(uint id in _kinematicBodies)
        {
            int i=_indices[id];var b=bodies[i];
            var orientation=b.State.Orientation;
            if(b.KinematicAngularVelocity!=default)
            {
                var omega=b.KinematicAngularVelocity;
                var derivative=new PhysicsQuaternion(omega.XRaw,omega.YRaw,omega.ZRaw,0)*orientation;
                var next=orientation+derivative*(Fix64.FromRaw(duration)/Fix64.FromInt64(2));
                if(!next.TryNormalize(out orientation))throw new RigidBodyException("COUPLED_ANGULAR_ORIENTATION");
                orientation=orientation.Canonicalize();
            }
            if(b.KinematicYawRateRaw!=0)
            {
                var derivative=new PhysicsQuaternion(0,b.KinematicYawRateRaw,0,0)*orientation;
                var next=orientation+derivative*(Fix64.FromRaw(duration)/Fix64.FromInt64(2));
                if(!next.TryNormalize(out orientation))throw new RigidBodyException("INTEGRATED_YAW_ORIENTATION");
                orientation=orientation.Canonicalize();
            }
            bodies[i]=b with { State=b.State with { Position=_kinematicStarts[i]+_kinematicDeltas[i]*fraction, Orientation=orientation } };
            RigidContactSolver.Validate(bodies[i]);
        }
    }
    private uint[] ContinuousSeedsFor(ContactBody[] bodies) => _continuousBodies.Concat(_kinematicBodies).Concat(KinematicAffected(bodies)).Concat(_kinematicCcdResponders??[]).Distinct().Order().ToArray();
    private bool KinematicMoving(ContactBody[] bodies,uint id)=>_indices.TryGetValue(id,out int i)&&bodies[i].IsKinematic&&(bodies[i].State.Velocity!=default || bodies[i].KinematicYawRateRaw!=0 || bodies[i].KinematicAngularVelocity!=default);
    private bool ActiveKinematic(uint id)=>_kinematicStepMoving is null?KinematicMoving(_bodies,id):_kinematicStepMoving.Contains(id);
    private HashSet<uint> KinematicAffected(ContactBody[] bodies,RigidContact[]? contacts=null)
    {
        var affected=new HashSet<uint>();
        if(!KinematicProfile)return affected;
        foreach(var c in contacts??ContactsFor(bodies))
        {
            if(KinematicMoving(bodies,c.BodyA))affected.Add(c.BodyB);
            if(KinematicMoving(bodies,c.BodyB))affected.Add(c.BodyA);
        }
        foreach(var j in _joints)
        {
            if(KinematicMoving(bodies,j.BodyA))affected.Add(j.BodyB);
            if(KinematicMoving(bodies,j.BodyB))affected.Add(j.BodyA);
        }
        return affected;
    }
    private static ContactBody ApplyKinematicContext(ContactBody body,KinematicBodyMode[]? modes)
    {
        if(modes is null)return body;
        foreach(var m in modes)if(m.Id==body.State.Definition.Id)
        {
            if(!body.IsStatic || body.Geometry is null || body.State.Orientation!=m.Orientation || body.State.AngularMomentum!=default)throw new RigidBodyException("KINEMATIC_SNAPSHOT_BODY");
            return body with { IsKinematic=true };
        }
        return body;
    }
}
