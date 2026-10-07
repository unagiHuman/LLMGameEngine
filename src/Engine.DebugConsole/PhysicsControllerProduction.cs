using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal sealed unsafe partial class PhysicsDevelopmentWindow
{
    private bool ProductionController=>controller.Client.Reply.Profile is "physics-controller-dynamic16-v1" or "physics-controller-joint18-v1" or "physics-controller-yaw17-v1";
    private bool ProductionYaw=>controller.Client.Reply.Profile=="physics-controller-yaw17-v1";
    private bool ProductionSceneEditing=>ProductionController&&PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply).TryGetProperty("sceneEditing",out var scene)&&scene.GetBoolean();
    private nint productionStatus;
    private void CreateProductionControllerControls()
    {
        productionStatus=Control("STATIC","",0x50000000,10,ProductionSceneEditing?958:745,1120,95,0);
        foreach(int id in new[]{12,13,14,15,16,17})NativeWindow.Enable(buttons[id],id==14&&ProductionSceneEditing?1:0);
        NativeWindow.Text(buttons[3],ProductionSceneEditing?"Spawn Sphere":"Jump");NativeWindow.Text(buttons[4],ProductionSceneEditing?"Spawn Box":"Clear Pending");
        NativeWindow.Enable(buttons[3],ProductionSceneEditing?1:0);
        NativeWindow.Text(buttons[19],ProductionYaw?"Yaw +90°":"Move right");
        NativeWindow.Text(buttons[20],ProductionYaw?"Yaw -90°":"Move left");
        NativeWindow.Text(buttons[21],"Clear Pending");
    }
    private void ProductionControllerAction(int id)
    {
        if(ProductionSceneEditing&&id is 3 or 4){SpawnBody(id==3?"Sphere":"Box");return;}
        if(id is 4 or 21){controller.Client.Send(ProductionYaw?"clear-target":"clear-input");if(ProductionSceneEditing)controller.Client.Send("clear-commands");return;}
        if(id is 19 or 20){controller.Client.Send(ProductionYaw?(id==19?"yaw-right":"yaw-left"):(id==19?"right":"left"));return;}
        if(id==3&&!ProductionYaw)
        {
            var state=PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply);var pending=state.GetProperty("pendingInput");
            string RawValue(string name)=>pending.ValueKind==JsonValueKind.Null?"0":Raw(pending.GetProperty(name).GetInt64());
            controller.Client.Send("input",[RawValue("translationXRaw"),RawValue("translationYRaw"),RawValue("translationZRaw"),"true"]);
        }
    }
    private void RefreshProductionController()
    {
        var state=PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply);
        string retention=state.TryGetProperty("history",out var history)?$" · History {history.GetString()} · replay Tick {state.GetProperty("historyStartTick").GetInt64()}..{state.GetProperty("tick").GetInt64()}":"";
        NativeWindow.Text(productionStatus,$"{state.GetProperty("profile").GetString()} · Stabilized {state.GetProperty("stabilized").GetBoolean()} · Log {controller.LogLevel.ToString().ToLowerInvariant()} · {(ProductionSceneEditing?"ECS UUID / full handle":"fixed presentation UUIDs")} · Tick {state.GetProperty("tick").GetInt64()}{retention}\r\n{state.GetProperty("controllerContract").GetString()}\r\nPending {state.GetProperty(ProductionYaw?"pendingTarget":"pendingInput").GetRawText()} · Ground {state.GetProperty("groundId").GetUInt32()} · Joints {state.GetProperty("joints").GetArrayLength()}");
    }
    internal string ProductionControllerText=>ReadText(productionStatus);
}

