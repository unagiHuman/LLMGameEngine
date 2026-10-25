using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Simulation.Authoring;

namespace Samples.InputReplay;

// Game-owned rules and schema. The engine bridge does not know these names, fields or scoring rules.
public sealed class InputLogicGame
{
    public static InputActionBinding[] Bindings => [
        new("move.x", InputSource.Keyboard, "Key.D"),
        new("move.x", InputSource.Keyboard, "Key.A", Polarity: -1),
        new("move.x", InputSource.Gamepad, "LeftX", InputActionMode.Axis, -32768, 32767, 4096),
        new("決定", InputSource.Keyboard, "Space"),
        new("look.x", InputSource.Mouse, "DeltaX", InputActionMode.Delta, -1_000_000, 1_000_000)];
    public readonly LogicWorld World;
    public LogicActor Player { get; private set; }
    public LogicInputActions Inputs { get; private set; }
    public readonly LogicField<long> Move, Look, Clicks, X, Score, LookTotal, HeldTicks, Cancels;
    public readonly LogicField<bool> Confirm, Active, Released, Cancelled;
    public InputLogicGame()
    {
        var controls = new LogicState("replay.controls");
        Move = controls.Int64("move", unit: "q32.32", minimum: -Fix64.Scale, maximum: Fix64.Scale);
        Look = controls.Int64("look", unit: "q32.32"); Clicks = controls.Int64("clicks", minimum: 0, maximum: 4096);
        Confirm = controls.Boolean("confirm"); Active = controls.Boolean("active");
        Released = controls.Boolean("released"); Cancelled = controls.Boolean("cancelled");
        var game = new LogicState("replay.game");
        X = game.Int64("x", unit: "q32.32"); Score = game.Int64("score"); LookTotal = game.Int64("look-total", unit: "q32.32");
        HeldTicks = game.Int64("held-ticks"); Cancels = game.Int64("cancels");
        World = new LogicRecipe(controls, game).Use("player", new LogicRule(
            new("replay.player", 1, reads: [controls, game], writes: [game]), frame =>
            {
                foreach (var actor in frame.Query(controls, game))
                {
                    actor.Write(X, checked(actor.Read(X) + actor.Read(Move)));
                    actor.Write(Score, checked(actor.Read(Score) + (actor.Read(Confirm) ? 1 : 0) + actor.Read(Clicks)));
                    actor.Write(LookTotal, checked(actor.Read(LookTotal) + actor.Read(Look)));
                    if (actor.Read(Active)) actor.Write(HeldTicks, checked(actor.Read(HeldTicks) + 1));
                    if (actor.Read(Cancelled)) actor.Write(Cancels, checked(actor.Read(Cancels) + 1));
                }
            })).Build(seed: 123);
        Player = World.Spawn("player", "Replay Player", controls.Create(), game.Create()); Inputs = Bind();
    }
    private LogicInputActions Bind() => new LogicInputActions(World)
        .BindRaw("move.x", Player, Move).BindRaw("look.x", Player, Look)
        .BindBoolean("決定", Player, Confirm, InputActionSignal.Pressed)
        .BindBoolean("move.x", Player, Active).BindBoolean("move.x", Player, Released, InputActionSignal.Released)
        .BindBoolean("move.x", Player, Cancelled, InputActionSignal.Cancelled)
        .BindPointerCount(PointerInteractionKind.Click, Player, Clicks, e => e.Target.ObjectId == 7);
    public void Restore(byte[] saved)
    {
        World.Restore(saved); Player = World.Resolve("player"); Inputs = Bind();
    }
    public void Step(InputActionSnapshot actions, IReadOnlyList<PointerInteractionEvent>? pointers = null)
        => World.Step(Inputs.CreateInput(actions, pointers));
}
