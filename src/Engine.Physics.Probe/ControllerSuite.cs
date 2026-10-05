using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

internal static partial class Program
{
    private const long ControllerSkin = S / 4096, ControllerOracleRaw = 8192;
    private static ContactBody ControllerBody(PhysicsVector3 position) => ShapeBody(1, RigidGeometry.Capsule(S / 8, S / 4), position, isStatic: true);
    private static CapsuleControllerWorld ControllerFixture(PhysicsVector3? position = null, ContactBody[]? terrain = null,
        RigidPlane[]? planes = null, RigidStaticMeshCollider[]? meshes = null, uint[]? kinematic = null, RigidCollisionConfiguration? collision = null,
        CapsuleControllerSettings? settings = null)
    {
        var body = ControllerBody(position ?? new(0, 3 * S / 8 + ControllerSkin, 0));
        return new(new RigidDynamicsWorld([body, .. terrain ?? []], planes ?? [new(200, PhysicsVector3.UnitY, 0)],
            meshes: meshes, collision: collision, kinematicBodies: [1, .. kinematic ?? []]), settings ?? new(1));
    }
    private static PhysicsVector3 ControllerPosition(CapsuleControllerWorld c) => c.World.Bodies.Single(b => b.State.Definition.Id == 1).State.Position;
    private static void ControllerRecord(string name, CapsuleControllerWorld world, CapsuleControllerStepResult result)
    {
        var bytes = world.Save();
        Payload.Add("controller\t" + name + "\t" + world.Tick + "\t" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\t" + Convert.ToBase64String(bytes)
            + "\t" + V(ControllerPosition(world)) + "\t" + world.State.Grounded + "," + world.State.GroundId + "," + V(world.State.GroundNormal) + "," + world.State.VerticalSpeedRaw + "," + world.State.Stepped + "," + V(world.State.Carry)
            + "\t" + string.Join(';', result.Dynamics.TriggerEvents.Select(e => $"{e.Tick},{e.Pair.ColliderA},{e.Pair.ColliderB},{(uint)e.Kind}")));
    }
    private static void ControllerBudget(string name, CapsuleControllerWorld world)
    {
        var save = world.Save(); var read = world.World; var body = read.Bodies.Single(b => b.State.Definition.Id == 1);
        Check(name + "-save-roundtrip", save.AsSpan().SequenceEqual(CapsuleControllerWorld.Load(save).Save()));
        var f = read.CollisionConfiguration?.Filters.SingleOrDefault(x => x.Id == 1) ?? default;
        Check(name + "-no-solid-overlap", read.Overlap(body, new(f.Id == 0 ? 1 : f.Layer, f.Id == 0 ? uint.MaxValue : f.Mask, 1, false)).Length == 0);
        Check(name + "-raw-displacement-budget", Int128.Abs(world.State.Displacement.XRaw) <= S / 8 && Int128.Abs(world.State.Displacement.YRaw) <= S / 8 && Int128.Abs(world.State.Displacement.ZRaw) <= S / 8);
    }
    private static void ControllerReject(string name, CapsuleControllerWorld c, Action action, string? expected = null)
    {
        byte[] before = c.Save(); string code = "none";
        try { action(); } catch (RigidBodyException e) { code = e.Code; }
        Payload.Add("controller-reject\t" + name + "\t" + code);
        Check(name + "-refused", code != "none" && (expected is null || expected == code));
        Check(name + "-all-state-pending-kept", before.AsSpan().SequenceEqual(c.Save()));
    }
    private static void ControllerSuite(string output)
    {
        ControllerWalkingCases(); ControllerStepCases(); ControllerGroundCases(); ControllerPlatformCases(); ControllerOwnershipCases();
        ControllerStageCases(output);
        var world = ControllerResumeFixture();
        for (int i = 0; i < 40; i++) ControllerAdvance(world, "prelude");
        ControllerQueue(world); byte[] checkpoint = world.Save(); var replay = CapsuleControllerWorld.Load(checkpoint);
        Check("controller-resume-pending-and-ground", world.PendingInput is not null && world.World.PendingKinematicTargets.Length == 1 && world.State.Grounded && world.State.GroundId == 100);
        File.WriteAllBytes(Path.Combine(output, "controller-resume-snapshot.bin"), checkpoint); int start = Payload.Count;
        for (int i = 0; i < 128; i++)
        {
            var step = ControllerAdvance(world, "resume"); if (replay.PendingInput is null) ControllerQueue(replay); var other = replay.Step();
            Check("controller-resume-state-event-" + i, world.Save().AsSpan().SequenceEqual(replay.Save()) && step.Dynamics.TriggerEvents.SequenceEqual(other.Dynamics.TriggerEvents));
            ControllerBudget("controller-resume-" + i, world);
        }
        File.WriteAllText(Path.Combine(output, "controller-resume-expected.tsv"), string.Join('\n', Payload.Skip(start)) + "\n", new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(output, "controller-resume-final.bin"), world.Save());
        var changed = (byte[])checkpoint.Clone(); changed[52] ^= 1; ControllerReject("controller-hash", world, () => world.Restore(changed));
        foreach(var offset in new[]{104,141,190,215,216})
        {changed=(byte[])checkpoint.Clone();changed[offset]=2;SHA256.HashData(changed.AsSpan(0,changed.Length-32)).CopyTo(changed,changed.Length-32);ControllerReject("controller-rehashed-flag-"+offset,world,()=>world.Restore(changed));}
        changed=(byte[])checkpoint.Clone();BinaryPrimitives.WriteUInt32LittleEndian(changed.AsSpan(105),999);SHA256.HashData(changed.AsSpan(0,changed.Length-32)).CopyTo(changed,changed.Length-32);ControllerReject("controller-rehashed-ground-owner",world,()=>world.Restore(changed));
        changed=(byte[])checkpoint.Clone();BinaryPrimitives.WriteInt64LittleEndian(changed.AsSpan(199),1);SHA256.HashData(changed.AsSpan(0,changed.Length-32)).CopyTo(changed,changed.Length-32);ControllerReject("controller-rehashed-pending-y",world,()=>world.Restore(changed));
        changed=(byte[])checkpoint.Clone();BinaryPrimitives.WriteUInt32LittleEndian(changed.AsSpan(217),uint.MaxValue);SHA256.HashData(changed.AsSpan(0,changed.Length-32)).CopyTo(changed,changed.Length-32);ControllerReject("controller-rehashed-nested-length",world,()=>world.Restore(changed));
        var fresh = ControllerResumeFixture(); fresh.Restore(checkpoint); Check("controller-restore-changing-kin-position", fresh.Save().AsSpan().SequenceEqual(checkpoint));
        ControllerReject("controller-topology", world, () => world.Restore(ControllerFixture().Save()));
    }
    private static void ControllerWalkingCases()
    {
        var c = ControllerFixture(); var start = ControllerPosition(c);
        for (int i = 1; i <= 256; i++)
        {
            c.SetInput(new(new(S / 64, 0, 0))); var step = c.Step(); var p = ControllerPosition(c);
            Check("controller-flat-exact-x-" + i, p.XRaw == i * S / 64 && p.ZRaw == 0);
            Check("controller-flat-ground-skin-" + i, c.State.Grounded && c.State.GroundId == 200 && c.State.GroundNormal.YRaw >= 3 * S / 4
                && p.YRaw >= 3 * S / 8 + ControllerSkin / 2 && p.YRaw <= start.YRaw + ControllerOracleRaw);
            ControllerBudget("controller-flat-" + i, c); ControllerRecord("flat", c, step);
        }
        var wall = ShapeBody(100, RigidGeometry.Box(new(S / 8, S, 2 * S)), new(S / 2, S / 2, 0), isStatic: true);
        c = ControllerFixture(terrain: [wall]);
        for (int i = 0; i < 32; i++) { c.SetInput(new(new(S / 32, 0, S / 64))); var step = c.Step(); ControllerBudget("controller-wall-" + i, c); ControllerRecord("wall", c, step); }
        var final = ControllerPosition(c);
        Check("controller-wall-independent-clearance-and-slide", final.XRaw <= S / 4 - ControllerSkin / 2 && final.XRaw >= S / 4 - 2 * ControllerSkin && final.ZRaw >= 31 * S / 64);
        var corner = ShapeBody(101, RigidGeometry.Box(new(2 * S, S, S / 8)), new(0, S / 2, S / 2), isStatic: true);
        c = ControllerFixture(terrain: [wall, corner]);
        for (int i = 0; i < 24; i++) { c.SetInput(new(new(S / 32, 0, S / 32))); var step = c.Step(); ControllerBudget("controller-corner-" + i, c); ControllerRecord("corner", c, step); }
        final = ControllerPosition(c); Check("controller-corner-both-independent-halfspaces", final.XRaw <= S / 4 && final.ZRaw <= S / 4 && final.XRaw >= S / 4 - 4 * ControllerSkin && final.ZRaw >= S / 4 - 4 * ControllerSkin);
    }
    private static void ControllerStepCases()
    {
        foreach (long height in new[] { S / 32, S / 16, S / 8 })
        {
            var box = ShapeBody(100, RigidGeometry.Box(new(S / 2, S / 8, S)), new(S, height - S / 8, 0), isStatic: true);
            var c = ControllerFixture(terrain: [box]); bool stepped = false;
            for (int i = 0; i < 40; i++) { c.SetInput(new(new(S / 32, 0, 0))); var step = c.Step(); stepped |= c.State.Stepped; ControllerBudget("controller-step-" + height + "-" + i, c); ControllerRecord("step-" + height, c, step); }
            var p = ControllerPosition(c);
            Check("controller-step-height-independent-" + height, height <= S / 16 ? p.XRaw > 3 * S / 4 && p.YRaw >= 3 * S / 8 + height && (height<S/16||stepped) : p.XRaw < S / 2);
        }
        var lowStep = ShapeBody(100, RigidGeometry.Box(new(S / 2, S / 8, S)), new(S, -3 * S / 32, 0), isStatic: true);
        var ceiling = ShapeBody(101, RigidGeometry.Box(new(2 * S, S / 8, S)), new(S / 2, 7 * S / 8 + S / 64, 0), isStatic: true);
        var low = ControllerFixture(terrain: [lowStep, ceiling]);
        for (int i = 0; i < 24; i++) { low.SetInput(new(new(S / 32, 0, 0))); var step = low.Step(); ControllerBudget("controller-low-ceiling-" + i, low); ControllerRecord("low-ceiling", low, step); }
        Check("controller-low-ceiling-step-blocked", ControllerPosition(low).XRaw < S / 2 && !low.State.Stepped);
        foreach(var wish in new[]{S/64,S/256})
        {
            var stepBox=ShapeBody(100,RigidGeometry.Box(new(S/2,S/8,S)),new(S,-S/16,0),isStatic:true);
            // A blocked approach discards part of the horizontal wish before
            // step-up starts. Allow that approach time without changing the
            // required final position, grounded support or per-tick budget.
            var c=ControllerFixture(terrain:[stepBox]);int ticks=(int)((5*S/8)/wish)+24;
            bool usedStep=false;
            for(int i=0;i<ticks;i++){c.SetInput(new(new(wish,0,0)));var result=c.Step();usedStep|=c.State.Stepped;ControllerBudget("controller-smallwish-step-"+wish+"-"+i,c);ControllerRecord("smallwish-step-"+wish,c,result);}
            var p=ControllerPosition(c);Check("controller-smallwish-reaches-step-"+wish,p.XRaw>=5*S/8&&p.YRaw>=7*S/16&&c.State.Grounded&&c.State.GroundId==100&&usedStep);
        }
    }
    private static void ControllerGroundCases()
    {
        var c = ControllerFixture(); c.Step(); var initial = ControllerPosition(c);
        c.SetInput(new(default, true)); var jump = c.Step(); Check("controller-grounded-jump", !c.State.Grounded && c.State.VerticalSpeedRaw > 0 && ControllerPosition(c).YRaw > initial.YRaw); ControllerRecord("jump", c, jump);
        for (int i = 0; i < 64; i++) { var step = c.Step(); ControllerBudget("controller-jump-fall-" + i, c); ControllerRecord("jump-fall", c, step); }
        Check("controller-jump-lands", c.State.Grounded && c.State.GroundId == 200 && Int128.Abs((Int128)ControllerPosition(c).YRaw - initial.YRaw) <= ControllerOracleRaw);
        foreach (var n in new[] { new PhysicsVector3(-3 * S / 5, 4 * S / 5, 0), new PhysicsVector3(-4 * S / 5, 3 * S / 5, 0) })
        {
            long y = S / 4 + QuantizeRational((System.Numerics.BigInteger)(S / 8 + ControllerSkin) * S, n.YRaw);
            c = ControllerFixture(new(0, y, 0), planes: [new(200, n, 0)]);
            c.Step(); Check("controller-slope-classification-" + n.YRaw, c.State.Grounded == (n.YRaw >= 3 * S / 4));
            for (int i = 0; i < 16; i++) { c.SetInput(new(new(S / 64, 0, 0))); var step = c.Step(); ControllerBudget("controller-slope-" + n.YRaw + "-" + i, c); ControllerRecord("slope-" + n.YRaw, c, step); }
            if (n.YRaw >= 3 * S / 4) Check("controller-walkable-slope-rises", ControllerPosition(c).YRaw > y && c.State.Grounded);
        }
        var mesh = RigidStaticMesh.Cook([new(1,new(-S,0,-S),new(-S,0,S),new(S,0,S)),new(2,new(-S,0,-S),new(S,0,S),new(S,0,-S))],RigidMeshSidedness.FrontOnly);
        c = ControllerFixture(planes: [], meshes: [new(300, mesh, default)]);
        for (int i = 0; i < 80; i++) { c.SetInput(new(new(S / 32, 0, 0))); var step = c.Step(); ControllerBudget("controller-finite-mesh-" + i,c); ControllerRecord("finite-mesh", c, step); }
        Check("controller-finite-mesh-edge-falls", !c.State.Grounded && ControllerPosition(c).XRaw > 2 * S && ControllerPosition(c).YRaw < 0);
        var trigger = ShapeBody(100, RigidGeometry.Box(new(S / 4, S / 2, S / 2)), new(S / 2, S / 2, 0), isStatic: true);
        c = ControllerFixture(terrain: [trigger], collision: new([new(100,1,uint.MaxValue,true)])); bool entered=false, exited=false;
        for(int i=0;i<40;i++){c.SetInput(new(new(S/32,0,0)));var step=c.Step();entered|=step.Dynamics.TriggerEvents.Any(e=>e.Kind==TriggerEventKind.Enter);exited|=step.Dynamics.TriggerEvents.Any(e=>e.Kind==TriggerEventKind.Exit);ControllerBudget("controller-trigger-"+i,c);ControllerRecord("trigger",c,step);}
        Check("controller-trigger-does-not-block", ControllerPosition(c).XRaw==40*S/32&&entered&&exited);
    }
    private static CapsuleControllerWorld ControllerResumeFixture() => ControllerFixture(new(0, 5*S/8+ControllerSkin,0),
        terrain:[ShapeBody(100,RigidGeometry.Box(new(2*S,S/8,S)),new(0,S/8,0),isStatic:true)],kinematic:[100]);
    private static void ControllerQueue(CapsuleControllerWorld c)
    {
        var w=c.World;var b=w.Bodies.Single(b=>b.State.Definition.Id==100);long sign=c.Tick%32<16?1:-1;
        if(w.Bodies.Any(b=>b.State.Definition.Id==101))
        {c.SetKinematicTargets([new(100,b.State.Position,b.State.Orientation)]);c.SetInput(new(new(S/256,0,0)));return;}
        c.SetKinematicTargets([new(100,b.State.Position+new PhysicsVector3(sign*S/128,sign*S/1024,0),b.State.Orientation)]);
        c.SetInput(new(new(c.Tick%16<8?S/256:-S/256,0,0)));
    }
    private static CapsuleControllerStepResult ControllerAdvance(CapsuleControllerWorld c,string label)
    {if(c.PendingInput is null)ControllerQueue(c);var step=c.Step();ControllerRecord(label,c,step);return step;}
    private static void ResumeController(string snapshot,string output)
    {var c=CapsuleControllerWorld.Load(File.ReadAllBytes(snapshot));for(int i=0;i<128;i++)ControllerAdvance(c,"resume");File.WriteAllBytes(Path.Combine(output,"final.bin"),c.Save());Check("new-process-controller-suffix-completed",true);}
    private static void ControllerPlatformCases()
    {
        var c=ControllerResumeFixture();c.Step();var p=ControllerPosition(c);var w=c.World;
        foreach(var delta in new[]{new PhysicsVector3(S/64,0,0),new PhysicsVector3(0,S/64,0),new PhysicsVector3(0,-S/64,0),new PhysicsVector3(-S/64,0,0),default})
        {
            var b=c.World.Bodies.Single(b=>b.State.Definition.Id==100);c.SetKinematicTargets([new(100,b.State.Position+delta,b.State.Orientation)]);
            var step=c.Step();var moved=ControllerPosition(c);Check("controller-platform-exact-carry-"+V(delta),(moved-p-delta).LengthRaw()<=ControllerOracleRaw&&c.State.Grounded&&c.State.GroundId==100&&c.State.Carry==delta);
            ControllerBudget("controller-platform-"+V(delta),c);ControllerRecord("platform",c,step);p=moved;
        }
        var floor=ShapeBody(100,RigidGeometry.Box(new(S,S/8,S)),new(0,S/8,0),isStatic:true);
        var ceiling=ShapeBody(101,RigidGeometry.Box(new(S,S/8,S)),new(0,9*S/8+S/64,0),isStatic:true);
        c=ControllerFixture(new(0,5*S/8+ControllerSkin,0),[floor,ceiling],kinematic:[100]);c.Step();
        c.SetKinematicTargets([new(100,new(0,S/8+S/32,0),PhysicsQuaternion.Identity)]);c.SetInput(new(new(S/256,0,0)));
        ControllerReject("controller-platform-ceiling-crush",c,()=>c.Step());
    }
    private static void ControllerOwnershipCases()
    {
        var c=ControllerFixture();byte[] before=c.Save();var leaked=c.World;leaked.SetKinematicTargets([new(1,new(S/32,3*S/8+ControllerSkin,0),PhysicsQuaternion.Identity)]);leaked.Step();
        Check("controller-world-copy-owned",before.AsSpan().SequenceEqual(c.Save()));
        ControllerReject("controller-input-y",c,()=>c.SetInput(new(new(0,1,0))));ControllerReject("controller-input-overlimit",c,()=>c.SetInput(new(new(S/32+1,0,0))));
        ControllerReject("controller-direct-body-target",c,()=>c.SetKinematicTargets([new(1,ControllerPosition(c),PhysicsQuaternion.Identity)]));
        string code="none";try{_ = ControllerFixture(new(0,3*S/8,0));}catch(RigidBodyException e){code=e.Code;}Check("controller-initial-touch-refused",code!="none");
        var mismatch=ControllerFixture(settings:new(1,StepHeightRaw:S/32));ControllerReject("controller-settings-restore",c,()=>c.Restore(mismatch.Save()));
        var changed=c.Save();changed[104]=0;changed.AsSpan(105,28).Clear();SHA256.HashData(changed.AsSpan(0,changed.Length-32)).CopyTo(changed,changed.Length-32);ControllerReject("controller-tick0-derived-ground",c,()=>c.Restore(changed));
        code="none";try{_ = ControllerFixture(collision:new([new(1,1,uint.MaxValue,true)]));}catch(RigidBodyException e){code=e.Code;}Check("controller-trigger-source-refused",code=="CONTROLLER_BODY_TRIGGER");
        var moving=ControllerResumeFixture();moving.Step();var floor=moving.World.Bodies.Single(b=>b.State.Definition.Id==100);
        moving.SetKinematicTargets([new(100,floor.State.Position+new PhysicsVector3(S/8,0,0),floor.State.Orientation)]);moving.SetInput(new(new(S/32,0,0)));
        ControllerReject("controller-late-total-target-budget",moving,()=>moving.Step(),"CONTROLLER_TARGET_DISTANCE");
        var wall=ShapeBody(101,RigidGeometry.Box(new(S/8,S,S)),new(3*S/8,S/2,0),isStatic:true);
        moving=ControllerFixture(terrain:[wall],kinematic:[101]);moving.SetKinematicTargets([new(101,new(S/4,S/2,0),PhysicsQuaternion.Identity)]);moving.SetInput(new(default));
        ControllerReject("controller-other-moving-terrain-crossing",moving,()=>moving.Step(),"CONTROLLER_MOVING_TERRAIN_PATH");
        var filtered=ControllerFixture(terrain:[ShapeBody(100,RigidGeometry.Box(new(S/8,S,S)),new(S/2,S/2,0),isStatic:true)],collision:new([new(1,4,8),new(100,8,4)], [new(1,100)]),settings:new(1,GravityRaw:0));
        for(int i=0;i<32;i++){filtered.SetInput(new(new(S/32,0,0)));var step=filtered.Step();ControllerBudget("controller-filter-disabled-"+i,filtered);ControllerRecord("disabled",filtered,step);}
        Check("controller-query-explicit-source-filter-pair",ControllerPosition(filtered).XRaw==S);
    }
    private static CapsuleControllerWorld ControllerStageFixture() => ControllerFixture(new(0,5*S/8+ControllerSkin,0),
        terrain:[ShapeBody(100,RigidGeometry.Box(new(2*S,S/8,S)),new(0,S/8,0),isStatic:true),
            ShapeBody(101,RigidGeometry.Box(new(S/2,S/8,S)),new(S,3*S/16,0),isStatic:true)],kinematic:[100]);
    private static CapsuleControllerWorld ControllerStageActive()
    {
        var c=ControllerStageFixture();
        for(int i=0;i<160&&c.State.StepProgress is null;i++){ControllerQueue(c);c.Step();}
        Check("controller-stage-entered-at-slow-wish",c.State.StepProgress is not null&&!c.State.Grounded&&c.State.Stepped&&c.State.VerticalSpeedRaw==0);
        return c;
    }
    private static void ControllerStageCases(string output)
    {
        var c=ControllerStageActive();ControllerQueue(c);byte[] checkpoint=c.Save();var replay=CapsuleControllerWorld.Load(checkpoint);
        Check("controller-stage-pending-full-save",checkpoint.AsSpan().SequenceEqual(replay.Save())&&replay.State.StepProgress==c.State.StepProgress&&replay.PendingInput==c.PendingInput);
        File.WriteAllBytes(Path.Combine(output,"controller-stage-resume-snapshot.bin"),checkpoint);int start=Payload.Count;
        for(int i=0;i<128;i++)
        {var result=ControllerAdvance(c,"resume");if(replay.PendingInput is null)ControllerQueue(replay);var other=replay.Step();Check("controller-stage-replay-"+i,c.Save().AsSpan().SequenceEqual(replay.Save())&&result.Dynamics.TriggerEvents.SequenceEqual(other.Dynamics.TriggerEvents));ControllerBudget("controller-stage-"+i,c);}
        File.WriteAllText(Path.Combine(output,"controller-stage-resume-expected.tsv"),string.Join('\n',Payload.Skip(start))+"\n",new UTF8Encoding(false));File.WriteAllBytes(Path.Combine(output,"controller-stage-resume-final.bin"),c.Save());
        Check("controller-stage-completes",c.State.StepProgress is null&&c.State.Grounded&&c.State.GroundId==101&&ControllerPosition(c).XRaw>5*S/8);
        foreach(var wish in new[]{default(PhysicsVector3),new PhysicsVector3(-S/256,0,0),new PhysicsVector3(0,0,S/256)})
        {var cancel=CapsuleControllerWorld.Load(checkpoint);cancel.SetInput(new(wish));var result=cancel.Step();Check("controller-stage-cancel-"+V(wish),cancel.State.StepProgress is null);ControllerBudget("controller-stage-cancel-"+V(wish),cancel);ControllerRecord("stage-cancel",cancel,result);}
        var expiry=CapsuleControllerWorld.Load(checkpoint);long started=expiry.State.StepProgress!.Value.StartedTick;
        for(int i=0;i<66;i++){expiry.SetInput(new(new(1,0,0)));var result=expiry.Step();ControllerBudget("controller-stage-timeout-"+i,expiry);ControllerRecord("stage-timeout",expiry,result);}
        Check("controller-stage-bounded-expiry",expiry.Tick>started+64&&expiry.State.StepProgress is null&&expiry.State.VerticalSpeedRaw<0);
        var broken=(byte[])checkpoint.Clone();BinaryPrimitives.WriteUInt32LittleEndian(broken.AsSpan(265),999);SHA256.HashData(broken.AsSpan(0,broken.Length-32)).CopyTo(broken,broken.Length-32);ControllerReject("controller-stage-target-owner-corrupt",c,()=>c.Restore(broken));
        broken=(byte[])checkpoint.Clone();BinaryPrimitives.WriteInt64LittleEndian(broken.AsSpan(269),long.MaxValue);SHA256.HashData(broken.AsSpan(0,broken.Length-32)).CopyTo(broken,broken.Length-32);ControllerReject("controller-stage-start-tick-corrupt",c,()=>c.Restore(broken));
        broken=(byte[])checkpoint.Clone();BinaryPrimitives.WriteInt64LittleEndian(broken.AsSpan(285),1);SHA256.HashData(broken.AsSpan(0,broken.Length-32)).CopyTo(broken,broken.Length-32);ControllerReject("controller-stage-direction-y-corrupt",c,()=>c.Restore(broken));
        broken=(byte[])checkpoint.Clone();BinaryPrimitives.WriteInt64LittleEndian(broken.AsSpan(269),started-64);SHA256.HashData(broken.AsSpan(0,broken.Length-32)).CopyTo(broken,broken.Length-32);ControllerReject("controller-stage-age64-corrupt",c,()=>c.Restore(broken));
        var movedTerrain=CapsuleControllerWorld.Load(checkpoint);var platform=movedTerrain.World.Bodies.Single(b=>b.State.Definition.Id==100);
        movedTerrain.SetKinematicTargets([new(100,platform.State.Position+new PhysicsVector3(0,S/64,0),platform.State.Orientation)]);
        ControllerReject("controller-stage-certificate-invalidated",movedTerrain,()=>movedTerrain.Step(),"CONTROLLER_STEP_GEOMETRY");
    }
}
