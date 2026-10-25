using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // Explicit v19 no-Joint velocity solve; the caller preserves every old-mode route.
    private void SolveStabilizedDynamicVelocityPhase(ContactBody[] bodies,JointState[] states,
        RigidContact[] allContacts,long[] targets,long[] allNormal,PhysicsVector3[] allTangent)
    {
        var members=new HashSet<uint>();
        foreach(var c in allContacts)
        {
            if(!Read(bodies,c.BodyA).IsStatic)members.Add(c.BodyA);
            if(!Read(bodies,c.BodyB).IsStatic)members.Add(c.BodyB);
        }
        bool changed;
        do
        {
            changed=false;
            foreach(var c in allContacts)
            {
                if(!members.Contains(c.BodyA)&&!members.Contains(c.BodyB))continue;
                if(!Read(bodies,c.BodyA).IsStatic)changed|=members.Add(c.BodyA);
                if(!Read(bodies,c.BodyB).IsStatic)changed|=members.Add(c.BodyB);
            }
        }while(changed);
        var rows=Enumerable.Range(0,allContacts.Length).Where(i=>members.Contains(allContacts[i].BodyA)
            ||members.Contains(allContacts[i].BodyB)).ToArray();
        if(rows.Length>32)throw RigidContactDiagnostics.Count(rows.Select(i => allContacts[i]), rows.Length);
        var selected=rows.ToHashSet();
        var freeRows=Enumerable.Range(0,allContacts.Length).Where(i=>!selected.Contains(i)).ToArray();
        var contacts=rows.Select(i=>allContacts[i]).ToArray();
        var target=rows.Select(i=>targets[i]).ToArray();
        var normal=rows.Select(i=>allNormal[i]).ToArray();
        var tangent=rows.Select(i=>allTangent[i]).ToArray();
        if(!RigidShapeJointProjection.TryCreate(bodies,[],out var block,velocityMetric:true))
            throw new RigidBodyException("JOINT_CCD_METRIC");
        var metric=block!;
        metric.ResetJointControllerTangents(bodies,states,contacts,normal,tangent,true);
        for(int iteration=0;iteration<VelocityIterations;iteration++)
        {
            if(iteration!=0)metric.ResetJointControllerTangents(bodies,states,contacts,normal,tangent);
            foreach(int i in freeRows)
            {
                var c=allContacts[i];var a=Read(bodies,c.BodyA);var b=Read(bodies,c.BodyB);
                var change=(Fix64.FromRaw(targets[i])-RigidContactSolver.NormalVelocity(a,b,c))
                    /RigidContactSolver.EffectiveMass(a,b,c);
                long next=Math.Max(0,checked(allNormal[i]+change.Raw));
                if(next>512*S)throw new RigidBodyException("DYNAMICS_IMPULSE_BOUNDS");
                var impulse=c.Normal*Fix64.FromRaw(next-allNormal[i]);allNormal[i]=next;
                a=RigidContactSolver.Apply(a,-impulse,c.Point,true);b=RigidContactSolver.Apply(b,impulse,c.Point,true);
                SolveContactFriction(ref a,ref b,c,next,ref allTangent[i],true);
                Store(bodies,a);Store(bodies,b);
            }
            metric.SolveContactNormals(bodies,states,contacts,target,normal,allNormalConstraints:true);
            metric.SolveJointControllerFriction(bodies,states,contacts,target,normal,tangent,contacts,target,_settings.FrictionRaw,allowQuantizedRest:true, materials: ContactMaterials(contacts));
        }
        for(int i=0;i<contacts.Length;i++)
        {
            var c=contacts[i];long actual=RigidContactSolver.NormalVelocity(Read(bodies,c.BodyA),Read(bodies,c.BodyB),c).Raw;
            if(actual<target[i]-S/65536||normal[i]>0&&Int128.Abs((Int128)actual-target[i])>S/65536)
                throw new RigidBodyException("STB19_ORDINARY_FULL_NORMAL_RESIDUAL",$"tick={Tick},pair={c.BodyA}/{c.BodyB},feature={c.FeatureId},target={target[i]},actual={actual}");
            allNormal[rows[i]]=normal[i];allTangent[rows[i]]=tangent[i];
        }
    }
}
