using Engine.Physics;

internal static partial class Program
{
    private static void KinematicContinuationCases()
    {
        var sphere=RigidGeometry.Sphere(S/8);
        // Both spheres touch the same prescribed floor but remain independent dynamic islands.
        var slow=new RigidDynamicsWorld([ShapeBody(1,sphere,new(-S,S/4,0)),ShapeBody(2,sphere,new(S,S/4,0)),
            ShapeBody(100,RigidGeometry.Box(new(2*S,S/8,S)),isStatic:true)],sleep:new(QuietTicks:1),kinematicBodies:[100]);
        slow.Step();Check("kinematic-slow-two-sleeping-islands",slow.Islands.Length==2&&slow.SleepStates.Count(s=>s.IsSleeping)==2);
        var target=KinematicCommand(slow,100,new(0,S/16384,0));slow.SetKinematicTargets([target]);var lifted=slow.Step();
        Check("kinematic-subthreshold-motion-prevents-sleep",slow.Islands.Length==2&&slow.SleepStates.Where(s=>s.BodyId!=100).All(s=>!s.IsSleeping&&s.QuietTicks==0)
            &&slow.Bodies.Single(b=>b.State.Definition.Id==100).State.Position==target.Position);
        KinematicBudgets("kinematic-low-speed-lift",slow);KinematicRecord("low-speed-lift",slow,lifted);

        // The initial impact is independent of the finite floor. The outgoing
        // pure-winding curve exits its back during the first Substep.
        var exit=new RigidDynamicsWorld([ShapeBody(1,sphere,new(0,-21*S/128,0),velocity:new(0,-16*S,0)),
            ShapeBody(100,sphere,new(0,-55*S/128,0),isStatic:true)],settings:new(default,S,0,true),meshes:[new(300,MeshFloor(),default)],kinematicBodies:[100]);
        var exitTarget=KinematicCommand(exit,100,new(0,S/8,0));exit.SetKinematicTargets([exitTarget]);var emerged=exit.Step();
        Check("kinematic-impacted-curve-certified-mesh-exit",emerged.ContinuousImpactCount>0&&exit.Bodies.Single(b=>b.State.Definition.Id==1).State.Velocity==new PhysicsVector3(0,32*S,0)
            &&exit.Bodies.Single(b=>b.State.Definition.Id==1).State.Position.YRaw>S/8&&exit.Bodies.Single(b=>b.State.Definition.Id==100).State.Position==exitTarget.Position);
        KinematicBudgets("kinematic-back-mesh-exit",exit);KinematicRecord("back-mesh-exit",exit,emerged);

        // At the commanded endpoint the permitted center interval is empty:
        // floor side >=3/8 while wall side <=19/64. Both explicit and implicit
        // CCD must reject this compression, preserving the pending command.
        string? prior=null;
        foreach(bool explicitCcd in new[]{false,true})
        {
            var jam=new RigidDynamicsWorld([ShapeBody(1,sphere,new(17*S/64,S,0),velocity:new(-16*S,0,0)),
                ShapeBody(100,sphere,new(0,S,0),isStatic:true)],planes:[new(300,-PhysicsVector3.UnitX,-27*S/64)],
                settings:new(default,S/2,0,true),continuousBodies:explicitCcd?[1]:null,kinematicBodies:[100]);
            jam.SetKinematicTargets([KinematicCommand(jam,100,new(S/8,0,0))]);var before=jam.Save();string code="none";
            try{jam.Step();}catch(RigidBodyException e){code=e.Code;}
            Check("kinematic-compression-ccd-refusal-"+explicitCcd,code is "DYNAMICS_CCD_IMPACT_LIMIT" or "DYNAMICS_CCD_NO_PROGRESS");
            Check("kinematic-compression-keeps-all-state-"+explicitCcd,before.AsSpan().SequenceEqual(jam.Save()));
            if(prior is not null)Check("kinematic-implicit-explicit-responder-continuation",prior==code);prior=code;
            Payload.Add("kinematic-compression\t"+explicitCcd+"\t"+code);
        }
    }
}
