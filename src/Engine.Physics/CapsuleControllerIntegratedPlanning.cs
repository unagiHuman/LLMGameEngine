using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

// Geometry-only reuse of the v9 planner. It neither owns a second authority nor
// invokes Step/Save on the supplied world. Integrated24 separately certifies the
// single actual straight actor trajectory and executes its sole Rigid Step.
public sealed partial class CapsuleControllerWorld
{
    internal readonly record struct IntegratedPlan(ContactBody Target, CapsuleControllerState State, RigidQueryHit[] Hits);
    private CapsuleControllerWorld(RigidDynamicsWorld world, CapsuleControllerSettings settings,
        CapsuleControllerState state, bool planningOnly)
    {
        ValidateSettings(settings); Settings=settings; _world=world; _state=state;
    }
    internal static void ValidateIntegratedSettings(CapsuleControllerSettings settings)=>ValidateSettings(settings);
    internal static IntegratedPlan PlanIntegrated(RigidDynamicsWorld world, RigidDynamicsWorld query,
        CapsuleControllerSettings settings, CapsuleControllerState state, CapsuleControllerInput input, PhysicsVector3 carry)
    {
        var planner=new CapsuleControllerWorld(world,settings,state,true);
        ValidateInput(input); var actor=planner.Controller(world); var hits=new List<RigidQueryHit>();
        var carried=At(actor,actor.State.Position+carry); planner.ValidateClearance(query,carried);
        var next=planner.MoveFrozen(query,carried,input,hits);
        var displacement=next.Body.State.Position-actor.State.Position;
        var result=new CapsuleControllerState(next.Ground is not null,next.Ground?.TargetId??0,next.Ground?.Normal??default,
            next.VerticalSpeed,next.Stepped,carry,displacement) { StepProgress=next.Progress };
        return new(next.Body,result,hits.ToArray());
    }
    internal static RigidQueryHit? ProbeIntegrated(RigidDynamicsWorld world,RigidDynamicsWorld query,
        CapsuleControllerSettings settings)
    {
        var planner=new CapsuleControllerWorld(world,settings,default,true);
        var actor=planner.Controller(world); planner.ValidateClearance(query,actor);
        return planner.ProbeGround(query,actor);
    }
    internal static void ValidateIntegratedState(RigidDynamicsWorld world,RigidDynamicsWorld query,
        CapsuleControllerSettings settings,CapsuleControllerState state)
    {
        var planner=new CapsuleControllerWorld(world,settings,state,true);
        if(world.Tick==0 && (state.VerticalSpeedRaw!=0 || state.Stepped || state.Carry!=default
            || state.Displacement!=default || state.StepProgress is not null))throw new RigidBodyException("INTEGRATED_STATE_TICK");
        if(state.VerticalSpeedRaw < -settings.MaximumFallSpeedRaw || state.VerticalSpeedRaw > settings.JumpSpeedRaw
            || Int128.Abs((Int128)state.Carry.XRaw)>S/8 || Int128.Abs((Int128)state.Carry.YRaw)>S/8 || Int128.Abs((Int128)state.Carry.ZRaw)>S/8
            || Int128.Abs((Int128)state.Displacement.XRaw)>S/8 || Int128.Abs((Int128)state.Displacement.YRaw)>S/8 || Int128.Abs((Int128)state.Displacement.ZRaw)>S/8)
            throw new RigidBodyException("INTEGRATED_STATE");
        var actor=planner.Controller(world); planner.ValidateClearance(query,actor);
        if(actor.State.Velocity!=new PhysicsVector3(checked(state.Displacement.XRaw*64),checked(state.Displacement.YRaw*64),checked(state.Displacement.ZRaw*64)))
            throw new RigidBodyException("INTEGRATED_STATE_VELOCITY");
        var ground=state.Grounded || world.Tick==0 ? planner.ProbeGround(query,actor) : null;
        if(world.Tick==0 && (state.Grounded!=(ground is not null) || state.GroundId!=(ground?.TargetId??0) || state.GroundNormal!=(ground?.Normal??default)))
            throw new RigidBodyException("INTEGRATED_STATE_GROUND");
        if(state.Grounded)
        {
            if(state.GroundId==0 || state.VerticalSpeedRaw!=0 || ground is not {} hit || hit.TargetId!=state.GroundId || hit.Normal!=state.GroundNormal)
                throw new RigidBodyException("INTEGRATED_STATE_GROUND");
        }
        else if(state.GroundId!=0 || state.GroundNormal!=default || state.Stepped && state.StepProgress is null)
            throw new RigidBodyException("INTEGRATED_STATE_GROUND");
        if(state.StepProgress is {} progress)planner.ValidateStepProgress(query,actor,progress);
    }
}
