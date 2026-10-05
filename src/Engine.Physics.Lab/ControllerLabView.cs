namespace Engine.Physics.Lab;

internal sealed partial class LabView
{
    private static string ControllerHud(LabSession s)
    {
        var owner=s.ControllerOwner;var session=owner.Session;var state=session.State;
        string Support(string label,Engine.Physics.Session.MutableControllerSupport? support)=>support is {} x
            ?$"{label} {x.Kind} {x.ColliderId} [{x.Handle.Index}:{x.Handle.Generation}]\r\n{x.Entity}\r\n{x.DefinitionSha256[..32]}\r\n{x.DefinitionSha256[32..]}" :label+" none";
        string stage=state.StepProgress is {} p?$"stage Tick {p.StartedTick} / target {p.TargetId}":"stage none";
        return $"Mutable Controller / 64Hz / Tick {session.Tick}\r\nActor [{session.ControllerHandle.Index}:{session.ControllerHandle.Generation}]\r\n{session.ControllerEntity}\r\n"+
            Support("Ground",session.Ground)+"\r\n"+Support("Step",session.StepTarget)+
            $"\r\nGrounded {state.Grounded} | stepped {state.Stepped}\r\nVertical raw {state.VerticalSpeedRaw}\r\nCarry raw {state.Carry.XRaw} | {stage}\r\nFIFO {session.PendingCount} | input {session.PendingInput is not null} | targets {session.PendingKinematicTargets.Length}\r\nTopology {owner.Game.LastStep?.TopologyChanged} | score {owner.Game.Score}\r\nMUTCTL15 / complete PHYLAB15";
    }
}
