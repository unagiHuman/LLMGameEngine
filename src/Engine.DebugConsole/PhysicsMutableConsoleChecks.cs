using Engine.Development;

namespace Engine.DebugConsole;

internal static partial class PhysicsDevelopmentProgram
{
    private static void MutableSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,Action<string,bool> check,string? legacySnapshot=null)
    {
        const string sphere="78000000-0000-4000-8000-000000000001",box="78000000-0000-4000-8000-000000000002",capsule="78000000-0000-4000-8000-000000000003",reused="78000000-0000-4000-8000-000000000004",pendingBody="78000000-0000-4000-8000-000000000005";
        var first=c.Client.Current.State.ToArray();
        check("ready-three-physics-entity-inspector",c.Client.Reply.Entities.Length==3&&c.Client.Reply.Entities.All(e=>e.Fields.Any(f=>f.Name=="physics-binding.colliderId")));
        bool jointProfile=c.Client.Reply.Profile=="physics-mutable-ecs-joints-v2";
        check("joint-controls-match-profile",w.JointControlsEnabled==jointProfile&&(jointProfile||w.JointDisabledReason.Contains("legacy MUTGAME1 / RIGSES12",StringComparison.Ordinal)));
        if(!jointProfile){w.Click(22);check("legacy-disabled-joint-control-holds-owner",first.AsSpan().SequenceEqual(c.Client.Current.State));}
        w.NextSpawn(sphere);w.Click(3);w.NextSpawn(box);w.Click(4);w.NextSpawn(capsule);w.Click(19);w.Click(17);w.Click(5);
        var pending=c.Client.Current.State.ToArray();
        check("three-shape-commands-pending-before-tick",!pending.AsSpan().SequenceEqual(first)&&c.Client.Reply.Entities.Length==3&&c.Client.Reply.Tick==0);
        w.Click(1);check("three-shapes-visible-after-commit",c.Client.Reply.Entities.Length==6&&c.Client.Reply.Entities.Single(e=>e.Id==capsule).Name.StartsWith("Capsule/",StringComparison.Ordinal));
        if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"mutable-shapes.png"),c.Client.Current.Image,256,256);
        w.Click(6);check("pending-full-save-load-exact",c.Client.Current.State.AsSpan().SequenceEqual(pending));w.Click(1);w.Click(7);check("replay-body-generations-full-state",c.Client.Reply.Tick==1&&c.Client.Reply.Entities.Length==6);
        w.SelectField(sphere,"MutableLabel.name","updated");w.Click(12);w.SelectField(sphere,"MutableLabel.enabled","false");w.Click(12);w.Click(17);w.Click(1);
        var edited=c.Client.Reply.Entities.Single(e=>e.Id==sphere);
        check("two-pending-fields-and-rng-preserved",edited.Fields.Single(f=>f.Name=="MutableLabel.name").Value=="updated"&&edited.Fields.Single(f=>f.Name=="MutableLabel.enabled").Value=="false");
        w.Click(16);w.Click(1);check("remove-label-control",c.Client.Reply.Entities.Single(e=>e.Id==sphere).Fields.All(f=>f.Name!="MutableLabel.name"));w.Click(15);w.Click(1);check("add-label-control",c.Client.Reply.Entities.Single(e=>e.Id==sphere).Fields.Any(f=>f.Name=="MutableLabel.name"));
        w.SelectField(sphere,"MutableLabel.name","body");var old=c.Client.Reply.Entities.Single(e=>e.Id==sphere);string body=old.Fields.Single(f=>f.Name=="physics-binding.colliderId").Value;
        w.Click(5);var aliveSave=c.Client.Current.State.ToArray();
        w.Click(14);check("destroy-is-pending",c.Client.Reply.Entities.Any(e=>e.Id==sphere));w.Click(1);check("destroy-removes-body-and-entity",c.Client.Reply.Entities.All(e=>e.Id!=sphere));
        w.Click(6);check("load-restores-pre-deletion-lifetime",aliveSave.AsSpan().SequenceEqual(c.Client.Current.State)&&c.Client.Reply.Entities.Any(e=>e.Id==sphere));
        bool missingToken=false;try{w.Click(21);}catch(DevelopmentException e){missingToken=e.Message=="CONSOLE_NO_REMOVED_BODY";}
        check("load-clears-deletion-shortcut-with-state-held",missingToken&&aliveSave.AsSpan().SequenceEqual(c.Client.Current.State));
        w.SelectField(sphere,"MutableLabel.name","body");w.Click(14);w.Click(1);
        w.NextSpawn(reused);w.Click(20);w.Click(1);var replacement=c.Client.Reply.Entities.Single(e=>e.Id==reused);
        check("reused-collider-has-new-uuid-and-full-handle",replacement.Fields.Single(f=>f.Name=="physics-binding.colliderId").Value==body&&(replacement.Index!=old.Index||replacement.Generation!=old.Generation));
        var beforeStale=c.Client.Current.State.ToArray();w.Click(21);check("stale-control-rejects-and-holds-state",c.Client.Reply.Status=="rejected"&&c.Client.Current.State.AsSpan().SequenceEqual(beforeStale));
        var before=c.Client.Current.State.ToArray();var rejection=c.Client.Send("body-destroy",[reused,old.Index.ToString(System.Globalization.CultureInfo.InvariantCulture),old.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        check("current-uuid-old-generation-rejected",rejection.Status=="rejected"&&before.AsSpan().SequenceEqual(c.Client.Current.State));
        var floor=c.Client.Reply.Entities.Single(e=>e.Id=="76000000-0000-4000-8000-000000000064");before=c.Client.Current.State.ToArray();
        rejection=c.Client.Send("body-destroy",[floor.Id,floor.Index.ToString(System.Globalization.CultureInfo.InvariantCulture),floor.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        check("pinned-floor-rejected-with-full-state",rejection.Status=="rejected"&&before.AsSpan().SequenceEqual(c.Client.Current.State));
        if(jointProfile)MutableJointSmoke(c,w,reused,output,check);
        c.Client.Send("body-spawn",[pendingBody,"30","Sphere","4294967296","2147483648","0"]);w.Click(17);w.Click(5);
        var restartPending=c.Client.Current.State.ToArray();int restartPid=c.Client.Process.Id;w.Click(9);
        // Reload records a pause before it snapshots. Compare the actual paused checkpoint in full,
        // and independently check that the pause changed only the expected control metadata.
        var restartCandidate=File.ReadAllBytes(Path.Combine(output,"candidate-1.devhost"));
        var beforeRestart=DevelopmentOwner.ControlOf(restartPending);var afterPause=DevelopmentOwner.ControlOf(restartCandidate);
        File.WriteAllBytes(Path.Combine(output,"startup-pending.devhost"),restartCandidate);
        if(jointProfile)
        {
            var joint=InspectJoints(c).Single();
            check("public-open-source-normal-active-hinge-pause-candidate",joint.GetProperty("kind").GetString()=="Hinge"
                &&joint.GetProperty("linearImpulseYRaw").GetInt64()!=0&&joint.GetProperty("entityB").GetString()==reused
                &&DevelopmentOwner.SourceOf(restartCandidate)==DevelopmentOwner.SourceOf(first)&&afterPause.RunMode=="paused"
                &&c.Client.Current.State.AsSpan().SequenceEqual(restartCandidate));
            File.WriteAllBytes(Path.Combine(output,"joint-reload-before.devhost"),restartCandidate);
        }
        check("separate-pid-pending-topology-restart",c.Client.Process.Id!=restartPid&&c.Client.Current.State.AsSpan().SequenceEqual(restartCandidate)
            &&PhysicsDevelopmentController.GameBytes(restartPending).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(restartCandidate))
            &&afterPause.RunMode=="paused"&&afterPause.Revision==beforeRestart.Revision+1&&afterPause.SimEpoch==beforeRestart.SimEpoch);
        string source=DevelopmentOwner.SourceOf(c.Client.Current.State),changed=source.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);
        int pid=c.Client.Process.Id;string mvid=c.Client.Reply.ModuleVersionId;long oldScore=Score(c.Client.Reply);var oldGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);var oldImage=c.Client.Current.Image.ToArray();
        w.SetSource(changed);if(c.Client.Reply.MethodSupported){c.Client.Send("pause");w.Click(11);}else w.Click(18);
        check("reload-retains-pending-game-and-image",oldGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&oldImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        check("actual-reload-runtime-process-semantics",c.Client.Reply.MethodSupported?c.Client.Process.Id==pid&&c.Client.Reply.ModuleVersionId==mvid:c.Client.Process.Id!=pid);
        w.Click(1);check("accepted-code-and-pending-body-execute",Score(c.Client.Reply)==oldScore+2&&c.Client.Reply.Entities.Any(e=>e.Id==pendingBody));
        w.Click(7);check("new-code-branch-full-replay",Score(c.Client.Reply)==oldScore+2);
        var accepted=c.Client.Current.State.ToArray();int acceptedPid=c.Client.Process.Id;
        var invalid=c.Client.Send("method",source:"invalid C#");check("bad-method-keeps-accepted-full-state",invalid.Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State));
        byte[] corrupt=accepted.ToArray();corrupt[^1]^=1;var restore=c.Client.Send("restore",state:corrupt);check("corrupt-load-keeps-accepted-full-state",restore.Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State));
        try{c.Reload("invalid C#");check("invalid-build-must-reject",false);}catch(DevelopmentException){check("failed-build-retains-live-runner",c.Client.Process.Id==acceptedPid&&!c.Client.Process.HasExited&&PhysicsDevelopmentController.GameBytes(accepted).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State)));}
        c.Client.Send("step");check("accepted-code-continues-after-build-failure",Score(c.Client.Reply)==oldScore+4);
        var retryGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State).ToArray();var retryImage=c.Client.Current.Image.ToArray();long retryEpoch=c.Client.Reply.SimEpoch;int retryPid=c.Client.Process.Id;
        w.SetSource(changed);w.Click(18);check("corrected-build-uses-fresh-candidate",c.Client.Process.Id!=retryPid&&c.Client.Reply.SimEpoch==retryEpoch+1&&DevelopmentOwner.SourceOf(c.Client.Current.State)==changed);
        check("corrected-build-retains-game-and-image",retryGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&retryImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(1);check("corrected-build-executes-new-code",Score(c.Client.Reply)==oldScore+6);w.Click(5);
        if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"console-game.png"),c.Client.Current.Image,256,256);
        // Reset recreates the initial lifetimes. A UI deletion shortcut must never target those revived handles.
        w.Click(8);var reset=c.Client.Current.State.ToArray();missingToken=false;try{w.Click(21);}catch(DevelopmentException e){missingToken=e.Message=="CONSOLE_NO_REMOVED_BODY";}
        check("reset-clears-deletion-shortcut-with-state-held",missingToken&&reset.AsSpan().SequenceEqual(c.Client.Current.State));
        c.Client.Send("restore",state:File.ReadAllBytes(Path.Combine(output,"user.devhost")));
        check("accepted-final-restore-after-ui-token-check",Score(c.Client.Reply)==oldScore+6);
        if(jointProfile&&legacySnapshot is not null)MutableCrossProfileRestoreSmoke(c,w,legacySnapshot,output,check);
    }
}
