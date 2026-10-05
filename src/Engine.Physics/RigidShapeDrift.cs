using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    private int DriftShapes(ContactBody[] bodies, long duration, int substep, List<DynamicsImpulseEvent> events, BodySleepState[]? activity)
    {
        int count = 0; var enabled = ContinuousSeedsFor(bodies).ToHashSet();
        while (true)
        {
            ShapeSweepHit? earliest = null;
            void Select(ShapeSweepHit? value)
            {
                if (value is not { } hit) return;
                var a = RigidShapeSweep.PoseAt(Read(bodies,hit.BodyA),duration,hit.FractionRaw);
                var b = _indices.ContainsKey(hit.BodyB) ? RigidShapeSweep.PoseAt(Read(bodies,hit.BodyB),duration,hit.FractionRaw) : Read(bodies,hit.BodyB);
                var contact = new RigidContact(hit.BodyA,hit.BodyB,hit.FeatureId,hit.Point,hit.Normal,0,hit.ChildA,hit.ChildB);
                long closing = RigidContactSolver.NormalVelocity(a,b,contact).Raw;
                if (closing >= -S/65536)
                {
                    bool rotates = _meshes.Length != 0 || KinematicProfile ? RigidShapeSweep.JointSupportRotates(a) || RigidShapeSweep.JointSupportRotates(b) : RigidContactSolver.AngularVelocity(a)!=default || RigidContactSolver.AngularVelocity(b)!=default;
                    if (duration>0 && hit.FractionRaw<S && rotates)
                        throw new RigidBodyException("SHAPE_SWEEP_NONCLOSING_ROTATION_PROXIMITY");
                    return;
                }
                var key=(hit.FractionRaw,hit.BodyA,hit.BodyB,hit.ChildA,hit.ChildB,hit.FeatureId);
                if (earliest is not { } old || Comparer<(long,uint,uint,uint,uint,ulong)>.Default.Compare(key,(old.FractionRaw,old.BodyA,old.BodyB,old.ChildA,old.ChildB,old.FeatureId))<0) earliest=hit;
            }
            for(int i=0;i<bodies.Length;i++)
            {
                var a=bodies[i]; uint aid=a.State.Definition.Id;
                for(int j=i+1;j<bodies.Length;j++)
                {
                    var b=bodies[j];uint bid=b.State.Definition.Id;
                    if(a.IsStatic&&b.IsStatic || !enabled.Contains(aid)&&!enabled.Contains(bid) || !PhysicalPairAllowed(aid,bid) || ConstraintSleeping(activity,aid,bid))continue;
                    foreach(var hit in _meshes.Length != 0 || KinematicProfile ? RigidShapeSweep.BetweenJointCandidates(a,b,duration) : RigidShapeSweep.BetweenCandidates(a,b,duration))Select(hit);
                }
                if(a.IsStatic||!enabled.Contains(aid)||Sleeping(activity,_indices,aid))continue;
                foreach(var plane in _planes)if(PhysicalPairAllowed(aid,plane.Id))foreach(var hit in KinematicProfile?RigidShapeSweep.AgainstPlaneJointCandidates(a,plane,duration):RigidShapeSweep.AgainstPlaneCandidates(a,plane,duration))Select(hit);
                foreach(var mesh in _meshes)if(PhysicalPairAllowed(aid,mesh.Id))foreach(var hit in RigidShapeSweep.AgainstMeshCandidates(a,mesh,duration))Select(hit);
            }
            if(earliest is not { } found){PoseDrift(bodies,duration,activity);break;}
            if(count==8)throw new RigidBodyException("DYNAMICS_CCD_IMPACT_LIMIT");
            long advance=(Fix64.FromRaw(duration)*Fix64.FromRaw(found.FractionRaw)).Raw;
            PoseDrift(bodies,advance,activity);duration-=advance;WakeComponents(bodies,activity,[found.BodyA,found.BodyB]);
            if(KinematicProfile)foreach(uint id in new[]{found.BodyA,found.BodyB})if(_indices.TryGetValue(id,out int index)&&!bodies[index].IsStatic){enabled.Add(id);_kinematicCcdResponders!.Add(id);}
            var c=new RigidContact(found.BodyA,found.BodyB,found.FeatureId,found.Point,found.Normal,0,found.ChildA,found.ChildB);
            var impact=RigidFrictionSolver.ResolveImpact(Read(bodies,found.BodyA),Read(bodies,found.BodyB),c,_settings.RestitutionRaw,_settings.FrictionRaw);
            if(impact.NormalImpulseRaw<=0)throw new RigidBodyException("DYNAMICS_CCD_NO_PROGRESS");
            Store(bodies,impact.BodyA);Store(bodies,impact.BodyB);
            events.Add(new(substep,c,impact.NormalImpulseRaw,impact.TangentImpulse,true,found.ProximityBand));count++;
        }
        return count;
    }
}
