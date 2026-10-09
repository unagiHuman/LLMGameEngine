using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutable;

// Public authoring/codec fixtures only. The same source runs on the baseline;
// no reflection, forged receipt, private payload mutation or timing is used.
internal static class LargeMutableBodyReceiptChecks
{
    private const long S=Fix64.Scale;
    private const ulong Seed=0x731b0d1;
    private static readonly ComponentId CounterId=ComponentId.Parse("8bd20000-0000-4000-8000-000000000001");
    private static readonly ComponentId ReferenceId=ComponentId.Parse("8bd20000-0000-4000-8000-000000000002");
    private static readonly FieldId NumberId=FieldId.Parse("8bd30000-0000-4000-8000-000000000001");
    private static readonly FieldId TargetId=FieldId.Parse("8bd30000-0000-4000-8000-000000000002");
    private static EntityId Entity(uint id)=>EntityId.Parse($"8bd10000-0000-4000-8000-{id:x12}");
    private static EcsComponent Counter(long value)=>new(CounterId,[new(NumberId,EcsValue.FromInt64(value))]);
    private static EcsComponent Reference(uint id)=>new(ReferenceId,[new(TargetId,EcsValue.FromEntity(Entity(id)))]);
    private static EcsEntityDefinition Definition(uint id)=>new(Entity(id),"receipt-"+id,[Counter(id)]);
    private static ContactBody Sphere(uint id,long x,long velocity=0)=>new(new(new(id,RigidShape.Sphere,S,new(S/8,0,0)),new(x,3*S,0),new(velocity,0,0),PhysicsQuaternion.Identity,default));
    private static BodyTopologyAddition Box(uint id,long x)=>new(RigidShapeMassProperties.CreateBody(id,S,RigidGeometry.Box(new(S/8,S/8,S/8)),new(x,3*S,0),isStatic:true));
    private static MutableRigidBodyCreation[] Mixed()=>[
        new(Definition(2),new(Sphere(2,4*S,S/64),Continuous:true,Filter:new(2,1,3))),
        new(Definition(3),Box(3,8*S)),
        new(Definition(4),new(RigidShapeMassProperties.CreateBody(4,S,RigidGeometry.Capsule(S/8,S/4),new(4*S,3*S,0),isStatic:true),Filter:new(4,2,1,true)))];
    private static MutableRigidSession Fixture()=>new(new RigidDynamicsWorld([Sphere(1,0)],scaleProfile:RigidWorldScaleProfile.Test1024),[new(Entity(1),1)],
        [new(CounterId,"receipt-counter",1,[new(NumberId,"number",EcsValueKind.Int64,EcsValue.FromInt64(0))]),
         new(ReferenceId,"receipt-reference",1,[new(TargetId,"target",EcsValueKind.EntityReference,EcsValue.FromEntity(null))])],Seed,
        [new("rng",usesRandom:true),new("drain")]);
    private static EcsSystemInvocation[] Good()=>[new("rng",context=>_=context.NextRandomUInt32()),new("drain",_=>{})];
    private static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static bool Same(byte[] a,byte[] b)=>a.AsSpan().SequenceEqual(b);
    private static string Error(Action action)
    {try{action();return "";}catch(EcsException error){return error.Code;}catch(RigidBodyException error){return error.Code;}catch(InvalidOperationException error){return error.Message;}}
    private static void ParentCommands(MutableRigidSession session)
    {session.ClearPending();session.QueueCreateBody(Definition(5),Box(5,12*S));session.QueueCreate(Definition(20));_=session.NextRandomUInt32();}
    private static void ChildCommands(MutableRigidSession session)
    {session.QueueAdd(session.Get(Entity(1)).Handle,Counter(55));session.QueueCreate(Definition(21));_=session.NextRandomUInt32();_=session.NextRandomUInt32();}

