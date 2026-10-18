using System.Numerics;
using Engine.Rendering;

namespace Samples.LanternTrail;

public sealed class TrailSession : CodeGameSession
{
    public TrailGame Game { get; }
    public TrailScene Scene { get; }
    public TrailLook Look { get; private set; } = TrailLook.Day;
    public override string GameId => "lantern-trail";
    public override string Title => "LANTERN TRAIL";
    public override string Description => "3つの灯りを集めて、奥の門をひらこう。";
    public override string[] AppearanceNames=>["昼を試す","夜を試す"];
    public override float[] AppearanceTint(int index){var tint=(index==0?TrailLook.Day:TrailLook.Night).Tint;return [tint.X,tint.Y,tint.Z,1];}
    public override int SaveSchema => 2;
    protected override ForwardCamera InputCamera => TrailScene.Camera(Look,CloseCamera);
    public override Vector3 PlayerPosition { get { var p=Game.Capture().Get("player");return new(p.Read(Game.State.X)/1000f,0,p.Read(Game.State.Z)/1000f); } }
    public TrailSession(string sourceHash,bool dash=true) { Game=new(dash);Scene = new(Game.State, sourceHash); }
    public override void Tick(int x, int z, bool dash) => Game.Step(new(x, z, dash));
    protected override void Direction(int x, int z, bool dash) => Game.StepDirection(x,z,dash);
    public override void SetLook(int night) => Look = night == 0 ? TrailLook.Day : TrailLook.Night;
    public override string Save() => Convert.ToBase64String(Game.World.Save());
    public override void Restore(string text) => Game.World.Restore(Convert.FromBase64String(text));
    public override string State()
    {
        var snapshot = Game.Capture(); var p = snapshot.Get("player"); var progress = snapshot.Get("progress");
        return $"{{\"tick\":{snapshot.Tick},\"x\":{p.Read(Game.State.X)},\"z\":{p.Read(Game.State.Z)},\"count\":{progress.Read(Game.State.Count)},\"open\":{progress.Read(Game.State.Open).ToString().ToLowerInvariant()},\"won\":{progress.Read(Game.State.Won).ToString().ToLowerInvariant()}}}";
    }
    public override ForwardFrameInput Render() => Scene.Bind(Game.Capture(),Look,Game.World.Save(),CloseCamera).ToForwardFrameInput();
    public override RenderAuthoringPlan Plan(bool portable) => portable?TrailLook.BuildPortablePlan(Look):TrailLook.BuildPlan(RenderFeatureBindings.Empty.With(TrailLook.Input,Look));
}

public static class CodeGameCatalog
{
    public static CodeGameSession Create(string id,string sourceHash,bool dash=true) => id switch
    {
        "lantern-trail" => new TrailSession(sourceHash,dash),
        "clockwork-crossing" => new ClockworkSession(sourceHash),
        "river-spear" => new RiverSpearSession(sourceHash),
        _ => throw new ArgumentException("GAME_ID_UNKNOWN: "+id)
    };
}
