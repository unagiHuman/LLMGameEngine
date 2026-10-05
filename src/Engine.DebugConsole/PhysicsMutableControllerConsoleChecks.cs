using Engine.Development;

namespace Engine.DebugConsole;

internal static partial class PhysicsDevelopmentProgram
{
    private static void ControllerSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,Action<string,bool> check)
    {
        check("controller-profile-and-support-ui",c.Client.Reply.Profile=="physics-mutable-controller-v1"&&w.ControllerSupportText.Contains("ground:"));
        w.Click(19);w.Click(4);w.Click(5);byte[] pending=c.Client.Current.State.ToArray();byte[] image=c.Client.Current.Image.ToArray();
        check("controller-fullhandle-input-target-pending",c.Client.Reply.Tick==0&&pending.Length>0);
        w.Click(1);w.Click(6);check("controller-pending-load-exact-state-image",pending.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(1);w.Click(7);check("controller-replay-one-numeric-clock",c.Client.Reply.Tick==1);
        System.Text.Json.JsonElement Inspect(string name)
        {using var json=System.Text.Json.JsonDocument.Parse(c.Client.Reply.Entities.SelectMany(e=>e.Fields).Single(f=>f.Name==name).Value);return json.RootElement.Clone();}
        bool staged=false;for(int i=0;i<384;i++){w.Click(19);w.Click(1);if(Inspect("Controller.supports").GetProperty("stepTarget").ValueKind!=System.Text.Json.JsonValueKind.Null){staged=true;break;}}
        check("controller-real-control-step-progress",staged);
        w.Click(5);pending=c.Client.Current.State.ToArray();image=c.Client.Current.Image.ToArray();w.Click(1);w.Click(6);
        check("controller-stage-load-full-state-image",pending.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        var target=Inspect("Controller.supports").GetProperty("stepTarget");string oldEntity=target.GetProperty("entity").GetString()!;uint oldId=target.GetProperty("id").GetUInt32();
        w.Click(36);w.Click(1);check("controller-delete-stage-reprobe",Inspect("Controller.supports").GetProperty("stepTarget").ValueKind==System.Text.Json.JsonValueKind.Null);
        w.NextSpawn("7b000000-0000-4000-8000-000000000401");w.Click(43);w.Click(1);
        var reused=Inspect("Controller.definitions").GetProperty("bodies").EnumerateArray().Single(b=>b.GetProperty("id").GetUInt32()==oldId);
        check("controller-reuse-id-new-owner",reused.GetProperty("entity").GetString()!=oldEntity);
        var staleHeld=c.Client.Current.State.ToArray();var staleImage=c.Client.Current.Image.ToArray();w.Click(42);
        check("controller-stale-fullhandle-refusal",c.Client.Reply.Status=="rejected"&&staleHeld.AsSpan().SequenceEqual(c.Client.Current.State)&&staleImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        long tick=c.Client.Reply.Tick;w.Click(38);w.Click(1);w.Click(37);w.Click(1);check("controller-mass-dimensions-cas-and-capture",c.Client.Reply.Tick==tick+2);
        w.NextSpawn("7b000000-0000-4000-8000-000000000301");w.Click(40);w.Click(1);
        check("controller-owned-mesh-visible",c.Client.Reply.Entities.Any(e=>e.Fields.Any(f=>f.Name=="physics-binding.kind"&&f.Value=="3")));
        if(c.Client.Current.Image.Length>0)
        {
        w.Click(37);var pendingCas=c.Client.Current.State.ToArray();var oldPixels=c.Client.Current.Image.ToArray();long epoch=c.Client.Reply.SimEpoch,revision=c.Client.Reply.Revision;
        string checkpoint=Path.Combine(c.Client.OutputDirectory,"last-checkpoint.devhost.pending");Directory.CreateDirectory(checkpoint);
        try{check("controller-late-checkpoint-candidate-refused",c.Client.Send("step").Status=="rejected");}finally{Directory.Delete(checkpoint);}
        check("controller-late-failure-full-state-image-retained",pendingCas.AsSpan().SequenceEqual(c.Client.Current.State)&&oldPixels.AsSpan().SequenceEqual(c.Client.Current.Image)&&c.Client.Reply.SimEpoch==epoch&&c.Client.Reply.Revision==revision);
        w.Click(1);check("controller-late-failure-retry-applied",!pendingCas.AsSpan().SequenceEqual(c.Client.Current.State));
        }
        const string note="7b000000-0000-4000-8000-000000000501";w.NextSpawn(note);w.Click(13);w.Click(1);
        w.SelectField(note,"ControllerLabel.name","可変支持😀");w.Click(12);w.SelectField(note,"ControllerLabel.enabled","false");w.Click(12);w.Click(17);w.Click(1);
        check("controller-generic-ecs-fields-rng",c.Client.Reply.Entities.Single(e=>e.Id==note).Fields.Single(f=>f.Name=="ControllerLabel.name").Value=="可変支持😀"&&c.Client.Reply.Entities.Single(e=>e.Id==note).Fields.Single(f=>f.Name=="ControllerLabel.enabled").Value=="false");
        w.SelectField(note,"ControllerLabel.name","held");w.Click(16);w.Click(1);check("controller-generic-component-remove",c.Client.Reply.Entities.Single(e=>e.Id==note).Fields.All(f=>f.Name!="ControllerLabel.name"));
        w.Click(15);w.Click(1);w.SelectField(note,"ControllerLabel.name","terrain");w.Click(14);w.Click(1);check("controller-generic-entity-destroy",c.Client.Reply.Entities.All(e=>e.Id!=note));
        var held=c.Client.Current.State.ToArray();byte[] bad=held.ToArray();bad[^1]^=1;
        check("controller-corrupt-load-refused",c.Client.Send("restore",state:bad).Status=="rejected"&&held.AsSpan().SequenceEqual(c.Client.Current.State));
        c.Client.Send("pause");held=c.Client.Current.State.ToArray();image=c.Client.Current.Image.ToArray();int priorPid=c.Client.Process.Id;w.Click(9);
        byte[] restartCandidate=File.ReadAllBytes(Path.Combine(output,"candidate-1.devhost"));
        check("controller-restart-new-pid-exact",c.Client.Process.Id!=priorPid&&restartCandidate.AsSpan().SequenceEqual(c.Client.Current.State)&&PhysicsDevelopmentController.GameBytes(held).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        string source=DevelopmentOwner.SourceOf(c.Client.Current.State),changed=source.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);
        check("controller-method-source-fixture",changed!=source);
        byte[] game=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);long score=Score(c.Client.Reply);int pid=c.Client.Process.Id;string mvid=c.Client.Reply.ModuleVersionId;
        w.SetSource(changed);if(c.Client.Reply.MethodSupported){c.Client.Send("pause");w.Click(11);}else w.Click(18);
        check("controller-reload-complete-game-held",game.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State)));
        check("controller-reload-runtime-semantics",c.Client.Reply.MethodSupported?c.Client.Process.Id==pid&&c.Client.Reply.ModuleVersionId==mvid:c.Client.Process.Id!=pid);
        w.Click(1);check("controller-real-new-logic",Score(c.Client.Reply)==score+2);w.Click(7);
        held=c.Client.Current.State.ToArray();pid=c.Client.Process.Id;
        check("controller-method-invalid-rejected",c.Client.Send("method",source:"invalid C#").Status=="rejected"&&held.AsSpan().SequenceEqual(c.Client.Current.State));
        try{c.Reload("invalid C#");check("controller-build-invalid-must-reject",false);}catch(DevelopmentException){check("controller-build-failure-old-runner-held",c.Client.Process.Id==pid&&!c.Client.Process.HasExited&&PhysicsDevelopmentController.GameBytes(held).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State)));}
        w.SetSource(changed);w.Click(18);w.Click(1);check("controller-corrected-build-retry",Score(c.Client.Reply)==score+4);
        w.Click(5);if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"console-game.png"),c.Client.Current.Image,256,256);
    }
}
