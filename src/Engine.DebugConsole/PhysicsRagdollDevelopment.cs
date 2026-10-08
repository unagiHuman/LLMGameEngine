using Engine.Development;

namespace Engine.DebugConsole;

internal sealed unsafe partial class PhysicsDevelopmentWindow
{
    private bool Ragdoll => controller.Client.Reply.Profile is "physics-ragdoll-v1" or "physics-ragdoll-mixed-v1" or "physics-ragdoll-mixed-converged-v1" or "physics-ragdoll-mixed-coupled-v1";
    private bool MixedRagdoll => controller.Client.Reply.Profile is "physics-ragdoll-mixed-v1" or "physics-ragdoll-mixed-converged-v1" or "physics-ragdoll-mixed-coupled-v1";
    private void RefreshRagdollControls()
    {
        var fields=controller.Client.Reply.Entities.SelectMany(e=>e.Fields).ToArray();
        string mode=fields.Single(f=>f.Name=="Ragdoll.mode").Value;
        string weight=fields.Single(f=>f.Name=="Ragdoll.recoveryWeightRaw").Value;
        NativeWindow.Enable(buttons[3],mode=="Animation"?1:0);NativeWindow.Enable(buttons[4],mode=="Physics"?1:0);
        foreach(int id in new[]{19,20})NativeWindow.Enable(buttons[id],mode=="Recovery"?1:0);
        NativeWindow.Enable(buttons[21],mode=="Recovery"&&weight=="4294967296"?1:0);
        if(MixedRagdoll)foreach(int id in new[]{13,14})NativeWindow.Enable(buttons[id],mode=="Physics"?1:0);
    }
    private void RagdollAction(int id)
    {
        var reply=id switch
        {
            3=>controller.Client.Send("ragdoll-physics"),4=>controller.Client.Send("ragdoll-recovery"),
            19=>controller.Client.Send("ragdoll-blend",["2147483648"]),20=>controller.Client.Send("ragdoll-blend",["4294967296"]),
            21=>controller.Client.Send("ragdoll-animation"),13 when MixedRagdoll=>controller.Client.Send("ragdoll-hit"),
            14 when MixedRagdoll=>controller.Client.Send("box-hit"),_=>throw new DevelopmentException("CONSOLE_RAGDOLL_ACTION")
        };
        if(reply.Status=="rejected")throw new DevelopmentException(reply.Code??"CONSOLE_RAGDOLL_REJECTED");
    }
    private void RagdollStep(int count=1)
    {
        var reply=controller.Client.Send("step",count==1?[]:[count.ToString(System.Globalization.CultureInfo.InvariantCulture)]);if(reply.Status!="rejected")return;
        controller.Client.Send("pause");throw new DevelopmentException(reply.Code??"CONSOLE_RAGDOLL_REJECTED");
    }
}

