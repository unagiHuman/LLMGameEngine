using System.Diagnostics;
using System.IO.Compression;
using System.Numerics;
using System.Buffers.Binary;
using System.Text;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using MeatVolumePrototype;

// MeatVolume check [report.txt] | soft [report.txt] [--quick] | shot <new folder> | bench <new folder> [--hidden] [--serial] [--old] | cost <new folder> | drive <new folder> | film <new folder> | look <new folder> | grill <new folder> | sizzle <new folder> | juicy <new folder> | sound <new file.wav> | frybench <new folder> | play     options: --grain 2, --speed 10, --mute
string mode = args.Length > 0 ? args[0] : "play"; double grain = .002; float speed = 10;
for (int n = 1; n < args.Length - 1; n++) if (args[n] == "--grain") grain = double.Parse(args[n + 1], System.Globalization.CultureInfo.InvariantCulture) / 1000;
for (int n = 1; n < args.Length - 1; n++) if (args[n] == "--speed") speed = float.Parse(args[n + 1], System.Globalization.CultureInfo.InvariantCulture);
if (mode == "soft") return SoftChecks.Run(args.Length > 1 && args[1][0] != '-' ? args[1] : null, args.Contains("--quick")) ? 0 : 1;
if (mode == "heat") return HeatChecks.Run(args.Length > 1 ? args[1] : null) ? 0 : 1;
if (mode == "sound") return SoundChecks.Run(args[1]) ? 0 : 1;
if (mode == "check") return MeatChecks.Run(args.Length > 1 ? args[1] : null) ? 0 : 1;

bool hidden = mode is "grill" or "sizzle" or "juicy" or "shot" or "look" or "drive" or "film" || args.Contains("--hidden");
string root = AppContext.BaseDirectory; while (!File.Exists(Path.Combine(root, "LLMGameEngine.slnx"))) root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException("repository root");
string home = Path.Combine(root, "artifacts/mac/meat-volume"), shaders = Path.Combine(home, "shaders");
string? output = mode is "grill" or "sizzle" or "juicy" or "frybench" or "shot" or "bench" or "drive" or "cost" or "film" or "look" ? Path.GetFullPath(args[1]) : null; if (output is not null) { if (Directory.Exists(output)) throw new IOException("Output exists: " + output); Directory.CreateDirectory(output); }

var (volume, surface) = MeatChecks.Make(MeatShapes.Size, grain, MeatShapes.Haunch); var soft = new MeatSoft(volume, surface) { Sleeps = !args.Contains("--old") }; var scene = new MeatScene(volume, surface, soft, args.Contains("--plain"));
string cook = Path.Combine(Path.GetTempPath(), "meat-cook-" + Environment.ProcessId);
using var cooker = new ShaderDevelopmentCooker(root, cook, Path.Combine(home, "cook-cache"));
var programs = MeatScene.Cook(cooker, args.Contains("--plain")); var standard = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment()).Package;
string S(string name) => Path.Combine(shaders, name);
var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"), S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json")) { MaterialPackage = standard, MaterialPrograms = programs };
var actions = new InputActionMap([new("exit", InputSource.Keyboard, "escape"), new("reset", InputSource.Keyboard, "r"), new("turn", InputSource.Keyboard, "f"), new("mute", InputSource.Keyboard, "m")]);
using var window = new GameWindow(actions, new("Meat: right-drag = cut | left-drag meat = pinch and lift | left-drag empty = look | wheel = zoom | F = turn over | M = sound off/on | R = new | Esc") { Visible = !hidden, Width = hidden ? 1920 : 1280, Height = hidden ? 1080 : 720 });
// Apple GPUs cannot blend smoke into 32-bit floating-point colour.
var renderer = new ForwardRenderer(paths, new RenderPipelineSettings(1920, 1080, 1920, 1080, Exposure: 1.35f, Contrast: 1.14f, Saturation: 1f, Fxaa: !args.Contains("--no-fxaa")) { HdrColor = RenderHdrColorFormat.Rgba16Float }, new RenderPipelineShaderPaths(S("effects.comp.spv")), gpuPresentation: true);
var presenter = mode == "cost" ? renderer.CreateWindowPresenter(window.Handle, RenderPresentMode.Immediate) : renderer.CreateWindowPresenter(window.Handle); int tick = 0; bool passed = true; float cooking = 0; (int Tick, Vector3 From, Vector3 Axis)? turning = null; MeatSound? sound = null;
try { if (mode == "shot") Shots(); else if (mode == "look") LookAtMeat(); else if (mode == "film") Film(); else if (mode is "grill" or "sizzle" or "juicy") Grill(); else if (mode == "frybench") FryBench(); else if (mode == "bench") Bench(); else if (mode == "cost") Cost(); else if (mode == "drive") passed = Drive(); else Play(); }
finally { sound?.Dispose(); presenter.Dispose(); renderer.Dispose(); if (Directory.Exists(cook)) Directory.Delete(cook, true); }
var left = renderer.Resources(); Console.WriteLine($"GPU resources left: {left.Live}"); return passed && left.Live == 0 ? 0 : 1;

