using System.Globalization;
using Engine.Development;

namespace Engine.DebugConsole;

internal static partial class PhysicsDevelopmentProgram
{
    private static string LargeField(DevelopmentReply reply,string name)=>reply.Entities.Single(e=>e.Name=="large/aggregate").Fields.Single(f=>f.Name==name).Value;
    private static long LargeNumber(DevelopmentReply reply,string name)=>long.Parse(LargeField(reply,name),CultureInfo.InvariantCulture);
    private static string[] LargeTarget(DevelopmentReply reply)
    {
        var selected=reply.Entities.Single(e=>e.Name!="large/aggregate");
        return [selected.Id,selected.Index.ToString(CultureInfo.InvariantCulture),selected.Generation.ToString(CultureInfo.InvariantCulture),selected.Fields.Single(f=>f.ComponentId=="50000000-0000-4000-8000-000000000001"&&f.FieldId=="51000000-0000-4000-8000-000000000001").Value];
    }
    private static void LargeMutableSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,Action<string,bool> check)
    {
        check("large-bounded-inspector",c.Client.Reply.Entities.Length==2&&LargeNumber(c.Client.Reply,"bodies")==4&&w.LargeSummary.Contains("backlog",StringComparison.Ordinal));
        check("large-visible-window",w.Handle!=0);
        w.Click(3);w.Click(4);w.Click(17);w.Click(5);byte[] pending=c.Client.Current.State.ToArray();
        check("large-reserved-split-before-tick",LargeNumber(c.Client.Reply,"reservedBodies")==640&&LargeNumber(c.Client.Reply,"backlog")==512);
        w.Click(1);check("large-split-first-tick",LargeNumber(c.Client.Reply,"bodies")==388&&LargeNumber(c.Client.Reply,"backlog")==256);
        w.Click(6);check("large-pending-load-fullbytes",pending.AsSpan().SequenceEqual(c.Client.Current.State));
        w.Click(1);w.Click(1);w.Click(7);check("large-split-replay-full-branch",LargeNumber(c.Client.Reply,"bodies")==644&&LargeNumber(c.Client.Reply,"backlog")==0&&c.Client.Reply.Entities.Length<=2);
        w.Click(19);string[] stale=LargeTarget(c.Client.Reply);w.Click(21);w.Click(1);
        check("large-selected-delete-full-lifetime",LargeNumber(c.Client.Reply,"bodies")==643&&LargeNumber(c.Client.Reply,"lastDestroyedEntities")==1);
        byte[] before=c.Client.Current.State.ToArray();var rejected=c.Client.Send("destroy",stale);
        check("large-stale-rejection-holds-complete-owner",rejected.Status=="rejected"&&rejected.Code=="LARGE_MUTABLE_GAME_LIFETIME"&&before.AsSpan().SequenceEqual(c.Client.Current.State));
        w.Click(19);w.Click(20);w.Click(17);int pid=c.Client.Process.Id;w.Click(9);
        check("large-pending-separate-process-restart",c.Client.Process.Id!=pid&&LargeNumber(c.Client.Reply,"pendingImpulses")==1);
        byte[] game=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);byte[] image=c.Client.Current.Image.ToArray();long epoch=c.Client.Reply.SimEpoch;
        string original=DevelopmentOwner.SourceOf(c.Client.Current.State);string changed=original.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);
        check("large-method-fixture-source",changed!=original&&c.Client.Reply.MethodSupported);
        w.SetSource(changed);c.Client.Send("pause");pid=c.Client.Process.Id;string mvid=c.Client.Reply.ModuleVersionId;w.Click(11);
        check("large-method-preserves-game-and-image",c.Client.Process.Id==pid&&c.Client.Reply.ModuleVersionId==mvid&&game.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image)&&c.Client.Reply.SimEpoch==epoch+1);
        long score=LargeNumber(c.Client.Reply,"score");w.Click(1);check("large-method-actual-score",LargeNumber(c.Client.Reply,"score")==score+2);
        before=c.Client.Current.State.ToArray();int acceptedPid=c.Client.Process.Id;var invalid=c.Client.Send("method",source:"invalid C#");
        check("large-failed-method-owner-held",invalid.Status=="rejected"&&before.AsSpan().SequenceEqual(c.Client.Current.State));
        byte[] corrupt=before.ToArray();corrupt[^1]^=1;invalid=c.Client.Send("restore",state:corrupt);
        check("large-failed-restore-owner-held",invalid.Status=="rejected"&&before.AsSpan().SequenceEqual(c.Client.Current.State));
        // One real failed compiler candidate and one corrected candidate exercise the existing process exchange.
        try{c.Reload("invalid C#");check("large-invalid-build-refused",false);}catch(DevelopmentException){check("large-failed-build-old-runner-held",c.Client.Process.Id==acceptedPid&&!c.Client.Process.HasExited&&PhysicsDevelopmentController.GameBytes(before).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State)));}
        game=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);image=c.Client.Current.Image.ToArray();epoch=c.Client.Reply.SimEpoch;
        w.SetSource(changed);w.Click(18);
        check("large-corrected-build-reload-fullbytes",c.Client.Process.Id!=acceptedPid&&c.Client.Reply.SimEpoch==epoch+1&&game.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(1);w.Click(5);check("large-after-candidate-step",LargeNumber(c.Client.Reply,"score")==score+4);
        long oldEpoch=LargeNumber(c.Client.Reply,"sceneEpoch"),oldTick=c.Client.Reply.Tick;
        w.Click(66);check("large-clear-scene-resets-physics-preserves-clock",LargeNumber(c.Client.Reply,"bodies")==1&&LargeNumber(c.Client.Reply,"physicsTick")==0&&c.Client.Reply.Tick==oldTick&&LargeNumber(c.Client.Reply,"sceneEpoch")==oldEpoch+1);
        w.Click(9);check("large-restart-adopts-saved-reset-count",LargeNumber(c.Client.Reply,"bodies")==1);
        if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"large-console.png"),c.Client.Current.Image,256,256);
        var operationFiles=Directory.GetFiles(output,"test*.ndjson",SearchOption.AllDirectories);check("large-test-logs-bounded",operationFiles.All(file=>new FileInfo(file).Length<=256*1024));
        File.WriteAllText(Path.Combine(output,"scope.txt"),"One small large-profile Win32 Console smoke with actual runner and optional Vulkan image; split FIFO, selected full lifetime, Save/Load/Replay, separate-process Restart, Method and candidate Build/Reload. Bounded Test logs. No 1000/4000 performance or previous full suites.");
    }
}
