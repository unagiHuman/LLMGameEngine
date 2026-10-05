using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const string JointCcdContractId = "physics-jointccd-closure-schur32-contact32-toi12-motoronce-pospath4096-atomic-v4";
    public bool JointCcdProfile => (_continuousBodies.Length!=0 || KinematicProfile) && _joints.Length!=0 && (_meshes.Length!=0 || _bodies.Any(b=>b.Geometry is not null));
    // Ephemeral candidate audit, reset at each position phase. Never authoritative or serialized.
    private long[]? _ccdPositionPath;
    private HashSet<uint> JointClosure(ContactBody[] bodies,IEnumerable<uint> seeds)
    {
        var result=seeds.Where(id=>_indices.TryGetValue(id,out int i)&&!bodies[i].IsStatic).ToHashSet();
        bool changed;
        do
        {
            changed=false;
            foreach(var j in _joints)
            {
                if(bodies[_indices[j.BodyA]].IsStatic || bodies[_indices[j.BodyB]].IsStatic)continue;
                if(result.Contains(j.BodyA)||result.Contains(j.BodyB))
                {changed|=result.Add(j.BodyA);changed|=result.Add(j.BodyB);}
            }
        }while(changed);
        return result;
    }
    private void GuardCcdPosition(ContactBody[] before,ContactBody[] after)
    {
        if(!(JointCcdProfile || MeshCcdProfile || ManifoldCcdActive) || _ccdPositionPath is null)return;
        // Every dynamic joint group is guarded: an unmarked CCD target can wake
        // and transmit an impact into a different component during this Substep.
        for(int i=0;i<before.Length;i++)
        {
            var a=before[i];var b=after[i];uint id=a.State.Definition.Id;
            if(a.IsStatic||!_indices.TryGetValue(id,out int index))continue;
            long radius=a.Geometry is {ShapeKind:RigidGeometryKind.Compound} g
                ? g.Children.Max(c=>checked(RigidShapeGeometry.LengthCeiling(c.LocalPosition)+RigidShapeGeometry.BoundingRadiusRaw(c.Geometry)))
                : a.Geometry is {} simple?RigidShapeGeometry.BoundingRadiusRaw(simple): a.State.Definition.Shape switch
                {RigidShape.Sphere=>a.State.Definition.Dimensions.XRaw,_=>RigidShapeGeometry.LengthCeiling(a.State.Definition.Dimensions)};
            var q=a.State.Orientation;var r=b.State.Orientation;
            long Difference(bool negate)=>checked(Math.Abs(checked(q.XRaw+(negate?r.XRaw:-r.XRaw)))+Math.Abs(checked(q.YRaw+(negate?r.YRaw:-r.YRaw)))
                +Math.Abs(checked(q.ZRaw+(negate?r.ZRaw:-r.ZRaw)))+Math.Abs(checked(q.WRaw+(negate?r.WRaw:-r.WRaw))));
            long dq=Math.Min(Difference(false),Difference(true));
            // Four times the quaternion L1 difference bounds the matrix path
            // for these near-unit authored quaternions, with outward RNE guard.
            long rotation=checked((long)(((Int128)4*dq*radius+S-1)/S));
            long travel=checked(RigidShapeGeometry.LengthCeiling(b.State.Position-a.State.Position)+rotation);
            long total=checked(_ccdPositionPath[index]+travel);
            if(total>RigidContactWorld.SlopRaw)throw new RigidBodyException("JOINT_CCD_POSITION_PATH",$"tick={Tick},body={id},pathRaw={total},limitRaw={RigidContactWorld.SlopRaw}");
            _ccdPositionPath[index]=total;
        }
    }
    private int DriftJointShapes(ContactBody[] bodies,long duration,int substep,List<DynamicsImpulseEvent> events,BodySleepState[]? activity,JointState[] states)
    {
        int batches=0,impacts=0;var enabled=JointClosure(bodies,ContinuousSeedsFor(bodies));enabled.UnionWith(_kinematicBodies);
        while(true)
        {
            var hits=new List<ShapeSweepHit>();
            void Select(ShapeSweepHit hit)
            {
                var a=RigidShapeSweep.PoseAt(Read(bodies,hit.BodyA),duration,hit.FractionRaw);
                var b=_indices.ContainsKey(hit.BodyB)?RigidShapeSweep.PoseAt(Read(bodies,hit.BodyB),duration,hit.FractionRaw):Read(bodies,hit.BodyB);
                var c=new RigidContact(hit.BodyA,hit.BodyB,hit.FeatureId,hit.Point,hit.Normal,0,hit.ChildA,hit.ChildB);
                if(RigidContactSolver.NormalVelocity(a,b,c).Raw>=-S/65536)
                {
                    if(duration>0&&hit.FractionRaw<S&&(RigidShapeSweep.JointSupportRotates(a)||RigidShapeSweep.JointSupportRotates(b)))
                        throw new RigidBodyException("SHAPE_SWEEP_NONCLOSING_ROTATION_PROXIMITY");
                    return;
                }
                hits.Add(hit);
            }
            for(int i=0;i<bodies.Length;i++)
            {
                var a=bodies[i];uint aid=a.State.Definition.Id;
                for(int j=i+1;j<bodies.Length;j++)
                {
                    var b=bodies[j];uint bid=b.State.Definition.Id;
                    if(a.IsStatic&&b.IsStatic||!enabled.Contains(aid)&&!enabled.Contains(bid)||!PhysicalPairAllowed(aid,bid)||ConstraintSleeping(activity,aid,bid))continue;
                    foreach(var hit in ContactManifoldCcdProfile ? RigidShapeSweep.BetweenManifoldCandidates(a,b,duration) : RigidShapeSweep.BetweenJointCandidates(a,b,duration))Select(hit);
                }
                if(a.IsStatic||!enabled.Contains(aid)||Sleeping(activity,_indices,aid))continue;
                foreach(var plane in _planes)if(PhysicalPairAllowed(aid,plane.Id))foreach(var hit in ContactManifoldCcdProfile ? RigidShapeSweep.AgainstPlaneManifoldCandidates(a,plane,duration) : RigidShapeSweep.AgainstPlaneJointCandidates(a,plane,duration))Select(hit);
                foreach(var mesh in _meshes)if(PhysicalPairAllowed(aid,mesh.Id))foreach(var hit in RigidShapeSweep.AgainstMeshCandidates(a,mesh,duration))Select(hit);
            }
            if(hits.Count==0){PoseDrift(bodies,duration,activity);break;}
            if(batches++==8)throw new RigidBodyException("DYNAMICS_CCD_IMPACT_LIMIT");
            var ordered=hits.OrderBy(h=>h.FractionRaw).ThenBy(h=>h.BodyA).ThenBy(h=>h.BodyB).ThenBy(h=>h.ChildA).ThenBy(h=>h.ChildB).ThenBy(h=>h.FeatureId).ToArray();
            long fraction=ordered[0].FractionRaw;
            var simultaneous=ordered.Where(h=>h.FractionRaw==fraction).ToArray();
            long advance=(Fix64.FromRaw(duration)*Fix64.FromRaw(fraction)).Raw;
            PoseDrift(bodies,advance,activity);duration-=advance;
            var affected=JointClosure(bodies,simultaneous.SelectMany(h=>new[]{h.BodyA,h.BodyB}));enabled.UnionWith(affected);
            if(KinematicProfile)_kinematicCcdResponders!.UnionWith(affected);
            WakeComponents(bodies,activity,affected);
            var contacts=simultaneous.Select(h=>new RigidContact(h.BodyA,h.BodyB,h.FeatureId,h.Point,h.Normal,0,h.ChildA,h.ChildB)).ToArray();
            if (MeshCcdProfile || ContactManifoldCcdProfile)
            {
                // Recover the finite contact manifold at the certified pose.
                // Distinct triangles may sample the same physical support plane
                // a few raw times apart; handle its simultaneous points together.
                var expanded = new List<RigidContact>();
                foreach (var hit in simultaneous)
                {
                    var mesh = _meshes.FirstOrDefault(m=>m.Id==hit.BodyB);
                    if (mesh.Mesh is null)
                    {
                        var face = ContactManifoldCcdProfile ? RigidShapeCollision.CertifiedCcdFaceContacts(Read(bodies, hit.BodyA),
                            _indices.ContainsKey(hit.BodyB) ? Read(bodies,hit.BodyB) : null,
                            _planes.Any(p=>p.Id==hit.BodyB) ? _planes.First(p=>p.Id==hit.BodyB) : null, hit) : [];
                        if (face.Length != 0) expanded.AddRange(face);
                        else expanded.Add(new(hit.BodyA,hit.BodyB,hit.FeatureId,hit.Point,hit.Normal,0,hit.ChildA,hit.ChildB));
                        continue;
                    }
                    var finite = RigidMeshCollision.AgainstMesh(Read(bodies,hit.BodyA),mesh,true).Where(c=>c.ChildA==hit.ChildA && MeshBandContact(c,mesh)).ToArray();
                    if (finite.Length == 0) expanded.Add(new(hit.BodyA,hit.BodyB,hit.FeatureId,hit.Point,hit.Normal,0,hit.ChildA,hit.ChildB));
                    else expanded.AddRange(finite.Select(c=>c with {PenetrationRaw=0}));
                }
                contacts = expanded.OrderBy(c=>c.BodyA).ThenBy(c=>c.BodyB).ThenBy(c=>c.ChildA).ThenBy(c=>c.FeatureId)
                    .GroupBy(c=>(c.BodyA,c.BodyB,c.ChildA,c.ChildB,c.Point,c.Normal)).Select(g=>g.First()).ToArray();
            }
            var normal=new long[contacts.Length];var tangent=new PhysicsVector3[contacts.Length];
            var target=contacts.Select(c=>Math.Max(0,(-Fix64.FromRaw(_settings.RestitutionRaw)*RigidContactSolver.NormalVelocity(Read(bodies,c.BodyA),Read(bodies,c.BodyB),c)).Raw)).ToArray();
            var joints=Enumerable.Range(0,_joints.Length).Where(i=>affected.Contains(_joints[i].BodyA)||affected.Contains(_joints[i].BodyB)).ToArray();
            var local=bodies.Where(b=>b.IsStatic||affected.Contains(b.State.Definition.Id)).ToArray();
            if(!RigidShapeJointProjection.TryCreate(local,joints.Select(j=>_joints[j]).ToArray(),out var metric,velocityMetric:true))
                throw new RigidBodyException("JOINT_CCD_METRIC");
            var allContacts=contacts;var allTargets=target;
            if(MeshCcdProfile || ContactManifoldCcdProfile)
            {
                var basis=metric!.IndependentNormalIndices(local,contacts);
                contacts=basis.Select(i=>allContacts[i]).ToArray();target=basis.Select(i=>allTargets[i]).ToArray();
                normal=new long[contacts.Length];tangent=new PhysicsVector3[contacts.Length];
            }
            for(int iteration=0;iteration<VelocityIterations;iteration++)
            {
                foreach(int j in joints)
                {var d=_joints[j];var a=Read(bodies,d.BodyA);var b=Read(bodies,d.BodyB);RigidJointSolver.SolveVelocityCcd(d,ref a,ref b,ref states[j],duration);Store(bodies,a);Store(bodies,b);}
                for(int i=0;i<local.Length;i++)local[i]=Read(bodies,local[i].State.Definition.Id);
                metric!.CorrectVelocity(local,states);
                metric.SolveContactNormals(local,states,contacts,target,normal);
                for(int i=0;i<contacts.Length;i++)
                {
                    var c=contacts[i];var a=local[Array.FindIndex(local,x=>x.State.Definition.Id==c.BodyA)];var b=_indices.ContainsKey(c.BodyB)?local[Array.FindIndex(local,x=>x.State.Definition.Id==c.BodyB)]:Read(bodies,c.BodyB);
                    long next=normal[i];
                    if(_settings.FrictionRaw!=0)
                    {
                        a=local[Array.FindIndex(local,x=>x.State.Definition.Id==c.BodyA)];b=_indices.ContainsKey(c.BodyB)?local[Array.FindIndex(local,x=>x.State.Definition.Id==c.BodyB)]:Read(bodies,c.BodyB);
                        var(x,y)=RigidFrictionSolver.Tangents(c.Normal);var relative=RigidFrictionSolver.RelativeVelocity(a,b,c);
                        long xx=metric.VelocityMetric(local,c,x,x),yy=metric.VelocityMetric(local,c,y,y),xy=metric.VelocityMetric(local,c,x,y);
                        Int128 determinant=(Int128)xx*yy-(Int128)xy*xy;
                        long vx=PhysicsVector3.Dot(relative,x).Raw,vy=PhysicsVector3.Dot(relative,y).Raw;
                        long dx,dy;
                        if(determinant>64)
                        {dx=DynamicsMath.Divide(((Int128)vy*xy-(Int128)vx*yy)*S,determinant);dy=DynamicsMath.Divide(((Int128)vx*xy-(Int128)vy*xx)*S,determinant);}
                        else
                        {
                            // A hinge can leave only one tangent DOF. Use the
                            // rank-one positive metric's bounded pseudoinverse;
                            // a fully fixed tangent has no impulse response.
                            long trace=checked(xx+yy);
                            if(xx < -64 || yy < -64 || determinant < -4096*(Int128)Math.Max(1,trace))throw new RigidBodyException("JOINT_CCD_TANGENT_MASS");
                            if(trace<=64){dx=dy=0;}
                            else {dx=DynamicsMath.Divide(-((Int128)xx*vx+(Int128)xy*vy)*S,(Int128)trace*trace);dy=DynamicsMath.Divide(-((Int128)xy*vx+(Int128)yy*vy)*S,(Int128)trace*trace);}
                        }
                        var t=RigidFrictionSolver.Clamp(tangent[i]+x*Fix64.FromRaw(dx)+y*Fix64.FromRaw(dy),c.Normal,next,_settings.FrictionRaw);
                        DynamicsMath.Bound(t,512*S);
                        metric.ContactVelocityImpulse(local,states,c,t-tangent[i]);tangent[i]=t;
                    }
                }
                foreach(var body in local)Store(bodies,body);
            }
            foreach(var body in bodies)
            {try{RigidContactSolver.Validate(body);}catch(RigidBodyException e){var detail=string.Join(';',simultaneous.Select(h=>$"{h.BodyA}/{h.BodyB}:{h.Point}:{h.Normal}"));throw new RigidBodyException(e.Code,$"tick={Tick},substep={substep},body={body.State.Definition.Id},omegaRaw={RigidContactSolver.AngularVelocity(body).LengthRaw()},manifold={ContactManifoldCcdProfile},contacts={allContacts.Length},basis={contacts.Length},hits={detail}");}}
            foreach(int j in joints)
            {
                var d=_joints[j];var a=Read(bodies,d.BodyA);var b=Read(bodies,d.BodyB);
                RigidJointSolver.ValidateVelocityCcd(d,a,b,states[j],duration);
                var wa=RigidContactSolver.AngularVelocity(a);var wb=RigidContactSolver.AngularVelocity(b);
                var va=a.State.Velocity+PhysicsVector3.Cross(wa,a.State.Orientation.Rotate(d.LocalAnchorA));
                var vb=b.State.Velocity+PhysicsVector3.Cross(wb,b.State.Orientation.Rotate(d.LocalAnchorB));
                long error=(va-vb).LengthRaw();
                if(d.Kind==JointKind.Hinge)error=Math.Max(error,PhysicsVector3.Cross(wb-wa,a.State.Orientation.Rotate(d.LocalAxisA)).LengthRaw());
                if((Fix64.FromRaw(error)*Fix64.FromRaw(duration)).Raw>RigidContactWorld.SlopRaw)
                    throw new RigidBodyException("JOINT_CCD_VELOCITY_RESIDUAL",$"tick={Tick},joint={d.Id},velocityRaw={error},remainingRaw={duration}");
            }
            bool progress=false;
            if(MeshCcdProfile || ContactManifoldCcdProfile)for(int i=0;i<allContacts.Length;i++)
            {
                var c=allContacts[i];
                if(RigidContactSolver.NormalVelocity(Read(bodies,c.BodyA),Read(bodies,c.BodyB),c).Raw<allTargets[i]-S/65536)
                    throw new RigidBodyException("MESH_CCD_FULL_NORMAL_RESIDUAL",$"tick={Tick},pair={c.BodyA}/{c.BodyB},feature={c.FeatureId}");
            }
            for(int i=0;i<contacts.Length;i++)
            {
                var c=contacts[i];
                if(RigidContactSolver.NormalVelocity(Read(bodies,c.BodyA),Read(bodies,c.BodyB),c).Raw<-S/65536)throw new RigidBodyException("JOINT_CCD_CONTACT_VELOCITY");
                if(normal[i]>0 && Int128.Abs((Int128)RigidContactSolver.NormalVelocity(Read(bodies,c.BodyA),Read(bodies,c.BodyB),c).Raw-target[i])>S/65536)
                    throw new RigidBodyException("JOINT_CCD_RESTITUTION_RESIDUAL",$"tick={Tick},substep={substep},pair={c.BodyA}/{c.BodyB},normal={normal[i]},target={target[i]},actual={RigidContactSolver.NormalVelocity(Read(bodies,c.BodyA),Read(bodies,c.BodyB),c).Raw}");
                if(normal[i]<=0)continue;
                progress=true;events.Add(new(substep,c,normal[i],tangent[i],true,true));impacts++;
            }
            if(!progress)throw new RigidBodyException("DYNAMICS_CCD_NO_PROGRESS");
        }
        return impacts;
    }
    private static bool MeshBandContact(RigidContact c,RigidStaticMeshCollider mesh)
    {
        if(c.PenetrationRaw!=0)return true;
        var t=mesh.Mesh.GetTriangle((uint)c.FeatureId);
        t=t with{A=t.A+mesh.Position,B=t.B+mesh.Position,C=t.C+mesh.Position};
        var point=RigidMeshCollision.CurveTriangleWitness(RigidGeometryKind.Sphere,default,c.Point,PhysicsQuaternion.Identity,t);
        return checked(2*RigidShapeGeometry.LengthCeiling(point.Axis-point.Triangle)+4)<=RigidShapeSweep.ContactBandRaw;
    }
}
