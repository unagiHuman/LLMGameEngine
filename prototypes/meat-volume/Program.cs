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
using PointerSample = Engine.Gameplay.PointerSample;

/// <summary>The whole program. On the Mac <c>Main.cs</c> calls it; on an iPhone <c>ios/App.cs</c> runs it beside the screen's own thread.</summary>
internal static class MeatProgram
{
/// <summary>What the player chose to do next, instead of leaving.</summary>
public static string? Next;
    /// <summary>The stage was chosen on the first page, so leaving it leads back there.</summary>
    public static bool Chosen;
    public static MeatTour? Tour { get; set; }
    /// <summary>A short knock against the hand that holds the device, 0 to 1 strong; nothing on a desk.</summary>
    public static Action<float>? Tap { get; set; }
public static int Run(string[] args)
{
// MeatVolume check [report.txt] | soft [report.txt] [--quick] | pace | shot <new folder> | bench <new folder> [--hidden] [--serial] [--old] | cost <new folder> | drive <new folder> | film <new folder> | look <new folder> | grill <new folder> | sizzle <new folder> | juicy <new folder> | eat <new folder> | meal [report.txt] | sound <new file.wav> | frybench <new folder> | smoke <new folder> | play     options: --grain 2, --speed 10, --mute
string mode = args.Length > 0 ? args[0] : "menu"; bool choosing = mode == "menu", begun = !choosing, asking = false; int tool = 0, parting = -1, walk = 0, sheeted = 0; string? photo = null; if (choosing) { mode = "camp"; Chosen = true; } /* the restaurant lies open behind the choice */ double grain = .002; float speed = 10;
for (int n = 1; n < args.Length - 1; n++) if (args[n] == "--grain") grain = double.Parse(args[n + 1], System.Globalization.CultureInfo.InvariantCulture) / 1000;
for (int n = 1; n < args.Length - 1; n++) if (args[n] == "--speed") speed = float.Parse(args[n + 1], System.Globalization.CultureInfo.InvariantCulture);
if (mode == "piles") { MeatWobble.Piles([("before", 5000, 0, 0, 0, 1, new(.05f, .15f)), ("now", 9000, 8.5f, 8, 3, .45f, new(.05f, .15f))]); return 0; }
if (mode == "wobble") { MeatWobble.Run([.. args.Skip(1).Select(a => a.Split(',')).Select(a => (float.Parse(a[0]) * 1000, float.Parse(a[1]) / 1000, a.Length > 2 ? float.Parse(a[2]) : 0)).DefaultIfEmpty((9000, .012f, 8.5f))]); return 0; }
if (mode == "soft") return SoftChecks.Run(args.Length > 1 && args[1][0] != '-' ? args[1] : null, args.Contains("--quick")) ? 0 : 1;
if (mode == "heat") return HeatChecks.Run(args.Length > 1 ? args[1] : null) ? 0 : 1;
if (mode == "fire") return FireChecks.Run(args.Length > 1 ? args[1] : null) ? 0 : 1;
if (mode == "kindle") return KindleChecks.Run(args.Length > 1 ? args[1] : null) ? 0 : 1;
#if !IOS
if (mode == "meal") return MealChecks.Run(args.Length > 1 ? args[1] : null) ? 0 : 1;
#endif
if (mode == "sound") return SoundChecks.Run(args[1]) ? 0 : 1;
if (mode == "pace") return Pace.Run(args.Contains("--long")) ? 0 : 1;
if (mode == "bone") return LegChecks.Run(args.Length > 1 && args[1].Contains('.') ? args[1] : null, args.SkipWhile(a => a != "--part").Skip(1).FirstOrDefault()) ? 0 : 1;
if (mode == "check") return MeatChecks.Run(args.Length > 1 ? args[1] : null) ? 0 : 1;

bool hidden = mode is "grill" or "sizzle" or "juicy" or "eat" or "campfire" or "drip" or "spark" or "shot" or "look" or "drive" or "knife" or "peel" or "skinning" or "film" or "jiggle" or "smoke" or "leg" || mode is "nightcheck" or "campcheck" && !args.Contains("--visible") || mode == "butcher" && !args.Contains("--window") || args.Contains("--hidden");
#if !IOS
string root = AppContext.BaseDirectory; while (!File.Exists(Path.Combine(root, "LLMGameEngine.slnx"))) root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException("repository root");
string home = Path.Combine(root, "artifacts/mac/meat-volume"), shaders = Path.Combine(home, "shaders");
#else
string shaders = Path.Combine(Engine.Platform.Ios.IosGameHost.BundleDirectory, "shaders");
#endif
string? output = mode is "grill" or "sizzle" or "juicy" or "eat" or "campfire" or "drip" or "spark" or "frybench" or "smoke" or "shot" or "bench" or "drive" or "knife" or "peel" or "skinning" or "nightcheck" or "campcheck" or "cost" or "film" or "jiggle" or "look" or "leg" or "butcher" ? Path.GetFullPath(args[1]) : null; if (output is not null) { if (Directory.Exists(output)) throw new IOException("Output exists: " + output); Directory.CreateDirectory(output); }

bool evening = mode is "night" or "nightcheck" or "pack", free = mode is "camp" or "campcheck"; /* free: meat, knife, sticks and a burning fire, and nobody who says what to do */ bool furred = evening || args.Contains("--hide") || mode == "skinning", skinned = furred || args.Contains("--skin") || mode == "peel"; bool kindle = evening || args.Contains("--kindle") || mode == "spark", fire = kindle || free || args.Contains("--fire") || mode is "campfire" or "drip", spitted = (evening || free) && !args.Contains("--grate"), byHand = spitted && !args.Contains("--spit") /* --spit: the older skewer over two forked sticks */, leg = evening || free || args.Contains("--leg") || mode is "leg" or "butcher"; (Vector3, Vector3, Vector3)? flat = null; MeatSkin.Lay = !args.Contains("--straight"); // hair drawn as before, only to compare
(MeatVolume, MeatSurface) Raw() => free ? MeatChecks.MakePortions(grain) : leg ? MeatChecks.MakeLeg(grain) : MeatChecks.Make(MeatShapes.Size, grain, MeatShapes.Haunch);
if (args.Contains("--one")) MeatScene.Sticks = 1; MeatScene.Net = args.Contains("--net"); var (volume, surface) = Raw(); var soft = args.Contains("--before") ? new MeatSoft(volume, surface) { Shear = 5000, Quiet = 0, Tack = 0, Hangs = 0, ThinStiff = 1 } : new MeatSoft(volume, surface) { Sleeps = !args.Contains("--old") }; var scene = new MeatScene(volume, surface, soft, args.Contains("--plain"), skinned, furred, fire, kindle, spitted, byHand, free);
#if IOS
var (programs, standard) = MeatPack.Read(Path.Combine(Engine.Platform.Ios.IosGameHost.BundleDirectory, "meat", MeatStage.Materials(fire, leg)));
#else
string cook = Path.Combine(Path.GetTempPath(), "meat-cook-" + Environment.ProcessId);
using var cooker = new ShaderDevelopmentCooker(root, cook, Path.Combine(home, "cook-cache"), ShaderCookReflectionEncoding.CompilerJson, new ShaderCookCacheBudget(1 << 20, 32L << 20, 64L << 20, 2048L << 20, 32, 2048)); // three sets of materials: a full store keeps nothing new, and then every start compiles for a minute
var programs = MeatScene.Cook(cooker, args.Contains("--plain"), furred, fire, leg); var standard = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment()).Package;
if (mode == "pack") { foreach (var (hot, boned) in new[] { (true, true), (true, false), (false, false) }) { string own = Path.Combine(args[1], MeatStage.Materials(hot, boned)); var set = boned ? programs : MeatScene.Cook(cooker, false, false, hot, boned); MeatPack.Write(own, set, standard); MeatPack.Read(own); Console.WriteLine($"PACK {own}: {set.Programs.Count} programs"); } Directory.Delete(cook, true); return 0; } // for an iPhone, which cannot compile shaders
#endif
string S(string name) => Path.Combine(shaders, name);
var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"), S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json")) { MaterialPackage = standard, MaterialPrograms = programs, OverlayShaders = new(S("ui-overlay.vert.spv"), S("ui-overlay.frag.spv")) };
var actions = new InputActionMap([new("exit", InputSource.Keyboard, "escape"), new("reset", InputSource.Keyboard, "r"), new("turn", InputSource.Keyboard, "f"), new("mute", InputSource.Keyboard, "m"), new("eat", InputSource.Keyboard, "space"), new("finish", InputSource.Keyboard, "enter"), new("camp", InputSource.Keyboard, "t"), new("shallower", InputSource.Keyboard, "q"), new("deeper", InputSource.Keyboard, "e")]);
#if IOS
using var window = new MeatVolumePrototype.Ios.PhoneWindow(actions);
#else
using var window = new GameWindow(actions, new(Chosen || evening || free ? "ワイルドクッキング" : "Meat: right-drag = cut | Q / E = shallower / deeper blade | left-drag meat = pinch and lift | left-drag empty = look | wheel = zoom | F = turn over | Space = bite | Enter = finish the meal | T = fire / leg | M = sound off/on | R = new | Esc") { Visible = !hidden, Width = hidden ? 1920 : 1280, Height = hidden ? 1080 : 720 });
#endif
// Apple GPUs cannot blend smoke into 32-bit floating-point colour.
int fine = Array.IndexOf(args, "--fine") is >= 0 and var given ? int.Parse(args[given + 1]) : 1920; // how many points across the scene is drawn with; the words shrink with it
var tones = new RenderPipelineSettings(fine, fine * 9 / 16, fine, fine * 9 / 16, Exposure: 1.35f, Contrast: 1.14f, Saturation: 1f, Fxaa: !args.Contains("--no-fxaa")) { HdrColor = RenderHdrColorFormat.Rgba16Float }; var finish = new RenderPipelineShaderPaths(S("effects.comp.spv"));
var renderer = fine == 1920 ? new ForwardRenderer(paths, tones, finish, gpuPresentation: true) : ForwardRenderer.CreateWindowPipeline(paths, tones, finish);
var presenter = mode == "cost" || args.Contains("--immediate") ? renderer.CreateWindowPresenter(window.Handle, RenderPresentMode.Immediate) : renderer.CreateWindowPresenter(window.Handle);
#if IOS
presenter.PreserveOutputAspect(); window.Parking = () => presenter.EndPresent();
#endif
int tick = 0, fallen = 0; bool passed = true; string hinted = ""; float shiftedFrom = 0; int quiet = 0; bool leaving = false, edible = false, reading = false; int leaf = 0; var book = mode is "night" or "nightcheck" ? new MeatBook(mode == "night" ? MeatBook.Home : Path.Combine(output!, "book")) : mode is "camp" or "campcheck" ? new MeatBook(mode == "camp" ? MeatBook.Home + "-camp" : Path.Combine(output!, "book")) : null; MeatBook.Page? written = null; (bool, bool, int) wasServing = default; string mark = ""; bool wasNear = false; (int Tick, Vector3 From)? stow = null; Vector2 pointed = new(.5f, .5f); float Mouth = free ? .93f : .86f; bool potHint = false, plateHint = false; var sent = new List<(MeatLarder.Thing Thing, Vector3 To, bool Pot, int Since)>(); float cooking = 0; (int Tick, Vector3 From, Vector3 Axis)? turning = null; MeatSound? sound = null; var meal = new MeatMeal(volume, soft, scene.Heat); var words = new MeatWords(); MeatNight? night = null; (float At, (float Yaw, float Pitch, float Distance, Vector3 Target) From)? glide = null; MeatNight.Aim aimed = MeatNight.Aim.Title; bool wasAway = false; string bite = "肉"; bool armed = false, helping = false; (int Grain, Vector3 At, Vector2 Off, float Lift, Vector3 From, int Settling)? held = null; (float Yaw, float Pitch, float Distance, Vector3 Target) glideTo = default; bool nearer = false; HashSet<int> aside = []; MeatLine? line = null; (Vector2 A, Vector2 B)? shown = null; (MeatSpit Of, int At)? drawn = null; bool grating = false, plating = false, elsewhere = false; int laid = -1; (MeatSpit? Stick, int Grain, (float Yaw, float Pitch, float Distance, Vector3 Target) Back)? roasting = null; bool learnt = false; List<MeatLine.Lump> lumps = []; int taken = -99, hovered = -1; (int Tick, MeatLine At, bool[] Chosen, (int Grain, Vector3 By)[] Apart)? chop = null; List<double> falling = []; const int Plate = -2, Kettle = -3, Grate = -4; const float turned = .28f; /* the blade leans a little, so that its side can be seen */ const float Above2 = 1.28f; /* nearly straight down: 73 degrees, so that the side of the blade and the cut face are seen */ const int reach = 4, fall = 24, open = 14; (float Yaw, float Pitch, float Distance, Vector3 Target)? before = null; List<double> shaping = []; Hand? playing = null; bool finger = OperatingSystem.IsIOS() || args.Contains("--finger"); /* no pointer is seen before it presses, and it hides what lies below it */ (string Title, string Words, string Detail, int Stars)? said = null; int saidAt = 0, chewed = 0;
MeatGauge? gauge = null; bool salting = false; float dosed = 0; bool potting = false; (bool Pot, string Title, string[] Lines, int Stars, int At, bool Eating, MeatBook.Page Page, MeatGuest.Dish Of, string Reply)? served = null; int guests = 0, curtain = -1000; var guest = MeatGuest.All[0]; bool pictured = false; int slipped = -1; (Vector3 To, bool Close)? settling = null;
string[] Tools = ["つかむ", "切る", "裏返す", "食べる"];
(float Yaw, float Pitch, float Distance, Vector3 Target) Wide = (.08f, .86f, 1.27f, new(.15f, -.10f, .230f)); // the whole camp
try { if (mode == "shot") Shots(); else if (mode == "look") LookAtMeat(); else if (mode == "leg") LookAtLeg(); else if (mode == "butcher") Butcher(); else if (mode == "film") Film(); else if (mode == "jiggle") Jiggle(); else if (mode is "grill" or "sizzle" or "juicy" or "eat" or "campfire" or "drip" or "spark") Grill(); else if (mode is "frybench" or "smoke") FryBench(); else if (mode == "bench") Bench(); else if (mode == "cost") Cost(); else if (mode == "drive") passed = Drive(); else if (mode == "knife") passed = Knife(); else if (mode is "peel" or "skinning") passed = Peel(); else if (mode == "nightcheck") passed = NightCheck(); else if (mode == "campcheck") passed = CampCheck(); else Play(); }
finally { sound?.Dispose(); presenter.Dispose(); renderer.Dispose();
#if !IOS
    if (Directory.Exists(cook)) Directory.Delete(cook, true);
#endif
}
var left = renderer.Resources(); Console.WriteLine($"GPU resources left: {left.Live}"); return passed && left.Live == 0 ? 0 : 1;

void NewMeat(bool wood = false) { (volume, surface) = Raw(); soft = new(volume, surface); var old = scene; scene = new(volume, surface, soft, args.Contains("--plain"), skinned, furred, fire, wood || old.Kindle is { Active: true }, spitted, byHand, free) { InTurns = old.InTurns, Yaw = old.Yaw, Pitch = old.Pitch, Distance = old.Distance, Target = old.Target }; meal = new(volume, soft, scene.Heat) { Spits = scene.Spits }; said = null; }
// The picture just shown, always 1920 by 1080.
byte[] Taken()
{
    var all = presenter.CaptureDiagnosticRgba(); if (fine == 1920) return all; int high = fine * 9 / 16; var big = new byte[1920 * 1080 * 4]; float step = fine / 1920f;
    Parallel.For(0, 1080, y => { for (int x = 0; x < 1920; x++) { float u = Math.Clamp((x + .5f) * step - .5f, 0, fine - 1.01f), v = Math.Clamp((y + .5f) * step - .5f, 0, high - 1.01f); int i = (int)u, j = (int)v, at = (j * fine + i) * 4; float a = u - i, b = v - j; for (int k = 0; k < 4; k++) big[(y * 1920 + x) * 4 + k] = (byte)((all[at + k] * (1 - a) + all[at + 4 + k] * a) * (1 - b) + (all[at + fine * 4 + k] * (1 - a) + all[at + fine * 4 + 4 + k] * a) * b + .5f); } });
    return big;
}
void Picture(string name) { scene.Move(); presenter.Present(scene.Frame(tick++, Shown()), true); Png(Path.Combine(output!, name + ".png"), Taken(), 1920, 1080); Console.WriteLine($"{name}: {soft.Pieces.Count} lumps"); }
(Vector3, Vector3, Vector3)? Shown() => flat ?? scene.Skin?.Blade ?? (soft.Knife is { } k ? Vector3.Distance(k.A, k.B) < .2f ? (k.B - Vector3.Normalize(k.B - k.A) * Math.Min(.16f, scene.Distance * .5f), k.B, k.Travel) : (Vector3.Lerp(k.A, k.B, .5f) - Vector3.Normalize(k.B - k.A) * .12f, Vector3.Lerp(k.A, k.B, .5f) + Vector3.Normalize(k.B - k.A) * .12f, k.Travel) : Idle());
// The knife while it does not cut: in the hand before the eye, or lying on the rock, or beside the plate.
(Vector3, Vector3, Vector3)? Idle()
{
    if (night is null && !free || scene.Dish is null) return null; if (!(free ? armed : night!.Armed)) return Lying();
    if (chop is { } c) return Blade(c); if (line is { } drawing) return Waiting(drawing); if (Lesson() is { } show && Vector2.Distance(show.From, show.To) > .004f) return Waiting(new(show.From, show.To, []));
    if (before is not null) return null;  var (eye, way) = scene.Ray(free && finger ? new(.80f, .84f) : pointed); var right = Vector3.Normalize(Vector3.Cross(way, Vector3.UnitY)); var up = Vector3.Cross(right, way);
    var tip = eye + way * (scene.Distance * .80f); var back = Vector3.Normalize(right * .80f + up * .42f - way * .30f); return (tip + back * .13f, tip, -Vector3.Normalize(up - back * Vector3.Dot(up, back)));
}
(Vector3 A, Vector3 B, Vector3 Along) Lying()
{
    bool plate = night?.Serving == true; var (a, b, y) = plate ? (new Vector2(.115f, .612f), new Vector2(-.030f, .648f), scene.Dish!.Base) : (new Vector2(.245f, -.150f), new Vector2(.105f, -.215f), scene.BoardTop); Vector3 from = new(a.X, y + .007f, a.Y), to = new(b.X, y + .002f, b.Y); return (from, to, Vector3.Normalize(Vector3.Cross(Vector3.UnitY, to - from)));
}
// Whether the pointer is at the knife that lies there, or at the place it was taken from; meat before it comes first.
bool AtKnife(Vector2 at)
{
    if (!free && night is not { Playing: true, Lighting: false, Near: false, Tasting: false } || scene.Dish is null || Under(at).Kind != What.Nothing) return false; var k = Lying(); var wide = new Vector2(16f / 9, 1); Vector2 a = Screen(k.A) * wide, b = Screen(k.B) * wide, p = at * wide, d = b - a;
    return Vector2.Distance(p, a + d * Math.Clamp(Vector2.Dot(p - a, d) / d.LengthSquared(), 0, 1)) < (free ? .045f : .030f);
}
// How far from the steel or the handle, in heights of the picture.
float ToKnife(Vector2 at) { var k = Lying(); var wide = new Vector2(16f / 9, 1); Vector2 a = Screen(k.A) * wide, b = Screen(k.B) * wide, p = at * wide, d = b - a; return Math.Max(0, Vector2.Distance(p, a + d * Math.Clamp(Vector2.Dot(p - a, d) / d.LengthSquared(), 0, 1)) - .018f); }
void Rest(int steps) { for (int n = 0; n < steps; n++) soft.Step(); }
void Look(float yaw, float pitch, float distance, Vector3 target) => (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (yaw, pitch, distance, target);
void Stroke(float place, int stopAt = 99) { int n = 0; soft.LiftBlade(); Vector3 half = new(0, 0, .13f), travel = Vector3.Normalize(new(.12f, -1, 0)), at = new(place - .0072f, scene.BoardTop + .115f, 0); for (; n < 41 && n < stopAt; n++, at += travel * .003f) { soft.Slice(at - half, at + half); soft.Knife = new(at - half, at + half, travel); soft.Step(); } if (n < stopAt) soft.LiftBlade(); scene.Refresh(all: true); }

// For the benches: the call without its waiting for the GPU, the waiting, and whether the picture was handed over beside the last one. --hash compares pictures instead of times.
(double Work, double Wait, bool Beside) Show(ForwardFrameInput frame, List<string> hashes)
{
    bool overlap = !args.Contains("--wait"), hash = args.Contains("--hash") && tick % 30 == 0; long from = Stopwatch.GetTimestamp(); double before = presenter.InspectFramePacing().OwnerFenceWaitMilliseconds; if (overlap) presenter.BeginPresent(frame); else presenter.Present(frame, hash);
    double all = Stopwatch.GetElapsedTime(from).TotalMilliseconds; var pacing = presenter.InspectFramePacing(); double wait = pacing.OwnerFenceWaitMilliseconds - before;
    if (hash) { if (overlap) presenter.EndPresent(true); hashes.Add($"{tick} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Taken()))[..16]}"); }
    return (all - wait, wait, overlap && pacing.FallbackReason is null);
}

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

// The leg whole, from above, from the side and from near, to compare with photographs of a hindquarter.
void LookAtLeg()
{
    Console.WriteLine($"{volume.GrainCount} grains, {soft.CellCount} cells, {volume.GrainCount * 8e-9 * 1060:F2} kg, lattice {volume.Nx} x {volume.Ny} x {volume.Nz}, bone {Enumerable.Range(0, volume.Inside.Length).Count(volume.IsBone)}; " + string.Join(", ", Enumerable.Range(1, 6).Select(n => $"{MeatLeg.Names[n]} {volume.Kind!.Count(k => k == n) * 8e-6 * 1060:F0} g")));
    Rest(60); Look(0, 1.35f, .62f, default); Picture("above"); Look(.35f, .45f, .62f, default); Picture("play"); Look(.9f, .35f, .40f, new(.12f, -.01f, 0)); Picture("hip"); Look(-.6f, .5f, .32f, new(-.12f, -.01f, 0)); Picture("shank");
}

// The leg taken apart: a muscle opened by hand, the knife along the bone, turned over, the meat off. 30 half-size pictures a second.
void Butcher()
{
    int step = 0, picture = 0, few = args.Contains("--few") ? 20 : 1; bool timed = args.Contains("--window"); var log = new List<string>(); scene.Filmed = !timed; scene.InTurns = timed; Rest(60); Look(.10f, .85f, .62f, new(-.005f, -.01f, .01f));
    var hides = new List<double>();
    // With --window the same work is shown in a window as in play, one step to a picture, and timed instead of filmed.
    var rows = new List<(double Interval, double Hand, double Shape, double Gather, double Present, double Wait, double Soft, double Skin)>(); var stages = new List<string>(); long shownAt = 0;
    static double Ms(long a, long b) => (b - a) * 1000.0 / Stopwatch.Frequency;
    void Timed()
    {
        window.PumpEvents(); if (!window.IsOpen) throw new OperationCanceledException("The window was closed."); long t0 = Stopwatch.GetTimestamp(); scene.Refresh(); if (soft.Part() > 0) scene.Refresh(); long t1 = Stopwatch.GetTimestamp(); scene.Ready(); var gathered = new ManualResetEventSlim(); double a = 0, b = 0;
        var moving = Task.Run(() => { long s = Stopwatch.GetTimestamp(); soft.Step(); a = Ms(s, Stopwatch.GetTimestamp()); gathered.Wait(); s = Stopwatch.GetTimestamp(); scene.Skin?.Step(); b = Ms(s, Stopwatch.GetTimestamp()); scene.Flow(MeatSoft.StepTime); cooking += MeatSoft.StepTime; if (cooking > .0999f) { scene.Cook(cooking); cooking = 0; } });
        scene.Follow(); long t2 = Stopwatch.GetTimestamp(); var frame = scene.Frame(tick++, Shown()); long t3 = Stopwatch.GetTimestamp(); gathered.Set(); var shown = Show(frame, []); moving.Wait(); long now = Stopwatch.GetTimestamp();
        if (shownAt != 0) rows.Add((Ms(shownAt, now), Ms(shownAt, t1), Ms(t1, t2), Ms(t2, t3), shown.Work, shown.Wait, a, b)); shownAt = now; if (rows.Count > 0 && rows[^1] is { Interval: > 20 } r && args.Contains("--slow")) Console.WriteLine($"  slow {rows.Count}: {r.Interval:F1} ms = hand and cut {r.Hand:F1}, shape {r.Shape:F1}, gather {r.Gather:F1}, present {r.Present:F1}, meat {r.Soft:F1}, hide {r.Skin:F1}; collections {GC.CollectionCount(0)} {GC.CollectionCount(1)} {GC.CollectionCount(2)}, pause so far {GC.GetTotalPauseDuration().TotalMilliseconds:F0} ms");
    }
    void Report(string what)
    {
        string Q(Func<(double Interval, double Hand, double Shape, double Gather, double Present, double Wait, double Soft, double Skin), double> f) { var v = rows.Select(f).Order().ToArray(); return $"{v[v.Length / 2]:F1}/{v[v.Length * 95 / 100]:F1}"; }
        if (rows.Count > 0) stages.Add($"{what}: {rows.Count} frames, interval {Q(r => r.Interval)}/{rows.Max(r => r.Interval):F1} ms, over 20 ms {rows.Count(r => r.Interval > 20)} | hand and cut {Q(r => r.Hand)} | shape {Q(r => r.Shape)} | gather {Q(r => r.Gather)} | present {Q(r => r.Present)} | wait {Q(r => r.Wait)} | meat {Q(r => r.Soft)} | hide {Q(r => r.Skin)}"); if (rows.Count > 0) Console.WriteLine(stages[^1]); rows.Clear(); shownAt = 0; File.WriteAllLines(Path.Combine(output!, "window.txt"), stages);
    }
    void Next() { if (timed) { Timed(); return; } scene.Refresh(); if (soft.Part() > 0) scene.Refresh(); soft.Step(); scene.Skin?.Step(); scene.Flow(MeatSoft.StepTime); if (step++ % 2 != 0) return; if (picture++ % few != 0) return; scene.Move(); presenter.Present(scene.Frame(tick++, Shown()), true); if (scene.Skin is { } worn) hides.Add(worn.PeltTime); Png(Path.Combine(output!, $"{picture - 1:D4}.png"), Half(Taken(), 1920, 1080), 960, 540); }
    void Note(string what) { if (timed) { Report(what); return; } string line = $"picture {picture}: {what}; {string.Join(" ", soft.Pieces)} grains, {volume.CutLinks} links parted"; if (scene.Skin is { Fur: true } coat) { var (hairs, fold, layer) = coat.Poking(); line += $"; hairs through the leather {fold} at folds and {layer} between layers, of {hairs}, hide made in {hides.Order().ElementAtOrDefault(hides.Count / 2):F1} ms, p95 {hides.Order().ElementAtOrDefault(hides.Count * 95 / 100):F1}"; hides.Clear(); var (sides, middle, fast) = coat.Tangled(); line += $"; {sides} sides through the leather, free points move {middle * 1000:F1} mm/s, one in twenty {fast * 1000:F0}, {coat.Dozing} of {coat.Free} asleep, step {coat.StepTime:F2} ms"; } log.Add(line); Console.WriteLine(line); }
    void Wait(int n) { while (n-- > 0) Next(); }
    void Pull(int kind, Vector3 near, Vector3 by, int steps, int hold) { int grain = LegChecks.Skin(volume, surface, kind, near); if (!soft.Grab(soft.At(grain), grain)) throw new InvalidOperationException("no hold"); var from = soft.Hand; for (int n = 1; n <= steps + hold; n++) { soft.MoveHand(from + by * Smooth(n / (float)steps)); Next(); } }
    // The hide: one cut along the leg, then each half is drawn over its side while the blade works below it.
    void Hide()
    {
        var skin = scene.Skin!; Vector3 Over(float x, float z) => new(x, .20f, z); Vector3 At(float x, float z) => new(x, -.01f, z); soft.Braced = true; Vector3 a = Over(.18f, -.004f), b = At(.18f, -.004f); for (int n = 1; n <= 80; n++) { var p = .18f - .37f * n / 80; Vector3 c = Over(p, -.004f), d = At(p, -.004f); skin.Cut(a, b, c, d); (a, b) = (c, d); soft.Knife = new(c, new(p, .035f, -.004f), -Vector3.UnitX); Next(); } soft.LiftBlade(); Wait(10); Note($"hide scored, {skin.Measure().Sheets.Count} sheets");
        foreach (int side in new[] { 1, -1 })
        {
            var hem = skin.Rim(new(.02f, .05f, -.004f + .006f * side)); var way = Vector3.Normalize(hem + new Vector3(0, 0, .004f * side) - scene.Eye); if (skin.Grab(scene.Eye, way, 9) is null) { Note("no hold on the hide"); continue; } var from = skin.Hand; Vector3[] path = [from, new(.02f, .095f, .05f * side), new(.02f, .10f, .11f * side), new(.02f, .06f, .19f * side), new(.02f, .03f, .225f * side)]; const int all = 260;
            for (int n = 1; n <= all; n++)
            {
                float t = Math.Min(1, n / (all * .85f)) * (path.Length - 1); int k = Math.Min((int)t, path.Length - 2); skin.MoveHand(Vector3.Lerp(path[k], path[k + 1], t - k)); float u = n / (float)all, z = side * (.008f + .095f * u), x = .16f * MathF.Sin(n * .21f), y = .05f; for (; y > -.05f && MeatLeg.Outer(new(x, y, z)) > 0; y -= .002f) { }
                var lies = new Vector3(0, -.3f, side); if (n > 25) { skin.Slide(new(x, y, z), Vector3.Normalize(lies), Vector3.UnitX, .045f); flat = (new(x + .13f, y + .012f, z), new(x - .03f, y + .002f, z), Vector3.UnitZ * side); } Next();
            }
            flat = null; Note($"one side drawn off, {skin.Free} of {skin.Points} points free"); skin.Release(); Wait(30);
        }
        soft.Braced = false;
    }
    void Turn() { int bone = LegChecks.Skin(volume, surface, MeatLeg.Bone, new(.17f, 0, 0)); if (!soft.GrabMiddle(bone)) throw new InvalidOperationException("no leg"); var from = soft.Hand; for (int n = 0; n <= HeatChecks.Turning; n++) { var (to, turn) = HeatChecks.TurnAt(n, from, Vector3.UnitX); soft.MoveHand(to); soft.TurnHand(turn); Next(); } soft.Release(); Wait(40); }
    Wait(30); Note("whole"); if (scene.Skin is not null) { Hide(); Note("hide off"); }
    if (args.Contains("--hands"))
    {
        // No knife: three muscles drawn off one after the other and laid beside the leg.
        void Off(int kind, Vector3 near, params Vector3[] way)
        {
            int grain = LegChecks.Skin(volume, surface, kind, near); if (!soft.Grab(soft.At(grain), grain)) { Note($"no hold on {MeatLeg.Names[kind]}"); return; } var from = soft.Hand; Vector3 was = default;
            foreach (var by in way) { for (int n = 1; n <= 110; n++) { soft.MoveHand(from + Vector3.Lerp(was, by, Smooth(n / 110f))); Next(); } was = by; } Wait(20); Note($"{MeatLeg.Names[kind]}, off the bone {soft.PieceOf(grain) != soft.PieceOf(LegChecks.BoneGrain(volume))}"); soft.Release(); Wait(40);
        }
        Look(.05f, .95f, .80f, new(-.005f, -.01f, .015f)); Off(4, new(.01f, .03f, .07f), new(-.02f, .06f, .10f), new(-.13f, .02f, .11f)); Off(1, new(.03f, .04f, -.05f), new(0, .05f, -.06f), new(.03f, -.005f, -.075f)); Off(2, new(.02f, .06f, .02f), new(.02f, .11f, .06f), new(.09f, -.01f, .15f));
        Wait(40); if (timed) { Report("at rest"); Wait(180); Report("left alone"); var sum = new Dictionary<string, List<double>>(); presenter.EndPresent(); for (int n = 0; n < 16; n++) { var t = presenter.PresentWithTimings(scene.Frame(tick++, null)); if (n >= 4) foreach (var q in t.Passes) { if (!sum.TryGetValue(q.PassId, out var l)) sum[q.PassId] = l = []; l.Add(q.GpuMilliseconds ?? 0); } } stages.Add("GPU ms: " + string.Join(", ", sum.Select(q => (q.Key, q.Value.Order().ElementAt(q.Value.Count / 2))).Where(q => q.Item2 > .05).Select(q => $"{q.Key} {q.Item2:F2}"))); Console.WriteLine(stages[^1]); File.WriteAllLines(Path.Combine(output!, "window.txt"), stages); return; } File.WriteAllLines(Path.Combine(output!, "butcher.txt"), log); return;
    }
    Pull(4, new(.01f, .02f, .08f), new(0, .05f, .09f), 90, 30); Note("eye of round drawn off"); soft.Release(); Wait(30);
    LegChecks.Trace(soft, LegChecks.Ways[0], 110, Next, false); Note("knife before the bone"); Wait(15); LegChecks.Trace(soft, LegChecks.Ways[1], 110, Next, false); Note("knife behind the bone"); Wait(15); if (args.Contains("--short")) { Wait(45); File.WriteAllLines(Path.Combine(output!, "butcher.txt"), log); return; }
    LegChecks.Trace(soft, LegChecks.Ways[2], 90, Next, false); Wait(5); LegChecks.Trace(soft, LegChecks.Ways[3], 90, Next, false); Wait(10); LegChecks.Trace(soft, LegChecks.Ways[4], 45, Next, false); Wait(5); LegChecks.Trace(soft, LegChecks.Ways[5], 45, Next, false); Wait(5); Note("over the bone");
    for (int side = 2; side <= 5 && LegChecks.OffBone(soft, volume) < .95f; side++) { Turn(); Note($"turned, side {side}"); foreach (var way in LegChecks.Ways) { LegChecks.Trace(soft, way, way.Length == 2 ? 45 : 90, Next, false); Wait(5); } Note($"{LegChecks.OffBone(soft, volume) * 100:F0} % off the bone"); }
    int stub = LegChecks.Skin(volume, surface, MeatLeg.Bone, new(-.18f, 0, 0)); if (soft.Grab(soft.At(stub), stub)) { var from = soft.Hand; for (int n = 1; n <= 150; n++) { soft.MoveHand(from + new Vector3(-.02f, .16f, 0) * Smooth(n / 100f)); Next(); } } Note("bone lifted out"); File.WriteAllLines(Path.Combine(output!, "butcher.txt"), log);
}

// Four strokes in real time, 20 pictures a second, from a camera that does not move.
void Film()
{
    Rest(60); Look(.62f, .42f, .50f, new(.055f, -.015f, 0)); Vector3 half = new(0, 0, .13f), travel = Vector3.Normalize(new(.12f, -1, 0)), at = default; int step = 0;
    void Next() { soft.Step(); if (step++ % 3 != 0) return; scene.Refresh(); scene.Move(); presenter.Present(scene.Frame(tick++, Shown()), true); Png(Path.Combine(output!, $"{step / 3:D4}.png"), Taken(), 1920, 1080); }
    for (int n = 0; n < 20; n++) Next();
    for (int k = 0; k < 4; k++)
    {
        at = new(.082f - k * .0075f - .0072f, scene.BoardTop + .115f, 0); soft.LiftBlade();
        for (int n = 0; n < 41; n++) { soft.Slice(at - half, at + half); scene.Refresh(); soft.Knife = new(at - half, at + half, travel); at += travel * .003f; Next(); }
        soft.LiftBlade(); for (int n = 0; n < (k == 3 ? 110 : 34); n++) Next();
    }
}

// How raw meat goes on moving: a thick slice falls, everything is knocked sideways, the slice is picked up and shaken. Thirty pictures a second. --before: as soft as it used to be.
void Jiggle()
{
    Rest(60); Look(.62f, .42f, .56f, new(.055f, -.015f, 0)); Vector3 half = new(0, 0, .13f), travel = Vector3.Normalize(new(.12f, -1, 0)), at = new(.064f, scene.BoardTop + .115f, 0); int step = 0;
    void Next() { soft.Step(); if (step++ % 2 != 0) return; scene.Refresh(); scene.Move(); presenter.Present(scene.Frame(tick++, Shown()), true); Png(Path.Combine(output!, $"{step / 2:D4}.png"), Taken(), 1920, 1080); }
    soft.LiftBlade(); for (int n = 0; n < 41; n++) { soft.Slice(at - half, at + half); scene.Refresh(); soft.Knife = new(at - half, at + half, travel); at += travel * .003f; Next(); } soft.LiftBlade(); for (int n = 0; n < 130; n++) Next();
    soft.SetVelocity(p => new(0, 0, 8 * (p.Y - scene.BoardTop))); for (int n = 0; n < 100; n++) Next();
    var pinch = surface.Patches.Values.SelectMany(p => p.Vertices).Where(c => soft.PieceOf(c.Anchor) >= 0).MaxBy(c => soft.At(c.Anchor).X); if (!soft.Grab(soft.At(pinch.Anchor), pinch.Anchor)) throw new InvalidOperationException("no grip"); var hand = soft.Hand;
    for (int n = 1; n <= 45; n++) { float t = n / 45f; soft.MoveHand(hand + new Vector3(.02f, .15f, 0) * (t * t * (3 - 2 * t))); Next(); } hand = soft.Hand; for (int n = 0; n < 30; n++) Next(); for (int n = 1; n <= 24; n++) { soft.MoveHand(hand + new Vector3(0, 0, .03f * MathF.Sin(n / 24f * MathF.Tau))); Next(); } for (int n = 0; n < 90; n++) Next();
}

// One thick slice: cut, carried to the hot plate, fried on both sides, cut open. Cooking time runs faster while it fries.
void Grill()
{
    // "sizzle" films the same meal as it is played, 30 half-size pictures a second, with its sound.
    int few = args.Contains("--few") ? 25 : 1; bool eats = mode == "eat", camps = mode is "campfire" or "spark", live = eats || camps || mode is "sizzle" or "juicy", close = mode == "juicy"; bool unseen = false; int step = 0, picture = 0; float seconds = 0; var heard = new List<short>(); scene.Filmed = live; if (live) sound = new(false); Rest(60); Look(.30f, .55f, .62f, new(.24f, -.03f, 0));
    void Next(float cooking = 1 / 60f, int every = 3) { if (live) (cooking, every) = (speed / 60, 2); if (eats) Serve(); meal.Step(); soft.Step(); scene.Skin?.Step(); scene.Flow(MeatSoft.StepTime); if (sound is not null) { sound.Step(scene.Heat.Vents, MeatSoft.StepTime, scene.Juice.Boiling); if (scene.Fire is not null) sound.Burn(scene.Fire, MeatSoft.StepTime); if (scene.Kindle is not null) sound.Kindle(scene.Kindle, MeatSoft.StepTime); heard.AddRange(sound.Take(MeatSound.Rate / 60)); } seconds += cooking; if (step % 6 == 0) { scene.Cook(seconds); seconds = 0; } if (step++ % every != 0 || unseen) return; if (few > 1 && picture % few != 0) { picture++; if (picture % few == few - 1) scene.Juice.Spread(); return; } scene.Refresh(); scene.Move(); presenter.Present(scene.Frame(tick++, Shown()) with { Overlay = Spoken() }, true); var rgba = Taken(); string to = Path.Combine(output!, $"{picture++:D4}.png"); if (live) Png(to, Half(rgba, 1920, 1080), 960, 540); else Png(to, rgba, 1920, 1080); }
    void Cut(float place, float lean = .12f) { Vector3 half = new(0, 0, .13f), travel = Vector3.Normalize(new(lean, -1, 0)), at = new(place - .06f * lean, scene.BoardTop + .115f, 0); soft.LiftBlade(); for (int n = 0; n < 41; n++) { soft.Slice(at - half, at + half); scene.Refresh(); soft.Knife = new(at - half, at + half, travel); at += travel * .003f; Next(); } soft.LiftBlade(); }
    void Say(string what, int grain) => Console.WriteLine($"picture {picture}: {what}, cooked for {scene.Heat.Seconds:F0} s, middle {scene.Heat.Temperature[grain]:F0} degrees; " + string.Join(" | ", scene.Heat.Vents.Select(v => $"on the plate {v.Contact * 1e4f:F0} cm2, boiling {v.Boiling:F3} g/s, steaming {v.Steaming:F3} g/s, smoke {v.Smoke:F4}")) + $"; {scene.Smoke.Count} clouds, loudness {sound?.Loudness:F2}; {JuiceNow()}");
    Cut(.088f); for (int n = 0; n < 30; n++) Next(); Cut(.066f); for (int n = 0; n < 50; n++) Next();
    int anchor = volume.Index((int)((.077 - volume.Origin.X) / volume.H), volume.Ny / 2, volume.Nz / 2); Say("slice cut", anchor);
    if (!soft.GrabMiddle(anchor)) throw new InvalidOperationException("no slice"); var from = soft.Hand; Vector3 target = new(.425f, scene.BoardTop + .055f, 0); // stands or lies: it is laid down flat, cut face first
    var up = Vector3.Normalize(soft.At(anchor + 2) - soft.At(anchor - 2)); var axis = Vector3.Cross(up, Vector3.UnitY); var lay = axis.Length() < .05f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(Math.Clamp(up.Y, -1, 1)));
    for (int n = 0; n < 110; n++) { float a = Smooth(n / 35f), b = Smooth((n - 25) / 50f), c = Smooth((n - 75) / 30f); var at = Vector3.Lerp(from + new Vector3(0, .10f * a, 0), target + new Vector3(0, .05f, 0), b); at.Y -= c * .095f; soft.MoveHand(at); soft.TurnHand(Quaternion.Slerp(Quaternion.Identity, lay, b)); Next(); } soft.Release();
    for (int n = 0; n < 30; n++) Next(); Say("on the plate", anchor); if (close) Look(.42f, .40f, .205f, new(.425f, -.040f, .005f));
    if (eats) { Meal(); return; }
    if (mode == "spark") { Spark(); return; }
    if (camps) { Camp(); return; }
    // Fat and juice dripping from meat held over the embers, from close by, every sixtieth of a second.
    if (mode == "drip")
    {
        unseen = true; for (int n = 0; n < 420; n++) Next(.3f, 6); if (!soft.GrabMiddle(anchor)) throw new InvalidOperationException("no slice"); var held = soft.Hand; for (int n = 0; n < 80; n++) { float t = Smooth(n / 60f); soft.MoveHand(held + new Vector3(0, .085f * t, 0)); soft.TurnHand(Quaternion.CreateFromAxisAngle(Vector3.UnitX, .42f * t)); Next(.1f, 6); }
        unseen = false; Look(.30f, .10f, .24f, new(.425f, scene.BoardTop + .045f, .02f)); for (int n = 0; n < 150; n++) Next(.1f, 1); Say("dripped", anchor); return;
    }
    for (int n = 0; n < (live ? 560 : 270); n++) { Next(.5f, 6); if (n % 60 == 10) Say("frying", anchor); } Say("before turning", anchor); TurnOver(); Say("turned", anchor); for (int n = 0; n < (live ? 360 : 270); n++) Next(.5f, 6); Say("second side done", anchor); TurnOver();
    for (int n = 0; n < 30; n++) Next(); if (close) Look(.42f, .46f, .215f, new(.435f, -.032f, 0)); else Look(.30f, .62f, .34f, new(.425f, -.04f, 0));
    float middle = soft.At(anchor).X; Vector3 span = new(0, 0, .13f), down = -Vector3.UnitY, edge = new(middle, scene.BoardTop + .06f, 0); soft.LiftBlade(); for (int n = 0; n < 30; n++) { soft.Slice(edge - span, edge + span); scene.Refresh(); soft.Knife = new(edge - span, edge + span, down); edge += down * .0022f; Next(); } soft.LiftBlade();
    var right = Enumerable.Range(0, volume.Piece.Length).Where(i => volume.Inside[i] && MathF.Abs(soft.At(i).Z) < .004f && soft.At(i).X > middle + .015f && soft.At(i).X < middle + .02f && soft.At(i).Y > scene.BoardTop - .001f).FirstOrDefault(-1); // pull the right half away and tip it to show the inside
    if (right >= 0 && soft.GrabMiddle(right)) { var start = soft.Hand; for (int n = 0; n < 70; n++) { float t = Smooth(n / 60f); soft.MoveHand(start + new Vector3(.035f * t, .035f * t, 0)); soft.TurnHand(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (close ? -1.25f : .9f) * t)); Next(); } }
    Say("opened", anchor); for (int n = 0; n < (close ? 130 : 40); n++) Next(); if (live) MeatSound.Wave(Path.Combine(output!, "sound.wav"), heard);
    // Fire made by hand: the bow drill, the ember, breath, the nest in flames, the wood that catches.
    void Spark()
    {
        var log = new List<string>(); var k = scene.Kindle!; var last = k.Now; (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = k.View; float t = 0; bool blow = false; int limit = 0;
        while (k.Active && limit++ < 6000)
        {
            t += MeatSoft.StepTime; k.Hand = k.Now == MeatKindle.Step.Drill && t > .7f ? KindleChecks.Saw(t - .7f, 1.45f) : null; if (blow && k.Air < .05f) blow = false; else if (!blow && k.Air > .95f) blow = true; k.Blowing = blow && k.Now == MeatKindle.Step.Blow && k.Since > .5f; scene.Watch(MeatSoft.StepTime); Next();
            if (limit % 60 == 0 || k.Now != last) { last = k.Now; string line = $"picture {picture}: {k.Now} {k.Since:F1} s, tip {k.Tip:F0} degrees, dust {k.Dust:F2} g at {k.DustHeat:F0}, ember {k.Ember:F2}, air {k.Air:F2}, glow {k.Glow:F2}, fire {scene.Fire!.Strength:F2}"; log.Add(line); Console.WriteLine(line); }
        }
        for (int n = 0; n < 150; n++) { scene.Watch(MeatSoft.StepTime); Next(); }
        File.WriteAllLines(Path.Combine(output!, "spark.txt"), log); MeatSound.Wave(Path.Combine(output!, "sound.wav"), heard);
    }
    // Over the embers, from low enough to see the drops fall: one side, turned over, the other, then held in the flames.
    void Camp()
    {
        var log = new List<string>(); void Note(string what) { var own = Enumerable.Range(0, volume.Piece.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(anchor)).ToArray(); var brown = own.Select(i => scene.Heat.Brown[i]).Order().ToArray(); string line = $"picture {picture}: {what}, {scene.Heat.Seconds:F0} s, middle {scene.Heat.Temperature[anchor]:F0}, brownest hundredth {brown[brown.Length * 99 / 100]:F2}, {scene.Fire!.Drops} drops, {scene.Fire.Flares} flares, {JuiceNow()}"; log.Add(line); Console.WriteLine(line); }
        int side = args.Contains("--few") ? 260 : 450; Look(.42f, .24f, .52f, new(.425f, -.075f, 0)); for (int n = 0; n < side; n++) { Next(); if (n % 120 == 60) Note("first side"); } Note("before turning"); TurnOver(); Look(.16f, -.16f, .205f, new(.425f, scene.BoardTop - .036f, -.01f)); for (int n = 0; n < side; n++) { Next(); if (n % 120 == 60) Note("second side"); }
        if (!soft.GrabMiddle(anchor)) throw new InvalidOperationException("no slice"); Look(.42f, .20f, .50f, new(.425f, -.055f, 0)); var start = soft.Hand; for (int n = 0; n < 200; n++) { float t = Smooth(n / 40f), tip = Smooth((n - 30) / 40f); soft.MoveHand(start + new Vector3(0, .060f * t, 0)); soft.TurnHand(Quaternion.CreateFromAxisAngle(Vector3.UnitX, .55f * tip)); Next(); } Note("held up"); soft.Release(); for (int n = 0; n < 40; n++) Next();
        File.WriteAllLines(Path.Combine(output!, "camp.txt"), log); MeatSound.Wave(Path.Combine(output!, "sound.wav"), heard);
    }
    // Fried on both sides until the middle is done, then eaten in bites, from a camera that does not move.
    void Meal()
    {
        float done = float.Parse(args.SkipWhile(a => a != "--done").Skip(1).FirstOrDefault() ?? "55", System.Globalization.CultureInfo.InvariantCulture); int first = 0, most = args.Contains("--once") ? 1 : 4; Look(.36f, .52f, .40f, new(.40f, -.02f, 0)); var bites = new List<string>();
        while (scene.Heat.Peak[anchor] < 20 + (done - 20) * .42f && first < 4000) { unseen = first is > 70; Next(); first++; } unseen = false; for (int n = 0; n < 20; n++) Next(); TurnOver(); for (int n = 0; scene.Heat.Peak[anchor] < done - 1 && n < first * 2; n++) { unseen = n > 60; Next(); } unseen = false; for (int n = 0; n < 40; n++) Next(); Say("fried", anchor);
        scene.Camera(); int asked = 0; for (int n = 0; n < 1500; n++)
        {
            if (!meal.Active && asked == 0) { asked++; Console.WriteLine($"picture {picture}: {meal.Begin(anchor, scene.Eye, scene.Target)}"); } else if (meal.Active && asked < most && meal.Bites == asked && meal.Since is >= 105 and < 150) { asked++; meal.Begin(0, scene.Eye, scene.Target); }
            int before = meal.Bites; Next(); if (meal.Bites != before) { var t = meal.Last!.Value; string line = $"picture {picture}: bite {meal.Bites}, {t.Grams:F0} g, {t.Doneness}, core {t.Core:F0}, crust {t.Crust:F2}, black {t.Charred:F2}, juice {t.Juice:F2}, stars {t.Stars}"; bites.Add(line); Console.WriteLine(line); } if (!meal.Active && asked == most) break; if (most == 1 && meal.Since > 80 && meal.Bites == 1) break;
        }
        for (int n = 0; n < 50; n++) Next(); File.WriteAllLines(Path.Combine(output!, "bites.txt"), bites); MeatSound.Wave(Path.Combine(output!, "sound.wav"), heard);
    }
    void TurnOver() { if (!soft.GrabMiddle(anchor)) throw new InvalidOperationException("no slice"); var start = soft.Hand; for (int n = 0; n <= HeatChecks.Turning; n++) { var (to, turn) = HeatChecks.TurnAt(n, start, Vector3.UnitX); soft.MoveHand(to); soft.TurnHand(turn); Next(); } soft.Release(); for (int n = 0; n < 20; n++) Next(); }
}
string JuiceNow() { var j = scene.Juice; return $"juice {j.Received:F2} g = {j.Waiting:F2} below the skin + {j.Riding:F2} in {j.Count} beads ({j.Running} run) + {j.Plate.Grams:F2} on the plate + {j.Board.Grams:F2} on the board + {j.Plate.Boiled:F2} boiled + {j.Dried:F2} dried + {j.Lost:F2} lost; {j.Fallen} drops fell, pool {j.Plate.WetArea * 1e4:F0} cm2 boiling {j.Boiling:F3} g/s"; }
static byte[] Half(byte[] a, int w, int h) { var b = new byte[w * h]; for (int y = 0; y < h / 2; y++) for (int x = 0; x < w / 2; x++) for (int c = 0; c < 4; c++) { int i = (y * 2 * w + x * 2) * 4 + c; b[(y * w / 2 + x) * 4 + c] = (byte)((a[i] + a[i + 4] + a[i + w * 4] + a[i + w * 4 + 4] + 2) / 4); } return b; }
static float Smooth(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

void Bench()
{
    // Strokes at real speed. Every stage is timed; the meat moves in a second thread while the picture is presented.
    var rows = new List<(double Cut, double Step, double Shape, double Gather, double Present, double Wait, double Interval, int Lumps, bool Beside, double Late, double Pause)>(); if (args.Contains("--serial")) Console.WriteLine("steps are not run beside the picture"); int lumps = 0, points = 0; var hashes = new List<string>(); Rest(20);
    long previous = Stopwatch.GetTimestamp(); var clock = Stopwatch.StartNew(); Vector3 half = new(0, 0, .13f), travel = Vector3.Normalize(new(.12f, -1, 0)), at = default; Task<double>? step = null;
    for (int frame = 0; frame < 1140 && window.IsOpen && clock.Elapsed.TotalSeconds < 45; frame++)
    {
        window.PumpEvents(); long t0 = Stopwatch.GetTimestamp(); double moved = step?.Result ?? 0; long t1 = Stopwatch.GetTimestamp(); int phase = frame % 75, k = frame / 75;
        if (k >= 12) { } // let the pile come to rest
        else if (phase == 0) { at = new(.085f - k * .0056f - .0072f, scene.BoardTop + .115f, 0); soft.LiftBlade(); }
        if (k >= 12) phase = 60; if (phase < 41) { soft.Slice(at - half, at + half); soft.Knife = new(at - half, at + half, travel); at += travel * .003f; scene.Refresh(); } else if (phase == 41) soft.LiftBlade();
        long t2 = Stopwatch.GetTimestamp(); scene.Ready();
        step = Task.Run(() => { long s = Stopwatch.GetTimestamp(); soft.Step(); return Ms(s, Stopwatch.GetTimestamp()); }); if (args.Contains("--serial")) step.Wait();
        scene.Follow(); long t3 = Stopwatch.GetTimestamp(); var input = scene.Frame(tick++, Shown()) with { DepthPrepass = !args.Contains("--old") }; double gather = Ms(t3, Stopwatch.GetTimestamp());
        var shown = Show(input, hashes);
        if (frame >= 30) rows.Add((Ms(t1, t2), moved, Ms(t2, t3), gather, shown.Work, shown.Wait, Ms(previous, t0), k, shown.Beside, Ms(t0, t1), GC.GetTotalPauseDuration().TotalMilliseconds)); previous = t0; lumps = soft.Pieces.Count; points = (int)scene.UploadedVertices;
    }
    step?.Wait(); if (rows.Count < 300) { string stop = $"NOT MEASURED: only {rows.Count} usable frames in {clock.Elapsed.TotalSeconds:F0} s.\n"; Console.Write(stop); File.WriteAllText(Path.Combine(output!, "bench.txt"), stop); return; }
    var text = new StringBuilder($"{(hidden ? "hidden window" : "visible window")}, grain {grain * 1000} mm, {rows.Count} frames, {renderer.DeviceInfo.Name}, 1920x1080, finally {lumps} lumps, {soft.CellCount} cells, {points} drawn points\n");
    foreach (var (name, set) in new[] { ("strokes 1-4", rows.Where(r => r.Lumps < 4).ToArray()), ("strokes 5-8", rows.Where(r => r.Lumps is >= 4 and < 8).ToArray()), ("strokes 9-12", rows.Where(r => r.Lumps is >= 8 and < 12).ToArray()), ("2-4 s after", rows.Where(r => r.Lumps >= 13).TakeLast(120).ToArray()) })
    {
        if (set.Length == 0) continue; string Q(Func<(double Cut, double Step, double Shape, double Gather, double Present, double Wait, double Interval, int Lumps, bool Beside, double Late, double Pause), double> f) { var v = set.Select(f).Order().ToArray(); return $"{v[v.Length / 2]:F2} / {v[(int)(v.Length * .95)]:F2} / {v[^1]:F2}"; }
        text.AppendLine($"{name} median / p95 / worst ms: cut {Q(r => r.Cut)} | motion {Q(r => r.Step)} | shape {Q(r => r.Shape)} | gathering {Q(r => r.Gather)} | present, own work {Q(r => r.Present)} | waiting for the GPU or screen {Q(r => r.Wait)} | handed over beside the last: {set.Count(r => r.Beside)} | frame interval {Q(r => r.Interval)} | over 20 ms: {set.Count(r => r.Interval > 20)} of {set.Length}");
    }
    // An interval runs from one start to the next, so it belongs to the work of the row before it, and to the wait for the meat at its own start.
    foreach (int n in Enumerable.Range(1, rows.Count - 1).Where(n => rows[n].Interval > 16.7).OrderByDescending(n => rows[n].Interval).Take(24)) { var r = rows[n - 1]; text.AppendLine($"  slow {rows[n].Interval:F1}, stroke {r.Lumps + 1}, picture {n}: meat late {r.Late:F1} (its step {r.Step:F1}), cut {r.Cut:F1}, shape {r.Shape:F1}, present {r.Present:F1}, wait {r.Wait:F1}, collecting {rows[n].Pause - r.Pause:F1} or before {r.Pause - rows[Math.Max(0, n - 2)].Pause:F1}"); }
    text.AppendLine($"  waits: {string.Join(", ", (presenter.InspectFramePacing().OwnerFenceWaitReasons ?? []).Select(w => $"{w.Reason} {w.Count} times {w.Milliseconds:F0} ms"))}; collections {GC.CollectionCount(0)} {GC.CollectionCount(1)} {GC.CollectionCount(2)}, pauses {GC.GetTotalPauseDuration().TotalMilliseconds:F0} ms, allocated {GC.GetTotalAllocatedBytes() >> 20} MB");
    if (hashes.Count > 0) File.WriteAllLines(Path.Combine(output!, "hashes.txt"), hashes); Console.Write(text); File.WriteAllText(Path.Combine(output!, "bench.txt"), text.ToString());
    static double Ms(long a, long b) => (b - a) * 1000.0 / Stopwatch.Frequency;
}

// What makes a picture dear? The same pile of twelve slices, drawn in short turns, so that other work on the machine hits every variant alike.
void Cost()
{
    if (furred)
    {
        Rest(30); scene.Move(); string[] kinds = ["hide sent again", "hide as before", "hide without hair", "no hide"]; var took = kinds.Select(_ => new List<double>()).ToArray(); var lines = new StringBuilder(); var watch = Stopwatch.StartNew();
        for (int round = 0; round < 12 && watch.Elapsed.TotalSeconds < 25; round++) for (int kind = 0; kind < kinds.Length; kind++) for (int n = 0; n < 14; n++) { window.PumpEvents(); scene.SheetTest = kind; var input = scene.Frame(tick++); long a = Stopwatch.GetTimestamp(); presenter.Present(input); if (n >= 4) took[kind].Add(Stopwatch.GetElapsedTime(a).TotalMilliseconds); }
        for (int k = 0; k < kinds.Length; k++) { var v = took[k].Order().ToArray(); lines.AppendLine($"{kinds[k],-20} present p10 {v[v.Length / 10]:F2}, median {v[v.Length / 2]:F2}, p90 {v[v.Length * 9 / 10]:F2} ms ({v.Length} frames)"); }
        for (int kind = 0; kind < kinds.Length; kind++) { scene.SheetTest = kind; var sum = new Dictionary<string, List<double>>(); for (int n = 0; n < 12; n++) foreach (var q in presenter.PresentWithTimings(scene.Frame(tick++)).Passes) { if (!sum.TryGetValue(q.PassId, out var l)) sum[q.PassId] = l = []; l.Add(q.GpuMilliseconds ?? 0); } lines.AppendLine($"GPU passes, {kinds[kind]}: " + string.Join(", ", sum.Select(q => (q.Key, q.Value.Order().ElementAt(q.Value.Count / 2))).Where(q => q.Item2 > .05).Select(q => $"{q.Key} {q.Item2:F2}"))); }
        for (int kind = 0; kind < kinds.Length; kind += 3) { scene.SheetTest = kind; var all = new List<WindowFrameTimings>(); for (int n = 0; n < 20; n++) all.Add(presenter.PresentWithTimings(scene.Frame(tick++))); lines.AppendLine($"CPU, {kinds[kind]}: " + string.Join(", ", typeof(WindowFrameTimings).GetProperties().Where(p => p.PropertyType == typeof(double)).Select(p => $"{p.Name} {all.Select(t => (double)p.GetValue(t)!).Order().ElementAt(10):F2}"))); }
        Console.Write(lines); File.WriteAllText(Path.Combine(output!, "cost.txt"), lines.ToString()); return;
    }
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

void StartTurning(Hand hand, int given = -1)
{
    if (turning is not null || hand.Holding || hand.Cutting) return; int grain = given >= 0 ? given : scene.Pick(hand.Last)?.Grain ?? -1; if (grain < 0 || !soft.GrabMiddle(grain)) return;
    scene.Camera(); var axis = Vector3.Normalize(Vector3.Cross(scene.Target - scene.Eye, Vector3.UnitY));
    if (soft.HasBone(soft.PieceOf(grain))) { var bone = Vector3.Transform(Vector3.UnitX, soft.Bone.Pose.Turn) with { Y = 0 }; if (bone.LengthSquared() > .05f) axis = Vector3.Normalize(bone) * (Vector3.Dot(bone, axis) < 0 ? -1 : 1); } // a leg rolls about its bone
    turning = (0, soft.Hand, axis);
}

// Space: the lump under the pointer comes up to the mouth. Again while it is there: the next bite.
void Eat(Hand hand, int? given = null, Vector3 moved = default)
{
    if (turning is not null || hand.Cutting || hand.Peeling) return;
    if (hand.Holding) { soft.Release(); hand.Holding = false; } hand.Looking = false; int grain = given ?? (meal.Active ? 0 : scene.Pick(hand.Last)?.Grain ?? -1); if (grain < 0) return; if (!meal.Active && scene.Skin?.Covers(soft.PieceOf(grain)) == true) { Say("", "皮が付いたままでは食べられない"); return; } if (!meal.Active && soft.HasBone(soft.PieceOf(grain))) { Say("", "骨が付いている。肉を切り離してから食べよう"); return; } scene.Camera(); hand.Lifted = null; if (night is not null && !meal.Active) bite = night.Name(soft.PieceOf(grain));
    if (meal.Begin(grain, scene.Eye, scene.Target, moved) == MeatMeal.Answer.TooBig) Say("", "大きすぎる。切り分けてから食べよう");
}
void Say(string title, string text, string detail = "", int stars = -1) { said = (title, text, detail, stars); saidAt = tick; }

// Like a cut, a bite changes the meat between two of its steps.
void Serve()
{
    if (meal.Due && meal.Bite() is { } t) { scene.Refresh(); chewed = 0; sound?.Chew(true, t.Crust, t.Juice); night?.Ate(t, bite); if (t.Stars == 3) sound?.Praise(); if (free) Say("", t.Feel); else Say(t.Title, t.Words, $"中の温度 {t.Core:F0}℃　　肉汁 {t.Juice * 100:F0}%{(t.Salt is null ? "" : $"　　{t.Seasoning}　　繊維 {t.Fibre:F0} mm")}", t.Stars); }
    int[] beat = [30, 58, 85, 113, 140]; if (meal.Last is { } last && chewed < beat.Length && meal.Since >= beat[chewed]) { chewed++; sound?.Chew(false, last.Crust * (1 - .15f * chewed), last.Juice); }
}
UiLayer? Overlay()
{
    if (leaving && Next is not null) return words.Wait(); if (free) return FreeOverlay(); if (night is null) { var row = words.Buttons([.. Buttons().Select(b => (b.Text, b.At))], pointed)!; var all0 = new List<UiLayer> { row }; if (!asking && scene.Kindle is not { Active: true }) all0.Add(words.Chosen(new(620 + tool * 180, 1000, 160, 60))); if (Spoken() is { } told) all0.Add(told); return UiLayer.Compose([.. all0]); } var press = words.Buttons([.. Buttons().Select(b => (b.Text, b.At))], pointed);
    UiLayer With(params UiLayer[] below) => press is null && below.Length == 1 ? below[0] : UiLayer.Compose(press is null ? below : [.. below, press]);
    if (reading) return With(words.Book(book!, leaf)); if (night.Now == MeatNight.Aim.Title) return With(words.Opening(night.Since, book!.Pages.Count > 0 ? book.Goal.Text : "")); if (night.Result is { } dish) return written is null ? With(words.Plate(dish, night.Since)) : With(words.Plate(dish, night.Since), words.Next(written, book!.Goal.Text, book.Trouble, night.Since));
    int at = night.Now switch { MeatNight.Aim.Fire => 0, MeatNight.Aim.Hide => 1, MeatNight.Aim.Meat => 2, MeatNight.Aim.Grill => 3, _ => 4 }; bool plated = scene.Dish is not null; if (plated && at == 4 && night.Tasting) at = 5; bool[] done = plated ? [.. night.Done[..4], night.Tasting || night.Done[4], night.Done[4]] : night.Done; var all = new List<UiLayer> { words.Aim(plated ? MeatNight.Served : MeatNight.Steps, done, at, night.Hint, night.Since) };
    if (night.Near && night.NetCore > 0 && !scene.Busy && !meal.Active && Spoken() is null) all.Add(words.Small(night.NetCore, night.NetSpan.Cold, night.NetSpan.Warm, Screen(night.NetAt + new Vector3(0, .035f, 0)), night.Roasting == 0));
    if (night.Near && (night.Roasting > 1 || night.Roasting > 0 && night.NetCore > 0) && !scene.Busy && !meal.Active && Spoken() is null) { var spots = scene.Spits.Select(s => Screen(s.Point)).ToArray(); const float Room = .132f; float close = night.Roasting < 2 ? 0 : Room - MathF.Abs(spots[0].X - spots[1].X); if (close > 0) { float way = spots[0].X < spots[1].X ? -1 : 1; spots[0].X += way * close / 2; spots[1].X -= way * close / 2; } for (int n = 0; n < spots.Length; n++) if (night.Cores[n] > 0) all.Add(words.Small(night.Cores[n], night.Spans[n].Cold, night.Spans[n].Warm, spots[n], scene.Spit == scene.Spits[n])); } else if (night.Near && scene.Spit is { Loaded: true, Busy: false } && night.Heart > 0 && !meal.Active && Spoken() is null) all.Add(words.Doneness(night.Heart, night.Span.Cold, night.Span.Warm, 1)); if (edible) all.Add(words.Mouth(pointed.Y > Mouth)); if (Spoken() is { } s) all.Add(s); if (press is not null) all.Add(press); if (mark.Length > 0) all.Add(words.Mark(mark, pointed)); return UiLayer.Compose([.. all]);
}

// ---- an evening from the cold wood to the last bite ----
// The evening ends: its dish goes into the book.
bool EndNight() { if (!night!.Finish()) return false; written = book!.Add(night.Result!.Page!, night.Result.Photo); return true; }
void NewNight() { reading = false; written = null; turning = null; cooking = 0; flat = null; NewMeat(true); if (scene.Skin is { } hide) hide.Helped = true; edible = false; mark = ""; stow = null; meal.Dish = scene.Dish; night = new(volume, soft, scene, meal); aimed = MeatNight.Aim.Title; wasAway = wasNear = false; wasServing = default; glide = null; if (night.View is { } v) (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = v; }
// The first click only begins; while the fire is made the pointer works the bow; after the last bite it does nothing.
void Steer(Hand hand, PointerEventKind kind, PointerButton button, Vector2 at)
{
    pointed = at; bool primary = kind == PointerEventKind.Down && button == PointerButton.Primary;
    if (primary) foreach (var b in Buttons()) if (MeatWords.Inside(b.At, at)) { hand.Last = at; mark = ""; hand.Spent = true; b.Press(hand); return; }
    if (hand.Spent) { hand.Last = at; if (kind is PointerEventKind.Up or PointerEventKind.Cancel or PointerEventKind.CancelAll) hand.Spent = false; return; } // the rest of a click on words
    if (reading) { hand.Last = at; return; }
    if (night!.Now == MeatNight.Aim.Title) { if (kind == PointerEventKind.Down) night.Begin(); hand.Last = at; return; }
    if (scene.Busy) { hand.Last = at; return; }
    if (night.Now == MeatNight.Aim.Plate || meal.Active) { hand.Last = at; if (primary && meal.Active) Eat(hand); return; }
    if (night.Lighting) { Kindling(hand, scene.Kindle!, kind, button, at); return; }
    if (hand.Rubbing is not null) { hand.Rubbing = null; if (scene.Kindle is { } k) { k.Hand = null; k.Blowing = false; } }
    OneButton(hand, kind, button, at); if (hand.Looking) glide = null;
}

// ---- one button: where a press begins decides what it does ----
// On an edge of the hide it pinches, on bare meat it takes hold, anywhere else the blade is set down and the drag cuts. The other button only turns the view.
Touch Under(Vector2 at)
{
    var (eye, way) = scene.Ray(at); var meat = scene.Pick(at); float far = meat is { } m ? Vector3.Distance(eye, m.Point) : float.MaxValue;
    if (scene.Skin is { } skin)
    {
        if (skin.Under(eye, way) is { } hide && hide.Far < far + .003f) return !hide.Stuck || night?.Open == true && hide.Reach < .045f ? new(What.Hide, eye + way * hide.Far, hide.Sheet, .05f) : hide.Stuck ? new(What.Covered, eye + way * hide.Far, -1, 0) : new(What.Nothing, default, -1, 0);
        if (night?.Open == true && meat is { } bare && skin.Near(bare.Point, .010f)) return new(What.Hide, bare.Point, -1, .012f);
    }
    return meat is { } hit ? new(What.Meat, hit.Point, hit.Grain, 0) : new(What.Nothing, default, -1, 0);
}
void OneButton(Hand hand, PointerEventKind kind, PointerButton button, Vector2 at)
{
    if (kind == PointerEventKind.Down && button == PointerButton.Secondary) { if (!hand.Holding && !hand.Peeling && !hand.Cutting) { hand.Looking = true; hand.Last = at; } return; }
    if (kind == PointerEventKind.Up && button == PointerButton.Secondary) { hand.Looking = false; hand.Last = at; return; }
    if (kind == PointerEventKind.Down)
    {
        if (button != PointerButton.Primary || hand.Looking) return; mark = ""; hand.Began = at; hand.BeganAt = tick; hand.Still = true; hand.Grain = -1; hand.Onset = null; var under = Under(at); float Depth(Vector3 p) => Vector3.Dot(p - scene.Eye, Vector3.Normalize(scene.Target - scene.Eye));
        if (stow is not null) { stow = null; scene.Skin?.Release(); }
        if (AtKnife(at)) { night!.Armed = !night.Armed; hand.Spent = true; hand.Last = at; return; }
        if (Meant(at, under) is { } meant) scene.Spit = meant;
        if (scene.Spit is { ByHand: true, Busy: false } own)
        {
            var (eye, way) = scene.Ray(at); bool onMeat = under.Kind == What.Meat && own.Carries(soft.PieceOf(under.Grain)), first = own.Under(eye, way) is { } far && (under.Kind == What.Nothing || far < Vector3.Distance(eye, under.At) + .006f);
            if (first && own.Now == MeatSpit.Hold.Lying) { if (own.Seize(Level(at, own.Level), Loose(), Loose(true))) { night!.Armed = false; hand.Staking = true; if (night!.Near) night.Look(1); } else { hand.Spent = true; Say("", "先に、刺す肉を外そう"); } hand.Last = at; return; }
            if (own.Now == MeatSpit.Hold.Laid && (first || onMeat) || own.Now == MeatSpit.Hold.Planted && !night!.Near && (first || onMeat)) { night!.Armed = false; own.Raise(Level(at, own.Level + .04f)); hand.Staking = true; hand.Last = at; return; }
            if (first && own.Now == MeatSpit.Hold.Planted) { hand.Shifting = true; own.Take(); shiftedFrom = own.Angle; hand.Last = at; return; }
        }
        if (night!.Serving)
        {
            if (night.Tasting) { hand.Last = at; hand.Spent = true; if (under.Kind == What.Meat) Eat(hand, under.Grain); return; }
            if (OnSalt(at)) { night.Armed = false; hand.Salting = true; hand.Last = at; return; }
        }
        // Close to the spit a drag turns it, and a click on the meat takes a bite.
        if (scene.Spit is { Loaded: true } spit && (night!.Near && under.Kind is What.Nothing or What.Meat && (under.Kind == What.Nothing || spit.Carries(soft.PieceOf(under.Grain))) || under.Kind == What.Meat && spit.Carries(soft.PieceOf(under.Grain)))) { hand.Rolling = true; hand.Grain = under.Grain; hand.Last = at; return; }
        if (night.Armed && under.Kind != What.Nothing) { hand.Unmet = true; hand.Prior = null; hand.Onset = at; Pointer(hand, kind, PointerButton.Secondary, at); }
        else if (under.Kind == What.Hide && scene.Skin!.Pinch(under.At, under.Reach, under.Grain) is { } pinched) { hand.Peeling = true; hand.Depth = Depth(pinched); hand.Lifted = null; }
        else if (under.Kind == What.Meat && soft.Grab(under.At, under.Grain)) { hand.Holding = true; hand.Grain = under.Grain; hand.From = soft.At(under.Grain); hand.Depth = Depth(under.At); hand.Lifted = null; }
        else { hand.Unmet = true; hand.Prior = null; Pointer(hand, kind, PointerButton.Secondary, at); }
        hand.Last = at; return;
    }
    if (Vector2.Distance(at, hand.Began) > .008f) hand.Still = false; bool done = kind is PointerEventKind.Up or PointerEventKind.Cancel or PointerEventKind.CancelAll; int grain = hand.Holding ? hand.Grain : -1; bool eats = done && kind == PointerEventKind.Up && edible && at.Y > Mouth && hand.Holding; var moved = grain >= 0 ? soft.At(grain) - hand.From : default;
    if (hand.Staking)
    {
        var own = scene.Spit!; own.Move(Level(at, own.Level)); hand.Last = at; if (!done) return; hand.Staking = false; if (own.Now == MeatSpit.Hold.Hand && own.Refused) Say("", "大きすぎて棒に刺せない。切り分けよう"); if (!own.LetGo()) Say("", "浅い。もっと奥まで押し込もう"); return;
    }
    if (hand.Salting) { hand.Last = at; if (done) hand.Salting = false; return; }
    if (hand.Shifting) { var own = scene.Spit!; var (right, back) = Ground(own); own.Shift(right * (at.X - hand.Last.X) + back * (at.Y - hand.Last.Y)); hand.Last = at; if (done) { hand.Shifting = false; if (MathF.Abs(own.Angle - shiftedFrom) > .12f && night?.View is not null) glide = (0, (scene.Yaw, scene.Pitch, scene.Distance, scene.Target)); } return; }
    if (hand.Rolling)
    {
        if (!hand.Still) scene.Spit!.Turn(scene.Spit.ByHand ? (at.X - hand.Last.X) * 14 : (at.Y - hand.Last.Y) * 7); hand.Last = at; if (!done) return; hand.Rolling = false; if (kind != PointerEventKind.Up || !hand.Still || tick - hand.BeganAt >= 24 || hand.Grain < 0) return;
        if (scene.Spit is { ByHand: true } on ? night!.Ready(on) : night!.Cooked) Eat(hand, hand.Grain); else Say("", "まだ冷たい。回しながら、もう少し焼こう"); return;
    }
    if (kind == PointerEventKind.Move) edible = hand.Holding && night!.Cooked && !night.Serving && !soft.HasBone(soft.PieceOf(grain)) && scene.Skin?.Covers(soft.PieceOf(grain)) != true;
    if (args.Contains("--trace") && done && hand.Cutting) Console.WriteLine("  cut " + scene.Skin?.SlitSpan);
    // Hide that came off whole would lie in the way of the knife: the hand does not drop it, but lays it aside.
    if (done && hand.Peeling && scene.Skin!.Loose) { hand.Peeling = false; stow = (0, scene.Skin.Hand); hand.Last = at; return; }
    if (done && hand.Cutting && hand.Still && night!.Armed && tick - hand.BeganAt < 24) night.Armed = false; // a click that draws no cut lays the knife down
    Pointer(hand, kind, done && hand.Cutting ? PointerButton.Secondary : button, at); if (!done) return; edible = false; hand.Unmet = false; if (scene.Skin is { } hide && !hand.Holding) hide.Gape(); if (kind != PointerEventKind.Up || grain < 0) return;
    if (eats) Eat(hand, grain, moved); else if (!hand.Still && Toward(grain, at)) Lay(grain); else if (scene.Spit is not null && !hand.Still && Over(grain)) Spear(grain); else if (hand.Still && tick - hand.BeganAt < 24 && !soft.HasBone(soft.PieceOf(grain)) && scene.Skin?.Covers(soft.PieceOf(grain)) != true) StartTurning(hand, grain);
}
// Which stick a press is meant for: the one whose meat or wood lies there; beside the fire, over nothing, the nearer one.
MeatSpit? Meant(Vector2 at, Touch under)
{
    if (scene.Spits.Length < 2) return scene.Spit; if (under.Kind == What.Meat && scene.Spits.FirstOrDefault(s => s.Carries(soft.PieceOf(under.Grain))) is { } carries) return carries;
    var (eye, way) = scene.Ray(at); MeatSpit? best = null; float least = float.MaxValue; foreach (var s in scene.Spits) if (s.Under(eye, way, out float miss) is { } far && miss < least && (under.Kind == What.Nothing || far < Vector3.Distance(eye, under.At) + .006f)) (best, least) = (s, miss);
    if (best is null && night?.Near == true && under.Kind == What.Nothing) best = scene.Spits.Where(s => s.Roasting).MinBy(s => Vector2.DistanceSquared(Screen(s.At), at)); return best ?? scene.Spit;
}
Vector2 Screen(Vector3 p) { var c = Vector4.Transform(new Vector4(p, 1), scene.Camera().ViewProjection); return new(c.X / c.W * .5f + .5f, c.Y / c.W * .5f + .5f); }
// Where a ray meets a level plane, no further away than the camp is wide.
// What a way over the whole picture, across or down, is on the ground at a stick. Down is less than it looks from so low, or the stick would run away from the finger.
(Vector3 Right, Vector3 Back) Ground(MeatSpit own) { scene.Camera(); var look = scene.Target - scene.Eye; float deep = -look.Y / look.Length(), tall = 2 * MathF.Tan(MeatScene.Fov / 2) * Vector3.Distance(scene.Eye, own.At); var flat = Vector3.Normalize(look with { Y = 0 }); return (Vector3.Normalize(Vector3.Cross(flat, Vector3.UnitY)) * (tall * 16 / 9), -flat * (tall / Math.Max(.45f, deep))); }
Vector3 Level(Vector2 at, float high) { var (eye, way) = scene.Ray(at); float far = way.Y < -.02f ? Math.Min((high - eye.Y) / way.Y, 1.6f) : 1.6f; return eye + way * far; }
// Lumps the stick can carry: off the bone, bare, neither a scrap nor half the leg. Or those it could but for their weight.
List<int> Loose(bool heavy = false)
{
    var found = new Dictionary<int, (int Grain, int Many)>(); for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var piece) found[piece] = found.TryGetValue(piece, out var f) ? (f.Grain, f.Many + 1) : (i, 1); double gram = volume.H * volume.H * volume.H * 1.06e6;
    return [.. found.Where(f => (heavy ? f.Value.Many * gram > MeatSpit.Heaviest : f.Value.Many * gram is >= MeatSpit.Lightest and <= MeatSpit.Heaviest) && !soft.HasBone(f.Key) && scene.Skin?.Covers(f.Key) != true && !scene.Spits.Any(s => s.Carries(f.Key))).Select(f => f.Value.Grain)];
}
// Why the stick in the hand cannot take a lump, or null.
string? Refused(int piece)
{
    if (piece < 0 || soft.HasBone(piece) || scene.Skin?.Covers(piece) == true) return null; int many = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == piece) many++; double grams = many * (double)(volume.H * volume.H * volume.H) * 1.06e6;
    return grams > MeatSpit.Heaviest ? "大きすぎて棒に刺せない。切り分けよう" : grams < MeatSpit.Lightest ? "小さすぎて棒に刺せない" : null;
}
// A lump let go over the grate, or with the pointer over it, is laid down there.
bool Toward(int grain, Vector2 at) => scene.Fire is { Net: true } fire && !soft.HasBone(soft.PieceOf(grain)) && scene.Skin?.Covers(soft.PieceOf(grain)) != true && (fire.OnNet(Level(at, fire.Top) with { Y = fire.Top }, .025f) || fire.OnNet(soft.At(grain) with { Y = fire.Top }));
void Lay(int grain)
{
    var fire = scene.Fire!; int piece = soft.PieceOf(grain); if (scene.Spit is not { } own) return; if (Refused(piece) is { } why && why.StartsWith("大")) { if (own.PickUp(grain)) Say("", "網には大きすぎる。切り分けよう"); return; }
    // Beside what lies there already.
    float most = -1, best = 0; foreach (float x in new[] { 0, -.055f, .055f }) { float near = .055f; for (int i = 0; i < volume.Inside.Length; i += 7) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var other && other != piece && fire.OnNet(soft.At(i))) near = Math.Min(near, MathF.Abs(soft.At(i).X - fire.NetMiddle.X - x)); if (near > most + .004f) (most, best) = (near, x); }
    own.Bring(grain, new(fire.NetMiddle.X + best, fire.Top + .035f, fire.NetMiddle.Y));
}
// A lump let go over the fire goes on the stick.
bool Over(int grain)
{
    int piece = soft.PieceOf(grain); if (piece < 0 || soft.HasBone(piece) || scene.Skin?.Covers(piece) == true) return false; Vector3 mean = default; int many = 0; for (int i = 0; i < volume.Inside.Length; i += 11) if (volume.Inside[i] && soft.PieceOf(i) == piece) { mean += soft.At(i); many++; } mean /= Math.Max(1, many);
    bool At(Vector3 p) => MathF.Abs(p.X - scene.Fire!.Middle.X) < .16f && MathF.Abs(p.Z - scene.Fire.Middle.Y) < .18f; return At(mean) || At(soft.Hand); // a heavy lump trails behind the hand
}
void Spear(int grain)
{
    if (scene.Spit is { ByHand: true } own) { if (own.PickUp(grain)) Say("", scene.Spits.All(s => s.Loaded) ? "棒には、もう肉が刺さっている" : Refused(soft.PieceOf(grain)) ?? (scene.Fire is { Net: true } ? "素手では焼けない。網に載せるか、木の棒に刺そう" : "素手では焼けない。木の棒に刺そう")); return; }
    switch (scene.Spit!.Take(grain)) { case MeatSpit.Answer.Taken: Say("", "串には、もう肉が刺さっている"); break; case MeatSpit.Answer.TooBig: Say("", "大きすぎて串に刺せない。切り分けよう"); break; case MeatSpit.Answer.TooSmall: Say("", "小さすぎて串に刺せない"); break; }
}
// The plate as it is now, without words, small enough for the last picture of the evening.
void Photograph() => night!.Photo = Print();
Texture2DAsset Print()
{
    const int wide = 860, high = 574; presenter.EndPresent(); scene.Move(); presenter.Present(scene.Frame(tick, Shown()), true); byte[] all = Taken(), small = new byte[wide * high * 4]; var dish = scene.Dish!;
    var view = scene.Camera().ViewProjection; Vector2 On(Vector3 p) { var c = Vector4.Transform(new Vector4(p, 1), view); return new((c.X / c.W * .5f + .5f) * 1920, (c.Y / c.W * .5f + .5f) * 1080); }
    bool kettle = served is { Pot: true }; var centre = kettle ? scene.Larder!.Pot + new Vector3(0, MeatLarder.Tall * .7f, 0) : new(dish.Middle.X, dish.Floor, dish.Middle.Y); var middle = On(centre); float tall = 0; for (int n = 0; n < 24; n++) { var (s, c) = MathF.SinCos(n * MathF.Tau / 24); var d = On(kettle ? centre + new Vector3(c, 0, s) * (MeatLarder.Inner * 1.1f) : new(dish.Middle.X + c * MeatDish.Edge, dish.Base + MeatDish.Rim, dish.Middle.Y + s * MeatDish.Edge)) - middle; tall = Math.Max(tall, Math.Max(MathF.Abs(d.Y), MathF.Abs(d.X) * high / wide)); }
    tall = Math.Clamp(tall * 2.36f, 200, 1080); float across = tall * wide / high; middle = new(Math.Clamp(middle.X, across / 2, 1920 - across / 2), Math.Clamp(middle.Y, tall / 2, 1080 - tall / 2)); float step = tall / high, x0 = middle.X - across / 2, y0 = middle.Y - tall / 2;
    Parallel.For(0, high, y => { for (int x = 0; x < wide; x++) for (int k = 0; k < 4; k++) { float sum = 0; for (int b = 0; b < 2; b++) for (int a = 0; a < 2; a++) { float u = Math.Clamp(x0 + (x + .25f + .5f * a) * step - .5f, 0, 1918), v = Math.Clamp(y0 + (y + .25f + .5f * b) * step - .5f, 0, 1078); int i = (int)u, j = (int)v; float fu = u - i, fv = v - j; int at = (j * 1920 + i) * 4 + k; sum += (all[at] * (1 - fu) + all[at + 4] * fu) * (1 - fv) + (all[at + 7680] * (1 - fu) + all[at + 7684] * fu) * fv; } small[(y * wide + x) * 4 + k] = k == 3 ? (byte)255 : (byte)(255 * MathF.Pow(sum / 1020, .82f) + .5f) /* printed a little lighter */; } });
    return new(wide, high, small);
}
// The heap of salt beside the plate.
bool OnSalt(Vector2 at) { if (scene.Dish is not { } dish) return false; var p = Level(at, dish.Heap.Y); return Vector2.Distance(new(p.X, p.Z), new(dish.Heap.X, dish.Heap.Z)) < .030f; }
// A pinch of salt: while it is held over the plate, grains fall below the pointer, more of them when the hand moves.
void Strew(Hand hand)
{
    if (!hand.Salting || scene.Dish is not { } dish || !salting && OnSalt(hand.Last)) { hand.Sown = hand.Last; return; } float moved = Vector2.Distance(hand.Last, hand.Sown); hand.Sown = hand.Last; hand.Pinch += (salting ? .34f : .12f) + Math.Min(1.4f, moved * 90);
    for (; hand.Pinch >= 1; hand.Pinch--)
    {
        var random = Random.Shared; float a = random.NextSingle() * MathF.Tau, d = .030f * MathF.Sqrt(random.NextSingle()); var at = hand.Last + new Vector2(MathF.Cos(a) * d * 9 / 16, MathF.Sin(a) * d);
        if (scene.Larder is { } larder)
        {
            // Into the pot it melts; on mushrooms and herbs it sinks in.
            var (eye, way) = scene.Ray(at); var meat = scene.Pick(at); float far = meat is { } m ? Vector3.Distance(eye, m.Point) : float.MaxValue;
            if (larder.Pick(eye, way, 0) is { } find && find.Far < far) { if (larder.Inside(find.Thing)) larder.Salt += MeatDish.Pinch * 2; else find.Thing.Salt += MeatDish.Pinch; dish.Strew(eye + way * find.Far, -2, default, default); continue; }
            if (larder.PickPot(eye, way) is { Open: true } pot) { larder.Salt += MeatDish.Pinch * 2; var p2 = eye + way * pot.Far; dish.Strew(p2 with { Y = larder.Surface }, -2, default, default); continue; }
        }
        if (scene.Pick(at) is { } hit && soft.Shell(hit.Grain, hit.Point) is { } side) { dish.Strew(hit.Point, hit.Grain, side.Spot, side.Normal); continue; }
        var p = Level(at, dish.Floor); if (dish.Top(p) is { } wood) dish.Strew(Level(at, wood.High) with { Y = wood.High + .0004f }, -1, default, default);
    }
}
// The words beside the pointer while nothing is held.
void Hover(Hand hand)
{
    bool idle = night is { Playing: true, Lighting: false } && !hand.Holding && !hand.Peeling && !hand.Cutting && !hand.Looking && !meal.Active && turning is null && stow is null && !hand.Rolling && !hand.Staking && !hand.Shifting && !hand.Salting && !scene.Busy && !Buttons().Any(b => MeatWords.Inside(b.At, pointed)); if (!idle) { mark = ""; quiet = 0; return; }
    // The hands rest, and the meat on the other stick is ready while this one is not: that one becomes the one in question, its words and its button with it.
    if (++quiet > 40 && night!.Near && scene.Spit is { ByHand: true, Roasting: true } here && !night.Ready(here) && scene.Spits.FirstOrDefault(s => s != here && s.Roasting && night.Ready(s)) is { } called) scene.Spit = called;
    if (tick % 6 != 0) return;
    var under = Under(pointed);
    if (AtKnife(pointed)) { mark = night!.Armed ? "包丁を置く" : "包丁を取る"; return; } if (night!.Armed && !(night.Serving && OnSalt(pointed)) && !(Meant(pointed, under) is { ByHand: true, Now: MeatSpit.Hold.Lying or MeatSpit.Hold.Laid } wooden && (under.Kind == What.Meat ? wooden.Carries(soft.PieceOf(under.Grain)) : wooden.Under(scene.Eye, scene.Ray(pointed).Direction) is not null))) { mark = under.Kind == What.Nothing ? "切る／クリックで包丁を置く" : "切る"; return; }
    if (night!.Serving) { mark = night.Tasting ? under.Kind == What.Meat ? "食べる" : "" : OnSalt(pointed) ? "塩をつまむ" : under.Kind == What.Meat ? "つまむ／クリックで裏返す" : "切る"; return; }
    if (Meant(pointed, under) is { ByHand: true } own)
    {
        var (eye, way) = scene.Ray(pointed); bool wood = own.Under(eye, way) is { } far && (under.Kind == What.Nothing || far < Vector3.Distance(eye, under.At) + .006f), on = under.Kind == What.Meat && own.Carries(soft.PieceOf(under.Grain));
        if (wood || on) { mark = own.Now switch { MeatSpit.Hold.Lying => "棒をつかむ", MeatSpit.Hold.Laid => "持ち上げる", MeatSpit.Hold.Planted when !night!.Near => "持ち上げる", MeatSpit.Hold.Planted => wood ? "火のまわりを動かす" : night!.Ready(own) ? "回す／クリックでかじる" : "左右になぞって回す", _ => "" }; return; }
        if (own.Now == MeatSpit.Hold.Planted && night!.Near && under.Kind == What.Nothing) { mark = "左右になぞって回す"; return; }
    }
    else if (scene.Spit is { Loaded: true } spit) { bool on = under.Kind == What.Meat && spit.Carries(soft.PieceOf(under.Grain)); if (on || night!.Near && under.Kind == What.Nothing) { mark = on && night!.Cooked ? "回す／クリックでかじる" : "上下に動かして回す"; return; } }
    mark = under.Kind switch { What.Hide => "皮をつまむ", What.Covered => "切る", What.Meat => night!.Now is MeatNight.Aim.Grill or MeatNight.Aim.Eat && !soft.HasBone(soft.PieceOf(under.Grain)) ? "つかむ／クリックで裏返す" : "つかむ", _ => "切る" };
}
void ToStages() { Next = "menu"; leaving = true; }
// The way out of a stage. What was done in it is lost, so it asks once.
void Out(List<(string Text, UiBounds At, Action<Hand> Press)> list)
{
    if (mode is not ("night" or "play")) return; if (!asking) { list.Add(("ステージ選択", new(60, 1000, 216, 60), _ => asking = true)); return; }
    list.Add(("やめて選びに戻る", new(60, 1000, 272, 60), _ => ToStages())); list.Add(("続ける", new(356, 1000, 132, 60), _ => asking = false));
}
List<(string Text, UiBounds At, Action<Hand> Press)> Buttons()
{
    var list = new List<(string, UiBounds, Action<Hand>)>(); if (free) return FreeButtons(); if (night is null) { Out(list); if (!asking && scene.Kindle is not { Active: true }) for (int n = 0; n < Tools.Length; n++) { int own = n; list.Add((Tools[n], new(620 + n * 180, 1000, 160, 60), _ => tool = own)); } return list; } float y = 44; void Right(string text, Action<Hand> press) { float w = text.Length * 28 + 48; list.Add((text, new(1860 - w, y, w, 60), press)); y += 76; }
    void Read(float x, float y) { if (book!.Pages.Count > 0) list.Add(("記録帳", new(x, y, 132, 60), _ => { reading = true; leaf = 0; })); }
    if (reading) { int last = (book!.Pages.Count - 1) / MeatWords.Cards; if (leaf > 0) list.Add(("新しい皿", new(650, 996, 160, 60), _ => leaf--)); list.Add(("閉じる", new(894, 996, 132, 60), _ => reading = false)); if (leaf < last) list.Add(("前の皿", new(1110, 996, 132, 60), _ => leaf++)); return list; }
    if (night!.Now == MeatNight.Aim.Title) { if (night.Since > 1.6f) { Read(1728, 60); list.Add(("ステージ選択", new(60, 1000, 216, 60), _ => ToStages())); list.Add(("すぐに焼く", new(60, 60, 188, 60), _ => { Next = "camp"; leaving = true; })); } return list; }
    if (night.Now == MeatNight.Aim.Plate) { if (night.Since > 3) { Read(574, 832); list.Add(("もう一度", new(730, 832, 160, 60), h => { h.Clear(); NewNight(); })); list.Add(("ステージ選択", new(934, 832, 216, 60), _ => ToStages())); } return list; }
    Out(list); if (asking || !night.Playing) return list; if (!night.Lit && !night.Away && scene.Kindle!.Now == MeatKindle.Step.Drill) Right("先に肉をさばく", Leave); if (!night.Lit && night.Away) Right("焚き火へ", Leave);
    if (!night.Lighting && !meal.Active) { if (night.Bites > 0) Right("ごちそうさま", h => { if (!h.Holding && EndNight()) { said = null; sound?.Praise(); } }); if (scene.Spit is { Loaded: true } full && !scene.Busy && !(full.ByHand && full.Now == MeatSpit.Hold.Carried) && !(night.Serving && !night.Ready(full))) Right(full.ByHand ? night.Ready(full) ? "皿に盛る" : "棒から外す" : "串から外す", _ => { bool ready = scene.Dish is not null && night.Ready(full); full.Off(ready ? scene.Dish : null); if (ready) night.Serve(); }); if (!night.Serving && night.NetReady && night.NetGrain >= 0 && !scene.Busy && !(scene.Spit is { Loaded: true } other && night.Ready(other) && night.Near)) Right("皿に盛る", _ => { if (soft.PieceOf(night.NetGrain) >= 0 && scene.Spit!.Bring(night.NetGrain, default, scene.Dish)) night.Serve(); }); if (night.Serving && !night.Tasting && night.OnDish > 0) Right("いただきます", h => { if (!h.Holding) { Photograph(); night.StartEating(); sound?.Praise(); } }); if (night.Frying && !night.Near) Right("火に寄る", _ => night.Look(0)); if (night.Near || night.Serving) Right("台を見る", _ => night.Look(1)); if (scene.Dish is { Out: true } && !night.Serving) Right("皿を見る", _ => night.Look(2)); if (night.Now is MeatNight.Aim.Hide or MeatNight.Aim.Meat) Right("脚を裏返す", h => StartTurning(h, LegChecks.BoneGrain(volume))); }
    return list;
}
void Leave(Hand hand) { if (hand.Peeling || hand.Holding || hand.Cutting || meal.Active) return; if (night!.Turn()) { hand.Rubbing = null; hand.Looking = false; said = null; hinted = ""; } }
// Between two steps of the meat. When the aim changes and the hands are empty, the eye moves over once, slowly; the player's own turn of the view ends that.
void Evening(Hand hand)
{
    if (scene.Fire is { } hearth) hearth.AtBoard += ((night!.Playing && !night.Lighting && !night.Near ? 1 : 0) - hearth.AtBoard) * .025f;
    // Nothing stays in the ashes: a lump that slid off the rock is picked up as soon as the hands are free.
    if (night!.Astray is { Grain: >= 0 } lost && night is { Playing: true, Lighting: false } && !scene.Busy && scene.Spit is { } stick && !hand.Staking && !hand.Holding && !hand.Peeling && !hand.Cutting && !meal.Active && turning is null && stow is null && soft.PieceOf(lost.Grain) >= 0 && ++fallen > 30) { fallen = 0; if (lost.Fire && !stick.Loaded && !stick.ByHand) Spear(lost.Grain); else if (stick.PickUp(lost.Grain)) Say("", "落ちた肉を拾い上げた"); }
    foreach (var one in scene.Spits) { if (one.Popped > 0) { sound?.Stab(one.Popped); one.Popped = 0; } one.Show(); } night!.Cutting = hand.Cutting; night.Step(1 / 60f); Hover(hand); if (night.Lighting) { glide = null; scene.Watch(1 / 60f); Guide(scene.Kindle!); } if (night.News is { } news) { night.News = null; Say("", news); }
    Strew(hand); if ((night.Now != aimed || night.Away != wasAway || night.Near != wasNear || (night.Serving, night.Tasting, night.Roasting) != wasServing) && turning is null && !hand.Peeling && !hand.Holding && !hand.Cutting && !hand.Staking && !meal.Active)
    {
        bool same = aimed is MeatNight.Aim.Grill or MeatNight.Aim.Eat && night.Now is MeatNight.Aim.Grill or MeatNight.Aim.Eat; aimed = night.Now; wasAway = night.Away; if (night.Near != wasNear || (night.Serving, night.Tasting, night.Roasting) != wasServing) same = false; wasNear = night.Near; wasServing = (night.Serving, night.Tasting, night.Roasting); if (!same && !night.Lighting && night.View is not null) glide = (0, (scene.Yaw, scene.Pitch, scene.Distance, scene.Target));
    }
    if (stow is { } laid && scene.Skin is { } off)
    {
        float t = laid.Tick / 110f; var end = new Vector3(-.40f, scene.BoardTop + .10f, -.12f); var over = new Vector3((laid.From.X + end.X) / 2, scene.BoardTop + .34f, (laid.From.Z + end.Z) / 2); float u = Smooth(Math.Min(1, t)); off.MoveHand(Vector3.Lerp(Vector3.Lerp(laid.From, over, u), Vector3.Lerp(over, end, u), u));
        stow = laid with { Tick = laid.Tick + 1 }; if (laid.Tick > 150) { off.Release(); stow = null; }
    }
    if (glide is { } g && night.View is { } to && !meal.Active) { float at = g.At + 1 / Math.Max(132, 86 * MathF.Abs(to.Yaw - g.From.Yaw)) /* never faster than a head turns */, t = Smooth(at); scene.Yaw = float.Lerp(g.From.Yaw, to.Yaw, t); scene.Pitch = float.Lerp(g.From.Pitch, to.Pitch, t); scene.Distance = float.Lerp(g.From.Distance, to.Distance, t); scene.Target = Vector3.Lerp(g.From.Target, to.Target, t); glide = at >= 1 ? null : g with { At = at }; }
}
UiLayer? Spoken() => said is { } s ? words.Layer(s.Title, s.Words, s.Detail, s.Stars, (tick - saidAt) / (mode == "eat" ? 30f : 60f)) : null;

// ---- free: one finger, three rules. Touch a thing and move it; tap a tool to take it up; draw over nothing to look round. ----
void NewCamp()
{
    gauge = null; salting = false; served = null; potting = false; slipped = -1; dosed = 0; settling = null; sent.Clear();
    turning = null; held = null; armed = helping = false; line = null; chop = null; soft.Chosen = null; before = null; roasting = null; laid = -1; hovered = -1; cooking = 0; flat = null; glide = null; nearer = false; aside = []; NewMeat(); meal.Dish = scene.Dish; scene.Heat.Tempo = p => aside.Contains(p) ? MeatHeat.Resting : scene.Larder!.Potted.Contains(p) ? 2 : scene.Spits.Any(s => s.Carries(p)) ? 1 : .6f; /* a roast on a stick takes long enough */ if (scene.Fire is { } f) f.AtBoard = 3;
    scene.Larder!.Ground = p => Floor(p); gauge = new(volume, soft, scene.Heat);
    int Of(int kind) => Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && volume.Kind![i] == kind).GroupBy(soft.PieceOf).MaxBy(g => g.Count())!.Key;
    var flatly = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2); Quaternion Yawed(float a, Quaternion q) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, a) * q; float on = scene.BoardTop + .0005f;
    soft.Put(Of(4), Yawed(.25f, Quaternion.Identity), new(-.06f, -.13f), on); soft.Put(Of(2), Yawed(.4f, flatly), new(-.17f, .05f), on); soft.Put(Of(1), Yawed(-.3f, flatly), new(-.02f, .06f), on); soft.Put(Of(3), Yawed(.9f, Quaternion.Identity), new(.13f, .05f), on);
    scene.Refresh(all: true); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide;
}
// The highest thing to lie on below a point.
float Floor(Vector3 p)
{
    var f = scene.Fire!; float high = f.Ground; if (MathF.Abs(p.X) < soft.BoardHalf.X && MathF.Abs(p.Z) < soft.BoardHalf.Y) high = scene.BoardTop; if (f.Bed(p) is { } bed) high = Math.Max(high, bed.High); if (f.OnNet(p with { Y = f.Top }, 0)) high = Math.Max(high, f.Top); if (scene.Dish!.Top(p) is { } wood) high = Math.Max(high, wood.High); return high;
}
// The place the finger points at, so far above whatever lies there.
Vector3? Place(Vector2 at, float lift)
{
    var (eye, way) = scene.Ray(at); for (float s = .10f; s < 2.6f; s += .008f) { var p = eye + way * s; float y = Floor(p) + lift; if (p.Y > y) continue; var d = new Vector2(p.X - .22f, p.Z - .16f); if (d.Length() > .72f) d *= .72f / d.Length(); p = new(d.X + .22f, 0, d.Y + .16f); return p with { Y = Floor(p) + lift }; } return null;
}
// ---- the grate is small and far away: meat brought near it is drawn over it, to the free place that is nearest ----------------
Vector2[] Corners() { var f = scene.Fire!; Vector2 C(int x, int z) => Screen(new(f.NetMiddle.X + x * MeatFire.NetHalf.X, f.Top, f.NetMiddle.Y + z * MeatFire.NetHalf.Y)); return [C(-1, -1), C(1, -1), C(1, 1), C(-1, 1)]; }
bool ByGrate(Vector2 at)
{
    // Inside the frame as seen, or less than a finger's width outside it.
    var full = new Vector2(16f / 9, 1); var c = Corners(); bool inside = true; float near = 9; for (int n = 0; n < 4; n++) { Vector2 a = c[n] * full, d = c[(n + 1) % 4] * full - a, p = at * full - a; inside &= d.X * p.Y - d.Y * p.X >= 0; near = Math.Min(near, Vector2.Distance(p, d * Math.Clamp(Vector2.Dot(p, d) / Math.Max(1e-8f, d.LengthSquared()), 0, 1))); } return inside || near < .050f;
}
Vector3 OnGrate(int grain, Vector2 at, float lift)
{
    var f = scene.Fire!; int piece = soft.PieceOf(grain); var box = new Dictionary<int, (Vector2 Low, Vector2 High)>(); for (int i = 0; i < volume.Inside.Length; i += 13) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var q && soft.At(i) is var g && (q == piece || f.OnNet(g))) { var b = box.GetValueOrDefault(q, (new(9), new(-9))); var v = new Vector2(g.X, g.Z); box[q] = (Vector2.Min(b.Item1, v), Vector2.Max(b.Item2, v)); }
    var half = box.TryGetValue(piece, out var own) ? (own.High - own.Low) / 2 : new(.03f); var room = Vector2.Max(MeatFire.NetHalf - half, Vector2.Zero); var want = Vector2.Clamp(Level(at, f.Top) is var l ? new Vector2(l.X, l.Z) - f.NetMiddle : default, -room, room);
    var best = want; float least = float.MaxValue; for (int x = -8; x <= 8; x++) for (int z = -2; z <= 2; z++) { var p = x == 0 && z == 0 ? want : Vector2.Clamp(want + new Vector2(x, z * 1.5f) * .014f, -room, room); float cost = (p - want).Length(); foreach (var (q, b) in box) if (q != piece) { var over = half + (b.High - b.Low) / 2 - Vector2.Abs(p + f.NetMiddle - (b.High + b.Low) / 2); if (over.X > 0 && over.Y > 0) cost += 5 * Math.Min(over.X, over.Y); } if (cost < least - 1e-5f) (best, least) = (p, cost); }
    return new(f.NetMiddle.X + best.X, f.Top + lift, f.NetMiddle.Y + best.Y);
}
// Over the embers it is drawn to the middle: from their edge and from the logs there it would slide off.
Vector3 Bedded(Vector3 p, float lift) { var f = scene.Fire!; if (!f.Over(p)) return p; p = new(f.Middle.X + (p.X - f.Middle.X) * .35f, 0, f.Middle.Y + .01f + (p.Z - f.Middle.Y) * .25f); return p with { Y = Floor(p) + lift }; }
// ---- the knife: seen from straight above, a line is drawn, and when the finger lets go the blade falls along it, plumb down ----
Vector2? Flat(Vector2 at) { var (o, d) = scene.Ray(at); if (d.Y > -.05f) return null; var p = o + d * ((scene.Target.Y - o.Y) / d.Y); return new(p.X, p.Z); }
Vector2 Seen(Vector2 p) => Screen(new(p.X, scene.Target.Y, p.Y));
MeatLine? Drawn(Vector2 from, Vector2 to) => Flat(from) is { } a && Flat(to) is { } b && Vector2.Distance(a, b) > .012f ? new(a, b, lumps) : null;
// Every lump that is not on a stick.
List<MeatLine.Lump> Lumps()
{
    const int each = 3; var all = new Dictionary<int, (int Grain, List<Vector2> At, float Low, float High)>(); for (int i = 0; i < volume.Inside.Length; i += each) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var p) { var g = soft.At(i); var one = all.TryGetValue(p, out var got) ? got : (i, [], float.MaxValue, float.MinValue); one.At.Add(new(g.X, g.Z)); all[p] = (one.Grain, one.At, Math.Min(one.Low, g.Y), Math.Max(one.High, g.Y)); }
    return [.. all.Where(l => !scene.Spits.Any(s => s.Carries(l.Key))).Select(l => new MeatLine.Lump(l.Value.Grain, [.. l.Value.At], (float)(each * volume.H * volume.H * volume.H * 1.06e6), l.Value.Low, l.Value.High))];
}
void Chop(MeatLine at)
{
    var own = at.Parts.Select(p => soft.PieceOf(p.Of.Grain)).ToHashSet(); var chosen = new bool[volume.Inside.Length]; for (int i = 0; i < chosen.Length; i++) chosen[i] = volume.Inside[i] && own.Contains(soft.PieceOf(i));
    chop = (0, at, chosen, []); glide = null; learnt = true;
}
(int Tick, MeatLine At, bool[] Chosen, (int Grain, Vector3 By)[] Apart)? Fall((int Tick, MeatLine At, bool[] Chosen, (int Grain, Vector3 By)[] Apart) c)
{
    int n = c.Tick + 1; if (n <= reach)
    {
        // The blade is set on and presses the meat down before it bites.
        var (a, b) = Edge(c.At, 0); if (n == 1) { float high = c.At.Parts.Max(p => p.Of.High); soft.PokeLine(a with { Y = high }, b with { Y = high }, .016f); Feel(.35f); sound?.Slice(); } soft.PokeBy(new(0, -.006f * n / reach, 0)); return c with { Tick = n };
    }
    if (n <= fall)
    {
        var (a, b) = Edge(c.At, (n - reach) / (float)(fall - reach)); soft.Chosen = c.Chosen; long t = Stopwatch.GetTimestamp(); if (n == reach + 1) { soft.LiftBlade(); var (a0, b0) = Edge(c.At, 0); soft.Slice(a0, b0); } soft.Slice(a, b); soft.PokeEnd(); scene.Refresh(); falling.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); soft.Chosen = null; if (n % 4 == 0) Feel(.2f); if (n < fall) return c with { Tick = n };
        // What lies on one side goes a little to that side, the lighter the further.
        soft.LiftBlade(); sound?.Rock(); Feel(1); var sides = new Dictionary<int, (int Grain, int Left, int Right)>(); for (int i = 0; i < c.Chosen.Length; i += 3) if (c.Chosen[i] && soft.PieceOf(i) is >= 0 and var p) { var g = soft.At(i); bool left = Vector2.Dot(new Vector2(g.X, g.Z) - c.At.Start, c.At.Side) > 0; var s = sides.GetValueOrDefault(p, (i, 0, 0)); sides[p] = (s.Item1, s.Item2 + (left ? 1 : 0), s.Item3 + (left ? 0 : 1)); }
        float all = sides.Values.Sum(s => s.Left + s.Right); var way = new Vector3(c.At.Side.X, 0, c.At.Side.Y); return c with { Tick = n, Apart = [.. sides.Values.Where(s => Math.Min(s.Left, s.Right) < .1f * (s.Left + s.Right)).Select(s => (s.Grain, way * ((s.Left > s.Right ? 1 : -1) * (.003f + .012f * (1 - (s.Left + s.Right) / all)) / open)))] };
    }
    if (n <= fall + open) foreach (var (grain, by) in c.Apart) soft.Shift(soft.PieceOf(grain), by); return n > fall + open ? null : c with { Tick = n };
}
// The handle is on the side of the line that is nearer to the viewer, or to the right; true: where the line was begun.
bool Turned(MeatLine l) { var d = Seen(l.At(l.Length)) - Seen(l.At(0)); return d.Y + .3f * d.X < 0; }
// The sharp edge on its way down, a little longer than the meat it parts. Pushed forward the point goes in first, drawn back the heel follows, and at the bottom it lies level.
(Vector3 A, Vector3 B) Edge(MeatLine l, float t)
{
    float down = t < .35f ? .32f * Smooth(t / .35f) : .32f + .68f * Smooth((t - .35f) / .65f), lean = .013f * MathF.Sin(MathF.Min(1, t / .75f) * MathF.PI) * (Turned(l) ? -1 : 1), high = l.Parts.Max(p => p.Of.High) + .004f, low = l.Parts.Min(p => p.Of.Low) - .006f, y = float.Lerp(high, low, down);
    Vector2 a = l.At(l.Parts.Min(p => p.From) - .012f), b = l.At(l.Parts.Max(p => p.To) + .012f); return (new(a.X, Math.Max(low, y - lean), a.Y), new(b.X, Math.Max(low, y + lean), b.Y));
}
// The knife as seen: its point starts at the near end, is pushed along the line and drawn back.
(Vector3, Vector3, Vector3) Blade((int Tick, MeatLine At, bool[] Chosen, (int Grain, Vector3 By)[] Apart) c)
{
    var l = c.At; bool other = Turned(l); float t = Math.Clamp((c.Tick - reach) / (float)(fall - reach), 0, 1), from = l.Parts.Min(p => p.From) - .012f, to = l.Parts.Max(p => p.To) + .012f, set = Smooth(Math.Min(1, c.Tick / (float)reach)); var (a, b) = Edge(l, t); if (other) { (a, b) = (b, a); (from, to) = (l.Length - to, l.Length - from); }
    float tip = t < .35f ? float.Lerp(from, from - .035f, Smooth(t / .35f)) : float.Lerp(from - .035f, from + .010f, Smooth((t - .35f) / .65f)); tip = float.Lerp(l.Length, tip, set); float size = Math.Max(.25f, (to - from) * 1.6f + .06f), off = Smooth((c.Tick - fall) / (float)open);
    float slope = (b.Y - a.Y) / Math.Max(.01f, to - from); Vector3 At(float s) { var p = l.At(other ? l.Length - s : s); return new(p.X, a.Y + slope * (s - from) + (1 - set) * .03f + off * .09f, p.Y); } return (At(tip + size), At(tip), Vector3.Normalize(new(l.Side.X * turned, -1, l.Side.Y * turned)));
}
// The knife while the line is drawn: it waits at the near end of the line, so that it never hides what is about to be cut.
(Vector3, Vector3, Vector3) Waiting(MeatLine l)
{
    bool other = Turned(l); var tip = l.At(other ? 0 : l.Length); var p = l.At(other ? -.25f : l.Length + .25f); float y = scene.Target.Y + .012f; return (new(p.X, y + .03f, p.Y), new(tip.X, y, tip.Y), Vector3.Normalize(new(l.Side.X * turned, -1, l.Side.Y * turned)));
}
void Feel(float strong) => MeatProgram.Tap?.Invoke(strong);
(Vector2 From, Vector2 To)? Lesson()
{
    if (learnt || shown is not { } way || !armed || before is null || glide is not null || chop is not null || playing is { Lining: true }) return null; float t = (tick - taken) / 60f % 2.4f; return t < 1.9f ? (way.A, Vector2.Lerp(way.A, way.B, .06f + .94f * Smooth((t - .3f) / 1.1f))) : null;
}
MeatAim Shape(int grain) { long t = Stopwatch.GetTimestamp(); var view = scene.Camera().ViewProjection; var aim = new MeatAim(scene.Shell(soft.PieceOf(grain)).Select(p => { var c = Vector4.Transform(new Vector4(p, 1), view); return new Vector2(c.X / c.W * .5f + .5f, c.Y / c.W * .5f + .5f); })); shaping.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); if (shaping.Count > 4000) shaping.Clear(); return aim; }
void Fly((float Yaw, float Pitch, float Distance, Vector3 Target) to) { glideTo = to; glide = (0, (scene.Yaw, scene.Pitch, scene.Distance, scene.Target)); }
// ---- the roast is what one comes for: what is put to the fire is seen from close by, until the player goes back ----------------
void Watch(MeatSpit? stick, int grain) { var back = roasting?.Back ?? (nearer ? Wide : (scene.Yaw, scene.Pitch, scene.Distance, scene.Target)); nearer = false; roasting = (stick, grain, back); Fly(Roast()); }
(float Yaw, float Pitch, float Distance, Vector3 Target) Roast()
{
    var (stick, grain, back) = roasting!.Value; if (stick is not null) { var v = stick.View(stick.At); bool two = stick.Other?.Roasting == true; return (v.Yaw, v.Pitch, v.Distance * (two ? .88f : .76f), two ? v.Target : Vector3.Lerp(v.Target, stick.At, .45f)); }
    if (grain == Plate) { var d = scene.Dish!; var middle = new Vector3(d.Middle.X, d.Floor + .012f, d.Middle.Y); return (.08f, .84f, .43f, Vector3.Lerp(middle, d.Heap with { Y = middle.Y }, .22f)); } // the salt beside it is in the picture
    if (grain == Kettle) { var k = scene.Larder!; return (.06f, .86f, .36f, k.Pot + new Vector3(0, MeatLarder.Tall * .72f, 0)); }
    if (grain == Grate) { var f = scene.Fire!; return (Math.Clamp(back.Yaw, -.3f, .5f), .62f, .40f, new(f.NetMiddle.X, f.Top, f.NetMiddle.Y + .012f)); }
    int piece = soft.PieceOf(grain), many = 0; Vector3 mean = default; foreach (var p in scene.Shell(piece)) { mean += p; many++; } return many == 0 ? back : (Math.Clamp(back.Yaw, -.3f, .5f), .50f, .36f, mean / many + new Vector3(0, .012f, 0));
}
void Unwatch() { salting = false; if (roasting is not { } w) return; roasting = null; Fly(w.Back); }
// The plate is watched like a roast, with what lies on it: put in order, salted, sliced and eaten there.
bool OnPlate(int grain) => soft.PieceOf(grain) >= 0 && scene.Dish!.Over(soft.At(grain));
bool Served() { for (int i = 0; i < volume.Inside.Length; i += 37) if (volume.Inside[i] && OnPlate(i)) return true; return scene.Larder!.Things.Any(OnDish); }
bool OnDish(MeatLarder.Thing t) => !t.Held && t.Eaten < 0 && scene.Dish!.Over(t.At) && !scene.Larder!.Inside(t);
// ---- mushrooms, herbs and the pot --------------------------------------------------------------------------------------------
// Whether a finger there means the pot: over its opening, or less than a finger's width beside it.
bool ByPot(Vector2 at) { var l = scene.Larder!; if (l.PotHeld) return false; var full = new Vector2(16f / 9, 1); var middle = Screen(l.Pot + new Vector3(0, MeatLarder.Tall, 0)); float wide = Vector2.Distance(Screen(l.Pot + new Vector3(MeatLarder.Inner, MeatLarder.Tall, 0)) * full, middle * full); var d = (at - middle) * full; d.Y *= 1.25f; return d.Length() < wide + .030f; }
bool Tight(Vector3 at) => scene.Larder!.InPot(at);
bool Fits(int grain) { int piece = soft.PieceOf(grain); if (piece < 0 || soft.HasBone(piece)) return false; Vector2 sum = default; int many = 0; for (int i = 0; i < volume.Inside.Length; i += 7) if (volume.Inside[i] && soft.PieceOf(i) == piece) { var p = soft.At(i); sum += new Vector2(p.X, p.Z); many++; } sum /= Math.Max(1, many); float far = 0; for (int i = 0; i < volume.Inside.Length; i += 7) if (volume.Inside[i] && soft.PieceOf(i) == piece) { var p = soft.At(i); far = Math.Max(far, Vector2.Distance(new(p.X, p.Z), sum)); } return far < MeatLarder.Inner * .94f; }
bool Netted() { for (int i = 0; i < volume.Inside.Length; i += 37) if (volume.Inside[i] && soft.PieceOf(i) >= 0 && scene.Fire!.OnNet(soft.At(i)) && !scene.Larder!.Potted.Contains(soft.PieceOf(i))) return true; return scene.Larder!.Things.Any(t => t.Eaten < 0 && !t.Held && scene.Fire!.OnNet(t.At) && !scene.Larder.Inside(t)); }
// Where the pot would stand: anywhere near the fire that is on the grate.
Vector3 Stand(Vector2 at) { var f = scene.Fire!; var p = Level(at, f.Top); if (ByGrate(at) || Vector2.Distance(new(p.X, p.Z), f.Middle) < .24f) return new(f.NetMiddle.X, f.Top, f.NetMiddle.Y); p = Place(at, 0) ?? scene.Larder!.Pot; return p with { Y = scene.Larder!.PotFloorAt(p) }; }
void Things(Hand hand, PointerEventKind kind, bool tap, bool done)
{
    var l = scene.Larder!; if (hand.Thing is { } t)
    {
        if (!hand.Still && !t.Held) { t.Held = true; t.Below = float.NegativeInfinity; } edible = !done && t.Held && hand.Last.Y > Mouth - .10f; if (!done) return; hand.Thing = null; grating = false;
        if (!t.Held)
        {
            // A tap turns it over where it lies. On the plate it first brings the eye close.
            if (!tap) return; if (l.Inside(t)) { if (roasting is null) Watch(null, Kettle); return; } if (roasting is null && scene.Dish!.Over(t.At)) { Watch(null, Plate); return; } if (MeatLarder.Mushroom(t.What)) t.Over = !t.Over; return;
        }
        if (kind == PointerEventKind.Up && hand.Last.Y > Mouth) { t.Held = false; Swallow(t); return; }
        // A quick finger lets go before the thing has caught up: it still goes where the finger was.
        if (kind == PointerEventKind.Up) { var (to2, pot2, _) = Bound(t, hand.Last, hand.Grip); if (Vector2.Distance(new(to2.X, to2.Z), new(t.At.X, t.At.Z)) > .012f) { sent.Add((t, pot2 ? to2 - l.Pot : to2, pot2, tick)); return; } }
        Down(t); return;
    }
    if (roasting?.Grain == Kettle && hand.Pot && !l.PotHeld)
    {
        // From close by a finger in the broth stirs; the pot itself is moved from further away.
        if (!hand.Still) { var m = Screen(new Vector3(l.Pot.X, l.Surface, l.Pot.Z)); var full = new Vector2(16f / 9, 1); Vector2 a = (hand.Sown == default ? hand.Last : hand.Sown) * full - m * full, b = hand.Last * full - m * full; if (a.Length() > .03f && b.Length() > .03f) l.Stir(Math.Clamp(MathF.Atan2(a.X * b.Y - a.Y * b.X, Vector2.Dot(a, b)), -.2f, .2f)); } hand.Sown = hand.Last; if (done) { hand.Pot = false; hand.Sown = default; } return;
    }
    if (!hand.Still && !l.PotHeld) l.PotHeld = true; if (!done) return; hand.Pot = false; if (!l.PotHeld) { if (tap && roasting is null) Watch(null, Kettle); return; }
    var to = Stand(hand.Last); bool grate = to.X == scene.Fire!.NetMiddle.X && to.Z == scene.Fire.NetMiddle.Y && to.Y == scene.Fire.Top, full2 = grate && Netted(); if (full2) { Say("", "網の上の物をどけると、鍋を置ける"); to = hand.From; } settling = (to, grate && !full2);
}
// Where a find that the finger carries belongs, and whether that is the pot or the grate.
(Vector3 To, bool Pot, bool Net) Bound(MeatLarder.Thing t, Vector2 at, Vector2 grip)
{
    var l = scene.Larder!; var f = scene.Fire!; bool pot = ByPot(at), net = !pot && ByGrate(at); Vector3 goal;
    if (pot) { var p = Level(at, l.Rim); var d = new Vector2(p.X - l.Pot.X, p.Z - l.Pot.Z); float most = MeatLarder.Inner - t.Wide; if (d.Length() > most) d *= most / d.Length(); goal = new(l.Pot.X + d.X, l.Rim + .030f, l.Pot.Z + d.Y); }
    else if (net) { var p = Level(at + grip, f.Top); var room = MeatFire.NetHalf - new Vector2(t.Wide * .8f); goal = new(f.NetMiddle.X + Math.Clamp(p.X - f.NetMiddle.X, -room.X, room.X), f.Top + .022f, f.NetMiddle.Y + Math.Clamp(p.Z - f.NetMiddle.Y, -room.Y, room.Y)); }
    else { goal = Bedded(Place(at + grip, .030f) ?? t.At, .030f); goal.Y = Math.Max(goal.Y, t.Below + .020f); /* over the meat, not through it */ }
    return (goal, pot, net);
}
// One step of the way there, over the rims of things.
void Bring(MeatLarder.Thing t, Vector3 goal, bool pot)
{
    var l = scene.Larder!; if (Vector2.Distance(new(goal.X, goal.Z), new(t.At.X, t.At.Z)) > .05f) goal.Y = Math.Max(goal.Y, scene.BoardTop + .045f); if (Vector2.Distance(new(t.At.X, t.At.Z), new(l.Pot.X, l.Pot.Z)) < MeatLarder.Inner + t.Wide + .02f && !pot) { goal.Y = Math.Max(goal.Y, l.Rim + .02f); if (t.At.Y < l.Rim) goal = goal with { X = t.At.X, Z = t.At.Z }; }
    var step = (goal - t.At) * .22f; float quick = 2.4f / 60; if (step.Length() > quick) step *= quick / step.Length(); t.At += step;
}
// Finds are laid down one after the other, and more goes into a pot: the eye stays where it is. A tap on the pot or on the plate brings it close; that is said once.
void InPot2() { if (roasting?.Grain == Kettle || potHint) return; potHint = true; Say("", "鍋を軽く押すと、近くで見て塩を振れる"); }
void Down(MeatLarder.Thing t)
{
    t.Held = false; if (scene.Larder!.InPot(t.At, .02f)) InPot2(); else if (scene.Dish!.Over(t.At) && roasting?.Grain != Plate && !plateHint) { plateHint = true; Say("", "皿を軽く押すと、近くで見て塩を振れる"); }
}
void Swallow(MeatLarder.Thing t) { t.Eaten = 0; sound?.Chew(true, t.Browned ? .6f : .1f, .5f); Say("", t.Feel + (t.Salt > .02f ? "　塩がきいてる" : "")); }
// What is carried follows the finger, over the rims of things; the pot is set down before it is let go.
void Lardering(Hand hand)
{
    var l = scene.Larder!; if (hand.Thing is { Held: true } t)
    {
        (var goal, potting, grating) = Bound(t, hand.Last, hand.Grip); Bring(t, goal, potting);
    }
    else if (held is null) potting = grating = false;
    for (int n = sent.Count - 1; n >= 0; n--)
    {
        var (thing, to, pot, since) = sent[n]; var goal = pot ? to + l.Pot : to; Bring(thing, goal, pot); if (Vector2.Distance(new(goal.X, goal.Z), new(thing.At.X, thing.At.Z)) > .006f && tick - since < 150) continue;
        sent.RemoveAt(n); if (hand.Thing is null && hand.Grain < 0 && held is null && !hand.Pot && !hand.Staking && !hand.Salting && !armed && served is null) Down(thing); else thing.Held = false;
    }
    if (l.PotHeld)
    {
        var goal = settling is { } s ? s.To + new Vector3(0, .001f, 0) : Stand(hand.Last) + new Vector3(0, .025f, 0); float off = Vector2.Distance(new(goal.X, goal.Z), new(l.Pot.X, l.Pot.Z)); if (off > .01f) goal.Y = Math.Max(goal.Y, scene.BoardTop + .030f); if (off > .01f && l.Pot.Y < scene.BoardTop + .01f) goal = goal with { X = l.Pot.X, Z = l.Pot.Z };
        var step = (goal - l.Pot) * .14f; float quick = .8f / 60; if (step.Length() > quick) step *= quick / step.Length(); l.Carry(soft, l.Pot + step); if (settling is { } to && Vector3.Distance(l.Pot, goal) < .004f) { l.PotHeld = false; settling = null; }
    }
    // Which lumps are in the pot, and what they weigh.
    if (tick % 10 == 3)
    {
        var sum = new Dictionary<int, (Vector3 At, int Many)>(); for (int i = 0; i < volume.Inside.Length; i += 29) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var p) { var s = sum.GetValueOrDefault(p); sum[p] = (s.At + soft.At(i), s.Many + 1); } int carried = held is { } h ? soft.PieceOf(h.Grain) : -1; float grams = 0;
        foreach (var (p, s2) in sum) { bool now = l.InPot(s2.At / s2.Many, .01f) && !scene.Spits.Any(k => k.Carries(p)); if (p != carried) { if (now) l.Potted.Add(p); else l.Potted.Remove(p); } if (now) grams += s2.Many * 29 * .008f * 1.06f; } l.Potted.RemoveWhere(p => !sum.ContainsKey(p)); l.MeatGrams = grams;
    }
    // How salty is what the finger points at; the gauge stays with it after the finger is gone.
    if (salting && hand.Salting && tick % 6 == 0)
    {
        var (eye, way) = scene.Ray(hand.Last); if (l.PickPot(eye, way) is { Open: true }) dosed = l.Seasoned; else if (scene.Pick(hand.Last) is { } meat) { int piece = soft.PieceOf(meat.Grain); var own = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == piece).ToHashSet(); dosed = scene.Dish!.SaltOn(own) / (own.Count * .00848f) * 100; } else if (l.Pick(eye, way) is { } find) dosed = find.Thing.Salt / 25 * 100;
    }
    // The finished dish: its photograph is taken once the eye has come to rest.
    if (served is { Eating: true } d2 && !pictured && glide is null && tick - d2.At > 20) { pictured = true; book!.Add(d2.Page, Print()); }
    if (tick - curtain == 24) NextGuest();
}
// The dish is done: it is named after what is in it, looked at from the side, and written into the book. Nothing is lost by going back to it.
void Present(bool kettle)
{
    var l = scene.Larder!; var lumps3 = new Dictionary<int, List<int>>(); for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var p) { if (!lumps3.TryGetValue(p, out var own)) lumps3[p] = own = []; own.Add(i); }
    var on = lumps3.Where(q => kettle ? l.Potted.Contains(q.Key) : OnPlate(q.Value[q.Value.Count / 2]) && !l.Potted.Contains(q.Key) && !scene.Spits.Any(s => s.Carries(q.Key))).ToArray(); var meat = on.Select(q => Taste.Of(q.Value, volume, scene.Heat, scene.Dish)).ToArray(); var finds = l.Things.Where(t => kettle ? l.Inside(t) : OnDish(t)).ToArray();
    float grams = meat.Sum(m => m.Grams); bool venison = grams > 5, mushroom = finds.Any(t => MeatLarder.Mushroom(t.What)), herb = finds.Any(t => !MeatLarder.Mushroom(t.What)); var names = finds.Select(t => t.What).Distinct().Select(MeatLarder.Name).ToArray(); float Mean3(Func<Taste, float> of) => grams > 0 ? meat.Sum(m => of(m) * m.Grams) / grams : 0;
    // Cut thin: most of the meat, by weight, lies there in slices that are easy to bite through.
    bool sliced = venison && on.Sum(q => volume.Thick(q.Value) < MeatGuest.Thin ? q.Value.Count : 0) > .7f * on.Sum(q => q.Value.Count);
    var lines = new List<string>(); float score = 0; string title, salt; string done = venison ? meat.GroupBy(m => m.Title).MaxBy(g => g.Sum(m => m.Grams))!.Key : "";
    if (kettle)
    {
        title = venison ? mushroom ? "鹿ときのこの鍋" : herb ? "鹿と野草の鍋" : "鹿の鍋" : mushroom ? "きのこ汁" : "野草の汁"; bool raw = venison && meat.Any(m => m.Core < 60) || finds.Any(t => t.Cooked < .5f);
        if (venison) lines.Add($"鹿肉 {grams:F0} g　" + (meat.Any(m => m.Core < 60) ? "まだ中が生" : "中まで火が通った")); if (names.Length > 0) lines.Add(string.Join("、", names) + (finds.Any(t => t.Cooked < .5f) ? "　まだかたい" : "　よく煮えた")); lines.Add(l.Flavour > .55f ? "だしがよく出ている" : l.Flavour > .2f ? "だしは、あっさり" : "まだお湯の味。もう少し煮よう");
        salt = l.Seasoned < Taste.Bland ? "足りない" : l.Seasoned > Taste.Salty ? "多すぎる" : "ちょうどいい"; score = raw ? .6f : 1 + 1.1f * Math.Min(1, l.Flavour / .55f) + .5f * Math.Min(1, (names.Length + (venison ? 1 : 0) - 1) / 2f);
    }
    else
    {
        title = venison ? (done == "生焼け" && Mean3(m => m.Crust) < .1f ? "鹿の生肉" : sliced ? "鹿の炙り、薄切り" : "鹿の炭火焼き") + (names.Length > 0 ? "　" + names[0] + (names.Length > 1 ? "ほか" : "") + "添え" : "") : mushroom ? "焼ききのこ" + (herb ? "と野草" : "") : "野草の一皿";
        if (venison) lines.Add($"鹿肉 {grams:F0} g　{done}"); foreach (var g in finds.GroupBy(t => t.What)) lines.Add($"{MeatLarder.Name(g.Key)}　" + (g.All(t => t.Burnt) ? "焦げた" : g.Any(t => t.Burnt) ? "少し焦げた" : MeatLarder.Mushroom(g.Key) ? g.Average(t => t.Cooked) < .5f ? "生のまま" : g.Any(t => t.Browned) ? "こんがり" : "火が通った" : g.Average(t => t.Cooked) < .4f ? "生で、しゃきしゃき" : "しんなり"));
        float dose = venison ? Mean3(m => m.Salt ?? 0) : finds.Sum(t => t.Salt) / Math.Max(1, finds.Length) / 25 * 100; salt = dose < Taste.Bland ? "足りない" : dose > Taste.Salty ? "多すぎる" : "ちょうどいい";
        // Without meat the finds are the dish: well browned mushrooms can win all the stars, herbs picked and put down cannot.
        score = venison ? Mean3(m => m.Stars) : finds.Average(t => t.Good) + (mushroom && finds.Any(t => !MeatLarder.Mushroom(t.What) && !t.Burnt) ? .3f : 0); if (venison && finds.Length > 0) score += .5f * finds.Average(t => t.Burnt || MeatLarder.Mushroom(t.What) && t.Cooked < .5f ? -1f : 1f);
    }
    if (salt == "多すぎる") score -= 1; else if (salt == "足りない") score = Math.Min(score - .3f, 2.4f); lines.Add("塩は" + salt); int stars = Math.Clamp((int)MathF.Round(score), 0, 3);
    var page = new MeatBook.Page(DateTime.Now, stars, title, venison ? ["鹿肉"] : [], venison ? [done] : [], venison ? Mean3(m => m.Core) : 0, grams, 0, tick / 60, null, salt); served = (kettle, title, [.. lines], stars, tick, false, page, new(kettle, venison, mushroom, herb, sliced, venison ? Mean3(m => m.Core) : 0, grams), ""); pictured = false; salting = false; saidAt = -1000; said = null; sound?.Praise();
    var dish = scene.Dish!; Fly(kettle ? (.30f, .66f, .36f, l.Pot + new Vector3(-.050f, MeatLarder.Tall * .6f, 0)) : (.34f, .60f, .43f, new(dish.Middle.X - .050f, dish.Floor + .010f, dish.Middle.Y - .010f)));
}
// The dish goes to the guest, who says what they think of it. Then it is written into the book.
void HandOver()
{
    if (served is not { Eating: false } d) return; var (stars, met, reply) = guest.Judge(d.Of, d.Stars); served = d with { Eating = true, At = tick, Stars = stars, Reply = reply, Page = d.Page with { Stars = stars, Goal = guest.Wish, Met = met } }; pictured = false; if (stars >= 2) sound?.Praise();
}
// The plate and the pot come back empty, the finds are filled up again, and somebody else sits down. If hardly any meat is left, there is new meat.
void NextGuest()
{
    if (served is not { Eating: true } d) return; var l = scene.Larder!; served = null; guests++; guest = MeatGuest.All[guests % MeatGuest.All.Length]; l.Things.RemoveAll(t => d.Pot ? l.Inside(t) : OnDish(t));
    var gone = new HashSet<int>(); for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var p && !gone.Contains(p) && (d.Pot ? l.Potted.Contains(p) : OnPlate(i) && !l.Potted.Contains(p) && !scene.Spits.Any(s => s.Carries(p)))) gone.Add(p);
    int far = 0; foreach (int p in gone) { l.Potted.Remove(p); soft.Put(p, Quaternion.Identity, new(-2.4f - .3f * (far % 5), 2.6f + .3f * (far++ / 5)), scene.Fire!.Ground + .002f); } /* carried off into the dark behind the cook */ gauge?.Forget(gone);
    if (d.Pot) l.Rinse(); else scene.Juice.Dish?.Wipe(); l.Restock(); roasting = null; glide = null; (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide;
    if (volume.Inside.Select((full, i) => (full, i)).Count(q => q.full && soft.PieceOf(q.i) is >= 0 and var p && !gone.Contains(p) && soft.At(q.i).X > -2) * volume.H * volume.H * volume.H * 1.06e6 < 80) NewCamp();
}
// Loose meat that lies in the heat: on the grate or on the embers.
bool InHeat(int grain) { if (soft.PieceOf(grain) < 0) return false; var at = soft.At(grain); var f = scene.Fire!; return f.OnNet(at) || f.Over(at) && at.Y < f.Top; }
void LayKnife() { armed = false; line = null; if (before is { } back) { before = null; Fly(back); } }
// The eye goes straight above the lump that is to be cut, so near that it fills a good part of the picture.
void Approach(int grain)
{
    int piece = soft.PieceOf(grain), many = 0; if (piece < 0) return; Vector3 mean = default; foreach (var p in scene.Shell(piece)) { mean += p; many++; } if (many == 0) return; mean /= many; float r = scene.Shell(piece).Max(p => Vector3.Distance(p, mean));
    before ??= (scene.Yaw, scene.Pitch, scene.Distance, scene.Target); mean.Y = scene.Shell(piece).Max(p => p.Y) - .008f; Fly((.08f, Above2, Math.Clamp(r * 2 / .54f, .32f, .75f), mean)); nearer = false;
}
// Taking the knife up is enough: the eye goes straight above all the meat on the rock.
// Meat may be cut on the rock and on the plate: first where the last piece was laid, and a button leads to the other place.
void OverRock(bool? wanted = null)
{
    var all = Lumps(); List<MeatLine.Lump> There(bool dish) => [.. all.Where(l => Inner2(l) is var m && (dish ? scene.Dish!.Over(new(m.X, scene.Dish.Floor, m.Y)) : MathF.Abs(m.X) < soft.BoardHalf.X && MathF.Abs(m.Y) < soft.BoardHalf.Y && l.High > scene.BoardTop) && !scene.Spits.Any(s => s.Carries(soft.PieceOf(l.Grain))))];
    var rock = There(false); var dish = There(true); bool last = laid >= 0 /* nothing was moved yet */ && soft.PieceOf(laid) is >= 0 and var recent && dish.Any(l => soft.PieceOf(l.Grain) == recent); plating = dish.Count > 0 && (wanted ?? (last || rock.Count == 0)); elsewhere = rock.Count > 0 && dish.Count > 0; var on = plating ? dish : rock; if (on.Count == 0) { Say("", "切る肉を岩か皿に置く"); return; }
    Vector2 low = new(9), high = new(-9); foreach (var l in on) foreach (var p in l.At) { low = Vector2.Min(low, p); high = Vector2.Max(high, p); } var middle = (low + high) / 2; var size = high - low;
    before ??= (scene.Yaw, scene.Pitch, scene.Distance, scene.Target); Fly((.08f, Above2, Math.Clamp(Math.Max(size.X / .80f, size.Y / .564f / .74f), .32f, .85f), new(middle.X, on.Average(l => l.High) - .008f, middle.Y))); nearer = false;
    // Until the first cut a finger shows how: across the narrow side of the largest lump.
    var big = on.MaxBy(l => l.At.Length)!; var m2 = Inner2(big); var way = Enumerable.Range(0, 12).Select(n => new Vector2(MathF.Cos(n * MathF.PI / 12), MathF.Sin(n * MathF.PI / 12))).MinBy(d => big.At.Max(p => Vector2.Dot(p, d)) - big.At.Min(p => Vector2.Dot(p, d))); if (way.Y < 0) way = -way;
    shown = (m2 + way * (big.At.Min(p => Vector2.Dot(p - m2, way)) - .025f), m2 + way * (big.At.Max(p => Vector2.Dot(p - m2, way)) + .025f));
}
bool Above() => before is not null;
Vector2 Inner2(MeatLine.Lump l) => l.At.Aggregate(Vector2.Zero, (s, p) => s + p) / l.At.Length;
// What a press means. What lies exactly under it counts first, small before large; else what the picture shows nearest, for a finger lands some millimetres beside what it wants. Reach: in heights of the picture, .075 is 5 mm of a phone.
(MeatLarder.Thing? Thing, Touch Meat) Wanted(Vector2 at, Touch under, bool exact)
{
    var l = scene.Larder!; var (eye, way) = scene.Ray(at); float reach = finger ? .075f : .030f, meatFar = under.Kind == What.Meat ? Vector3.Distance(eye, under.At) : float.MaxValue; var pot = l.PickPot(eye, way); var none = under.Kind == What.Meat ? under : new Touch(What.Nothing, default, -1, 0);
    var direct = l.Touch(eye, way, .004f); if (direct is { } d && (d.Far > meatFar + .004f || pot is { Open: false } wall && d.Far > wall.Far + .01f)) direct = null;
    if (direct is null && under.Kind == What.Meat || pot is not null || exact) return l.Touch(eye, way) is { } find && find.Far < meatFar + .004f && (find.Off < .006f || under.Kind != What.Meat) && (pot is not { Open: false } wall2 || find.Far < wall2.Far + .01f) ? (find.Thing, none) : (null, none);
    // Several leaves and stems may lie there: the one whose middle is nearest is meant.
    MeatLarder.Thing? best = null; float least = float.MaxValue; bool open = roasting?.Grain == Kettle;
    foreach (var (t, far, middle) in l.Beside(scene.Camera().ViewProjection, at, 16f / 9)) { if (l.Inside(t) && !open || (direct is null ? far > reach : far > .012f)) continue; float cost = far + .30f * Math.Min(middle, .12f); if (cost < least) (least, best) = (cost, t); }
    if (direct is not null) return (best ?? direct.Value.Thing, none);
    foreach (var (piece, m) in scene.Beside(at, 16f / 9)) { if (l.Potted.Contains(piece) && !open || m.Far > reach) continue; float cost = m.Far + .30f * Math.Min(m.Middle, .12f); if (cost < least) { least = cost; best = null; none = new(What.Meat, m.Point, m.Grain, 0); } }
    if (AtKnife(at) && ToKnife(at) + .024f < least) return (null, new(What.Nothing, default, -1, 0));
    // A stick close to the finger keeps its turn, unless something else is plainly nearer.
    if (scene.Spits.Any(s => !(none.Grain >= 0 && s.Carries(soft.PieceOf(none.Grain))) && s.Under(eye, way, out float miss) is { } away && miss / (away * .564f) + .024f < least)) return (null, new(What.Nothing, default, -1, 0));
    return (best, none);
}
void FreeTouch(Hand hand, PointerEventKind kind, PointerButton button, Vector2 at)
{
    pointed = at; bool done = kind is PointerEventKind.Up or PointerEventKind.Cancel or PointerEventKind.CancelAll, tap = kind == PointerEventKind.Up && hand.Still && tick - hand.BeganAt < 24;
    if (kind == PointerEventKind.Down)
    {
        if (button != PointerButton.Primary) return; if (choosing) { hand.Spent = true; for (int n = 0; n < MeatStage.All.Length; n++) if (MeatWords.Inside(MeatStage.Place(n), at)) { if (n == 0) choosing = false; else { Next = MeatStage.All[n].Start; Chosen = leaving = true; } begun = true; } return; } hand.Began = at; hand.BeganAt = tick; hand.Still = true; hand.Grain = -1; hand.Onset = null; hand.Prior = null; hand.Last = at; hand.Spent = hand.Waits = false;
        foreach (var b in FreeButtons()) if (MeatWords.Inside(b.At, at)) { hand.Spent = true; b.Press(hand); return; } if (reading) { hand.Spent = true; return; } if (helping) { helping = false; hand.Spent = true; return; }
        if (chop is not null) { hand.Spent = true; return; } if (meal.Active) { hand.Spent = true; Eat(hand); return; } if (served is not null || tick - curtain < 40) { hand.Spent = true; return; } if (salting) { hand.Salting = true; hand.Sown = at; return; } if (turning is not null || scene.Spits.Any(s => s.Busy)) { hand.Spent = hand.Waits = true; var (find3, meat3) = Wanted(at, Under(at), false); hand.Thought = (find3, find3 is null && meat3.Kind == What.Meat ? meat3.Grain : -1); return; } if (held is not null) { soft.Release(); held = null; hand.Holding = false; }
        if (armed && before is not null) { if (glide is not null) { hand.Spent = true; return; } { var (eye1, way1) = scene.Ray(at); if (Under(at).Kind != What.Meat && scene.Larder!.Touch(eye1, way1, .003f) is { } lying) { hand.Thing = lying.Thing; hand.Grip = Screen(lying.Thing.At) - at; return; } } /* what lies in the way of the knife is put aside */ hand.Lining = true; lumps = Lumps(); return; } /* above the rock every touch draws, wherever it begins */
        void Take(MeatLarder.Thing t) { hand.Thing = t; hand.Grip = Screen(t.At) - at; }
        var under = Under(at); var (eye, way) = scene.Ray(at); bool snapped = false;
        if (roasting is { Stick: not null })
        {
            // Beside the fire only what roasts is there to be touched.
            var hit = scene.Spits.Where(s => s.Now == MeatSpit.Hold.Planted).FirstOrDefault(s => s.Under(eye, way) is not null || under.Kind == What.Meat && s.Carries(soft.PieceOf(under.Grain))); if (hit is null && under.Kind != What.Meat && Beside(at, .03f) is { } by) hit = scene.Spits.FirstOrDefault(s => s.Now == MeatSpit.Hold.Planted && s.Carries(soft.PieceOf(by.Grain)));
            if (hit is not null) { scene.Spit = hit; hand.Rolling = true; } else if (scene.Larder!.Touch(eye, way) is { Off: < .008f } seen) Take(seen.Thing); else hand.Looking = true; return;
        }
        // Mushrooms, herbs and the pot. What lies in the pot is meant before the pot.
        if (!armed)
        {
            var wanted5 = Wanted(at, under, under.Kind == What.Nothing && (OnSalt(at) || AtKnife(at) && ToKnife(at) <= 0)); if (wanted5.Thing is { } find) { Take(find); return; } snapped = under.Kind == What.Nothing && wanted5.Meat.Kind == What.Meat; under = wanted5.Meat;
            float meatFar = under.Kind == What.Meat ? Vector3.Distance(eye, under.At) : float.MaxValue; var pot = scene.Larder!.PickPot(eye, way); bool inPot = under.Kind == What.Meat && scene.Larder.Potted.Contains(soft.PieceOf(under.Grain));
            if (pot is { } steel && !(inPot && steel.Open) && steel.Far < meatFar + .02f) { hand.Pot = true; hand.From = scene.Larder.Pot; return; }
        }
        if (!snapped && AtKnife(at)) { hand.Spent = true; if (armed) LayKnife(); else { armed = true; taken = tick; OverRock(); } return; }
        if (OnSalt(at) && under.Kind == What.Nothing) { LayKnife(); hand.Salting = true; return; }
        if (armed) { if ((under.Kind == What.Meat ? under : Beside(at, .055f) ?? Beside(at, .12f)) is { } wanted) { hand.Spent = true; if (scene.Spits.Any(s => s.Carries(soft.PieceOf(wanted.Grain)))) { Say("", "棒を抜くと切れる"); var held2 = scene.Spits.First(s => s.Carries(soft.PieceOf(wanted.Grain))); LayKnife(); if (held2.Now == MeatSpit.Hold.Laid) drawn = (held2, tick); } else Approach(wanted.Grain); return; } hand.Looking = true; return; }
        var own = Meant(at, under)!; bool wood = own.Under(eye, way) is { } far && (under.Kind == What.Nothing || far < Vector3.Distance(eye, under.At) + .006f), on = under.Kind == What.Meat && own.Carries(soft.PieceOf(under.Grain)); if (snapped && !on) wood = false; /* the lump beside it is nearer to the finger */
        if (wood && own.Now == MeatSpit.Hold.Lying) { scene.Spit = own; if (own.Seize(Level(at, own.Level), Loose(), Loose(true))) hand.Staking = true; else hand.Spent = true; return; }
        if (wood && own.Now == MeatSpit.Hold.Planted && under.Kind == What.Meat) wood = false; /* behind a stick that stands, the meat is what is meant */ if ((wood || on) && own.Now is MeatSpit.Hold.Laid or MeatSpit.Hold.Planted) { scene.Spit = own; hand.Rolling = true; hand.Grain = under.Kind == What.Meat ? under.Grain : -1; return; }
        if (under.Kind == What.Nothing && Beside(at, .026f) is { } close) under = close; /* a finger is wider than a pointer */ if (under.Kind == What.Meat) { if (scene.Spits.FirstOrDefault(s => s.Carries(soft.PieceOf(under.Grain))) is { } carrying) { scene.Spit = carrying; hand.Rolling = true; } hand.Grain = under.Grain; return; } hand.Looking = true; return;
    }
    if (hand.Spent) { hand.Last = at; if (done) hand.Spent = hand.Waits = false; return; } if (Vector2.Distance(at, hand.Began) > .012f) hand.Still = false;
    if (hand.Lining)
    {
        hand.Last = at; line = hand.Still ? null : Drawn(hand.Began, at); if (!done) return; hand.Lining = false; var meant = kind == PointerEventKind.Up ? line : null; line = null;
        if (tap) { if ((Under(at) is { Kind: What.Meat } wanted ? wanted : Beside(at, .05f)) is { } other) Approach(other.Grain); } else if (meant is { Parts.Count: > 0 }) Chop(meant); return;
    }
    if (hand.Salting) { hand.Last = at; if (done) { hand.Salting = false; if (tap && !salting && OnSalt(at)) salting = true; } return; }
    if (hand.Thing is not null || hand.Pot) { hand.Last = at; Things(hand, kind, tap, done); return; }
    if (hand.Rolling)
    {
        // A stick with meat: a tap at the fire turns it by a quarter, a tap on the rock offers to draw it out, a drag takes it along.
        var own = scene.Spit!;
        if (roasting is { Stick: not null } && !hand.Still)
        {
            // From close by: drawn sideways the stick rolls under the finger, drawn down the meat comes to the mouth.
            if (hand.Prior is null) hand.Prior = MathF.Abs(at.Y - hand.Began.Y) * 9 / 16 > MathF.Abs(at.X - hand.Began.X) ? Vector2.UnitY : Vector2.UnitX; bool eat = hand.Prior == Vector2.UnitY; if (!done && at.Y < hand.Began.Y - .09f) { hand.Rolling = false; hand.Grain = -1; hand.From = own.At; own.Raise(Level(at, own.Level + .04f)); hand.Staking = true; hand.Last = at; return; } /* drawn up it is taken away from the fire */ if (!eat) own.Turn((at.X - hand.Last.X) * 14); hand.Last = at; edible = eat && !done && at.Y > Mouth - .10f; if (!done) return;
            hand.Rolling = false; if (eat && kind == PointerEventKind.Up && at.Y > Mouth) Eat(hand, Enumerable.Range(0, volume.Inside.Length).First(i => volume.Inside[i] && own.Carries(soft.PieceOf(i)))); return;
        }
        if (!hand.Still) { hand.Rolling = false; hand.Grain = -1; hand.From = own.At; own.Raise(Level(at, own.Level + .04f)); hand.Staking = true; }
        else { hand.Last = at; if (!done) return; hand.Rolling = false; hand.Grain = -1; if (!tap) return; if (own.Now == MeatSpit.Hold.Planted) { own.Turn(MathF.PI / 2); if (roasting is null) Watch(own, -1); } else drawn = (own, tick); /* drawn out only by the button, never by a slip of the finger */ return; }
    }
    if (hand.Staking)
    {
        var own = scene.Spit!; own.Move(Level(at, own.Level)); hand.Last = at; edible = !done && own.Now == MeatSpit.Hold.Carried && at.Y > Mouth - .10f; if (!done) return; hand.Staking = false;
        if (own.Now != MeatSpit.Hold.Carried) { if (own.Now == MeatSpit.Hold.Hand && own.Refused) Say("", "大きくて刺さらない"); own.LetGo(); return; }
        if (kind == PointerEventKind.Up && at.Y > Mouth) { var moved = own.At - hand.From; own.Return(); int bit = Enumerable.Range(0, volume.Inside.Length).First(i => volume.Inside[i] && own.Carries(soft.PieceOf(i))); Eat(hand, bit, moved); return; }
        /* What is seen is what happens: shown at the fire, it stands there. */ if (!own.Standing && Place(at, 0) is { } p && scene.Dish!.Over(p)) { laid = own.Pinned; own.Off(scene.Dish); Watch(null, Plate); return; } own.LetGo(); if (own.Now == MeatSpit.Hold.Planted) Watch(own, -1); return;
    }
    if (hand.Grain >= 0)
    {
        if (held is null && !hand.Still && soft.PieceOf(hand.Grain) >= 0 && soft.GrabMiddle(hand.Grain))
        {
            int piece = soft.PieceOf(hand.Grain); float low = float.MaxValue; for (int i = 0; i < volume.Inside.Length; i += 3) if (volume.Inside[i] && soft.PieceOf(i) == piece) low = Math.Min(low, soft.At(i).Y);
            hand.Holding = true; held = (hand.Grain, soft.Hand, Screen(soft.Hand) - hand.Began, soft.Hand.Y - low, soft.At(hand.Grain), 0);
        }
        hand.Last = at; edible = !done && held is not null && at.Y > Mouth - .10f; if (!done) return; int grain = hand.Grain; hand.Grain = -1;
        if (held is not { } h) { if (tap) { bool hot = InHeat(grain); StartTurning(hand, grain); if (hot) Watch(null, grain); else if (roasting is null && OnPlate(grain)) Watch(null, Plate); } return; }
        if (kind == PointerEventKind.Up && at.Y > Mouth) { held = null; Eat(hand, grain, soft.At(grain) - h.From); if (!meal.Active) soft.Release(); return; } held = h with { Settling = 1 }; return;
    }
    if (hand.Looking)
    {
        if (!hand.Still) { glide = null; scene.Yaw -= (at.X - hand.Last.X) * 3.2f; scene.Pitch = Math.Clamp(scene.Pitch + (at.Y - hand.Last.Y) * 2, .16f, 1.40f); } hand.Last = at; if (!done) return; hand.Looking = false; if (!tap) return;
        if (armed) return; if (roasting is not null) { Unwatch(); return; } if (Place(at, 0) is { } on2 && scene.Dish!.Over(on2) && Served()) { Watch(null, Plate); return; }
        // A tap on nothing brings the eye nearer to that place; another one takes it back.
        nearer = !nearer; glide = (0, (scene.Yaw, scene.Pitch, scene.Distance, scene.Target)); if (!nearer || Place(at, 0) is not { } near) { nearer = false; glideTo = Wide with { Yaw = scene.Yaw, Pitch = Math.Max(scene.Pitch, .5f) }; return; }
        var fire2 = scene.Fire!; var spots = new[] { new Vector3(-.02f, scene.BoardTop, 0), new Vector3(fire2.Middle.X, fire2.Ground + .08f, fire2.Middle.Y), new Vector3(scene.Dish!.Middle.X, scene.Dish.Base, scene.Dish.Middle.Y) }; glideTo = (scene.Yaw, Math.Clamp(scene.Pitch, .35f, .9f), .56f, spots.MinBy(s => Vector2.Distance(new(s.X, s.Z), new(near.X, near.Z))));
    }
    hand.Last = at;
}
// The knife in the hand swings beside the meat too, not only on it.
Touch? Beside(Vector2 at, float far) { for (int n = 0; n < 8; n++) { var (s, c) = MathF.SinCos(n * MathF.PI / 4); if (Under(at + new Vector2(c * 9 / 16, s) * far) is { Kind: What.Meat } meat) return meat; } return null; }
void FreeStep(Hand hand)
{
    playing = hand;     foreach (var one in scene.Spits) { if (one.Popped > 0) { sound?.Stab(one.Popped); one.Popped = 0; } one.Show(); } Strew(hand);
    if (mode == "camp" && !finger && tick % 4 == 0) hovered = !hand.Lining && hand.Grain < 0 && !hand.Looking && !hand.Salting && !hand.Staking && !meal.Active && before is null && Under(pointed) is { Kind: What.Meat } below ? below.Grain : -1;
    if (chop is { } c) chop = Fall(c);
    // A touch that came while something was still moving counts as soon as that is done; one that rests on a thing lifts it.
    if (hand.Waits && turning is null && !scene.Spits.Any(s => s.Busy)) {
        // The eye may have moved since: what was touched then is meant, not what lies under the finger now. It comes to the finger.
        var (began, now, (thing4, grain4)) = (hand.Began, hand.Last, hand.Thought); bool moved4 = Vector2.Distance(began, now) > .012f;
        if (thing4 is { Eaten: < 0 }) { hand.Spent = hand.Waits = false; hand.Thing = thing4; hand.Grip = default; hand.Still = !moved4; hand.BeganAt = tick; }
        else if (grain4 >= 0 && soft.PieceOf(grain4) is >= 0 and var piece4 && !scene.Spits.Any(s => s.Carries(piece4))) { hand.Spent = hand.Waits = false; hand.Grain = grain4; hand.Began = Screen(soft.At(grain4)); hand.Still = !moved4; hand.BeganAt = tick; }
        else FreeTouch(hand, PointerEventKind.Down, PointerButton.Primary, began);
        if (moved4) FreeTouch(hand, PointerEventKind.Move, PointerButton.Primary, now);
    }
    if (hand.Still && tick - hand.BeganAt == 24 && !hand.Spent && !hand.Rolling && (hand.Thing is not null || hand.Grain >= 0 && !hand.Staking)) { hand.Still = false; FreeTouch(hand, PointerEventKind.Move, PointerButton.Primary, hand.Last); }
    if (held is { } h)
    {
        // Over the edges of things first, then down.
        if (!soft.Holding) { held = null; hand.Holding = false; }
        else
        {
            float high = h.Lift + (h.Settling > 0 ? .003f : .030f); if (h.Settling == 0) { potting = ByPot(hand.Last); if (potting && !Fits(h.Grain)) { potting = false; if (slipped != h.Grain) { slipped = h.Grain; Say("", "大きくて鍋に入らない。切り分けよう"); } } grating = !potting && !Tight(h.At) && (ByGrate(hand.Last) || ByGrate(hand.Last + h.Off)); if (soft.PieceOf(h.Grain) is >= 0 and var own3) { if (potting || Tight(h.At)) scene.Larder!.Potted.Add(own3); else scene.Larder!.Potted.Remove(own3); } }
            var goal = potting ? scene.Larder!.Pot + new Vector3(0, h.Settling > 0 ? MeatLarder.Bottom + h.Lift + .002f : MeatLarder.Tall + h.Lift + .012f, 0) : grating ? OnGrate(h.Grain, hand.Last + h.Off, high) : Bedded(Place(hand.Last + h.Off, high) ?? h.At, high); float off = Vector2.Distance(new(goal.X, goal.Z), new(h.At.X, h.At.Z)); if (off > .012f && (potting || Tight(h.At))) { float clear = scene.Larder!.Rim + h.Lift + .008f; goal.Y = Math.Max(goal.Y, clear); if (h.At.Y < clear - .012f && Vector2.Distance(new(h.At.X, h.At.Z), new(scene.Larder.Pot.X, scene.Larder.Pot.Z)) < MeatLarder.Inner + .05f) goal = goal with { X = h.At.X, Z = h.At.Z }; /* first up, over the rim */ } if (off > .05f) goal.Y = Math.Max(goal.Y, scene.BoardTop + h.Lift + .035f); var step = (goal - h.At) * .16f; float most = 1.1f / 60; if (step.Length() > most) step *= most / step.Length();
            h.At += step; soft.MoveHand(h.At); if (h.Settling > 0 && (Vector3.Distance(goal, h.At) < .004f && h.Settling > 10 || h.Settling > 100)) { soft.Release(); held = null; hand.Holding = false; laid = h.Grain; slipped = -1; if (scene.Larder!.Potted.Contains(soft.PieceOf(h.Grain))) InPot2(); else if (InHeat(h.Grain)) Watch(null, h.Grain); else if (OnPlate(h.Grain) && roasting?.Grain != Plate) Watch(null, Plate); } else held = h with { Settling = h.Settling > 0 ? h.Settling + 1 : 0 };
        }
    }
    Lardering(hand);
    // What is carried to the edge of the picture draws the view along.
    if (roasting is { } w && !meal.Active && before is null)
    {
        // What was taken away from the fire is no longer watched.
        if (served is not null) { } else if (w.Grain == Kettle ? hand.Pot && scene.Larder!.PotHeld && Vector3.Distance(scene.Larder.Pot, hand.From) > .05f || held is { Settling: 0 } out3 && !potting && Vector2.Distance(new(out3.At.X, out3.At.Z), new(scene.Larder!.Pot.X, scene.Larder.Pot.Z)) > .11f || hand.Thing is { Held: true } out4 && !potting && Vector2.Distance(new(out4.At.X, out4.At.Z), new(scene.Larder!.Pot.X, scene.Larder.Pot.Z)) > .11f : w.Grain == Grate ? hand.Thing is { Held: true } out5 && !grating && Vector2.Distance(new(out5.At.X, out5.At.Z), scene.Fire!.NetMiddle) > .15f : w.Grain == Plate ? hand.Thing is { Held: true } out6 ? !scene.Dish!.Over(out6.At, .035f) : held is { Settling: 0 } away ? !scene.Dish!.Over(away.At, .035f) : held is null && glide is null && tick % 20 == 0 && !scene.Spits.Any(s => s.Busy) && !Served() : w.Stick is { } own ? own.Now != MeatSpit.Hold.Planted || !own.Loaded : soft.PieceOf(w.Grain) < 0 || Vector2.Distance(new(soft.At(w.Grain).X, soft.At(w.Grain).Z), scene.Fire!.Middle) > .24f) Unwatch(); else if (glide is not null) glideTo = Roast();
    }
    if (glide is null && (held is { Settling: 0 } || hand.Thing is { Held: true } || scene.Larder!.PotHeld || hand.Staking && scene.Spit!.Now == MeatSpit.Hold.Carried))
    {
        float side = hand.Last.X < .06f ? -1 : hand.Last.X > .94f ? 1 : 0, deep = hand.Last.Y < .06f ? 1 : 0; if (side != 0 || deep != 0) { glide = null; var back = new Vector3(-MathF.Sin(scene.Yaw), 0, -MathF.Cos(scene.Yaw)); var to = scene.Target + (Vector3.Cross(back, Vector3.UnitY) * side + back * deep) * (.30f / 60); scene.Target = new(Math.Clamp(to.X, -.15f, .55f), to.Y, Math.Clamp(to.Z, -.10f, .50f)); }
    }
    // Meat away from the fire hardly cooks on.
    if (tick % 15 == 0) { var sum = new Dictionary<int, (Vector3 At, int Many)>(); for (int i = 0; i < volume.Inside.Length; i += 29) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var p) { var s = sum.GetValueOrDefault(p); sum[p] = (s.At + soft.At(i), s.Many + 1); } var m = scene.Fire!.Middle; aside = [.. sum.Where(s => Vector2.Distance(new(s.Value.At.X / s.Value.Many, s.Value.At.Z / s.Value.Many), m) > .25f).Select(s => s.Key)]; }
    if (glide is { } g && !meal.Active) { float at = g.At + 1 / Math.Max(75, 100 * MathF.Abs(glideTo.Yaw - g.From.Yaw)) /* never faster than a head turns */, t = Smooth(at); scene.Yaw = float.Lerp(g.From.Yaw, glideTo.Yaw, t); scene.Pitch = float.Lerp(g.From.Pitch, glideTo.Pitch, t); scene.Distance = float.Lerp(g.From.Distance, glideTo.Distance, t); scene.Target = Vector3.Lerp(g.From.Target, glideTo.Target, t); glide = at >= 1 ? null : g with { At = at }; }
}
List<(string Text, UiBounds At, Action<Hand> Press)> FreeButtons()
{
    var list = new List<(string, UiBounds, Action<Hand>)>();
    if (reading) { int last = (book!.Pages.Count - 1) / MeatWords.Cards; if (leaf > 0) list.Add(("新しい皿", new(650, 996, 160, 60), _ => leaf--)); list.Add(("閉じる", new(894, 996, 132, 60), _ => reading = false)); if (leaf < last) list.Add(("前の皿", new(1110, 996, 132, 60), _ => leaf++)); return list; }
    if (served is { } dish) { if (meal.Active) return list; if (!dish.Eating) { list.Add(("お客に出す", new(1560, 930, 260, 90), _ => HandOver())); list.Add(("もう少し直す", new(60, 930, 230, 90), _ => { served = null; Fly(Roast()); })); } else if (pictured) list.Add(("次のお客へ", new(1560, 930, 260, 90), _ => { if (tick - curtain > 40) curtain = tick; })); return list; }
    if (salting && !helping) { list.Add(("塩を置く", new(60, 930, 160, 90), _ => salting = false)); return list; }
    if (!helping && !armed && !meal.Active && roasting?.Grain is Plate or Kettle && !scene.Spits.Any(s => s.Busy))
    {
        bool kettle = roasting!.Value.Grain == Kettle; list.Add(("塩を振る", new(kettle ? 200 : 340, 930, 160, 90), _ => { salting = true; dosed = 0; })); if (kettle && scene.Larder!.Water < MeatLarder.Full * .7f) list.Add(("水を足す", new(390, 930, 160, 90), _ => scene.Larder.Refill()));
        if (kettle ? scene.Larder!.Boiled > 4 && (scene.Larder.Potted.Count > 0 || scene.Larder.Things.Any(scene.Larder.Inside)) : Served()) list.Add(("できあがり", new(1590, 930, 230, 90), _ => Present(kettle)));
    }
    if (!helping) { list.Add(("？", new(1784, 44, 76, 84), _ => helping = true)); if (!armed && drawn is { } d && d.Of.Now == MeatSpit.Hold.Laid && tick - d.At < 300) list.Add(("棒を抜く", new(60, 930, 160, 90), _ => { d.Of.Off(); drawn = null; })); if (roasting is not null && !meal.Active && !armed) list.Add(("戻る", new(60, 930, 110, 90), _ => Unwatch())); if (roasting?.Grain == Plate && !armed && !meal.Active && !scene.Spits.Any(s => s.Busy)) list.Add(("切る", new(200, 930, 110, 90), _ => { armed = true; taken = tick; OverRock(true); })); if (armed && chop is null) list.Add(("包丁を置く", new(60, 930, 188, 90), _ => LayKnife())); if (armed && chop is null && before is not null && elsewhere) list.Add((plating ? "岩の肉を切る" : "皿の肉を切る", new(280, 930, 214, 90), _ => OverRock(!plating))); return list; }
    list.Add(("新しい肉を出す", new(450, 800, 244, 60), h => { h.Clear(); NewCamp(); h.Spent = true; })); if (book!.Pages.Count > 0) list.Add(("記録帳", new(1050, 800, 132, 60), _ => { reading = true; leaf = 0; })); list.Add(("ステージ選択", new(768, 800, 216, 60), h => { h.Clear(); helping = false; choosing = true; h.Spent = true; })); list.Add(("閉じる", new(1350, 800, 132, 60), _ => helping = false)); return list;
}
// What cooks, and how long it still needs.
bool Cooks(int piece, Vector3 middle) { var f = scene.Fire!; var l = scene.Larder!; return !(held is { } h && soft.PieceOf(h.Grain) == piece) && f.Strength > .1f && (l.Potted.Contains(piece) ? l.Hot : scene.Spits.Any(s => s.Carries(piece)) ? scene.Spits.Any(s => s.Carries(piece) && s.Roasting) : f.OnNet(middle) || f.Over(middle) && middle.Y < f.Top + .09f); }
string Span(float s) => s < 0 ? "" : s >= 60 ? $"約{(int)(s + 2.5f) / 60}分{(int)(s + 2.5f) % 60 / 5 * 5:00}秒" : s > 10 ? $"約{(int)(s / 5 + .5f) * 5}秒" : $"約{Math.Max(1, (int)MathF.Ceiling(s))}秒";
List<MeatWords.Card> Cards()
{
    var list = new List<MeatWords.Card>(); if (gauge is null || scene.Larder is not { } l) return list; bool close = roasting is not null; float strong = scene.Fire!.Strength; float[] steps = [.40f, .58f, .68f, .84f, 1]; if (roasting?.Grain == Plate) return list;
    foreach (var g in gauge.Lumps)
    {
        if (l.Potted.Contains(g.Piece) || soft.PieceOf(g.Anchor) != g.Piece) continue; string state = g.Core < 45 ? "生" : g.Core < 54 ? "レア" : g.Core < 59 ? "食べごろ" : g.Core < 67 ? "よく焼けた" : "焼きすぎ"; int mood = g.Core < 54 ? 0 : g.Core < 67 ? 1 : 2;
        string time = Span(g.Left), line1 = mood == 2 ? "火から離そう" : time.Length == 0 ? g.Seconds > 6 && g.Rate < .04f ? "火が遠い" : "" : g.Core >= 54 ? (close ? "あと" : "") + time + (close ? "で食べごろ過ぎ" : "") : (close ? "食べごろまで" : "") + time; bool turn = g.Turn && mood < 2 && !scene.Spits.Any(s => s.Carries(g.Piece)); if (turn) line1 = close && time.Length > 0 && mood == 0 ? "裏返しどき　" + time : "裏返しどき";
        list.Add(new($"鹿肉{g.Grams:F0}g", state, mood, (g.Core - 25) / 50, steps, line1, turn, Screen(g.Top + new Vector3(0, .010f, 0)), close));
    }
    // Alike things that are equally far share one card.
    foreach (var alike in l.Things.Where(t => t.Heat > .20f && t.Eaten < 0 && !t.Held && !l.Inside(t)).GroupBy(t => (t.What, Stage: Stage(t))))
    {
        int stage = alike.Key.Stage; var t = alike.MaxBy(q => q.Cooked + q.Brown)!; float left = stage < 2 ? MeatLarder.ToReady(t, false) : stage == 2 ? (1.1f - t.Brown) * (MeatLarder.Mushroom(t.What) ? 25 : 16) / t.Heat : -1; var mid = alike.Aggregate(Vector3.Zero, (s, q) => s + q.At) / alike.Count(); string time = Span(left);
        list.Add(new(MeatLarder.Name(t.What) + (alike.Count() > 1 ? $" {alike.Count()}個" : ""), stage switch { 0 => "生", 1 => "焼けてきた", 2 => "食べごろ", _ => "焦げる" }, stage < 2 ? 0 : stage - 1, .45f * t.Cooked + .55f * Math.Min(1, t.Brown / 1.8f), [.225f, .557f, .786f, 1], stage == 3 ? "火から離そう" : time.Length == 0 ? "" : stage == 2 ? (close ? "あと" : "") + time + (close ? "で焦げる" : "") : (close ? "食べごろまで" : "") + time, false, Screen(mid + new Vector3(0, t.High + .010f, 0)), close));
    }
    if (l.Hot && !l.PotHeld)
    {
        var inside = l.Things.Where(l.Inside).ToArray(); var meat = gauge.Lumps.Where(g => l.Potted.Contains(g.Piece)).ToArray(); bool filled = inside.Length > 0 || l.Potted.Count > 0; float boil = l.ToBoil(strong); string state, line1; int mood = 0; float at;
        if (boil > 0) { state = $"湯 {l.Temperature:F0}度"; at = .5f * (l.Temperature - 15) / 85; line1 = (close ? "沸くまで" : "") + Span(boil); }
        else if (!filled) { state = "沸いた"; at = .5f; line1 = "具を入れよう"; }
        else
        {
            // Done when the slowest of all that is in it is done.
            var waits = inside.Select(t => MeatLarder.ToReady(t, true)).Append(l.ToBroth()).Concat(meat.Select(g => g.Core >= 60 ? 0 : g.Rate < .04f ? -1 : (g.Core < 54 ? Math.Max(0, g.Left) + 6 / g.Rate : (60 - g.Core) / g.Rate))).ToArray(); bool raw = l.Potted.Count > meat.Length; float worst = waits.Max(); bool ready = !raw && waits.All(w => w == 0); mood = ready ? 1 : 0; state = ready ? "できた" : "煮えてきた"; at = ready ? .9f : .5f + .32f * Math.Clamp(1 - worst / 45, 0, 1); line1 = ready || raw || waits.Any(w => w < 0) ? "" : (close ? "できるまで" : "") + Span(worst);
        }
        list.Add(new("鍋", state, mood, at, [.5f, .82f, 1], line1, false, Screen(l.Pot + new Vector3(0, MeatLarder.Tall, close ? -MeatLarder.Inner : 0)), close));
    }
    return list;
    static int Stage(MeatLarder.Thing t) => t.Brown > 1.1f ? 3 : t.Cooked >= .9f && t.Brown >= .35f ? 2 : t.Cooked >= .5f ? 1 : 0;
}
UiLayer? FreeOverlay()
{
    if (choosing) return words.Stages(MeatStage.All, pointed, begun);
    if (reading) { var page = new List<UiLayer> { words.Book(book!, leaf, true) }; if (words.Buttons([.. FreeButtons().Select(b => (b.Text, b.At))], pointed) is { } turn) page.Add(turn); return UiLayer.Compose([.. page]); }
    var all = new List<UiLayer>(); void Lit(int grain) { if (grain >= 0 && soft.PieceOf(grain) >= 0 && Shape(grain).Outline is { Length: > 5 } edge) all.Add(words.Shine(edge, true)); }
    // Round a stick or the knife: a long narrow frame.
    void Frame((Vector3 A, Vector3 B) rod, float wide) { var full = new Vector2(16f / 9, 1); Vector2 a = Screen(rod.A) * full, b = Screen(rod.B) * full, d = b - a; if (d.Length() < .01f) return; d = Vector2.Normalize(d) * wide; var s = new Vector2(-d.Y, d.X); all.Add(words.Shine([(a - d + s) / full, (b + d * .4f + s) / full, (b + d * 1.4f) / full, (b + d * .4f - s) / full, (a - d - s) / full], true, 1, 3)); }
    if (playing is { } own)
    {
        if (own.Lining)
        {
            // Each weight stands well away from the line, on its own side.
            if (line is { } l) all.Add(words.Cut(own.Began, own.Last, [.. l.Parts.Select(p => (Seen(l.At(p.From)), Seen(l.At(p.To))))], [.. l.Parts.Take(3).SelectMany(p => { Vector2 Out(Vector2 m, float side) { float off = MathF.Abs(Vector2.Dot(m - l.Start, l.Side)); return Seen(m + l.Side * side * Math.Max(0, scene.Distance * .06f - off)); } return new[] { ((int)MathF.Round(p.Left), Out(p.LeftAt, 1)), ((int)MathF.Round(p.Right), Out(p.RightAt, -1)) }; })]));
        }
        else if ((own.Rolling && roasting is null || own.Staking) && scene.Spit is { } stick) { Frame(stick.Ends, .012f); Lit(stick.Pinned); }
        Vector2[] Ring(Vector3 at, float r) => [.. Enumerable.Range(0, 28).Select(n => { var (s, c) = MathF.SinCos(n * MathF.Tau / 28); return Screen(at + new Vector3(c * r, 0, s * r)); })]; if (scene.Larder is { } larder) { if (own.Thing is { } find && find.Eaten < 0 && (find.Held || roasting is null)) all.Add(words.Shine(Ring(find.At + new Vector3(0, find.High * .4f, 0), find.Wide * (find.What == MeatLarder.Kind.Nobiru ? 1.8f : 1.1f)), true, 1, 3)); if (potting && (own.Thing is { Held: true } || held is { Settling: 0 }) || own.Pot && larder.PotHeld) all.Add(words.Shine(Ring(larder.Pot + new Vector3(0, MeatLarder.Tall, 0), MeatLarder.Inner), true, 1, 3)); if (own.Thing is { Held: true } && grating || own.Pot && larder.PotHeld && ByGrate(own.Last)) all.Add(words.Shine(Corners(), true, 1, 3)); }
        if (held is { Settling: 0 } && grating) all.Add(words.Shine(Corners(), true, 1, 3)); /* let go now, it lies there */ if (own.Lining || (own.Rolling && roasting is null || own.Staking) && scene.Spit is not null) { } else if (own.Grain >= 0 && !meal.Active && (roasting is null || held is not null)) Lit(own.Grain); else if (hovered >= 0 && roasting is null) Lit(hovered); /* nothing over the sight of the roast */
    }
    if (Lesson() is { } show) { all.Add(words.Cut(Seen(show.From), Seen(show.To), [], [])); all.Add(words.Dot(Seen(show.To), (tick - taken) / 60f % 2.4f is > .15f and < 1.6f)); }
    if (salting) all.Add(words.Salt(dosed)); if (served is { } dish && !dish.Eating) all.Add(words.Served("できあがり", dish.Title, dish.Lines, -1, (tick - dish.At) / 60f)); else if (served is { Eating: true } eaten) all.Add(words.Served(guest.Name, $"「{eaten.Reply}」", [eaten.Title, .. eaten.Lines], eaten.Stars, (tick - eaten.At) / 60f)); if (served is not { Eating: true } && !helping && !armed && !meal.Active && !salting && tick - curtain > 24) all.Insert(0, words.Order(guest.Name, guest.Wish, served is null ? 40 : 890, (tick - curtain - 24) / 60f)); if (tick - curtain is >= 0 and < 48) all.Add(words.Curtain(1 - MathF.Abs(tick - curtain - 24) / 24f));
    if (tick - taken < 30 && armed && before is null && Idle() is { } knife) Frame((knife.Item1, knife.Item2), .02f); if (edible) all.Add(words.Mouth(pointed.Y > Mouth)); if (Spoken() is { } s) all.Add(s); if (!helping && !armed && !salting && served is null && !meal.Active && words.Labels(Cards()) is { } cards) all.Insert(0, cards);
    if (helping) all.Add(words.Help(["肉も棒もきのこも鍋も、触れて動かすと運べる", "包丁を軽く押すと、岩か皿の肉を切れる。線を引いて離す", "棒を肉へ向けて動かすと刺さる。火のそばに立てられる", "そばで見る間は、横になぞると回り、下へ引くと食べる", "肉やきのこを軽く押すと裏返る。鍋は網に置くと煮える", "塩の山か「塩を振る」を押し、料理を押さえると塩がかかる", "肉を画面の下へ引き寄せると味見できる", "皿か鍋を軽く押すと寄る。「できあがり」で、お客に出せる"]));
    if (words.Buttons([.. FreeButtons().Select(b => (b.Text, b.At))], pointed) is { } press) all.Add(press); return all.Count == 0 ? null : UiLayer.Compose([.. all]);
}
bool CampCheck()
{
    scene.InTurns = true; NewCamp(); var hand = new Hand(); bool all = true; int frames = 0; var report = new StringBuilder(); void Say2(string what, bool ok) { all &= ok; string line = $"{(ok ? "ok  " : "FAIL")} {what}"; report.AppendLine(line); Console.WriteLine(line); }
    bool movie = args.Contains("--movie"); int shots = 0; void Draw() { if (soft.Part() > 0) scene.Refresh(); scene.Move(); window.PumpEvents(); var over = FreeOverlay(); if (movie) over = UiLayer.Compose(over ?? words.Dot(pointed, false), words.Dot(pointed, !hand.Spent && (hand.Holding || hand.Cutting || hand.Staking || hand.Looking || hand.Salting || hand.Lining || hand.Grain >= 0))); presenter.Present(scene.Frame(tick, Shown()) with { Overlay = over }, true); }
    void Frame() { FreeStep(hand); Finish(hand); Serve(); if (soft.Part() > 0) scene.Refresh(); if (frames++ % (movie ? 4 : 8) == 0) { Draw(); if (movie) Png(Path.Combine(output!, $"{shots++:D4}.png"), Half(Taken(), 1920, 1080), 960, 540); } tick++; Live(); }
    void Still(int n) { while (n-- > 0) Frame(); } void Shot(string name) { if (movie) return; Draw(); Png(Path.Combine(output!, name + ".png"), Taken(), 1920, 1080); }
    void To(PointerEventKind kind, Vector2 at) => FreeTouch(hand, kind, PointerButton.Primary, at);
    void Drag(Vector2 a, Vector2 b, int steps, int stay = 0) { To(PointerEventKind.Move, a); To(PointerEventKind.Down, a); Frame(); for (int n = 1; n <= steps; n++) { To(PointerEventKind.Move, Vector2.Lerp(a, b, n / (float)steps)); Frame(); } Still(stay); To(PointerEventKind.Up, b); Frame(); }
    void Tap(Vector2 at) { To(PointerEventKind.Move, at); To(PointerEventKind.Down, at); Frame(); Frame(); To(PointerEventKind.Up, at); Frame(); }
    if (args.Contains("--look"))
    {
        // Only pictures: the finds and the pot from close by, raw on the ground and then on the fire.
        var l = scene.Larder!; void See(float yaw, float pitch, float far, Vector3 to, string name) { (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (yaw, pitch, far, to); Still(2); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (yaw, pitch, far, to); Shot(name); }
        Still(30); Vector3 Leaf(float x, float z) => new(l.Leaves.X + x, scene.Fire!.Ground + .01f, l.Leaves.Y + z); See(.1f, .75f, .30f, Leaf(0, -.03f), "k-shroom"); See(.3f, .35f, .22f, Leaf(-.02f, -.04f), "k-low"); See(.1f, .8f, .34f, Leaf(0, .07f), "k-green"); See(.1f, .8f, .42f, l.Pot + new Vector3(0, .04f, 0), "k-pot");
        l.Pot = new(scene.Fire!.NetMiddle.X, scene.Fire.Top + .002f, scene.Fire.NetMiddle.Y); Still(60); See(.1f, .7f, .42f, l.Pot + new Vector3(0, .04f, 0), "k-hot"); Say2("pictures only", true); return all;
    }
    Vector3 Mean(int grain) { int piece = soft.PieceOf(grain), many = 0; Vector3 m = default; for (int i = 0; i < volume.Inside.Length; i += 5) if (volume.Inside[i] && soft.PieceOf(i) == piece) { m += soft.At(i); many++; } return m / Math.Max(1, many); }
    int Inner(int kind) { Vector3 mean = default; var own = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && volume.Kind![i] == kind).ToArray(); foreach (int i in own) mean += soft.At(i); mean /= own.Length; return own.MinBy(i => Vector3.DistanceSquared(soft.At(i), mean)); }
    // Where a finger would touch that lump: a point of the picture that shows it.
    Vector2 On(int grain) { int piece = soft.PieceOf(grain); var best = Screen(Mean(grain)); if (Under(best) is { Kind: What.Meat } u && soft.PieceOf(u.Grain) == piece) return best; for (int i = 0; i < volume.Inside.Length; i += 97) if (volume.Inside[i] && soft.PieceOf(i) == piece && Screen(soft.At(i)) is var p && Under(p) is { Kind: What.Meat } v && soft.PieceOf(v.Grain) == piece) return p; return best; }
    float Hottest(int grain, float[] of) { int piece = soft.PieceOf(grain), many = 0; double sum = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == piece && Enumerable.Range(0, 3).Any(x => !volume.Linked(i, x) || !volume.Linked(i - volume.Step(x), x))) { sum += of[i]; many++; } return (float)(sum / Math.Max(1, many)); }
    double Grams(int grain) { int piece = soft.PieceOf(grain), many = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == piece) many++; return many * volume.H * volume.H * volume.H * 1.06e6; }
    int roast = Inner(4), one = Inner(2), two = Inner(1), three = Inner(3); var f = scene.Fire!; Still(60); Shot("1-start");
    Say2($"at once a fire (strength {f.Strength:F1}) and {soft.Pieces.Count} pieces of {string.Join(", ", new[] { roast, one, two, three }.Select(g => $"{Grams(g):F0} g"))}; all on the rock: {new[] { roast, one, two, three }.All(g => Floor(Mean(g)) == scene.BoardTop && Mean(g).Y > scene.BoardTop)}; no words: {said is null && !edible}", soft.Pieces.Count == 4 && f.Strength == 1 && said is null && new[] { roast, one, two, three }.All(g => Floor(Mean(g)) == scene.BoardTop));
    int cuts = volume.CutLinks; float yaw = scene.Yaw, pitch = scene.Pitch; var clear = new Vector2(.06f, .30f); Drag(clear, new(.16f, .36f), 30); Say2($"drawing over nothing looks round: {(scene.Yaw - yaw) * 57.3f:F0} and {(scene.Pitch - pitch) * 57.3f:F0} degrees", MathF.Abs(scene.Yaw - yaw) > .1f && MathF.Abs(scene.Pitch - pitch) > .05f); Drag(new(.16f, .36f), clear, 30); Say2($"and back, {MathF.Abs(scene.Yaw - yaw) * 57.3f:F1} degrees left", MathF.Abs(scene.Yaw - yaw) < .01f);
    Drag(On(one) - new Vector2(.12f, .02f), On(one) + new Vector2(.10f, .02f), 40); Say2("without the knife nothing is cut", volume.CutLinks == cuts); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide;
    if (args.Contains("--second"))
    {
        // One stick stands at the fire; the other is let go all over it, as fingers do. Meat must never leave the stick there.
        void Spear(MeatSpit s, int grain) { scene.Camera(); Drag(Screen(s.Point - new Vector3(.17f, 0, 0)), Screen(Mean(grain) + new Vector3(0, -.01f, .06f)), 60, 20); int n = 0; do { Frame(); n++; } while (s.Now != MeatSpit.Hold.Laid && n < 400); Still(40); } void Home() { if (roasting is not null) { Tap(new(110 / 1920f, 975 / 1080f)); Still(150); } }
        var (a1, b1) = (scene.Spits[0], scene.Spits[1]); Spear(a1, three); Drag(On(three), Screen(new(f.Middle.X - .03f, f.Top, f.Middle.Y + .10f)), 50, 10); Still(90); Say2($"the first stands: {a1.Now}", a1.Now == MeatSpit.Hold.Planted); Home(); Spear(b1, one); Say2($"the second has its meat: {b1.Now}", b1.Now == MeatSpit.Hold.Laid && b1.Loaded); Shot("n0-ready"); int kept = 0, tries = 0;
        foreach (float y in new[] { .16f, .26f, .36f, .48f }) foreach (float x in new[] { .63f, .70f, .78f })
        {
            Home(); if (!b1.Loaded) { Still(120); Spear(b1, one); } if (b1.Now == MeatSpit.Hold.Planted) { Drag(On(one), Screen(new(0, scene.BoardTop + .03f, .02f)), 40, 10); Still(60); } string from = b1.Now.ToString(); Drag(On(one), new(x, y), 40, 10); Still(tries % 5 == 4 ? 200 : 70); tries++; bool good = b1.Loaded && b1.Now == MeatSpit.Hold.Planted && a1.Loaded && a1.Now == MeatSpit.Hold.Planted; if (good) kept++; if (!good || tries % 5 == 0) Shot($"n{tries}");
            Console.WriteLine($"     let go at {x:F2} {y:F2} (from {from}): {b1.Now}, meat on it {b1.Loaded}; the first {a1.Now}, {a1.Loaded}");
        }
        Say2($"let go anywhere over the fire, the second stands there too with its meat: {kept} of {tries}", kept == tries);
        Still(200); int bites1 = meal.Bites; float roll1 = b1.Roll; var from1 = On(one); Drag(from1, new(from1.X + .02f, .97f), 40, 5); Still(100); Shot("n-eaten"); for (int n = 0; n < 500 && meal.Active; n++) Frame(); Still(60); Say2($"seen from close by and drawn down it is eaten: {meal.Bites - bites1} bite, the stick {b1.Now}, rolled {(b1.Roll - roll1) * 57.3f:F0} degrees", meal.Bites == bites1 + 1 && b1.Now == MeatSpit.Hold.Planted && b1.Loaded && b1.Roll == roll1); return all;
    }
    if (args.Contains("--again"))
    {
        // Finds let go anywhere, quickly and slowly, must be there to be taken up again, also by a finger that is a little off.
        var l = scene.Larder!; Vector2 At(MeatLarder.Thing t) => Screen(t.At + new Vector3(0, t.High * .4f, 0)); int good = 0, tries = 0; void Home() { if (roasting is not null) { Tap(new(110 / 1920f, 975 / 1080f)); Still(110); } }
        foreach (var t in new[] { l.Things.First(t => t.What == MeatLarder.Kind.Nobiru), l.Things.First(t => t.What == MeatLarder.Kind.Cress), l.Things.First(t => t.What == MeatLarder.Kind.Shiitake) })
            foreach (var (where, to) in new (string, Vector2)[] { ("rock, front left", new(.27f, .37f)), ("rock, middle", new(.38f, .33f)), ("rock, back", new(.30f, .16f)), ("on a slice", On(one)), ("rock, right edge", new(.585f, .35f)), ("rock, front edge", new(.40f, .52f)), ("by the knife", new(.52f, .13f)), ("stump", new(.50f, .66f)), ("the salt", new(.48f, .87f)), ("ground", new(.76f, .80f)), ("beside the pot", new(.71f, .72f)), ("fire stones", new(.80f, .55f)), ("far away", new(.93f, .30f)) })
            {
                Home(); bool quick = tries % 2 == 0; Drag(At(t), to, quick ? 8 : 40, quick ? 0 : 20); Still(70); Home(); var rests = t.At; var on = At(t); tries++;
                Drag(on + new Vector2(.008f, tries % 3 == 0 ? .012f : -.008f), on + new Vector2(-.05f, -.07f), 25, 15); bool took = t.Held; float moved = Vector3.Distance(rests, t.At); Still(60); if (moved > .02f) good++; else Shot($"a{tries}");
                if (moved <= .02f) Console.WriteLine($"     {t.What} {where}: moved {moved * 1000:F0} mm, lay at {rests:F3}, floor {Floor(rests):F3}, on the picture {on:F2}; there: {Under(on).Kind}, thing {hand.Thing is not null}, held {t.Held}, eaten {t.Eaten}, busy {scene.Spits.Any(s => s.Busy)} {turning is not null}, looks from {scene.Distance:F2}");
            }
        // A long herb is taken by the tips of its leaves.
        { Home(); var t = l.Things.First(q => q.What == MeatLarder.Kind.Nobiru); Drag(At(t), new(.30f, .40f), 40, 20); Still(70); int tips = 0; var spread = new[] { .02f, .05f, .08f, .11f }; foreach (float along in spread) { var turn = Matrix4x4.CreateRotationY(t.Yaw); var tip = t.Drawn!.Value.Mesh.Vertices.MinBy(v => MathF.Abs(v.Position.X - along) + MathF.Abs(v.Position.Z)).Position; var s1 = t.At; var finger1 = Screen(Vector3.Transform(tip, t.Drawn.Value.World)); Drag(finger1, finger1 + new Vector2(.05f, 0), 20, 15); if (Vector3.Distance(s1, t.At) > .02f) tips++; Still(40); } Say2($"by its leaves too: {tips} of {spread.Length}", tips == spread.Length); }
        // All eight about the rock, between and upon the meat, by a hasty finger.
        var chance = new Random(5); float C(float a, float b) => a + (b - a) * chance.NextSingle(); int good2 = 0, tries2 = 0, others = 0;
        for (int n = 0; n < 48; n++)
        {
            Home(); var t = l.Things[n % l.Things.Count]; var s0 = t.At; var on = At(t); var press = on + new Vector2(C(-.010f, .010f), C(-.014f, .014f)); var (eye4, way4) = scene.Ray(press); if (Under(press).Kind == What.Meat || l.Touch(eye4, way4, .005f) is { } other && other.Thing != t) { others++; continue; } /* the finger is plainly on something else */ Vector2 goal2; do goal2 = new(C(.24f, .58f), C(.14f, .46f)); while (Vector2.Distance(goal2, press) < .03f); /* nearer than that it is a tap */ Drag(press, goal2, chance.Next(6, 30), chance.Next(0, 12)); bool went = Vector3.Distance(s0, t.At) > .01f; Still(chance.Next(5, 60)); tries2++; if (went) good2++;
            else { var hit = Under(on); var ray = scene.Ray(on); Shot($"b{n}"); Console.WriteLine($"     {n} {t.What} at {t.At:F3} on {on:F2}: under {hit.Kind} at {(hit.Kind == What.Meat ? Vector3.Distance(ray.Item1, hit.At) : 0):F3}, pick {l.Pick(ray.Item1, ray.Item2)?.Thing.What} {l.Pick(ray.Item1, ray.Item2)?.Far:F3}, held {t.Held}, eaten {t.Eaten}, view {roasting?.Grain}, armed {armed}"); }
        }
        Shot("a-all"); Say2($"all of them about the rock, taken up by a hasty finger: {good2} of {tries2}, {others} times it was on something else", good2 == tries2 && tries2 >= 30);
        Say2($"taken up again wherever it was laid: {good} of {tries}", good == tries); return all;
    }
    if (args.Contains("--thumb"))
    {
        // A real finger lands some 2 mm beside what it means: .026 of the height of a phone, one deviation. Meat and finds are moved about on rock, plate, stump and grate.
        var l = scene.Larder!; var chance = new Random(args.Contains("--odd") ? 12 : 11); float U() => chance.NextSingle(); Vector2 Beside2() { float r, a; do { r = .026f * MathF.Sqrt(-2 * MathF.Log(1 - U())); } while (r > .065f); a = U() * MathF.Tau; if (!finger) r *= .27f; /* a mouse is surer: half a millimetre */ return new(r * MathF.Cos(a) * 9 / 16, r * MathF.Sin(a)); }
        void Home() { if (roasting is not null) { Tap(new(110 / 1920f, 975 / 1080f)); Still(110); } } int[] lumps4 = [one, two, three]; Vector2 At(MeatLarder.Thing t) => Screen(t.At + new Vector3(0, t.High * .4f, 0)); int went = 0, other = 0, looked = 0, spent = 0, n5 = 0, missed = 0;
        // A touch while the lump still turns over from the last tap must count, also when the eye flies to the plate meanwhile.
        { Tap(On(one)); Still(12); var s5 = Mean(one); var p5 = On(one); var to5 = new Vector2(.30f, .42f); Drag(p5, to5, 40, 80); float left5 = Vector2.Distance(On(one), to5); Still(60); Say2($"taken up while it still turns over: went {Vector3.Distance(s5, Mean(one)) * 100:F0} cm, to {left5:F3} of the finger", left5 < .05f && Vector3.Distance(s5, Mean(one)) > .03f);
          Drag(On(two), Screen(new Vector3(scene.Dish!.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y)), 50, 20); Still(120); Home(); Still(60); bool dish5 = OnPlate(two); Tap(On(two)); Still(20); var p6 = On(two); var to6 = new Vector2(.40f, .09f); /* beyond the plate, also from close by */ Drag(p6, to6, 40, 100); Still(120); Say2($"and from the plate ({dish5}) while the eye flies: it lies at {Mean(two):F2}, on the plate {OnPlate(two)}", dish5 && !OnPlate(two)); Home(); Still(30); }
        // Held without moving it comes up by itself, and lies down again.
        Home(); Still(60); { var p = On(two); To(PointerEventKind.Move, p); To(PointerEventKind.Down, p); float y = Mean(two).Y, top = 0; for (int k = 0; k < 90; k++) { Frame(); top = Math.Max(top, Mean(two).Y - y); } To(PointerEventKind.Up, p); Still(120); Say2($"held still it comes up {top * 1000:F0} mm", top > .015f && roasting is null); }
        // The stick at the fire is taken away by drawing it up, seen from close by.
        if (args.Contains("--stand")) { Home(); Still(60); var s = scene.Spits[0]; scene.Camera(); Drag(Screen(s.Point - new Vector3(.17f, 0, 0)), Screen(Mean(three) + new Vector3(0, -.01f, .06f)), 60, 20); int k = 0; do { Frame(); k++; } while (s.Now != MeatSpit.Hold.Laid && k < 400); Still(40); Drag(On(three), Screen(new(f.Middle.X - .03f, f.Top, f.Middle.Y + .10f)), 50, 10); Still(150); bool stood = s.Now == MeatSpit.Hold.Planted && roasting is not null; Shot("t-near"); var p = On(three); Drag(p, new(.20f, Math.Max(.05f, p.Y - .30f)), 50, 30); Still(150); Shot("t-away"); Say2($"stood {stood}; drawn up and away it is {s.Now}, meat on it {s.Loaded}, seen from afar {roasting is null}", stood && s.Now != MeatSpit.Hold.Planted && s.Loaded && roasting is null);  return all; }
        for (int n = 0; n < 66; n++)
        {
            Home(); int m = n % 11; var t = m < 8 ? l.Things[m] : null; int g = m < 8 ? -1 : lumps4[m - 8]; if (t is { Eaten: >= 0 } || g >= 0 && soft.PieceOf(g) < 0) continue; var from = t is not null ? t.At : Mean(g); var on = t is not null ? At(t) : On(g); var press = on + Beside2(); var to = (n * 7 % 5) switch { 0 => new Vector2(.32f + .10f * U(), .62f + .22f * U()), 1 => new(.62f + .14f * U(), .15f + .08f * U()), _ => new Vector2(.27f + .30f * U(), .16f + .28f * U()) };
            var near5 = l.Beside(scene.Camera().ViewProjection, press, 16f / 9).Select(q => (Name: q.Thing.What.ToString(), Own: q.Thing == t, q.Far, q.Middle)).Concat(scene.Beside(press, 16f / 9).Select(q => (Name: "meat", Own: g >= 0 && q.Key == soft.PieceOf(g), q.Value.Far, q.Value.Middle))).OrderBy(q => q.Far).Take(4).ToArray(); string wood5 = (AtKnife(press) && ToKnife(press) is < .040f and var k5 ? $"knife {k5 * 73:F1} " : "") + string.Join(" ", scene.Spits.Select(s => { var (e5, w5) = scene.Ray(press); return s.Under(e5, w5, out float m5) is { } a5 ? $"stick {m5 / a5 / .564f * 73:F1}" : ""; }));
            To(PointerEventKind.Move, press); To(PointerEventKind.Down, press); bool lost = hand.Spent, look = hand.Looking; var got = hand.Thing; int grain5 = hand.Grain; Frame(); int steps = 8 + (int)(U() * 26); for (int k = 1; k <= steps; k++) { To(PointerEventKind.Move, Vector2.Lerp(press, to, k / (float)steps)); Frame(); } Still((int)(U() * 14)); To(PointerEventKind.Up, to); Frame(); bool right = t is not null ? got == t : grain5 >= 0 && soft.PieceOf(grain5) == soft.PieceOf(g); Still(10 + (int)(U() * 60)); n5++;
            if (armed) { LayKnife(); Still(120); } if (look) (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide; if (right) went++; else if (look) looked++; else if (lost) spent++; else other++; if (!right && (near5.Length == 0 || near5[0].Own && near5.Skip(1).All(q => q.Far > near5[0].Far + .014f) && (wood5.Trim().Length == 0 || wood5.StartsWith("knife") && ToKnife(press) > near5[0].Far + .014f))) missed++; /* no other thing within a millimetre of it */ if (!right) Console.WriteLine($"     {n} {(t is not null ? t.What.ToString() : "meat")} {Vector2.Distance((press - on) * new Vector2(16f / 9, 1), default) * 73:F1} mm beside: {(look ? "looked round" : lost ? "nothing" : $"took {got?.What.ToString() ?? $"grain {grain5}, pot {hand.Pot}, stick {scene.Spit?.Now}"}")}; near: {string.Join(", ", near5.Select(q => $"{(q.Own ? "*" : "")}{q.Name} {q.Far * 73:F1}/{q.Middle * 73:F1}"))} {wood5}"); if (n is 30 or 60) Shot($"t{n}");
        }
        Say2($"moved by a real finger: {went} of {n5}; looked round instead {looked}, took another {other}, nothing happened {spent}. Nearest to the finger and yet not taken: {missed}", looked == 0 && spent == 0 && missed == 0 && n5 >= 55 && went >= n5 * .75f);
        return all;
    }
    if (args.Contains("--first"))
    {
        // What a newcomer may do first, and in a hurry.
        var l = scene.Larder!; void Anew() { NewCamp(); hand.Clear(); l = scene.Larder!; f = scene.Fire!; Still(20); } var plate7 = new Vector3(scene.Dish!.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y); Vector2 At(MeatLarder.Thing t) => Screen(t.At + new Vector3(0, t.High * .4f, 0));
        MeatLarder.Thing[] Of(MeatLarder.Kind k) => [.. l.Things.Where(t => t.What == k)]; Vector2 B(float x) => new(x / 1920f, 975 / 1080f); var net = new Vector3(f.NetMiddle.X, f.Top, f.NetMiddle.Y);
        if (!args.Contains("--plate"))
        {
        Anew(); var lies0 = Lying(); Tap(Screen(Vector3.Lerp(lies0.A, lies0.B, .5f))); Still(80); Say2($"the knife is the first thing touched: {armed}, above the rock {Above()}", armed && Above());
        Anew(); { var t = Of(MeatLarder.Kind.Shiitake)[0]; Drag(At(t), Screen(plate7), 50, 10); Still(100); Tap(At(t)); Still(100); Tap(B(255)); Still(60); Say2($"a mushroom on the plate, then the button to cut: {armed}", OnDish(t) && armed); }
        foreach (int quick in new[] { 4, 12, 24 }) foreach (string where in new[] { "grate", "plate", "pot" })
        {
            Anew(); var t = Of(MeatLarder.Kind.Shiitake)[1]; Drag(At(t), Screen(where == "grate" ? net : where == "plate" ? plate7 : l.Pot + new Vector3(0, MeatLarder.Tall, 0)), quick); int took = 0; while (t.Held && took < 200) { Frame(); took++; } Still(60);
            bool there = where == "grate" ? f.OnNet(t.At) : where == "plate" ? OnDish(t) : l.Inside(t); Say2($"a mushroom flicked to the {where} in {quick / 60f:F2} s: there {there}, after {took / 60f:F2} s more", there && took < 90);
        }
        Anew(); { var all7 = Of(MeatLarder.Kind.Shiitake); Drag(At(all7[0]), Screen(net - new Vector3(.05f, 0, 0)), 5); Drag(At(all7[1]), Screen(net + new Vector3(.05f, 0, 0)), 5); Still(150); Say2($"two, one right after the other: {all7[..2].Count(t => f.OnNet(t.At))}", all7[..2].All(t => f.OnNet(t.At))); }
        // The card of what cooks stays while something else is carried.
        Anew(); { int one7 = Inner(1), other = Inner(4); Drag(On(one7), Screen(net), 60); Still(240); if (roasting is not null) { Tap(B(110)); Still(120); } int before7 = Cards().Count; var from = On(other); To(PointerEventKind.Move, from); To(PointerEventKind.Down, from); Frame(); for (int n = 1; n <= 20; n++) { To(PointerEventKind.Move, from + new Vector2(0, -.004f * n)); Frame(); } Still(180); int during = Cards().Count; bool holds = held is not null; To(PointerEventKind.Up, from + new Vector2(0, -.08f)); Still(60); Say2($"another lump carried for 3 s: {holds}; cards {before7} before, {during} meanwhile", holds && before7 == 1 && during == 1); }
        File.WriteAllText(Path.Combine(output!, "report.txt"), report.ToString()); return all;
        }
        // Stars without meat, on a plate laid by hand of the check.
        (int Stars, bool Met) Serve7(Action<MeatLarder.Thing[], MeatLarder.Thing[]> make) { Anew(); var s = Of(MeatLarder.Kind.Shiitake); var c = Of(MeatLarder.Kind.Cress); make(s, c); int k = 0; foreach (var t in s.Concat(c).Where(t => t.Wet)) { t.Wet = false; t.At = plate7 + new Vector3(-.05f + .05f * (k % 3), .01f, -.03f + .06f * (k++ / 3)); } Still(30); Present(false); return (served!.Value.Stars, served.Value.Of.Mushroom); }
        void On7(MeatLarder.Thing t, float cooked, float brown, float salt) => (t.Wet, t.Cooked, t.Brown, t.Salt) = (true, cooked, brown, salt);
        int weed = Serve7((s, c) => On7(c[0], 0, 0, 0)).Stars, weedSalt = Serve7((s, c) => On7(c[0], 0, 0, .15f)).Stars, fine = Serve7((s, c) => { foreach (var t in s) On7(t, 1, .7f, .15f); }).Stars, plain = Serve7((s, c) => { foreach (var t in s) On7(t, 1, .7f, 0); }).Stars, rawer = Serve7((s, c) => { foreach (var t in s) On7(t, .1f, 0, .15f); }).Stars, black = Serve7((s, c) => { foreach (var t in s) On7(t, 1, 1.8f, .15f); }).Stars;
        Say2($"stars: raw cress {weed}, salted {weedSalt}; mushrooms browned and salted {fine}, without salt {plain}, raw {rawer}, black {black}", weed <= 1 && weedSalt <= 1 && fine == 3 && plain == 2 && rawer <= 1 && black == 0);
        // A slice is thin by its thickness, whatever way it was cut; three thick lumps are not.
        Anew(); { var own = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && volume.Kind![i] == 4).ToArray(); var mid = own.Aggregate(Vector3.Zero, (s, i) => s + Lat(i) / own.Length); Vector3 Lat(int i) => new Vector3(i % volume.Nx, i / volume.Nx % volume.Ny, i / (volume.Nx * volume.Ny)) * (float)volume.H; var worst = 0f; foreach (var way in new[] { Vector3.UnitX, Vector3.Normalize(new(1, 0, 1)), Vector3.Normalize(new(1, 2, 3)) }) { float thick = volume.Thick([.. own.Where(i => MathF.Abs(Vector3.Dot(Lat(i) - mid, way)) < .006f)]); worst = Math.Max(worst, MathF.Abs(thick - .012f)); } string lumps7 = string.Join(" ", new[] { 1, 2, 3, 4 }.Select(k => $"{volume.Thick([.. Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && volume.Kind![i] == k)]) * 1000:F0}")); Say2($"slices of 12 mm measured within {worst * 1000:F1} mm; the lumps at the start {lumps7} mm", worst < .0015f); }
        // The pot does not cook on behind the finished dish, and the book keeps what the guest thought.
        Anew(); { l.Pot = new(net.X, f.Top + .002f, net.Z); l.Temperature = 99; l.Boiled = 5; var t = Of(MeatLarder.Kind.Maitake)[0]; t.At = l.Pot + new Vector3(0, .05f, 0); Still(30); Present(true); float cooked = t.Cooked, broth = l.Flavour; int stars7 = served!.Value.Stars; Still(60 * 8); Say2($"8 s behind the finished pot: cooked {cooked:F2} to {t.Cooked:F2}, broth {broth:F2} to {l.Flavour:F2}", cooked == t.Cooked && broth == l.Flavour); served = null; Still(60 * 3); Say2($"going back to it, it cooks on: {t.Cooked:F2}", t.Cooked > cooked); }
        while (MeatGuest.All[guests % MeatGuest.All.Length].Name != "きのこ採りの名人") guests++; guest = MeatGuest.All[guests % MeatGuest.All.Length]; Serve7((s, c) => { foreach (var t in s) On7(t, 1, .7f, .15f); }); HandOver(); Still(200); var kept7 = new MeatBook(Path.Combine(output!, "book")).Pages; Say2($"in the book on the disk: \"{kept7.LastOrDefault()?.Goal}\", as wished {kept7.LastOrDefault()?.Met}, {kept7.LastOrDefault()?.Stars} stars", kept7.Count == 1 && kept7[0] is { Met: true, Stars: 3 } p7 && p7.Goal == guest.Wish);
        NextGuest(); Serve7((s, c) => On7(c[0], 0, 0, 0)); HandOver(); Still(200); kept7 = new MeatBook(Path.Combine(output!, "book")).Pages; Say2($"and one that was not wished for: {kept7.LastOrDefault()?.Met}", kept7.Count == 2 && !kept7[1].Met); reading = true; leaf = 0; Shot("f-book"); reading = false;
        File.WriteAllText(Path.Combine(output!, "report.txt"), report.ToString()); return all;
    }
    if (args.Contains("--larder"))
    {
        // Mushrooms on the grate, the pot, salt by the button, and the finished dish.
        var l = scene.Larder!; Vector2 At(MeatLarder.Thing t) => Screen(t.At + new Vector3(0, t.High * .4f, 0)); Vector2 B(float x) => new(x / 1920f, 975 / 1080f); void Home() { if (roasting is null) return; Tap(B(110)); Still(110); }
        MeatLarder.Thing[] Of(MeatLarder.Kind k) => [.. l.Things.Where(t => t.What == k)]; var shii = Of(MeatLarder.Kind.Shiitake); var cress = Of(MeatLarder.Kind.Cress); var plate6 = new Vector3(scene.Dish!.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y); bool inView = l.Things.All(t => At(t) is { X: > .03f and < .97f, Y: > .04f and < .92f }); Say2($"at the start all finds are in the picture: {inView}, the pot at {Screen(l.Pot).X:F2} {Screen(l.Pot).Y:F2}", inView);
        var net = new Vector3(f.NetMiddle.X, f.Top, f.NetMiddle.Y); int near8 = 0; for (int n = 0; n < 3; n++) { Drag(At(shii[n]), Screen(net + new Vector3((n - 1) * .055f, 0, .02f)), 40, 10); Still(90); if (n == 0) Shot("l-first"); if (roasting is not null) near8++; } Say2($"three mushrooms on the grate: {shii.Count(t => f.OnNet(t.At))}; the eye went there {near8} times", shii.All(t => f.OnNet(t.At)) && near8 == 0);
        Tap(At(shii[1])); Still(100); bool over = shii[1].Over; Shot("l-grate"); float t20 = 0; for (int n = 0; n < 60 * 34; n++) { Frame(); if (n == 60 * 17) t20 = shii[0].Cooked; } Shot("l-grilled"); Say2($"turned {over} from afar {roasting is null}; cooked {t20:F2} at 20 s, {shii[0].Cooked:F2} and brown {shii[0].Brown:F2} at 37 s", over && roasting is null && shii[0].Cooked > .9f && shii[0].Brown is > .25f and < 1.4f);
        for (int n = 0; n < 3; n++) { Drag(At(shii[n]), Screen(plate6 + new Vector3(-.03f + n * .035f, 0, -.05f)), 50, 10); Still(100); if (roasting is not null) near8++; } Say2($"on the plate: {shii.Count(OnDish)}, seen from {scene.Distance:F2} m", shii.All(OnDish) && near8 == 0);
        Home(); Drag(At(cress[0]), Screen(plate6 + new Vector3(.06f, 0, .0f)), 50, 10); Still(100); bool wide8 = roasting is null; Tap(Screen(plate6 + new Vector3(-.02f, 0, .06f))); Still(100); Say2($"the eye stayed {wide8}; a tap on the plate brings it close: {scene.Distance:F2} m", wide8 && roasting?.Grain == Plate); Shot("l-plate"); Tap(B(420)); Still(5); Say2($"the salt is in the hand: {salting}", salting); To(PointerEventKind.Down, At(shii[0])); for (int n = 0; n < 70; n++) Frame(); Shot("l-salt"); To(PointerEventKind.Up, At(shii[0])); Frame(); Say2($"held for a second or so: {shii[0].Salt:F2} g on it, gauge {dosed:F2}", shii[0].Salt > .02f && dosed > 0); foreach (var t in shii[1..]) { To(PointerEventKind.Down, At(t)); for (int n = 0; n < 40; n++) Frame(); To(PointerEventKind.Up, At(t)); Frame(); } Tap(B(140)); Still(5); Say2($"and laid down: {!salting}", !salting && roasting?.Grain == Plate);
        Tap(B(1700)); Still(180); Shot("l-served"); Say2($"finished: {served?.Title}, {served?.Stars} stars, {string.Join(" / ", served?.Lines ?? [])}; pages {book!.Pages.Count}", served is { Eating: false } && book.Pages.Count == 0); { string who = guest.Name; Tap(B(1690)); Still(90); Shot("l-given"); Say2($"{who} got it: \"{served?.Reply}\", {served?.Stars} stars, as wished {served?.Page.Met}; pages {book.Pages.Count}", served is { Eating: true, Stars: <= 2, Page.Met: false } && pictured && book.Pages.Count == 1); int before5 = l.Things.Count; Tap(B(1690)); Still(70); Shot("l-next"); Say2($"the next guest: {guest.Name}; plate empty {!Served()}, finds {before5} to {l.Things.Count}, seen from afar {roasting is null}", guest.Name != who && served is null && !Served() && l.Things.Count == 8 && l.Things.All(t => t.Cooked == 0) && roasting is null); } Still(60);
        // The pot goes over the fire with its water, then meat, mushroom and herbs go in.
        Drag(Screen(l.Pot + new Vector3(0, .06f, 0)), Screen(net), 60, 60); Still(260); { Shot("l-cold"); Still(60 * 11); Shot("l-warm"); } Say2($"the pot stands on the grate: {l.Hot}, {(l.Pot.Y - f.Top) * 1000:F0} mm above it, water {l.Temperature:F0} degrees", l.Hot && roasting is null); Shot("l-pot"); float afar = scene.Distance; int drawnIn = 0; Home(); Shot("l-camp");
        int[] fit = [.. new[] { three, two, one }.Where(Fits)]; Console.WriteLine($"     fits: {string.Join(" ", new[] { roast, one, two, three }.Select(g => $"{Grams(g):F0} g {Fits(g)}"))}"); int into = fit.FirstOrDefault(-1); if (into >= 0) { Drag(On(into), Screen(l.Pot + new Vector3(0, MeatLarder.Tall, 0)), 60, 50); Still(240); Shot("l-meat"); Say2($"meat in the pot: {l.Potted.Contains(soft.PieceOf(into))}, {(Mean(into).Y - l.Pot.Y) * 1000:F0} mm above its foot, {l.MeatGrams:F0} g", l.Potted.Contains(soft.PieceOf(into)) && Mean(into).Y < l.Rim); if (roasting is not null || scene.Distance != afar) drawnIn++; Home(); }
        var rest = l.Things.Where(t => !(t.What == MeatLarder.Kind.Shiitake)).Take(4).ToArray(); foreach (var t in rest) { Drag(At(t), Screen(l.Pot + new Vector3((Array.IndexOf(rest, t) - 1.5f) * .03f, MeatLarder.Tall, 0)), 50, 10); Still(90); if (roasting is not null || scene.Distance != afar) drawnIn++; Home(); } Say2($"the eye went to the pot by itself {drawnIn} times", drawnIn == 0); Say2($"finds in the pot: {l.Things.Count(l.Inside)} of {rest.Length}", rest.All(l.Inside));
        Tap(Screen(l.Pot + new Vector3(0, .02f, MeatLarder.Inner))); Still(100); Shot("l-start"); Say2($"a tap on the pot brings it close: {scene.Distance:F2} m", roasting?.Grain == Kettle && scene.Distance < .7f); for (int n = 0; n < 60 * 42; n++) Frame(); Shot("l-boil"); Say2($"after 45 s: {l.Temperature:F0} degrees, boiled {l.Boiled:F0} s, broth {l.Flavour:F2}, meat core {(into < 0 ? 0 : scene.Heat.Peak[into]):F0}, finds {string.Join(" ", l.Things.Select(t => $"{t.Cooked:F1}"))}", l.Temperature > 98 && l.Flavour > .4f && rest.All(t => t.Cooked > .9f));
        Tap(B(280)); To(PointerEventKind.Down, new(.5f, .5f)); for (int n = 0; n < 130; n++) Frame(); Shot("l-potsalt"); To(PointerEventKind.Up, new(.5f, .5f)); Frame(); Say2($"salted: {l.Seasoned:F2}, gauge {dosed:F2}", l.Seasoned is > .25f and < 1.6f); Tap(B(140)); Still(10); Tap(B(1700)); Still(170); Shot("l-stew"); Say2($"finished: {served?.Title}, {served?.Stars} stars, {string.Join(" / ", served?.Lines ?? [])}", served is { Pot: true } && book.Pages.Count == 1);
Tap(B(1690)); Still(90); Shot("l-thanks"); Say2($"{guest.Name} got it: \"{served?.Reply}\", {served?.Stars} stars, as wished {served?.Page.Met}; pages {book.Pages.Count}", served is { Page.Met: true, Stars: >= 1 } && book.Pages.Count == 2);
        Tap(B(1690)); Still(70); Shot("l-third"); Say2($"the pot is back, empty: {l.Things.Count(l.Inside)} finds and {l.Potted.Count} lumps in it, broth {l.Flavour:F1}, {l.Things.Count} finds on the leaves, now {guest.Name}; cards {Cards().Count}; inverted {soft.Measure().Inverted}", served is null && Cards().Count == 0 && !l.Things.Any(l.Inside) && l.Potted.Count == 0 && l.Flavour == 0 && l.Things.Count == 8); Still(60); Tap(new(1822 / 1920f, 74 / 1080f)); Shot("l-help"); Tap(new(1116 / 1920f, 830 / 1080f)); Still(5); Shot("l-book"); Say2($"the book opens: {reading}", reading); Tap(B(960) with { Y = 1026 / 1080f }); Say2("and closes", !reading); File.WriteAllText(Path.Combine(output!, "report.txt"), report.ToString()); return all;
    }
    if (args.Contains("--lay"))
    {
        // Meat drawn to the grate as fingers do it: quickly, and let go somewhere about it.
        int good1 = 0, tries1 = 0; Vector2 mid = Screen(new(f.NetMiddle.X, f.Top, f.NetMiddle.Y)); Console.WriteLine($"     the grate is at {mid.X:F2} {mid.Y:F2}, its corners {string.Join(" ", new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }.Select(c => Screen(new(f.NetMiddle.X + c.Item1 * MeatFire.NetHalf.X, f.Top, f.NetMiddle.Y + c.Item2 * MeatFire.NetHalf.Y))).Select(c => $"{c.X:F2},{c.Y:F2}"))}");
        foreach (var d in new Vector2[] { new(0, 0), new(-.04f, 0), new(.04f, 0), new(-.07f, .02f), new(.07f, .02f), new(0, -.05f), new(0, -.09f), new(0, .04f), new(-.04f, .06f), new(.05f, .06f) }) foreach (int steps in new[] { 12, 40 })
        {
            int g = tries1 % 3 == 0 ? one : tries1 % 3 == 1 ? two : three; var there = mid + d; var from = On(g); if (tries1 == 1) { To(PointerEventKind.Down, from); for (int n = 1; n <= 50; n++) { To(PointerEventKind.Move, Vector2.Lerp(from, there, n / 50f)); Frame(); } Still(30); Shot("g-over"); To(PointerEventKind.Up, there); Frame(); } else Drag(from, there, steps); Still(110); var lay = Mean(g); bool ok1 = f.OnNet(lay) && held is null; tries1++; if (ok1) good1++; if (!ok1 || tries1 % 7 == 1) Shot($"g{tries1}"); Console.WriteLine($"     {(ok1 ? "ok" : "--")} let go at {d.X:F2} {d.Y:F2} after {steps}: on the grate {f.OnNet(lay)}, over embers {f.Over(lay)}, at {lay - new Vector3(f.NetMiddle.X, f.Top, f.NetMiddle.Y):F3}");
            if (roasting is not null) { Tap(new(110 / 1920f, 975 / 1080f)); Still(150); } if (soft.Grab(soft.At(g), g)) { soft.Release(); } var home1 = new Vector3(-.12f + .10f * (tries1 % 3), scene.BoardTop + .05f, .10f); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide; Drag(On(g), Screen(home1), 50); Still(120); if (roasting is not null) { Tap(new(110 / 1920f, 975 / 1080f)); Still(150); } glide = null; (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide;
        }
        Say2($"let go about the grate, meat lies on it: {good1} of {tries1}", good1 == tries1);
        // Several side by side, all let go at the same place; and the embers in front can still be reached.
        foreach (int g in new[] { one, two, three }) { Drag(On(g), mid, 30); Still(200); if (roasting is not null) { Tap(new(110 / 1920f, 975 / 1080f)); Still(150); } } Shot("g-three"); int lain = new[] { one, two, three }.Count(g => f.OnNet(Mean(g))); Say2($"three let go at the same place lie on the grate: {lain}, heights {string.Join(" ", new[] { one, two, three }.Select(g => $"{(Mean(g).Y - f.Top) * 1000:F0}"))} mm", lain == 3);
        int bedded1 = 0, tried1 = 0; foreach (int g in new[] { three, one, two }) foreach (var spot in new Vector2[] { new(-.02f, .06f), new(.05f, .09f) })
        {
            var bed1 = new Vector3(f.Middle.X + spot.X, 0, f.Middle.Y + spot.Y); Drag(On(g), Screen(bed1 with { Y = f.Embers(bed1.X, bed1.Z) }), 40, 10); Still(200); tried1++; bool in1 = f.Over(Mean(g)) && !f.OnNet(Mean(g)); if (in1) bedded1++; Shot($"g-bed{tried1}"); Console.WriteLine($"     embers: {in1}, {Mean(g) - new Vector3(f.Middle.X, f.Ground, f.Middle.Y):F3}"); if (roasting is not null) { Tap(new(110 / 1920f, 975 / 1080f)); Still(150); }
            Drag(On(g), Screen(new(-.05f, scene.BoardTop + .02f, .05f)), 40); Still(120);
        }
        Say2($"let go over the embers it stays on them: {bedded1} of {tried1}", bedded1 == tried1); return all;
    }
    // On the grate, and straight on the embers.
    bool Close() => roasting is not null && scene.Distance < .7f; void Back(string what) { Tap(new(110 / 1920f, 975 / 1080f)); Still(150); Say2($"back from {what}: {scene.Distance:F2} m", roasting is null && scene.Distance > 1.2f); }
    Drag(On(one), Screen(new(f.NetMiddle.X, f.Top, f.NetMiddle.Y)), 60); Shot("2-carried"); Still(220); var lies = Mean(one); { var on3 = Screen(lies); Shot("2a-close"); Say2($"what is laid on the grate is seen from close by: {scene.Distance:F2} m, at {on3.X:F2} {on3.Y:F2}", Close() && Vector2.Distance(on3, new(.5f, .5f)) < .12f); } Back("the grate"); Say2($"a slice laid on the grate: {f.OnNet(lies)}, {(lies.Y - f.Top) * 1000:F0} mm above it", f.OnNet(lies) && held is null);
    var coals = new Vector3(f.Middle.X - .02f, 0, f.Middle.Y + .06f); { var a2 = On(two); To(PointerEventKind.Move, a2); To(PointerEventKind.Down, a2); Frame(); Frame(); Shot("2b-touched"); To(PointerEventKind.Cancel, a2); Frame(); } Drag(On(two), Screen(coals with { Y = f.Embers(coals.X, coals.Z) }), 60); Still(230); lies = Mean(two); Shot("2c-close"); Say2($"the embers too: {scene.Distance:F2} m", Close()); Back("the embers"); Say2($"a slice laid on the embers: over them {f.Over(lies)}, {(lies.Y - f.Embers(lies.X, lies.Z)) * 1000:F0} mm above them", f.Over(lies) && lies.Y < f.Top - .02f && lies.Y > f.Embers(lies.X, lies.Z)); Shot("3-embers");
    // The knife.
    float far1 = scene.Distance; var knife = Lying(); Tap(Screen(Vector3.Lerp(knife.A, knife.B, .5f))); Say2($"a tap takes up the knife: {armed}", armed); var long1 = Mean(roast); var across = Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, .25f)); int pieces = soft.Pieces.Count;
    Still(80); bool all4 = Lumps().Where(l => l.High > scene.BoardTop && l.At.All(p => MathF.Abs(p.X) < soft.BoardHalf.X)).All(l => l.At.All(p => Seen(p) is { X: > .02f and < .98f, Y: > .02f and < .98f })); Say2($"that alone brings the eye straight above the meat: {scene.Pitch * 57.3f:F0} degrees, {far1:F2} -> {scene.Distance:F2} m, all of it on the rock in the picture: {all4}", Above() && scene.Pitch > 1.25f && all4);
    while ((tick - taken) % 144 != 66) Frame(); Shot("4-0-shown"); Tap(On(roast)); Still(90); Shot("4a-above"); var seen = Screen(Mean(roast)); Say2($"a press on the meat brings the eye straight above it: {scene.Pitch * 57.3f:F0} degrees, {far1:F2} -> {scene.Distance:F2} m, it lies at {seen.X:F2} {seen.Y:F2}", scene.Pitch > 1.25f && scene.Distance < .7f && Vector2.Distance(seen, new(.5f, .5f)) < .1f && armed);
    // Strokes as people draw them: careless about where they begin and end. Each has to do what it shows.
    void Slide(Vector2 a, Vector2 b, int n) { for (int k = 1; k <= n; k++) { To(PointerEventKind.Move, Vector2.Lerp(a, b, k / (float)n)); Frame(); } }
    var was = new int[volume.Inside.Length]; void Cut(string name, int grain, Vector2 from, Vector2 to, bool parts = true)
    {
        if (Vector2.Distance(Screen(Mean(grain)), new(.5f, .5f)) > .12f) { Tap(On(grain)); Still(90); } var m = Screen(Mean(grain)); from = Vector2.Clamp(m + from, new(.15f, .04f), new(.97f, .96f)); to = Vector2.Clamp(m + to, new(.15f, .04f), new(.97f, .96f)); for (int i = 0; i < was.Length; i++) was[i] = volume.Inside[i] ? soft.PieceOf(i) : -1; int links = volume.CutLinks, before2 = soft.Pieces.Count; float yaw2 = scene.Yaw;
        To(PointerEventKind.Down, from); Frame(); Slide(from, to, 16); Shot("4-" + name + "-line"); var l = line; bool untouched = volume.CutLinks == links; float off = l is null ? 999 : Math.Max(Vector2.Distance(Seen(l.Start), from), Vector2.Distance(Seen(l.At(l.Length)), to)) * 1080; To(PointerEventKind.Up, to); int wait = 0; if (parts) { for (; wait < 11; wait++) Frame(); Shot("4-" + name + "-in"); } while (chop is { } c && c.Tick < fall || wait == 0) { Frame(); wait++; } if (parts) Shot("4-" + name + "-fall"); while (chop is not null) Frame(); Still(40); Shot("4-" + name + "-after");
        int now = soft.Pieces.Count; if (!parts) { Say2($"{name}: nothing is cut, pieces {before2} -> {now}, the view stays: {scene.Yaw == yaw2}", volume.CutLinks == links && now == before2 && scene.Yaw == yaw2); return; }
        // Weighed afterwards: every lump lies on its own side, as heavy as it was said to be.
        var after = Lumps(); float worst = 0, gap = 999; if (l is not null) foreach (var p in l.Parts) { float left = 0, right = 0, low = 999, high = -999; foreach (var u in after) { if (was[u.Grain] != was[p.Of.Grain]) continue; float side = Vector2.Dot(Middle(u) - l.Start, l.Side); if (side > 0) { left += u.At.Length * u.Each; low = Math.Min(low, u.At.Min(q => Vector2.Dot(q - l.Start, l.Side))); } else { right += u.At.Length * u.Each; high = Math.Max(high, u.At.Max(q => Vector2.Dot(q - l.Start, l.Side))); } } worst = Math.Max(worst, Math.Max(MathF.Abs(left - p.Left), MathF.Abs(right - p.Right))); if (Math.Min(p.Left, p.Right) >= 5) gap = Math.Min(gap, low - high); /* a shaving topples over and may come to lie under the other side */ }
        Say2($"{name}: {before2} -> {now} pieces ({l?.Parts.Count ?? 0} lumps met), the line is {off:F1} px off the finger, untouched before: {untouched}, weights {(l is null ? "-" : string.Join(" ", l.Parts.Select(p => $"{p.Left:F0}+{p.Right:F0}")))} g right within {worst:F1} g, gap {gap * 1000:F0} mm, {wait / 60f:F2} s", l is { Parts.Count: > 0 } && now == before2 + l.Parts.Count && off < 3 && untouched && worst < 3 && gap > .001f && wait <= fall && scene.Yaw == yaw2);
        Vector2 Middle(MeatLine.Lump u) => u.At.Aggregate(Vector2.Zero, (s, q) => s + q) / u.At.Length;
    }
    if (args.Contains("--strokes"))
    {
        // One lump after another, always the largest that is left.
        int Big() => Lumps().Where(u => u.At.Average(q => q.X) < .23f && u.Low > scene.BoardTop - .01f && u.At.All(q => MathF.Abs(q.X) < soft.BoardHalf.X)).MaxBy(u => u.At.Length)!.Grain;
        Cut("on-the-meat-only", roast, new(.03f, -.02f), new(.03f, .03f)); Cut("start-far-below", Big(), new(.01f, .45f), new(.01f, -.02f)); Cut("start-far-left-lengthwise", Big(), new(-.45f, .01f), new(.03f, .01f)); Cut("slanted", Big(), new(-.12f, -.25f), new(.12f, .25f)); Cut("stops-inside", Big(), new(0, -.40f), new(0, .005f));
        Cut("level", three, new(-.30f, .02f), new(.30f, .02f)); Cut("upright", three, new(.02f, .30f), new(.02f, -.30f)); Cut("quick-little-one", Big(), new(.01f, .02f), new(.03f, -.04f));
    }
    else Cut("across", roast, new(-.02f, -.18f), new(-.02f, .18f));
    Cut("beside-the-meat", roast, new(-.10f, -.33f), new(.20f, -.33f), false); { var back = Screen(Mean(roast)) + new Vector2(.05f, .20f); int links = volume.CutLinks; To(PointerEventKind.Down, back); Frame(); Slide(back, back - new Vector2(0, .35f), 12); bool shown1 = line is { Parts.Count: > 0 }; Slide(back - new Vector2(0, .35f), back, 12); To(PointerEventKind.Up, back); Still(40); Say2($"a line shown ({shown1}) and drawn back again cuts nothing", shown1 && volume.CutLinks == links); }
    Tap(new(150 / 1920f, 975 / 1080f)); Still(90); Say2($"laid down {!armed}, the eye is back: {scene.Distance:F2} m", !armed && MathF.Abs(scene.Distance - far1) < .01f); falling.Sort(); if (falling.Count > 0) Console.WriteLine($"blade: {falling.Count} frames, median {falling[falling.Count / 2]:F1} ms, most {falling[^1]:F1} ms"); if (args.Contains("--strokes")) return all;
    // A stick: into the meat, and into the ground beside the fire.
    var stick = scene.Spits[0]; scene.Camera(); Drag(Screen(stick.Point - new Vector3(.17f, 0, 0)), Screen(Mean(three) + new Vector3(0, -.01f, .06f)), 90, 20); Still(200); Say2($"a stick pushed at the third slice goes through: {stick.Now}, {stick.Depth * 1000:F0} of {stick.Through * 1000:F0} mm", stick.Now == MeatSpit.Hold.Laid && stick.Loaded); Shot("5-stick");
    int speared = Enumerable.Range(0, volume.Inside.Length).FirstOrDefault(i => volume.Inside[i] && stick.Carries(soft.PieceOf(i)), -1);
    if (speared >= 0) { Drag(On(speared), Screen(new(f.Middle.X - .03f, f.Top, f.Middle.Y + .10f)), 70, 30); Still(220); Say2($"carried to the fire it stands there: {stick.Now}", stick.Now == MeatSpit.Hold.Planted); { var m4 = Screen(Mean(speared)); Shot("6a-close"); Say2($"and is seen from close by: {scene.Distance:F2} m, at {m4.X:F2} {m4.Y:F2}", Close() && Vector2.Distance(m4, new(.5f, .5f)) < .25f); float r0 = stick.Roll; var held4 = On(speared); Drag(held4, held4 + new Vector2(.15f, 0), 30); Still(60); Say2($"drawn sideways it rolls under the finger: {(stick.Roll - r0) * 57.3f:F0} degrees, still there: {stick.Now}", MathF.Abs(stick.Roll - r0) > 1.5f && stick.Now == MeatSpit.Hold.Planted && Close()); } float roll = stick.Roll; Tap(On(speared)); Still(60); Say2($"a tap turns it: {(stick.Roll - roll) * 57.3f:F0} degrees", MathF.Abs(stick.Roll - roll - MathF.PI / 2) < .1f); Shot("6-planted"); Back("the stick"); }
    // Raw, a bite.
    int slice = Grams(roast) < 250 ? roast : Enumerable.Range(0, volume.Inside.Length).First(i => volume.Inside[i] && volume.Kind![i] == 4 && soft.PieceOf(i) != soft.PieceOf(roast)); var home = Mean(slice); double before = Grams(slice); Drag(On(slice), new(.5f, .97f), 60, 10); Still(100); Shot("7-bite"); Say2($"raw meat can be eaten: {meal.Bites} bite, \"{said?.Words}\"", meal.Bites == 1 && said is { Words.Length: > 0, Stars: < 0 }); for (int n = 0; n < 500 && meal.Active; n++) Frame(); Still(40); Say2($"{before:F0} -> {Grams(slice):F0} g, back {Vector3.Distance(home, Mean(slice)) * 1000:F0} mm from where it lay", Grams(slice) < before && Vector3.Distance(home, Mean(slice)) < .04f);
    int strewn = scene.Dish!.Strewn; var salt = Screen(scene.Dish.Heap); To(PointerEventKind.Down, salt); Frame(); var over1 = On(slice); for (int n = 0; n < 60; n++) { To(PointerEventKind.Move, Vector2.Lerp(salt, over1, Math.Min(1, n / 25f)) + new Vector2(.01f * MathF.Sin(n), 0)); Frame(); } To(PointerEventKind.Up, over1); Still(60); Say2($"salt from the heap falls on it: {scene.Dish.Strewn - strewn} grains, {scene.Dish.OnMeat} on meat", scene.Dish.OnMeat > 0);
    float grate = 0, bedded = 0; for (int n = 0; n < 60 * 50; n++) { if (n == 60 * 20) { (grate, bedded) = (Hottest(one, scene.Heat.Brown), Hottest(two, scene.Heat.Brown)); Tap(On(one)); } if (n == 60 * 23) { Say2($"turned over on the grate it is seen from close by: {scene.Distance:F2} m", Close()); Shot("8b-close"); Back("it"); if (speared >= 0) Tap(On(speared)); } if (n == 60 * 49) { if (speared >= 0) { Shot("8c-close"); Say2($"the stick is watched again: {scene.Distance:F2} m", Close()); Tap(new(.06f, .30f)); } } if (n % 600 == 599) { Console.WriteLine($"  {(n + 1) / 60} s: grate {Hottest(one, scene.Heat.Brown):F2}, embers {Hottest(two, scene.Heat.Brown):F2}, stick {(speared < 0 ? 0 : Hottest(speared, scene.Heat.Brown)):F2}, rock {Hottest(slice, scene.Heat.Brown):F2}"); Console.WriteLine($"     stick at {stick.Angle:F2} rad, {stick.Far * 100:F1} cm; meat {Mean(speared) - new Vector3(f.Middle.X, f.Ground, f.Middle.Y)}, warmest {Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(speared)).Max(i => scene.Heat.Temperature[i]):F0}, aside {aside.Contains(soft.PieceOf(speared))}"); Shot($"8-{(n + 1) / 60}s"); } Frame(); }
    Say2($"after 50 s: brown on the grate {grate:F2} at 20 s and {Hottest(one, scene.Heat.Brown):F2} once turned over, on the embers {bedded:F2} and {Hottest(two, scene.Heat.Brown):F2}, on the stick {Hottest(speared, scene.Heat.Brown):F2}, raw on the rock {Hottest(slice, scene.Heat.Brown):F2}; none was taken away: {f.OnNet(Mean(one))}, {f.Over(Mean(two))}", grate > .2f && Hottest(speared, scene.Heat.Brown) > .03f && bedded > grate && Hottest(slice, scene.Heat.Brown) < .1f && f.OnNet(Mean(one)) && f.Over(Mean(two)));
    if (speared >= 0) { Drag(On(speared), Screen(new(scene.Dish.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y)), 70, 40); Still(260); Say2($"from the stick to the plate: {scene.Dish.Over(Mean(speared))}, stick {stick.Now}", scene.Dish.Over(Mean(speared)) && !stick.Loaded); { var m6 = Screen(Mean(speared)); Say2($"the plate is seen from close by: {scene.Distance:F2} m, the meat at {m6.X:F2} {m6.Y:F2}", Close() && roasting?.Grain == Plate && Vector2.Distance(m6, new(.5f, .5f)) < .25f); Shot("8n-plate"); }
        // The roast is sliced where it lies, on the plate; the rock is a button away.
        int salt5 = scene.Dish.OnMeat; var heap5 = Screen(scene.Dish.Heap); To(PointerEventKind.Down, heap5); Frame(); var over5 = On(speared); for (int n = 0; n < 60; n++) { To(PointerEventKind.Move, Vector2.Lerp(heap5, over5, Math.Min(1, n / 25f)) + new Vector2(.01f * MathF.Sin(n), 0)); Frame(); } To(PointerEventKind.Up, over5); Still(40); Say2($"salted there: {scene.Dish.OnMeat - salt5} grains more on meat, the view stays: {Close()}", scene.Dish.OnMeat > salt5 && Close());
        Tap(new(255 / 1920f, 975 / 1080f)); Still(100); var m5 = Screen(Mean(speared)); Say2($"the knife goes to the roast on the plate: {armed}, {plating}, at {m5.X:F2} {m5.Y:F2}", armed && plating && Vector2.Distance(m5, new(.5f, .5f)) < .25f); Shot("8p-plate"); int parts5 = soft.Pieces.Count;
        for (int n = 0; n < 2; n++) { var big5 = Lumps().Where(u => scene.Dish.Over(new(Inner2(u).X, scene.Dish.Floor, Inner2(u).Y))).MaxBy(u => u.At.Length)!; var c5 = Seen(Inner2(big5)); To(PointerEventKind.Down, c5 - new Vector2(.01f, .25f)); Frame(); Slide(c5 - new Vector2(.01f, .25f), c5 + new Vector2(.01f, .25f), 16); To(PointerEventKind.Up, c5 + new Vector2(.01f, .25f)); Frame(); while (chop is not null) Frame(); Still(40); }
        Still(240); { double wet5 = scene.Juice.Dish!.WetArea * 1e4, grams5 = scene.Juice.Dish.Grams; Say2($"its juice stands on the plate: {grams5:F1} g over {wet5:F0} square cm", grams5 > 1.5 && wet5 > 12); }
        Shot("8q-sliced"); var on5 = Lumps().Count(u => scene.Dish.Over(new(Inner2(u).X, scene.Dish.Floor, Inner2(u).Y))); Say2($"sliced there: {parts5} -> {soft.Pieces.Count} pieces, {on5} on the plate", soft.Pieces.Count == parts5 + 2 && on5 >= 3);
        Tap(new(380 / 1920f, 975 / 1080f)); Still(100); Say2($"the button leads to the rock: {!plating}", armed && !plating && Above()); Tap(new(150 / 1920f, 975 / 1080f)); Still(100); Say2($"laid down, the eye is back at the plate: {scene.Distance:F2} m", !armed && Close()); Shot("8r-served");
        // One slice is put in order: carried over the plate it stays there, carried off it the eye goes with it.
        int g5 = Lumps().First(u => scene.Dish.Over(new(Inner2(u).X, scene.Dish.Floor, Inner2(u).Y))).Grain; var p5 = Mean(g5); Drag(On(g5), On(g5) + new Vector2(.02f, -.10f), 30); Still(100); Say2($"a slice moved on the plate: {Vector3.Distance(p5, Mean(g5)) * 1000:F0} mm, the view stays: {Close()}", Vector3.Distance(p5, Mean(g5)) > .015f && scene.Dish.Over(Mean(g5)) && Close()); Back("the plate"); }
    int bites = meal.Bites; Drag(On(two), new(.5f, .97f), 60, 10); Still(100); Shot("9-char"); { var kept = gauge!.Kept; foreach (var g in kept.GroupBy(k => (int)k.Grams)) Console.WriteLine($"     {g.Key} g (said/took): " + string.Join(" ", g.Where((_, n) => n % 12 == 0).Select(k => $"{k.Said:F0}/{k.Took:F0}"))); var ms = gauge.Took.Order().ToArray(); Console.WriteLine($"     reading the meat four times a second: median {ms[ms.Length / 2]:F2} ms, most {ms[^1]:F2} ms"); var off = kept.Where(k => k.Took >= 3).Select(k => MathF.Abs(k.Said - k.Took) / k.Took).Order().ToArray(); Say2($"the time said and the time it took (said/took): {off.Length} readings, half of them within {(off.Length > 0 ? off[off.Length / 2] : 9) * 100:F0} percent", off.Length > 20 && off[off.Length / 2] < .35f); } Say2($"out of the embers and eaten: {meal.Bites - bites} bite, \"{said?.Words}\", {meal.Last}", meal.Bites == bites + 1); for (int n = 0; n < 500 && meal.Active; n++) Frame();
    Tap(new(1822 / 1920f, 74 / 1080f)); Shot("10-help"); Say2("the question mark explains", helping); Tap(new(.5f, .5f)); Say2("and goes away", !helping); Tap(Screen(new(f.Middle.X + .05f, f.Ground, f.Middle.Y + .25f))); Still(90); Shot("11-near"); Say2($"a tap beside the fire brings the eye nearer: {scene.Distance:F2} m", scene.Distance < .6f);
    float edge = scene.Target.X; Drag(On(one), new(.03f, .45f), 40, 60); Still(120); Say2($"carried to the left edge the view goes along, {(edge - scene.Target.X) * 100:F0} cm, and the meat lies on the rock: {Floor(Mean(one)) == scene.BoardTop}", edge - scene.Target.X > .2f && Floor(Mean(one)) == scene.BoardTop); Shot("12-edge"); shaping.Sort(); Console.WriteLine($"outline: {shaping.Count} times, median {shaping[shaping.Count / 2]:F2} ms, p95 {shaping[shaping.Count * 95 / 100]:F2} ms"); File.WriteAllText(Path.Combine(output!, "report.txt"), report.ToString()); return all;
}

// One sixtieth of a second for the meat, the turning and, ten times a second, the heat.
// The meat moves while the picture is still being put together; what else the picture shows waits until it is.
void Live(ManualResetEventSlim? gathered = null)
{
    if (turning is { } t) { if (!soft.Holding || t.Tick > HeatChecks.Turning) { soft.Release(); turning = null; } else { var (to, turn) = HeatChecks.TurnAt(t.Tick, t.From, t.Axis); soft.MoveHand(to); soft.TurnHand(turn); turning = t with { Tick = t.Tick + 1 }; } }
    bool waits = served is not null; /* while a dish is looked at and tasted, nothing cooks on: it is judged as it was */ if (scene.Larder is { } larder) larder.Waits = waits;
    meal.Step(); foreach (var one in scene.Spits) one.Step(); soft.Step(); gathered?.Wait(); scene.Skin?.Step(); scene.Flow(MeatSoft.StepTime); if (!waits) cooking += MeatSoft.StepTime; if (free && !waits) gauge?.Step(Cooks, speed); if (cooking > .0999f) { scene.Cook(cooking * speed * (night?.Pace ?? 1)); cooking = 0; }
}

// Three thick slices fry side by side while the picture is presented as in play.
void SmokeCost()
{
    // The same smoke every time, from far and from near: what it costs the GPU, and two pictures to compare.
    scene.Refresh(all: true); for (int n = 0; n < 420; n++) Live();
    foreach (var (name, distance, middle) in new[] { ("far", .62f, new Vector3(.24f, -.03f, 0)), ("near", .26f, new Vector3(.40f, -.01f, 0)) })
    {
        Look(.30f, name == "far" ? .55f : .35f, distance, middle); var line = new StringBuilder(name);
        foreach (bool smoke in new[] { true, false })
        {
            scene.ShowsSmoke = smoke; scene.Move(); var all = new List<double>(); for (int n = 0; n < 24; n++) { var t = presenter.PresentWithTimings(scene.Frame(tick++, null)); if (n >= 4) all.Add(t.Passes.Sum(q => q.GpuMilliseconds ?? 0)); } all.Sort(); line.Append($" | {(smoke ? "with" : "without")} smoke {all[all.Count / 2]:F2} ms (best {all[0]:F2})");
            tick = 600; presenter.Present(scene.Frame(tick++, null), true); Png(Path.Combine(output!, name + (smoke ? "" : "-clear") + ".png"), Taken(), 1920, 1080);
        }
        Console.WriteLine($"{line}; {scene.Smoke.Count} clouds, painted {scene.Smoke.Painted(scene.Eye, scene.Target, .55f):F2} screens");
    }
    // A few moments in a row, to see that nothing jumps.
    scene.ShowsSmoke = true; Look(.30f, .55f, .62f, new(.24f, -.03f, 0));
    for (int k = 0; k < 6; k++) { for (int n = 0; n < 5; n++) Live(); scene.Move(); presenter.Present(scene.Frame(tick++, null), true); Png(Path.Combine(output!, $"then-{k}.png"), Taken(), 1920, 1080); }
}

void FryBench()
{
    var anchors = new List<int>(); for (int k = 0; k < 4; k++) { Stroke(.088f - k * .018f); Rest(20); if (k > 0) anchors.Add(volume.Index((int)((.088 - (k - .5) * .018 - volume.Origin.X) / volume.H), volume.Ny / 2, volume.Nz / 2)); }
    for (int k = 0; k < anchors.Count; k++)
    {
        int a = anchors[k]; if (!soft.GrabMiddle(a)) throw new InvalidOperationException("no slice"); var from = soft.Hand; var up = Vector3.Normalize(soft.At(a + 2) - soft.At(a - 2)); var axis = Vector3.Cross(up, Vector3.UnitY); var lay = axis.Length() < .05f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(Math.Clamp(up.Y, -1, 1)));
        for (int n = 0; n < 110; n++) { float b = Smooth((n - 25) / 50f); var at = Vector3.Lerp(from + new Vector3(0, .12f * Smooth(n / 35f), 0), new Vector3(.36f + .065f * k, scene.BoardTop + .105f, (k - 1) * .09f), b); at.Y -= .095f * Smooth((n - 75) / 30f); soft.MoveHand(at); soft.TurnHand(Quaternion.Slerp(Quaternion.Identity, lay, b)); soft.Step(); } soft.Release(); Rest(20);
    }
    if (mode == "smoke") { SmokeCost(); return; }
    scene.InTurns = !args.Contains("--hash"); sound = new(true, muted: true); scene.Refresh(all: true); Look(.30f, .55f, .62f, new(.24f, -.03f, 0)); var rows = new List<(double Move, double Shape, double Present, double Wait, double Interval, bool Beside)>(); var build = new List<double>(); var hashes = new List<string>(); scene.ShowsJuice = !args.Contains("--dry"); long previous = Stopwatch.GetTimestamp(); Task<double>? step = null;
    for (int frame = 0; frame < 900 && window.IsOpen; frame++)
    {
        window.PumpEvents(); double moved = step?.Result ?? 0; long t0 = Stopwatch.GetTimestamp(); scene.Ready(); sound.Step(scene.Heat.Vents, 1 / 60f, scene.Juice.Boiling); var gathered = new ManualResetEventSlim(); step = Task.Run(() => { long s = Stopwatch.GetTimestamp(); Live(gathered); return Stopwatch.GetElapsedTime(s).TotalMilliseconds; }); scene.Follow(); double shape = Stopwatch.GetElapsedTime(t0).TotalMilliseconds; long t1 = Stopwatch.GetTimestamp(); var input = scene.Frame(tick++, null); if (frame >= 60) build.Add(Stopwatch.GetElapsedTime(t1).TotalMilliseconds); gathered.Set(); var shown = Show(input, hashes);
        long now = Stopwatch.GetTimestamp(); if (frame >= 60 && args.Contains("--slow") && Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds > 20) Console.WriteLine($"  slow {frame}: moved {moved:F1}, shape {shape:F1}, gather {build[^1]:F1}, present {shown.Work:F1}, wait {shown.Wait:F1}, all {Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds:F1}"); if (frame >= 60) rows.Add((moved, shape, shown.Work, shown.Wait, (now - previous) * 1000.0 / Stopwatch.Frequency, shown.Beside)); previous = now; if (args.Contains("--progress") && frame % 60 == 0) Console.WriteLine($"frame {frame}, {(rows.Count > 0 ? rows[^1].Interval : 0):F0} ms, collections {GC.CollectionCount(0)} {GC.CollectionCount(1)} {GC.CollectionCount(2)}, allocated {GC.GetTotalAllocatedBytes() >> 20} MB, live {GC.GetTotalMemory(false) >> 20} MB, film meshes {scene.FilmMeshes}, beads {scene.Juice.Count}");
    }
    step?.Wait(); presenter.EndPresent(); if (hashes.Count > 0) File.WriteAllLines(Path.Combine(output!, "hashes.txt"), hashes); var gpu = new StringBuilder(); foreach (var (smoke, wet) in new[] { (true, true), (false, true), (true, false), (false, false) })
    {
        scene.ShowsSmoke = smoke; scene.ShowsJuice = wet; var sum = new Dictionary<string, List<double>>(); for (int n = 0; n < 16; n++) { var t = presenter.PresentWithTimings(scene.Frame(tick++, null)); if (n >= 4) foreach (var q in t.Passes) { if (!sum.TryGetValue(q.PassId, out var l)) sum[q.PassId] = l = []; l.Add(q.GpuMilliseconds ?? 0); } }
        gpu.AppendLine($"GPU ms {(smoke ? "with" : "without")} smoke, {(wet ? "with" : "without")} juice: " + string.Join(", ", sum.Select(q => (q.Key, q.Value.Order().ElementAt(q.Value.Count / 2))).Where(q => q.Item2 > .05).Select(q => $"{q.Key} {q.Item2:F2}")));
    }
    scene.ShowsSmoke = scene.ShowsJuice = true; build.Sort(); string Q(Func<(double Move, double Shape, double Present, double Wait, double Interval, bool Beside), double> f) { var v = rows.Select(f).Order().ToArray(); return $"{v[v.Length / 2]:F2} / {v[(int)(v.Length * .95)]:F2} / {v[^1]:F2}"; }
    string text = $"three slices frying, {scene.Heat.ActiveGrains} warm grains, {rows.Count} frames, cooked for {scene.Heat.Seconds:F0} s, middles {string.Join(" ", anchors.Select(a => scene.Heat.Temperature[a].ToString("F0")))} degrees\nmedian / p95 / worst ms: motion and heat {Q(r => r.Move)} | shape and colour {Q(r => r.Shape)} | gathering the picture {build[build.Count / 2]:F2} / {build[(int)(build.Count * .95)]:F2} / {build[^1]:F2} | present, own work {Q(r => r.Present)} | waiting for the GPU or screen {Q(r => r.Wait)} | handed over beside the last: {rows.Count(r => r.Beside)} | frame interval {Q(r => r.Interval)} | over 20 ms: {rows.Count(r => r.Interval > 20)} of {rows.Count}\n{JuiceNow()}\n{scene.Smoke.Count} clouds; sound (muted): {sound.Status}\n{gpu}"; Console.Write(text); File.WriteAllText(Path.Combine(output!, "fry.txt"), text);
}

// In the older stages one finger is enough: a row of tools says what a press does. The keys and the right button still work.
bool Tooled(Hand hand, ref PointerSample[] pointers)
{
    if (night is not null || free) return false; bool lit = scene.Kindle is not { Active: true }; var rest = new List<PointerSample>();
    foreach (var e in pointers)
    {
        Vector2 at = new(e.Position.X / Math.Max(1, e.SurfaceWidth), e.Position.Y / Math.Max(1, e.SurfaceHeight)); pointed = at; bool up = e.Kind is PointerEventKind.Up or PointerEventKind.Cancel or PointerEventKind.CancelAll;
        if (hand.Spent) { hand.Last = at; if (up) hand.Spent = false; continue; }
        if (e.Kind == PointerEventKind.Down && e.Button == PointerButton.Primary)
        {
            bool pressed = false; foreach (var b in Buttons()) if (MeatWords.Inside(b.At, at)) { hand.Spent = pressed = true; b.Press(hand); break; } if (pressed) continue;
            if (lit && meal.Active) { hand.Spent = true; Eat(hand); continue; } if (lit && tool >= 2) { hand.Spent = true; hand.Last = at; hand.Lifted = null; if (tool == 3) Eat(hand); else if (!meal.Active) StartTurning(hand); continue; }
            if (lit && tool == 1) { hand.Unmet = true; hand.Prior = null; rest.Add(e with { Button = PointerButton.Secondary }); continue; }
        }
        else if (e.Kind == PointerEventKind.Down) hand.Unmet = false;
        rest.Add(e);
    }
    pointers = [.. rest]; return false;
}
// The check of the choice: takes every stage once, tries its tools, and goes back by the button a player would press.
PointerSample[] Walk(MeatTour t)
{
    var list = new List<PointerSample>(); void To(PointerEventKind kind, float x, float y) => list.Add(new(walk, new(InputSource.Mouse, "tour"), kind, new(x, y), PointerButton.Primary, 1920, 1080)); void Tap(float x, float y) { To(PointerEventKind.Move, x, y); To(PointerEventKind.Down, x, y); To(PointerEventKind.Up, x, y); }
    if (leaving) return []; walk++;
    if (choosing)
    {
        if (walk == 30) photo = $"menu-{t.At}"; if (walk != 40) return []; if (t.At == t.End) { t.Say("every stage was entered and left", true); leaving = true; return []; } var r = MeatStage.Place(t.At); Tap(r.X + r.Width / 2, r.Y + r.Height / 2); walk = 100; return [.. list];
    }
    var stage = MeatStage.All[t.At]; int n = walk - 100; if (stage.Start != "camp" && walk < 100) { walk = 100; n = 0; }
    if (n == 40) { string now = string.Join(' ', new[] { mode, leg && mode == "play" ? "--leg" : "", furred && mode == "play" ? "--hide" : "", skinned && !furred ? "--skin" : "", kindle && mode == "play" ? "--kindle" : fire && mode == "play" ? "--fire" : "" }.Where(w => w.Length > 0)); t.Say($"{stage.Name}: runs as {now}", now == stage.Start); photo = $"stage-{t.At}"; if (mode == "night") Tap(960, 540); }
    if (mode == "play" && !kindle)
    {
        Vector3 mean = default; int many = 0; if (n is 44 or >= 60 and <= 90 or 200) { for (int i = 0; i < volume.Inside.Length; i += 97) if (volume.Inside[i]) { mean += soft.At(i); many++; } mean /= many; } var on = Screen(mean) * new Vector2(1920, 1080);
        if (n == 50) { Tap(880, 1030); fallen = soft.Pieces.Count; sheeted = scene.Skin?.Points ?? 0; } if (n == 60) { To(PointerEventKind.Move, on.X + 20, on.Y - 330); To(PointerEventKind.Down, on.X + 20, on.Y - 330); } if (n is > 60 and <= 90) To(PointerEventKind.Move, on.X + 20, on.Y - 330 + (n - 60) * 22); if (n == 91) To(PointerEventKind.Up, on.X + 20, on.Y + 330);
        if (n == 150) { if (skinned) t.Say($"{stage.Name}: the sheet is scored with one finger, {sheeted} to {scene.Skin!.Points} points, the meat below stays whole {soft.Pieces.Count == fallen}", scene.Skin.Points > sheeted && soft.Pieces.Count == fallen); else t.Say($"{stage.Name}: cut with one finger, {fallen} to {soft.Pieces.Count} lumps", soft.Pieces.Count > fallen); photo = $"stage-{t.At}-cut"; } if (n == 195) Tap(1060, 1030); if (n == 200 && !skinned) Tap(on.X + 90, on.Y); if (n == 204 && !skinned) t.Say($"{stage.Name}: turned over by a press {turning is not null}", turning is not null);
    }
    if (free) { if (n == 60) Tap(1822, 86); if (n == 70) photo = "stage-0-help"; if (n == 75) { Tap(876, 830); t.At++; walk = 0; } }
    else { if (n == 330) Tap(168, 1030); if (n == 340) { t.Say($"{stage.Name}: asks before it is left {asking}", asking); photo = $"stage-{t.At}-ask"; } if (n == 350) { Tap(196, 1030); t.At++; } }
    return [.. list];
}

void Play()
{
    scene.InTurns = true; sound = new(true, args.Contains("--mute")); var hand = new Hand(); float wheel = 0; window.PresentationWheel += d => wheel += d; double owed = 0; scene.Distance = .85f; scene.Target = new(.17f, -.03f, 0); scene.Yaw = .30f; long last = Stopwatch.GetTimestamp(); Task? moving = null; if (free) NewCamp(); else if (evening) NewNight(); else if (scene.Kindle is not null) (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = scene.Kindle.View;
    while (window.IsOpen)
    {
        var input = window.PumpEvents(); var pointers = window.TakePointerEvents(); moving?.Wait(); if (Tour is { } tour) pointers = [.. pointers, .. Walk(tour)]; bool exit = input["exit"].Pressed;
        if (leaving) { pointers = []; if (parting < 0) parting = Next is null ? 0 : 3; if (parting-- == 0) break; } // a few pictures more, that say what is being waited for
        else if (exit && reading) reading = false; else if (exit && Chosen && !choosing) { if (free) { hand.Clear(); choosing = true; } else ToStages(); } else if (exit) break; if (!window.IsOpen) break;
        if (input["reset"].Pressed) { if (free) NewCamp(); else if (night is not null) NewNight(); else NewMeat(); hand = new() { Reach = hand.Reach }; turning = null; cooking = 0; }
        if (night is not null) { if (input["camp"].Pressed) Leave(hand); if (input["finish"].Pressed) { if (EndNight()) { said = null; sound.Praise(); } } }
        if (input["mute"].Pressed) sound.Mute(!sound.Muted);
        if (free)
        {
            foreach (var e in pointers) FreeTouch(hand, e.Kind, e.Button, new(e.Position.X / Math.Max(1, e.SurfaceWidth), e.Position.Y / Math.Max(1, e.SurfaceHeight))); pointers = []; if (wheel != 0) glide = null; FreeStep(hand);
        }
        else if (night is not null)
        {
            foreach (var e in pointers) Steer(hand, e.Kind, e.Button, new(e.Position.X / Math.Max(1, e.SurfaceWidth), e.Position.Y / Math.Max(1, e.SurfaceHeight))); pointers = []; if (wheel != 0) { if (night.Playing && !night.Lighting) glide = null; else wheel = 0; } Evening(hand);
        }
        else if (Tooled(hand, ref pointers)) { }
        else if (scene.Kindle is { Active: true } making)
        {
            // Until the fire burns, the pointer works the bow and the breath.
            foreach (var e in pointers) Kindling(hand, making, e.Kind, e.Button, new(e.Position.X / Math.Max(1, e.SurfaceWidth), e.Position.Y / Math.Max(1, e.SurfaceHeight)));
            pointers = []; wheel = 0; scene.Watch(1 / 60f); Guide(making);
        }
        if (hand.Holding || hand.Cutting) turning = null;
        if (input["shallower"].Pressed) hand.Reach = Math.Max(skinned ? -1 : 1, hand.Reach - 1); if (input["deeper"].Pressed) hand.Reach = Math.Min(Hand.Reaches.Length - 1, hand.Reach + 1);
        bool lighting = night is not null ? !night.Playing || night.Lighting : scene.Kindle is { Active: true }; if (input["eat"].Pressed && !lighting) Eat(hand); if (input["turn"].Pressed && !lighting && !meal.Active) { hand.Lifted = null; StartTurning(hand); }
        if (wheel != 0) { scene.Distance = Math.Clamp(scene.Distance * MathF.Exp(-wheel * .0008f), .15f, 1.2f); wheel = 0; }
        if (meal.Active) foreach (var e in pointers) hand.Last = new(e.Position.X / Math.Max(1, e.SurfaceWidth), e.Position.Y / Math.Max(1, e.SurfaceHeight)); else foreach (var e in pointers) Pointer(hand, e.Kind, e.Button, new(e.Position.X / Math.Max(1, e.SurfaceWidth), e.Position.Y / Math.Max(1, e.SurfaceHeight)));
        Finish(hand); Serve(); soft.Braced = hand.Peeling; if (soft.Part() > 0) scene.Refresh(); scene.Ready(); var blade = Shown(); var gauge = lighting || free || night is not null ? null : Gauge(hand); var gathered = new ManualResetEventSlim();
        // The sound keeps up with the picture and plays on its own thread. The meat keeps real time; after a long pause it does not try to catch up.
        long now = Stopwatch.GetTimestamp(); owed = Math.Min(owed + Stopwatch.GetElapsedTime(last, now).TotalSeconds, 2.5 * MeatSoft.StepTime); last = now; int steps = 0; sound.Step(scene.Heat.Vents, 1 / 60f, scene.Juice.Boiling); if (scene.Fire is not null) sound.Burn(scene.Fire, 1 / 60f); if (scene.Kindle is not null) sound.Kindle(scene.Kindle, 1 / 60f); while (owed >= MeatSoft.StepTime * .98) { owed -= MeatSoft.StepTime; steps++; } if (choosing && begun) steps = 0; /* a dish under way waits */
        // Ten times a second the heat takes one step of cooking time. While a lump is turned over, the meat follows a fixed movement.
        moving = Task.Run(() =>
        {
            for (int n = 0; n < steps; n++) Live(gathered); gathered.Wait(); scene.Prepare();
        }); scene.Follow(); var frame = scene.Frame(tick++, blade) with { Overlay = Overlay() }; if (gauge is not null) frame = frame with { Ui = gauge }; gathered.Set(); presenter.BeginPresent(frame);
        if (photo is { } name) { moving.Wait(); presenter.EndPresent(); presenter.Present(frame, true); Png(Path.Combine(Tour!.Folder, name + ".png"), Taken(), 1920, 1080); photo = null; }
    }
    moving?.Wait();
}

// While the fire is being made, a drag moves the bow and a held button blows.
void Kindling(Hand hand, MeatKindle making, PointerEventKind kind, PointerButton button, Vector2 at)
{
    const float wide = .16f; if (kind == PointerEventKind.Down && button == PointerButton.Primary) { hand.Rubbing = at.X - making.Bow / MeatKindle.Reach * wide; making.Blowing = true; } else if (kind is PointerEventKind.Up or PointerEventKind.Cancel or PointerEventKind.CancelAll) { hand.Rubbing = null; making.Blowing = false; }
    making.Hand = hand.Rubbing is { } from ? Math.Clamp((at.X - from) / wide, -1, 1) : null; hand.Last = at;
}
// The words stay while they hold true.
void Guide(MeatKindle making)
{
    var (title, text) = making.Hint; if (title + text != hinted) { hinted = title + text; if (hinted.Length > 0) Say(title, text); } else if (hinted.Length > 0 && title.Length == 0 && tick - saidAt > 60) saidAt = tick - 60;
}

void Pointer(Hand hand, PointerEventKind kind, PointerButton button, Vector2 at)
{
    if (kind == PointerEventKind.Down && button == PointerButton.Primary)
    {
        hand.Lifted = null;
        var (eye, way) = scene.Ray(at); var meat = scene.Pick(at);
        if (scene.Skin?.Grab(eye, way, meat is { } m ? Vector3.Distance(eye, m.Point) + .003f : float.MaxValue) is { } far) { hand.Peeling = true; hand.Depth = far * Vector3.Dot(way, Vector3.Normalize(scene.Target - scene.Eye)); }
        else if (meat is { } hit && soft.Grab(hit.Point, hit.Grain)) { hand.Holding = true; hand.Depth = Vector3.Dot(hit.Point - scene.Eye, Vector3.Normalize(scene.Target - scene.Eye)); } else hand.Looking = true;
    }
    else if (kind == PointerEventKind.Down && button == PointerButton.Secondary) { soft.LiftBlade(); hand.Cutting = true; hand.Edge = null; hand.Skin = 0; hand.Next = at;
        // Setting the knife down close to where it was lifted goes on with the same cut.
        if (hand.Lifted is { } was && was.Eye == scene.Eye && was.Target == scene.Target && was.Reach == hand.Reach && ((at - was.At) * new Vector2(16f / 9, 1)).Length() < .05f && soft.ResumeBlade()) (hand.Edge, hand.Skin) = (was.Edge, was.Skin);
        hand.Lifted = null;
    }
    else if (kind == PointerEventKind.Move)
    {
        if (hand.Cutting) hand.Next = at;
        else if (hand.Holding || hand.Peeling) { var (o, d) = scene.Ray(at); float along = hand.Depth / Vector3.Dot(d, Vector3.Normalize(scene.Target - o)); if (hand.Peeling && furred && scene.Pick(at) is { } below) along = Math.Min(along, Vector3.Distance(o, below.Point) - (night is null ? .035f : .055f)); var to = o + d * along; /* a fist of hide stays above the meat */ to.Y = Math.Clamp(to.Y, night?.Serving == true ? scene.Dish!.Floor + .008f : scene.BoardTop + (hand.Peeling && furred ? .035f : 0), scene.BoardTop + .5f); if (hand.Peeling) scene.Skin!.MoveHand(to); else soft.MoveHand(to); }
        else if (hand.Looking) { scene.Yaw -= (at.X - hand.Last.X) * 5; scene.Pitch = Math.Clamp(scene.Pitch + (at.Y - hand.Last.Y) * 3, -.02f, 1.45f); }
    }
    // One hand can keep the sheet tight while the other works with the blade.
    else if (kind == PointerEventKind.Up && button == PointerButton.Secondary && hand.Peeling) { Finish(hand); soft.LiftBlade(); scene.Skin?.LiftBlade(); hand.Cutting = false; hand.Next = null; hand.Edge = null; hand.Slid = null; flat = null; }
    else if (kind is PointerEventKind.Up or PointerEventKind.Cancel or PointerEventKind.CancelAll) { Finish(hand); if (hand.Cutting && hand.Edge is { } edge) hand.Lifted = (at, edge, hand.Skin, hand.Reach, scene.Eye, scene.Target); soft.Release(); scene.Skin?.Release(); soft.LiftBlade(); hand.Peeling = hand.Holding = hand.Looking = hand.Cutting = false; hand.Next = null; hand.Edge = null; hand.Slid = null; flat = null; }
    hand.Last = at;
}

// Many pointer moves can arrive in one frame; the blade makes one move for all of them.
void Finish(Hand hand)
{
    // Set down on the meat itself, the blade waits to see where it goes. Where the way leads in from an edge close behind it, it begins at that edge, so that no bridge stays.
    if (hand.Onset is { } onset)
    {
        if (!hand.Cutting) { hand.Onset = null; return; } if (hand.Next is not { } heading) return; var way = heading - onset; if (way.Length() < .010f) return; hand.Onset = null; way /= way.Length(); int free = 0; for (int n = 1; n <= 7 && free == 0; n++) if (Under(onset - way * (.012f * n)).Kind == What.Nothing) free = n;
        for (int n = free; n >= 0; n--) { hand.Next = onset - way * (.012f * n); Finish(hand); } hand.Next = heading;
    }
    // The blade chooses its depth where it first meets something: hide is only scored, bare meat is cut through once the hide is off. The stroke then starts a little before that place.
    if (hand.Unmet && hand.Next is { } now && hand.Cutting)
    {
        var met = Under(now); if (met.Kind == What.Nothing) { hand.Prior = now; hand.Next = null; return; }
        hand.Unmet = false; hand.Reach = met.Kind == What.Meat && night?.Now != MeatNight.Aim.Hide ? Hand.Reaches.Length - 1 : 0; if (hand.Edge is null && hand.Prior is { } before) { hand.Skin = Vector3.Distance(scene.Eye, met.At); hand.Next = before; Finish(hand); hand.Next = now; }
    }
    if (hand.Next is not { } at || !hand.Cutting) return; hand.Next = null; if (hand.Reach < 0) { SlideBlade(hand, at); return; } var (o, d) = scene.Ray(at); float wide = free ? .5f : .3f; Vector3 a = o + d * Math.Max(.03f, scene.Distance - wide), b = o + d * (scene.Distance + wide);
    if (float.IsFinite(Hand.Reaches[hand.Reach]))
    {
        // A set depth counts from the skin under the pointer, along the line of sight. Beside the meat the blade keeps its last distance; before it first meets the meat there is no blade.
        // Scoring with one button goes by the hide itself, not by the meat below it, and a little through it, for it bends between two moves.
        bool score = (night is not null || tool == 1) && hand.Reach == 0; float? seen = score ? scene.Skin?.Under(o, d)?.Far : scene.Pick(at) is { } skin ? Vector3.Distance(o, skin.Point) : null;
        if (seen is { } far) { if (hand.Edge is not null && MathF.Abs(far - hand.Skin) > .03f) { soft.LiftBlade(); hand.Edge = null; } hand.Skin = far; } else if (hand.Skin == 0) return;
        a = o + d * Math.Max(.02f, hand.Skin - .03f); b = o + d * (hand.Skin + (score ? .008f : Hand.Reaches[hand.Reach]));
    }
    if (hand.Edge is { } from) { var travel = (a + b - from.A - from.B) / 2; if (travel.LengthSquared() < 1e-10f) return; long t0 = Stopwatch.GetTimestamp(); scene.Skin?.Cut(from.A, from.B, a, b); long t1 = Stopwatch.GetTimestamp(); if (hand.Reach > 0) { soft.Slice(a, b); long t2 = Stopwatch.GetTimestamp(); soft.Knife = new(a, a + (b - a) * Math.Min(1, soft.ToBone(a, b)), Vector3.Normalize(travel)); scene.Refresh(); hand.Blade = [Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds, Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds, Stopwatch.GetElapsedTime(t2).TotalMilliseconds]; } else soft.Knife = new(a, b, Vector3.Normalize(travel)); } else if (hand.Reach > 0) soft.Slice(a, b);
    hand.Edge = (a, b);
}

// The blade lies flat on the meat under the sheet and follows the pointer over the surface.
void SlideBlade(Hand hand, Vector2 at)
{
    if (scene.Skin is not { } sheet || scene.Pick(at) is not { } hit) { flat = null; hand.Slid = null; return; } var up = soft.SkinNear(hit.Point) is { Any: true } near ? near.Up : Vector3.UnitY;
    if (hand.Slid is not { } from || Vector3.Distance(from, hit.Point) > .06f) { hand.Slid = hit.Point; return; } var travel = hit.Point - from; travel -= up * Vector3.Dot(travel, up); float far = travel.Length(); if (far < .0004f) return; travel /= far; var side = Vector3.Cross(up, travel);
    int steps = (int)MathF.Ceiling(far / .004f); for (int n = 1; n <= steps; n++) sheet.Slide(Vector3.Lerp(from, hit.Point, n / (float)steps), travel, side, .022f);
    // The handle points towards the viewer.
    var lies = Vector3.Dot(side, scene.Eye - hit.Point) > 0 ? side : -side; flat = (hit.Point + lies * .13f + up * .012f, hit.Point - lies * .025f + up * .0015f, travel); hand.Slid = hit.Point;
}

// Lower left: a block of meat seen from the side, and how far the blade goes into it.
static UiQuad[] Gauge(Hand hand)
{
    const float x = .035f, y = .74f, w = .05f, h = .09f; float reach = hand.Reach < 0 ? 0 : Hand.Reaches[hand.Reach], down = float.IsFinite(reach) ? h * (.12f + reach / .055f) : h * 1.08f; var list = new List<UiQuad> { new(x, y, w, h, new(.16f, .015f, .012f, 1)), new(x, y, w, h * .05f, new(.42f, .24f, .22f, 1)) };
    for (int n = 0; n < Hand.Reaches.Length - 1; n++) list.Add(new(x + w, y + h * (.12f + Hand.Reaches[n] / .055f), n == hand.Reach ? .012f : .006f, .003f, n == hand.Reach ? new(1, .8f, .4f, 1) : new(.35f, .33f, .3f, 1)));
    if (hand.Reach < 0) list.Add(new(x + w * .1f, y - h * .02f, w * 1.1f, h * .06f, new(.8f, .82f, .85f, 1))); else list.Add(new(x + w * .47f, y - h * .28f, w * .06f, h * .28f + down, new(.8f, .82f, .85f, 1))); return [.. list];
}

// Sends the ways of cutting through the pointer code of play: slanted, curved, from the side, stopped half way, and to a set depth.
bool Knife()
{
    var hand = new Hand(); bool all = true; var report = new StringBuilder(); var skin = new List<Vector3>(); long links = 0;
    void Say(string what, bool ok) { all &= ok; string line = $"{(ok ? "ok  " : "FAIL")} {what}"; report.AppendLine(line); Console.WriteLine(line); }
    void Fresh(float yaw, float pitch, float distance, int reach = 5) { NewMeat(); hand = new() { Reach = reach }; Look(yaw, pitch, distance, default); Rest(40); scene.Move(); links = volume.CutLinks; skin = [.. surface.Patches.Values.SelectMany(p => p.Vertices).Select(c => c.Position)]; }
    var costs = new Dictionary<bool, List<double>> { [true] = [], [false] = [] };
    void Frame() { bool cuts = hand.Cutting && hand.Edge is not null && hand.Next is not null; long from = Stopwatch.GetTimestamp(); Finish(hand); if (cuts) costs[hand.Reach == Hand.Reaches.Length - 1].Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds); scene.Move(); window.PumpEvents(); presenter.Present(scene.Frame(tick++, Shown()) with { Ui = Gauge(hand) }); Live(); }
    void Trace(Func<float, Vector2> way, int frames, string? picture = null)
    {
        Pointer(hand, PointerEventKind.Down, PointerButton.Secondary, way(0)); Frame();
        for (int n = 1; n <= frames; n++) { for (int k = 3; k >= 0; k--) Pointer(hand, PointerEventKind.Move, PointerButton.Secondary, way((n - k / 4f) / frames)); Frame(); if (picture is not null && n == frames * 6 / 10) Shot(picture); }
        Pointer(hand, PointerEventKind.Up, PointerButton.Secondary, way(1)); for (int n = 0; n < 40; n++) Frame();
    }
    void Shot(string name) { scene.Move(); presenter.Present(scene.Frame(tick++, Shown()) with { Ui = Gauge(hand) }, true); Png(Path.Combine(output!, name + ".png"), Taken(), 1920, 1080); }
    Func<float, Vector2> Line(float ax, float ay, float bx, float by) => t => Vector2.Lerp(new(ax, ay), new(bx, by), t);
    long Cut() => volume.CutLinks - links; int Closed() { int open = 0; foreach (int p in volume.Pieces.Keys) open += MeatChecks.Measure(surface, p, _ => 0).Open; return open; }
    // The farthest any cut point lies from the skin of the uncut lump.
    float Deepest() { float most = 0; foreach (var c in surface.Patches.Values.SelectMany(p => p.Vertices)) if (c.IsCut) { float near = float.MaxValue; foreach (var q in skin) near = Math.Min(near, Vector3.DistanceSquared(q, c.Position)); most = Math.Max(most, near); } return MathF.Sqrt(most) * 1000; }

    Fresh(.35f, .45f, .60f); Trace(Line(.80f, .08f, .36f, .95f), 40, "1-slanted"); int lumps = soft.Pieces.Count; Say($"slanted stroke: {lumps} lumps, open edges {Closed()}", lumps == 2 && Closed() == 0); Shot("1-slanted-after");
    Fresh(.35f, .45f, .60f); Trace(t => new(.52f + .07f * MathF.Sin(t * 6.3f), .05f + .92f * t), 60, "2-curved"); lumps = soft.Pieces.Count; Say($"S-shaped stroke: {lumps} lumps, open edges {Closed()}", lumps == 2 && Closed() == 0); Shot("2-curved-after");
    Fresh(0, .02f, .60f); Trace(Line(.05f, .46f, .95f, .46f), 60, "3-side"); lumps = soft.Pieces.Count; Say($"flat stroke from the side: {lumps} lumps, open edges {Closed()}", lumps == 2 && Closed() == 0); Look(.5f, .4f, .6f, default); Shot("3-side-after");
    Fresh(.35f, .45f, .60f); Trace(Line(.62f, .05f, .60f, .48f), 30); int first = soft.Pieces.Count; long part = Cut(); Shot("4-half"); Trace(Line(.60f, .44f, .57f, .97f), 40); Say($"stopped half way: {first} lump with {part} links cut; going on from there: {soft.Pieces.Count} lumps, open edges {Closed()}", first == 1 && part > 200 && soft.Pieces.Count == 2 && Closed() == 0); Shot("4-half-after");
    for (int n = 1; n < 5; n++)
    {
        float want = Hand.Reaches[n] * 1000; Fresh(0, 1.35f, .55f, n); Trace(Line(.05f, .50f, .95f, .50f), 60, $"5-depth-{want:F0}"); float deep = Deepest(); lumps = soft.Pieces.Count; int open = Closed();
        Say($"blade set to {want:F0} mm: deepest cut point {deep:F1} mm below the skin, {lumps} lump, {Cut()} links cut, open edges {open}", lumps == 1 && Cut() > 100 && open == 0 && deep > want - 3 && deep < want + 2.5f); Look(.5f, .8f, .42f, default); Shot($"5-depth-{want:F0}-after");
    }
    Fresh(0, 1.35f, .55f, 2); Trace(Line(.05f, .50f, .95f, .50f), 60); Trace(Line(.40f, .10f, .40f, .95f), 40); Trace(Line(.60f, .10f, .60f, .95f), 40); lumps = soft.Pieces.Count; Say($"crossed 10 mm scores: {lumps} lump, open edges {Closed()}", lumps == 1 && Closed() == 0); Look(.5f, .8f, .42f, default); Shot("6-crossed");
    foreach (var (through, list) in costs) { list.Sort(); Console.WriteLine($"time {(through ? "right through" : "set depth")}: one move of the blade, median {list[list.Count / 2]:F1} ms, p95 {list[list.Count * 95 / 100]:F1} ms"); }
    File.WriteAllText(Path.Combine(output!, "knife.txt"), report.ToString()); return all;
}

// Scores the silverskin, pinches the edge of the cut and pulls the sheet off, through the pointer code of play. With --movie it keeps every second picture.
bool Peel()
{
    var hand = new Hand { Reach = 0 }; bool all = true, movie = args.Contains("--movie"); var report = new StringBuilder(); int shown = 0; var steps = new List<double>(); var marks = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && i % 997 == 0).ToArray(); var whole = new List<double>(); var way1 = new List<string>(); var skin = scene.Skin!; float stretch = 0, deep = 0; string worst = "";
    var waiting = new Queue<long>(); var ages = new List<double>(); var hashes = new List<string>(); var reasons = new List<string>();
    // With --beside the meat moves while the picture is presented, as in play; then the intervals count.
    bool beside = args.Contains("--beside"); Task? moving = null; long lastShown = 0; var parts = new SortedDictionary<string, List<double>>(); var part = Stopwatch.StartNew(); void Part(string name) { if (!parts.TryGetValue(name, out var l)) parts[name] = l = []; if (hand.Peeling) l.Add(part.Elapsed.TotalMilliseconds); part.Restart(); }
    void Physics() { var own = Stopwatch.StartNew(); soft.Step(); double a = own.Elapsed.TotalMilliseconds; skin.Step(); double b = own.Elapsed.TotalMilliseconds; steps.Add(b - a); scene.Flow(MeatSoft.StepTime); if (hand.Peeling) lock (parts) { foreach (var (name, ms) in new[] { ("6 meat", a), ("7 sheet", b - a), ("8 flow", own.Elapsed.TotalMilliseconds - b) }) { if (!parts.TryGetValue(name, out var l)) parts[name] = l = []; l.Add(ms); } } }
    void Say(string what, bool ok) { all &= ok; string line = $"{(ok ? "ok  " : "FAIL")} {what}"; report.AppendLine(line); Console.WriteLine(line); }
    void Frame()
    {
        long start = Stopwatch.GetTimestamp(); part.Restart(); Finish(hand); Part("1 blade"); scene.Move(); Part("2 shape"); window.PumpEvents(); bool keep = movie && tick % 2 == 0; var frame = scene.Frame(tick++, Shown()) with { Ui = Gauge(hand) }; Part("3 gather"); if (beside) moving = Task.Run(Physics); if (args.Contains("--clock") && hand.Peeling) { var t = presenter.PresentWithTimings(frame); lock (parts) foreach (var (name, ms) in new[] { ("9 cpu", t.ProducerPreparationMs), ("9 fence", t.ProducerFenceMs), ("9 show", t.PresentMs) }) { if (!parts.TryGetValue(name, out var l)) parts[name] = l = []; l.Add(ms); } } else Submit(frame, keep, start); Part("4 present"); if (keep) Png(Path.Combine(output!, $"{shown++:0000}.png"), Half(Taken(), 1920, 1080), 960, 540);
        if (beside) moving!.Wait(); else Physics(); part.Restart(); if (beside) { if (lastShown != 0) whole.Add(Stopwatch.GetElapsedTime(lastShown).TotalMilliseconds); lastShown = hand.Peeling ? Stopwatch.GetTimestamp() : 0; } if (furred && tick % 20 == 0) way1.Add($"{skin.Free}/{skin.Force:F0}N"); if (!movie && !beside && hand.Peeling) whole.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds); if (hand.Peeling && tick % 5 == 0) { var m = skin.Measure(); if (m.Stretch > stretch) worst = skin.Worst(); stretch = Math.Max(stretch, m.Stretch); deep = Math.Max(deep, m.Deep); }
    }
    // --overlap hands the picture over without waiting for the GPU; a picture is then on the screen when the second one after it has been handed over. --hash compares pictures instead of times.
    void Submit(ForwardFrameInput frame, bool keep, long start)
    {
        bool overlap = args.Contains("--overlap"), hash = args.Contains("--hash") && tick % 30 == 0; if (overlap) { double before = presenter.InspectFramePacing().OwnerFenceWaitMilliseconds; long from = Stopwatch.GetTimestamp(); presenter.BeginPresent(frame); double all = Stopwatch.GetElapsedTime(from).TotalMilliseconds, wait = presenter.InspectFramePacing().OwnerFenceWaitMilliseconds - before; if (hand.Peeling) lock (parts) foreach (var (name, ms) in new[] { ("9 cpu+show", all - wait), ("9 gpu wait", wait) }) { if (!parts.TryGetValue(name, out var l)) parts[name] = l = []; l.Add(ms); } } else presenter.Present(frame, keep || hash); waiting.Enqueue(start);
        if (overlap && (keep || hash)) presenter.EndPresent(true); if (hash) hashes.Add($"{tick} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Taken()))[..16]}");
        while (waiting.Count > (overlap && !keep && !hash ? 2 : 0)) { double age = Stopwatch.GetElapsedTime(waiting.Dequeue()).TotalMilliseconds; if (hand.Peeling) ages.Add(age); }
        if (overlap && tick % 60 == 0) reasons.Add(presenter.InspectFramePacing().FallbackReason ?? "overlapped");
    }
    void Go(PointerButton button, Vector2[] way, int frames, bool release = true) { Pointer(hand, PointerEventKind.Down, button, way[0]); Frame(); Along(button, way, frames); if (release) Pointer(hand, PointerEventKind.Up, button, way[^1]); }
    void Along(PointerButton button, Vector2[] way, int frames) { for (int n = 1; n <= frames; n++) { float t = n / (float)frames * (way.Length - 1); int k = Math.Min((int)t, way.Length - 2); Pointer(hand, PointerEventKind.Move, button, Vector2.Lerp(way[k], way[k + 1], t - k)); Frame(); } }
    void Still(int frames) { for (int n = 0; n < frames; n++) Frame(); }
    void Shot(string name) { scene.Move(); presenter.Present(scene.Frame(tick, Shown()) with { Ui = Gauge(hand) }, true); Png(Path.Combine(output!, name + ".png"), Taken(), 1920, 1080); }
    Vector2 On(Vector3 p) { var c = Vector4.Transform(new Vector4(p, 1), scene.Camera().ViewProjection); return new(c.X / c.W * .5f + .5f, c.Y / c.W * .5f + .5f); }

    void Turn(float pitch, int frames) { float was = scene.Pitch; for (int n = 1; n <= frames; n++) { float t = n / (float)frames; scene.Pitch = was + (pitch - was) * t * t * (3 - 2 * t); Frame(); } }
    // From above, so that the blade reaches both rims; what the lump hides cannot be scored.
    if (furred) return Pelt();
    Look(.32f, 1.35f, .42f, new(-.02f, .03f, 0)); Still(50); int links = volume.CutLinks; Say($"left alone the skin stays: {skin.Points} points, {skin.Free} free", skin.Free == 0); Shot("a-whole");
    Go(PointerButton.Secondary, [On(new(.035f, .04f, -.08f)), On(new(.035f, .04f, .08f))], 40); Still(10); var m0 = skin.Measure(); Say($"scoring cuts only the skin: {m0.Sheets.Count} sheets of {string.Join(" and ", m0.Sheets.Select(s => s.Points))} points, {volume.CutLinks - links} links of meat cut", m0.Sheets.Count == 2 && volume.CutLinks == links); Shot("b-scored"); Turn(.66f, 40);
    Go(PointerButton.Primary, [On(new(-.05f, .045f, 0)), On(new(-.05f, .055f, 0))], 6, release: false); Say($"pinched away from any edge, the meat is held and not the skin: {soft.Holding}, {skin.Holding}", soft.Holding && !skin.Holding); Pointer(hand, PointerEventKind.Up, PointerButton.Primary, On(new(-.05f, .055f, 0))); Still(20);
    var from = new Vector3(.030f, .0445f, 0); Go(PointerButton.Primary, [On(from), On(from + new Vector3(0, .03f, 0)), On(new(-.02f, .085f, 0))], 60, release: false); var m1 = skin.Measure(); Say($"pinched at the cut it lifts: held {skin.Holding}, {skin.Free} points free, front held by the rest", skin.Holding && skin.Free > 60 && m1.Sheets[0].Free < m1.Sheets[0].Points); Shot("c-lifted");
    Along(PointerButton.Primary, [On(new(-.02f, .085f, 0)), On(new(-.09f, .085f, 0))], 70); var m2 = skin.Measure(); Say($"pulling peels it on: {skin.Free} points free", skin.Free > 1.2f * m1.Sheets.Sum(s => s.Free) && m2.Sheets[0].Free < m2.Sheets[0].Points); Shot("d-peeling");
    Along(PointerButton.Primary, [On(new(-.09f, .085f, 0)), On(new(-.17f, .15f, .06f))], 110); Still(160); Console.WriteLine($"      the pinched end is at {skin.Pinched}, the hand at {skin.Hand}"); var m3 = skin.Measure(); Say($"it comes off in one sheet: {m3.Sheets[0].Free} of {m3.Sheets[0].Points} points free, longest stretch {stretch * 100:F1} % ({worst}), deepest in the meat {deep * 1000:F1} mm, finite {m3.Finite}", m3.Sheets[0].Free == m3.Sheets[0].Points && stretch < .25f && deep < .003f && m3.Finite); Shot("e-off");
    Pointer(hand, PointerEventKind.Up, PointerButton.Primary, On(new(-.17f, .15f, .06f))); Still(100); var low = skin.Middle(true); Still(20); var m4 = skin.Measure(); float drift = Vector3.Distance(low, skin.Middle(true)) * 1000; Say($"let go, it falls and lies still: middle {(low.Y - scene.BoardTop) * 1000:F0} mm above the board, moved {drift:F1} mm in the last third of a second", low.Y < .06f && drift < 3 && m4.Finite); Shot("f-dropped");
    hand.Reach = Hand.Reaches.Length - 1; Turn(1.2f, 30); Go(PointerButton.Secondary, [On(new(.06f, .04f, -.09f)), On(new(.06f, .04f, 0)), On(new(.06f, -.06f, .08f))], 50); Still(40); Say($"a cut right through still parts the meat, and the skin with it: {soft.Pieces.Count} lumps, {skin.Measure().Sheets.Count} sheets ({string.Join(", ", skin.Measure().Sheets.Select(s => s.Points))}), longest stretch {skin.Measure().Stretch * 100:F0} % ({skin.Worst()})", soft.Pieces.Count == 2 && skin.Measure().Sheets.Count >= 3 && skin.Measure().Stretch < .6f); Shot("g-cut");
    steps.Sort(); Console.WriteLine($"time  one step of the skin: median {steps[steps.Count / 2]:F2}, p95 {steps[steps.Count * 95 / 100]:F2}, worst {steps[^1]:F2} ms"); if (whole.Count > 0) { whole.Sort(); Console.WriteLine($"time  a whole picture while peeling, everything one after another: median {whole[whole.Count / 2]:F1}, p95 {whole[whole.Count * 95 / 100]:F1} ms"); } File.WriteAllText(Path.Combine(output!, "peel.txt"), report.ToString()); return all;

    bool Pelt()
    {
        Vector3 Body() { Vector3 sum = default; int count = 0; foreach (int i in marks) { sum += soft.At(i); count++; } return sum / count; }
        Look(.05f, 1.2f, .50f, new(0, .0f, .02f)); Still(50); int links = volume.CutLinks; Say($"left alone the hide stays: {skin.Points} points, {skin.Free} free", skin.Free == 0); Shot("a-whole");
        Go(PointerButton.Secondary, [On(new(.125f, .03f, -.012f)), On(new(-.125f, .03f, -.012f))], 60); Still(5); var m0 = skin.Measure(); Say($"scoring opens only the hide: {m0.Sheets.Count} sheets of {string.Join(" and ", m0.Sheets.Select(s => s.Points))} points, {volume.CutLinks - links} links of meat cut", m0.Sheets.Count(s => s.Points > 20) == 2 && volume.CutLinks == links); Shot("b-scored"); scene.Target += new Vector3(0, -.01f, .045f); scene.Distance = .66f; Turn(.80f, 40); var rested = Body();
        // The cut edge comes up and towards the viewer, as in films of skinning: the white side shows and the blade works where hide and meat meet.
        Vector3 hem = skin.Rim(new(.0f, .05f, -.012f)) + new Vector3(0, .003f, .006f), outward = new(.0f, .075f, .025f), above = new(.0f, .085f, .08f), over = new(.0f, .075f, .13f); Go(PointerButton.Primary, [On(hem), On(outward), On(above)], 90, release: false); var m1 = skin.Measure(); float force = skin.Force, moved = Vector3.Distance(Body(), rested) * 1000; Say($"pinched at the cut it lifts: held {skin.Holding}, {skin.Free} points free, pulls with {force:F1} N, the meat came {moved:F1} mm with it", skin.Holding && skin.Free > 40 && force > 1 && moved > .3f && moved < 60); Shot("c-lifted"); Console.WriteLine($"      on the way: {string.Join(" ", way1)}");
        int free0 = skin.Free; Still(50); int free1 = skin.Free; hand.Reach = -1; Vector3[] rows = [new(0, .046f, .012f), new(0, .045f, .026f), new(0, .044f, .040f), new(0, .040f, .052f), new(0, .032f, .064f)];
        void Work(Vector3 row, int n, string? shot = null) { var side = new Vector3(n % 2 == 0 ? .09f : -.09f, 0, 0); Pointer(hand, PointerEventKind.Down, PointerButton.Secondary, On(row + side)); Along(PointerButton.Secondary, [On(row + side), On(row - side * .2f)], 16); if (shot is not null) Shot(shot); Along(PointerButton.Secondary, [On(row - side * .2f), On(row - side)], 10); Pointer(hand, PointerEventKind.Up, PointerButton.Secondary, On(row - side)); }
        for (int n = 0; n < 4; n++) Work(rows[n], n); int free2 = skin.Free; Say($"the blade under the hide frees more than waiting does: {free1 - free0} while waiting, {free2 - free1} with the blade, hide still held {skin.Holding}, {volume.CutLinks - links} links of meat cut", free2 - free1 > 2 * (free1 - free0) + 60 && skin.Holding && volume.CutLinks == links);
        Along(PointerButton.Primary, [On(above), On(over)], 40); Vector3 last = new(.0f, .045f, .19f); Work(rows[4], 0, "d-blade"); Along(PointerButton.Primary, [On(over), On(last)], 40); Shot("e-over"); Vector3[] lower = [new(0, .020f, .071f), new(0, .008f, .075f), new(0, -.004f, .076f), new(0, -.014f, .075f), new(0, -.022f, .073f)]; for (int n = 0; n < lower.Length; n++) Work(lower[n], n + 1);
        Along(PointerButton.Primary, [On(last), On(last)], 40); var m2 = skin.Measure(); Say($"that half comes off: {string.Join(", ", m2.Sheets.Take(2).Select(s => $"{s.Free} of {s.Points}"))} points free, longest stretch {stretch * 100:F1} % ({worst}), deepest in the meat {deep * 1000:F1} mm, finite {m2.Finite}", m2.Sheets.Any(s => s.Points > 500 && s.Free == s.Points) && stretch < .25f && deep < .003f && m2.Finite); Shot("f-off");
        int pulled = skin.Tangled().Sides; var poke = skin.Poking(); Say($"hair stays on its own side of the leather: {poke.Fold} of {poke.Hairs} go through at folds, {poke.Layer} through another layer", poke.Hairs > 10000 && poke.Fold + poke.Layer < .03f * poke.Hairs);
        Pointer(hand, PointerEventKind.Up, PointerButton.Primary, On(last)); Still(120); var low = skin.Middle(true); Still(20); float drift = Vector3.Distance(low, skin.Middle(true)) * 1000; Say($"let go, it falls and lies still: middle {(low.Y - scene.BoardTop) * 1000:F0} mm above the board, moved {drift:F1} mm in the last third of a second", low.Y < .06f && drift < 3); Shot("g-dropped");
        int rest = 0; for (; rest < 360 && skin.Dozing < skin.Free; rest += 20) Still(20); var before = skin.Middle(true); Still(20); int cloth = skin.Tangled().Sides; Say($"left alone it comes to a full stop: {skin.Dozing} of {skin.Free} points asleep after {rest / 60f:F1} s more, moved {Vector3.Distance(before, skin.Middle(true)) * 1000:F2} mm since", skin.Dozing == skin.Free && before == skin.Middle(true));
        Say($"leather does not go through leather: {pulled} sides while pulled, {cloth} at rest, of {skin.Sides}", Math.Max(pulled, cloth) < .01f * skin.Sides);
        Console.WriteLine($"time    groups of hair sent: {skin.CoatsMade / (float)Math.Max(1, tick):F1} of {skin.Coats} per picture"); foreach (var (name, l) in parts) { var o = l.Order().ToArray(); if (o.Length > 0) Console.WriteLine($"time    {name[2..],-8} median {o[o.Length / 2]:F1}, p95 {o[o.Length * 95 / 100]:F1} ms"); }
        ages.Sort(); if (ages.Count > 0) Console.WriteLine($"time    from the hand until the picture is known to be shown: median {ages[ages.Count / 2]:F1}, p95 {ages[ages.Count * 95 / 100]:F1} ms"); if (hashes.Count > 0) File.WriteAllLines(Path.Combine(output!, "hashes.txt"), hashes); foreach (var g in reasons.GroupBy(x => x)) Console.WriteLine($"time    {g.Key}: {g.Count()}"); { var p = presenter.InspectFramePacing(); Console.WriteLine($"time    overlapped {p.SubmittedFrames} of {tick}; waited for the GPU: " + string.Join(", ", (p.OwnerFenceWaitReasons ?? []).Select(w => $"{w.Reason} {w.Count} x {w.Milliseconds / Math.Max(1, w.Count):F1} ms"))); }
        steps.Sort(); Console.WriteLine($"time  one step of the hide: median {steps[steps.Count / 2]:F2}, p95 {steps[steps.Count * 95 / 100]:F2}, worst {steps[^1]:F2} ms"); if (whole.Count > 0) { whole.Sort(); Console.WriteLine($"time  a whole picture while pulling, {(beside ? "the meat moving beside the picture as in play" : "everything one after another")}: median {whole[whole.Count / 2]:F1}, p95 {whole[whole.Count * 95 / 100]:F1} ms"); } File.WriteAllText(Path.Combine(output!, "skinning.txt"), report.ToString()); return all;
    }
}

// Sends fixed pointer movements through the same code as play. It does not test the window's own mouse delivery.
// Fire made with the pointer alone, as in play.
bool Light()
{
    var hand = new Hand(); bool all = true; var report = new StringBuilder(); var k = scene.Kindle!; int frames = 0; Rest(40); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = k.View;
    void Say(string what, bool ok) { all &= ok; string line = $"{(ok ? "ok  " : "FAIL")} {what}"; report.AppendLine(line); Console.WriteLine(line); }
    void Frame() { if (k.Active) { scene.Watch(1 / 60f); Guide(k); } if (frames++ % 6 == 0) { scene.Move(); window.PumpEvents(); presenter.Present(scene.Frame(tick, Shown()) with { Overlay = Spoken() }); } tick++; Live(); }
    void Shot(string name) { scene.Move(); presenter.Present(scene.Frame(tick, Shown()) with { Overlay = Spoken() }, true); Png(Path.Combine(output!, name + ".png"), Taken(), 1920, 1080); }
    void Point(PointerEventKind kind, Vector2 at) { if (k.Active) Kindling(hand, k, kind, PointerButton.Primary, at); else Pointer(hand, kind, PointerButton.Primary, at); }
    for (int n = 0; n < 60; n++) Frame(); Shot("1-start"); Say($"nothing burns by itself: tip {k.Tip:F0} degrees, \"{said?.Words}\"", k.Tip < 30 && said?.Words.Contains("弓") == true);
    Point(PointerEventKind.Down, new(.5f, .5f)); int saw = 0; while (k.Now == MeatKindle.Step.Drill && saw < 1800) { Point(PointerEventKind.Move, new(.5f + .15f * MathF.Sin(saw / 60f * 1.4f * MathF.Tau), .5f)); Frame(); if (++saw == 300) Shot("2-drill"); }
    Say($"dragging left and right makes an ember in {saw / 60f:F1} s; the meat stays put: held {soft.Holding}", k.Now == MeatKindle.Step.Carry && saw < 1500 && !soft.Holding); Point(PointerEventKind.Up, new(.5f, .5f));
    while (k.Now == MeatKindle.Step.Carry) Frame(); int blow = 0; bool held = false; while (k.Now == MeatKindle.Step.Blow && blow < 1800) { if (!held && k.Air > .95f) { Point(PointerEventKind.Down, new(.5f, .5f)); held = true; } else if (held && k.Air < .1f) { Point(PointerEventKind.Up, new(.5f, .5f)); held = false; } Frame(); if (++blow == 200) Shot("3-blow"); }
    Say($"holding the button blows it into flame in {blow / 60f:F1} s", k.Now == MeatKindle.Step.Lay && blow < 1500); if (held) Point(PointerEventKind.Up, new(.5f, .5f)); for (int n = 0; n < 60; n++) Frame(); Shot("4-lit"); int grow = 0; while (k.Active && grow++ < 1800) Frame(); for (int n = 0; n < 30; n++) Frame(); Shot("5-fire"); Say($"the wood burns {grow / 60f:F1} s later, strength {scene.Fire!.Strength:F2}", !k.Active && scene.Fire.Strength == 1);
    scene.Move(); Vector3 mean = default; int count = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i]) { mean += soft.At(i); count++; } var c = Vector4.Transform(new Vector4(mean / count, 1), scene.Camera().ViewProjection); var at = new Vector2(c.X / c.W * .5f + .5f, c.Y / c.W * .5f + .5f); Point(PointerEventKind.Down, at); Frame(); Say($"after that the same pointer picks up the meat: held {soft.Holding}", soft.Holding); Point(PointerEventKind.Up, at);
    NewMeat(); Say($"new meat keeps the fire: strength {scene.Fire!.Strength:F2}", scene.Kindle is null && scene.Fire.Strength == 1); File.WriteAllText(Path.Combine(output!, "drive.txt"), report.ToString()); return all;
}

// A whole evening, sent through the same functions as play: begin, look at the leg first, the fire, the hide, the meat, the grill, the bites, the dish, and a new evening.
bool NightCheck()
{
    scene.InTurns = true; NewNight(); var hand = new Hand(); bool mouth = false, laying = false, plating = args.Contains("--plating"), all = true, close = args.Contains("--close"), movie = close || plating || args.Contains("--movie"), cuts = args.Contains("--cuts") || args.Contains("--knife"), rolling = false, timed = args.Contains("--window") && !cuts; var report = new StringBuilder(); int frames = 0, shots = 0; var clock = Stopwatch.StartNew(); float jump = 0, tilt = 0;
    void Say(string what, bool ok) { all &= ok; string line = $"{(ok ? "ok  " : "FAIL")} {what}"; report.AppendLine(line); Console.WriteLine($"{line} [{clock.Elapsed.TotalSeconds:F0} s]"); }
    void Draw(bool keep) { if (soft.Part() > 0) scene.Refresh(); scene.Move(); window.PumpEvents(); var over = Overlay(); if ((movie || args.Contains("--hand")) && over is not null) over = UiLayer.Compose(over, words.Dot(pointed, hand.Cutting || hand.Holding || hand.Peeling || hand.Rubbing is not null)); presenter.Present(scene.Frame(tick, Shown()) with { Overlay = over }, keep); }
    // --window: as in play, one step to a picture, the meat moving beside it; how long each part of the evening takes.
    var rows = new Dictionary<string, List<(double Interval, double Hand, double Shape, double Gather, double Present, double Wait, double Move)>>(); long shownAt = 0; string stageWas = "";
    static double Ms(long a, long b) => (b - a) * 1000.0 / Stopwatch.Frequency;
    void Timed()
    {
        window.PumpEvents(); long t0 = shownAt, began = Stopwatch.GetTimestamp(); double between = t0 == 0 ? 0 : Ms(t0, began); /* the check choosing where to point; not the game */ Evening(hand); Finish(hand); Serve(); soft.Braced = hand.Peeling || scene.Skin?.Holding == true; if (soft.Part() > 0) scene.Refresh(); long t1 = Stopwatch.GetTimestamp(); scene.Ready(); var gathered = new ManualResetEventSlim(); double moved = 0;
        var moving = Task.Run(() => { long s = Stopwatch.GetTimestamp(); Live(gathered); scene.Prepare(); moved = Ms(s, Stopwatch.GetTimestamp()); }); scene.Follow(); long t2 = Stopwatch.GetTimestamp(); var picture = scene.Frame(tick++, Shown()) with { Overlay = Overlay() }; long t3 = Stopwatch.GetTimestamp(); gathered.Set(); var shown = Show(picture, []); moving.Wait(); long now = Stopwatch.GetTimestamp();
        string stage = meal.Active ? "bite" : hand.Cutting ? "cut" : night!.Near ? $"fire, near, {night.Roasting} on sticks" : (night.Serving ? night.Tasting ? "plate, eating" : "plate" : night.Now.ToString()) + (hand.Holding ? ", carrying" : hand.Peeling ? ", pulling" : ""); if (t0 != 0 && stage == stageWas) { if (!rows.TryGetValue(stage, out var list)) rows[stage] = list = []; list.Add((Ms(t0, now), Ms(t0, t1), Ms(t1, t2), Ms(t2, t3), shown.Work, shown.Wait, moved)); if (list[^1].Interval > 20 && args.Contains("--slow") || args.Contains("--every")) { var r = list[^1]; Console.WriteLine($"  slow {stage} {list.Count}: {r.Interval:F1} = the check itself {between:F1}, hand {r.Hand - between:F1}, shape {r.Shape:F1}, gather {r.Gather:F1}, present {r.Present:F1}, wait {r.Wait:F1}, beside {r.Move:F1} (meat {soft.StepTook:F1}); colours, corners, hide, lists, points, sheet, film {string.Join(" ", scene.Took.Select(m => m.ToString("F1")))}; blade {string.Join(" ", hand.Blade.Select(m => m.ToString("F1")))}; collections {GC.CollectionCount(0)} {GC.CollectionCount(1)} {GC.CollectionCount(2)}"); } } stageWas = stage; shownAt = now;
    }
    void Gpu(string what) { if (!timed) return; presenter.EndPresent(); var sum = new Dictionary<string, List<double>>(); for (int n = 0; n < 14; n++) { var t = presenter.PresentWithTimings(scene.Frame(tick++, Shown()) with { Overlay = Overlay() }); if (n >= 4) foreach (var q in t.Passes) { if (!sum.TryGetValue(q.PassId, out var l)) sum[q.PassId] = l = []; l.Add(q.GpuMilliseconds ?? 0); } } string line = $"GPU ms, {what}: {sum.Sum(q => q.Value.Order().ElementAt(q.Value.Count / 2)):F1} = " + string.Join(", ", sum.Select(q => (q.Key, At: q.Value.Order().ElementAt(q.Value.Count / 2))).Where(q => q.At > .1).Select(q => $"{q.Key} {q.At:F2}")); Console.WriteLine(line); report.AppendLine(line); shownAt = 0; }
    void Times() { if (!timed) return; foreach (var (stage, list) in rows) { string Q(Func<(double Interval, double Hand, double Shape, double Gather, double Present, double Wait, double Move), double> f) { var v = list.Select(f).Order().ToArray(); return $"{v[v.Length / 2]:F1}/{v[v.Length * 95 / 100]:F1}"; } string line = $"{stage}: {list.Count} frames, interval {Q(r => r.Interval)}/{list.Max(r => r.Interval):F1} ms, over 20 ms {list.Count(r => r.Interval > 20)} | hand {Q(r => r.Hand)} | shape {Q(r => r.Shape)} | gather {Q(r => r.Gather)} | present {Q(r => r.Present)} | wait {Q(r => r.Wait)} | beside {Q(r => r.Move)}"; Console.WriteLine(line); report.AppendLine(line); } }
    void Frame() { mouth |= edible && night!.Serving; if (timed) { Timed(); return; } if (cuts && !rolling) { Evening(hand); Finish(hand); Serve(); soft.Braced = hand.Peeling || scene.Skin?.Holding == true; if (soft.Part() > 0) scene.Refresh(); scene.Move(); if (frames++ % 30 == 0) window.PumpEvents(); tick++; Live(); return; } float yaw = scene.Yaw, pitch = scene.Pitch; Evening(hand); jump = Math.Max(jump, MathF.Abs(scene.Yaw - yaw) * 60); tilt = Math.Max(tilt, MathF.Abs(scene.Pitch - pitch) * 60); Finish(hand); Serve(); soft.Braced = hand.Peeling || scene.Skin?.Holding == true; if (soft.Part() > 0) scene.Refresh(); if (close && !night!.Near || plating && !laying) { if (frames++ % 8 == 0) Draw(false); } else if (frames++ % (close ? 2 : movie ? 4 : 8) == 0) { Draw(movie); if (movie) Png(Path.Combine(output!, $"{shots++:D4}.png"), Half(Taken(), 1920, 1080), 960, 540); } tick++; Live(); }
    void Still(int n) { while (n-- > 0) Frame(); }
    void Shot(string name) { if (timed) { if (name is "1-title" or "4-hide" or "5-meat" or "7-roast-2" or "8-ready") Gpu(name); return; } if (movie || cuts) return; Draw(true); Png(Path.Combine(output!, name + ".png"), Taken(), 1920, 1080); }
    Vector2 On(Vector3 p) { var c = Vector4.Transform(new Vector4(p, 1), scene.Camera().ViewProjection); return new(c.X / c.W * .5f + .5f, c.Y / c.W * .5f + .5f); }
    void To(PointerEventKind kind, Vector2 at) => Steer(hand, kind, PointerButton.Primary, at); // the left button is all this evening gets
    void Drag(Vector2[] way, int steps, int stay = 0) { To(PointerEventKind.Down, way[0]); Frame(); for (int n = 1; n <= steps; n++) { float t = n / (float)steps * (way.Length - 1); int k = Math.Min((int)t, way.Length - 2); To(PointerEventKind.Move, Vector2.Lerp(way[k], way[k + 1], t - k)); Frame(); } Still(stay); To(PointerEventKind.Up, way[^1]); Frame(); }
    void Go(Vector3[] way, int steps, int stay = 0) => Drag([.. way.Select(On)], steps, stay);
    void Tap(Vector2 at) { To(PointerEventKind.Move, at); Frame(); To(PointerEventKind.Down, at); Frame(); Frame(); To(PointerEventKind.Up, at); Frame(); }
    bool Click(string text) { foreach (var b in Buttons()) if (b.Text == text) { Tap(new((b.At.X + b.At.Width / 2) / 1920, (b.At.Y + b.At.Height / 2) / 1080)); return true; } return false; }
    Vector3 Middle(int piece) { Vector3 m = default; int left = 0; for (int i = 0; i < volume.Inside.Length; i += 5) if (volume.Inside[i] && soft.PieceOf(i) == piece) { m += soft.At(i); left++; } return m / Math.Max(1, left); }
    int Free() { int bone = soft.PieceOf(LegChecks.BoneGrain(volume)); return Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) != bone).GroupBy(soft.PieceOf).Where(g => g.Count() > 5000).OrderBy(g => g.Count()).First().First(); }

    // --hand: somebody looks at the pictures and says, line by line, what the pointer does. Places are parts of the window, 0 to 1; times are pictures, 60 a second.
    void ByHand()
    {
        var at = new Vector2(.5f, .5f); int n0 = 0, first = tick; while (Console.In.ReadLine() is { } line)
        {
            var w = line.Split(' ', StringSplitOptions.RemoveEmptyEntries); if (w.Length == 0) continue; if (w[0] == "end") break; float F(int k) => float.Parse(w[k], System.Globalization.CultureInfo.InvariantCulture);
            void Move(Vector2 to, int many) { var from = at; for (int n = 1; n <= many; n++) { at = Vector2.Lerp(from, to, n / (float)many); To(PointerEventKind.Move, at); Frame(); } }
            if (w[0] == "move") Move(new(F(1), F(2)), w.Length > 3 ? (int)F(3) : 20); else if (w[0] == "down") { To(PointerEventKind.Down, at); Frame(); } else if (w[0] == "up") { To(PointerEventKind.Up, at); Frame(); } else if (w[0] == "click") { Move(new(F(1), F(2)), 15); To(PointerEventKind.Down, at); Frame(); Frame(); To(PointerEventKind.Up, at); Frame(); }
            else if (w[0] == "wait") Still((int)F(1)); else if (w[0] == "saw") { int swings = (int)F(4), each = (int)F(5); for (int n = 0; n < swings; n++) Move(new(n % 2 == 0 ? F(2) : F(1), F(3)), each); } // left, right, height, how often, pictures each
            else if (w[0] == "shot") { Draw(true); Png(Path.Combine(output!, w[1] + ".png"), Half(Taken(), 1920, 1080), 960, 540); }
            Console.WriteLine($"#{++n0} {line} [{(tick - first) / 60f:F1} s] {(night!.Heart > 0 ? $"{night.Heart:F0} ({night.Span.Cold:F0}-{night.Span.Warm:F0}) degrees" : "")}");
        }
    }

    // The grate beside the sticks, with one finger: a piece is dragged there, clicked to turn it over, and clicked words bring it to the plate. With --two another one roasts on a stick meanwhile.
    void Grid(int slice)
    {
        var fire = scene.Fire!; double before = volume.GrainCount; Still(200); Shot("n-0-board"); int piece = soft.PieceOf(slice); float Browned(bool under) { var own = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slice) && Enumerable.Range(0, 3).Any(x => !volume.Linked(i, x) || !volume.Linked(i - volume.Step(x), x))).ToArray(); float mean = own.Average(i => soft.At(i).Y); return own.Where(i => soft.At(i).Y < mean == under).Average(i => scene.Heat.Brown[i]); }
        string hint = night!.Hint; Vector2 meat = On(Middle(piece)), net = On(new(fire.NetMiddle.X, fire.Top, fire.NetMiddle.Y)); Drag([meat, net], 60, 10); Still(260); var lies = Middle(soft.PieceOf(slice)); Shot("n-1-laid");
        Say($"\"{hint}\"; dragged to the grate it lies there: {fire.OnNet(lies)}, {(lies.Y - fire.Top) * 1000:F0} mm above it, eye close {night.Near}, on it {night.NetGrain >= 0}", fire.OnNet(lies) && night.Near && night.NetGrain >= 0);
        if (args.Contains("--two")) { bool away = Click("台を見る"); Still(170); int bone = soft.PieceOf(LegChecks.BoneGrain(volume)); int other = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) != bone && soft.PieceOf(i) != soft.PieceOf(slice)).GroupBy(soft.PieceOf).Where(g => g.Count() > 5000).First().First(); Stab(other); Shot("n-2-both"); Say($"one on the grate and one on a stick: away {away}, grate {night.NetGrain >= 0}, sticks {night.Roasting}, eye close {night.Near}", away && night.NetGrain >= 0 && night.Roasting == 1 && night.Near); }
        int turns = 0, waited = 0, since = 0; string said1 = ""; float under = 0; while (!night.NetReady && waited++ < 7200) { since++; if (turning is null && since > 240 && (turns == 0 ? night.Hint.Contains("裏返す") && Browned(true) > .28f : since > 900)) { if (turns == 0) { said1 = night.Hint; under = Browned(true); Shot("n-3-turn"); } Tap(On(soft.At(night.NetGrain))); if (turning is not null) { turns++; since = 0; } } if (waited % 900 == 0) { Console.WriteLine($"  {waited / 60} s: core {night.NetCore:F0}, below {Browned(true):F2}, above {Browned(false):F2}, \"{night.Hint}\""); Shot($"n-4-{waited / 900}"); } Frame(); }
        Still(30); Shot("n-5-ready"); Say($"\"{said1}\" at {under:F2}; clicked over {turns} times, after {waited / 60f:F0} s its core has {night.NetCore:F0} degrees, below {Browned(true):F2}, above {Browned(false):F2}, still on the grate {night.NetGrain >= 0}, \"{night.Hint}\"", turns > 0 && night.NetReady && night.NetGrain >= 0 && Browned(true) > .2f && Browned(false) > .2f);
        bool served = Click("皿に盛る"); Still(260); Shot("n-6-plate"); Say($"brought to the plate by clicked words: {served}, on it {night.OnDish}, {before - volume.GrainCount} grains lost, inverted {soft.Measure().Inverted}", served && night.OnDish == 1 && night.Serving && before == volume.GrainCount && soft.Measure().Inverted == 0);
    }
    // The stick by hand: too shallow first, then deep enough, to the fire, nearer and further. Only the left button.
    void Stab(int slice)
    {
        var own = scene.Spit!; Still(200); Shot("6a-lying"); int piece = soft.PieceOf(slice); var c = Middle(piece); double before = volume.GrainCount; Vector3 Stock() => own.At - Vector3.Transform(Vector3.UnitX, own.Lift) * .17f;
        Vector3 Out(Vector3 from) { var d = (c - from) with { Y = 0 }; return Vector3.Normalize(d); }
        string Thrust(Vector3 from, float past, int steps, string shot)
        {
            said = null; var a = On(Stock()); To(PointerEventKind.Down, a); Frame(); bool held = own.Now == MeatSpit.Hold.Hand; var hint = ""; var way = Out(from); var at = from; for (int n = 1; n <= 60; n++) { To(PointerEventKind.Move, Vector2.Lerp(a, On(from), Smooth(n / 60f))); Frame(); } Still(40); if (shot.Length > 0) Shot(shot + "-aim");
            for (int n = 0; n < 200 && own.Now == MeatSpit.Hold.Hand; n++) { at += way * .0011f; To(PointerEventKind.Move, On(at)); Frame(); } if (shot.Length > 0) { for (int n = 0; n < 16 && own.Now == MeatSpit.Hold.Press; n++) { at += way * .0008f; To(PointerEventKind.Move, On(at)); Frame(); } Shot(shot + "-press"); }
            var start = at; for (int n = 1; n <= steps; n++) { To(PointerEventKind.Move, On(start + way * (past * n / steps))); Frame(); if (n == steps / 2 && shot.Length > 0) Shot(shot + "-inside"); hint = night!.Hint; } Still(25); Console.WriteLine($"  stick taken {held}, {own.Now}, {own.Depth * 1000:F0} of {own.Through * 1000:F0} mm in, \"{hint}\""); return hint;
        }
        var side = new Vector3(c.X + .04f, scene.BoardTop + .02f, Math.Min(.30f, c.Z + .20f)); Thrust(side, args.Contains("--two") ? .014f /* a thinner lump: well short of enough */ : .022f, 20, ""); To(PointerEventKind.Up, pointed); Frame(); string shallow = said?.Words ?? ""; Still(90); Say($"a shallow prick is refused: \"{shallow}\", the stick is back: {own.Now}, nothing on it {!own.Loaded}", shallow.Contains("浅い") && own.Now == MeatSpit.Hold.Lying && !own.Loaded);
        var was = c; Thrust(side, .16f, 110, "6b"); Shot("6b-through"); float depth = own.Depth, through = own.Through; To(PointerEventKind.Up, pointed); Frame(); Still(40); c = Middle(piece = soft.PieceOf(slice)); Say($"pushed {depth * 1000:F0} mm into {through * 1000:F0} mm, let go: {own.Now}, carries it {own.Carries(piece)}, the lump slid {Vector3.Distance(c, was) * 1000:F0} mm", own.Now == MeatSpit.Hold.Laid && own.Carries(piece) && Vector3.Distance(c, was) < .03f); if (!own.Loaded) return;
        // Taken by its end it hangs down. Put down again, drawn off, and speared lengthwise, which is how it roasts best.
        var hold = On(c); To(PointerEventKind.Down, hold); Frame(); for (int n = 1; n <= 40; n++) { To(PointerEventKind.Move, hold + new Vector2(.10f, -.10f) * Smooth(n / 40f)); Frame(); } Still(60); Shot("6c-hangs"); double Reach() => Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slice)).Max(i => own.At.Y - soft.At(i).Y); double hangs = Reach(); To(PointerEventKind.Up, pointed); Frame(); Still(90); bool laid = own.Now == MeatSpit.Hold.Laid; Click("棒から外す"); Still(230); c = Middle(soft.PieceOf(slice)); Shot("6c-off"); Say($"speared across near its end it hangs {hangs * 1000:F0} mm down; put down {laid}, drawn off: {own.Now}, on the board {c.X:F2} {c.Z:F2}", hangs > .06 && laid && own.Now == MeatSpit.Hold.Lying && !own.Loaded && c.X < .27f && c.Y > scene.BoardTop);
        Vector3 end = default; for (int i = 0; i < volume.Inside.Length; i += 5) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slice)) { var d = (soft.At(i) - c) with { Y = 0 }; if (d.LengthSquared() > end.LengthSquared()) end = d; } if (end.X * .5f + end.Z < 0) end = -end; was = c; Thrust((c + end + Vector3.Normalize(end) * .21f) with { Y = scene.BoardTop + .02f }, 2.1f * end.Length() + .02f, 170, "6b2"); Shot("6b2-through"); (depth, through) = (own.Depth, own.Through); To(PointerEventKind.Up, pointed); Frame(); Still(40); c = Middle(soft.PieceOf(slice)); Say($"lengthwise: {depth * 1000:F0} of {through * 1000:F0} mm, {own.Now}, the lump slid {Vector3.Distance(c, was) * 1000:F0} mm", own.Now == MeatSpit.Hold.Laid && through > .10f); if (!own.Loaded) return;
        hold = On(c); var fire = scene.Fire!.Middle; To(PointerEventKind.Down, hold); Frame(); bool up = own.Now == MeatSpit.Hold.Carried; var goal = On(new(fire.X + .04f, scene.BoardTop + .06f, .14f)); for (int n = 1; n <= 110; n++) { To(PointerEventKind.Move, Vector2.Lerp(hold, goal, Smooth(n / 110f))); Frame(); if (n == 45) Shot("6c-carried"); } Still(40); Shot("6c-over"); To(PointerEventKind.Up, goal); Frame(); Still(200); Shot("6d-planted");
        var high = Middle(soft.PieceOf(slice)); Say($"lifted {up}, carried and set beside the fire: {own.Now}, {own.Far * 100:F0} cm from its middle, meat {(high.Y - scene.Fire.Ground) * 100:F0} cm above the ground, {Vector3.Distance(high, own.At) * 1000:F0} mm off its place, eye close {night!.Near}", up && own.Now == MeatSpit.Hold.Planted && own.Carries(soft.PieceOf(slice)) && Vector3.Distance(high, own.At) < .025f && night.Near);
        float Heat() { var p = Middle(soft.PieceOf(slice)); var to = Vector3.Normalize(new Vector3(fire.X, scene.Fire.Ground + .06f, fire.Y) - p); return scene.Fire.At(p, to).Glow; }
        float Slide(float by) { var a = On(Stock() - Vector3.Transform(Vector3.UnitX, own.Lift) * .015f); Drag([a, a + Across(own, Radial(own) * (by * .55f))], 60); Still(70); return Heat(); } float out1 = own.Far, far = Slide(.40f), fd = own.Far; Shot("6e-far"); float near = Slide(-.50f), nd = own.Far; Shot("6e-near"); float wish = Array.IndexOf(args, "--at") is >= 0 and var a0 ? float.Parse(args[a0 + 1], System.Globalization.CultureInfo.InvariantCulture) : .10f; Slide((wish - own.Far) / .55f); Say($"the stick moved by its stock: {out1 * 100:F0} to {fd * 100:F0} to {nd * 100:F0} to {own.Far * 100:F0} cm; heat near {near:F2}, far {far:F2}", fd > .155f && nd < .07f && near > 2 * far);
        Say($"no meat was lost, inverted {soft.Measure().Inverted}", volume.GrainCount == before && soft.Measure().Inverted == 0);
    }
    // A second stick beside the first: one near the fire, one far; the first comes to the plate while the other goes on.
    Vector3 Radial(MeatSpit s) => new(MathF.Sin(s.Angle), 0, MathF.Cos(s.Angle));
    // The way of the finger that moves a stick over the ground by so much.
    Vector2 Across(MeatSpit s, Vector3 move) { var (r, b) = Ground(s); return new(Vector3.Dot(move, r) / r.LengthSquared(), Vector3.Dot(move, b) / b.LengthSquared()); }
    void Two(int first)
    {
        MeatSpit a = scene.Spits[0], b = scene.Spits[1]; int bone = soft.PieceOf(LegChecks.BoneGrain(volume)); int second = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) != bone && soft.PieceOf(i) != soft.PieceOf(first)).GroupBy(soft.PieceOf).MaxBy(g => g.Count())!.First(); double before = volume.GrainCount; int[] Own(int i) { int piece = soft.PieceOf(i); return [.. Enumerable.Range(0, volume.Inside.Length).Where(n => volume.Inside[n] && soft.PieceOf(n) == piece)]; }
        bool away = Click("台を見る"); Still(170); string hint = night!.Hint; Shot("t-1-board"); var c = Middle(soft.PieceOf(second)); Vector3 end = default; foreach (int i in Own(second)) { var d = (soft.At(i) - c) with { Y = 0 }; if (d.LengthSquared() > end.LengthSquared()) end = d; } if (end.X * .5f + end.Z < 0) end = -end; var way = -Vector3.Normalize(end); var from = (c + end - way * .20f) with { Y = scene.BoardTop + .02f };
        var stock = On(b.At - Vector3.UnitX * .20f); To(PointerEventKind.Move, stock); Still(8); string offer = mark; To(PointerEventKind.Down, stock); Frame(); bool took = b.Now == MeatSpit.Hold.Hand && scene.Spit == b; for (int n = 1; n <= 60; n++) { To(PointerEventKind.Move, Vector2.Lerp(stock, On(from), Smooth(n / 60f))); Frame(); } Still(40); Shot("t-2-aim");
        var at = from; for (int n = 0; n < 220 && b.Now == MeatSpit.Hold.Hand; n++) { at += way * .0011f; To(PointerEventKind.Move, On(at)); Frame(); } var start = at; for (int n = 1; n <= 170; n++) { To(PointerEventKind.Move, On(start + way * ((2.1f * end.Length() + .02f) * n / 170))); Frame(); } Still(25); To(PointerEventKind.Up, pointed); Frame(); Still(40); Shot("t-3-speared");
        Say($"meanwhile the second stick: away {away}, \"{hint}\", \"{offer}\", taken {took}, {b.Now}, the first still roasts {a.Roasting}", away && took && b.Now == MeatSpit.Hold.Laid && b.Carries(soft.PieceOf(second)) && a.Roasting && hint.Contains("もう 1 本")); if (!b.Loaded) return;
        c = Middle(soft.PieceOf(second)); var hold = On(c); To(PointerEventKind.Down, hold); Frame(); var fire = scene.Fire!.Middle; bool around = args.Contains("--around"); var goal = On(around ? new(fire.X + .21f, scene.BoardTop + .06f, .02f) : new(fire.X + .10f, scene.BoardTop + .06f, .14f)); for (int n = 1; n <= 110; n++) { To(PointerEventKind.Move, Vector2.Lerp(hold, goal, Smooth(n / 110f))); Frame(); } Still(40); Shot("t-4-over"); To(PointerEventKind.Up, goal); Frame(); Still(260); Shot("t-5-both");
        float Gap() { var one = Own(first).Where((_, n) => n % 23 == 0).Select(soft.At).ToArray(); return Own(second).Where((_, n) => n % 23 == 0).Select(soft.At).Min(p => one.Min(q => Vector3.Distance(p, q))); } Say($"both stand at the fire: {a.Now}, {b.Now}, {Vector3.Distance(a.At, b.At) * 1000:F0} mm between the sticks, {Gap() * 1000:F0} mm of air between the lumps, eye close {night.Near}, meats {night.Roasting}", a.Roasting && b.Roasting && Gap() > .008f && night.Near && night.Roasting == 2);
        float Stock(MeatSpit s, float by) { var p = On(s.At - Vector3.Transform(Vector3.UnitX, s.Lift) * .185f); Drag([p, p + Across(s, Radial(s) * (by * .55f))], 60); Still(70); return s.Far; }
        if (around)
        {
            // Each at its own side of the fire; round it by the foot, close to the other one, and away again.
            void Walk(MeatSpit s, Vector3 move) { var p = On(s.At - Vector3.Transform(Vector3.UnitX, s.Lift) * .185f); Drag([p, p + Across(s, move)], 90); Still(230); }
            float a0 = a.Angle, b0 = b.Angle; Say($"the second stands at a side of its own: {a0:F2} and {b0:F2}", b0 - a0 > .5f && a.Angle == a0);
            string moves = ""; bool fine = true, met = false, left = false; foreach (var (s, x, z, name) in new[] { (b, -.20f, .26f, "to"), (b, .24f, -.24f, "off"), (a, -.22f, .02f, "left"), (a, .20f, -.10f, "back") })
            {
                float was = s.Angle, stays = (s == a ? b : a).Angle; Walk(s, new(x, 0, z)); float gap = Gap(); moves += $" {name} {was:F2}>{s.Angle:F2} {gap * 1000:F0}mm"; fine &= a.Roasting && b.Roasting && gap > .006f && (s == a ? b : a).Angle == stays && night.Near; met |= a.Angle == b.Angle; left |= met && MathF.Abs(a.Angle - b.Angle) > .5f; Shot("a-" + name);
            }
            Say($"moved by the foot:{moves}; side by side {met}, then apart {left}", fine && met && left); void Spin(MeatSpit s) { var p = On(s.At); Drag([p, p + new Vector2(.15f, 0)], 40, 20); }
            for (int n = 0; n < 7200 && night.Cores.Max() < 54.5f; n++) { if (n % 300 == 60) { Spin(a); Spin(b); } if (n == 600) Shot("a-roast"); Frame(); } Still(90); Shot("a-ready"); bool offered = Buttons().Any(b => b.Text == "皿に盛る"); Say($"both roast there, the ready one is offered {offered}: {night.Cores[0]:F0} and {night.Cores[1]:F0} degrees, {Gap() * 1000:F0} mm between, \"{night.Hint}\", {before - volume.GrainCount} grains lost, inverted {soft.Measure().Inverted}", offered && (night.Hint.Contains("食べごろ") || night.Hint.Contains("焦げてきた")) /* both speak of the ready one */ && night.Cores.Min() > 30 && Gap() > .006f && before == volume.GrainCount && soft.Measure().Inverted == 0); return;
        }
        float fa = a.Far, fb = b.Far; Stock(b, .20f); float fb2 = b.Far, fa2 = a.Far; Stock(a, (.085f - a.Far) / .55f); Say($"each moves by its own stock: b {fb * 100:F0} to {fb2 * 100:F0} cm while a stays at {fa * 100:F0} {fa2 * 100:F0}; then a {a.Far * 100:F0}, b {b.Far * 100:F0}", fb2 > fb + .02f && fa2 == fa && a.Far < .095f && b.Far == fb2);
        void Turn(MeatSpit s) { var p = On(s.At); Drag([p, p + new Vector2(.15f, 0)], 40, 20); } float ra = a.Roll, rb = b.Roll; Turn(b); float rb2 = b.Roll, ra2 = a.Roll; Turn(a); Say($"each turns by its own meat: {rb2 - rb:F1} and {a.Roll - ra:F1}, the other {ra2 - ra:F1} and {b.Roll - rb2:F1}", rb2 - rb > 1 && a.Roll - ra > 1 && ra2 == ra && b.Roll == rb2); Shot("t-6-apart");
        void Roast(MeatSpit s, string shot) { for (int n = 0; n < 7200 && night.Cores[Array.IndexOf(scene.Spits, s)] < 54.5f; n++) { if (n % 300 == 60) foreach (var one in scene.Spits.Where(x => x != s).Append(s)) if (one.Roasting) Turn(one); if (n == 600) Shot(shot); Frame(); } }
        float began = night.Time; Roast(a, "t-7-roast"); var cores = night.Cores.ToArray(); Shot("t-8-ready"); Say($"after {night.Time - began:F0} s near {cores[0]:F0} and far {cores[1]:F0} degrees, \"{night.Hint}\"", cores[0] >= 54 && cores[1] < cores[0] - 5 && night.Hint.Contains("食べごろ"));
        float Core(int i) { var hot = Own(i).Select(n => scene.Heat.Peak[n]).Order().ToArray(); return hot[hot.Length / 10]; }
        bool served = Click("皿に盛る"); Still(200); float core = Core(first), other = Core(second); Shot("t-9-plate"); Still(600); Shot("t-9-rest"); Say($"the first lies on the plate, the second roasts on: {served}, {night.Serving}, {night.OnDish}, {b.Roasting}; in 10 s the one rose from {core:F1} to {Core(first):F1}, the other from {other:F1} to {Core(second):F1}, \"{night.Hint}\"", served && night.Serving && night.OnDish == 1 && b.Roasting && !a.Loaded && Core(first) - core < 5 && Core(second) > other + 1);
        bool back = Click("火に寄る"); Still(170); back &= night.Near; Stock(b, (.095f - b.Far) / .55f); Shot("t-10-one"); Roast(b, "t-10-roast"); back &= Click("皿に盛る"); Still(260); Shot("t-11-both"); Say($"the second follows: {back}, on the plate {night.OnDish}, {Gap() * 1000:F0} mm between them, both sticks {a.Now} {b.Now}, {before - volume.GrainCount} grains lost, inverted {soft.Measure().Inverted}", back && night.OnDish == 2 && night.Serving && a.Now == MeatSpit.Hold.Lying && b.Now == MeatSpit.Hold.Lying && before == volume.GrainCount && soft.Measure().Inverted == 0);
        Say($"the eye turns gently: at most {jump * 57.3f:F0} and {tilt * 57.3f:F0} degrees a second", jump * 57.3f < 60 && tilt * 57.3f < 60);
    }
    // What does not go on the stick: a lump too large, a second lump, a scrap. Nothing may be lost, and the words must say why.
    // The knife from the rock: taken, drawn from on the meat, laid down, and in nobody's way.
    void Knives(int loose)
    {
        Vector2 there = On((Lying().A + Lying().B) / 2), bare = On(new(.10f, scene.BoardTop, .16f)); int keep = Enumerable.Range(0, volume.Inside.Length).First(i => volume.Inside[i] && soft.PieceOf(i) == loose);
        To(PointerEventKind.Move, there); Still(8); string name = mark; Shot("k-1-lies"); Tap(there); bool taken = night!.Armed; var m = Middle(soft.PieceOf(keep)); To(PointerEventKind.Move, On(m)); Still(8); string over = mark; Shot("k-2-held"); Say($"the knife is taken: \"{name}\", {taken}, over meat \"{over}\"", name == "包丁を取る" && taken && over == "切る");
        // Across the lump, from a finger's breadth inside its edge to the far side: the way that only moved the meat before.
        Vector3 far = default; var own = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(keep)).ToArray(); foreach (int i in own) { var d = (soft.At(i) - m) with { Y = 0 }; if (d.LengthSquared() > far.LengthSquared()) far = d; } far = Vector3.Normalize(far); var over1 = new Vector3(-far.Z, 0, far.X); if (over1.Z < 0) over1 = -over1;
        float edge = own.Where(i => MathF.Abs(Vector3.Dot(soft.At(i) - m, far)) < .005f).Max(i => Vector3.Dot(soft.At(i) - m, over1)); int before = soft.Pieces.Count; bool on = Under(On(m + over1 * (edge - .012f))).Kind == What.Meat; var from = On(m + over1 * (edge - .012f)); var to = On(m - over1 * (edge + .03f)); To(PointerEventKind.Down, from); Frame(); bool grabs = false;
        for (int n = 1; n <= 60; n++) { To(PointerEventKind.Move, Vector2.Lerp(from, to, n / 60f)); Frame(); grabs |= hand.Holding; if (n == 30) Shot("k-3-cut"); } To(PointerEventKind.Up, to); Still(60); Shot("k-4-parted"); Say($"begun on the meat {on}, the drag cuts through: {before} to {soft.Pieces.Count} lumps, taken hold {grabs}, inverted {soft.Measure().Inverted}", on && soft.Pieces.Count == before + 1 && !grabs && soft.Measure().Inverted == 0);
        // From the very middle: a cut that stays open on one side.
        m = Middle(soft.PieceOf(keep)); long links = volume.CutLinks; Drag([On(m), On(m + over1 * .05f)], 40); Still(20); Say($"from the middle outwards: {volume.CutLinks - links} links cut", volume.CutLinks > links);
        Tap(bare); bool down = !night.Armed; links = volume.CutLinks; m = Middle(soft.PieceOf(keep)); Drag([On(m), On(m) + new Vector2(.03f, .02f)], 40, 20); Still(40); var now = Middle(soft.PieceOf(keep)); Say($"a click lays it down: {down}; then the hand takes hold: moved {Vector3.Distance(m, now) * 1000:F0} mm, {volume.CutLinks - links} links cut", down && Vector3.Distance(m, now) > .008f && volume.CutLinks == links); Shot("k-5-hand");
        Tap(there); taken = night.Armed; Tap(there); Say($"taken and put back at its place: {taken}, {!night.Armed}", taken && !night.Armed);
        Tap(there); var stick = On(scene.Spit!.At - Vector3.Transform(Vector3.UnitX, scene.Spit.Lift) * .10f); To(PointerEventKind.Down, stick); Frame(); bool seized = hand.Staking; To(PointerEventKind.Up, stick); Still(30); Say($"the stick is taken instead of it: {seized}, {!night.Armed}", seized && !night.Armed); File.WriteAllText(Path.Combine(output!, "night.txt"), report.ToString());
    }
    void Odd(int first)
    {
        double Weight(int i) { int piece = soft.PieceOf(i); return volume.Inside.Where((b, n) => b && soft.PieceOf(n) == piece).Count() * volume.H * volume.H * volume.H * 1.06e6; }
        double All() => volume.GrainCount; int bone = LegChecks.BoneGrain(volume); int small = Enumerable.Range(0, volume.Inside.Length).First(i => volume.Inside[i] && soft.PieceOf(i) == first); double before = All();
        string Carry(int i) { var a = Middle(soft.PieceOf(i)); said = null; var grate = new Vector3(.42f, scene.BoardTop + .03f, 0); Go([soft.At(volume.Inside.Select((b, n) => (b, n)).Where(p => p.b && soft.PieceOf(p.n) == soft.PieceOf(i)).MinBy(p => Vector3.DistanceSquared(soft.At(p.n), a)).n), a + new Vector3(0, .12f, 0), grate + new Vector3(0, .10f, 0), grate], 130); string words = said?.Words ?? ""; Still(260); return words; }
        bool Lies(int i) { var m = Middle(soft.PieceOf(i)); return m.X is > -.27f and < .27f && MathF.Abs(m.Z) < .25f && m.Y > scene.BoardTop && soft.PieceOf(i) != soft.PieceOf(bone); }
        int large = LegChecks.Skin(volume, surface, 2, new(-.02f, .05f, .02f)); for (int go = 0; go < 3 && soft.PieceOf(large) == soft.PieceOf(bone); go++) { var a = On(soft.At(large)); Drag([a, a + new Vector2(-.02f, -.16f), a + new Vector2(-.10f, -.30f)], 240, 20); Still(60); } Shot("o-1-large");
        Say($"a second muscle is off by hand: {Weight(large):F0} g beside {Weight(small):F0} g", soft.PieceOf(large) != soft.PieceOf(bone) && soft.PieceOf(large) != soft.PieceOf(small));
        string big = Carry(large); Shot("o-2-back"); bool heavy = Weight(large) > MeatSpit.Heaviest; Say($"{Weight(large):F0} g over the fire: \"{big}\", loaded {scene.Spit!.Loaded}, back on the board {Lies(large)}", heavy ? big.Contains("大きすぎ") && !scene.Spit.Loaded && Lies(large) : scene.Spit.Loaded);
        if (byHand)
        {
            // From the bare side round the leg, so that the point does not meet the small one on its way.
            var own = scene.Spit; var stock = On(own.At - Vector3.UnitX * .17f); var there = Middle(soft.PieceOf(large)) with { Y = scene.BoardTop + .02f }; said = null; To(PointerEventKind.Down, stock); Frame(); bool taken = own.Now == MeatSpit.Hold.Hand; var way = new[] { stock, On(new(.24f, scene.BoardTop + .02f, .20f)), On(new(.24f, scene.BoardTop + .02f, -.21f)), On(there + new Vector3(.24f, 0, -.03f)) };
            for (int leg = 1; leg < way.Length; leg++) for (int n = 1; n <= 70; n++) { To(PointerEventKind.Move, Vector2.Lerp(way[leg - 1], way[leg], Smooth(n / 70f))); Frame(); } for (int n = 0; n < 160 && !own.Refused && own.Now == MeatSpit.Hold.Hand; n++) { To(PointerEventKind.Move, On(there + new Vector3(.24f - n * .0015f, 0, -.03f))); Frame(); }
            Still(10); string during = night!.Hint; Shot("o-2-stick"); To(PointerEventKind.Up, pointed); Frame(); string no = said?.Words ?? ""; Still(120);
            Say($"the stick at the large one: taken {taken}, \"{no}\", then {own.Now}, nothing on it {!own.Loaded}", taken && no.Contains("大きすぎ") && during.Contains("大きすぎ") && own.Now == MeatSpit.Hold.Lying && !own.Loaded); Stab(small);
        }
        if (scene.Spit.Loaded && !byHand) { Click("串から外す"); Still(240); }
        string none = byHand ? "" : Carry(small); bool on = scene.Spit.Loaded && scene.Spit.Carries(soft.PieceOf(small)); if (night!.Near) Click("台を見る"); Still(170); string second = Carry(large); Shot("o-3-second"); Say($"the small one goes on ({on}, \"{none}\"); then the other: \"{second}\", the first stays {scene.Spit.Carries(soft.PieceOf(small))}, back on the board {Lies(large)}", on && second.Contains(scene.Spits.Length > 1 ? "大きすぎ" : "もう肉が") /* the other stick is free, so its weight is what keeps it off */ && scene.Spit.Carries(soft.PieceOf(small)) && Lies(large));
        bool off = Click(byHand ? "棒から外す" : "串から外す"); Still(260); Say($"taken off: {off}, both on the board {Lies(small)} {Lies(large)}", off && !scene.Spit.Loaded && Lies(small) && Lies(large));
        // Cut a scrap from the end of the small one, straight across.
        var m = Middle(soft.PieceOf(small)); Vector3 tip = default; for (int i = 0; i < volume.Inside.Length; i += 5) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(small)) { var d = soft.At(i) - m; if (d.LengthSquared() > tip.LengthSquared()) tip = d; } var far = tip.Length(); var along = Vector3.Normalize(tip with { Y = 0 }); var wide = new Vector3(-along.Z, 0, along.X);
        var strokes = from end in new[] { 1f, -1f } from side in new[] { 1f, -1f } from w in new[] { .07f, .055f, .085f } select (Start: m + along * end * (far - .020f) + wide * side * w, Stop: m + along * end * (far - .020f) - wide * side * .07f); // the knife is set down on bare rock, not on the hide or the stick
        bool Bare(Vector3 p) { var (eye, way) = scene.Ray(On(p)); return Under(On(p)).Kind == What.Nothing && scene.Spit?.Under(eye, way) is null; } var stroke = strokes.FirstOrDefault(x => Bare(x.Start), strokes.First()); Go([stroke.Start, stroke.Stop], 60); Still(60); Shot("o-4-scrap"); int scrap = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && Vector3.Distance(soft.At(i), m) > .02f && soft.PieceOf(i) != soft.PieceOf(bone) && soft.PieceOf(i) != soft.PieceOf(large)).GroupBy(soft.PieceOf).Where(g => g.Count() > 200).Select(g => g.First()).MinBy(Weight);
        small = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) != soft.PieceOf(bone) && soft.PieceOf(i) != soft.PieceOf(large) && soft.PieceOf(i) != soft.PieceOf(scrap)).GroupBy(soft.PieceOf).MaxBy(g => g.Count())!.First(); /* its first grain may be in the scrap */
        double light = Weight(scrap); string little = Carry(scrap); Say($"a scrap of {light:F0} g: \"{little}\", loaded {scene.Spit.Loaded}, back on the board {Lies(scrap)}", light < MeatSpit.Lightest ? little.Contains("小さすぎ") && !scene.Spit.Loaded && Lies(scrap) : scene.Spit.Loaded);
        // Let go beside the rock, on the ground.
        { var p = Middle(soft.PieceOf(small)); said = null; Go([p, p + new Vector3(0, .12f, 0), new(.05f, scene.BoardTop + .10f, .42f)], 110); var let = Middle(soft.PieceOf(small)); bool fell = false; int gone = 0; string call = ""; for (int n = 0; n < 420; n++) { Frame(); fell |= Middle(soft.PieceOf(small)).Y < scene.BoardTop - .02f; if (!Lies(small)) gone++; if (said is { } w) call = w.Words; } Shot("o-5-picked"); Say($"let go beside the rock, its middle {(let.Z - soft.BoardHalf.Y) * 1000:F0} mm outside the edge: fell {fell}, off the rock for {gone / 60f:F1} s, \"{call}\", back on the board {Lies(small)}", (fell || gone > 20) && call.Contains("拾い") && Lies(small)); }
        // The advice for a lump too large must work: one stroke straight across, then the half goes on.
        { var c = Middle(soft.PieceOf(large)); Vector3 end = default; for (int i = 0; i < volume.Inside.Length; i += 5) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(large)) { var d = (soft.At(i) - c) with { Y = 0 }; if (d.LengthSquared() > end.LengthSquared()) end = d; } end = Vector3.Normalize(end); var cross = new Vector3(-end.Z, 0, end.X); double whole = Weight(large); float side = new[] { .10f, -.10f, .13f, -.13f }.FirstOrDefault(w => Under(On(c + cross * w)).Kind == What.Nothing); /* the knife is set down on bare rock */ Go([c + cross * side, c - cross * side], 70); Still(60); Shot("o-6-halved"); double half = Weight(large); string goes = Carry(large); Shot("o-7-half"); Say($"cut across, {whole:F0} g becomes {half:F0} g and goes on: {scene.Spit.Loaded}, \"{goes}\"", half < .8 * whole && (byHand ? goes.Contains("木の棒に刺そう") && Loose().Any(i => soft.PieceOf(i) == soft.PieceOf(large)) : scene.Spit.Loaded)); }
        Say($"no meat was lost: {All() / before * 100:F1} %, lowest {soft.Measure().Lowest:F3}, inverted {soft.Measure().Inverted}", Math.Abs(All() / before - 1) < .001 && soft.Measure().Inverted == 0); File.WriteAllText(Path.Combine(output!, "night.txt"), report.ToString());
    }

    if (args.Contains("--gpu"))
    {
        // Only what the pictures cost the GPU: the burning fire from close by and the rock from above, with raw meat.
        scene.Fire!.Strength = 1; for (int n = 0; n < 90; n++) Live(); foreach (var (name, yaw, pitch, far, to) in new[] { ("near", .09f, .15f, .42f, new Vector3(.437f, -.045f, 0)), ("board", .10f, .85f, .66f, new(-.005f, -.01f, .01f)) }) { Look(yaw, pitch, far, to); scene.Move(); timed = true; Gpu(name); Gpu(name); timed = false; Draw(true); Png(Path.Combine(output!, name + ".png"), Taken(), 1920, 1080); } return true;
    }
    if (args.Contains("--hand")) { ByHand(); return true; }
    Still(movie ? 150 : 120); Shot("1-title"); Say($"it waits for a click: {night!.Now}", night.Now == MeatNight.Aim.Title && night.Time == 0); Steer(hand, PointerEventKind.Down, PointerButton.Primary, new(.5f, .5f)); Steer(hand, PointerEventKind.Up, PointerButton.Primary, new(.5f, .5f)); Still(90);
    Say($"then the fire comes first: {night.Now}, \"{said?.Words}\"", night.Now == MeatNight.Aim.Fire && night.Lighting); Shot("2-fire");
    if (args.Contains("--hide")) { Click("先に肉をさばく"); Still(170); } // only the hide, before the fire
    else
    {
    if (!movie) { bool there = Click("先に肉をさばく"); Still(170); Shot("3-leg-first"); bool left = night is { Now: MeatNight.Aim.Hide, Lighting: false }; there &= Click("焚き火へ"); Still(170); Say($"clicked words lead to the leg and back to the cold wood: {there}, {left}, {night.Lighting}", there && left && night.Lighting); }
    var k = scene.Kindle!; Steer(hand, PointerEventKind.Down, PointerButton.Primary, new(.5f, .5f)); int saw = 0; while (k.Now == MeatKindle.Step.Drill && saw++ < 1800) { Steer(hand, PointerEventKind.Move, PointerButton.Primary, new(.5f + .15f * MathF.Sin(saw / 60f * 1.4f * MathF.Tau), .5f)); Frame(); } Steer(hand, PointerEventKind.Up, PointerButton.Primary, new(.5f, .5f));
    while (k.Now == MeatKindle.Step.Carry) Frame(); bool kept = !Click("先に肉をさばく") && night.Lighting; bool held = false; int blow = 0; while (k.Now == MeatKindle.Step.Blow && blow++ < 1800) { if (!held && k.Air > .95f) { Steer(hand, PointerEventKind.Down, PointerButton.Primary, new(.5f, .5f)); held = true; } else if (held && k.Air < .1f) { Steer(hand, PointerEventKind.Up, PointerButton.Primary, new(.5f, .5f)); held = false; } Frame(); } if (held) Steer(hand, PointerEventKind.Up, PointerButton.Primary, new(.5f, .5f));
    int waited = 0; while (night.Lighting && waited < 1800) { Frame(); waited++; if (waited == 330) Shot("3-caught"); } float young = scene.Fire!.Strength; Still(170); Say($"the wood takes the flame, a live ember was not left alone: {kept}; the hands are free after {waited / 60f:F1} s, fire {young:F2}; next: {night.Now}, \"{night.Hint}\"", night is { Lit: true, Now: MeatNight.Aim.Hide } && kept && waited < 7 * 60 && young < .5f); Shot("4-hide");
    for (int n = 0; k.Active && n < 1200; n++) { Frame(); if (n == 200) Shot("4-grows"); } Say($"it grows by itself meanwhile: fire {scene.Fire.Strength:F2}, {night.Now}", !k.Active && scene.Fire.Strength == 1 && night.Now == MeatNight.Aim.Hide);

    }
    { bool rolls = Click("脚を裏返す") && turning is not null; for (int n = 0; turning is not null && n < 600; n++) Frame(); bool under = turning is null; Click("脚を裏返す"); for (int n = 0; turning is not null && n < 600; n++) Frame(); Still(60); Say($"clicked words roll the leg over and back: {rolls}, {under}", rolls && under && turning is null); }
    // One stroke from outside opens the hide; then each half is only pinched at the cut and pulled.
    Go([new(.23f, .02f, -.004f), new(.18f, .03f, -.004f), new(.06f, .05f, -.004f), new(-.06f, .045f, -.004f), new(-.15f, .012f, -.004f), new(-.25f, -.03f, .01f)], 100); Still(40); int sheets = scene.Skin!.Measure().Sheets.Count; Say($"one stroke of the pointer opens the hide: {sheets} sheets, slit {night.Slit}, no meat cut: {volume.CutLinks} links, \"{night.Hint}\"", night.Open && volume.CutLinks == 0 && night.Hint.Contains("つまんで")); Shot("4-cut");
    var pulls = new List<string>(); int half = 1; for (int go = 0; go < 8; go++)
    {
        // As a player would: looks for an edge that can be pinched of hide that still sticks, and draws it over that side.
        Vector2? seen = null; float nearest = 9; for (int i = 0; i < 40; i++) for (int j = 0; j < 40; j++) { var p = new Vector2(.15f + .7f * i / 39, .12f + .7f * j / 39); if (Under(p) is { Kind: What.Hide, Grain: >= 0 } t && scene.Skin.Rests(t.Grain) is { Count: > 3 } left) { float d = Vector2.Distance(p, new(.52f, .42f)); if (d < nearest) (nearest, seen, half) = (d, p, left.Middle.Z > 0 ? 1 : -1); } }
        if (seen is not { } from) break; int free = scene.Skin.Free; var to = from + new Vector2(half * .02f, half > 0 ? .42f : -.40f); to.Y = Math.Clamp(to.Y, .04f, .96f);
        To(PointerEventKind.Move, from); Still(8); if (go == 0) Shot("4-pinch"); To(PointerEventKind.Down, from); bool took = hand.Peeling; for (int n = 1; n <= 260; n++) { To(PointerEventKind.Move, Vector2.Lerp(from, to, Smooth(n / 220f))); Frame(); if (args.Contains("--trace") && n % 26 == 0) Console.WriteLine($"  {half} {go} {n}: {scene.Skin.Trace}"); if (n == 130) Shot($"4-peel-{go}"); } To(PointerEventKind.Up, to); Still(170); pulls.Add($"{(took ? "" : "missed ")}{scene.Skin.Free - free}");
    }
    Still(150); Say($"pulling alone takes the hide off: {scene.Skin.Free} of {scene.Skin.Points} points free, pulls {string.Join(" ", pulls)}, {volume.CutLinks} links of meat cut, {night.Now}, \"{night.Hint}\"", night is { Now: MeatNight.Aim.Meat } && night.Done[1] && volume.CutLinks == 0); Shot("5-meat");
    if (args.Contains("--hide")) return all;
    if (args.Contains("--knife")) cuts = false;
    if (cuts) { timed = args.Contains("--window"); Still(60); rows.Clear(); rolling = movie; }
    int grain = LegChecks.Skin(volume, surface, 4, new(.01f, .03f, .07f)); { var a = On(soft.At(grain)); Drag([a, a + new Vector2(-.02f, .16f), a + new Vector2(-.16f, .20f)], 220, 20); }
    Still(30); string told = said?.Words ?? ""; Shot("6-freed"); Still(150); Say($"a muscle is off: \"{told}\", {night.OffBone:F0} g, {night.Now}, \"{night.Hint}\"", told.Contains("取れた") && night.Now == MeatNight.Aim.Grill);
    if (args.Contains("--knife")) { Knives(soft.PieceOf(grain)); return all; }
    if (args.Contains("--odd")) { Odd(soft.PieceOf(grain)); return all; }
    // A slice for the fire: two strokes across the loose muscle, from the bare board beside it.
    var big = Middle(soft.PieceOf(grain)); Vector3 long1 = default; for (int i = 0; i < volume.Inside.Length; i += 5) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(grain)) { var d = soft.At(i) - big; if (d.LengthSquared() > long1.LengthSquared()) long1 = d; } long1 = Vector3.Normalize(long1 with { Y = 0 }); var across = new Vector3(-long1.Z, 0, long1.X);
    if (scene.Spit is null || cuts) foreach (float x in cuts ? new[] { .030f, .010f, -.010f, -.030f } : [.010f, -.010f]) { float far = cuts ? .08f : .06f; Go([big + long1 * x + across * far, big + long1 * x - across * far], cuts ? 90 : 50); Still(30); } Shot("6-cut");
    if (cuts) { Say($"cut {soft.Pieces.Count} pieces, {volume.CutLinks} links, inverted {soft.Measure().Inverted}, {soft.Fingerprint()}", soft.Measure().Inverted == 0); Times(); return all; } // only the knife, to time it
    if (args.Contains("--two")) { Go([big + across * .07f, big - across * .07f], 50); Still(60); }
    int slice = Free(); if (args.Contains("--two")) { int bone = soft.PieceOf(LegChecks.BoneGrain(volume)); slice = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) != bone).GroupBy(soft.PieceOf).Where(g => g.Count() > 5000).MaxBy(g => Middle(g.Key).X)!.First(); /* the half nearer to the fire */ } var at = Middle(soft.PieceOf(slice)); var grill = new Vector3(.42f, scene.BoardTop + .03f, 0); if (MeatScene.Net) { Grid(slice); Times(); File.WriteAllText(Path.Combine(output!, "night.txt"), report.ToString()); return all; } if (byHand) Stab(slice); else Go([at, at + new Vector3(0, .12f, 0), grill + new Vector3(0, .10f, 0), grill], 130); if (args.Contains("--stab")) return all; if (args.Contains("--two")) { Two(slice); Times(); File.WriteAllText(Path.Combine(output!, "night.txt"), report.ToString()); return all; } if (scene.Spit is not null && !byHand) { Still(20); Shot("6-bring"); Still(62); Shot("6-thrust"); Still(40); } Still(60); mark = ""; string first = night.Hint; bool turned = false; int fried = 0; string flip = "";
    if (scene.Spit is { ByHand: true } stock)
    {
        // Nothing but drags across the meat; a third of a turn, then some seconds of roasting.
        float gone = 0; int drags = 0, own = soft.PieceOf(slice); var trace = new StringBuilder(); int[] marks = [.. Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == own).Where((_, n) => n % 9 == 0)]; double slip = 0; int looks = 0;
        Vector2 Round(int i) { var along = Vector3.Transform(Vector3.UnitX, stock.Lift * Quaternion.CreateFromAxisAngle(Vector3.UnitX, stock.Roll)); var p = Vector3.Transform(soft.At(i) - stock.At, Quaternion.Conjugate(stock.Lift * Quaternion.CreateFromAxisAngle(Vector3.UnitX, stock.Roll))); return new(p.Y, p.Z); } var began = marks.Select(Round).ToArray();
        while (!night.Hint.Contains("食べごろ") && !night.Hint.Contains("よく火") && fried++ < 7200)
        {
            if (fried % 300 == 60) { if (drags == 1) Shot("7-turn"); float was = stock.Roll; var on = On(stock.At); Drag([on, on + new Vector2(.15f, 0)], 40, 20); gone += stock.Roll - was; drags++; }
            if (fried % 600 == 0) { var hot = marks.Select(i => scene.Heat.Peak[i]).Order().ToArray(); trace.Append($" {hot[hot.Length / 4]:F0}"); Shot($"7-roast-{fried / 600}"); } Frame();
        }
        for (int n = 0; n < marks.Length; n++) if (began[n].Length() is > .008f and < .016f) { var p = Round(marks[n]); slip += MathF.Abs(MathF.IEEERemainder(MathF.Atan2(p.Y, p.X) - MathF.Atan2(began[n].Y, began[n].X), MathF.Tau)); looks++; } slip /= Math.Max(1, looks);
        Say($"it turns with the stick: {slip * 57.3:F0} degrees behind after {gone / MathF.Tau:F1} turns", looks > 20 && slip < .35); { var outer = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slice) && Enumerable.Range(0, 3).Any(x => !volume.Linked(i, x) || !volume.Linked(i - volume.Step(x), x))).ToArray(); var warm = marks.Select(i => scene.Heat.Peak[i]).Order().ToArray(); Console.WriteLine($"  {stock.Far * 100:F0} cm: {fried / 60f:F0} s, mean browning {outer.Average(i => scene.Heat.Brown[i]):F2}, black {100.0 * outer.Count(i => scene.Heat.Brown[i] > 2.6f) / outer.Length:F0} %, inside coldest tenth {warm[warm.Length / 10]:F0}, middle {warm[warm.Length / 2]:F0}, hottest tenth {warm[warm.Length * 9 / 10]:F0}"); } Say($"after {fried / 60f:F0} s and {drags} pulls \"{night.Hint}\"; coolest quarter every 10 s:{trace}, {scene.Juice.Fallen} drops into the fire", fried < 7200 && gone > 1.5f * drags && night.Now == MeatNight.Aim.Eat); turned = true;
    }
    else if (scene.Spit is { } spit)
    {
        // As a player would: a pull downwards turns the meat a third of the way round, then it is left to roast for some seconds.
        int[] marks = [.. Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slice) && MathF.Abs(soft.At(i).X - spit.Rest.X) < .004f && new Vector2(soft.At(i).Y - spit.Rest.Y, soft.At(i).Z - spit.Rest.Z).Length() is > .012f and < .016f)]; float Round(int i) { var p = soft.At(i) - spit.Rest; return MathF.Atan2(p.Z, p.Y); } float[] began = [.. marks.Select(Round)]; float rolled = spit.Roll;
        float gone = 0; bool carried = spit.Carries(soft.PieceOf(slice)); int quarter = 0; var trace = new StringBuilder(); if (!carried) fried = 7200;
        while (!night.Hint.Contains("食べごろ") && !night.Hint.Contains("よく火") && fried++ < 7200)
        {
            if (fried % 300 == 60) { if (quarter == 1) Shot("7-turn"); float was = spit.Roll; Drag([new(.72f, .40f), new(.72f, .70f)], 40, 20); gone += spit.Roll - was; quarter++; }
            if (args.Contains("--drops") && fried == 560) { for (int n = 0; n < 48; n++) { Frame(); Shot($"drop-{n:D2}"); } return all; } // one picture for every step, to see how drops grow, part and fall
            if (fried % 600 == 0) { var hot = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slice)).Select(i => scene.Heat.Peak[i]).Order().ToArray(); trace.Append($" {hot[hot.Length / 4]:F0}"); if (hot.Length > 0) Shot($"7-roast-{fried / 600}"); }
            Frame();
        }
        float slip = marks.Length == 0 ? 9 : marks.Select((m, n) => MathF.Abs(MathF.IEEERemainder(Round(m) - began[n] - (spit.Roll - rolled), MathF.Tau))).Average(); Say($"it turns with the stick: {marks.Length} grains are {slip * 57.3f:F1} degrees behind after {gone / MathF.Tau:F1} turns", slip < .25f);
        Say($"on the stick: {carried}, \"{first}\", turned {gone / MathF.Tau:F1} times in {quarter} pulls, after {fried / 60f:F0} s \"{night.Hint}\"; coolest quarter every 10 s:{trace}, {scene.Juice.Fallen} drops", carried && gone > 1.5f * quarter && fried < 7200 && night.Now == MeatNight.Aim.Eat); turned = true;
    }
    else {
    while (!night.Hint.Contains("食べごろ") && !night.Hint.Contains("よく火") && fried++ < 3600) { if (night.Hint.Contains("裏返す") && turning is null && !turned) { flip = night.Hint; Shot("7-turn"); Tap(On(Middle(soft.PieceOf(slice)))); turned = turning is not null; if (close) To(PointerEventKind.Move, new(.86f, .60f)); } Frame(); }
    Say($"on the grill: \"{first}\", then \"{flip}\" (turned {turned}), after {fried / 60f:F0} s \"{night.Hint}\"", turned && fried < 3600 && night.Now == MeatNight.Aim.Eat); }
    Shot("8-ready"); if (!movie) { bool near = night.Near; float beside = scene.Distance; bool away = Click("台を見る"); Still(170); float far = scene.Distance; away &= Click("火に寄る"); Still(170); Say($"the eye goes close to the fire, to the board and back by clicks: {near}, {beside:F2}, {far:F2}, {scene.Distance:F2} m, {scene.Juice.Count} drops", near && away && beside < (byHand ? .56f : .45f) && far > .9f && scene.Distance < (byHand ? .56f : .45f)); } bool early = Buttons().Any(b => b.Text == "ごちそうさま"); var cores = new List<string>(); var peaks = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slice)).Select(i => scene.Heat.Peak[i]).Order().ToArray(); Console.WriteLine($"  lattice {volume.Nx} {volume.Ny} {volume.Nz}, coldest quarter of the slice {peaks.Take(peaks.Length / 4).Average():F1}");
    if (byHand && !args.Contains("--bite")) return Laid();
    int[] whole = [.. Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slice))];
    for (int b = 0; b < (close ? 1 : 3); b++) { if (whole.Where(i => volume.Inside[i]).GroupBy(soft.PieceOf).MaxBy(g => g.Count()) is not { } left) break; slice = left.First(); int from = night.Bites; if (meal.Active) Tap(new(.5f, .5f)); else if (scene.Spit is not null) { if (b == 0) Shot("9-near"); Tap(On(Middle(soft.PieceOf(slice)))); } else { var a = On(Middle(soft.PieceOf(slice))); To(PointerEventKind.Down, a); for (int n = 1; n <= 50; n++) { To(PointerEventKind.Move, Vector2.Lerp(a, new(.5f, .93f), n / 50f)); Frame(); } if (b == 0) Shot("9-near"); To(PointerEventKind.Up, new(.5f, .93f)); } for (int n = 0; n < 160 && night.Bites == from; n++) Frame(); Still(60); if (b == 0) Shot("9-bite"); cores.Add($"{meal.Last?.Core:F0}"); } for (int n = 0; n < 600 && meal.Active; n++) Frame(); Still(40);
    if (close) return all;
    Say($"{night.Bites} bites at {string.Join(" ", cores)} degrees, {night.Eaten:F0} g, no dish before the first bite: {!early}; \"{night.Hint}\"", night.Bites >= 2 && !early && night.Done.All(d => d)); if (scene.Spit is { } emptied) { bool full = emptied.Loaded, plate = Click("皿に盛る"), asked = plate || Click(byHand ? "棒から外す" : "串から外す"); Still(240); var lies = Middle(soft.PieceOf(slice)); Shot("9-off"); Say($"taken off the stick, the rest lies on the {(plate ? "plate" : "board")}: {full}, {asked}, {lies.X:F2} {lies.Z:F2}, {(lies.Y - scene.BoardTop) * 1000:F0} mm high", full && asked && !emptied.Loaded && !emptied.Busy && (plate ? scene.Dish!.Over(lies, -.04f) && lies.Y > scene.Dish.Floor && lies.Y < scene.Dish.Floor + .05f : lies.X < .27f && lies.Y > scene.BoardTop && lies.Y < scene.BoardTop + .05f)); } bool over = Click("ごちそうさま") && night.Result is not null; said = null; Still(movie ? 330 : 240); Shot("10-dish"); var dish = night.Result; Steer(hand, PointerEventKind.Down, PointerButton.Primary, new(.4f, .5f)); Steer(hand, PointerEventKind.Up, PointerButton.Primary, new(.4f, .5f));
    Say($"the dish: {dish?.Dish}, {dish?.Stars} stars, {string.Join(", ", dish?.Lines.Select(l => l.Name + " " + l.Value) ?? [])}, \"{dish?.Words}\", \"{dish?.Why}\"; the pointer rests: {!soft.Holding}", over && dish is not null && !soft.Holding); Say($"the eye turns gently: at most {jump * 57.3f:F0} and {tilt * 57.3f:F0} degrees a second", jump * 57.3f < 60 && tilt * 57.3f < 60);
    Booked(); Click("もう一度"); Still(120); Shot("12-again"); Still(30); Say($"another evening starts cold: {night.Now}, fire {scene.Fire!.Strength:F2}, {soft.Pieces.Count} lump", night.Now == MeatNight.Aim.Title && scene.Fire.Strength == 0 && !night.Lit && soft.Pieces.Count == 1); Times(); File.WriteAllText(Path.Combine(output!, "night.txt"), report.ToString()); return all;
    // The dish stands in the book, on the disk too; the book opens, turns its leaves and closes, and the evening behind it stays.
    void Booked()
    {
        var kept = new MeatBook(Path.Combine(output!, "book")); var page = written; bool opened = Click("記録帳") && reading; Still(20); Shot("11-book"); Tap(new(.5f, .5f)); bool stays = reading && night!.Now == MeatNight.Aim.Plate; opened &= Click("閉じる") && !reading;
        Say($"the dish is written down: {page?.Dish}, {page?.Stars} stars, parts {string.Join(" ", page?.Parts ?? [])}, {string.Join(" ", page?.Doneness ?? [])}, {page?.Core:F0} degrees, {page?.Grams:F0} g, thin {page?.Thin}, salt \"{page?.Salt}\", photograph {page?.Photo.Length > 0}; opens and closes {opened}, a click beside does nothing {stays}; next \"{book!.Goal.Text}\"", page is not null && kept.Pages.Count == 1 && kept.Pages[0].Dish == page.Dish && page.Stars == night!.Result!.Stars && (kept.Photo(kept.Pages[0]) is not null) == (night.Result.Photo is not null) && opened && stays && book.Trouble.Length == 0);
        // A book of ten evenings, to see it full.
        var own = book; var full = new MeatBook(Path.Combine(output!, "full")); string[] parts = [.. MeatBook.AllParts]; for (int n = 0; n < 10; n++) full.Add(page! with { When = page.When.AddDays(n - 10), Stars = n % 4, Parts = [parts[n % 5]], Dish = "ミディアムレアの" + parts[n % 5], Thin = n % 3 == 0, Salt = n % 2 == 0 ? "ちょうどいい" : "足りない" }, n == 4 ? null : night!.Result!.Photo);
        book = full; Click("記録帳"); Still(5); Shot("11-full"); bool turned = Click("前の皿") && leaf == 1; Still(5); Shot("11-leaf"); turned &= !Click("前の皿") && Click("新しい皿") && leaf == 0 && Click("閉じる"); book = own; Say($"ten dishes on two leaves: {turned}", turned);
    }
    // From the fire to the wooden plate: rest, cut, lay out, salt, look, eat.
    bool Laid()
    {
        laying = true; var plate = scene.Dish!; double before = volume.GrainCount; int swept = soft.Swept; int fire = soft.PieceOf(slice); bool asked = Click("皿に盛る"); Still(150); Shot("9a-laid"); var m = Middle(soft.PieceOf(slice)); float hot = scene.Heat.Rested; Say($"laid on the wooden plate: {asked}, {Vector2.Distance(new(m.X, m.Z), plate.Middle) * 1000:F0} mm off its middle, {(m.Y - plate.Floor) * 1000:F0} mm above its floor, on it {night!.OnDish}, seen there {night.Serving}, \"{night.Hint}\"", asked && plate.Over(m, -.06f) && m.Y > plate.Floor && m.Y < plate.Floor + .05f && night.OnDish == 1 && night.Serving && !scene.Spit!.Loaded);
        float top = scene.Heat.Peak.Where((_, i) => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slice)).Order().ElementAt(200); Still(20 * 60); float after = scene.Heat.Peak.Where((_, i) => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slice)).Order().ElementAt(200); Say($"it rests: {hot:F2} to {scene.Heat.Rested:F2}, its coolest core from {top:F1} to {after:F1} degrees, \"{night.Hint}\"", scene.Heat.Rested > .99f && after >= top && after - top < 6); Shot("9b-rested");
        // Slices across the roast, from the free wood in front of it to behind it.
        var own = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slice)).ToArray(); m = Middle(soft.PieceOf(slice)); float xx = 0, xz = 0, zz = 0; foreach (int i in own) { var p = soft.At(i) - m; xx += p.X * p.X; xz += p.X * p.Z; zz += p.Z * p.Z; } float turn = .5f * MathF.Atan2(2 * xz, xx - zz); var along = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn)); var across = new Vector3(-along.Z, 0, along.X); if (across.Z < 0) across = -across; float juice = (float)scene.Juice.Dish!.Grams;
        var rest = On((Lying().A + Lying().B) / 2); Tap(rest); bool armed = night.Armed; for (int c = 0; c < 4; c++) { var at = m + along * (c < 2 ? .066f - c * .011f : .055f - (c - 1) * .024f); Go([at + across * .062f, at - across * .062f], 50); Still(45); if (c == 0) Shot("9c-first"); } Tap(rest); Say($"the knife beside the plate: taken {armed}, laid down {!night.Armed}", armed && !night.Armed); Still(120); Shot("9d-cut"); int many = night.OnDish; Say($"cut on the plate: {many} pieces, juice in the hollow {juice:F2} to {scene.Juice.Dish.Grams:F2} g, \"{night.Hint}\"", many >= 4 && scene.Juice.Dish.Grams > juice);
        // One slice is taken up and leant against the others.
        int[] Slices() => [.. Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && plate.Over(soft.At(i), .03f) && soft.At(i).Y < scene.BoardTop + .03f && soft.At(i).Z > .3f).GroupBy(soft.PieceOf).Where(g => g.Count() > 300).OrderBy(g => g.Count()).Select(g => g.First())];
        int one = Slices().OrderByDescending(i => Vector3.Dot(Middle(soft.PieceOf(i)), along)).First(); var from = Middle(soft.PieceOf(one)); var grip = soft.At(own.Where(i => soft.PieceOf(i) == soft.PieceOf(one)).MaxBy(i => soft.At(i).Y)); Go([grip, grip + new Vector3(0, .04f, 0), new Vector3(plate.Middle.X + .01f, grip.Y + .03f, plate.Middle.Y + .055f), new Vector3(plate.Middle.X + .01f, grip.Y, plate.Middle.Y + .055f)], 110); Still(90); var to = Middle(soft.PieceOf(one)); Shot("9e-moved"); Say($"one piece is laid elsewhere: moved {Vector3.Distance(from, to) * 1000:F0} mm, still on the plate {plate.Over(to)}, asked to eat meanwhile {mouth}", !mouth && night.Bites == 0 && Vector3.Distance(from, to) > .015f && plate.Over(to, .01f));
        // Salt from the heap, strewn to and fro.
        var heap = plate.Heap; var c0 = new Vector3(plate.Middle.X, plate.Floor + .03f, plate.Middle.Y); To(PointerEventKind.Down, On(heap)); Frame(); bool pinch = hand.Salting; for (int n = 1; n <= 300; n++) { float t = n / 300f; To(PointerEventKind.Move, Vector2.Lerp(On(heap), On(c0 + new Vector3(MathF.Sin(t * 22) * .06f, 0, MathF.Cos(t * 9) * .035f)), Math.Min(1, t * 6))); Frame(); if (n == 120) Shot("9f-salting"); } To(PointerEventKind.Up, pointed); Still(60); Shot("9g-salted"); Say($"salt: taken {pinch}, {plate.Strewn} grains, {plate.OnMeat} on the meat, {night.Salted:F2} g on 100 g, \"{night.Hint}\"", pinch && plate.OnMeat > 40 && night.Hint.Contains("いただきます"));
        bool ready = Click("いただきます"); Still(150); Shot("9h-served"); double left = volume.GrainCount; Say($"it is served: {ready}, {night.Tasting}, {night.OnDish} pieces, {before - left} grains less, {soft.Swept - swept} of them crumbs, inverted {soft.Measure().Inverted}", ready && night.Tasting && before - left == soft.Swept - swept && soft.Measure().Inverted == 0);
        var fibres = new List<float>(); cores.Clear(); for (int b = 0; b < 3; b++) { var food = Slices(); if (food.Length == 0) break; int from1 = night.Bites; if (meal.Active) { for (int n = 0; n < 600 && meal.Active; n++) Frame(); food = Slices(); if (food.Length == 0) break; } Tap(On(Middle(soft.PieceOf(food[0])))); for (int n = 0; n < 160 && night.Bites == from1; n++) Frame(); Still(50); if (b == 0) Shot("9i-bite"); if (night.Bites > from1) fibres.Add(meal.Last!.Value.Fibre); if (night.Bites > from1) cores.Add($"{meal.Last?.Core:F0}/{meal.Last?.Grams:F0}g/salt {meal.Last?.Salt:F2}/fibre {meal.Last?.Fibre:F0}/{meal.Last?.Stars}*"); } for (int n = 0; n < 600 && meal.Active; n++) Frame(); Still(40); Shot("9j-left"); Say($"eaten from the plate: {night.Bites} bites at {string.Join(" ", cores)} degrees, {night.Eaten:F0} g, {night.OnDish} pieces left", night.Bites >= 3 && night.Done.All(d => d) && fibres.Min() < Taste.Short && fibres.Max() > Taste.Short /* thin and thick, whichever the click met first */);
        bool back = Click("台を見る"); Still(170); Shot("9k-board"); back &= !night.Serving && Click("皿を見る"); Still(170); Say($"clicks lead to the rock and back to the plate: {back}, {night.Serving}", back && night.Serving);
        bool over = Click("ごちそうさま") && night.Result is not null; said = null; Still(240); Shot("10-dish"); var dish = night.Result; Say($"the dish: {dish?.Dish}, {dish?.Stars} stars, {string.Join(", ", dish?.Lines.Select(l => l.Name + " " + l.Value) ?? [])}, \"{dish?.Words}\", \"{dish?.Why}\"", over && dish is { Photo: not null, Lines.Count: 6 }); Say($"the eye turns gently: at most {jump * 57.3f:F0} and {tilt * 57.3f:F0} degrees a second", jump * 57.3f < 60 && tilt * 57.3f < 60);
        Booked(); Click("もう一度"); Still(120); Shot("12-again"); Still(30); Say($"another evening starts cold: {night.Now}, fire {scene.Fire!.Strength:F2}, {soft.Pieces.Count} lump, plate empty {!scene.Dish!.Out}", night.Now == MeatNight.Aim.Title && scene.Fire.Strength == 0 && !night.Lit && soft.Pieces.Count == 1 && !scene.Dish.Out); Times(); File.WriteAllText(Path.Combine(output!, "night.txt"), report.ToString()); return all;
    }
}
// The leg with the pointer alone: bone is no food, the knife along the bone frees a lump, a slice of it cooks and is eaten.
bool Bone()
{
    var hand = new Hand(); bool all = true; var report = new StringBuilder(); int frames = 0; var clock = Stopwatch.StartNew(); Look(.0f, 1.42f, .70f, new(0, -.01f, -.02f)); Rest(40); scene.Move();
    void Frame() { Finish(hand); Serve(); soft.Braced = hand.Peeling; if (soft.Part() > 0) scene.Refresh(); if (frames++ % 8 == 0) { scene.Move(); window.PumpEvents(); presenter.Present(scene.Frame(tick, Shown()) with { Overlay = Spoken() }); } tick++; Live(); }
    void Still(int n) { while (n-- > 0) Frame(); }
    void Shot(string name) { scene.Move(); presenter.Present(scene.Frame(tick, Shown()) with { Overlay = Spoken() }, true); Png(Path.Combine(output!, name + ".png"), Taken(), 1920, 1080); }
    void Say(string what, bool ok) { all &= ok; string line = $"{(ok ? "ok  " : "FAIL")} {what}"; report.AppendLine(line); Console.WriteLine($"{line} [{clock.Elapsed.TotalSeconds:F0} s]"); }
    Vector2 On(Vector3 p) { var c = Vector4.Transform(new Vector4(p, 1), scene.Camera().ViewProjection); return new(c.X / c.W * .5f + .5f, c.Y / c.W * .5f + .5f); }
    void Go(PointerButton button, Vector3[] way, int steps, bool release = true, string? shot = null) { Pointer(hand, PointerEventKind.Down, button, On(way[0])); Frame(); for (int n = 1; n <= steps; n++) { float t = n / (float)steps * (way.Length - 1); int k = Math.Min((int)t, way.Length - 2); Pointer(hand, PointerEventKind.Move, button, On(Vector3.Lerp(way[k], way[k + 1], t - k))); Frame(); if (shot is not null && n == steps / 2) Shot(shot); } if (release) Pointer(hand, PointerEventKind.Up, button, On(way[^1])); }
    int CutBone() { int n = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && volume.IsBone(i)) for (int axis = 0; axis < 3; axis++) if (volume.IsBone(i + volume.Step(axis)) && !volume.Linked(i, axis)) n++; return n; }
    int[] Lump(int piece) => Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == piece).ToArray(); Vector3 Middle(int[] lump) { Vector3 m = default; int left = 0; foreach (int i in lump) if (soft.PieceOf(i) >= 0) { m += soft.At(i); left++; } return m / Math.Max(1, left); } /* crumbs too small to keep are gone */
    hand.Last = On(new(.03f, .03f, 0)); Eat(hand); Say($"meat on the bone is not eaten: \"{said?.Words}\"", !meal.Active && said?.Words.Contains("骨") == true); Shot("1-leg");
    int seams = volume.CutLinks; var hold = soft.At(LegChecks.Skin(volume, surface, 4, new(.01f, .03f, .066f))); Go(PointerButton.Primary, [hold, new(.01f, .06f, .14f), new(.01f, .07f, .17f)], 110, release: false); Shot("2-seam"); int opened = volume.CutLinks - seams; bool held = soft.Holding; Pointer(hand, PointerEventKind.Up, PointerButton.Primary, On(new(.01f, .07f, .17f))); Still(60); Say($"pulling a muscle opens its seam: {opened} links, still held {held}", opened > 300 && held);
    Go(PointerButton.Secondary, [.. LegChecks.Ways[0].Select(q => soft.Bone.ToWorld(new(q.X, 0, q.Y - .005f)))], 90, shot: "3-knife"); Still(80); var pieces = soft.Pieces.Order().ToArray(); Say($"one stroke along the bone frees a lump: {string.Join(" ", soft.Pieces)} grains, bone cut {CutBone()}", soft.Pieces.Count(p => p > 50000) == 2 && CutBone() == 0); Shot("4-freed");
    int bone = soft.PieceOf(LegChecks.BoneGrain(volume)), free = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) != bone).GroupBy(soft.PieceOf).MaxBy(g => g.Count())!.Key; var big = Middle(Lump(free));
    var before = soft.Bone.ToWorld(default); hand.Last = On(soft.Bone.ToWorld(new(.03f, .03f, .02f))); StartTurning(hand); bool started = turning is not null; Still(HeatChecks.Turning + 60); Say($"F rolls the leg: started {started}, the bone's top now points {Vector3.Transform(Vector3.UnitY, soft.Bone.Pose.Turn).Y:F2} up, moved {Vector3.Distance(before, soft.Bone.ToWorld(default)) * 1000:F0} mm", started && turning is null && Vector3.Transform(Vector3.UnitY, soft.Bone.Pose.Turn).Y < .5f); Shot("5-rolled");
    // Two strokes across the loose lump give a slice for the fire.
    int count = soft.Pieces.Count; big = Middle(Lump(soft.PieceOf(Lump(free)[0]))); foreach (float x in new[] { .012f, -.006f }) { Go(PointerButton.Secondary, [new(big.X + x, big.Y, big.Z - .10f), new(big.X + x, big.Y, big.Z + .075f)], 36); Still(30); }
    int boned = soft.PieceOf(LegChecks.BoneGrain(volume)); var slice = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) != boned).GroupBy(soft.PieceOf).Where(g => g.Count() > 4000).OrderBy(g => g.Count()).First().ToArray(); Say($"two strokes across it give a slice of {slice.Length} grains, {count} then {soft.Pieces.Count} lumps", soft.Pieces.Count >= count + 2 && slice.Length < 40000); Shot("6-slice");
    Look(.20f, .75f, .95f, new(.19f, -.03f, -.03f)); scene.Move(); var from = Middle(slice); var plate = new Vector3(.42f, scene.BoardTop + .03f, 0); Go(PointerButton.Primary, [from, from + new Vector3(0, .12f, 0), plate + new Vector3(0, .10f, 0), plate], 110); Still(60); bool on = Middle(slice).X > .29f; speed = 6; Still(420); speed = 1; float hot = slice.Max(i => scene.Heat.Temperature[i]); Say($"it cooks there: on the {(fire ? "grill" : "plate")} {on}, hottest grain {hot:F0} degrees", on && hot > 80); Shot("7-cooking");
    hand.Last = On(Middle(slice)); Eat(hand); bool ate = meal.Active; int whole = slice.Count(i => volume.Inside[i]); Still(200); Shot("8-eaten"); int left = slice.Count(i => volume.Inside[i]); Say($"and is eaten: {whole} then {left} grains, \"{said?.Title} {said?.Words}\"", ate && left < whole); File.WriteAllText(Path.Combine(output!, "drive.txt"), report.ToString()); return all;
}

bool Drive()
{
    if (kindle) return Light(); if (leg) return Bone();
    var hand = new Hand(); bool all = true; var report = new StringBuilder(); Look(.35f, .45f, .60f, default); Rest(40); scene.Move();
    var served = new List<double>(); void Frame() { Finish(hand); bool bites = meal.Due; long from = Stopwatch.GetTimestamp(); Serve(); if (bites) served.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds); scene.Move(); window.PumpEvents(); presenter.Present(scene.Frame(tick++, Shown()) with { Overlay = Spoken() }); Live(); }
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
    // Space: the haunch is too big; the fried slice is bitten twice and put back.
    int big = Enumerable.Range(0, volume.Piece.Length).Where(i => volume.Inside[i]).GroupBy(soft.PieceOf).OrderByDescending(g => g.Count()).First().First(); Look(.35f, .45f, .60f, default); scene.Move(); hand.Last = Screen(soft.Pieces.Count > 0 ? Middle(soft.PieceOf(big)) : default); Eat(hand); Frame(); Say($"the haunch is refused: \"{said?.Words}\"", !meal.Active && said?.Words.StartsWith("大きすぎる") == true);
    Look(.30f, .55f, .60f, new(.34f, -.03f, 0)); scene.Move(); lump = [.. lump.Where(i => volume.Inside[i])]; int all0 = lump.Length; hand.Last = Screen(Middle(soft.PieceOf(lump[0]))); Eat(hand); int waits = 0; while (meal.Bites < 1 && waits++ < 120) Frame(); int left1 = lump.Count(i => volume.Inside[i]); for (int n = 0; n < 70; n++) Frame(); Say($"Space bites: {all0} grains, {left1} left, \"{said?.Title}\" {meal.Last?.Core:F0} degrees, {meal.Last?.Grams:F0} g", meal.Bites == 1 && left1 < all0 && meal.Active); Picture("7-bitten");
    Eat(hand); waits = 0; while (meal.Active && waits++ < 500) Frame(); for (int n = 0; n < 60; n++) Frame(); int left2 = lump.Count(i => volume.Inside[i]); var rest = soft.Measure(); Say($"again, and it is put back: {left2} left after {meal.Bites} bites, inverted cells {rest.Inverted}, fastest {rest.Fastest * 1000:F0} mm/s; a bite took {string.Join(" and ", served.Select(s => s.ToString("F1")))} ms", meal.Bites == 2 && left2 < left1 && !soft.Holding && rest.Inverted == 0); Picture("8-put-back");
    Vector3 Middle(int piece) { Vector3 sum = default; int count = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == piece) { sum += soft.At(i); count++; } return sum / Math.Max(1, count); }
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

}
}

/// <summary>What the pointer is doing.</summary>
internal enum What { Nothing, Covered, Hide, Meat }
/// <summary>What lies under the pointer, the grain of the meat or the number of the sheet, and how far from there fingers may look for an edge of the hide.</summary>
internal readonly record struct Touch(What Kind, Vector3 At, int Grain, float Reach);
internal sealed class Hand
{
    /// <summary>Where the pointer took hold of the bow, or nothing.</summary>
    public float? Rubbing;
    /// <summary>How deep the blade goes, metres. The first cuts only the silverskin. The last one goes right through. Reach -1 lays the blade flat under the sheet.</summary>
    public static readonly float[] Reaches = [.0015f, .005f, .010f, .020f, .040f, float.PositiveInfinity]; public int Reach = Reaches.Length - 1; public float Skin;
    public Vector3? Slid; public bool Peeling, Holding, Looking, Cutting, Rolling, Staking, Shifting, Salting, Lining, Waits; public Vector2 Sown, Grip; public (MeatVolumePrototype.MeatLarder.Thing? Thing, int Grain) Thought; public float Pinch; public MeatVolumePrototype.MeatLarder.Thing? Thing; public bool Pot;
    /// <summary>One button: where and when the press began, whether it stayed there, what grain it took and where that was, and a blade that met nothing yet.</summary>
    public double[] Blade = new double[3]; // what the last move took: hide, meat, faces
    public Vector2 Began; public int BeganAt, Grain = -1; public bool Still, Unmet, Spent; public Vector3 From; public Vector2? Prior, Onset;
    public void Clear() { Peeling = Holding = Looking = Cutting = Unmet = Rolling = Staking = Shifting = Salting = Lining = false; if (Thing is { } t) t.Held = false; Thing = null; Pot = false; Rubbing = null; Next = null; Onset = null; Edge = null; Slid = null; Lifted = null; Grain = -1; }
     public float Depth; public Vector2 Last; public Vector2? Next; public (Vector3 A, Vector3 B)? Edge; public (Vector2 At, (Vector3 A, Vector3 B) Edge, float Skin, int Reach, Vector3 Eye, Vector3 Target)? Lifted;
}