void NewMeat() { (volume, surface) = MeatChecks.Make(MeatShapes.Size, grain, MeatShapes.Haunch); soft = new(volume, surface); var old = scene; scene = new(volume, surface, soft, args.Contains("--plain")) { Yaw = old.Yaw, Pitch = old.Pitch, Distance = old.Distance, Target = old.Target }; }
void Picture(string name) { scene.Move(); presenter.Present(scene.Frame(tick++, Shown()), true); Png(Path.Combine(output!, name + ".png"), presenter.CaptureDiagnosticRgba(), 1920, 1080); Console.WriteLine($"{name}: {soft.Pieces.Count} lumps"); }
(Vector3, Vector3, Vector3)? Shown() => soft.Knife is { } k ? (Vector3.Lerp(k.A, k.B, .5f) - Vector3.Normalize(k.B - k.A) * .12f, Vector3.Lerp(k.A, k.B, .5f) + Vector3.Normalize(k.B - k.A) * .12f, k.Travel) : null;
void Rest(int steps) { for (int n = 0; n < steps; n++) soft.Step(); }
void Look(float yaw, float pitch, float distance, Vector3 target) => (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (yaw, pitch, distance, target);
void Stroke(float place, int stopAt = 99) { int n = 0; soft.LiftBlade(); Vector3 half = new(0, 0, .13f), travel = Vector3.Normalize(new(.12f, -1, 0)), at = new(place - .0072f, scene.BoardTop + .115f, 0); for (; n < 41 && n < stopAt; n++, at += travel * .003f) { soft.Slice(at - half, at + half); soft.Knife = new(at - half, at + half, travel); soft.Step(); } if (n < stopAt) soft.LiftBlade(); scene.Refresh(all: true); }

void Shots()
{
    Rest(60); Picture("0-rest");
    Stroke(.075f, 26); Look(.55f, .38f, .42f, new(.06f, -.01f, 0)); Picture("1-cutting");
    NewMeat(); Rest(30); for (int k = 0; k < 6; k++) { Stroke(.085f - k * .0056f); Rest(20); if (k is 0 or 2) { Look(.65f, .45f, .55f, new(.05f, -.02f, 0)); Picture($"2-slice-{k + 1}"); } }
    Rest(120); Look(.65f, .5f, .60f, new(.04f, -.02f, 0)); Picture("3-fallen-far"); Look(1.0f, .42f, .26f, new(.10f, -.035f, .03f)); Picture("3-fallen-near"); Look(1.12f, .42f, .26f, new(.10f, -.035f, .03f)); Picture("3-fallen-near-turned");
    NewMeat(); Rest(20); Look(.35f, .22f, .75f, new(.0f, .06f, 0)); var end = surface.Patches.Values.SelectMany(p => p.Vertices).MaxBy(p => p.Position.X); soft.Grab(scene.Soft.At(end.Anchor), end.Anchor); var start = soft.Hand;
    for (int n = 0; n < 150; n++) { soft.MoveHand(start + new Vector3(-Math.Min(n * .0008f, .08f), Math.Min(n * .0022f, .22f), 0)); soft.Step(); if (n is 60) Picture("4-lifting"); }
    Picture("4-hanging"); soft.Release(); for (int n = 1; n <= 24; n++) { soft.Step(); if (n % 8 == 0) Picture($"4-falling-{n:D2}"); } Rest(100); Picture("4-landed");
}

// The same lump from near, middle and far, to compare with photographs.
void LookAtMeat()
{
    Rest(60); for (int k = 0; k < 2; k++) { Stroke(.085f - k * .014f); Rest(50); } Rest(60);
    Look(.62f, .42f, .50f, new(.055f, -.015f, 0)); Picture("middle"); Look(.95f, .55f, .24f, new(.10f, -.035f, .02f)); Picture("near-cut");
    Look(.10f, .50f, .26f, new(-.02f, .0f, .03f)); Picture("near-outside"); Look(.62f, .42f, 1.1f, new(.03f, -.02f, 0)); Picture("far");
}

// Four strokes in real time, 20 pictures a second, from a camera that does not move.
void Film()
{
    Rest(60); Look(.62f, .42f, .50f, new(.055f, -.015f, 0)); Vector3 half = new(0, 0, .13f), travel = Vector3.Normalize(new(.12f, -1, 0)), at = default; int step = 0;
    void Next() { soft.Step(); if (step++ % 3 != 0) return; scene.Refresh(); scene.Move(); presenter.Present(scene.Frame(tick++, Shown()), true); Png(Path.Combine(output!, $"{step / 3:D4}.png"), presenter.CaptureDiagnosticRgba(), 1920, 1080); }
    for (int n = 0; n < 20; n++) Next();
    for (int k = 0; k < 4; k++)
    {
        at = new(.082f - k * .0075f - .0072f, scene.BoardTop + .115f, 0); soft.LiftBlade();
        for (int n = 0; n < 41; n++) { soft.Slice(at - half, at + half); scene.Refresh(); soft.Knife = new(at - half, at + half, travel); at += travel * .003f; Next(); }
        soft.LiftBlade(); for (int n = 0; n < (k == 3 ? 110 : 34); n++) Next();
    }
}

// One thick slice: cut, carried to the hot plate, fried on both sides, cut open. Cooking time runs faster while it fries.
void Grill()
{
    // "sizzle" films the same meal as it is played, 30 half-size pictures a second, with its sound.
    int few = args.Contains("--few") ? 25 : 1; bool live = mode is "sizzle" or "juicy", close = mode == "juicy"; int step = 0, picture = 0; float seconds = 0; var heard = new List<short>(); scene.Filmed = live; if (live) sound = new(false); Rest(60); Look(.30f, .55f, .62f, new(.24f, -.03f, 0));
    void Next(float cooking = 1 / 60f, int every = 3) { if (live) (cooking, every) = (speed / 60, 2); soft.Step(); scene.Flow(MeatSoft.StepTime); if (sound is not null) { sound.Step(scene.Heat.Vents, MeatSoft.StepTime, scene.Juice.Boiling); heard.AddRange(sound.Take(MeatSound.Rate / 60)); } seconds += cooking; if (step % 6 == 0) { scene.Cook(seconds); seconds = 0; } if (step++ % every != 0) return; if (few > 1 && picture % few != 0) { picture++; if (picture % few == few - 1) scene.Juice.Spread(); return; } scene.Refresh(); scene.Move(); presenter.Present(scene.Frame(tick++, Shown()), true); var rgba = presenter.CaptureDiagnosticRgba(); string to = Path.Combine(output!, $"{picture++:D4}.png"); if (live) Png(to, Half(rgba, 1920, 1080), 960, 540); else Png(to, rgba, 1920, 1080); }
    void Cut(float place, float lean = .12f) { Vector3 half = new(0, 0, .13f), travel = Vector3.Normalize(new(lean, -1, 0)), at = new(place - .06f * lean, scene.BoardTop + .115f, 0); soft.LiftBlade(); for (int n = 0; n < 41; n++) { soft.Slice(at - half, at + half); scene.Refresh(); soft.Knife = new(at - half, at + half, travel); at += travel * .003f; Next(); } soft.LiftBlade(); }
    void Say(string what, int grain) => Console.WriteLine($"picture {picture}: {what}, cooked for {scene.Heat.Seconds:F0} s, middle {scene.Heat.Temperature[grain]:F0} degrees; " + string.Join(" | ", scene.Heat.Vents.Select(v => $"on the plate {v.Contact * 1e4f:F0} cm2, boiling {v.Boiling:F3} g/s, steaming {v.Steaming:F3} g/s, smoke {v.Smoke:F4}")) + $"; {scene.Smoke.Count} clouds, loudness {sound?.Loudness:F2}; {JuiceNow()}");
    Cut(.088f); for (int n = 0; n < 30; n++) Next(); Cut(.066f); for (int n = 0; n < 50; n++) Next();
    int anchor = volume.Index((int)((.077 - volume.Origin.X) / volume.H), volume.Ny / 2, volume.Nz / 2); Say("slice cut", anchor);
    if (!soft.GrabMiddle(anchor)) throw new InvalidOperationException("no slice"); var from = soft.Hand; Vector3 target = new(.425f, scene.BoardTop + .055f, 0); // stands or lies: it is laid down flat, cut face first
    var up = Vector3.Normalize(soft.At(anchor + 2) - soft.At(anchor - 2)); var axis = Vector3.Cross(up, Vector3.UnitY); var lay = axis.Length() < .05f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(Math.Clamp(up.Y, -1, 1)));
    for (int n = 0; n < 110; n++) { float a = Smooth(n / 35f), b = Smooth((n - 25) / 50f), c = Smooth((n - 75) / 30f); var at = Vector3.Lerp(from + new Vector3(0, .10f * a, 0), target + new Vector3(0, .05f, 0), b); at.Y -= c * .095f; soft.MoveHand(at); soft.TurnHand(Quaternion.Slerp(Quaternion.Identity, lay, b)); Next(); } soft.Release();
    for (int n = 0; n < 30; n++) Next(); Say("on the plate", anchor); if (close) Look(.42f, .40f, .205f, new(.425f, -.040f, .005f));
    for (int n = 0; n < (live ? 560 : 270); n++) { Next(.5f, 6); if (n % 60 == 10) Say("frying", anchor); } Say("before turning", anchor); TurnOver(); Say("turned", anchor); for (int n = 0; n < (live ? 360 : 270); n++) Next(.5f, 6); Say("second side done", anchor); TurnOver();
    for (int n = 0; n < 30; n++) Next(); if (close) Look(.42f, .46f, .215f, new(.435f, -.032f, 0)); else Look(.30f, .62f, .34f, new(.425f, -.04f, 0));
    float middle = soft.At(anchor).X; Vector3 span = new(0, 0, .13f), down = -Vector3.UnitY, edge = new(middle, scene.BoardTop + .06f, 0); soft.LiftBlade(); for (int n = 0; n < 30; n++) { soft.Slice(edge - span, edge + span); scene.Refresh(); soft.Knife = new(edge - span, edge + span, down); edge += down * .0022f; Next(); } soft.LiftBlade();
    var right = Enumerable.Range(0, volume.Piece.Length).Where(i => volume.Inside[i] && MathF.Abs(soft.At(i).Z) < .004f && soft.At(i).X > middle + .015f && soft.At(i).X < middle + .02f && soft.At(i).Y > scene.BoardTop - .001f).FirstOrDefault(-1); // pull the right half away and tip it to show the inside
    if (right >= 0 && soft.GrabMiddle(right)) { var start = soft.Hand; for (int n = 0; n < 70; n++) { float t = Smooth(n / 60f); soft.MoveHand(start + new Vector3(.035f * t, .035f * t, 0)); soft.TurnHand(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (close ? -1.25f : .9f) * t)); Next(); } }
    Say("opened", anchor); for (int n = 0; n < (close ? 130 : 40); n++) Next(); if (live) MeatSound.Wave(Path.Combine(output!, "sound.wav"), heard);
    void TurnOver() { if (!soft.GrabMiddle(anchor)) throw new InvalidOperationException("no slice"); var start = soft.Hand; for (int n = 0; n <= HeatChecks.Turning; n++) { var (to, turn) = HeatChecks.TurnAt(n, start, Vector3.UnitX); soft.MoveHand(to); soft.TurnHand(turn); Next(); } soft.Release(); for (int n = 0; n < 20; n++) Next(); }
}
string JuiceNow() { var j = scene.Juice; return $"juice {j.Received:F2} g = {j.Waiting:F2} below the skin + {j.Riding:F2} in {j.Count} beads ({j.Running} run) + {j.Plate.Grams:F2} on the plate + {j.Board.Grams:F2} on the board + {j.Plate.Boiled:F2} boiled + {j.Dried:F2} dried + {j.Lost:F2} lost; {j.Fallen} drops fell, pool {j.Plate.WetArea * 1e4:F0} cm2 boiling {j.Boiling:F3} g/s"; }
static byte[] Half(byte[] a, int w, int h) { var b = new byte[w * h]; for (int y = 0; y < h / 2; y++) for (int x = 0; x < w / 2; x++) for (int c = 0; c < 4; c++) { int i = (y * 2 * w + x * 2) * 4 + c; b[(y * w / 2 + x) * 4 + c] = (byte)((a[i] + a[i + 4] + a[i + w * 4] + a[i + w * 4 + 4] + 2) / 4); } return b; }
static float Smooth(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

void Bench()
{
    // Strokes at real speed. Every stage is timed; the meat moves in a second thread while the picture is presented.
    var rows = new List<(double Cut, double Step, double Shape, double Present, double Interval, int Lumps)>(); if (args.Contains("--serial")) Console.WriteLine("steps are not run beside the picture"); int lumps = 0, points = 0; Rest(20);
    long previous = Stopwatch.GetTimestamp(); var clock = Stopwatch.StartNew(); Vector3 half = new(0, 0, .13f), travel = Vector3.Normalize(new(.12f, -1, 0)), at = default; Task<double>? step = null;
    for (int frame = 0; frame < 1140 && window.IsOpen && clock.Elapsed.TotalSeconds < 45; frame++)
    {
        window.PumpEvents(); long t0 = Stopwatch.GetTimestamp(); double moved = step?.Result ?? 0; long t1 = Stopwatch.GetTimestamp(); int phase = frame % 75, k = frame / 75;
        if (k >= 12) { } // let the pile come to rest
        else if (phase == 0) { at = new(.085f - k * .0056f - .0072f, scene.BoardTop + .115f, 0); soft.LiftBlade(); }
        if (k >= 12) phase = 60; if (phase < 41) { soft.Slice(at - half, at + half); soft.Knife = new(at - half, at + half, travel); at += travel * .003f; scene.Refresh(); } else if (phase == 41) soft.LiftBlade();
        long t2 = Stopwatch.GetTimestamp(); scene.Move(); long t3 = Stopwatch.GetTimestamp(); var input = scene.Frame(tick++, Shown()) with { DepthPrepass = !args.Contains("--old") };
        step = Task.Run(() => { long s = Stopwatch.GetTimestamp(); soft.Step(); return Ms(s, Stopwatch.GetTimestamp()); }); if (args.Contains("--serial")) step.Wait();
        presenter.Present(input); long t4 = Stopwatch.GetTimestamp();
        if (frame >= 30) rows.Add((Ms(t1, t2), moved, Ms(t2, t3), Ms(t3, t4), Ms(previous, t0), k)); previous = t0; lumps = soft.Pieces.Count; points = (int)scene.UploadedVertices;
    }
    step?.Wait(); if (rows.Count < 300) { string stop = $"NOT MEASURED: only {rows.Count} usable frames in {clock.Elapsed.TotalSeconds:F0} s.\n"; Console.Write(stop); File.WriteAllText(Path.Combine(output!, "bench.txt"), stop); return; }
    var text = new StringBuilder($"{(hidden ? "hidden window" : "visible window")}, grain {grain * 1000} mm, {rows.Count} frames, {renderer.DeviceInfo.Name}, 1920x1080, finally {lumps} lumps, {soft.CellCount} cells, {points} drawn points\n");
    foreach (var (name, set) in new[] { ("strokes 1-4", rows.Where(r => r.Lumps < 4).ToArray()), ("strokes 5-8", rows.Where(r => r.Lumps is >= 4 and < 8).ToArray()), ("strokes 9-12", rows.Where(r => r.Lumps is >= 8 and < 12).ToArray()), ("2-4 s after", rows.Where(r => r.Lumps >= 13).TakeLast(120).ToArray()) })
    {
        if (set.Length == 0) continue; string Q(Func<(double Cut, double Step, double Shape, double Present, double Interval, int Lumps), double> f) { var v = set.Select(f).Order().ToArray(); return $"{v[v.Length / 2]:F2} / {v[(int)(v.Length * .95)]:F2} / {v[^1]:F2}"; }
        text.AppendLine($"{name} median / p95 / worst ms: cut {Q(r => r.Cut)} | motion {Q(r => r.Step)} | shape {Q(r => r.Shape)} | present {Q(r => r.Present)} | frame interval {Q(r => r.Interval)} | over 20 ms: {set.Count(r => r.Interval > 20)} of {set.Length}");
    }
    Console.Write(text); File.WriteAllText(Path.Combine(output!, "bench.txt"), text.ToString());
    static double Ms(long a, long b) => (b - a) * 1000.0 / Stopwatch.Frequency;
}

// What makes a picture dear? The same pile of twelve slices, drawn in short turns, so that other work on the machine hits every variant alike.
void Cost()
{
    Rest(20); for (int k = 0; k < 12; k++) { Stroke(.085f - k * .0056f); Rest(15); } Rest(60);
    scene.Move(); var names = new[] { "every mesh sent again", "no mesh changed", "a quarter sent again", "no change, all shaded", "no change, no meat" }; var times = names.Select(_ => new List<double>()).ToArray(); var clock = Stopwatch.StartNew();
    for (int round = 0; round < 12 && clock.Elapsed.TotalSeconds < 45; round++) for (int kind = 0; kind < names.Length; kind++) for (int n = 0; n < 14; n++)
    {
        window.PumpEvents(); if (kind is 0 or 2) scene.Move(kind == 2 ? 4 : 0); var input = scene.Frame(tick++, null, kind < 4) with { DepthPrepass = kind != 3 }; long a = Stopwatch.GetTimestamp(); presenter.Present(input); if (n >= 4) times[kind].Add(Stopwatch.GetElapsedTime(a).TotalMilliseconds);
    }
    var text = new StringBuilder($"{soft.Pieces.Count} lumps, {scene.UploadedVertices} points, {scene.MeshCount} meshes\n"); for (int k = 0; k < names.Length; k++) { var v = times[k].Order().ToArray(); text.AppendLine($"{names[k],-24} present p10 {v[v.Length / 10]:F2}, median {v[v.Length / 2]:F2}, p90 {v[v.Length * 9 / 10]:F2} ms ({v.Length} frames)"); }
    for (int kind = 3; kind < 6; kind++) { var sum = new Dictionary<string, List<double>>(); for (int n = 0; n < 12; n++) { var t = presenter.PresentWithTimings(scene.Frame(tick++, null, kind < 5) with { DepthPrepass = kind != 3 }); foreach (var q in t.Passes) { string id = q.PassId; if (!sum.TryGetValue(id, out var l)) sum[id] = l = []; l.Add(q.GpuMilliseconds ?? 0); } }
        text.AppendLine($"GPU passes, {(kind == 3 ? "all shaded" : kind == 4 ? "depth first" : "no meat")}: " + string.Join(", ", sum.Select(q => (q.Key, q.Value.Order().ElementAt(q.Value.Count / 2))).Where(q => q.Item2 > .05).Select(q => $"{q.Key} {q.Item2:F2}"))); }
    Console.Write(text); File.WriteAllText(Path.Combine(output!, "cost.txt"), text.ToString());
}

void StartTurning(Hand hand)
{
    if (turning is not null || hand.Holding || hand.Cutting || scene.Pick(hand.Last) is not { } under || !soft.GrabMiddle(under.Grain)) return;
    scene.Camera(); turning = (0, soft.Hand, Vector3.Normalize(Vector3.Cross(scene.Target - scene.Eye, Vector3.UnitY)));
}

// One sixtieth of a second for the meat, the turning and, ten times a second, the heat.
void Live()
{
    if (turning is { } t) { if (!soft.Holding || t.Tick > HeatChecks.Turning) { soft.Release(); turning = null; } else { var (to, turn) = HeatChecks.TurnAt(t.Tick, t.From, t.Axis); soft.MoveHand(to); soft.TurnHand(turn); turning = t with { Tick = t.Tick + 1 }; } }
    soft.Step(); scene.Flow(MeatSoft.StepTime); cooking += MeatSoft.StepTime; if (cooking > .0999f) { scene.Cook(cooking * speed); cooking = 0; }
}

// Three thick slices fry side by side while the picture is presented as in play.
void FryBench()
{
    var anchors = new List<int>(); for (int k = 0; k < 4; k++) { Stroke(.088f - k * .018f); Rest(20); if (k > 0) anchors.Add(volume.Index((int)((.088 - (k - .5) * .018 - volume.Origin.X) / volume.H), volume.Ny / 2, volume.Nz / 2)); }
    for (int k = 0; k < anchors.Count; k++)
    {
        int a = anchors[k]; if (!soft.GrabMiddle(a)) throw new InvalidOperationException("no slice"); var from = soft.Hand; var up = Vector3.Normalize(soft.At(a + 2) - soft.At(a - 2)); var axis = Vector3.Cross(up, Vector3.UnitY); var lay = axis.Length() < .05f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(Math.Clamp(up.Y, -1, 1)));
        for (int n = 0; n < 110; n++) { float b = Smooth((n - 25) / 50f); var at = Vector3.Lerp(from + new Vector3(0, .12f * Smooth(n / 35f), 0), new Vector3(.36f + .065f * k, scene.BoardTop + .105f, (k - 1) * .09f), b); at.Y -= .095f * Smooth((n - 75) / 30f); soft.MoveHand(at); soft.TurnHand(Quaternion.Slerp(Quaternion.Identity, lay, b)); soft.Step(); } soft.Release(); Rest(20);
    }
    sound = new(true, muted: true); scene.Refresh(all: true); Look(.30f, .55f, .62f, new(.24f, -.03f, 0)); var rows = new List<(double Move, double Shape, double Interval)>(); var build = new List<double>(); scene.ShowsJuice = !args.Contains("--dry"); long previous = Stopwatch.GetTimestamp(); Task<double>? step = null;
    for (int frame = 0; frame < 900 && window.IsOpen; frame++)
    {
        window.PumpEvents(); double moved = step?.Result ?? 0; long t0 = Stopwatch.GetTimestamp(); scene.Move(); double shape = Stopwatch.GetElapsedTime(t0).TotalMilliseconds; sound.Step(scene.Heat.Vents, 1 / 60f, scene.Juice.Boiling); long t1 = Stopwatch.GetTimestamp(); var input = scene.Frame(tick++, null); if (frame >= 60) build.Add(Stopwatch.GetElapsedTime(t1).TotalMilliseconds); step = Task.Run(() => { long s = Stopwatch.GetTimestamp(); Live(); return Stopwatch.GetElapsedTime(s).TotalMilliseconds; }); presenter.Present(input);
        long now = Stopwatch.GetTimestamp(); if (frame >= 60) rows.Add((moved, shape, (now - previous) * 1000.0 / Stopwatch.Frequency)); previous = now; if (args.Contains("--progress") && frame % 60 == 0) Console.WriteLine($"frame {frame}, {(rows.Count > 0 ? rows[^1].Interval : 0):F0} ms, collections {GC.CollectionCount(0)} {GC.CollectionCount(1)} {GC.CollectionCount(2)}, allocated {GC.GetTotalAllocatedBytes() >> 20} MB, live {GC.GetTotalMemory(false) >> 20} MB, film meshes {scene.FilmMeshes}, beads {scene.Juice.Count}");
    }
    step?.Wait(); var gpu = new StringBuilder(); foreach (var (smoke, wet) in new[] { (true, true), (false, true), (true, false), (false, false) })
    {
        scene.ShowsSmoke = smoke; scene.ShowsJuice = wet; var sum = new Dictionary<string, List<double>>(); for (int n = 0; n < 16; n++) { var t = presenter.PresentWithTimings(scene.Frame(tick++, null)); if (n >= 4) foreach (var q in t.Passes) { if (!sum.TryGetValue(q.PassId, out var l)) sum[q.PassId] = l = []; l.Add(q.GpuMilliseconds ?? 0); } }
        gpu.AppendLine($"GPU ms {(smoke ? "with" : "without")} smoke, {(wet ? "with" : "without")} juice: " + string.Join(", ", sum.Select(q => (q.Key, q.Value.Order().ElementAt(q.Value.Count / 2))).Where(q => q.Item2 > .05).Select(q => $"{q.Key} {q.Item2:F2}")));
    }
    scene.ShowsSmoke = scene.ShowsJuice = true; build.Sort(); string Q(Func<(double Move, double Shape, double Interval), double> f) { var v = rows.Select(f).Order().ToArray(); return $"{v[v.Length / 2]:F2} / {v[(int)(v.Length * .95)]:F2} / {v[^1]:F2}"; }
    string text = $"three slices frying, {scene.Heat.ActiveGrains} warm grains, {rows.Count} frames, cooked for {scene.Heat.Seconds:F0} s, middles {string.Join(" ", anchors.Select(a => scene.Heat.Temperature[a].ToString("F0")))} degrees\nmedian / p95 / worst ms: motion and heat {Q(r => r.Move)} | shape and colour {Q(r => r.Shape)} | gathering the picture {build[build.Count / 2]:F2} / {build[(int)(build.Count * .95)]:F2} / {build[^1]:F2} | frame interval {Q(r => r.Interval)} | over 20 ms: {rows.Count(r => r.Interval > 20)} of {rows.Count}\n{JuiceNow()}\n{scene.Smoke.Count} clouds; sound (muted): {sound.Status}\n{gpu}"; Console.Write(text); File.WriteAllText(Path.Combine(output!, "fry.txt"), text);
}