    internal static void Verify(string output)
    {
        Directory.CreateDirectory(output);var checks=new List<string>();var hashes=new SortedDictionary<string,string>(StringComparer.Ordinal);var refusals=new SortedDictionary<string,string>(StringComparer.Ordinal);
        void Check(bool condition,string name){if(!condition)throw new InvalidOperationException("large-mutable-body-receipt: "+name);checks.Add(name);}
        bool SameStep(MutableRigidSession actual,MutableRigidSession reference,MutableRigidStepChangesResult a,MutableRigidStepChangesResult b)=>Same(actual.Save(),reference.Save())&&ResultHash(a)==ResultHash(b);
        var parent=Fixture();var input=Mixed();parent.QueueCreateBodies(input);byte[] pending=parent.Save();
        Check(parent.PendingCount==3&&parent.Tick==0&&parent.Physics.Bodies.Length==1,"three-owned-pending-bodies-accepted-before-physics");
        var singles=Fixture();foreach(var creation in Mixed())singles.QueueCreateBody(creation.Entity,creation.Addition);
        Check(Same(pending,singles.Save()),"batch-and-single-receipt-wire-identical");
        var definition=input[0].Entity;var callerComponents=definition.Components;callerComponents[0]=Counter(999);var callerFields=definition.Components[0].Fields;callerFields[0]=new(NumberId,EcsValue.FromInt64(999));
        input[0]=new(Definition(70),new(Sphere(70,20*S)));
        Check(Same(pending,parent.Save()),"caller-batch-definition-and-fields-containers-independent");
        var child=parent.Fork();var parentReference=MutableRigidSession.Load(pending);var childReference=MutableRigidSession.Load(pending);
        byte[] external=pending.ToArray();var externalLoad=MutableRigidSession.Load(external);external[0]^=1;byte[] returned=parent.Save();returned[^1]^=1;
        Check(Same(pending,child.Save())&&Same(pending,externalLoad.Save())&&Same(pending,parent.Save()),"fork-full-load-and-save-input-array-ownership");
        ParentCommands(parent);ParentCommands(parentReference);byte[] parentPending=parent.Save();
        Check(Same(parentPending,parentReference.Save())&&Same(pending,child.Save())&&Same(pending,externalLoad.Save()),"parent-clear-different-queue-and-rng-child-held");
        ChildCommands(child);ChildCommands(childReference);byte[] childPending=child.Save();
        Check(Same(childPending,childReference.Save())&&Same(parentPending,parent.Save())&&Same(pending,externalLoad.Save()),"child-retained-fifo-extra-queue-two-rng-parent-held");
        using var jobs4=new JobScheduler(4);using var jobs2=new JobScheduler(2);
        var childStep=child.StepChangesJobs(jobs4,systems:Good());var childExpected=childReference.StepChanges(systems:Good());
        Check(SameStep(child,childReference,childStep,childExpected)&&child.PendingCount==0&&child.World.RngCursor==3,"mixed-pending-jobs4-full-load-save-delta-events-rng");
        var physics=child.Physics;var filters=physics.CollisionConfiguration!.Filters;var bodies=physics.Bodies;
        Check(physics.ContinuousBodies.SequenceEqual([2u])&&bodies.Single(b=>b.State.Definition.Id==2).Geometry is null
            &&bodies.Single(b=>b.State.Definition.Id==3) is{IsStatic:true,Geometry.ShapeKind:RigidGeometryKind.Box}
            &&bodies.Single(b=>b.State.Definition.Id==4) is{IsStatic:true,Geometry.ShapeKind:RigidGeometryKind.Capsule}
            &&filters.Contains(new(2,1,3))&&filters.Contains(new(4,2,1,true)),"raw-continuous-sphere-static-box-capsule-and-filter-preserved");
        Check(child.Get(Entity(2)).Components.Single(c=>c.ComponentId==CounterId).Get(NumberId).Raw==2
            &&childStep.Dynamics.TriggerEvents.Any(e=>e.Pair==new TriggerPair(2,4)&&e.Kind==TriggerEventKind.Enter)
            &&Same(parentPending,parent.Save()),"caller-value-trigger-enter-and-parent-fifo-retained");
        byte[] childAccepted=child.Save();var parentStep=parent.StepChanges(systems:Good());var parentExpected=parentReference.StepChanges(systems:Good());
        Check(SameStep(parent,parentReference,parentStep,parentExpected)&&parent.PendingCount==0&&parent.World.RngCursor==2
            &&parent.Get(Entity(20)).Components.Single().Get(NumberId).Raw==20&&Same(childAccepted,child.Save()),"parent-fifo-full-load-suffix-and-child-state-held");
        var resumed=MutableRigidSession.Load(childAccepted);var next=child.StepChanges(systems:Good());var expectedNext=resumed.StepChangesJobs(jobs2,systems:Good());
        Check(SameStep(child,resumed,next,expectedNext)&&next.Dynamics.TriggerEvents.Any(e=>e.Pair==new TriggerPair(2,4)&&e.Kind==TriggerEventKind.Stay),"one-tick-full-load-jobs2-trigger-stay-exact-suffix");
        byte[] accepted=child.Save();byte[] corrupt=accepted.ToArray();corrupt[^1]^=1;string corruptError=Error(()=>_=MutableRigidSession.Load(corrupt));
        Check(corruptError=="MUTABLE_SNAPSHOT_HASH"&&Same(accepted,child.Save()),"external-full-codec-corrupt-hash-refused-parent-held");refusals.Add("outer-hash",corruptError);
        hashes.Add("mixed-pending",Hash(pending));hashes.Add("parent-different-fifo",Hash(parent.Save()));hashes.Add("child-suffix",Hash(accepted));hashes.Add("enter-result",ResultHash(childStep));hashes.Add("stay-result",ResultHash(next));

        var lateParent=Fixture();lateParent.QueueCreateBodies(Mixed());byte[] latePending=lateParent.Save();var failing=lateParent.Fork();int drains=0;
        string lateError=Error(()=>failing.StepChangesJobs(jobs4,systems:[new("rng",context=>{_=context.NextRandomUInt32();throw new InvalidOperationException("receipt-late-ecs");}),new("drain",_=>Interlocked.Increment(ref drains))]));
        Check(lateError=="receipt-late-ecs"&&Volatile.Read(ref drains)==1&&Same(latePending,failing.Save())&&Same(latePending,lateParent.Save())
            &&failing.PendingCount==3&&failing.Tick==0&&failing.World.RngCursor==0,"late-ecs-failure-drained-full-fifo-rng-and-both-forks-held");refusals.Add("late-ecs",lateError);
        var retry=MutableRigidSession.Load(latePending);var retryActual=failing.StepChangesJobs(jobs4,systems:Good());var retryExpected=retry.StepChanges(systems:Good());
        Check(SameStep(failing,retry,retryActual,retryExpected)&&Same(latePending,lateParent.Save())&&failing.World.RngCursor==1,"late-ecs-retry-decoded-pending-full-save-delta-events-exact");
        hashes.Add("late-held",Hash(latePending));hashes.Add("late-retry",Hash(failing.Save()));hashes.Add("late-retry-result",ResultHash(retryActual));

        void Rejected(MutableRigidSession session,string name,string code)
        {
            byte[] before=session.Save();ulong cursor=session.World.RngCursor;int count=session.PendingCount;string actual=Error(()=>session.StepChanges(systems:Good()));
            Check(actual==code&&Same(before,session.Save())&&session.PendingCount==count&&session.World.RngCursor==cursor&&session.Tick==0,name);
            refusals.Add(name,actual);hashes.Add(name,Hash(before));
        }
        var duplicate=Fixture();duplicate.QueueCreateBodies([new(Definition(2),new(Sphere(2,4*S))),new(Definition(3),new(Sphere(2,4*S)))]);
        Rejected(duplicate,"duplicate-body-first-diagnostic-fifo-full-save-held","TOPOLOGY_ID_CONFLICT");
        var future=Fixture();future.QueueCreateBodies([new(new(Entity(10),"future-owner",[Reference(11)]),new(Sphere(10,20*S))),new(Definition(11),new(Sphere(11,22*S)))]);
        Rejected(future,"future-entity-reference-prefix-refused-fifo-full-save-held","ECS_REFERENCE_UNRESOLVED");

        using var stream=File.Create(Path.Combine(output,"report.json"));using var writer=new Utf8JsonWriter(stream,new(){Indented=true});writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteString("case","body-receipt");writer.WriteNumber("processId",Environment.ProcessId);writer.WriteNumber("checkCount",checks.Count);writer.WriteStartArray("checks");foreach(string check in checks)writer.WriteStringValue(check);writer.WriteEndArray();writer.WriteStartObject("semanticHashes");foreach(var pair in hashes)writer.WriteString(pair.Key,pair.Value);writer.WriteEndObject();writer.WriteStartObject("refusals");foreach(var pair in refusals)writer.WriteString(pair.Key,pair.Value);writer.WriteEndObject();writer.WriteString("scope","Public-only small Large1024 Session with initial raw Sphere1 and three queued bodies: raw Continuous Sphere with solid Filter, static Geometry Box, overlapping static Trigger Geometry Capsule. Batch/single canonical pending bytes, bidirectional Fork/Clear/queue/RNG, caller containers/full Load ownership, serial/workers4 plus one workers2 suffix, full Save/compact delta/impulse+trigger+topology events, Trigger Enter/Stay, late ECS worker drain/rollback/retry, duplicate Body and future EntityReference prefix diagnostics, one full outer hash rejection. No private proof inspection, codec forgery, large timing, headers, long trace or old suite; pending decode optimization is separate from steady empty-FIFO allocation.");writer.WriteEndObject();
    }

