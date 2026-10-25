using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Samples.InputReplay;

if (args.Length is < 2 or > 3 || args[0] is not ("record" or "replay"))
    throw new ArgumentException("record <new-directory> | replay <input.json> <new-directory>");
bool replay = args[0] == "replay";
if (replay && args.Length != 3 || !replay && args.Length != 2) throw new ArgumentException("argument count");
string output = Path.GetFullPath(args[^1]); GameFormat.NewDirectory(output);
var game = new InputLogicGame();
var recording = replay ? InputRecording.Read(args[1]) : new InputRecording(InputLogicGame.Bindings);
recording.RequireBindings(InputLogicGame.Bindings);
if (!replay)
{
    var actions = new InputActionMap(InputLogicGame.Bindings);
    for (int frame = 1; frame <= 6; frame++)
    {
        if (frame == 1)
        {
            actions.Submit(new(InputSource.Keyboard, "keyboard0", "Key.D", 1));
            actions.Submit(new(InputSource.Keyboard, "keyboard0", "Space", 1));
            actions.Submit(new(InputSource.Keyboard, "keyboard0", "Space", 0));
            actions.Submit(new(InputSource.Mouse, "mouse0", "DeltaX", 23));
        }
        if (frame == 3) actions.Cancel();
        if (frame == 4) actions.Submit(new(InputSource.Gamepad, "pad0", "LeftX", -32768));
        if (frame == 5) actions.Submit(new(InputSource.Gamepad, "pad0", "LeftX", 0));
        if (frame == 6) actions.Submit(new(InputSource.Mouse, "mouse0", "DeltaX", -7));
        var snapshot = actions.TakeSnapshot();
        recording.Append(snapshot, 1f / 60f, surfaceWidth: 1280, surfaceHeight: 720);
        game.Step(snapshot);
    }
}
else
{
    var cursor = recording.CreatePlayback();
    while (cursor.TryRead(out var frame)) game.Step(frame!.Actions);
}
recording.Save(Path.Combine(output, "input.json"));
byte[] saved = game.World.Save(); File.WriteAllBytes(Path.Combine(output, "logic.bin"), saved);
long x = game.Player.Read(game.X), score = game.Player.Read(game.Score), look = game.Player.Read(game.LookTotal);
if (recording.Frames.Count == 6 && (x != Fix64.Scale || score != 1 || look != 16 * Fix64.Scale
    || game.Player.Read(game.HeldTicks) != 3 || game.Player.Read(game.Cancels) != 1)) throw new Exception("Demo continuation differs");
string report = $"mode={args[0]}\nframes={recording.Frames.Count}\nstateSha256={GameFormat.Hash(saved)}\ninputSha256={GameFormat.Hash(recording.ToUtf8())}\nxRaw={x}\nscore={score}\nlookRaw={look}\n";
File.WriteAllText(Path.Combine(output, "result.txt"), report); Console.Write(report);
