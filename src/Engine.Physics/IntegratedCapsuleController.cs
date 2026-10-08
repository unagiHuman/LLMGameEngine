using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>Prescribed pure-yaw angular velocity for one kinematic Box during a Tick.</summary>
public readonly record struct KinematicYawRate(uint BodyId,long YawRateRaw);
public readonly record struct IntegratedCapsuleControllerResult(RigidDynamicsWorld World,
    CapsuleControllerState State,DynamicsStepResult Dynamics,RigidQueryHit[] Hits);

/// <summary>
/// Stateless Integrated24 execution over one complete Rigid authority. Geometry
/// planning ignores dynamic bodies; one certified straight kinematic actor path
/// pushes them through the existing Joint18 contact/CCD phase. Yaw is a rate law,
/// integrated by the same normalized Euler drift segments as the Rigid solver.
/// </summary>
public static class IntegratedCapsuleController
{
    public const string ContractId="physics-integrated-controller24-v9-plan-recast-straight-jump-finite-static-support-tangentcarry-rateyaw4-onejoint18step-fullstate-v1|"
        +RigidDynamicsWorld.IntegratedControllerCcdContractId;
    public const long MaximumYawRateRaw=4*Fix64.Scale;
    private const long S=Fix64.Scale;
    public static void ValidateProfile(RigidDynamicsWorld world,CapsuleControllerSettings settings)
        =>ValidateProfile(world,settings,false);
    // Convex terrain belongs to the separately fingerprinted Coupled30 policy;
    // the public Integrated24 primitive contract remains unchanged.
    internal static void ValidateProfile(RigidDynamicsWorld world,CapsuleControllerSettings settings,bool convexTerrain)
    {
        if (world.ScaleProfileEnabled) throw new RigidBodyException("CONTROLLER_WORLD_SCALE_UNSUPPORTED");
        ArgumentNullException.ThrowIfNull(world); CapsuleControllerWorld.ValidateIntegratedSettings(settings);
        if(!world.ContactManifoldCcdProfile)throw new RigidBodyException("INTEGRATED_MANIFOLD_CCD_REQUIRED");
        var bodies=world.Bodies;
        if(bodies.Any(b=>b.Geometry is null || !(convexTerrain?CoupledCapsuleControllers.SupportsTerrainGeometry(b.Geometry):b.Geometry.ShapeKind is RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule)))
            throw new RigidBodyException("INTEGRATED_PRIMITIVE_PROFILE");
        var actor=bodies.SingleOrDefault(b=>b.State.Definition.Id==settings.BodyId);
        if(!actor.IsStatic || !actor.IsKinematic || actor.Geometry?.ShapeKind!=RigidGeometryKind.Capsule
            || actor.State.Orientation!=PhysicsQuaternion.Identity || actor.State.AngularMomentum!=default)
            throw new RigidBodyException("INTEGRATED_BODY");
        if(world.CollisionConfiguration?.For(settings.BodyId).IsTrigger==true)throw new RigidBodyException("INTEGRATED_ACTOR_TRIGGER");
        if(world.PendingKinematicTargets.Any(t=>t.BodyId==settings.BodyId))throw new RigidBodyException("INTEGRATED_ACTOR_TARGET");
        var dynamicIds=bodies.Where(b=>!b.IsStatic).Select(b=>b.State.Definition.Id).Order().ToArray();
        if(!world.ContinuousBodies.AsSpan().SequenceEqual(dynamicIds))throw new RigidBodyException("INTEGRATED_DYNAMIC_CCD_REQUIRED");
        int rows=0; var byId=bodies.ToDictionary(b=>b.State.Definition.Id);
        foreach(var joint in world.Joints)
        {
            if(joint.BodyA==settings.BodyId || joint.BodyB==settings.BodyId)throw new RigidBodyException("INTEGRATED_ACTOR_ENDPOINT");
            if(!byId.TryGetValue(joint.BodyA,out var a) || !byId.TryGetValue(joint.BodyB,out var b))throw new RigidBodyException("INTEGRATED_JOINT_BODY_ENDPOINT");
            if(a.IsKinematic || b.IsKinematic)throw new RigidBodyException("INTEGRATED_JOINT_KINEMATIC_ENDPOINT");
            if(world.CollisionConfiguration?.For(joint.BodyA).IsTrigger==true || world.CollisionConfiguration?.For(joint.BodyB).IsTrigger==true)
                throw new RigidBodyException("INTEGRATED_JOINT_TRIGGER_ENDPOINT");
            RigidJointSolver.Validate(joint,a,b); rows=checked(rows+RigidJointSolver.MaximumConstraintRows(joint));
            if(rows>RigidShapeJointProjection.MaximumJointRows)throw new RigidBodyException("INTEGRATED_JOINT_ROW_BUDGET");
        }
        if(world.Contacts.Any(c=>c.PenetrationRaw>RigidContactWorld.MaximumResidualRaw))throw new RigidBodyException("INTEGRATED_CONTACT_RESIDUAL");
    }
    public static CapsuleControllerState Initialize(RigidDynamicsWorld world,CapsuleControllerSettings settings)
    {
        ValidateProfile(world,settings);
        if(Actor(world,settings).State.Velocity!=default)throw new RigidBodyException("INTEGRATED_INITIAL_VELOCITY");
        var ground=CapsuleControllerWorld.ProbeIntegrated(world,StaticQuery(world),settings);
        var state=new CapsuleControllerState(ground is not null,ground?.TargetId??0,ground?.Normal??default,0,false,default,default);
        ValidateState(world,settings,state); return state;
    }
    public static void ValidateState(RigidDynamicsWorld world,CapsuleControllerSettings settings,CapsuleControllerState state)
    {
        ValidateProfile(world,settings);
        CapsuleControllerWorld.ValidateIntegratedState(world,StaticQuery(world),settings,state);
    }
    public static CapsuleControllerState Reprobe(RigidDynamicsWorld world,CapsuleControllerSettings settings,CapsuleControllerState state)
    {
        ValidateProfile(world,settings); var ground=CapsuleControllerWorld.ProbeIntegrated(world,StaticQuery(world),settings);
        var next=state with { Grounded=ground is not null,GroundId=ground?.TargetId??0,GroundNormal=ground?.Normal??default,
            VerticalSpeedRaw=ground is not null?0:state.VerticalSpeedRaw,Stepped=false,StepProgress=null };
        ValidateState(world,settings,next); return next;
    }
    public static KinematicYawRate[] ValidateYawRates(RigidDynamicsWorld world,CapsuleControllerSettings settings,IEnumerable<KinematicYawRate>? yawRates)
    {
        ArgumentNullException.ThrowIfNull(world); CapsuleControllerWorld.ValidateIntegratedSettings(settings);
        var rates=(yawRates??[]).Take(65).OrderBy(r=>r.BodyId).ToArray();
        if(rates.Length>64)throw new RigidBodyException("INTEGRATED_YAW_COUNT");
        var bodies=world.Bodies.ToDictionary(b=>b.State.Definition.Id); uint prior=0;
        foreach(var rate in rates)
        {
            if(rate.BodyId<=prior || rate.BodyId==settings.BodyId || !bodies.TryGetValue(rate.BodyId,out var body)
                || !body.IsKinematic || body.Geometry?.ShapeKind!=RigidGeometryKind.Box || body.State.Orientation.XRaw!=0
                || body.State.Orientation.ZRaw!=0 || Int128.Abs((Int128)rate.YawRateRaw)>MaximumYawRateRaw)
                throw new RigidBodyException("INTEGRATED_YAW_RATE");
            if(world.CollisionConfiguration?.For(rate.BodyId).IsTrigger==true)throw new RigidBodyException("INTEGRATED_YAW_TRIGGER");
            prior=rate.BodyId;
        }
        return rates;
    }
    public static IntegratedCapsuleControllerResult Step(RigidDynamicsWorld world,CapsuleControllerSettings settings,
        CapsuleControllerState state,CapsuleControllerInput input,IEnumerable<KinematicYawRate>? yawRates=null)
    {
        ValidateState(world,settings,state); CapsuleControllerWorld.ValidateInput(input);
        if(world.Tick==long.MaxValue)throw new RigidBodyException("DYNAMICS_TICK");
        var rates=ValidateYawRates(world,settings,yawRates); var candidate=RigidDynamicsWorld.Load(world.Save());
        var initial=Actor(candidate,settings); var targets=candidate.PendingKinematicTargets.ToDictionary(t=>t.BodyId);
        var endBodies=candidate.Bodies.Select(b=>targets.TryGetValue(b.State.Definition.Id,out var target)
            ? b with { State=b.State with { Position=target.Position } } : b).ToArray();
        PhysicsVector3 carry=default;
        if(state.Grounded)
        {
            var support=candidate.Bodies.FirstOrDefault(b=>b.State.Definition.Id==state.GroundId);
            if(support.IsKinematic)
            {
                if(targets.TryGetValue(state.GroundId,out var target))carry=target.Position-support.State.Position;
                long yaw=rates.FirstOrDefault(r=>r.BodyId==state.GroundId).YawRateRaw;
                if(yaw!=0)carry+=PhysicsVector3.Cross(new(0,yaw,0),initial.State.Position-support.State.Position)*Fix64.FromRaw(S/64);
            }
        }
        BoundDelta(carry,"INTEGRATED_CARRY_DISTANCE");
        var plan=CapsuleControllerWorld.PlanIntegrated(candidate,StaticQuery(candidate,endBodies),settings,state,input,carry);
        var displacement=plan.Target.State.Position-initial.State.Position; BoundDelta(displacement,"INTEGRATED_TARGET_DISTANCE");
        var evidence=new List<RigidQueryHit>(plan.Hits);
        CertifyStraightPath(candidate,settings,initial,displacement,targets,rates,evidence);
        candidate.SetKinematicTargets(candidate.PendingKinematicTargets.Append(new KinematicTarget(settings.BodyId,plan.Target.State.Position,initial.State.Orientation)));
        var dynamics=candidate.StepWithIntegratedControllerContacts(rates);
        if(Actor(candidate,settings).State.Position!=plan.Target.State.Position)throw new RigidBodyException("INTEGRATED_ACTOR_DRIFT");
        var next=plan.State;
        var actualGround=CapsuleControllerWorld.ProbeIntegrated(candidate,StaticQuery(candidate),settings);
        if(next.Grounded && (actualGround is null || actualGround.Value.TargetId!=next.GroundId))
        {
            string actualDetail=actualGround is {} actual ? actual.TargetId.ToString()+"/"+actual.Normal : "none";
            throw new RigidBodyException("INTEGRATED_FINAL_SUPPORT",$"planned={next.GroundId}/{next.GroundNormal};actual={actualDetail};actor={Actor(candidate,settings).State.Position}");
        }
        if(next.Grounded && actualGround is {} acceptedGround)next=next with { GroundNormal=acceptedGround.Normal };
        ValidateState(candidate,settings,next); _=candidate.Save();
        return new(candidate,next,dynamics,evidence.ToArray());
    }
    private static void BoundDelta(PhysicsVector3 delta,string code)
    {
        if(Int128.Abs((Int128)delta.XRaw)>S/8 || Int128.Abs((Int128)delta.YRaw)>S/8 || Int128.Abs((Int128)delta.ZRaw)>S/8)
            throw new RigidBodyException(code);
    }
    private static ContactBody Actor(RigidDynamicsWorld world,CapsuleControllerSettings settings)=>world.Bodies.Single(b=>b.State.Definition.Id==settings.BodyId);
    private static RigidQueryFilter ActorFilter(RigidDynamicsWorld world,uint actor)
    {
        var f=world.CollisionConfiguration?.For(actor)??new ColliderCollisionFilter(actor,1,uint.MaxValue);
        return new(f.Layer,f.Mask,actor,false);
    }
    private static RigidDynamicsWorld StaticQuery(RigidDynamicsWorld world,ContactBody[]? poses=null,uint only=0)
    {
        var source=world.Bodies; var dynamicIds=source.Where(b=>!b.IsStatic).Select(b=>b.State.Definition.Id).ToHashSet();
        var ids=source.Select(b=>b.State.Definition.Id).Concat(world.Planes.Select(p=>p.Id)).Concat(world.Meshes.Select(m=>m.Id));
        var collision=world.CollisionConfiguration;
        var filters=ids.Select(id=>
        {
            var f=collision?.For(id)??new ColliderCollisionFilter(id,1,uint.MaxValue);
            return dynamicIds.Contains(id) || only!=0 && only!=id ? f with { Mask=0 } : f;
        });
        var bodies=(poses??source).Select(b=>new ContactBody(b.State with { Velocity=default,AngularMomentum=default },true,b.Geometry));
        return new(bodies,world.Planes,world.Settings,meshes:world.Meshes,collision:new RigidCollisionConfiguration(filters,collision?.DisabledPairs));
    }
    private static void CertifyStraightPath(RigidDynamicsWorld world,CapsuleControllerSettings settings,ContactBody actor,
        PhysicsVector3 displacement,Dictionary<uint,KinematicTarget> targets,KinematicYawRate[] rates,List<RigidQueryHit> evidence)
    {
        var filter=ActorFilter(world,settings.BodyId); var staticQuery=StaticQuery(world);
        var staticIds=world.Bodies.Where(b=>b.IsStatic && b.State.Definition.Id!=settings.BodyId).Select(b=>b.State.Definition.Id)
            .Concat(world.Planes.Select(p=>p.Id)).Concat(world.Meshes.Select(m=>m.Id));
        foreach(uint id in staticIds)
        {
            if(!staticQuery.QueryAllows(id,filter))continue;
            var query=StaticQuery(world,only:id); var relative=displacement;
            if(targets.TryGetValue(id,out var target))relative-=target.Position-world.Bodies.Single(b=>b.State.Definition.Id==id).State.Position;
            if(rates.FirstOrDefault(r=>r.BodyId==id).YawRateRaw!=0)
            {
                var floor=world.Bodies.Single(b=>b.State.Definition.Id==id); var a=actor.Geometry!.Dimensions;
                long relativeX=checked(actor.State.Position.XRaw-floor.State.Position.XRaw);
                long relativeZ=checked(actor.State.Position.ZRaw-floor.State.Position.ZRaw);
                long relativeY=checked(actor.State.Position.YRaw-floor.State.Position.YRaw);
                long radius=RigidShapeGeometry.LengthCeiling(new(floor.Geometry!.Dimensions.XRaw,0,floor.Geometry.Dimensions.ZRaw));
                radius=checked((long)(((Int128)radius*(S+128)+S-1)/S)+settings.SkinRaw+128);
                long actorRadius=checked(a.XRaw+settings.SkinRaw),actorHeight=checked(a.XRaw+a.YRaw+settings.SkinRaw);
                // A completely separated outward cylinder bounds every pure-yaw
                // floor orientation. Unlike an endpoint/chord test this also
                // proves remote floors harmless over the complete common path.
                if(Math.Max(relativeX,checked(relativeX+relative.XRaw))+actorRadius < -radius
                    || Math.Min(relativeX,checked(relativeX+relative.XRaw))-actorRadius > radius
                    || Math.Max(relativeZ,checked(relativeZ+relative.ZRaw))+actorRadius < -radius
                    || Math.Min(relativeZ,checked(relativeZ+relative.ZRaw))-actorRadius > radius
                    || Math.Max(relativeY,checked(relativeY+relative.YRaw))+actorHeight < -floor.Geometry.Dimensions.YRaw-settings.SkinRaw)continue;
                // A pure-yaw Box's complete top plane is constant. Keeping the
                // whole capsule above it proves clearance for every possible
                // normalized Euler split, even while its finite edges rotate.
                long initialBottom=checked(actor.State.Position.YRaw-a.YRaw-a.XRaw-floor.State.Position.YRaw-floor.Geometry!.Dimensions.YRaw);
                if(initialBottom>=settings.SkinRaw && checked(initialBottom+relative.YRaw)>=settings.SkinRaw)continue;
                throw new RigidBodyException("INTEGRATED_YAW_ACTOR_PATH",$"collider={id}");
            }
            var hits=query.ControllerShapeCast(actor,relative,filter);
            if(evidence.Count+hits.Length>CapsuleControllerWorld.MaximumMovementHits)throw new RigidBodyException("CONTROLLER_HIT_COUNT");
            evidence.AddRange(hits);
            if(hits.Length!=0)throw new RigidBodyException("INTEGRATED_STRAIGHT_PATH",$"collider={id};folded locomotion path does not certify the actual straight target");
        }
    }
}