internal static partial class PhysicsDevelopmentProgram
{
    internal static JsonElement ProductionState(DevelopmentReply reply)
    {
        var field=reply.Entities.SelectMany(e=>e.Fields).Single(f=>f.Name=="Controller.state");
        if(field.Writable||field.Kind!="Json")throw new DevelopmentException("CONSOLE_CONTROLLER_INSPECT");
        DevelopmentFormat.StrictJson(DevelopmentFormat.Utf8.GetBytes(field.Value),DevelopmentWire.MaximumMetadataBytes);
        using var json=JsonDocument.Parse(field.Value);return json.RootElement.Clone();
    }
    private static void ProductionControllerSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,bool stabilized,Action<string,bool> check)
    {
        if(ProductionState(c.Client.Reply).TryGetProperty("sceneEditing",out var editable)&&editable.GetBoolean()){EditableProductionSmoke(c,w,output,stabilized,check);return;}
        bool yaw=c.Client.Reply.Profile=="physics-controller-yaw17-v1";string profile=c.Client.Reply.Profile;
        check("selected-profile-mode-inspect",ProductionState(c.Client.Reply).GetProperty("stabilized").GetBoolean()==stabilized&&w.ProductionControllerText.Contains("fixed presentation UUIDs",StringComparison.Ordinal));
        check("pose-and-state-read-only",c.Client.Reply.Entities.SelectMany(e=>e.Fields).All(f=>!f.Writable));
        w.Click(19);w.Click(5);var pending=c.Client.Current.State.ToArray();
        check("pending-input-saved",ProductionState(c.Client.Reply).GetProperty(yaw?"pendingTarget":"pendingInput").ValueKind==JsonValueKind.Object);
        w.Click(1);check("one-authoritative-tick",c.Client.Reply.Tick==1);
        w.Click(6);check("load-pending-exact",pending.AsSpan().SequenceEqual(c.Client.Current.State));
        w.Click(1);var stepped=c.Client.Current.State.ToArray();w.Click(7);check("complete-replay-exact",stepped.AsSpan().SequenceEqual(c.Client.Current.State));
        w.Click(21);check("clear-pending",ProductionState(c.Client.Reply).GetProperty(yaw?"pendingTarget":"pendingInput").ValueKind==JsonValueKind.Null);
        string source=DevelopmentOwner.SourceOf(c.Client.Current.State),changed=source.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);
        check("reload-source-actually-changed",changed!=source);
        c.Client.Send("pause");var beforeGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);var beforeImage=c.Client.Current.Image.ToArray();int pid=c.Client.Process.Id;long score=ProductionState(c.Client.Reply).GetProperty("score").GetInt64();
        w.SetSource(changed);w.Click(c.Client.Reply.MethodSupported?11:18);
        check("reload-profile-mode-game-image",c.Client.Reply.Profile==profile&&ProductionState(c.Client.Reply).GetProperty("stabilized").GetBoolean()==stabilized&&beforeGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&beforeImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        check("reload-process-boundary",c.Client.Reply.MethodSupported?c.Client.Process.Id==pid:c.Client.Process.Id!=pid);
        w.Click(1);check("accepted-new-logic-executes",ProductionState(c.Client.Reply).GetProperty("score").GetInt64()==score+2);w.Click(7);check("new-code-branch-replay",ProductionState(c.Client.Reply).GetProperty("score").GetInt64()==score+2);
        byte[] accepted=c.Client.Current.State.ToArray(),image=c.Client.Current.Image.ToArray(),corrupt=accepted.ToArray();corrupt[^1]^=1;
        check("failed-load-keeps-state-image",c.Client.Send("restore",state:corrupt).Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        check("failed-method-keeps-state-image",c.Client.Send("method",source:"invalid C#").Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        int oldPid=c.Client.Process.Id;w.Click(9);var restart=File.ReadAllBytes(Directory.GetFiles(output,"candidate-*.devhost").OrderBy(File.GetLastWriteTimeUtc).Last());check("exact-new-pid-restart",c.Client.Process.Id!=oldPid&&restart.AsSpan().SequenceEqual(c.Client.Current.State)&&PhysicsDevelopmentController.GameBytes(accepted).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(8);check("reset-preserves-selection",c.Client.Reply.Tick==0&&c.Client.Reply.Profile==profile&&ProductionState(c.Client.Reply).GetProperty("stabilized").GetBoolean()==stabilized);
        w.Click(5);
    }
}