    private static string ResultHash(MutableRigidStepChangesResult result)
    {
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream,Encoding.UTF8,true);
        void Vector(PhysicsVector3 vector){writer.Write(vector.XRaw);writer.Write(vector.YRaw);writer.Write(vector.ZRaw);}
        void Handle(EcsEntityHandle handle){writer.Write(handle.Index);writer.Write(handle.Generation);}
        void Component(EcsComponent component)
        {
            writer.Write(component.ComponentId.ToString());var fields=component.Fields;writer.Write(fields.Length);
            foreach(var field in fields){writer.Write(field.FieldId.ToString());writer.Write((uint)field.Value.Kind);writer.Write(field.Value.Raw);writer.Write(field.Value.Text??"");writer.Write(field.Value.Reference is{});if(field.Value.Reference is{} target)writer.Write(target.ToString());}
        }
        void Trigger(TriggerEvent trigger){writer.Write(trigger.Tick);writer.Write(trigger.Pair.ColliderA);writer.Write(trigger.Pair.ColliderB);writer.Write((uint)trigger.Kind);}
        var dynamics=result.Dynamics;writer.Write(dynamics.WarmContactCount);writer.Write(dynamics.ContinuousImpactCount);writer.Write(dynamics.DiscardedJointWarmStartCount);writer.Write(dynamics.DiscardedContactWarmStartCount);writer.Write(dynamics.Events.Length);
        foreach(var impulse in dynamics.Events)
        {writer.Write(impulse.Substep);var contact=impulse.Contact;writer.Write(contact.BodyA);writer.Write(contact.BodyB);writer.Write(contact.ChildA);writer.Write(contact.ChildB);writer.Write(contact.FeatureId);Vector(contact.Point);Vector(contact.Normal);writer.Write(contact.PenetrationRaw);writer.Write(impulse.NormalImpulseRaw);Vector(impulse.TangentImpulse);writer.Write(impulse.Continuous);writer.Write(impulse.ProximityBand);}
        writer.Write(dynamics.TriggerEvents.Length);foreach(var trigger in dynamics.TriggerEvents)Trigger(trigger);
        writer.Write(result.TopologyEvents.Length);foreach(var topology in result.TopologyEvents){Trigger(topology.Physics);writer.Write(topology.EntityA.ToString());Handle(topology.HandleA);writer.Write(topology.EntityB.ToString());Handle(topology.HandleB);}
        writer.Write(result.Ecs.Tick);writer.Write(result.Ecs.CreatedEntities.Length);foreach(var entity in result.Ecs.CreatedEntities){writer.Write(entity.Id.ToString());writer.Write(entity.Name);Handle(entity.Handle);writer.Write(entity.Components.Length);foreach(var component in entity.Components)Component(component);}
        writer.Write(result.Ecs.DestroyedEntities.Length);foreach(var entity in result.Ecs.DestroyedEntities){writer.Write(entity.EntityId.ToString());Handle(entity.Handle);}
        writer.Write(result.Ecs.ComponentChanges.Length);foreach(var change in result.Ecs.ComponentChanges){writer.Write(change.EntityId.ToString());Handle(change.Handle);writer.Write(change.ComponentId.ToString());writer.Write(change.Component is not null);if(change.Component is{} component)Component(component);}
        writer.Flush();return Hash(stream.ToArray());
    }
}