void Play()
{
    sound = new(true, args.Contains("--mute")); var hand = new Hand(); float wheel = 0; window.PresentationWheel += d => wheel += d; double owed = 0; scene.Distance = .85f; scene.Target = new(.17f, -.03f, 0); scene.Yaw = .30f; long last = Stopwatch.GetTimestamp(); Task? moving = null;
    while (window.IsOpen)
    {
        var input = window.PumpEvents(); var pointers = window.TakePointerEvents(); moving?.Wait(); if (!window.IsOpen || input["exit"].Pressed) break;
        if (input["reset"].Pressed) { NewMeat(); hand = new(); turning = null; cooking = 0; }
        if (input["mute"].Pressed) sound.Mute(!sound.Muted);
        if (hand.Holding || hand.Cutting) turning = null;
        if (input["turn"].Pressed) StartTurning(hand);
        if (wheel != 0) { scene.Distance = Math.Clamp(scene.Distance * MathF.Exp(-wheel * .0008f), .15f, 1.2f); wheel = 0; }
        foreach (var e in pointers) Pointer(hand, e.Kind, e.Button, new(e.Position.X / Math.Max(1, e.SurfaceWidth), e.Position.Y / Math.Max(1, e.SurfaceHeight)));
        Finish(hand); scene.Move(); var frame = scene.Frame(tick++, Shown());
        // The sound keeps up with the picture and plays on its own thread. The meat keeps real time; after a long pause it does not try to catch up.
        long now = Stopwatch.GetTimestamp(); owed = Math.Min(owed + Stopwatch.GetElapsedTime(last, now).TotalSeconds, 2.5 * MeatSoft.StepTime); last = now; int steps = 0; sound.Step(scene.Heat.Vents, 1 / 60f, scene.Juice.Boiling); while (owed >= MeatSoft.StepTime * .98) { owed -= MeatSoft.StepTime; steps++; }
        // Ten times a second the heat takes one step of cooking time. While a lump is turned over, the meat follows a fixed movement.
        moving = Task.Run(() =>
        {
            for (int n = 0; n < steps; n++) Live();
        }); presenter.Present(frame);
    }
    moving?.Wait();
}