internal static partial class PhysicsDevelopmentProgram
{
    private static string RagdollField(DevelopmentReply reply,string name) => reply.Entities.SelectMany(e=>e.Fields).Single(f=>f.Name==name).Value;
    private static void RagdollSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,Action<string,bool> check)
    {
        check("ragdoll-ready-animation-bones15",c.Client.Reply.Entities.Length==16&&RagdollField(c.Client.Reply,"Ragdoll.mode")=="Animation");
        var initial=c.Client.Current.State.ToArray();w.Click(3);w.Click(1);
        check("ragdoll-control-enters-physics-one-tick",RagdollField(c.Client.Reply,"Ragdoll.mode")=="Physics"&&RagdollField(c.Client.Reply,"Ragdoll.physicsTick")=="1"&&c.Client.Reply.Tick==1);
        w.Click(5);var physics=c.Client.Current.State.ToArray();var image=c.Client.Current.Image.ToArray();w.Click(4);w.Click(19);
        check("ragdoll-control-recovery-half",RagdollField(c.Client.Reply,"Ragdoll.mode")=="Recovery"&&RagdollField(c.Client.Reply,"Ragdoll.recoveryWeightRaw")=="2147483648");
        var recovery=c.Client.Current.State.ToArray();w.Click(9);
        check("ragdoll-recovery-restart-exact",PhysicsDevelopmentController.GameBytes(recovery).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State)));
        w.Click(20);w.Click(21);check("ragdoll-controls-return-animation",RagdollField(c.Client.Reply,"Ragdoll.mode")=="Animation");
        w.Click(6);check("ragdoll-load-physics-full-state-and-image",physics.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(7);check("ragdoll-host-replay-exact",PhysicsDevelopmentController.GameBytes(physics).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State)));
        string source=DevelopmentOwner.SourceOf(c.Client.Current.State);string changed=source.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);
        if(!c.Client.Reply.MethodSupported)throw new DevelopmentException("RAGDOLL_CONSOLE_SMOKE_REQUIRES_CORECLR");
        int pid=c.Client.Process.Id;string mvid=c.Client.Reply.ModuleVersionId;var before=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);w.SetSource(changed);w.Click(11);
        check("ragdoll-method-reload-keeps-owner",c.Client.Process.Id==pid&&c.Client.Reply.ModuleVersionId==mvid&&before.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&c.Client.Reply.CodeResult?.Applied==true);
        w.Click(1);check("ragdoll-reloaded-code-score",RagdollField(c.Client.Reply,"RagdollScore.value")=="3"&&c.Client.Reply.Tick==2);
        int buildPid=c.Client.Process.Id;long buildEpoch=c.Client.Reply.SimEpoch;var buildGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);var buildImage=c.Client.Current.Image.ToArray();
        w.SetSource(changed);w.Click(18);
        check("ragdoll-build-reload-new-pid-preserves-game-image",c.Client.Process.Id!=buildPid&&c.Client.Reply.SimEpoch==buildEpoch+1&&DevelopmentOwner.SourceOf(c.Client.Current.State)==changed&&buildGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&buildImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(1);check("ragdoll-built-source-executes-after-reload",RagdollField(c.Client.Reply,"RagdollScore.value")=="5"&&c.Client.Reply.Tick==3);
        var accepted=c.Client.Current.State.ToArray();var acceptedImage=c.Client.Current.Image.ToArray();var failure=c.Client.Send("ragdoll-animation");check("ragdoll-invalid-mode-retains-owner-image",failure.Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State)&&acceptedImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        byte[] corrupt=accepted.ToArray();corrupt[^1]^=1;var rejected=c.Client.Send("restore",state:corrupt);check("ragdoll-corrupt-load-retains-owner",rejected.Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State));
        int oldPid=c.Client.Process.Id;var restartImage=c.Client.Current.Image.ToArray();w.Click(9);
        check("ragdoll-new-pid-restart-full-state-and-image",c.Client.Process.Id!=oldPid&&PhysicsDevelopmentController.GameBytes(accepted).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&restartImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"ragdoll-console.png"),c.Client.Current.Image,256,256);
        check("ragdoll-initial-state-remains-independent",!PhysicsDevelopmentController.GameBytes(initial).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State)));
    }
    private static void MixedRagdollSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,Action<string,bool> check)
    {
        long PhysicsTick()=>long.Parse(RagdollField(c.Client.Reply,"Ragdoll.physicsTick"),System.Globalization.CultureInfo.InvariantCulture);
        string profile=c.Client.Reply.Profile;
        check("ragdoll-mixed-ready-shared-world-jobs",(profile is "physics-ragdoll-mixed-v1" or "physics-ragdoll-mixed-converged-v1" or "physics-ragdoll-mixed-coupled-v1")&&c.Client.Reply.Entities.Length==19&&RagdollField(c.Client.Reply,"Ragdoll.mode")=="Animation"&&RagdollField(c.Client.Reply,"Mixed.workerCount")=="4");
        w.Click(3);w.Click(13);w.Click(14);w.Click(5);
        var pending=c.Client.Current.State.ToArray();var pendingImage=c.Client.Current.Image.ToArray();
        check("ragdoll-mixed-controls-queue-next-step-hits",RagdollField(c.Client.Reply,"Ragdoll.mode")=="Physics"&&RagdollField(c.Client.Reply,"Mixed.pendingImpulses")=="2"&&PhysicsTick()==0);
        int pendingPid=c.Client.Process.Id;w.Click(9);
        check("ragdoll-mixed-pending-restart-game-image-jobs",c.Client.Process.Id!=pendingPid&&c.Client.Reply.Profile==profile&&PhysicsDevelopmentController.GameBytes(pending).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&pendingImage.AsSpan().SequenceEqual(c.Client.Current.Image)&&RagdollField(c.Client.Reply,"Mixed.pendingImpulses")=="2"&&RagdollField(c.Client.Reply,"Mixed.workerCount")=="4");
        w.Click(1);w.Click(6);
        check("ragdoll-mixed-pending-load-exact",pending.AsSpan().SequenceEqual(c.Client.Current.State)&&pendingImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(22);w.Click(22);
        check("ragdoll-mixed-box-bone-contact-and-ecs-ticks",PhysicsTick()==64&&RagdollField(c.Client.Reply,"Mixed.ecsTick")=="64"&&RagdollField(c.Client.Reply,"Mixed.pendingImpulses")=="0"&&long.Parse(RagdollField(c.Client.Reply,"Mixed.boxContacts"),System.Globalization.CultureInfo.InvariantCulture)>0);
        w.Click(4);w.Click(19);w.Click(5);var recovery=c.Client.Current.State.ToArray();var recoveryImage=c.Client.Current.Image.ToArray();long recoveryTick=PhysicsTick();
        w.Click(1);check("ragdoll-mixed-recovery-keeps-shared-world-running",RagdollField(c.Client.Reply,"Ragdoll.mode")=="Recovery"&&RagdollField(c.Client.Reply,"Ragdoll.recoveryWeightRaw")=="2147483648"&&PhysicsTick()==recoveryTick+1&&RagdollField(c.Client.Reply,"Mixed.ecsTick")==PhysicsTick().ToString(System.Globalization.CultureInfo.InvariantCulture));
        w.Click(6);check("ragdoll-mixed-recovery-load-full-state-image",recovery.AsSpan().SequenceEqual(c.Client.Current.State)&&recoveryImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(20);w.Click(21);long animationTick=PhysicsTick();w.Click(1);
        check("ragdoll-mixed-animation-keeps-shared-world-running",RagdollField(c.Client.Reply,"Ragdoll.mode")=="Animation"&&PhysicsTick()==animationTick+1);
        var accepted=c.Client.Current.State.ToArray();var acceptedImage=c.Client.Current.Image.ToArray();var failure=c.Client.Send("box-hit");
        check("ragdoll-mixed-invalid-hit-retains-state-image",failure.Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State)&&acceptedImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        byte[] corrupt=accepted.ToArray();corrupt[^1]^=1;var rejected=c.Client.Send("restore",state:corrupt);
        check("ragdoll-mixed-corrupt-load-retains-owner",rejected.Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State));
        if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"ragdoll-mixed-console.png"),c.Client.Current.Image,256,256);
    }
}
