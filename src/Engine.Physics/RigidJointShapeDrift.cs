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
    private bool CcdPositionGuardActive => _ccdPositionPath is not null && (JointCcdProfile || MeshCcdProfile || ManifoldCcdActive);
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
            // A pure COM-centred Sphere has exactly orientation-independent
            // support and bounds. Its Joint anchors still rotate and retain
            // their separate residual/velocity/omega checks; CCD geometry only
            // travels by its COM. Compound/off-centre children are not spheres.
            bool invariantSphere = _jointControllerContactRecovery && _joints.Length != 0
                && (a.Geometry is { ShapeKind: RigidGeometryKind.Sphere }
                    || a.Geometry is null && a.State.Definition.Shape == RigidShape.Sphere);
            long rotation=invariantSphere ? 0 : checked((long)(((Int128)4*dq*radius+S-1)/S));
            long translation=RigidShapeGeometry.LengthCeiling(b.State.Position-a.State.Position);
            long travel=checked(translation+rotation);
            long total=checked(_ccdPositionPath[index]+travel);
            if(total>RigidContactWorld.SlopRaw)throw new RigidBodyException("JOINT_CCD_POSITION_PATH",$"tick={Tick},body={id},pathRaw={total},limitRaw={RigidContactWorld.SlopRaw},priorPathRaw={_ccdPositionPath[index]},translationRaw={translation},rotationRaw={rotation},quaternionL1Raw={dq}");
            _ccdPositionPath[index]=total;
        }
    }
    // Explicit v19 public-Step primitive scope. Controller/default routes retain
    // their original scopes; static Compound and every kinematic world are excluded.
    private bool StabilizedPublicPrimitiveContactScope(ContactBody[] bodies) =>
        _stabilizationV19Enabled && _controllerExecutionPolicy == ControllerExecutionPolicy.Legacy
        && _joints.Length == 0 && _meshes.Length == 0 && NoContactRestitution
        && AnyContactFriction && _kinematicBodies.Length == 0
        && bodies.All(body => (body.Geometry?.ShapeKind ?? (RigidGeometryKind)body.State.Definition.Shape)
            is RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule);
    private int DriftJointShapes(ContactBody[] bodies,long duration,int substep,List<DynamicsImpulseEvent> events,BodySleepState[]? activity,JointState[] states)
    {
        bool stabilizedPublicPrimitiveRecovery = StabilizedPublicPrimitiveContactScope(bodies);
        bool recoverContacts = _controllerContactRecovery || stabilizedPublicPrimitiveRecovery;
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
                        throw new RigidBodyException("SHAPE_SWEEP_NONCLOSING_ROTATION_PROXIMITY",
                            _controllerExecutionPolicy==ControllerExecutionPolicy.Integrated24
                                ? $"pair={hit.BodyA}/{hit.BodyB};substep={substep};fraction={hit.FractionRaw};duration={duration};normal={hit.Normal};point={hit.Point};vn={RigidContactSolver.NormalVelocity(a,b,c).Raw};vA={a.State.Velocity};vB={b.State.Velocity};omegaA={RigidContactSolver.AngularVelocity(a)};omegaB={RigidContactSolver.AngularVelocity(b)}" : null);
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
                    foreach(var hit in _stabilizationV19Enabled ? RigidShapeSweep.BetweenStabilizedCandidates(a,b,duration,recoverContacts) : _controllerContactRecovery ? RigidShapeSweep.BetweenControllerCandidates(a,b,duration)
                        : ContactManifoldCcdProfile ? RigidShapeSweep.BetweenManifoldCandidates(a,b,duration) : RigidShapeSweep.BetweenJointCandidates(a,b,duration))Select(hit);
                }
                if(a.IsStatic||!enabled.Contains(aid)||Sleeping(activity,_indices,aid))continue;
                foreach(var plane in _planes)if(PhysicalPairAllowed(aid,plane.Id))foreach(var hit in _stabilizationV19Enabled ? RigidShapeSweep.AgainstPlaneStabilizedCandidates(a,plane,duration,recoverContacts) : _controllerContactRecovery ? RigidShapeSweep.AgainstPlaneControllerCandidates(a,plane,duration)
                    : ContactManifoldCcdProfile ? RigidShapeSweep.AgainstPlaneManifoldCandidates(a,plane,duration) : RigidShapeSweep.AgainstPlaneJointCandidates(a,plane,duration))Select(hit);
                foreach(var mesh in _meshes)if(PhysicalPairAllowed(aid,mesh.Id))foreach(var hit in RigidShapeSweep.AgainstMeshCandidates(a,mesh,duration))Select(hit);
            }
            if(hits.Count==0){PoseDrift(bodies,duration,activity);break;}
            if(batches++==8)throw new RigidBodyException("DYNAMICS_CCD_IMPACT_LIMIT");
            var ordered=hits.OrderBy(h=>h.FractionRaw).ThenBy(h=>h.BodyA).ThenBy(h=>h.BodyB).ThenBy(h=>h.ChildA).ThenBy(h=>h.ChildB).ThenBy(h=>h.FeatureId).ToArray();
            long fraction=ordered[0].FractionRaw;
            var simultaneous=ordered.Where(h=>h.FractionRaw==fraction).ToArray();
            long advance=(Fix64.FromRaw(duration)*Fix64.FromRaw(fraction)).Raw;
            PoseDrift(bodies,advance,activity);duration-=advance;
            var affected=JointClosure(bodies,simultaneous.SelectMany(h=>new[]{h.BodyA,h.BodyB}));
            if(!recoverContacts)
            {
                enabled.UnionWith(affected);
                if(KinematicProfile)_kinematicCcdResponders!.UnionWith(affected);
                WakeStabilizedSupportComponents(bodies,activity,affected,simultaneous,_stabilizationV19Enabled);
            }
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
                        var face = recoverContacts
                            ? RigidShapeCollision.ControllerCcdContacts(Read(bodies,hit.BodyA),
                                _indices.ContainsKey(hit.BodyB)?Read(bodies,hit.BodyB):null,
                                _planes.Any(p=>p.Id==hit.BodyB)?_planes.First(p=>p.Id==hit.BodyB):null,hit)
                            : ContactManifoldCcdProfile ? RigidShapeCollision.CertifiedCcdFaceContacts(Read(bodies, hit.BodyA),
                                _indices.ContainsKey(hit.BodyB) ? Read(bodies,hit.BodyB) : null,
                                _planes.Any(p=>p.Id==hit.BodyB) ? _planes.First(p=>p.Id==hit.BodyB) : null, hit) : [];
                        if(recoverContacts)face=face.Select(c=>c with {PenetrationRaw=0}).ToArray();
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
            var impactRows=recoverContacts
                ? contacts.Select(c=>(c.BodyA,c.BodyB,c.ChildA,c.ChildB,c.Point,c.Normal)).ToHashSet() : null;
            if(recoverContacts)
            {
                // A new impact can close an already resting neighbour. Solve
                // the current finite band contacts together instead of
                // alternating zero-time pair impacts. Static/kinematic endpoints
                // supply constraints but never bridge unrelated dynamic groups.
                contacts=_jointControllerContactRecovery
                    ?RecoverJointControllerCcdContacts(bodies,contacts,affected)
                    :RecoverControllerCcdContacts(bodies,contacts,affected);
                enabled.UnionWith(affected);
                if(KinematicProfile)_kinematicCcdResponders!.UnionWith(affected);
                WakeStabilizedSupportComponents(bodies,activity,affected,simultaneous,_stabilizationV19Enabled,contacts);
            }
            var normal=new long[contacts.Length];var tangent=new PhysicsVector3[contacts.Length];
            // Added resting rows oppose renewed closure without rebouncing.
            // Restitution belongs to the newly selected impact manifold only.
            var target=contacts.Select(c=>impactRows is not null
                &&!impactRows.Contains((c.BodyA,c.BodyB,c.ChildA,c.ChildB,c.Point,c.Normal))?0
                :Math.Max(0,(-Fix64.FromRaw(ContactMaterial(c).RestitutionRaw)*RigidContactSolver.NormalVelocity(Read(bodies,c.BodyA),Read(bodies,c.BodyB),c)).Raw)).ToArray();
            var joints=Enumerable.Range(0,_joints.Length).Where(i=>affected.Contains(_joints[i].BodyA)||affected.Contains(_joints[i].BodyB)).ToArray();
            var local=bodies.Where(b=>b.IsStatic||affected.Contains(b.State.Definition.Id)).ToArray();
            bool independentDynamicImpact = _stabilizationV19Enabled
                && (_controllerExecutionPolicy == ControllerExecutionPolicy.Dynamic16 || stabilizedPublicPrimitiveRecovery)
                && _joints.Length == 0 && _meshes.Length == 0 && NoContactRestitution && AnyContactFriction
                && !contacts.Any(c => ActiveKinematic(c.BodyA) || ActiveKinematic(c.BodyB));
            if(_jointControllerContactRecovery)
            {
                var localIds=local.Select(b=>b.State.Definition.Id).ToHashSet();
                foreach(int index in joints)
                {
                    var joint=_joints[index];
                    foreach(uint endpoint in new[]{joint.BodyA,joint.BodyB})
                        if(!Read(bodies,endpoint).IsStatic&&!localIds.Contains(endpoint))
                            throw new RigidBodyException("JNTCTL_CLOSURE_ENDPOINT",$"joint={joint.Id},body={endpoint}");
                }
            }
            if(!RigidShapeJointProjection.TryCreate(local,joints.Select(j=>_joints[j]).ToArray(),out var metric,velocityMetric:true))
                throw new RigidBodyException("JOINT_CCD_METRIC");
            var allContacts=contacts;var allTargets=target;
            // A compound's independent geometric basis may lie entirely on
            // one child. Its unilateral impulse cone need not cover another
            // child's omitted inequalities. The v30 profile keeps every row
            // available to the existing active-set solver; its initial basis,
            // row cap, iteration budget and complete residual checks stay fixed.
            bool allNormalConstraints=independentDynamicImpact||CompoundHullProfileEnabled;
            long[]? controllerBaseTargets=_controllerContactRecovery?(long[])target.Clone():null;
            int[]? controllerRows=null;
            if((MeshCcdProfile || ContactManifoldCcdProfile) && !allNormalConstraints)
            {
                var basis=metric!.IndependentNormalIndices(local,contacts);
                if(_controllerContactRecovery)controllerRows=basis;
                contacts=basis.Select(i=>allContacts[i]).ToArray();target=basis.Select(i=>allTargets[i]).ToArray();
                normal=new long[contacts.Length];tangent=new PhysicsVector3[contacts.Length];
            }
            // Retained contact order and pose stay fixed inside these twelve
            // velocity passes. Every new TOI owns a new memo; keys exclude V/L.
            RigidShapeJointProjection.Projection.NormalMetricMemo? normalMetricMemo =
                _jointControllerContactRecovery && joints.Length != 0 && contacts.Length != 0
                    ? new() : null;
            for(int iteration=0;iteration<VelocityIterations;iteration++)
            {
                if ((_jointControllerContactRecovery && joints.Length != 0 || independentDynamicImpact) && iteration != 0)
                {
                    metric!.ResetJointControllerTangents(local, states, contacts, normal, tangent);
                    foreach (var body in local) Store(bodies, body);
                }
                foreach(int j in joints)
                {var d=_joints[j];var a=Read(bodies,d.BodyA);var b=Read(bodies,d.BodyB);RigidJointSolver.SolveVelocityCcd(d,ref a,ref b,ref states[j],duration);Store(bodies,a);Store(bodies,b);}
                for(int i=0;i<local.Length;i++)local[i]=Read(bodies,local[i].State.Definition.Id);
                metric!.CorrectVelocity(local,states);
                if(_controllerContactRecovery)
                {
                    // Restitution and predictive numerical stabilization are
                    // separate policies. Recompute from the current solve state;
                    // the ensuing sweep must still certify the complete path.
                    for(int row=0;row<allContacts.Length;row++)
                    {
                        var c=allContacts[row];
                        var a=local[Array.FindIndex(local,x=>x.State.Definition.Id==c.BodyA)];
                        var b=_indices.ContainsKey(c.BodyB)?local[Array.FindIndex(local,x=>x.State.Definition.Id==c.BodyB)]:Read(bodies,c.BodyB);
                        allTargets[row]=Math.Max(controllerBaseTargets![row],ControllerPredictiveNormalTarget(a,b,c,duration));
                    }
                    for(int row=0;row<target.Length;row++)target[row]=allTargets[controllerRows is null?row:controllerRows[row]];
                }
                if (normalMetricMemo is not null)
                    metric.SolveContactNormals(local,states,contacts,target,normal,normalMetricMemo,allNormalConstraints:allNormalConstraints);
                else
                    metric.SolveContactNormals(local,states,contacts,target,normal,allNormalConstraints:allNormalConstraints);
                if (independentDynamicImpact)
                    metric.SolveJointControllerFriction(local, states, contacts, target, normal, tangent,
                        allContacts, allTargets, _settings.FrictionRaw, allowQuantizedRest: true, materials: ContactMaterials(contacts));
                else if (_jointControllerContactRecovery && joints.Length != 0)
                    metric.SolveJointControllerFriction(local, states, contacts, target, normal, tangent,
                        allContacts, allTargets, _settings.FrictionRaw, materials: ContactMaterials(contacts));
                else
                for(int i=0;i<contacts.Length;i++)
                {
                    var c=contacts[i];var a=local[Array.FindIndex(local,x=>x.State.Definition.Id==c.BodyA)];var b=_indices.ContainsKey(c.BodyB)?local[Array.FindIndex(local,x=>x.State.Definition.Id==c.BodyB)]:Read(bodies,c.BodyB);
                    long next=normal[i];
                    if(ContactMaterial(c).StaticFrictionRaw!=0)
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
                        var material = ContactMaterial(c);
                        var proposal = tangent[i]+x*Fix64.FromRaw(dx)+y*Fix64.FromRaw(dy);
                        var t = AuthoredContactMaterial(c)
                            ? RigidFrictionSolver.ClampMaterial(proposal,c.Normal,next,material.StaticFrictionRaw,material.DynamicFrictionRaw)
                            : RigidFrictionSolver.Clamp(proposal,c.Normal,next,_settings.FrictionRaw);
                        DynamicsMath.Bound(t,512*S);
                        metric.ContactVelocityImpulse(local,states,c,t-tangent[i]);tangent[i]=t;
                    }
                }
                foreach(var body in local)Store(bodies,body);
            }
            for (int i = 0; i < bodies.Length; i++)
                bodies[i] = RigidAngularLimit.Finish(bodies[i], _angularClamps);
            foreach(var body in bodies)
            {try{RigidContactSolver.Validate(body);}catch(RigidBodyException e){var detail=string.Join(';',simultaneous.Select(h=>$"{h.BodyA}/{h.BodyB}:{h.Point}:{h.Normal}"));throw e.WithContext($"tick={Tick}; substep={substep}; body={body.State.Definition.Id}; omegaRaw={RigidContactSolver.AngularVelocity(body).LengthRaw()}; manifold={ContactManifoldCcdProfile}; contacts={allContacts.Length}; basis={contacts.Length}; hits={detail}");}}
            foreach(int j in joints)
            {
                var d=_joints[j];var a=Read(bodies,d.BodyA);var b=Read(bodies,d.BodyB);
                RigidJointSolver.ValidateVelocityCcd(d,a,b,states[j],duration);
                long error=RigidJointSolver.HardVelocityResidual(d,a,b);
                if((Fix64.FromRaw(error)*Fix64.FromRaw(duration)).Raw>RigidContactWorld.SlopRaw)
                    throw new RigidBodyException("JOINT_CCD_VELOCITY_RESIDUAL",$"tick={Tick},joint={d.Id},velocityRaw={error},remainingRaw={duration}");
            }
            bool progress=false;
            if(_controllerContactRecovery)
            {
                for(int row=0;row<allContacts.Length;row++)
                {
                    var c=allContacts[row];
                    allTargets[row]=Math.Max(controllerBaseTargets![row],ControllerPredictiveNormalTarget(Read(bodies,c.BodyA),Read(bodies,c.BodyB),c,duration));
                }
                for(int row=0;row<target.Length;row++)target[row]=allTargets[controllerRows is null?row:controllerRows[row]];
            }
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
    private RigidContact[] RecoverControllerCcdContacts(ContactBody[] bodies,RigidContact[] impacts,HashSet<uint> affected)
    {
        // Joint-connected recovery is a separate policy, requiring an explicit
        // contract and closure certificate before this scope can support it.
        if(_joints.Length!=0)throw new RigidBodyException("DYNCTL_JOINT_UNSUPPORTED");
        // DYNCTL16 validates primitive-only body geometry before enabling this
        // ephemeral recovery scope, so every owned primitive has child key 0.
        // Each pair is inspected at this unchanged certified TOI pose once;
        // only dynamic endpoints extend the transitive response closure.
        var collected=new List<RigidContact>(impacts);
        var visited=new HashSet<(uint,uint)>();
        bool changed;
        do
        {
            changed=false;
            for(int i=0;i<bodies.Length;i++)
            {
                var a=bodies[i];uint aid=a.State.Definition.Id;
                for(int j=i+1;j<bodies.Length;j++)
                {
                    var b=bodies[j];uint bid=b.State.Definition.Id;
                    if(a.IsStatic&&b.IsStatic||!affected.Contains(aid)&&!affected.Contains(bid)
                        ||!PhysicalPairAllowed(aid,bid)||!visited.Add((aid,bid)))continue;
                    var hit=new ShapeSweepHit(aid,bid,0,0,0,0,0,default,default,false,true);
                    var current=RigidShapeCollision.ControllerCcdContacts(a,b,null,hit);
                    if(current.Length==0)continue;
                    collected.AddRange(current.Select(c=>c with {PenetrationRaw=0}));
                    if(!a.IsStatic)changed|=affected.Add(aid);
                    if(!b.IsStatic)changed|=affected.Add(bid);
                }
                if(a.IsStatic||!affected.Contains(aid))continue;
                foreach(var plane in _planes)
                {
                    if(!PhysicalPairAllowed(aid,plane.Id)||!visited.Add((aid,plane.Id)))continue;
                    var hit=new ShapeSweepHit(aid,plane.Id,0,0,0,0,0,default,default,false,true);
                    collected.AddRange(RigidShapeCollision.ControllerCcdContacts(a,null,plane,hit)
                        .Select(c=>c with {PenetrationRaw=0}));
                }
            }
        }while(changed);
        // Mesh contacts keep the existing finite mesh impact path above. This
        // recovery adds primitive pairs/planes only, never broad discrete Skin
        // contacts, remembered pairs, or unverified remote mesh constraints.
        var contacts=collected.OrderBy(c=>c.BodyA).ThenBy(c=>c.BodyB).ThenBy(c=>c.ChildA).ThenBy(c=>c.ChildB).ThenBy(c=>c.FeatureId)
            .GroupBy(c=>(c.BodyA,c.BodyB,c.ChildA,c.ChildB,c.Point,c.Normal)).Select(g=>g.First()).ToArray();
        if(contacts.Length>32)throw RigidContactDiagnostics.Count(contacts, contacts.Length);
        return contacts;
    }
    private RigidContact[] RecoverJointControllerCcdContacts(ContactBody[] bodies,RigidContact[] impacts,HashSet<uint> affected)
    {
        if(!_jointControllerContactRecovery)
            throw new RigidBodyException("JNTCTL_EXECUTION_POLICY");
        // The new v18 profile guarantees owned primitive geometry. Keep every
        // inspection at this same certified TOI pose; only dynamic endpoints
        // extend the closure. Static/kinematic constraints are never bridges.
        var collected=new List<RigidContact>(impacts);
        var visited=new HashSet<(uint,uint)>();
        bool changed;
        do
        {
            int priorCount=affected.Count;
            affected.UnionWith(JointClosure(bodies,affected));
            changed=affected.Count!=priorCount;
            for(int i=0;i<bodies.Length;i++)
            {
                var a=bodies[i];uint aid=a.State.Definition.Id;
                for(int j=i+1;j<bodies.Length;j++)
                {
                    var b=bodies[j];uint bid=b.State.Definition.Id;
                    if(a.IsStatic&&b.IsStatic||!affected.Contains(aid)&&!affected.Contains(bid)
                        ||!PhysicalPairAllowed(aid,bid)||!visited.Add((aid,bid)))continue;
                    var hit=new ShapeSweepHit(aid,bid,0,0,0,0,0,default,default,false,true);
                    var current=RigidShapeCollision.ControllerCcdContacts(a,b,null,hit);
                    if(current.Length==0)continue;
                    collected.AddRange(current.Select(c=>c with {PenetrationRaw=0}));
                    if(!a.IsStatic)changed|=affected.Add(aid);
                    if(!b.IsStatic)changed|=affected.Add(bid);
                }
                if(a.IsStatic||!affected.Contains(aid))continue;
                foreach(var plane in _planes)
                {
                    if(!PhysicalPairAllowed(aid,plane.Id)||!visited.Add((aid,plane.Id)))continue;
                    var hit=new ShapeSweepHit(aid,plane.Id,0,0,0,0,0,default,default,false,true);
                    collected.AddRange(RigidShapeCollision.ControllerCcdContacts(a,null,plane,hit)
                        .Select(c=>c with {PenetrationRaw=0}));
                }
            }
        }while(changed);
        // A rest neighbour can reveal another Joint group. The next fixed-point
        // pass closes that group before responders, wake, local and metric are
        // finalized. Meshes retain only their existing finite impact manifold.
        var contacts=collected.OrderBy(c=>c.BodyA).ThenBy(c=>c.BodyB).ThenBy(c=>c.ChildA).ThenBy(c=>c.ChildB).ThenBy(c=>c.FeatureId)
            .GroupBy(c=>(c.BodyA,c.BodyB,c.ChildA,c.ChildB,c.Point,c.Normal)).Select(g=>g.First()).ToArray();
        if(contacts.Length>32)throw RigidContactDiagnostics.Count(contacts, contacts.Length);
        return contacts;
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