void Pointer(Hand hand, PointerEventKind kind, PointerButton button, Vector2 at)
{
    if (kind == PointerEventKind.Down && button == PointerButton.Primary)
    {
        if (scene.Pick(at) is { } hit && soft.Grab(hit.Point, hit.Grain)) { hand.Holding = true; hand.Depth = Vector3.Dot(hit.Point - scene.Eye, Vector3.Normalize(scene.Target - scene.Eye)); } else hand.Looking = true;
    }
    else if (kind == PointerEventKind.Down && button == PointerButton.Secondary) { soft.LiftBlade(); hand.Cutting = true; hand.Edge = null; hand.Next = at; }
    else if (kind == PointerEventKind.Move)
    {
        if (hand.Cutting) hand.Next = at;
        else if (hand.Holding) { var (o, d) = scene.Ray(at); var to = o + d * (hand.Depth / Vector3.Dot(d, Vector3.Normalize(scene.Target - o))); to.Y = Math.Clamp(to.Y, scene.BoardTop, scene.BoardTop + .5f); soft.MoveHand(to); }
        else if (hand.Looking) { scene.Yaw -= (at.X - hand.Last.X) * 5; scene.Pitch = Math.Clamp(scene.Pitch + (at.Y - hand.Last.Y) * 3, -.02f, 1.45f); }
    }
    else if (kind is PointerEventKind.Up or PointerEventKind.Cancel or PointerEventKind.CancelAll) { Finish(hand); soft.Release(); soft.LiftBlade(); hand.Holding = hand.Looking = hand.Cutting = false; hand.Next = null; hand.Edge = null; }
    hand.Last = at;
}

// Many pointer moves can arrive in one frame; the blade makes one move for all of them.
void Finish(Hand hand)
{
    if (hand.Next is not { } at || !hand.Cutting) return; hand.Next = null; var (o, d) = scene.Ray(at); Vector3 a = o + d * Math.Max(.03f, scene.Distance - .3f), b = o + d * (scene.Distance + .3f);
    if (hand.Edge is { } from) { var travel = (a + b - from.A - from.B) / 2; if (travel.LengthSquared() < 1e-10f) return; soft.Slice(a, b); soft.Knife = new(a, b, Vector3.Normalize(travel)); scene.Refresh(); } else soft.Slice(a, b);
    hand.Edge = (a, b);
}

// Sends fixed pointer movements through the same code as play. It does not test the window's own mouse delivery.
bool Drive()
{
    var hand = new Hand(); bool all = true; var report = new StringBuilder(); Look(.35f, .45f, .60f, default); Rest(40); scene.Move();
    void Frame() { Finish(hand); scene.Move(); window.PumpEvents(); presenter.Present(scene.Frame(tick++, Shown())); Live(); }
    void Drag(PointerButton button, Vector2 a, Vector2 b, int frames, bool release = true)
    {
        Pointer(hand, PointerEventKind.Down, button, a); Frame(); for (int n = 1; n <= frames; n++) { for (int k = 3; k >= 0; k--) Pointer(hand, PointerEventKind.Move, button, Vector2.Lerp(a, b, (n - k / 4f) / frames)); Frame(); } if (release) Pointer(hand, PointerEventKind.Up, button, b);
    }
    void Say(string what, bool ok) { all &= ok; string line = $"{(ok ? "ok  " : "FAIL")} {what}"; report.AppendLine(line); Console.WriteLine(line); }
    Drag(PointerButton.Secondary, new(.66f, .05f), new(.60f, .97f), 40); for (int n = 0; n < 60; n++) Frame(); Say($"one stroke makes {soft.Pieces.Count} lumps", soft.Pieces.Count == 2); Picture("1-cut");
    Drag(PointerButton.Secondary, new(.61f, .05f), new(.55f, .97f), 12); for (int n = 0; n < 60; n++) Frame(); Say($"a fast second stroke makes {soft.Pieces.Count} lumps", soft.Pieces.Count == 3); Picture("2-second");
    float before = soft.Measure().Highest; Drag(PointerButton.Primary, new(.40f, .45f), new(.42f, .15f), 40, release: false); for (int n = 0; n < 20; n++) Frame(); var up = soft.Measure(); Say($"pinching lifts: held {soft.Holding}, highest point rose {(up.Highest - before) * 1000:F0} mm", soft.Holding && up.Highest > before + .04f); Picture("3-lifted");
    Pointer(hand, PointerEventKind.Up, PointerButton.Primary, new(.42f, .15f)); for (int n = 0; n < 120; n++) Frame(); var down = soft.Measure(); Say($"letting go drops it: highest point {(down.Highest - before) * 1000:F0} mm from before, fastest {down.Fastest * 1000:F0} mm/s, inverted cells {down.Inverted}", !soft.Holding && down.Highest < before + .03f && down.Inverted == 0); Picture("4-dropped");
    // The last slice cut goes to the plate by the same pinch, fries, and is turned over.
    Look(.30f, .55f, .85f, new(.17f, -.03f, 0)); scene.Move(); var lump = Enumerable.Range(0, volume.Piece.Length).Where(i => volume.Inside[i]).GroupBy(soft.PieceOf).OrderBy(g => g.Count()).First().ToArray(); int inside = lump[lump.Length / 2]; Vector3 mean = default; foreach (int i in lump) mean += soft.At(i) / lump.Length; var a0 = Screen(mean + new Vector3(0, .004f, 0)); var b0 = Screen(new(.42f, scene.BoardTop + .03f, 0));
    Drag(PointerButton.Primary, a0, new(a0.X, a0.Y - .22f), 30, release: false); Lead(new(a0.X, a0.Y - .22f), new(b0.X, b0.Y - .12f), 45); Lead(new(b0.X, b0.Y - .12f), b0, 30); Pointer(hand, PointerEventKind.Up, PointerButton.Primary, b0); for (int n = 0; n < 60; n++) Frame();
    float Hottest() => lump.Max(i => scene.Heat.Temperature[i]); bool on = soft.At(inside).X > .29f; for (int n = 0; n < 480; n++) { if (n % 60 == 0) Frame(); else Live(); } Say($"a slice carried to the plate fries: on the plate {on}, hottest grain {Hottest():F0} degrees", on && Hottest() > 80); Picture("5-frying");
    var way = soft.At(lump[^1]) - soft.At(lump[0]); int below = lump.MaxBy(i => scene.Heat.Brown[i]); float low = soft.At(below).Y; mean = default; foreach (int i in lump) mean += soft.At(i) / lump.Length; hand.Last = Screen(mean); StartTurning(hand); bool started = turning is not null; for (int n = 0; n < 150; n++) { scene.Move(); if (n % 5 == 0) presenter.Present(scene.Frame(tick++, Shown())); Live(); } Say($"F turns it over: started {started}, the browned side rose {(soft.At(below).Y - low) * 1000:F0} mm", started && turning is null && soft.At(below).Y > low + .001f); Picture("6-turned");
    void Lead(Vector2 a, Vector2 b, int frames) { for (int n = 1; n <= frames; n++) { Pointer(hand, PointerEventKind.Move, PointerButton.Primary, Vector2.Lerp(a, b, n / (float)frames)); Frame(); } }
    Vector2 Screen(Vector3 p) { var c = Vector4.Transform(new Vector4(p, 1), scene.Camera().ViewProjection); return new(c.X / c.W * .5f + .5f, c.Y / c.W * .5f + .5f); }
    float yaw = scene.Yaw; Drag(PointerButton.Primary, new(.03f, .05f), new(.18f, .10f), 10); Say("dragging empty space turns the view", scene.Yaw != yaw);
    File.WriteAllText(Path.Combine(output!, "drive.txt"), report.ToString()); return all;
}

static void Png(string path, byte[] rgba, int width, int height)
{
    using var file = File.Create(path); file.Write([137, 80, 78, 71, 13, 10, 26, 10]); byte[] header = new byte[13]; BinaryPrimitives.WriteInt32BigEndian(header, width); BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height); header[8] = 8; header[9] = 6; Part("IHDR", header);
    using var data = new MemoryStream(); using (var zip = new ZLibStream(data, CompressionLevel.Fastest, true)) for (int y = 0; y < height; y++) { zip.WriteByte(0); zip.Write(rgba.AsSpan(y * width * 4, width * 4)); }
    Part("IDAT", data.ToArray()); Part("IEND", []);
    void Part(string type, byte[] bytes)
    {
        byte[] name = Encoding.ASCII.GetBytes(type); Span<byte> word = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(word, bytes.Length); file.Write(word); file.Write(name); file.Write(bytes); uint crc = uint.MaxValue;
        foreach (byte b in name.Concat(bytes)) { crc ^= b; for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0); }
        BinaryPrimitives.WriteUInt32BigEndian(word, ~crc); file.Write(word);
    }
}

/// <summary>What the pointer is doing.</summary>
internal sealed class Hand { public bool Holding, Looking, Cutting; public float Depth; public Vector2 Last; public Vector2? Next; public (Vector3 A, Vector3 B)? Edge; }
