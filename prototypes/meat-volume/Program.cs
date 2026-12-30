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
#if WEB
    /// <summary>One round of the game: one picture. False when the stage is left.</summary>
    public static Func<bool>? Once;
#endif
public static int Run(string[] args)
{
// MeatVolume check [report.txt] | soft [report.txt] [--quick] | pace | shot <new folder> | bench <new folder> [--hidden] [--serial] [--old] | cost <new folder> | drive <new folder> | film <new folder> | look <new folder> | grill <new folder> | sizzle <new folder> | juicy <new folder> | eat <new folder> | meal [report.txt] | sound <new file.wav> | frybench <new folder> | smoke <new folder> | play     options: --grain 2, --speed 10, --mute
if (args is ["hunt", ..] && args.Contains("--plate")) args = MeatPlateChecks.Arguments(args);
string mode = args.Length > 0 ? args[0] : "menu"; bool choosing = mode == "menu", begun = !choosing, asking = false; int tool = 0, parting = -1, walk = 0, sheeted = 0; string? photo = null; bool hunting = mode == "hunt";
if (hunting && args.Contains("--rate") && !args.Contains("--anywhere") && !args.Contains("--knife"))
    args = [.. args, "--anywhere", "55", "--hip"];
if (hunting) mode = "camp"; /* the stage of the deer is a camp of its own */ if (choosing) { mode = "camp"; Chosen = true; } /* the restaurant lies open behind the choice */ double grain = .002; float speed = 10;
for (int n = 1; n < args.Length - 1; n++) if (args[n] == "--grain") grain = double.Parse(args[n + 1], System.Globalization.CultureInfo.InvariantCulture) / 1000;
for (int n = 1; n < args.Length - 1; n++) if (args[n] == "--speed") speed = float.Parse(args[n + 1], System.Globalization.CultureInfo.InvariantCulture);
if (mode == "piles") { MeatWobble.Piles([("before", 5000, 0, 0, 0, 1, new(.05f, .15f)), ("now", 9000, 8.5f, 8, 3, .45f, new(.05f, .15f))]); return 0; }
if (mode == "wobble") { MeatWobble.Run([.. args.Skip(1).Select(a => a.Split(',')).Select(a => (float.Parse(a[0]) * 1000, float.Parse(a[1]) / 1000, a.Length > 2 ? float.Parse(a[2]) : 0)).DefaultIfEmpty((9000, .012f, 8.5f))]); return 0; }
if (mode == "soft") return SoftChecks.Run(args.Length > 1 && args[1][0] != '-' ? args[1] : null, args.Contains("--quick")) ? 0 : 1;
if (mode == "thick") return ThickChecks.Run(args) ? 0 : 1;
if (mode == "heat") return HeatChecks.Run(args.Length > 1 ? args[1] : null) ? 0 : 1;
if (mode == "fire") return FireChecks.Run(args.Length > 1 ? args[1] : null) ? 0 : 1;
if (mode == "kindle") return KindleChecks.Run(args.Length > 1 ? args[1] : null) ? 0 : 1;
#if !IOS
if (mode == "reviews") return MeatGuest.Check(args[1]) ? 0 : 1;
if (mode == "meal") return MealChecks.Run(args.Length > 1 ? args[1] : null) ? 0 : 1;
#endif
if (mode == "sound") return SoundChecks.Run(args[1]) ? 0 : 1;
if (mode == "pace") return Pace.Run(args.Contains("--long")) ? 0 : 1;
MeatSoft.Twice = args.Contains("--twice"); /* for checks: what a press takes hold of, reckoned the old way beside it */ if (mode == "flank" && args.Contains("--leg")) return FlankChecks.Leg(int.Parse(args[2]), int.Parse(args[3])) ? 0 : 1; if (mode == "flank") { MeatFlank.Hip = args.Contains("--hip"); double cm = double.Parse(args[1]); return (args.Contains("--hide") ? FlankChecks.Hide(cm / 100, int.Parse(args[2]), int.Parse(args[3])) : FlankChecks.Run(cm / 100, int.Parse(args[2]), int.Parse(args[3]))) ? 0 : 1; }
if (mode == "bone") return LegChecks.Run(args.Length > 1 && args[1].Contains('.') ? args[1] : null, args.SkipWhile(a => a != "--part").Skip(1).FirstOrDefault()) ? 0 : 1;
if (mode == "check") return MeatChecks.Run(args.Length > 1 ? args[1] : null) ? 0 : 1;

bool hidden = mode is "grill" or "sizzle" or "juicy" or "eat" or "campfire" or "drip" or "spark" or "shot" or "look" or "drive" or "knife" or "peel" or "skinning" or "film" or "jiggle" or "smoke" or "leg" || mode is "nightcheck" or "campcheck" && !args.Contains("--visible") || mode == "butcher" && !args.Contains("--window") || args.Contains("--hidden");
#if !IOS
string root = AppContext.BaseDirectory; while (!File.Exists(Path.Combine(root, "LLMGameEngine.slnx"))) root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException("repository root");
string home = Path.Combine(root, "artifacts/mac/meat-volume"), shaders = Path.Combine(home, "shaders");
#else
string shaders = Path.Combine(Engine.Platform.Ios.IosGameHost.BundleDirectory, "shaders");
#endif
string? output = mode is "grill" or "sizzle" or "juicy" or "eat" or "campfire" or "drip" or "spark" or "frybench" or "smoke" or "shot" or "bench" or "drive" or "knife" or "peel" or "skinning" or "nightcheck" or "campcheck" or "touchcheck" or "cost" or "film" or "jiggle" or "look" or "leg" or "butcher" ? Path.GetFullPath(args[1]) : null; if (output is not null) { if (Directory.Exists(output)) throw new IOException("Output exists: " + output); Directory.CreateDirectory(output); }

bool evening = mode is "night" or "nightcheck" or "pack", free = mode is "camp" or "campcheck"; /* free: meat, knife, sticks and a burning fire, and nobody who says what to do */ bool furred = evening || args.Contains("--hide") || mode == "skinning", skinned = furred || args.Contains("--skin") || mode == "peel"; bool kindle = evening || args.Contains("--kindle") || mode == "spark", fire = kindle || free || args.Contains("--fire") || mode is "campfire" or "drip", spitted = (evening || free) && !args.Contains("--grate"), byHand = spitted && !args.Contains("--spit") /* --spit: the older skewer over two forked sticks */, leg = evening || free || args.Contains("--leg") || mode is "leg" or "butcher"; (Vector3, Vector3, Vector3)? flat = null; MeatSkin.Lay = !args.Contains("--straight"); // hair drawn as before, only to compare
(MeatVolume, MeatSurface) Raw() => MeatFlank.On ? MeatFlank.Make(grain) : free ? MeatKitchen.On ? MeatChecks.MakeStore(grain) : MeatChecks.MakePortions(grain) : leg ? MeatChecks.MakeLeg(grain) : MeatChecks.Make(MeatShapes.Size, grain, MeatShapes.Haunch);
(MeatFlank.On, MeatFlank.Hip, MeatFlank.Long) = (false, false, .40); /* another stage may have run before this one */ if (Array.IndexOf(args, "--anywhere") is >= 0 and var side0) { MeatFlank.On = true; if (side0 + 1 < args.Length && double.TryParse(args[side0 + 1], out double cm0)) MeatFlank.Long = cm0 / 100; if (args.Contains("--hip")) (MeatFlank.Hip, MeatFlank.Long) = (true, .55); } if (args.Contains("--one")) MeatScene.Sticks = 1; MeatKitchen.On = free && !args.Contains("--narrow"); MeatKitchen.Deer = Array.IndexOf(args, "--deer") is >= 0 and var deer0 ? int.Parse(args[deer0 + 1], System.Globalization.CultureInfo.InvariantCulture) : hunting ? 3 : 0; MeatScene.Net = args.Contains("--net");
MeatMusic.Hunt = MeatKitchen.Hunt; MeatFlank.Socket = MeatKitchen.Hunt && MeatFlank.On && MeatFlank.Hip && !args.Contains("--knife"); (MeatFlank.Both, MeatFlank.Near) = (MeatFlank.Socket && !args.Contains("--half"), 1); MeatFlank.Head = MeatFlank.Both && !args.Contains("--trunk");
var (volume, surface) = Raw(); var soft = args.Contains("--before") ? new MeatSoft(volume, surface) { Shear = 5000, Quiet = 0, Tack = 0, Hangs = 0, ThinStiff = 1 } : new MeatSoft(volume, surface) { Sleeps = !args.Contains("--old") }; var scene = new MeatScene(volume, surface, soft, args.Contains("--plain"), skinned || volume.Ribs || MeatFlank.On, furred || volume.Ribs || MeatFlank.On, fire, kindle, spitted, byHand, free);
#if IOS
var (programs, standard) = MeatPack.Read(Path.Combine(Engine.Platform.Ios.IosGameHost.BundleDirectory, "meat", MeatStage.Materials(fire, leg)));
#else
string cook = Path.Combine(Path.GetTempPath(), "meat-cook-" + Environment.ProcessId);
if (args.Contains("--steps")) MemoryMap.Step("before the shaders");
var cooker = new ShaderDevelopmentCooker(root, cook, Path.Combine(home, "cook-cache"), ShaderCookReflectionEncoding.CompilerJson, new ShaderCookCacheBudget(1 << 20, 32L << 20, 64L << 20, 2048L << 20, 32, 2048)); // three sets of materials: a full store keeps nothing new, and then every start compiles for a minute
var programs = MeatScene.Cook(cooker, args.Contains("--plain"), furred, fire, leg); var standard = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment()).Package;
if (mode == "pack") { foreach (var (hot, boned) in new[] { (true, true), (true, false), (false, false) }) { string own = Path.Combine(args[1], MeatStage.Materials(hot, boned)); var set = boned ? programs : MeatScene.Cook(cooker, false, false, hot, boned); MeatPack.Write(own, set, standard); MeatPack.Read(own); Console.WriteLine($"PACK {own}: {set.Programs.Count} programs"); } Directory.Delete(cook, true); return 0; } // for an iPhone, which cannot compile shaders
cooker.Dispose(); cooker = null; // it holds all it ever compiled
if (args.Contains("--steps")) MemoryMap.Step("shaders read");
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
#if IOS
const bool IosOrWeb = true;
#else
const bool IosOrWeb = false;
#endif
int fine = Array.IndexOf(args, "--fine") is >= 0 and var given ? int.Parse(args[given + 1]) : 1920; // how many points across the scene is drawn with; the words shrink with it
int from = Array.IndexOf(args, "--from") is >= 0 and var given2 ? int.Parse(args[given2 + 1]) : fine == 1920 && !IosOrWeb ? 1472 : fine; // on a Mac the scene is drawn 1472 by 828 and enlarged to "fine" before the words are put on; --from 1920 draws every point
var tones = new RenderPipelineSettings(from, from * 9 / 16, fine, fine * 9 / 16, Exposure: 1.35f, Contrast: 1.14f, Saturation: 1f, Fxaa: !args.Contains("--no-fxaa")) { HdrColor = RenderHdrColorFormat.Rgba16Float }; var finish = new RenderPipelineShaderPaths(S("effects.comp.spv"));
#if !IOS
if (from != fine) { string way2 = Array.IndexOf(args, "--up") is >= 0 and var up2 ? args[up2 + 1] : "compact"; /* compact: fsr1 without its two big planes in between */ finish = finish with { PresentationUpscale = way2 == "compact" ? RenderSpatialUpscale.Fsr1 : Enum.Parse<RenderSpatialUpscale>(way2, true), CompactUpscale = way2 == "compact", PresentationSharpness = Array.IndexOf(args, "--sharp") is >= 0 and var keen ? float.Parse(args[keen + 1], System.Globalization.CultureInfo.InvariantCulture) : .5f }; }
#endif
var renderer = fine == 1920 && from == fine ? new ForwardRenderer(paths, tones, finish, gpuPresentation: true) : ForwardRenderer.CreateWindowPipeline(paths, tones, finish);
#if !IOS
if (!args.Contains("--unwarmed")) Warm.Start();
#endif
var presenter = mode == "cost" || args.Contains("--immediate") ? renderer.CreateWindowPresenter(window.Handle, RenderPresentMode.Immediate) : renderer.CreateWindowPresenter(window.Handle);
if (args.Contains("--steps")) MemoryMap.Step("renderer and window");
#if IOS
presenter.PreserveOutputAspect(); window.Parking = () => presenter.EndPresent();
#endif
(bool Meat, bool Turning, bool Pot, bool Dish, bool Book, int Leaf) heard = default; var hearing = new Dictionary<MeatLarder.Thing, (bool Held, float Y, bool Falls, bool Over)>(); (int At, int Many) counted = (-1, 0); // what sounded already
(MeatSpit Stick, MeatLarder.Thing Fish)? threads = null; int racks = 0, bared = 0, calming = 0, landing6 = 0; (int Grain, int Version, int Tick, Matrix4x4 View, MeatAim? Aim) kept6 = default; (int Tick, Vector3 From, Vector3 Way)? folding = null; List<(int Rib, Vector3 Way, int At)> tipping = []; bool flayHint = false; float? boneTop = null; Vector3 hideAt = default; (int Tick, MeatLine Line)? flay = null; (int Tick, MeatLine Line, int Rib)? boning = null; int tick = 0, fallen = 0; bool passed = true; string hinted = ""; float shiftedFrom = 0; int quiet = 0; bool leaving = false, edible = false, reading = false; int leaf = 0; var book = mode is "night" or "nightcheck" ? new MeatBook(mode == "night" ? MeatBook.Home : Path.Combine(output!, "book")) : mode is "camp" or "campcheck" ? new MeatBook(mode == "camp" ? MeatBook.Home + "-camp" : Path.Combine(output!, "book")) : null; MeatBook.Page? written = null; (bool, bool, int) wasServing = default; string mark = ""; bool wasNear = false; (int Tick, Vector3 From)? stow = null; Vector2 pointed = new(.5f, .5f); float Mouth = free ? 9 : .86f; /* in the camp one cooks for a guest, not for oneself */ HashSet<int> onIt = []; var withIt = new List<MeatLarder.Thing>(); (Vector3 To, bool Seat)? landing = null; bool seatHint = false; bool lensHint = false; int spot = 0; (Vector2 At, int Tick, string Name, bool Hit) touched = (default, -1000, "", false); var sent = new List<(MeatLarder.Thing Thing, Vector3 To, bool Pot, int Since)>(); float cooking = 0; (int Tick, Vector3 From, Vector3 Axis)? turning = null; MeatSound? sound = null; var meal = new MeatMeal(volume, soft, scene.Heat); var words = new MeatWords(); MeatNight? night = null; (float At, (float Yaw, float Pitch, float Distance, Vector3 Target) From)? glide = null; MeatNight.Aim aimed = MeatNight.Aim.Title; bool wasAway = false; string bite = "肉"; bool armed = false, helping = false; (int Grain, Vector3 At, Vector2 Off, float Lift, Vector3 From, int Settling)? held = null; (float Yaw, float Pitch, float Distance, Vector3 Target) glideTo = default; HashSet<int> aside = []; MeatLine? line = null; (Vector2 A, Vector2 B)? shown = null; (MeatSpit Of, int At)? drawn = null; bool grating = false, plating = false, elsewhere = false; int laid = -1; (MeatSpit? Stick, int Grain)? roasting = null; bool learnt = false; List<MeatLine.Lump> lumps = []; int taken = -99, hovered = -1; (int Tick, MeatLine At, bool[] Chosen, (int Grain, Vector3 By)[] Apart)? chop = null; List<double> falling = []; const int Plate = -2, Kettle = -3, Grate = -4, Blaze = -99, Rock = -5, Herbs = -6, Oven = -7; const float turned = .28f; /* the blade leans a little, so that its side can be seen */ const float Above2 = 1.28f; /* nearly straight down: 73 degrees, so that the side of the blade and the cut face are seen */ const int reach = 4, fall = 24, open = 14; (float Yaw, float Pitch, float Distance, Vector3 Target)? before = null; List<double> shaping = []; Hand? playing = null; bool finger = OperatingSystem.IsIOS() || args.Contains("--finger"); /* no pointer is seen before it presses, and it hides what lies below it */ (string Title, string Words, string Detail, int Stars)? said = null; int saidAt = 0, chewed = 0;
Vector3 dropped = default; // The world position at release, independent of later pointer and camera motion.
int offForKnife = -1; bool? heldFits = null;
((float Yaw, float Pitch, float Distance, Vector3 Target) From, float Near, Vector3 To, Vector2 Grip, float Began, float At, bool Out)? leaning = null; int over = 0; Vector3 overAt = default; Vector3 drift = default; float hauled = 0; Vector2? twist = null; var fingers = new Dictionary<string, Vector2>(); string? first = null; bool pinching = false;
#if IOS
if (free) MeatVolumePrototype.Ios.PhoneWindow.Both = true;
#endif
MeatGauge? gauge = null; float dosed = 0; int dosedAt = -1000; var season = Season.Salt; bool potting = false; (bool Pot, string Title, string[] Lines, int Stars, int At, bool Eating, MeatBook.Page Page, MeatGuest.Dish Of, string Reply)? served = null; int guests = 0, curtain = -1000; var guest = MeatGuest.All[0]; var whim = mode == "camp" ? new Random() : new Random(1); /* the checks always read the same words */ bool pictured = false; (Vector3 To, bool Seat)? settling = null;
string[] Tools = ["つかむ", "切る", "裏返す", "食べる"];
const float Closeness = .62f; (int Tick, Dictionary<int, bool> Has) dished = (-1, []); bool plateHint = false; const int Counter = 101, Beside3 = 102; Grasp chosen = default, aimedAt = default; Vector2 aimedFrom = default; (MeatSpit Stick, int Grain)? skewer = null; (int Tick, (int Place, string Words, int Grain, MeatSpit? Stick) To) goal = (-1, (0, "", -1, null)); string Zooms(string what) => (finger ? "2本指で広げて寄ると、" : "ホイールで寄ると、") + what;
(float Yaw, float Pitch, float Distance, Vector3 Target) Wide = (.08f, .86f, 1.27f, new(.15f, -.10f, .230f)); // the whole camp
// ---- the deer: the lump let into its back by one of its grains, and what the hand does there ----
(Vector3 A, Vector3 B, Vector3 Way, Vector2 Seen, Vector3 On, Vector3 Eye, bool Deep)? blade6 = null; (int Grain, MeatSoft.Grains Own, Vector3 From, float Off, Vector3 Point)? tug6 = null; (int Hide, int Flesh) cut6 = default; MeatSoft.Forecast? forecast6 = null, sawing6 = null; int slit6 = -999; const float Tear6 = .03f; bool flick6 = false, taken6 = false;
List<MeatSoft.Portion> raised6 = []; MeatGuess? guess6 = null; bool settled6 = false; /* no further guess at this line */ ((Vector2[] Way, Vector3[] On, bool Closed, bool Hide, (float, float, float, Vector3) View) Plan, bool Any) drawn6 = default;
bool bow6 = false, offerSaw6 = false;
int crowd6 = -999; Vector2 span6 = default;
int tipSaw6 = -999, returned6 = -999, halfSaw6 = 1, strokeSaw6 = 0;
const int BowTicks = 96;
// At close range use the margin on the side away from the deer.
float RackShift6()
{
    var right = new Vector3(MathF.Cos(scene.Yaw), 0, -MathF.Sin(scene.Yaw));
    float across = Vector3.Dot(scene.Kitchen!.LoinSet.To - scene.Target, right);
    if (scene.Distance >= 1.08f && across < .045f) return 0;
    return across > .005f ? -1234 : 330;
}
UiBounds SawBox6() => new(1416 + RackShift6(), 254, 134, 503);
UiBounds KnifeBox6() => new(1282 + RackShift6(), 305, 124, 452);
MeatSoft.Portion? pullSaw6 = null;
Matrix4x4? movingSaw6 = null;
bool hideRing6 = false; bool untouched8 = true;
(Matrix4x4 View, Vector3 From, int Version, Vector2? At, int Tick) ring6 = default;
var locations6 = new Dictionary<int, (Vector3 At, int Many, int Grain)>();
IEnumerator<int>? solving6 = null;
(Vector3 On, Vector3 Way, bool Air)[] path6 = [];
(Vector2[] Way, bool Through) route6 = default;
(bool[] Chosen, float? Stop)? onBoard6 = null;
(int Leg, float Least, float First)? shinHand6 = null; (int Leg, float S)? shin6 = null; (int Leg, float S, int Tick)? shinCut6 = null; int shinsWere6 = 0; MeatWords.Card[] timersAt7 = []; (int Tick, (Matrix4x4, int, int, bool, bool, int) Key, UiLayer? Layer)? timers7 = null;
int flightLength7 = 20, reviewAt7 = -1;
const int PullFrames7 = 72, HoldFrames7 = 90;
bool platterShot7 = false;
bool low6 = false; bool done7 = false, offer7 = false; int plated7 = 0; List<MeatLine.Lump>? lying6 = null; int lyingAt6 = 0, lyingIn6 = -1; string? press6 = null; bool closed7 = false, sure6 = false; ((Vector2[] Way, Vector3[] On, bool Closed, bool Hide, (float, float, float, Vector3) View) Plan, bool AsDrawn)? keep6 = null; Hand? hand7 = null; (Vector3 From, Vector3 Off, int Tick, int Free)? rip6 = null; bool up5 = false, pick5 = false; int bare5 = -999; float side6 = .02f; bool big6 = false, fresh7 = false; int asked7 = -1; int peel6 = -1, handle6 = -1, bare6 = -999, lit6 = -1; bool fromBare6 = false, grab6 = false; Vector3[] edge6 = [], near6 = []; bool sunk6 = false; float sink6 = 0; Vector3 over6 = default, over6To = default; bool limb6 = false, limbs6 = false, racks6 = false, rack6 = false; float? drawn5 = null; bool knifed6 = args.Contains("--knife") /* for checks: the knife is taken up and cuts under the finger */, shallow6 = false, cleared6 = false, hided6 = false, ready5 = false; float? sheet5 = null; int knew6 = 0, told6 = -999, traced6 = -1, beside6 = 0; Vector2 from6 = default; List<Vector2>? trace6 = null; List<Vector3> on6 = []; (Vector3 At, int Sheet, int Point)? lip6 = null; (Vector2[] Way, Vector3[] On, bool Closed, bool Hide, (float, float, float, Vector3) View)? plan6 = null; (Vector2[] Way, int At, int Pass, bool Deep, bool Closed, bool Through, Vector3[] On, int Stride)? run6 = null; (Vector3 From, Vector3 To, bool Hide)? lesson6 = null; List<Vector3[]> free6 = []; (int Tick, string? Text) hint6 = default; Vector2 lay6 = new(.054f, .077f); (int Tick, Vector3 From, Vector3 Root)? fold6 = null;
const int Pole5 = 6, PoleSpot = -8;
MeatPole? pole7 = null;
(bool Handle, MeatPole.Load? Meat)? twist7 = null;
bool knot7 = false, taught7 = false, widePole7 = false;
int teach7 = -999, fullPole7 = -999; MeatVerdict? verdict7 = null; bool snap7 = false, air6 = false, far6 = false; (string Text, int Tick)? snapped7 = null;
int loin = -1, laidAt = -1, seenAt = 0, rounding = -1, ending = -1, stuckWas = 0, spread = 0; bool freed = false; (int Tick, Quaternion By)? laying = null; float lying = 0; Vector2 layOff = default; Vector3 face = Vector3.UnitZ; var chat = new MeatChat(whim); HashSet<int> browned = [], blackened = []; var EndAt = new UiBounds(OperatingSystem.IsBrowser() ? 1420 : 1660, 44, 212, MeatFlank.Socket ? 92 : 84); /* the page has its own button for the whole screen in that corner */ const int All5 = 0, Deer5 = 1, Work5 = 2, Rock5 = 3, Fire5 = 4, Dish5 = 5; UiBounds LayAt = new(1640, 880, 220, 92);
try { if (mode == "shot") Shots(); else if (mode == "look") LookAtMeat(); else if (mode == "leg") LookAtLeg(); else if (mode == "butcher") Butcher(); else if (mode == "film") Film(); else if (mode == "jiggle") Jiggle(); else if (mode is "grill" or "sizzle" or "juicy" or "eat" or "campfire" or "drip" or "spark") Grill(); else if (mode is "frybench" or "smoke") FryBench(); else if (mode == "bench") Bench(); else if (mode == "cost") Cost(); else if (mode == "drive") passed = Drive(); else if (mode == "knife") passed = Knife(); else if (mode is "peel" or "skinning") passed = Peel(); else if (mode == "nightcheck") passed = NightCheck(); else if (mode == "campcheck") passed = CampCheck(); else Play(); }
finally { sound?.Dispose(); presenter.Dispose(); renderer.Dispose();
#if !IOS
    if (Directory.Exists(cook)) Directory.Delete(cook, true);
#endif
}
if (args.Contains("--slow") && MeatScene.SharedPeak > 0)
    Console.WriteLine($"     most repeated meat vertices shared in a picture {MeatScene.SharedPeak}, most off-screen vertices skipped before thinning {MeatScene.OutsidePeak}");
var left = renderer.Resources(); if (MeatScene.InputPeak > 0) Console.WriteLine($"     corners at most {MeatScene.CornersPeak} of 524288, pictures with a thinner coat {MeatScene.Thinned}, tufts left out {MeatScene.Balded}, unseen ones {MeatScene.Hidden}"); if (MeatScene.InputPeak > 0) Console.WriteLine($"     most vertex data in a picture: {MeatScene.InputPeak / 1e6:F2} MB, {MeatScene.InputAt}; most meshes {MeatScene.PartsPeak} of 128: {MeatScene.PartsAt}"); Console.WriteLine($"GPU resources left: {left.Live}"); return passed && left.Live == 0 ? 0 : 1;

void NewMeat(bool wood = false)
{
    // The first deer is used as it is: a second one beside it took twice the memory, and in the browser that never comes back.
    if (untouched8 && free && !wood && !kindle && !args.Contains("--before") && !args.Contains("--old")) { untouched8 = false; meal = new(volume, soft, scene.Heat) { Spits = scene.Spits }; said = null; return; }
    untouched8 = false; (volume, surface) = Raw(); soft = new(volume, surface); var old = scene; scene = new(volume, surface, soft, args.Contains("--plain"), skinned || volume.Ribs || MeatFlank.On, furred || volume.Ribs || MeatFlank.On, fire, wood || old.Kindle is { Active: true }, spitted, byHand, free) { InTurns = old.InTurns, Yaw = old.Yaw, Pitch = old.Pitch, Distance = old.Distance, Target = old.Target }; meal = new(volume, soft, scene.Heat) { Spits = scene.Spits }; said = null; }
// The picture just shown, always 1920 by 1080.
byte[] Taken()
{
    var all = presenter.CaptureDiagnosticRgba(); if (fine == 1920) return all; int high = fine * 9 / 16; var big = new byte[1920 * 1080 * 4]; float step = fine / 1920f;
    Parallel.For(0, 1080, y => { for (int x = 0; x < 1920; x++) { float u = Math.Clamp((x + .5f) * step - .5f, 0, fine - 1.01f), v = Math.Clamp((y + .5f) * step - .5f, 0, high - 1.01f); int i = (int)u, j = (int)v, at = (j * fine + i) * 4; float a = u - i, b = v - j; for (int k = 0; k < 4; k++) big[(y * 1920 + x) * 4 + k] = (byte)((all[at + k] * (1 - a) + all[at + 4 + k] * a) * (1 - b) + (all[at + fine * 4 + k] * (1 - a) + all[at + fine * 4 + 4 + k] * a) * b + .5f); } });
    return big;
}
void Picture(string name) { scene.Move(); presenter.Present(scene.Frame(tick++, Shown()), true); Png(Path.Combine(output!, name + ".png"), Taken(), 1920, 1080); Console.WriteLine($"{name}: {soft.Pieces.Count} lumps"); }
(Vector3, Vector3, Vector3)? Shown()
{
    if (platterShot7) { scene.Bow = null; return null; }
    scene.Bow = Rack6() ? movingSaw6 ?? HangingSaw6() : null;
    scene.RackScale = Rack6() && !NormalKnife6() && flat is null && scene.Skin?.Blade is null && soft.Knife is null ? ToolSize6() : 1;
    return flat ?? scene.Skin?.Blade ?? (soft.Knife is { } k ? Vector3.Distance(k.A, k.B) < .2f ? (k.B - Vector3.Normalize(k.B - k.A) * Math.Min(.16f, scene.Distance * .5f), k.B, k.Travel) : (Vector3.Lerp(k.A, k.B, .5f) - Vector3.Normalize(k.B - k.A) * .12f, Vector3.Lerp(k.A, k.B, .5f) + Vector3.Normalize(k.B - k.A) * .12f, k.Travel) : Idle());
}
// The knife while it does not cut: in the hand before the eye, or lying on the rock, or beside the plate.
(Vector3, Vector3, Vector3)? Idle()
{
    if (night is null && !free || scene.Dish is null) return null; if (Drawn6() && chop is { } c6) return Blade(c6); if (Drawn6() && line is { Parts.Count: > 0 } l6) return Waiting(l6); if (!(free ? armed || up5 : night!.Armed)) return Lying();
    if (chop is { } c) return Blade(c); if (line is { } drawing) return Waiting(drawing); if (Lesson() is { } show && Vector2.Distance(show.From, show.To) > .004f) return Waiting(new(show.From, show.To, []));
    if (before is not null && !up5) return null;  var (eye, way) = scene.Ray(free && finger && !up5 ? new(.80f, .84f) : pointed); var right = Vector3.Normalize(Vector3.Cross(way, Vector3.UnitY)); var up = Vector3.Cross(right, way);
    // Over the rock it is held from the lower right, so that it hides little of what lies above and left of its tip.
    var tip = eye + way * (scene.Distance * (up5 ? .94f : .80f)); var back = Vector3.Normalize(up5 ? right * .74f - up * .62f - way * .24f : right * .80f + up * .42f - way * .30f); return (tip + back * .13f, tip, -Vector3.Normalize(up - back * Vector3.Dot(up, back)));
}
// Leave the knife on the near side of a long tray. The handle, highlight and hit test share this pose.
(Vector3 A, Vector3 B, Vector3 Along) RockKnife7()
{
    var k = scene.Kitchen!.HuntKnife;
    if (scene.Dish is not { LongPlate: true } d) return k;
    float front = d.Middle.Y + d.Half.Y;
    bool onLip = front > soft.BoardHalf.Y - .045f;
    float z = onLip ? front - .022f : Math.Max(.296f, front + .005f);
    float y = (onLip ? d.Base + d.Lip : scene.BoardTop) + .009f;
    var a = new Vector3(onLip ? d.Middle.X : -.08f, y, z);
    var b = a - .22f * Vector3.UnitX;
    return (a, b, -Vector3.UnitZ);
}
// What is laid down where the knife lies does not bury it, nor hide it from the eye: the knife then lies on top.
void Atop6()
{
    if (!MeatFlank.On || armed || up5 || done7) return;
    if (pole7 is { Occupied: true } && soft.Pieces.Count == pole7.Loads.Count) { over6To = default; over6 *= .8f; return; }
    if (tick % 12 == 0)
    {
        var (a, b, _) = RockKnife7(); var way = Vector3.Normalize(b - a); var near = new Vector3(-way.Z, 0, way.X); if (near.Z < 0) near = -near; float half = Vector3.Distance(a, b) / 2 + .01f; var mid = (a + b) / 2; int inHand = held is { } h ? soft.PieceOf(h.Grain) : -1; Span<float> high = stackalloc float[30]; high.Clear(); // the highest meat in strips of a centimetre, from behind the knife towards the eye
        foreach (int i in volume.Some(11)) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var p && p != inHand) { var d = soft.At(i) - mid; if (d.Y is < .003f or > .20f || MathF.Abs(Vector3.Dot(d, way)) > half) continue; int strip = (int)MathF.Floor(Vector3.Dot(d, near) / .01f) + 2; if (strip is >= 0 and < 30) high[strip] = Math.Max(high[strip], d.Y + .007f); }
        const float slope = .75f; /* how steeply one looks down on the rock */ (float, float) best = default; float least = 9;
        int steps = scene.Dish is { LongPlate: true } ? 0 : 16, strips = steps == 0 ? 6 : 4;
        for (int k = 0; k <= steps; k++) { float lies = 0; for (int n = k; n < k + strips; n++) lies = Math.Max(lies, high[n]); float hidden = 0; for (int n = k + strips; n < 30; n++) hidden = Math.Max(hidden, high[n] - lies - (n - k - 2) * .01f * slope); if (hidden < least - .002f) (best, least) = ((lies, k * .01f), hidden); if (hidden <= 0) break; }
        over6To = near * best.Item2 + Vector3.UnitY * best.Item1;
    }
    over6 += (over6To - over6) * .2f;
}
(Vector3 A, Vector3 B, Vector3 Along) Lying()
{
    if (Rack6() && !NormalKnife6())
    {
        var (middle, right, up, scale) = RackBasis6(1368 + RackShift6(), 517);
        return (middle + up * (.11f * scale), middle - up * (.11f * scale), right);
    }
    if (MeatKitchen.Hunt && MeatFlank.On && seenAt == Deer5) { var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, scene.Yaw - .02f); var by = scene.Kitchen!.LoinSet.To + Vector3.Transform(new Vector3(.290f, .020f, .060f), turn); return (by + new Vector3(0, .10f, 0), by - new Vector3(0, .12f, 0), Vector3.Transform(Vector3.UnitX, turn)); } // hangs beside the deer, where the hand that works there finds it
    if (MeatKitchen.Hunt)
    {
        var lies = RockKnife7();
        var off = scene.Dish is { LongPlate: true } ? Vector3.UnitY * over6.Y : over6;
        return (lies.A + off, lies.B + off, lies.Along);
    }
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
        var moving = Task.Run(() => { long s = Stopwatch.GetTimestamp(); soft.Step(); a = Ms(s, Stopwatch.GetTimestamp()); gathered.Wait(); s = Stopwatch.GetTimestamp(); scene.StepHides(); b = Ms(s, Stopwatch.GetTimestamp()); scene.Flow(MeatSoft.StepTime); cooking += MeatSoft.StepTime; if (cooking > .0999f) { scene.Cook(cooking); cooking = 0; } });
        scene.Follow(); long t2 = Stopwatch.GetTimestamp(); var frame = scene.Frame(tick++, Shown()); long t3 = Stopwatch.GetTimestamp(); gathered.Set(); var shown = Show(frame, []); moving.Wait(); long now = Stopwatch.GetTimestamp();
        if (shownAt != 0) rows.Add((Ms(shownAt, now), Ms(shownAt, t1), Ms(t1, t2), Ms(t2, t3), shown.Work, shown.Wait, a, b)); shownAt = now; if (rows.Count > 0 && rows[^1] is { Interval: > 20 } r && args.Contains("--slow")) Console.WriteLine($"  slow {rows.Count}: {r.Interval:F1} ms = hand and cut {r.Hand:F1}, shape {r.Shape:F1}, gather {r.Gather:F1}, present {r.Present:F1}, meat {r.Soft:F1}, hide {r.Skin:F1}; collections {GC.CollectionCount(0)} {GC.CollectionCount(1)} {GC.CollectionCount(2)}, pause so far {GC.GetTotalPauseDuration().TotalMilliseconds:F0} ms");
    }
    void Report(string what)
    {
        string Q(Func<(double Interval, double Hand, double Shape, double Gather, double Present, double Wait, double Soft, double Skin), double> f) { var v = rows.Select(f).Order().ToArray(); return $"{v[v.Length / 2]:F1}/{v[v.Length * 95 / 100]:F1}"; }
        if (rows.Count > 0) stages.Add($"{what}: {rows.Count} frames, interval {Q(r => r.Interval)}/{rows.Max(r => r.Interval):F1} ms, over 20 ms {rows.Count(r => r.Interval > 20)} | hand and cut {Q(r => r.Hand)} | shape {Q(r => r.Shape)} | gather {Q(r => r.Gather)} | present {Q(r => r.Present)} | wait {Q(r => r.Wait)} | meat {Q(r => r.Soft)} | hide {Q(r => r.Skin)}"); if (rows.Count > 0) Console.WriteLine(stages[^1]); rows.Clear(); shownAt = 0; File.WriteAllLines(Path.Combine(output!, "window.txt"), stages);
    }
    void Next() { if (timed) { Timed(); return; } scene.Refresh(); if (soft.Part() > 0) scene.Refresh(); soft.Step(); scene.StepHides(); scene.Flow(MeatSoft.StepTime); if (step++ % 2 != 0) return; if (picture++ % few != 0) return; scene.Move(); presenter.Present(scene.Frame(tick++, Shown()), true); if (scene.Skin is { } worn) hides.Add(worn.PeltTime); Png(Path.Combine(output!, $"{picture - 1:D4}.png"), Half(Taken(), 1920, 1080), 960, 540); }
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
    void Next(float cooking = 1 / 60f, int every = 3) { if (live) (cooking, every) = (speed / 60, 2); if (eats) Serve(); meal.Step(); soft.Step(); scene.StepHides(); scene.Flow(MeatSoft.StepTime); if (sound is not null) { sound.Step(scene.Heat.Vents, MeatSoft.StepTime, scene.Juice.Sizzle + (scene.Larder?.Sizzle ?? 0)); if (scene.Fire is not null) sound.Burn(scene.Fire, MeatSoft.StepTime); if (scene.Kindle is not null) sound.Kindle(scene.Kindle, MeatSoft.StepTime); heard.AddRange(sound.Take(MeatSound.Rate / 60)); } seconds += cooking; if (step % 6 == 0) { scene.Cook(seconds); seconds = 0; } if (step++ % every != 0 || unseen) return; if (few > 1 && picture % few != 0) { picture++; if (picture % few == few - 1) scene.Juice.Spread(); return; } scene.Refresh(); scene.Move(); presenter.Present(scene.Frame(tick++, Shown()) with { Overlay = Spoken() }, true); var rgba = Taken(); string to = Path.Combine(output!, $"{picture++:D4}.png"); if (live) Png(to, Half(rgba, 1920, 1080), 960, 540); else Png(to, rgba, 1920, 1080); }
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
    if (soft.HasBone(soft.PieceOf(grain))) { var bone = Vector3.Transform(Vector3.UnitX, soft.BoneIn(soft.PieceOf(grain)).Pose.Turn) with { Y = 0 }; if (bone.LengthSquared() > .05f) axis = Vector3.Normalize(bone) * (Vector3.Dot(bone, axis) < 0 ? -1 : 1); } // a leg rolls about its bone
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
    if (free && scene.Skin is { } worn) { if (worn.Under(eye, way) is { } fur && fur.Far < far + .003f) { var on = eye + way * fur.Far; int below = worn.Below(fur.Sheet, on); return below < 0 ? new(What.Nothing, default, -1, 0) : new(What.Meat, on, below, 0); } }
    else if (scene.Skin is { } skin)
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
Vector3 Level(Vector2 at, float high) { var (eye, way) = scene.Ray(at); float far = way.Y < -.02f ? Math.Min((high - eye.Y) / way.Y, (MeatKitchen.Hunt ? 4 : 1.6f)) : (MeatKitchen.Hunt ? 4 : 1.6f); return eye + way * far; }
// Lumps the stick can carry: off the bone, bare, neither a scrap nor half the leg. Or those it could but for their weight.
List<int> Loose(bool heavy = false)
{
    var found = new Dictionary<int, (int Grain, int Many)>(); for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var piece) found[piece] = found.TryGetValue(piece, out var f) ? (f.Grain, f.Many + 1) : (i, 1); double gram = volume.H * volume.H * volume.H * 1.06e6;
    return [.. found.Where(f => (heavy ? f.Value.Many * gram > MeatSpit.Heaviest : f.Value.Many * gram is >= MeatSpit.Lightest and <= MeatSpit.Heaviest) && !Bony(f.Key) && !scene.Spits.Any(s => s.Carries(f.Key))).Select(f => f.Value.Grain)];
}
// Why the stick in the hand cannot take a lump, or null.
// In the leg what still holds the bone or wears its hide is not ready to cook. A rib is a handle, and hide only burns.
bool Bony(int piece) => !volume.Ribs && (soft.HasBone(piece) || scene.Skin?.Covers(piece) == true);
string? Refused(int piece)
{
    if (piece < 0 || Bony(piece)) return null; int many = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == piece) many++; double grams = many * (double)(volume.H * volume.H * volume.H) * 1.06e6;
    return grams > MeatSpit.Heaviest ? "大きすぎて棒に刺せない。切り分けよう" : grams < MeatSpit.Lightest ? "小さすぎて棒に刺せない" : null;
}
// A lump let go over the grate, or with the pointer over it, is laid down there.
bool Toward(int grain, Vector2 at) => scene.Fire is { Net: true } fire && !soft.HasBone(soft.PieceOf(grain)) && scene.Skin?.Covers(soft.PieceOf(grain)) != true && (fire.OnNet(Level(at, fire.Top) with { Y = fire.Top }, .025f) || fire.OnNet(soft.At(grain) with { Y = fire.Top }));
void Lay(int grain)
{
    var fire = scene.Fire!; int piece = soft.PieceOf(grain); if (scene.Spit is not { } own) return; if (Refused(piece) is { } why && why.StartsWith("大")) { if (own.PickUp(grain)) Say("", "網には大きすぎる。切り分けよう"); return; }
    // Beside what lies there already.
    float most = -1, best = 0; foreach (float x in new[] { 0, -.055f, .055f }) { float near = .055f; foreach (int i in volume.Some(7)) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var other && other != piece && fire.OnNet(soft.At(i))) near = Math.Min(near, MathF.Abs(soft.At(i).X - fire.NetMiddle.X - x)); if (near > most + .004f) (most, best) = (near, x); }
    own.Bring(grain, new(fire.NetMiddle.X + best, fire.Top + .035f, fire.NetMiddle.Y));
}
// A lump let go over the fire goes on the stick.
bool Over(int grain)
{
    int piece = soft.PieceOf(grain); if (piece < 0 || soft.HasBone(piece) || scene.Skin?.Covers(piece) == true) return false; Vector3 mean = default; int many = 0; foreach (int i in volume.Some(11)) if (volume.Inside[i] && soft.PieceOf(i) == piece) { mean += soft.At(i); many++; } mean /= Math.Max(1, many);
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
bool OnSalt(Vector2 at) => Jar(at) is not null;
Season? Jar(Vector2 at) => scene.Dish?.Jar(y => Level(at, y));
// Where a pinch falls and on what: just below the pointer, or well inside the nearest food within a finger's breadth of it. What: a lump of meat, a find, the open pot, or nothing.
(Vector2 At, object? What) Falls(Vector2 at)
{
    var l = scene.Larder!; var (eye, way) = scene.Ray(at); var meat = Under(at); float deep = meat.Kind == What.Meat ? Vector3.Distance(eye, meat.At) : float.MaxValue;
    if (l.Pick(eye, way, 0) is { } find && find.Far < deep) return (at, l.Inside(find.Thing) ? l : find.Thing); if (meat.Kind == What.Meat) return (at, l.Potted.Contains(soft.PieceOf(meat.Grain)) ? l : soft.PieceOf(meat.Grain)); if (l.PickPot(eye, way) is { Open: true }) return (at, l);
    float least = finger ? .075f : .030f; object? what = null; var fall = at;
    foreach (var (t, far, _) in l.Beside(scene.Camera().ViewProjection, at, 16f / 9)) if (!l.Inside(t) && t.Eaten < 0 && far < least) (least, what, fall) = (far, t, Screen(t.At + new Vector3(0, t.High * .5f, 0)));
    foreach (var (piece, m) in scene.Beside(at, 16f / 9)) if (!l.Potted.Contains(piece) && m.Far < least) (least, what, fall) = (m.Far, piece, Screen(m.Point));
    if (what is int lump) { var sum = Vector3.Zero; int many = 0; foreach (int i in volume.Some(29)) if (volume.Inside[i] && soft.PieceOf(i) == lump) { sum += soft.At(i); many++; } if (many > 0) fall = Vector2.Lerp(fall, Screen(sum / many), .45f); }
    return (fall, what);
}
object? Fed(Vector2 at) => Falls(at).What;
// Salt, miso and sansho are carried like everything else, and shaken over the food: with every turn of the hand some falls. Food that is only passed, or over which the spoon is only held, gets nothing.
void Swung(Hand hand, Vector2 at)
{
    if (hand.Still) { hand.Turn = at; hand.Swing = default; hand.Shakes = 0; return; }
    var way = (at - hand.Turn) * new Vector2(16f / 9, 1); float least = finger ? .018f : .012f, along = Vector2.Dot(way, hand.Swing);
    if (hand.Swing == default) { if (way.Length() >= least) (hand.Swing, hand.Turn) = (Vector2.Normalize(way), at); return; }
    if (along >= 0) { hand.Turn = at; hand.Swing = Vector2.Normalize(hand.Swing + way * (.5f / least)); return; } if (way.Length() < least) return; if (along > -.5f * way.Length()) { (hand.Swing, hand.Turn) = (Vector2.Normalize(way), at); return; } // only sideways
    // The hand has turned back. One turn alone may be a hand that went too far; from the second on it is shaking, and what falls lands in the middle of the strokes.
    hand.Shakes = tick - hand.ShookAt < 45 ? hand.Shakes + 1 : 1; hand.ShookAt = tick; var before = hand.Turned; hand.Turned = hand.Turn; hand.Swing = Vector2.Normalize(way); hand.Turn = at; if (hand.Shakes < 2) return;
    hand.Aim = (before + hand.Turned) / 2; hand.Owed += (hand.Shakes == 2 ? 10 : 5) * season switch { Season.Miso => .6f, Season.Sansho => 2, _ => 1 };
}
// What is being seasoned: what lies under the middle of the strokes, at the spoon itself while that is over the same food.
(Vector2 At, object? What) Sown(Hand hand) { var middle = Falls(hand.Aim); var here = Falls(hand.Last); return here.What is not null && (middle.What is null || here.What.Equals(middle.What)) ? here : middle; }
void Strew(Hand hand)
{
    if (!hand.Salting || scene.Dish is not { } dish) return;
    if (dish.Seat is null)
    {
        float moved = Vector2.Distance(hand.Last, hand.Sown); hand.Sown = hand.Last; if (OnSalt(hand.Last)) return;
        hand.Pinch += (.12f + Math.Min(1.4f, moved * 90)) * season switch { Season.Miso => .6f, Season.Sansho => 2, _ => 1 }; Shed(hand); return;
    }
    if (hand.Still) return; if (hand.Pouring && tick - hand.ShookAt > 30) hand.Pouring = false;
    if (hand.Owed <= 0) { if (!hand.Pouring && !hand.Seasoned && Jar(hand.Last) is null && Fed(hand.Last) is not null) { if (++hand.Waited == 45) Say("", "左右に小さく振る"); } else hand.Waited = 0; return; }
    if (Jar(hand.Aim) is not null || Sown(hand).What is null) { hand.Owed = 0; hand.Pouring = false; return; }
    hand.Pouring = true; float some = Math.Min(hand.Owed, season switch { Season.Miso => .8f, Season.Sansho => 2.6f, _ => 1.3f }); hand.Owed -= some; hand.Pinch += some; Shed(hand);
}
void Shed(Hand hand)
{
    if (hand.Pinch < 1) return; var dish = scene.Dish!; (Vector2 At, object? What) fed = scene.Larder is null ? (hand.Last, null) : Sown(hand); var below = fed.At;
    for (; hand.Pinch >= 1; hand.Pinch--)
    {
        var random = Random.Shared; float a = random.NextSingle() * MathF.Tau, d = (season == Season.Miso ? .042f : .030f) * MathF.Sqrt(random.NextSingle()); var at = below + new Vector2(MathF.Cos(a) * d * 9 / 16, MathF.Sin(a) * d);
        if (scene.Larder is { } larder)
        {
            // Into the pot it melts; on mushrooms and herbs it sinks in.
            var (eye, way) = scene.Ray(at); var meat = scene.Pick(at); float far = meat is { } m ? Vector3.Distance(eye, m.Point) : float.MaxValue;
            var target = larder.Pick(eye, way, 0);
            if (target is null && meat is null && fed.What is MeatLarder.Thing meant && larder.Touch(eye, way) is { } near && near.Thing == meant) target = (near.Thing, near.Far); /* between its stems */
            if (target is { } find && find.Far < far) {
                hand.Seasoned = true; Sprinkled();
                float some = MeatPantry.Grams(season); if (larder.Inside(find.Thing)) larder.Take(season, some * 2); else if (season == Season.Salt) find.Thing.Salt += some; else
                {
                    if (season == Season.Miso) find.Thing.Miso += some; else find.Thing.Sansho += some;
                    // It stays where it falls, and is seen there.
                    if (find.Thing.Drawn is { } drawn) { Vector3 spot = default; float nearest = float.MaxValue; foreach (var v in drawn.Mesh.Vertices) { var q = Vector3.Transform(v.Position, drawn.World) - eye; float along = Vector3.Dot(q, way), off = (q - way * along).Length(), cost = Math.Max(0, off - .002f) * 20 + along; if (cost < nearest) (nearest, spot) = (cost, q + eye); } dish.Strew(spot, -2, default, default, season, find.Thing); continue; }
                }
                dish.Strew(eye + way * find.Far, -2, default, default, season); continue;
            }
            if (larder.PickPot(eye, way) is { Open: true } pot) { hand.Seasoned = true; Sprinkled(); larder.Take(season, MeatPantry.Grams(season) * 2); var p2 = eye + way * pot.Far; dish.Strew(p2 with { Y = larder.Surface }, -2, default, default, season); continue; }
        }
        if (scene.Pick(at) is { } hit && soft.Shell(hit.Grain, hit.Point) is { } side)
        {
            if (dish.Strew(hit.Point, hit.Grain, side.Spot, side.Normal, season)) { hand.Seasoned = true; Sprinkled(); }
            continue;
        }
        var p = Level(at, dish.Floor); if (dish.Top(p) is { } wood) dish.Strew(Level(at, wood.High) with { Y = wood.High + .0004f }, -1, default, default, season);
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
    if (!MeatKitchen.Keep) (MeatKitchen.Lid, MeatKitchen.Opened, MeatKitchen.Boxes) = (0, false, 0);
    offForKnife = -1; drawn = null; grating = false; drift = default; said = null;
    gauge = null; season = Season.Salt; served = null; potting = false; dosed = 0; settling = null; sent.Clear();
    turning = null; held = null; chosen = aimedAt = default; skewer = null; threads = null; armed = helping = false; line = null; chop = null; flay = null; boning = null; folding = null; tipping.Clear(); boneTop = null; stow = null; soft.Chosen = null; before = null; roasting = null; spot = 0; laid = -1; hovered = -1; cooking = 0; flat = null; glide = null; aside = []; NewMeat(); landing = null; leaning = null; onIt = []; withIt = []; scene.Dish?.Return(); meal.Dish = scene.Dish; scene.Heat.Tempo = p => aside.Contains(p) ? MeatHeat.Resting : scene.Larder!.Potted.Contains(p) ? 2 : scene.Spits.Any(s => s.Carries(p)) ? 1 : .6f; /* a roast on a stick takes long enough */ if (scene.Fire is { } f) f.AtBoard = 3;
    if (scene.Dish is { } laid9) laid9.Guest = guests; scene.Larder!.Ground = p => Floor(p); gauge = new(volume, soft, scene.Heat);
    int Of(int kind) => Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && volume.Kind![i] == kind).GroupBy(soft.PieceOf).MaxBy(g => g.Count())!.Key;
    if (MeatKitchen.Hunt) { NewHunt(); return; }
    var flatly = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2); Quaternion Yawed(float a, Quaternion q) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, a) * q; float on = scene.BoardTop + .0005f;
    soft.Put(Of(4), Yawed(.25f, Quaternion.Identity), new(-.06f, -.13f), on); soft.Put(Of(2), Yawed(.4f, flatly), new(-.17f, .05f), on); soft.Put(Of(1), Yawed(-.3f, flatly), new(-.02f, .06f), on); soft.Put(Of(3), Yawed(.9f, Quaternion.Identity), new(.13f, .05f), on);
    if (volume.Ribs) { for (int r = 0; r < MeatRib.Racks; r++) if (RackPiece(r) is >= 0 and var p7) soft.Put(p7, Quaternion.Identity, new(-2.6f - .3f * r, 2.2f), scene.Fire!.Ground + .002f); racks = 0; NextRack(); }
    scene.Refresh(all: true); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide;
}
// The rib loins wait out of sight; each box brings the next one, until all are used.
int RackPiece(int rack) { for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && volume.IsBone(i) && MeatRib.RibAt(volume.Position(i % volume.Nx, 0, 0).X) / MeatRib.Count == rack) return soft.PieceOf(i); return -1; }
void NextRack()
{
    if (!volume.Ribs || racks >= MeatRib.Racks) return; int p = RackPiece(racks++); var at = MeatKitchen.RackAt; soft.Put(p, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -1.22f) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -.06f), at, scene.Fire!.Ground + .006f + MeatKitchen.StrawHigh * .8f);
    soft.PrepareDrawing(); scene.Skin?.Curl();
}
// The highest thing to lie on below a point.
float Floor(Vector3 p)
{
    var f = scene.Fire!; float high = f.Ground; if (MathF.Abs(p.X) < soft.BoardHalf.X && MathF.Abs(p.Z) < soft.BoardHalf.Y) high = scene.BoardTop; if (f.Bed(p) is { } bed) high = Math.Max(high, bed.High); if (f.OnNet(p with { Y = f.Top }, 0)) high = Math.Max(high, f.Top); if (scene.Dish!.Rest(p) is { } wood) high = Math.Max(high, wood.High); return high;
}
// The place the finger points at, so far above whatever lies there.
Vector3? Place(Vector2 at, float lift)
{
    var (eye, way) = scene.Ray(at); for (float s = .10f; s < 2.6f; s += .008f) { var p = eye + way * s; float y = Floor(p) + lift; if (p.Y > y) continue; p = Reach(p); return p with { Y = Floor(p) + lift }; } return null;
}
// ---- the grate is small and far away: meat brought near it is drawn over it, to the free place that is nearest ----------------
Vector2[] Corners() { var f = scene.Fire!; Vector2 C(int x, int z) => Screen(new(f.NetMiddle.X + x * MeatFire.NetHalf.X, f.Top, f.NetMiddle.Y + z * MeatFire.NetHalf.Y)); return [C(-1, -1), C(1, -1), C(1, 1), C(-1, 1)]; }
bool Within(Vector2 at) { var f = scene.Fire!; var p = Level(at, f.Top); return MathF.Abs(p.X - f.NetMiddle.X) < MeatFire.NetHalf.X && MathF.Abs(p.Z - f.NetMiddle.Y) < MeatFire.NetHalf.Y; }
bool ByGrate(Vector2 at)
{
    // Inside the frame as seen, or less than a finger's width outside it.
    var full = new Vector2(16f / 9, 1); var c = Corners(); bool inside = true; float near = 9; for (int n = 0; n < 4; n++) { Vector2 a = c[n] * full, d = c[(n + 1) % 4] * full - a, p = at * full - a; inside &= d.X * p.Y - d.Y * p.X >= 0; near = Math.Min(near, Vector2.Distance(p, d * Math.Clamp(Vector2.Dot(p, d) / Math.Max(1e-8f, d.LengthSquared()), 0, 1))); } return inside || near < .050f;
}
Vector3 OnGrate(int grain, Vector2 at, float lift, bool release = false, MeatLarder.Thing? find = null, bool slab = false)
{
    var f = scene.Fire!; var middle = slab ? MeatKitchen.Hearth : f.NetMiddle; var size = slab ? MeatKitchen.Slab : MeatFire.NetHalf; float top = slab ? f.SlabTop : f.Top; bool Upon(Vector3 p) => slab ? f.OnSlab(p) : f.OnNet(p); int piece = grain < 0 ? -1 : soft.PieceOf(grain); var box = new Dictionary<int, (Vector2 Low, Vector2 High)>(); foreach (int i in volume.Some(13)) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var q && soft.At(i) is var g && (q == piece || Upon(g))) { var b = box.GetValueOrDefault(q, (new(9), new(-9))); var v = new Vector2(g.X, g.Z); box[q] = (Vector2.Min(b.Item1, v), Vector2.Max(b.Item2, v)); }
    // Include the other finds only for the final placement, not in the drag preview.
    if (release)
    {
        var food = scene.Larder!;
        void Reserve(MeatLarder.Thing t, Vector3 at2)
        {
            if (t == find || !Upon(at2)) return;
            var centre = new Vector2(at2.X, at2.Z); var halfSize = t.Room(.5f); // they may touch: the finger, not the free room, says how near
            box[-2 - t.Id] = (centre - halfSize, centre + halfSize);
        }
        foreach (var t in food.Things) if (t.Eaten < 0 && !t.Held && t.Spit is null && !food.Inside(t)) Reserve(t, t.At); if (slab && !food.PotHeld && food.OnStone) box[-1] = (new Vector2(food.Pot.X, food.Pot.Z) - new Vector2(MeatLarder.Inner), new Vector2(food.Pot.X, food.Pot.Z) + new Vector2(MeatLarder.Inner));
        foreach (var travel in sent) if (!travel.Pot) Reserve(travel.Thing, travel.To);
        foreach (int p in food.Potted) box.Remove(p);
    }
    var half = find is not null ? find.Room(.8f) : box.TryGetValue(piece, out var own) ? (own.High - own.Low) / 2 : new(.03f); var room = Vector2.Max(size - half, Vector2.Zero); var want = Vector2.Clamp(Level(at, top) is var l ? new Vector2(l.X, l.Z) - middle : default, -room, room);
    var best = want; float least = float.MaxValue; for (int x = -8; x <= 8; x++) for (int z = slab ? -6 : -2; z <= (slab ? 6 : 2); z++) { var p = x == 0 && z == 0 ? want : Vector2.Clamp(want + new Vector2(x, z * 1.5f) * .014f, -room, room); float cost = (p - want).Length(); foreach (var (q, b) in box) if (q != piece) { var over = half + (b.High - b.Low) / 2 - Vector2.Abs(p + middle - (b.High + b.Low) / 2); if (over.X > 0 && over.Y > 0) cost += 5 * Math.Min(over.X, over.Y); } if (cost < least - 1e-5f) (best, least) = (p, cost); }
    return new(middle.X + best.X, top + lift, middle.Y + best.Y);
}
// The flat stone: under the finger, or less than its breadth beside the edge.
Vector2[] Slab4() { var f = scene.Fire!; var h = MeatKitchen.Hearth; var s = MeatKitchen.Slab; Vector2 C(int x, int z) => Screen(new(h.X + x * s.X, f.SlabTop, h.Y + z * s.Y)); return [C(-1, -1), C(1, -1), C(1, 1), C(-1, 1)]; }
bool BySlab(Vector2 at) { var p = Level(at, scene.Fire!.SlabTop); return MeatKitchen.OnSlab(new(p.X, p.Z), .022f); }
// The pot stands on its left or its right half, whichever is nearer and free.
Vector3? SlabStand(Vector2 at)
{
    var f = scene.Fire!; var l = scene.Larder!; var p = Level(at, f.SlabTop); Vector3? best = null; float least = 9; foreach (float x in new[] { -.050f, .050f, 0 })
    {
        var to = new Vector3(MeatKitchen.Hearth.X + x, f.SlabTop, MeatKitchen.Hearth.Y); bool free = true; foreach (var t in l.Things) if (!t.Held && !t.Borne && t.Eaten < 0 && t.Spit is null && !l.Inside(t) && f.OnSlab(t.At, .02f) && t.Near(to) is var q && Vector2.Distance(new(q.X, q.Z), new(to.X, to.Z)) < MeatLarder.Inner + t.Wide * .8f) free = false;
        for (int i = 0; free && i < volume.Inside.Length; i += 23) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var m && !l.Potted.Contains(m) && soft.At(i) is var g && f.OnSlab(g, .02f) && Vector2.Distance(new(g.X, g.Z), new(to.X, to.Z)) < MeatLarder.Inner + .004f) free = false;
        float off = MathF.Abs(p.X - to.X) + (x == 0 ? .02f : 0); if (free && off < least) (best, least) = (to, off);
    }
    return best;
}
// Over the embers it is drawn to the middle: from their edge and from the logs there it would slide off.
Vector3 Bedded(Vector3 p, float lift) { var f = scene.Fire!; if (!f.Over(p)) return p; p = new(f.Middle.X + (p.X - f.Middle.X) * .35f, 0, f.Middle.Y + .01f + (p.Z - f.Middle.Y) * .25f); return p with { Y = Floor(p) + lift }; }
// ---- the knife: seen from straight above, a line is drawn, and when the finger lets go the blade falls along it, plumb down ----
Vector2? Flat(Vector2 at) { var (o, d) = scene.Ray(at); if (d.Y > -.05f) return null; var p = o + d * (((sheet5 ?? scene.Target.Y) - o.Y) / d.Y); return new(p.X, p.Z); }
Vector2 Seen(Vector2 p) => Screen(new(p.X, sheet5 ?? scene.Target.Y, p.Y));
MeatLine? Drawn(Vector2 from, Vector2 to) => Flat(from) is { } a && Flat(to) is { } b && Vector2.Distance(a, b) > .012f ? new(a, b, lumps) : null;
// Meat and finds, all that the knife can part. A find has a number below -1.
int PieceIn(MeatLine.Lump l) => l.Grain < 0 ? -2 : soft.PieceOf(l.Grain);
MeatLarder.Thing? FindOf(int grain) => scene.Larder!.Things.FirstOrDefault(t => -1 - t.Id == grain);
List<MeatLine.Lump> Cuttable()
{
    var all = Lumps(); var l = scene.Larder!;
    all.RemoveAll(m => l.Potted.Contains(soft.PieceOf(m.Grain)));
    foreach (var t in l.Things) if (!t.Held && t.Eaten < 0 && !l.Inside(t) && t.Drawn is { } drawn && t.Wide > .008f && t.Spit is null && !l.Shut(t))
    {
        var v = drawn.Mesh.Vertices.Select(q => Vector3.Transform(q.Position, drawn.World)).ToArray(); var at = new List<Vector2>(v.Select(q => new Vector2(q.X, q.Z))); var idx = drawn.Mesh.Indices; for (int n = 0; n + 1 < idx.Length; n += 3) { var (a, b) = (v[(int)idx[n]], v[(int)idx[n + 1]]); if (Vector3.DistanceSquared(a, b) > .005f * .005f) for (int k = 1; k < 5; k++) at.Add(Vector2.Lerp(new(a.X, a.Z), new(b.X, b.Z), k / 5f)); }
        all.Add(new(-1 - t.Id, [.. at], MeatLarder.Weigh(t) / at.Count, v.Min(q => q.Y), v.Max(q => q.Y)));
    }
    return all;
}
static T Timed<T>(string what, Func<T> of) { long lag = Lag.Now; var made = of(); Lag.Lap(what, ref lag); return made; }
// Every lump that is not on a stick.
List<MeatLine.Lump> Lumps()
{
    // Grains that follow each other mostly lie in the same lump: it is looked up only where that changes.
    const int each = 3; long lag = Lag.Now; var all = new Dictionary<int, (int Grain, List<Vector2> At, float Low, float High)>(); var inside = volume.Inside; int was = -1; (int Grain, List<Vector2> At, float Low, float High) one = default;
    HashSet<int>? pinned = pole7 is { Occupied: true } ? [.. pole7.Loads.Select(q => soft.PieceOf(q.Grain))] : null;
    foreach (int i in volume.Some(each)) if (inside[i] && soft.PieceOf(i) is >= 0 and var p && (p == was || pinned?.Contains(p) != true)) { if (p != was) { if (was >= 0) all[was] = one; if (!all.TryGetValue(p, out one)) all[p] = one = (i, [], float.MaxValue, float.MinValue); was = p; } var g = soft.At(i); one.At!.Add(new(g.X, g.Z)); one.Low = Math.Min(one.Low, g.Y); one.High = Math.Max(one.High, g.Y); }
    if (was >= 0) all[was] = one;
    if (Flow6() && all.Count + (pinned?.Count ?? 0) < soft.Pieces.Count)
        foreach (var (piece, grain) in soft.LiveCells())
        {
            if (all.ContainsKey(piece) || pinned?.Contains(piece) == true) continue;
            var v = soft.At(grain);
            all[piece] = (grain, [new(v.X, v.Z)], v.Y, v.Y);
        }
    Lag.Lap("lumps", ref lag);
    return [.. all.Where(l => !scene.Spits.Any(s => s.Carries(l.Key))).Select(l => new MeatLine.Lump(l.Value.Grain, [.. l.Value.At], (float)(each * volume.H * volume.H * volume.H * 1.06e6), l.Value.Low, l.Value.High))];
}
// A line drawn along the place where the hide still holds: the knife goes there and loosens it, and no meat is cut.
bool Skins(MeatLine l) => (volume.Ribs || MeatFlank.On) && scene.Skin is { } hide && l.Length > .02f && hide.Along(l.Start, l.At(l.Length)) is var on && on > .022f && on > .45f * l.Length;
// What a line means where there are ribs: beside one it slips into the gap, on one it is stopped, and along the bone of a lying cutlet it takes that out.
(MeatLine Line, float? Stop, int Bare) Ribbed(MeatLine at)
{
    if (!volume.Ribs && !(MeatFlank.On && MeatFlank.Hip && MeatFlank.Racks)) return (at, null, -1); float? stop = null; var line = at; foreach (var part in at.Parts.ToArray()) if (part.Of.Grain >= 0 && soft.RibsOf(soft.PieceOf(part.Of.Grain)) is { Count: > 0 } ribs)
    {
        (float Off, int Which) near = (9, -1); bool across = false; float top = float.MinValue; for (int n = 0; n < ribs.Count; n++)
        {
            var (_, a, b, up) = ribs[n]; if (!volume.Ribs && drawn5 is { } high5) (a, b) = (Level5(a, high5), Level5(b, high5)); Vector2 p = new(a.X, a.Z), q = new(b.X, b.Z), way = q - p; float l = way.Length(); if (l < .03f) continue; way /= l; float same = Vector2.Dot(way, at.Way);
            if (MathF.Abs(same) < .82f)
            {
                // It crosses the bone somewhere.
                float s = Vector2.Dot(p - at.Start, at.Side), t = Vector2.Dot(q - at.Start, at.Side); if (s * t < 0) { float k = s / (s - t); var on = Vector3.Lerp(a, b, k); float along = Vector2.Dot(new Vector2(on.X, on.Z) - at.Start, at.Way); if (along > part.From - .01f && along < part.To + .01f && along > -.005f && along < at.Length + .005f) { across = true; top = Math.Max(top, on.Y + .004f); } } continue;
            }
            // Beside it, measured where the line runs over the meat.
            var m = at.At((Math.Max(0, part.From) + Math.Min(at.Length, part.To)) / 2) - (p + q) / 2; float off = m.X * -way.Y + m.Y * way.X; if (MathF.Abs(off) < MathF.Abs(near.Off)) near = (off, n);
        }
        if (across) { stop = Math.Max(stop ?? top, top); continue; } if (near.Which < 0) continue; var rib = ribs[near.Which]; var dir = Vector2.Normalize(new Vector2(rib.B.X, rib.B.Z) - new Vector2(rib.A.X, rib.A.Z)); if (Vector2.Dot(dir, at.Way) < 0) dir = -dir;
        if (MathF.Abs(rib.Up.Y) < .6f) { if (volume.Ribs && ribs.Count == 1 && MathF.Abs(near.Off) < .013f) return (at, null, rib.Rib); continue; }
        if (volume.Ribs && MathF.Abs(near.Off) < .0032f) { stop = Math.Max(stop ?? -9, Math.Max(rib.A.Y, Math.Max(rib.B.Y, (rib.A.Y + rib.B.Y) / 2 + .012f)) + .003f); continue; }
        // The middle of the gap on that side, or just beside the last bone.
        Vector2 mine = new((rib.A.X + rib.B.X) / 2, (rib.A.Z + rib.B.Z) / 2), side = Vector2.Normalize(new(-(rib.B.Z - rib.A.Z), rib.B.X - rib.A.X)) * MathF.Sign(near.Off); var other = ribs.Where(r => r.Rib != rib.Rib).Select(r => new Vector2((r.A.X + r.B.X) / 2, (r.A.Z + r.B.Z) / 2)).Where(c => Vector2.Dot(c - mine, side) is > .004f and < .034f).OrderBy(c => Vector2.Distance(c, mine)).ToArray();
        var through = other.Length > 0 ? (mine + other[0]) / 2 : mine + side * Math.Max(.0095f, MathF.Abs(near.Off)); float half = Math.Max(at.Length / 2, .075f); line = new(through - dir * half, through + dir * half, lumps.Where(u => at.Parts.Any(p => p.Of == u)));
    }
    return (line, stop, -1);
}
// Where a place is seen on the level sheet on which a line was drawn.
Vector3 Level5(Vector3 v, float high) { var (eye, way) = scene.Ray(Screen(v)); return MathF.Abs(way.Y) < .2f ? v : eye + way * ((high - eye.Y) / way.Y); }
void Chop(MeatLine at)
{
    var (meant, stop, bare) = Ribbed(at); if (bare >= 0) { boning = (0, at, bare); learnt = true; sound?.Slice(); return; } boneTop = stop; if (args.Contains("--say")) Console.WriteLine($"cut from {at.Start} to {at.At(at.Length)}, meant {meant.Start} to {meant.At(meant.Length)}, bone at {stop}"); if (meant.Parts.Count > 0) at = meant;
    var own = at.Parts.Where(p => p.Of.Grain >= 0).Select(p => soft.PieceOf(p.Of.Grain)).ToHashSet(); var chosen = new bool[volume.Inside.Length]; for (int i = 0; i < chosen.Length; i++) chosen[i] = volume.Inside[i] && own.Contains(soft.PieceOf(i));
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
        long fallStart = Stopwatch.GetTimestamp();
        if (Flow6() && sawing6 is { } planned)
        {
            if (n == fall) { soft.Apply(planned, true); sawing6 = null; }
        }
        else
        {
            var (a, b) = Edge(c.At, (n - reach) / (float)(fall - reach)); soft.Chosen = c.Chosen; if (n == reach + 1) { soft.LiftBlade(); scene.Skin?.LiftBlade(); var (a0, b0) = Edge(c.At, 0); soft.Slice(a0, b0); scene.Skin?.Cut(a0, b0, a, b); } else { var (a1, b1) = Edge(c.At, (n - 1 - reach) / (float)(fall - reach)); scene.Skin?.Cut(a1, b1, a, b); } long lag7 = Lag.Now; soft.Slice(a, b); Lag.Lap("fall: slice", ref lag7); if (MeatFlank.On && n == fall && boneTop is null) { int threads6 = soft.Through(a, b, c.Chosen); if (args.Contains("--say")) Console.WriteLine($"along the bone: threads left behind the blade {threads6}, once more {soft.Through(a, b, c.Chosen)}, from {a * 1000:F0} to {b * 1000:F0}, parts {string.Join(", ", soft.Pieces.Count)}"); } Lag.Lap("fall: through", ref lag7);
        }
        soft.PokeEnd(); scene.Refresh(); falling.Add(Stopwatch.GetElapsedTime(fallStart).TotalMilliseconds); soft.Chosen = null; if (n % 4 == 0) Feel(.2f); if (n < fall) return c with { Tick = n };
        // What lies on one side goes a little to that side, the lighter the further.
        long lag8 = Lag.Now; soft.LiftBlade(); scene.Skin?.LiftBlade(); if (boneTop is not null) { sound?.Bone(); Say("", "骨に当たった。骨と骨の間なら切れる"); } else sound?.Rock(); Feel(1); var inward = Vector3.Zero; var sums = new Dictionary<int, (Vector3 Sum, int Many)>(); var sides = new Dictionary<int, (int Grain, int Left, int Right)>(); for (int i = 0; i < c.Chosen.Length; i += 3) if (c.Chosen[i] && soft.PieceOf(i) is >= 0 and var p) { var g = soft.At(i); var m8 = sums.GetValueOrDefault(p); sums[p] = (m8.Sum + g, m8.Many + 1); bool left = Vector2.Dot(new Vector2(g.X, g.Z) - c.At.Start, c.At.Side) > 0; var s = sides.GetValueOrDefault(p, (i, 0, 0)); sides[p] = (s.Item1, s.Item2 + (left ? 1 : 0), s.Item3 + (left ? 0 : 1)); }
        float all = sides.Values.Sum(s => s.Left + s.Right); var way = new Vector3(c.At.Side.X, 0, c.At.Side.Y); var finds = new List<(int, Vector3)>(); if (scene.Larder!.Things.Count >= MeatLarder.Most && c.At.Parts.Any(p => p.Of.Grain < 0)) Say("", "これ以上は細かく切れない"); foreach (var part in c.At.Parts) if (part.Of.Grain < 0 && FindOf(part.Of.Grain) is { } find && scene.Larder!.Part(find, new(c.At.Start.X, 0, c.At.Start.Y), way, MeatScene.Hash) is { } two) { scene.Dish?.Halved(find, two.Left, two.Right); finds.Add((-1 - two.Left.Id, way * (.005f / open))); finds.Add((-1 - two.Right.Id, way * (-.005f / open))); }
        // A half that would tip over the brim of the rock takes the other along, away from the brim.
        foreach (var (sum, many) in sums.Values) { var m = sum / many; if (m.Y < scene.BoardTop - .005f || MathF.Abs(m.X) > soft.BoardHalf.X + .02f || MathF.Abs(m.Z) > soft.BoardHalf.Y + .02f) continue; var safe = soft.BoardHalf - new Vector2(.045f); var need = new Vector3(Math.Clamp(m.X, -safe.X, safe.X) - m.X, 0, Math.Clamp(m.Z, -safe.Y, safe.Y) - m.Z); if (MathF.Abs(need.X) > MathF.Abs(inward.X)) inward.X = need.X; if (MathF.Abs(need.Z) > MathF.Abs(inward.Z)) inward.Z = need.Z; }
        Lag.Lap("fall: aside", ref lag8); return c with { Tick = n, Apart = [.. finds, .. sides.Values.Where(s => Math.Min(s.Left, s.Right) < .1f * (s.Left + s.Right)).Select(s => (s.Grain, way * ((s.Left > s.Right ? 1 : -1) * (.003f + .012f * (1 - (s.Left + s.Right) / all)) / open) + inward / open))] };
    }
    if (n <= fall + open) foreach (var (grain, by) in c.Apart) if (grain >= 0) soft.Shift(soft.PieceOf(grain), by); else if (FindOf(grain) is { } half) half.At += by; return n > fall + open ? Freed(c.At) : c with { Tick = n };
}
// Every cutlet with one rib that still stands falls over, away from the others.
(int, MeatLine, bool[], (int, Vector3)[])? Freed(MeatLine at)
{
    if (Flow6()) soft.SettleCuts();
    if (volume.Ribs) foreach (var part in at.Parts) if (part.Of.Grain >= 0) for (int rib = 0; rib < MeatRib.Racks * MeatRib.Count; rib++) if (RibPiece(rib) is >= 0 and var p && soft.RibsOf(p) is { Count: 1 } one && MathF.Abs(one[0].Up.Y) > .6f && (one[0].A + one[0].B) / 2 is var m && MathF.Abs(Vector2.Dot(new Vector2(m.X, m.Z) - at.Start, at.Side)) < .03f && Vector2.Dot(new Vector2(m.X, m.Z) - at.Start, at.Way) is var along && along > 0 && along < at.Length) tipping.Add((rib, new Vector3(at.Side.X, 0, at.Side.Y) * MathF.Sign(Vector2.Dot(new Vector2(m.X, m.Z) - at.Start, at.Side)), 0));
    return null;
}
// The handle is on the side of the line that is nearer to the viewer, or to the right; true: where the line was begun.
bool Turned(MeatLine l) { var d = Seen(l.At(l.Length)) - Seen(l.At(0)); return d.Y + .3f * d.X < 0; }
// The sharp edge on its way down, a little longer than the meat it parts. Pushed forward the point goes in first, drawn back the heel follows, and at the bottom it lies level.
(Vector3 A, Vector3 B) Edge(MeatLine l, float t)
{
    float down = t < .35f ? .32f * Smooth(t / .35f) : .32f + .68f * Smooth((t - .35f) / .65f), lean = .013f * MathF.Sin(MathF.Min(1, t / .75f) * MathF.PI) * (Turned(l) ? -1 : 1), high = l.Parts.Max(p => p.Of.High) + .004f, low = boneTop is { } bone ? Math.Min(high, bone) : l.Parts.Min(p => p.Of.Low) - .006f, y = float.Lerp(high, low, down);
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
    bool other = Turned(l); var tip = l.At(other ? 0 : l.Length); var p = l.At(other ? -.25f : l.Length + .25f); float y = (sheet5 ?? scene.Target.Y) + .012f; return (new(p.X, y + .03f, p.Y), new(tip.X, y, tip.Y), Vector3.Normalize(new(l.Side.X * turned, -1, l.Side.Y * turned)));
}
void Feel(float strong) => MeatProgram.Tap?.Invoke(strong);
(Vector2 From, Vector2 To)? Lesson()
{
    if (learnt || shown is not { } way || !armed || before is null || glide is not null || chop is not null || playing is { Lining: true }) return null; float t = (tick - taken) / 60f % 2.4f; return t < 1.9f ? (way.A, Vector2.Lerp(way.A, way.B, .06f + .94f * Smooth((t - .3f) / 1.1f))) : null;
}
MeatAim Shape(int grain)
{
    long t = Stopwatch.GetTimestamp(); var view = scene.Camera().ViewProjection;
    // On the deer the line round a lump that nobody holds is drawn again only now and then: a large one costs a tenth of a picture.
    if (MeatKitchen.Hunt && held is null && turning is null) { int now = tick; if (kept6.Aim is { } same && kept6.Grain == grain && kept6.Version == soft.Version && kept6.View == view && now >= kept6.Tick && now - kept6.Tick < (soft.Asleep(soft.CellOf(grain)) ? 12 : 3)) return same; var made = Shaped(grain, view, t); kept6 = (grain, soft.Version, now, view, made); return made; }
    return Shaped(grain, view, t);
}
MeatAim Shaped(int grain, Matrix4x4 view, long t)
{
    var aim = scene.Outline(soft.PieceOf(grain), view);
    double ms = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
    Lag.Add("frame: outline", ms);
    shaping.Add(ms); if (shaping.Count > 4000) shaping.Clear();
    return aim;
}
void Fly((float Yaw, float Pitch, float Distance, Vector3 Target) to, bool aroundDeer = false)
{
    if (MeatKitchen.Hunt) to.Yaw = scene.Yaw + MathF.IEEERemainder(to.Yaw - scene.Yaw, MathF.Tau);
    glideTo = to;
    flightLength7 = !aroundDeer ? 20 : MathF.Abs(to.Yaw - scene.Yaw) > 1.75f ? 32 : 26;
    glide = (0, (scene.Yaw, scene.Pitch, scene.Distance, scene.Target));
}
// ---- close by: only the player brings the camp nearer. From afar a vessel is one thing with all that is in it; from close by what lies in it can be taken ----
bool Big() => scene.Distance < Closeness && before is null;
// The place in the middle of the picture, when it is close.
(MeatSpit? Stick, int Grain)? Near()
{
    if (!Big() || scene.Larder is not { } l || scene.Dish is not { } d || scene.Fire is not { } f) return null; var t = new Vector2(scene.Target.X, scene.Target.Z); float To(Vector2 at, float wide) => Vector2.Distance(t, at) - wide;
    var (far, place) = new[] { (To(new(l.Pot.X, l.Pot.Z), MeatLarder.Inner), Kettle), (To(d.Middle, MeatDish.Edge), Plate), (Math.Min(To(f.Middle, .13f), To(f.NetMiddle, .06f)), Blaze) }.MinBy(q => q.Item1);
    if (far > .06f) { int other = Region(scene.Target); return other is Rock or Herbs ? (null, other) : null; } if (place != Blaze) return (null, place);
    var hot = Roasting(); return hot.Count > 0 && hot.All(q => q.Stick is not null) ? (hot[0].Stick, -1) : (null, Blaze);
}
// The plate is watched like a roast, with what lies on it: put in order, salted, sliced and eaten there.
// A lump that hangs over the edge belongs to the plate only if its middle is there: the same lumps go along when the plate is carried.
bool PlateHas(int grain) { int piece = soft.PieceOf(grain); if (piece < 0) return false; if (dished.Tick != tick) dished = (tick, []); if (!dished.Has.TryGetValue(piece, out bool has)) { var sum = Vector3.Zero; int many = 0; foreach (int i in volume.Some(29)) if (volume.Inside[i] && soft.PieceOf(i) == piece) { sum += soft.At(i); many++; } dished.Has[piece] = has = scene.Dish!.Over(many == 0 ? soft.At(grain) : sum / many, .010f); } return has; }
bool OnPlate(int grain) => soft.PieceOf(grain) is >= 0 and var piece &&
    (Flow6() ? soft.IsServed(piece) : scene.Dish!.Over(soft.At(grain)));
bool Served() { foreach (int i in volume.Some(37)) if (volume.Inside[i] && OnPlate(i)) return true; return scene.Larder!.Things.Any(OnDish); }
bool OnDish(MeatLarder.Thing t) => !t.Held && t.Spit is null && t.Eaten < 0 && scene.Dish!.Over(t.At) && !scene.Larder!.Inside(t);
// ---- mushrooms, herbs and the pot --------------------------------------------------------------------------------------------
// Whether a finger there means the pot: over its opening, or less than a finger's width beside it.
bool ByPot(Vector2 at) { var l = scene.Larder!; if (l.PotHeld) return false; var ray = scene.Ray(at); if (l.PickPot(ray.Origin, ray.Direction) is { Open: true }) return true;
    if (PotOnNet() && Within(at)) return false;
    var full = new Vector2(16f / 9, 1); var middle = Screen(l.Pot + new Vector3(0, MeatLarder.Tall, 0)); float wide = Vector2.Distance(Screen(l.Pot + new Vector3(MeatLarder.Inner, MeatLarder.Tall, 0)) * full, middle * full); var d = (at - middle) * full; d.Y *= 1.25f; return d.Length() < wide + .030f; }
bool Tight(Vector3 at) => scene.Larder!.InPot(at);
bool Fits(int grain) { int piece = soft.PieceOf(grain); if (piece < 0 || Bony(piece)) return false; Vector2 sum = default; int many = 0; foreach (int i in volume.Some(7)) if (volume.Inside[i] && soft.PieceOf(i) == piece) { var p = soft.At(i); sum += new Vector2(p.X, p.Z); many++; } sum /= Math.Max(1, many); float far = 0; foreach (int i in volume.Some(7)) if (volume.Inside[i] && soft.PieceOf(i) == piece) { var p = soft.At(i); far = Math.Max(far, Vector2.Distance(new(p.X, p.Z), sum)); } return far < MeatLarder.Inner * .94f; }
// Within an arm's length of the camp; in the wide kitchen all along it, though not into what stands there.
Vector3 Reach(Vector3 p, float wide = .02f)
{
    if (MeatKitchen.On) { var q = MeatKitchen.Reach(new(p.X, p.Z), wide); return new(q.X, 0, q.Y); }
    var off = new Vector2(p.X - .22f, p.Z - .16f); if (off.Length() > .72f) off *= .72f / off.Length(); return new(off.X + .22f, 0, off.Y + .16f);
}
// A ray grazing the horizon still points towards an edge of the reachable ground.
Vector3 DropPoint(Vector2 at, float lift)
{
    if (Place(at, lift) is { } p) return p;
    var end = Level(at, scene.Fire!.Ground);
    var ground = Reach(end);
    return ground with { Y = Floor(ground) + lift };
}
bool BareSeat(Vector2 at) => scene.Dish!.AtSeat(Level(at, scene.Dish.SeatTop));
Vector3 FoodPlace(Vector2 at, Vector2 grip, float lift, bool release)
{
    var d = scene.Dish!;
    if (release && BareSeat(at))
    {
        Say("", "席へは皿ごと運ぼう");
        return new(d.Middle.X, d.Floor + lift, d.Middle.Y);
    }
    if (AtPlate(at))
    {
        var p = Level(at + grip, d.Floor);
        var offset = new Vector2(p.X, p.Z) - d.Middle;
        if (offset.Length() > MeatDish.Level + .01f) offset *= (MeatDish.Level + .01f) / offset.Length();
        return new(d.Middle.X + offset.X, d.Floor + lift, d.Middle.Y + offset.Y);
    }
    // Let go at the very edge it still comes to lie in the picture, where it can be taken again.
    var seen = at + grip; if (release) seen = Vector2.Clamp(seen, new(.04f, .06f), new(.96f, .92f));
    return Bedded(DropPoint(seen, lift), lift);
}
Vector3 MeatGoal(int grain, Vector2 at, Vector2 grip, float lift, bool release)
{
    var l = scene.Larder!;
    bool overPot = ByPot(at);
    potting = overPot && (heldFits ??= Fits(grain));
    grating = !potting && (ByGrate(at) || ByGrate(at + grip));
    if (potting) return l.Pot + new Vector3(0, lift + (release ? MeatLarder.Bottom + .002f : MeatLarder.Tall + .012f), 0);
    float high = lift + (release ? .003f : .030f);
    if (overPot && release) Say("", "大きくて鍋に入らない。切り分けよう");
    if (grating) return OnGrate(grain, at + grip, high, release);
    if (!overPot && !AtPlate(at) && BySlab(at)) return OnGrate(grain, at + grip, high, release, null, true);
    if (!overPot) return FoodPlace(at, grip, high, release);
    // Keep an oversized roast outside the wall even when the finger was over the centre.
    var aim = Level(at, l.Rim) - l.Pot; aim.Y = 0;
    if (aim.LengthSquared() < .0001f) aim = (soft.At(grain) - l.Pot) with { Y = 0 };
    var beside = l.Pot + (aim.LengthSquared() < .0001f ? Vector3.UnitZ : Vector3.Normalize(aim)) * (MeatLarder.Inner + .10f);
    return beside with { Y = Floor(beside) + high };
}
bool Netted()
{
    // A crumb is no roast: only what weighs three grams or more takes the grate.
    var l = scene.Larder!; var f = scene.Fire!; var many = new Dictionary<int, int>(); foreach (int i in volume.Some(7)) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var p && f.OnNet(soft.At(i)) && !l.Potted.Contains(p)) many[p] = many.GetValueOrDefault(p) + 1;
    return many.Values.Any(n => n * 7 * .00848f >= 3) || l.Things.Any(t => t.Eaten < 0 && !t.Held && f.OnNet(t.At) && !l.Inside(t));
}
// Where the pot would stand. At the fire that is on the grate or on the stones beside it, whichever is nearer; what roasts on the grate keeps its place, and the pot takes the stones.
Vector3 AtNet() { var f = scene.Fire!; return new(f.NetMiddle.X, f.Top, f.NetMiddle.Y); }
Vector3 AtStones() { var f = scene.Fire!; return new(f.Hearth.X, f.HearthTop, f.Hearth.Y); }
bool PotOnNet() { var l = scene.Larder!; var f = scene.Fire!; return !(l.PotHeld && settling is null) && Vector2.Distance(new(l.Pot.X, l.Pot.Z), f.NetMiddle) < MeatLarder.Inner + .03f && l.Pot.Y > f.Top - .02f; }
// Something is to lie on the grate while the pot stands there: the pot moves over to the stones.
void PotAside() { var l = scene.Larder!; if (settling is not null || l.PotHeld) return; l.LiftPot(); settling = (AtStones(), false); Say("", "鍋を隣の石へ移した"); }
Vector3 Stand(Vector2 at) { var f = scene.Fire!; if (BySlab(at)) return SlabStand(at) ?? new(MeatKitchen.Hearth.X, f.SlabTop + .05f, MeatKitchen.Hearth.Y); if (ToSeat(at)) return new(scene.Dish!.Seat!.Value.X, scene.Dish.SeatTop, scene.Dish.Seat.Value.Y); var p = Level(at, f.Top); if (ByGrate(at) || Vector2.Distance(new(p.X, p.Z), f.Middle) < .24f) return Netted() || !Within(at) && Vector2.Distance(Screen(AtStones()) * new Vector2(16f / 9, 1), at * new Vector2(16f / 9, 1)) < Vector2.Distance(Screen(AtNet()) * new Vector2(16f / 9, 1), at * new Vector2(16f / 9, 1)) ? AtStones() : AtNet(); p = DropPoint(at, 0); return p with { Y = scene.Larder!.PotFloorAt(p) }; }
void Things(Hand hand, PointerEventKind kind, bool tap, bool done)
{
    var l = scene.Larder!; if (hand.Thing is { } t)
    {
        if (!hand.Still && !t.Held) { t.Held = true; t.Below = float.NegativeInfinity; } if (!done) return; hand.Thing = null; grating = false;
        if (!t.Held)
        {
            // A tap turns it over where it lies.
            if (tap && !l.Inside(t) && (MeatLarder.Mushroom(t.What) || t.What == MeatLarder.Kind.Yamame && !l.InCrate(t))) t.Over = !t.Over;
            else if (tap && l.Inside(t)) Say("", "具を引くと鍋から取り出せる");
            return;
        }
        // A quick finger lets go before the thing has caught up: it still goes where the finger was.
        if (kind == PointerEventKind.Up && Onto(hand.Last) is { } rod && rod.Takes(t)) { sent.Add((t, new(.02f, scene.BoardTop + .012f, .13f), false, tick)); threads = (rod, t); return; }
        if (kind == PointerEventKind.Up) { var (to2, pot2, net2) = Bound(t, hand.Last, hand.Grip, true); if (net2 && PotOnNet()) { PotAside(); sent.Add((t, to2, false, tick)); return; } if (pot2 || Vector2.Distance(new(to2.X, to2.Z), new(t.At.X, t.At.Z)) > .006f) { sent.Add((t, pot2 ? to2 - l.Pot : to2, pot2, tick)); return; } }
        t.Held = false; return;
    }
    if (hand.Stirring)
    {
        // The opening stirs. A drag begun on the wall carries the pot even from close by.
        if (!hand.Still) { var m = Screen(new Vector3(l.Pot.X, l.Surface, l.Pot.Z)); var full = new Vector2(16f / 9, 1); Vector2 a = (hand.Sown == default ? hand.Last : hand.Sown) * full - m * full, b = hand.Last * full - m * full; if (a.Length() > .03f && b.Length() > .03f) { float round = Math.Clamp(MathF.Atan2(a.X * b.Y - a.Y * b.X, Vector2.Dot(a, b)), -.2f, .2f); l.Stir(round); if (MathF.Abs(round) > .015f && l.Water > .01f) sound?.Stir(); } } hand.Sown = hand.Last; if (done)
        {
            hand.Pot = hand.Stirring = false; hand.Sown = default;
            if (kind == PointerEventKind.Up && (tap || !l.Things.Any(l.Inside))) Say("", "鍋は縁を引くと運べる");
        } return;
    }
    if (!hand.Still && !l.PotHeld && (!done || kind == PointerEventKind.Up)) l.LiftPot();
    if (!done) return;
    hand.Pot = false;
    if (!l.PotHeld) { if (tap && !Big() && InPotNow()) Say("", Zooms("中の具をつかめる")); return; }
    if (kind != PointerEventKind.Up) { settling = (hand.From, false); return; }
    var to = Stand(hand.Last);
    bool seat = ToSeat(hand.Last);
    if (seat && !InPotNow()) { Say("", "鍋に何か入れてから運ぶ"); settling = (hand.From, false); return; }
    bool stone = !seat && BySlab(hand.Last); if (stone && SlabStand(hand.Last) is null) { Say("", "焼き石がふさがっている"); settling = (hand.From, false); return; }
    if (!seat && !stone && to != AtNet() && to != AtStones()) to = RestVessel(to, hand.From, false);
    if (to == AtStones() && Netted() && ByGrate(hand.Last)) Say("", "網がふさがっているので、隣の石にのせた");
    settling = (to, seat);
}
bool InPotNow() => scene.Larder!.Potted.Count > 0 || scene.Larder.Things.Any(scene.Larder.Inside);
// Where a find that the finger carries belongs, and whether that is the pot or the grate.
(Vector3 To, bool Pot, bool Net) Bound(MeatLarder.Thing t, Vector2 at, Vector2 grip, bool release = false)
{
    var l = scene.Larder!; var f = scene.Fire!; bool pot = ByPot(at), net = !pot && ByGrate(at); Vector3 goal;
    if (pot) { var p = Level(at, l.Rim); var d = new Vector2(p.X - l.Pot.X, p.Z - l.Pot.Z); float most = Math.Max(0, MeatLarder.Inner - t.Wide - t.Long); if (d.Length() > most) d *= most / d.Length(); goal = new(l.Pot.X + d.X, l.Rim + .030f, l.Pot.Z + d.Y); }
    else if (net && release) goal = OnGrate(-1, at + grip, .022f, true, t);
    else if (net) { var p = Level(at + grip, f.Top); var room = Vector2.Max(Vector2.Zero, MeatFire.NetHalf - t.Room(.8f)); goal = new(f.NetMiddle.X + Math.Clamp(p.X - f.NetMiddle.X, -room.X, room.X), f.Top + .022f, f.NetMiddle.Y + Math.Clamp(p.Z - f.NetMiddle.Y, -room.Y, room.Y)); }
    else if (!AtPlate(at) && BySlab(at)) goal = OnGrate(-1, at + grip, release ? .010f : .022f, release, t, true);
    else { goal = FoodPlace(at, grip, .030f, release); goal.Y = Math.Max(goal.Y, t.Below + .020f); /* over the meat, not through it */ }
    return (goal, pot, net);
}
// One step of the way there, over the rims of things.
void Bring(MeatLarder.Thing t, Vector3 goal, bool pot)
{
    var l = scene.Larder!; if (t.Long > 0 && (scene.Fire!.OnNet(goal with { Y = scene.Fire.Top }, .02f) || MeatKitchen.OnSlab(new(goal.X, goal.Z), .02f))) { /* across the bars it finds room */ float turn = MathF.IEEERemainder(t.Yaw, MathF.PI); t.Yaw -= turn * .14f; }
    if (Vector2.Distance(new(goal.X, goal.Z), new(t.At.X, t.At.Z)) > .05f) goal.Y = Math.Max(goal.Y, scene.BoardTop + .045f); if (Vector2.Distance(new(t.At.X, t.At.Z), new(l.Pot.X, l.Pot.Z)) < MeatLarder.Inner + t.Wide + .02f && !pot) { goal.Y = Math.Max(goal.Y, l.Rim + .02f); if (t.At.Y < l.Rim) goal = goal with { X = t.At.X, Z = t.At.Z }; }
    var step = (goal - t.At) * .22f; float quick = 2.4f / 60; if (step.Length() > quick) step *= quick / step.Length(); t.At += step;
}
bool AtPlate(Vector2 at)
{
    var d = scene.Dish!;
    return !OnSalt(at) && d.Over(Level(at, d.Floor), .006f);
}
void TouchPlate(Hand hand, Vector2 at) { var d = scene.Dish!; hand.Plate = true; hand.From = new(d.Middle.X, d.Base, d.Middle.Y); hand.Grip = Screen(hand.From) - at; }
// The rim is the handle of the plate: there it comes before whatever lies near, though not before what lies right under the finger.
bool AtRim(Vector2 at, Touch under)
{
    var d = scene.Dish!; if (armed || under.Kind != What.Nothing || OnSalt(at) || Place(at, 0) is not { } p || Vector2.Distance(new(p.X, p.Z), d.Middle) is not (> MeatDish.Level + .004f and < MeatDish.Edge + .010f)) return false;
    var (eye, way) = scene.Ray(at); return scene.Larder!.Touch(eye, way, .004f) is null && !scene.Larder.Beside(scene.Camera().ViewProjection, at, 16f / 9).Any(b => b.Far < .015f) && scene.Larder.PickPot(eye, way) is null && !scene.Spits.Any(s => s.Under(eye, way) is not null);
}
// The plate leaves its stump with everything on it.
void TakePlate()
{
    var d = scene.Dish!; var l = scene.Larder!; d.Held = true; landing = null; onIt = []; foreach (var (p, own) in Enumerable.Range(0, volume.Inside.Length).Where(i => i % 7 == 0 && volume.Inside[i] && soft.PieceOf(i) >= 0).GroupBy(soft.PieceOf).Select(g => (g.Key, g.Aggregate(Vector3.Zero, (s, i) => s + soft.At(i)) / g.Count()))) if (d.Over(own, .010f) && !l.Potted.Contains(p) && !scene.Spits.Any(s => s.Carries(p))) onIt.Add(p); d.Riding = onIt;
    withIt = [.. l.Things.Where(OnDish)]; foreach (var t in withIt) t.Borne = true; spot = 0;
}
bool Delivering() => landing is { Seat: true } || settling is { Seat: true };
bool Moving() => turning is not null || held is { Settling: > 0 } || landing is not null || settling is not null || skewer is not null || threads is not null || scene.Spits.Any(s => s.Busy || s.Driven);
bool ToSeat(Vector2 at) { if (leaning is { } l) return !l.Out; var d = scene.Dish!; var p = Level(at, d.SeatTop); return d.AtSeat(p, .040f); }
// Only on release. Keep clear of food, other vessels and the places they return to.
Vector3 RestVessel(Vector3 want, Vector3 from, bool plate)
{
    var d = scene.Dish!; var l = scene.Larder!; var f = scene.Fire!;
    float radius = plate ? MeatDish.Edge : MeatLarder.Inner + MeatLarder.Wall;
    var food = new Dictionary<int, (Vector2 Low, Vector2 High)>();
    for (int i = 0; i < volume.Inside.Length; i += 29)
    {
        if (!volume.Inside[i] || soft.PieceOf(i) is not (>= 0 and var p) || l.Potted.Contains(p) || plate && onIt.Contains(p)) continue;
        var g = soft.At(i); var v = new Vector2(g.X, g.Z);
        var box = food.GetValueOrDefault(p, (v, v));
        food[p] = (Vector2.Min(box.Item1, v), Vector2.Max(box.Item2, v));
    }
    bool Clear(Vector2 at)
    {
        if ((MeatKitchen.On ? at != Vector2.Clamp(at, MeatKitchen.From, MeatKitchen.To) || MeatKitchen.Blocked(at, radius) : Vector2.Distance(at, new(.22f, .16f)) > .72f) || Vector2.Distance(at, d.Seat!.Value) < MeatDish.SeatWide + radius || Vector2.Distance(at, d.Stool) < MeatDish.StoolWide + radius) return false;
        if (plate)
        {
            if (Vector2.Distance(at, new(l.Pot.X, l.Pot.Z)) < radius + MeatLarder.Inner + .008f ||
                Vector2.Distance(at, l.Home) < radius + MeatLarder.Inner + .008f) return false;
        }
        else if (Vector2.Distance(at, d.Middle) < radius + MeatDish.Edge + .005f || Vector2.Distance(at, d.Trunk) < radius + MeatDish.Stump) return false;
        foreach (var box in food.Values) if (Vector2.Distance(at, Vector2.Clamp(at, box.Low, box.High)) < radius + .005f) return false;
        foreach (var t in l.Things) if (t.Eaten < 0 && !t.Held && !t.Borne && !l.Inside(t) && Vector2.Distance(at, new(t.At.X, t.At.Z)) < radius + t.Wide && t.Spit is null || t.Long > 0 && t.Eaten < 0 && !t.Held && !t.Borne && t.Spit is null && !l.Inside(t) && t.Near(new(at.X, 0, at.Y)) is var close && Vector2.Distance(at, new(close.X, close.Z)) < radius + t.Wide) return false;
        return true;
    }
    bool FlatEnough(Vector2 at)
    {
        if (plate && (Vector2.Distance(at, d.Trunk) < MeatDish.Stump + radius || Vector2.Distance(at, l.Leaves) < .135f + radius)) return false;
        if (Vector2.Distance(at, f.Middle) < .29f + radius) return false;
        if (MeatKitchen.On && Vector2.Distance(at, MeatKitchen.Side) < MeatKitchen.SideWide + radius) return false;
        if (!plate && MathF.Abs(at.X) < soft.BoardHalf.X - radius && MathF.Abs(at.Y) < soft.BoardHalf.Y - radius)
            return at.Y < .215f - radius && (at.X < .105f - radius || at.Y > -.15f + radius);
        return Vector2.Distance(at, Vector2.Clamp(at, -soft.BoardHalf, soft.BoardHalf)) >= radius && (!plate || at.Y is >= -.22f and <= .74f);
    }

    var target = new Vector2(want.X, want.Z);
    var best = from; float least = float.PositiveInfinity;
    void Try(Vector2 at, bool home = false, bool side = false)
    {
        float distance = Vector2.DistanceSquared(at, target);
        if (distance >= least || !home && !FlatEnough(at) || !Clear(at)) return;
        best = new(at.X, side ? f.Ground + MeatKitchen.SideHigh : home ? d.Top0 : f.Ground + (plate ? .017f : 0) /* over the litter */, at.Y); least = distance;
    }
    if (plate) Try(d.Home, true);
    // The bare stump takes one vessel, in its middle.
    if (MeatKitchen.On && Vector2.Distance(target, MeatKitchen.Side) < MeatKitchen.SideWide + radius) { float before3 = least; least = float.PositiveInfinity; Try(MeatKitchen.Side, true, true); least = float.IsPositiveInfinity(least) ? before3 : 0; }
    Try(target);
    if (least > 0)
    {
        // Search the reachable area in 2 cm steps, then refine just the nearest spot.
        for (int x = -36; x <= 36; x++) for (int z = -36; z <= 36; z++) Try((MeatKitchen.On ? Vector2.Clamp(target, MeatKitchen.From, MeatKitchen.To) : new(.22f, .16f)) + new Vector2(x, z) * .02f);
        var near = new Vector2(best.X, best.Z);
        for (int x = -5; x <= 5; x++) for (int z = -5; z <= 5; z++) Try(near + new Vector2(x, z) * .004f);
    }
    if (float.IsPositiveInfinity(least)) { Say("", "置ける場所が空いていない"); return from; }
    if (Vector2.Distance(new(best.X, best.Z), new(from.X, from.Z)) < .02f && least > .02f * .02f)
        Say("", plate ? "皿は切り株か空いた平地に置ける" : "鍋の底が入る場所に置こう");
    return plate ? best : best with { Y = l.PotFloorAt(best) };
}
void CarryPlate(Hand hand)
{
    var d = scene.Dish!; if (!d.Held) return;
    var now = new Vector3(d.Middle.X, d.Base, d.Middle.Y);
    float clear = Math.Max(scene.BoardTop + .080f, scene.Larder!.Rim + .018f);
    Vector3 goal;
    if (landing is { } to) goal = to.To;
    else
    {
        goal = Level(hand.Last + hand.Grip, clear);
        goal = (MeatKitchen.On ? new Vector3(Math.Clamp(goal.X, MeatKitchen.From.X, MeatKitchen.To.X), 0, Math.Clamp(goal.Z, MeatKitchen.From.Y, MeatKitchen.To.Y)) : Reach(goal)) with { Y = clear };
        if (ToSeat(hand.Last + hand.Grip * .5f)) goal = goal with { X = d.Seat!.Value.X, Z = d.Seat.Value.Y };
    }
    float far = Vector2.Distance(new(goal.X, goal.Z), d.Middle);
    if (far > .012f) { goal.Y = clear; if (now.Y < clear - .015f) goal = goal with { X = now.X, Z = now.Z }; }
    var step = (goal - now) * .14f; float quick = .8f / 60; if (step.Length() > quick) step *= quick / step.Length(); if (landing is not null && Vector3.Distance(goal, now) < .002f && far < .012f) step = goal - now; d.Carry(step); foreach (int p in onIt) soft.Shift(p, step); foreach (var t in withIt) t.At += step;
    if (landing is { } there && Vector3.Distance(there.To, new(d.Middle.X, d.Base, d.Middle.Y)) < .0005f) { d.Held = false; landing = null; foreach (var t in withIt) t.Borne = false; sound?.SetPlate(); if (there.Seat) Submit(false); }
}
// Set down before the guest the dish is finished: it is looked at, and the guest says what they think.
void Submit(bool kettle)
{
    if (served is not null) return;
    roasting = null; spot = 0; helping = reading = false; drawn = null;
    Present(kettle, carried: true); HandOver();
}
// Before a dish is given away it is seen large: who stays over the guest's place gets nearer, until the whole dish fills the picture. The view does not turn, and the finger stays on the dish.
// Let go and it is served; draw it back a little and all is as before. Who only passes by does not slow down there, and nothing happens.
void Lean(Hand hand)
{
    const float near = .66f; var d = scene.Dish!; var l = scene.Larder!; bool plate = hand.Plate && d.Held && landing is null, pot = hand.Pot && l.PotHeld && settling is null; var at = hand.Last; var seat = new Vector3(d.Seat!.Value.X, d.SeatTop, d.Seat.Value.Y);
    if (!plate && !pot)
    {
        over = 0; if (leaning is not { } last) return; leaning = null; if (!Delivering() && served is null && last.At > 0) Fly(last.From); return;
    }
    // How far from the place the finger is, in the view one had before.
    float Off() { float one = Vector3.Distance(Level(at, d.SeatTop), seat); return plate ? Math.Min(one, Vector3.Distance(Level(at + (leaning?.Grip ?? hand.Grip) * .5f, d.SeatTop), seat)) : one; }
    if (leaning is null)
    {
        var here = Level(at, d.SeatTop); bool full = plate ? onIt.Count + withIt.Count > 0 : InPotNow(); over = full && ToSeat(at) | (plate && ToSeat(at + hand.Grip * .5f)) && Vector3.Distance(here, overAt) < .0035f ? over + 1 : 0; overAt = here; if (over < 18 || scene.Distance <= near + .10f) return;
        // Nearer to what is under the finger, then aside until the rim is in the picture all round.
        float began = Vector3.Distance(here, seat), high = Math.Max(scene.BoardTop + .080f, l.Rim + .018f), wide = plate ? MeatDish.Edge : MeatLarder.Inner + MeatLarder.Wall; var from = (scene.Yaw, scene.Pitch, scene.Distance, scene.Target); var rim = Enumerable.Range(0, 16).Select(n => seat with { X = seat.X + wide * MathF.Cos(n * MathF.Tau / 16), Y = plate ? high : d.SeatTop + .025f + (n % 2) * MeatLarder.Tall, Z = seat.Z + wide * MathF.Sin(n * MathF.Tau / 16) }).ToArray();
        scene.Distance = near; var by = here - Level(at, d.SeatTop); scene.Target += by with { Y = 0 };
        for (int turn = 0; turn < 6; turn++) { Vector2 low = new(9), top = new(-9); foreach (var p in rim) { var q = Screen(p); low = Vector2.Min(low, q); top = Vector2.Max(top, q); } var move = new Vector2(top.X > .96f ? top.X - .96f : low.X < .04f ? low.X - .04f : 0, top.Y > .95f ? top.Y - .95f : low.Y < .05f ? low.Y - .05f : 0); if (move == default) break; float at7 = rim[0].Y; var to = Level(new Vector2(.5f, .5f) + move, at7) - Level(new(.5f, .5f), at7); scene.Target += to with { Y = 0 }; }
        leaning = (from, near, scene.Target, hand.Grip, began, 0, false); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = from; glide = null;
    }
    {
        var q = leaning!.Value; var now = (scene.Yaw, scene.Pitch, scene.Distance, scene.Target); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = q.From; float off = Off(), one = Vector3.Distance(Level(at, d.SeatTop), seat); if (!q.Out) q.Began = Math.Min(q.Began, one); /* the closest it came; a hand's breadth back from there is meant */ (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = now;
        q.Out = one > q.Began + (q.Out ? .05f : .08f); q.At = Math.Clamp(q.At + (q.Out ? -1 / 60f : 1 / 80f), 0, 1); float far = q.From.Distance * MathF.Pow(q.Near / q.From.Distance, Smooth(q.At)); scene.Distance = far; scene.Target = Vector3.Lerp(q.From.Target, q.To, (q.From.Distance - far) / (q.From.Distance - q.Near)); hand.Grip = q.Grip * (q.From.Distance / far);
        leaning = q; if (q.Out && q.At <= 0 && off > MeatDish.SeatWide + .045f) { leaning = null; over = 0; }
    }
}
// What is carried follows the finger, over the rims of things; the pot is set down before it is let go.
void Lardering(Hand hand)
{
    Lean(hand); CarryPlate(hand); var l = scene.Larder!; { bool there = l.AtHearth(settling?.To ?? l.Pot) && !(l.PotHeld && settling is null); foreach (var one in scene.Spits) one.Right = there ? .36f : MeatSpit.Rightmost; } if (hand.Thing is { Held: true } t)
    {
        (var goal, potting, grating) = Bound(t, hand.Last, hand.Grip); Bring(t, goal, potting);
    }
    else if (held is null) potting = grating = false;
    for (int n = sent.Count - 1; n >= 0; n--)
    {
        var (thing, to, pot, since) = sent[n]; var goal = pot ? to + l.Pot : to; bool wait = !pot && scene.Fire!.OnNet(goal) && PotOnNet(); Bring(thing, wait ? goal with { Y = Math.Max(goal.Y, l.Rim + .05f) } : goal, pot); if (wait) continue; if (Vector2.Distance(new(goal.X, goal.Z), new(thing.At.X, thing.At.Z)) > .006f && tick - since < 150) continue;
        sent.RemoveAt(n); thing.Held = false;
    }
    if (l.PotHeld)
    {
        var goal = settling is { } s ? s.To + new Vector3(0, .001f, 0) : Stand(hand.Last) + new Vector3(0, .025f, 0); float off = Vector2.Distance(new(goal.X, goal.Z), new(l.Pot.X, l.Pot.Z)); if (off > .01f) goal.Y = Math.Max(goal.Y, scene.BoardTop + .030f); if (off > .01f && l.Pot.Y < scene.BoardTop + .01f) goal = goal with { X = l.Pot.X, Z = l.Pot.Z };
        var step = (goal - l.Pot) * .14f; float quick = .8f / 60; if (step.Length() > quick) step *= quick / step.Length(); l.Carry(soft, l.Pot + step); if (settling is { } to && Vector3.Distance(l.Pot, goal) < .004f) { l.PotHeld = false; settling = null; sound?.SetPot(); if (to.Seat && InPotNow()) Submit(true); }
    }
    // Which lumps are in the pot, and what they weigh.
    if (tick % 10 == 3)
    {
        var sum = new Dictionary<int, (Vector3 At, int Many)>(); foreach (int i in volume.Some(29)) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var p) { var s = sum.GetValueOrDefault(p); sum[p] = (s.At + soft.At(i), s.Many + 1); } int carried = held is { } h ? soft.PieceOf(h.Grain) : -1; float grams = 0;
        foreach (var (p, s2) in sum) { bool now = l.InPot(s2.At / s2.Many, .01f) && !scene.Spits.Any(k => k.Carries(p)); if (!l.PotHeld && p != carried && !(scene.Dish!.Held && onIt.Contains(p)) && !(l.Potted.Contains(p) && scene.Spits.Any(s => s.Busy))) { if (now) l.Potted.Add(p); else l.Potted.Remove(p); } if (now) grams += s2.Many * 29 * .008f * 1.06f; } l.Potted.RemoveWhere(p => !sum.ContainsKey(p)); l.MeatGrams = grams;
    }
    // How salty is what the finger points at; the gauge stays with it after the finger is gone.
    if (hand.Pouring && hand.Salting && tick % 6 == 0 || tick == dosedAt)
    {
        if (tick != dosedAt) dosedAt = tick; var below = Sown(hand).At; var (eye, way) = scene.Ray(below); if (l.PickPot(eye, way) is { Open: true }) dosed = season == Season.Sansho ? l.Per(l.Sansho) : l.Seasoned; else if (scene.Pick(below) is { } meat) { int piece = soft.PieceOf(meat.Grain); var own = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == piece).ToHashSet(); dosed = (season == Season.Sansho ? scene.Dish!.On(own, season) : scene.Dish!.SaltOn(own)) / (own.Count * .00848f) * 100; } else if (l.Pick(eye, way) is { } find) dosed = (season == Season.Sansho ? find.Thing.Sansho : find.Thing.Salted) / MeatLarder.Base(find.Thing) * 100;
    }
    // The finished dish: its photograph is taken once the eye has come to rest.
    if (served is { Eating: true } d2 && !pictured && glide is null && tick - d2.At > 20) { pictured = true; book!.Add(d2.Page, Print()); }
    if (tick - curtain == 24) NextGuest();
}
// The dish is done: it is named after what is in it, looked at from the side, and written into the book. Nothing is lost by going back to it.
void Present(bool kettle, bool carried = false)
{
    var l = scene.Larder!; var lumps3 = new Dictionary<int, List<int>>(); for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var p) { if (!lumps3.TryGetValue(p, out var own)) lumps3[p] = own = []; own.Add(i); }
    var on = lumps3.Where(q => kettle ? l.Potted.Contains(q.Key) : carried ? onIt.Contains(q.Key) : OnPlate(q.Value[q.Value.Count / 2]) && !l.Potted.Contains(q.Key) && !scene.Spits.Any(s => s.Carries(q.Key))).ToArray(); var meat = on.Select(q => Taste.Of(q.Value, volume, scene.Heat, scene.Dish)).ToArray(); var finds = l.Things.Where(t => kettle ? l.Inside(t) : carried ? withIt.Contains(t) : OnDish(t)).ToArray();
    // The same pieces that were presented are the ones removed on the next turn.
    if (!kettle) { onIt = [.. on.Select(q => q.Key)]; withIt = [.. finds]; }
    float grams = meat.Sum(m => m.Grams); bool venison = grams > 5, mushroom = finds.Any(t => MeatLarder.Mushroom(t.What)), herb = finds.Any(t => MeatLarder.Herb(t.What)); var fish = finds.Where(t => t.What == MeatLarder.Kind.Yamame).ToArray(); var names = finds.Select(t => t.What).Distinct().OrderByDescending(k => k == MeatLarder.Kind.Yamame).Select(MeatLarder.Name).ToArray(); var beside = names.Where(n => n != "ヤマメ").ToArray(); float Mean3(Func<Taste, float> of) => grams > 0 ? meat.Sum(m => of(m) * m.Grams) / grams : 0;
    // Cut thin: most of the meat, by weight, lies there in slices that are easy to bite through.
    bool sliced = venison && on.Sum(q => volume.Thick(q.Value) < MeatGuest.Thin ? q.Value.Count : 0) > .7f * on.Sum(q => q.Value.Count);
    bool boned = volume.Ribs && venison && on.Any(q => soft.RibsOf(q.Key).Count > 0 && q.Value.Count(i => !volume.IsBone(i)) > 1500), hairy = volume.Ribs && venison && on.Sum(q => scene.Skin!.Stuck(q.Key)) > 8;
    bool Underdone(MeatLarder.Thing t) => t.Cooked < (t.What == MeatLarder.Kind.Yamame ? .75f : .5f); bool Crisp3(MeatLarder.Thing t) => t.Cuts.Count > 0 ? t.Browned : Math.Min(t.Brown0, t.Brown1) > .25f;
    float Spread() => Math.Max(1, finds.Sum(MeatLarder.Base)); var lines = new List<string>(); float score = 0, fond = 0; string title, salt; float miso = kettle ? l.Per(l.Miso) : venison ? Mean3(m => m.Miso) : finds.Sum(t => t.Miso) / Spread() * 100, sansho = kettle ? l.Per(l.Sansho) : venison ? Mean3(m => m.Sansho) : finds.Sum(t => t.Sansho) / Spread() * 100; bool paste = miso >= MeatPantry.Named, scent = sansho >= MeatPantry.Scent, numb = sansho > MeatPantry.Numb; string done = venison ? meat.GroupBy(m => m.Title).MaxBy(g => g.Sum(m => m.Grams))!.Key : "";
    if (kettle)
    {
        title = fish.Length > 0 ? (venison ? "鹿とヤマメの" : mushroom ? "ヤマメときのこの" : herb ? "ヤマメと野草の" : "ヤマメの") + (paste ? venison ? "味噌鍋" : "味噌汁" : "鍋") : paste ? venison ? mushroom ? "鹿ときのこの味噌鍋" : herb ? "鹿と野草の味噌鍋" : "鹿の味噌鍋" : mushroom ? "きのこの味噌汁" : "野草の味噌汁" : venison ? mushroom ? "鹿ときのこの鍋" : herb ? "鹿と野草の鍋" : "鹿の鍋" : mushroom ? "きのこ汁" : "野草の汁"; bool raw = venison && meat.Any(m => m.Core < 60) || finds.Any(Underdone);
        if (venison) lines.Add($"鹿肉 {grams:F0} g　" + (meat.Any(m => m.Core < 60) ? "まだ中が生" : "中まで火が通った")); if (names.Length > 0) lines.Add(string.Join("、", names) + (finds.Any(Underdone) ? fish.Any(Underdone) ? "　まだ生" : "　まだかたい" : "　よく煮えた")); lines.Add(l.Flavour > .55f ? "だしがよく出ている" : l.Flavour > .2f ? "だしは、あっさり" : "まだお湯の味。もう少し煮よう");
        salt = l.Seasoned < Taste.Bland ? "足りない" : l.Seasoned > Taste.Salty ? "多すぎる" : "ちょうどいい"; score = raw ? .6f : 1 + 1.1f * Math.Min(1, l.Flavour / .55f) + .5f * Math.Min(1, (names.Length + (venison ? 1 : 0) - 1) / 2f);
    }
    else
    {
        title = venison ? (done == "生焼け" && Mean3(m => m.Crust) < .1f ? "鹿の生肉" : paste ? sliced ? "鹿の味噌焼き、薄切り" : "鹿の味噌焼き" : sliced ? "鹿の炙り、薄切り" : boned ? "骨付き鹿肉の炭火焼き" : "鹿の炭火焼き") + (names.Length > 0 && !scent ? "　" + names[0] + (names.Length > 1 ? "ほか" : "") + "添え" : "") : fish.Length > 0 ? (fish.All(t => t.Cooked < .4f) ? "ヤマメの生" : paste ? "ヤマメの味噌焼き" : finds.Sum(t => t.Salted) / Spread() * 100 < Taste.Bland ? "焼きヤマメ" : "ヤマメの塩焼き") + (beside.Length > 0 && !scent ? "　" + beside[0] + (beside.Length > 1 ? "ほか" : "") + "添え" : "") : mushroom ? (paste ? "きのこの味噌焼き" : "焼ききのこ") + (herb ? "と野草" : "") : paste ? "野草の味噌和え" : "野草の一皿";
        if (venison) lines.Add($"鹿肉 {grams:F0} g　{done}"); foreach (var g in finds.GroupBy(t => t.What)) lines.Add($"{MeatLarder.Name(g.Key)}　" + (g.All(t => t.Burnt) ? "焦げた" : g.Any(t => t.Burnt) ? "少し焦げた" : g.Key == MeatLarder.Kind.Yamame ? g.Any(Underdone) ? "中がまだ生" : g.All(Crisp3) ? "皮がこんがり、身はふっくら" : g.Any(t => t.Browned) ? "片側だけ、こんがり" : "ふっくら火が通った" : MeatLarder.Mushroom(g.Key) ? g.Average(t => t.Cooked) < .5f ? "生のまま" : g.Any(t => t.Browned) ? "こんがり" : "火が通った" : g.Average(t => t.Cooked) < .4f ? "生で、しゃきしゃき" : "しんなり"));
        float dose = venison ? Mean3(m => m.Salt ?? 0) : finds.Sum(t => t.Salted) / Spread() * 100; salt = dose < Taste.Bland ? "足りない" : dose > Taste.Salty ? "多すぎる" : "ちょうどいい";
        // Without meat the finds are the dish: well browned mushrooms can win all the stars, herbs picked and put down cannot.
        fond = venison ? Mean3(m => (m.Core is >= 45 and < 54 ? m with { Core = 56 } : m).Stars) - Mean3(m => m.Stars) : 0; score = venison ? Mean3(m => m.Stars) : fish.Length > 0 ? fish.Average(t => t.Good) + (beside.Length == 0 ? 0 : finds.Any(t => t.Burnt || MeatLarder.Mushroom(t.What) && t.Cooked < .5f) ? -.5f : .3f) : finds.Average(t => t.Good) + (mushroom && finds.Any(t => !MeatLarder.Mushroom(t.What) && !t.Burnt) ? .3f : 0); if (venison && finds.Length > 0) score += .5f * finds.Average(t => t.Burnt || t.What == MeatLarder.Kind.Yamame && Underdone(t) || MeatLarder.Mushroom(t.What) && t.Cooked < .5f ? -1f : 1f);
    }
    if (hairy) { lines.Add("毛皮がついたまま"); score -= .9f; }
    if (scent) { title += "　山椒の香り"; score += numb ? -1 : .2f; }
    int Rated(float s) => Math.Clamp((int)MathF.Round(salt == "多すぎる" ? s - 1 : salt == "足りない" ? Math.Min(s - .3f, 2.4f) : s), 0, 3); lines.Add((paste ? "塩気は" : "塩は") + salt); if (scent) lines.Add(numb ? "山椒が多すぎて、舌がしびれる" : "山椒が香る"); int stars = Rated(score);
    // What the guest can tell from eating it.
    string One(Func<MeatLarder.Thing, bool> like) => finds.FirstOrDefault(like) is { } t ? MeatLarder.Name(t.What) : ""; float Share(Func<Taste, bool> of) => grams > 0 ? meat.Where(of).Sum(m => m.Grams) / grams : 0;
    var brought = new MeatGuest.Dish(kettle, venison, mushroom, herb, sliced, venison ? Mean3(m => m.Core) : 0, grams, salt == "多すぎる" ? 1 : salt == "足りない" ? -1 : 0, Share(m => m.Core < (kettle ? 60 : 45)) > .3f, Share(m => m.Burnt) > .3f || finds.Any(t => t.Burnt), Mean3(m => m.Crust), l.Flavour, venison && scene.Juice.Dish?.WetArea > .0008,
        One(t => t.What != MeatLarder.Kind.Yamame && t.Cooked < .5f && (kettle || MeatLarder.Mushroom(t.What))), One(t => MeatLarder.Mushroom(t.What) && t.Browned && !t.Burnt && !t.Wet), One(t => MeatLarder.Mushroom(t.What) && t.Cooked >= .5f && !t.Burnt), One(t => MeatLarder.Herb(t.What) && !t.Burnt), Rated(score + fond), paste, scent && !numb, numb, fish.Length > 0 ? "ヤマメ" : "", fish.Any(Underdone), fish.Length > 0 && fish.All(Crisp3), boned, hairy);
    var page = new MeatBook.Page(DateTime.Now, stars, title, venison ? ["鹿肉"] : [], venison ? [done] : [], venison ? Mean3(m => m.Core) : 0, grams, 0, tick / 60, null, salt); served = (kettle, title, [.. lines], stars, tick, false, page, brought, ""); pictured = false; saidAt = -1000; said = null;
    var dish = scene.Dish!; Fly(kettle ? (.30f, .66f, .36f, l.Pot + new Vector3(-.050f, MeatLarder.Tall * .6f, 0)) : (.34f, .60f, .43f, new(dish.Middle.X - .050f, dish.Floor + .010f, dish.Middle.Y - .010f)));
}
// The dish goes to the guest, who says what they think of it. Then it is written into the book.
void HandOver()
{
    if (served is not { Eating: false } d) return; var (stars, met, reply) = guest.Judge(d.Of, d.Stars, whim, book!.Pages.LastOrDefault(p => p.Guest == guest.Name)?.Review ?? ""); served = d with { Eating = true, At = tick, Stars = stars, Reply = reply, Page = d.Page with { Stars = stars, Goal = guest.Wish, Met = met, Guest = guest.Name, Review = reply } }; pictured = false; sound?.Serve();
}
// The plate and the pot come back empty, the finds are filled up again, and somebody else sits down. If hardly any meat is left, there is new meat.
void NextGuest()
{
    if (served is not { Eating: true } d) return; var l = scene.Larder!; served = null; said = null; guests++; guest = MeatGuest.All[guests % MeatGuest.All.Length]; if (scene.Dish is { } table9) table9.Guest = guests; l.Things.RemoveAll(t => d.Pot ? l.Inside(t) : withIt.Contains(t));
    var gone = new HashSet<int>(d.Pot ? l.Potted : onIt); onIt.Clear(); withIt.Clear();
    int far = 0; foreach (int p in gone) { l.Potted.Remove(p); soft.Put(p, Quaternion.Identity, new(-2.4f - .3f * (far % 5), 2.6f + .3f * (far++ / 5)), scene.Fire!.Ground + .002f); } /* carried off into the dark behind the cook */ gauge?.Forget(gone);
    if (d.Pot) l.Rinse(); else { scene.Juice.Dish?.Wipe(); scene.Dish!.Return(); } l.Restock(); roasting = null; spot = 0; glide = null; (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide;
    if (volume.Inside.Select((full, i) => (full, i)).Count(q => q.full && soft.PieceOf(q.i) is >= 0 and var p && !gone.Contains(p) && soft.At(q.i).X > -2) * volume.H * volume.H * volume.H * 1.06e6 < 80)
    {
        NewMeat7();
    }
    if (MeatKitchen.On && guests % 2 == 0) NewBox();
}
// Grams of meat that has seen no fire yet; and whether some lies on the plate or in the pot.
double Raw7() { int many = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) >= 0 && soft.At(i).X > -2 && scene.Heat.Peak[i] < 45) many++; return many * volume.H * volume.H * volume.H * 1.06e6; }
bool AnyDish() => scene.Larder!.Potted.Count > 0 || Enumerable.Range(0, volume.Inside.Length / 23).Any(n => volume.Inside[n * 23] && soft.PieceOf(n * 23) >= 0 && OnPlate(n * 23));
// New meat on the rock, but whatever else lies about stays as it is.
void NewMeat7()
{
    var l = scene.Larder!; foreach (var s in scene.Spits) if (s.Find is not null) FreeFish(s, new(.02f, scene.BoardTop + .012f, .13f)); foreach (var (t, at, _, _) in sent) { t.Held = false; t.At = at; } sent.Clear();
    var kept = l.Things.Where(t => !t.Held && !l.Inside(t)).ToArray(); var (lid, opened, boxes) = (MeatKitchen.Lid, MeatKitchen.Opened, MeatKitchen.Boxes); MeatKitchen.Keep = true; NewCamp(); MeatKitchen.Keep = false; (MeatKitchen.Lid, MeatKitchen.Opened, MeatKitchen.Boxes) = (lid, opened, boxes); scene.Larder!.Things.Clear(); scene.Larder.Things.AddRange(kept); scene.Larder.Restock();
}
// The friend was here while nobody looked: a full box stands there, its lid on.
void NewBox() { MeatKitchen.Boxes++; MeatKitchen.Opened = false; MeatKitchen.Lid = 0; scene.Larder!.Deliver(); if (volume.Ribs && !Enumerable.Range(0, volume.Inside.Length / 41).Any(n => volume.Inside[n * 41] && soft.PieceOf(n * 41) >= 0 && soft.At(n * 41) is var g7 && MeatKitchen.OverBox(new(g7.X, g7.Z)))) NextRack(); sound?.SetPlate(); Say("", "木箱が届いた。ふたを押すと開く"); }
// Loose meat that lies in the heat: on the grate or on the embers.
bool InHeat(int grain) { if (soft.PieceOf(grain) < 0) return false; var at = soft.At(grain); var f = scene.Fire!; return f.OnNet(at) || f.OnSlab(at) || f.Over(at) && at.Y < f.Top; }
void CutFocus(int grain)
{
    int piece = soft.PieceOf(grain);
    if (scene.Larder!.Potted.Contains(piece)) { Say("", "鍋から出して切ろう"); return; }
    var stick = scene.Spits.FirstOrDefault(s => s.Carries(piece));
    if (stick is null) { Approach(grain); return; }
    stick.Off();
    if (!stick.Busy || stick.Loaded) { Say("", "棒を岩に置いてから抜こう"); return; }
    // Off carries the meat to an open place on the board. Wait for it to arrive before framing it.
    glide = null; drawn = null; shown = null; plating = false; offForKnife = grain;
}
void LayKnife() { armed = false; offForKnife = -1; line = null; if (before is { } back) { before = null; Fly(back); } }
// The eye goes straight above the lump that is to be cut, so near that it fills a good part of the picture.
void Approach(int grain)
{
    int piece = soft.PieceOf(grain), many = 0; if (piece < 0) return; Vector3 mean = default; foreach (var p in scene.Shell(piece)) { mean += p; many++; } if (many == 0) return; mean /= many; float r = scene.Shell(piece).Max(p => Vector3.Distance(p, mean));
    before ??= (scene.Yaw, scene.Pitch, scene.Distance, scene.Target); mean.Y = scene.Shell(piece).Max(p => p.Y) - .008f; Fly((.08f, Above2, Math.Clamp(r * 2 / .54f, .32f, .75f), mean));
}
// Taking the knife up is enough: the eye goes straight above all the meat on the rock.
// Meat may be cut on the rock and on the plate: first where the last piece was laid, and a button leads to the other place.
void OverRock(bool? wanted = null)
{
    var all = Cuttable(); List<MeatLine.Lump> There(bool dish) => [.. all.Where(l => Inner2(l) is var m && (Flow6() && l.Grain >= 0 && soft.IsServed(soft.PieceOf(l.Grain)) ? dish :
        dish ? !Flow6() && scene.Dish!.Over(new(m.X, scene.Dish.Floor, m.Y)) : MathF.Abs(m.X) < soft.BoardHalf.X && MathF.Abs(m.Y) < soft.BoardHalf.Y && l.High > scene.BoardTop) && (l.Grain < 0 || !scene.Spits.Any(s => s.Carries(soft.PieceOf(l.Grain)))))];
    var rock = There(false); var dish = There(true); bool last = laid >= 0 /* nothing was moved yet */ && soft.PieceOf(laid) is >= 0 and var recent && dish.Any(l => PieceIn(l) == recent); plating = dish.Count > 0 && (wanted ?? (spot == Plate || last || rock.Count == 0)); elsewhere = rock.Count > 0 && dish.Count > 0; var on = plating ? dish : rock; if (on.Count == 0) { Say("", "切る物を岩か皿に置く"); return; }
    Vector2 low = new(9), high = new(-9); foreach (var l in on) foreach (var p in l.At) { low = Vector2.Min(low, p); high = Vector2.Max(high, p); } var middle = (low + high) / 2; var size = high - low;
    before ??= (scene.Yaw, scene.Pitch, scene.Distance, scene.Target); Fly((.08f, Above2, Math.Clamp(Math.Max(size.X / .80f, size.Y / .564f / .74f), .32f, MeatKitchen.Hunt ? 1.60f : .85f), new(middle.X, on.Average(l => l.High) - .008f, middle.Y)));
    // Until the first cut a finger shows how: across the narrow side of the largest lump.
    var big = on.MaxBy(l => l.At.Length)!; var m2 = Inner2(big); var way = Enumerable.Range(0, 12).Select(n => new Vector2(MathF.Cos(n * MathF.PI / 12), MathF.Sin(n * MathF.PI / 12))).MinBy(d => big.At.Max(p => Vector2.Dot(p, d)) - big.At.Min(p => Vector2.Dot(p, d))); if (way.Y < 0) way = -way;
    shown = (m2 + way * (big.At.Min(p => Vector2.Dot(p - m2, way)) - .025f), m2 + way * (big.At.Max(p => Vector2.Dot(p - m2, way)) + .025f));
}
bool Above() => before is not null;
Vector2 Inner2(MeatLine.Lump l) => l.At.Aggregate(Vector2.Zero, (s, p) => s + p) / l.At.Length;
// What a press at a place of the picture takes. The light before the press and the hand ask the same question, so that what shines is what one gets.
// What lies exactly under it counts first; else what the picture shows nearest, for a finger lands some millimetres beside what it wants: .075 heights of the picture are 5 mm of a phone.
Grasp Choose(Vector2 at)
{
    if (AtLid(at)) return new(Got.Box);
    var g0 = Choose3(at); return g0.Find?.Spit is { } holds ? new(Got.OnStick, null, -1, holds) : g0;
}
// The shut box, seen from outside: its lid and its front.
bool AtLid(Vector2 at) { if (!MeatKitchen.On || MeatKitchen.Opened) return false; float g = scene.Fire!.Ground; var a = Level(at, g + MeatKitchen.High + .02f); if (MeatKitchen.OverBox(new(a.X, a.Z))) return true; var b = Level(at, g + .05f); return MeatKitchen.OverBox(new(b.X, b.Z)); }
Grasp Choose3(Vector2 at)
{
    var l = scene.Larder!; var d = scene.Dish!; var (eye, way) = scene.Ray(at); var under = Under(at); bool big = Big(); float reach = finger ? .075f : .030f, meatFar = under.Kind == What.Meat ? Vector3.Distance(eye, under.At) : float.MaxValue;
    Grasp Meat(int grain) => scene.Spits.FirstOrDefault(s => s.Carries(soft.PieceOf(grain))) is { } carries ? new(Got.OnStick, null, grain, carries) : new(Got.Meat, null, grain);
    if (sent.Count > 0 && l.Touch(eye, way, .004f, true) is { Thing.Held: true } moving && moving.Far < meatFar) return new(Got.Find, moving.Thing);
    bool potted = under.Kind == What.Meat && l.Potted.Contains(soft.PieceOf(under.Grain)); var direct = l.Touch(eye, way, .004f); if (direct is { } d1 && d1.Far > meatFar + .004f) direct = null;
    if (l.PickPot(eye, way) is { } steel && (potted || steel.Far < meatFar + .02f) && !(direct is { } before2 && !l.Inside(before2.Thing) && before2.Far < steel.Far - .01f))
    {
        bool rim = !steel.Open || Vector3.Distance(eye + way * steel.Far, l.Pot with { Y = l.Rim }) > MeatLarder.Inner - .009f; if (!big || rim) return new(Got.Pot);
        return l.Touch(eye, way) is { } inside && l.Inside(inside.Thing) && inside.Far < meatFar + .004f ? new(Got.Find, inside.Thing) : potted ? new(Got.Meat, null, under.Grain) : new(Got.Stir);
    }
    if (potted) { under = new(What.Nothing, default, -1, 0); meatFar = float.MaxValue; }
    // The plate with all that is on it; from close by its rim is the handle.
    // What lies beside the plate and only reaches over its edge does not belong to it.
    bool Aside() { var near = l.Beside(scene.Camera().ViewProjection, at, 16f / 9).Where(q => !l.Inside(q.Thing) && q.Thing.Eaten < 0).OrderBy(q => q.Far + .30f * Math.Min(q.Middle, .12f)).FirstOrDefault(); return near.Thing is not null && near.Far < .022f && !OnDish(near.Thing); }
    if (!big && (under.Kind == What.Meat ? PlateHas(under.Grain) : direct is { } dish2 ? OnDish(dish2.Thing) && !Aside() : !OnSalt(at) && Jar(at) is null && d.Over(Level(at, d.Floor), .010f) && !Aside())) return new(Got.Plate);
    // Food that lies upon the rim comes first there, else it could never be taken from it.
    if (big && direct is null && AtRim(at, under) && !l.Beside(scene.Camera().ViewProjection, at, 16f / 9).Any(q => (q.Far < .022f || q.Far < .050f && q.Middle < .045f /* between its stems */) && !l.Inside(q.Thing) && q.Thing.Eaten < 0)) return new(Got.Plate);
    foreach (var s in scene.Spits) if (s.Under(eye, way) is { } far && far < meatFar + .006f && direct is null && under.Kind == What.Meat && !s.Carries(soft.PieceOf(under.Grain)) && s.Now is MeatSpit.Hold.Lying or MeatSpit.Hold.Laid) return new(Got.Stick, null, -1, s);
    if (scene.Skin is { } hide5 && volume.Ribs && direct is null && under.Kind is What.Meat or What.Nothing && hide5.Flap(eye, way, (finger ? .028f : .020f) + (aimedAt.What == Got.Hide ? .008f : 0)) is { } rag && rag.Far < meatFar + .012f && !MeatKitchen.OverBox(new(rag.At.X, rag.At.Z)) && !scene.Spits.Any(s => s.Carries(hide5.On(rag.Sheet)))) return new(Got.Hide, null, -2 - rag.Sheet);
    if (direct is null && under.Kind == What.Meat) return Meat(under.Grain);
    // Several leaves and stems may lie there: the one whose middle is nearest is meant.
    var best = default(Grasp); float least = float.MaxValue; void Try(float cost, Grasp what) { if (cost < least) (least, best) = (cost, what); }
    foreach (var (t, far, middle) in l.Beside(scene.Camera().ViewProjection, at, 16f / 9)) if (!l.Inside(t) && (big || !OnDish(t)) && far <= (direct is null ? reach : .012f)) Try(far + .30f * Math.Min(middle, .12f), new(Got.Find, t));
    if (direct is not null) return best.What == Got.Find ? best : new(Got.Find, direct.Value.Thing);
    if (Jar(at) is { } bowl) Try(.050f, new(Got.Jar, Jar: bowl)); /* a leaf that hangs over a bowl comes first */ if (AtKnife(at) && ToKnife(at) <= 0) return new(Got.Knife);
    foreach (var (piece, m) in scene.Beside(at, 16f / 9)) if (!l.Potted.Contains(piece) && m.Far <= reach && (big || !PlateHas(m.Grain))) Try(m.Far + .30f * Math.Min(m.Middle, .12f), Meat(m.Grain));
    foreach (var s in scene.Spits) if (s.Now is MeatSpit.Hold.Lying or MeatSpit.Hold.Laid or MeatSpit.Hold.Planted or MeatSpit.Hold.Back && s.Under(eye, way, out float miss, reach * .564f) is { } away) Try(miss / (away * .564f) + .006f, new(Got.Stick, null, -1, s));
    if (AtKnife(at)) Try(ToKnife(at) + .024f, new(Got.Knife));
    var wide2 = new Vector2(16f / 9, 1); foreach (var jar in Enum.GetValues<Season>()) if (Vector2.Distance(Screen(d.Heap2(jar)) * wide2, at * wide2) is var off && off < (finger ? .100f : reach)) Try(Math.Max(.050f, off + .012f), new(Got.Jar, Jar: jar));
    if (AtPlate(at)) Try(.045f, new(Got.Plate));
    var rim2 = Screen(l.Pot + new Vector3(0, MeatLarder.Tall * .8f, 0)); float round = Vector2.Distance(Screen(l.Pot + new Vector3(MeatLarder.Inner + MeatLarder.Wall, MeatLarder.Tall, 0)) * wide2, Screen(l.Pot + new Vector3(0, MeatLarder.Tall, 0)) * wide2), beside = Vector2.Distance(at * wide2, rim2 * wide2) - round; if (beside < reach * .6f) Try(Math.Max(0, beside) + .012f, new(Got.Pot));
    return best;
}
// What to call a lump of meat.
string Cut7(int piece) => !volume.Ribs || piece < 0 ? "鹿肉" : scene.Skin!.Covers(piece) ? "毛皮付きの鹿肉" : soft.HasBone(piece) ? "骨付きの鹿肉" : "鹿肉";
string Named(Grasp g) => g.What switch { Got.Find => MeatLarder.Name(g.Find!.What), Got.Meat => Cut7(soft.PieceOf(g.Grain)), Got.Hide => "毛皮", Got.Pot or Got.Stir => "鍋", Got.Plate => "皿", Got.Knife => "包丁", Got.Jar => MeatPantry.Name(g.Jar), Got.Stick or Got.OnStick => "木の棒", Got.Box => "木箱", _ => "" };
// The fire takes a stick wherever it is let go there: over the flames, the grate, the stones and the ground around them.
bool Fireside(Vector2 at)
{
    var f = scene.Fire!; if (ByGrate(at)) return true; if (scene.Larder is { PotHeld: false } l && !l.AtHearth(l.Pot)) { var (eye, way) = scene.Ray(at); if (l.PickPot(eye, way) is { Open: true }) return false; /* into the pot, not beside it */ } var floor = DropPoint(at, 0); var high = Level(at, f.Top); return floor.X > f.Middle.X - .17f && (Vector2.Distance(new(floor.X, floor.Z), f.Middle) < .32f || Vector2.Distance(new(high.X, high.Z), f.Middle) < .30f);
}
// The lump that the stick in the hand would go into, let go here: under the finger, or at the point of the stick. Why: what forbids it.

(int Grain, string? Why, MeatLarder.Thing? Fish) Skewer3(MeatSpit own, Vector2 at)
{
    // A fish that lies right under the finger comes before meat beside it.
    var l = scene.Larder!; var (eye, way) = scene.Ray(at); var hit = l.Touch(eye, way, .010f); var meat = Skewer4(own, at); if (hit is { } h && own.Takes(h.Thing) && !l.Inside(h.Thing) && !l.InCrate(h.Thing) && (Under(at) is not { Kind: What.Meat } u || Vector3.Distance(eye, u.At) > h.Far)) return (-1, null, h.Thing); if (meat.Grain >= 0) return (meat.Grain, meat.Why, null);
    float reach = finger ? .075f : .045f; foreach (var place in new[] { at, Screen(own.Ends.B) }) foreach (var (t, far, _) in l.Beside(scene.Camera().ViewProjection, place, 16f / 9).OrderBy(q => q.Far)) if (far < reach && own.Takes(t) && !l.Inside(t) && !l.InCrate(t)) return (-1, null, t); return (-1, null, null);
}
(int Grain, string? Why) Skewer4(MeatSpit own, Vector2 at)
{
    var l = scene.Larder!; float reach = finger ? .085f : .060f; if (Under(at) is { Kind: What.Meat } hit && !l.Potted.Contains(soft.PieceOf(hit.Grain)) && !scene.Spits.Any(s => s.Carries(soft.PieceOf(hit.Grain)))) return (hit.Grain, Refused(soft.PieceOf(hit.Grain)));
    (int, string?) best = (-1, null); float least = 9; foreach (var (place, more) in new[] { (at, 0f), (Screen(own.Ends.B), .02f) }) foreach (var (piece, m) in scene.Beside(place, 16f / 9)) if (m.Far <= reach && m.Far + more < least && !l.Potted.Contains(piece) && !scene.Spits.Any(s => s.Carries(piece))) { least = m.Far + more; best = (m.Grain, Refused(piece)); } return best;
}
// The empty stick on the rock on which carried meat is let go.
MeatSpit? Onto(Vector2 at) { if (BySlab(at) || ByGrate(at) || ByPot(at) || AtPlate(at)) return null; var (eye, way) = scene.Ray(at); return scene.Spits.FirstOrDefault(s => s.Now == MeatSpit.Hold.Lying && !s.Busy && s.Under(eye, way, out _, .030f * .564f) is not null); }
// Where what is carried would come to lie, let go now, and the words for it. Place: what of the camp shines; 0: nothing does.
(int Place, string Words, int Grain, MeatSpit? Stick) Goal(Hand hand)
{
    var at = hand.Last; var d = scene.Dish!; var f = scene.Fire!; var l = scene.Larder!; const int Seat = Counter, Stones = Beside3;
    if (hand.Thing is { Held: true } t)
    {
        string name = MeatLarder.Name(t.What); var (to, pot, net) = Bound(t, at, hand.Grip); return pot ? (Kettle, name + "を鍋に入れる", -1, null) : net ? (Grate, name + "を網に置く", -1, null) : Onto(at) is { } rod && rod.Takes(t) ? (0, name + "を棒に刺す", -1, (MeatSpit?)rod) : !AtPlate(at) && BySlab(at) ? (Oven, name + "を焼き石に置く", -1, null) : AtPlate(at) || BareSeat(at) ? (Plate, name + "を皿にのせる", -1, null) : f.Over(to) ? (Blaze, name + "を炭に置く", -1, null) : (0, name, -1, null);
    }
    if (hand.Pot && l.PotHeld && settling is null) { if (ToSeat(at)) return InPotNow() ? (Seat, "鍋をお客に出す", -1, null) : (0, "鍋は空。何か入れてから", -1, null); var to = Stand(at); if (BySlab(at)) return SlabStand(at) is null ? (0, "焼き石がふさがっている", -1, null) : (Oven, "鍋を焼き石にかける", -1, null); return to == AtNet() ? (Grate, "鍋を網にかける", -1, null) : to == AtStones() ? (Stones, "鍋を火の横の石に置く", -1, null) : (0, "鍋", -1, null); }
    if (hand.Plate && d.Held && landing is null) return ToSeat(at) || ToSeat(at + hand.Grip * .5f) ? onIt.Count > 0 || withIt.Count > 0 ? (Seat, "皿をお客に出す", -1, null) : (0, "皿は空。料理をのせてから", -1, null) : (0, "皿", -1, null);
    if (hand.Staking && scene.Spit is { } own)
    {
        if (own.Now is MeatSpit.Hold.Hand or MeatSpit.Hold.Press or MeatSpit.Hold.Inside && !own.Driven) { var (grain, why, fish) = Skewer3(own, at); if (fish is not null) return (0, "木の棒をヤマメに刺す", -1 - fish.Id, null); return why is not null ? (0, why, -1, null) : grain >= 0 ? (0, "木の棒を鹿肉に刺す", grain, null) : (0, "木の棒", -1, null); }
        if (own.Now == MeatSpit.Hold.Carried) return AtPlate(at) || BareSeat(at) ? (Plate, OnRod(own) + "を皿に抜く", -1, null) : Fireside(at) ? (Blaze, "火のそばに立てる", -1, null) : ByPot(at) ? (Kettle, OnRod(own) + "を鍋に入れる", -1, null) : (0, "木の棒", -1, null);
    }
    if (hand.Salting)
    {
        string name = MeatPantry.Name(season), dust = "振ると、" + name + "がかかる"; if (hand.Still || Jar(at) is not null && !hand.Pouring) return (0, name, -1, null);
        return (hand.Pouring ? Sown(hand).What : Fed(at)) switch { MeatLarder => (Kettle, "振ると、" + name + "が鍋に入る", -1, null), MeatLarder.Thing => (0, dust, -1, null), int piece => (0, dust, volume.Inside.Select((full, i) => (full, i)).First(q => q.full && soft.PieceOf(q.i) == piece).i, null), _ => (0, name, -1, null) };
    }
    if (held is { Settling: 0 } h)
    {
        if (potting) return (Kettle, "鹿肉を鍋に入れる", -1, null); if (grating) return (Grate, "鹿肉を網に置く", -1, null); if (ByPot(at)) return (0, "鹿肉は大きくて鍋に入らない", -1, null); if (AtPlate(at) || BareSeat(at)) return (Plate, "鹿肉を皿にのせる", -1, null); if (BySlab(at)) return (Oven, "鹿肉を焼き石に置く", -1, null);
        if (Onto(at) is { } stick) return Refused(soft.PieceOf(h.Grain)) is { } no ? (0, no, -1, null) : (0, "鹿肉を棒に刺す", -1, stick); return DropPoint(at, 0) is var floor && f.Over(floor) ? (Blaze, "鹿肉を炭に置く", -1, null) : (0, "鹿肉", -1, null);
    }
    return (0, "", -1, null);
}
string OnRod(MeatSpit own) => own.Find is null ? "鹿肉" : "ヤマメ";
// Every touch leaves a ring round the finger, bright when it got hold of something, and says above the finger what that is.
void FreeTouch(Hand hand, PointerEventKind kind, PointerButton button, Vector2 at)
{
    if (hand.Pending is { } wait)
    {
        if (kind is PointerEventKind.CancelAll or PointerEventKind.Cancel) hand.Pending = null;
        else if (wait.Released is null)
        {
            hand.Last = at;
            if (Vector2.Distance(at, hand.Began) > .012f) hand.Still = false;
            if (kind == PointerEventKind.Up) hand.Pending = wait with { Released = tick };
        }
        return;
    }
    bool down = kind == PointerEventKind.Down && button == PointerButton.Primary, up = kind == PointerEventKind.Up, was = armed, idle = !choosing && !reading && !helping && !meal.Active && served is null;
    // What the finger has at the moment it lets go says which place is meant.
    bool tapped = up && hand.Still && Vector2.Distance(at, hand.Began) <= .012f && tick - hand.BeganAt < 24 && !hand.Spent, had = up && !hand.Spent && (held is not null || hand.Thing is { Held: true } || hand.Pot && scene.Larder!.PotHeld || hand.Plate && scene.Dish!.Held || hand.Staking); bool plate = hand.Plate, spice = hand.Salting; var thing = hand.Thing; int grain = hand.Grain; bool pot = hand.Pot || potting && had, net = grating && had; var stick = hand.Staking || hand.Rolling ? scene.Spit : null;
    Touching(hand, kind, button, at);
    if (!spice && (tapped || had || up && !hand.Still && (plate || pot || grain >= 0 || thing is not null || stick is not null)) && idle && !was && !armed)
    {
        // A flick can end before the first frame of travel.
        spot = plate ? Plate : pot && thing is null && grain < 0 ? Kettle : stick is { Now: MeatSpit.Hold.Planted } ? Blaze :
            thing is not null && sent.LastOrDefault(s => s.Thing == thing) is { Thing: not null } flight ? flight.Pot ? Kettle : Region(flight.To) :
            grain >= 0 && held is { Settling: > 0 } ? potting ? Kettle : grating ? Blaze : Region(dropped) :
            net ? Blaze : thing is { Eaten: < 0 } ? Region(thing.At) : grain >= 0 && soft.PieceOf(grain) >= 0 ? Region(soft.At(grain)) : Pointed(at);
    }
    if (kind is PointerEventKind.Up or PointerEventKind.Cancel or PointerEventKind.CancelAll) chosen = default;
    if (!down || choosing || reading) return;
    // What was taken shines until it is let go; only a touch that took nothing leaves a ring.
    if (hand.Spent || hand.Lining) chosen = default; bool button2 = FreeButtons().Any(b => MeatWords.Inside(b.At, at));
    string name = chosen.What == Got.Nothing && hand.Looking && !button2 ? Pointed(at) switch { Blaze => "火", Rock => "岩", Herbs => "葉", _ => Place(at, 0) is { } seat5 && scene.Dish!.AtSeat(seat5) ? "お客の席" : "" } : armed && !was ? "包丁" : "";
    if (chosen.What == Got.Nothing) touched = (at, tick, name, button2 || armed && !was);
}
// ---- the camp has five places: the fire, the pot, the plate, the rock and the leaves. A touch chooses one; its glass brings it close ----
int Region(Vector3 p)
{
    var l = scene.Larder!; var f = scene.Fire!; if (Vector2.Distance(new(p.X, p.Z), new(l.Pot.X, l.Pot.Z)) < MeatLarder.Inner + .012f) return Kettle; if (scene.Dish!.Over(p, .02f)) return Plate; if (f.Over(p) || f.OnNet(p, .02f)) return Blaze; if (MeatKitchen.OnSlab(new(p.X, p.Z), .02f)) return Oven;
    return MathF.Abs(p.X) < soft.BoardHalf.X && MathF.Abs(p.Z) < soft.BoardHalf.Y ? Rock : Vector2.Distance(new(p.X, p.Z), l.Leaves) < .17f ? Herbs : 0;
}
int Pointed(Vector2 at) { int r = Place(at, 0) is { } p ? Region(p) : 0; return r == 0 && ByGrate(at) ? Blaze : r; }
Vector2[] Around(int place)
{
    var l = scene.Larder!; var f = scene.Fire!; var d = scene.Dish!; if (place == Rock) { var b = soft.BoardHalf * .93f; float y = soft.BoardTop; return [Screen(new(-b.X, y, -b.Y)), Screen(new(b.X, y, -b.Y)), Screen(new(b.X, y, b.Y)), Screen(new(-b.X, y, b.Y))]; }
    var (at, rx, rz) = place switch { Kettle => (l.Pot + new Vector3(0, MeatLarder.Tall, 0), MeatLarder.Inner, MeatLarder.Inner), Plate => (new Vector3(d.Middle.X, d.Floor, d.Middle.Y), MeatDish.Edge, MeatDish.Edge), Blaze => (new Vector3(f.Middle.X, f.Ground + .01f, f.Middle.Y), .150f, .175f), Oven => (new Vector3(MeatKitchen.Hearth.X, f.SlabTop, MeatKitchen.Hearth.Y), MeatKitchen.SlabX, MeatKitchen.SlabZ), _ => (new Vector3(l.Leaves.X, f.Ground, l.Leaves.Y + .01f), .145f, .135f) };
    return [.. Enumerable.Range(0, 40).Select(n => { var (s, c) = MathF.SinCos(n * MathF.Tau / 40); return Screen(at + new Vector3(c * rx, 0, s * rz)); })];
}
// Everything that roasts now, on a stick, on the grate or on the embers.
List<(Vector3 At, MeatSpit? Stick, int Grain)> Roasting()
{
    var all = new List<(Vector3, MeatSpit?, int)>(); var l = scene.Larder!; var f = scene.Fire!; foreach (var s in scene.Spits) if (s.Now == MeatSpit.Hold.Planted && s.Loaded && !s.Busy) all.Add((s.At, s, -1));
    if (gauge is not null) foreach (var g in gauge.Lumps) if (soft.PieceOf(g.Anchor) == g.Piece && !(held is { } h && soft.PieceOf(h.Grain) == g.Piece) && !l.Potted.Contains(g.Piece) && !scene.Spits.Any(s => s.Carries(g.Piece)) && InHeat(g.Anchor)) all.Add((soft.At(g.Anchor), null, g.Anchor));
    foreach (var t in l.Things) if (!t.Held && t.Eaten < 0 && !l.Inside(t) && t.Spit is null && (f.OnNet(t.At) || f.Over(t.At) && t.At.Y < f.Top)) all.Add((t.At, null, Blaze)); return all;
}
void Touching(Hand hand, PointerEventKind kind, PointerButton button, Vector2 at)
{
    pointed = at;
    bool done = kind is PointerEventKind.Up or PointerEventKind.Cancel or PointerEventKind.CancelAll;
    if (kind != PointerEventKind.Down && Vector2.Distance(at, hand.Began) > .012f) hand.Still = false;
    bool tap = kind == PointerEventKind.Up && hand.Still && tick - hand.BeganAt < 24;
    if (kind == PointerEventKind.Down)
    {
        if (button != PointerButton.Primary) return; if (choosing) { hand.Spent = true; for (int n = 0; n < MeatStage.All.Length; n++) if (MeatWords.Inside(MeatStage.Place(n), at)) { sound?.Button(); if (n == 0) choosing = false; else { Next = MeatStage.All[n].Start; Chosen = leaving = true; } begun = true; } return; } hand.Began = at; hand.BeganAt = tick; hand.Still = true; hand.Grain = -1; hand.Onset = null; hand.Prior = null; hand.Last = at; hand.Spent = false; chosen = default;
        void Stop(string reason) { hand.Spent = true; sound?.Cannot(); Say("", reason); }
        void Begin(string name, Action take, bool waitForFood = false)
        {
            if (Moving() || waitForFood && sent.Count > 0) hand.Pending = (take, name, null);
            else take();
        }
        if (Delivering()) { Stop("お客の席へ運んでいる"); return; }
        if (tick - curtain < 40) { Stop("次のお客を迎えている"); return; }
        foreach (var b in FreeButtons()) if (MeatWords.Inside(b.At, at))
        {
            hand.Spent = true; if (!reading && b.Text != "記録帳") sound?.Button();
            if (b.Text is "皿の上を切る" or "棒を抜く") Begin(b.Text, () => { hand.Spent = true; b.Press(hand); }, true);
            else b.Press(hand);
            return;
        }
        if (served is not null) { Stop(pictured ? "次は「次のお客へ」を押そう" : "お客が食べている"); return; }
        if (reading) { hand.Spent = true; return; }
        if (helping) { helping = false; hand.Spent = true; return; }
        if (chop is not null || flay is not null || boning is not null) { Stop("いま切っている。少し待とう"); return; }
        if (meal.Active) { hand.Spent = true; Eat(hand); return; }
        if (offForKnife >= 0) { Stop("棒を抜いている"); return; }
        if (armed && before is not null && glide is not null)
        {
            if (AtKnife(at) && ToKnife(at) <= 0) { LayKnife(); hand.Spent = true; }
            else if (Under(at) is { Kind: What.Meat } onStick && scene.Spits.Any(s => s.Carries(soft.PieceOf(onStick.Grain)))) { CutFocus(onStick.Grain); hand.Spent = true; }
            else Stop("真上に来てから線を引こう");
            return;
        }

        var under = Under(at); var (eye, way) = scene.Ray(at); var larder = scene.Larder!; var potHit = larder.PickPot(eye, way);
        void TakePot(bool stir) { hand.Pot = true; hand.From = larder.Pot; hand.Stirring = stir; hand.Sown = at; }
        void SeasonWith(Season jar)
        {
            if (jar != season) (season, dosed) = (jar, 0); chosen = new(Got.Jar, Jar: jar);
            hand.Salting = true; hand.Sown = at; hand.Seasoned = hand.Pouring = false; hand.Turn = hand.Turned = hand.Aim = at; hand.Swing = default; hand.Shakes = hand.Waited = 0; hand.ShookAt = -1000; hand.Pinch = hand.Owed = 0; dosed = 0;
        }
        void Knife()
        {
            hand.Spent = true;
            if (armed) LayKnife(); else { armed = true; taken = tick; OverRock(); }
        }
        if (armed && before is not null)
        {
            // Lines may start outside the food. Resolve a tap or a missed stroke only at release.
            hand.Lining = true; lumps = Cuttable(); return;
        }
        if (armed)
        {
            if (AtKnife(at)) { Begin("包丁", Knife, true); return; }
            if (under.Kind == What.Nothing && Jar(at) is { } spice) { LayKnife(); SeasonWith(spice); return; }
            if (potHit is not null && under.Kind == What.Nothing) { LayKnife(); chosen = new(Got.Pot); Begin("鍋", () => TakePot(false), true); return; }
            if (under.Kind == What.Nothing && AtPlate(at)) { LayKnife(); chosen = new(Got.Plate); Begin("皿", () => TouchPlate(hand, at), true); return; }
            if ((under.Kind == What.Meat ? under : Beside(at, .055f) ?? Beside(at, .12f)) is { } target) { hand.Spent = true; CutFocus(target.Grain); return; }
            Stop("切る物を岩か皿に置こう"); return;
        }
        chosen = Choose(at); var (find, own, grain) = (chosen.Find, chosen.Stick, chosen.Grain);
        switch (chosen.What)
        {
            case Got.Box: hand.Spent = true; MeatKitchen.Opened = true; sound?.SetPlate(); return;
            case Got.Plate: Begin("皿", () => TouchPlate(hand, at), true); return;
            case Got.Pot: Begin("鍋", () => TakePot(false), true); return;
            case Got.Stir: Begin("鍋", () => TakePot(true), true); return;
            case Got.Knife: Begin("包丁", Knife, true); return;
            case Got.Jar: SeasonWith(chosen.Jar); return;
            case Got.Find: var grip = Screen(find!.At) - at; if (grip.Length() > .10f) grip = default; Begin(MeatLarder.Name(find.What), () => { hand.Thing = hand.TookThing = find; hand.Grip = grip; }, find.Held); return;
            case Got.Stick when own!.Now == MeatSpit.Hold.Lying:
                Begin("木の棒", () =>
                {
                    scene.Spit = own;
                    if (own.Seize(Level(at, own.Level), Loose(), Loose(true), scene.Larder!.Things.Any(own.Takes))) hand.Staking = true;
                    else Stop("棒に刺せる大きさの肉も、魚もない");
                });
                return;
            case Got.Stick when own!.Now == MeatSpit.Hold.Back: Stop("棒が岩に戻っている"); return;
            case Got.Stick or Got.OnStick: Begin("木の棒", () => { scene.Spit = own; hand.Rolling = true; hand.Grain = hand.TookGrain = grain; if (grain < 0) hand.TookGrain = -1; }); return;
            case Got.Hide: Begin("毛皮", () =>
            {
                if (stow is not null || folding is not null) { folding = null; stow = null; scene.Skin!.Release(); }
                if (scene.Skin!.Flap(eye, way, .030f) is not { } rag || scene.Skin.Take(rag.At, rag.Sheet) is not { } from) { Stop("毛皮が動いた。もう一度つかもう"); return; }
                glide = null; hand.Peeling = true; hand.From = from; hand.Grip = Screen(from) - at; hideAt = from; bared = scene.Skin.Free;
            }); return;
            case Got.Meat: Begin("鹿肉", () => { if (soft.PieceOf(grain) < 0) { Stop("肉が動いた。もう一度つかもう"); return; } hand.Grain = hand.TookGrain = grain; }); return;
        }
        hand.Looking = true; return;
    }
    if (hand.Spent) { hand.Last = at; if (done) hand.Spent = false; return; }
    if (hand.Peeling)
    {
        hand.Last = at; if (!done) return; hand.Peeling = false; hand.Grip = default; var hide = scene.Skin!; if (hide.Loose) { { hide.Whole(); stow = (0, hide.Hand); } sound?.Peel(.6f); } else { if (hide.Seam() is { } seam && hide.Hand - seam is var laid7 && (laid7 with { Y = 0 }).Length() > .012f) folding = (0, hide.Hand, Vector3.Normalize(laid7 with { Y = 0 })); else hide.Release(); if (kind == PointerEventKind.Up && !flayHint && hand.Still) { flayHint = true; Say("", "毛皮の端は、引くとはがれる"); } }
        return;
    }
    if (hand.Lining)
    {
        hand.Last = at; line = hand.Still ? null : Drawn(hand.Began, at); if (!done) return; hand.Lining = false; var meant = kind == PointerEventKind.Up ? line : null; line = null;
        if (kind != PointerEventKind.Up) return;
        if (meant is not null && Skins(meant)) { flay = (0, meant); learnt = true; sound?.Slice(); return; }
        if (meant is { Parts.Count: > 0 }) { Chop(meant); return; }
        var start = Under(hand.Began);
        if (start.Kind == What.Meat && (tap || scene.Spits.Any(s => s.Carries(soft.PieceOf(start.Grain))))) { CutFocus(start.Grain); return; }
        if (tap && AtKnife(at)) { LayKnife(); return; }
        var ray = scene.Ray(hand.Began);
        if (start.Kind == What.Nothing && scene.Larder!.Touch(ray.Origin, ray.Direction, .004f) is null)
        {
            bool pot = scene.Larder.PickPot(ray.Origin, ray.Direction) is not null;
            if (pot || AtPlate(hand.Began) && !plating)
            {
                // The blade missed the food and the finger took hold of a vessel.
                LayKnife();
                if (pot) { hand.Pot = true; hand.From = scene.Larder.Pot; }
                else TouchPlate(hand, hand.Began);
                Touching(hand, kind, button, at); return;
            }
            if (tap && Jar(at) is { } spice) { LayKnife(); Say("", $"{MeatPantry.Name(spice)}は、料理の上まで運んで振る"); return; }
        }
        if (tap && Beside(at, .05f) is { } other) CutFocus(other.Grain);
        else Say("", "食材を横切る線を引こう");
        return;
    }
    if (hand.Salting)
    {
        hand.Last = at; if (scene.Larder is not null) Swung(hand, at);
        if (!done) return;
        if (kind == PointerEventKind.Up)
        {
            // What the last shakes loosened still falls.
            string name = MeatPantry.Name(season); if (!hand.Still && hand.Owed > 0 && Jar(hand.Aim) is null && Sown(hand).What is not null) { hand.Pinch += hand.Owed; Shed(hand); dosedAt = tick + 2; }
            if (hand.Still) Say("", $"{name}は、料理の上まで運んで振る"); else if (!hand.Seasoned && Jar(at) is null) { sound?.Cannot(); Say("", Fed(at) is not null ? $"{name}は、振るとかかる" : $"{name}は、食材か鍋の上で振る"); }
        }
        hand.Pouring = false; hand.Owed = 0; scene.Dish!.Spoon = null;
        hand.Salting = false; return;
    }
    if (hand.Thing is not null || hand.Pot) { hand.Last = at; Things(hand, kind, tap, done); return; }
    if (hand.Plate)
    {
        var d = scene.Dish!; hand.Last = at;
        if (!hand.Still && !d.Held && (!done || kind == PointerEventKind.Up)) TakePlate();
        if (!done) return;
        hand.Plate = false;
        if (!d.Held) { if (tap && !Big() && Served()) Say("", Zooms("1つずつつかめる")); return; }
        bool seat = kind == PointerEventKind.Up && (ToSeat(at) || ToSeat(at + hand.Grip * .5f));
        if (seat && onIt.Count == 0 && withIt.Count == 0) { Say("", "料理をのせてから運ぶ"); landing = (hand.From, false); }
        else if (seat && withIt.Count == 0 && volume.Inside.Select((full, i) => full && onIt.Contains(soft.PieceOf(i))).Count(p => p) * volume.H * volume.H * volume.H * 1.06e6 <= 5)
        {
            Say("", "肉が少ない。もう少しのせよう"); landing = (hand.From, false);
        }
        else if (seat) landing = (new(d.Seat!.Value.X, d.SeatTop, d.Seat.Value.Y), true);
        else if (kind != PointerEventKind.Up) landing = (hand.From, false);
        else
        {
            var want = Level(at + hand.Grip, d.Ground);
            if (d.OnStump(Level(at, d.Top0))) want = new(d.Home.X, d.Top0, d.Home.Y);
            if (MeatKitchen.On && (MeatKitchen.OnSide(new(Level(at, d.Ground + MeatKitchen.SideHigh).X, Level(at, d.Ground + MeatKitchen.SideHigh).Z)) || Vector2.Distance(new(want.X, want.Z), MeatKitchen.Side) < .19f)) want = new(MeatKitchen.Side.X, d.Ground + MeatKitchen.SideHigh, MeatKitchen.Side.Y);
            var rest = RestVessel(want, hand.From, true);
            // No room there: it goes back to where it was taken, not to some far place.
            if (Vector2.Distance(new(rest.X, rest.Z), new(want.X, want.Z)) > .16f) { Say("", "そこには皿を置けない"); rest = hand.From; }
            landing = (rest, false);
            if (!plateHint && !Big() && rest != hand.From && onIt.Count + withIt.Count > 0) { plateHint = true; Say("", Zooms("1つずつつかめる")); }
        }
        return;
    }
    if (hand.Rolling)
    {
        // A stick with meat: a tap at the fire turns it by a quarter, a tap on the rock offers to draw it out, a drag takes it along.
        var own = scene.Spit!;
        // From afar a drag carries it. From close by, where one watches the meat, a drag to the side rolls it under the finger, and one up or down carries it.
        if (Big() && own.Now == MeatSpit.Hold.Planted && !hand.Still)
        {
            hand.Prior ??= MathF.Abs(at.Y - hand.Began.Y) * 9 / 16 > MathF.Abs(at.X - hand.Began.X) ? Vector2.UnitY : Vector2.UnitX;
            bool away = hand.Prior == Vector2.UnitY;
            if (at.Y >= hand.Began.Y - .09f && !(away && at.Y > hand.Began.Y + .09f))
            {
                if (!away) own.Turn((at.X - hand.Last.X) * 14);
                hand.Last = at;
                if (done) { hand.Rolling = false; hand.Grain = -1; if (away && kind == PointerEventKind.Up) Say("", "棒を上下に大きく引くと運べる"); }
                return;
            }
        }
        if (hand.Still)
        {
            hand.Last = at; if (!done) return;
            hand.Rolling = false; hand.Grain = -1; if (!tap) return;
            if (own.Now == MeatSpit.Hold.Planted) own.Turn(own.Find is null ? MathF.PI / 2 : MathF.PI);
            else drawn = (own, tick);
            return;
        }
        hand.Rolling = false; hand.Grain = -1; hand.From = own.At;
        own.Raise(Level(done ? hand.Began : at, own.Level + .04f));
        hand.Staking = true;
    }
    if (hand.Staking)
    {
        var own = scene.Spit!; own.Move(Level(at, own.Level)); if (own.Now == MeatSpit.Hold.Carried) own.ToFire = Fireside(at) && !AtPlate(at) && !BareSeat(at); hand.Last = at; if (!done) return; hand.Staking = false;
        if (kind != PointerEventKind.Up) { own.CancelHand(); return; }
        if (own.Now != MeatSpit.Hold.Carried)
        {
            var (lump, why, fish) = Skewer3(own, at); var ray = scene.Ray(at);
            if (fish is not null && own.Thread(fish)) return;
            if (lump >= 0 && why is null && own.Drive(lump)) return;
            own.CancelHand(); Say("", why ?? (scene.Larder!.Touch(ray.Origin, ray.Direction) is { } not ? not.Thing.What == MeatLarder.Kind.Yamame ? scene.Larder.InCrate(not.Thing) ? "魚は箱から出すと刺せる" : "切った魚は、棒に刺せない" : "きのこや野草には棒を刺せない" : "棒は肉か魚の上で離すと刺さる"));
            return;
        }
        var fireAt = scene.Fire!;
        var atFire = Level(at, fireAt.Top);
        bool plant = Fireside(at);
        if (AtPlate(at) || BareSeat(at))
        {
            if (own.Find is not null) FreeFish(own, new(scene.Dish!.Middle.X, scene.Dish.Floor + .012f, scene.Dish.Middle.Y)); else { laid = own.Pinned; own.Off(scene.Dish); }
            if (BareSeat(at)) Say("", "席へは皿ごと運ぼう");
        }
        else if (!plant && ByPot(at))
        {
            int pin = own.Pinned; if (own.Find is not null) { FreeFish(own, null); own.ToFire = null; return; }
            if (pin >= 0 && Fits(pin))
            {
                var l = scene.Larder!;
                own.Off(null, l.Pot + new Vector3(0, .040f, 0));
                if (own.Busy) l.Potted.Add(soft.PieceOf(pin));
            }
            else { own.SetDown(atFire, false); Say("", "大きくて鍋に入らない。切り分けよう"); }
        }
        else
        {
            own.SetDown(atFire, plant);
            if (!plant && (MathF.Abs(atFire.X) > soft.BoardHalf.X || MathF.Abs(atFire.Z) > soft.BoardHalf.Y))
                Say("", "刺した棒は岩か火のそばに置ける");
        }
        own.ToFire = null; if (own.Now == MeatSpit.Hold.Carried) { own.Return(); Say("", "棒を岩に置いてから抜こう"); }
        return;
    }
    if (hand.Grain >= 0)
    {
        if (held is null && !hand.Still && soft.PieceOf(hand.Grain) >= 0 && soft.GrabMiddle(hand.Grain))
        {
            int piece = soft.PieceOf(hand.Grain); float low = float.MaxValue; foreach (int i in volume.Some(3)) if (volume.Inside[i] && soft.PieceOf(i) == piece) low = Math.Min(low, soft.At(i).Y);
            heldFits = null;
            var grip = Screen(soft.Hand) - hand.Began;
            if (grip.Length() > .10f) grip = default; // a piece touched in flight may now be far from the press
            hand.Holding = true; held = (hand.Grain, soft.Hand, grip, soft.Hand.Y - low, soft.Hand, 0);
        }
        hand.Last = at; if (!done) return; int grain = hand.Grain; hand.Grain = -1;
        if (held is not { } h)
        {
            if (tap) StartTurning(hand, grain);
            if (kind == PointerEventKind.Up && turning is null) { sound?.Cannot(); Say("", "肉の真ん中をつかもう"); }
            return;
        }
        if (kind != PointerEventKind.Up) { dropped = h.From; potting = Tight(h.From); grating = !potting && scene.Fire!.OnNet(h.From); }
        else
        {
            dropped = MeatGoal(grain, at, h.Off, h.Lift, true);
            // Let go on a stick that lies there, the meat lies down beside it and the stick goes through it.
            if (Onto(at) is { } stick) { if (Refused(soft.PieceOf(grain)) is { } no) Say("", no); else skewer = (stick, grain); dropped.Z = Math.Min(dropped.Z, .12f); }
        }
        held = h with { Settling = 1 }; return;
    }
    if (hand.Looking)
    {
        if (!hand.Still && Mapped()) { glide = null; float y = scene.Target.Y; var by = Level(hand.Last, y) - Level(at, y); by.Y = 0; Draw2(by); drift = Vector3.Lerp(drift, by, .5f); hand.Last = at; }
        if (!done) return; hand.Looking = false; if (drift.Length() > .03f) drift *= .03f / drift.Length(); if (!tap) return; drift = default;
        if (armed) return;
        if (MeatKitchen.On && scene.Distance > .5f && MeatKitchen.Told(Level(at, scene.Fire!.Ground + .06f) is var on3 ? new(on3.X, on3.Z) : default) is { } not3) Say("", not3);
        // A tap on nothing moves nothing, unless the view was turned: then it looks the old way again, at the same place.
        if (MathF.Abs(scene.Yaw - Wide.Yaw) > .03f || MathF.Abs(scene.Pitch - Wide.Pitch) > .03f) { glide = (0, (scene.Yaw, scene.Pitch, scene.Distance, scene.Target)); glideTo = (Wide.Yaw, Wide.Pitch, scene.Distance, scene.Target); }
    }
    hand.Last = at;
}
// The fish comes off the stick and goes there; null: into the pot.
void FreeFish(MeatSpit own, Vector3? to) { if (own.Free() is not { } fish) return; fish.Held = true; sent.Add((fish, to ?? new(0, scene.Larder!.Tallest + .030f, 0), to is null, tick)); sound?.Stab(2); }
// The knife in the hand swings beside the meat too, not only on it.
Touch? Beside(Vector2 at, float far) { for (int n = 0; n < 8; n++) { var (s, c) = MathF.SinCos(n * MathF.PI / 4); if (Under(at + new Vector2(c * 9 / 16, s) * far) is { Kind: What.Meat } meat) return meat; } return null; }
void FreeStep(Hand hand)
{
    if (MeatKitchen.Hunt) { HuntStep(hand); return; }
    playing = hand; foreach (var one in scene.Spits) { if (one.Missed) { one.Missed = false; Say("", "うまく刺さらなかった。もう一度"); } if (one.Popped > 0) { sound?.Stab(one.Popped); one.Popped = 0; } one.Show(); } Strew(hand); scene.Dish!.Spoon = hand.Salting && !hand.Still ? (season, Level(hand.Last - new Vector2(0, .040f), scene.Dish.Floor + .055f), hand.Pouring ? tick : -1) : null;
    if (tick % 4 == 0) roasting = Near();
    // A mouse sees what it would take before it takes it.
    if (!finger && tick % 4 == 0)
    {
        bool idle = first is null && !choosing && !reading && !helping && !meal.Active && before is null && served is null && !Moving() && sent.Count == 0 && !Delivering() && !FreeButtons().Any(b => MeatWords.Inside(b.At, pointed)); hovered = idle && armed && Under(pointed) is { Kind: What.Meat } below ? below.Grain : -1;
        if (!idle || armed) aimedAt = default; else if (Vector2.Distance(pointed, aimedFrom) > .0015f || tick % 24 == 0) { aimedAt = Choose(pointed); aimedFrom = pointed; }
    }
    if (threads is { } pair && !pair.Fish.Held) { threads = null; if (!pair.Stick.Thread(pair.Fish)) Say("", "棒に刺せなかった"); }
    if (MeatKitchen.On && MeatKitchen.Lid != (MeatKitchen.Opened ? 1 : 0)) MeatKitchen.Lid = Math.Clamp(MeatKitchen.Lid + (MeatKitchen.Opened ? 1 / 42f : -1 / 30f), 0, 1);
    // The meat that was laid on a stick has come to rest there.
    if (skewer is { } two && held is null) { skewer = null; if (soft.PieceOf(two.Grain) >= 0 && two.Stick.Now == MeatSpit.Hold.Lying && two.Stick.Seize(two.Stick.Point, Loose(), Loose(true)) && !two.Stick.Drive(two.Grain)) two.Stick.CancelHand(); }
    if (chop is { } c) chop = Fall(c); Skinning(hand); if (!seatHint && tick % 30 == 15 && tick - saidAt > 240 && served is null && !armed && Served()) { seatHint = true; Say("", "皿を引いて「お客の席」へ運ぶと、出せる"); } if (!lensHint && tick % 30 == 0 && tick - saidAt > 180 && spot is Blaze or Kettle && !Big() && !armed && served is null) { lensHint = true; Say("", Zooms("近くで見られる")); }
    // Keep one gesture, including its release. Never repeat hit testing after the target has moved.
    if (offForKnife >= 0 && !Moving()) { int which = offForKnife; offForKnife = -1; if (armed) Approach(which); }
    if (hand.Pending is { } pending && !Moving() && sent.Count == 0)
    {
        var end = hand.Last;
        hand.Pending = null;
        hand.Spent = false;
        if (pending.Released is { } upAt) hand.BeganAt += tick - upAt;
        hand.Last = hand.Began;
        pending.Begin();
        if (!hand.Still) Touching(hand, PointerEventKind.Move, PointerButton.Primary, end);
        if (pending.Released is not null) FreeTouch(hand, PointerEventKind.Up, PointerButton.Primary, end);
    }
    if (hand.Still && tick - hand.BeganAt >= 24 && !hand.Spent && !hand.Rolling && (hand.Thing is not null || hand.Grain >= 0 && !hand.Staking)) { hand.Still = false; Touching(hand, PointerEventKind.Move, PointerButton.Primary, hand.Last); }
    if (held is { } h)
    {
        // Over the edges of things first, then down.
        if (!soft.Holding) { held = null; hand.Holding = false; }
        else
        {
            var l = scene.Larder!;
            var goal = h.Settling > 0 ? dropped : MeatGoal(h.Grain, hand.Last, h.Off, h.Lift, false);
            bool inside = Tight(h.At);
            if (soft.PieceOf(h.Grain) is >= 0 and var piece)
            {
                if (potting) l.Potted.Add(piece);
                else if (!inside) l.Potted.Remove(piece);
            }
            bool blocked = h.Settling > 0 && grating && PotOnNet();
            if (blocked) { PotAside(); h.Settling = 1; goal.Y += .13f; }
            float off = Vector2.Distance(new(goal.X, goal.Z), new(h.At.X, h.At.Z));
            if (off > .012f && (potting || inside))
            {
                float clear = l.Rim + h.Lift + .008f;
                goal.Y = Math.Max(goal.Y, clear);
                if (h.At.Y < clear - .012f && Vector2.Distance(new(h.At.X, h.At.Z), new(l.Pot.X, l.Pot.Z)) < MeatLarder.Inner + .05f)
                    goal = goal with { X = h.At.X, Z = h.At.Z };
            }
            if (off > .05f) goal.Y = Math.Max(goal.Y, scene.BoardTop + h.Lift + .035f);
            var step = (goal - h.At) * .16f; float most = 1.1f / 60; if (step.Length() > most) step *= most / step.Length();
            h.At += step; soft.MoveHand(h.At); if (h.Settling > 0 && !blocked && (Vector3.Distance(dropped, h.At) < .004f && h.Settling > 10 || h.Settling > 150)) { if (h.Settling > 150 && Vector3.Distance(dropped, h.At) > .012f) Say("", "届かないので手前に置いた"); soft.Release(); held = null; hand.Holding = false; laid = h.Grain; Laid(h.At, OnPlate(h.Grain), l.Potted.Contains(soft.PieceOf(h.Grain))); } else held = h with { Settling = h.Settling > 0 ? h.Settling + 1 : 0 };
        }
    }
    Lardering(hand);
    // What is carried to the edge of the picture draws the view along.
    if (glide is null && leaning is null && (held is { Settling: 0 } || hand.Salting && !hand.Still || hand.Thing is { Held: true } || hand.Pot && scene.Larder!.PotHeld || hand.Plate && scene.Dish!.Held && landing is null || hand.Staking && scene.Spit!.Now == MeatSpit.Hold.Carried))
    {
        float rim3 = MeatKitchen.On ? .09f : .06f, side = hand.Last.X < rim3 ? -1 : hand.Last.X > 1 - rim3 ? 1 : 0, deep = hand.Last.Y < .06f ? 1 : hand.Last.Y > .95f && (scene.Distance < Wide.Distance - .1f || scene.Target.Z < Wide.Target.Z - .01f) ? -1 : 0; if (side != 0 || deep != 0) { glide = null; var back = new Vector3(-MathF.Sin(scene.Yaw), 0, -MathF.Cos(scene.Yaw)); var to = scene.Target + (Vector3.Cross(back, Vector3.UnitY) * side + back * deep) * (.30f / 60); /* the wide kitchen passes by quicker the longer the hand stays there, and eases off where it ends */ if (MeatKitchen.On && side != 0) { hauled = Math.Min(1, hauled + 1 / 50f); to += Vector3.Cross(back, Vector3.UnitY) * side * (.42f / 60 * Smooth(hauled)); } else hauled = 0; scene.Target = Inside(to); if (hand.Staking) scene.Spit!.Move(Level(hand.Last, scene.Spit.Level)); } else hauled = 0;
    }
    else hauled = 0;
    // Meat away from the fire hardly cooks on.
    if (tick % 15 == 0) { var sum = new Dictionary<int, (Vector3 At, int Many)>(); foreach (int i in volume.Some(29)) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var p) { var s = sum.GetValueOrDefault(p); sum[p] = (s.At + soft.At(i), s.Many + 1); } var m = scene.Fire!.Middle; aside = [.. sum.Where(s => Vector2.Distance(new(s.Value.At.X / s.Value.Many, s.Value.At.Z / s.Value.Many), m) > .25f && !MeatKitchen.OnSlab(new(s.Value.At.X / s.Value.Many, s.Value.At.Z / s.Value.Many), .02f)).Select(s => s.Key)]; }
    if (glide is { } g && hand.Pending is null && !meal.Active) { float at = g.At + 1 / Math.Max(75 + 40 * Math.Max(0, Vector3.Distance(glideTo.Target, g.From.Target) - .5f) /* and not faster past the eyes */, 100 * MathF.Abs(glideTo.Yaw - g.From.Yaw)) /* never faster than a head turns */, t = Smooth(at); scene.Yaw = float.Lerp(g.From.Yaw, glideTo.Yaw, t); scene.Pitch = float.Lerp(g.From.Pitch, glideTo.Pitch, t); scene.Distance = float.Lerp(g.From.Distance, glideTo.Distance, t); scene.Target = Vector3.Lerp(g.From.Target, glideTo.Target, t); glide = at >= 1 ? null : g with { At = at }; }
}
// The hide: fingers that pull it, the knife that goes along below it, and the way it takes when it is off.
void Skinning(Hand hand)
{
    if (!volume.Ribs && !MeatFlank.On || scene.Skin is not { } hide) return; if (tick % 12 == 0) hide.Dress(scene.Heat); if (boning is null && flay is null && tick % 2 == 0 && flat is not null) flat = null;
    if (hand.Peeling)
    {
        // It is drawn along the ground under the finger, and up, the further the higher.
        var to = Level(hand.Last + hand.Grip, hand.From.Y); var off = to - hand.From; off.Y = 0; float far = off.Length(); to.Y = hand.From.Y + Math.Min(.075f, .010f + far * .65f); var step = (to - hideAt) * .18f; float most = .55f / 60; if (step.Length() > most) step *= most / step.Length(); hideAt += step; hide.MoveHand(hideAt);
        if (tick % 9 == 0) { int free = hide.Free; if (free > bared + 2) sound?.Peel(.15f + (free - bared) * .012f); bared = free; }
    }
    if (folding is { } fold)
    {
        // Let go, it is laid back over the side it was drawn to, its white side up, so that one sees where it still holds.
        var to = fold.From + fold.Way * .040f; to.Y = Math.Max(scene.Fire!.Ground + .02f, fold.From.Y - .035f); hide.MoveHand(Vector3.Lerp(fold.From, to, Smooth(fold.Tick / 26f))); folding = (fold.Tick + 1, fold.From, fold.Way); if (fold.Tick >= 34 || hide.Loose) { folding = null; if (hide.Loose) { hide.Whole(); stow = (0, hide.Hand); } else hide.Release(); }
    }
    for (int n = tipping.Count - 1; n >= 0; n--)
    {
        // A cutlet that is free falls on its side and shows its eye.
        var (rib, way, at) = tipping[n]; int one = RibPiece(rib); var own = one < 0 ? [] : soft.RibsOf(one); if (at > 26 || own.Count != 1 || MathF.Abs(own[0].Up.Y) < .25f) { tipping.RemoveAt(n); continue; }
        var foot = (own[0].A + own[0].B) / 2 + way * .010f; foot.Y = Math.Min(own[0].A.Y, own[0].B.Y) - .008f; soft.Tip(one, foot, Vector3.Cross(Vector3.UnitY, way) * 6.5f); tipping[n] = (rib, way, at + 1);
    }
    soft.Braced = hide.Holding && stow is null;
    if (stow is { } laid)
    {
        // Off the meat: laid on the ground beyond the box, out of the way.
        float t = Math.Min(1, laid.Tick / 80f), u = Smooth(t); var end = MeatKitchen.Hunt ? scene.Kitchen!.HuntAt + new Vector3(-.20f, .080f, -.02f) : new Vector3(-.90f, scene.Fire!.Ground + .09f, .02f); var over = (laid.From + end) / 2 + new Vector3(0, .26f, 0); hide.Haul(Vector3.Lerp(Vector3.Lerp(laid.From, over, u), Vector3.Lerp(over, end, u), u) - hide.Hand); stow = laid with { Tick = laid.Tick + 1 }; if (laid.Tick > 84) { hide.Release(); stow = null; }
    }
    if (flay is { } f)
    {
        const int long1 = 26; float t = f.Tick / (float)long1; var l = f.Line; var p = l.At(l.Length * Math.Clamp(t, 0, 1)); hide.Undo(p, .014f); float y = lumps.Count > 0 && l.Parts.Count > 0 ? l.Parts.Max(q => q.Of.High) + .006f : scene.Target.Y + .02f; var tip = new Vector3(p.X, y, p.Y); var away = new Vector3(l.Way.X, 0, l.Way.Y);
        flat = (tip - away * .16f + new Vector3(0, .05f, 0), tip, Vector3.Normalize(new Vector3(-l.Way.Y, -.5f, l.Way.X))); if (f.Tick % 8 == 0) { sound?.Peel(.4f); Feel(.25f); } flay = f.Tick >= long1 ? null : (f.Tick + 1, l); if (flay is null) flat = null;
    }
    if (boning is { } b)
    {
        const int long2 = 34; float t = Math.Clamp(b.Tick / (float)long2, 0, 1); var l = b.Line; var p = l.At(l.Length * t); float y = l.Parts.Max(q => q.Of.High); var tip = new Vector3(p.X, y - .012f, p.Y); var away = new Vector3(l.Way.X, 0, l.Way.Y); flat = (tip - away * .15f + new Vector3(0, .07f, 0), tip, Vector3.Normalize(new Vector3(-l.Way.Y * .3f, -1, l.Way.X * .3f)));
        if (b.Tick == long2 / 2) { soft.LiftBlade(); soft.Bare(b.Rib); scene.Refresh(); sound?.Peel(.5f); }
        if (b.Tick == long2) { flat = null; sound?.Bone(); int bone = RibPiece(b.Rib); if (bone >= 0 && soft.RibsOf(bone).Count > 0) soft.Shift(bone, new Vector3(l.Side.X, 0, l.Side.Y) * .012f); boning = null; } else boning = (b.Tick + 1, l, b.Rib);
    }
}
int RibPiece(int rib) { for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && volume.IsBone(i) && MeatRib.RibAt(volume.Position(i % volume.Nx, 0, 0).X) == rib) return soft.PieceOf(i); return -1; }
List<(string Text, UiBounds At, Action<Hand> Press)> FreeButtons()
{
    var list = new List<(string, UiBounds, Action<Hand>)>();
    if (Delivering() || tick - curtain < 40) return list;
    if (reading) { int last = (book!.Pages.Count - 1) / MeatWords.FreeCards; if (leaf > 0) list.Add(("新しい皿", new(650, 996, 160, 60), _ => leaf--)); list.Add(("閉じる", new(894, 996, 132, 60), _ => reading = false)); if (leaf < last) list.Add(("前の皿", new(1110, 996, 132, 60), _ => leaf++)); return list; }
    if (served is { } dish) { if (meal.Active) return list; if (!dish.Eating) { } else if (pictured) list.Add(("次のお客へ", new(1560, 930, 260, 90), _ => { if (tick - curtain > 40) curtain = tick; })); return list; }
    bool plate = roasting?.Grain == Plate, kettle = roasting?.Grain == Kettle, wider = !helping && !armed && !meal.Active && scene.Distance < Wide.Distance * .72f; float next = 60;
    void Low(string text, float wide, Action<Hand> press) { list.Add((text, new(next, 930, wide, 90), press)); next += wide + 30; }
    if (!helping && !armed && !meal.Active)
    {
        if (wider) Low("戻る", 110, _ => { drift = default; Fly(Around3()); });
        if (!scene.Spits.Any(s => s.Busy))
        {
            if (kettle && scene.Larder!.Water < MeatLarder.Full * .7f) Low("水を足す", 160, _ => scene.Larder.Refill());
            if ((plate || spot == Plate && roasting is null) && !scene.Dish!.Held && Served()) Low("皿の上を切る", 244, _ => { armed = true; taken = tick; OverRock(true); });
        }
        if (drawn is { } d && d.Of.Now == MeatSpit.Hold.Laid && tick - d.At < 300) Low("棒を抜く", 160, _ => { if (d.Of.Find is not null) FreeFish(d.Of, new(.02f, scene.BoardTop + .012f, .13f)); else d.Of.Off(); drawn = null; });
    }
    // The places on both sides: a press goes there.
    if (MeatKitchen.On && !helping && !armed && !meal.Active && scene.Distance is > .9f and < 1.5f) { int here = MeatKitchen.Here(scene.Target.X); void Go(int n, float x, string text) { if (n < 0 || n >= MeatKitchen.Places.Length) return; var to = MeatKitchen.Places[n]; list.Add((text, new(x, chosen.What == Got.Nothing ? 480 : 200 /* out of the way of what is carried there */, 176, 72), _ => { drift = default; Fly((to.Yaw, to.Pitch, to.Distance, to.Target)); })); } if (here > 0) Go(here - 1, 24, "‹ " + MeatKitchen.Places[here - 1].Name); if (here + 1 < MeatKitchen.Places.Length) Go(here + 1, 1720, MeatKitchen.Places[here + 1].Name + " ›"); }
    if (!helping) { list.Add(("？", new(1784, 44, 76, 84), _ => helping = true)); if (armed && chop is null) list.Add(("包丁を置く", new(60, 930, 188, 90), _ => LayKnife())); if (armed && chop is null && before is not null && elsewhere) list.Add((plating ? "岩の上を切る" : "皿の上を切る", new(280, 930, 244, 90), _ => OverRock(!plating))); return list; }
    if (MeatKitchen.On) list.Add(("もう一箱たのむ", new(180, 800, 244, 60), h => { h.Clear(); h.Spent = true; helping = false; bool venison = Raw7() < 80 && !AnyDish(); if (venison) NewMeat7(); NewBox(); if (venison) Say("", "木箱と、鹿肉が届いた。ふたを押すと開く"); if (scene.Distance > .9f) { var to = MeatKitchen.Places[1]; Fly((to.Yaw, to.Pitch, to.Distance, to.Target)); } }));
    else list.Add(("新しい肉を出す", new(450, 800, 244, 60), h => { h.Clear(); NewCamp(); h.Spent = true; })); if (book!.Pages.Count > 0) list.Add(("記録帳", new(1050, 800, 132, 60), _ => { reading = true; leaf = 0; })); list.Add(("ステージ選択", new(768, 800, 216, 60), h => { h.Clear(); helping = false; choosing = true; h.Spent = true; })); list.Add(("閉じる", new(1350, 800, 132, 60), _ => helping = false)); return list;
}
// What cooks, and how long it still needs.
bool Cooks(int piece, Vector3 middle) { var f = scene.Fire!; var l = scene.Larder!; return !(held is { } h && soft.PieceOf(h.Grain) == piece) && f.Strength > .1f && (l.Potted.Contains(piece) ? l.Hot : scene.Spits.Any(s => s.Carries(piece)) ? scene.Spits.Any(s => s.Carries(piece) && s.Roasting) : f.OnNet(middle) || f.OnSlab(middle) || f.Over(middle) && middle.Y < f.Top + .09f); }
string Span(float s) => s < 0 ? "" : s >= 60 ? $"約{(int)(s + 2.5f) / 60}分{(int)(s + 2.5f) % 60 / 5 * 5:00}秒" : s > 10 ? $"約{(int)(s / 5 + .5f) * 5}秒" : $"約{Math.Max(1, (int)MathF.Ceiling(s))}秒";
List<MeatWords.Card> Cards()
{
    var list = new List<MeatWords.Card>(); if (gauge is null || scene.Larder is not { } l) return list; bool close = Big() || MeatKitchen.Hunt; float strong = scene.Fire!.Strength; float[] steps = [.40f, .58f, .68f, .84f, 1]; if (roasting?.Grain == Plate) return list;
    var cards7 = pole7 is { Occupied: true } ? gauge.Lumps.Concat(pole7.Loads.Where(item => item.Ticks >= MeatPole.FixFrames).Select(item => item.Card)) : gauge.Lumps;
    foreach (var g in cards7)
    {
        if (l.Potted.Contains(g.Piece) || soft.PieceOf(g.Anchor) != g.Piece) continue; string state = g.Core < 45 ? "生" : g.Core < 54 ? "レア" : g.Core < 59 ? "食べごろ" : g.Core < 67 ? "よく焼けた" : "焼きすぎ"; int mood = g.Core < 54 ? 0 : g.Core < 67 ? 1 : 2;
        string time = Span(g.Left), line1 = mood == 2 ? "火から離そう" : time.Length == 0 ? g.Seconds > 6 && g.Rate < .04f ? "火が遠い" : "" : g.Core >= 54 ? (close ? "あと" : "") + time + (close ? "で食べごろ過ぎ" : "") : (close ? "食べごろまで" : "") + time; bool turn = g.Turn && pole7?.On(g.Piece) == null && mood < 2 && !scene.Spits.Any(s => s.Carries(g.Piece)); if (turn) line1 = close && time.Length > 0 && mood == 0 ? "裏返しどき　" + time : "裏返しどき";
        if (g.Black > .15f) (state, mood, line1) = ("焦げてきた", 2, pole7?.On(g.Piece) != null && g.Core < 54 ? line1 : "火から離そう"); /* outside before inside: the middle alone would still be called fine */
        var roast = pole7?.On(g.Piece);
        if (roast != null && roast.Card != g) continue;
        string name = roast?.Whole == true ? "鹿の丸焼き" : "鹿肉";
        string weight = g.Grams >= 1000 ? $"　{g.Grams / 1000:F1}kg" : $"{g.Grams:F0}g";
        list.Add(new(name + weight, state, mood, (g.Core - 25) / 50, steps, line1, turn, Screen(g.Top + new Vector3(0, .010f, 0)), close, roast != null));
    }
    // Alike things that are equally far share one card.
    foreach (var alike in l.Things.Where(t => (t.Heat > .20f || t.Spit is not null && t.Heat > .06f) && t.Eaten < 0 && !t.Held && !l.Inside(t)).GroupBy(t => (t.What, Stage: Stage(t), Of: t.What == MeatLarder.Kind.Yamame ? t.Id : t.Spit is null && scene.Fire!.OnSlab(t.At) ? -1 : 0)))
    {
        int stage = alike.Key.Stage; var t = alike.MaxBy(q => q.Cooked + q.Brown)!; float left = stage < 2 ? MeatLarder.ToReady(t, false) : stage == 2 ? (1.1f - (t.What == MeatLarder.Kind.Yamame ? (t.Spit is null ? !t.Over : t.Faces) ? t.Brown0 : t.Brown1 : t.Brown)) * (MeatLarder.Mushroom(t.What) ? 25 : t.What == MeatLarder.Kind.Yamame ? 40 : 16) / t.Heat / t.Rush : -1; bool turn = t.Turn && stage < 3; var mid = alike.Aggregate(Vector3.Zero, (s, q) => s + q.At) / alike.Count(); string time = Span(left);
        list.Add(new(MeatLarder.Name(t.What) + (alike.Count() > 1 ? $" {alike.Count()}個" : ""), stage switch { 0 => "生", 1 => "焼けてきた", 2 => "食べごろ", _ => "焦げる" }, stage < 2 ? 0 : stage - 1, .45f * t.Cooked + .55f * Math.Min(1, t.Brown / 1.8f), [.225f, .557f, .786f, 1], stage == 3 ? "火から離そう" : time.Length == 0 ? "" : stage == 2 ? (close ? "あと" : "") + time + (close ? "で焦げる" : "") : turn ? "裏返しどき" : (close ? t.What == MeatLarder.Kind.Yamame && t.Cooked < .55f ? "片面が焼けるまで" : "食べごろまで" : "") + time, turn, Screen(mid + new Vector3(0, t.High + .010f, 0)), close));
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
    // What is out of the picture waits at its edge, and says on which side it is.
    for (int n = 0; n < list.Count; n++) { var c = list[n]; if (c.Where.X is >= 0 and <= 1) continue; /* clear of what the guest wishes */ bool left = c.Where.X < 0; string what = c.Name.StartsWith("鹿肉") ? "鹿肉" : c.Name; list[n] = c with { State = (left ? "‹ " : "") + what + " " + c.State + (left || c.Line.Length > 0 ? "" : " ›"), Line = c.Line + (left || c.Line.Length == 0 ? "" : " ›"), Bar = false, Where = c.Where with { Y = Math.Max(c.Where.Y, .24f) } }; }
    return list;
    static int Stage(MeatLarder.Thing t) => t.Brown > 1.1f ? 3 : t.What == MeatLarder.Kind.Yamame ? t.Cooked >= .9f && t.Brown0 >= .30f && t.Brown1 >= .30f ? 2 : t.Cooked >= .5f ? 1 : 0 : t.Cooked >= .9f && t.Brown >= .35f ? 2 : t.Cooked >= .5f ? 1 : 0;
}
// ---- the ground is a map: drawn by the finger it sticks to it, two fingers or the wheel bring it nearer ------------------------
// Over the cutting and while something is read, the view stays where it is.
bool Mapped() => !MeatKitchen.Hunt && before is null && !armed && !choosing && !reading && !helping && served is null && landing is null && !Delivering() && tick - curtain >= 40;
Vector3 Inside(Vector3 to) => new(Math.Clamp(to.X, MeatKitchen.On ? -1.30f : -.24f, MeatKitchen.On ? 1.66f : .50f), to.Y, Math.Clamp(to.Z, -.12f, .44f));
// Beyond the edge the map follows less and less.
void Draw2(Vector3 by)
{
    var t = scene.Target; var over = t - Inside(t); float Less(float step, float past) => step * past > 0 ? step * Math.Max(0, 1 - MathF.Abs(past) / .08f) : step; scene.Target = t + new Vector3(Less(by.X, over.X), 0, Less(by.Z, over.Z));
}
// What lies under that place of the picture stays there.
void Nearer(float by, Vector2 at)
{
    glide = null; drift = default; float y = scene.Target.Y; var under = Level(at, y); scene.Distance = Math.Clamp(scene.Distance * by, .30f, 1.40f); var off = under - Level(at, y); off.Y = 0; scene.Target = Inside(scene.Target + off);
}
// ---- walking about freely in the stage of the deer: a finger beside everything walks round the deer or moves the view, two fingers or the wheel come nearer, a right drag turns ----
bool Roam6() => MeatKitchen.Hunt && Flow6() && pole7?.Busy != true && !soft.Dropping && ending < 0 && held is null && tug6 is null && trace6 is null && run6 is null && solving6 is null && rip6 is null && fold6 is null && chop is null && flay is null && boning is null && turning is null && rounding < 0 && playing is not { Peeling: true };
// Both halves of the deer can be cut. The one that was pressed, or else the one that looks at the eye, is the one that is worked on: its hide, its leg, its parts.
void Half6(Vector2? pressed = null)
{
    if (!MeatFlank.Both || seenAt != Deer5 || !InDeer()) return; if (pressed is null && (plan6 is not null || trace6 is not null || run6 is not null || solving6 is not null || tug6 is not null || rip6 is not null || fold6 is not null || held is not null || playing is { Peeling: true })) return;
    var deer = scene.Kitchen!.HuntAt; var out6 = new Vector3(scene.Eye.X - deer.X, 0, scene.Eye.Z - deer.Z); if (out6.Length() > .05f) face = Vector3.Normalize(out6);
    int to = MeatFlank.Near; float c = MathF.Cos(scene.Yaw); if (MathF.Abs(c) > .30f) to = c > 0 ? 1 : -1;
    if (pressed is { } at) { var set = scene.Kitchen!.LoinSet; var back = Quaternion.Conjugate(set.Turn); var (eye, way) = scene.Ray(at); Vector3 e = Vector3.Transform(eye - set.To, back) + set.From, w = Vector3.Transform(way, back); if (MeatFlank.Meets(e, w) is { } far) to = MeatFlank.SideOf(P3.From(e + w * far)); }
    else if (MathF.Abs(c) <= .30f && lesson6 is not null) return;
    To6(to);
}
void To6(int half) { if (MeatFlank.Near == half) return; MeatFlank.Near = half; handle6 = -1; edge6 = []; lesson6 = null; ring6 = default; stuckWas = scene.Skin!.Stuck(soft.PieceOf(loin)); if (HideStage6() && scene.Skin.Nearest(p => Vector3.Distance(p, scene.Eye), scene.Eye) is { } near) ShowLip6(near.At); }
int Of6(int grain) => MeatFlank.SideOf(P3.From(At6(grain)));
void Walk6(float round, float up)
{
    glide = null; scene.Yaw = MathF.IEEERemainder(scene.Yaw + round, MathF.Tau); scene.Pitch = Math.Clamp(scene.Pitch + up, -.20f, 1.35f); Stand6();
}
// What was under the finger stays under it: the view moves along the picture, or over the ground when one looks down on it.
void Shift6(Vector2 from, Vector2 to)
{
    glide = null; Vector3 by; if (scene.Pitch > .50f) { by = Level(from, scene.Target.Y) - Level(to, scene.Target.Y); by.Y = 0; } else by = Facing6(from) - Facing6(to);
    if (by.Length() > .30f) by *= .30f / by.Length(); scene.Target += by; Stand6();
}
Vector3 Facing6(Vector2 at) { var (eye, way) = scene.Ray(at); var ahead = Vector3.Normalize(scene.Target - eye); return eye + way * (scene.Distance / Math.Max(.2f, Vector3.Dot(way, ahead))); }
void Zoom6(float by, Vector2 at)
{
    glide = null; float next = Math.Clamp(scene.Distance * by, seenAt == Deer5 ? .42f : .30f, 2.9f); by = next / scene.Distance; var under = Facing6(at); scene.Distance = next; scene.Target += (under - scene.Target) * (1 - by); Stand6();
}
// The eye stays out of the rock, the deer and the ground, and one keeps to the clearing. Where one looks says what a press means there.
void Stand6()
{
    float ground = scene.Fire!.Ground; var deer = scene.Kitchen!.HuntAt; var t = scene.Target; scene.Target = new(Math.Clamp(t.X, -1.15f, pole7 == null ? 1.05f : 1.55f), Math.Clamp(t.Y, ground + .02f - (pole7 == null ? 0 : MeatPole.Lower(t.Z)), ground + 1.50f), Math.Clamp(t.Z, pole7 == null ? -1.15f : pole7.Centre.Z - .36f, .55f));
    if (seenAt == Deer5) { /* near the deer the deer stays in the picture */ var off = new Vector2(scene.Target.X - deer.X, scene.Target.Z - deer.Z); float most = .10f + .06f * scene.Distance; if (off.Length() > most) { off *= most / off.Length(); scene.Target = new(deer.X + off.X, scene.Target.Y, deer.Z + off.Y); } }
    ClearEye7();
    if (up5 || ready5 || armed) return; int now = Place6(); if (now == seenAt) { if (seenAt == Deer5) side6 = scene.Yaw; return; }
    if (seenAt == Deer5) { bow6 = sure6 = false; plan6 = null; Forget6(); } if (now == Deer5) { knew6 |= 16; side6 = scene.Yaw; } seenAt = now;
}
// Apply the same clearances in transit without reclassifying the destination.
void ClearEye7()
{
    float ground = scene.Fire!.Ground, rock = scene.BoardTop;
    var deer = scene.Kitchen!.HuntAt; var (stem, thick) = scene.Kitchen.Stem;
    for (int n = 0; n < 90; n++)
    {
        scene.Camera(); var e = scene.Eye; bool low = e.Y < ground + .09f - (pole7 == null ? 0 : MeatPole.Lower(e.Z)), stone = MathF.Abs(e.X) < .84f && MathF.Abs(e.Z) < .44f && e.Y < rock + .10f, body = InDeer() && Vector2.Distance(new(e.X, e.Z), new(deer.X, deer.Z)) < .30f && e.Y < deer.Y + 1.55f, wood = Vector2.Distance(new(e.X, e.Z), stem) < thick + .10f, fire = Vector2.Distance(new(e.X, e.Z), scene.Fire.Middle) < .24f && e.Y < scene.Fire.Top + .20f;
        if (low || stone) scene.Pitch = Math.Min(1.35f, scene.Pitch + .02f); else if (body || wood || fire) scene.Distance += .02f; else break;
    }
}
bool Headward6() => scene.Target.Y < scene.Kitchen!.LoinSet.To.Y - .20f; // the view is nearer to the head than to the rump
int Place6()
{
    var t = scene.Target; var deer = scene.Kitchen!.HuntAt; float d = scene.Distance, beside = Vector2.Distance(new(t.X, t.Z), new(deer.X, deer.Z)); bool high = t.Y > (MeatFlank.Head && seenAt == Deer5 ? scene.Fire!.Ground + .30f : scene.BoardTop + .12f);
    if (pole7 != null && t.Z < -1.12f) return Pole5;
    if (seenAt == Dish5 && scene.Dish is { LongPlate: true } serving && serving.Over(t, .018f)
        && d <= DishView7().Distance + .20f) return Dish5;
    if (InDeer() && high && beside < (seenAt == Deer5 ? .42f : .34f) && d < (seenAt == Deer5 ? 2.15f : 1.95f)) return Deer5; if (d > (seenAt == All5 ? 2.15f : 2.35f) || high) return All5;
    if (d > (seenAt is Rock5 or Fire5 or Dish5 ? 1.45f : 1.25f)) return Work5; var on = new Vector2(t.X, t.Z); if (scene.Dish!.Over(t, .018f)) return Dish5; if (Vector2.Distance(on, scene.Fire!.NetMiddle) < .22f) return Fire5; return MathF.Abs(t.X) < soft.BoardHalf.X && MathF.Abs(t.Z) < soft.BoardHalf.Y + .05f ? Rock5 : Work5;
}
// ==== the stage that is only about the deer ===========================================================================
// Three movements and no more: what is taken is carried or drawn, a press looks closer or turns meat over, and with the knife a line is drawn. The words on the picture are those of the people who watch.
void NewHunt()
{
    reviewAt7 = -1; platterShot7 = false; scene.Kitchen!.Portrait = null; scene.Smoke.ClearPlateSteam();
    pole7 = soft.Pole = Flow6() ? new MeatPole(scene) : null;
    twist7 = null; knot7 = taught7 = widePole7 = false; teach7 = fullPole7 = -999;
    var l = scene.Larder!; l.Things.Clear(); l.Pot = new(40, scene.Fire!.Ground, 40); int own = MeatFlank.On ? soft.PieceOf(Enumerable.Range(0, volume.Inside.Length).First(volume.IsBone)) : RackPiece(0); var away = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i]).Select(soft.PieceOf).Distinct().Where(p => p != own).ToArray(); for (int n = 0; n < away.Length; n++) soft.Put(away[n], Quaternion.Identity, new(-2.8f - .3f * n, 2.2f), scene.Fire.Ground + .002f);
    var set = scene.Kitchen!.LoinSet; loin = Enumerable.Range(0, volume.Inside.Length).First(i => volume.Inside[i] && soft.PieceOf(i) == own && (!MeatFlank.On || volume.IsBone(i))); soft.Nail(loin, set.Turn, set.From, set.To); soft.PrepareDrawing(); if (MeatFlank.On && MeatFlank.Hip) soft.Foot = scene.Foot(); if (MeatFlank.On) { blade6 = null; tug6 = null; fold6 = null; plan6 = null; run6 = null; trace6 = null; lesson6 = null; free6.Clear(); ready5 = false; sheet5 = null; shallow6 = false; limb6 = limbs6 = racks6 = false; over6 = over6To = default; foreach (var own6 in scene.Hides) { own6.Helped = false; own6.SkinFirst = Flow6(); } volume.DrawnHunt = Flow6(); MeatFlank.Near = 1; handle6 = -1; raised6.Clear(); sawing6 = null; Forget6(); } else scene.Skin!.Curl(); face = scene.Kitchen.LoinFace;
    crowd6 = -999; span6 = default; bow6 = sure6 = offerSaw6 = false; pullSaw6 = null; movingSaw6 = null; tipSaw6 = returned6 = -999;
    shin6 = null; shinHand6 = null; shinCut6 = null; scene.Kitchen!.DressLegs(); done7 = offer7 = false; plated7 = 0; rounding = ending = laidAt = -1; up5 = pick5 = false; low6 = false; side6 = .02f; freed = false; laying = null; seenAt = All5; spread = 0; browned = []; blackened = []; chat = new(whim); chat.Write(MeatChat.About.Begin, tick - 60 * 2); chat.Write(MeatChat.About.Begin, tick); stuckWas = scene.Skin!.Stuck(own); scene.Refresh(all: true); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = View5(All5);
}
(float Yaw, float Pitch, float Distance, Vector3 Target) DishView7()
{
    var d = scene.Dish!;
    Vector3 centre = new(d.Middle.X, scene.BoardTop + .02f, d.Middle.Y);
    var (lo, hi) = soft.DishBounds();
    if (hi.X - lo.X <= .245f && hi.Z - lo.Z <= .245f && hi.Y < scene.BoardTop + .071f)
        return (.03f, .72f, .40f, centre);
    return FitDish7(lo, hi, .03f, .72f, .78f, .82f);
}
(float Yaw, float Pitch, float Distance, Vector3 Target) FitDish7(Vector3 lo, Vector3 hi, float yaw, float pitch, float width, float height)
{
    var centre = (hi + lo) * .5f;
    var (s, c) = MathF.SinCos(pitch);
    var (sy, cy) = MathF.SinCos(yaw);
    var eye = new Vector3(sy * c, s, cy * c);
    var right = new Vector3(cy, 0, -sy);
    var up = Vector3.Cross(eye, right);
    float distance = .40f;
    // Fit all eight corners in perspective with room for the controls at the right.
    for (int i = 0; i < 8; i++)
    {
        var q = new Vector3((i & 1) == 0 ? lo.X : hi.X, (i & 2) == 0 ? lo.Y : hi.Y, (i & 4) == 0 ? lo.Z : hi.Z) - centre;
        float extent = Math.Max(Math.Abs(Vector3.Dot(q, right)) / width * 9 / 16, Math.Abs(Vector3.Dot(q, up)) / height);
        distance = Math.Max(distance, Vector3.Dot(q, eye) + extent / MathF.Tan(MeatScene.Fov * .5f));
    }
    return (yaw, pitch, distance, centre);
}
(float Yaw, float Pitch, float Distance, Vector3 Target) View5(int which)
{
    var k = scene.Kitchen!; var f = scene.Fire!; var at = k.LoinSet.To; return which switch
    {
        Dish5 when Flow6() => DishView7(),
        Pole5 => (0, .36f, 2.01f, pole7!.Centre - Vector3.UnitY * .103f),
        Deer5 when MeatFlank.On => (side6, .03f, MeatFlank.Hip ? 1.36f : .92f, at + new Vector3(.006f, low6 ? -.44f : 0, .02f)), Deer5 => (.02f, .06f, .52f, at + new Vector3(.006f, .0f, .02f)), Work5 => (.03f, .56f, 2.02f, new(.020f, scene.BoardTop - .01f, -.215f)), Rock5 => (.03f, .82f, .90f, new(-.105f, scene.BoardTop + .02f, -.005f)),
        Fire5 => (.03f, .62f, .50f, new(f.NetMiddle.X, f.Top - .01f, f.NetMiddle.Y + .02f)), Dish5 => (.03f, .72f, .40f, new(MeatKitchen.HuntDish.X, scene.BoardTop + .02f, MeatKitchen.HuntDish.Y)), _ => (.03f, .215f, 2.46f, k.HuntAt + new Vector3(.190f, .665f, 0)),
    };
}
void Go5(int which) { if (which == Deer5 && soft.ReleasedBody) which = Work5; up5 = sure6 = false; if (which != Deer5) { bow6 = false; tipSaw6 = returned6 = -999; } if (which == Deer5) knew6 |= 16; side6 = MathF.IEEERemainder(side6, MathF.Tau); if (which != Deer5) { plan6 = null; Forget6(); } if (ready5) { ready5 = false; line = null; sheet5 = null; } seenAt = which; Fly(View5(which)); }
bool InDeer() => soft.Nailed; bool Whole5() => InDeer() && !freed;
// Which lumps lie about to be worked on: on the rock, on the plate or on the grate.
bool Out5(int piece) { if (piece < 0 || pole7?.On(piece) != null || InDeer() && piece == (Flow6() ? soft.NailedPiece : soft.PieceOf(loin))) return false; var m = Mid5(piece); return m.X > -1; }
Vector3 Mid5(int piece)
{
    if (pole7?.On(piece) is { } load) return pole7.Middle(load);
    var sum = Vector3.Zero; int many = 0;
    foreach (int i in volume.Some(17)) if (volume.Inside[i] && soft.PieceOf(i) == piece) { sum += soft.At(i); many++; }
    // A thin slice can run between all the sampled rows.
    if (many == 0 && Flow6() && piece >= 0)
        foreach (var (id, grain) in soft.LiveCells())
            if (id == piece) { sum += soft.At(grain); many++; }
    return sum / Math.Max(1, many);
}
bool ByDish5(Vector2 at) { var d = scene.Dish!; var p = Level(at, d.Floor + .01f); return d.Over(p, finger ? .030f : .018f); }
bool ByRock5(Vector2 at) { var p = Level(at, scene.BoardTop); return MathF.Abs(p.X) < soft.BoardHalf.X + .03f && MathF.Abs(p.Z) < soft.BoardHalf.Y + .03f; }
bool ByDeer5(Vector2 at) { var foot = scene.Kitchen!.HuntAt; var wide = new Vector2(16f / 9, 1); Vector2 a = Screen(foot + new Vector3(.02f, .16f, 0)) * wide, b = Screen(foot + new Vector3(0, 1.25f, 0)) * wide, p = at * wide, d = b - a; float beside = Vector2.Distance(Screen(foot + new Vector3(.13f, .7f, 0)) * wide, Screen(foot + new Vector3(0, .7f, 0)) * wide); return Vector2.Distance(p, a + d * Math.Clamp(Vector2.Dot(p - a, d) / d.LengthSquared(), 0, 1)) < beside; }
// The line of the knife is its edge; seen flat beside the deer, the steel lies to one side of it.
bool NormalKnife6() => scene.Distance == 1.36f && !Headward6() && Math.Abs(scene.Yaw - .02f) < .001f &&
    Math.Abs(scene.Pitch - .03f) < .001f && Vector3.DistanceSquared(scene.Target, View5(Deer5).Target) < .000001f;
float ToolSize6() => Math.Min(1, scene.Distance * .5f);
Vector3 Flat5(Vector3 along) => MeatFlank.On && seenAt == Deer5 ? along * (-.018f * (Rack6() && !NormalKnife6() ? ToolSize6() : 1)) : default;
bool Rack6() => Flow6() && InDeer() && seenAt == Deer5 && ending < 0;
(Vector3 Point, Vector3 Right, Vector3 Up, float Scale) RackBasis6(float x, float y)
{
    var (eye, ray) = scene.Ray(new(x / 1920, y / 1080));
    var look = Vector3.Normalize(scene.Target - eye);
    var right = Vector3.Normalize(Vector3.Cross(look, Vector3.UnitY));
    float depth = 1.30f * ToolSize6();
    return (eye + ray * (depth / Vector3.Dot(ray, look)), right, Vector3.Cross(right, look), depth / 1.30f);
}
static Matrix4x4 BowPose6(Vector3 middle, Vector3 along, Vector3 outwards, float scale)
{
    var across = Vector3.Normalize(Vector3.Cross(along, outwards));
    var up = Vector3.Cross(across, along) * scale;
    along *= scale; across *= scale;
    return new(along.X, along.Y, along.Z, 0, up.X, up.Y, up.Z, 0, across.X, across.Y, across.Z, 0, middle.X, middle.Y, middle.Z, 1);
}
Matrix4x4 HangingSaw6()
{
    var (p, right, up, scale) = RackBasis6((bow6 ? 1450 : 1446) + RackShift6(), bow6 ? 519 : 534);
    var along = Vector3.Normalize(-up + right * (bow6 ? .095f : 0));
    return BowPose6(p, along, right, scale * (bow6 ? 1.04f : .94f));
}
void Switch6(bool saw)
{
    if (!Rack6() || run6 is not null || shinCut6 is not null) return;
    if (pullSaw6 is not null && tug6 is null) pullSaw6 = null;
    tipSaw6 = returned6 = -999;
    sound?.Button();
    shin6 = null; shinHand6 = null; if (bow6 == saw) { if (!saw && !raised6.Any(q => q.Tab is not null)) sure6 = !sure6; return; }
    bow6 = saw; sure6 = false;
    if (!saw) returned6 = tick;
    if (plan6 is not { } pending) return;
    var raw = !pending.Hide && drawn6.Any ? drawn6.Plan : pending;
    raw.Hide = HideStage6(); // the knife opens the hide first, the saw goes through all of it
    Forget6(); plan6 = raw; guess6 = null; if (raw.Hide) return;
    // The stored line belongs to the camera and side on which it was drawn.
    var view = (scene.Yaw, scene.Pitch, scene.Distance, scene.Target);
    (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = raw.View;
    scene.Camera();
    try { if (saw) SawPredict6(); else Guess6(); }
    finally { (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = view; scene.Camera(); }
}
bool AtKnife5(Vector2 at) { if (Rack6()) return MeatWords.Inside(KnifeBox6(), at); var k = Lying(); return ByEdge5(at, k) || Flat5(k.Along) is var aside && aside != default && ByEdge5(at, (k.A + aside, k.B + aside, k.Along)); }
bool ByEdge5(Vector2 at, (Vector3 A, Vector3 B, Vector3 Along) k) { var wide = new Vector2(16f / 9, 1); Vector2 a = Screen(k.A) * wide, b = Screen(k.B) * wide, p = at * wide, d = b - a; return Vector2.Distance(p, a + d * Math.Clamp(Vector2.Dot(p - a, d) / d.LengthSquared(), 0, 1)) < (finger ? .050f : .035f); }
// The free place nearest to the finger on a level part: middle and half size of that part, and its height.
Vector3 Rest5(int grain, Vector2 want, Vector2 middle, Vector2 size, float top, float lift, bool round = false, bool push = false)
{
    int piece = soft.PieceOf(grain);
    if (soft.Carrying && top == scene.BoardTop)
    {
        var free = Vector2.Max(default, size - lay6 - new Vector2(.005f));
        var target = Vector2.Clamp(want + layOff, middle - free, middle + free) - layOff;
        return new(target.X, top + lift, target.Y);
    }
    var box = new Dictionary<int, (Vector2 Low, Vector2 High)>(); foreach (int i in volume.Some(13)) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var q && soft.At(i) is var g && (q == piece || MathF.Abs(g.X - middle.X) < size.X + .02f && MathF.Abs(g.Z - middle.Y) < size.Y + .02f && g.Y > top - .02f && g.Y < top + .12f)) { var b = box.GetValueOrDefault(q, (new(9), new(-9))); var v = new Vector2(g.X, g.Z); box[q] = (Vector2.Min(b.Item1, v), Vector2.Max(b.Item2, v)); }
    var half = box.TryGetValue(piece, out var own) ? (own.High - own.Low) / 2 : new(.03f); /* the hand seldom holds the very middle */ var beside = half.X < 1 && soft.Holding ? (own.High + own.Low) / 2 - new Vector2(soft.Hand.X, soft.Hand.Z) : default; if (MeatFlank.On && top == scene.BoardTop) size -= new Vector2(.022f, .014f); /* what is cut freely may topple */ if (laying is not null || lying > 0) (half, beside) = (lay6, layOff); var room = Vector2.Max(size - half, Vector2.Zero); want = Vector2.Clamp(want + beside - middle, -room, room); var best = want; float least = float.MaxValue, step = MeatKitchen.Hunt && top == scene.BoardTop ? .034f : .013f; /* the big rock has room further off */
    if (!push) for (int x = -9; x <= 9; x++) for (int z = -5; z <= 5; z++) { var p = Vector2.Clamp(want + new Vector2(x, z * 1.4f) * step, -room, room); if (round && p.Length() > room.X + .001f) continue; float cost = (p - want).Length(); foreach (var (q, b) in box) if (q != piece) { var over = half + (b.High - b.Low) / 2 - Vector2.Abs(p + middle - (b.High + b.Low) / 2); if (over.X > 0 && over.Y > 0) cost += 5 * Math.Min(over.X, over.Y); } if (cost < least - 1e-5f) (best, least) = (p, cost); }
    return new(middle.X + best.X - beside.X, top + lift, middle.Y + best.Y - beside.Y);
}
// With meat in the hand the whole fire means the grate, and the rock close around the plate means the plate: both are small and far away.
bool ToFire7(Vector2 at) { if (ByGrate(at) || Fireside5(at)) return true; var wide = new Vector2(16f / 9, 1); var c = Corners(); var mid = (c[0] + c[1] + c[2] + c[3]) / 4; return !ByRock5(at) && Vector2.Distance(at * wide, mid * wide) < .24f; }
bool ToDish7(Vector2 at)
{
    var d = scene.Dish!;
    var p = Level(at, d.Floor + .01f);
    if (d.Over(p, .060f)) return true;
    // The same extra thumb width even when the far edge is foreshortened.
    var wide = new Vector2(16f / 9, 1);
    if (!d.LongPlate) return Enumerable.Range(0, 24).Any(n => Vector2.Distance(Screen(d.RimPoint(n / 24f) with { Y = d.Floor }) * wide, at * wide) < .060f);
    return ((Screen(d.NearestRim(p)) - at) * wide).LengthSquared() < .060f * .060f;
}
// Use the actual surface under the grip if a slice missed the grain samples.
float GripLow7(int piece, float low)
{
    if (low != float.MaxValue || !Flow6()) return low;
    var bounds = soft.BoundsOf(piece, Quaternion.Identity, soft.Hand);
    return soft.Hand.Y + (bounds.Low.Y <= bounds.High.Y ? bounds.Low.Y : 0);
}
float Reach7(int piece)
{
    if (soft.RoastFoot(piece))
    {
        var bounds = soft.BoundsOf(piece, Quaternion.Identity, soft.Hand);
        big6 = Math.Max(bounds.High.X - bounds.Low.X, bounds.High.Z - bounds.Low.Z) > MeatDish.Level * 2.1f;
        return -bounds.Low.Y;
    }
    float low = float.MaxValue; Vector2 lo = new(9), hi = new(-9);
    foreach (int i in volume.Some(3)) if (volume.Inside[i] && soft.PieceOf(i) == piece)
    {
        var q = soft.At(i); low = Math.Min(low, q.Y);
        lo = Vector2.Min(lo, new(q.X, q.Z)); hi = Vector2.Max(hi, new(q.X, q.Z));
    }
    big6 = Math.Max(hi.X - lo.X, hi.Y - lo.Y) > MeatDish.Level * 2.1f;
    return soft.Hand.Y - GripLow7(piece, low);
}
int Where7(int piece) { if (pole7?.On(piece) != null) return PoleSpot; if (soft.IsServed(piece)) return Plate; return scene.Fire!.OnNet(Mid5(piece), .05f) ? Grate : Rock; }
// What lies on the plate can be called done, or one goes on. It is asked each time something is laid there, and nothing ends by itself.
List<(string Text, UiBounds At, Action Do)> Done7()
{
    if (!Flow6() || !offer7 || plated7 == 0 || ending >= 0 || up5 || asked7 >= 0 || held is not null || turning is not null || chop is not null || tug6 is not null || rip6 is not null || seenAt is All5 or Deer5) return [];
    return [("これで完成", new(1500, 770, 330, 104), Finish7), ("まだ続ける", new(1500, 892, 330, 92), () => offer7 = false)];
}
void Finish7()
{
    offer7 = false; verdict7 = MeatVerdict.Of(volume, soft, scene.Heat);
    End5(); done7 = true; reviewAt7 = -1; chat.Tell(MeatChat.About.Dished, tick);
    platterShot7 = scene.Dish!.LongPlate;
    if (!platterShot7) return;
    scene.Smoke.PlateSteam(soft, verdict7.Core);
    // Cut to the shoulder, then ease out along the same side of the platter.
    var (lo, hi) = soft.DishBounds();
    // Look just over the roast. The small grate drops behind it and the long fire fills the gap.
    var wide = FitDish7(lo, hi, -.115f, .365f, .895f, .55f);
    scene.Kitchen!.Portrait = wide.Target;
    wide.Target += Vector3.UnitY * (.024f * wide.Distance);
    scene.Target = wide.Target + new Vector3(-.117f * (hi.X - lo.X), .08f * (hi.Y - lo.Y), 0);
    scene.Yaw = -.23f; scene.Pitch = .30f; scene.Distance = Math.Max(.46f, wide.Distance * .46f);
    scene.Camera();
    Fly(wide); flightLength7 = PullFrames7;
}
void Plated7()
{
    if (!Flow6() || ending >= 0 || held is not null || turning is not null) return;
    int now = soft.ServedCount;
    if (now > plated7) offer7 = true; if (now == 0) offer7 = false; plated7 = now;
}
bool TooWide6(int place, Vector2 size)
{
    if (place == Grate) return size.X > 2 * MeatFire.NetHalf.X || size.Y > 2 * MeatFire.NetHalf.Y;
    return !Flow6() && place == Plate && size.LengthSquared() > 4 * MeatDish.Edge * MeatDish.Edge;
}
Vector2 Size6(int piece, Quaternion turn)
{
    // A roasted shank can still have a flexible cut end and a long hoof.
    if (piece < 0) return default;
    var pose = soft.TravelPose(piece);
    if (!pose.Rigid && !soft.RoastFoot(piece)) return default;
    var (low, high) = soft.BoundsOf(piece, turn * pose.Turn, soft.Hand);
    return new(high.X - low.X, high.Z - low.Z);
}
void Serve7(int grain)
{
    if (!Flow6() || soft.PieceOf(grain) is not (>= 0 and var piece) || !Out5(piece)) return;
    var (turn, target) = soft.Serve(grain);
    spot = Plate; asked7 = -1; knot7 = fresh7 = false; crowd6 = -999;
    laying = (0, turn); lying = 0; dropped = target;
    held = (grain, soft.Hand, default, 0, soft.Hand, 1);
    lying6 = null; timers7 = null; offer7 = true;
    Go5(Dish5); sound?.PickMeat();
}
// A lump that was pressed can be sent to its place with a button, without being carried there.
void Send7(int grain, int to)
{
    asked7 = -1; knew6 |= 32;
    int piece = soft.PieceOf(grain);
    if (held is not null || turning is not null || soft.Holding || piece < 0) return;
    if (to == Plate) { Serve7(grain); return; }
    if (to == Grate && TooWide6(Grate, Size6(piece, Quaternion.Identity))) { widePole7 = true; crowd6 = tick; sound?.Cannot(); return; }
    if (!soft.GrabMiddle(grain, transport: true)) return;
    var f = scene.Fire!;
    laying = null; lying = 0; fresh7 = false;
    float lift = Reach7(piece) + .003f;
    if (soft.Carrying)
    {
        var (lo, hi) = soft.BoundsOf(piece, Quaternion.Identity, soft.Hand);
        lift = -lo.Y + .003f;
        layOff = new((lo.X + hi.X) * .5f, (lo.Z + hi.Z) * .5f);
        lay6 = new((hi.X - lo.X) * .5f, (hi.Z - lo.Z) * .5f);
    }
    dropped = to == Grate ? Rest5(grain, f.NetMiddle, f.NetMiddle, MeatFire.NetHalf, f.Top, lift) :
        Rest5(grain, new(-.10f, .05f), MeatKitchen.HuntLay.Middle, MeatKitchen.HuntLay.Half, scene.BoardTop, lift);
    if (to == Rock) dropped = soft.AimForRock(piece, dropped);
    lying6 = null;
    held = (grain, soft.Hand, default, lift, soft.Hand, 1); spot = to; if (seenAt != Work5) Go5(Work5); sound?.PickMeat();
}
bool Mount7(int grain, bool tie, bool tree = false, float want = 0)
{
    asked7 = -1; knot7 = false;
    if (pole7 == null || pole7.Busy) return false;
    if (!pole7.Mount(grain, tie, tree, want)) { fullPole7 = tick; sound?.Cannot(); return false; }
    gauge?.Forget([soft.PieceOf(grain)]);
    if (tree)
    {
        raised6.Clear(); pullSaw6 = null; tug6 = null; stuckWas = 0;
        shin6 = null; handle6 = -1; edge6 = []; free6.Clear(); lesson6 = null; hint6 = default;
        limbs6 = racks6 = false; movingSaw6 = null; scene.Mark(raised6, null);
        freed = true;
    }
    chat.Tell(tree || pole7.Fitting!.Body ? MeatChat.About.Whole : MeatChat.About.Fire, tick);
    fullPole7 = crowd6 = -999; held = null; laying = null; lying = 0; lying6 = null;
    spot = 0; offer7 = false; armed = false; timers7 = null;
    sound?.PickMeat(); Go5(Pole5);
    return true;
}
void DownPole7(MeatPole.Load load, bool plate)
{
    asked7 = -1; knot7 = false;
    if (pole7 == null || pole7.Busy) return;
    pole7.Remove(load, plate);
    lying6 = null; timers7 = null; offer7 = plate;
    if (plate) { Serve7(load.Grain); return; }
    sound?.Rock(); Go5(Work5);
}
bool WantsPole7(Vector2 at)
{
    if (pole7 == null || seenAt != Work5) return false;
    if (fresh7 ? ByDish5(at) : ToDish7(at)) return false;
    if (ByGrate(at)) return TooWide6(Grate, span6);
    if (!fresh7 && ToFire7(at))
    {
        if (TooWide6(Grate, span6)) return true;
        // The outer edge of the grate's drop zone can reach the shaft.
        // Keep the full thumb allowance around the grate itself.
        var bars = Corners();
        var mid = (bars[0] + bars[1] + bars[2] + bars[3]) * .25f;
        if (((at - mid) * new Vector2(16f / 9, 1)).Length() < .16f || Fireside5(at)) return false;
    }
    return !ByRock5(at) && pole7.Near(at, Screen, finger, out _, out _, carrying: true);
}
void PoleTick7(bool show)
{
    if (pole7 == null) return;
    if (pole7.Step() && !taught7) { taught7 = true; teach7 = tick; }
    foreach (var load in pole7.Loads)
    {
        if (!load.Prepared) continue;
        load.Heat.Step(speed, pole7.Angle);
        load.Heat.Drip(scene, pole7.Angle, show);
    }
    if (!show) scene.Juice.SkipPole();
    else soft.SupportFeet();
}
List<(string Text, UiBounds At, Action Do)> Asked7()
{
    var list = new List<(string, UiBounds, Action)>(); if (soft.Placing || asked7 < 0 || !Flow6() || ending >= 0 || held is not null || turning is not null || soft.PieceOf(asked7) is var piece && !soft.IsServed(piece) && !Out5(piece) && pole7?.On(piece) == null) return list; int here = Where7(piece), grain = asked7; var does = new List<(string, Action)>();
    if (pole7?.On(piece) is { } roast)
    {
        does.Add(("岩にのせる", () => DownPole7(roast, false)));
        does.Add(("皿にのせる", () => DownPole7(roast, true)));
    }
    else if (knot7)
    {
        does.Add(("棒に刺す", () => Mount7(grain, false)));
        does.Add(("ロープでくくる", () => Mount7(grain, true)));
    }
    else
    {
        if (here != Grate) does.Add(("網で焼く", () => Send7(grain, Grate))); if (here != Plate) does.Add(("皿にのせる", () => Send7(grain, Plate))); if (here != Rock) does.Add(("岩にのせる", () => Send7(grain, Rock))); if (here == Plate) does.Add(("これで完成", () => { asked7 = -1; Finish7(); })); if (scene.Hidden7(piece)) does.Add(("皮をはぐ", () => { asked7 = -1; if (scene.Bare7(soft.PieceOf(grain), tick)) { sound?.Peel(1); Feel(.6f); } })); if (here != Grate && !up5) does.Add(("切り分ける", () => { asked7 = -1; Take5(here == Plate); })); does.Insert(here == Grate ? 0 : does.Count, ("裏返す", () => { asked7 = -1; if (!soft.FlipJoinedPlate(piece)) StartTurning(hand7!, grain); chat.Tell(MeatChat.About.Turned, tick); }));
        if (pole7 != null) does.Add(("竿で焼く", () =>
        {
            if (pole7.CanPierce(grain)) knot7 = true;
            else Mount7(grain, true);
        }));
    }
    bool arranging = !knot7 && here == Plate && seenAt == Dish5 && !up5;
    var at = Screen(arranging ? soft.PlateCentre(piece) : Mid5(piece));
    float wide = knot7 ? 332 : 250;
    const float tall = 92, apart = 18; float whole = does.Count * tall + (does.Count - 1) * apart, x = at.X * 1920 + 170, y = Math.Clamp(at.Y * 1080 - whole / 2, 170, 940 - whole); if (x + wide > 1880) x = at.X * 1920 - 170 - wide; x = Math.Clamp(x, 40, 1880 - wide);
    if (arranging) { x = 1880 - wide; y = Math.Clamp(540 - whole / 2, 170, 940 - whole); } // beside the plate: what is being arranged stays in sight
    foreach (var (text, act) in does) { list.Add((text, new(x, y, wide, tall), act)); y += tall + apart; }
    if (arranging) soft.PlateButtons(piece, x, list);
    return list;
}
// A flexible joint needs the original gradual turn in the hand. Automatic
// transport and placement can finish quickly without twisting the ribs.
int LayFrames7() => Flow6() && soft.Carrying ? 18 : 48;
bool LaidFlat7() => laying is not { } rotation || rotation.Tick > LayFrames7();
// Where the lump in the hand goes: over the grate, the plate or the rock; else it hangs in the air before the deer.
Vector3 Goal5(int grain, Vector2 at, Vector2 grip, float lift, bool release)
{
    var f = scene.Fire!; var d = scene.Dish!; bool wide7 = Flow6() && !fresh7; float over = Flow6() ? .012f : .030f; /* low over the rock: what is in the way is pushed aside */ float high = lift + (release ? .003f : over); if (lying > 0 && (laying is null || soft.Carrying)) high = lying + (release ? .003f : over); spot = 0;
    Vector3 On(Vector2 middle, Vector2 size, float top, bool round = false) { var p = Level(at + grip, top + (release ? 0 : .02f)); return Rest5(grain, new(p.X, p.Z), middle, size, top, high, round, Flow6() && !round && top == scene.BoardTop && LaidFlat7() /* on the rock nothing makes way by itself: it is pushed */); }
    bool plate6 = wide7 ? ToDish7(at) : ByDish5(at);
    bool grate6 = !plate6 && (wide7 ? ToFire7(at) : ByGrate(at));
    if (!release && WantsPole7(at))
    {
        spot = PoleSpot;
        return Plane5(at, soft.Hand);
    }
    widePole7 = grate6 && TooWide6(Grate, span6);
    if (widePole7 || !Flow6() && plate6 && TooWide6(Plate, span6))
    {
        crowd6 = tick; spot = Rock;
        return On(MeatKitchen.HuntLay.Middle, MeatKitchen.HuntLay.Half, scene.BoardTop);
    }
    if (plate6 && Flow6())
    {
        // Preview only. Fit the complete shape once, when the finger lifts.
        spot = Plate;
        return new(d.Middle.X, d.Base + d.Lip + high, d.Middle.Y);
    }
    if (plate6) { spot = Plate; return On(d.Middle, new(.088f), big6 ? d.Base + MeatDish.Rim + .001f : d.Floor, true); /* what is wider than the hollow lies on the rim */ } if (grate6) { spot = Grate; return On(f.NetMiddle, MeatFire.NetHalf, f.Top); }
    var (eye, way) = scene.Ray(at + grip); const float front = -.03f; float far = (front - eye.Z) / Math.Min(-.05f, way.Z); var air = eye + way * far; if (!release && air.Y > scene.BoardTop + high + .02f) { air.X = Math.Clamp(air.X, -.90f, .80f); air.Y = Math.Min(air.Y, scene.BoardTop + 1.0f); return air; }
    spot = Rock; return On(MeatKitchen.HuntLay.Middle, MeatKitchen.HuntLay.Half, scene.BoardTop);
}
// The hide that a press means, and where it is taken: at its loose edge, however far from the finger that is.
(int Sheet, Vector3 At)? Hide5(Vector2 at)
{
    if (scene.Skin is not { } hide || stow is not null) return null; var (eye, way) = scene.Ray(at); float meat = scene.Pick(at) is { } m ? Vector3.Distance(eye, m.Point) : float.MaxValue;
    if (Whole5() && !(MeatFlank.On && seenAt != Deer5 /* away from the deer the hide on the rock is meant */) && hide.Stuck(soft.PieceOf(loin)) > 0)
    {
        // In the deer all of it is offered, and a finger's breadth around it.
        Vector3 near = default; int sheet = -1; float best = 9; var o = scene.Kitchen!.LoinSet.To; float s = Vector3.Dot(o - eye, face) / Math.Min(-.01f, Vector3.Dot(way, face)); var on = eye + way * s; if (hide.Under(eye, way) is { } under && under.Far < meat + .02f) on = eye + way * under.Far; else if (Vector3.Distance(on, o) > .125f) return null;
        foreach (var (sheet2, p) in hide.Loose5(soft.PieceOf(loin))) if (Vector3.Distance(p, on) is var d && d < best) (best, near, sheet) = (d, p, sheet2); return sheet < 0 ? null : (sheet, near);
    }
    return hide.Flap(eye, way, finger ? .028f : .020f) is { } rag && rag.Far < meat + .012f && hide.On(rag.Sheet) >= 0 ? (rag.Sheet, rag.At) : null;
}
// ---- the side of the deer that is cut wherever one likes: a stroke opens the hide, a second one in the opening goes down to the bone; hide and meat come away in the hand ----
// With the knife in hand a stroke may begin in the air just beside the body, as one cuts across a leg.
bool Beside6(Vector2 at) => MeatFlank.Hip && new[] { -.050f, -.025f, .025f, .050f }.Any(x => OnSide6(at + new Vector2(x, 0)));
bool OnSide6(Vector2 at) => Skin6(at) is not null || scene.Pick(at) is { } m && soft.PieceOf(m.Grain) == soft.PieceOf(loin);
// The hide of either side, whichever a line of sight meets first.
(float Far, bool Stuck)? Hide6(Vector3 eye, Vector3 way) { (float Far, bool Stuck)? first = null; foreach (var own in scene.Hides) if (own.Under(eye, way) is { } u && (first is null || u.Far < first.Value.Far)) first = (u.Far, u.Stuck); return first; }
(Vector3 At, bool Hide)? Skin6(Vector2 at) { var (eye, way) = scene.Ray(at); float meat = scene.Pick(at) is { } m && soft.PieceOf(m.Grain) == soft.PieceOf(loin) ? Vector3.Distance(eye, m.Point) : float.MaxValue; if (Hide6(eye, way) is { } u && u.Far < meat + .012f) return (eye + way * u.Far, u.Stuck); return meat < 9 ? (eye + way * meat, false) : null; }
// The blade follows the body and not every gap it passes: how deep below the old skin it is led changes only slowly, or it would jump to and fro in its own cut and mince the meat.
(Vector3 At, bool Hide)? Aim6(Vector2 at, float gone)
{
    var set = scene.Kitchen!.LoinSet; var (eye, way) = scene.Ray(at); var back = Quaternion.Conjugate(set.Turn); if (MeatFlank.Meets(Vector3.Transform(eye - set.To, back) + set.From, Vector3.Transform(way, back)) is not { } skin) return null;
    float? Deep(Vector2 p, out bool hide) { hide = false; if (Skin6(p) is not { } s) return null; hide = s.Hide; return Vector3.Distance(eye, s.At) - skin; }
    float now = Deep(at, out bool covered) ?? sink6; if (gone < 0) { foreach (var d in new Vector2[] { new(.010f, 0), new(-.010f, 0), new(0, .018f), new(0, -.018f) }) if (Deep(at + d, out _) is { } beside) now = Math.Min(now, beside); sink6 = Math.Clamp(now, 0, .05f); } else sink6 = Math.Clamp(Math.Clamp(now, sink6 - gone * .4f, sink6 + gone * .25f), 0, .05f);
    return (eye + way * (skin + sink6), covered);
}
// Past the edge of the body the knife goes on through the air at the depth it had, straight ahead: so it cuts what curves away behind the edge.
Vector3? Air6(Vector2 at)
{
    if (!MeatFlank.Hip) return null; var set = scene.Kitchen!.LoinSet; var back = Quaternion.Conjugate(set.Turn); var (eye, way) = scene.Ray(at);
    foreach (float x in new[] { .006f, -.006f, .012f, -.012f, .025f, -.025f, .040f, -.040f, .055f, -.055f }) { var (e, w) = scene.Ray(at + new Vector2(x, 0)); if (MeatFlank.Meets(Vector3.Transform(e - set.To, back) + set.From, Vector3.Transform(w, back)) is { } far) return eye + way * (far + sink6); } return null;
}
void Carve6(Vector2 at)
{
    // The way since the last picture is gone over in short steps, or a quick stroke would cut corners.
    var from = blade6?.Seen ?? (run6 is not null ? from6 : playing!.Began); float far = Vector2.Distance(from * new Vector2(16f / 9, 1), at * new Vector2(16f / 9, 1)); int steps = Math.Clamp((int)(far / .012f), 1, 12); bool any = false;
    for (int k = blade6 is null ? 0 : 1; k <= steps; k++)
    {
        var p = Vector2.Lerp(from, at, k / (float)steps); bool air = false; var aimed = Aim6(p, k == 0 ? -1 : far * .75f / steps); if (aimed is null && Air6(p) is { } beyond) { air = true; aimed = (beyond, true); } if (aimed is not { } on) { if (blade6 is not null) { soft.LiftBlade(); foreach (var own in scene.Hides) own.LiftBlade(); } blade6 = null; continue; }
        var way = air ? scene.Ray(p).Direction : Into6(on.At, scene.Ray(p).Direction); bool deep = !HideStage6() && !shallow6 && (sunk6 || !air && !on.Hide && scene.Skin!.Clear(on.At)); /* begun in an opening, the whole stroke goes into the meat; begun on whole hide, it opens the hide and does not fall into its own cut */ Vector3 a = on.At - way * .030f, b = on.At + way * (deep ? air ? .12f : .085f : .0045f);
        if (deep && !sunk6 && args.Contains("--say")) Console.WriteLine($"deep at {p}, {on}"); if (blade6 is { } was && Vector3.Distance(was.On, on.At) < .06f) { long lag6 = Lag.Now; int hide = Flow6() && deep || sunk6 && scene.Skin!.Open(on.At, .011f) && scene.Skin.Open(was.On, .011f) ? 0 /* the lip beside it is not cut into strips */ : scene.Hides.Sum(own => own.Cut(was.On - was.Eye * .030f, was.On + was.Eye * .010f, a, on.At + way * (air ? .09f : .010f))); Lag.Lap("cut: hide", ref lag6); int flesh = 0; if (deep) { if (!was.Deep) { soft.LiftBlade(); soft.Slice(was.On - was.Eye * .030f, was.On + was.Eye * .085f); } flesh = soft.Slice(a, b); } else if (was.Deep) soft.LiftBlade(); cut6 = (cut6.Hide + hide, cut6.Flesh + flesh); any |= hide + flesh > 0; } else { soft.LiftBlade(); if (deep) soft.Slice(a, b); }
        var stand = Vector3.Normalize(-way + new Vector3(.45f, -.35f, 0)); var tip = on.At + way * (deep ? .012f : .001f); blade6 = (tip + stand * .19f, tip, Vector3.Normalize(blade6 is { } last && Vector3.Distance(last.On, on.At) > .0005f ? on.At - last.On : -Vector3.UnitY), p, on.At, way, deep);
    }
    if (any) { if (tick % 6 == 0) { sound?.Slice(); Feel(.3f); } scene.Refresh(); }
}
void Lift6()
{
    if (cut6.Hide + cut6.Flesh > 0) { learnt = true; if (cut6.Flesh > 0) chat.Tell(MeatChat.About.Slice, tick); } soft.LiftBlade(); foreach (var own in scene.Hides) { own.LiftBlade(); if (cut6.Hide > 0) own.Gape(); } blade6 = null; flat = null; if (sawing6 is not { Bow: true }) soft.Loosened(350); soft.PrepareDrawing(); if (sawing6 is not { Last: true }) scene.Refresh();
}
// Without the knife: meat that a cut goes round is drawn off the bone, with its hide if it still has it; else the lip of the hide is taken.
bool Begin6(Hand hand, Vector2 at)
{
    if (sure6 && Flow6() && seenAt == Deer5 && InDeer()) { if (!OnSide6(at)) return false; Trace6(hand, at, null); return true; } // with the knife in the hand nothing is pulled
    if (seenAt != Deer5 || !InDeer()) return false; int body = soft.PieceOf(loin); var met = scene.Pick(at); var (eye, way) = scene.Ray(at); float meat = met is { } m1 ? Vector3.Distance(eye, m1.Point) : float.MaxValue; var under = scene.Skin!.Under(eye, way); bool loose = under is { Stuck: false } u && u.Far < meat + .012f;
    if (HideStage6())
    {
        if (Edge6(at, under is not { Stuck: true }) is { } open)
        {
            fromBare6 = under is not { Stuck: true };
            // Over whole hide the way of the hand tells: away from the cut it is drawn off, along the cut a new line is meant.
            Trace6(hand, at, open); grab6 = fromBare6 || Wide6(at, Screen(open.At)) < (finger ? .022f : .015f) || open.Point == handle6; return true;
        }
        var hit = under is { } u3 && u3.Far < meat + .018f ? eye + way * u3.Far : met?.Point;
        if (hit is null) return false;
        var edge = scene.Skin.Lips(hit.Value);
        // A stroke on intact hide beside a window must not take the old flap. Begun on the bare flesh there is nothing to cut, so whichever way it goes the edge is meant.
        fromBare6 = under is not { Stuck: true };
        float reach = under is { Stuck: true } ? finger ? .016f : .010f : finger ? .028f : .021f;
        Trace6(hand, at, edge is { } e && e.Far < reach ? (e.At, e.Sheet, e.Point) : null);
        return true;
    }
    if (Flow6())
    {
        if ((Grabbable6(at, met?.Grain ?? -1) ?? AtRing6(at) ?? Gap6(at)) is { } part)
        {
            pullSaw6 = part.Tab is null ? null : part;
            To6(Of6(part.Grain)); limb6 = part.Leg; rack6 = part.Ribs > 0;
            tug6 = (part.Grain, part.Own, part.Leg ? MeatFlank.JointAt.ToVector3() : At6(part.Grain), 0, met?.Point ?? default);
            flick6 = false; hand.Grain = -1; return true;
        }
        if (soft.UsedSaw && raised6.Any(q => q.Tab is not null) && OnSide6(at))
        { hand.Spent = true; return true; }
        if (bow6 && !OnSide6(at) && !Beside6(at) && OnShin6(at, .015f) is not null)
        { tipSaw6 = tick; hand.Spent = true; return true; }
        if (met is not { } hit) return false;
        if (Out5(soft.PieceOf(hit.Grain))) { hand.Grain = hit.Grain; return true; }
        Trace6(hand, at, null); return true;
    }
    if (!loose && met is { } m0 && Out5(soft.PieceOf(m0.Grain))) { hand.Grain = m0.Grain; return true; }
    if (!loose && met is { } m && !Bare6(m.Grain) && Timed("take: bounded", () => soft.Bounded(m.Grain)) is { Count: > 60 } own) { limb6 = false; rack6 = soft.RibsIn(own) > 0; tug6 = (m.Grain, own.ToHashSet(), At6(m.Grain), 0, m.Point); hand.Grain = -1; return true; }
    if (MeatFlank.Hip && !loose && !soft.LegOff && (AtShank6(at) || met is { } m2 && !volume.IsBone(m2.Grain)) && Timed("take: limb", () => soft.Limb()) is { Count: > 0 } leg6 && leg6.ToHashSet() is var legs6 && (AtShank6(at) || legs6.Contains(met!.Value.Grain))) { limb6 = true; rack6 = false; tug6 = (soft.Thigh, legs6, MeatFlank.JointAt.ToVector3(), 0, met?.Point ?? default); hand.Grain = -1; return true; }
    Vector3 on = under is { } u2 && u2.Far < meat + .012f ? eye + way * u2.Far : met?.Point ?? default; if (on == default) return false;
    if (Drawn6())
    {
        // Hide that hangs loose is taken however one draws; beside a lip the way of the finger tells; everywhere else a line begins.
        var near = scene.Skin.Lips(on); if (args.Contains("--say")) Console.WriteLine($"pressed the hide at {on}: loose {loose}, lip {near}"); if (loose && near is { } rag6 && rag6.Far < .045f && scene.Skin.Take(rag6.At, rag6.Sheet, rag6.Point) is { } got) { Peel6(hand, got, rag6.Sheet, at); return true; }
        Trace6(hand, at, near is { } n6 && n6.Far < (finger ? .024f : .018f) ? (n6.At, n6.Sheet, n6.Point) : null); return true;
    }
    if (scene.Skin.Lips(on) is { } lip && lip.Far < (finger ? .034f : .026f) && scene.Skin.Take(lip.At, lip.Sheet, lip.Point) is { } from) { if (args.Contains("--say")) Console.WriteLine($"pressed {on}, lip {lip}, taken {from}"); folding = null; peel6 = scene.Skin.On(lip.Sheet); hand.Peeling = true; hand.From = hideAt = from; hand.Grip = Screen(from) - at; bared = scene.Skin.Free; scene.Skin.Helped = true; return true; }
    sound?.Cannot(); hand.Spent = true; return true;
}
// ---- a cut is drawn first and made afterwards: the finger leaves a line, the line stays to be looked at, and a button sends the knife along it ----
bool Drawn6() => MeatFlank.On && !knifed6;
bool Flow6() => Drawn6() && MeatFlank.Hip && MeatKitchen.Hunt;
// The body is round: what is drawn across it goes over it and not through it.
Vector3 Outside6(Vector3 at, float clear)
{
    var set = scene.Kitchen!.LoinSet; var face = Vector3.Normalize(scene.Eye - at);
    for (int n = 0; n < 6; n++)
    {
        var q = Vector3.Transform(at - set.To, Quaternion.Conjugate(set.Turn)) + set.From;
        if (MeatFlank.Within(q.X) < -.05) break;
        float short6 = clear + MeatFlank.Depth(new(q.X, q.Y, q.Z)); if (short6 < .001f) break; at += face * Math.Min(short6, .05f);
    }
    return at;
}
bool Right6() => scene.Skin!.Opened is var o && Math.Max(o.Belly, o.Ring) > .6f;
// The saw goes through hide, meat and bone alike; only the knife takes the hide first.
bool HideStage6() => Flow6() && InDeer() && seenAt == Deer5 && !bow6 && !scene.Skin!.Stripped && !(soft.UsedSaw && raised6.Any(q => q.Tab is not null));
bool AtFoot6(int leg, Vector2 at)
{
    var transform = scene.FootPose(leg);
    var (eye, ray) = scene.Ray(at);
    float extra = (finger ? .018f : .010f) * Math.Min(scene.Distance, 1.4f);
    for (int i = 0; i <= 24; i++)
    {
        var (centre, radius) = scene.Kitchen!.LegAt(leg, i / 24f);
        var d = Vector3.Transform(centre, transform) - eye;
        float along = Vector3.Dot(d, ray);
        if (along > 0 && (d - along * ray).LengthSquared() < (radius + extra) * (radius + extra)) return true;
    }
    return false;
}
MeatSoft.Portion? Grabbable6(Vector2 at, int grain)
{
    foreach (var part in raised6)
        if ((part.Own.Contains(grain) || part.Leg && AtShank6(at, Of6(part.Grain)) || part.Foot >= 0 && AtFoot6(part.Foot, at)) && soft.PieceOf(part.Grain) >= 0) return part;
    return null;
}
// The gap beside a piece that hangs loose: whoever presses there means the piece.
MeatSoft.Portion? Gap6(Vector2 at)
{
    if (raised6.Count == 0) return null; float r = finger ? .016f : .009f;
    for (int n = 0; n < 8; n++) { var (s, c) = MathF.SinCos(n * MathF.Tau / 8); var q = at + new Vector2(c * 9f / 16, s) * r; if (scene.Pick(q) is { } hit && Grabbable6(q, hit.Grain) is { Leg: false } part) return part; }
    return null;
}
// The ring that shows the pull is itself a place to pull at.
MeatSoft.Portion? AtRing6(Vector2 at)
{
    if (hideRing6 || lesson6 is not { Hide: false } cue || Ring6(cue.From) is not { } ring || Wide6(at, ring + Drift6()) > (finger ? .045f : .028f) && Wide6(at, ring) > (finger ? .030f : .018f)) return null;
    return Grabbable6(ring, scene.Pick(ring)?.Grain ?? -1);
}
Vector2 Drift6() => new Vector2(.040f, .006f) * Smooth((tick / 60f % 1.8f - .3f) / 1.0f);
// Use the same press as Begin6. The hanging side stays still between cuts.
Vector2? Ring6(Vector3 from)
{
    var view = scene.Camera().ViewProjection;
    if (ring6.View == view && ring6.From == from && ring6.Version == soft.Version && (ring6.At is not null || ring6.Tick == tick)) return ring6.At; // not found is looked for again: the drawn meat may be a step behind
    Vector2? Find()
    {
        for (int n = raised6.Count - 1; n >= 0; n--)
        {
            var part = raised6[n];
            if (soft.PieceOf(part.Grain) < 0) continue;
            var p = soft.At(part.Grain) + (part.Tab is not null ? part.Shift : MeatScene.Lift(part.Leg));
            for (int k = 0; k < 5; k++)
            {
                Vector3 offset = k switch { 1 => .009f * Vector3.UnitY, 2 => -.009f * Vector3.UnitY,
                    3 => .008f * Vector3.UnitX, 4 => -.008f * Vector3.UnitX, _ => default };
                var at = Screen(p + offset);
                if (at.X is < .01f or > .99f || at.Y is < .02f or > .98f) continue;
                if (scene.Pick(at) is { } hit && Grabbable6(at, hit.Grain) == part && part.Own.Contains(hit.Grain)) return at;
            }
            if (part.Foot >= 0)
            {
                var end = scene.Kitchen!.LegAt(part.Foot, .15f).At;
                var at = Screen(Vector3.Transform(end, scene.FootPose(part.Foot)));
                if (at.X is > .01f and < .99f && at.Y is > .02f and < .98f && Grabbable6(at, -1) == part) return at;
            }
            if (part.Leg)
            {
                var shank = scene.Kitchen!.ShankOf(Of6(part.Grain));
                var at = Screen(Vector3.Lerp(shank.A, shank.B, .2f));
                if (at.X is > .01f and < .99f && at.Y is > .02f and < .98f && Grabbable6(at, -1) == part) return at;
            }
        }
        return null;
    }
    ring6 = (view, from, soft.Version, Find(), tick); return ring6.At;
}
(Vector3 At, int Sheet, int Point)? Edge6(Vector2 at, bool bare)
{
    // On bare flesh there is nothing but the edge to mean. Over hide a line may be meant, and in the air a walk round the deer.
    float zone = !bare ? finger ? .066f : .052f : OnSide6(at) ? .140f : finger ? .060f : .045f;
    if (handle6 >= 0 && lesson6 is { Hide: true } cue && Wide6(at, Screen(cue.From)) < (finger ? .060f : .045f))
        return (cue.From, scene.Skin!.SheetAt(handle6), handle6);
    if (scene.Skin!.Nearest(p => Wide6(at, Screen(p)), scene.Eye) is not { } near || near.Far > zone) return null;
    // Right at the end of a slit one goes on cutting.
    if (!bare && near.Far < .020f && scene.Skin.Over(near.Point).Length() < .0045f) return null;
    return (near.At, near.Sheet, near.Point);
}
void ShowLip6(Vector3 near, bool fresh = false)
{
    lesson6 = null; handle6 = -1; edge6 = []; lit6 = -1;
    if (!HideStage6() || scene.Skin!.Handle(scene.Eye, near, fresh) is not { } edge) return;
    handle6 = edge.Point;
    var view = Vector3.Normalize(scene.Eye - edge.At);
    var way = edge.Over - view * Vector3.Dot(edge.Over, view);
    if (way.LengthSquared() < 1e-6f) way = Vector3.UnitX;
    way = Vector3.Normalize(way);
    // Leave room for a full drag even at the top and bottom of the picture.
    float y = Screen(edge.At + way * .18f).Y;
    if (y is < .06f or > .94f) way = Vector3.Normalize(way + (way.X >= 0 ? 1 : -1) * Vector3.UnitX);
    var top = scene.Skin.Raise(edge.Point); edge6 = scene.Skin.Along(edge.Point, .110f);
    lesson6 = (top, top + way * .080f, true);
}
Vector2[] PullLine6()
{
    if (lesson6 is not { Hide: true } cue) return [];
    var a = Screen(cue.From); var d = Screen(cue.To) - a;
    if (d.LengthSquared() < 1e-8f) return [];
    return [a, Vector2.Clamp(a + Vector2.Normalize(d) * .32f, new(.015f), new(.985f))];
}
static float Wide6(Vector2 a, Vector2 b) => Vector2.Distance(a * new Vector2(16f / 9, 1), b * new Vector2(16f / 9, 1));
static List<Vector2> Even6(IReadOnlyList<Vector2> way, float step)
{
    var all = new List<Vector2> { way[0] }; float left = step; for (int n = 1; n < way.Count; n++) { Vector2 a = way[n - 1], b = way[n]; float far = Wide6(a, b), at = 0; while (far - at > left) { at += left; all.Add(Vector2.Lerp(a, b, at / far)); left = step; } left -= far - at; } if (Wide6(all[^1], way[^1]) > step * .2f) all.Add(way[^1]); return all;
}
void Trace6(Hand hand, Vector2 at, (Vector3 At, int Sheet, int Point)? lip)
{
    plan6 = null; glide = null; lip6 = lip; trace6 = [at]; beside6 = 0; far6 = false; on6 = []; hided6 = false; traced6 = -1; grab6 = false; hand.Lining = true; Under6(at);
}
// One place in every picture is looked up on the body, so that the line stays there when one walks round it.
void Under6(Vector2 at) { if (traced6 == tick) return; traced6 = tick; if (Skin6(at) is { } s) { on6.Add(s.At); hided6 |= s.Hide; } }
// Whether a stroke that has just set out in the air leads onto the deer, within three tenths of the height of the picture. From farther off one walks round, either way.
bool Aims6(Vector2 from, Vector2 at)
{
    var wide = new Vector2(16f / 9, 1); var go = Vector2.Normalize((at - from) * wide);
    for (int n = 1; n <= 30; n++) if (from + go * (.010f * n) / wide is var p && p.X is > 0 and < 1 && p.Y is > 0 and < 1 && OnSide6(p)) return true;
    return false;
}
// Of the way through the air only the last finger's breadth is part of the cut.
void Trim6(Hand hand, List<Vector2> way)
{
    int on = way.FindIndex(OnSide6); if (on < 1) return;
    Vector2 a = way[on - 1], b = way[on]; for (int n = 0; n < 6; n++) { var m = (a + b) / 2; if (OnSide6(m)) b = m; else a = m; }
    way.RemoveRange(0, on); way.Insert(0, b); if (on > 0 && Wide6(hand.Began, b) is > .001f and var far) way.Insert(0, Vector2.Lerp(b, hand.Began, Math.Min(1, .040f / far)));
    hand.Began = way[0];
}
void Tracing6(Hand hand, Vector2 at, bool done, bool lifted, bool tap)
{
    var way = trace6!; if (Wide6(way[^1], at) > .004f) way.Add(at); Under6(at);
    if (lip6 is { } lip && Wide6(hand.Began, at) > (grab6 ? .008f : .016f))
    {
        // Close beside a lip: drawn away from it, over the hide, the hide is meant; along it or across it, a new line is.
        lip6 = null; var wide = new Vector2(16f / 9, 1); Vector2 go = Vector2.Normalize((at - hand.Began) * wide), off = (Screen(lip.At + scene.Skin!.Over(lip.Point)) - Screen(lip.At)) * wide;
        bool over = off.Length() < .001f || Vector2.Dot(go, Vector2.Normalize(off)) > (Flow6() ? .5f : .7f); /* anything but a stroke along the cut, within 30 degrees of it, draws the hide off */ if (!over && Skin6(hand.Began) is { } s0 && Skin6(at) is { } s1 && Vector3.Distance(s0.At, s1.At) > .004f && scene.Skin!.Over(lip.Point) is var in6 && in6.Length() > .001f) over = Vector3.Dot(Vector3.Normalize(s1.At - s0.At), Vector3.Normalize(in6)) > (Flow6() ? .5f : .66f); /* at the side of the body the picture is squeezed; there the way over the skin tells */
        if (HideStage6() && lip.Point == handle6 && lesson6 is { } cue)
        {
            var along = (Screen(cue.To) - Screen(cue.From)) * wide;
            over |= Vector2.Dot(go, along) > .35f * along.Length();
        }
        if (HideStage6() && fromBare6) over = true;
        // At the very end of a slit the hide lies all round: no way leads away from the cut there, so a line is meant.
        if (over && HideStage6() && lip.Point != handle6 && scene.Skin!.Over(lip.Point).Length() < .0045f) over = false;
        if (grab6) over = true;
        if (args.Contains("--say")) Console.WriteLine($"beside the cut: over {over}, go {go}, off {off}, over the skin {scene.Skin!.Over(lip.Point).Length() * 1000:F1} mm, from the lip {Wide6(hand.Began, Screen(lip.At)):F3}, mark {lip.Point == handle6}");
        if (over && scene.Skin!.Take(lip.At, lip.Sheet, lip.Point) is { } from) { trace6 = null; hand.Lining = false; if (args.Contains("--say")) Console.WriteLine($"the hide and not a line: {off} from the lip, drawn {go}"); Peel6(hand, from, lip.Sheet, hand.Began); return; }
    }
    if (beside6 != 0 && Wide6(hand.Began, at) > .020f)
    {
        // Begun in the air beside the body: towards it the finger draws, any other way it walks round.
        var go = (at - hand.Began) * new Vector2(16f / 9, 1); bool to = OnSide6(at) || go.X * beside6 > .5f * go.Length() || Flow6() && Aims6(hand.Began, at); beside6 = 0; if (!to) { trace6 = null; hand.Lining = false; if (!done) hand.Looking = true; return; }
    }
    if (!done) return;
    // A flick can pass over the body between two pictures: what lies under the way itself is looked up then.
    if (lifted && !tap && on6.Count == 0 && way.Count > 1) foreach (var p in Even6(way, .03f)) if (Skin6(p) is { } s) { on6.Add(s.At); hided6 |= s.Hide; }
    if (far6 && lifted) Trim6(hand, Even6(way, .012f) is var close && way.All(p => !OnSide6(p)) ? way = trace6 = close : way); trace6 = null; hand.Lining = false; if (!lifted) return; float all = 0; for (int n = 1; n < way.Count; n++) all += Wide6(way[n - 1], way[n]); float broad = way.Max(q => Wide6(q, way[0]));
    if (bow6 && on6.Count == 0 && !tap) { tipSaw6 = tick; return; }
    if (Flow6() && (tap || all < .035f || broad < .020f) && keep6 is { } kept6 && OnSide6(at)) { plan6 = kept6.Plan; if (!HideStage6()) { if (bow6) SawPredict6(); else if (kept6.AsDrawn) { drawn6 = (kept6.Plan, true); Drawn6b(); } else Guess6(); } keep6 = null; return; } // a mere touch does not take the line away
    if (tap || all < .035f || Flow6() && broad < .020f || on6.Count == 0) { if (tap && !OnSide6(at)) { if (plan6 is not null) { plan6 = null; Forget6(); } else if (new[] { -.033f, -.022f, -.011f, .011f, .022f, .033f }.Any(x => OnSide6(at + new Vector2(x, 0)))) told6 = tick; /* missed by a finger's breadth: one does not step back for that */ else if (!cleared6 && !closed7) Closer5(at); } else told6 = tick; return; }
    if (HideStage6() && !hided6) { bare6 = tick; return; } // no hide under any of it: there is nothing to press for
    float gap = Wide6(way[0], way[^1]); bool closed = all > .16f && gap < Math.Clamp(all * .25f, .045f, .16f);
    if (HideStage6()) closed = all > .12f && gap < Math.Clamp(all * .17f, .025f, .080f);
    if (Flow6() && !HideStage6())
    {
        // Close a small missed corner, never an arbitrary long straight stroke.
        closed = all > .08f && gap <= Math.Clamp(all * .30f, .025f, .125f) && gap < all * .36f
            // One that clearly bends round something and stops on the meat is meant to go round it.
            || all > .16f && gap < all * .60f && OnSide6(way[0]) && OnSide6(way[^1]);
    }
    Forget6(); plan6 = ([.. Even6(way, .008f)], [.. on6], closed, Flow6() ? HideStage6() : hided6, (scene.Yaw, scene.Pitch, scene.Distance, scene.Target)); knew6 |= 1; sound?.Button();
    halfSaw6 = MeatFlank.Near;
    if (Flow6() && !HideStage6())
    {
        tipSaw6 = -999;
        if (bow6) SawPredict6(); else Guess6();
    }
}
Vector3 World6(double x, double t) { var set = scene.Kitchen!.LoinSet; return set.To + Vector3.Transform(MeatFlank.Place(x, t) - set.From, set.Turn); }
// A grain of the meat that is still on the deer, just below the outside at a place.
int Flesh6(double x, double t)
{
    foreach (double deep in new[] { .004, .007, .010 })
    {
        var p = MeatFlank.Place(x, t, deep); var o = volume.Position(0, 0, 0).ToVector3(); int a = (int)MathF.Round((p.X - o.X) / (float)volume.H), b = (int)MathF.Round((p.Y - o.Y) / (float)volume.H), c = (int)MathF.Round((p.Z - o.Z) / (float)volume.H);
        if (a < 1 || b < 1 || c < 1 || a >= volume.Nx - 1 || b >= volume.Ny - 1 || c >= volume.Nz - 1) continue; int i = volume.Index(a, b, c); if (volume.Inside[i] && soft.PieceOf(i) == soft.NailedPiece && !Bare6(i)) return i;
    }
    return -1;
}
// The rough line is taken for the part of the deer it is most like, and that part is shown with its own border.
void Guess6(bool any = false)
{
    settled6 = any; var p = plan6!.Value; drawn6 = (p, true); var set = scene.Kitchen!.LoinSet; var back = Quaternion.Conjugate(set.Turn);
    var line = p.On.Select(w => { var q = Vector3.Transform(w - set.To, back) + set.From; return ((double)q.X, (double)MeatFlank.Around(q)); }).ToArray();
    guess6 = MeatGuess.Of(line, p.Closed, !soft.LegOff, g => { int on = 0, all = 0; foreach (var (x, t) in g.Spread(7)) { all++; if (Flesh6(x, t) >= 0) on++; } if (args.Contains("--say")) Console.WriteLine($"{g.Name}: {on} of {all} places still have meat"); return on / (double)all; }, any);
    if (guess6 is { } g6)
    {
        Vector3[] on;
        if (g6.Leg)
        {
            // Straight across the picture at the root, from one side to the other.
            var round = Enumerable.Range(0, 64).Select(k => World6(MeatGuess.Root, k * Math.Tau / 64)).ToArray(); var seen = round.Select(Screen).ToArray(); var a = seen.MinBy(q => q.X); var b = seen.MaxBy(q => q.X); var d = (b - a) * .02f;
            Vector2[] way = [.. Even6([a - d, b + d], .008f)]; plan6 = p with { Way = way, On = [.. way.Select(q => Skin6(q)?.At ?? round.MinBy(w => Vector2.Distance(Screen(w), q)))], Closed = false };
        }
        else { on = [.. g6.Outline().Select(q => World6(q.X, q.T))]; plan6 = p with { Way = [.. on.Select(Screen)], On = on, Closed = true }; }
        if (args.Contains("--say")) Console.WriteLine($"the line is taken for {g6.Name}: x {g6.X0 * 1000:F0} to {g6.X1 * 1000:F0}, turn {g6.T0:F2} to {g6.T1:F2}");
    }
    Predict6();
}
// The line as it was drawn after all.
void Drawn6b() { if (!drawn6.Any || plan6 is null) return; Forget6(); guess6 = null; settled6 = true; var was = drawn6.Plan; plan6 = (was.Way!, was.On!, was.Closed, was.Hide, was.View); Predict6(); }
void Peeled6(Vector3 from) { rip6 = null; scene.Skin!.FinishPull(tick); ShowLip6(from); hint6 = (tick, Hint6()); sound?.Peel(.8f); Feel(.6f); }
void Peel6(Hand hand, Vector3 from, int sheet, Vector2 at) { folding = null; peel6 = scene.Skin!.On(sheet); hand.Peeling = true; hand.From = hideAt = from; hand.Grip = Screen(from) - at; bared = scene.Skin.Free; scene.Skin.Helped = true; if (lesson6 is { Hide: true }) lesson6 = null; knew6 |= 4; }
// The line as one sees it now.
Vector2[] Line6b() { var p = plan6!.Value; return p.View == (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) ? p.Way : [.. p.On.Select(Screen)]; }
// What can be done with the line, beside its right end or, where no room is, beside its left one.
List<(string Text, UiBounds At, Action Do)> Choices6()
{
    var list = new List<(string, UiBounds, Action)>(); if (shin6 is { } sp && plan6 is null && ending < 0 && seenAt == Deer5) { var q0 = Screen(scene.Kitchen!.LegAt(sp.Leg, sp.S).At); float x0 = q0.X * 1920 + 90; if (x0 + 230 > 1540) x0 = q0.X * 1920 - 320; if (Rack6() && RackShift6() == 0 && x0 + 230 > 1272) x0 = q0.X * 1920 - 320; list.Add(("皮を切る", new(Math.Clamp(x0, 360, 1310), Math.Clamp(q0.Y * 1080 - 46, 170, 850), 230, 92), CutShin6)); return list; } if (run6 is not null || ending >= 0 || solving6 is not null || plan6 is null && !ready5) return list; Vector2 low = new(9), high = new(-9); void Round(IEnumerable<Vector2> way) { foreach (var q in way) { low = Vector2.Min(low, q); high = Vector2.Max(high, q); } }
    if (plan6 is { Hide: false } && soft.UsedSaw && raised6.Any(q => q.Tab is not null)) return list;
    var does = new List<(string, Action)>(); if (plan6 is { } p) { Round(Line6b()); if ((!Flow6() || !p.Hide) && forecast6 is not { Unsafe: true } && (!bow6 || forecast6 is { Parts.Count: > 0 })) does.Add(("切る", () => Go6(true))); if (Flow6() && p.Hide) does.Add(("皮を切る", () => Go6(false))); else if (p.Hide) does.Add(("皮だけ", () => Go6(false))); if (Flow6() && !p.Hide && guess6 is not null) does.Add(("線のとおり", Drawn6b)); if (offerSaw6 && !bow6 && !p.Hide) does.Insert(forecast6 is { Parts.Count: 0 } ? 0 : does.Count, ("のこぎりで切る", () => Switch6(true))); }
    else if (ready5 && line is { } l) { Round([Seen(l.At(0)), Seen(l.At(l.Length))]); does.Add(("切る", () => Part6(false))); if (!Flow6() && Skins(l)) does.Add(("皮をはぐ", () => Part6(true))); }
    if (does.Count == 0) return list; const float tall = 92, apart = 18; float wide = offerSaw6 ? 306 : 230; float whole = does.Count * tall + (does.Count - 1) * apart, x = high.X * 1920 + 44, y = Math.Clamp((low.Y + high.Y) / 2 * 1080 - whole / 2, 170, 1030 - whole); if (x + wide > 1880) x = low.X * 1920 - 44 - wide; if (x < 40) x = 1880 - wide;
    // Keep the meat button at the same height as the original top choice.
    if (Flow6() && plan6 is { Hide: false } && does.Count == 1) y = Math.Clamp(y - (tall + apart) * .5f, 170, 1030 - whole);
    if (up5 && x + wide > 1600) y = Math.Min(y, 760); // beside the button that lays the knife down
    if (Flow6() && x < 1300 && x + wide > 620) y = Math.Min(y, 946 - whole); // the line of help stands below it
    if (Rack6())
    {
        float shift = RackShift6();
        if (x < 1560 + shift && x + wide > 1272 + shift && y < 770 && y + whole > 200)
            x = shift == 0 ? low.X * 1920 - 44 - wide is >= 40 and var left ? left : 1872 - wide /* the near side of the line that the tools leave free */ : shift > 0 ? 1260 + shift - wide : 1572 + shift;
        if (sure6 && x + wide > 1620) y = Math.Min(y, 860 - whole);
    }
    foreach (var (text, act) in does) { list.Add((text, new(x, y, wide, tall), act)); y += tall + apart; } return list;
}
void Board6(MeatLine drawn)
{
    // On the rock nothing is guessed: the line goes where it was drawn, through flesh and bone alike, and parts what it crosses from edge to edge.
    drawn5 = sheet5 ?? scene.Target.Y;
    float? stop = null; var at = line = drawn;
    // What it only touches with an end is left alone, as long as it goes through something else.
    if (at.Parts.Any(p => Over6(at, p) >= .45f)) at.Parts.RemoveAll(p => Over6(at, p) < .45f);
    if (at.Parts.Count > 1) ClearRibGrazes7(at);
    var own = at.Parts.Where(p => p.Of.Grain >= 0).Select(p => soft.PieceOf(p.Of.Grain)).ToHashSet();
    own.Remove(soft.NailedPiece);
    var chosen = new bool[volume.Inside.Length];
    onBoard6 = (chosen, stop);
    boneTop = stop;
    var (a, b) = Edge(at, 1);
    var plan = forecast6 = new(chosen.Length);
    solving6 = soft.BoardPlan(plan, a, b, chosen, own, stop).GetEnumerator();
    Solve6();
}
static float Over6(MeatLine l, MeatLine.Part p) => (Math.Min(p.To, l.Length) - Math.Max(p.From, 0)) / Math.Max(p.To - p.From, 1e-4f);
// A rib's axis continues past an earlier crosscut. Following it can just
// graze a separate corner beyond the gap. Resolve this before extending
// the blade to the edges, so the preview and the actual cut agree.
void ClearRibGrazes7(MeatLine stroke)
{
    static bool Grazed(MeatLine.Part p) => Math.Min(p.Left, p.Right) < .1f * (p.Left + p.Right);
    var through = stroke.Parts.MaxBy(p => Math.Min(p.Left, p.Right));
    if (through.Of.Grain < 0 || Grazed(through)) return;
    foreach (var rib in soft.RibsOf(soft.PieceOf(through.Of.Grain)))
    {
        var axis = new Vector2(rib.B.X - rib.A.X, rib.B.Z - rib.A.Z);
        if (axis.LengthSquared() < .0009f || Math.Abs(Vector2.Dot(Vector2.Normalize(axis), stroke.Way)) < .985f) continue;
        var mid = (rib.A + rib.B) * .5f;
        if (Math.Abs(Vector2.Dot(new Vector2(mid.X, mid.Z) - stroke.Start, stroke.Side)) > .012f) continue;
        stroke.Parts.RemoveAll(p => (p.To < through.From || p.From > through.To) && Grazed(p));
        break;
    }
}
void Part6(bool hide)
{
    if (Flow6())
    {
        if (HideStage6() || solving6 is not null || forecast6 is null || onBoard6 is not { } board) return;
        boneTop = board.Stop; sawing6 = forecast6; forecast6 = null; onBoard6 = null; scene.Mark(raised6, null);
        foreach (var part in line!.Parts) soft.UnjoinPlate(soft.PieceOf(part.Of.Grain));
        chop = (0, line!, board.Chosen, []); line = null; glide = null; learnt = true; ready5 = false; sheet5 = null;
        chat.Tell(boneTop is not null ? MeatChat.About.Bone : MeatChat.About.Slice, tick);
        return;
    }
    var l = line!; line = null; ready5 = false; drawn5 = sheet5 ?? scene.Target.Y; sheet5 = null; knew6 |= 8; if (hide) { flay = (0, l); sound?.Slice(); return; } Chop(l); chat.Tell(boneTop is not null ? MeatChat.About.Bone : MeatChat.About.Slice, tick);
}
(Vector2[] Way, bool Through) Route6()
{
    var p = plan6!.Value; var way = new List<Vector2>(p.Way); bool through = false;
    if (p.Closed) { float more = 0; way.Add(way[0]); for (int n = 1; n < p.Way.Length && more < .05f; n++) { more += Wide6(p.Way[n - 1], p.Way[n]); way.Add(p.Way[n]); } }
    else
    {
        // A line that ends at the edge of the body goes on a little beyond it, or a thread would hold there.
        Vector2? Beyond(Vector2 end, Vector2 before, params ReadOnlySpan<float> reach) { var d = (end - before) * new Vector2(16f / 9, 1); if (d.Length() < 1e-4f) return null; foreach (float far in reach) { var q = end + Vector2.Normalize(d) * far * new Vector2(9f / 16, 1); if (!OnSide6(q)) return q; } return null; }
        int k = Math.Min(4, way.Count - 1); var first = Beyond(way[0], way[k], .035f, .055f, .075f); var last = Beyond(way[^1], way[^(k + 1)], .035f, .055f, .075f); if (first is null || last is null) (first, last) = (Beyond(way[0], way[k], .035f), Beyond(way[^1], way[^(k + 1)], .035f)); /* near the edge at both ends, it is meant to go all the way across */ if (first is { } a) way.Insert(0, a); if (last is { } b) way.Add(b); through = first is not null && last is not null;
    }
    return ([.. Even6(way, .012f)], through);
}
void Go6(bool deep)
{
    if (bow6 && (HideStage6() || forecast6 is not { Bow: true, Parts.Count: > 0 })) return;
    if (deep && (forecast6 is { Unsafe: true } || soft.UsedSaw && raised6.Any(q => q.Tab is not null))) return;
    if (Flow6() && (deep == HideStage6() || deep && (forecast6 is null || solving6 is not null))) return; sure6 = false; // what follows a cut is a pull
    var p = plan6!.Value;
    var (route, through) = Flow6() && deep ? route6 : Route6();
    if (Flow6() && deep) { sawing6 = forecast6; forecast6 = null; scene.Mark(raised6, null); }
    plan6 = null; var even = route; if (p.View != (scene.Yaw, scene.Pitch, scene.Distance, scene.Target)) Fly(p.View); run6 = (even, 0, 1, deep, p.Closed, through, p.On, Math.Max(1, (even.Length + 70) / 80));
    if (bow6) strokeSaw6 = 0; else sound?.Slice();
}
void Forget6()
{
    offerSaw6 = false; solving6?.Dispose(); solving6 = null;
    if (onBoard6 is not null) { onBoard6 = null; boneTop = null; drawn5 = null; }
    if (forecast6 is not null) { forecast6 = null; scene.Mark(raised6, null); }
    if (sawing6 is null) { path6 = []; route6 = default; }
    if (plan6 is null) guess6 = null;
}
// Check the drawn path itself, even if the knife proposes a joint.
bool CrossBone6(Vector2[] way, Vector3[] on)
{
    if (on.Length == 0 || Math.Abs(way[^1].X - way[0].X) < .025f) return false;
    var set = scene.Kitchen!.LoinSet;
    var back = Quaternion.Conjugate(set.Turn);
    float level = Vector3.Transform(on[on.Length / 2] - set.To, back).X + set.From.X;
    if (level is < -.415f or > -.25f and < .097f) return false;
    int hit = 0;
    for (int k = 0; k < way.Length; k++)
    {
        var (eye, ray) = scene.Ray(way[k]);
        var from = Vector3.Transform(eye - set.To, back) + set.From;
        var dir = Vector3.Transform(ray, back);
        float middle = Vector3.Dot(on[on.Length / 2] - eye, ray);
        for (float d = middle - .16f; d < middle + .19f; d += .002f)
        {
            var p = from + dir * d;
            var g = (p - volume.Origin.ToVector3()) / (float)volume.H;
            int x = (int)MathF.Round(g.X), y = (int)MathF.Round(g.Y), z = (int)MathF.Round(g.Z);
            if ((uint)x >= volume.Nx || (uint)y >= volume.Ny || (uint)z >= volume.Nz) continue;
            int i = volume.Index(x, y, z);
            if (!volume.Inside[i] || !volume.IsBone(i) || soft.PieceOf(i) != soft.NailedPiece || Of6(i) != halfSaw6) continue;
            if (level > 0 ? !MeatFlank.LegBone(P3.From(p)) : MeatFlank.ToShoulder(P3.From(p)) > 0) continue;
            if (++hit >= 2) return true;
            break;
        }
    }
    return false;
}
void SawPredict6()
{
    var p = plan6!.Value;
    drawn6 = (p, true); guess6 = null; settled6 = true; offerSaw6 = false;
    var result = forecast6 = new(volume.Inside.Length) { Bow = true };
    var set = scene.Kitchen!.LoinSet;
    var back = Quaternion.Conjugate(set.Turn);
    var clip = Matrix4x4.CreateTranslation(-set.From) * Matrix4x4.CreateFromQuaternion(set.Turn)
        * Matrix4x4.CreateTranslation(set.To) * scene.Camera().ViewProjection;
    var centre = MeatAim.Interior(p.Way);
    int seed = scene.Pick(centre)?.Grain ?? -1;
    float level = Vector3.Transform(p.On[p.On.Length / 2] - set.To, back).X + set.From.X;
    int side = halfSaw6;
    var route = p.Closed ? [.. p.Way, p.Way[0]] : p.Way;
    route6 = (route, !p.Closed);
    var steps = path6 = new (Vector3 On, Vector3 Way, bool Air)[route.Length];
    var rays = new (Vector3 Eye, Vector3 Way)[route.Length];
    for (int i = 0; i < route.Length; i++) rays[i] = scene.Ray(route[i]);
    IEnumerable<int> RecordSaw()
    {
        float last = Vector3.Distance(rays[0].Eye, p.On[0]);
        for (int k = 0; k < rays.Length; k++)
        {
            var (eye, ray) = rays[k];
            var depth = MeatFlank.Meets(Vector3.Transform(eye - set.To, back) + set.From, Vector3.Transform(ray, back));
            if (depth is { } t) last = t;
            steps[k] = (eye + ray * last, ray, depth is null);
            yield return k;
        }
        bool spans = steps[0].Air && steps[^1].Air && !OnSide6(p.Way[0]) && !OnSide6(p.Way[^1]);
        foreach (int n in soft.SawPlan(result, p.Way, p.Closed, side, clip, centre, level, seed, spans)) yield return n;
    }
    solving6 = RecordSaw().GetEnumerator(); Solve6();
}
void Predict6()
{
    var p = plan6!.Value;
    var part = guess6; var border = part is { Leg: false } ? p.On : null; route6 = border is null ? Route6() : (p.Way, false);
    var set = scene.Kitchen!.LoinSet;
    var back = Quaternion.Conjugate(set.Turn);
    var centre = MeatAim.Interior(p.Way);
    var seed = scene.Pick(centre); int within = seed?.Grain ?? -1; if (border is not null) { var (sx, st) = part!.Spread(9).OrderBy(q => Math.Abs(q.X - (part.X0 + part.X1) / 2) + .1 * Math.Abs(q.T - (part.T0 + part.T1) / 2)).FirstOrDefault(q => Flesh6(q.X, q.T) >= 0); within = Flesh6(sx, st); }
    soft.Skinned = scene.Hides.Length < 2 ? 3 : (scene.Hides[0].Stripped ? 1 : 0) | (scene.Hides[1].Stripped ? 2 : 0);
    var result = forecast6 = new(volume.Inside.Length);
    result.Joined = p.On[^1];
    if (p.Closed) result.Reason = "まだつながっている　もう少し大きく囲む";
    var route = route6.Way;
    var rays = new (Vector3 Eye, Vector3 Way)[route.Length];
    for (int k = 0; k < route.Length; k++) rays[k] = scene.Ray(route[k]);
    var steps = path6 = new (Vector3 On, Vector3 Way, bool Air)[route.Length];
    bool across = route6.Through;
    // Before the ribs the bones of the foreleg lie in the middle of the meat: there the blade goes on round behind them, or the part would hang on there. The bone itself stays whole.
    bool front = p.Closed && p.On.Average(w => Vector3.Transform(w - set.To, back).X + set.From.X) < MeatGuess.Fore;
    IEnumerable<int> Record()
    {
        // Check the actual stroke even if a joint was proposed. The camera is still the original one.
        if (drawn6.Any && drawn6.Plan is { Closed: false, Way: { } line, On: { } points } && CrossBone6(line, points))
            result.Shaft = result.Blocked = true;
        // All rays belong to the view in which the line was finished.
        float last = Vector3.Distance(rays[0].Eye, p.On[0]);
        for (int k = 0; k < rays.Length; k++)
        {
            if (border is not null)
            {
                // Round the part itself, wherever one stands: straight down to the bone at every place.
                var here = border[k]; var down = Vector3.Transform(MeatFlank.Inward(Vector3.Transform(here - set.To, back) + set.From), set.Turn); steps[k] = (here, down, false); if (k == 0) continue; var old = steps[k - 1];
                soft.DrawEdge(result, old.On - old.Way * .030f, old.On + old.Way * .085f, here - down * .030f, here + down * .085f, set, false, front); if ((k & 1) == 1) yield return k; continue;
            }
            var (eye, ray) = rays[k];
            var depth = MeatFlank.Meets(Vector3.Transform(eye - set.To, back) + set.From, Vector3.Transform(ray, back));
            if (depth is { } t) last = t;
            var on = eye + ray * last;
            var way = across || depth is null ? ray : Into6(on, ray);
            steps[k] = (on, way, depth is null);
            if (k == 0) continue;
            var was = steps[k - 1];
            if (!across && (depth is null && was.Air || Vector3.Distance(was.On, on) > .065f)) continue;
            float forward = across ? .26f : .085f, behind = across ? .12f : .030f;
            soft.DrawEdge(result, was.On - was.Way * behind, was.On + was.Way * forward,
                on - way * behind, on + way * forward, set, across, front);
            if ((k & 1) == 1) yield return k;
        }
        foreach (int n in soft.Foretell(result, within, across)) yield return n;
        foreach (int n in result.Stroke.TraceBanks(volume, result.Banks)) yield return n;
    }
    solving6 = Record().GetEnumerator(); Solve6();
}
void Solve6()
{
    if (solving6 is null) return;
    long start = Stopwatch.GetTimestamp();
    while (solving6.MoveNext())
    {
#if WEB
        if (Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 7) return;
#else
        if (Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 7) return;
#endif
    }
    solving6.Dispose(); solving6 = null;
    var result = forecast6!;
    if (!result.Bow && guess6 is null && !settled6 && onBoard6 is null && result.Parts.Count == 0 && plan6 is { Closed: true }) { Forget6(); Guess6(true); return; }
    if (guess6 is { } g6 && onBoard6 is null) { if (result.Parts.Count == 0) { if (args.Contains("--say")) Console.WriteLine($"not to be had: {g6.Name}, {result.Reason}, {soft.Why}, {result.Stroke.Edges.Count} links, skinned {soft.Skinned}, near {MeatFlank.Near}, joined {result.Joined}, spots {g6.Spread(9).Count(q => Flesh6(q.X, q.T) >= 0)}"); Drawn6b(); return; } if (result.Parts.Count == 1 && result.Parts[0].Ribs == 0) result.Parts[0].Name = g6.Name == "あばら" ? "わき腹の肉" : g6.Name; }
    if (onBoard6 is not null) { result.Label = result.Parts.Count == 0 ? "ここは切り離せない　肉をまたぐ線を引く" : result.Sawn ? "線のとおりに切り分ける　骨ごと" : "線のとおりに切り分ける"; return; }
    if (!result.Bow && drawn6.Any)
    {
        var raw = drawn6.Plan;
        // Across the shaft of a leg a knife parts nothing but the joint that was meant.
        if (result.Shaft && guess6 is null && result.Parts is not [{ Leg: true }]) { result.Parts.Clear(); result.Reason = "骨で刃が止まります"; }
        offerSaw6 = result.Shaft || result.Parts.Count == 0 && result.Blocked &&
            (raw.Closed || route6.Through || result.Reason == "骨で刃が止まります");
        if (result.Parts is [{ Leg: true }] && soft.LastSupport(MeatFlank.Near))
        {
            result.Parts.Clear(); result.Unsafe = true;
            offerSaw6 = true; result.Reason = "骨で刃が止まります";
        }
    }
    result.Label = result.Parts.Count switch
    {
        0 => result.Reason, 1 => result.Parts[0].Label,
        _ => $"{result.Parts.Count}切れ　約{result.Parts.Sum(q => q.Grams):F0}g"
    };
    if (result.Bow) result.Label = "のこぎり　" + result.Label;
    else if (offerSaw6 && !result.Label.Contains("骨で")) result.Label = "骨で刃が止まる　" + result.Label;
    scene.Mark(raised6, result);
}
void Run6()
{
    var r = run6!.Value;
    if (glide is not null)
    {
        if (!Flow6()) return;
        Arrive7();
    }
    if (r.At == 0 && (sawing6 is not { Bow: true } || strokeSaw6 == 0)) { blade6 = null; soft.LiftBlade(); scene.Skin!.Begin(); cut6 = (0, 0); sink6 = 0; sunk6 = r.Deep; shallow6 = !r.Deep; from6 = r.Way[0]; }
    int next = Math.Min(r.Way.Length - 1, r.At + r.Stride);
    if (sawing6 is { Bow: true })
    {
        if (strokeSaw6 % 24 == 0) sound?.Saw();
        if (strokeSaw6 % 12 == 6) Feel(.34f);
        float travel = ++strokeSaw6 / (float)BowTicks;
        float index = travel * (path6.Length - 1);
        int j = Math.Min((int)index, path6.Length - 2);
        var a = path6[j]; var b = path6[j + 1];
        var here = Vector3.Lerp(a.On, b.On, index - j);
        var ray = Vector3.Normalize(Vector3.Lerp(a.Way, b.Way, index - j));
        // The blade and the bow both lie in the plane of this ray pair.
        var tangent = b.Way - a.Way;
        tangent -= ray * Vector3.Dot(tangent, ray);
        if (tangent.LengthSquared() > 1e-12f)
        {
            tangent = Vector3.Normalize(tangent);
            // The hand stays on the free side of a leg, away from the body.
            var body = scene.Kitchen!.LoinSet.To; float Out(Vector3 q) => new Vector2(q.X - body.X, q.Z - body.Z).LengthSquared();
            if (!r.Closed && Out(path6[^1].On) > Out(path6[0].On)) tangent = -tangent;
            float slide = .039f * MathF.Cos(MathF.Tau * strokeSaw6 / 24);
            var along = Vector3.Normalize(tangent - ray * .26f);
            movingSaw6 = BowPose6(here + ray * .006f + slide * along, along, -ray, 1);
        }
        if (strokeSaw6 < BowTicks) { run6 = r with { At = j }; return; }
        movingSaw6 = null; next = r.Way.Length - 1;
    }
    else if (Flow6() && r.Deep)
    {
        var step = path6[next]; var travel = step.On - path6[r.At].On;
        var tip = step.On + step.Way * .012f;
        var stand = Vector3.Normalize(-step.Way + new Vector3(.45f, -.35f, 0));
        blade6 = (tip + stand * .19f, tip, travel.LengthSquared() > 1e-8f ? Vector3.Normalize(travel) : -Vector3.UnitY, r.Way[next], step.On, step.Way, true);
        if (!step.Air && tick % 6 == 0) { sound?.Slice(); Feel(.3f); }
    }
    else Carve6(r.Way[next]);
    from6 = r.Way[next]; if (next < r.Way.Length - 1) { run6 = r with { At = next }; return; }
    if (Flow6() && r.Deep)
    {
        var cut = sawing6!;
        cut6 = (0, soft.Apply(cut));
        if (cut.Bow)
        {
            loin = cut.Last ? -1 : cut.Anchor;
            scene.PrepareForefoot(); int hide7 = scene.SawHide(cut); if (args.Contains("--say")) Console.WriteLine($"hide on the pieces: {hide7} triangles");
            if (cut.Last || cut.Across || cut.Parts.Any(p => soft.TakesFace(p.Own))) scene.PrepareFace();
        }
        offerSaw6 = false;
        Lift6(); run6 = null; shallow6 = false; sawing6 = null;
        var rim7 = path6.Where(k => !k.Air).Select(k => k.On).ToArray(); slit6 = cut.Parts.Count == 0 ? tick : -999;
        lesson6 = null; path6 = []; route6 = default;
        if (cut.Last)
        {
            raised6.Clear(); pullSaw6 = null; tug6 = null; stuckWas = 0;
            shin6 = null; handle6 = -1; edge6 = []; free6.Clear(); lesson6 = null; hint6 = default;
            limbs6 = racks6 = false; asked7 = -1; movingSaw6 = null;
            scene.OpenCut(cut); scene.Mark(raised6, null);
            soft.LetFall(cut.Anchor, cut.Parts[0].Grain, scene.Kitchen!.LoinSet.Turn);
            scene.Refresh(all: true); Go5(Work5);
            // Open the view on this side first. Circle to the work surface after impact.
            glideTo = (scene.Yaw, .25f, 2.48f, new(-.29f, scene.BoardTop + .37f, -.25f));
            return;
        }
        foreach (var part in cut.Parts)
        {
            if (soft.PieceOf(part.Grain) < 0) continue;
            raised6.RemoveAll(old => old.Own.Overlaps(part.Own));
            if (cut.Bow) part.Shift = Vector3.Normalize(scene.Eye - soft.At(part.Grain)) * .013f;
            part.Rim = rim7; part.Round = r.Closed; raised6.Add(part);
            var on = part.Leg ? soft.At(soft.Thigh) : soft.At(part.Grain);
            lesson6 = (on, on, false); ring6 = default;
        }
        scene.OpenCut(cut); scene.Mark(raised6, null); return;
    }
    int flesh = cut6.Flesh; Lift6(); shallow6 = false; var middle = r.On.Aggregate(Vector3.Zero, (s, v) => s + v) / r.On.Length; bool off = false;
    if (r.Deep && r.Closed) off = scene.Pick(Screen(middle)) is { } g && !Bare6(g.Grain) && (soft.PieceOf(g.Grain) != soft.PieceOf(loin) || soft.Bounded(g.Grain).Count > 60); else if (r.Deep && !r.Closed && MeatFlank.Hip && !soft.LegOff) off = soft.Limb().Count > 0;
    if (args.Contains("--say")) Console.WriteLine($"pass {r.Pass}, {(r.Deep ? "deep" : "hide")}, closed {r.Closed}, through {r.Through}: {cut6}, off {off}");
    if (r.Deep && !off && (r.Closed || r.Through) && r.Pass < 3 && flesh > 30) { run6 = r with { At = 0, Pass = r.Pass + 1 }; return; } run6 = null;
    if (off && r.Closed) { free6.Add(r.On); if ((knew6 & 2) == 0) lesson6 = (middle, middle + new Vector3(.12f, -.06f, .02f), false); }
    else if (off) { if ((knew6 & 2) == 0) { var k = scene.Kitchen!.ShankLine; var on = Vector3.Lerp(k.A, k.B, .2f); lesson6 = (on, on + new Vector3(.14f, -.05f, .02f), false); } }
    else if (!r.Deep && Flow6()) ShowLip6(middle, cut6.Hide > 0);
    else if (!r.Deep && cut6.Hide > 0 && (knew6 & 4) == 0) { var lip = r.On[r.On.Length / 2]; var over = middle - lip; if (over.Length() < .012f) over = new(0, -.03f, 0); lesson6 = (lip + Vector3.Normalize(over) * .006f, lip + Vector3.Normalize(over) * .075f, true); }
}
// A few words below, each until it has been done once.
// The hint only asks where lumps lie. It asks in every picture, so the list stays for a quarter of a second.
List<MeatLine.Lump> Lying6() { if (lying6 is null || tick - lyingAt6 is < 0 or >= 15 || lyingIn6 != soft.Version) (lying6, lyingAt6, lyingIn6) = (Lumps(), tick, soft.Version); return lying6; }
// ---- the hide of the lower legs, which are drawn and hold no meat ----
// Which of them lies under a place of the picture and how far along it, unless the body is before it.
(int Leg, float S)? OnShin6(Vector2 at, float beside)
{
    if (seenAt != Deer5 || !HideStage6() && !bow6 || scene.Kitchen!.LegCount == 0) return null; var k = scene.Kitchen!; var wide = new Vector2(16f / 9, 1); (int, float)? best = null; float least = 1e9f, off = 0; Vector3 on = default; var side = Vector3.Normalize(Vector3.Cross(scene.Target - scene.Eye, Vector3.UnitY));
    for (int n = 0; n < k.LegCount; n++) for (int i = 0; i <= 40; i++)
    {
        if (soft.FootOff(n) || soft.FootGone(n)) break;
        var (mid, thick) = k.LegAt(n, i / 40f); var p = Screen(mid); float broad = Wide6(p, Screen(mid + side * thick)), far = Vector2.Distance(p * wide, at * wide); if (far > broad + beside) continue;
        float score = Vector3.Distance(scene.Eye, mid) + far; if (score < least) { least = score; best = (n, i / 40f); off = far - broad; on = mid; }
    }
    if (best is null) return null; if (Skin6(at) is { } body && (off > 0 || Vector3.Distance(scene.Eye, body.At) < Vector3.Distance(scene.Eye, on) + .01f)) return null; return best;
}
// The side of a leg that is seen, once across at a place.
Vector2[] Band6(int leg, float s) { var k = scene.Kitchen!; var mid = k.LegAt(leg, s).At; var to = Vector3.Normalize(scene.Eye - mid); return [.. Enumerable.Range(0, 48).Select(n => k.OnLeg(leg, s, n / 48f, .002f)).Where(p => Vector3.Dot(p - mid, to) > -.001f).Select(Screen).OrderBy(q => q.X)]; }
bool Shin6(Hand hand, Vector2 at)
{
    if (!HideStage6() || OnShin6(at, finger ? .016f : .010f) is not { } on || !scene.Kitchen!.Hairy(on.Leg, on.S)) return false;
    plan6 = null; Forget6(); shinHand6 = (on.Leg, on.S, on.S); return true;
}
void Shinning6(Hand hand, Vector2 at, bool done, bool lifted)
{
    var (leg, least, first) = shinHand6!.Value; var k = scene.Kitchen!;
    // Below a cut any pull takes the hide off; elsewhere the finger draws where the knife shall go round.
    if (k.Lip(leg) is { } lip && first >= lip - .05f) { if (Wide6(at, hand.Began) > .012f) { k.Strip(leg); shinHand6 = null; hand.Spent = true; sound?.Peel(.8f); Feel(.6f); return; } }
    else if (OnShin6(at, .004f) is { } on && on.Leg == leg) shinHand6 = (leg, Math.Min(least, on.S), first);
    if (!done) return; shinHand6 = null; if (lifted && k.Lip(leg) is null && Wide6(at, hand.Began) > .020f) { shin6 = (leg, Math.Clamp(least, .05f, .90f)); sound?.Button(); }
}
void CutShin6() { if (shin6 is not { } s) return; shin6 = null; shinCut6 = (s.Leg, s.S, 0); sound?.Slice(); Feel(.4f); }
void StepShin6()
{
    if (scene.LegsDone != shinsWere6) { shinsWere6 = scene.LegsDone; if (scene.LegsDone > 0) { sound?.Peel(.5f); Feel(.4f); } }
    if (shinCut6 is not { } c) return; const int all = 30; var k = scene.Kitchen!; var mid = k.LegAt(c.Leg, c.S); var to = Vector3.Normalize(scene.Eye - mid.At); var side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, to)); float t = c.Tick / (float)all, a = (t - .5f) * 2.4f;
    var tip = mid.At + (to * MathF.Cos(a) + side * MathF.Sin(a)) * (mid.Wide + .001f); flat = (tip + Vector3.Normalize(to + side * .5f - Vector3.UnitY * .3f) * .17f, tip, side);
    if (c.Tick < all) { shinCut6 = c with { Tick = c.Tick + 1 }; return; } shinCut6 = null; flat = null; k.Slit(c.Leg, c.S); sound?.Slice();
}
string? Hint6()
{
    if (snapped7 is { } kept7 && tick - kept7.Tick < 240) return kept7.Text;
    if (pole7 != null && ending < 0)
    {
        if (tick - fullPole7 < 130) return "竿に空きがない　先に肉を下ろす";
        if (pole7.Busy) return null;
        if (held is { Settling: 0 } && spot == PoleSpot) return TooWide6(Grate, span6) ? "網には大きい　離すと竿で焼ける" : "離すと竿で焼ける";
        if (tick - crowd6 < 80 && widePole7) return "網には大きい　竿で焼ける";
        if (seenAt == Pole5 && asked7 < 0)
        {
            if (pole7.Auto || !pole7.Occupied) return null;
            // Standing still it browns below only.
            if (pole7.Loads.Any(l => l.Heat.Bottom > .012f && l.Heat.Top < .5f * l.Heat.Bottom)) return "下の側だけ焼けている　回すと、満遍なく焼ける";
            return tick - teach7 < 300 ? "上下に引くと回る　回し続けると、満遍なく焼ける" : null;
        }
    }
    if (tick - crowd6 < 80 && ending < 0 && plan6 is null && !up5) return "載せるには大きい　岩で切り分ける";
    if (soft.Dropping || ending >= 0 && soft.ReleasedBody) return null;
    if (Rack6() && plan6 is { Hide: false } && soft.UsedSaw && raised6.Any(q => q.Tab is not null)) return "先に光っている肉を引っぱる";
    if (Rack6() && tick - tipSaw6 < 100 && bow6) return "足先は切れない　肉のある所に線を引く";
    if (seenAt == Deer5 && shin6 is not null && ending < 0) return "足の皮を切る　ひづめまで脱がせられる"; if (seenAt == Deer5 && shinHand6 is null && ending < 0 && HideStage6() && scene.Kitchen!.LegCount > 0 && Enumerable.Range(0, scene.Kitchen.LegCount).Any(n => !soft.FootOff(n) && !soft.FootGone(n) && scene.Kitchen.Lip(n) is not null) && plan6 is null && lesson6 is null) return "足の皮をはぐ　光る縁を引っぱると、脱げる";
    if (Flow6() && (plan6 is not null || ready5) && trace6 is null && ending < 0 && glide is null)
        return HideStage6() ? "皮をはぐ　線に沿って皮だけを切る" : solving6 is not null ? "どこまで取れるか見ている" : forecast6?.Label;
    if (Flow6() && ending < 0 && held is { Settling: 0 } && tug6 is null) return spot == Grate ? "離すと、網にのる" : spot == Plate ? "離すと、皿にのる" : TooWide6(Grate, span6) ? "網には大きい　竿で焼ける" : "焚き火か皿の近くで離すと、のせられる";
    if (ending >= 0 || run6 is not null || plan6 is not null || ready5 || trace6 is not null || held is not null || tug6 is not null || glide is not null || playing is { Peeling: true }) return null;
    if (Flow6() && seenAt == Dish5 && !up5 && !knot7 && soft.ServedCount > 0) return soft.PlateHint(asked7 >= 0);
    if (seenAt == All5) return soft.ReleasedBody ? "岩を押すと近づく" : (knew6 & 16) == 0 ? "鹿を押すと近づく" : null;
    if (Rack6() && bow6 && !HideStage6()) return lesson6 is { Hide: false } ? "のこぎり　光っている肉を引っぱると、取れる" : "のこぎり　首・胴・脚を横切るか、取りたい所を囲む";
    if (Rack6() && !bow6 && tick - returned6 < 110 && !HideStage6() && lesson6 is null)
        return "包丁　取りたい部位を、ざっとなぞる";
    if (seenAt == Deer5 && sure6) return HideStage6() ? "包丁を持った　なぞった所が、切る線になる" : "包丁を持った　ざっとなぞると、部位が光る";
    if (seenAt == Deer5 && HideStage6() && tick - bare6 < 150) return "そこはもう皮がない　光る縁の近くを押して、引っぱる";
    if (seenAt == Deer5 && HideStage6()) return lesson6 is null ? "皮をなぞって切る　どこを切っても、引けば一気にめくれる" : "皮をはぐ　光る縁を引っぱると、一気にめくれる";
    if (seenAt == Deer5 && Flow6()) return lesson6 is null ? tick - slit6 < 300 ? "切れ目は入った　ぐるっと囲むと、取り出せる" : "肉を切る　取りたい部位を、ざっとなぞる" : "切れた　光っている肉を引っぱると、取れる";
    if (seenAt == Deer5) return lesson6 is { } l ? l.Hide ? "切り口の端をつかんで引くと、皮がはがれる" : "切れた肉をつかんで引くと、外れる" : (knew6 & 1) == 0 || tick - told6 < 150 ? "切りたい所をなぞって、線を引く" : null;
    if (Flow6() && tick - bare5 < 200) return "肉を岩に置くと、包丁で切れる";
    if (up5) return ready5 ? null : (knew6 & 8) == 0 || tick - told6 < 150 ? "肉の上に線を引いて、「切る」を押す" : "続けて切れる　肉を押すと、焼く・盛るを選べる";
    return seenAt is Work5 or Rock5 && ((knew6 & 8) == 0 || tick - told6 < 150) && Lying6().Any(l => Mid5(soft.PieceOf(l.Grain)) is var m && MathF.Abs(m.X) < soft.BoardHalf.X && m.Y > scene.BoardTop - .01f && MathF.Abs(m.Z) < soft.BoardHalf.Y) ? Flow6() ? (knew6 & 32) == 0 ? "肉を押すと、焼く・盛る・切るを選べる　包丁を持っても切れる" : "包丁か肉を押すと、切り分けられる" : seenAt == Work5 ? "岩を押すと近づく。肉をまたいで線を引くと、切れる" : "肉をまたいで線を引くと、切れる" : Flow6() && (knew6 & 32) == 0 && seenAt is Work5 or Fire5 or Dish5 && Lying6().Any(l => Out5(soft.PieceOf(l.Grain))) ? "肉を押すと、焼く・盛る・切るを選べる" : null;
}
// The blade stands upright on the body, leaning only a little the way one looks; along the line of sight it would run askew under the skin at the sides.
Vector3 Into6(Vector3 on, Vector3 way) { var set = scene.Kitchen!.LoinSet; var q = Vector3.Transform(on - set.To, Quaternion.Conjugate(set.Turn)) + set.From; return Vector3.Normalize(way * .3f + Vector3.Transform(MeatFlank.Inward(q), set.Turn) * .7f); }
// The end of the leg is only drawn, yet one takes the leg by it.
bool AtShank6(Vector2 at, int half = 0)
{
    if (half == 0) half = MeatFlank.Near; if (!MeatFlank.On || !MeatFlank.Hip) return false; var (a0, b0) = scene.Kitchen!.ShankOf(half); if (soft.FootOff(half > 0 ? 0 : 1)) { var m = scene.Shank(half); (a0, b0) = (Vector3.Transform(a0, m), Vector3.Transform(b0, m)); }
    var wide = new Vector2(16f / 9, 1); Vector2 a = Screen(a0) * wide, b = Screen(b0) * wide, p = at * wide, d = b - a; return Vector2.Distance(p, a + d * Math.Clamp(Vector2.Dot(p - a, d) / Math.Max(1e-6f, d.LengthSquared()), 0, 1)) < (finger ? .040f : .028f);
}
// Bone, or the flesh between two ribs, which stays between them: nothing to take there any more.
bool Bare6(int grain) => volume.IsBone(grain) || MeatFlank.On && volume.Kind![grain] == MeatFlank.Gap;
Vector3 At6(int i) => volume.Position(i % volume.Nx, i / volume.Nx % volume.Ny, i / (volume.Nx * volume.Ny)).ToVector3();
void Tug6(Hand hand)
{
    // Cut all round, it comes at the first short pull and is in the hand from then on; working it off by finger's breadths only felt stuck.
    // The work is spread over a few pictures: in one it showed as a halt.
    if (pullSaw6?.Tab is { } tab && tug6 is { Off: 0 } bowPull)
    {
        if (Wide6(hand.Last, hand.Began) < Tear6) return;
        soft.PullSaw(tab);
        if (soft.PieceOf(bowPull.Grain) == soft.NailedPiece) { scene.Refresh(); sound?.Cannot(); tug6 = null; return; }
        sound?.Peel(.45f); Feel(.5f);
        limbs6 = pullSaw6.Foot >= 0 || !pullSaw6.Round;
        tug6 = bowPull with { Off = .02f };
    }
    if (Flow6() && tug6 is { Off: < .02f } cut7)
    {
        if (cut7.Off == 0)
        {
            if (Wide6(hand.Last, hand.Began) < Tear6) return;
            sound?.Peel(.5f); Feel(.4f); tug6 = cut7 with { Off = .012f };
            Timed("tug: outward", () => { soft.Outward(cut7.Own); return 0; });
            if (limb6 || rack6) Timed("tug: hide", () => scene.Skin!.Sever(i => cut7.Own.Contains(i) ? 1 : 0, 0));
            return;
        }
        // From the place it is held outwards, a part of it in every picture, and no further than it takes: what hangs on behind comes with it and does not turn into crumbs.
        int go7 = (int)MathF.Round((cut7.Off - .012f) / .001f); bool last7 = go7 >= 6; float wide7 = soft.Outmost(cut7.From);
        if (Timed("tug: free", () => soft.Free(cut7.Own, cut7.From, last7 ? .70f : wide7 * (.40f + .11f * go7), limb6)) > 0) scene.Refresh();
        tug6 = cut7 with { Off = last7 || soft.PieceOf(cut7.Grain) != soft.PieceOf(loin) ? .02f : cut7.Off + .001f };
        return;
    }
    // The further the hand is drawn away, the further it comes off the bone, a finger's breadth at a time.
    var t = tug6!.Value; float drawn = Vector2.Distance(hand.Last * new Vector2(16f / 9, 1), hand.Began * new Vector2(16f / 9, 1)); float want = limb6 ? Math.Min(t.Off + .013f, drawn * 1.6f) : Math.Min(t.Off + .0022f, drawn * .55f); if (want <= t.Off && !(Flow6() && soft.PieceOf(t.Grain) != soft.PieceOf(loin))) return; want = Math.Max(want, t.Off); if ((limb6 || rack6) && t.Off < .012f && want >= .012f && Timed("tug: hide", () => scene.Skin!.Sever(i => t.Own.Contains(i) ? 1 : 0, 0)) is > 0 and var torn6 && args.Contains("--say")) Console.WriteLine($"hide torn at {torn6}"); if (pullSaw6 is null && (int)(want / .006f) > (int)(t.Off / .006f)) { if (Timed("tug: free", () => soft.Free(t.Own, t.From, want, limb6 && Flow6())) > 0) { sound?.Peel(.3f); Feel(.2f); scene.Refresh(); } }
    if (Flow6() && t.Off < .16f && want >= .16f && soft.PieceOf(t.Grain) == soft.NailedPiece)
    {
        // A long pull reaches the far rim even on a broad or bent piece.
        if (soft.Free(t.Own, t.From, .70f, limb6) > 0) scene.Refresh();
    }
    if (want > .004f) { knew6 |= 2; if (lesson6 is { Hide: false }) lesson6 = null; free6.RemoveAll(w => limb6 ? false : Vector3.Distance(w.Aggregate(Vector3.Zero, (s, v) => s + v) / w.Length, t.Point) < .07f); } tug6 = t with { Off = want }; if (soft.PieceOf(t.Grain) == soft.PieceOf(loin) && (Flow6() || want < .5f)) return;
    bool sawnPart = pullSaw6 is not null;
    if (Flow6()) { pullSaw6 = null; soft.EndPull(); raised6.RemoveAll(part => part.Own == t.Own); scene.Mark(raised6, null); }
    if (limb6) { limbs6 = true; sound?.Peel(1); Feel(1); } else if (rack6) { racks6 = true; sound?.Peel(1); Feel(1); } tug6 = null; if (!sawnPart) Timed("tug: loosened", () =>
    {
        if (Flow6()) soft.DropTrimmings(t.Grain, raised6);
        else soft.Loosened(350);
        return 0;
    }); if (limb6 || rack6) { scene.Skin!.Follow(); int torn = scene.Skin.Sever(soft.PieceOf, soft.PieceOf(loin)); if (args.Contains("--say")) Console.WriteLine($"off, hide torn at {torn}, on the leg {scene.Skin.Stuck(soft.PieceOf(t.Grain))}"); } if (rack6 || sawnPart) scene.Uncover(t.Grain); if (limb6 && Flow6()) scene.OpenHip(); scene.Refresh(); hand.Grain = t.Grain; hand.Still = false; chat.Tell(MeatChat.About.Loose, tick); if (Flow6()) taken6 = true; else HuntTouch(hand, PointerEventKind.Move, PointerButton.Primary, hand.Last);
}
// Whether a line drawn on the picture goes over the place of the loin in the deer. Any way across or along its edge will do.
bool Across5(Vector2 a, Vector2 b)
{
    if (Vector2.Distance(a * new Vector2(16f / 9, 1), b * new Vector2(16f / 9, 1)) < .06f) return false; var k = scene.Kitchen!; var set = k.LoinSet; int on = 0; for (int n = 0; n <= 40; n++) { var (eye, way) = scene.Ray(Vector2.Lerp(a, b, n / 40f)); float s = Vector3.Dot(set.To - eye, face) / Math.Min(-.01f, Vector3.Dot(way, face)); var p = k.OnLoin(eye + way * s); if (p.X is > -.095f and < .095f && p.Y is > -.155f and < .070f) on++; } return on >= 6;
}
// The knife on the rock, taken into the hand: the eye goes over the meat, and until the knife is laid down again every stroke is a cut and none moves the meat.
void Take5(bool? onDish = null)
{
    var d = scene.Dish!; bool any = Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Any(l => Inner2(l) is var m && (MathF.Abs(m.X) < soft.BoardHalf.X && MathF.Abs(m.Y) < soft.BoardHalf.Y && l.High > scene.BoardTop || d.Over(new(m.X, d.Floor, m.Y))));
    if (!any) { sound?.Cannot(); bare5 = tick; return; }
    if (ready5) Forget6(); ready5 = false; line = null; sheet5 = null; up5 = true; taken = tick; spot = 0; sound?.Button(); chat.Tell(MeatChat.About.Knife, tick);
    OverRock(onDish); before = null; shown = null; seenAt = Rock5;
}
// Giving up the tool also discards any unconfirmed line, never a detached piece.
void Travel7(int which)
{
    asked7 = -1; knot7 = closed7 = cleared6 = offer7 = false; twist7 = null;
    armed = up5 = pick5 = ready5 = sure6 = false; before = null; shown = null;
    line = null; sheet5 = null; shin6 = null; plan6 = null; keep6 = null; Forget6();
    // Keep the chosen side and head/rump stop through the trip to the bench.
    Go5(which);
    if (seenAt == Deer5 && InDeer() && soft.UsedSaw && MeatFlank.Head &&
        soft.SkullGrain is >= 0 and var skull && soft.PieceOf(skull) != soft.NailedPiece)
    {
        var (lo, hi) = soft.BoundsOf(soft.NailedPiece, Quaternion.Identity, default, false);
        float half = glideTo.Distance * MathF.Tan(MeatScene.Fov * .5f);
        if (low6 && hi.Y > glideTo.Target.Y + half)
        {
            low6 = false;
            glideTo.Target = View5(Deer5).Target;
        }
        if (hi.Y > lo.Y && (lo.Y > glideTo.Target.Y + half || hi.Y < glideTo.Target.Y - half))
            glideTo.Target.Y = (lo.Y + hi.Y) * .5f;
    }
    sound?.Button();
}
(string Text, UiBounds At)[] Route7() =>
    Roam6() && InDeer() && shinHand6 == null && shinCut6 == null && playing is not { Lining: true } ?
        [(seenAt == Deer5 ? "調理場へ" : "鹿を切る", new(272, 42, 244, 94))] : [];

bool HitDeer7(Vector2 at)
{
    if (!Flow6() || !InDeer() || seenAt == Deer5) return false;
    if (scene.Pick(at) is { } hit) return soft.PieceOf(hit.Grain) == soft.NailedPiece;
    var kitchen = scene.Kitchen!;
    for (int i = 0; i < kitchen.LegCount; i++)
        if (!soft.FootOff(i) && !soft.FootGone(i) && AtFoot6(i, at)) return true;
    if (!MeatFlank.Head) return false;
    var (eye, ray) = scene.Ray(at);
    foreach (var mesh in kitchen.HuntMeshes(MeatScene.Hash))
        if (MeatKitchen.FaceOf(mesh.Id) is >= 0 and var id && (!soft.UsedSaw || soft.PieceOf(soft.FaceGrain(id)) == soft.NailedPiece))
            foreach (ref readonly var v in mesh.Vertices.AsSpan())
            {
                var delta = v.Position - eye;
                float along = Vector3.Dot(delta, ray);
                if (along > 0 && (delta - along * ray).LengthSquared() < .00014f) return true;
            }
    return false;
}
void Lay5() { if (ready5) Forget6(); sound?.Button(); Go5(Work5); }
// The sides from which one works at the deer. A press walks round it, as a finger drawn beside it does.
List<(string Text, UiBounds At, Action Do)> Sides6()
{
    var list = new List<(string, UiBounds, Action)>(); if (!Flow6() || seenAt != Deer5 || !InDeer() || ending >= 0 || plan6 is not null || trace6 is not null || tug6 is not null || run6 is not null || held is not null || playing is { Peeling: true }) return list;
    float heading = glide is null ? scene.Yaw : glideTo.Yaw;
    void Turn(float to) { side6 = to; var view = View5(Deer5); if (glide != null) view = glideTo with { Yaw = to }; else if (scene.Distance is > .75f and < 1.9f && MathF.Abs(scene.Pitch) < .5f) view = view with { Pitch = scene.Pitch, Distance = scene.Distance, Target = scene.Target }; Fly(view, true); sound?.Button(); } UiBounds left = new(150, 500, 200, 92), right = new(1560, 500, 200, 92);
    if (RackShift6() != 0) { left = new(48, 772, 200, 92); right = new(1660, 772, 200, 92); }
    // Four places to stand, all the way round.
    (float At, string Name)[] stops = [(-1.57f, "背中側へ"), (.02f, "横側へ"), (1.57f, "お腹側へ"), (3.12f, "反対側へ")]; float From(float to) => MathF.IEEERemainder(to - heading, MathF.Tau);
    if (stops.Where(q => From(q.At) is > .45f and < 2.6f).ToArray() is { Length: > 0 } on) { var q = on.MinBy(q => From(q.At)); list.Add((q.Name, right, () => Turn(q.At))); }
    if (stops.Where(q => From(q.At) is < -.45f and > -2.6f).ToArray() is { Length: > 0 } off) { var q = off.MaxBy(q => From(q.At)); list.Add((q.Name, left, () => Turn(q.At))); }
    if (MeatFlank.Head) { bool under = glide == null ? Headward6() : low6; list.Add((under ? "お尻側へ" : "頭側へ", RackShift6() == 0 ? new(1560, 616, 200, 92) : new(1660, 150, 200, 92), () => { low6 = !under; side6 = heading; Fly(View5(Deer5)); sound?.Button(); })); }
    if (pole7 is { Busy: false } && shinCut6 == null && shinHand6 == null && pullSaw6 == null &&
        rip6 == null && fold6 == null && solving6 == null && raised6.Count == 0 && !ready5)
        list.Add(("丸焼きにする", new(48, 158, 288, 96), () => Mount7(loin, true, true)));
    return list;
}
// Every button of the picture, the first one that lies under a press counts.
List<(string Text, UiBounds At, Action Do)> Buttons7()
{
    var all = new List<(string Text, UiBounds At, Action Do)>(); if (ending >= 0) return all;
    if (pole7?.Busy == true || soft.Dropping || rip6 is not null || fold6 is not null || chop is not null || turning is not null || held is not null || run6 is not null) return all;
    foreach (var (text, box) in Route7()) all.Add((text, box, () => Travel7(seenAt == Deer5 ? Work5 : Deer5)));
    foreach (var (text, box) in Camera7()) all.Add((text, box, () => snap7 = true));
    foreach (var (text, box) in Spin7()) all.Add((text, box, Spin7Press));
    all.AddRange(Choices6());
    if (Rack6() && shinCut6 is null && tug6 is null)
    {
        all.Add(("弓のこ", SawBox6(), () => Switch6(true)));
        all.Add(("包丁", KnifeBox6(), () => Switch6(false)));
    }
    foreach (var (text, box, act) in Asked7()) all.Add((text, box, () => { sound?.Button(); act(); })); foreach (var (text, box, act) in Done7()) all.Add((text, box, () => { sound?.Button(); act(); })); all.AddRange(Sides6()); if (LayName() is { } lay) all.Add((lay, LayAt, () => { if (up5) Lay5(); else { sure6 = false; sound?.Button(); } })); return all;
}
// Cutting the deer freely ends with a plate called done; only the older stages have a button to stop.
(string Text, UiBounds At)[] Stop7() => Flow6() ? [] : [("配信を終了", EndAt)];
// The shaft turns by itself until it is stopped. The handle does the same, but is small and dark.
(string Text, UiBounds At)[] Spin7() => Flow6() && pole7 is { Occupied: true, Busy: false } && seenAt == Pole5 && ending < 0 && asked7 < 0
    ? [(pole7.Auto ? "止める" : "回し続ける", new(1590, 540, 260, 92))] : [];
(string Text, UiBounds At)[] Camera7() => Flow6() && MeatAlbum.Here && ending < 0 ? [("写真", new(1500, 44, 130, 60))] : [];
// The picture as it stands, without the buttons and words of the game.
UiLayer? PhotoOverlay7() => words.Printed(done7 && reviewAt7 >= 0 ? verdict7 : null);
void Snap7()
{
    snap7 = false; sound?.Button(); var dish = done7 && reviewAt7 >= 0 ? verdict7 : null;
    presenter.EndPresent(); scene.Move(); presenter.Present(scene.Frame(tick, Shown()) with { Overlay = PhotoOverlay7() }, true);
    string text = dish is { } v ? $"鹿をさばいて焼いた一皿　{new string('★', v.Stars)}{new string('☆', 5 - v.Stars)}　{v.Dish}（{v.Inside}） #ワイルドクッキング" : done7 ? "鹿をさばいて焼いた一皿 #ワイルドクッキング" : "夜の森で、鹿をさばいて焚き火で焼いています #ワイルドクッキング";
    if (MeatAlbum.Keep(Taken, text) is { } told) snapped7 = (told, tick);
}
void Spin7Press() { if (pole7 is not { } p) return; p.Auto = !p.Auto; if (p.Auto) chat.Tell(MeatChat.About.Roll, tick); sound?.Button(); }
string? LayName() => up5 && chop is null || sure6 && seenAt == Deer5 && ending < 0 ? "包丁を置く" : null;
void Knife5(Hand hand)
{
    hand.Spent = true; sound?.Button(); if (armed) { Down5(); return; } bool lies = Lumps().Any(l => Inner2(l) is var m && MathF.Abs(m.X) < soft.BoardHalf.X && MathF.Abs(m.Y) < soft.BoardHalf.Y && l.High > scene.BoardTop || scene.Dish!.Over(new(Inner2(l).X, scene.Dish.Floor, Inner2(l).Y)));
    if (MeatFlank.On && seenAt == Deer5) lies = false; if (!lies && !Whole5()) { sound?.Cannot(); return; } armed = true; taken = tick; learnt = false; chat.Tell(MeatChat.About.Knife, tick); if (lies)
    {
        spot = 0; OverRock(); seenAt = Rock5; // it is shown between two bones, where the knife goes through
        if (Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Select(l => soft.RibsOf(soft.PieceOf(l.Grain))).MaxBy(r => r.Count) is { Count: >= 2 } ribs) { int m = ribs.Count / 2; Vector3 a = (ribs[m - 1].A + ribs[m].A) / 2, b = (ribs[m - 1].B + ribs[m].B) / 2, over = (b - a) * .22f; a -= over; b += over; shown = (new(a.X, a.Z), new(b.X, b.Z)); }
    } else Go5(Deer5);
}
void Down5() { armed = false; line = null; if (before is not null) { before = null; Go5(Work5); } }
void HuntTouch(Hand hand, PointerEventKind kind, PointerButton button, Vector2 at)
{
    pointed = at; bool done = kind is PointerEventKind.Up or PointerEventKind.Cancel or PointerEventKind.CancelAll, lifted = kind == PointerEventKind.Up; if (kind != PointerEventKind.Down && (Flow6() ? Wide6(at, hand.Began) > (finger ? .022f : .012f) : Vector2.Distance(at, hand.Began) > .012f)) hand.Still = false; bool tap = lifted && hand.Still && (Flow6() || tick - hand.BeganAt < 30);
    if (done && args.Contains("--say")) Console.WriteLine($"let go: peeling {hand.Peeling}, grain {hand.Grain}, looking {hand.Looking}, spent {hand.Spent}, tug {tug6 is not null}, hide held {scene.Skin!.Holding}, hand of it {scene.Skin.Hand}, seam {scene.Skin.Seam()}");
    if (soft.Placing && kind != PointerEventKind.Down)
    {
        soft.ContinuePlate(scene, at, done, done && !lifted);
        hand.Last = at; hand.Spent = !done;
        if (done && !lifted) asked7 = -1;
        return;
    }
    if (shinHand6 is not null && kind != PointerEventKind.Down) { Shinning6(hand, at, done, lifted); hand.Last = at; if (done) press6 = null; return; }
    if (kind == PointerEventKind.Down)
    {
        if (button != PointerButton.Primary) return; shinHand6 = null; hand.Began = hand.Last = at; hand.BeganAt = tick; hand.Still = true; hand.Spent = false; hand.Looking = false; air6 = false; pick5 = false; /* a press that was spent may have left it, and every stroke after would turn the view */ hand.Grain = -1; if (ending >= 0) { hand.Spent = true; FinishPress7(at); return; }
        press6 = null; if (Flow6() && Buttons7().FirstOrDefault(b => MeatWords.Inside(b.At, at)) is { Do: not null } own7) { press6 = own7.Text; hand.Spent = true; return; } // it acts when it is let go of, and not at all when one slides off it
        if (Stop7().Any(b => MeatWords.Inside(b.At, at))) { hand.Spent = true; sound?.Button(); End5(); return; }
        if (pole7?.Busy == true || soft.Dropping || rip6 is not null || fold6 is not null || chop is not null || flay is not null || boning is not null || rounding >= 0 || turning is not null || held is not null || run6 is not null) { hand.Spent = true; return; } // it goes on by itself for a moment
        foreach (var (_, box7, act7) in Asked7()) if (MeatWords.Inside(box7, at)) { hand.Spent = true; sound?.Button(); act7(); return; }
        if (Flow6() && seenAt == Dish5 && !up5 && !armed && soft.ServedCount != 0)
        {
            if (glide != null) Arrive7();
            int grain = soft.BeginPlate(scene, knot7 ? -1 : asked7, at, finger, Screen);
            if (grain >= 0)
            {
                asked7 = grain; hand7 = hand; hand.Spent = true;
                knot7 = closed7 = false; twist7 = null;
                return;
            }
        }
        closed7 = asked7 >= 0; asked7 = -1; knot7 = false; twist7 = null;
        // A stroke begun during a zoom uses the final projection from its very first sample.
        if (Flow6() && glide is not null && (seenAt == Deer5 || up5))
        {
            Arrive7(); Half6();
        }
        if (HitDeer7(at))
        {
            hand.Spent = true; press6 = "deer-hit"; return;
        }
        bool OnRack()
        {
            if (closed7 || up5 || armed || ready5 || pole7 == null || seenAt is not (Pole5 or Work5 or All5)) return false;
            if (seenAt != Pole5 && (InDeer() && ByDeer5(at) || ByDish5(at) || ByRock5(at) || Fireside5(at))) return false;
            if (!pole7.Near(at, Screen, finger, out bool crank, out var joint7)) return false;
            twist7 = (crank, joint7); hand.Spent = true;
            return true;
        }
        if (seenAt == Pole5 && OnRack()) return;
        foreach (var (_, box5, act5) in Sides6()) if (MeatWords.Inside(box5, at)) { hand.Spent = true; act5(); return; }
        if (up5 && MeatWords.Inside(LayAt, at)) { hand.Spent = true; Lay5(); return; }
        if (shin6 is not null) { shin6 = null; if (!OnSide6(at) && OnShin6(at, .02f) is null) { hand.Spent = true; return; } } if (shinCut6 is not null) { hand.Spent = true; return; } if (Drawn6() && Shin6(hand, at)) return;
        Half6(at);
        if (Drawn6())
        {
            cleared6 = false; foreach (var (_, box6, act6) in Choices6()) if (MeatWords.Inside(box6, at)) { hand.Spent = true; act6(); return; } if (ready5) { Forget6(); ready5 = false; line = null; sheet5 = null; cleared6 = true; }
            if (seenAt == Deer5) { keep6 = Flow6() && plan6 is { } on7 ? (on7.Hide || !drawn6.Any ? on7 : drawn6.Plan, !on7.Hide && guess6 is null) : null; if (Flow6() && !sure6 && AtKnife5(at) && !OnSide6(at)) { hand.Looking = true; return; } if (Begin6(hand, at)) { plan6 = null; Forget6(); return; } if (!AtKnife5(at) && new[] { .011f, -.011f, .022f, -.022f, .033f, -.033f, .044f, -.044f, .055f, -.055f }.FirstOrDefault(x => OnSide6(at + new Vector2(x, 0))) is not 0 and var to6) { var kept = plan6; Trace6(hand, at, null); plan6 = kept; beside6 = MathF.Sign(to6); return; } hand.Looking = true; air6 = Flow6(); return; }
        }
        if (MeatFlank.On && armed && seenAt == Deer5) { if (AtKnife5(at)) { armed = false; sound?.Button(); hand.Spent = true; return; } if (!OnSide6(at) && !Beside6(at)) { hand.Looking = true; return; } hand.Lining = true; blade6 = null; soft.LiftBlade(); scene.Skin!.Begin(); cut6 = (0, 0); var edge6 = OnSide6(at) ? at : new[] { -.025f, .025f, -.050f, .050f }.Select(x => at + new Vector2(x, 0)).FirstOrDefault(OnSide6, at); if (edge6 != at) sink6 = 0; sunk6 = Skin6(edge6) is { } on6 && (!on6.Hide && scene.Skin.Clear(on6.At) || scene.Skin.Open(on6.At, finger ? .022f : .017f)); return; } if (armed) { if (AtKnife5(at) && Under(at).Kind != What.Meat && before is not null) { Knife5(hand); return; } glide = null; /* one need not wait until the eye has come to rest */ hand.Lining = true; lumps = seenAt == Deer5 ? [] : Cuttable(); return; }
        if (up5) { Beside5(); return; }
        pick5 = Flow6() && seenAt is Work5 or Rock5 or Dish5 && AtKnife5(at) && !(scene.Pick(at) is { } over5 && Out5(soft.PieceOf(over5.Grain)));
        void Beside5()
        {
            // The line lies at the height of the meat nearest to where it begins.
            lumps = Cuttable(); if (Flow6()) lumps.RemoveAll(l => l.Grain < 0 || soft.PieceOf(l.Grain) == soft.NailedPiece); hand.Lining = true; sheet5 = null; var from5 = Flat(at) ?? default;
            if (lumps.Where(l => Out5(soft.PieceOf(l.Grain))).ToArray() is { Length: > 0 } near5) sheet5 = near5.MinBy(l => l.At.Min(p => Vector2.Distance(p, from5)))!.High - .004f;
        }
        if (MeatFlank.On && Begin6(hand, at)) return;
        var meat = scene.Pick(at);
        int piece = meat is { } m ? soft.PieceOf(m.Grain) : -1;
        if (soft.UsedSaw && MeatKitchen.Sleeved && seenAt != Deer5 && !pick5 && meat is null)
            for (int leg = 2; leg < 4; leg++) if (soft.FootOff(leg) && AtFoot6(leg, at)) { hand.Grain = soft.FootGrain(leg); return; }
        // A direct hit on a cut takes precedence over the wide shank hit area.
        if (MeatFlank.On && MeatFlank.Hip && seenAt != Deer5 && (!Flow6() || meat is null))
            foreach (int half in MeatSoft.Sides)
                if (soft.FootOff(half > 0 ? 0 : 1) && AtShank6(at, half)) { hand.Grain = soft.FootGrain(half > 0 ? 0 : 1); return; }
        if (!Drawn6() && AtKnife5(at) && !Out5(piece) && (Whole5() || Hide5(at) is null)) { Knife5(hand); return; } // a hide that lies over the knife comes first
        if (!Flow6() && seenAt == All5 && ByDeer5(at) && InDeer()) { hand.Looking = true; Go5(Deer5); chat.Tell(MeatChat.About.Look, tick); hand.Spent = true; return; }
        if (Hide5(at) is { } rag && scene.Skin!.Take(rag.At, rag.Sheet) is { } from) { folding = null; peel6 = seenAt == Deer5 ? scene.Skin.On(rag.Sheet) : -1; /* on the rock it is not drawn as from the deer */ hand.Peeling = true; hand.From = hideAt = from; hand.Grip = Screen(from) - at; bared = scene.Skin.Free; return; }
        if (InDeer() && freed && Near5(at)) { hand.Grain = loin; return; }
        if (!Out5(piece)) { piece = -1; foreach (var (p2, m2) in scene.Beside(at, 16f / 9).OrderBy(q => q.Value.Far)) if (m2.Far < (Flow6() ? finger ? .045f : .022f : Drawn6() && seenAt != Work5 ? finger ? .020f : .010f : finger ? .055f : .025f) && Out5(p2)) { piece = p2; meat = (m2.Grain, m2.Point); break; } } if (piece >= 0) { hand.Grain = meat!.Value.Grain; return; }
        if (!pick5 && seenAt != Pole5 && OnRack()) return;
        if (Drawn6() && !Flow6() && seenAt != All5 && Lumps() is var lies6 && lies6.Where(l => Out5(soft.PieceOf(l.Grain))).ToArray() is { Length: > 0 } about6)
        {
            // Begun beside the meat, a line goes over it, at the height of what lies nearest.
            lumps = Cuttable();
            if (Flow6()) lumps.RemoveAll(l => l.Grain < 0 || soft.PieceOf(l.Grain) == soft.NailedPiece);
            sheet5 = null; var from5 = Flat(at) ?? default; sheet5 = about6.MinBy(l => l.At.Min(p => Vector2.Distance(p, from5)))!.High - .004f; hand.Lining = true; return;
        }
        hand.Looking = true; return;
    }
    if (twist7 is { } twist && pole7 != null)
    {
        if (!hand.Still && (twist.Handle || twist.Meat != null))
        {
            pole7.Auto = false; pole7.Roll((at.Y - hand.Last.Y) * MathF.Tau / .60f);
            chat.Tell(MeatChat.About.Roll, tick);
        }
        if (tap)
        {
            if (twist.Handle)
            {
                pole7.Auto = !pole7.Auto;
                if (pole7.Auto) chat.Tell(MeatChat.About.Roll, tick);
            }
            else if (twist.Meat != null) { asked7 = twist.Meat.Grain; hand7 = hand; }
            else Go5(Pole5);
            sound?.Button();
        }
        if (!hand.Still || done) hand.Last = at;
        if (done) { twist7 = null; hand.Spent = false; }
        return;
    }
    if (pick5 && !hand.Spent) { if (!hand.Still) pick5 = false; else if (done) { pick5 = false; hand.Last = at; hand.Lining = hand.Looking = false; hand.Grain = -1; line = null; sheet5 = null; if (tap) Take5(); return; } }
    if (hand.Spent)
    {
        // A touch that breaks off as the hide begins to come was no pull.
        if (done && !lifted && rip6 is { Tick: < 45 }) { rip6 = null; scene.Skin!.Undo(); }
        hand.Last = at; if (!done) return; hand.Spent = false; string? told7 = press6; press6 = null;
        if (told7 == "deer-hit") { if (tap && InDeer()) Travel7(Deer5); return; }
        if (lifted && told7 is not null && Buttons7().FirstOrDefault(b => b.Text == told7 && MeatWords.Inside(b.At, at)) is { Do: not null } still7) still7.Do(); return;
    }
    if (air6 && hand.Looking)
    {
        // Begun well clear of the body. Which way it sets out decides: at the deer it is a line already, any other way one walks round.
        if (Wide6(hand.Began, at) <= .020f) { if (!done) { hand.Last = at; return; } }
        else if (!done || lifted) { if (Aims6(hand.Began, at)) { hand.Looking = false; Trace6(hand, hand.Began, null); far6 = true; } }
        air6 = false;
    }
    if (MeatFlank.On && hand.Looking && !hand.Still && !done && (Roam6() || plan6 is not null)) { if (seenAt == Deer5) Walk6((hand.Last.X - at.X) * 3.6f, (at.Y - hand.Last.Y) * 1.5f); else Shift6(hand.Last, at); } hand.Last = at; // beside the deer a finger walks round it
    if (hand.Peeling)
    {
        if (!done) return; hand.Peeling = false; var hide = scene.Skin!;
        if (Flow6())
        {
            // Let go in the middle of it, it still comes off to the end.
            if ((hide.Ripping || lifted && Wide6(hand.Last, hand.Began) >= Tear6 && hide.Run()) && !hide.Ripped) { /* a flick is enough too: it goes on where the finger went */ var off6 = hideAt - hand.From; if (off6.Length() < .03f && Plane5(hand.Last, hand.From) - Plane5(hand.Began, hand.From) is var went6 && went6.Length() > .001f) off6 = Vector3.Normalize(went6) * Math.Max(.004f, off6.Length()); rip6 = (hand.From, off6.Length() > .001f ? off6 : face * .02f, 0, 0); return; }
            Peeled6(hand.From); return;
        }
        if (hide.Loose) { hide.Whole(); stow = (0, hide.Hand); sound?.Peel(.6f); } else if (Whole5() && MeatFlank.On && peel6 == soft.PieceOf(loin)) { if (hide.Seam() is { } root && Vector3.Distance(hide.Hand, root) > .012f) fold6 = (0, hide.Hand, root); else hide.Release(); hide.Helped = false; } else if (Whole5() && !MeatFlank.On) hide.Release(); else if (hide.Seam() is { } seam && hide.Hand - seam is var off && (off with { Y = 0 }).Length() > .012f) folding = (0, hide.Hand, Vector3.Normalize(off with { Y = 0 })); else hide.Release(); return;
    }
    if (tug6 is not null)
    {
        if (done)
        {
            // A flick ends before the meat is out: it still comes, and is let go of then.
            if (Flow6() && lifted && (tug6.Value.Off > 0 || Wide6(at, hand.Began) >= Tear6)) { hand.Last = at; flick6 = true; return; }
            if (Flow6() && tug6 is { } pull && soft.PieceOf(pull.Grain) >= 0)
            {
                var on = soft.At(pull.Grain);
                lesson6 = (on, on, false); ring6 = default;
                soft.EndPull();
            }
            tug6 = null;
        }
        return;
    }
    if (trace6 is not null) { Tracing6(hand, at, done, lifted, tap); return; }
    if (hand.Lining && MeatFlank.On && seenAt == Deer5)
    {
        if (!hand.Still && !tap) Carve6(at); if (!done) return; hand.Lining = false; Lift6(); if (tap && !OnSide6(at)) { armed = false; Go5(All5); } return;
    }
    if (hand.Lining)
    {
        line = hand.Still ? null : seenAt == Deer5 ? null : Drawn(hand.Began, at); if (!done) return; hand.Lining = false; var meant = lifted ? line : null; line = null; if (!lifted) { sheet5 = null; return; }
        if (Drawn6()) { if (meant is { Parts.Count: > 0 }) { line = meant; ready5 = true; knew6 |= 8; if (Flow6()) Board6(meant); sound?.Button(); } else { sheet5 = null; if (up5 && tap && Flow6() && scene.Pick(at) is { } on5 && Out5(soft.PieceOf(on5.Grain))) { asked7 = on5.Grain; hand7 = hand; sound?.Button(); return; } /* pressed and not stroked, the meat can be sent on with the knife still in the hand */ if (up5 && ByRock5(at)) told6 = tick; else if (tap && !cleared6 && !closed7) Closer5(at); } return; }
        if (seenAt == Deer5) { if (tap) { if (!Near5(at)) { armed = false; Go5(All5); } } else if (Across5(hand.Began, at)) { rounding = 0; learnt = true; sound?.Slice(); } return; }
        if (args.Contains("--say") && meant is not null) Console.WriteLine($"a line of {meant.Length * 1000:F0} mm over {meant.Parts.Count} lumps, along the hide {scene.Skin!.Along(meant.Start, meant.At(meant.Length)) * 1000:F0} mm, skins {Skins(meant)}"); if (meant is not null && Skins(meant)) { flay = (0, meant); learnt = true; sound?.Slice(); return; } if (meant is { Parts.Count: > 0 }) { Chop(meant); chat.Tell(boneTop is not null ? MeatChat.About.Bone : MeatChat.About.Slice, tick); return; }
        if (tap && Under(at).Kind != What.Meat) Down5(); return;
    }
    if (hand.Grain >= 0)
    {
        if (held is null && (!hand.Still || tap) && soft.PieceOf(hand.Grain) >= 0)
        {
            if (Flow6() && soft.PieceOf(hand.Grain) == soft.NailedPiece)
            {
                hand.Grain = -1; if (tap) Travel7(Deer5); return;
            }
            bool fromDeer = InDeer() && hand.Grain == loin && !MeatFlank.On; if (tap && !fromDeer) { int one = hand.Grain; hand.Grain = -1; hand7 = hand; if (Flow6() && seenAt != Deer5) { asked7 = one; sound?.Button(); return; } StartTurning(hand, one); chat.Tell(MeatChat.About.Turned, tick); return; }
            if (fromDeer) soft.Unnail(); if (!soft.GrabMiddle(hand.Grain, transport: true)) return;
            int piece = soft.PieceOf(hand.Grain); float low;
            if (soft.Carrying)
            {
                var by = limbs6 || racks6 ? Quaternion.Conjugate(scene.Kitchen!.LoinSet.Turn) : Quaternion.Identity;
                laying = limbs6 || racks6 ? (0, by) : null;
                limbs6 = racks6 = false;
                var (least, most6) = soft.BoundsOf(piece, by, soft.Hand);
                lying = -least.Y; low = soft.Hand.Y - lying;
                layOff = new((least.X + most6.X) * .5f, (least.Z + most6.Z) * .5f);
                lay6 = new((most6.X - least.X) * .5f, (most6.Z - least.Z) * .5f);
                big6 = Math.Max(lay6.X, lay6.Y) > MeatDish.Level;
            }
            else
            {
                low = float.MaxValue; foreach (int i in volume.Some(3)) if (volume.Inside[i] && soft.PieceOf(i) == piece) low = Math.Min(low, soft.At(i).Y);
                low = GripLow7(piece, low); lying = 0; { Vector2 lo6 = new(9), hi6 = new(-9); foreach (int i in volume.Some(7)) if (volume.Inside[i] && soft.PieceOf(i) == piece) { var q6 = soft.At(i); lo6 = Vector2.Min(lo6, new(q6.X, q6.Z)); hi6 = Vector2.Max(hi6, new(q6.X, q6.Z)); } big6 = limbs6 || racks6 || Math.Max(hi6.X - lo6.X, hi6.Y - lo6.Y) > MeatDish.Level * 2.1f; }
                lay6 = new(.054f, .077f); if (limbs6 || racks6)
                {
                    // The leg is laid down on its inner side, the hoof beyond the edge of the rock.
                    var along = Vector3.Normalize(limbs6 ? new Vector3(-1, 0, -.16f) : new(-.16f, 0, 1)); /* ribs lie on their meat, so that one sees every bone and the gaps between them, and run across the picture */ var above = limbs6 ? Vector3.UnitY : -Vector3.UnitY; limbs6 = racks6 = false; var target = MeatKitchen.Turned(along, above, Vector3.Cross(along, above)); var by = Quaternion.Normalize(target * Quaternion.Conjugate(scene.Kitchen!.LoinSet.Turn)); laying = (0, by); Vector3 least = new(9), most5 = new(-9); foreach (int i in volume.Some(7)) if (volume.Inside[i] && soft.PieceOf(i) == piece) { var turned = Vector3.Transform(soft.At(i) - soft.Hand, by); least = Vector3.Min(least, turned); most5 = Vector3.Max(most5, turned); } lying = -least.Y; layOff = new((least.X + most5.X) / 2, (least.Z + most5.Z) / 2); lay6 = new((most5.X - least.X) / 2, (most5.Z - least.Z) / 2);
                }
                if (fromDeer)
                {
                    // Out of the deer it is turned in the hand until the side with the ribs is below.
                    var by = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, .12f) * Quaternion.Conjugate(scene.Kitchen!.LoinSet.Turn)); laying = (0, by); Vector3 least = new(9), most5 = new(-9); foreach (int i in volume.Some(7)) if (volume.Inside[i] && soft.PieceOf(i) == piece) { var turned = Vector3.Transform(soft.At(i) - soft.Hand, by); least = Vector3.Min(least, turned); most5 = Vector3.Max(most5, turned); } lying = -least.Y; layOff = new((least.X + most5.X) / 2, (least.Z + most5.Z) / 2);
                }
            }
            span6 = soft.Carrying ? lay6 * 2 : Size6(piece, laying?.By ?? Quaternion.Identity);
            if (pole7 != null && span6 == default && soft.HasBone(piece) && soft.UsedSaw)
            {
                var box7 = soft.BoundsOf(piece, Quaternion.Identity, soft.Hand);
                var reach7 = new Vector2(box7.High.X - box7.Low.X, box7.High.Z - box7.Low.Z);
                if (TooWide6(Grate, reach7)) span6 = reach7;
            }
            crowd6 = -999;
            var grip = Screen(soft.Hand) - hand.Began; if (grip.Length() > .10f || fromDeer) grip = default; hand.Holding = true; fresh7 = seenAt == Deer5 || laying is not null; held = (hand.Grain, soft.Hand, grip, soft.Hand.Y - low, soft.Hand, 0); if (seenAt is not Work5 || fromDeer) Go5(Work5); sound?.PickMeat();
            if (tap) { dropped = Rest5(hand.Grain, new Vector2(-.160f, .034f) - layOff, MeatKitchen.HuntLay.Middle, MeatKitchen.HuntLay.Half, scene.BoardTop, lying + .003f); held = held.Value with { Settling = 1 }; spot = Rock; hand.Grain = -1; return; }
        }
        if (!done) return; int grain = hand.Grain; hand.Grain = -1; if (held is not { } h) return;
        if (Flow6() && lifted && (fresh7 ? ByDish5(at) : ToDish7(at)))
        {
            Serve7(grain); return;
        }
        bool poleDrop7 = lifted && WantsPole7(at);
        if (Flow6() && lifted && (poleDrop7 || LaidFlat7()))
        {
            if (pole7 != null && poleDrop7)
            {
                var axis = pole7.Centre;
                var left = Screen(axis - Vector3.UnitX * MeatPole.Post);
                var along = Screen(axis + Vector3.UnitX * MeatPole.Post) - left;
                float want = (2 * Vector2.Dot(at - left, along) / Math.Max(1e-6f, along.LengthSquared()) - 1) * MeatPole.Post;
                if (Mount7(grain, false, false, want))
                { hand.Holding = false; return; }
                dropped = Rest5(grain, new(h.From.X, h.From.Z), MeatKitchen.HuntLay.Middle, MeatKitchen.HuntLay.Half,
                    scene.BoardTop, (lying > 0 ? lying : h.Lift) + .003f);
                spot = Rock; held = h with { Settling = 1 }; return;
            }
            // Over the rock it is simply let go of: it falls, lies as it comes down and pushes aside what is in its way.
            var meant7 = Goal5(grain, at, h.Off, h.Lift, true); /* a quick hand is ahead of the meat: then it goes on to where it was let go */ if (spot == Rock && !soft.Carrying && Vector2.Distance(new(meant7.X, meant7.Z), new(h.At.X, h.At.Z)) < .040f && MathF.Abs(h.At.X) < soft.BoardHalf.X - .05f && MathF.Abs(h.At.Z) < soft.BoardHalf.Y - .04f && !scene.Dish!.Over(h.At, .03f)) { soft.Release(); if (Flow6()) soft.ClearUnder(h.Grain); held = null; hand.Holding = false; laid = h.Grain; laying = null; lying = 0; Laid(h.At, false, false); return; }
            dropped = meant7;
            held = h with { Settling = 1 };
            return;
        }
        dropped = lifted ? Goal5(grain, at, h.Off, h.Lift, true) : Rest5(grain, new(h.From.X, h.From.Z), MeatKitchen.HuntLay.Middle, MeatKitchen.HuntLay.Half, scene.BoardTop, (lying > 0 ? lying : h.Lift) + .003f); held = h with { Settling = 1 }; return;
    }
    if (hand.Looking && done) { hand.Looking = false; if (tap && Drawn6()) { if (plan6 is not null) { plan6 = null; Forget6(); return; } if (seenAt == Deer5 && AtKnife5(at)) { if (Flow6()) { sure6 = !sure6; sound?.Button(); } else told6 = tick; return; } if (cleared6 || closed7) return; } if (tap) { if (armed) armed = false; Closer5(at); } }
}
// A press on bare meat of the deer, or beside it, as far as the loin reaches.
bool Near5(Vector2 at) { if (MeatFlank.On) return OnSide6(at); var k = scene.Kitchen!; var set = k.LoinSet; var (eye, way) = scene.Ray(at); float s = Vector3.Dot(set.To - eye, face) / Math.Min(-.01f, Vector3.Dot(way, face)); var p = k.OnLoin(eye + way * s); return p.X is > -.085f and < .085f && p.Y is > -.135f and < .060f; }
// A press looks closer at what is there; a press on nothing steps back.
void Closer5(Vector2 at)
{
    if (seenAt == Pole5) { Go5(Work5); return; }
    if (seenAt == Work5 && Flow6() && ByDish5(at)) { Go5(Dish5); return; }
    if (seenAt == All5) { if (ByDeer5(at)) { if (Flow6() && InDeer()) Travel7(Deer5); else Go5(Deer5); if (Flow6() && InDeer()) chat.Tell(MeatChat.About.Look, tick); } else if (ByRock5(at) || ByDish5(at) || Fireside5(at)) Go5(Work5); return; }
    if (seenAt == Deer5) { if (!Near5(at)) Go5(All5); return; }
    int to = ByDish5(at) ? Dish5 : Fireside5(at) ? Fire5 : seenAt == Work5 && ByDeer5(at) && !ByRock5(at) ? InDeer() ? Deer5 : soft.ReleasedBody ? Work5 : All5 : seenAt != Work5 ? Work5 : ByRock5(at) ? Work5 : All5; if (Drawn6() && seenAt == Work5 && ByRock5(at) && Lumps().Any(l => (!Flow6() || Out5(soft.PieceOf(l.Grain)) && !OnPlate(l.Grain)) && Inner2(l) is var m && MathF.Abs(m.X) < soft.BoardHalf.X && MathF.Abs(m.Y) < soft.BoardHalf.Y && l.High > scene.BoardTop)) { OverRock(false); before = null; shown = null; seenAt = Rock5; return; } if (to == seenAt) { if (to != Work5) Go5(Work5); return; }
    if (to == Dish5 && Food5(p => scene.Dish!.Over(p)) || to == Fire5 && Food5(p => scene.Fire!.OnNet(p))) chat.Tell(MeatChat.About.Close, tick); if (Flow6() && to == Deer5) Travel7(to); else Go5(to);
}
bool Fireside5(Vector2 at) { var f = scene.Fire!; if (ByGrate(at)) return true; var p = Level(at, f.Ground + .05f); return Vector2.Distance(new(p.X, p.Z), f.NetMiddle) < .42f && !ByRock5(at); } // out to the far side of the stones round it
bool Food5(Func<Vector3, bool> there) { foreach (int i in volume.Some(37)) if (volume.Inside[i] && soft.PieceOf(i) >= 0 && there(soft.At(i))) return true; return false; }
// The broadcast is over and whoever watched has said goodbye: what was made stays to be seen, and a press begins with a new deer.
int RevealAt7() => platterShot7 ? PullFrames7 + HoldFrames7 : 24;
bool Ended() => done7 ? ending >= RevealAt7() : ending >= 520 && !Chosen;
void FinishPress7(Vector2 at)
{
    if (!done7)
    {
        if (Ended() && MeatWords.Inside(MeatWords.AgainAt, at)) { sound?.Button(); Next = MeatStage.Home; leaving = true; }
        return;
    }
    if (!Ended())
    {
        if (glide != null) Arrive7();
        ending = RevealAt7();
        return; // consume this press, including one over a future button
    }
    foreach (var (key, _, box) in MeatWords.FinishKeys(reviewAt7 >= 0))
    {
        if (!MeatWords.Inside(box, at)) continue;
        switch (key)
        {
            case MeatWords.FinishKey.Continue: Onward7(); break;
            case MeatWords.FinishKey.Photo: snap7 = true; break;
            case MeatWords.FinishKey.Review: sound?.Button(); reviewAt7 = reviewAt7 < 0 ? tick : -1; break;
            case MeatWords.FinishKey.Album: sound?.Button(); MeatAlbum.Open(); break;
            case MeatWords.FinishKey.Restart: sound?.Button(); Next = MeatStage.Home; leaving = true; break;
        }
        return;
    }
}
// The deer is still there: whoever called a plate done may go on with it.
void Onward7() { scene.Smoke.ClearPlateSteam(); reviewAt7 = -1; platterShot7 = false; scene.Kitchen!.Portrait = null; ending = -1; done7 = false; offer7 = false; sound?.Button(); Go5(Work5); }
void End5() { if (rip6 is { } r6) Peeled6(r6.From); up5 = false; if (run6 is not null) sawing6 = null; Forget6(); if (run6 is not null) { movingSaw6 = null; Lift6(); shallow6 = false; run6 = null; } plan6 = null; trace6 = null; lesson6 = null; ready5 = false; line = null; sheet5 = null; if (armed) { armed = false; before = null; line = null; } ending = 0; Go5(Flow6() || Food5(p => scene.Dish!.Over(p)) ? Dish5 : Food5(p => MathF.Abs(p.X) < soft.BoardHalf.X && p.Y > scene.BoardTop - .01f && MathF.Abs(p.Z) < soft.BoardHalf.Y) ? Rock5 : Deer5); chat.Write(MeatChat.About.End, tick); }
// Hunt has no spit. Use the same sample as the fire check, including sleeping pieces.
void Recover6(Hand hand)
{
    if (soft.Dropping || held is not null || soft.Holding || hand.Holding || hand.Lining || hand.Cutting ||
        tug6 is not null || turning is not null || chop is not null || run6 is not null || solving6 is not null) return;
    var fire = scene.Fire!;
    foreach (var (piece, sample) in locations6)
    {
        if (piece == soft.NailedPiece || soft.IsServed(piece) || pole7?.On(piece) != null || !soft.Trimming(piece) && sample.Many * 29 * volume.H * volume.H * volume.H * 1.06e6 < 2) continue;
        if (ready5 && onBoard6 is { } board && board.Chosen[sample.Grain]) continue;
        var at = sample.At / sample.Many;
        // A loose chip can go to sleep against the hanging side before it reaches the stone.
        bool stranded7 = at.Z < -.305f && at.Y > scene.BoardTop + .035f && soft.Trimming(piece) &&
            !soft.Solid(piece) && soft.Asleep(soft.CellOf(sample.Grain));
        if (at.X < -1 || !stranded7 && (at.Y >= fire.Ground + .032f || fire.OnNet(at) ||
            at.Y >= scene.Dish!.Floor - .012f && scene.Dish.Over(at))) continue;
        var to = Rest5(sample.Grain, new(-.160f, .034f), MeatKitchen.HuntLay.Middle, MeatKitchen.HuntLay.Half, scene.BoardTop, .003f);
        soft.Put(piece, Quaternion.Identity, new(to.X, to.Z), to.Y);
        break;
    }
}
void HuntStep(Hand hand)
{
    playing = hand; Hear(); Half6(); Plated7();
    if (soft.Placing) soft.PlateStep(scene);
    if (pole7 != null && ending < 0) foreach (var load in pole7.Loads)
        if (!load.Ready && load.Card.Core >= MeatGauge.Ready) { load.Ready = true; chat.Tell(MeatChat.About.RoastReady, tick); }
    if (bow6 && (!Rack6() || HideStage6()) && run6 is null) bow6 = false; var hide = scene.Skin!; var k = scene.Kitchen!;
    if (ending >= 0) { if (++ending == 170) { chat.Write(MeatChat.About.End, tick); } if (ending == 230 && !done7) Go5(All5); if (ending == 330) chat.Write(MeatChat.About.End, tick); if (ending == 520 && Chosen && !done7) ToStages(); }
    if (!Flow6() && hand.Still && tick - hand.BeganAt >= 24 && !hand.Spent && hand.Grain >= 0) { hand.Still = false; HuntTouch(hand, PointerEventKind.Move, PointerButton.Primary, hand.Last); }
    if (chop is { } c) chop = Fall(c);
    if (Flow6() && held is null) soft.SlipOut();
    if (snap7) Snap7();
    if (soft.DropStep()) { sound?.Rock(); Feel(.7f); if (ending < 0) Go5(Work5); }
    Solve6(); if (run6 is not null) Run6(); StepShin6();
    if (tick % 12 == 0 && scene.Fire is { } pit7) scene.Pelts?.Grill(scene.Heat, p => pit7.OnNet(p, .06f));
    if (taken6)
    {
        taken6 = false; if (held is null && hand.Grain >= 0) HuntTouch(hand, PointerEventKind.Move, PointerButton.Primary, hand.Last);
        if (flick6) { flick6 = false; HuntTouch(hand, PointerEventKind.Up, PointerButton.Primary, hand.Last); }
    }
    if (tug6 is not null) Tug6(hand); else if (!taken6) flick6 = false;
    if (fold6 is { } f6)
    {
        // Laid back over the hide on the side it was drawn to, its white side out.
        var over = f6.From - f6.Root; over -= face * Vector3.Dot(over, face); var to = f6.Root + (over.Length() > 1e-4f ? Vector3.Normalize(over) * Math.Min(over.Length(), .085f) : default); var set6 = scene.Kitchen!.LoinSet; var q6 = Vector3.Transform(to - set6.To, Quaternion.Conjugate(set6.Turn)) + set6.From; to -= Vector3.Transform(MeatFlank.Inward(q6), set6.Turn) * .016f;
        hide.MoveHand(Vector3.Lerp(f6.From, to, Smooth(Math.Min(1, f6.Tick / 24f)))); fold6 = (f6.Tick + 1, f6.From, f6.Root); if (f6.Tick >= 34) { fold6 = null; if (hide.Loose) { hide.Whole(); stow = (0, hide.Hand); } else hide.Lay6(); }
    }
    if (rip6 is { } r6)
    {
        // It goes on the way it was drawn, and a little out of the picture's plane.
        if (tick % 12 == 0) hide.Dress(scene.Heat);
        var go6 = Vector3.Normalize(r6.Off); float far6 = Math.Min(.30f, r6.Off.Length() + .011f); var next6 = go6 * far6;
        var to6 = Outside6(r6.From + next6 + face * .02f, .062f); var step6 = (to6 - hideAt) * .30f; const float most6 = .85f / 60; if (step6.Length() > most6) step6 *= most6 / step6.Length();
        hideAt += step6; hide.MoveHand(hideAt); soft.Braced = true; int free6b = hide.Free; if (r6.Tick % 6 == 0 && free6b > r6.Free) { sound?.Peel(.55f); Feel(.25f); }
        rip6 = r6 with { Off = next6, Tick = r6.Tick + 1, Free = free6b }; if (hide.Ripped && r6.Tick > 8 || r6.Tick > (MeatFlank.Head ? 170 : 110)) Peeled6(r6.From);
    }
    if (Flow6() && HideStage6() && hand.Peeling && rip6 is null && Wide6(hand.Last, hand.Began) > .012f && tick - hand.BeganAt >= 7 /* two fingers may still be coming */ && hide.Run())
    {
        // One short pull is all it takes: from there the hide comes off by itself, the way the finger went.
        var went7 = Plane5(hand.Last, hand.From) - Plane5(hand.Began, hand.From); rip6 = (hand.From, went7.Length() > .001f ? Vector3.Normalize(went7) * Math.Max(.010f, went7.Length()) : face * .02f, 0, 0);
        hand.Peeling = false; hand.Spent = true; press6 = null; Feel(.4f);
    }
    if (InDeer() && hand.Peeling && (!MeatFlank.On || HideStage6() || peel6 == soft.PieceOf(loin)))
    {
        // Drawn across the picture under the finger, and away from the body, the further the more.
        if (tick % 12 == 0) hide.Dress(scene.Heat); scene.Camera(); if (HideStage6()) hand.Grip *= .90f; /* the edge comes to the finger */ var to = Plane5(hand.Last + hand.Grip, hand.From); var off = to - hand.From; float far = off.Length(); if (far > .26f) off *= .26f / far; to = hand.From + off + face * Math.Min(.075f, .012f + far * .60f); if (HideStage6()) to = Outside6(to, Right6() ? .062f : .034f); var step = (to - hideAt) * .18f; float most = .55f / 60; if (step.Length() > most) step *= most / step.Length(); hideAt += step; hide.MoveHand(hideAt); soft.Braced = true;
        if (tick % 9 == 0) { int free = hide.Free; if (free > bared + 2) { sound?.Peel(.15f + (free - bared) * .012f); Feel(.12f); } bared = free; }
    }
    else if (InDeer() && !MeatFlank.On && stow is { } laid)
    {
        // Off the deer it goes to the ground beside its head.
        float t = Math.Min(1, laid.Tick / 80f), u = Smooth(t); var end = k.HuntAt + new Vector3(-.20f, .080f, -.02f); var over = Vector3.Lerp(laid.From, end, .45f) + new Vector3(-.05f, .10f, .20f); hide.Haul(Vector3.Lerp(Vector3.Lerp(laid.From, over, u), Vector3.Lerp(over, end, u), u) - hide.Hand); stow = laid with { Tick = laid.Tick + 1 }; if (laid.Tick > 84) { hide.Release(); stow = null; }
    }
    else Skinning(hand);
    if (rounding >= 0)
    {
        // The knife goes round the loin once: down along the spine, below it, and up along the ribs.
        const int all = 84; float t = Smooth(Math.Clamp(rounding / (float)all, 0, 1)); Vector3 tip = k.Rim(t), next = k.Rim(Math.Min(1, t + .03f)), along = Vector3.Normalize(next - k.Rim(Math.Max(0, t - .03f))); var out5 = Vector3.Normalize(face * .85f + new Vector3(.45f, -.20f, 0)); flat = (tip + out5 * .15f, tip - face * .012f, Vector3.Normalize(-along)); if (rounding % 16 == 0) { sound?.Slice(); Feel(.35f); }
        if (++rounding > all) { rounding = -1; flat = null; armed = false; freed = true; spread = 12; sound?.Rock(); Feel(1); chat.Tell(MeatChat.About.Loose, tick); }
    }
    if (blade6 is { } b6 && rounding < 0) { flat = (b6.A, b6.B, b6.Way); } if (spread > 0) { spread--; if (InDeer()) { soft.Nail(loin, Quaternion.Identity, default, face * .0011f - new Vector3(0, .0004f, 0)); scene.Refresh(all: true); } }
    if (held is { } h)
    {
        if (!soft.Holding) { held = null; hand.Holding = false; laying = null; lying = 0; }
        else
        {
            int duration = LayFrames7();
            bool serving = soft.ServingNow;
            bool quick = Flow6() && h.Settling > 0;
            if (laying is { } l)
            {
                float u = Math.Min(1, (l.Tick + (serving ? 1 : 0)) / (float)duration);
                soft.TurnHand(Quaternion.Slerp(Quaternion.Identity, l.By, Smooth(u)));
                int advance = quick && !soft.Carrying ? 3 : 1;
                if (l.Tick <= duration) laying = (l.Tick == duration ? duration + 1 : Math.Min(duration, l.Tick + advance), l.By);
            }
            if (serving)
            {
                float t = Math.Min(1, h.Settling / (float)duration);
                h.At = Vector3.Lerp(h.From, dropped, Smooth(t)) + Vector3.UnitY * (.50f * t * (1 - t));
            }
            else
            {
                float lift = lying > 0 ? lying : h.Lift;
                var goal = h.Settling > 0 ? dropped : Goal5(h.Grain, hand.Last, h.Off, h.Lift, false);
                if (h.Settling > 0 && laying is { } rotate && rotate.Tick < duration) goal.Y += .10f;
                float off = Vector2.Distance(new(goal.X, goal.Z), new(h.At.X, h.At.Z));
                if (off > .05f) goal.Y = Math.Max(goal.Y, scene.BoardTop + lift + .035f);
                var step = (goal - h.At) * (quick ? .40f : Flow6() ? .24f : .16f);
                float most = (quick ? 4.8f : Flow6() ? 1.8f : 1.1f) / 60;
                if (step.Length() > most) step *= most / step.Length();
                h.At += step;
            }
            soft.MoveHand(h.At);
            if (serving ? h.Settling >= duration : h.Settling > 0 && (laying == null || laying.Value.Tick > duration) &&
                (Vector3.Distance(dropped, h.At) < .004f && h.Settling > (quick ? 6 : 10) || h.Settling > (quick ? 48 : 170)))
            {
                soft.Release(); if (Flow6()) soft.ClearUnder(h.Grain); held = null; hand.Holding = false; laid = h.Grain; laying = null; lying = 0; lying6 = null;
                bool dish = OnPlate(h.Grain); Laid(h.At, dish, false);
                if (dish) { chat.Tell(MeatChat.About.Dished, tick); if (!serving) Go5(Dish5); Plated7(); }
                else if (scene.Fire!.OnNet(h.At, .02f)) { chat.Tell(MeatChat.About.Fire, tick); laidAt = tick; }
            }
            else held = h with { Settling = h.Settling > 0 ? h.Settling + 1 : 0 };
        }
    }
    if (tick % 15 == 0)
    {
        locations6.Clear();
        if (pole7 is not { Occupied: true } || soft.Pieces.Count != pole7.Loads.Count)
        foreach (int i in volume.Some(29)) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var p)
        {
            var s = locations6.GetValueOrDefault(p);
            locations6[p] = (s.At + soft.At(i), s.Many + 1, i);
        }
        if (Flow6()) Recover6(hand);
        var m = scene.Fire!.Middle; aside = [.. locations6.Where(s => Vector2.Distance(new(s.Value.At.X / s.Value.Many, s.Value.At.Z / s.Value.Many), m) > .25f).Select(s => s.Key)];
        int now = InDeer() ? scene.Skin!.Stuck(soft.NailedPiece) : 0; if (now < stuckWas - 6 && now > 0 && hand.Peeling) chat.Tell(MeatChat.About.Peeling, tick); if (now == 0 && stuckWas > 0) chat.Tell(MeatChat.About.Bare, tick); if (!hand.Peeling || now < stuckWas - 6 || now == 0) stuckWas = now;
        foreach (var g in gauge!.Lumps) if (soft.PieceOf(g.Anchor) == g.Piece) { if (g.Core > 40 && browned.Add(g.Anchor)) chat.Tell(MeatChat.About.Browned, tick); if (g.Black > .15f && blackened.Add(g.Anchor)) chat.Tell(MeatChat.About.Burnt, tick); }
    }
    if (laidAt > 0 && tick - laidAt == 60 * 9 && seenAt != Fire5) chat.Tell(MeatChat.About.Nearer, tick); chat.Step(tick); Atop6();
    if (Flow6() && glide is { } flight)
    {
        int duration = flightLength7;
        float frame = flight.At + 1;
        if (frame >= duration) Arrive7();
        else
        {
            float left7 = 1 - frame / duration, t = 1 - left7 * left7;
            ProjectFlight7(platterShot7 ? Smooth(frame / duration) : t);
            if (!platterShot7) ClearEye7();
            glide = flight with { At = frame };
        }
    }
    else if (glide is { } gone) { float at = soft.Dropping ? Math.Min(1, soft.FallTick / 28f) : gone.At + 1 / Math.Max(75 + 40 * Math.Max(0, Vector3.Distance(glideTo.Target, gone.From.Target) - .5f), Math.Max(100 * MathF.Abs(glideTo.Pitch - gone.From.Pitch), 94 * MathF.Abs(glideTo.Yaw - gone.From.Yaw)) /* below 60 degrees a second at its quickest */), t = Smooth(at); scene.Yaw = float.Lerp(gone.From.Yaw, glideTo.Yaw, t); scene.Pitch = float.Lerp(gone.From.Pitch, glideTo.Pitch, t); scene.Distance = float.Lerp(gone.From.Distance, glideTo.Distance, t); scene.Target = Vector3.Lerp(gone.From.Target, glideTo.Target, t); glide = at >= 1 ? null : gone with { At = at }; }
}
void ProjectFlight7(float t)
{
    var from = glide!.Value.From;
    scene.Yaw = float.Lerp(from.Yaw, glideTo.Yaw, t);
    scene.Pitch = float.Lerp(from.Pitch, glideTo.Pitch, t);
    scene.Distance = float.Lerp(from.Distance, glideTo.Distance, t);
    scene.Target = Vector3.Lerp(from.Target, glideTo.Target, t);
}
void Arrive7()
{
    // Match the last frame of the original flight, including an interrupted zoom.
    ProjectFlight7(1);
    glide = null;
    scene.Camera();
}
// The place below the finger on the upright sheet through a point, turned the way the loin looks.
Vector3 Plane5(Vector2 at, Vector3 through) { var (eye, way) = scene.Ray(at); return eye + way * (Vector3.Dot(through - eye, face) / Math.Min(-.05f, Vector3.Dot(way, face))); }
UiLayer? Timers7()
{
    // Told anew six times a second, and at once where the view or the buttons change.
    var now7 = (scene.Camera().ViewProjection, seenAt, asked7, plan6 is null, up5, Done7().Count); if (timers7 is { } had7 && tick - had7.Tick is >= 0 and < 10 && had7.Key == now7) return had7.Layer; var made7 = Timers8(); timers7 = (tick, now7, made7); return made7;
}
UiLayer? Timers8()
{
    timersAt7 = []; var cards = Cards(); if (cards.Count == 0) return null; bool there = seenAt is Fire5 or Work5 or All5 or Pole5; var fire = scene.Fire!; var way = Vector3.Normalize(scene.Target - scene.Eye);
    for (int n = 0; n < cards.Count; n++)
    {
        var c = cards[n]; bool onPole = c.OnPole; bool seen = c.Where.X is > .02f and < .98f && c.Where.Y is > .02f and < .98f && Vector3.Dot((onPole ? pole7!.Centre : new Vector3(fire.NetMiddle.X, fire.Top, fire.NetMiddle.Y)) - scene.Eye, way) > 0;
        if (onPole && seenAt == Pole5 && !seen) { cards.RemoveAt(n--); continue; }
        if (!there || !seen) cards[n] = c with { Where = new(.93f, .82f), Bar = false, State = (onPole ? "竿の肉　" : "網の肉　") + c.State }; else if (cards.Count <= 3) cards[n] = c with { Bar = true };
    }
    if (cards.Count == 0) return null;
    // Far from the fire the most pressing two are enough.
    if (!there && cards.Count > 2) cards = [.. cards.OrderByDescending(c => c.Mood).ThenByDescending(c => c.At).Take(2)];
    var keep = new List<UiBounds> { new(48, 44, 196, 60), new(48, 850, 460, 150), new(600, 955, 720, 80) }; keep.AddRange(Stop7().Select(b => b.At)); keep.AddRange(Route7().Select(b => b.At)); keep.AddRange(Spin7().Select(b => b.At)); keep.AddRange(Camera7().Select(b => b.At)); if (LayName() is not null) keep.Add(LayAt);
    keep.AddRange(Sides6().Select(b => b.At)); keep.AddRange(Choices6().Select(b => b.At)); keep.AddRange(Asked7().Select(b => b.At)); keep.AddRange(Done7().Select(b => b.At)); timersAt7 = [.. cards]; return words.Labels(cards, keep);
}
UiLayer? HuntOverlay()
{
    if (Ended()) return words.Over(pointed, done7, verdict7, reviewAt7 < 0 ? -1 : tick - reviewAt7);
    if (done7) return null;
    var all = new List<UiLayer> { words.Air(chat.Lines) }; void Lit(int grain) { if (grain >= 0 && soft.PieceOf(grain) >= 0 && Shape(grain).Outline is { Length: > 5 } edge) all.Add(words.Shine(edge, true, .9f, 3)); }
    if (ending < 0 && playing is { } own)
    {
        // With the knife in the hand the edge of the loin shines, and a finger's way across it is shown until one has cut.
        if (MeatFlank.On && seenAt == Deer5) { } else if (seenAt == Deer5 && armed && rounding < 0) { var k = scene.Kitchen!; all.Add(words.Shine([.. Enumerable.Range(0, 61).Select(n => Screen(k.Rim(n / 60f)))], true, .55f + .35f * MathF.Sin(tick * .09f), 4)); if (own.Lining && !own.Still) all.Add(words.Cut(own.Began, own.Last, [], [])); else if (tick - taken > 80) { float t = (tick - taken) / 60f % 2.4f; Vector2 a = Screen(k.Rim(0)), b = Screen(k.Rim(.34f)); if (t < 1.9f) all.Add(words.Dot(Vector2.Lerp(a, b, Smooth((t - .3f) / 1.1f)), t is > .15f and < 1.6f)); } }
        else if ((own.Lining || ready5) && line is { } l) all.Add(words.Cut(ready5 ? Seen(l.At(0)) : own.Began, ready5 ? Seen(l.At(l.Length)) : own.Last, Skins(l) ? [(Seen(l.At(0)), Seen(l.At(l.Length)))] : [.. l.Parts.Select(p => (Seen(l.At(p.From)), Seen(l.At(p.To))))], []));
        if (Drawn6())
        {
            if (seenAt == Deer5)
            {
                if (Rack6() && run6 is null && !HideStage6()) all.Add(words.Tool(bow6 ? SawBox6() : KnifeBox6(), bow6));
                if (shin6 is { } sp6) all.Add(words.Shine(Band6(sp6.Leg, sp6.S), false, 1, 5)); else if (shinHand6 is { } sh6 && scene.Kitchen!.Lip(sh6.Leg) is null) all.Add(words.Shine(Band6(sh6.Leg, sh6.Least), false, 1, 5));
                for (int leg6 = 0; leg6 < scene.Kitchen!.LegCount; leg6++) if (!soft.FootOff(leg6) && !soft.FootGone(leg6) && scene.Kitchen.Lip(leg6) is { } lip6s) all.Add(words.Shine(Band6(leg6, lip6s), false, .72f + .28f * MathF.Sin(tick * .09f), 5));
                foreach (var w in free6) all.Add(words.Shine([.. w.Select(Screen)], true, .35f + .20f * MathF.Sin(tick * .07f), 3)); // what is cut loose and still hangs there
                if (trace6 is { Count: > 1 } drawing) all.Add(words.Shine([.. Even6(drawing, .012f)], false, 1, 5)); else if (plan6 is { } p) all.Add(words.Shine(Line6b(), p.Closed, 1, 5));
                if (lesson6 is { } l6 && trace6 is null && plan6 is null && !own.Peeling && tug6 is null && run6 is null && glide is null)
                {
                    if (Flow6())
                    {
                        if (!hideRing6 && l6.Hide && handle6 >= 0)
                        {
                            // The edge that would be taken shines: the one under the pointer, else the one with the ring.
                            var lit = edge6;
                            if (!finger && scene.Skin!.Nearest(p => Wide6(pointed, Screen(p)), scene.Eye) is { } by && by.Far < .060f)
                            {
                                if (lit6 != by.Point) (lit6, near6) = (by.Point, scene.Skin.Along(by.Point, .110f));
                                lit = near6;
                            }
                            if (lit.Length > 1) all.Add(words.Shine([.. lit.Select(Screen)], false, .72f + .28f * MathF.Sin(tick * .09f), 5));
                            all.Add(words.Grip(Screen(l6.From), Screen(l6.To) - Screen(l6.From), 2.4f));
                        }
                        else if (!hideRing6 && !l6.Hide && Ring6(l6.From) is { } gripAt)
                        {
                            // What is loose shines all along its cut, and the ring shows the way the hand goes.
                            foreach (var part in raised6)
                                if (part.Rim.Length > 1 && soft.PieceOf(part.Grain) >= 0)
                                    all.Add(words.Shine([.. part.Rim.Select(p => Screen(p + (part.Tab is not null ? part.Shift : MeatScene.Lift(part.Leg))))], part.Round, .72f + .28f * MathF.Sin(tick * .09f), 5));
                            all.Add(words.Grip(gripAt + Drift6(), new(.05f, .007f), 2.4f));
                        }
                    }
                    else
                    {
                        float t = tick / 60f % 2.4f;
                        if (t < 1.9f) all.Add(words.Dot(Vector2.Lerp(Screen(l6.From), Screen(l6.To), Smooth((t - .3f) / 1.1f)), t is > .15f and < 1.6f));
                    }
                }
                else if (!Flow6() && (knew6 & 1) == 0 && trace6 is null && plan6 is null && glide is null) { float t = tick / 60f % 3.2f, a = MathF.Tau * Smooth((t - .4f) / 1.9f) - 1.6f; if (t < 2.7f) all.Add(words.Dot(Screen(scene.Kitchen!.LoinSet.To) + new Vector2(MathF.Cos(a) * .030f, MathF.Sin(a) * .055f), t is > .2f and < 2.4f)); }
            }
            if (forecast6 is { Parts.Count: 0, Joined: { } joint } && solving6 is null && trace6 is null)
                all.Add(Flow6() ? words.Joined(Screen(joint)) : words.Dot(Screen(joint), true));
            var can = Choices6(); can.AddRange(Asked7()); can.AddRange(Done7());
            if (seenAt == Dish5 && !up5 && !knot7 && asked7 >= 0 && soft.IsServed(soft.PieceOf(asked7)))
                soft.DrawPlate(soft.PieceOf(asked7), scene, words, all, Screen);
            else if (asked7 >= 0 && turning is null && soft.PieceOf(asked7) >= 0 && pole7?.On(soft.PieceOf(asked7)) == null) Lit(asked7);
            if (can.Count > 0) all.Add(words.Confirm([.. can.Select(c => (c.Text, c.At))], pointed)); if (Flow6() && (seenAt is Deer5 or Dish5 || up5 || ready5 || chop is not null) || held is not null || tick % 10 == 0 || hint6.Tick > tick) hint6 = (tick, Hint6()); if (hint6.Text is { } say6) all.Add(Flow6() ? words.HuntHint(say6) : words.Hint(say6));
            if (Flow6() && !up5 && seenAt is Work5 or Rock5 && held is null && hint6.Text is { } names5 && names5.Contains("包丁"))
            {
                // The knife that is spoken of shines where it lies.
                var k5 = Lying(); var wide5 = new Vector2(16f / 9, 1); Vector2 a5 = Screen(k5.A) * wide5, b5 = Screen(k5.B) * wide5, d5 = Vector2.Normalize(b5 - a5), n5 = new(-d5.Y, d5.X); const float r5 = .022f;
                all.Add(words.Shine([.. Enumerable.Range(0, 24).Select(n => { var (sin, cos) = MathF.SinCos((n % 12) * MathF.PI / 11); return ((n < 12 ? b5 + d5 * r5 * sin + n5 * r5 * cos : a5 - d5 * r5 * sin - n5 * r5 * cos)) / wide5; })], true, .60f + .30f * MathF.Sin(tick * .09f), 3));
            }
        }
        // Who has not touched anything for a while sees without a word where something can be done: the place in the deer, the way the hide is drawn, the loin that hangs loose.
        if (!MeatFlank.On && !armed && held is null && !own.Peeling && glide is null && rounding < 0 && InDeer())
        {
            var k = scene.Kitchen!; float idle = (tick - own.BeganAt) / 60f; UiLayer Ring(float strong) => words.Shine([.. Enumerable.Range(0, 61).Select(n => Screen(k.Rim(n / 60f)))], true, strong, 3);
            if (freed) { if (seenAt == Deer5) Lit(loin); else all.Add(Ring(.7f)); }
            else if (idle > 7 && seenAt == All5) all.Add(Ring(.35f + .35f * MathF.Sin(tick * .07f)));
            else if (idle > 5 && seenAt == Deer5 && stuckWas > 0) { float t = idle % 2.6f; var (turn, from, to) = k.LoinSet; Vector2 On(float z) => Screen(to + Vector3.Transform(new Vector3(0, .012f, z - from.Z), turn)); if (t < 1.9f) all.Add(words.Dot(Vector2.Lerp(On(.0f), On(-.120f), Smooth((t - .3f) / 1.2f)), t is > .15f and < 1.7f)); }
        }
        if (held is { } h) { if (h.Settling == 0 || !MeatKitchen.Hunt) Lit(h.Grain); if (h.Settling == 0) { var f = scene.Fire!; var d = scene.Dish!; if (spot == Grate) all.Add(words.Shine(Corners(), true, 1, 5)); if (spot == Plate) all.Add(words.Shine([.. Enumerable.Range(0, 40).Select(n => Screen(d.RimPoint(n / 40f)))], true, 1, 5)); } } else if (own.Grain >= 0) Lit(own.Grain);
        if (Lesson() is { } show) { all.Add(words.Cut(Seen(show.From), Seen(show.To), [], [])); all.Add(words.Dot(Seen(show.To), (tick - taken) / 60f % 2.4f is > .15f and < 1.6f)); }
    }
    // What lies over the fire says how far it is and how long it still takes, also while one is busy at the deer.
    if (ending < 0 && Timers7() is { } timers) all.Insert(1, timers);
    if (ending < 0 && words.Buttons([.. Stop7(), .. Route7(), .. Spin7(), .. Camera7(), .. Sides6().Select(c => (c.Text, c.At)), .. LayName() is { } lay6b ? new[] { (lay6b, LayAt) } : []], pointed) is { } press) all.Add(press); return UiLayer.Compose([.. all]);
}
// All fingers come through here. Two of them on nothing move the map; whoever carries something is not disturbed by a second one.
void MapTouch(Hand hand, string finger, PointerEventKind kind, PointerButton button, Vector2 at)
{
    bool up = kind is PointerEventKind.Up or PointerEventKind.Cancel;
    if (kind == PointerEventKind.CancelAll)
    {
        fingers.Clear(); first = null; pinching = false; twist = null; drift = default;
        if (MeatKitchen.Hunt) HuntTouch(hand, kind, button, hand.Last); else FreeTouch(hand, kind, button, hand.Last); hand.Clear(); return;
    }
    // The right button of a mouse turns the view.
    if (button == PointerButton.Secondary && kind is PointerEventKind.Down or PointerEventKind.Up) { twist = kind == PointerEventKind.Down && (Mapped() || Roam6()) && first is null ? at : null; return; }
    if (twist is { } from && kind == PointerEventKind.Move) { if (Roam6()) Walk6((from.X - at.X) * 3.6f, (at.Y - from.Y) * 1.8f); else if (Mapped()) { glide = null; scene.Yaw -= (at.X - from.X) * 3.2f; scene.Pitch = Math.Clamp(scene.Pitch + (at.Y - from.Y) * 2, .30f, 1.40f); } twist = at; }
    if (kind == PointerEventKind.Down && button == PointerButton.Primary)
    {
        if (hand.Pending is { Released: not null }) { Say("", "前の操作が終わるまで待とう"); return; }
        if (fingers.ContainsKey(finger) || fingers.Count >= 2 || first is null && fingers.Count > 0) return;
        fingers[finger] = at; first ??= finger; drift = default;
    }
    if (kind == PointerEventKind.Move && fingers.TryGetValue(finger, out var was))
    {
        if (pinching && fingers.Count >= 2)
        {
            var other = fingers.First(f => f.Key != finger).Value; var full = new Vector2(16f / 9, 1); float wide = Vector2.Distance(was * full, other * full), now = Vector2.Distance(at * full, other * full); Vector2 m0 = (was + other) / 2, m1 = (at + other) / 2;
            if (Roam6()) { if (wide > .02f && now > .02f) Zoom6(wide / now, m0); Shift6(m0, m1); Vector2 a6 = (was - other) * full, b6 = (at - other) * full; float turned = MathF.IEEERemainder(MathF.Atan2(b6.Y, b6.X) - MathF.Atan2(a6.Y, a6.X), MathF.Tau); if (wide > .08f && MathF.Abs(turned) < .5f) Walk6(turned, 0); }
            else if (Mapped()) { if (wide > .02f && now > .02f) Nearer(wide / now, m0); var by = Level(m0, scene.Target.Y) - Level(m1, scene.Target.Y); scene.Target = Inside(scene.Target + by with { Y = 0 }); }
        }
        fingers[finger] = at;
    }
    // A second contact can only take over a gesture begun on bare ground.
    if (kind == PointerEventKind.Down && first != finger)
    {
        // Two fingers seldom land at once. What the first one had touched but not yet carried off stays where it was.
        if (fingers.Count == 2 && !pinching && !hand.Spent && !hand.Looking && (hand.Still || tick - hand.BeganAt < (Flow6() ? 7 : 12)) && before is null && !armed && !helping && !reading && !choosing && served is null) { if (MeatKitchen.Hunt) HuntTouch(hand, PointerEventKind.Cancel, button, hand.Last); else FreeTouch(hand, PointerEventKind.Cancel, button, hand.Last); hand.Looking = true; }
        if (fingers.Count == 2 && !pinching && (Mapped() || Roam6()) && hand.Looking) { hand.Clear(); hand.Spent = true; pinching = true; }
        else if (!hand.Spent) Say("", "いま触れている指で操作しよう");
        return;
    }
    if (up && !fingers.ContainsKey(finger)) return;
    if (kind == PointerEventKind.Move && first is null && fingers.Count == 0) { pointed = at; return; }
    if (up) { fingers.Remove(finger); if (fingers.Count < 2) pinching = false; }
    if (first != finger) return;
    if (up) first = null; if (MeatKitchen.Hunt) { HuntTouch(hand, kind, button, Vector2.Clamp(at, Vector2.Zero, Vector2.One)); return; }
    FreeTouch(hand, kind, button, Vector2.Clamp(at, Vector2.Zero, Vector2.One));
}
// The usual view of the place one is at.
(float Yaw, float Pitch, float Distance, Vector3 Target) Around3() { if (!MeatKitchen.On) return Wide; var to = MeatKitchen.Places[MeatKitchen.Here(scene.Target.X)]; return (to.Yaw, to.Pitch, to.Distance, to.Target); }
// Let go, the map drifts on a little; drawn beyond its edge it comes back.
// What was taken up, put down or turned over since the last picture is heard, whichever way it came about.
void Sprinkled() { if (season == Season.Miso) sound?.Miso(); else if (season == Season.Sansho) sound?.Sansho(); else sound?.Salt(); }
void Laid(Vector3 at, bool dish, bool pot) { if (pot) sound?.IntoPot(); else if (scene.Fire!.OnNet(at) || scene.Fire.OnSlab(at)) sound?.OnGrate(scene.Fire.Strength > .2f); else if (dish) sound?.OnDish(); else sound?.OnStone(); }
void Hear()
{
    if (sound is null) return; var l = scene.Larder!; bool gripped = held is not null, turned = turning is not null;
    if (gripped && !heard.Meat) sound.PickMeat(); if (turned && !heard.Turning) sound.Flip(); if (l.PotHeld && !heard.Pot) sound.LiftPot(); if (scene.Dish!.Held && !heard.Dish) sound.LiftPlate(); if (reading != heard.Book || reading && leaf != heard.Leaf) sound.TurnPage();
    heard = (gripped, turned, l.PotHeld, scene.Dish.Held, reading, leaf);
    foreach (var t in l.Things)
    {
        var was = hearing.GetValueOrDefault(t, (Held: t.Held, Y: t.At.Y, Falls: false, Over: t.Over)); bool falls = was.Falls;
        if (t.Held && !was.Held) { if (MeatLarder.Mushroom(t.What)) sound.PickMushroom(); else if (t.What == MeatLarder.Kind.Yamame) sound.PickMeat(); else sound.PickGreens(); }
        if (was.Held && !t.Held) falls = true; else if (t.Held) falls = false; else if (falls && was.Y - t.At.Y < .0006f) { falls = false; Laid(t.At, OnDish(t), l.Inside(t)); }
        if (t.Over != was.Over) sound.Flip(); hearing[t] = (t.Held, t.At.Y, falls, t.Over);
    }
    if (hearing.Count > l.Things.Count) foreach (var gone in hearing.Keys.Except(l.Things).ToArray()) hearing.Remove(gone);
    // The stars show when the last line of the review has come; each is counted.
    if (served is { Eating: true } d) { int count = Math.Min(d.Stars, (int)MathF.Floor(((tick - d.At) / 60f - words.StarsAfter(d.Reply)) / .28f) + 1); if (counted.At != d.At) counted = (d.At, 0); if (count > counted.Many) sound.Star(++counted.Many); }
    sound.Simmer(choosing ? 0 : l.Fizz, 1 / 60f); sound.Forest(1); sound.Music.Scene(choosing ? MusicScene.Title : served is { Eating: true } ? MusicScene.Serve : MusicScene.CookA);
}

void MapStep(Hand hand)
{
    Hear();
    if (hand.Looking || pinching || glide is not null || !Mapped() || hand.Pending is not null) { if (!hand.Looking) drift = default; return; }
    if (drift != default) { Draw2(drift); drift *= .92f; if (drift.Length() < .0003f) drift = default; }
    scene.Target += (Inside(scene.Target) - scene.Target) * .15f;
}
UiLayer? FreeOverlay()
{
    if (MeatKitchen.Hunt) return HuntOverlay();
    if (choosing) return words.Stages(MeatStage.All, pointed, begun);
    if (reading) { var page = new List<UiLayer> { words.Book(book!, leaf, true) }; if (words.Buttons([.. FreeButtons().Select(b => (b.Text, b.At))], pointed) is { } turn) page.Add(turn); return UiLayer.Compose([.. page]); }
    var all = new List<UiLayer>(); void Lit(int grain) { if (grain >= 0 && soft.PieceOf(grain) >= 0 && Shape(grain).Outline is { Length: > 5 } edge) all.Add(words.Shine(edge, true)); }
    // Round a stick or the knife: a long narrow frame.
    void Frame((Vector3 A, Vector3 B) rod, float wide) { var full = new Vector2(16f / 9, 1); Vector2 a = Screen(rod.A) * full, b = Screen(rod.B) * full, d = b - a; if (d.Length() < .01f) return; d = Vector2.Normalize(d) * wide; var s = new Vector2(-d.Y, d.X); all.Add(words.Shine([(a - d + s) / full, (b + d * .4f + s) / full, (b + d * 1.4f) / full, (b + d * .4f - s) / full, (a - d - s) / full], true, 1, 3)); }
    Vector2[] Ring(Vector3 at, float r) => [.. Enumerable.Range(0, 40).Select(n => { var (s, c) = MathF.SinCos(n * MathF.Tau / 40); return Screen(at + new Vector3(c * r, 0, s * r)); })];
    // One thing shines, never a place: what a press would take, or what the hand has. While it is carried, the one place where it would come to lie shines too.
    void Glow(Grasp g)
    {
        var l = scene.Larder!; var d = scene.Dish!; if (g.Find is { Eaten: < 0 } find) all.Add(words.Shine(find.Long > 0 ? [.. Enumerable.Range(0, 40).Select(n => { var (s, c) = MathF.SinCos(n * MathF.Tau / 40); var o = find.Way * (MathF.Sign(c) * find.Long * Math.Min(1, MathF.Abs(c) * 3) + c * find.Wide * 1.2f) + new Vector3(-find.Way.Z, 0, find.Way.X) * (s * find.Wide * 1.2f); return Screen(find.At + new Vector3(0, find.High * .4f, 0) + o); })] : Ring(find.At + new Vector3(0, find.High * .4f, 0), find.Wide * (find.What == MeatLarder.Kind.Nobiru ? 1.8f : 1.1f)), true, 1, 3)); if (g.What == Got.Box) { var b = MeatKitchen.Box; float y = scene.Fire!.Ground + MeatKitchen.High + .02f; all.Add(words.Shine([Screen(new(b.X - MeatKitchen.Wide, y, b.Y - MeatKitchen.Deep)), Screen(new(b.X + MeatKitchen.Wide, y, b.Y - MeatKitchen.Deep)), Screen(new(b.X + MeatKitchen.Wide, y, b.Y + MeatKitchen.Deep)), Screen(new(b.X - MeatKitchen.Wide, y, b.Y + MeatKitchen.Deep))], true, 1, 4)); }
        if (g.What is Got.Pot or Got.Stir) all.Add(words.Shine(Ring(l.Pot + new Vector3(0, MeatLarder.Tall, 0), MeatLarder.Inner + MeatLarder.Wall), true, 1, 4)); if (g.What == Got.Plate) all.Add(words.Shine(Ring(new(d.Middle.X, d.Floor, d.Middle.Y), MeatDish.Edge), true, 1, 4));
        if (g.What == Got.Knife && Lying() is var k) Frame((k.A, k.B), .02f); if (g.What == Got.Jar) all.Add(words.Shine(Ring(d.Heap2(g.Jar) + new Vector3(0, .012f, 0), .030f), true, 1, 3)); if (g.Stick is { } stick) { Frame(stick.Ends, .012f); Lit(stick.Pinned); if (stick.Find is { } fish) Glow(new(Got.Find, fish)); } else if (g.Grain >= 0) Lit(g.Grain);
        if (g.What == Got.Hide)
        {
            var view = scene.Camera().ViewProjection;
            var rim7 = new MeatAim();
            foreach (var point7 in scene.Skin!.Rags(-2 - g.Grain)) rim7.Plot(point7, view);
            rim7.Finish();
            if (rim7.Outline.Length > 5) all.Add(words.Shine(rim7.Outline, true));
        }
    }
    void Carrying(Hand own)
    {
        var g = chosen.What != Got.Nothing ? chosen : finger ? default : aimedAt; if (g.What == Got.Nothing || meal.Active) return; if (!own.Salting || own.Still) Glow(g); /* the spoon is what is carried, not the bowl */ if (chosen.What == Got.Nothing) { if (Named(g) is { Length: > 0 } what) all.Add(words.Mark(what, pointed)); return; }
        if (tick % 2 == 0 || goal.Tick < own.BeganAt) goal = (tick, Goal(own)); var (place, text, grain, onto) = goal.To; var l = scene.Larder!; var d = scene.Dish!; var f = scene.Fire!;
        if (place != 0) all.Add(words.Shine(place switch { Kettle => Ring(l.Pot + new Vector3(0, MeatLarder.Tall, 0), MeatLarder.Inner), Grate => Corners(), Plate => Ring(new(d.Middle.X, d.Floor, d.Middle.Y), MeatDish.Edge), Counter => Ring(new(d.Seat!.Value.X, d.SeatTop, d.Seat.Value.Y), MeatDish.SeatWide), Beside3 => Ring(AtStones(), .075f), Oven => Slab4(), _ => Around(Blaze) }, true, 1, 6)); if (grain >= 0) Lit(grain); else if (grain < -1 && FindOf(grain) is { } aim) Glow(new(Got.Find, aim)); if (onto is not null) Frame(onto.Ends, .014f); if (own.Salting && !own.Still && Fed(own.Last) is MeatLarder.Thing under8) Glow(new(Got.Find, under8));
        if (!own.Pouring) all.Add(words.Tag(text.Length > 0 ? text : Named(chosen), own.Last, 1)); // the gauge speaks while it falls
    }
    if (playing is { } own)
    {
        if (own.Lining)
        {
            // Each weight stands well away from the line, on its own side.
            if (line is { } skins && Skins(skins)) all.Add(words.Cut(own.Began, own.Last, [(Seen(skins.At(0)), Seen(skins.At(skins.Length)))], []));
            else if (line is { } l) all.Add(words.Cut(own.Began, own.Last, [.. l.Parts.Select(p => (Seen(l.At(p.From)), Seen(l.At(p.To))))], [.. l.Parts.Take(3).SelectMany(p => { Vector2 Out(Vector2 m, float side) { float off = MathF.Abs(Vector2.Dot(m - l.Start, l.Side)); return Seen(m + l.Side * side * Math.Max(0, scene.Distance * .06f - off)); } return new[] { ((int)MathF.Round(p.Left), Out(p.LeftAt, 1)), ((int)MathF.Round(p.Right), Out(p.RightAt, -1)) }; })]));
        }
        else Carrying(own);
        if (armed && hovered >= 0) Lit(hovered);
    }
    // The guest's place says what it is: for a while at first, and whenever a vessel is in the hand or something is ready.
    if (scene.Dish is { Seat: { } seat6 } table && scene.Larder is { } l6 && !armed && !helping && served is null && !choosing && tick - curtain > 48 && goal.To.Place != Counter)
        if (tick - curtain < 60 * 25 || table.Held || l6.PotHeld || chosen.What is Got.Pot or Got.Plate || Served() || l6.Boiled > 4 && InPotNow()) { var at6 = Screen(new Vector3(seat6.X, table.SeatTop, seat6.Y)); if (at6 is { X: > .02f and < .98f, Y: > .05f and < .90f }) all.Add(words.Tag("お客の席", at6 + new Vector2(0, .13f), .9f)); }
    int since = tick - touched.Tick; if (since < 26 && chosen.What == Got.Nothing) { float out2 = Smooth(since / 26f), r2 = .075f + .055f * out2; all.Add(words.Shine([.. Enumerable.Range(0, 36).Select(n => { var (s0, c0) = MathF.SinCos(n * MathF.Tau / 36); return touched.At + new Vector2(c0 * r2 * 9 / 16, s0 * r2); })], true, (touched.Hit ? 1 : .40f) * (1 - out2), touched.Hit ? 5 : 3)); }
    if (touched.Name.Length > 0 && since < 50 && chosen.What == Got.Nothing && playing is { Lining: false }) all.Add(words.Tag(touched.Name, touched.At, Math.Min(1, (50 - since) / 12f)));
    if (Lesson() is { } show) { all.Add(words.Cut(Seen(show.From), Seen(show.To), [], [])); all.Add(words.Dot(Seen(show.To), (tick - taken) / 60f % 2.4f is > .15f and < 1.6f)); }
    bool pouring = playing is { Pouring: true } || tick - dosedAt < 50 && dosed > 0; if (pouring) all.Add(words.Salt(dosed, season)); if (served is { } dish && !dish.Eating) all.Add(words.Review("できあがり", dish.Title, "", -1, (tick - dish.At) / 60f)); else if (served is { Eating: true } eaten) all.Add(words.Review(guest.Name, eaten.Title, eaten.Reply, eaten.Stars, (tick - eaten.At) / 60f)); if (served is not { Eating: true } && !helping && !armed && !meal.Active && !pouring && tick - curtain > 24) all.Insert(0, words.Order(guest.Name, guest.Wish, served is null ? 40 : 890, (tick - curtain - 24) / 60f)); if (tick - curtain is >= 0 and < 48) all.Add(words.Curtain(1 - MathF.Abs(tick - curtain - 24) / 24f));
    if (tick - taken < 30 && armed && before is null && Idle() is { } knife) Frame((knife.Item1, knife.Item2), .02f); if (edible) all.Add(words.Mouth(pointed.Y > Mouth)); if (Spoken() is { } s) all.Add(s); if (!helping && !armed && served is null && !meal.Active && words.Labels(Cards(), [.. FreeButtons().Where(b => b.At.X is < 60 or > 1700).Select(b => b.At)]) is { } cards) all.Insert(0, cards);
    if (helping) all.Add(words.Help(["肉・魚・きのこは引いて運ぶ。軽く押すと裏返る", "包丁を軽く押すと、岩や皿の物を切れる。線を引いて離す", "棒を肉か魚の上で離すと刺さる。火の上で離すとそばに立つ", "皿や鍋を「お客の席」へ運ぶと、お客に出せる", (MeatKitchen.On ? "鍋は引いて網か焼き石へ。寄ると、中をなぞって混ぜられる" : "鍋は引いて網か横の石へ。寄ると、中をなぞって混ぜられる"), "塩・味噌・山椒は、料理の上まで運んで振るとかかる", "棒の肉は押すと回る。寄って横になぞっても回る", "景色はなぞって動かす。2本指かホイールで寄る"]));
    if (words.Buttons([.. FreeButtons().Select(b => (b.Text, b.At))], pointed) is { } press) all.Add(press); return all.Count == 0 ? null : UiLayer.Compose([.. all]);
}
bool CampCheck()
{
    int plateIndex9 = Flow6() ? Array.IndexOf(args, "--plate") : -1;
    int serveIndex9 = plateIndex9 >= 0 ? plateIndex9 : Flow6() ? Array.IndexOf(args, "--serve") : -1;
    int backIndex9 = Flow6() ? Array.IndexOf(args, "--back") : -1;
    bool servingCheck9 = serveIndex9 >= 0, backCheck9 = backIndex9 >= 0;
    bool poleCheck9 = args.Contains("--pole") || servingCheck9 && args.Contains("--whole");
    bool rarely = args.Contains("--can") || poleCheck9 || servingCheck9 || backCheck9; scene.InTurns = true; if (args.Contains("--loud")) sound = new(false) { Told = [] }; var loud = new List<short>(); var told = new List<string>(); NewCamp();
    int offIndex9 = Array.IndexOf(args, "--off");
    var clockOff9 = Stopwatch.StartNew();
    bool collectOff9 = false, finiteOff9 = true, runningOff9 = false;
    var timesOff9 = new List<double>();
    int cutsOff9 = 0;
    if (args.Contains("--saw") || poleCheck9 || servingCheck9 || backCheck9 || offIndex9 >= 0) scene.CheckedMeshes = []; var hand = new Hand(); bool all = true; int frames = 0; var report = new StringBuilder(); void Say2(string what, bool ok) { all &= ok; string line = $"{(ok ? "ok  " : "FAIL")} {what}"; report.AppendLine(line); Console.WriteLine(line); }
    bool photo9 = false, movie = args.Contains("--movie"); int shots = 0; void Draw() { if (soft.Part() > 0) scene.Refresh(); scene.Move(); window.PumpEvents(); var over = photo9 ? PhotoOverlay7() : FreeOverlay(); if (movie && !done7) over = UiLayer.Compose(over ?? words.Dot(pointed, false), words.Dot(pointed, !hand.Spent && (hand.Holding || hand.Cutting || hand.Staking || hand.Looking || hand.Salting || hand.Lining || hand.Grain >= 0))); presenter.Present(scene.Frame(tick, Shown()) with { Overlay = over }, true); }
    int pressFrame9 = -1, flightFrame9 = -1, limit9 = 0, fromView9 = -1, flights9 = 0;
    int origin9 = -1, destination9 = -1;
    bool moved9 = false;
    string ViewName9(int v) => v switch { All5 => "all", Deer5 => "deer", Work5 => "work", Rock5 => "rock",
        Fire5 => "grate", Dish5 => "plate", Pole5 => "pole", _ => "?" };
    void BeginTravel9(float yaw)
    {
        if (flightFrame9 >= 0)
            Say2($"redirect {ViewName9(origin9)} -> {ViewName9(destination9)} after {frames - flightFrame9} frames",
                frames - flightFrame9 <= limit9);
        // A drag may last arbitrarily long. A tap includes time in contact.
        flightFrame9 = moved9 || pressFrame9 < 0 ? frames : pressFrame9;
        origin9 = fromView9; destination9 = seenAt;
        float arc = Math.Abs(glideTo.Yaw - yaw);
        limit9 = origin9 != Deer5 || destination9 != Deer5 || arc < 1.25f ? 24 : arc <= 1.75f ? 30 : 36;
    }
    void Frame()
    {
        if (backCheck9 && glide is { At: 0 } going) BeginTravel9(going.From.Yaw);
        if (runningOff9 && clockOff9.Elapsed.TotalSeconds >= 199 || poleCheck9 && clockOff9.Elapsed.TotalSeconds > 275) throw new TimeoutException();
        int previousOff = soft.Version;
        long beginOff = offIndex9 < 0 ? 0 : Stopwatch.GetTimestamp();
        FreeStep(hand); MapStep(hand); Finish(hand); Serve(); if (soft.Part() > 0) scene.Refresh();
        if (backCheck9 && flightFrame9 < 0 && glide is { At: 1 } launched) BeginTravel9(launched.From.Yaw);
        if (backCheck9 && flightFrame9 >= 0 && (glide == null || frames + 1 - flightFrame9 > limit9))
        {
            int count = frames + 1 - flightFrame9;
            Say2($"travel {++flights9} {ViewName9(origin9)} -> {ViewName9(destination9)} [{flightFrame9},{frames + 1}] {count} frames (max {limit9})",
                glide == null && count <= limit9 && Vector3.Distance(scene.Target, glideTo.Target) < .0001f);
            flightFrame9 = -1;
        }
        bool changedOff = offIndex9 >= 0 && soft.Version != previousOff;
        if (frames++ % (movie ? 4 : rarely ? 40 : 8) == 0 || changedOff || collectOff9 || plateIndex9 >= 0 && soft.Placing) { Draw(); if (movie) Png(Path.Combine(output!, $"{shots++:D4}.png"), Half(Taken(), 1920, 1080), 960, 540); } tick++; Live(); if (sound is not null) Listen();
        if (offIndex9 >= 0)
        {
            double ms = Stopwatch.GetElapsedTime(beginOff).TotalMilliseconds;
            if (changedOff) Say2($"cut frame {++cutsOff9} at {tick}, {ms:F2} ms", double.IsFinite(ms));
            if (collectOff9) timesOff9.Add(ms);
            finiteOff9 &= soft.FiniteOff();
        }
    }
    void Listen() { var tune = sound!.Music.Now; sound.Step(scene.Heat.Vents, 1 / 60f, scene.Juice.Sizzle + (scene.Larder?.Sizzle ?? 0)); sound.Burn(scene.Fire!, 1 / 60f); loud.AddRange(sound.Take(800)); if (sound.Music.Now != tune) sound.Told!.Add("music-" + sound.Music.Now); bool news = sound.Told!.Count > 0; foreach (string one in sound.Told) told.Add($"{loud.Count / 96000f:F2} {one}"); sound.Told.Clear(); if (news) File.WriteAllLines(Path.Combine(output!, "told.txt"), told); if (frames % 1200 == 0) MeatSound.Wave(Path.Combine(output!, "loud.wav"), loud); }
    void Still(int n) { while (n-- > 0) Frame(); }
    void Shot(string name)
    {
        if (movie) return;
        // Fast-forward skips uploads. Finish the current colours for still photographs.
        bool turns = scene.InTurns;
        if (poleCheck9 && soft.PoleHeat != null) scene.InTurns = false;
        try { Draw(); Png(Path.Combine(output!, name + ".png"), Taken(), 1920, 1080); }
        finally { scene.InTurns = turns; }
    }
    void To(PointerEventKind kind, Vector2 at, string finger8 = "0")
    {
        if (backCheck9)
        {
            if (kind == PointerEventKind.Down) { pressFrame9 = frames; fromView9 = seenAt; moved9 = false; }
            else if (kind == PointerEventKind.Move && Wide6(at, hand.Began) > (finger ? .022f : .012f)) moved9 = true;
        }
        MapTouch(hand, finger8, kind, PointerButton.Primary, at);
    }
    void Drag(Vector2 a, Vector2 b, int steps, int stay = 0) { To(PointerEventKind.Move, a); To(PointerEventKind.Down, a); Frame(); for (int n = 1; n <= steps; n++) { To(PointerEventKind.Move, Vector2.Lerp(a, b, n / (float)steps)); Frame(); } Still(stay); To(PointerEventKind.Up, b); Frame(); }
    void Tap(Vector2 at) { To(PointerEventKind.Move, at); To(PointerEventKind.Down, at); Frame(); Frame(); To(PointerEventKind.Up, at); Frame(); }
    // Two fingers or the wheel bring that place near, and to the middle of the picture: no more than a player can do.
    bool Look(Vector3 there, float far = .44f) { for (int n = 0; n < 80 && scene.Distance > far; n++) { Nearer(Math.Max(.94f, far / scene.Distance), Screen(there)); if (n % 3 == 0) Frame(); } for (int n = 0; n < 3; n++) { float y = scene.Target.Y; var by = Level(Screen(there), y) - Level(new(.5f, .5f), y); scene.Target = Inside(scene.Target + by with { Y = 0 }); } Still(24); return Big(); }
    if (args.Contains("--kitchen"))
    {
        // Only pictures: the wider kitchen and what the box brings.
        void See(float yaw, float pitch, float far, Vector3 to, string name) { for (int n = 0; n < 2; n++) { (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (yaw, pitch, far, to); if (n == 0) Still(2); } Shot(name); }
        Still(40); float g9 = scene.Fire!.Ground; var b9 = MeatKitchen.Box; var h9 = MeatKitchen.Hearth; var box9 = new Vector3(b9.X, g9 + .06f, b9.Y);
        See(.02f, 1.27f, 4.30f, new(.17f, -.10f, .080f), "n-all"); foreach (var w9 in MeatKitchen.Places) See(w9.Yaw, w9.Pitch, w9.Distance, w9.Target, "n-place-" + (Array.IndexOf(MeatKitchen.Places, w9) + 1)); See(.05f, .55f, .55f, new(-1.05f, g9 + .24f, .03f), "n-hung"); See(.0f, .80f, .62f, new(MeatKitchen.Guest.X - .10f, g9 + .07f, MeatKitchen.Guest.Y), "n-guest"); See(.10f, .95f, .62f, box9, "n-box"); See(.05f, .80f, .30f, box9 + new Vector3(-.09f, 0, .0f), "n-rack"); See(.05f, 1.05f, .30f, box9 + new Vector3(.09f, 0, -.05f), "n-fish"); See(.05f, .95f, .30f, box9 + new Vector3(.10f, 0, .07f), "n-greens"); See(.2f, .85f, .24f, new(-.225f, scene.Fire.Top, .165f), "n-letter"); See(-.12f, .55f, .72f, new(h9.X, g9 + .06f, h9.Y), "n-stove"); See(-.10f, .95f, .46f, new(h9.X, g9 + .11f, h9.Y), "n-slab"); if (volume.Ribs) soft.Put(RackPiece(0), Quaternion.Identity, new(-2.6f, 3.2f), g9); MeatKitchen.Haul = 1; /* the box without the ribs, as the first pictures showed it */ See(.10f, .95f, .62f, box9, "n-leg"); See(.05f, .75f, .36f, box9 + new Vector3(.06f, .02f, .05f), "n-leg-near"); Say2("pictures only", true); return all;
    }
    if (MeatKitchen.Hunt)
    {
        // The whole way through the stage by presses and strokes alone. --sloppy <number>: they land and run unsteadily, each number in its own way.
        int seed5 = Array.IndexOf(args, "--sloppy") is >= 0 and var s5 ? int.Parse(args[s5 + 1], System.Globalization.CultureInfo.InvariantCulture) : 0; var luck5 = new Random(seed5); float shake = seed5 > 0 ? 1 : 0; finger = seed5 > 0 || (args.Contains("--saw") || poleCheck9 || servingCheck9 || backCheck9 || offIndex9 >= 0) && args.Contains("--finger"); Vector2 Off(float far) { float a = luck5.NextSingle() * MathF.Tau; return new Vector2(MathF.Cos(a) * 9 / 16, MathF.Sin(a)) * far * shake * MathF.Sqrt(luck5.NextSingle()); }
        void Pic9(string name) { if (seed5 == 0) Shot(name); } void Rest9(int most = 400) { for (int n = 0; n < most && (held is not null || chop is not null || rounding >= 0 || spread > 0 || stow is not null || folding is not null || fold6 is not null || rip6 is not null || run6 is not null || solving6 is not null || flay is not null || boning is not null || tipping.Count > 0 || turning is not null || glide is not null); n++) Frame(); Still(12); }
        void Press9(Vector2 at) { at += Off(.022f); To(PointerEventKind.Down, at); Still(3); To(PointerEventKind.Up, at + Off(.006f)); Frame(); Rest9(); }
        void Stroke9(Vector2 a, Vector2 b, int steps, int stay = 0, bool rest = true) { a += Off(.022f); b += Off(.05f); var bend = Off(.05f); To(PointerEventKind.Down, a); Frame(); for (int n = 1; n <= steps; n++) { float t = n / (float)steps; To(PointerEventKind.Move, Vector2.Clamp(Vector2.Lerp(a, b, t) + bend * (4 * t * (1 - t)) + Off(.004f), Vector2.Zero, Vector2.One)); Frame(); } Still(stay); To(PointerEventKind.Up, Vector2.Clamp(b, Vector2.Zero, Vector2.One)); Frame(); if (rest) Rest9(); }
        var k9 = scene.Kitchen!; Vector2 Loin9() => Screen(k9.LoinSet.To); Vector2 Knife9() { var k = Lying(); return Screen(Vector3.Lerp(k.A, k.B, .4f) + Flat5(k.Along)); } int Left9() => scene.Skin!.Stuck(soft.PieceOf(loin)); Still(60); Pic9("01-begin"); if (MeatFlank.On) Console.WriteLine("begin: " + scene.Longest()); if (args.Contains("--hints")) { Still(60 * 7 + 40); Shot("51-hint-far"); Still(24); Shot("51b"); } Say2($"what stands there: {k9.HuntMeshes("").Sum(m => m.Vertices.Length * 48L + m.Indices.Length * 4L) / 1e6:F2} MB; " + string.Join(", ", k9.HuntMeshes("").Select(m => $"{m.Id} {(m.Vertices.Length * 48L + m.Indices.Length * 4L) / 1e6:F2}")), true);
        // How much the points of a slowly turning picture jump to and fro: an even change counts nothing.
        void Shimmer9(string name) { float yaw9 = scene.Yaw; byte[]? a9 = null, b9 = null; double sum9 = 0; long far9 = 0, many9 = 0; for (int n = 0; n < 40; n++) { scene.Yaw = yaw9 + n * .0006f; scene.Move(); presenter.Present(scene.Frame(tick++, null), true); var c9 = Taken(); if (a9 is not null) for (int i = 1; i < c9.Length; i += 4) { int d = Math.Abs(a9[i] - 2 * b9![i] + c9[i]); sum9 += d; if (d > 40) far9++; many9++; } a9 = b9; b9 = (byte[])c9.Clone(); } scene.Yaw = yaw9; Console.WriteLine($"shimmer, {name}: mean {sum9 / many9:F3} of 255, jumps over 40: {far9 * 100.0 / many9:F3} %"); }
        if (args.Contains("--shimmer")) Shimmer9("the whole camp");
        Press9(Loin9()); Say2("a press on the deer looks closer at it", seenAt == Deer5); Pic9("02-near"); if (args.Contains("--shimmer")) { Shimmer9("near the deer"); return all; } if (args.Contains("--hints")) { Still(60 * 5 + 40); Shot("52-hint-near"); Still(50); Shot("52b"); return all; } if (args.Contains("--first")) return all;
        // A plate is called done as one does it: a press on the meat there, then the button.
        void Complete9()
        {
            Vector2 Centre9(UiBounds b) => new((b.X + b.Width / 2) / 1920, (b.Y + b.Height / 2) / 1080);
            if (seenAt is All5 or Deer5) { Go5(Work5); Still(120); }
            if (LayName() is not null) { Press9(Centre9(LayAt)); Rest9(); }
            if (!Lumps().Any(l => Flow6() ? OnPlate(l.Grain) : scene.Dish!.Over(Mid5(soft.PieceOf(l.Grain)))) &&
                Lumps().Where(l => Out5(soft.PieceOf(l.Grain)) && Mid5(soft.PieceOf(l.Grain)).Y < scene.BoardTop + .25f /* and not still in the deer */ && !TooWide6(Plate, Size6(soft.PieceOf(l.Grain), Quaternion.Identity))).OrderBy(l => Grams(l.Grain)).Select(l => (int?)l.Grain).FirstOrDefault() is { } small9)
            {
                Press9(Screen(Mid5(soft.PieceOf(small9)) + new Vector3(0, .006f, 0)));
                foreach (var button in Asked7()) if (button.Text == "皿にのせる") { Press9(Centre9(button.At)); break; }
                Still(90); Rest9();
            }
            if (Done7().Count == 0 && Lumps().Select(l => l.Grain).Where(g => Flow6() ? OnPlate(g) : scene.Dish!.Over(Mid5(soft.PieceOf(g)))).Cast<int?>().FirstOrDefault() is { } on9)
            { Press9(Screen(Mid5(soft.PieceOf(on9)) + new Vector3(0, .006f, 0))); Still(20); }
            foreach (var button in Done7().Concat(Asked7())) if (button.Text == "これで完成") { Press9(Centre9(button.At)); return; }
            Say2("nothing on the plate to call done", false);
        }
        bool Wild9(int w9)
        {
            // Any press and any stroke, anywhere: nothing breaks, nothing is lost, nothing stays stuck, and it can always be ended.
            var any = new Random(int.Parse(args[w9 + 1], System.Globalization.CultureInfo.InvariantCulture)); var saw = new HashSet<string>(); Vector2 Somewhere() { int k = any.Next(9); var spot9 = k switch { 0 => Knife9(), 1 or 2 => Loin9(), 3 => Screen(new(scene.Dish!.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y)), 4 => Screen(new(scene.Fire!.NetMiddle.X, scene.Fire.Top, scene.Fire.NetMiddle.Y)), 5 or 6 when Lumps() is { Count: > 0 } l => Screen(Mid5(soft.PieceOf(l[any.Next(l.Count)].Grain))), _ => new(.03f + .94f * any.NextSingle(), .03f + .94f * any.NextSingle()) }; spot9 += new Vector2(any.NextSingle() - .5f, any.NextSingle() - .5f) * .10f; spot9 = Vector2.Clamp(spot9, new(.01f), new(.99f)); return MeatWords.Inside(EndAt, spot9) ? new(.5f, .5f) : spot9; }
            for (int n = 0; n < 90; n++)
            {
                if (Drawn6() && any.Next(3) == 0)
                {
                    // Rings and buttons as well: straight strokes alone cut nothing loose.
                    if (Choices6() is { Count: > 0 } can) { var c = can[any.Next(can.Count)]; saw.Add(c.Text); To(PointerEventKind.Down, new((c.At.X + c.At.Width * any.NextSingle()) / 1920, (c.At.Y + c.At.Height * any.NextSingle()) / 1080)); Still(any.Next(8)); To(PointerEventKind.Up, pointed); }
                    else { var c = Somewhere(); float r = .03f + .05f * any.NextSingle(); int steps = 16 + any.Next(40); To(PointerEventKind.Down, c + new Vector2(r * .5625f, 0)); for (int k = 1; k <= steps; k++) { float t = MathF.Tau * k / steps; To(PointerEventKind.Move, Vector2.Clamp(c + new Vector2(MathF.Cos(t) * r * .5625f, MathF.Sin(t) * r), Vector2.Zero, Vector2.One)); Frame(); } To(PointerEventKind.Up, pointed); }
                }
                else if (any.Next(3) == 0) { To(PointerEventKind.Down, Somewhere()); Still(any.Next(40)); To(PointerEventKind.Up, pointed); } else { Vector2 a = Somewhere(), b = Somewhere(); int steps = 6 + any.Next(40); To(PointerEventKind.Down, a); for (int k = 1; k <= steps; k++) { To(PointerEventKind.Move, Vector2.Lerp(a, b, k / (float)steps)); Frame(); } Still(any.Next(20)); To(any.Next(12) == 0 ? PointerEventKind.Cancel : PointerEventKind.Up, b); } Still(any.Next(50));
                saw.Add(armed ? "armed" : "bare hands"); saw.Add("view " + seenAt); saw.Add(InDeer() ? freed ? "loose" : "in the deer" : "out"); foreach (int i in volume.Some(211)) if (volume.Inside[i] && soft.PieceOf(i) >= 0 && !(soft.At(i).Length() < 9)) { Say2($"a grain is lost at {soft.At(i)} after {n} strokes", false); return all; }
            }
            Rest9(600); var parts = Lumps().Select(l => soft.PieceOf(l.Grain)).Where(Out5).Distinct().ToArray(); int fallen9 = 0; foreach (int p in parts) if (Mid5(p).Y < scene.Fire!.Ground + .02f) fallen9++; Say2($"after 90 presses and strokes: {string.Join(", ", saw.Order())}; {parts.Length} lumps, {fallen9} on the ground", held is null && rounding < 0 && chop is null && flay is null && turning is null && run6 is null && trace6 is null && solving6 is null); Say2($"lumps on the ground: {fallen9}; {string.Join(", ", Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Select(l => $"{Grams(l.Grain):F1} g at {Mid5(soft.PieceOf(l.Grain)) * 1000:F0}"))}", Lumps().All(l => !Out5(soft.PieceOf(l.Grain)) || Grams(l.Grain) < 5 /* a crumb of a cut may fall */ || Mid5(soft.PieceOf(l.Grain)).Y >= scene.Fire!.Ground + .02f)); Shot("41-after"); if (Flow6())
            {
                Press9(new(.92f, .08f)); Press9(new(.92f, .08f)); Say2("no button stops it at the corner", ending < 0);
                if (!Lumps().Any(l => Out5(soft.PieceOf(l.Grain)) && !TooWide6(Plate, Size6(soft.PieceOf(l.Grain), Quaternion.Identity))))
                { Go5(Work5); Rest9(); Press9(Loin9()); Say2($"nothing is cut off yet, and the deer can still be gone on with: view {seenAt}", ending < 0 && seenAt == Deer5); return all; }
                Complete9(); Still(260); Say2("the plate can be called done", Ended() && done7 && !leaving); Press9(new((MeatWords.ReviewAt.X + 200) / 1920, (MeatWords.ReviewAt.Y + 60) / 1080));
                Press9(new((MeatWords.AnewAt.X + 200) / 1920, (MeatWords.AnewAt.Y + 50) / 1080));
            }
            else { Press9(new(.92f, .08f)); Still(560); Say2("the end waits for a press", Ended() && !leaving); Press9(new(.5f, MeatWords.AgainAt.Y / 1080 + .04f)); }
            Say2("a press begins again", leaving && Next == MeatStage.Home); leaving = false; Next = null; return all;
        }
        if (MeatFlank.On && (!args.Contains("--wild") || Flow6()))
        {
            Vector2 On6(double x, double turn) => Screen(k9.LoinSet.To + Vector3.Transform(MeatFlank.Place(x, turn) - k9.LoinSet.From, k9.LoinSet.Turn)); void Way6(params Vector2[] way) { To(PointerEventKind.Down, way[0]); Frame(); foreach (var p in way.Skip(1)) { To(PointerEventKind.Move, p); Frame(); } To(PointerEventKind.Up, pointed); Frame(); Still(20); if (solving6 is not null) Rest9(600); }
            Vector2[] Round6(double x, double turn, double wide, double high, int n = 60) => [.. Enumerable.Range(0, n + 1).Select(k => { double a = Math.Tau * k / n; return On6(x + wide * Math.Cos(a), turn + high * Math.Sin(a) / .1); })]; int Bodies() => Lumps().Count(l => Out5(soft.PieceOf(l.Grain)));
            bool Limb9()
            {
                    // One stroke across the root of the leg from side to side, and it is drawn off at the joint.
                    Press9(new(.07f, .5f)); if (seenAt != Deer5) Press9(Loin9()); Still(60); var luck9 = Array.IndexOf(args, "--shaky") is >= 0 and var h9 ? new Random(int.Parse(args[h9 + 1])) : null; double Any9(double far) => luck9 is null ? 0 : (luck9.NextDouble() * 2 - 1) * far; double root9 = .060 + Any9(.020), lean9 = Any9(.022), bow9 = Any9(.014);
                    Vector2[] Root6() { double off = Any9(.006); return [.. Enumerable.Range(0, 71).Select(k => On6(root9 + off + lean9 * (k - 35) / 35.0 + bow9 * (1 - Math.Pow((k - 35) / 35.0, 2)) + .008 * Math.Sin(k * .3) + Any9(.0015), -1.7 + 3.4 * k / 70)).Select((p, k) => k < 4 ? p - new Vector2(.03f - k * .0075f, 0) : k > 66 ? p + new Vector2((k - 66) * .0075f, 0) : p)]; } int was9 = Bodies(); Press9(Knife9()); int ways9 = 0; while (ways9 < 4 && soft.Limb().Count == 0) { ways9++; Way6(Root6()); Say2($"  across the root: {cut6}, {soft.Why}", true); } Pic9("20-root"); if (soft.Limb().Count == 0) Console.WriteLine(soft.Across(.01, .10)); Press9(Knife9());
                    var by9 = args.Contains("--hoof") ? (Screen(k9.ShankLine.A) + Screen(k9.ShankLine.B)) / 2 with { } : On6(.19, .1); if (args.Contains("--hoof")) by9 = Vector2.Lerp(Screen(k9.ShankLine.A), Screen(k9.ShankLine.B), .2f); To(PointerEventKind.Down, by9); for (int k = 1; k <= 60; k++) { To(PointerEventKind.Move, by9 + new Vector2(.005f * k, .003f * k)); Frame(); if (k == 30) Pic9("21-drawn"); } bool off9 = soft.LegOff; Still(30); Pic9("22-held"); for (int k = 1; k <= 60; k++) { To(PointerEventKind.Move, Vector2.Lerp(pointed, Screen(new(-.14f, scene.BoardTop, .02f)), .12f)); Frame(); } To(PointerEventKind.Up, pointed); Rest9(); Still(90); Pic9("23-laid"); Console.WriteLine("laid: " + scene.Longest()); Console.WriteLine("hide: " + scene.Skin!.Worst()); Console.WriteLine($"hide on the leg {scene.Skin.Stuck(soft.PieceOf(soft.Thigh))}"); var lies9 = Mid5(soft.PieceOf(soft.Thigh));
                    Say2($"the leg comes off at the joint after {ways9} strokes, {was9} to {Bodies()} lumps, {Grams(soft.Thigh):F0} g, lies at {lies9 * 1000:F0}", off9 && Bodies() > was9 && MathF.Abs(lies9.X) < .33f && MathF.Abs(lies9.Y - scene.BoardTop) < .12f); Press9(new(.07f, .5f)); if (seenAt != Deer5) Press9(Loin9()); Still(60); Pic9("24-without");
                    // On the rock the meat is cut off along the bone, on either side of it, and then across.
                    Press9(new(.93f, .5f)); if (seenAt != Work5) Go5(Work5); Rest9(); Press9(Knife9()); Still(20); { var (a7, b7, _) = k9.HuntKnife; Vector3 lo7 = new(9), hi7 = new(-9); foreach (int i in volume.Some(11)) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(soft.Thigh)) { lo7 = Vector3.Min(lo7, soft.At(i)); hi7 = Vector3.Max(hi7, soft.At(i)); } Console.WriteLine($"knife over the rock: from {a7 * 1000:F0} to {b7 * 1000:F0}, leg {lo7 * 1000:F0} to {hi7 * 1000:F0}, top {scene.BoardTop * 1000:F0}"); } Say2($"the knife over the rock: {armed}, {seenAt}, lies {over6 * 1000:F0} of {over6To * 1000:F0} mm up, held {held}, looking {hand.Looking}, chosen {chosen.What}, blade {Idle()?.Item1}", armed && seenAt == Rock5); var bones9 = soft.LegBones()!.Value.Is; Vector3 way9 = Vector3.Normalize((bones9[1] - bones9[0]) with { Y = 0 }), side9 = new(-way9.Z, 0, way9.X); double before9 = Grams(soft.Thigh); Pic9("25-over");
                    foreach (float o in new[] { .034f, -.034f }) { int was8 = Bodies(); var m9 = bones9[0] + side9 * o; { int through = 0, first = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && volume.IsBone(i) && soft.PieceOf(i) == soft.PieceOf(soft.Thigh) && soft.At(i) - m9 is var d9 && MathF.Abs(Vector3.Dot(d9, side9)) < .001f && MathF.Abs(Vector3.Dot(d9, way9)) < .20f) { through++; if (through == 1) first = (int)(Vector3.Dot(d9, way9) * 1000); } Console.WriteLine($"along the bone at {o * 1000:F0}: through {m9 * 1000:F0} along {way9:F2}; the line meets {through} grains of bone, {first} mm along"); } Stroke9(Screen((m9 - way9 * .20f) with { Y = scene.Target.Y }), Screen((m9 + way9 * .20f) with { Y = scene.Target.Y }), 30, 0); Rest9(); Still(50); { int cutThere = 0; var bins = new int[40]; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(soft.Thigh)) for (int ax = 0; ax < 3; ax++) { int j = i + volume.Step(ax); if (j >= volume.Inside.Length || !volume.Inside[j] || volume.Linked(i, ax)) continue; if (MathF.Abs(Vector3.Dot(soft.At(i) - m9, side9)) > .02f) continue; cutThere++; bins[Math.Clamp((int)(Vector3.Dot(soft.At(i) - m9, way9) / .01f) + 20, 0, 39)]++; } Console.WriteLine($"along the bone at {o * 1000:F0}: {cutThere} broken links near the line, by the centimetre {string.Join(' ', bins)}"); } { var from8 = new int[volume.Inside.Length]; Array.Fill(from8, -2); var way8 = new Queue<int>(); float Off8(int i) => Vector3.Dot(soft.At(i) - m9, side9) * MathF.Sign(o); for (int i = 0; i < from8.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(soft.Thigh) && Off8(i) > .012f) { from8[i] = -1; way8.Enqueue(i); } int seeds8 = way8.Count; int end8 = -1; while (end8 < 0 && way8.TryDequeue(out int i)) for (int ax = 0; ax < 3 && end8 < 0; ax++) foreach (int j in new[] { volume.Linked(i, ax) ? i + volume.Step(ax) : -1, i >= volume.Step(ax) && volume.Linked(i - volume.Step(ax), ax) ? i - volume.Step(ax) : -1 }) if (j >= 0 && from8[j] == -2 && volume.Inside[j]) { from8[j] = i; way8.Enqueue(j); if (Off8(j) < -.012f) { end8 = j; break; } } var path8 = new List<string>(); for (int i = end8; i >= 0; i = from8[i]) { var d8 = soft.At(i) - m9; path8.Add($"{Vector3.Dot(d8, way9) * 1000:F0}/{Off8(i) * 1000:F0}/{(soft.At(i).Y - scene.BoardTop) * 1000:F0}{(volume.IsBone(i) ? "B" : "")}"); } Console.WriteLine($"along the bone at {o * 1000:F0}: from {seeds8} beyond the line back over it: {string.Join(" ", path8)}"); }
                        Say2($"along the bone at {o * 1000:F0}: {was8} to {Bodies()} lumps, on the bone {Grams(soft.Thigh):F0} g; {string.Join(", ", Lumps().Select(l => $"{Grams(l.Grain):F0}"))}", Bodies() > was8); }
                    Pic9("26-off"); Stroke9(Screen((bones9[0] - side9 * .12f) with { Y = scene.Target.Y }), Screen((bones9[0] + side9 * .12f) with { Y = scene.Target.Y }), 30, 0); Rest9(); Still(50); Pic9("27-across"); Say2($"across: {Bodies()} lumps; {string.Join(", ", Lumps().Select(l => $"{Grams(l.Grain):F0}"))}", true); if (armed) Press9(Knife9()); if (armed) Down5(); if (seenAt != Work5) Go5(Work5); Rest9();
                    var piece9 = Lumps().Where(l => soft.PieceOf(l.Grain) != soft.PieceOf(soft.Thigh) && Out5(soft.PieceOf(l.Grain)) && Grams(l.Grain) is > 40 and < 500 && Mid5(soft.PieceOf(l.Grain)) is var c9 && c9.Y > scene.BoardTop - .01f && Vector3.Distance(c9, bones9[0]) < .16f).OrderByDescending(l => Grams(l.Grain)).FirstOrDefault(); int bit9 = piece9?.Grain ?? soft.Thigh; int drags9 = 0; while (drags9 < 5 && !scene.Fire!.OnNet(Mid5(soft.PieceOf(bit9)), .03f)) { drags9++; var on9 = Mid5(soft.PieceOf(bit9)); for (int q = 0; q < 30 && (scene.Pick(Screen(on9)) is not { } g9 || soft.PieceOf(g9.Grain) != soft.PieceOf(bit9)); q++) on9 = Mid5(soft.PieceOf(bit9)) + new Vector3((q % 5 - 2) * .012f, .01f, (q / 5 - 3) * .012f); Stroke9(Screen(on9), Screen(new(scene.Fire!.NetMiddle.X, scene.Fire!.Top + .02f, scene.Fire!.NetMiddle.Y)), 40, 0, false); Console.WriteLine($"goes on: piece {soft.PieceOf(bit9)} at {Mid5(soft.PieceOf(bit9)) * 1000:F0}, pressed {Screen(on9)}, there {scene.Pick(Screen(on9))} of {(scene.Pick(Screen(on9)) is { } v9 ? soft.PieceOf(v9.Grain) : -1)}, shank {AtShank6(Screen(on9))}, hide {Hide5(Screen(on9)) is not null}, held {held is { } u9 && soft.PieceOf(u9.Grain) == soft.PieceOf(bit9)}, folding {folding is not null}, stow {stow is not null}, seen from {seenAt}"); Rest9(); }
                    Say2($"a piece of {Grams(bit9):F0} g goes on the grate after {drags9} drags, hide on it {scene.Skin!.Stuck(soft.PieceOf(bit9))}", scene.Fire!.OnNet(Mid5(soft.PieceOf(bit9)), .03f)); Pic9("28-grate"); Console.WriteLine($"hide: {scene.Skin!.Worst()}");
                    if (seenAt != Work5) Go5(Work5); Rest9(); var leg9 = Mid5(soft.PieceOf(soft.Thigh)); var shin9 = scene.Shank(); var hold9 = Screen(Vector3.Lerp(Vector3.Transform(k9.ShankLine.A, shin9), Vector3.Transform(k9.ShankLine.B, shin9), .25f)); To(PointerEventKind.Down, hold9); for (int k = 1; k <= 60; k++) { To(PointerEventKind.Move, hold9 + new Vector2(.002f * k, -.004f * k)); Frame(); } var up9 = Mid5(soft.PieceOf(soft.Thigh)); Pic9("29-lifted"); To(PointerEventKind.Up, pointed); Rest9(); Still(90); Pic9("30-down"); Console.WriteLine($"hide points {scene.Skin!.Points}, drawn {scene.Skin.Drawn}"); var down8 = Mid5(soft.PieceOf(soft.Thigh)); Say2($"taken up again by the shank: {leg9 * 1000:F0} to {up9 * 1000:F0}, down at {down8 * 1000:F0}", up9.Y > leg9.Y + .03f && MathF.Abs(down8.X) < .34f && MathF.Abs(down8.Y - scene.BoardTop) < .12f);
                    return all;
                }
            if (args.Contains("--limb") && args.Contains("--fresh")) return Limb9(); // on the whole deer
            if (Array.IndexOf(args, "--loose6") is >= 0 and var l6)
            {
                // A shaky hand that draws rough rings anywhere: the end misses the beginning, the second way misses the first.
                var any = new Random(int.Parse(args[l6 + 1])); finger = true; int off6 = 0, tries6 = 0; for (int round = 0; round < 6; round++)
                {
                    if (seenAt == Deer5) { scene.Yaw = -.5f + any.NextSingle(); scene.Camera(); } double x6 = (any.NextDouble() - .5) * (MeatFlank.Long - .13), t6 = -.5 + scene.Yaw + (any.NextDouble() - .5) * .7 /* what one sees of it from here */, wide = .024 + .022 * any.NextDouble(), high = .022 + .020 * any.NextDouble(); Vector2[] Shaky() { var bent = new Vector2(any.NextSingle() - .5f, any.NextSingle() - .5f) * .012f; return [.. Round6(x6, t6, wide * (.94 + .12 * any.NextDouble()), high * (.94 + .12 * any.NextDouble()), 20 + any.Next(50)).Select((p, k) => p + bent + new Vector2(MathF.Sin(k * .7f + round), MathF.Cos(k * .5f)) * .0025f)]; }
                    if (seenAt != Deer5) { Press9(new(.97f, .5f)); if (seenAt != Deer5) Press9(Loin9()); Still(30); } if (!armed) Press9(Knife9()); int ways = 0; bool bound = false; string did6 = ""; while (ways < 4 && !bound) { ways++; Way6(Shaky()); did6 += $" {cut6.Hide}/{cut6.Flesh}{(sunk6 ? "d" : "")}"; bound = scene.Pick(On6(x6, t6)) is { } g && !volume.IsBone(g.Grain) && (soft.PieceOf(g.Grain) != soft.PieceOf(loin) || soft.Bounded(g.Grain).Count > 60); if (!bound && sunk6 && args.Contains("--map") && scene.Pick(On6(x6, t6)) is { } p8) { soft.Map = true; soft.Bounded(p8.Grain); Console.WriteLine(did6 + soft.Why); Shot("map"); return false; } } Press9(Knife9()); if (scene.Pick(On6(x6, t6)) is { } b6 && volume.IsBone(b6.Grain)) { Say2($"  round {round}: bare bone there", true); continue; }
                    tries6++; int Taken6() => Lumps().Count(l => Mid5(soft.PieceOf(l.Grain)) is var q6 && MathF.Abs(q6.X) < .36f && q6.Y > scene.BoardTop - .01f); int lay6 = Taken6(); Stroke9(On6(x6, t6), new(.42f + .2f * any.NextSingle(), .80f), 45, 20); bool came = Taken6() > lay6; if (!came) { var g6 = scene.Pick(On6(x6, t6)); if (args.Contains("--map") && g6 is { } p7) { soft.Map = true; soft.Bounded(p7.Grain); Console.WriteLine(soft.Why); return false; } var (e6, w6) = scene.Ray(On6(x6, t6)); Say2($"    pressed there: peel {peel6}, last grain {hand.Grain}, held {held is not null}; now meat {g6}, piece {(g6 is { } p6 ? soft.PieceOf(p6.Grain) : -9)} of body {soft.PieceOf(loin)}, hide {scene.Skin!.Under(e6, w6)}, view {seenAt}, armed {armed}, lumps {string.Join(" ", Lumps().Select(l => $"{Grams(l.Grain):F0}g@{Mid5(soft.PieceOf(l.Grain)) * 1000:F0}"))}", true); } if (came) off6++; Say2($"  round {round} at {x6 * 1000:F0} / {t6:F1}, {wide * 2000:F0} x {high * 2000:F0} mm: {ways} times round{did6}, bounded {bound}, came off {came}, {Bodies()} lumps", true); if (!came) Shot($"2-{round}-not");
                }
                Say2($"{off6} of {tries6} rough rings came off", off6 >= tries6 - 1); Shot("22-after"); Press9(new(.97f, .5f)); if (seenAt != Deer5) Press9(Loin9()); Still(60); Shot("23-deer"); return all;
            }
            if (Drawn6())
            {
                // The way it is played: a line is drawn, looked at, and a button cuts.
                Vector2 Middle7(UiBounds r) => new((r.X + r.Width / 2) / 1920, (r.Y + r.Height / 2) / 1080);
                string Names7() => string.Join("/", Choices6().Select(c => c.Text));
                bool Push7(string what, string? immediate = null)
                {
                    foreach (var c in Choices6()) if (c.Text == what)
                    {
                        To(PointerEventKind.Down, Middle7(c.At)); Still(3); To(PointerEventKind.Up, pointed); Frame();
                        if (immediate is not null)
                        {
                            for (int k = 0; k < 600 && run6 is not null; k++) Frame();
                            Shot(immediate);
                            hideRing6 = true;
                            try { Shot(immediate + "-no-ring"); } finally { hideRing6 = false; }
                            for (int q = 0; q < 3; q++) Frame(); // the raised meat is drawn up to two steps after the cut
                            if (args.Contains("--say")) Console.WriteLine($"ring: cutting {run6 is not null}, lesson {lesson6}, cut {cut6}, raised {raised6.Count}, at {(lesson6 is { } w6 ? Ring6(w6.From) : null)}");
                            Say2("the ring is on meat that can be taken", run6 is null && lesson6 is { Hide: false } cue &&
                                Ring6(cue.From) is { } target && Grabbable6(target, scene.Pick(target)?.Grain ?? -1) is not null);
                        }
                        Rest9(600); Still(20); return true;
                    }
                    return false;
                }
                void Deer7() { if (seenAt == Deer5) return; Press9(new(.07f, .5f)); if (seenAt != Deer5) Press9(Loin9()); Still(20); } void Pull7(Vector2 a, Vector2 b, int many) { To(PointerEventKind.Down, a); for (int k = 1; k <= many; k++) { To(PointerEventKind.Move, Vector2.Lerp(a, b, k / (float)many)); Frame(); } Still(30); } void Down7(Vector2 to) { for (int k = 1; k <= 60; k++) { To(PointerEventKind.Move, Vector2.Lerp(pointed, to, .12f)); Frame(); } To(PointerEventKind.Up, pointed); Rest9(); Still(60); }
                Vector2 Rock7() => Screen(new(-.16f, scene.BoardTop, .03f)); Vector2[] Rough7(Random any, double x, double t, double wide, double high, int round) { var bent = new Vector2(any.NextSingle() - .5f, any.NextSingle() - .5f) * .012f; int open = any.Next(6); return [.. Round6(x, t, wide * (.9 + .2 * any.NextDouble()), high * (.9 + .2 * any.NextDouble()), 22 + any.Next(50)).Select((q, k) => q + bent + new Vector2(MathF.Sin(k * .7f + round), MathF.Cos(k * .5f)) * .003f).SkipLast(open)]; }
                Vector2[] Path7((double X, double T)[] c, int many) => [.. Enumerable.Range(0, many + 1).Select(k => { double u = k / (double)many * (c.Length - 1); int n = Math.Min(c.Length - 2, (int)u); u -= n; return On6(c[n].X + (c[n + 1].X - c[n].X) * u, c[n].T + (c[n + 1].T - c[n].T) * u); })];
                int flowIndex = Array.IndexOf(args, "--flow");
                int flowSeed = flowIndex >= 0 && flowIndex + 1 < args.Length && int.TryParse(args[flowIndex + 1], out int seedFlow) ? seedFlow : 0;
                var handFlow = new Random(flowSeed);
                Vector2 Jitter7(Random source, float radius) => new((source.NextSingle() - .5f) * radius, (source.NextSingle() - .5f) * radius * 1.7f);
                void Near7(string name) { if (!args.Contains("--free")) return; var save = (scene.Target, scene.Yaw, scene.Pitch, scene.Distance); var at = scene.Skin!.Holding ? scene.Skin.Hand : On6At7(-.085, -.30); (scene.Target, scene.Yaw, scene.Pitch, scene.Distance) = (at, -.35f, .25f, .24f); scene.Camera(); Shot(name); (scene.Target, scene.Yaw, scene.Pitch, scene.Distance) = save; scene.Camera(); }
                Vector3 On6At7(double x, double q) { var s = On6(x, q); return Skin6(s) is { } on ? on.At : scene.Target; }
                bool Strip7()
                {
                    bool legWas = soft.LegOff; int bodiesWas = Bodies();
                    bool bare = args.Contains("--bare");
                    string? album = flowIndex >= 0 ? "flow" : args.Contains("--socket") ? "socket" : null;
                    var careless = new Random(Array.IndexOf(args, "--careless") is >= 0 and var c9 && c9 + 1 < args.Length && int.TryParse(args[c9 + 1], out int seed9) ? seed9 : 0);
                    int startFrame = frames, beforeCut = volume.CutLinks, beforeSkin = Left9(), drags = 0;
                    if (args.Contains("--seam")) foreach (var own in scene.Hides) Console.WriteLine(own.Seam6()); Say2("the hunt starts with hide", HideStage6() && beforeSkin > 0 && Hint6()?.StartsWith("皮を") == true);
                    if (args.Contains("--far")) { scene.Yaw = side6 = MathF.PI; Still(3); Half6(); beforeSkin = Left9(); Say2("the far half is the one that is worked on", MeatFlank.Near == -1); }
                    var flap = bare ? Path7([(-.07, -1), (-.07, .10), (.05, .10), (.05, -1)], 60) :
                                      Path7([(-.12, -1), (-.12, .05), (-.05, .05), (-.05, -1)], 60);
                    string right = Array.IndexOf(args, "--right") is >= 0 and var r9 && r9 + 1 < args.Length ? args[r9 + 1] : "";
                    var off9 = new Random(flowSeed); double wild9 = flowSeed == 0 ? 0 : 1; double ringA = .17 + (off9.NextDouble() - .4) * .05 * wild9, ringB = .17 + (off9.NextDouble() - .4) * .05 * wild9;
                    if (right is "belly" or "both") flap = Path7([(-.25 + .06 * off9.NextDouble() * wild9, .95 - off9.NextDouble() * .45 * wild9), (.10 - .06 * off9.NextDouble() * wild9, .95 - off9.NextDouble() * .45 * wild9)], 60);
                    if (right is "ring") flap = Path7([(ringA, -1.0), (ringB, 1.0)], 60);
                    if (flowSeed != 0) flap = [.. flap.Select(q => q + Jitter7(handFlow, .003f))];
                    // From straight before the belly, or the back: the half that can be cut is in sight, so it is cut from there.
                    if (Array.IndexOf(args, "--reach") is >= 0 and var r8 && float.Parse(args[r8 + 1], System.Globalization.CultureInfo.InvariantCulture) is var yaw8)
                    {
                        scene.Yaw = side6 = yaw8; Still(3); var own8 = Enumerable.Range(0, 200).Select(k => .30f + .002f * k).Where(u => Skin6(new(u, .45f)) is { Hide: true }).ToArray(); var body8 = Enumerable.Range(0, 200).Select(k => .30f + .002f * k).Where(u => ByDeer5(new(u, .45f))).ToArray();
                        Shot("reach"); Say2($"facing {yaw8:F2}, hide that can be cut lies in {own8.Length} of {body8.Length} places across the body", own8.Length >= 45);
                        float mid8 = own8.Average(); flap = [.. Enumerable.Range(0, 60).Select(k => new Vector2(mid8, .30f + .30f * k / 59f))]; Half6(flap[0]);
                    }
                    if (Array.IndexOf(args, "--nape") is >= 0 and var n8 && double.Parse(args[n8 + 1], System.Globalization.CultureInfo.InvariantCulture) is var from8)
                    {
                        // The first cut is made at the neck or on the head itself, in the view that goes there.
                        foreach (var c in Sides6()) if (c.Text == "頭側へ") { Press9(Middle7(c.At)); break; } Still(60); Shot("nape-0");
                        flap = Path7([(from8 - .035, -.75), (from8 - .035, .35), (from8 + .035, .35), (from8 + .035, -.75)], 60);
                    }
                    Way6(flap); Pic9("hide-line");
                    Say2($"three sides of a flap stay open, hide only: {Names7()}", plan6 is { Closed: false, Hide: true } && Names7() == "皮を切る" && volume.CutLinks == beforeCut && Left9() == beforeSkin);
                    bool opened = Push7("皮を切る"); Pic9("d08-hide"); Near7("d08-hide-near");
                    Say2($"only the hide opens: {cut6}, {Hint6()}", opened && cut6.Hide > 5 && volume.CutLinks == beforeCut && lesson6 is { Hide: true });
                    if (right == "both") { Way6(Path7([(ringA, -1.0), (ringB, 1.0)], 60)); Say2("the second line is taken as well", Push7("皮を切る")); Pic9("d08-both"); }
                    Console.WriteLine($"opened: {scene.Skin!.Opened}"); if (right != "") Say2($"it is a right place: {scene.Skin!.Opened}, {Hint6()}", Right6()); else if (flowIndex >= 0 && !bare) Say2($"any other cut is not: {scene.Skin!.Opened}", !Right6());
                    while (HideStage6() && drags < 10)
                    {
                        if (PullLine6() is not [var fromEdge, var toEdge]) break;
                        if (drags == 0 && bare) { fromEdge = On6(-.01, .04); toEdge = On6(-.01, -1.3) - new Vector2(.05f, 0); }
                        if (drags == 0 && !bare && !args.Contains("--careless") && flowIndex < 0 && !args.Any(a => a is "--reach" or "--legs" or "--saw" or "--off" or "--pole" or "--serve" or "--plate" or "--back" or "--everywhere" or "--head" or "--nape" or "--ribs" or "--guess" or "--foretell" or "--socket" or "--wild" or "--rough" or "--places" or "--roots"))
                        {
                            // Keep the spacing and length. Move both lines only if the window reaches them.
                            Vector2[] slit7 = [], along7 = [];
                            bool covered7 = false; double shift7 = 0;
                            foreach (double dx in new[] { 0, .065, -.238 })
                            {
                                shift7 = dx; slit7 = Path7([(.02 + dx, .30), (.10 + dx, .30)], 29);
                                along7 = Path7([(.03 + dx, .34), (.12 + dx, .36)], 29);
                                // A line begins where it would not be taken for the edge.
                                for (int k = 0; k < 12 && Edge6(along7[0], false) is not null; k++) along7 = Path7([(.03 + dx, .39 + .05 * k), (.12 + dx, .41 + .05 * k)], 29);
                                covered7 = slit7.Concat(along7).All(q => Skin6(q) is { Hide: true });
                                Console.WriteLine($"second slit offset {dx * 1000:F0} mm: covered {covered7}");
                                if (covered7) break;
                            }
                            Say2("both strokes lie on intact hide", covered7);
                            Way6(slit7);
                            bool pressed7 = Push7("皮を切る");
                            Say2($"the second slit is only in the hide: button {pressed7}, hide {cut6.Hide}, meat {volume.CutLinks - beforeCut}", pressed7 && cut6.Hide > 0 && volume.CutLinks == beforeCut);
                            for (int k = 0; k < 12 && Edge6(along7[0], false) is not null; k++) along7 = Path7([(.03 + shift7, .39 + .05 * k), (.12 + shift7, .41 + .05 * k)], 29);
                            Way6(along7);
                            Say2($"close along a cut a second line is drawn: {Names7()}", plan6 is not null && Names7() == "皮を切る");
                            Press9(new(.10f, .85f)); if (PullLine6() is [var again0, var again1]) (fromEdge, toEdge) = (again0, again1);
                        }
                        int beforeDrag = Left9(); if (args.Contains("--say")) Console.WriteLine($"pull {fromEdge} to {toEdge}, handle {handle6}, lesson {lesson6}, near {MeatFlank.Near}, on {Skin6(fromEdge)}, edge {Edge6(fromEdge, false)}, knife {AtKnife5(fromEdge)}");
                        if (args.Contains("--careless"))
                        {
                            // As a hand does it: up to 50 of 1080 lines beside the ring, and then any way at all.
                            var wide = new Vector2(16f / 9, 1);
                            var (s7, c7) = MathF.SinCos(careless.NextSingle() * MathF.Tau); fromEdge += new Vector2(c7, s7) * (.015f + .031f * careless.NextSingle()) / wide;
                            var (s8, c8) = MathF.SinCos(careless.NextSingle() * MathF.Tau); toEdge = Vector2.Clamp(fromEdge + new Vector2(c8, s8) * .32f / wide, new(.015f), new(.985f));
                            Console.WriteLine($"careless: {fromEdge * new Vector2(1920, 1080):F0} to {toEdge * new Vector2(1920, 1080):F0}");
                        }
                        if (args.Contains("--dash")) { To(PointerEventKind.Down, fromEdge); Frame(); for (int k = 1; k <= 4; k++) { To(PointerEventKind.Move, Vector2.Lerp(fromEdge, toEdge, k * .09f)); Frame(); } To(PointerEventKind.Up, pointed); drags++; for (int k = 0; k < 200 && rip6 is null; k++) Frame(); for (int k = 0; k < 200 && rip6 is not null; k++) { Frame(); if (k % 12 == 6) Pic9($"d09-dash-{k:D3}"); } } else {
                        Pull7(fromEdge, toEdge, drags == 0 ? 50 : 60); drags++;
                        if (drags == 1) Pic9("d09-peeling"); Near7("d09-peeling-near");
                        To(PointerEventKind.Up, pointed); Frame(); }
                        if (album is not null && drags is 1 or 3)
                        {
                            Still(5); Shot($"{album}-hide-{drags}-fall"); Still(7);
                            Shot($"{album}-hide-{drags}");
                        }
                        else Rest9();
                        Say2($"hide pull {drags}: {beforeDrag} to {Left9()}, meat cut {volume.CutLinks - beforeCut}", Left9() < beforeDrag && volume.CutLinks == beforeCut && soft.LegOff == legWas && Bodies() == bodiesWas);
                        if (args.Contains("--careless") && drags == 1 && right == "" && HideStage6())
                        {
                            int was9 = Left9(); Pull7(On6(-.085, -.40), On6(-.085, -.40) + new Vector2(.12f, .10f), 40); To(PointerEventKind.Up, pointed); Frame(); Rest9();
                            Say2($"drawn from the bare flesh the edge beside it comes: {was9} to {Left9()}", Left9() < was9 && plan6 is null);
                        }
                        if (drags != 1) continue;
                        Pic9("d10-peeled");
                        Say2($"drawn away from the cut, the hide comes: {beforeSkin} to {Left9()}", Left9() < beforeSkin - 40);
                        if (bare)
                        {
                            Shot("b1-peeled"); Say2("the window is bare", Left9() < beforeSkin - 60 && scene.Skin!.Bare(MeatFlank.Place(-.01, -.35), .008f) && volume.CutLinks == beforeCut);
                        }
                    }
                    bool clear = scene.Skin!.Stripped && scene.Skin!.Drawn == 0 && Left9() == 0 && !HideStage6() && volume.CutLinks == beforeCut && soft.LegOff == legWas && Hint6()?.StartsWith("肉を切る") == true;
                    Say2($"hide: {drags} pulls, {frames - startFrame} frames, remaining {Left9()}, {Hint6()}", clear);
                    if (flowIndex >= 0) Say2($"hide within its pulls and 3600 frames: {drags}", drags <= 2 && frames - startFrame <= 3600);
                    Pic9("hide-clear"); if (args.Contains("--reach")) { side6 = MeatFlank.Near > 0 ? .02f : MathF.PI; Go5(All5); Rest9(); Go5(Deer5); Rest9(); Half6(); }
                    return clear;
                }
                int poleIndex9 = servingCheck9 ? serveIndex9 : backCheck9 ? backIndex9 : Array.IndexOf(args, "--pole");
                if (poleIndex9 >= 0)
                {
                    try
                    {
                        bool passed = RunPole9(poleIndex9);
                        if (poleCheck9) Say2($"pole done in {clockOff9.Elapsed.TotalSeconds:F1} s, {frames} normal frames", passed && clockOff9.Elapsed.TotalSeconds <= 280);
                        else Say2($"{args[poleIndex9]} done in {frames} frames", passed);
                        return all;
                    }
                    catch (TimeoutException)
                    {
                        Say2($"pole timeout at frame {frames}", false);
                        return false;
                    }
                    finally { File.WriteAllText(Path.Combine(output!, "report.txt"), report.ToString()); }
                }
                bool RunPole9(int index)
                {
                    if (pole7 is not { } spit9) return false;
                    int seed = index + 1 < args.Length && int.TryParse(args[index + 1], out int number) ? number : 1;
                    bool small = args.Contains("--lump"), hind = args.Contains("--leg"), less = args.Contains("--less"), hairy = args.Contains("--furry");
                    bool whole = !small && !hind && !backCheck9 && (!servingCheck9 || args.Contains("--whole"));
                    var dice = new Random(seed);
                    float Shift(float w) => (dice.NextSingle() * 2 - 1) * w;
                    int original = volume.GrainCount + soft.Swept;
                    Say2($"pole seed {seed}, whole {whole}, hind {hind}, small {small}, less {less}, hide {hairy}, finger {finger}",
                        Flow6() && (servingCheck9 || backCheck9 || whole || small != hind) && (!args.Contains("--finger") || finger));
                    bool Miss(string reason) { Say2(reason, false); Shot("pole-missed"); return false; }
                    void Picture(string name, Vector3 target, float distance, float yaw = 0, float pitch = .24f)
                    {
                        var saved = (scene.Target, scene.Distance, scene.Yaw, scene.Pitch);
                        try
                        {
                            (scene.Target, scene.Distance, scene.Yaw, scene.Pitch) = (target, distance, yaw, pitch);
                            scene.Camera(); Shot("pole-" + name);
                        }
                        finally { (scene.Target, scene.Distance, scene.Yaw, scene.Pitch) = saved; scene.Camera(); }
                    }
                    bool Button(string name, bool wait = true)
                    {
                        if (Buttons7().FirstOrDefault(b => b.Text == name) is not { Do: not null } button)
                            return Miss($"no {name}, view {seenAt}, buttons {string.Join("/", Buttons7().Select(b => b.Text))}");
                        Tap(Middle7(button.At));
                        if (wait) Rest9(650);
                        return true;
                    }
                    void Audit(string stage)
                    {
                        var pieces = soft.OffPieces().ToArray();
                        int counted = pieces.Sum(p => p.Count);
                        bool stable = true;
                        foreach (var q in pieces)
                        {
                            if (q.Piece == soft.NailedPiece) continue;
                            var item = spit9.On(q.Piece);
                            if (item != null)
                            {
                                stable &= q.Asleep && Math.Abs(q.Grams - item.Mass) < Math.Max(.01, .001 * q.Grams);
                                continue;
                            }
                            var mid = Mid5(q.Piece);
                            if (mid.X < -1) continue;
                            float floor = scene.Dish!.Over(mid) ? scene.Dish.Floor : scene.Fire!.OnNet(mid) ? scene.Fire.Top : scene.BoardTop;
                            float distance = q.Bottom - floor;
                            stable &= distance is >= -.012f and <= .016f && float.IsFinite(mid.LengthSquared());
                            float hoof = soft.HoofOverlap(q.Piece);
                            Say2($"{stage} free piece {q.Piece} gap {distance * 1000:F2} mm, {q.Count} grains, asleep {q.Asleep}, " +
                                $"at {mid}, dish {scene.Dish.Over(mid)}, rock depth {q.Deep * 1000:F2} mm, hoof depth {hoof * 1000:F2} mm",
                                distance is >= -.012f and <= .016f && hoof <= .012f);
                        }
                        Say2($"{stage}, {soft.ChipsDropped} trimmings released, {counted} grains + {soft.Swept} swept of {original}, {pieces.Length} pieces, supported {stable}",
                            counted == volume.GrainCount && counted + soft.Swept == original && stable && pieces.Length == soft.Pieces.Count && soft.FiniteOff());
                        Say2($"{stage}, corners {scene.CheckedCorners}, meshes {MeatScene.PartsPeak}, names {scene.CheckedMeshes?.Count}, omitted {scene.Omitted}, food {scene.LostFood}",
                            scene.CheckedCorners is > 0 and <= 524288 && MeatScene.PartsPeak <= 128 && scene.CheckedMeshes?.Count is > 0 and <= 128 && scene.LostFood == 0);
                    }
                    Vector2? Pick(int grain)
                    {
                        int piece = soft.PieceOf(grain);
                        bool Hits(Vector2 p) => p.X is > .02f and < .98f && p.Y is > .02f and < .96f &&
                            scene.Pick(p) is { } hit && soft.PieceOf(hit.Grain) == piece;
                        var centre = Screen(Mid5(piece));
                        if (Hits(centre)) return centre;
                        foreach (var point in scene.Shell(piece).Where((_, n) => n % 47 == 0).Select(Screen).OrderBy(p => Vector2.DistanceSquared(p, centre)).Take(80))
                            if (Hits(point)) return point;
                        return null;
                    }
                    void ClosePole()
                    {
                        if (seenAt == Pole5) Press9(new(.965f, .725f));
                    }
                    bool ReturnToDeer()
                    {
                        if ((servingCheck9 || backCheck9) && seenAt != Deer5)
                            return Button("鹿を切る") && seenAt == Deer5 && !up5 && !armed && asked7 < 0;
                        ClosePole();
                        if (seenAt != Deer5) Press9(Screen(k9.LoinSet.To with { Y = scene.Fire!.Ground + .53f }));
                        if (seenAt != Deer5) Deer7();
                        return seenAt == Deer5;
                    }
                    bool Fit(int before, string name)
                    {
                        if (spit9.Fitting is not { } load) return Miss("no attachment " + name);
                        if (load.Whole)
                        {
                            while (load.Ticks < 15 && spit9.Busy) Frame();
                            Shot("pole-whole-lift");
                            while (load.Ticks < 36 && spit9.Busy) Frame();
                            Shot("pole-whole-carry");
                        }
                        while (load.Ticks < 49 && spit9.Busy) Frame();
                        Shot("pole-" + name + (load.Tied ? "-wrapping" : "-piercing"));
                        for (int n = 0; n < 120 && spit9.Busy; n++) Frame();
                        Rest9(); Shot("pole-" + name + "-fixed");
                        int nodes9 = spit9.Loads.Sum(q => q.Heat.Count), links9 = spit9.Loads.Sum(q => q.Heat.Links);
                        scene.Heat.ReadCorners();
                        int slots9 = scene.Heat.PoleSlots, colours9 = scene.Heat.ColourSlots;
                        Say2($"attached {name}, {load.Ticks} frames, {load.Mass:F1} g, cells {load.Heat.Count}, links {load.Heat.Links}, " +
                            $"all loads {nodes9} cells, {links9} links, {slots9} slots, {colours9} colour corners, heat arrays with preview {168L * nodes9 + 12L * links9 + 48L * slots9 + 20L * colours9} B",
                            load.Prepared && !spit9.Busy && seenAt == Pole5 && spit9.Loads.Count == before + 1 && load.Ticks is >= 60 and <= 120);
                        return true;
                    }
                    bool Saw(bool foot, out int taken, bool upper = false, bool chip = false)
                    {
                        taken = -1;
                        if (!ReturnToDeer()) return Miss("cannot return to the deer");
                        if (!foot && !upper && !chip && !Button("頭側へ")) return false;
                        if (!bow6 && !Button("弓のこ")) return false;
                        float level = foot ? .167f + Shift(.003f) : (upper ? -.154f : -.493f) + Shift(.005f);
                        var set = k9.LoinSet;
                        Vector3 p = new(level, 0, (float)MeatFlank.Half(level).Off);
                        if (foot)
                        {
                            var rod = MeatKitchen.LegBones().MinBy(b => Math.Abs(Math.Clamp(level, Math.Min(b.A.X, b.B.X), Math.Max(b.A.X, b.B.X)) - level));
                            p = (rod.A + (rod.B - rod.A) * ((level - rod.A.X) / (rod.B.X - rod.A.X))).ToVector3();
                            p.Y *= MeatFlank.Near;
                        }
                        var mid = Screen(set.To + Vector3.Transform(p - set.From, set.Turn));
                        float slope = Shift(.03f);
                        Vector2 Path(float x) => mid + new Vector2(x, x * slope);
                        float a = 0, b = 0;
                        while (a > -.16f && OnSide6(Path(a))) a -= .002f;
                        while (b < .16f && OnSide6(Path(b))) b += .002f;
                        if (chip)
                        {
                            var c = On6(.001 + Shift(.004f), -1.02 + Shift(.03f));
                            Way6([.. Enumerable.Range(0, 61).Select(n => c + new Vector2(.026f * MathF.Cos(MathF.Tau * n / 60), .048f * MathF.Sin(MathF.Tau * n / 60)))]);
                        }
                        else Way6([.. Enumerable.Range(0, 46).Select(n => Path(float.Lerp(a - .015f, b + .018f, n / 45f)))]);
                        if (forecast6 is not { Bow: true, Sawn: true, Last: false, Parts: [var part] } || !Push7("切る")) return Miss($"no cut at {level:F3}");
                        for (int n = 0; n < 300 && run6 is not null; n++) Frame();
                        Rest9(); // the drawn meat follows the cut a step later
                        if (lesson6 is not { Hide: false } cue || Ring6(cue.From) is not { } grab) return Miss("no grip on the saw cut");
                        taken = part.Grain;
                        Pull7(grab, grab + new Vector2(.148f, .088f), 54);
                        if (held is not { } h || soft.PieceOf(h.Grain) != soft.PieceOf(taken)) return Miss("sawn piece not held");
                        if (servingCheck9 && (foot || chip))
                        {
                            var dish9 = scene.Dish!;
                            Down7(Screen(new(dish9.Middle.X, dish9.Floor, dish9.Middle.Y)));
                        }
                        else if (backCheck9)
                            Down7(Screen(new(upper ? -.29f : foot ? .08f : .20f, scene.BoardTop, upper ? -.09f : .14f)));
                        else if (servingCheck9)
                        {
                            // The old landing point may now be covered by the platter holding the head and leg.
                            float x = upper ? -.27f : -.16f;
                            if (scene.Dish is { LongPlate: true } tray) x = Math.Max(-.65f, tray.Middle.X - tray.Half.X - .14f);
                            Down7(Screen(new(x, scene.BoardTop, upper ? -.09f : .085f)));
                            if (upper && soft.PieceOf(taken) is >= 0 and var cut)
                            {
                                var wood = scene.Dish!;
                                float deep = soft.ServingPoints(cut, out _).Where(p => wood.Over(p))
                                    .Select(p => (wood.Top(p)?.High ?? scene.BoardTop) - p.Y).DefaultIfEmpty(0f).Max();
                                Say2($"rock beside platter: wood penetration {deep * 1000:F2} mm", Where7(cut) == Rock && deep < .002f);
                            }
                        }
                        else Down7(Screen(new(foot ? -.26f + Shift(.03f) : .24f, scene.BoardTop, .12f + Shift(.04f))));
                        return !InDeer() || soft.PieceOf(taken) != soft.NailedPiece;
                    }
                    var guests = new List<int>();
                    bool InPicture(Vector3 p, Matrix4x4 view)
                    {
                        var q = Vector4.Transform(new Vector4(p, 1), view);
                        return Math.Max(Math.Abs(q.X), Math.Abs(q.Y)) < q.W;
                    }
                    bool RimVisible(Matrix4x4 view)
                    {
                        var d = scene.Dish!;
                        return Enumerable.Range(0, 80).All(n =>
                        {
                            var p = d.RimPoint(n / 80f);
                            return InPicture(p, view) && InPicture(p with { Y = d.Base }, view);
                        });
                    }
                    bool HeadLeft(Matrix4x4 view)
                    {
                        if (soft.FacePoints is not { } face || soft.BoneOf(soft.SkullGrain) is not { } skull) return false;
                        Vector2 Project(Vector3 v)
                        {
                            var p = Vector4.Transform(new Vector4(skull.ToWorld(v), 1), view);
                            return new(p.X / p.W, p.Y / p.W);
                        }
                        var nose = face[0].MinBy(q => q.X);
                        var tip = Project(nose);
                        var eye = Project(face[5][0]);
                        return tip.X < eye.X && tip.X < 0 &&
                            face[1].Any(q => Project(q).Y < eye.Y) && face[2].Any(q => Project(q).Y < eye.Y);
                    }
                    Vector2 previousHalf = default;
                    var settled = new Dictionary<int, Vector3>();
                    bool InspectPlate(string name, int grain)
                    {
                        guests.Add(grain);
                        int[] ids = [.. guests.Select(soft.PieceOf)];
                        if (ids.Any(id => !soft.IsServed(id)) || ids.Distinct().Count() != guests.Count)
                            return Miss($"missing {name}, ids {string.Join("/", ids)}, on plate {soft.ServedCount}");
                        var start = ids.ToDictionary(id => id, id => soft.ServingPoints(id, out _));
                        Still(300); Shot("serve-" + name);
                        var view = scene.Camera().ViewProjection;
                        var d = scene.Dish!;
                        Say2($"{name}: wood {2 * d.Half.X:F3} x {2 * d.Half.Y:F3} m; rim visible, previous servings stationary",
                            d.LongPlate && RimVisible(view) && Math.Abs(d.Base - scene.BoardTop) < .0005f &&
                            d.Half.X >= previousHalf.X && d.Half.Y >= previousHalf.Y &&
                            settled.All(kv => Vector3.Distance(kv.Value, soft.At(kv.Key)) < .0005f));
                        var surface = d.ShadedWood(MeatScene.Hash, soft);
                        float shade = surface.VertexColors!.Min(c => c.X);
                        Say2($"{name}: darkest wood under serving {shade:F3}, stationary shade reused",
                            shade is >= .14f and < .99f && ReferenceEquals(surface, d.ShadedWood(MeatScene.Hash, soft)));
                        previousHalf = d.Half; settled[grain] = soft.At(grain);
                        var (handle, blade, back) = Lying();
                        float belowKnife = 9;
                        for (int i = 0; i <= 22; i++)
                            for (int j = 0; j <= 4; j++)
                            {
                                var p = Vector3.Lerp(handle, blade, i / 22f) - back * (.035f * j / 4);
                                float lower = p.Y - (i <= 7 ? .0074f : .0022f);
                                belowKnife = Math.Min(belowKnife, lower - (d.Top(p)?.High ?? scene.BoardTop));
                            }
                        Say2($"{name}: clearance under knife {1000 * belowKnife:F2} mm", belowKnife >= -.0001f);
                        if (name is "head" or "whole") Say2($"{name}: muzzle left, antlers up", HeadLeft(view));
                        var items = soft.OffPieces(measurePlate: true).ToArray();
                        int correct = 0;
                        foreach (var id in ids)
                        {
                            if (!soft.IsServed(id)) return Miss($"lost piece {id} during {name}");
                            var points = soft.ServingPoints(id, out int fleshCount);
                            float contact = float.MaxValue, drift = 0, depth = 0;
                            int outside = 0, offWood = 0;
                            var lo = new Vector2(9); var hi = new Vector2(-9);
                            var earlier = start[id];
                            for (int n = 0; n < points.Count; n++)
                            {
                                var p = points[n];
                                contact = Math.Min(contact, soft.ServingGap(id, p));
                                float floor = scene.Dish!.Top(p)?.High ?? scene.BoardTop;
                                if (scene.Fire!.OnNet(p)) floor = Math.Max(floor, scene.Fire.Top);
                                depth = Math.Max(depth, floor - p.Y);
                                if (n < earlier.Count) drift = Math.Max(drift, Vector3.Distance(earlier[n], p));
                                if (!InPicture(p, view)) outside++;
                                if (!d.Over(p)) offWood++;
                                lo = Vector2.Min(lo, new(p.X, p.Z)); hi = Vector2.Max(hi, new(p.X, p.Z));
                            }
                            Say2($"{name}: piece {id}, {offWood} points beyond the rim", offWood == 0);
                            if (name == "whole")
                            {
                                var margin = d.Half - (hi - lo) * .5f;
                                Say2($"whole: margin {margin * 1000} mm, centred",
                                    margin.X is >= .050f and <= .080f && margin.Y is >= .050f and <= .080f &&
                                    Vector2.Distance((lo + hi) * .5f, d.Middle) < .002f);
                            }
                            var item = items.FirstOrDefault(q => q.Piece == id);
                            bool asleep = item.Asleep;
                            if (Where7(id) == Plate && guests.Any(g => soft.PieceOf(g) == id && OnPlate(g)) &&
                                Lying6().Any(l => soft.PieceOf(l.Grain) == id)) correct++;
                            Say2($"{name} +300 piece {id} shell {fleshCount} extras {points.Count - fleshCount}, " +
                                $"plate centre to meat (horizontal) {item.MeatDistance * 1000:F2} mm, " +
                                $"depth {depth * 1000:F2} gap {contact * 1000:F2} drift {drift * 1000:F3} mm, asleep {asleep}, outside {outside}",
                                points.Count == earlier.Count && points.Count > 0 && asleep && outside == 0 && (item.MeatDistance <= .060f || d.LongPlate && guests.Count > 1 && offWood == 0) /* on a platter pieces lie side by side, all of each on the wood */ &&
                                depth < .002f && contact is >= -.002f and <= .005f && drift < .0005f);
                        }
                        Say2($"{name} plate {correct}/{guests.Count}, offered {plated7}, corners {scene.CheckedCorners}, meshes {MeatScene.PartsPeak}",
                            correct == guests.Count && plated7 == correct && soft.ServedCount == correct && seenAt == Dish5 &&
                            Done7().Any(b => b.Text == "これで完成") && soft.FiniteOff() && scene.CheckedCorners is > 0 and <= 524288 &&
                            MeatScene.PartsPeak <= 128 && scene.CheckedMeshes?.Count is > 0 and <= 128 && scene.LostFood == 0);
                        return true;
                    }
                    bool CompletePlate()
                    {
                        if (!Button("これで完成", false)) return false;
                        Still(Math.Max(0, PullFrames7 / 2 - ending));
                        Say2("silent pull back", done7 && !Ended() && glide != null && FreeOverlay() == null);
                        Shot("serve-pull");
                        Still(Math.Max(0, PullFrames7 - ending));
                        var view = scene.Camera().ViewProjection;
                        Say2("whole platter in view without controls", glide == null && RimVisible(view) && FreeOverlay() == null &&
                            (!whole || HeadLeft(view) && InPicture(spit9.Coal, view)));
                        int steam = scene.Smoke.PlateWisps;
                        bool ready = verdict7!.Core is >= MeatGauge.Ready - 1 and < MeatGauge.Late + .5f;
                        Say2($"platter core {verdict7.Core:F2}, {steam} steam wisps",
                            ready ? (!whole || steam is 2 or 3) : steam == 0);
                        Shot("serve-wide");
                        if (whole && !finger)
                        {
                            Still(HoldFrames7 - 1);
                            Say2("one and a half seconds clear", !Ended() && FreeOverlay() == null && scene.Camera().ViewProjection == view);
                            Frame();
                        }
                        else
                        {
                            Tap(Middle7(MeatWords.OnwardAt));
                            Say2("press reveals controls without activating them", Ended() && done7 && !leaving);
                        }
                        Shot("serve-finished");
                        var row = MeatWords.FinishKeys(false);
                        Tap(Middle7(MeatWords.AnewAt));
                        Say2("three visible keys only; hidden restart inactive", Ended() && !leaving && reviewAt7 < 0 &&
                            FreeOverlay() != null && row.Length == 3 && row.All(b => b.Box.Height * 390 / 1080 >= 44) &&
                            PhotoOverlay7() == null && MeatWords.FinishKeys(true).All(b => b.Box.Height * 390 / 1080 >= 44));
                        photo9 = true;
                        try { Shot("serve-photo"); } finally { photo9 = false; }
                        if (servingCheck9 && !hairy)
                        {
                            MeatAlbum.Aside = Path.Combine(output!, "photos");
                            Press9(Middle7(MeatWords.ShootAt)); Still(2);
                            Say2($"the finished dish is photographed: {Path.GetFileName(MeatAlbum.Last)}, {verdict7}", File.Exists(MeatAlbum.Last) && new FileInfo(MeatAlbum.Last).Length > 100000 && done7 && Ended());
                        }
                        Tap(Middle7(MeatWords.ReviewAt)); Still(55); Shot("serve-review");
                        Say2("review shows stars, album and restart", reviewAt7 >= 0 && PhotoOverlay7() != null &&
                            MeatWords.FinishKeys(true).Length == 5 && !leaving);
                        Tap(Middle7(MeatWords.ReviewAt));
                        Say2("review folded, clean photograph again", reviewAt7 < 0 && PhotoOverlay7() == null && !leaving);
                        Say2($"finished with {guests.Count} items", done7 && Ended() && seenAt == Dish5 &&
                            guests.All(g => OnPlate(g) && soft.ServingPoints(soft.PieceOf(g), out _).All(p => InPicture(p, view))));
                        Press9(Middle7(MeatWords.OnwardAt));
                        Say2("resume the same plate", !leaving && !done7 && ending < 0 && seenAt == Work5 &&
                            guests.All(OnPlate) && scene.Kitchen!.Portrait == null);
                        Say2("no portrait steam after continuing", scene.Smoke.PlateWisps == 0);
                        return all;
                    }
                    bool Ask(int grain, string name, bool wait = true)
                    {
                        if (Pick(grain) is not { } at) return Miss($"no visible piece {grain} for {name}");
                        Press9(at);
                        return (asked7 >= 0 && soft.PieceOf(asked7) == soft.PieceOf(grain) || Miss($"wrong piece at {at}")) && Button(name, wait);
                    }
                    if (plateIndex9 >= 0)
                    {
                        if (!Strip7() || !Button("背中側へ") || !Button("反対側へ") || !Strip7() || !Button("お腹側へ") || !Button("横側へ")) return false;
                        int ServeCut(int i)
                        {
                            if (i == 4) return Saw(false, out int head) && Ask(head, "皿にのせる") ? head : -1;
                            if (!ReturnToDeer()) return -1;
                            double x = (i == 0 ? .066 : i == 3 ? -.01 : -.01 - .103 * i) + Shift(.0015f);
                            double side = (i == 0 ? -.52 : -.35) + Shift(.012f);
                            Way6(Round6(x, side, .033, .028, 44));
                            if (forecast6?.Parts.FirstOrDefault() is not { } cut || !Push7("切る")) return -1;
                            Draw();
                            var grip = lesson6 is { } cue && Ring6(cue.From) is { } ring ? ring : On6(x, side);
                            Pull7(grip, grip + new Vector2(.21f, .06f), 62);
                            if (held is not { } h || soft.PieceOf(h.Grain) != soft.PieceOf(cut.Grain)) return -1;
                            var d = scene.Dish!;
                            Down7(Screen(new(d.Middle.X, d.Floor, d.Middle.Y)));
                            return seenAt == Dish5 && OnPlate(cut.Grain) ? cut.Grain : -1;
                        }
                        return new MeatPlateChecks(scene, volume, Screen, ServeCut, (kind, p) => To(kind, p), Press9,
                            name => Button(name), p => Buttons7().Any(b => MeatWords.Inside(b.At, p)), () => asked7,
                            Frame, Draw, Shot, Say2).Run();
                    }
                    if (backCheck9)
                    {
                        Shot("back-deer");
                        if (!Button("調理場へ", false)) return false;
                        Still(4);
                        var centre9 = scene.Target;
                        bool moving = glide != null && seenAt == Work5;
                        Shot("back-interrupt");
                        if (!Button("鹿を切る", false)) return false;
                        Say2("redirect during travel", moving && seenAt == Deer5 && glide != null &&
                            Vector3.Distance(centre9, glideTo.Target) > .01f);
                        Rest9();
                    }
                    // Change the view by touch. Only the detail photographs borrow the camera.
                    Press9(new(.075f, .44f));
                    if (backCheck9)
                    {
                        Shot("back-all");
                        if (seenAt != All5 || !ReturnToDeer()) return Miss("no route from overview");
                        Press9(new(.075f, .44f));
                    }
                    if (seenAt == All5) Press9(Screen(new(.25f, scene.BoardTop, -.31f)));
                    if (seenAt != Work5) return Miss("cannot see the empty rack");
                    Shot("pole-work-empty");
                    if (backCheck9)
                    {
                        var plate9 = scene.Dish!;
                        Press9(Screen(new(plate9.Middle.X, plate9.Floor, plate9.Middle.Y)));
                        if (seenAt != Dish5) return Miss("cannot approach the empty plate");
                        Shot("back-empty-plate");
                        Press9(new(.075f, .44f));
                        if (seenAt != Work5) return Miss("cannot step back from the plate");
                        var net9 = scene.Fire!;
                        Press9(Screen(new(net9.NetMiddle.X, net9.Top, net9.NetMiddle.Y)));
                        if (seenAt != Fire5) return Miss("cannot approach the empty grate");
                        Shot("back-empty-grate");
                        Press9(new(.075f, .44f));
                        if (seenAt != Work5) return Miss("cannot step back from the grate");
                    }
                    bool Visible(Vector3 at) => Screen(at) is { X: > 0 and < 1, Y: > 0 and < 1 } v && !MeatWords.Inside(EndAt, v);
                    Say2("both ends of the rack and the handle in view", Visible(spit9.Centre - Vector3.UnitX * MeatPole.End) &&
                        Visible(spit9.Centre + Vector3.UnitX * MeatPole.End) && Visible(spit9.Handle + .10f * Vector3.UnitY));
                    Press9(Screen(spit9.Centre));
                    if (seenAt != Pole5) return Miss("cannot focus on the shaft");
                    Shot("pole-empty");
                    Picture("post", spit9.Centre - Vector3.UnitX * MeatPole.Post, .50f, -.37f);
                    if (!ReturnToDeer()) return Miss("cannot get back from the shaft");
                    if (!hairy)
                    {
                        if (!Strip7()) return false;
                        if ((whole || servingCheck9 || backCheck9) && (!Button("背中側へ") || !Button("反対側へ") || !Strip7() || !Button("お腹側へ") || !Button("横側へ"))) return false;
                    }
                    if (servingCheck9 && !whole)
                    {
                        return Saw(false, out int head9) && Ask(head9, "皿にのせる") && InspectPlate("head", head9) &&
                            Saw(true, out int hind9) && InspectPlate("leg-drag", hind9) &&
                            Saw(false, out int trunk9, upper: true) && Ask(trunk9, "皿にのせる") && InspectPlate("upper", trunk9) &&
                            Saw(false, out int bit9, chip: true) && InspectPlate("small-drag", bit9) && CompletePlate();
                    }
                    if (backCheck9)
                    {
                        bool Back(string label, int view)
                        {
                            Shot("back-" + label);
                            bool open = seenAt == view && Route7().Any(b => b.Text == "鹿を切る");
                            if (!open || !ReturnToDeer()) return Miss($"cannot return from {label}, view {seenAt}");
                            Shot("back-" + label + "-deer");
                            Say2($"back from {label}, knife {up5}, asked {asked7}, holding {soft.Holding}",
                                !soft.Holding && held == null && !up5 && !armed && asked7 < 0 && seenAt == Deer5 &&
                                Route7().Any(b => b.Text == "調理場へ"));
                            return true;
                        }
                        bool Slice(double x, bool aside, out int grain)
                        {
                            grain = -1;
                            Way6(Round6(x, -.35, .042, .031, 44));
                            if (forecast6?.Parts.FirstOrDefault() is not { } cut || !Push7("切る"))
                                return Miss($"no knife cut at {x}");
                            grain = cut.Grain;
                            Draw(); // the check draws rarely: press on the meat as it hangs now
                            var grip = lesson6 is { } cue && Ring6(cue.From) is { } ring ? ring : On6(x, -.35);
                            Pull7(grip, grip + new Vector2(.22f, .06f), 70);
                            if (held == null) return Miss("could not take the new cut");
                            Down7(aside ? Screen(new(.105f, scene.BoardTop, -.11f)) : Rock7());
                            Say2($"detached at {x} after returning", seenAt == Work5 && Out5(soft.PieceOf(grain)));
                            return true;
                        }
                        if (!Button("調理場へ")) return false;
                        Shot("back-exposed");
                        Vector2 exposed = default;
                        for (int y = 7; y <= 17 && exposed == default; y++)
                            for (int x = 12; x <= 21; x++)
                            {
                                var p = new Vector2(x / 64f, y / 54f);
                                if (scene.Pick(p) is { } hit && soft.PieceOf(hit.Grain) == soft.NailedPiece)
                                { exposed = p; break; }
                            }
                        if (exposed == default) return Miss("cannot find bare hanging meat in work view");
                        To(PointerEventKind.Down, exposed); Frame();
                        exposed.X += .003f; To(PointerEventKind.Move, exposed); Frame();
                        bool untouched = hand.Grain < 0 && !soft.Holding && held == null;
                        To(PointerEventKind.Up, exposed); Frame(); Rest9(); Shot("back-tap");
                        Say2($"tap hanging meat at {exposed}", untouched && seenAt == Deer5 && asked7 < 0 && !soft.Holding);
                        if (!Slice(-.01, false, out int lump9)) return false;
                        if (Pick(lump9) is not { } menuAt) return Miss("no visible cut for the menu");
                        Tap(menuAt); Rest9();
                        if (asked7 < 0 || soft.PieceOf(asked7) != soft.PieceOf(lump9) || Asked7().Count == 0)
                            return Miss("cut menu did not open");
                        if (!Back("menu", Work5) || !Button("調理場へ")) return false;
                        Press9(Screen(new(.26f, scene.BoardTop, .13f)));
                        if (!Back("rock", Rock5) || !Slice(-.113, true, out _)) return false;
                        if (!Ask(lump9, "切り分ける") || !up5) return Miss("knife not in hand");
                        var centre9 = Screen(Mid5(soft.PieceOf(lump9)) with { Y = scene.Target.Y });
                        int bodies9 = Bodies();
                        Way6([.. Enumerable.Range(0, 41).Select(n => Vector2.Clamp(centre9 + new Vector2(0, .32f) *
                            (n / 20f - 1), new(.02f), new(.98f)))]);
                        if (forecast6?.Parts.FirstOrDefault() is not { } steak9 || !Push7("切る")) return Miss("no board cut");
                        Still(60);
                        Say2($"knife split {bodies9} -> {Bodies()}", Bodies() > bodies9 && up5);
                        if (!Back("knife", Rock5) || !Saw(false, out int head9)) return false;
                        Shot("back-head-off");
                        Say2("head separated", soft.PieceOf(head9) != soft.NailedPiece && Out5(soft.PieceOf(head9)));
                        if (!Ask(steak9.Grain, "網で焼く")) return false;
                        Still(45);
                        var fire9 = scene.Fire!;
                        // Tap a bare end of the grate, outside the finger tolerance of every cut.
                        Vector2 bare = default;
                        foreach (float x in new[] { .105f, -.105f, .135f, -.135f, .15f, -.15f })
                        {
                            var p = Screen(new(fire9.NetMiddle.X + x, fire9.Top, fire9.NetMiddle.Y));
                            if (!ByGrate(p) || ByRock5(p) || scene.Pick(p) != null ||
                                scene.Beside(p, 16f / 9).Values.Any(hit => hit.Far < .05f)) continue;
                            bare = p;
                            break;
                        }
                        if (bare == default) return Miss("no bare end of the grate");
                        Tap(bare); Rest9();
                        float heat9 = steak9.Own.Max(i => scene.Heat.Temperature[i]);
                        if (!Back("fire", Fire5) || !Saw(true, out _)) return false;
                        Say2($"cooking continued from {heat9:F1} C", Where7(soft.PieceOf(steak9.Grain)) == Grate &&
                            steak9.Own.Max(i => scene.Heat.Temperature[i]) > heat9);
                        if (!Ask(steak9.Grain, "皿にのせる")) return false;
                        Say2("plate offers completion", Done7().Count == 2 && OnPlate(steak9.Grain));
                        if (!Back("dish", Dish5) || !Saw(false, out int trunk9, upper: true)) return false;
                        Shot("back-upper-off");
                        if (!Ask(trunk9, "竿で焼く", false)) return false;
                        if (spit9.Fitting == null && !Button("ロープでくくる", false)) return false;
                        if (!Fit(0, "back")) return false;
                        Press9(Screen(spit9.Handle));
                        float angle9 = spit9.Angle;
                        if (!Back("turning", Pole5)) return false;
                        Say2("pole turning with upper body removed", spit9.Auto && spit9.Angle != angle9 &&
                            spit9.On(soft.PieceOf(trunk9)) != null && InDeer());
                        if (!Saw(false, out int final9, chip: true)) return false;
                        Shot("back-recut");
                        Say2($"cut remaining deer, {flights9} flights", Out5(soft.PieceOf(final9)) && flights9 > 0 &&
                            flightFrame9 < 0 && soft.FiniteOff() && OnPlate(steak9.Grain));
                        return all;
                    }
                    int joint = -1;
                    if ((hind || less) && !Saw(true, out joint)) return false;
                    if (less && (!Saw(false, out int skull) || soft.PieceOf(skull) == soft.NailedPiece || !ReturnToDeer())) return false;
                    if (whole)
                    {
                        if (seenAt != Deer5 || !Button("丸焼きにする", false) || !Fit(0, "whole")) return false;
                        if (servingCheck9) Say2("no route after unhooking", !InDeer() && Route7().Length == 0);
                        var body = spit9.Loads.Single();
                        int owner = soft.PieceOf(body.Grain);
                        Say2($"body, {body.Ankles.Count} feet, skin {body.Hair}, head {soft.PieceOf(soft.SkullGrain) == owner}",
                            !soft.Nailed && soft.ReleasedBody && body.Tied && body.Hair == hairy &&
                            body.Ankles.Count == (less ? 3 : 4) && (soft.PieceOf(soft.SkullGrain) == owner) == !less &&
                            (!less || soft.PieceOf(joint) != owner));
                    }
                    else if (hind)
                    {
                        if (Pick(joint) is not { } grab) return Miss("no hind leg on the rock");
                        var bars = Corners(); var over = (bars[0] + bars[1] + bars[2] + bars[3]) * .25f;
                        Pull7(grab, over, 36);
                        Say2($"oversized leg, {span6}, {Hint6()}", held != null && Hint6()?.Contains("網には大きい") == true);
                        Shot("pole-leg-too-wide");
                        var target = Screen(spit9.Centre + new Vector3(Shift(.17f), -.03f, 0));
                        for (int n = 1; n <= 25; n++) { To(PointerEventKind.Move, Vector2.Lerp(over, target, n / 25f)); Frame(); }
                        To(PointerEventKind.Up, target); Frame();
                        if (!Fit(0, "leg")) return false;
                        Say2("the leg is tied", spit9.Loads[0].Tied && spit9.Loads[0].Ankles.Count == 1);
                    }
                    else
                    {
                        for (int i = 0; i < 3; i++)
                        {
                            if (!ReturnToDeer()) return Miss("no view for the next lump");
                            // The first cut needs a thick boneless centre. Keep the two thin rib cuts.
                            double x = (i == 0 ? .066 : -.01 - .103 * i) + Shift(.003f);
                            double side = i == 0 ? -.52 : -.35;
                            Way6(Round6(x, side + Shift(.015f), i == 0 ? .050 : .042, i == 0 ? .047 : .031, 44));
                            if (forecast6?.Parts.FirstOrDefault() is not { } cut || !Push7("切る")) return Miss($"missing lump {i}");
                            Draw(); // the check draws rarely: press on the meat as it hangs now
                            var grip = lesson6 is { } cue && Ring6(cue.From) is { } ring ? ring : On6(x, side);
                            Pull7(grip, grip + new Vector2(.21f, .06f), 62);
                            Down7(Rock7() + new Vector2(Shift(.03f), .015f));
                            if (Pick(cut.Grain) is not { } pick) return Miss("cannot find detached meat");
                            Press9(pick);
                            if (!Button("竿で焼く", false)) return false;
                            if (spit9.Fitting == null)
                            {
                                Say2("both fastenings offered", Asked7().Select(q => q.Text).SequenceEqual(["棒に刺す", "ロープでくくる"]));
                                if (!Button(i == 0 ? "棒に刺す" : "ロープでくくる", false)) return false;
                            }
                            if (!Fit(i, $"lump-{i}")) return false;
                        }
                        Say2("three side by side, both fastening methods", spit9.Loads.Count == 3 && spit9.Loads.Any(q => !q.Tied) && spit9.Loads.Any(q => q.Tied));
                        if (!ReturnToDeer() || !Button("丸焼きにする")) return false;
                        Say2($"no free span, {Hint6()}", InDeer() && spit9.Loads.Count == 3 && Hint6()?.Contains("空き") == true);
                        Shot("pole-full");
                        Press9(new(.075f, .44f));
                        if (seenAt == All5) Press9(Screen(new(.25f, scene.BoardTop, -.31f)));
                        Press9(Screen(spit9.Centre + new Vector3(.54f, 0, 0)));
                        if (seenAt != Pole5) return Miss("cannot return to the three pieces");
                    }
                    var first = spit9.Loads[^1]; var heat = first.Heat;
                    Picture("work-loaded", View5(Work5).Target, View5(Work5).Distance, View5(Work5).Yaw, View5(Work5).Pitch);
                    spit9.CheckGeometry(Say2); Audit("attached");
                    var tie = spit9.Loads.SelectMany(t => t.Ties).FirstOrDefault();
                    if (tie != null) Picture("knot", spit9.Centre + tie.Path[^1], .32f, -.23f, .36f);
                    float start = spit9.Angle;
                    for (int i = 1; i <= 4; i++)
                    {
                        Vector2 grip = i == 1 ? Screen(spit9.Middle(first)) : Screen(spit9.Handle);
                        Drag(grip, grip + new Vector2(0, .15f), 12);
                        float expected = start + i * MathF.PI * .5f, angle = spit9.Angle;
                        Still(4);
                        Say2($"quarter {i}, angle {angle:F3}, stopped", !spit9.Auto && angle == spit9.Angle && Math.Abs(MathF.IEEERemainder(angle - expected, MathF.Tau)) < .025f);
                        Shot($"pole-turn-{i}");
                    }
                    // Fast forward only the thermal clock and shaft. All gestures use MapTouch.
                    void Until(float second, Func<bool> enough)
                    {
                        for (int n = 0; n < 60 * 600 && heat.Elapsed < second && !enough(); n++)
                        {
                            if (n % 300 == 0)
                            {
                                if (clockOff9.Elapsed.TotalSeconds > 275) throw new TimeoutException();
                                window.PumpEvents();
                            }
                            PoleTick7(false);
                        }
                        Still(22);
                    }
                    float before = heat.Elapsed;
                    Until(before + (small ? 28 : hind ? 65 : 115), () => heat.Bottom > .015f);
                    float fixedDiff = heat.Bottom - heat.Top;
                    Say2($"stationary {heat.Elapsed:F1}s, top/bottom {heat.Top:F4}/{heat.Bottom:F4}", fixedDiff > .001f && heat.Top < .25f * heat.Bottom);
                    Say2($"told that one side only browns: {Hint6()}", Hint6()?.Contains("満遍なく") == true);
                    Shot("pole-still");
                    if (!Button("回し続ける", false) || !spit9.Auto) return Miss("the button did not turn it");
                    float spun9 = spit9.Angle; Still(30);
                    Say2("the button turns it", MathF.Abs(MathF.IEEERemainder(spit9.Angle - spun9, MathF.Tau)) > .1f);
                    if (!Button("止める", false) || spit9.Auto) return Miss("the button did not stop it");
                    Press9(Screen(spit9.Handle));
                    if (!spit9.Auto) return Miss("handle did not turn");
                    float when = heat.Elapsed, remain = first.Card.Left;
                    float promised = remain > 10 ? 5 * MathF.Floor(remain / 5 + .5f) : MathF.Ceiling(remain);
                    Shot("pole-time");
                    Say2($"initial estimate {promised:F1}s at {when:F1}s, tempo {heat.Tempo:F3}", promised > 0 &&
                        timersAt7.Any(c => c.OnPole && c.Name == (first.Whole ? "鹿の丸焼き" : "鹿肉") +
                            (first.Mass >= 1000 ? $"　{first.Mass / 1000:F1}kg" : $"{first.Mass:F0}g") && c.Line.Contains(Span(remain))));
                    float until = when + promised;
                    for (int n = 1; n <= 3; n++)
                    {
                        Until(n == 3 ? 550 : float.Lerp(when, until, n / 3f), () => first.Card.Core >= MeatGauge.Ready);
                        Shot($"pole-heat-{n}");
                        if (n == 2)
                        {
                            int previous = heat.Drops, hits = scene.Juice.Fallen, ownHits = heat.Hits;
                            bool neck = false;
                            for (int k = 0; k < 150 && heat.Drops == previous; k++, Frame())
                            {
                                if (neck || heat.Neck < 3.6f) continue;
                                Shot("pole-drip-wide");
                                Picture("drip-neck", heat.Outlet - Vector3.UnitY * .04f, .40f, 0, .09f);
                                neck = true;
                            }
                            Still(5); Picture("fire-drips", heat.Outlet - Vector3.UnitY * .12f, .84f, 0, .08f);
                            Still(16);
                            Picture("drip-flare", heat.Outlet with { Y = spit9.Coal.Y + .09f }, .66f, 0, .16f);
                            Say2($"drops {heat.Drops}, fallen {scene.Juice.Fallen}, this load hit {heat.Hits}",
                                heat.Drops > previous && scene.Juice.Fallen > hits && heat.Hits > ownHits);
                        }
                    }
                    float seconds = heat.Elapsed, actual = seconds - when, error = Math.Abs(promised - actual) / Math.Max(.1f, actual);
                    float top = heat.Top, bottom = heat.Bottom;
                    Say2($"core {first.Card.Core:F2}, {seconds:F1}s, predicted {promised:F1}s / actual {actual:F1}s, error {error:P1}",
                        first.Card.Core >= MeatGauge.Ready && error <= .30f && (small || (hind ? seconds is >= 180 and <= 240 : seconds is >= 360 and <= 480)));
                    Say2($"turning top/bottom {top:F3}/{bottom:F3}", Math.Min(top, bottom) > 0 && Math.Abs(top - bottom) <= .30f * Math.Max(top, bottom));
                    if (hairy) Say2($"hair {scene.Pelts?.Singed7:F3}", scene.Pelts?.Singed7 > .1f);
                    Picture("roasted", spit9.Middle(first), .52f, -.19f, .34f);
                    Press9(Screen(spit9.Handle));
                    Say2("the second tap stops it", !spit9.Auto);
                    Audit("roasted");
                    if (small) return all;
                    Press9(Screen(spit9.Middle(first)));
                    if (servingCheck9)
                    {
                        if (!Button("皿にのせる") || spit9.Occupied || !InspectPlate("whole", first.Grain) || !CompletePlate())
                            return Miss("whole roast serving");
                        if (!Ask(first.Grain, "切り分ける") || !up5 || !Button("包丁を置く")) return Miss("no knife after continuing");
                        if (!Ask(first.Grain, "岩にのせる")) return false;
                        var dish9 = scene.Dish!;
                        Say2("empty bowl restored, roast on stone", !dish9.LongPlate && dish9.Middle == dish9.Home &&
                            dish9.Half == new Vector2(MeatDish.Edge) && soft.ServedCount == 0 && Where7(soft.PieceOf(first.Grain)) == Rock);
                        Say2("no lingering roast shadow", dish9.ShadedWood(MeatScene.Hash, soft).VertexColors!.All(c => c.X == 1));
                        Shot("serve-unloaded");
                    }
                    else if (!Button("岩にのせる")) return false;
                    Still(50); Shot("pole-back-on-rock");
                    if (whole)
                    {
                        var laid9 = soft.BoundsOf(soft.PieceOf(first.Grain), Quaternion.Identity, default);
                        float room9 = scene.Dish!.Middle.X - MeatDish.Edge - laid9.High.X;
                        Say2($"dish clearance after unfolding {room9 * 1000:F1} mm", room9 >= 0);
                    }
                    if (spit9.Occupied || Pick(first.Grain) is not { } cutAt) return Miss("no roast to cut on the rock");
                    Press9(cutAt);
                    if (scene.Hidden7(soft.PieceOf(first.Grain)))
                    {
                        if (!Button("皮をはぐ")) return false;
                        Still(65); Press9(cutAt);
                    }
                    if (!Button("切り分ける") || !up5) return Miss("no knife");
                    int owner9 = soft.PieceOf(first.Grain);
                    float slice = (hind ? .222f : -.025f) + Shift(.003f);
                    var middle = volume.Some(7).Where(i => volume.Inside[i] && soft.PieceOf(i) == owner9 && volume.IsBone(i))
                        .DefaultIfEmpty(-1).MinBy(i => i < 0 ? double.MaxValue : Math.Abs(At6(i).X - slice) + .002f * Math.Abs(At6(i).Z));
                    if (middle < 0) return Miss("no bone in the roast to cut on the rock");
                    var point = soft.At(middle) with { Y = scene.Target.Y };
                    var direction = Vector3.Transform(Vector3.UnitZ, soft.BoneOf(middle)?.Pose.Turn ?? Quaternion.Identity) with { Y = 0 };
                    direction = Vector3.Normalize(direction) * .17f;
                    Way6([.. Enumerable.Range(0, 49).Select(n => Vector2.Clamp(Screen(point + (n / 24f - 1) * direction), new(.024f), new(.975f)))]);
                    if (forecast6 is not { Parts.Count: > 0 } plan) return Miss("no board forecast");
                    var edges = plan.Stroke.Edges.Where(e => soft.PieceOf(e.Low) == owner9).ToArray();
                    var originalHeat = edges.DistinctBy(e => (e.Low, e.Axis)).ToDictionary(e => (e.Low, e.Axis), e => scene.Heat.PeakAt(e.Low));
                    if (!Push7("切る")) return Miss("no confirmed cut");
                    Still(60); Shot("pole-cut");
                    var parted = edges.Where(e => soft.PieceOf(e.Low) >= 0 && soft.PieceOf(e.Low + volume.Step(e.Axis)) >= 0 &&
                        soft.PieceOf(e.Low) != soft.PieceOf(e.Low + volume.Step(e.Axis)) && !volume.Linked(e.Low, e.Axis)).ToArray();
                    if (parted.Length == 0) return Miss("no open cross-section");
                    int colored = parted.Count(e => scene.Heat.FromRoast(e.Low, At6(e.Low), out var look) && look.Cooked > 0);
                    Say2($"cut surface, {colored}/{parted.Length} cooked, heat retained", colored > 0 &&
                        parted.All(e => scene.Heat.PeakAt(e.Low) + .01f >= originalHeat[(e.Low, e.Axis)]));
                    int open = parted[parted.Length / 2].Low;
                    Picture("cut-face", soft.At(open), .34f, 1.24f, .69f);
                    if (hind)
                    {
                        if (!Button("包丁を置く")) return false;
                        foreach (int bit in parted.SelectMany(e => new[] { e.Low, e.Low + volume.Step(e.Axis) }).DistinctBy(soft.PieceOf).OrderBy(Grams))
                        {
                            if (TooWide6(Plate, Size6(soft.PieceOf(bit), Quaternion.Identity)) || Pick(bit) is not { } there) continue;
                            Press9(there);
                            if (!Button("皿にのせる")) return false;
                            Still(60); Shot("pole-plate");
                            Say2("served the cooked slice", Where7(soft.PieceOf(bit)) == Plate);
                            Audit("served");
                            return all;
                        }
                        return Miss("no slice for the plate");
                    }
                    Audit("carved");
                    return all;
                }
                if (offIndex9 >= 0)
                {
                    runningOff9 = true;
                    try { return RunOff9(); }
                    catch (TimeoutException) when (clockOff9.Elapsed.TotalSeconds >= 199)
                    {
                        Say2($"off stopped at frame {frames} after {clockOff9.Elapsed.TotalSeconds:F1} s", false);
                        return false;
                    }
                    finally { File.WriteAllText(Path.Combine(output!, "report.txt"), report.ToString()); }
                }
                void Furry7(string name, int piece, int all)
                {
                    int on = scene.Pelts?.Faces7 ?? 0, left = scene.Hides.Sum(h => h.Faces7);
                    Say2($"{name} hide: {on} triangles went along, {left} stay of {all}", scene.Hidden7(piece) && on > 200 && Math.Abs(on + left - all) < all / 50 && scene.Hides.All(h => !h.Covers(piece)));
                }
                bool RunOff9()
                {
                    int seed = offIndex9 + 1 < args.Length && int.TryParse(args[offIndex9 + 1], out int number) ? number : 1;
                    int mode = args.Contains("--head-only") ? 0 : args.Contains("--body-high") ? 1 :
                        args.Contains("--body-low") ? 2 : args.Contains("--last-only") ? 3 : (seed - 1) & 3;
                    string album = new[] { "head", "body-high", "body-low", "last" }[mode];
                    bool head = mode == 0, last = mode == 3;
                    var random = new Random(seed);
                    float Jitter(float width) => (random.NextSingle() * 2 - 1) * width;
                    float height = (head ? -.493f : mode == 1 ? .035f : -.154f) + Jitter(.009f);
                    Say2($"off {album}, seed {seed}, finger {finger}", Flow6() && HideStage6() && (!args.Contains("--finger") || finger));
                    bool View(string text)
                    {
                        foreach (var button in Sides6()) if (button.Text == text)
                        { Press9(Middle7(button.At)); Still(5); return true; }
                        Say2($"missing view {text}", false); return false;
                    }
                    // Only the inspection view changes for these pictures.
                    void PictureOff(string name, Vector3 target, float distance, float yaw, float pitch)
                    {
                        var view = (scene.Target, scene.Distance, scene.Yaw, scene.Pitch);
                        try
                        {
                            (scene.Target, scene.Distance, scene.Yaw, scene.Pitch) = (target, distance, yaw, pitch);
                            scene.Camera(); Shot("off-" + name);
                        }
                        finally { (scene.Target, scene.Distance, scene.Yaw, scene.Pitch) = view; scene.Camera(); }
                    }
                    Vector2[] Across(float level, bool leg)
                    {
                        var set = k9.LoinSet;
                        Vector3 p = new(level, 0, (float)MeatFlank.Half(level).Off);
                        if (leg)
                        {
                            var rod = MeatKitchen.LegBones().MinBy(b => Math.Abs(Math.Clamp(level, Math.Min(b.A.X, b.B.X), Math.Max(b.A.X, b.B.X)) - level));
                            p = (rod.A + (rod.B - rod.A) * ((level - rod.A.X) / (rod.B.X - rod.A.X))).ToVector3();
                            p.Y *= MeatFlank.Near;
                        }
                        var centre = Screen(set.To + Vector3.Transform(p - set.From, set.Turn));
                        float slope = Jitter(.04f);
                        Vector2 At(float x) => centre + new Vector2(x, x * slope);
                        float left = 0, right = 0;
                        while (left > -.16f && OnSide6(At(left))) left -= .002f;
                        while (right < .16f && OnSide6(At(right))) right += .002f;
                        return [.. Enumerable.Range(0, 46).Select(n => At(float.Lerp(left - .015f, right + .018f, n / 45f)))];
                    }
                    bool Limits(string label)
                    {
                        int names = scene.CheckedMeshes?.Count ?? 0;
                        bool ok = scene.CheckedCorners is > 0 and <= 524288 && MeatScene.PartsPeak <= 128 && names is > 0 and <= 128 && scene.LostFood == 0;
                        Say2($"{label} peak {scene.CheckedCorners} vertices, {MeatScene.PartsPeak} meshes, {names} names, {scene.Omitted} omitted, {scene.LostFood} essential omissions", ok);
                        return ok;
                    }
                    void Settled(string label)
                    {
                        for (int n = 0; n < 500 && (soft.AsleepCells < soft.CellCount || soft.Dropping || held is not null); n++) Frame();
                        var startOff = soft.OffSnapshot();
                        timesOff9.Clear(); collectOff9 = true;
                        Still(30); collectOff9 = false; timesOff9.Sort();
                        var parts = soft.OffPieces().ToArray();
                        float driftOff = soft.OffDrift(startOff);
                        bool stopped = held is null && !soft.Holding && !soft.Dropping && soft.AsleepCells == soft.CellCount && driftOff <= .001f;
                        Say2($"{label} after placement, 30 frames, median {timesOff9[15]:F2} ms, p95 {timesOff9[28]:F2} ms, max {timesOff9[^1]:F2} ms, finite {finiteOff9}, stopped {stopped}, drift {driftOff * 1000:F3} mm",
                            finiteOff9 && stopped && parts.Length == soft.Pieces.Count);
                        foreach (var item in parts)
                        {
                            bool hung = item.Piece == soft.NailedPiece;
                            var centre = Mid5(item.Piece);
                            bool net = scene.Fire!.OnNet(centre, .01f);
                            float top = net ? scene.Fire.Top : scene.BoardTop;
                            float gap = item.Bottom - top;
                            bool supported = hung ? soft.Supported : (net || Math.Abs(centre.X) < soft.BoardHalf.X && Math.Abs(centre.Z) < soft.BoardHalf.Y) && gap is >= -.007f and <= .012f;
                            Say2($"{label} piece {item.Piece}, {item.Count} grains, {item.Grams:F2} g, asleep {item.Asleep}, hung {hung}, supported {supported}, penetration {item.Deep * 1000:F2} mm, gap {gap * 1000:F2} mm",
                                item.Asleep && supported && item.Deep <= .004f && float.IsFinite(centre.LengthSquared()));
                        }
                        float face = soft.FaceDeep(), foot = soft.FootDeep();
                        Say2($"{label} head/foot penetration {face * 1000:F2}/{foot * 1000:F2} mm", face <= .002f && foot <= .005f);
                        Limits(label);
                    }
                    bool Weighed(MeatSoft.Portion part, string what)
                    {
                        int piece = soft.PieceOf(part.Grain);
                        var item = soft.OffPieces().FirstOrDefault(p => p.Piece == piece);
                        double shown = Math.Max(1, Math.Round(part.Grams)), error = Math.Abs(shown - item.Grams) / shown;
                        bool ok = piece >= 0 && piece != soft.NailedPiece && item.Count > 0 && error <= .15;
                        Say2($"{what} shown {shown} g, forecast {part.Grams:F2} g / {part.Own.Count} grains, detached {item.Grams:F2} g / {item.Count} grains, error {error:P2}", ok);
                        return ok;
                    }
                    Vector2? PickOff(int grain)
                    {
                        int piece = soft.PieceOf(grain);
                        var centre = Mid5(piece);
                        bool Hits(Vector2 at) => scene.Pick(at) is { } hit && soft.PieceOf(hit.Grain) == piece;
                        if (Hits(Screen(centre))) return Screen(centre);
                        int tries = 0;
                        foreach (int i in volume.Some(23))
                        {
                            if (!volume.Inside[i] || soft.PieceOf(i) != piece) continue;
                            var at = Screen(soft.At(i));
                            if (Hits(at)) return at;
                            if (++tries == 60) break;
                        }
                        return null;
                    }
                    bool furry = args.Contains("--furry"); int worn7 = scene.Hides.Sum(h => h.Faces7);
                    if (!furry && !Strip7()) return false;
                    if (head && !View("頭側へ")) return false;
                    if (furry)
                    {
                        // A cut in the hide close to where the saw will go leaves narrow strips between the two.
                        int uncut7 = scene.Hides.Sum(h => h.Faces7); Way6(Across(height + .014f, false)); bool open7 = Push7("皮を切る"); Rest9();
                        Say2($"the hide is slit first, {Hint6()}", open7 && scene.Skin!.Opened6().Count > 10 && HideStage6() && scene.Hides.Sum(h => h.Faces7) > uncut7 - 60);
                    }
                    Press9(Middle7(SawBox6()));
                    int original = volume.CutLinks;
                    Way6(Across(height, false));
                    Say2($"hide does not stop the saw, {Hint6()}", bow6 && !HideStage6() && scene.Hides.Any(h => !h.Stripped) && forecast6 is { Bow: true, Parts.Count: 1 } && Choices6().Any(q => q.Text == "切る") && volume.CutLinks == original);
                    Press9(new(.11f, .79f));
                    if (bow6) Press9(Middle7(KnifeBox6()));
                    if (head && !View("お尻側へ")) return false;
                    if (furry)
                    {
                        Say2("back to the knife the hide comes first", !bow6 && HideStage6()); if (!View("背中側へ") || !View("反対側へ")) return false;
                        // A line for the knife that is given to the saw stays on the side where it was drawn.
                        var over7 = Across(-.124f, false); var mid7 = (over7[0] + over7[^1]) / 2;
                        Way6([.. Enumerable.Range(0, 41).Select(n => mid7 + new Vector2(.022f * MathF.Cos(n * MathF.Tau / 40), .05f * MathF.Sin(n * MathF.Tau / 40)))]); bool hide7 = plan6 is { Hide: true };
                        Press9(Middle7(SawBox6())); Still(30); int here7 = MeatFlank.Near;
                        Shot("off-handed-over");
                        Say2($"the saw takes over the line on the other side, {Hint6()}", hide7 && bow6 && plan6 is { Hide: false } && here7 == -1 && forecast6 is { Bow: true, Parts: [var ring7] } && Of6(ring7.Grain) == here7);
                        Press9(new(.11f, .79f)); Press9(Middle7(KnifeBox6()));
                    }
                    else
                    {
                    if (!View("背中側へ") || !View("反対側へ") || !Strip7()) return false;
                    Say2("both sides stripped", scene.Hides.All(h => h.Stripped) && MeatFlank.Near == -1);
                    }
                    if (!View("お腹側へ") || !View("横側へ")) return false;
                    if (head && !View("頭側へ")) return false;
                    int block = -1;
                    for (int pass = 0; pass < (last ? 2 : 1); pass++)
                    {
                        bool drop = pass == 1;
                        string name = last && !drop ? "first-leg" : album;
                        if (drop)
                        {
                            Deer7();
                            if (!View("背中側へ") || !View("反対側へ")) return false;
                        }
                        if (!bow6) Press9(Middle7(SawBox6()));
                        float level = last ? (drop ? .257f : .169f) + Jitter(.002f) : height;
                        Way6(Across(level, last));
                        Shot($"off-{name}-line");
                        if (forecast6 is not { Bow: true, Sawn: true, Parts: [var part] } plan || plan.Last != drop || plan.Across == last ||
                            !Choices6().Any(b => b.Text == "切る") || Hint6()?.Contains(part.Label) != true)
                        { Say2($"{name} lost forecast, {Hint6()} {Names7()}", false); return false; }
                        Say2($"{name} {level:F3} m, {part.Label}", last ? part.Name.StartsWith(drop ? "すね" : "もも") :
                            head ? part.Name == "頭（骨ごと）" : part.Name == "上半身（骨ごと）");
                        var bones = plan.Stroke.Edges.Where(e => volume.IsBone(e.Low) && volume.IsBone(e.Low + volume.Step(e.Axis))).ToArray();
                        if (bones.Length == 0) { Say2($"{name} no split bone", false); return false; }
                        int cutFrame = cutsOff9;
                        var button = Middle7(Choices6().First(b => b.Text == "切る").At);
                        To(PointerEventKind.Down, button); Still(3); To(PointerEventKind.Up, button);
                        Still(43); Shot($"off-{name}-stroke");
                        Say2($"{name} sawing", run6 is not null && movingSaw6 is not null);
                        for (int n = 0; n < 300 && run6 is not null; n++) Frame();
                        Say2($"{name} stroke committed", run6 is null && cutsOff9 > cutFrame);
                        if (drop)
                        {
                            block = plan.Anchor;
                            for (int k = 1; k <= 3; k++)
                            {
                                Still(10);
                                Shot($"off-last-fall-{k}");
                                Say2($"fall {k} at {soft.FallTick}", soft.Dropping && !InDeer() && soft.NailedPiece < 0 && !HideStage6());
                            }
                            for (int n = 0; n < 60 && soft.Dropping; n++) Frame();
                            Rest9(500); Still(25);
                            Shot("off-last-laid");
                            PictureOff("last-near", Mid5(soft.PieceOf(block)), 1.39f, .04f, .95f);
                            Say2("no deer buttons after falling", !soft.Dropping && !soft.Supported && Sides6().Count == 0 && !Rack6() && seenAt == Work5);
                            if (!Weighed(part, name)) return false;
                            Settled("fallen");
                            if (PickOff(block) is not { } pick) { Say2("cannot pick the fallen deer", false); return false; }
                            Pull7(pick, pick + new Vector2(.033f, -.105f), 22);
                            Say2("hold the fallen deer", held is { } h && soft.Holding && soft.PieceOf(h.Grain) == soft.PieceOf(block));
                            Down7(Rock7());
                        }
                        else
                        {
                            Rest9(); Shot($"off-{name}-ready");
                            if (lesson6 is not { Hide: false } cue || Ring6(cue.From) is not { } from)
                            { Say2($"{name} no grip", false); return false; }
                            Pull7(from, from + new Vector2(.148f, .088f), 54);
                            block = part.Grain;
                            int piece = soft.PieceOf(block);
                            Say2($"{name} held, support above", held is { } h && soft.Holding && soft.PieceOf(h.Grain) == piece && soft.Supported);
                            if (!Weighed(part, name)) return false;
                            if (!last)
                            {
                                bool moves = Enumerable.Range(0, 7).All(i => soft.PieceOf(soft.FaceGrain(i)) == piece && soft.BoneOf(soft.FaceGrain(i)) is not null);
                                Say2($"{name} face and forefeet", moves && (head || soft.FootOff(2) && soft.FootOff(3)));
                                var edgeOff = bones[bones.Length / 2];
                                int a = edgeOff.Low, b = a + volume.Step(edgeOff.Axis);
                                if (!part.Own.Contains(a)) (a, b) = (b, a);
                                Say2($"{name} both banks", soft.PieceOf(a) == piece && soft.PieceOf(b) == soft.NailedPiece);
                                PictureOff($"{name}-upper-cut", soft.At(b), .52f, .13f, -1.28f);
                                PictureOff($"{name}-lower-cut", soft.At(a), .55f, 1.49f, .25f);
                                PictureOff(head ? "headless" : name + "-hanging", k9.LoinSet.To + new Vector3(0, level + .1f, 0), 1.40f, .02f, .1f);
                                if (head)
                                {
                                    var mid = Mid5(piece);
                                    PictureOff("head-front", mid, .76f, -1.55f, .32f);
                                    PictureOff("head-side", mid, .82f, .25f, 1.30f);
                                }
                            }
                            Down7(last ? Screen(new(-.39f, scene.BoardTop, .22f)) : Rock7());
                            Shot($"off-{name}-laid");
                            if (!last) PictureOff($"{name}-near", Mid5(piece), head ? .78f : 1.24f, -.11f, 1.08f);
                        }
                        Settled(name);
                        if (furry) Furry7(name, soft.PieceOf(block), worn7);
                    }
                    int onRock = soft.PieceOf(block);
                    var bladeAt = Knife9();
                    if (scene.Pick(bladeAt) is { } cover && Out5(soft.PieceOf(cover.Grain)) && PickOff(block) is { } target)
                    {
                        Press9(target);
                        foreach (var button in Asked7()) if (button.Text == "切り分ける") { Press9(Middle7(button.At)); break; }
                    }
                    else Press9(bladeAt);
                    Still(10);
                    if (!up5) { Say2("no knife over the rock", false); return false; }
                    float sliceOff = (last ? .222f : head ? -.698f : -.477f) + Jitter(.003f);
                    int middle = -1; double best = double.MaxValue;
                    foreach (int i in volume.Some(7))
                    {
                        if (!volume.Inside[i] || soft.PieceOf(i) != onRock || !volume.IsBone(i)) continue;
                        var rest = At6(i);
                        double score = Math.Abs(rest.X - sliceOff) + .002 * Math.Abs(rest.Z);
                        if (score < best) (middle, best) = (i, score);
                    }
                    if (middle < 0) { Say2("no bone to cut on the rock", false); return false; }
                    var midOff = soft.At(middle) with { Y = scene.Target.Y };
                    var direction = Vector3.Transform(Vector3.UnitZ, soft.BoneOf(middle)?.Pose.Turn ?? Quaternion.Identity) with { Y = 0 };
                    direction = Vector3.Normalize(direction) * .155f;
                    Way6([.. Enumerable.Range(0, 43).Select(n => Vector2.Clamp(Screen(midOff + (n / 21f - 1) * direction), new(.025f), new(.975f)))]);
                    Shot($"off-{album}-board-line");
                    if (forecast6 is not { Sawn: true, Parts.Count: > 0 } board)
                    { Say2($"no board cut {Hint6()}", false); return false; }
                    var crossing = board.Stroke.Edges.Where(e => soft.PieceOf(e.Low) == onRock && volume.IsBone(e.Low) && volume.IsBone(e.Low + volume.Step(e.Axis))).ToArray();
                    int beforeOff = soft.Pieces.Count;
                    if (!Push7("切る")) { Say2("missing board button", false); return false; }
                    Shot($"off-{album}-board-cut");
                    var parted = crossing.Where(e => soft.PieceOf(e.Low) != soft.PieceOf(e.Low + volume.Step(e.Axis)) && !volume.Linked(e.Low, e.Axis)).ToArray();
                    Say2($"knife split {parted.Length} bone links on the rock", parted.Length > 0 && soft.Pieces.Count > beforeOff);
                    var actualOff = soft.OffPieces().ToDictionary(p => p.Piece);
                    foreach (var predicted in board.Parts)
                    {
                        var pieceOff = actualOff.GetValueOrDefault(soft.PieceOf(predicted.Grain));
                        double relative = Math.Abs(pieceOff.Grams - predicted.Grams) / predicted.Grams;
                        Say2($"board forecast {predicted.Grams:F2} g / {predicted.Own.Count} grains, actual {pieceOff.Grams:F2} g / {pieceOff.Count} grains, error {relative:P2}",
                            pieceOff.Count > 0 && relative <= .15);
                    }
                    Settled("board");
                    if (furry)
                    {
                        // Every piece keeps its own hide, and a press takes it off.
                        var with7 = parted.SelectMany(e => new[] { e.Low, e.Low + volume.Step(e.Axis) }).Where(i => soft.PieceOf(i) >= 0).DistinctBy(soft.PieceOf).ToArray();
                        Say2($"{with7.Count(i => scene.Hidden7(soft.PieceOf(i)))} of {with7.Length} cut pieces have hide", with7.All(i => scene.Hidden7(soft.PieceOf(i))));
                        Press9(Middle7(LayAt)); int bald = with7.FirstOrDefault(i => PickOff(i) is not null, -1); if (bald < 0) { Say2("no piece to bare", false); return false; }
                        Press9(PickOff(bald)!.Value); Shot($"off-{album}-ask");
                        if (Asked7().FirstOrDefault(b => b.Text == "皮をはぐ") is not { Do: not null } skin7) { Say2("no button for the hide", false); return false; }
                        Press9(Middle7(skin7.At)); Still(8); Shot($"off-{album}-baring"); Still(60); Shot($"off-{album}-bared");
                        Say2("the hide of one piece is off, the others keep theirs", !scene.Hidden7(soft.PieceOf(bald)) && with7.Where(i => i != bald).All(i => scene.Hidden7(soft.PieceOf(i))));
                    }
                    if (last)
                    {
                        Press9(Middle7(LayAt));
                        int bit = -1;
                        foreach (int grain in parted.SelectMany(e => new[] { e.Low, e.Low + volume.Step(e.Axis) }).Where(i => soft.PieceOf(i) >= 0).DistinctBy(soft.PieceOf))
                        {
                            if (TooWide6(Grate, Size6(soft.PieceOf(grain), Quaternion.Identity)) || Grams(grain) < 2 || PickOff(grain) is not { } at) continue;
                            bit = grain; Press9(at); break;
                        }
                        if (bit < 0) { Say2("no fresh slice to put on the grate", false); return false; }
                        if (asked7 < 0 || soft.PieceOf(asked7) != soft.PieceOf(bit)) { Say2("press a fresh slice", false); return false; }
                        foreach (var button in Asked7()) if (button.Text == "網で焼く") { Press9(Middle7(button.At)); break; }
                        Still(60); Shot("off-last-grate");
                        Say2("the cut piece is on the grate", scene.Fire!.OnNet(Mid5(soft.PieceOf(bit)), .01f) && held is null);
                        Settled("grate");
                        Press9(Middle7(EndAt)); Press9(Middle7(EndAt)); Say2("no button stops it at the corner", ending < 0);
                        if (PickOff(bit) is { } again9) Press9(again9);
                        foreach (var button in Asked7()) if (button.Text == "皿にのせる") { Press9(Middle7(button.At)); break; }
                        Rest9(); Still(60); Complete9();
                        Say2("can end after dropping", ending >= 0 && done7 && seenAt != Deer5);
                    }
                    Limits(album);
                    Say2($"off {album} {cutsOff9} cut frames, elapsed {clockOff9.Elapsed.TotalSeconds:F1} s", cutsOff9 >= 3 && clockOff9.Elapsed.TotalSeconds <= 200 && finiteOff9);
                    return all;
                }
                if (Array.IndexOf(args, "--saw") is >= 0 and var sawIndex9)
                {
                    int seedSaw9 = sawIndex9 + 1 < args.Length && int.TryParse(args[sawIndex9 + 1], out var numberSaw9) ? numberSaw9 : 0;
                    var randomSaw9 = new Random(seedSaw9);
                    float ShiftSaw9(float radius) => (2 * randomSaw9.NextSingle() - 1) * radius;
                    Say2($"saw seed {seedSaw9}, finger {finger}", Flow6() && !bow6 && HideStage6() && (!args.Contains("--finger") || finger));
                    void ViewSaw9(string text)
                    {
                        foreach (var button in Sides6()) if (button.Text == text)
                        { Press9(Middle7(button.At)); Still(40); return; }
                        Say2($"missing view button {text}", false);
                    }
                    Shot("saw-00-front");
                    Say2("the bow saw is on the rack", scene.CheckedMeshes?.Contains("hunt-bow-saw") == true);
                    Press9(Middle7(SawBox6())); Shot("saw-01-hide");
                    Say2("the saw needs no bare meat", bow6 && !HideStage6() && Hint6()?.StartsWith("のこぎり") == true); Press9(Knife9()); Say2("the knife takes the hide first", !bow6 && HideStage6() && Hint6()?.StartsWith("皮を") == true);
                    ViewSaw9("背中側へ"); Shot("saw-02-back"); ViewSaw9("横側へ");
                    ViewSaw9("頭側へ"); Shot("saw-03-head"); ViewSaw9("お尻側へ");
                    Still(110);
                    bool furry9 = args.Contains("--furry"); int worn9 = scene.Hides.Sum(h => h.Faces7);
                    if (!furry9 && !Strip7()) return false;
                    Press9(Middle7(SawBox6())); Shot("saw-04-taken");
                    Say2("saw in hand", bow6 && Hint6()?.Contains("のこぎり") == true);
                    Press9(Knife9()); Shot("saw-05-knife"); Say2("back to knife", !bow6 && Hint6()?.Contains(furry9 ? "皮を" : "包丁") == true);
                    Press9(Middle7(SawBox6())); Say2("saw again", bow6);

                    P3 RestSaw9(int i) => volume.Position(i % volume.Nx, i / volume.Nx % volume.Ny, i / (volume.Nx * volume.Ny));
                    Vector2[] AcrossSaw9(bool front, float height)
                    {
                        var bones = front ? MeatKitchen.ShoulderBones() : MeatKitchen.LegBones();
                        var rod = bones.MinBy(b => Math.Abs(Math.Clamp(height, Math.Min(b.A.X, b.B.X), Math.Max(b.A.X, b.B.X)) - height));
                        var p = rod.A + (rod.B - rod.A) * ((height - rod.A.X) / (rod.B.X - rod.A.X));
                        var set = k9.LoinSet;
                        var centre = Screen(set.To + Vector3.Transform(p.ToVector3() - set.From, set.Turn));
                        float slope = ShiftSaw9(.05f);
                        Vector2 Along(float d) => centre + new Vector2(d, d * slope);
                        float start = -.075f;
                        while (start < -.003f && !(scene.Pick(Along(start)) is { } hit && Of6(hit.Grain) == 1)) start += .002f;
                        var a = Along(start + .002f); var b = Along(.087f);
                        return [.. Enumerable.Range(0, 45).Select(n => Vector2.Lerp(a, b, n / 44f))];
                    }
                    Vector2[] BackSaw9()
                    {
                        var centre = On6(.001 + ShiftSaw9(.005f), -1.02 + ShiftSaw9(.04f));
                        float wide = .026f + ShiftSaw9(.002f), high = .048f + ShiftSaw9(.003f);
                        return [.. Enumerable.Range(0, 61).Select(n => centre + new Vector2(wide * MathF.Cos(MathF.Tau * n / 60), high * MathF.Sin(MathF.Tau * n / 60)))];
                    }
                    // Only the inspection camera moves for the close-ups.
                    void FaceSaw9(string name, int grain, Vector3 axis)
                    {
                        var save = (scene.Yaw, scene.Pitch, scene.Distance, scene.Target);
                        var normal = Vector3.Transform(axis, soft.BoneOf(grain)?.Pose.Turn ?? k9.LoinSet.Turn);
                        var aim = Vector3.Normalize(normal + new Vector3(.07f, .22f, .33f));
                        try
                        {
                            (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) =
                                (MathF.Atan2(aim.X, aim.Z), MathF.Asin(Math.Clamp(aim.Y, -.993f, .993f)), .115f, soft.At(grain));
                            scene.Camera(); Shot(name);
                        }
                        finally { (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = save; scene.Camera(); }
                    }
                    bool RockSaw9(MeatSoft.Portion piece)
                    {
                        int own = soft.PieceOf(piece.Grain);
                        int middle = piece.Own.Where(i => volume.IsBone(i) && soft.PieceOf(i) == own)
                            .MinBy(i => Math.Abs(MeatFlank.TurnOf(RestSaw9(i))) + Math.Abs(RestSaw9(i).X + .12) * 10);
                        Press9(Knife9()); Still(25);
                        Say2("knife over the rock", up5 && !bow6);
                        var mid = soft.At(middle) with { Y = scene.Target.Y };
                        if (soft.BoneOf(middle) is not { } ribBone) { Say2("the rib has no bone on the rock", false); return false; }
                        var rib = Vector3.Transform(Vector3.UnitZ, ribBone.Pose.Turn);
                        var across = .119f * Vector3.Normalize(new Vector3(-rib.Z, 0, rib.X));
                        Way6([.. Enumerable.Range(0, 51).Select(n => Vector2.Clamp(Screen(mid + (n / 25f - 1) * across), new(.02f), new(.98f)))]);
                        Shot("saw-rock-line");
                        if (forecast6 is not { Sawn: true, Parts.Count: > 0 } board)
                        { Say2($"rock forecast {Hint6()}", false); return false; }
                        var cut = board.Stroke.Edges.Where(e => volume.IsBone(e.Low) && volume.IsBone(e.Low + volume.Step(e.Axis)) && soft.PieceOf(e.Low) == own && volume.Linked(e.Low, e.Axis)).ToArray();
                        int before = Bodies();
                        if (cut.Length == 0 || !Push7("切る")) { Say2("no bone across the board line", false); return false; }
                        Still(80); Shot("saw-rock-cut");
                        var split = cut.Where(e => Out5(soft.PieceOf(e.Low)) && Out5(soft.PieceOf(e.Low + volume.Step(e.Axis))) &&
                            soft.PieceOf(e.Low) != soft.PieceOf(e.Low + volume.Step(e.Axis)) && !volume.Linked(e.Low, e.Axis)).ToArray();
                        Say2($"rock: {split.Length} bone links split", split.Length > 0 && Bodies() > before);
                        if (split.Length == 0) return false;
                        var edge = split[split.Length / 2];
                        Vector3 normal = new(edge.Face.Nx, edge.Face.Ny, edge.Face.Nz);
                        FaceSaw9("saw-rock-bone-a", edge.Low, normal);
                        FaceSaw9("saw-rock-bone-b", edge.Low + volume.Step(edge.Axis), -normal);
                        int bit = soft.PieceOf(edge.Low);
                        var at = Screen(Mid5(bit));
                        for (int n = 0; n < 81 && (scene.Pick(at) is not { } h || soft.PieceOf(h.Grain) != bit); n++)
                            at = Screen(Mid5(bit) + new Vector3((n % 9 - 4) * .006f, .003f, (n / 9 - 4) * .006f));
                        Press9(at);
                        if (asked7 < 0 || soft.PieceOf(asked7) != bit) { Say2("press the cut rib", false); return false; }
                        foreach (var b in Asked7()) if (b.Text == "網で焼く") { Press9(Middle7(b.At)); break; }
                        Still(75); Shot("saw-grate");
                        Say2("the cut rib is on the grate", scene.Fire!.OnNet(Mid5(bit), .01f) && held is null && !bow6);
                        if (!furry9 && args.Contains("--grill")) { Still(600); Shot("saw-bare-grilling"); Still(900); Shot("saw-bare-grilled"); }
                        if (furry9)
                        {
                            Say2($"hide: {scene.Pelts!.Faces7} on the pieces, {scene.Hides.Sum(h => h.Faces7)} on the deer, of {worn9}", scene.Hidden7(bit) && Math.Abs(scene.Pelts.Faces7 + scene.Hides.Sum(h => h.Faces7) - worn9) < worn9 / 25);
                            Still(600); Shot("saw-furry-grilling"); Still(900); Shot("saw-furry-grilled"); var here9 = (scene.Target, scene.Distance); (scene.Target, scene.Distance) = (Mid5(bit), .45f); scene.Camera(); Shot("saw-furry-grilled-near"); (scene.Target, scene.Distance) = here9; scene.Camera();
                            Say2($"the hair is singed {scene.Pelts.Singed7:P0}", scene.Pelts.Singed7 > .1f);
                            // What the saw left on the deer still comes off with the knife.
                            Deer7(); Still(30); if (bow6) Press9(Knife9()); Shot("saw-furry-left"); if (!HideStage6() || !Strip7()) { Say2("the rest of the hide does not come off", false); return false; }
                            Shot("saw-furry-stripped"); Say2("the pieces keep their hide", scene.Hidden7(bit));
                        }
                        int names = scene.CheckedMeshes?.Count ?? 0;
                        Say2($"saw peak {scene.CheckedCorners} vertices, {MeatScene.PartsPeak} meshes, {names} names",
                            scene.CheckedCorners is > 0 and <= 524288 && MeatScene.PartsPeak <= 128 && names is > 0 and <= 128);
                        return all;
                    }
                    foreach (var typeSaw9 in new[] { "shin", "thigh", "front", "spine", "rib" })
                    {
                        Deer7(); Still(30);
                        if (Headward6() != (typeSaw9 == "front")) ViewSaw9(Headward6() ? "お尻側へ" : "頭側へ");
                        if (!bow6) Press9(Middle7(SawBox6()));
                        string fileSaw9 = "saw-" + typeSaw9;
                        var pathSaw9 = typeSaw9 switch
                        {
                            "shin" => AcrossSaw9(false, .257f + ShiftSaw9(.0025f)),
                            "thigh" => AcrossSaw9(false, .165f + ShiftSaw9(.009f)),
                            "front" => AcrossSaw9(true, -.347f + ShiftSaw9(.008f)),
                            "spine" => BackSaw9(),
                            _ => Round6(-.124 + ShiftSaw9(.005f), ShiftSaw9(.05f), .041 + ShiftSaw9(.003f), .034 + ShiftSaw9(.003f))
                        };
                        Way6(pathSaw9);
                        if (typeSaw9 == "shin" && !furry9)
                        {
                            var rawSaw9 = plan6?.Way.ToArray();
                            int uncutSaw9 = volume.CutLinks;
                            Press9(Knife9()); Rest9(600);
                            if (guess6 is not null) Push7("線のとおり");
                            Shot("saw-06-stop");
                            Say2($"knife stops: {Names7()} {Hint6()}", !bow6 && offerSaw6 && forecast6 is { Blocked: true } && Hint6()?.Contains("骨で") == true && volume.CutLinks == uncutSaw9);
                            bool swappedSaw9 = Push7("のこぎりで切る");
                            Say2("same line after switching", swappedSaw9 && bow6 && rawSaw9 is not null && plan6 is { } sameSaw9 && sameSaw9.Way.SequenceEqual(rawSaw9) && volume.CutLinks == uncutSaw9);
                        }
                        Shot(fileSaw9 + "-line");
                        if (forecast6 is not { Bow: true, Sawn: true, Parts: [var partSaw9] } planSaw9 ||
                            plan6 is null || guess6 is not null || !Choices6().Any(c => c.Text == "切る"))
                        { Say2($"{typeSaw9}: no bone forecast, {Names7()} {Hint6()}", false); return false; }
                        var edgesSaw9 = planSaw9.Stroke.Edges.Where(e => volume.IsBone(e.Low) && volume.IsBone(e.Low + volume.Step(e.Axis)) &&
                            volume.Linked(e.Low, e.Axis) && partSaw9.Own.Contains(e.Low) != partSaw9.Own.Contains(e.Low + volume.Step(e.Axis))).ToArray();
                        string nameSaw9 = typeSaw9 switch { "shin" => "すね", "front" => "前脚", "thigh" => "もも", "rib" => "あばら", _ => "背骨" };
                        double shownSaw9 = Math.Max(1, Math.Round(partSaw9.Grams));
                        Say2($"{typeSaw9}: {Hint6()}, {edgesSaw9.Length} bone links", partSaw9.Name.StartsWith(nameSaw9) &&
                            Hint6()?.Contains(partSaw9.Label) == true && edgesSaw9.Length > 0 && plan6.Value.Closed == (typeSaw9 is "spine" or "rib"));
                        if (edgesSaw9.Length == 0) return false;
                        var buttonSaw9 = Middle7(Choices6().First(c => c.Text == "切る").At);
                        To(PointerEventKind.Down, buttonSaw9); Still(3); To(PointerEventKind.Up, buttonSaw9);
                        for (int frameSaw9 = 1; frameSaw9 <= 3; frameSaw9++)
                        {
                            Still(frameSaw9 == 1 ? 17 : 29); Shot($"{fileSaw9}-stroke-{frameSaw9}");
                            Say2($"{typeSaw9} stroke {frameSaw9}", run6 is not null && movingSaw6 is not null);
                        }
                        Rest9(600); Shot(fileSaw9 + "-ready");
                        if (lesson6 is not { Hide: false } cueSaw9 || Ring6(cueSaw9.From) is not { } fromSaw9)
                        { Say2($"{typeSaw9}: no grip after cutting", false); return false; }
                        Pull7(fromSaw9, fromSaw9 + new Vector2(.16f, .097f), 52);
                        Shot(fileSaw9 + "-hand");
                        int pieceSaw9 = soft.PieceOf(partSaw9.Grain);
                        bool handSaw9 = held is { } heldSaw9 && soft.Holding && pieceSaw9 >= 0 && soft.PieceOf(heldSaw9.Grain) == pieceSaw9 && pieceSaw9 != soft.NailedPiece;
                        double realSaw9 = Grams(partSaw9.Grain), errorSaw9 = Math.Abs(realSaw9 - shownSaw9) / shownSaw9;
                        Say2($"{typeSaw9}: held {handSaw9}, shown {shownSaw9} g, actual {realSaw9:F2} g, error {errorSaw9:P1}", handSaw9 && realSaw9 > 0 && errorSaw9 <= .15);
                        bool AttachedSaw9() => soft.Supported && soft.PieceOf(loin) == soft.NailedPiece && soft.FootGrain(1) >= 0 && soft.PieceOf(soft.FootGrain(1)) == soft.NailedPiece;
                        Say2($"{typeSaw9}: body attached to the far hock", AttachedSaw9());
                        var brokenSaw9 = edgesSaw9.Where(e => !volume.Linked(e.Low, e.Axis) &&
                            soft.PieceOf(e.Low) == (partSaw9.Own.Contains(e.Low) ? pieceSaw9 : soft.NailedPiece) &&
                            soft.PieceOf(e.Low + volume.Step(e.Axis)) == (partSaw9.Own.Contains(e.Low) ? soft.NailedPiece : pieceSaw9)).ToArray();
                        Say2($"{typeSaw9}: {brokenSaw9.Length} split pairs of bone grains", brokenSaw9.Length > 0);
                        if (typeSaw9 is "front" or "shin") Say2($"{typeSaw9}: the hoof follows", partSaw9.Foot == (typeSaw9 == "front" ? 2 : 0) &&
                            soft.FootOff(partSaw9.Foot) && soft.PieceOf(soft.FootGrain(partSaw9.Foot)) == pieceSaw9);
                        if (!handSaw9 || brokenSaw9.Length == 0) return false;
                        var faceSaw9 = brokenSaw9[brokenSaw9.Length / 2];
                        var axisSaw9 = new Vector3(faceSaw9.Face.Nx, faceSaw9.Face.Ny, faceSaw9.Face.Nz);
                        int aSaw9 = faceSaw9.Low, bSaw9 = aSaw9 + volume.Step(faceSaw9.Axis);
                        bool lowSaw9 = partSaw9.Own.Contains(aSaw9);
                        FaceSaw9(fileSaw9 + "-deer", lowSaw9 ? bSaw9 : aSaw9, lowSaw9 ? -axisSaw9 : axisSaw9);
                        FaceSaw9(fileSaw9 + "-piece", lowSaw9 ? aSaw9 : bSaw9, lowSaw9 ? axisSaw9 : -axisSaw9);
                        var spotSaw9 = typeSaw9 switch
                        {
                            "shin" => new Vector2(-.26f, -.122f), "thigh" => new(.04f, -.136f),
                            "front" => new(.078f, .107f), "spine" => new(-.27f, .138f), _ => new(-.15f, .012f)
                        };
                        Down7(Screen(new(spotSaw9.X, scene.BoardTop, spotSaw9.Y))); Shot(fileSaw9 + "-laid");
                        Say2($"{typeSaw9}: put on rock, knife restored", !bow6 && held is null && AttachedSaw9() &&
                            Math.Abs(Mid5(pieceSaw9).Y - scene.BoardTop) < .13f && !scene.Fire!.OnNet(Mid5(pieceSaw9), .01f));
                        if (typeSaw9 == "rib") return RockSaw9(partSaw9);
                    }
                    return all;
                }
                if (args.Contains("--legs"))
                {
                    // The hide of the lower legs: a cut round one, the button, a pull; then the others go with the hide of the body.
                    Deer7(); Still(20); var legs8 = k9; Vector2 Leg8(int leg, float s, float side) { var (mid, wide) = legs8.LegAt(leg, s); var q = Screen(mid); return q + new Vector2(side * (Screen(mid + Vector3.UnitY * wide) - q).Length() * 9f / 16, 0); }
                    foreach (var c in Sides6()) if (c.Text == "頭側へ") { Press9(Middle7(c.At)); break; } Still(60); Shot("legs-0"); int skin8 = Left9();
                    Way6([.. Enumerable.Range(0, 25).Select(n => Vector2.Lerp(Leg8(2, .30f, -.7f), Leg8(2, .32f, .7f), n / 24f))]); Shot("legs-1-line"); Say2($"a line over the leg: {Names7()}, {Hint6()}", Names7() == "皮を切る" && shin6 is { Leg: 2 });
                    Press9(new(.10f, .60f)); Say2("a press beside it puts the line away", shin6 is null); Way6([.. Enumerable.Range(0, 25).Select(n => Vector2.Lerp(Leg8(2, .30f, -.7f), Leg8(2, .32f, .7f), n / 24f))]);
                    bool cut8 = Push7("皮を切る"); Still(50); Shot("legs-2-cut"); Say2($"the leg is cut round, the body is not: {cut8}, {Hint6()}", cut8 && legs8.Lip(2) is not null && Left9() == skin8);
                    To(PointerEventKind.Down, Leg8(2, .45f, 0)); for (int k = 1; k <= 8; k++) { To(PointerEventKind.Move, Leg8(2, .45f, 0) + new Vector2(0, .008f * k)); Frame(); } To(PointerEventKind.Up, pointed); for (int k = 0; k < 90; k++) { Frame(); if (k is 14 or 26 or 40) Shot($"legs-3-pull-{k}"); } Shot("legs-4-off"); Say2($"one short pull and it is off down to the hoof: {scene.LegsDone}", scene.LegsDone == 1 && legs8.Lip(2) is null && Left9() == skin8);
                    if (!Strip7()) return false; Rest9(); Still(120); foreach (var c in Sides6()) if (c.Text == "頭側へ") { Press9(Middle7(c.At)); break; } Still(60); Shot("legs-5-all"); Say2($"with the hide of this side both its legs are bare, the others are not: {string.Join("/", Enumerable.Range(0, 4).Select(legs8.Bared))}", legs8.Bared(0) && legs8.Bared(2) && !legs8.Bared(1) && !legs8.Bared(3) && scene.LegsBusy == 0);
                    low6 = false; side6 = 3.12f; Fly(View5(Deer5)); Rest9(); Way6(Path7([(-.10, 2.6), (-.10, 3.7)], 50)); bool far8 = Push7("皮を切る"); Rest9(); for (int k = 0; k < 6 && !(legs8.Bared(1) && legs8.Bared(3)) && PullLine6() is [var a8, var b8]; k++) { Pull7(a8, b8, 50); To(PointerEventKind.Up, pointed); Rest9(600); Still(100); } Shot("legs-5-far"); Say2($"and those of the other side go with theirs: {far8}, {string.Join("/", Enumerable.Range(0, 4).Select(legs8.Bared))}", Enumerable.Range(0, 4).All(legs8.Bared));
                    foreach (var (name8, yaw8) in new[] { ("belly", 1.57f), ("back", -1.57f), ("other", 3.12f) }) { side6 = yaw8; low6 = true; Fly(View5(Deer5)); Rest9(); Shot($"legs-6-{name8}"); }
                    low6 = false; side6 = .02f; Fly(View5(Deer5)); Rest9(); var save8 = (scene.Target, scene.Yaw, scene.Pitch, scene.Distance); (scene.Target, scene.Distance) = (legs8.LegAt(0, .45f).At, .75f); scene.Camera(); Shot("legs-7-hock"); (scene.Target, scene.Distance) = (legs8.LegAt(2, .45f).At, .55f); scene.Camera(); Shot("legs-7-knee"); (scene.Target, scene.Yaw, scene.Pitch, scene.Distance) = save8; scene.Camera();
                    Way6(Root7()); if (!Push7("切る")) return false; Pull7(On6(.19, .1), new(.78f, .08f), 80); Down7(Rock7()); Still(60); Shot("legs-8-rock"); Say2("a leg that was taken off stays bare", soft.LegOff && legs8.Bared(0)); return all;
                }
                if (Flow6() && !args.Contains("--stray") && !Strip7()) return all;
                if (args.Contains("--everywhere"))
                {
                    // Rings and strokes all over the skinned deer: what each of them would give. Nothing is cut.
                    if (args.Contains("--after")) { Deer7(); Way6(Round6(.02, .1, .030, .034, 44)); bool one8 = Push7("切る"); Pull7(On6(.02, .1), On6(.02, .1) + new Vector2(.2f, .05f), 60); if (held is not null) Down7(Rock7()); Rest9(600); Say2($"one piece is off already: {Bodies()}", one8 && Bodies() == 1); }
                    double big8 = args.Contains("--wide") ? 1.8 : 1; int asked8 = 0, given8 = 0, guessed8 = 0;
                    int third8 = Array.IndexOf(args, "--everywhere") + 1 is var e8 && e8 < args.Length && int.TryParse(args[e8], out int own8) ? own8 : 0; foreach (double t8 in new[] { -.9, -.45, 0, .45, .9, 1.35, 1.9, 2.6, 3.14, -2.6, -1.9, -1.35 }.Skip(third8 * 3).Take(3)) for (double x8 = -.68; x8 < .24; x8 += .058)
                    {
                        if (seenAt != Deer5) Deer7(); low6 = x8 < -.2; scene.Yaw = side6 = (float)(t8 + .02); var view8 = View5(Deer5); (scene.Pitch, scene.Distance, scene.Target) = (view8.Pitch, view8.Distance, view8.Target); scene.Camera(); Still(3);
                        foreach (int kind8 in new[] { 0, 1, 2 })
                        {
                            var way8 = kind8 == 0 ? Round6(x8, t8, .030 * big8, .034 * big8, 44) : kind8 == 1 ? Path7([(x8, t8 - .7), (x8, t8 + .7)], 40) : Path7([(x8 - .05, t8), (x8 + .05, t8)], 40);
                            way8 = [.. way8.Where(q => q.X is > .02f and < .98f && q.Y is > .02f and < .98f)]; if (way8.Length < 8) continue; asked8++; Way6(way8); int parts8 = forecast6?.Parts.Count ?? 0; if (parts8 > 0) given8++; if (guess6 is not null) guessed8++;
                            Console.WriteLine($"everywhere {(kind8 == 0 ? "ring" : kind8 == 1 ? "over" : "along")} x {x8:F2} t {t8:F2}: {(plan6 is null ? "NO LINE" : parts8 == 0 ? "nothing" : "gives " + string.Join("+", forecast6!.Parts.Select(p => $"{p.Name} {p.Grams:F0}g")))} | {guess6?.Name ?? "-"} | {Hint6()}"); if (plan6 is null || parts8 == 0) if (args.Contains("--look")) Shot($"every-{kind8}-{x8:F2}-{t8:F2}"); plan6 = null; Forget6();
                        }
                    }
                    Say2($"{asked8} lines, {given8} give meat, {guessed8} of them as a part", true); return all;
                }
                if (Array.IndexOf(args, "--wild") is >= 0 and var chaos7) return Wild9(chaos7);
                bool Compare7(string name, MeatSoft.Portion shown)
                {
                    int actual = soft.PieceOf(shown.Grain);
                    double promised = Math.Max(1, Math.Round(shown.Grams)), weighed = actual >= 0 && Out5(actual) ? Grams(shown.Grain) : 0;
                    double error = weighed > 0 ? Math.Abs(promised - weighed) / weighed : 1;
                    int bones = weighed > 0 ? soft.RibsOf(actual).Count : 0;
                    bool match = error <= .15 && bones == shown.Ribs && (!shown.Leg || soft.LegOff && actual == soft.PieceOf(soft.Thigh));
                    Say2($"{name}: {shown.Label}, off {weighed:F1} g, error {error * 100:F1}%, ribs {bones}", match);
                    return match;
                }
                if (Flow6() && flowIndex >= 0)
                {
                    // Keep following the same piece across both cuts, the grate and the dish.
                    int first = Bodies();
                    var loop = Round6(-.01, -.35, .042, .031, 44);
                    if (flowSeed != 0) loop = [.. loop.SkipLast(handFlow.Next(1, 4)).Select(q => q + Jitter7(handFlow, .004f))];
                    Way6(loop); Shot("flow-1-preview");
                    Say2($"flow {flowSeed} meat: {Hint6()}", Names7() is ("切る" or "切る/線のとおり") && forecast6 is { Parts.Count: 1 } && Bodies() == first);
                    if (forecast6?.Parts.FirstOrDefault() is not { } sliceFlow || !Push7("切る", "flow-2-fresh")) return false;
                    Shot("flow-2-cut");
                    var here = On6(-.01, -.35);
                    Pull7(here, here + new Vector2(.22f, .06f), 70);
                    Say2("holding the piece shown", held is { } carrying && soft.PieceOf(carrying.Grain) == soft.PieceOf(sliceFlow.Grain));
                    Down7(Rock7()); Shot("flow-3-rock");
                    if (!Compare7("flow deer", sliceFlow)) return false;
                    int onStone = soft.PieceOf(sliceFlow.Grain);
                    var centre = Mid5(onStone);
                    Say2("one piece lies on the rock", Bodies() == first + 1 && Math.Abs(centre.X) < soft.BoardHalf.X && Math.Abs(centre.Z) < soft.BoardHalf.Y && Math.Abs(centre.Y - scene.BoardTop) < .09f);
                    if (seenAt != Work5) Press9(new(.93f, .30f));
                    Press9(Screen(new(.26f, scene.BoardTop, .13f))); Still(20);
                    Say2("looking at the rock", seenAt == Rock5);
                    var middle = Screen(Mid5(onStone) with { Y = scene.Target.Y });
                    Press9(middle); Shot("flow-4-asked"); foreach (var c in Asked7()) if (c.Text == "切り分ける") { Press9(new((c.At.X + 60) / 1920, (c.At.Y + 40) / 1080)); break; } Still(20); middle = Screen(Mid5(onStone) with { Y = scene.Target.Y }); Say2($"the button on the meat takes the knife: {Hint6()}", up5); var acrossFlow = new Vector2(flowSeed == 0 ? 0 : (handFlow.NextSingle() - .5f) * .064f, .32f);
                    int beforeRock = Bodies();
                    Way6([.. Enumerable.Range(0, 41).Select(n => Vector2.Clamp(middle + acrossFlow * (n / 20f - 1) + (flowSeed == 0 ? default : Jitter7(handFlow, .002f)), new(.02f), new(.98f)))]);
                    Shot("flow-4-board-preview");
                    Say2($"rock: {Hint6()}", ready5 && Names7() is ("切る" or "切る/線のとおり") && Bodies() == beforeRock && forecast6 is { Parts.Count: 1 });
                    if (forecast6?.Parts.FirstOrDefault() is not { } steak || !Push7("切る")) return false;
                    Still(60); Shot("flow-5-chops");
                    Say2($"cut on the rock: {beforeRock} to {Bodies()}", Bodies() > beforeRock);
                    if (!Compare7("flow rock", steak)) return false;
                    { var on5 = Screen(Mid5(soft.PieceOf(steak.Grain)) + new Vector3(0, .004f, 0)); Press9(on5); Say2($"with the knife in the hand a press on the meat asks: {string.Join("/", Asked7().Select(c => c.Text))}", up5 && Asked7().Select(b => b.Text).SequenceEqual(["網で焼く", "皿にのせる", "裏返す", "竿で焼く"])); Shot("flow-5-asked"); }
                    Press9(new((LayAt.X + 100) / 1920, (LayAt.Y + 40) / 1080)); if (seenAt != Work5) Press9(new(.93f, .30f)); Say2("the knife is laid down", !up5);
                    var grateFlow = scene.Fire!; var dish = scene.Dish!;
                    int cookedPiece = soft.PieceOf(steak.Grain);
                    Vector2 Pick7()
                    {
                        var mid = Mid5(cookedPiece);
                        for (int q = 0; q < 25; q++)
                        {
                            var p = Screen(mid + new Vector3(((q + 12) % 5 - 2) * .008f, .006f, ((q + 12) / 5 % 5 - 2) * .008f));
                            if (scene.Pick(p) is { } g && soft.PieceOf(g.Grain) == cookedPiece) return p;
                        }
                        return Screen(mid);
                    }
                    float Hottest7() => steak.Own.Max(i => scene.Heat.Temperature[i]);
                    float cold = Hottest7();
                    Stroke9(Pick7(), Screen(new(grateFlow.NetMiddle.X, grateFlow.Top + .02f, grateFlow.NetMiddle.Y)), 50, 10);
                    Still(60 * 12); Shot("flow-6-grate");
                    Say2($"on the grate, {cold:F1} to {Hottest7():F1} C", grateFlow.OnNet(Mid5(cookedPiece), .03f) && Hottest7() > cold && held is null);
                    if (seenAt != Work5) Press9(new(.93f, .30f));
                    Stroke9(Pick7(), Screen(new(dish.Middle.X, dish.Floor + .02f, dish.Middle.Y)), 50, 10);
                    Still(60); Shot("flow-7-plate");
                    Say2("the same piece is on the plate", held is null && dish.Over(Mid5(soft.PieceOf(steak.Grain))));
                    return all;
                }
                if (args.Contains("--halve"))
                {
                    // The hind leg on the rock is parted across the thigh bone and across the shin, bone and all.
                    Way6(Root7()); if (!Push7("切る")) return false; Pull7(On6(.19, .1), new(.78f, .08f), 80); Down7(Rock7()); if (seenAt != Work5) Go5(Work5); Rest9(); Shot("halve-0-leg"); Say2("the hind leg lies on the rock", soft.LegOff && held is null);
                    Vector3 small7 = new(9), big7 = new(-9); foreach (var part in k9.HuntMeshes("size")) if (part.Id.StartsWith("hunt-deer") && !part.Id.EndsWith("tree") && !part.Id.EndsWith("trunk")) foreach (var v in part.Vertices) { small7 = Vector3.Min(small7, v.Position); big7 = Vector3.Max(big7, v.Position); }
                    var whole7 = big7 - small7; Say2($"the whole deer finds room on the rock: {whole7.Y * 100:F0} x {Math.Max(whole7.X, whole7.Z) * 100:F0} cm on {MeatKitchen.HuntBoard.X * 200:F0} x {MeatKitchen.HuntBoard.Y * 200:F0} cm", whole7.Y <= MeatKitchen.HuntBoard.X * 2 && Math.Min(whole7.X, whole7.Z) <= MeatKitchen.HuntBoard.Y * 2);
                    int shin7 = soft.Shin, thigh7 = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && volume.IsBone(i) && soft.PieceOf(i) == soft.PieceOf(shin7)).MaxBy(i => Vector3.Distance(At6(i), At6(shin7))); Vector3 Foot7() => Vector3.Transform(k9.ShankLine.A, scene.Shank());
                    bool Halve7(string name, Vector3 on, Vector3 along, float lean, string label)
                    {
                        if (!up5) Press9(Knife9()); Still(20); along = Vector3.Normalize(along with { Y = 0 }); var over = Vector3.Transform(new Vector3(-along.Z, 0, along.X), Quaternion.CreateFromAxisAngle(Vector3.UnitY, lean)); on.Y = scene.Target.Y;
                        Vector2 a8 = Vector2.Clamp(Screen(on - over * .19f), new(.02f), new(.98f)), b8 = Vector2.Clamp(Screen(on + over * .19f), new(.02f), new(.98f)); int had8 = Bodies(); Way6([.. Enumerable.Range(0, 41).Select(n => Vector2.Lerp(a8, b8, n / 40f))]); Shot($"halve-{name}-line"); Say2($"{name}: {Hint6()}, through bone {forecast6?.Sawn}", forecast6 is { Sawn: true, Parts.Count: >= 1 } && Hint6()!.Contains(label));
                        if (!Push7("切る")) return false; Still(60); Shot($"halve-{name}-cut"); Say2($"{name}: {had8} to {Bodies()} pieces", Bodies() > had8); return Bodies() > had8;
                    }
                    var is7 = soft.LegBones()!.Value.Is; var foot7 = Vector3.Distance(Foot7(), soft.At(shin7));
                    if (!Halve7("1-thigh", is7[0], is7[1] - is7[0], .15f, "骨ごと")) return false;
                    Say2("each half has its part of the bone", soft.PieceOf(thigh7) != soft.PieceOf(shin7) && soft.HasBone(soft.PieceOf(shin7)));
                    Press9(new((LayAt.X + 100) / 1920, (LayAt.Y + 40) / 1080)); Still(20); var rest7 = soft.At(thigh7); Stroke9(Screen(Vector3.Lerp(Vector3.Transform(k9.ShankLine.A, scene.Shank()), Vector3.Transform(k9.ShankLine.B, scene.Shank()), .3f)), new(.30f, .82f), 50, 20); Still(60); Shot("halve-2-apart");
                    { var save = (scene.Target, scene.Yaw, scene.Pitch, scene.Distance); var b7 = soft.BoneOf(thigh7)!; var end7 = Vector3.Normalize(b7.ToWorld(MeatFlank.LegMarks[1].ToVector3()) - b7.ToWorld(MeatFlank.JointAt.ToVector3())); (scene.Target, scene.Yaw, scene.Pitch, scene.Distance) = (b7.ToWorld(MeatFlank.ThighAt.ToVector3()), MathF.Atan2(end7.X, end7.Z), .35f, .26f); scene.Camera(); Shot("halve-2-bone"); (scene.Target, scene.Yaw, scene.Pitch, scene.Distance) = save; scene.Camera(); }
                    Say2($"taken by the foot, the shin goes with it and the other half stays: foot {foot7 * 1000:F0} to {Vector3.Distance(Foot7(), soft.At(shin7)) * 1000:F0} mm off, half moved {Vector3.Distance(rest7, soft.At(thigh7)) * 1000:F0} mm, {Vector3.Distance(soft.At(shin7), soft.At(thigh7)) * 1000:F0} mm between", MathF.Abs(foot7 - Vector3.Distance(Foot7(), soft.At(shin7))) < .006f && Vector3.Distance(rest7, soft.At(thigh7)) < .02f);
                    var shinAt = soft.At(shin7); var toFoot = Foot7() - soft.BoneOf(shin7)!.ToWorld(MeatFlank.LegMarks[1].ToVector3()); Halve7("3-shin", shinAt - Vector3.Normalize(toFoot) * .030f, toFoot, 0, "骨ごと"); Shot("halve-4-end");
                    return all;
                }
                if (args.Contains("--free"))
                {
                    // Walking about, coming nearer, and what lies on the rock as things that move.
                    void Drag7(Vector2 a, Vector2 b, int many) { To(PointerEventKind.Down, a); for (int k = 1; k <= many; k++) { To(PointerEventKind.Move, Vector2.Lerp(a, b, k / (float)many)); Frame(); } To(PointerEventKind.Up, b); Frame(); }
                    void Two7(Vector2 a0, Vector2 b0, Vector2 a1, Vector2 b1) { void P(string f, PointerEventKind kind, Vector2 q) => MapTouch(hand, f, kind, PointerButton.Primary, q); P("a", PointerEventKind.Down, a0); P("b", PointerEventKind.Down, b0); for (int k = 1; k <= 20; k++) { P("a", PointerEventKind.Move, Vector2.Lerp(a0, a1, k / 20f)); P("b", PointerEventKind.Move, Vector2.Lerp(b0, b1, k / 20f)); Frame(); } P("a", PointerEventKind.Up, a1); P("b", PointerEventKind.Up, b1); Frame(); }
                    Go5(All5); Rest9(); float d0 = scene.Distance; Shot("free-0"); for (int n = 0; n < 6; n++) { Zoom6(MathF.Exp(-.10f), new(.44f, .40f)); Frame(); } Say2($"the wheel comes nearer: {d0:F2} to {scene.Distance:F2} m, view {seenAt}", scene.Distance < d0 * .6f && seenAt == Deer5); Shot("free-1-wheel");
                    Go5(Deer5); Rest9(); float turned7 = 0, wasA7 = scene.Yaw; bool out7 = true; var seen7 = new HashSet<int>();
                    for (int n = 0; n < 12; n++) { Drag7(new(.90f, .85f), new(.755f, .85f), 12); float step7 = MathF.IEEERemainder(scene.Yaw - wasA7, MathF.Tau); turned7 += step7; wasA7 = scene.Yaw; var eA7 = scene.Eye; out7 &= !(MathF.Abs(eA7.X) < .75f && MathF.Abs(eA7.Z) < .36f && eA7.Y < scene.BoardTop) && eA7.Y > scene.Fire!.Ground; seen7.Add(seenAt); Shot($"free-2-round-{n:D2}"); }
                    Say2($"a finger walks all the way round: {turned7 * 180 / MathF.PI:F0} degrees, views {string.Join(",", seen7)}, parts dropped {MeatScene.Thinned}, corners {MeatScene.CornersPeak}", turned7 > MathF.Tau * .98f && out7 && seen7.SetEquals([Deer5]) && MeatScene.Thinned == 0);
                    scene.Yaw = MathF.PI; side6 = MathF.PI; Still(3); Shot("free-3-back");
                    var behind9 = new List<string> { "背中側へ", "お腹側へ" };
                    if (MeatFlank.Head) behind9.Add("頭側へ");
                    if (pole7 != null) behind9.Add("丸焼きにする");
                    Say2($"from behind one works as well: {string.Join("/", Sides6().Select(c => c.Text))}, {Hint6()}",
                        MeatFlank.Near == -1 && HideStage6() && OnSide6(On6(-.01, -.35)) &&
                        Sides6().Select(c => c.Text).Order().SequenceEqual(behind9.Order()));
                    Go5(Deer5); Rest9(); d0 = scene.Distance; Two7(new(.44f, .50f), new(.44f, .62f), new(.44f, .40f), new(.44f, .72f)); Say2($"two fingers come nearer: {d0:F2} to {scene.Distance:F2} m", scene.Distance < d0 * .55f && !hand.Peeling && trace6 is null); Shot("free-4-pinch");
                    Go5(Work5); Rest9(); var t7 = scene.Target; Drag7(new(.20f, .95f), new(.35f, .95f), 15); Say2($"a finger beside things moves the view: {(scene.Target - t7) * 1000:F0} mm", Vector3.Distance(scene.Target, t7) > .10f); Shot("free-5-moved");
                    side6 = .02f; Go5(Deer5); Rest9(); Way6(Root7()); if (!Push7("切る")) return false; Pull7(On6(.19, .1), new(.78f, .08f), 80); Rest9(); Still(40); Shot("free-6-leg-hand"); Down7(Rock7()); Still(60); Shot("free-6-leg-rock"); Say2($"the foot lies on the rock, {soft.FootDeep() * 1000:F1} mm in it", soft.FootDeep() < .003f);
                    { var save = (scene.Target, scene.Yaw, scene.Pitch, scene.Distance); (scene.Target, scene.Yaw, scene.Pitch, scene.Distance) = (soft.At(soft.Shin), -.3f, .5f, .55f); Shot("free-6-leg-near"); (scene.Target, scene.Yaw, scene.Pitch, scene.Distance) = save; scene.Camera(); }
                    Vector2 Leg7() => Screen(Mid5(soft.PieceOf(soft.Thigh)));
                    float LegHeight7() => Mid5(soft.PieceOf(soft.Thigh)).Y - scene.BoardTop;
                    float beforeDish = LegHeight7();
                    if (seenAt != Work5) Go5(Work5); Rest9(); var dish7 = scene.Dish!; Stroke9(Leg7(), Screen(new(dish7.Middle.X, dish7.Floor + .02f, dish7.Middle.Y)), 60, 20); Rest9(); Still(120); Shot("free-7-leg-dish");
                    int two9 = -1; float Buried7() { float deep = 0; int p = soft.PieceOf(two9), q = soft.PieceOf(soft.Thigh); var a = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == p).Select(soft.At).ToArray(); var middle = a.Aggregate(Vector3.Zero, (s, v) => s + v) / a.Length; int inside = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == q && soft.At(i) is var g && Vector3.Distance(g, middle) < .05f) foreach (var v in a) if (Vector3.Distance(v, g) < volume.H * .45f) { inside++; break; } deep = (float)(inside * volume.H * .1f); return deep; }
                    float Deep7(int grain) { int p = soft.PieceOf(grain); float deep = 0; foreach (int i in volume.Some(3)) if (volume.Inside[i] && soft.PieceOf(i) == p && soft.At(i) is var q && dish7.Top(q) is { } wood && dish7.Over(q)) deep = Math.Max(deep, wood.High - q.Y); return deep; }
                    Say2($"the leg lies on the plate and not in it: meat {Deep7(soft.Thigh) * 1000:F1} mm, foot {soft.FootDeep() * 1000:F1} mm", Deep7(soft.Thigh) < .003f && soft.FootDeep() < .003f);
                    Go5(Work5); Rest9(); Stroke9(Leg7(), Screen(new(-.10f, scene.BoardTop, .02f)), 60, 5); Still(120); Shot("free-8-leg-back"); Say2($"let go of, it fell and lies on the rock: held {held is not null}, foot {soft.FootDeep() * 1000:F1} mm", held is null && soft.FootDeep() < .003f && Mid5(soft.PieceOf(soft.Thigh)).Y > scene.BoardTop);
                    int backLeg = soft.PieceOf(soft.Thigh);
                    float gapLeg = soft.BoundsOf(backLeg, Quaternion.Identity, default, false).Low.Y - scene.BoardTop;
                    Say2($"leg on rock before/after plate {beforeDish * 1000:F1}/{LegHeight7() * 1000:F1} mm, bottom gap {gapLeg * 1000:F1} mm",
                        !soft.Solid(backLeg) && Where7(backLeg) == Rock && gapLeg <= .012f && LegHeight7() <= beforeDish + .020f);
                    // A second piece is drawn through where the leg lies: the leg gives way.
                    Go5(Deer5); Rest9(); Way6(Round6(-.02, .2, .045, .034, 44)); if (!Push7("切る")) return false; var on7 = On6(-.02, .2); Pull7(on7, on7 + new Vector2(.14f, .05f), 50); if (held is null) { Say2("a second piece in the hand", false); return false; } int two7 = held.Value.Grain; two9 = two7; Down7(Screen(new(.27f, scene.BoardTop, .14f))); Go5(Work5); Rest9(); Shot("free-9-two"); var leg0 = Mid5(soft.PieceOf(two7)); var from7 = Mid5(soft.PieceOf(soft.Thigh)); Vector2 a9 = Screen(from7), b9 = Screen(leg0 + new Vector3(.06f, 0, -.01f));
                    To(PointerEventKind.Down, a9); Frame(); for (int n = 1; n <= 90; n++) { To(PointerEventKind.Move, Vector2.Lerp(a9, b9, n / 90f)); Frame(); if (n is 45 or 70) Shot($"free-9-push-{n}"); } To(PointerEventKind.Up, pointed); Still(90); Shot("free-9-pushed"); var leg1 = Mid5(soft.PieceOf(two7)); var end7 = Mid5(soft.PieceOf(soft.Thigh));
                    Shot("free-9-end"); Say2($"the leg carried into the small piece pushes it: it moved {Vector3.Distance(leg0, leg1) * 1000:F0} mm, leg from {from7 * 1000:F0} to {end7 * 1000:F0}", Vector3.Distance(leg0, leg1) > .010f && end7.Y > scene.BoardTop); Say2($"nothing lies in another thing: {Buried7() * 1000:F1} mm", Buried7() < .004f);
                    if (args.Contains("--carry"))
                    {
                        var net8 = scene.Fire!; var dish8 = scene.Dish!; int leg8 = soft.Thigh; if (seenAt != Work5) Go5(Work5); Rest9(); Still(20);
                        Vector2 On8(int grain) { int piece = soft.PieceOf(grain); var mid = Mid5(piece); for (int q = 0; q < 49; q++) { var p = Screen(mid + new Vector3(((q + 24) % 7 - 3) * .008f, .006f, ((q + 24) / 7 % 7 - 3) * .008f)); if (scene.Pick(p) is { } g && soft.PieceOf(g.Grain) == piece) return p; } return Screen(mid); }
                        string Names8() => string.Join("/", Asked7().Select(c => c.Text)); bool Push8(string what) { foreach (var c in Asked7()) if (c.Text == what) { To(PointerEventKind.Down, new((c.At.X + c.At.Width / 2) / 1920, (c.At.Y + c.At.Height / 2) / 1080)); Still(3); To(PointerEventKind.Up, pointed); Frame(); Rest9(); Still(40); return true; } return false; }
                        Press9(On8(two9)); Shot("carry-1-asked"); Say2($"a press on meat asks where to: {Names8()}", Names8() == "網で焼く/皿にのせる/切り分ける/裏返す/竿で焼く"); Push8("網で焼く"); Say2("the button lays it on the grate", held is null && Where7(soft.PieceOf(two9)) == Grate && net8.OnNet(Mid5(soft.PieceOf(two9)), .01f)); Shot("carry-2-grate");
                        Still(120); Shot("carry-2-timer"); Say2($"beside the meat stands how far it is and how long it takes: {string.Join(" / ", timersAt7.Select(c => $"{c.Name} {c.State} {c.Line}"))}", timersAt7 is [{ Bar: true, Name: var name7, State.Length: > 0, Line: var line7 }] && name7.StartsWith("鹿肉") && line7.Contains("約"));
                        if (args.Contains("--grill")) { var seen7b = seenAt; foreach (float yaw7c in new[] { .02f, 1.57f, 3.12f, -1.57f }) { side6 = yaw7c; low6 = false; Go5(Deer5); Rest9(); Still(20); if (yaw7c is .02f or 3.12f) Shot($"carry-2-timer-deer-{(yaw7c > 1 ? 1 : 0)}"); Say2($"at the deer, turned {yaw7c:F2}, it is told as well: {string.Join(" / ", timersAt7.Select(c => $"{c.State} {c.Line}"))}", timersAt7 is [{ Bar: false } far7] && far7.State.StartsWith("網の肉")); } side6 = .02f; Go5(seen7b); Rest9(); }
                        Press9(On8(two9)); Still(60); Say2($"on the grate a press asks as well: {Names8()}", Names8() == "裏返す/皿にのせる/岩にのせる/竿で焼く" && turning is null); Push8("裏返す"); Still(60); Shot("carry-3-turned"); Press9(On8(two9)); Push8("皿にのせる"); Say2("the button lays it on the plate", held is null && Where7(soft.PieceOf(two9)) == Plate); Shot("carry-4-plate");
                        Say2("a slice keeps the original bowl", !dish8.LongPlate && dish8.Middle == dish8.Home &&
                            dish8.Half == new Vector2(MeatDish.Edge));
                        Say2("slice casts onto the bowl", dish8.ShadedWood(MeatScene.Hash, soft).VertexColors!.Any(c => c.X < .99f));
                        if (!args.Contains("--grill"))
                        {
                            void Tap7(UiBounds b) { To(PointerEventKind.Down, new((b.X + b.Width / 2) / 1920, (b.Y + b.Height / 2) / 1080)); Still(3); To(PointerEventKind.Up, pointed); Frame(); } string Offer7() => string.Join("/", Done7().Select(b => b.Text));
                            Say2($"on the plate one is asked: {Offer7()}", Offer7() == "これで完成/まだ続ける" && ending < 0); Tap7(Done7()[1].At); Still(40); Say2("one goes on, and is not asked again", Done7().Count == 0 && ending < 0);
                            Press9(On8(two9)); Say2($"a press on the plate offers it again: {Names8()}", Names8().Contains("これで完成")); Push8("これで完成"); Still(260); Say2("called done, the plate stays in sight", Ended() && done7 && seenAt == Dish5 && !leaving); Shot("carry-4-done");
                            Say2("same three buttons on a small plate", !platterShot7 && reviewAt7 < 0 &&
                                FreeOverlay() != null && PhotoOverlay7() == null && MeatWords.FinishKeys(false).Length == 3);
                            Tap7(MeatWords.OnwardAt); Rest9(); Still(30); Say2("the same deer goes on", ending < 0 && seenAt == Work5 && !leaving && Where7(soft.PieceOf(two9)) == Plate);
                        }
                        Press9(On8(two9)); Push8("岩にのせる"); Say2("and back on the rock", held is null && Where7(soft.PieceOf(two9)) == Rock && Mid5(soft.PieceOf(two9)).Y > scene.BoardTop);
                        if (args.Contains("--old")) scene.Heat.Even = false; void Told8(string to, Vector2 at) => Console.WriteLine($"     to the {to}, let go at {at.X:F3} {at.Y:F3}: fire {ToFire7(at)}, dish {ToDish7(at)}, lies {Where7(soft.PieceOf(two9))} at {Mid5(soft.PieceOf(two9)) * 1000:F0}, held {held is not null}, seen {seenAt}, picked at {On8(two9)}, asked {Names8()}");
                        // Let go beside the mark, as a thumb does.
                        var luck8 = new Random(5); int hitNet = 0, hitDish = 0, oldNet = 0, oldDish = 0; int tries8 = args.Contains("--grill") ? 0 : 10; for (int n = 0; n < tries8; n++)
                        {
                            Vector2 Beside8(Vector2 at) { float a = luck8.NextSingle() * MathF.Tau, r = .06f + .07f * luck8.NextSingle(); return at + new Vector2(MathF.Cos(a) * r * 9 / 16, MathF.Sin(a) * r); }
                            if (seenAt != Work5) { Go5(Work5); Rest9(); } var c8 = Corners(); var to = Beside8((c8[0] + c8[1] + c8[2] + c8[3]) / 4); if (ByGrate(to)) oldNet++; Stroke9(On8(two9), to, 40, 6); Rest9(); Still(30); if (Where7(soft.PieceOf(two9)) == Grate && held is null) hitNet++; Told8("grate", to);
                            if (seenAt != Work5) { Go5(Work5); Rest9(); } to = Beside8(Screen(new(dish8.Middle.X, dish8.Floor, dish8.Middle.Y))); if (ByDish5(to)) oldDish++; Stroke9(On8(two9), to, 40, 6); Rest9(); Still(30); if (Where7(soft.PieceOf(two9)) == Plate && held is null) hitDish++; Told8("plate", to);
                        }
                        Say2($"let go 65 to 140 points beside the middle: on the grate {hitNet} of {tries8} (before {oldNet}), on the plate {hitDish} of {tries8} (before {oldDish})", hitNet == tries8 && hitDish == tries8);
                        Press9(On8(two9)); Push8("岩にのせる"); Press9(On8(leg8)); Shot("carry-5-leg"); Push8("網で焼く"); Still(180); var lies8 = Mid5(soft.PieceOf(leg8)); Say2($"the whole leg stays on the grate: middle {lies8 * 1000:F0}, {Grams(leg8):F0} g", held is null && Where7(soft.PieceOf(leg8)) == Grate && lies8.Y > net8.Top - .005f); Shot("carry-6-leg-grate");
                        if (args.Contains("--clock"))
                        {
                            // How true the time beside the meat is: the fire alone goes on, without pictures between, and the meat is turned as one would.
                            Clock8(leg8); return all;
                        }
                        if (args.Contains("--grill"))
                        {
                            // The leg left on the fire for half a minute, turned once: how often the meat is worked out, and that it still shrinks.
                            if (args.Contains("--eager")) soft.Patient = false; var warm8 = new List<double>(); int calm8 = 0, most8 = 0, run8 = 0; (Vector3 Low, Vector3 High) Box8() { var low = new Vector3(9); var high = new Vector3(-9); int piece = soft.PieceOf(leg8); foreach (int i in volume.Some(3)) if (volume.Inside[i] && soft.PieceOf(i) == piece) { var p = soft.At(i); low = Vector3.Min(low, p); high = Vector3.Max(high, p); } return (low, high); }
                            var was8 = Box8(); for (int n = 0; n < 1800; n++) { if (n == 900) { Press9(On8(leg8)); Push8("裏返す"); } Still(1); warm8.Add(soft.StepTook); if (soft.Asleep(soft.CellOf(leg8))) { calm8++; run8 = 0; } else most8 = Math.Max(most8, ++run8); }
                            warm8.Sort(); Shot("grill-early"); if (args.Contains("--long")) { for (int n = 1; n <= 5400; n++) { Still(1); if (n % 900 == 0) Shot($"grill-long-{n / 60}"); if (n % 1800 == 0) { Press9(On8(leg8)); Push8("裏返す"); } } } else for (int n = 0; n < 300; n++) { scene.Cook(6); if (n % 10 == 0) Still(2); if (n % 60 == 59) { Press9(On8(leg8)); Push8("裏返す"); Still(60); } } Still(120); var is8 = Box8(); Shot("grill-leg"); Say2($"half a minute on the fire: at rest {calm8 * 100 / warm8.Count} percent of the time, longest stir {most8} steps, a step {warm8.Average():F2} ms, p95 {warm8[warm8.Count * 95 / 100]:F2}", args.Contains("--eager") || calm8 > warm8.Count / 2);
                            Say2($"five more minutes: {(was8.High - was8.Low) * 1000:F0} -> {(is8.High - is8.Low) * 1000:F0} mm, firm {Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && !volume.IsBone(i) && soft.PieceOf(i) == soft.PieceOf(leg8)).Average(i => scene.Heat.Firm[i]):F2}; lies on the grate {Where7(soft.PieceOf(leg8)) == Grate}", Where7(soft.PieceOf(leg8)) == Grate); return all;
                        }
                        float Core8() { int piece = soft.PieceOf(leg8); var peak = new List<float>(); foreach (int i in volume.Some(5)) if (volume.Inside[i] && !volume.IsBone(i) && soft.PieceOf(i) == piece) peak.Add(scene.Heat.Peak[i]); peak.Sort(); return peak.Take(peak.Count / 4).Average(); }
                        string how8 = ""; float at4 = 0; for (int s = 1; s <= 600; s++) { scene.Cook(6); if (s % 30 == 0) Still(2); if (s % 60 == 0 && s <= 300) { Press9(On8(leg8)); Push8("裏返す"); Still(60); } if (s % 60 == 0) { how8 += $" {s / 60} min {Core8():F0} C,"; if (s == 240) { at4 = Core8(); Shot("carry-7-leg-done"); } if (s >= 300) break; } }
                        Say2($"the leg, turned every minute:{how8} heat passes {scene.Heat.Eased(leg8):F1} times as fast; lies on the grate {Where7(soft.PieceOf(leg8)) == Grate}", at4 >= MeatGauge.Rare);
                    }
                    return all;
                }
                if (args.Contains("--stray"))
                {
                    void Drag7(Vector2 a, Vector2 b, int many) { To(PointerEventKind.Down, a); for (int k = 1; k <= many; k++) { To(PointerEventKind.Move, Vector2.Lerp(a, b, k / (float)many)); Frame(); } To(PointerEventKind.Up, b); Frame(); }
                    // Hands that miss: nothing may be cut, torn off or carried away by them.
                    var luck9 = new Random(3); int lines = 0, tore = 0, tries = 0; float Any9(float a, float b) => a + (b - a) * luck9.NextSingle(); Deer7(); Still(20);
                    Vector2 bodyLow = new(9), bodyHigh = new(-9); for (int i = 0; i < 40; i++) for (int k = 0; k < 24; k++) if (new Vector2(.30f + .01f * i, .05f + .04f * k) is var p && OnSide6(p)) { bodyLow = Vector2.Min(bodyLow, p); bodyHigh = Vector2.Max(bodyHigh, p); }
                    // Beside the deer, up, down and away from it.
                    for (int n = 0; n < 24; n++) { bool right = n % 2 == 0; var a = new Vector2(right ? bodyHigh.X + Any9(.03f, .20f) : bodyLow.X - Any9(.03f, .20f), Any9(.25f, .75f)); if (Buttons7().Any(b => MeatWords.Inside(b.At, a))) continue; var go = new Vector2((right ? 1 : -1) * Any9(0, .12f), Any9(-.2f, .2f)); int left = Left9(); tries++; Drag7(a, Vector2.Clamp(a + go, new(.02f), new(.98f)), 14); Still(2); if (plan6 is not null) { lines++; plan6 = null; Forget6(); } if (Left9() != left) tore++; if (seenAt != Deer5) { Go5(Deer5); } scene.Yaw = side6 = .02f; Go5(Deer5); Rest9(); }
                    Say2($"{tries} strokes beside the deer: lines {lines}, torn {tore}", lines == 0 && tore == 0);
                    // Begun well clear of the deer and drawn onto it, it is a line; up and down beside it one still walks round.
                    int drew9 = 0, strokes9 = 0; string how9 = "";
                    foreach (float aside9 in new[] { .03f, .07f, .11f, .15f }) foreach (bool right in new[] { false, true }) foreach (float end in new[] { .5f, 1.25f })
                    {
                        float y = .40f + .5f * aside9, lowX = 9, highX = -9; for (int k = 0; k <= 200; k++) if (new Vector2(.30f + .002f * k, y) is var q && OnSide6(q)) { lowX = Math.Min(lowX, q.X); highX = Math.Max(highX, q.X); }
                        var a = new Vector2(right ? highX + aside9 : lowX - aside9, y - .02f); if (Buttons7().Any(b => MeatWords.Inside(b.At, a))) continue;
                        var b9 = new Vector2(right ? highX + (lowX - highX) * end : lowX + (highX - lowX) * end, y + .02f); float yaw9 = scene.Yaw; strokes9++;
                        Drag7(a, b9, 20); Still(2); bool line9 = plan6 is not null && MathF.Abs(scene.Yaw - yaw9) < .001f; if (line9) drew9++; else how9 += $" {aside9} {(right ? "right" : "left")} {end}: {plan6 is not null}, turned {scene.Yaw - yaw9:F3}";
                        if (aside9 == .15f && end > 1) Shot(right ? "stray-0-from-the-right" : "stray-0-from-the-left"); plan6 = null; Forget6();
                    }
                    Say2($"drawn onto the deer from outside: {drew9} lines of {strokes9}{how9}", strokes9 > 8 && drew9 == strokes9);
                    foreach (int steps9 in new[] { 1, 2, 3 }) { Drag7(new(bodyLow.X - .07f, .5f), new(bodyHigh.X + .05f, .52f), steps9); Still(2); Say2($"flicked across in {steps9} pictures it is a line: {plan6 is not null}", plan6 is not null); if (steps9 == 1) Shot("stray-0-flick"); plan6 = null; Forget6(); }
                    { float yaw9 = scene.Yaw; var a = new Vector2(bodyLow.X - .10f, .5f); Drag7(a, a - new Vector2(.12f, 0), 14); Say2($"drawn away from it one still walks round: {scene.Yaw - yaw9:F2}", plan6 is null && MathF.Abs(scene.Yaw - yaw9) > .1f); scene.Yaw = side6 = .02f; Go5(Deer5); Rest9(); }
                    // A trembling press on whole hide, long and short, and a press that takes the line away.
                    lines = 0; for (int n = 0; n < 12; n++) { var a = On6(Any9(-.12f, .12f), Any9(-.6f, .4f)); To(PointerEventKind.Down, a); for (int k = 0; k < 4 + n * 6; k++) { To(PointerEventKind.Move, a + new Vector2(Any9(-.004f, .004f), Any9(-.007f, .007f))); Frame(); } To(PointerEventKind.Up, pointed); Frame(); if (plan6 is not null) { lines++; plan6 = null; Forget6(); } }
                    Say2($"12 trembling presses on the hide: lines {lines}", lines == 0);
                    Way6(Round6(.0, -.35, .040, .030)); Say2("a line is drawn", plan6 is not null); Press9(On6(.0, .15)); Say2("a press on the body leaves it there", plan6 is not null);
                    // A button one slides off does nothing; let go of on it, it acts.
                    var own9 = Choices6()[0]; Vector2 In9(UiBounds b) => new((b.X + b.Width / 2) / 1920, (b.Y + b.Height / 2) / 1080); To(PointerEventKind.Down, In9(own9.At)); Still(3); for (int k = 1; k <= 8; k++) { To(PointerEventKind.Move, In9(own9.At) + new Vector2(.02f * k, .01f * k)); Frame(); } To(PointerEventKind.Up, pointed); Still(20); Say2("a button one slides off does nothing", run6 is null && plan6 is not null && cut6.Hide == 0);
                    To(PointerEventKind.Down, In9(EndAt)); Still(2); To(PointerEventKind.Up, pointed); Still(3); Shot("stray-1-end"); Say2("no button ends it", ending < 0); To(PointerEventKind.Down, In9(EndAt)); Still(2); To(PointerEventKind.Up, pointed); Still(3); Say2("nor a second press there", ending < 0); Rest9(); Say2($"as anywhere beside the deer, it takes the line away, then steps back: view {seenAt}", plan6 is null && seenAt != Deer5 && cut6.Hide == 0); Deer7(); Rest9(); Way6(Round6(.0, -.35, .040, .030)); Say2("one comes back and draws again", plan6 is not null && seenAt == Deer5);
                    // The knife beside the deer: with it every stroke is a line.
                    Push7("皮を切る"); Rest9(); var edge9 = PullLine6(); Say2("the edge shines", edge9.Length == 2); var steel9 = Lying(); Vector2 k9b = Screen((steel9.A + steel9.B) / 2 + Flat5(steel9.Along)); Press9(k9b); Shot("stray-2-knife"); Say2($"a press on the knife beside the deer takes it: {Hint6()}", sure6);
                    int left9b = Left9(); Drag7(edge9[0], edge9[1], 30); Rest9(); Say2($"with it a stroke from the edge is a line and tears nothing: {Names7()}", Left9() == left9b && plan6 is not null && !hand.Peeling); Shot("stray-3-line"); Press9(new(.10f, .85f)); Press9(In9(LayAt)); Say2("the button lays it down", !sure6);
                    // A second finger while the hide is drawn does not disturb it; a break of the touch does not tear it off.
                    void P9(string f, PointerEventKind kind, Vector2 q) { MapTouch(hand, f, kind, PointerButton.Primary, q); if (f == "a") pointed = q; Frame(); }
                    edge9 = PullLine6(); P9("a", PointerEventKind.Down, edge9[0]); for (int k = 1; k <= 10; k++) P9("a", PointerEventKind.Move, Vector2.Lerp(edge9[0], edge9[1], k * .006f)); bool pulling9 = hand.Peeling || rip6 is not null; P9("b", PointerEventKind.Down, new(.2f, .8f)); Still(3); P9("b", PointerEventKind.Move, new(.3f, .7f)); P9("b", PointerEventKind.Up, new(.3f, .7f)); Say2($"a second finger changes nothing: pulling {pulling9}, still {hand.Peeling || rip6 is not null}", (hand.Peeling || rip6 is not null) == pulling9);
                    int had9b = Left9(); P9("a", PointerEventKind.Cancel, pointed); Rest9(); Still(60); Say2($"a touch that breaks off tears nothing: {had9b} to {Left9()}, pulling {pulling9}", pulling9 && Left9() >= had9b * .97f);
                    {
                        // From a finger's breadth inside the cut: away from it at any slant the hide comes, along it a line is drawn.
                        var seen9 = new List<string>(); int right9 = 0, asked9 = 0; var wide9 = new Vector2(16f / 9, 1); // Not at the mark that is to be pulled: there every way pulls.
                        Way6([.. Enumerable.Range(0, 31).Select(k => On6(-.21, -1.0 + 1.5 * k / 30))]); Push7("皮を切る"); Rest9(); Still(40); var slit9 = On6(-.21, -.25); Shot("stray-4-slit");
                        if (scene.Skin!.Nearest(p => Wide6(slit9, Screen(p)), scene.Eye) is not { } far9) { Say2("the long cut is there", false); return all; } Console.WriteLine($"     its mark is {Wide6(slit9, PullLine6() is { Length: 2 } m9 ? m9[0] : default):F3} away, its edge {far9.Far:F3}"); var root9 = Screen(far9.At); var to9 = Vector2.Normalize((Screen(far9.At + scene.Skin!.Over(far9.Point)) - root9) * wide9);
                        foreach (float slant in new[] { 88f, -88, 50, -50, 0 })
                        {
                            float a9 = slant * MathF.PI / 180; var go9 = new Vector2(to9.X * MathF.Cos(a9) - to9.Y * MathF.Sin(a9), to9.X * MathF.Sin(a9) + to9.Y * MathF.Cos(a9)); var start9 = root9 + to9 * .028f / wide9;
                            To(PointerEventKind.Down, start9); Frame(); for (int k = 1; k <= 8; k++) { To(PointerEventKind.Move, start9 + go9 * (.004f * k) / wide9); Frame(); } bool pulls9 = hand.Peeling || rip6 is not null; /* drawn far enough it already comes by itself */ To(PointerEventKind.Cancel, pointed); Rest9(); Still(50); plan6 = null; Forget6(); asked9++; if (pulls9 == (MathF.Abs(slant) < 60)) right9++; seen9.Add($"{slant:F0}:{(pulls9 ? "pull" : "line")}");
                        }
                        Say2($"beside the cut the way of the hand is understood: {right9} of {asked9}, {string.Join(" ", seen9)}", right9 == asked9);
                    }
                    // Over the rock, bare-handed.
                    Go5(Work5); Rest9(); return all;
                }
                if (args.Contains("--head"))
                {
                    // Down to the head by the button; its hide comes, and so does meat of shoulder, neck and cheek.
                    void Side8(string name) { foreach (var c in Sides6()) if (c.Text == name) { Press9(Middle7(c.At)); break; } Still(60); }
                    Deer7(); Still(20); Side8("頭側へ"); Shot("head-0"); Say2($"the button goes down to the head: {scene.Target.Y - scene.Fire!.Ground:F2} m, pitch {scene.Pitch:F2}, view {seenAt}, {string.Join("/", Sides6().Select(c => c.Text))}", seenAt == Deer5 && Sides6().Any(c => c.Text == "お尻側へ"));
                    foreach (var (name8, x8, t8, w8, h8) in new[] { ("ほほ肉", -.650, .15, .045, .075), ("首の肉", -.50, .0, .055, .10), ("肩の肉", -.345, .2, .070, .085) })
                    {
                        if (seenAt != Deer5) { Deer7(); Still(20); } if (Sides6().Any(c => c.Text == "頭側へ")) Side8("頭側へ");
                        int had8 = Bodies(); Way6(Round6(x8, t8, w8, h8, 44)); Shot($"head-{name8}-line"); string text8 = forecast6?.Parts is { Count: > 0 } p8 ? $"{p8[0].Label} {p8[0].Grams:F0} g" : "nothing"; bool pushed8 = Push7("切る"); Rest9(600); Shot($"head-{name8}-cut");
                        Pull7(On6(x8, t8), On6(x8, t8) + new Vector2(.17f, -.06f), 40); Down7(Rock7()); Still(60); Shot($"head-{name8}-off"); Say2($"{name8}: guess {text8}, cut {pushed8}, {had8} to {Bodies()}, {string.Join(", ", Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Select(l => $"{Grams(l.Grain):F0} g"))}", Bodies() > had8 && text8.StartsWith(name8));
                    }
                    Go5(All5); Rest9(); Shot("head-end"); return all;
                }
                void Clock8(int one8)
                {
                    // Laid on the middle of the grate and turned over whenever the card says so.
                    void Lay8(bool over) { var f = scene.Fire!; soft.Put(soft.PieceOf(one8), over ? Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI) : Quaternion.Identity, new(f.NetMiddle.X, f.NetMiddle.Y), f.Top + .002f); Still(60); }
                    Lay8(false); var told8 = new List<(float At, float Left)>(); float ready8 = -1; int turns8 = 0; for (int n = 1; n <= 60 * 600; n++)
                    {
                        gauge!.Step(Cooks, speed); if (n % 6 == 0) scene.Cook(.1f * speed); if (gauge.Of(soft.PieceOf(one8)) is not { } g8) { if (n > 600) break; continue; }
                        if (n % 300 == 0) { told8.Add((n / 60f, g8.Left)); Console.WriteLine($"     {Grams(one8):F0} g after {n / 60} s: core {g8.Core:F1}, mean {g8.Mean:F1}, rate {g8.Rate:F2}, said {g8.Left:F0} s"); }
                        if (g8.Core >= MeatGauge.Ready) { ready8 = n / 60f; break; } if (g8.Turn && turns8 < 6 && n % 60 == 0) { turns8++; Lay8(turns8 % 2 == 1); }
                    }
                    float worst8 = told8.Where(q => q.At >= 5 && q.At < ready8 - 5).Select(q => q.Left < 0 ? 1 : MathF.Abs(q.Left - (ready8 - q.At)) / ready8).DefaultIfEmpty(0).Max(); Say2($"{Grams(one8):F0} g is ready after {ready8:F0} s, turned {turns8} times; the time told was off by {worst8 * 100:F0} percent of it at most", ready8 > 0 && worst8 < .30f);
                }
                if (args.Contains("--held"))
                {
                    // Round to the belly by the button, a piece from there, then the knife taken up from the rock.
                    void Side7(string name) { foreach (var c in Sides6()) if (c.Text == name) { Press9(new((c.At.X + c.At.Width / 2) / 1920, (c.At.Y + c.At.Height / 2) / 1080)); break; } Still(10); }
                    Deer7(); Still(20); Shot("held-0-side"); Side7("お腹側へ"); Shot("held-1-belly"); Say2($"the button walks round to the belly: {scene.Yaw:F2}", MathF.Abs(scene.Yaw - 1.57f) < .02f);
                    float from7 = scene.Yaw; Pull7(new(.82f, .72f), new(.62f, .72f), 20); To(PointerEventKind.Up, pointed); Frame(); Say2($"a finger beside it goes on round: {from7:F2} to {scene.Yaw:F2}", scene.Yaw > from7 + .4f); scene.Yaw = side6 = 1.38f; Still(2); To6(1); Shot("held-1-farthest");
                    int had = Bodies(); Way6(Round6(-.02, 1.15, .042, .030, 44)); Shot("held-2-line"); Say2($"a ring at the belly: {Hint6()}", Names7() is ("切る" or "切る/線のとおり") && forecast6 is { Parts.Count: 1 });
                    if (forecast6?.Parts.FirstOrDefault() is not { } piece7 || !Push7("切る")) return false; Shot("held-2-cut");
                    var on7 = On6(-.02, 1.15); Pull7(on7, on7 + new Vector2(.14f, .05f), 50); Say2("it is in the hand", held is { } h7 && soft.PieceOf(h7.Grain) == soft.PieceOf(piece7.Grain)); Down7(Rock7()); if (!Compare7("belly", piece7)) return false;
                    if (seenAt != Work5) Press9(new(.93f, .30f)); Shot("held-3-work"); Say2($"the help names the knife: {Hint6()}", Hint6() is { } say7 && say7.Contains("包丁"));
                    Press9(Knife9()); Still(20); Shot("held-4-knife"); Say2($"a press on the knife takes it up: {up5}, {Hint6()}", up5 && seenAt == Rock5);
                    // Begun in the middle of the meat, where a bare hand would carry it off.
                    var at7 = Mid5(soft.PieceOf(piece7.Grain)); var mid7 = Screen(at7 with { Y = scene.Target.Y }); int before7 = Bodies(); To(PointerEventKind.Move, mid7); Still(4); Shot("held-4-over");
                    Way6([.. Enumerable.Range(0, 31).Select(n => mid7 + new Vector2(0, -.30f + .60f * n / 30f))]); Shot("held-5-line"); Say2($"a stroke is a line, the meat stays: {Hint6()}", ready5 && held is null && Names7() is ("切る" or "切る/線のとおり"));
                    if (!Push7("切る")) return false; Still(60); Shot("held-6-cut"); Say2($"cut: {before7} to {Bodies()}, the knife still in the hand {up5}", Bodies() > before7 && up5);
                    { var again = Mid5(soft.PieceOf(piece7.Grain)); var m8 = Screen(again with { Y = scene.Target.Y }); int now8 = Bodies(); To(PointerEventKind.Down, m8); Frame(); for (int n = 1; n <= 20; n++) { To(PointerEventKind.Move, m8 + new Vector2(.012f * n, 0)); Frame(); } To(PointerEventKind.Up, pointed); Frame(); Still(20); Say2("begun in the meat, it is still not carried", held is null && soft.PieceOf(piece7.Grain) >= 0 && Vector3.Distance(Mid5(soft.PieceOf(piece7.Grain)), again) < .004f && Bodies() == now8); }
                    if (ready5) Press9(new(.05f, .30f)); if (!up5) Press9(Knife9()); Press9(new((LayAt.X + 100) / 1920, (LayAt.Y + 40) / 1080)); Still(20); Shot("held-7-down"); Say2($"the button lays it down: {up5}, view {seenAt}", !up5 && seenAt == Work5);
                    var fire7 = scene.Fire!; Stroke9(Screen(Mid5(soft.PieceOf(piece7.Grain))), Screen(new(fire7.NetMiddle.X, fire7.Top + .02f, fire7.NetMiddle.Y)), 50, 10); Still(60); Shot("held-8-grate"); Say2("and the piece goes to the grate", held is null && fire7.OnNet(Mid5(soft.PieceOf(piece7.Grain)), .03f));
                    Deer7(); Press9(new(.05f, .30f)); if (seenAt != Deer5) Press9(Loin9()); Still(20); Say2($"back at the deer one is on the side one left: {scene.Yaw:F2}", seenAt == Deer5 && scene.Yaw > 1.3f); Side7("横側へ"); Say2($"and round again: {scene.Yaw:F2}", MathF.Abs(scene.Yaw - .02f) < .02f); Side7("背中側へ"); Shot("held-9-back"); Say2($"to the back: {scene.Yaw:F2}", MathF.Abs(scene.Yaw + 1.57f) < .02f);
                    return all;
                }
                if (Flow6() && Array.IndexOf(args, "--foretell") is >= 0 and var fi7)
                {
                    int sample = int.Parse(args[fi7 + 1], System.Globalization.CultureInfo.InvariantCulture);
                    var rng = new Random(sample);
                    int matches = 0, negatives = 0;
                    void Trial7(string name, Vector2[] path, Vector2 pick, bool expected, bool flick = false)
                    {
                        int had = Bodies(), links = volume.CutLinks;
                        Way6([.. path.Select(q => q + Jitter7(rng, .0025f))]);
                        Shot($"foretell-{name}-before");
                        var guess = forecast6; var part = guess?.Parts.FirstOrDefault();
                        bool predicted = part is not null;
                        Say2($"{name}, preview: {Hint6()}", Names7() is ("切る" or "切る/線のとおり") && guess is not null && (predicted ? guess.Parts.Count == 1 : guess.Joined is not null) && predicted == expected && volume.CutLinks == links && Bodies() == had);
                        if (!Push7("切る")) { Say2($"{name}: missing button", false); return; }
                        Shot($"foretell-{name}-after");
                        if (flick)
                        {
                            // Down, one move and up again before a picture is made: the meat still comes, and lies on the rock.
                            To(PointerEventKind.Down, pick); To(PointerEventKind.Move, pick + new Vector2(.10f, .02f)); To(PointerEventKind.Up, pointed);
                            int waited = 0; Still(8); while ((held is not null || tug6 is not null) && waited++ < 600) Frame(); Rest9(600);
                            Say2($"{name}, {waited} frames: a flick takes it out, {had} to {Bodies()} pieces, in the hand {held is not null}, at it {tug6 is not null}, raised {raised6.Count}", part is not null && Bodies() > had && held is null && tug6 is null && Compare7(name, part)); if (part is not null) matches++;
                            Deer7(); return;
                        }
                        Pull7(pick, pick + new Vector2(.29f, .105f), 100);
                        bool taken = held is not null;
                        if (part is not null) Say2($"{name}: the piece shown is in the hand", held is { } carrying && soft.PieceOf(carrying.Grain) == soft.PieceOf(part.Grain));
                        if (taken) Down7(Rock7());
                        else { To(PointerEventKind.Up, pointed); Frame(); Rest9(600); }
                        if (part is not null)
                        {
                            if (Compare7(name, part) && Bodies() > had) matches++;
                            Say2($"{name}: {had} to {Bodies()} pieces", Bodies() > had);
                        }
                        else
                        {
                            bool stayed = !taken && tug6 is null && raised6.Count == 0 && Bodies() == had && !soft.LegOff && held is null;
                            Say2($"{name}: still attached after a pull", stayed);
                            if (stayed) negatives++;
                        }
                        if (plan6 is not null) Press9(new(.10f, .85f));
                        Deer7();
                    }
                    Trial7("1-short", Path7([(-.24, -.18), (-.195, -.18)], 26), On6(-.21, -.28), false);
                    Trial7("2-open", Path7([(-.23, .28), (-.23, .68), (-.19, .68)], 40), On6(-.21, .46), false);
                    // Three sides of a window, stopped on the meat: the fourth is meant.
                    Way6(Path7([(-.03, -.60), (.03, -.60), (.03, -.32), (-.03, -.32)], 50)); Say2($"three sides are closed by themselves: {plan6?.Closed}, {Hint6()}", plan6 is { Closed: true } && forecast6 is { Parts.Count: 1 });
                    if (plan6 is not null) Press9(new(.10f, .85f)); Deer7();
                    Trial7("3-loin", Round6(-.009, -.46, .030 + rng.NextDouble() * .005, .022, 43), On6(-.009, -.46), true);
                    Trial7("4-belly", Round6(-.021, .46, .025, .020 + rng.NextDouble() * .004, 39)[..^3], On6(-.021, .46), true, flick: true);
                    Trial7("5-ribs", Path7([(-.165, -.98), (-.087, -.98), (-.087, .98), (-.165, .98), (-.165, -.93)], 120), On6(-.126, 0), true);
                    Trial7("6-hip", Root7(), On6(.19, .1), true);
                    Say2($"foretell seed {sample}: {matches}/4 weights within 15%, {negatives}/2 stayed", matches == 4 && negatives == 2);
                    return all;
                }
                if (Flow6() && args.Contains("--guess"))
                {
                    // Rough lines, as a hand draws them that knows only which part it wants.
                    int seed = Array.IndexOf(args, "--guess") + 1 is var gi && gi < args.Length && int.TryParse(args[gi], out int gs) ? gs : 0; var rng = new Random(seed); double Astray7(double far) => (rng.NextDouble() * 2 - 1) * far;
                    Vector2[] Rough(params (double X, double T)[] way) => [.. Path7([.. way.Select(q => (q.X + Astray7(.010), q.T + Astray7(.10)))], 60).Select(q => q + Jitter7(rng, .004f))];
                    void Drop7() { if (plan6 is not null) Press9(new(.10f, .85f)); Still(5); }
                    void Ask7(string name, Vector2[] way, string? part) { Way6(way); Still(30); Shot($"guess-{name}"); var got = guess6?.Name; Say2($"{name}: taken for {got ?? "the line itself"}, buttons {Names7()}, {Hint6()}", got == part && (part is null || forecast6 is { Parts.Count: 1 } && Names7() == "切る/線のとおり")); }
                    if (args.Contains("--more"))
                    {
                        // The places that had no part of their own: thigh, rump, chuck and breast, by a rough ring or a mere stroke.
                        foreach (var (name, turned, head8, stroke, ring, part, at) in new (string, float, bool, (double, double)[], (double, double)[], string, (double X, double T))[] {
                            ("thigh", .02f, false, [(.115, .15), (.165, .05), (.220, .12)], [(.105, -.75), (.220, -.70), (.215, .90), (.110, .95), (.105, -.6)], "もも肉", (.17, .1)),
                            ("rump", -1.05f, false, [(.050, -1.0), (.095, -.95), (.140, -1.0)], [(.045, -1.35), (.145, -1.30), (.140, -.70), (.050, -.68), (.045, -1.2)], "お尻の肉", (.095, -1.0)),
                            ("chuck", -1.05f, true, [(-.42, -1.05), (-.35, -1.0), (-.28, -1.05)], [(-.415, -1.35), (-.275, -1.35), (-.275, -.78), (-.415, -.80), (-.415, -1.2)], "肩ロース", (-.35, -1.05)),
                            ("breast", 1.15f, true, [(-.41, 1.15), (-.35, 1.10), (-.28, 1.15)], [(-.415, .62), (-.275, .60), (-.275, 1.38), (-.415, 1.36), (-.415, .75)], "胸の肉", (-.35, .8)) })
                        {
                            if (Array.IndexOf(args, "--only") + 1 is > 0 and var o8 && !args[o8].Split(',').Contains(name)) continue;
                            Deer7(); low6 = head8; side6 = turned; Fly(View5(Deer5)); Rest9(); Ask7($"more-{name}-stroke", Rough(stroke), part); Drop7(); int had = Bodies(); Ask7($"more-{name}-ring", Rough(ring), part);
                            if (forecast6?.Parts.FirstOrDefault() is not { } want || !Push7("切る")) { Say2($"{name}: could not be cut", false); Drop7(); continue; }
                            Shot($"guess-more-{name}-cut"); var on = On6(at.X, at.T); Pull7(on, on + new Vector2(turned < -.5f ? -.25f : .25f, .06f), 80); Say2($"{name}: in the hand as one, {had} to {Bodies()}, {want.Grams:F0} g", held is { } h && soft.PieceOf(h.Grain) == soft.PieceOf(want.Grain)); Shot($"guess-more-{name}-held");
                            if (held is null) { To(PointerEventKind.Up, pointed); Frame(); Rest9(600); } else Down7(Rock7()); Compare7(name, want); if (args.Contains("--clock")) Clock8(want.Grain);
                        }
                        Shot("guess-more-rock"); return all;
                    }
                    Deer7(); Still(20);
                    Ask7("leg", Rough((.085, -.9), (.050, .0), (.075, .9)), "後ろ脚（骨ごと）"); Drop7();
                    Ask7("ribs-ring", Rough((-.240, -.8), (-.085, -.85), (-.090, .8), (-.235, .85), (-.240, -.6)), "あばら"); Drop7();
                    Ask7("loin-ring", Rough((-.040, -.55), (.050, -.50), (.045, .70), (-.035, .65), (-.040, -.4)), "腰の肉"); Drop7();
                    Ask7("half-ribs", Rough((-.21, -1.15), (-.10, -1.1), (-.09, .15), (-.22, .10), (-.21, -1.0)), "あばら"); Drop7();
                    Ask7("small-ring", Round6(-.009, -.30, .020, .020, 43), null); Drop7();
                    scene.Yaw = -1.05f; scene.Camera(); Still(10); Ask7("back-line", Rough((-.22, -1.05), (-.10, -1.0), (.01, -1.05)), "背ロース");
                    // The line itself can be had after all, and the part is then forgotten.
                    Say2("the drawn line can be had", Push7("線のとおり") && guess6 is null && plan6 is { Closed: false }); Drop7();
                    foreach (var (name, turned, _, part, at) in new (string, float, Vector2[]?, string, (double X, double T))[] { ("back", -1.05f, null, "背ロース", (-.11, -1.05)), ("belly", 1.2f, null, "お腹の肉", (-.10, 1.12)), ("ribs", .02f, null, "あばら", (-.15, 0)), ("loin", .02f, null, "腰の肉", (0, 0)), ("leg", .02f, null, "後ろ脚（骨ごと）", (.19, .1)) })
                    {
                        Deer7(); scene.Yaw = turned; scene.Camera(); Still(10); int had = Bodies();
                        Ask7($"cut-{name}", name switch { "back" => Rough((-.22, -1.05), (-.10, -1.0), (.01, -1.05)), "belly" => Rough((-.22, 1.12), (-.08, 1.08), (.03, 1.12)), "ribs" => Rough((-.240, -.8), (-.085, -.85), (-.090, .8), (-.235, .85), (-.240, -.6)), "loin" => Rough((-.040, -.55), (.050, -.50), (.045, .70), (-.035, .65), (-.040, -.4)), _ => Rough((.085, -.9), (.050, .0), (.075, .9)) }, part);
                        if (forecast6?.Parts.FirstOrDefault() is not { } want || !Push7("切る")) { Say2($"{name}: could not be cut", false); Drop7(); continue; }
                        Shot($"guess-{name}-cut"); var on = On6(at.X, at.T); Pull7(on, on + new Vector2(turned < -.5f ? -.25f : .25f, .06f), 80); Say2($"{name}: in the hand as one, {had} to {Bodies()}", held is { } h && soft.PieceOf(h.Grain) == soft.PieceOf(want.Grain)); Shot($"guess-{name}-held");
                        if (held is null) { To(PointerEventKind.Up, pointed); Frame(); Rest9(600); } else Down7(Rock7()); Compare7(name, want);
                    }
                    Shot("guess-rock"); return all;
                }
                if (Flow6() && args.Contains("--socket"))
                {
                    int had = Bodies(); Way6(Root7()); Shot("socket-line");
                    Say2($"one leg: {Hint6()}", forecast6?.Parts.FirstOrDefault() is { Leg: true });
                    if (!Push7("切る", "socket-root-cut")) return false;
                    var start = On6(.19, .1); Pull7(start, new(.78f, .08f), 80);
                    Say2("the hind leg comes away", soft.LegOff && Bodies() > had);
                    if (!soft.LegOff) { To(PointerEventKind.Up, pointed); return false; }
                    // Inspection cameras only. The game view is restored before the next event.
                    void Pair7(string side, Vector3 centre, Quaternion turn, float sign)
                    {
                        var save = (scene.Target, scene.Yaw, scene.Pitch, scene.Distance);
                        var outwards = Vector3.Transform(Vector3.Normalize(new Vector3(sign < 0 ? -.56f : .22f, sign, -.18f)), turn);
                        scene.Yaw = MathF.Atan2(outwards.X, outwards.Z);
                        scene.Pitch = MathF.Asin(outwards.Y);
                        scene.Target = centre;
                        scene.Distance = .53f; scene.Camera(); Shot($"socket-{side}-far");
                        scene.Distance = .165f; scene.Camera(); Shot($"socket-{side}-near");
                        (scene.Target, scene.Yaw, scene.Pitch, scene.Distance) = save; scene.Camera();
                    }
                    var joint = MeatFlank.JointAt.ToVector3(); var bone = soft.BoneIn(soft.PieceOf(soft.Thigh));
                    Pair7("leg", bone.ToWorld(joint), bone.Pose.Turn, -1);
                    Down7(Rock7()); Deer7(); Still(30);
                    var fixedSide = k9.LoinSet;
                    Pair7("deer", fixedSide.To + Vector3.Transform(joint - fixedSide.From, fixedSide.Turn), fixedSide.Turn, 1);
                    return all;
                }
                if (Array.IndexOf(args, "--roots") is >= 0 and var o7)
                {
                    // One line across the root of the leg that ends just inside the edge of the body, at it, or beyond it, on either side; each on a deer of its own.
                    float over7 = float.Parse(args[o7 + 1], System.Globalization.CultureInfo.InvariantCulture); double y7 = .060; Vector2 l7 = On6(y7, 0), e7a = l7, e7b = l7; while (OnSide6(e7a - new Vector2(.002f, 0))) e7a.X -= .002f; while (OnSide6(e7b + new Vector2(.002f, 0))) e7b.X += .002f; e7a.X -= over7; e7b.X += over7; Way6([.. Enumerable.Range(0, 60).Select(k => Vector2.Lerp(e7a, e7b, k / 59f) + new Vector2(0, .006f * MathF.Sin(k * .12f)))]); Shot("root-line"); Push7("切る"); Shot("root-cut"); Say2($"a line that ends {over7 * 1920:F0} points beyond the edge: {soft.Why}", soft.Limb().Count > 0); return all;
                }
                if (args.Contains("--ribs"))
                {
                    // A ring round some ribs, from the spine to the belly: they come out with the meat on them; on the rock they part between the bones.
                    int seed7 = Array.IndexOf(args, "--ribs") + 1 < args.Length && int.TryParse(args[Array.IndexOf(args, "--ribs") + 1], out int s7) ? s7 : 0; var any7 = new Random(seed7); double Any7(double far) => seed7 == 0 ? 0 : (any7.NextDouble() * 2 - 1) * far;
                    double mid = -.135 + Any7(.025), wide7 = .042 + Any7(.012); (double X, double T)[] cr = [(mid - wide7 + Any7(.006), -.98 + Any7(.08)), (mid + wide7 + Any7(.006), -.98 + Any7(.08)), (mid + wide7 + Any7(.006), .98 + Any7(.08)), (mid - wide7 + Any7(.006), .98 + Any7(.08)), (mid - wide7 + Any7(.004), -.90)];
                    Vector2[] wayr = [.. Enumerable.Range(0, 121).Select(k => { double u = k / 120.0 * 4; int n = Math.Min(3, (int)u); u -= n; return On6(cr[n].X + (cr[n + 1].X - cr[n].X) * u + Any7(.0012), cr[n].T + (cr[n + 1].T - cr[n].T) * u); })];
                    if (Flow6() && args.Contains("--skinned"))
                    {
                        Shot("r0-peeled"); Say2("bare over the ribs", scene.Skin!.Stripped && scene.Skin!.Bare(MeatFlank.Place(mid, 0), .006f));
                    }
                    if (!Flow6() && args.Contains("--skinned"))
                    {
                        // First the hide off that place, then the ribs.
                        (double X, double T)[] w = [(mid - wide7 - .014, -1.15), (mid - wide7 - .014, 1.15), (mid + wide7 + .014, 1.15), (mid + wide7 + .014, -1.15)]; Way6([.. Enumerable.Range(0, 91).Select(k => { double u = k / 90.0 * 3; int n = Math.Min(2, (int)u); u -= n; return On6(w[n].X + (w[n + 1].X - w[n].X) * u, w[n].T + (w[n + 1].T - w[n].T) * u); })]); Push7("皮だけ"); int left = Left9(), drags = 0; for (; drags < 6 && !(scene.Skin!.Bare(MeatFlank.Place(mid, -.9), .006f) && scene.Skin!.Bare(MeatFlank.Place(mid, .3), .006f) && scene.Skin!.Bare(MeatFlank.Place(mid + wide7, -.95), .006f) && scene.Skin!.Bare(MeatFlank.Place(mid - wide7, -.95), .006f)); drags++) { double from = 1.12; if (drags > 0) while (from > .2 && !scene.Skin!.Bare(MeatFlank.Place(mid, from), .005f)) from -= .02; while (from > -1.05 && scene.Skin!.Bare(MeatFlank.Place(mid, from), .005f)) from -= .02; from -= .05; /* the edge of the hide as it is now */ Pull7(On6(mid, from), On6(mid, from - 2.2) - new Vector2(.06f, 0), 60); To(PointerEventKind.Up, pointed); Frame(); Rest9(); Still(40); }
                        Shot("r0-peeled"); Say2($"the hide is drawn off in {drags} drags: {left} to {Left9()}, bare {string.Join(" ", new[] { -.9, -.5, 0, .5, .9 }.Select(t => scene.Skin!.Bare(MeatFlank.Place(mid, t), .006f)))}", scene.Skin!.Bare(MeatFlank.Place(mid, 0), .006f));
                    }
                    Way6(wayr); int again7 = 0; while (plan6 is null && again7 < 2) { again7++; Way6(wayr); } /* the drawn-back hide can hang over the place where the line begins: the first stroke then draws the hide aside, as it should */ if (again7 > 0) Console.WriteLine($"     the line was drawn {again7 + 1} times: the hide hung over its beginning"); Shot("r1-line"); int bodies = Bodies(); Push7("切る"); Shot("r2-cut"); var in7 = scene.Pick(On6(mid, 0)) is { } g ? soft.Bounded(g.Grain) : []; int many7 = soft.RibsIn(in7); Say2($"the ring holds {in7.Count(i => !volume.IsBone(i)) * 8e-3 * 1.06:F0} g of meat and {many7} ribs, {cut6}, {soft.Why.Split((char)10)[0]}", many7 >= 2);
                    Pull7(On6(mid, 0), On6(mid, 0) + new Vector2(.22f, .06f), 90); int rack7 = Lumps().Where(l => soft.PieceOf(l.Grain) != soft.PieceOf(loin)).MaxBy(l => Grams(l.Grain)) is { Grain: > 0 } l7 ? l7.Grain : -1; Shot("r3-drawn"); Say2($"it comes off with its bones: {bodies} to {Bodies()}, {(rack7 < 0 ? 0 : Grams(rack7)):F0} g, ribs {(rack7 < 0 ? 0 : soft.RibsOf(soft.PieceOf(rack7)).Count)}", rack7 >= 0 && soft.RibsOf(soft.PieceOf(rack7)).Count == many7);
                    Down7(Rock7()); Still(60); Shot("r4-rock"); Deer7(); Still(30); Shot("r5-hole"); if (rack7 < 0) return all; if (seenAt != Work5) Go5(Work5); Rest9(); Press9(Screen(new(.26f, scene.BoardTop, .13f))); Still(20); Shot("r6-over");
                    var lie7 = Mid5(soft.PieceOf(rack7)); Say2($"it lies on the rock at {lie7 * 1000:F0}, {hand.Grain}", lie7.Y > scene.BoardTop - .01f && lie7.Y < scene.BoardTop + .12f);
                    if (args.Contains("--across"))
                    {
                        // On the rock a line parts what it crosses, ribs and all: across them, askew, along one of them, and one that ends in the middle of the meat.
                        void Part8(string name, Vector3 on, Vector3 way, float half)
                        { if (!up5) { if (seenAt != Work5) Go5(Work5); Rest9(); Press9(Knife9()); Still(20); }
                            int had8 = Bodies(); var ends8 = (A: on - way * half, B: on + way * half); Way6([.. Enumerable.Range(0, 41).Select(k => Screen(Vector3.Lerp(ends8.A, ends8.B, k / 40f)))]); Still(20); var drawn8 = line; Shot($"across-{name}-line"); string says8 = Hint6() ?? "";
                            bool as8 = drawn8 is { } l8 && MathF.Abs(Vector2.Dot(l8.Way, new(way.X, way.Z))) > .9986f; /* within 3 degrees of the way it was drawn */ Push7("切る"); Still(60); Shot($"across-{name}-cut");
                            Say2($"{name}: {had8} to {Bodies()} lumps, {says8}, {string.Join(", ", Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Select(l => $"{Grams(l.Grain):F0} g"))}", Bodies() == had8 + 1 && as8 && says8.StartsWith("線のとおりに") && !says8.Contains("約"));
                        }
                        Vector3 Flatly(Vector3 v) => Vector3.Normalize(v with { Y = 0 }); var r8 = soft.RibsOf(soft.PieceOf(rack7)).OrderBy(r => r.Rib).ToArray(); var mid8 = Mid5(soft.PieceOf(rack7)); var rib8 = Flatly(r8[0].B - r8[0].A); Vector3 side8 = new(-rib8.Z, 0, rib8.X);
                        Part8("across the ribs", mid8, side8, .12f); var big8 = Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).MaxBy(l => Grams(l.Grain))!.Grain; Part8("askew", Mid5(soft.PieceOf(big8)), Flatly(side8 + rib8), .12f);
                        big8 = Lumps().Where(l => Out5(soft.PieceOf(l.Grain)) && soft.RibsOf(soft.PieceOf(l.Grain)).Count > 0).MaxBy(l => Grams(l.Grain))!.Grain; var one8 = soft.RibsOf(soft.PieceOf(big8))[0]; var at8 = (one8.A + one8.B) / 2; Part8("along a rib", at8, Flatly(one8.B - one8.A), Vector3.Distance(one8.A, one8.B) / 2 + .008f);
                        return all;
                    }
                    for (int cut = 0; cut < many7 - 1; cut++) { var br = soft.RibsOf(soft.PieceOf(rack7)).OrderBy(r => r.Rib).ToArray(); if (br.Length < 2) break; Vector3 end = (br[0].A + br[1].A) / 2, tip = (br[0].B + br[1].B) / 2, along = Vector3.Normalize(tip - end) * .05f; if (!up5) { if (seenAt != Work5) Go5(Work5); Rest9(); Press9(Knife9()); Still(20); } int had = Bodies(); Way6([.. Enumerable.Range(0, 31).Select(k => Screen(Vector3.Lerp(end - along, tip + along, k / 30f)) + new Vector2((float)Any7(.002), (float)Any7(.002)))]); if (cut == 0) Shot("r7-between"); Push7("切る"); Still(60); if (soft.RibsOf(soft.PieceOf(rack7)).Count < 2) rack7 = Lumps().Where(l => soft.RibsOf(soft.PieceOf(l.Grain)).Count is > 1 and < 9 && soft.PieceOf(l.Grain) != soft.PieceOf(loin)).Select(l => l.Grain).FirstOrDefault(rack7); Say2($"between two bones: {had} to {Bodies()} lumps", Bodies() > had); }
                    Shot("r8-chops"); Say2($"chops: {string.Join(", ", Lumps().Where(l => soft.PieceOf(l.Grain) != soft.PieceOf(loin)).Select(l => $"{Grams(l.Grain):F0} g with {soft.RibsOf(soft.PieceOf(l.Grain)).Count}"))}", Lumps().Count(l => soft.PieceOf(l.Grain) != soft.PieceOf(loin) && soft.RibsOf(soft.PieceOf(l.Grain)).Count is 1 or 2 /* the line is not moved off a bone that it grazes, so a chip of the next one may stay on */ && Grams(l.Grain) > 25) == many7); return all;
                }
                if (args.Contains("--bare"))
                {
                    // The local flap is needed only in the older mode.
                    if (!Flow6())
                    {
                        Way6(Path7([(-.07, -1.0), (-.07, .10), (.05, .10), (.05, -1.0)], 60)); Push7("皮だけ"); int had = Left9(), links = volume.CutLinks; Pull7(On6(-.01, .04), On6(-.01, -1.3) - new Vector2(.05f, 0), 50); To(PointerEventKind.Up, pointed); Frame(); Rest9(); Still(60); Shot("b1-peeled"); Say2($"the hide is off there: {had} to {Left9()}, bare {scene.Skin!.Bare(MeatFlank.Place(-.01, -.35), .008f)}, meat cut {volume.CutLinks - links}", Left9() < had - 60 && scene.Skin!.Bare(MeatFlank.Place(-.01, -.35), .008f) && volume.CutLinks == links);
                    }
                    Way6(Round6(-.01, -.35, .034, .026)); Shot("b2-line"); Say2($"on bare meat only one button: {Names7()}", Names7() is ("切る" or "切る/線のとおり")); int bodies = Bodies(); Push7("切る"); Shot("b3-cut"); Say2($"cut to the bone: {cut6}", scene.Pick(On6(-.01, -.35)) is { } g && soft.Bounded(g.Grain).Count > 60); Pull7(On6(-.01, -.35), On6(-.01, -.35) + new Vector2(.17f, .06f), 45); Down7(Rock7()); Shot("b4-rock"); Say2($"bare meat lies on the rock: {bodies} to {Bodies()}, hide on it {Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Sum(l => scene.Skin!.Stuck(soft.PieceOf(l.Grain)))}", Bodies() == bodies + 1); Deer7(); Still(30); Shot("b5-hole"); return all;
                }
                if (args.Contains("--places"))
                {
                    // The same places of the picture that the check in the browser presses, one after the other.
                    Vector2 At7(float x, float y) => new(x / 1920, y / 1080); void Tap7(float x, float y) { To(PointerEventKind.Move, At7(x, y)); To(PointerEventKind.Down, At7(x, y)); Still(4); To(PointerEventKind.Up, pointed); Still(200); } void Along7(int many, params Vector2[] q) { To(PointerEventKind.Move, q[0]); To(PointerEventKind.Down, q[0]); for (int k = 1; k <= many; k++) { float u = k / (float)many * (q.Length - 1); int n = Math.Min(q.Length - 2, (int)u); To(PointerEventKind.Move, Vector2.Lerp(q[n], q[n + 1], u - n)); Frame(); } To(PointerEventKind.Up, pointed); Still(30); if (solving6 is not null) Rest9(600); }
                    bool TapCut7()
                    {
                        if (Choices6().FirstOrDefault(c => c.Text == "切る") is not { Do: not null } button7)
                        {
                            Say2($"no cut button, view {seenAt}, choices {Names7()}", false);
                            return false;
                        }
                        var b7 = button7.At;
                        Tap7(b7.X + b7.Width / 2, b7.Y + b7.Height / 2);
                        return true;
                    }
                    Along7(50, [.. Enumerable.Range(0, 33).Select(k => At7(930 + 62 * MathF.Cos(k / 32f * MathF.Tau), 660 + 62 * MathF.Sin(k / 32f * MathF.Tau)))]); if (!TapCut7()) return false; /* where it is seen: the tools beside the deer move it */ Along7(60, At7(930, 660), At7(1100, 640), At7(1500, 560)); Still(200); Say2($"the piece lies on the rock: {Bodies()}", Bodies() == 1); Tap7(500, 230); Say2($"the deer beside the rock is pressed: {seenAt}", seenAt == Deer5); Tap7(800, 320); Say2($"a press just beside it does not step back: {seenAt}", seenAt == Deer5);
                    Along7(60, At7(745, 478), At7(800, 474), At7(860, 470), At7(930, 468), At7(1000, 470), At7(1050, 474), At7(1105, 478)); Shot("p-root"); Say2($"the root of the leg can be cut then: {Names7()}, view {seenAt}, spent {hand.Spent}, looking {hand.Looking}, looked up {on6.Count}", plan6 is not null); Still(20); if (!TapCut7()) return false; Along7(60, At7(985, 280), At7(1200, 400), At7(1500, 560)); Still(240); Say2($"the leg is on the rock: {soft.LegOff}", soft.LegOff); Go5(Work5); Rest9(); if (!up5) { Press9(Knife9()); Still(20); } var thigh7 = Screen(Mid5(soft.PieceOf(soft.Thigh))); Along7(40, new(thigh7.X, .10f), new(thigh7.X - .02f, .97f)) /* the press came close to it: across it from beside it */; Still(20); int parts7 = Bodies(); Shot("p-line"); Console.WriteLine($"     over the leg: {Names7()}, {Hint6()}"); Push7("切る"); Still(60); Shot("p-parted"); Say2($"and is parted there: {parts7} to {Bodies()}", Bodies() > parts7); return all;
                }
                if (Array.IndexOf(args, "--rough") is >= 0 and var r7)
                {
                    // Rough rings anywhere, as a thumb draws them, one press each; then short strokes beside the lips, along them or away.
                    var any = new Random(int.Parse(args[r7 + 1], System.Globalization.CultureInfo.InvariantCulture)); finger = true; int tries = 0, came = 0; for (int round = 0; round < 7; round++)
                    {
                        Deer7(); double x = (any.NextDouble() - .5) * (MeatFlank.Long - .13), t = -.5 + scene.Yaw + (any.NextDouble() - .5) * .7, wide = .024 + .022 * any.NextDouble(), high = .022 + .020 * any.NextDouble(); if (scene.Pick(On6(x, t)) is { } b && Bare6(b.Grain) || Enumerable.Range(0, 12).Any(k => (scene.Pick(On6(x + wide * Math.Cos(k * .52), t + high * Math.Sin(k * .52) / .1)) is not { } seen || soft.PieceOf(seen.Grain) != soft.PieceOf(loin)) && Skin6(On6(x + wide * Math.Cos(k * .52), t + high * Math.Sin(k * .52) / .1)) is null)) { Say2($"  round {round}: a hole or bone there", true); continue; }
                        tries++; int had7 = Bodies(); Way6(Rough7(any, x, t, wide, high, round)); string saw7 = $"{(plan6 is { } p ? $"closed {p.Closed}, hide {p.Hide}" : "no line")}, {Names7()}"; bool pressed = Push7("切る"); bool bound = scene.Pick(On6(x, t)) is { } g && !volume.IsBone(g.Grain) && (soft.PieceOf(g.Grain) != soft.PieceOf(loin) || soft.Bounded(g.Grain).Count > 60);
                        Pull7(On6(x, t), new(.42f + .2f * any.NextSingle(), .80f), 45); Down7(Rock7()); bool off = Bodies() > had7; if (off) came++; else Shot($"rough-{round}"); Say2($"  round {round} at {x * 1000:F0} / {t:F1}, {wide * 2000:F0} x {high * 2000:F0} mm: {saw7}, pressed {pressed}, {cut6}, bounded {bound}, came off {off}", true);
                    }
                    Say2($"{came} of {tries} rough rings came off at the first press", tries >= 3 && came >= tries - 1); Shot("rough-after"); return all;
                }
                int Links7() => volume.CutLinks; Still(30); Pic9("d01-hint"); Say2($"a hint: {Hint6()}", Hint6() is not null); int links0 = Links7(), hide0 = scene.Skin!.Points; var ring7 = Round6(.0, -.35, .040, .030);
                Way6(ring7); Pic9("d02-line"); Say2($"a line alone cuts nothing: {Names7()}, closed {plan6?.Closed}", (Flow6() ? plan6 is { Closed: true, Hide: false } && Names7() is ("切る" or "切る/線のとおり") && forecast6 is { Parts.Count: > 0 } : plan6 is { Closed: true, Hide: true } && Names7() == "切る/皮だけ") && Links7() == links0 && scene.Skin!.Points == hide0); Say2("the buttons stand clear of the line and inside the picture", Choices6().All(c => c.At.X >= 0 && c.At.X + c.At.Width <= 1920 && c.At.Y > 130 && c.At.Y + c.At.Height < 1080 && !ring7.Any(q => MeatWords.Inside(c.At, q))));
                Press9(new(.10f, .85f)); Say2("a press beside the deer takes the line back, and one stays there", plan6 is null && forecast6 is null && solving6 is null && seenAt == Deer5 && Links7() == links0);
                Way6(Round6(.02, -.2, .02, .02)); Way6(ring7); Say2("a new line takes the place of the old", plan6 is { } q7 && Wide6(q7.Way[0], ring7[0]) < .01f); float yaw7 = scene.Yaw; Pull7(new(.12f, .7f), new(.26f, .7f), 20); To(PointerEventKind.Up, pointed); Frame(); Say2($"one walks round it, {yaw7:F2} to {scene.Yaw:F2}, and it stays", plan6 is not null && MathF.Abs(yaw7 - scene.Yaw) > .1f); if (!args.Contains("--askew")) { Pull7(new(.26f, .7f), new(.12f, .7f), 20); To(PointerEventKind.Up, pointed); Frame(); Say2($"and back by the same way: {scene.Yaw:F2}", MathF.Abs(scene.Yaw - yaw7) < .01f); } /* the side is kept when one comes back from the rock */ Pic9("d03-turned");
                int was7 = Bodies(); foreach (var c in Choices6()) if (c.Text == "切る") { To(PointerEventKind.Down, Middle7(c.At)); To(PointerEventKind.Up, pointed); break; } for (int n = 0; n < 200 && !(run6 is { At: > 25 }); n++) Frame(); Pic9("d04-cutting"); Rest9(600); Still(20); Pic9("d05-cut"); Say2($"one press cuts it loose down to the bone: {cut6}, {Hint6()}", scene.Pick(On6(0, -.35)) is { } g7 && soft.Bounded(g7.Grain).Count > 60 && lesson6 is { Hide: false } && yaw7 == scene.Yaw);
                Pull7(On6(0, -.35), On6(0, -.35) + new Vector2(.17f, .06f), 40); Pic9("d06-drawn"); Down7(Rock7()); Pic9("d07-rock"); Say2($"it is drawn off and lies on the rock: {was7} to {Bodies()}", Bodies() == was7 + 1 && lesson6 is null);
                if (!Flow6())
                {
                    Deer7(); links0 = Links7(); int left7 = Left9(); Way6([.. new (double X, double T)[] { (-.12, -1.0), (-.12, .05), (-.05, .05), (-.05, -1.0) } is var c7 ? Enumerable.Range(0, 61).Select(k => { double u = k / 20.0; int n = Math.Min(2, (int)u); u -= n; return On6(c7[n].X + (c7[n + 1].X - c7[n].X) * u, c7[n].T + (c7[n + 1].T - c7[n].T) * u); }) : []]); Say2($"three sides of a flap stay open: {plan6?.Closed}", plan6 is { Closed: false }); Push7("皮だけ"); Pic9("d08-hide"); Say2($"the second button opens only the hide: {cut6}, {Hint6()}", cut6.Hide > 5 && Links7() == links0 && lesson6 is { Hide: true });
                    Vector2 a7 = On6(-.085, .0), b7 = On6(-.085, -1.3) - new Vector2(.05f, 0); Pull7(a7, b7, 50); Pic9("d09-peeling"); To(PointerEventKind.Up, pointed); Frame(); Rest9(); Pic9("d10-peeled"); Say2($"drawn away from the cut, the hide comes: {left7} to {Left9()}", Left9() < left7 - 40);
                    { Vector2 a = On6(.02, .30), b = On6(.10, .30); Way6([.. Enumerable.Range(0, 30).Select(k => Vector2.Lerp(a, b, k / 29f))]); Push7("皮だけ"); Vector2 c = On6(.03, .34), d = On6(.12, .36); Way6([.. Enumerable.Range(0, 30).Select(k => Vector2.Lerp(c, d, k / 29f))]); Say2($"close along a cut a second line is drawn, not the hide: {Names7()}", plan6 is not null); Press9(new(.10f, .85f)); }
                }
                if (MeatFlank.Near > 0) foreach (var (sx, sy, ex, ey) in new[] { (745, 478, 1105, 478), (1100, 470, 750, 474), (760, 520, 1100, 440) }) { Deer7(); Still(20); scene.Yaw = View5(Deer5).Yaw; Still(2); Way6([.. Enumerable.Range(0, 60).Select(k => new Vector2(float.Lerp(sx, ex, k / 59f) / 1920, float.Lerp(sy, ey, k / 59f) / 1080))]); Say2($"begun in the air at {sx}, {sy} and ended there: {Names7()}, beside {beside6}, looked up {on6.Count}, body {OnSide6(new(sx / 1920f, sy / 1080f))}, view {seenAt}", plan6 is not null); Press9(new(.10f, .85f)); }
                // The leg at one stroke, then the rock.
                Vector2[] Root7() => [.. Enumerable.Range(0, 71).Select(k => On6(.060 + .008 * Math.Sin(k * .3), -1.7 + 3.4 * k / 70)).Select((p, k) => k < 4 ? p - new Vector2(.02f - k * .005f, 0) * MeatFlank.Near : k > 66 ? p + new Vector2((k - 66) * .005f, 0) * MeatFlank.Near : p)]; Deer7(); Still(20); int presses = 0; while (presses < 3 && soft.Limb().Count == 0) { presses++; Way6(Root7()); Push7("切る"); } Pic9("d11-root"); Say2($"the root of the leg is through after {presses} presses, {soft.Why}", soft.Limb().Count > 0 && presses == 1); was7 = Bodies(); Pull7(On6(.19, .1), On6(.19, .1) + new Vector2(.30f, .18f), 60); Down7(Screen(new(-.14f, scene.BoardTop, .02f))); Still(60); Pic9("d12-leg"); { var far9 = scene.Hides.SelectMany(h => h.Mesh("check")).Where(m => m.Id.StartsWith("hide")).Select(m => { float most = 0; for (int i = 0; i + 2 < m.Indices.Length; i += 3) most = Math.Max(most, Vector3.Distance(m.Vertices[(int)m.Indices[i]].Position, m.Vertices[(int)m.Indices[i + 1]].Position)); return most; }).DefaultIfEmpty(0).Max(); Say2($"no thread of hide goes from the deer to the leg: longest side {far9 * 1000:F0} mm", far9 < .10f); } Say2($"the leg comes off: {was7} to {Bodies()}, {string.Join(", ", Lumps().Select(l => $"{Grams(l.Grain):F0} g at {Mid5(soft.PieceOf(l.Grain)) * 1000:F0}"))}", soft.LegOff && Bodies() > was7 && Lumps().Count(l => Grams(l.Grain) > 10) == 3);
                if (seenAt != Work5) Go5(Work5); Rest9(); Press9(Screen(new(.26f, scene.BoardTop, .13f))); Say2($"a press on the rock looks closer: {seenAt}, {Hint6()}", seenAt == Rock5); Pic9("d13-over"); var bones7 = soft.LegBones()!.Value.Is; Vector3 way7 = Vector3.Normalize((bones7[1] - bones7[0]) with { Y = 0 }), side7 = new(-way7.Z, 0, way7.X); var m7 = bones7[0] + side7 * .034f; was7 = Bodies(); Vector2 e7 = Screen((m7 - way7 * .20f) with { Y = scene.Target.Y }), f7 = Screen((m7 + way7 * .20f) with { Y = scene.Target.Y }); e7 = Vector2.Clamp(e7, new(.02f), new(.98f)); f7 = Vector2.Clamp(f7, new(.02f), new(.98f)); if (Flow6()) { int none7 = Bodies(); To(PointerEventKind.Down, e7); for (int k = 1; k <= 30; k++) { To(PointerEventKind.Move, Vector2.Lerp(e7, f7, k / 30f)); Frame(); } To(PointerEventKind.Up, f7); Frame(); Still(4); Say2("without the knife a stroke over the rock makes no line", !ready5 && line is null && Bodies() == none7); Go5(Work5); Rest9(); Press9(Knife9()); Still(20); Say2("with it, it does", up5); e7 = Screen((m7 - way7 * .20f) with { Y = scene.Target.Y }); f7 = Screen((m7 + way7 * .20f) with { Y = scene.Target.Y }); e7 = Vector2.Clamp(e7, new(.02f), new(.98f)); f7 = Vector2.Clamp(f7, new(.02f), new(.98f)); } if (Under(e7).Kind == What.Meat) (e7, f7) = (f7, e7); To(PointerEventKind.Down, e7); for (int k = 1; k <= 30; k++) { To(PointerEventKind.Move, Vector2.Lerp(e7, f7, k / 30f)); Frame(); } To(PointerEventKind.Up, f7); Frame(); Still(10); if (solving6 is not null) Rest9(600); Pic9("d14-rockline"); Say2($"on the rock a line waits as well: {Names7()}, {Bodies()} lumps", ready5 && Names7().StartsWith("切る") && Bodies() == was7); Push7("切る"); Still(50); Pic9("d15-parted"); Say2($"and the button parts it: {was7} to {Bodies()}", Bodies() > was7);
                Press9(new(.92f, .08f)); if (Flow6()) { Press9(new(.92f, .08f)); Say2("no button stops it at the corner", ending < 0); Complete9(); } Still(560); Pic9("d16-over"); Say2("the end waits for a press", Ended() && !leaving); return all;
            }
            Still(60); if (args.Contains("--say")) Console.WriteLine($"the knife lies on screen from {Screen(Lying().A)} to {Screen(Lying().B)}; drawn from .785 to .818");
            Say2("where the knife is seen, it can be pressed: grip, steel, tip and both sides", (MeatFlank.Hip ? new Vector2[] { new(.702f, .37f), new(.702f, .52f), new(.700f, .61f), new(.692f, .49f), new(.712f, .49f) } : [new(.803f, .30f), new(.803f, .50f), new(.800f, .67f), new(.788f, .46f), new(.817f, .46f)]).All(AtKnife5)); Press9(MeatFlank.Hip && !args.Contains("--miss") ? new(.702f, .46f) : new(.8f, .444f)); /* where one sees it */ Say2("the knife that hangs beside the deer is taken", armed && seenAt == Deer5); Vector2[] Line6(params (double X, double T)[] q) => [.. Enumerable.Range(0, q.Length - 1).SelectMany(n => Enumerable.Range(0, 20).Select(k => On6(q[n].X + (q[n + 1].X - q[n].X) * k / 20, q[n].T + (q[n + 1].T - q[n].T) * k / 20))), On6(q[^1].X, q[^1].T)];
            void See6(string when) { if (args.Contains("--say")) Console.WriteLine($"{when}: yaw {scene.Yaw:F3} pitch {scene.Pitch:F3} far {scene.Distance:F3} target {scene.Target}, place(-.01,.05) on screen {On6(-.01, .05)}, (-.01,0) {On6(-.01, 0)}, (-.01,-1) {On6(-.01, -1)}, hand {scene.Skin!.Hand} on screen {Screen(scene.Skin!.Hand)}, {scene.Skin!.Trace}"); }
            See6("before the cut"); float yaw6 = scene.Yaw; Way6(Line6((-.07, -1.0), (-.07, .05), (.05, .05), (.05, -1.0))); int cutLinks = volume.CutLinks; Pic9("03-slit"); Say2($"a first stroke opens only the hide: {cut6}, links {cutLinks}", cut6.Hide > 5 && cutLinks == 0);
            Press9(Knife9()); Say2("it hangs there again", !armed && seenAt == Deer5); int all6 = Left9(); Say2($"the view stood still under the stroke: {yaw6:F3} to {scene.Yaw:F3}", yaw6 == scene.Yaw); { See6("before the press"); Vector2 a6 = On6(-.01, .0), b6 = On6(-.01, -1.3); To(PointerEventKind.Down, a6); for (int k = 1; k <= 50; k++) { To(PointerEventKind.Move, Vector2.Lerp(a6, b6 - new Vector2(.05f, 0), k / 50f)); Frame(); if (k % 10 == 0) See6($"drawn {k}"); } Still(20); Pic9("04-peeling"); Still(50); To(PointerEventKind.Up, pointed); Frame(); Rest9(); } Pic9("05-peeled"); if (args.Contains("--say")) Console.WriteLine(scene.Skin!.Where6()); bool Off6(double t) => scene.Skin!.Bare(MeatFlank.Place(-.01, t), .008f); Say2($"the flap is drawn back: {all6} to {Left9()} points; off on the side that was pressed: {Off6(-.15)}, {Off6(-.35)}; on the other: {Off6(.25)}, {Off6(.45)}", Left9() < all6 - 100 && Off6(-.15) && Off6(-.35) && !Off6(.25) && !Off6(.45)); Say2($"and while the hide was drawn: {scene.Yaw:F3}", yaw6 == scene.Yaw); Still(120); Pic9("05-stays");
            Press9(Knife9()); Way6(Round6(.0, -.35, .040, .030)); int first6 = cut6.Flesh; Way6(Round6(.0, -.35, .040, .030)); Pic9("06-round"); Say2($"a stroke in bare meat goes to the bone: {first6} + {cut6}", first6 + cut6.Flesh > 300); Press9(Knife9()); int was6 = Bodies(); { var g6 = scene.Pick(On6(0, -.35)); Say2($"  there: {g6}, bounded {(g6 is { } g ? soft.Bounded(g.Grain).Count : -1)}, in the hand {armed}", true); } To(PointerEventKind.Down, On6(0, -.35)); for (int k = 1; k <= 30; k++) { To(PointerEventKind.Move, On6(0, -.35) + new Vector2(.0055f * k, .002f * k)); Frame(); } Pic9("07-drawn"); Still(50); Pic9("08-out"); for (int k = 1; k <= 60; k++) { To(PointerEventKind.Move, Vector2.Lerp(pointed, Screen(new(-.16f, scene.BoardTop, .03f)), .12f)); Frame(); } To(PointerEventKind.Up, pointed); Rest9(); Still(60); Pic9("09-rock"); Say2($"it comes off in the hand and lies on the rock: {was6} to {Bodies()} lumps, {string.Join(", ", Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Select(l => $"{Grams(l.Grain):F0} g at {Mid5(soft.PieceOf(l.Grain)) * 1000:F0}"))}", Bodies() == was6 + 1 && MathF.Abs(Mid5(soft.PieceOf(Lumps().First(l => Out5(soft.PieceOf(l.Grain))).Grain)).X) < .33f);
            Press9(new(.07f, .5f)); Press9(Loin9()); Still(60); Pic9("10-hole"); Press9(Knife9()); Way6(Round6(.11, -.75, .034, .032)); Way6(Round6(.11, -.75, .034, .032)); Pic9("11-furred"); Say2($"twice round, through the hide too: {cut6}", cut6.Flesh > 200); Pic9("11-furred"); Press9(Knife9()); { var g6 = scene.Pick(On6(.11, -.75)); Say2($"  there: {g6}, bounded {(g6 is { } g ? soft.Bounded(g.Grain).Count : -1)}, in the hand {armed}", true); } Stroke9(On6(.11, -.75), new(.75f, .5f), 40, 20); Still(60); Pic9("12-furred-out");  Console.WriteLine("later: " + scene.Longest()); Say2($"a piece with its hide on comes off: {Bodies()} lumps, hide on it {Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Sum(l => scene.Skin!.Stuck(soft.PieceOf(l.Grain)))}", Bodies() == was6 + 2 && Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Sum(l => scene.Skin!.Stuck(soft.PieceOf(l.Grain))) > 5);
            if (MeatFlank.Hip)
            {
                // From the flank over the hip into the thigh, in one line.
                if (args.Contains("--limb")) return Limb9();
                if (args.Contains("--thigh"))
                {
                    // Twice at one place in the thick of the thigh: the second piece lies below the first.
                    for (int deep = 0; deep < 2; deep++) { Press9(new(.07f, .5f)); if (seenAt != Deer5) Press9(Loin9()); Still(60); int was8 = Bodies(); Press9(Knife9()); for (int k = 0; k < 2; k++) Way6(Round6(.180, .45, .034, .024)); Press9(Knife9()); var g8 = scene.Pick(On6(.180, .45)); int own8 = g8 is { } h8 ? soft.Bounded(h8.Grain).Count : -1; float low8 = g8 is { } h9 ? MeatFlank.Depth(P3.From(At6(h9.Grain))) : -1; Stroke9(On6(.180, .45), new(.75f, .5f), 40, 20); Still(30); Say2($"the thigh, piece {deep + 1}: {cut6}, pressed {low8 * 1000:F0} mm deep, {own8 * 8e-3 * 1.06:F0} g, {was8} to {Bodies()} lumps", Bodies() > was8); }
                    Press9(new(.07f, .5f)); if (seenAt != Deer5) Press9(Loin9()); Still(60); Pic9("16-thigh"); return all;
                }
                Press9(new(.07f, .5f)); if (seenAt != Deer5) Press9(Loin9()); Still(60); int was7 = Bodies(); Press9(Knife9()); Way6(Round6(.075, .10, .052, .032)); Way6(Round6(.075, .10, .052, .032)); Pic9("13-over"); var cut7 = cut6; Press9(Knife9()); var g7 = scene.Pick(On6(.075, .10)); var own7 = g7 is { } h7 ? soft.Bounded(h7.Grain) : []; double Part7(Func<P3, double> to) => own7.Count(i => to(P3.From(At6(i))) > 0) * 8e-3 * 1.06;
                Say2($"a ring over the hip: {cut7}, bounded {own7.Count * 8e-3 * 1.06:F0} g, of it only leg {Part7(MeatFlank.ToTrunk):F0} g, only trunk {Part7(MeatFlank.ToLeg):F0} g", own7.Count > 60 && Part7(MeatFlank.ToTrunk) > 2 && Part7(MeatFlank.ToLeg) > 2); Stroke9(On6(.075, .10), new(.75f, .5f), 40, 20); Still(60); Pic9("14-over-out"); Say2($"it comes off in one: {was7} to {Bodies()} lumps", Bodies() == was7 + 1); Press9(new(.07f, .5f)); if (seenAt != Deer5) Press9(Loin9()); Still(60); Pic9("15-hole");
            }
            return all;
        }
        if (args.Contains("--order"))
        {
            // Another order: the knife first, the hide drawn off on the rock, raw meat on the plate, the hide back in the hand, and the end at any time.
            Press9(new(.07f, .5f)); Press9(Knife9()); Stroke9(Loin9() + new Vector2(.02f, -.26f), Loin9() + new Vector2(.03f, .26f), 24, 0, false); Rest9(); Say2("the loin comes loose with its hide on", freed && Left9() > 100); Pic9("31-loose"); Press9(Loin9()); Still(60); Vector3 there = Mid5(soft.PieceOf(loin)); Say2($"a press alone lays it on the rock, {there * 1000:F0}", !InDeer() && MathF.Abs(there.X) < .33f && MathF.Abs(there.Z) < .15f); Pic9("32-rock"); { Vector2 low = new(9), high = new(-9); for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(loin)) { var p = new Vector2(soft.At(i).X, soft.At(i).Z); low = Vector2.Min(low, p); high = Vector2.Max(high, p); } Say2($"  it reaches from {low * 1000:F0} to {high * 1000:F0}; was laid at {dropped * 1000:F0}, reckoned off by {layOff * 1000:F0}", true); } if (args.Contains("--short")) return all;
            int all8 = Left9(), tries8 = 0; for (; tries8 < 5 && Left9() > 0; tries8++) { var ribs = soft.RibsOf(soft.PieceOf(loin)); if (ribs.Count < 3) break; Vector3 tip8 = (ribs[1].B + ribs[2].B) / 2, back8 = (ribs[1].A + ribs[2].A) / 2; var hems = scene.Skin!.Loose5(soft.PieceOf(loin)).Select(q => Screen(q.At)).Where(q => Hide5(q) is not null).ToArray(); if (hems.Length == 0) break; var from8 = hems[hems.Length / 2]; int was8 = Left9(); Stroke9(from8, from8 + (Screen(back8) - Screen(tip8)) * 2.4f, 40, 40); Say2($"  a pull from {from8:F2}: {was8} to {Left9()}, with the knife {armed}", true); } Say2($"on the rock the hide comes off too: {all8} to {Left9()} at {tries8} pulls", Left9() == 0); Pic9("33-bare");
            Stroke9(Screen(Mid5(soft.PieceOf(loin)) + new Vector3(0, .006f, 0)), Screen(new(MeatKitchen.HuntDish.X, scene.BoardTop + .02f, MeatKitchen.HuntDish.Y)), 40, 10); Say2("raw and whole it can go to the plate", scene.Dish!.Over(Mid5(soft.PieceOf(loin)))); Pic9("34-plate"); Press9(new(.92f, .08f)); Still(560); Say2("the end waits for a press", Ended() && !leaving); Press9(new(.5f, MeatWords.AgainAt.Y / 1080 + .04f)); Say2("a press begins again", leaving && Next == MeatStage.Home); leaving = false; Next = null; foreach (var q in chat.Log) Say2($"{q.At / 60f:F1} s, {q.What}: {q.Text}", true); return all;
        }
        if (Array.IndexOf(args, "--wild") is >= 0 and var w9) return Wild9(w9);
        int all9 = Left9(), pulls = 0; for (; pulls < 8 && Left9() > 0; pulls++) { var from = Loin9() + new Vector2(.10f - .03f * pulls, 0); if (pulls == 0) { To(PointerEventKind.Down, from); for (int n = 1; n <= 40; n++) { To(PointerEventKind.Move, from - new Vector2(.012f * n * .6f, 0)); Frame(); } Still(30); Pic9("03-pull"); To(PointerEventKind.Up, pointed); Frame(); Still(60); Pic9("04-let-go"); } else Stroke9(from, from - new Vector2(.42f, .02f), 36, 45); } Rest9(); Say2($"the hide came off in {pulls} pulls, {all9} to {Left9()}", Left9() == 0); Pic9("05-bare");
        Press9(new(.07f, .5f)); Say2("a press beside it steps back", seenAt == All5); Press9(Knife9()); Say2("the knife is in the hand and the deer near", armed && seenAt == Deer5); Still(100); Pic9("06-knife");
        int round9 = 0; while (round9 < 4 && !freed) { round9++; Stroke9(Loin9() + new Vector2(-.13f, -.24f), Loin9() + new Vector2(-.12f, .24f), 24, 0, false); Still(40); Pic9("07-round"); Rest9(); } Say2($"strokes until the loin is loose: {round9}", round9 == 1 && freed && !armed && InDeer()); Pic9("08-loose");
        int took9 = 0; while (took9 < 3 && InDeer()) { took9++; Stroke9(Loin9(), new(.45f, .80f), 60, 30, false); } Say2($"taken out of the deer at try {took9}", took9 == 1); Pic9("09-carried"); Rest9(); Still(60); Vector3 down9 = Mid5(soft.PieceOf(loin)); Say2($"it lies on the rock at {down9 * 1000:F0}", MathF.Abs(down9.X) < .33f && MathF.Abs(down9.Z) < .15f && down9.Y > scene.BoardTop - .01f && soft.RibsOf(soft.PieceOf(loin)).All(r => r.Up.Y > .7f)); Pic9("10-rock"); if (args.Contains("--loose")) return all;
        Press9(Knife9()); Say2("the knife again, now over the rock", armed && seenAt == Rock5); Still(20); Pic9("11-over-rock");
        int cuts9 = 0; for (int t = 0; t < 7 && Lumps().Count(l => Out5(soft.PieceOf(l.Grain))) < 3; t++)
        {
            var ribs = Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).SelectMany(l => soft.RibsOf(soft.PieceOf(l.Grain)).Zip(soft.RibsOf(soft.PieceOf(l.Grain)).Skip(1))).ToArray(); if (ribs.Length == 0) break; var (ribA, ribB) = ribs[ribs.Length / 2]; Vector3 a = (ribA.A + ribB.A) / 2, b = (ribA.B + ribB.B) / 2, over = (b - a) * .25f; Stroke9(Screen(a - over), Screen(b + over), 24); cuts9++;
        }
        Say2($"cut between the bones: {Lumps().Count(l => Out5(soft.PieceOf(l.Grain)))} lumps after {cuts9} strokes", Lumps().Count(l => Out5(soft.PieceOf(l.Grain))) >= 3); Pic9("12-chops");
        { var pair = Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Select(l => soft.RibsOf(soft.PieceOf(l.Grain))).MaxBy(r => r.Count)!; if (pair.Count > 0) { Stroke9(Screen(pair[0].A), Screen(pair[0].B), 20); Say2("a line along a bone: " + (chat.Log.Any(q => q.What == MeatChat.About.Bone) ? "the bone was heard" : "it slid beside the bone"), true); } }
        Press9(Knife9()); if (armed) Press9(Screen(new Vector3(.33f, scene.Fire!.Ground, .25f))); Say2("the knife is down and all of it to be seen", !armed); if (seenAt != Work5) Go5(Work5); Rest9(); Pic9("13-work");
        int[] chops9 = [.. Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Select(l => l.Grain).Take(3)]; Vector2 Seen9(int grain) => Screen(Mid5(soft.PieceOf(grain)) + new Vector3(0, .006f, 0)); int onNet = 0; foreach (int g in chops9) { var fire9 = scene.Fire!; Stroke9(Seen9(g), Screen(new(fire9.NetMiddle.X + .035f * (onNet * 2 - 2), fire9.Top + .02f, fire9.NetMiddle.Y)), 40, 10); if (scene.Fire!.OnNet(Mid5(soft.PieceOf(g)), .03f)) onNet++; } Say2($"on the grate: {onNet} of {chops9.Length}", onNet == chops9.Length); Pic9("14-grate");
        Press9(Screen(new(scene.Fire!.NetMiddle.X + .14f, scene.Fire.Ground + .03f, scene.Fire.NetMiddle.Y + .15f))); Say2($"a press beside the grate looks closer at the fire: {seenAt}", seenAt == Fire5); Still(60 * 12); Pic9("15-grill"); foreach (int g in chops9) Press9(Seen9(g)); Say2("pressed, they turn over", soft.Pieces.Count > 0); Still(60 * 10); Pic9("16-turned");
        if (seenAt != Work5) Press9(new(.90f, .30f)); if (seenAt != Work5) Go5(Work5); Rest9(); int onDish = 0; foreach (int g in chops9) { if (seenAt != Work5) { Press9(new(.93f, .30f)); if (seenAt != Work5) { Go5(Work5); Rest9(); } } var dish9 = scene.Dish!; Stroke9(Seen9(g), Screen(new(dish9.Middle.X + .025f * (onDish - 1), dish9.Floor + .02f, dish9.Middle.Y)), 40, 10); if (scene.Dish!.Over(Mid5(soft.PieceOf(g)))) onDish++; } Say2($"on the plate: {onDish} of {chops9.Length}", onDish == chops9.Length); Rest9(); Still(60); Pic9("17-dish");
        Press9(new(.92f, .08f)); Say2("the end is pressed", ending >= 0); Still(120); Pic9("18-end"); Still(200); Pic9("19-last"); Still(240); Pic9("20-over"); Say2("the end waits for a press", Ended() && !leaving); Press9(new(.5f, MeatWords.AgainAt.Y / 1080 + .04f)); Say2("a press begins again", leaving && Next == MeatStage.Home); leaving = false; Next = null; foreach (var q in chat.Log) Say2($"{q.At / 60f:F1} s, {q.What}: {q.Text}", true);
        return all;
    }
    if (args.Contains("--deer"))
    {
        // Only pictures, for a decision: a whole deer at the tree. Nothing of it can be used.
        void See(float yaw, float pitch, float far, Vector3 to, string name) { for (int n = 0; n < 2; n++) { (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (yaw, pitch, far, to); if (n == 0) Still(2); } Shot(name); }
        Still(30); float g8 = scene.Fire!.Ground; if (volume.Ribs) soft.Put(RackPiece(0), Quaternion.Identity, new(-2.6f, 3.2f), g8); foreach (var (n8, p8, d8, y8) in new[] { ("deer-a", .20f, 1.72f, .60f), ("deer-b", .34f, 1.72f, .56f), ("deer-c", .20f, 1.10f, .60f), ("deer-d", .24f, .62f, .62f), ("deer-e", .10f, .75f, .30f), ("deer-f", .05f, .75f, .90f) }) See(.06f, p8, d8, new(-.86f, g8 + y8, -.34f), n8); Say2("pictures only", true); return all;
    }
    if (args.Contains("--look"))
    {
        // Only pictures: the finds and the pot from close by, raw on the ground and then on the fire.
        var l = scene.Larder!; void See(float yaw, float pitch, float far, Vector3 to, string name) { (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (yaw, pitch, far, to); Still(2); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (yaw, pitch, far, to); Shot(name); }
        Still(30); Vector3 Leaf(float x, float z) => new(l.Leaves.X + x, scene.Fire!.Ground + .01f, l.Leaves.Y + z); See(.1f, .75f, .30f, Leaf(0, -.03f), "k-shroom"); See(.3f, .35f, .22f, Leaf(-.02f, -.04f), "k-low"); See(.1f, .8f, .34f, Leaf(0, .07f), "k-green"); See(.1f, .8f, .42f, l.Pot + new Vector3(0, .04f, 0), "k-pot");
        for (int one9 = 0; one9 < 6; one9++) { scene.Dish!.Guest = one9; var seat9 = new Vector3(scene.Dish.Seat!.Value.X + .05f, scene.Dish.SeatTop, scene.Dish.Seat.Value.Y - .06f); if (one9 == 0) { See(.08f, .86f, 1.27f, Wide.Target, "k-camp"); See(.08f, .95f, .50f, seat9, "k-seat"); } See(.08f, .75f, .30f, new(scene.Dish.Stool.X, scene.Dish.StoolTop + .02f, scene.Dish.Stool.Y), "k-guest" + one9); } scene.Dish!.Guest = guests;
        l.Pot = new(scene.Fire!.NetMiddle.X, scene.Fire.Top + .002f, scene.Fire.NetMiddle.Y); Still(60); See(.1f, .7f, .42f, l.Pot + new Vector3(0, .04f, 0), "k-hot"); Say2("pictures only", true); return all;
    }
    Vector3 Mean(int grain) { int piece = soft.PieceOf(grain), many = 0; Vector3 m = default; foreach (int i in volume.Some(5)) if (volume.Inside[i] && soft.PieceOf(i) == piece) { m += soft.At(i); many++; } return m / Math.Max(1, many); }
    int Inner(int kind) { Vector3 mean = default; var own = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && volume.Kind![i] == kind).ToArray(); foreach (int i in own) mean += soft.At(i); mean /= own.Length; return own.MinBy(i => Vector3.DistanceSquared(soft.At(i), mean)); }
    // Where a finger would touch that lump: a point of the picture that shows it.
    Vector2 On(int grain) { int piece = soft.PieceOf(grain); var best = Screen(Mean(grain)); if (Under(best) is { Kind: What.Meat } u && soft.PieceOf(u.Grain) == piece) return best; foreach (int i in volume.Some(97)) if (volume.Inside[i] && soft.PieceOf(i) == piece && Screen(soft.At(i)) is var p && Under(p) is { Kind: What.Meat } v && soft.PieceOf(v.Grain) == piece) return p; return best; }
    float Hottest(int grain, Paged<float> of) { int piece = soft.PieceOf(grain), many = 0; double sum = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == piece && Enumerable.Range(0, 3).Any(x => !volume.Linked(i, x) || !volume.Linked(i - volume.Step(x), x))) { sum += of[i]; many++; } return (float)(sum / Math.Max(1, many)); }
    double Grams(int grain) { int piece = soft.PieceOf(grain), many = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == piece) many++; return many * volume.H * volume.H * volume.H * 1.06e6; }
    if (Array.IndexOf(args, "--rib") is >= 0 and var rib9)
    {
        // The rib loin in its hide: off with the hide, the ribs apart, off the bone, and to the fire; all with one finger. In parts that can run side by side.
        string part = args[rib9 + 1]; var fire9 = scene.Fire!; var skin = scene.Skin!; float fat9 = args.Contains("--sloppy") ? 1 : 0; var luck = new Random(args.Contains("--sloppy") ? int.Parse(args[Array.IndexOf(args, "--sloppy") + 1], System.Globalization.CultureInfo.InvariantCulture) : 1);
        void At7(int n) { var to = MeatKitchen.Places[n]; glide = null; drift = default; (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (to.Yaw, to.Pitch, to.Distance, to.Target); Still(4); } void Near7(Vector3 at, float far, float pitch = .55f, float yaw = .15f) { glide = null; drift = default; (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (yaw, pitch, far, at); Still(3); }
        Vector3 Mid(int piece) { var sum = Vector3.Zero; int many = 0; foreach (int i in volume.Some(17)) if (volume.Inside[i] && soft.PieceOf(i) == piece) { sum += soft.At(i); many++; } return sum / Math.Max(1, many); } double Weigh7(int piece) => Enumerable.Range(0, volume.Inside.Length).Count(i => volume.Inside[i] && soft.PieceOf(i) == piece) * volume.H * volume.H * volume.H * 1.06e6;
        void Rest7() { for (int n = 0; n < 260 && (held is not null || chop is not null || flay is not null || boning is not null || folding is not null || tipping.Count > 0 || stow is not null || glide is not null || Moving()); n++) Frame(); Still(30); }
        void Clear7(params int[] kinds) { foreach (int k in kinds) { int leg7 = Enumerable.Range(0, volume.Inside.Length).First(i => volume.Inside[i] && volume.Kind![i] == k); soft.Put(soft.PieceOf(leg7), Quaternion.Identity, new(-2.6f, 1.2f + .3f * k), fire9.Ground); } }
        void Set7(int piece, Vector2 at, float turn = -1.22f) { soft.Put(piece, Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn), at, scene.BoardTop + .001f); soft.PrepareDrawing(); skin.Curl(); Still(30); } void Strip7(int rack) { int piece = RackPiece(rack); for (int n = 0; n < 40 && skin.Stuck(piece) > 0; n++) { var m = Mid(piece); skin.Undo(new(m.X, m.Z), .3f, .05f); } Still(4); }
        Vector2 Off7() => fat9 * new Vector2(luck.NextSingle() - .5f, luck.NextSingle() - .5f) * new Vector2(.022f, .040f); // a thumb lands some millimetres beside
        void Line7(Vector2 a, Vector2 b, string? shot = null) { var p = Seen(a) + Off7(); var q = Seen(b) + Off7(); To(PointerEventKind.Down, p); Frame(); for (int n = 1; n <= 16; n++) { To(PointerEventKind.Move, Vector2.Lerp(p, q, n / 16f)); Frame(); } if (shot is not null) Shot(shot); To(PointerEventKind.Up, q); Frame(); Rest7(); }
        void Take7() { var k = Lying(); Tap(Screen((k.A + k.B) / 2)); Rest7(); } (Vector2 Mid, Vector2 Way, Vector2 Side) Rib7(int rib) { var r = soft.RibsOf(RibPiece(rib)).First(q => q.Rib == rib); Vector2 a = new(r.A.X, r.A.Z), b = new(r.B.X, r.B.Z), w = Vector2.Normalize(b - a); return ((a + b) / 2, w, new(-w.Y, w.X)); }
        Vector2? Hem7(int rack) { var ribs = soft.RibsOf(RackPiece(rack)); var back = ribs.Aggregate(Vector3.Zero, (s, r) => s + r.A) / ribs.Count; Vector2? found = null; float best = 9; if (fat9 > 0) { var all7 = new List<Vector2>(); for (int i = 0; i < 64; i++) for (int j = 0; j < 36; j++) { var p = new Vector2((i + .5f) / 64, (j + .5f) / 36); if (Choose(p).What == Got.Hide) all7.Add(p); } if (all7.Count == 0) return null; var mid7 = all7.Aggregate(Vector2.Zero, (s, p) => s + p) / all7.Count; return all7.MinBy(p => Vector2.Distance(p, mid7)); } /* a person means the middle of the hem; the straight finger tries its very border */ for (int i = 0; i < 64; i++) for (int j = 0; j < 36; j++) { var p = new Vector2((i + .5f) / 64, (j + .5f) / 36); if (Choose(p).What == Got.Hide) { float off7 = Vector2.Distance(p, Screen(back)); if (off7 < best) (best, found) = (off7, p); } } return found; }
        // One pull at the loose hem, over to the back. Returns how many points came off.
        int Pull7(int rack, int ticks, float far = .42f, string? shot = null) { int piece = RackPiece(rack), held7 = skin.Stuck(piece); if (Hem7(rack) is not { } from) { Console.WriteLine("     no hem to be seen"); return 0; } var ribs = soft.RibsOf(piece); var go = Vector2.Normalize(Screen(ribs.Aggregate(Vector3.Zero, (s, r) => s + r.A) / ribs.Count) - Screen(ribs.Aggregate(Vector3.Zero, (s, r) => s + r.B) / ribs.Count)); from += Off7() * .5f; var to = Vector2.Clamp(from + go * far + Off7() * 2, new(.04f), new(.96f)); To(PointerEventKind.Move, from); Frame(); To(PointerEventKind.Down, from); Frame(); for (int n = 1; n <= ticks; n++) { To(PointerEventKind.Move, Vector2.Lerp(from, to, Math.Min(1, n / 60f))); Frame(); if (shot is not null && n == ticks / 2) Shot(shot); } if (shot is not null) Shot(shot + "-end"); To(PointerEventKind.Up, to); Rest7(); return held7 - skin.Stuck(piece); }
        MeatKitchen.Opened = true; MeatKitchen.Lid = 1; Still(20);
        if (part == "there")
        {
            // The same strokes as in the browser, straight from the first view: nothing cleared away, the loin laid across letter and sticks.
            At7(1); Vector2 P7(float x, float y) => new(x / 1920, y / 1080); void Go7(Vector2 a, Vector2 b, int ticks) { To(PointerEventKind.Move, a); Frame(); To(PointerEventKind.Down, a); for (int n = 1; n <= ticks; n++) { To(PointerEventKind.Move, Vector2.Lerp(a, b, n / (float)ticks)); Frame(); } for (int n = 0; n < 9; n++) Frame(); To(PointerEventKind.Up, b); Rest7(); }
            Go7(P7(550, 320), P7(1290, 480), 40); Shot("1-laid"); int all7 = skin.Stuck(RackPiece(0)); string[] ways = ["1185 496 1640 380 90", "1185 496 1400 300 40", "1185 496 1185 250 60", "1185 496 1500 620 60", "1185 496 1640 380 110", "1185 496 1640 380 130", "1185 496 1640 380 150", "1185 496 1640 380 180", "1185 496 1500 330 200"]; var one7 = ways[fat9 > 0 ? luck.Next(ways.Length) : args.Contains("--way") ? int.Parse(args[Array.IndexOf(args, "--way") + 1]) : 0].Split(' ').Select(float.Parse).ToArray();
            Go7(P7(one7[0], one7[1]), P7(one7[2], one7[3]), (int)one7[4]); Shot("2-pulled"); Console.WriteLine($"     {all7 - skin.Stuck(RackPiece(0))} of {all7} came off; still on: {skin.Sheets7(RackPiece(0))}"); Near7(Mid(RackPiece(0)), .30f, .5f, .9f); Shot("3-back"); Say2("on it or off, in one piece: " + skin.Sheets7(RackPiece(0)), skin.Sheets7(RackPiece(0)).Count(c => c == '/') == 0 && (skin.Stuck(RackPiece(0)) == 0 || skin.Flaps7(RackPiece(0)) > 0));
        }
        if (part == "looks")
        {
            // Fixed pictures, near and far, to compare the look before and after a change. The strokes and the cameras are always the same.
            Clear7(1, 2, 3); At7(1); Shot("a-far-box"); int rack9 = RackPiece(0); Set7(rack9, new(0, .02f)); At7(1); Shot("a-far-rock"); var c9 = new Vector3(0, scene.BoardTop + .02f, .02f);
            void Round9(string name) { Near7(c9, .46f, .86f); Shot(name + "-mid"); Near7(c9, .24f, .60f); Shot(name + "-near"); Near7(c9, .24f, .45f, 1.0f); Shot(name + "-end"); }
            Round9("b-fur"); Near7(c9, .13f, .75f); Shot("b-fur-close"); Near7(c9, .46f, .86f);
            { var from = Hem7(0)!.Value; var b9 = soft.RibsOf(rack9); var go = Vector2.Normalize(Screen(b9[1].A) - Screen(b9[1].B)); To(PointerEventKind.Move, from); Frame(); To(PointerEventKind.Down, from); for (int n = 1; n <= 55; n++) { To(PointerEventKind.Move, from + go * .30f * Math.Min(1, n / 50f)); Frame(); } Shot("c-pull-mid"); var eye9 = (scene.Yaw, scene.Pitch, scene.Distance, scene.Target); (scene.Pitch, scene.Distance) = (.60f, .26f); Shot("c-pull-near"); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = eye9; To(PointerEventKind.Up, from + go * .30f); Rest7(); Near7(c9, .30f, .70f); Shot("c-laid-near"); }
            for (int n = 0; n < 6 && skin.Stuck(rack9) > 0; n++) { Near7(c9, .46f, .86f); Pull7(0, 110); } Rest7(); Round9("d-bare"); Near7(c9, .13f, .60f); Shot("d-bare-close"); At7(1); Take7();
            for (int n = 0; n < 3; n++) { var r = Rib7(n); var next7 = Rib7(n + 1); var gap = (r.Mid + next7.Mid) / 2; Line7(gap - r.Way * .09f, gap + r.Way * .09f); } Still(60); LayKnife(); Rest7(); At7(1); Shot("e-cutlets-far"); var e9 = Mid(RibPiece(1)); Near7(e9, .36f, .85f); Shot("e-cutlets-mid"); Near7(e9, .17f, .80f); Shot("e-cutlets-near"); Say2("pictures only", true);
        }
        if (part == "brim")
        {
            // Laid half over the near brim of the rock, as a hurried hand does: what is cut stays on the rock.
            Clear7(1, 2, 3); At7(1); int whole7 = RackPiece(0); Set7(whole7, new(-.16f, soft.BoardHalf.Y - .030f)); Rest7(); Strip7(0); Take7(); var before7 = Mid(whole7); Shot("1-brim"); int kept = 0; for (int n = 0; n < 3; n++) { var r = Rib7(n); var next7 = Rib7(n + 1); var gap = (r.Mid + next7.Mid) / 2; Line7(gap - r.Way * .09f, gap + r.Way * .09f); Shot("2-cut" + n); }
            for (int n = 0; n < 4; n++) if (Mid(RibPiece(n)).Y > scene.BoardTop - .005f) kept++; Say2($"at the brim, {before7}: {kept} of 4 stay on the rock, {Enumerable.Range(0, 4).Select(RibPiece).Distinct().Count()} pieces", kept == 4);
        }
        if (part == "peel")
        {
            At7(1); Shot("0-box"); var side = Screen(Mid(RackPiece(0)) + new Vector3(0, .02f, 0)); var g1 = Choose(side); Say2($"in the box it is taken as a whole: {g1.What} {Named(g1)}", g1.What == Got.Meat && Named(g1) == "毛皮付きの鹿肉"); Clear7(1, 2, 3);
            Drag(side, Screen(new(.02f, scene.BoardTop + .02f, .02f)), 60, 20); Rest7(); var at1 = Mid(RackPiece(0)); Shot("1-rock"); Say2($"carried to the rock {at1}, hide on {skin.Covers(RackPiece(0))}, {skin.Free} points loose", MathF.Abs(at1.X) < .15f && at1.Y > scene.BoardTop && skin.Covers(RackPiece(0)));
            if (args.Contains("--far")) At7(1); else Near7(at1, .46f, .86f); Shot("2-near"); int stuck0 = skin.Stuck(RackPiece(0)), pulls = 0; for (; pulls < 7 && skin.Stuck(RackPiece(0)) > 0; pulls++) { int off = Pull7(0, 110, .42f, pulls < 3 ? "3-pull" + pulls : null); Console.WriteLine($"     pull {pulls}: {off} of {stuck0} came off, moved {Vector3.Distance(at1, Mid(RackPiece(0))) * 1000:F0} mm"); Shot("3-after" + pulls); if (off == 0) break; }
            Say2($"the hide comes off by pulling alone: {pulls} pulls, {skin.Stuck(RackPiece(0))} points left", skin.Stuck(RackPiece(0)) == 0 && pulls <= 5); At7(1); Still(60); Shot("4-off"); { var on7 = Choose(Screen(Mid(RackPiece(0)) + new Vector3(0, .01f, 0))); Say2($"now it is called {Named(on7)}, hide sheets {skin.Sheets7(RackPiece(0))}", Named(on7) == "骨付きの鹿肉"); } Say2($"the lump is still one: {soft.RibsOf(RackPiece(0)).Count} ribs", soft.RibsOf(RackPiece(0)).Count == 4);
        }
        if (part == "flay")
        {
            // Pull till it is taut, then the edge along the line where it still holds, and pull again.
            Clear7(1, 2, 3); Set7(RackPiece(0), new(0, .02f)); Near7(Mid(RackPiece(0)), .46f, .86f); int stuck0 = skin.Stuck(RackPiece(0)), rounds = 0; Pull7(0, 50, .30f); Shot("1-taut");
            for (; rounds < 5 && skin.Stuck(RackPiece(0)) > 0; rounds++) { int then7 = skin.Stuck(RackPiece(0)); Take7(); if (!Above()) { Shot("2-not-above"); break; } var (m, w, s) = Rib7(1); Vector2 best = m; float on = 0; for (int n = -40; n <= 40; n++) { var c = m + w * (.002f * n); float along = skin.Along(c - s * .05f, c + s * .05f, .006f); if (along > on) (on, best) = (along, c); } int links = volume.CutLinks; Line7(best - s * .05f, best + s * .05f, rounds == 0 ? "2-line" : null); int now = skin.Stuck(RackPiece(0)); Console.WriteLine($"     round {rounds}: the line runs {on * 1000:F0} mm along the seam, {then7 - now} of {stuck0} loosened, meat cut {volume.CutLinks - links}"); Shot("2-after" + rounds); if (rounds == 0) Say2($"the edge loosens the hide, not the meat: {then7 - now} points", then7 - now > 25 && volume.CutLinks == links); LayKnife(); Rest7(); Pull7(0, 60, .36f); Shot("3-pull" + rounds); }
            Say2($"off after {rounds} rounds, {skin.Stuck(RackPiece(0))} points left", skin.Stuck(RackPiece(0)) == 0 && rounds <= 3);
        }
        if (part is "cut" or "furcut")
        {
            Clear7(1, 2, 3); if (part == "cut") Strip7(0); Set7(RackPiece(0), new(0, .02f)); At7(1); Shot("1-lies"); Take7(); Shot("2-above"); Say2($"the knife is taken {armed}, above {Above()}", armed && Above());
            { var r = Rib7(1); int lumps7 = soft.Pieces.Count; said = null; fat9 = 0; Line7(r.Mid - r.Way * .09f, r.Mid + r.Way * .09f, "3-line"); fat9 = args.Contains("--sloppy") ? 1 : 0; Shot("3-bone"); Say2($"on the bone: {lumps7} to {soft.Pieces.Count} lumps, \"{said?.Words}\"", soft.Pieces.Count == lumps7 && said?.Words?.Contains("骨に当たった") == true); }
            int good = 0; for (int n = 0; n < 3; n++) { var r = Rib7(n); var next7 = Rib7(n + 1); var gap = (r.Mid + next7.Mid) / 2; int lumps7 = soft.Pieces.Count; Line7(gap - r.Way * .09f, gap + r.Way * .09f); Shot($"4-cut{n}"); bool ok7 = soft.Pieces.Count == lumps7 + 1 && soft.RibsOf(RibPiece(n)).Count == 1; good += ok7 ? 1 : 0; Console.WriteLine($"     between the ribs {n} and {n + 1}: {lumps7} to {soft.Pieces.Count} lumps, {soft.RibsOf(RibPiece(n)).Count} bone, {Weigh7(RibPiece(n)):F0} g, hide {skin.Stuck(RibPiece(n))}"); }
            Say2($"cutlets with one bone each: {good} of 3 cuts", good == 3); Still(60); for (int n = 0; n < 4; n++) Console.WriteLine($"     rib {n}: outer side {soft.RibsOf(RibPiece(n))[0].Up}, at {Mid(RibPiece(n))}"); LayKnife(); Rest7(); Shot("5-cutlets"); Near7(Mid(RibPiece(1)), .36f, .7f); Shot("6-near");
        }
        if (part == "cook")
        {
            // Three from one loin on the net: with its bone, boned, and still in its hide. The same seconds, the same embers.
            Clear7(1, 2, 3, 4); int whole = RackPiece(0); Set7(whole, new(0, .02f)); At7(1); Take7(); for (int n = 0; n < 3; n++) { var r = Rib7(n); var next7 = Rib7(n + 1); var gap = (r.Mid + next7.Mid) / 2; Line7(gap - r.Way * .09f, gap + r.Way * .09f); } LayKnife(); Rest7();
            // One of them alone over the middle of the embers, so that three runs beside each other can be compared.
            string how = args[rib9 + 2]; int own7 = RibPiece(1); if (how != "hide") for (int n = 0; n < 40 && skin.Stuck(own7) > 0; n++) { var m = Mid(own7); skin.Undo(new(m.X, m.Z), .3f, .05f); }
            if (how == "boned") { var r = Rib7(1); int lumps7 = soft.Pieces.Count; Take7(); Line7(r.Mid - r.Way * .06f, r.Mid + r.Way * .06f, "0-line"); Shot("0-boned"); LayKnife(); Rest7(); Say2($"a line along the bone takes it out: {lumps7} to {soft.Pieces.Count} lumps", soft.Pieces.Count > lumps7); }
            int flesh = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && !volume.IsBone(i) && MeatRib.RibAt(volume.Position(i % volume.Nx, 0, 0).X) == 1).GroupBy(soft.PieceOf).MaxBy(g => g.Count())!.First(); int It() => soft.PieceOf(flesh); foreach (int p in soft.Pieces.ToArray()) if (p != It()) soft.Put(p, Quaternion.Identity, new(-2.6f, 1 + .25f * p), fire9.Ground);
            var net = fire9.NetMiddle; var mid7 = Mid(It()); soft.Shift(It(), new Vector3(net.X, fire9.Top + .016f, net.Y) - mid7); Still(60); Near7(new(net.X, fire9.Top, net.Y), .42f, .85f, .05f); Shot("1-net");
            Taste Now7() => Taste.Of([.. Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == It())], volume, scene.Heat, scene.Dish); double from7 = scene.Heat.Seconds; bool turned = false; int ticks7 = 0; for (; ticks7 < 60 * 90 && Now7().Core < 56; ticks7 += 60) { Still(60); if (ticks7 % 600 == 0) { var t = Now7(); Console.WriteLine($"     {how} {t.Grams:F0} g after {ticks7 / 60} s ({scene.Heat.Seconds - from7:F0} s of cooking): middle {t.Core:F1}, browned {t.Crust:F2}, water {t.Juice:F3}, hair burnt {skin.Burnt(It()):F2}"); Shot("2-cook" + ticks7 / 600); } if (!turned && gauge?.Of(It())?.Turn == true) { turned = true; Tap(Screen(Mid(It()))); Console.WriteLine($"     turned after {ticks7 / 60} s"); } }
            var end = Now7(); Shot("3-done"); Say2($"{how}: ready after {ticks7 / 60} s, middle {end.Core:F1}, browned {end.Crust:F2}, black {end.Charred:F2}, water {end.Juice:F3}, hair burnt {skin.Burnt(It()):F2}", end.Core >= 54 && end.Charred < .35f && (how != "hide" || skin.Burnt(It()) > .2f));
            var table = scene.Dish!; soft.Put(It(), Quaternion.Identity, table.Middle, table.Floor + .002f); Still(90); Near7(new(table.Middle.X, table.Floor, table.Middle.Y), .36f, .8f); Shot("4-plate"); Present(false); Still(150); Shot("5-named"); HandOver(); Still(100); Shot("6-guest"); Console.WriteLine($"     {served?.Title}: {served?.Stars} stars, {served?.Reply?.Replace("\n", " / ")}");
        }
        File.WriteAllText(Path.Combine(output!, "report.txt"), report.ToString()); return all;
    }
    int roast = Inner(4), one = Inner(2), two = Inner(1), three = Inner(3); var f = scene.Fire!; Still(60); Shot("1-start");
    Say2($"at once a fire (strength {f.Strength:F1}) and {soft.Pieces.Count} pieces of {string.Join(", ", new[] { roast, one, two, three }.Select(g => $"{Grams(g):F0} g"))}; all on the rock: {new[] { roast, one, two, three }.All(g => Floor(Mean(g)) == scene.BoardTop && Mean(g).Y > scene.BoardTop)}; no words: {said is null && !edible}", soft.Pieces.Count == (volume.Ribs ? 4 + MeatRib.Racks : 4) && (!volume.Ribs || Enumerable.Range(0, MeatRib.Racks).Select(r => Mean(Enumerable.Range(0, volume.Inside.Length).First(i => volume.Inside[i] && soft.PieceOf(i) == RackPiece(r)))).ToArray() is var racks7 && racks7.Count(p => MeatKitchen.OverBox(new(p.X, p.Z))) == 1 && racks7.Count(p => p.X < -2) == MeatRib.Racks - 1) && f.Strength == 1 && said is null && new[] { roast, one, two, three }.All(g => Floor(Mean(g)) == scene.BoardTop));
    if (Array.IndexOf(args, "--hands") is >= 0 and var hands8)
    {
        // Somebody who sees nothing but pictures plays: a line of a file is one gesture, and every line is answered with a new picture.
        string box8 = args[hands8 + 1]; Directory.CreateDirectory(box8); int line8 = 0, idle8 = 0; string file8 = Path.Combine(box8, "do.txt"); if (!File.Exists(file8)) File.WriteAllText(file8, "");
        void Give(string name) { Draw(); Png(Path.Combine(box8, name + ".png"), Half(Taken(), 1920, 1080), 960, 540); } Still(60); Give("000");
        while (idle8 < 6000)
        {
            string[] lines8; try { lines8 = File.ReadAllLines(file8); } catch (IOException) { lines8 = []; } if (lines8.Length <= line8 || !lines8[line8].TrimEnd().EndsWith(';')) { Thread.Sleep(50); idle8++; continue; } idle8 = 0; var w8 = lines8[line8++].TrimEnd(' ', ';').Split(' ', StringSplitOptions.RemoveEmptyEntries); if (w8.Length == 0) continue; float N8(int n) => float.Parse(w8[n], System.Globalization.CultureInfo.InvariantCulture); Vector2 P8(int n) => new(N8(n) / 960, N8(n + 1) / 540); string name8 = line8.ToString("D3");
            if (w8[0] == "end") break;
            if (w8[0] == "move") { To(PointerEventKind.Move, P8(1)); Still(12); }
            else if (w8[0] == "tap") { Tap(P8(1)); Still(45); }
            else if (w8[0] == "hold") { To(PointerEventKind.Move, P8(1)); To(PointerEventKind.Down, P8(1)); Still((int)(60 * N8(3))); Give(name8 + "-held"); To(PointerEventKind.Up, P8(1)); Still(45); }
            else if (w8[0] == "drag") { var (a8, b8) = (P8(1), P8(3)); To(PointerEventKind.Move, a8); To(PointerEventKind.Down, a8); Frame(); for (int n = 1; n <= 40; n++) { To(PointerEventKind.Move, Vector2.Lerp(a8, b8, n / 40f)); Frame(); if (n == 3) Give(name8 + "-taken"); } Still(20); Give(name8 + "-before"); To(PointerEventKind.Up, b8); Still(110); }
            else if (w8[0] is "in" or "out") { var c8 = P8(1); float apart8 = w8[0] == "in" ? .03f : .16f, apart9 = .19f - apart8; var y8 = new Vector2(0, 1); To(PointerEventKind.Down, c8 - y8 * apart8, "0"); To(PointerEventKind.Down, c8 + y8 * apart8, "1"); for (int n = 0; n <= 20; n++) { float r8 = float.Lerp(apart8, apart9, n / 20f); To(PointerEventKind.Move, c8 - y8 * r8, "0"); To(PointerEventKind.Move, c8 + y8 * r8, "1"); Frame(); } To(PointerEventKind.Up, c8 + y8 * apart9, "1"); To(PointerEventKind.Up, c8 - y8 * apart9, "0"); Still(30); }
            else if (w8[0] == "wait") Still((int)(60 * Math.Min(60, N8(1))));
            Give(name8); File.AppendAllText(Path.Combine(box8, "done.txt"), $"{name8} {string.Join(' ', w8)}\n");
            var l8 = scene.Larder!; File.AppendAllText(Path.Combine(box8, "truth.txt"), $"{name8} served {served is not null} pot {l8.Pot:F2} in it {l8.Things.Count(l8.Inside)}+{l8.Potted.Count} plate {scene.Dish!.Middle:F2} on it {Served()} sticks {string.Join(',', scene.Spits.Select(q => q.Now))} distance {scene.Distance:F2} yaw {scene.Yaw:F2} thing {hand.TookThing?.What} grain {hand.TookGrain}\n");
        }
        return true;
    }
    if (Array.IndexOf(args, "--use") is >= 0 and var use10)
    {
        // A hasty finger: beside the mark, too far, stopping on the way, or flicking. The same hands are used before and after a change.
        var l = scene.Larder!; var d = scene.Dish!; int tries10 = int.Parse(args[use10 + 2]); var rows10 = new List<string>(); float slack = finger ? .075f : .022f;
        Vector3 Food(int k) => k == 0 ? new(f.Middle.X, f.Ground + .05f, f.Middle.Y) : k == 1 ? new(f.NetMiddle.X, f.Top, f.NetMiddle.Y) : k == 2 ? AtStones() : new(f.Middle.X - .03f, f.Ground, f.Middle.Y + .20f);
        foreach (string task in args[use10 + 1].Split(','))
        {
            int first10 = 0, done10 = 0, wrong = 0, again10 = 0, mute = 0, presses = 0; double seconds = 0; var took10 = new Dictionary<string, int>(); var lost = new List<string>();
            for (int trial = 0; trial < tries10; trial++)
            {
                var dice = new Random(task.Sum(c => c) * 1000 + trial); float R() => dice.NextSingle(); hand.Clear(); NewCamp(); l = scene.Larder!; d = scene.Dish!; f = scene.Fire!; (roast, one, two, three) = (Inner(4), Inner(2), Inner(1), Inner(3)); curtain = tick - 100; Still(30);
                Vector2 Off(Vector2 at) { float r = slack * MathF.Sqrt(R()), a = R() * MathF.Tau; return at + new Vector2(MathF.Cos(a) * r * 9 / 16, MathF.Sin(a) * r); }
                string Took() => hand.Thing is { } t ? MeatLarder.Name(t.What) : hand.Pot ? "鍋" : hand.Plate ? "皿" : hand.Staking || hand.Rolling ? "棒" : hand.Grain >= 0 ? "肉" : hand.Salting ? "調味料" : hand.Looking ? "景色" : hand.Spent ? "なし" : "なし";
                string Swipe(Vector2 a, Vector2 b)
                {
                    int style = dice.Next(4), steps = style == 3 ? 7 : 22 + dice.Next(20); a = Vector2.Clamp(a, new(.01f), new(.99f)); b = Vector2.Clamp(b, new(.01f), new(.99f)); To(PointerEventKind.Move, a); To(PointerEventKind.Down, a); Frame(); string got = Took(); for (int n = 1; n <= steps; n++) { float t = n / (float)steps; if (style == 1) t = t < .8f ? t / .8f * 1.14f : 1.14f - .14f * (t - .8f) / .2f; To(PointerEventKind.Move, Vector2.Lerp(a, b, t)); Frame(); if (style == 2 && n == steps / 2) Still(18); } if (style != 3) Still(5); To(PointerEventKind.Up, b); Frame(); return got;
                }
                void Settle(int most, Func<bool> ok) { for (int n = 0; n < most && !(ok() && n > 30); n++) Frame(); }
                void InPot(int many) { int n = 0; foreach (var t in l.Things.Take(many)) { float a = n++ * 2.4f, r = many < 2 ? 0 : .034f; t.At = l.Pot + new Vector3(MathF.Cos(a) * r, .06f, MathF.Sin(a) * r); } Still(40); }
                Vector2 PotPoint() { float a = R() * MathF.Tau, r = MeatLarder.Inner * MathF.Sqrt(R()); return Screen(l.Pot + new Vector3(MathF.Cos(a) * r, R() < .7f ? MeatLarder.Tall : MeatLarder.Tall * .5f, MathF.Sin(a) * r)); }
                void Plated(bool meat) { if (meat) soft.Put(soft.PieceOf(one), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), new(d.Middle.X - .02f, d.Middle.Y), d.Floor + .001f); var t = l.Things[0]; t.At = new(d.Middle.X + .05f, d.Floor + .01f, d.Middle.Y + .02f); Still(40); }
                bool Load() { var own = scene.Spits[0]; for (int k = 0; k < 4 && own.Now != MeatSpit.Hold.Laid; k++) { Drag(Screen(own.Point - new Vector3(.17f, 0, 0)), Screen(Mean(two) + new Vector3(0, -.01f, .06f)), 40, 15); for (int n = 0; n < 400 && own.Now != MeatSpit.Hold.Laid && own.Now != MeatSpit.Hold.Lying; n++) Frame(); } Still(20); return own.Now == MeatSpit.Hold.Laid; }
                Func<bool> good = () => false; Func<string> act = () => ""; string meant = ""; int wait10 = 240;
                switch (task)
                {
                    case "pot0" or "pot2" or "pot6": InPot(task[3] - '0'); meant = "鍋"; act = () => Swipe(PotPoint(), Off(Screen(Food(1 + trial % 2)))); good = () => !l.PotHeld && settling is null && (Vector2.Distance(new(l.Pot.X, l.Pot.Z), f.NetMiddle) < .06f || l.AtHearth(l.Pot)); break;
                    case "potseat": InPot(4); meant = "鍋"; act = () => Swipe(PotPoint(), Off(Screen(new(d.Seat!.Value.X, d.SeatTop, d.Seat.Value.Y)))); good = () => served is not null; wait10 = 420; break;
                    case "spear": { var own = scene.Spits[trial % 2]; int[] all10 = [one, two, three]; int to = all10[trial % 3]; meant = "棒"; act = () => { var (a, b) = own.Ends; var start = Vector3.Lerp(a, b, .15f + .75f * R()); var m = Screen(Mean(to)); var from = Off(Screen(start)); return Swipe(from, trial % 4 < 2 ? Off(m) : Off(m - Screen(own.Point) + Screen(start))); }; good = () => scene.Spits.Any(q => q.Loaded && q.Now == MeatSpit.Hold.Laid); wait10 = 420; break; }
                    case "stake": if (!Load()) { lost.Add($"{trial}: no meat on the stick"); continue; } { var own = scene.Spits[0]; meant = "棒"; act = () => { var (a, b) = own.Ends; return Swipe(Off(trial % 2 == 0 ? Screen(Mean(two)) : Screen(Vector3.Lerp(a, b, .1f + .4f * R()))), Off(Screen(Food(trial % 4)))); }; good = () => own.Now == MeatSpit.Hold.Planted && own.Loaded; } break;
                    case "plate": Plated(true); meant = "皿"; act = () => { float a = R() * MathF.Tau, r = MeatDish.Edge * MathF.Sqrt(R()); return Swipe(Screen(new Vector3(d.Middle.X + MathF.Cos(a) * r, d.Floor, d.Middle.Y + MathF.Sin(a) * r)), Off(Screen(new(d.Seat!.Value.X, d.SeatTop, d.Seat.Value.Y)))); }; good = () => served is not null; wait10 = 420; break;
                    case "back": Plated(true); meant = "肉"; act = () => Swipe(Off(Screen(Mean(one))), Off(Screen(Food(1)))); good = () => held is null && f.OnNet(Mean(one)); break;
                    case "drop": { var t = l.Things.First(q => MeatLarder.Mushroom(q.What)); meant = MeatLarder.Name(t.What); act = () => Swipe(Off(Screen(t.At + new Vector3(0, t.High * .5f, 0))), Off(Screen(l.Pot + new Vector3(0, MeatLarder.Tall, 0)))); good = () => l.Things.Any(q => q.What == t.What && l.Inside(q)); break; }
                    case "grill": { int g = new[] { one, two, three }[trial % 3]; meant = "肉"; act = () => Swipe(Off(Screen(Mean(g))), Off(Screen(Food(1)))); good = () => held is null && f.OnNet(Mean(g)); break; }
                    case "salt" or "miso" or "sansho" or "saltnet" or "saltfind" or "saltpot": case "misofind" or "misopot":
                    {
                        // A spoonful to meat on the plate, meat on the grate, a mushroom, or the pot: shaken a few times.
                        var of = task.StartsWith("miso") ? Season.Miso : task.StartsWith("sansho") ? Season.Sansho : Season.Salt; meant = "調味料"; Func<Vector3> aim; Func<float> has; var t10 = l.Things[1];
                        if (task.EndsWith("net")) { soft.Put(soft.PieceOf(one), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), f.NetMiddle, f.Top + .001f); Still(40); aim = () => Mean(one); has = () => d.OnMeat; }
                        else if (task.EndsWith("find")) { aim = () => t10.At + new Vector3(0, t10.High * .5f, 0); has = () => of == Season.Miso ? t10.Miso : t10.Salt; }
                        else if (task.EndsWith("pot")) { aim = () => l.Pot with { Y = l.Surface }; has = () => of == Season.Miso ? l.Miso : l.Salt; }
                        else { Plated(true); aim = () => Mean(one) + new Vector3(0, .012f, 0); has = () => d.Lying(of); }
                        act = () => { Vector2 a = Off(Screen(d.Heap2(of) + new Vector3(0, .010f, 0))), b = Off(Screen(aim())); To(PointerEventKind.Move, a); To(PointerEventKind.Down, a); Frame(); string got = hand.Salting ? season == of ? "調味料" : "別の調味料" : Took(); int steps = 16 + dice.Next(20); for (int n = 1; n <= steps; n++) { To(PointerEventKind.Move, Vector2.Lerp(a, b, n / (float)steps)); Frame(); } Still(dice.Next(12)); /* a careless shake: 2 to 5 turns, 3 to 9 mm on the phone, two to four times a second, any way */ float turn10 = dice.NextSingle() * MathF.PI, wide10 = (.012f + dice.NextSingle() * .022f), pace = MathF.Tau * (2 + 2 * dice.NextSingle()) / 60; int long10 = (int)(MathF.PI * (2.5f + dice.Next(4)) / pace); var c10 = b; for (int n = 1; n <= long10; n++) { c10 = b + new Vector2(MathF.Cos(turn10), MathF.Sin(turn10) * 16 / 9) * wide10 * MathF.Sin(n * pace); To(PointerEventKind.Move, c10); Frame(); } To(PointerEventKind.Up, c10); Frame(); return got; };
                        good = () => has() > 0; break;
                    }
                    default: throw new ArgumentException(task);
                }
                bool ok10 = false; for (int attempt = 0; attempt < 5 && !ok10; attempt++)
                {
                    int began = tick; presses++; int spoke = saidAt; string got = act(); Settle(wait10, good); seconds += (tick - began) / 60.0; ok10 = good(); took10[got] = took10.GetValueOrDefault(got) + 1; if (got != meant) { wrong++; if (got is "なし" or "景色" && saidAt == spoke) mute++; } if (attempt == 0) { if (ok10) first10++; else { if (lost.Count < 40) lost.Add($"{trial}: took {got}, said {said?.Item2 ?? ""}"); if (lost.Count <= 3) { hand.Still = true; Shot($"{task}-{trial}"); } } } if (!ok10 && attempt < 4) { again10++; if (Mapped()) (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide; if (armed) LayKnife(); Still(60); }
                }
                if (ok10) done10++;
            }
            string row = $"{task}\tfirst {first10}/{tries10}\tever {done10}\twrong {wrong}/{presses}\tagain {again10}\tsilent {mute}\tseconds {seconds / tries10:F1}\t{string.Join(' ', took10.OrderByDescending(q => q.Value).Select(q => $"{q.Key}{q.Value}"))}"; rows10.Add(row); Console.WriteLine(row); foreach (string s10 in lost) Console.WriteLine("    " + s10);
        }
        File.WriteAllLines(Path.Combine(output!, "use.tsv"), rows10); return true;
    }
    if (args.Contains("--can"))
    {
        // Every thing let go at every place in every situation: what comes of it, and whether the game says why when nothing does.
        int from7 = Array.IndexOf(args, "--can") + 1; var states = args[from7].Split(',').Select(int.Parse).ToArray(); var l = scene.Larder!; var d = scene.Dish!; string[] situations = ["何も焼いていない", "網に肉", "炭に肉", "棒の肉が火のそば", "鍋が網の上", "網がいっぱい", "肉が裏返る途中", "火に寄っている", "包丁を持っている", "鍋に寄っている", "皿に寄っている", "棒に寄っている"];
        string[] things = ["肉（小）", "肉（大）", "しいたけ", "まいたけ", "のびる", "クレソン", "鍋（空）", "鍋（中身あり）", "皿（空）", "皿（料理あり）", "棒（空）", "棒（肉あり）", "包丁", "塩"]; string[] goals = ["岩", "葉", "皿", "鍋", "網", "炭", "火のそば", "地面", "お客の席"];
        var rows = new List<string> { "様子\t物\t行き先\t結果\t落ち着いた所\t言葉\t動いた距離mm" }; var sums = new Dictionary<string, int>(); int broken = 0; var clock5 = System.Diagnostics.Stopwatch.StartNew(); double born = 0, set = 0, drawn5 = 0; int done5 = 0; string only = args.Length > from7 + 1 && !args[from7 + 1].StartsWith("--") ? args[from7 + 1] : "";
        Vector3 Goal(int g) => g switch { 0 => new(.02f, scene.BoardTop, -.02f), 1 => new(l.Leaves.X, f.Ground, l.Leaves.Y), 2 => new(d.Middle.X, d.Floor, d.Middle.Y), 3 => l.Pot + new Vector3(0, MeatLarder.Tall, 0), 4 => AtNet(), 5 => new(f.Middle.X, f.Ground + .045f, f.Middle.Y), 6 => new(f.Middle.X - .02f, f.Ground, f.Middle.Y + .215f), 7 => new(-.42f, f.Ground, .12f), _ => new(d.Seat!.Value.X, d.SeatTop, d.Seat.Value.Y) };
        string Region3(Vector3 p, bool pot = false) => d.AtSeat(p) ? "お客の席" : !pot && l.InPot(p) ? "鍋" : d.Over(p, .02f) ? "皿" : f.OnNet(p, .01f) ? "網" : pot && l.AtHearth(p) ? "火の横の石" : f.Over(p) ? "炭" : MathF.Abs(p.X) < soft.BoardHalf.X && MathF.Abs(p.Z) < soft.BoardHalf.Y ? "岩" : Vector2.Distance(new(p.X, p.Z), l.Leaves) < .13f ? "葉" : Vector2.Distance(new(p.X, p.Z), f.Middle) < .27f ? "火のそば" : Vector2.Distance(new(p.X, p.Z), d.Trunk) < MeatDish.Stump ? "切り株" : "地面";
        MeatLarder.Thing Find(MeatLarder.Kind k) => l.Things.First(t => t.What == k && !l.Inside(t) && !OnDish(t)); void Lay3(int g, float x, float z, float top) { soft.Put(soft.PieceOf(g), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), new(x, z), top + .001f); }
        void Spear3(MeatSpit s, int grain) { Drag(Screen(s.Point - new Vector3(.17f, 0, 0)), Screen(Mean(grain) + new Vector3(0, -.01f, .06f)), 40, 15); int n = 0; do { Frame(); n++; } while (s.Now != MeatSpit.Hold.Laid && n < 400); Still(20); }
        // Everything back where the camp began. Only a stick that was used needs a new camp.
        void Home5()
        {
            hand.Clear(); for (int n = 0; n < 200 && (held is not null || turning is not null || landing is not null || settling is not null || sent.Count > 0); n++) Frame();
            if (scene.Spits.Any(s => s.Now != MeatSpit.Hold.Lying) || served is not null || soft.Pieces.Count < 4) { served = null; curtain = tick - 100; NewCamp(); l = scene.Larder!; d = scene.Dish!; f = scene.Fire!; (roast, one, two, three) = (Inner(4), Inner(2), Inner(1), Inner(3)); return; }
            LayKnife(); (roasting, spot, laid, glide, chop, line, potting, grating) = (null, 0, -1, null, null, null, false, false); d.Return(); l.Potted.Clear(); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide; float on5 = scene.BoardTop + .0005f; var flat5 = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2); Quaternion Yaw5(float y, Quaternion q) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, y) * q;
            soft.Put(soft.PieceOf(roast), Yaw5(.25f, Quaternion.Identity), new(-.06f, -.13f), on5); soft.Put(soft.PieceOf(one), Yaw5(.4f, flat5), new(-.17f, .05f), on5); soft.Put(soft.PieceOf(two), Yaw5(-.3f, flat5), new(-.02f, .06f), on5); soft.Put(soft.PieceOf(three), Yaw5(.9f, Quaternion.Identity), new(.13f, .05f), on5);
        }
        foreach (int state in states) for (int what = 0; what < things.Length; what++) for (int to = 0; to < goals.Length; to++)
        {
            if (what is 6 or 7 && to == 3 || what is 8 or 9 && to == 2 || only != "" && !only.Split(',').Contains($"{what}")) continue; clock5.Restart(); Home5(); born += clock5.Elapsed.TotalSeconds; clock5.Restart(); l.Things.Clear(); l.Restock(); l.Rinse(); hand.Clear(); said = null; drift = default; served = null; int grain = what == 1 ? roast : one;
            var net = AtNet(); if (state is 1 or 6 or 7) Lay3(two, net.X, net.Z, f.Top); if (state == 2) Lay3(two, f.Middle.X - .02f, f.Middle.Y + .01f, f.Ground + .055f); if (state == 4) l.Carry(soft, net); if (state == 5) { Lay3(two, net.X - .055f, net.Z, f.Top); Lay3(three, net.X + .05f, net.Z, f.Top); }
            if (what == 7 || state == 9) { var in7 = Find(MeatLarder.Kind.Nobiru); in7.At = l.Pot + new Vector3(0, MeatLarder.Tall, 0); } if (what == 9 || state == 10) { var on7 = Find(MeatLarder.Kind.Cress); on7.At = new(d.Middle.X + .03f, d.Floor + .004f, d.Middle.Y); }
            Still(12); if (state is 3 or 11) { Spear3(scene.Spits[0], three); Drag(On(three), Screen(new(f.Middle.X, f.Top, f.Middle.Y + .10f)), 40, 10); Still(50); } if (what == 11) { Spear3(scene.Spits[1], one); }
            if (state == 7) { Look(AtNet()); } if (state == 9) { Look(l.Pot, .40f); } if (state == 10) { Look(new(d.Middle.X, d.Floor, d.Middle.Y)); } if (state == 11 && scene.Spits[0].Now == MeatSpit.Hold.Planted) { Look(scene.Spits[0].At); } if (state == 8) { armed = true; taken = tick; OverRock(); Still(60); }
            seatHint = lensHint = true; scene.Refresh(all: true); Draw(); var thing = what switch { 2 => Find(MeatLarder.Kind.Shiitake), 3 => Find(MeatLarder.Kind.Maitake), 4 => Find(MeatLarder.Kind.Nobiru), 5 => Find(MeatLarder.Kind.Cress), _ => null }; var rod7 = scene.Spits[1]; Vector3 Now3() => what switch { 0 or 1 => Mean(grain), 2 or 3 or 4 or 5 => thing!.At, 6 or 7 => l.Pot, 8 or 9 => new(d.Middle.X, d.Base, d.Middle.Y), 10 => rod7.Now == MeatSpit.Hold.Lying ? rod7.Point : rod7.At, 11 => rod7.Loaded ? rod7.At : default, _ => default };
            Vector2 a = what switch { 0 or 1 => On(grain), 2 or 3 or 4 or 5 => At9(thing!), 6 => Screen(l.Pot + new Vector3(0, .02f, MeatLarder.Inner)), 7 => Screen(l.Pot + new Vector3(0, .02f, MeatLarder.Inner)), 8 or 9 => Screen(new Vector3(d.Middle.X - .07f, d.Floor + .008f, d.Middle.Y + .07f)), 10 => Screen(rod7.Point - new Vector3(.17f, 0, 0)), 11 => rod7.Loaded ? On(one) : default, 12 => Knife9(), _ => Salt9() }, b = Screen(Goal(to));
            Vector2 At9(MeatLarder.Thing t) => Screen(t.At + new Vector3(0, t.High * .4f, 0)); Vector2 Knife9() { var k = Lying(); return (Screen(k.A) + Screen(k.B)) / 2; } Vector2 Salt9() { for (float y = .02f; y < .98f; y += .01f) for (float x = .02f; x < .98f; x += .006f) if (Jar(new(x, y)) == Season.Salt) return new(x + .006f, y + .01f); return default; }
            bool Seen(Vector2 p) => p is { X: > .01f and < .99f, Y: > .01f and < .99f }; if (!Seen(a) || !Seen(b)) { sums["画面の外"] = sums.GetValueOrDefault("画面の外") + 1; continue; }
            if (state == 6 && what > 0) { StartTurning(hand, two); Still(4); }
            set += clock5.Elapsed.TotalSeconds; clock5.Restart(); var start = Now3(); bool armed3 = armed; int grains = d.Lying(Season.Salt); float salty = l.Salt + l.Things.Sum(t => t.Salt); said = null; float farthest = 0; Vector3 Track() { var p = Now3(); farthest = Math.Max(farthest, Vector3.Distance(p, start)); return p; }
            To(PointerEventKind.Move, a); To(PointerEventKind.Down, a); Frame(); for (int n = 1; n <= 24; n++) { To(PointerEventKind.Move, Vector2.Lerp(a, b, n / 24f)); Frame(); } for (int n = 0; n < 8; n++) Frame(); Track(); To(PointerEventKind.Up, b); for (int n = 0; n < 110; n++) { Frame(); if (n % 20 == 0) Track(); }
            drawn5 += clock5.Elapsed.TotalSeconds; if (++done5 % 6 == 0) { Console.WriteLine($"     {done5}: new {born / done5:F2}, set {set / done5:F2}, drawn {drawn5 / done5:F2} s each"); File.WriteAllLines(Path.Combine(output!, "can.tsv"), rows); } var end = Track(); float moved = Vector2.Distance(new(end.X, end.Z), new(start.X, start.Z)); string words5 = said is { } told9 ? told9.Words : "", region = what is 6 or 7 ? Region3(end, true) : what is 8 or 9 ? d.AtSeat(end) ? "お客の席" : Vector2.Distance(new(end.X, end.Z), d.Home) < .02f ? "切り株" : Region3(end, true) : what is 10 or 11 ? $"{rod7.Now}" : what == 12 ? armed ? "手" : "岩" : what == 13 ? "" : Region3(end); if (served is not null) region = "お客の席";
            bool acted = what switch { 12 => armed != armed3, 13 => d.Lying(Season.Salt) > grains || l.Salt + l.Things.Sum(t => t.Salt) > salty, 10 => moved > .02f || rod7.Now != MeatSpit.Hold.Lying, _ => moved > .02f || served is not null }, there = what switch { 12 or 13 => acted, 11 => acted && (to is 4 or 5 or 6 ? rod7.Now == MeatSpit.Hold.Planted : region == goals[to] || !rod7.Loaded && to == 2 || to == 0 && rod7.Now == MeatSpit.Hold.Laid), 10 => acted, 6 or 7 => region == goals[to] || to is 4 or 5 or 6 && l.Hot, _ => region == goals[to] };
            string outcome = there ? "できた" : acted ? "近い所" : words5 != "" ? "理由を言った" : "無言"; if (outcome == "無言") { broken++; if (sums.GetValueOrDefault("無言") < 40) Shot($"no-{state}-{what}-{to}"); } sums[outcome] = sums.GetValueOrDefault(outcome) + 1; rows.Add($"{situations[state]}\t{things[what]}\t{goals[to]}\t{outcome}\t{region}\t{words5}\t{moved * 1000:F0}/{farthest * 1000:F0}");
        }
        File.WriteAllLines(Path.Combine(output!, "can.tsv"), rows); Say2($"{string.Join(", ", sums.Select(q => $"{q.Key} {q.Value}"))}; without a word {broken}", broken == 0); return all;
    }
    int cuts = volume.CutLinks; var clear = MeatKitchen.On ? new Vector2(.04f, .90f) : new Vector2(.06f, .30f); float yaw = scene.Yaw, pitch = scene.Pitch;
    {
        // The ground sticks to the finger, drifts on, and stops softly at its edge.
        float y9 = scene.Target.Y; var under9 = Level(clear, y9); var to9 = clear + new Vector2(.10f, .06f); To(PointerEventKind.Down, clear); Frame(); for (int n = 1; n <= 20; n++) { To(PointerEventKind.Move, Vector2.Lerp(clear, to9, n / 20f)); Frame(); } float slip9 = Vector3.Distance(under9, Level(to9, y9)); float x9 = scene.Target.X; To(PointerEventKind.Up, to9); Still(90); float on9 = x9 - scene.Target.X;
        Say2($"drawn over nothing the ground sticks to the finger: {slip9 * 1000:F1} mm; it drifts on {on9 * 1000:F0} mm and rests {drift == default}; the view is not turned {scene.Yaw == yaw && scene.Pitch == pitch}", slip9 < .004f && on9 is > .004f and < .20f && drift == default && scene.Yaw == yaw && scene.Pitch == pitch); Shot("1m-drawn");
        if (MeatKitchen.On) scene.Target = scene.Target with { X = Inside(new(-9, 0, 0)).X + .25f }; float past9 = 0; var bare9 = clear; for (int k = 0; k < 6; k++) { To(PointerEventKind.Move, bare9); To(PointerEventKind.Down, bare9); if (!hand.Looking) { To(PointerEventKind.Cancel, bare9); bare9 += new Vector2(.01f, .02f); continue; } for (int n = 1; n <= 20; n++) { To(PointerEventKind.Move, bare9 + new Vector2(.035f * n, 0)); Frame(); } past9 = Inside(scene.Target).X - scene.Target.X; To(PointerEventKind.Up, bare9 + new Vector2(.7f, 0)); Frame(); break; } Still(90); Say2($"at its edge it gives way {past9 * 1000:F0} mm and comes back {Vector3.Distance(scene.Target, Inside(scene.Target)) * 1000:F1} mm", past9 is > .01f and < .09f && Vector3.Distance(scene.Target, Inside(scene.Target)) < .001f); Shot("1m-edge");
        // Two fingers: what is between them stays there. The wheel does the same for the pointer.
        (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide; var a9 = clear; var b9 = clear + new Vector2(.08f, .04f); To(PointerEventKind.Down, a9, "0"); Frame(); To(PointerEventKind.Down, b9, "1"); var mid9 = Level((a9 + b9) / 2, y9); for (int n = 1; n <= 20; n++) { To(PointerEventKind.Move, a9 - new Vector2(.0010f * n, .0008f * n), "0"); To(PointerEventKind.Move, b9 + new Vector2(.0010f * n, .0008f * n), "1"); Frame(); } float held9 = Vector3.Distance(mid9, Level((a9 + b9) / 2, y9)); To(PointerEventKind.Up, a9, "0"); To(PointerEventKind.Move, b9 + new Vector2(.2f, 0), "1"); Frame(); float x8 = scene.Target.X; To(PointerEventKind.Up, b9, "1"); Still(20);
        Say2($"two fingers bring it nearer: {Wide.Distance:F2} to {scene.Distance:F2} m, what is between them stays within {held9 * 1000:F1} mm; the last finger draws nothing {scene.Target.X == x8}", scene.Distance < Wide.Distance * .75f && held9 < .012f && scene.Target.X == x8 && !hand.Looking);
        (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide; var p9 = new Vector2(.62f, .42f); var q9 = Level(p9, y9); Nearer(.6f, p9); Say2($"the wheel too: {scene.Distance:F2} m, under the pointer {Vector3.Distance(q9, Level(p9, y9)) * 1000:F1} mm off", scene.Distance < .8f && Vector3.Distance(q9, Level(p9, y9)) < .002f); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide;
        // What a thumb has to hit, on a screen as large as that of the phone: 130 by 73 mm.
        var full9 = new Vector2(16f / 9, 1); foreach (var t9 in scene.Larder!.Things.DistinctBy(t => t.What)) { var c9 = Screen(t9.At); int many9 = 0; for (int gx = -30; gx <= 30; gx++) for (int gz = -30; gz <= 30; gz++) { var g9 = c9 + new Vector2(gx / 130f, gz / 73f) * .5f; if (Choose(g9).Find == t9) many9++; } Console.WriteLine($"     {MeatLarder.Name(t9.What)}: {2 * t9.Wide / (2 * scene.Distance * MathF.Tan(MeatScene.Fov / 2)) * 73:F1} mm wide, taken within {MathF.Sqrt(many9 * .25f):F1} mm square"); }
    }
    Drag(On(one) - new Vector2(.12f, .02f), On(one) + new Vector2(.10f, .02f), 40); Say2("without the knife nothing is cut", volume.CutLinks == cuts); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide;
    // Takes a spoonful from its bowl and shakes it over the food, three times to and fro in a second.
    bool Dust9(Season s, Vector2 to, int hold, float wide = 0, string? shot = null)
    {
        var from = Screen(scene.Dish!.Heap2(s) + new Vector3(0, .012f, 0)); To(PointerEventKind.Move, from); To(PointerEventKind.Down, from); Frame(); bool taken = hand.Salting && season == s; for (int n = 1; n <= 24; n++) { To(PointerEventKind.Move, Vector2.Lerp(from, to, n / 24f)); Frame(); }
        for (int n = 0; n < hold + 14; n++) { To(PointerEventKind.Move, to + (wide > 0 ? new Vector2(MathF.Cos(n * .06f) * 9 / 16, MathF.Sin(n * .06f)) * wide : default) + new Vector2(.016f * MathF.Sin(n * .33f), 0)); Frame(); } if (shot is not null) Shot(shot); To(PointerEventKind.Up, to); Still(30); return taken && !hand.Salting;
    }
    bool Out9(Vector2 q) => q.X is < .12f or > .88f || q.Y is < .12f or > .84f;
    // To where it is not seen yet: the finger waits at the edge on that side, and goes on once it is well in the picture.
    void Carry9(Vector2 from, Func<Vector2> to) { To(PointerEventKind.Move, from); To(PointerEventKind.Down, from); Frame(); var at = from; for (int n = 0; n < 900 && Out9(to()); n++) { var q = to(); var edge = new Vector2(q.X < .12f ? .03f : q.X > .88f ? .97f : Math.Clamp(at.X, .1f, .9f), q.Y < .12f ? .03f : q.Y > .84f ? .97f : Math.Clamp(at.Y, .1f, .9f)); at += (edge - at) * .12f; To(PointerEventKind.Move, at); Frame(); } var start = at; for (int n = 1; n <= 30; n++) { at = Vector2.Lerp(start, to(), n / 30f); To(PointerEventKind.Move, at); Frame(); } Still(20); To(PointerEventKind.Up, to()); Still(120); }
    if (args.Contains("--season"))
    {
        var l9 = scene.Larder!; var d9 = scene.Dish!; Vector2 B9(float x) => new(x / 1920f, 975 / 1080f); Vector2 Mid(MeatLarder.Thing t) => Screen(t.At + new Vector3(0, t.High * .5f, 0)); var plate9 = new Vector3(d9.Middle.X, d9.Floor, d9.Middle.Y); var net9 = new Vector3(f.NetMiddle.X, f.Top, f.NetMiddle.Y); void Home9() { if (roasting is null) return; Tap(B9(110)); Still(110); }
        (double Build, double All) Cost() { var a = new List<double>(); var b = new List<double>(); for (int n = 0; n < 90; n++) { var t = System.Diagnostics.Stopwatch.StartNew(); d9.Strewing(MeatScene.Hash, scene.Heat); a.Add(t.Elapsed.TotalMilliseconds); t.Restart(); Draw(); b.Add(t.Elapsed.TotalMilliseconds); } return (a.Order().ElementAt(45), b.Order().ElementAt(45)); }
        // The two bowls stand beside the salt; a tap on one only tells what to do with it, and nothing stays in the hand.
        foreach (var (s9, at9) in new[] { (Season.Miso, d9.Miso), (Season.Sansho, d9.Sansho), (Season.Salt, d9.Heap) }) { var q9 = Screen(at9 + new Vector3(0, .012f, 0)); bool free9 = !AtRim(q9, Under(q9)) && Jar(q9) == s9; int buttons9 = FreeButtons().Count; Tap(q9); Still(3); Say2($"a tap on the {s9} says: {said?.Item2}; nothing in the hand {!hand.Salting}, no more buttons {FreeButtons().Count - buttons9}; nothing else is there {free9}", free9 && !hand.Salting && said?.Item2?.Contains(MeatPantry.Name(s9)) == true && FreeButtons().Count == buttons9); if (s9 == Season.Miso) Shot("s-bowls"); }
        // Nothing falls while the spoon is only held there, only let go, or only passes; nor from a hand that goes too far and comes back.
        foreach (var (kind9, says) in new[] { ("held", "振る"), ("let go", "振る"), ("too far", "振る") })
        {
            var a9 = Screen(d9.Heap + new Vector3(0, .012f, 0)); var b9 = On(two); int was9 = d9.OnMeat; To(PointerEventKind.Move, a9); To(PointerEventKind.Down, a9); Frame(); for (int n = 1; n <= 24; n++) { To(PointerEventKind.Move, Vector2.Lerp(a9, b9, n / 24f * (kind9 == "too far" ? 1.15f : 1))); Frame(); } if (kind9 == "too far") for (int n = 1; n <= 8; n++) { To(PointerEventKind.Move, Vector2.Lerp(a9, b9, 1.15f - .15f * n / 8)); Frame(); }
            for (int n = 0; n < (kind9 == "held" ? 90 : 0); n++) { To(PointerEventKind.Move, b9 + new Vector2(.0015f * MathF.Sin(n), 0)); Frame(); } if (kind9 == "held") Shot("s-held"); To(PointerEventKind.Up, b9); Still(3); Say2($"{kind9}: {d9.OnMeat - was9} grains; it says {said?.Item2}", d9.OnMeat == was9 && !hand.Salting && said?.Item2?.Contains(says) == true);
        }
        // Meat with miso on its upper side, and a lump without.
        float Skin(int g, bool dabbed) { int own = soft.PieceOf(g); var all9 = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == own).ToArray(); float top9 = all9.Max(i => soft.At(i).Y); return all9.Where(i => soft.At(i).Y > top9 - .008f && scene.Heat.Brown[i] > 0 && (dabbed ? scene.Heat.Glazed(i) > .9f : scene.Heat.Glazed(i) == 0)).Select(i => scene.Heat.Brown[i]).DefaultIfEmpty(0).Average(); }
        Drag(On(one), Screen(plate9 + new Vector3(-.03f, 0, 0)), 50, 15); Still(120); bool took9 = Dust9(Season.Miso, On(one), 90, .020f, "s-dab"); float dose9 = dosed; Look(plate9); Shot("s-spread"); int dabs9 = d9.Lying(Season.Miso); Say2($"miso is dabbed on: {dabs9} dabs, salt {dose9:F2} g on 100 g", took9 && dabs9 > 15 && dose9 is > .2f and < 2.5f); Home9();
        Dust9(Season.Salt, On(one), 12, 0, "s-salting"); Say2($"salt on top of it counts together: {dose9:F2} to {dosed:F2}", season == Season.Salt && dosed > dose9); Home9();
        Look(plate9); Carry9(On(one), () => Screen(net9 + new Vector3(-.035f, 0, 0))); Home9(); Still(60); Drag(On(two), Screen(net9 + new Vector3(.045f, 0, 0)), 60, 20); Still(90); Tap(On(one)); Tap(On(two)); Still(60); bool both9 = f.OnNet(Mean(one)) && f.OnNet(Mean(two)); Still(60 * 24); Tap(On(one)); Tap(On(two)); Still(90); float with9 = Skin(one, true), bare9 = Skin(one, false); Look(net9); Shot("s-grilled"); Say2($"both on the grate {both9}; after 25 s the same side is brown {with9:F2} where the miso is, {bare9:F2} beside it, nearer to its edge", both9 && bare9 > .2f && with9 > .2f); /* how much sooner it browns is measured by itself: see HeatChecks */ Home9();
        // On the plate sansho goes over it; nothing of it fades there.
        Drag(On(one), Screen(plate9 + new Vector3(-.02f, 0, 0)), 60, 20); Still(120); Dust9(Season.Sansho, On(one), 45, .015f); Look(plate9); Shot("s-sansho"); d9.Hidden = true; var before9 = Cost(); d9.Hidden = false; var after9 = Cost(); d9.Hidden = true; var again9 = Cost(); d9.Hidden = false; Console.WriteLine($"     one picture of the plate: {before9.All:F2} and {again9.All:F2} ms bare, {after9.All:F2} ms with {d9.Lying(Season.Miso)} dabs and {d9.Lying(Season.Sansho)} flecks; shaping them {after9.Build:F2} ms"); float scent9 = dosed; Say2($"sansho: {d9.Lying(Season.Sansho)} flecks, {scent9:F2} g on 100 g", season == Season.Sansho && scent9 is > MeatPantry.Scent and < MeatPantry.Numb); Home9();
        Present(false); var dish9 = served!.Value; Console.WriteLine($"     {dish9.Title}: {string.Join(" / ", dish9.Lines)}"); Say2($"named after both: {dish9.Title}, {dish9.Stars} stars", dish9.Title.Contains("味噌焼き") && dish9.Title.Contains("山椒") && dish9.Of is { Miso: true, Sansho: true }); Still(100); Shot("s-dish"); HandOver(); Still(80); Shot("s-review"); Console.WriteLine($"     {served?.Reply}"); Tap(B9(1690)); Still(80);
        // Too much of it, and what the fire does to it.
        var m9 = l9.Things.Where(t => t.What == MeatLarder.Kind.Shiitake).ToArray(); Dust9(Season.Sansho, Mid(m9[0]), 60); float much9 = m9[0].Sansho / 25 * 100; int on9 = d9.Lying(Season.Sansho); Dust9(Season.Miso, Mid(m9[0]), 40); Shot("s-mushroom"); Say2($"on a mushroom {on9} flecks, {much9:F2} g on 100 g, and {m9[0].Miso:F1} g of miso", on9 > 0 && much9 > 0 && m9[0].Miso > .3f); Home9(); foreach (int g9 in new[] { one, two, three }) if (f.OnNet(Mean(g9))) { Drag(On(g9), Screen(new(-.10f, scene.BoardTop, .02f)), 40, 10); Still(120); } /* the grate is bare, so both lie as hot */ 
        for (int n = 0; n < 2; n++) { Drag(Mid(m9[n]), Screen(net9 + new Vector3(.02f + n * .06f, 0, .035f)), 50, 10); Still(60); } Still(60 * 26); Shot("s-mushrooms"); Say2($"over the fire the scent fades, {much9:F2} to {m9[0].Sansho / 25 * 100:F2}; brown with miso {m9[0].Brown:F2}, without {m9[1].Brown:F2}", m9[0].Sansho / 25 * 100 < much9 * .6f && m9[0].Brown > m9[1].Brown * 1.2f);
        // In the pot the miso leaves the mushroom and makes a soup.
        for (int n = 0; n < 3; n++) { Drag(Mid(m9[n]), Screen(l9.Pot + new Vector3((n - 1) * .03f, MeatLarder.Tall, 0)), 50, 10); Still(60); } Still(60); Say2($"washed off in the pot: {m9[0].Miso:F2} left on it, {l9.Miso:F2} g in the water", m9[0].Miso == 0 && l9.Miso > 0); Drag(Screen(l9.Pot + new Vector3(0, .06f, 0)), Screen(net9), 60, 60); Still(200); Look(l9.Pot); Still(60 * 34); Shot("s-plain"); Home9(); Dust9(Season.Miso, Screen(l9.Pot with { Y = l9.Surface }), 60, .012f); Look(l9.Pot); Shot("s-half"); Home9(); Dust9(Season.Miso, Screen(l9.Pot with { Y = l9.Surface }), 70, .012f); Look(l9.Pot); Shot("s-soup"); Say2($"stirred in: {l9.Miso:F0} g of miso, salt {l9.Seasoned:F2}, gauge {dosed:F2}", l9.Seasoned is > Taste.Bland and < Taste.Salty && dosed > 0); Home9();
        Present(true); Console.WriteLine($"     {served?.Title}: {string.Join(" / ", served?.Lines ?? [])}"); Say2($"a soup: {served?.Title}, {served?.Stars} stars", served is { Title: "きのこの味噌汁", Of.Miso: true }); Still(90); Shot("s-soupdish"); HandOver(); Still(60); Tap(B9(1690)); Still(80); Say2($"the next pot is clean: {l9.Miso + l9.Sansho + l9.Salt:F1}", l9.Miso + l9.Sansho + l9.Salt == 0);
        File.WriteAllText(Path.Combine(output!, "report.txt"), report.ToString()); return all;
    }
    if (args.Contains("--box"))
    {
        // The box, the fish and the flat stone. In parts, each from a new kitchen, so that they can run side by side.
        string part = args[Array.IndexOf(args, "--box") + 1]; var l = scene.Larder!; var d = scene.Dish!; const MeatLarder.Kind Trout = MeatLarder.Kind.Yamame, Onion = MeatLarder.Kind.Onion;
        void At7(int n) { var to = MeatKitchen.Places[n]; glide = null; drift = default; (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (to.Yaw, to.Pitch, to.Distance, to.Target); Still(4); } void Near7(Vector3 at, float far, float pitch = .55f) { glide = null; drift = default; (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (.15f, pitch, far, at); Still(3); }
        Vector2 Mid7(MeatLarder.Thing t) => Screen(t.At + new Vector3(0, t.High * .5f, 0)); void Settle(int most, Func<bool> ok) { for (int n = 0; n < most && !(ok() && n > 20); n++) Frame(); }
        void Open7() { MeatKitchen.Opened = true; Still(60); } MeatLarder.Thing First7(MeatLarder.Kind k) => l.Things.First(t => t.What == k); void Lay7(MeatLarder.Thing t, Vector3 to, float yaw = 0) { t.At = to; t.Yaw = yaw; t.Below = float.NegativeInfinity; }
        int Stage7(MeatLarder.Thing t) => t.Brown > 1.1f ? 3 : t.Cooked >= .9f && t.Brown0 >= .30f && t.Brown1 >= .30f ? 2 : 0; var stone7 = new Vector3(MeatKitchen.Hearth.X, f.SlabTop, MeatKitchen.Hearth.Y);
        bool OnStone7(MeatLarder.Thing t) => f.OnSlab(t.At) && MathF.Abs(t.At.Y - f.SlabTop) < .004f; void Pic7(MeatLarder.Thing t, string name, float far = .30f) { var was = (scene.Yaw, scene.Pitch, scene.Distance, scene.Target); Near7(t.At, far, .75f); Shot(name); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = was; }
        if (part == "crate")
        {
            MeatKitchen.Opened = false; MeatKitchen.Lid = 0; At7(1); Shot("b-shut"); var trout = First7(Trout); said = null; int things = l.Things.Count; Drag(Mid7(trout), Screen(new(-.20f, scene.BoardTop, .05f)), 30); bool opened = MeatKitchen.Opened && trout.At.X < -.4f; Still(20); Shot("b-opening"); Still(60); Shot("b-open"); Say2($"the first touch only opens the box {opened}", opened);
            Near7(new(MeatKitchen.StrawAt.X, f.Ground + .04f, MeatKitchen.StrawAt.Y), .42f, .85f); Shot("b-inside"); At7(1); said = null; Tap(Screen(new(MeatKitchen.Box.X - .10f, f.Ground + .09f, 0))); { var ribs7 = Choose(Screen(new(MeatKitchen.Box.X - .10f, f.Ground + .09f, 0))); Say2($"a press on the ribs takes them: {Named(ribs7)}", ribs7.What == Got.Meat && Named(ribs7) == "毛皮付きの鹿肉"); }
            Vector3 rock = new(-.12f, scene.BoardTop, .09f); Drag(Mid7(trout), Screen(rock), 60, 20); Settle(120, () => trout.At.Y - scene.BoardTop < .01f); bool out1 = trout.At.Y - scene.BoardTop < .006f && MathF.Abs(trout.At.X) < .28f; Shot("b-out"); Pic7(trout, "b-trout", .32f); Tap(Mid7(trout)); Still(40); Pic7(trout, "b-trout-over", .32f); Say2($"the fish is drawn out to the rock: {trout.At}, turned over {trout.Over}", out1 && trout.Over);
            var greens = First7(Onion); Drag(Mid7(greens), Screen(new(.10f, scene.BoardTop, .12f)), 60, 20); Settle(120, () => greens.At.Y - scene.BoardTop < .01f); bool out2 = greens.At.Y - scene.BoardTop < .006f; Pic7(greens, "b-greens", .32f); At7(1); Drag(Mid7(greens), Screen(new(MeatKitchen.StrawAt.X, f.Ground + .05f, MeatKitchen.StrawAt.Y)), 60, 20); Settle(160, () => l.InCrate(greens)); Shot("b-back"); Say2($"the greens out {out2}, and back into the box {l.InCrate(greens)}, {greens.At}", out2 && l.InCrate(greens));
            At7(2); helping = true; Still(3); Shot("b-menu"); var ask = FreeButtons().First(b => b.Text == "もう一箱たのむ"); Tap(new((ask.At.X + 60) / 1920f, (ask.At.Y + 30) / 1080f)); Still(150); Shot("b-second"); int fish = l.Things.Count(t => t.What == Trout), green = l.Things.Count(t => t.What == Onion); Say2($"another box: shut {!MeatKitchen.Opened}, now {fish} fish and {green} bundles, one looks at place {MeatKitchen.Here(scene.Target.X)}", !MeatKitchen.Opened && fish is 2 or 3 && green == 1 && MeatKitchen.Here(scene.Target.X) == 1);
            var made = new List<string>(); for (int n = 0; n < 9; n++) { NewBox(); made.Add(string.Join("+", l.Things.Where(l.InCrate).GroupBy(t => t.What).Select(g => MeatLarder.Name(g.Key) + g.Count()))); if (n < 4) { MeatKitchen.Opened = true; Still(60); Near7(new(MeatKitchen.StrawAt.X, f.Ground + .04f, MeatKitchen.StrawAt.Y), .42f, .85f); Shot("b-box" + n); foreach (var t in l.Things.Where(l.InCrate).ToArray()) l.Things.Remove(t); } } Say2($"nine more boxes: {string.Join(" / ", made)}, {l.Things.Count} things", made.Distinct().Count() >= 4 && l.Things.Count <= MeatLarder.Most && made.All(m => m.Contains("ヤマメ")));
        }
        if (part == "stone")
        {
            Open7(); var trout = First7(Trout); Lay7(trout, new(1.02f, f.Ground + .001f, .30f)); var cap = First7(MeatLarder.Kind.Shiitake); Lay7(cap, new(.90f, f.Ground + .001f, .33f)); At7(3); Still(30); Drag(Mid7(trout), Screen(stone7), 50, 20); Shot("s-carry"); Settle(120, () => OnStone7(trout)); bool laid1 = OnStone7(trout); Drag(Mid7(cap), Screen(stone7 + new Vector3(.03f, 0, .05f)), 50, 20); Settle(120, () => OnStone7(cap)); bool laid2 = OnStone7(cap); Shot("s-laid"); Say2($"fish on the stone {laid1} {trout.At}, mushroom {laid2} {cap.At}", laid1 && laid2);
            int full = 0; float one7 = 0; for (; full < 60 * 60 && !trout.Turn; full++) { Frame(); if (full == 600) Shot("s-10s"); } one7 = full / 60f; Pic7(trout, "s-turn-card"); Shot("s-turn-place"); Say2($"after {one7:F1} s its lower side is done: {trout.Done0:F2} {trout.Brown0:F2}, the other {trout.Done1:F2} {trout.Brown1:F2}; the card says {string.Join(" / ", Cards().Select(c => c.State + " " + c.Line))}", trout.Turn && one7 is > 12 and < 45 && Cards().Any(c => (c.State + c.Line).Contains("裏返しどき")));
            Tap(Mid7(trout)); Still(40); Pic7(trout, "s-over");  int second = 0; for (; second < 60 * 60 && Stage7(trout) < 2; second++) Frame(); Pic7(trout, "s-done"); Shot("s-done-place"); Say2($"after {second / 60f:F1} s more it is right to eat: {trout.Cooked:F2}, browned {trout.Brown0:F2} {trout.Brown1:F2}, {trout.Feel}", Stage7(trout) == 2 && second < 60 * 45);
            for (int n = 0; n < 60 * 45; n++) Frame(); Pic7(trout, "s-burnt"); Say2($"forgotten 45 s: browned {trout.Brown:F2}, burnt {trout.Burnt}", trout.Burnt);
        }
        if (part == "meat")
        {
            int slab7 = one; soft.Put(soft.PieceOf(slab7), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), new(.95f, .33f), f.Ground + .001f); At7(3); Still(30); var from = Mean(slab7); Drag(Screen(from), Screen(stone7 + new Vector3(-.05f, 0, 0)), 60, 20); Settle(240, () => held is null); Still(60); var lies7 = Mean(slab7); bool on7 = f.OnSlab(lies7) && lies7.Y > f.SlabTop; Shot("m-laid"); Say2($"meat on the stone {on7} {lies7}, stone {f.SlabTop:F3}", on7);
            At7(1); Still(60 * 10); Shot("m-away"); var edge7 = Cards(); Say2($"from the box: {string.Join(" / ", edge7.Select(c => c.State + " " + c.Line))}", edge7.Any(c => (c.State + c.Line).Contains('›'))); At7(3); Still(60 * 10); int browned = 0, many = 0; float hot = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slab7)) { many++; if (scene.Heat.Brown[i] > .25f) browned++; hot = Math.Max(hot, scene.Heat.Temperature[i]); } Tap(Screen(Mean(slab7))); Settle(300, () => held is null); Still(90); Near7(Mean(slab7), .32f, .75f); Shot("m-turned"); lies7 = Mean(slab7); Say2($"20 s on it: {browned} of {many} grains browned, {hot:F0} degrees, juice heard; turned it lies at {lies7}", browned > many / 60 && f.OnSlab(lies7));
        }
        if (part == "pot")
        {
            Open7(); var trout = First7(Trout); var greens = First7(Onion); At7(2); Lay7(trout, new(.02f, scene.BoardTop + .001f, .14f)); Still(10); Drag(Mid7(trout), Screen(l.Pot + new Vector3(0, MeatLarder.Tall, 0)), 60, 20); Settle(120, () => l.Inside(trout)); Still(40); bool in7 = l.Inside(trout); At7(2); Pic7(trout, "k-fish-pot", .34f); Lay7(greens, l.Pot + new Vector3(0, .08f, .01f)); Still(40); Say2($"a fish let go over the pot is in it {in7}, greens {l.Inside(greens)}", in7 && l.Inside(greens));
            Vector2 Rim7() => Screen(l.Pot + new Vector3(0, .05f, MeatLarder.Inner)); /* carried past the edge of the picture */ To(PointerEventKind.Move, Rim7()); To(PointerEventKind.Down, Rim7()); Frame(); for (int n = 0; n < 500; n++) { var aim = Screen(stone7); bool seen7 = aim.X is > .14f and < .86f; To(PointerEventKind.Move, seen7 ? aim : new(.95f, .6f)); Frame(); if (seen7 && n > 60 && glide is null && MathF.Abs(aim.X - Screen(stone7).X) < 1e-4f && drift == default) break; } for (int n = 0; n < 20; n++) { To(PointerEventKind.Move, Screen(stone7)); Frame(); } Shot("k-over"); To(PointerEventKind.Up, Screen(stone7)); Settle(200, () => !l.PotHeld && settling is null); Still(30); Say2($"the pot stands on the stone {l.OnStone}, {l.Pot}, hot {l.Hot}, fish still in it {l.Inside(trout)}", l.OnStone && l.Hot && l.Inside(trout)); At7(3); Shot("k-stone");
            int boil = 0; for (; boil < 60 * 90 && l.Temperature < 95; boil++) Frame(); int done = 0; for (; done < 60 * 60 && trout.Cooked < .9f; done++) Frame(); Pic7(trout, "k-boiled", .34f); Shot("k-place"); Say2($"it boils after {boil / 60f:F0} s, the fish is done {done / 60f:F0} s later, broth {l.Flavour:F2}; {string.Join(" / ", Cards().Select(c => c.State + " " + c.Line))}", l.Temperature >= 95 && trout.Cooked >= .9f && l.Flavour > .3f); Present(true); Say2($"called {served!.Value.Title}: {string.Join("、", served.Value.Lines)}", served.Value.Title == "ヤマメと野草の鍋"); Still(60); Shot("k-named");
        }
        if (part == "stick")
        {
            Open7(); var trout = First7(Trout); At7(2); Lay7(trout, new(.02f, scene.BoardTop + .001f, .15f), .1f); Still(10); var rod = scene.Spits[0]; Drag(Screen((rod.Ends.A + rod.Ends.B) / 2), Mid7(trout), 60, 30); Shot("t-aim"); Say2($"over the fish: {hand.Staking}", true); int run = 0; for (; run < 200 && trout.Spit is null; run++) { Frame(); if (run is 20 or 50 or 65) Pic7(trout, "t-in" + run, .40f); } Still(40); Pic7(trout, "t-on", .40f); Say2($"the stick is through the fish {trout.Spit == rod} after {run / 60f:F1} s, {rod.Now}", trout.Spit == rod && rod.Now == MeatSpit.Hold.Laid);
            var at7 = Mid7(trout); At7(2); at7 = Screen(rod.At); Drag(at7, Screen(new(f.Middle.X - .02f, f.Ground, f.Middle.Y + .13f)), 60, 30); Settle(300, () => rod.Now == MeatSpit.Hold.Planted); Still(60); Shot("t-fire"); Near7(rod.At, .45f, .30f); Shot("t-fire-near"); At7(2); Say2($"it stands at the fire {rod.Now}, heat {trout.Heat:F2}, up {rod.Along.Y:F2}, fish {rod.At}", rod.Now == MeatSpit.Hold.Planted && trout.Heat > .1f);
            int side = 0; for (; side < 60 * 80 && !trout.Turn; side++) Frame(); Near7(rod.At, .40f, .30f); Shot("t-turn"); At7(2); Say2($"one side is done after {side / 60f:F0} s: {trout.Done0:F2} {trout.Done1:F2}, {trout.Brown0:F2} {trout.Brown1:F2}; {string.Join(" / ", Cards().Select(c => c.State + " " + c.Line))}", trout.Turn && side < 60 * 60); bool faced = trout.Faces; Tap(Screen(rod.At)); Still(120); bool turned = trout.Faces != faced; int other = 0; for (; other < 60 * 80 && Stage7(trout) < 2; other++) Frame(); Near7(rod.At, .40f, .30f); Shot("t-done"); At7(2); Say2($"pressed, it turned {turned}; right to eat after {other / 60f:F0} s more: {trout.Cooked:F2}, {trout.Brown0:F2} {trout.Brown1:F2}", turned && Stage7(trout) == 2);
            Drag(Screen(rod.At), Screen(new(d.Middle.X, d.Floor, d.Middle.Y)), 60, 30); Settle(300, () => trout.Spit is null && OnDish(trout) && rod.Now == MeatSpit.Hold.Lying); Still(30); Shot("t-plate"); Pic7(trout, "t-plate-near", .34f); Say2($"on the plate {OnDish(trout)} {trout.At}, the stick {rod.Now}", OnDish(trout) && trout.Spit is null && rod.Now == MeatSpit.Hold.Lying);
            season = Season.Salt; var salted = Mid7(trout); To(PointerEventKind.Move, Screen(d.Heap)); To(PointerEventKind.Down, Screen(d.Heap)); Frame(); for (int n = 0; n < 40; n++) { To(PointerEventKind.Move, Vector2.Lerp(Screen(d.Heap), salted, n / 39f)); Frame(); } for (int n = 0; n < 90 && trout.Salted / MeatLarder.Base(trout) * 100 < .8f; n++) { To(PointerEventKind.Move, salted + new Vector2(.03f * MathF.Sin(n * .6f), 0)); Frame(); } To(PointerEventKind.Up, salted); Still(60); float dose = trout.Salted / MeatLarder.Base(trout) * 100; Pic7(trout, "t-salted", .34f); Present(false); Say2($"salted {dose:F2} %: {served!.Value.Title}, {served.Value.Stars} stars, {string.Join("、", served.Value.Lines)}", served.Value.Title.StartsWith("ヤマメの塩焼き") && served.Value.Stars == 3); Still(60); Shot("t-named"); HandOver(); Still(20); Say2($"the guest: {served!.Value.Reply.Replace("\n", " ")}", served.Value.Reply.Contains("ヤマメ")); Still(200); Shot("t-review"); NextGuest(); Still(30); Say2($"the fish is eaten {!l.Things.Contains(trout)}", !l.Things.Contains(trout));
            // The other way round: the fish is let go on the stick. Then on the grate, and cut.
            NewBox(); Open7(); trout = First7(Trout); At7(2); Lay7(trout, new(.05f, scene.BoardTop + .001f, .15f)); Still(10); Drag(Mid7(trout), Screen((rod.Ends.A + rod.Ends.B) / 2), 60, 30); for (run = 0; run < 260 && trout.Spit is null; run++) Frame(); Still(30); Shot("t-other"); Say2($"a fish let go on the stick is on it {trout.Spit == rod}", trout.Spit == rod); Drag(Screen(rod.At), Screen(l.Pot + new Vector3(0, MeatLarder.Tall, 0)), 60, 30); Settle(300, () => trout.Spit is null && l.Inside(trout)); Still(60); Say2($"let go over the pot it comes off into it {l.Inside(trout)}; {rod.Now}, on it {trout.Spit is not null}, {trout.At}, pot {l.Pot}, {said?.Item2}", l.Inside(trout) && trout.Spit is null);
        }
        if (part == "net")
        {
            Open7(); var trout = First7(Trout); At7(2); Lay7(trout, new(.02f, scene.BoardTop + .001f, .15f), .9f); Still(10); Drag(Mid7(trout), Screen(new(f.NetMiddle.X, f.Top, f.NetMiddle.Y)), 60, 30); Settle(200, () => f.OnNet(trout.At) && trout.At.Y - f.Top < .004f); bool on7 = f.OnNet(trout.At) && trout.At.Y - f.Top < .004f; Shot("n-laid"); int side = 0; for (; side < 60 * 60 && !trout.Turn; side++) Frame(); Tap(Mid7(trout)); int other = 0; for (; other < 60 * 60 && Stage7(trout) < 2; other++) Frame(); Pic7(trout, "n-done"); Shot("n-place"); Say2($"on the grate {on7}, first side {side / 60f:F0} s, second {other / 60f:F0} s, {trout.Brown0:F2} {trout.Brown1:F2}", on7 && Stage7(trout) == 2);
            Drag(Mid7(trout), Screen(new(-.02f, scene.BoardTop, .12f)), 60, 20); Settle(120, () => trout.At.Y - scene.BoardTop < .01f); int before7 = l.Things.Count; Near7(new(trout.At.X, scene.BoardTop, trout.At.Z), .45f, .8f); OverRock(); armed = true; taken = tick; Still(140); var mid = Mid7(trout); Shot("n-knife"); Drag(mid + new Vector2(.002f, -.050f), mid + new Vector2(.002f, .070f), 30, 4); Still(120); armed = false; Still(10); Shot("n-cut"); int after = l.Things.Count; Say2($"cut with the knife: {before7} things, then {after}", after == before7 + 1); var halves = l.Things.Where(t => t.What == Trout && t.Cuts.Count > 0).ToArray(); if (halves.Length > 0) { Drag(Mid7(halves[0]), Screen(new(d.Middle.X, d.Floor, d.Middle.Y)), 60, 20); Settle(120, () => OnDish(halves[0])); Shot("n-half"); Say2($"one half on the plate {OnDish(halves[0])}", OnDish(halves[0])); }
        }
        File.WriteAllText(Path.Combine(output!, "report.txt"), report.ToString()); return all;
    }
    if (args.Contains("--places"))
    {
        // Five places side by side: the labels at the edges, carrying from one to another, and what goes on while one is away.
        var l = scene.Larder!; var d = scene.Dish!; void Settle(int most, Func<bool> ok) { for (int n = 0; n < most && !(ok() && n > 20); n++) Frame(); }
        Vector2 Label(bool right) { var b = FreeButtons().First(b => right ? b.Text.EndsWith(" ›") : b.Text.StartsWith("‹ ")); return new((b.At.X + b.At.Width / 2) / 1920f, (b.At.Y + b.At.Height / 2) / 1080f); }
        void At5(int n) { var to = MeatKitchen.Places[n]; glide = null; drift = default; (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (to.Yaw, to.Pitch, to.Distance, to.Target); Still(4); }
        // The finger carries to a place that is out of sight: to the edge, wait there, then to the thing.
        int Haul(Vector2 from, Func<Vector2> to, string name)
        {
            To(PointerEventKind.Move, from); To(PointerEventKind.Down, from); Frame(); int began = tick; var now = from; void Go(Vector2 aim, float quick) { var by = (aim - now) * new Vector2(16f / 9, 1); float far = by.Length(); now = far <= quick ? aim : now + (aim - now) * (quick / far); To(PointerEventKind.Move, now); Frame(); }
            for (int n = 0; n < 900; n++) { var aim = to(); bool seen = aim.X is > .14f and < .86f && aim.Y is > .08f and < .92f; if (n == 90) Shot(name + "-way"); if (!seen) Go(new(aim.X < .14f ? .05f : aim.X > .86f ? .95f : now.X, Math.Clamp(aim.Y, .25f, .8f)), .030f); else { Go(aim, .030f); if (Vector2.Distance(now, aim) < .004f) break; } }
            for (int n = 0; n < 8; n++) { now = to(); To(PointerEventKind.Move, now); Frame(); } To(PointerEventKind.Up, now); Console.WriteLine($"     {name}: let go at ({now.X:F2}, {now.Y:F2}), {said?.Item2 ?? "-"}, seat {ToSeat(now)}, leaning {leaning is not null}, plate {hand.Plate} {d.Held}, view {scene.Target.X:F2} {scene.Distance:F2}"); return tick - began;
        }
        At5(2); var names5 = new List<string>(); float quick5 = 0, jerk5 = 0; int longest5 = 0; bool there5 = true;
        foreach (bool right in new[] { true, true, false, false, false, false, true, true })
        {
            int from5 = MeatKitchen.Here(scene.Target.X); Tap(Label(right)); int began5 = tick; var was5 = scene.Target; float last5 = 0; while (glide is not null && tick - began5 < 400) { Frame(); float step5 = Vector3.Distance(scene.Target, was5); quick5 = Math.Max(quick5, step5 * 60); jerk5 = Math.Max(jerk5, MathF.Abs(step5 - last5) * 3600); (was5, last5) = (scene.Target, step5); }
            Still(6); longest5 = Math.Max(longest5, tick - began5); int now5 = MeatKitchen.Here(scene.Target.X); there5 &= now5 == from5 + (right ? 1 : -1) && Vector3.Distance(scene.Target, MeatKitchen.Places[now5].Target) < .002f; names5.Add(MeatKitchen.Places[now5].Name);
        }
        Say2($"the labels lead along: {string.Join(", ", names5)}; at most {longest5 / 60f:F2} s and {quick5:F2} m/s, {quick5 / 1.15f:F2} pictures a second", there5 && longest5 < 130 && quick5 < 1.3f);
        foreach (int end5 in new[] { 0, 4 }) { At5(end5); Say2($"at {MeatKitchen.Places[end5].Name} there is one label: {string.Join(" ", FreeButtons().Where(b => b.Text.Contains('‹') || b.Text.Contains('›')).Select(b => b.Text))}", FreeButtons().Count(b => b.Text.Contains('‹') || b.Text.Contains('›')) == 1); }
        // Drawn with the finger from one end to the other.
        At5(0); int strokes5 = 0; for (; strokes5 < 20 && scene.Target.X < 1.55f; strokes5++) { var a5 = new Vector2(.80f, .93f); if (Under(a5).Kind != What.Nothing) a5.Y = .97f; To(PointerEventKind.Move, a5); To(PointerEventKind.Down, a5); if (!hand.Looking) { To(PointerEventKind.Cancel, a5); a5 = new(.62f, .97f); To(PointerEventKind.Down, a5); } Frame(); for (int n = 1; n <= 14; n++) { To(PointerEventKind.Move, a5 - new Vector2(.045f * n, 0)); Frame(); } To(PointerEventKind.Up, a5 - new Vector2(.63f, 0)); Still(14); } Say2($"drawn with the finger from the tree to the guest: {strokes5} strokes", strokes5 <= 7);
        // What cannot be used yet says so and takes nothing; the box opens.
        MeatKitchen.Opened = false; MeatKitchen.Lid = 0; At5(1); Tap(Screen(new(-.575f, f.Ground + .12f, 0))); Still(50); Say2($"a press at the box opens it {MeatKitchen.Opened}, {MeatKitchen.Lid:F1}", MeatKitchen.Lid == 1 && held is null);
        foreach (var (n5, at5) in new[] { (3, new Vector3(1.02f, f.Ground + .10f, .02f)), (0, new Vector3(-1.05f, f.Ground + .20f, .03f)) }) { At5(n5); said = null; Tap(Screen(at5)); Still(6); Say2($"a press at {MeatKitchen.Places[n5].Name}: {said?.Item2 ?? "-"}", said is not null && held is null && Vector3.Distance(scene.Target, MeatKitchen.Places[n5].Target) < .02f); }
        // Food goes the whole way and is let go everywhere on it.
        At5(2); var m5 = l.Things.First(t => t.What == MeatLarder.Kind.Shiitake); int fell5 = 0; Vector3 side5 = new(MeatKitchen.Side.X, f.Ground + MeatKitchen.SideHigh, MeatKitchen.Side.Y);
        int go5 = Haul(Mid5(m5), () => Screen(side5), "p-mushroom"); Settle(120, () => MathF.Abs(m5.At.Y - side5.Y) < .01f); bool on5 = MeatKitchen.OnSide(new(m5.At.X, m5.At.Z)) && MathF.Abs(m5.At.Y - side5.Y) < .01f; Shot("p-side"); if (!on5) fell5++; Vector2 Mid5(MeatLarder.Thing t) => Screen(t.At + new Vector3(0, t.High * .5f, 0));
        int back5 = Haul(Mid5(m5), () => Screen(new(-.10f, scene.BoardTop, .15f)), "p-back"); Settle(120, () => m5.At.Y - scene.BoardTop < .01f); bool rock5 = MathF.Abs(m5.At.X + .10f) < .05f && MathF.Abs(m5.At.Y - scene.BoardTop) < .01f; Say2($"a mushroom from the leaves to the bare stump {go5 / 60f:F1} s, lies there {on5}; back to the rock {back5 / 60f:F1} s, lies there {rock5}", on5 && rock5 && go5 < 420 && back5 < 420);
        int one5 = one; At5(2); go5 = Haul(On(one5), () => Screen(side5), "p-meat"); Settle(240, () => held is null); Still(60); var lies5 = Mean(one5); on5 = MeatKitchen.OnSide(new(lies5.X, lies5.Z)) && lies5.Y > side5.Y; back5 = Haul(Screen(lies5), () => Screen(new(-.05f, scene.BoardTop, .05f)), "p-meat-back"); Settle(240, () => held is null); Still(60); lies5 = Mean(one5); rock5 = MathF.Abs(lies5.X + .05f) < .06f && lies5.Y > scene.BoardTop; Say2($"a piece of meat to the stump {go5 / 60f:F1} s, lies there {on5}; back to the rock {back5 / 60f:F1} s, lies there {rock5}", on5 && rock5);
        // Let go over what stands there, it comes to lie beside it.
        int in5 = 0; foreach (var (n5, at5) in new[] { (1, new Vector3(-.60f, f.Ground, 0)), (3, new Vector3(1.02f, f.Ground, .02f)), (3, new Vector3(1.0f, f.Ground, -.30f)), (0, new Vector3(-1.10f, f.Ground, 0)) }) { Haul(Mid5(m5), () => Screen(at5), "p-over" + n5); Still(90); var p5 = new Vector2(m5.At.X, m5.At.Z); var seen5 = Mid5(m5); bool clear5 = (!MeatKitchen.Blocked(p5, 0) || f.OnSlab(m5.At) && MathF.Abs(m5.At.Y - f.SlabTop) < .01f || l.InCrate(m5)) && seen5.X is > 0 and < 1 && seen5.Y is > 0 and < 1 && !m5.Held; if (!clear5) in5++; Say2($"let go over {MeatKitchen.Places[n5].Name} a mushroom lies {(f.OnSlab(m5.At) ? "on the stone" : l.InCrate(m5) ? "in the box" : "beside it")} at ({p5.X:F2}, {p5.Y:F2}), in the picture at ({seen5.X:F2}, {seen5.Y:F2})", clear5); }
        // The grate goes on while one is at the guest's place, and says so at the edge.
        void New5() { NewCamp(); hand.Clear(); l = scene.Larder!; d = scene.Dish!; f = scene.Fire!; At5(2); }
        float[] Cook5(bool away) { New5(); var t = l.Things.First(q => q.What == MeatLarder.Kind.Shiitake); t.At = new(f.NetMiddle.X + .03f, f.Top + .002f, f.NetMiddle.Y); soft.Put(soft.PieceOf(one), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), new(f.NetMiddle.X - .03f, f.NetMiddle.Y), f.Top + .001f); Still(30); Console.WriteLine($"     at {t.At}, net {f.NetMiddle} {f.Top}, heat {t.Heat}, strength {f.Strength}, meat {Mean(one)}"); Shot("p-cook"); if (away) At5(4); Still(60 * 12); if (away) { var c5 = Cards().Where(c => c.State.StartsWith("‹ ")).ToArray(); Shot("p-away"); Say2($"from the guest's place the fire speaks at the edge: {string.Join(" / ", c5.Select(c => c.State + " " + c.Line))}", c5.Length >= 2); } return [t.Cooked, t.Brown, scene.Heat.Temperature[one]]; }
        var near5 = Cook5(false); var away5 = Cook5(true); Say2($"12 s on the grate, looked at: {string.Join(" ", near5.Select(v => v.ToString("F3")))}; from the guest's place: {string.Join(" ", away5.Select(v => v.ToString("F3")))}", near5.Zip(away5, (a, b) => MathF.Abs(a - b)).Max() < .02f * Math.Max(1, near5[2] / 10));
        // The plate with food, first to the bare stump, then before the guest; then all the way at once; then the pot.
        void Fill() { New5(); foreach (var t in l.Things.Where(t => t.What == MeatLarder.Kind.Shiitake).Take(2)) t.At = new(d.Middle.X + (t.Seed % 1 - .5f) * .05f, d.Floor + .01f, d.Middle.Y); Still(40); } Vector2 Rim5() => Screen(new(d.Middle.X - .098f, d.Floor + .01f, d.Middle.Y + .045f)); Vector2 Seat5() => Screen(new(d.Seat!.Value.X, d.SeatTop, d.Seat.Value.Y));
        Fill(); int many5 = l.Things.Count(OnDish); go5 = Haul(Rim5(), () => Screen(side5), "p-plate"); Settle(240, () => landing is null && !d.Held); Still(20); bool wait5 = Vector2.Distance(d.Middle, MeatKitchen.Side) < .002f && l.Things.Count(OnDish) == many5; Shot("p-plate-side"); Say2($"the plate with {many5} to the bare stump in {go5 / 60f:F1} s: stands there {wait5} at {d.Middle} {d.Base:F3} (stump {side5}), {l.Things.Count(OnDish)} on it, nothing served {served is null}", wait5 && served is null);
        At5(4); go5 = Haul(Rim5(), Seat5, "p-give"); Settle(300, () => served is not null); Say2($"from there before the guest in {go5 / 60f:F1} s: served {served is not null}", served is not null); Still(600); curtain = tick; served = null;
        // Who stays over the guest's place comes nearer, and drawing back undoes it, here too.
        Fill(); go5 = Haul(Rim5(), () => Screen(side5), "p-plate2"); Settle(240, () => landing is null && !d.Held); At5(4); { var at6 = Rim5(); void Hand6(Vector2 to, int many) { var a = at6; for (int n = 1; n <= many; n++) { at6 = Vector2.Lerp(a, to, n / (float)many); To(PointerEventKind.Move, at6); Frame(); } } To(PointerEventKind.Move, at6); To(PointerEventKind.Down, at6); Frame(); float far6 = scene.Distance; Hand6(Seat5(), 40); Still(110); float in6 = scene.Distance; Shot("p-lean"); Hand6(at6 - new Vector2(.40f, 0), 50); Still(110); float out6 = scene.Distance; bool free6 = served is null; Hand6(new(.70f, .85f), 20); Still(20); To(PointerEventKind.Up, at6); Still(180); Say2($"over the guest's place it comes nearer, {far6:F2} to {in6:F2} m, drawn back {out6:F2} m; let go beside it nothing is served {served is null && free6}, held {d.Held}", in6 < .70f && MathF.Abs(out6 - far6) < .01f && served is null && free6 && !d.Held); }
        Fill(); go5 = Haul(Rim5(), Seat5, "p-give2"); Settle(300, () => served is not null); Shot("p-served"); Say2($"from the salt stump to the guest at once in {go5 / 60f:F1} s: served {served is not null}, with {many5} on it {l.Things.Count(OnDish) == many5 || served is not null}", served is not null && go5 < 540);
        New5(); l.Things[0].At = l.Pot + new Vector3(0, .06f, 0); Still(40); go5 = Haul(Screen(l.Pot + new Vector3(0, .05f, MeatLarder.Inner)), Seat5, "p-pot"); Settle(300, () => served is not null); Say2($"the pot to the guest in {go5 / 60f:F1} s: served {served is not null}", served is not null && go5 < 540);
        for (int n = 0; n < 1500 && !FreeButtons().Any(b => b.Text == "次のお客へ"); n++) Frame(); string wish5 = guest.Name; var next5 = FreeButtons().FirstOrDefault(b => b.Text == "次のお客へ"); if (next5.Text is not null) Tap(new((next5.At.X + 100) / 1920f, (next5.At.Y + 45) / 1080f)); Still(140); Say2($"the review came and the next guest is there: {wish5}, then {guest.Name}; the pot is back {Vector2.Distance(new(l.Pot.X, l.Pot.Z), l.Home) < .01f}, one looks at the fire again {MeatKitchen.Here(scene.Target.X) == 2}", served is null && wish5 != guest.Name && Vector2.Distance(new(l.Pot.X, l.Pot.Z), l.Home) < .01f && MeatKitchen.Here(scene.Target.X) == 2);
        File.WriteAllText(Path.Combine(output!, "report.txt"), report.ToString()); return all;
    }
    if (args.Contains("--map"))
    {
        // Near by, things are carried farther than the picture shows: its edges draw the view along.
        var l9 = scene.Larder!; Vector2 Mid(MeatLarder.Thing t) => Screen(t.At + new Vector3(0, t.High * .5f, 0)); var goal9 = l9.Pot + new Vector3(0, MeatLarder.Tall, 0); void Near(Vector3 at, float far) { (scene.Yaw, scene.Pitch, scene.Distance) = (Wide.Yaw, Wide.Pitch, far); scene.Target = Inside(at with { Y = Wide.Target.Y }); Still(4); }
        var m9 = l9.Things.First(t => t.What == MeatLarder.Kind.Shiitake); Near(m9.At, .60f); Shot("m-near"); var w9 = scene.Target; Carry9(Mid(m9), () => Screen(goal9)); Shot("m-pot"); Say2($"from {.60f:F2} m a mushroom is carried to the pot out of sight: {l9.Inside(m9)}; the view went {Vector3.Distance(w9, scene.Target) * 1000:F0} mm along", l9.Inside(m9) && Vector3.Distance(w9, scene.Target) > .15f);
        Near(Mean(one), .60f); Carry9(On(one), () => Screen(new(scene.Dish!.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y))); Say2($"meat to the plate, over the lower edge: {OnPlate(one)}", OnPlate(one)); Shot("m-plate");
        var d9 = scene.Dish!; Near(new(d9.Middle.X, 0, d9.Middle.Y), .60f); var rim9 = Enumerable.Range(0, 40).Select(n => { var (s, c) = MathF.SinCos(n * MathF.Tau / 40); return Screen(new(d9.Middle.X + c * .100f, d9.Floor + .012f, d9.Middle.Y + s * .100f)); }).First(q => !Out9(q) && AtRim(q, Under(q))); Carry9(rim9, () => Screen(new(d9.Seat!.Value.X, d9.SeatTop, d9.Seat.Value.Y))); Still(120); Say2($"and the plate to the guest: {served?.Title}, {served?.Stars} stars", served is { Eating: true });
        while (tick - curtain <= 41) Still(1); curtain = tick; Still(80);
        // Whoever takes a thing does not move the ground, and from close by or with the knife the ground stays too.
        (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide; var t9 = l9.Things.First(t => t.What == MeatLarder.Kind.Shiitake && !l9.Inside(t)); var v9 = scene.Target; Drag(Mid(t9), Mid(t9) + new Vector2(.10f, .10f), 30, 10); Still(60); Say2($"a thing that is moved leaves the ground where it is: {Vector3.Distance(v9, scene.Target) * 1000:F1} mm", scene.Target == v9);
        Look(new(scene.Dish!.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y)); v9 = scene.Target; float yaw9 = scene.Yaw; int drawn9 = 0; for (int n = 0; n < 60 && drawn9 < 1; n++) { var q = new Vector2(.05f + .1f * (n % 10), .20f + .12f * (n / 10)); To(PointerEventKind.Move, q); To(PointerEventKind.Down, q); bool bare = hand.Looking; To(PointerEventKind.Cancel, q); if (!bare) continue; drawn9++; Drag(q, q + new Vector2(q.X < .5f ? .2f : -.2f, .05f), 15); } Still(40); Shot("m-close"); Say2($"close by {drawn9} stroke over nothing draws the ground along too: {Vector3.Distance(v9, scene.Target) * 1000:F1} mm, still close {Big()}", drawn9 > 0 && Big() && Vector3.Distance(v9, scene.Target) > .02f && scene.Yaw == yaw9); if (roasting is not null) { Tap(new(110 / 1920f, 975 / 1080f)); Still(120); }
        Tap(Screen(scene.Dish!.Heap + new Vector3(0, 0, .06f))); Still(20); v9 = scene.Target; float far9 = scene.Distance; Tap(new(.03f, .55f)); Still(60); Say2($"a tap on nothing leaves the ground too: {Vector3.Distance(v9, scene.Target) * 1000:F1} mm", scene.Target == v9 && scene.Distance == far9);
        OverRock(); armed = true; taken = tick; Still(140); v9 = scene.Target; Drag(new(.05f, .85f), new(.25f, .80f), 15); Still(30); Say2($"nor with the knife: {Vector3.Distance(v9, scene.Target) * 1000:F1} mm", scene.Target == v9 && armed); LayKnife(); Still(130);
        // The right button turns, and a tap on nothing looks the old way again.
        MapTouch(hand, "0", PointerEventKind.Down, PointerButton.Secondary, new(.5f, .5f)); for (int n = 1; n <= 20; n++) { MapTouch(hand, "0", PointerEventKind.Move, PointerButton.Primary, new(.5f + .006f * n, .5f)); Frame(); } MapTouch(hand, "0", PointerEventKind.Up, PointerButton.Secondary, new(.62f, .5f)); float turned9 = scene.Yaw - Wide.Yaw; Tap(new(.03f, .55f)); Still(150); Say2($"the right button turns the view {turned9 * 57.3f:F0} degrees; a tap on nothing brings back {MathF.Abs(scene.Yaw - Wide.Yaw) * 57.3f:F1}", MathF.Abs(turned9) > .2f && MathF.Abs(scene.Yaw - Wide.Yaw) < .01f);
        File.WriteAllText(Path.Combine(output!, "report.txt"), report.ToString()); return all;
    }
    if (args.Contains("--hearth"))
    {
        // The pot over the fire while something roasts there, and the other way round.
        var l = scene.Larder!; Vector2 At(MeatLarder.Thing t) => Screen(t.At + new Vector3(0, t.High * .4f, 0)); Vector2 PotAt() => Screen(l.Pot + new Vector3(0, .02f, MeatLarder.Inner)); float Skin9(int g) { float best = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(g)) best = Math.Max(best, scene.Heat.Peak[i]); return best; } void Home() { if (roasting is null) return; Tap(new(110 / 1920f, 975 / 1080f)); Still(110); }
        bool Lies(int g) { var p = Mean(g); return f.OnNet(p, 0) && !l.Potted.Contains(soft.PieceOf(g)); } bool Stones() => !l.PotHeld && l.AtHearth(l.Pot) && l.Hot;
        void Spear(MeatSpit s, int grain) { Drag(Screen(s.Point - new Vector3(.17f, 0, 0)), Screen(Mean(grain) + new Vector3(0, -.01f, .06f)), 60, 20); int n = 0; do { Frame(); n++; } while (s.Now != MeatSpit.Hold.Laid && n < 400); Still(40); }
        var find = l.Things.First(t => t.What == MeatLarder.Kind.Shiitake); if (!args.Contains("--give")) { Shot("h-empty"); Drag(On(one), Screen(AtNet()), 60, 10); Still(240); Home(); Say2($"meat lies on the grate: {Lies(one)}", Lies(one)); var laid9 = Mean(one);
        Drag(PotAt(), Screen(AtNet()), 60, 20); Still(200); Shot("h-both"); Say2($"the pot let go over that meat stands on the stones: {Stones()}, {(l.Pot.Y - f.Ground) * 1000:F0} mm above the ground; the meat moved {Vector3.Distance(Mean(one), laid9) * 1000:F0} mm", Stones() && Lies(one) && Vector3.Distance(Mean(one), laid9) < .015f);
        float cold = l.Temperature, core = Skin9(one); Still(60 * 14); Say2($"both get hot: water {cold:F0} to {l.Temperature:F0} degrees, meat {core:F0} to {Skin9(one):F0} at its hottest", l.Temperature > cold + 40 && Skin9(one) > core + 15);
        Drag(At(find), Screen(l.Pot + new Vector3(0, MeatLarder.Tall, 0)), 50, 10); Still(100); Say2($"a mushroom goes into the pot there: {l.Inside(find)}", l.Inside(find));
        Drag(On(two), Screen(new(f.Middle.X - .03f, f.Ground + .05f, f.Middle.Y + .02f)), 60, 10); Still(240); Home(); var coal = Mean(two); Shot("h-three"); Say2($"meat straight on the embers beside it: {(coal.X - f.Middle.X) * 1000:F0} {(coal.Z - f.Middle.Y) * 1000:F0} mm from their middle, pot still there {Stones()}", f.Over(coal) && coal.Y < f.Top && Stones());
        var a1 = scene.Spits[0]; Spear(a1, three); Drag(On(three), Screen(new(f.Middle.X + .10f, f.Top, f.Middle.Y + .08f)), 50, 10); Still(120); Home(); float Apart2() { float least = 9; foreach (int i in volume.Some(7)) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(three)) { var p = soft.At(i); if (p.Y < l.Rim) least = Math.Min(least, Vector2.Distance(new(p.X, p.Z), new(l.Pot.X, l.Pot.Z)) - MeatLarder.Inner - MeatLarder.Wall); } return least; }
        Shot("h-stick"); Say2($"and a stick, drawn to the pot, stands beside it: {a1.Now}, meat {Apart2() * 1000:F0} mm from the pot", a1.Now == MeatSpit.Hold.Planted && a1.Loaded && Apart2() > 0 && Stones());
        // The pot away, the stick to the right, the pot back.
        Drag(PotAt(), Screen(new(.30f, f.Ground, .42f)), 60, 20); Still(160); bool off = !l.Hot; a1.Right = MeatSpit.Rightmost; Drag(On(three), Screen(new(f.Middle.X + .15f, f.Top, f.Middle.Y + .03f)), 50, 10); Still(160); Home(); float right = a1.Angle; Drag(PotAt(), Screen(AtStones()), 60, 20); Still(240); Shot("h-aside"); Say2($"the pot was taken away {off}, the stick stood at {right:F2}; the pot back on the stones {Stones()} moved it to {a1.Angle:F2}, meat {Apart2() * 1000:F0} mm from the pot, still on the stick {a1.Loaded}", off && Stones() && right > .5f && a1.Angle < .4f && a1.Loaded && Apart2() > 0);
        return all; }
        // On the free grate the pot may stand, and gives way to meat and mushrooms.
        Drag(At(find), Screen(l.Pot + new Vector3(0, MeatLarder.Tall, 0)), 50, 10); Still(100); bool Stood() => PotOnNet() && l.Hot && !l.PotHeld;
        Drag(PotAt(), Screen(AtNet()), 60, 20); Still(200); bool first = Stood(); var rim9 = Screen(AtNet() + new Vector3(-.100f, 0, .045f)); bool beside = !ByPot(rim9); Drag(On(one), rim9, 60, 10); Still(300); Home(); Shot("h-gives"); Say2($"the pot stood on the free grate {first}; meat let go at its edge (beside the pot {beside}) lies on the grate {Lies(one)}, the pot stands on the stones {Stones()} with its mushroom {l.Inside(find)}", first && beside && Lies(one) && Stones() && l.Inside(find));
        Drag(On(one), Screen(new(0, scene.BoardTop, -.03f)), 60, 10); Still(200); Home(); Drag(PotAt(), Screen(AtNet()), 60, 20); Still(200); first = Stood(); Shot("h-back"); var next = l.Things.First(t => t.What == MeatLarder.Kind.Shiitake && t != find); Drag(At(next), Screen(AtNet() + new Vector3(-.100f, 0, .045f)), 50, 10); Still(240); Shot("h-mushroom"); Say2($"the same for a mushroom: {first}, on the grate {f.OnNet(next.At)}, not in the pot {!l.Inside(next)}, pot on the stones {Stones()}", first && f.OnNet(next.At) && !l.Inside(next) && Stones());
        // Let go anywhere at the fire the pot stands over it, and is never sent back.
        int good = 0, tried9 = 0; foreach (float x in new[] { -.10f, 0, .10f, .16f }) foreach (float z in new[] { -.02f, .05f, .11f }) { Drag(PotAt(), Screen(new(.30f, f.Ground, .42f)), 40, 10); Still(110); Drag(PotAt(), Screen(new(f.Middle.X + x, f.Ground + .05f, f.Middle.Y + z)), 40, 10); Still(130); tried9++; if (l.Hot) good++; else { Shot($"h-no-{tried9}"); Console.WriteLine($"     not over the fire from {x:F2} {z:F2}: {l.Pot}"); } } Say2($"let go anywhere at the fire the pot gets hot: {good} of {tried9}; inverted {soft.Measure().Inverted}", good == tried9); return all;
    }
    if (args.Contains("--wide"))
    {
        // What used to be lost or refused: touches while something moves, the plate elsewhere, meat on a stick under the knife, second fingers.
        var l = scene.Larder!; Vector2 At(MeatLarder.Thing t) => Screen(t.At + new Vector3(0, t.High * .4f, 0)); Vector2 PotAt() => Screen(l.Pot + new Vector3(0, .02f, MeatLarder.Inner)); void Home() { if (roasting is null) return; Tap(new(110 / 1920f, 975 / 1080f)); Still(110); }
        bool Lies(int g) => f.OnNet(Mean(g), 0) && !l.Potted.Contains(soft.PieceOf(g)); bool Stones() => !l.PotHeld && l.AtHearth(l.Pot) && l.Hot; MeatLarder.Thing[] Shii() => [.. l.Things.Where(t => t.What == MeatLarder.Kind.Shiitake)]; Vector3 Rock(float x, float z) => new(x, scene.BoardTop, z);
        Vector2 Rim() { var d = scene.Dish!; return Enumerable.Range(0, 40).Select(n => { var (s, c) = MathF.SinCos(n * MathF.Tau / 40); return Screen(new(d.Middle.X + c * .100f, d.Floor + .012f, d.Middle.Y + s * .100f)); }).First(q => AtRim(q, Under(q))); }
        Vector2 Seat() => Screen(new(scene.Dish!.Seat!.Value.X, scene.Dish.SeatTop, scene.Dish.Seat.Value.Y)); Vector3 Plated() => new(scene.Dish!.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y);
        if (!args.Contains("--plate"))
        {
        Drag(On(one), Screen(AtNet()), 50, 10); Still(200); Home(); Tap(On(one)); Still(4); bool turns = turning is not null; Drag(PotAt(), Screen(AtNet()), 14, 0); bool late = hand.Pending is not null; Still(330); Say2($"meat turns over {turns}, the pot is carried off meanwhile (kept for later {late}): on the stones {Stones()}, meat on the grate {Lies(one)}", turns && late && Stones() && Lies(one));
        Tap(On(one)); Still(4); turns = turning is not null; var m1 = Shii()[0]; Drag(At(m1), Screen(Plated()), 8, 0); Still(240); Say2($"a mushroom flicked to the plate while it turns {turns}: on the plate {OnDish(m1)}", turns && OnDish(m1));
        // One finger holds the meat, another touches here and there.
        { var p = On(two); To(PointerEventKind.Move, p); To(PointerEventKind.Down, p); Frame(); var q = Screen(Rock(-.12f, .06f)); for (int n = 1; n <= 40; n++) { To(PointerEventKind.Move, Vector2.Lerp(p, q, n / 40f)); if (n == 15) To(PointerEventKind.Down, new(.8f, .8f), "1"); if (n == 25) To(PointerEventKind.Move, new(.3f, .8f), "1"); if (n == 30) To(PointerEventKind.Up, new(.3f, .8f), "1"); Frame(); } bool kept = held is not null; To(PointerEventKind.Up, q); Still(150); Say2($"a second finger does not make it fall: held {kept}, it lies {Vector2.Distance(new(Mean(two).X, Mean(two).Z), new(-.12f, .06f)) * 1000:F0} mm from where the first let go", kept && Vector2.Distance(new(Mean(two).X, Mean(two).Z), new(-.12f, .06f)) < .05f && fingers.Count == 0); }
        // A press that the system takes away leaves nothing in the hand.
        { var p = On(two); To(PointerEventKind.Move, p); To(PointerEventKind.Down, p); Frame(); for (int n = 1; n <= 20; n++) { To(PointerEventKind.Move, p + new Vector2(.004f * n, 0)); Frame(); } To(PointerEventKind.CancelAll, p); Still(150); bool free9 = held is null && fingers.Count == 0; var was2 = Mean(two); Drag(On(two), Screen(Rock(.05f, .02f)), 30, 5); Still(150); Say2($"taken away in the middle: the hand is empty {free9}, and takes it up again {Vector3.Distance(was2, Mean(two)) * 1000:F0} mm", free9 && Vector3.Distance(was2, Mean(two)) > .05f); }
        // Close to the pot: the wall carries, the water is stirred, the finds come out.
        { var t = Shii()[1]; Drag(At(t), Screen(l.Pot + new Vector3(0, MeatLarder.Tall, 0)), 40, 10); Still(120); bool in9 = l.Inside(t); Look(l.Pot, .36f); var c = new Vector3(l.Pot.X, l.Surface, l.Pot.Z); var stood = l.Pot; float turn0 = t.Yaw; Vector2 Round(float a) => Screen(c + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * .045f); float a0 = Enumerable.Range(0, 24).Select(n => n * MathF.Tau / 24).First(a => { var (e, w) = scene.Ray(Round(a)); return l.Touch(e, w) is null; }); To(PointerEventKind.Move, Round(a0)); To(PointerEventKind.Down, Round(a0)); Frame(); for (int n = 1; n <= 60; n++) { To(PointerEventKind.Move, Round(a0 + n * .1f)); Frame(); } To(PointerEventKind.Up, Round(a0 + 6)); Still(20); Shot("w-stir"); Say2($"close to the pot ({in9}) a circle stirs it: turned {(t.Yaw - turn0) * 57.3f:F0} degrees, the pot moved {Vector3.Distance(l.Pot, stood) * 1000:F1} mm", in9 && MathF.Abs(t.Yaw - turn0) > .5f && Vector3.Distance(l.Pot, stood) < .002f);
          { var p = PotAt(); To(PointerEventKind.Move, p); To(PointerEventKind.Down, p); for (int n = 1; n <= 30; n++) { To(PointerEventKind.Move, Vector2.Lerp(p, new(.80f, .60f), n / 30f)); Frame(); } Still(130); var q = Screen(new(.30f, f.Ground, .42f)); for (int n = 1; n <= 30; n++) { To(PointerEventKind.Move, Vector2.Lerp(new(.80f, .60f), q, n / 30f)); Frame(); } To(PointerEventKind.Up, q); Still(200); } Shot("w-wall"); bool far9 = roasting is null; Home(); Say2($"by its wall it is carried from close by: {Vector3.Distance(l.Pot, stood) * 100:F0} cm, mushroom in it {l.Inside(t)}, seen from afar {far9}", Vector3.Distance(l.Pot, stood) > .05f && l.Inside(t) && !l.PotHeld); }
        return all;
        }
        // Meat on a stick, pressed with the knife in the hand.
        var a1 = scene.Spits[0]; Drag(Screen(a1.Point - new Vector3(.17f, 0, 0)), Screen(Mean(three) + new Vector3(0, -.01f, .06f)), 60, 20); for (int n = 0; n < 400 && a1.Now != MeatSpit.Hold.Laid; n++) Frame(); Still(40); bool on9 = a1.Loaded; Tap(Screen(Vector3.Lerp(Lying().A, Lying().B, .5f))); Still(110); Tap(On(three)); Still(330); Shot("w-off"); int pieces9 = soft.Pieces.Count; var mid9 = Screen(Mean(three)); Say2($"the knife on meat on a stick ({on9}) draws the stick out: loaded {a1.Loaded}, above it {Above()}, meat at {mid9:F2}", on9 && !a1.Loaded && armed && Above() && Vector2.Distance(mid9, new(.5f, .5f)) < .25f);
        Drag(mid9 + new Vector2(.003f, .22f), mid9 + new Vector2(.003f, -.22f), 20); Still(150); Say2($"and it is cut: {pieces9} to {soft.Pieces.Count}", soft.Pieces.Count > pieces9); Tap(new(150 / 1920f, 975 / 1080f)); Still(110);
        // Straight onto the seat: it goes onto the plate instead.
        Drag(On(two), Seat(), 40, 10); Still(240); Say2($"meat let go at the seat lies on the plate: {OnPlate(two)}, nothing is served {served is null}", OnPlate(two) && served is null); var m2 = Shii()[0]; Drag(At(m2), Seat(), 40, 10); Still(200); Say2($"a mushroom too: {OnDish(m2)}", OnDish(m2));
        // The plate on open ground is as good a plate: seasoned, cut and carried to the guest.
        var open = Screen(new(-.36f, f.Ground, .56f)); Drag(Rim(), Vector2.Clamp(open, new(.05f, .1f), new(.95f, .93f)), 50, 10); Still(260); Shot("w-ground"); var stands = scene.Dish!.Moved; Say2($"the plate stands elsewhere: {stands.Length() * 100:F0} cm away, held {scene.Dish.Held}, meat {OnPlate(two)} and mushroom {OnDish(m2)} on it", stands.Length() > .10f && !scene.Dish.Held && OnPlate(two) && OnDish(m2));
        { int strewn9 = scene.Dish.OnMeat; bool took = Dust9(Season.Salt, On(two), 50); int many = scene.Dish.OnMeat - strewn9; Say2($"salted there: {many} grains more on meat, the spoon taken and laid down {took}", many > 0 && took); }
        { var btn = FreeButtons().FirstOrDefault(b => b.Text == "皿の上を切る"); if (btn.Text is not null) Tap(new((btn.At.X + 90) / 1920f, (btn.At.Y + 45) / 1080f)); else { Look(Plated()); { var btn2 = FreeButtons().First(b => b.Text == "皿の上を切る").At; Tap(new((btn2.X + 90) / 1920f, (btn2.Y + 45) / 1080f)); } } Still(120); int before9 = soft.Pieces.Count; var q = Screen(Mean(two)); Shot("w-above"); Drag(q + new Vector2(.003f, .20f), q + new Vector2(.003f, -.20f), 20); Still(150); Shot("w-cut"); Say2($"cut there: {before9} to {soft.Pieces.Count}, over the plate {plating}", soft.Pieces.Count > before9 && plating); Tap(new(150 / 1920f, 975 / 1080f)); Still(110); }
        { Drag(Rim(), Seat(), 50, 10); int wait = 0; while (served is null && wait++ < 300) Frame(); int first = guests; Tap(On(one)); Still(130); Shot("w-served"); Say2($"served from there: {served?.Title}, {served?.Stars} stars; touching other things meanwhile does nothing: {served is { Eating: true } && guests == first}", served is { Eating: true } && guests == first); Tap(new(1690 / 1920f, 975 / 1080f)); Still(90); Say2($"the next guest: the plate is home {scene.Dish.Moved.Length() < 1e-4f} and empty {!Served()}, other meat is still there {soft.PieceOf(one) >= 0}", scene.Dish.Moved.Length() < 1e-4f && !Served() && soft.PieceOf(one) >= 0 && served is null); }
        return all;
    }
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
        Still(200); int bites1 = meal.Bites; Look(Mean(one)); bool near1 = roasting is not null; var from1 = On(one); Drag(from1, new(from1.X + .02f, .97f), 40, 5); Still(200); Shot("n-down"); Say2($"seen from close by {near1} and drawn down nothing is eaten: {meal.Bites - bites1} bites, meat on the stick {b1.Loaded}, {b1.Now}", near1 && meal.Bites == bites1 && !meal.Active && b1.Loaded); return all;
    }
    if (args.Contains("--again"))
    {
        // Finds let go anywhere, quickly and slowly, must be there to be taken up again, also by a finger that is a little off.
        var l = scene.Larder!; Vector2 At(MeatLarder.Thing t) => Screen(t.At + new Vector3(0, t.High * .4f, 0)); int good = 0, tries = 0; void Home() { if (roasting is not null) { Tap(new(110 / 1920f, 975 / 1080f)); Still(110); } }
        foreach (var t in new[] { l.Things.First(t => t.What == MeatLarder.Kind.Nobiru), l.Things.First(t => t.What == MeatLarder.Kind.Cress), l.Things.First(t => t.What == MeatLarder.Kind.Shiitake) })
            foreach (var (where, to) in new (string, Vector2)[] { ("rock, front left", new(.27f, .37f)), ("rock, middle", new(.38f, .33f)), ("rock, back", new(.30f, .16f)), ("on a slice", On(one)), ("rock, right edge", new(.585f, .35f)), ("rock, front edge", new(.40f, .52f)), ("by the knife", new(.52f, .13f)), ("stump", new(.50f, .66f)), ("the salt", new(.48f, .87f)), ("ground", new(.76f, .80f)), ("beside the pot", new(.71f, .72f)), ("fire stones", new(.80f, .55f)), ("far away", new(.93f, .30f)) })
            {
                Home(); if (OnDish(t)) { Look(new(scene.Dish!.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y)); Drag(At(t), new(.06f, .06f), 40, 40); Still(70); Home(); } bool quick = tries % 2 == 0; Drag(At(t), to, quick ? 8 : 40, quick ? 0 : 20); Still(70); Home(); if (OnDish(t)) Look(new(scene.Dish!.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y)); /* from afar the plate is taken with all that is on it */ var rests = t.At; var on = At(t); tries++;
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
        { Tap(On(one)); Still(12); var s5 = Mean(one); var p5 = On(one); var to5 = new Vector2(.30f, .34f); /* not upon the sticks: let go there it is speared */ Drag(p5, to5, 40, 80); float left5 = Vector2.Distance(On(one), to5); Still(60); Say2($"taken up while it still turns over: went {Vector3.Distance(s5, Mean(one)) * 100:F0} cm, to {left5:F3} of the finger", left5 < .05f && Vector3.Distance(s5, Mean(one)) > .03f);
          Drag(On(two), Screen(new Vector3(scene.Dish!.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y)), 50, 20); Still(120); Home(); Still(60); bool dish5 = OnPlate(two); Drag(On(two), new(.36f, .80f), 30, 20); Still(120); bool whole5 = OnPlate(two); /* from afar the plate is one thing with what lies on it */ Look(new(scene.Dish.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y)); var p6 = On(two); var to6 = new Vector2(.40f, .09f); /* beyond the plate, also from close by */ Drag(p6, to6, 40, 100); Still(120); dish5 &= whole5; Say2($"and from the plate ({dish5}), taken from close by: it lies at {Mean(two):F2}, on the plate {OnPlate(two)}", dish5 && !OnPlate(two)); Home(); Still(30); }
        // Held without moving it comes up by itself, and lies down again.
        Home(); Still(60); { var p = On(two); To(PointerEventKind.Move, p); To(PointerEventKind.Down, p); float y = Mean(two).Y, top = 0; for (int k = 0; k < 90; k++) { Frame(); top = Math.Max(top, Mean(two).Y - y); } To(PointerEventKind.Up, p); Still(120); Say2($"held still it comes up {top * 1000:F0} mm", top > .015f && roasting is null); }
        // The stick at the fire is taken away by drawing it up, seen from close by.
        if (args.Contains("--stand")) { Home(); Still(60); var s = scene.Spits[0]; scene.Camera(); Drag(Screen(s.Point - new Vector3(.17f, 0, 0)), Screen(Mean(three) + new Vector3(0, -.01f, .06f)), 60, 20); int k = 0; do { Frame(); k++; } while (s.Now != MeatSpit.Hold.Laid && k < 400); Still(40); Drag(On(three), Screen(new(f.Middle.X - .03f, f.Top, f.Middle.Y + .10f)), 50, 10); Still(150); bool stood = s.Now == MeatSpit.Hold.Planted && Look(Mean(three)); Shot("t-near"); var p = On(three); Drag(p, new(.20f, Math.Max(.05f, p.Y - .30f)), 50, 30); Still(150); Shot("t-away"); Say2($"stood {stood}; drawn up and away it is {s.Now}, meat on it {s.Loaded}", stood && s.Now != MeatSpit.Hold.Planted && s.Loaded);  return all; }
        for (int n = 0; n < 66; n++)
        {
            Home(); int m = n % 11; var t = m < 8 ? l.Things[m] : null; int g = m < 8 ? -1 : lumps4[m - 8]; if (t is { Eaten: >= 0 } || g >= 0 && soft.PieceOf(g) < 0) continue; if (t is not null ? OnDish(t) : PlateHas(g)) { Look(new(scene.Dish!.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y)); } var from = t is not null ? t.At : Mean(g); var on = t is not null ? At(t) : On(g); var press = on + Beside2(); var to = (n * 7 % 5) switch { 0 => new Vector2(.32f + .10f * U(), .62f + .22f * U()), 1 => new(.62f + .14f * U(), .15f + .08f * U()), _ => new Vector2(.27f + .30f * U(), .16f + .22f * U()) }; /* short of the sticks: meat let go upon one is speared */
            var near5 = l.Beside(scene.Camera().ViewProjection, press, 16f / 9).Select(q => (Name: q.Thing.What.ToString(), Own: q.Thing == t, q.Far, q.Middle)).Concat(scene.Beside(press, 16f / 9).Select(q => (Name: "meat", Own: g >= 0 && q.Key == soft.PieceOf(g), q.Value.Far, q.Value.Middle))).OrderBy(q => q.Far).Take(4).ToArray(); string wood5 = (AtKnife(press) && ToKnife(press) is < .040f and var k5 ? $"knife {k5 * 73:F1} " : "") + string.Join(" ", scene.Spits.Select(s => { var (e5, w5) = scene.Ray(press); return s.Under(e5, w5, out float m5) is { } a5 ? $"stick {m5 / a5 / .564f * 73:F1}" : ""; }));
            (hand.TookThing, hand.TookGrain) = (null, -1); To(PointerEventKind.Move, press); To(PointerEventKind.Down, press); bool lost = hand.Spent, look = hand.Looking, plate5 = hand.Plate; var chose5 = chosen; Frame(); int steps = 8 + (int)(U() * 26); for (int k = 1; k <= steps; k++) { To(PointerEventKind.Move, Vector2.Lerp(press, to, k / (float)steps)); Frame(); } Still((int)(U() * 14)); To(PointerEventKind.Up, to); Frame(); for (int k = 0; k < 200 && hand.Pending is not null; k++) Frame(); /* what waits for a movement to end begins only now */ var got = hand.TookThing; int grain5 = got is null ? hand.TookGrain : -1; bool right = t is not null ? got == t : grain5 >= 0 && soft.PieceOf(grain5) == soft.PieceOf(g); Still(10 + (int)(U() * 60)); n5++;
            if (armed) { LayKnife(); Still(120); } if (look) (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide; if (right) went++; else if (look) looked++; else if (lost) spent++; else other++; if (!right && (near5.Length == 0 || near5[0].Own && near5.Skip(1).All(q => q.Far > near5[0].Far + .014f) && (wood5.Trim().Length == 0 || wood5.StartsWith("knife") && ToKnife(press) > near5[0].Far + .014f))) missed++; /* no other thing within a millimetre of it */ if (!right) Console.WriteLine($"     {n} {(t is not null ? t.What.ToString() : "meat")} {Vector2.Distance((press - on) * new Vector2(16f / 9, 1), default) * 73:F1} mm beside: {(look ? "looked round" : lost ? "nothing" : $"took {got?.What.ToString() ?? $"grain {grain5}, pot {hand.Pot}, plate {plate5}, {chose5.What} from {scene.Distance:F2}, stick {scene.Spit?.Now}"}")}; near: {string.Join(", ", near5.Select(q => $"{(q.Own ? "*" : "")}{q.Name} {q.Far * 73:F1}/{q.Middle * 73:F1}"))} {wood5}"); if (n is 30 or 60) Shot($"t{n}");
        }
        Say2($"moved by a real finger: {went} of {n5}; looked round instead {looked}, took another {other}, nothing happened {spent}. Nearest to the finger and yet not taken: {missed}", looked == 0 && spent == 0 && missed == 0 && n5 >= 55 && went >= n5 * .75f);
        return all;
    }
    if (args.Contains("--first"))
    {
        // What a newcomer may do first, and in a hurry.
        var l = scene.Larder!; void Anew() { NewCamp(); hand.Clear(); l = scene.Larder!; f = scene.Fire!; Still(20); } var plate7 = new Vector3(scene.Dish!.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y); Vector2 At(MeatLarder.Thing t) => Screen(t.At + new Vector3(0, t.High * .4f, 0));
        MeatLarder.Thing[] Of(MeatLarder.Kind k) => [.. l.Things.Where(t => t.What == k)]; Vector2 B(float x) => new(x / 1920f, 975 / 1080f); var net = new Vector3(f.NetMiddle.X, f.Top, f.NetMiddle.Y);
        if (args.Contains("--serve"))
        {
            // Cut on the plate, meat and finds alike; then the plate goes to the guest, and later the pot.
            Vector2 PlateRim() { var d = scene.Dish!; return Screen(new(d.Middle.X - .098f, d.Floor + .01f, d.Middle.Y + .045f)); } Vector2 SeatAt() { var d = scene.Dish!; return Screen(new(d.Seat!.Value.X, d.SeatTop, d.Seat.Value.Y)); }
            Anew(); var m = Of(MeatLarder.Kind.Shiitake)[0]; var g = Of(MeatLarder.Kind.Cress)[0]; int lump = Inner(1); Shot("v-0"); Drag(On(lump), Screen(plate7 + new Vector3(-.035f, 0, -.03f)), 40, 10); Still(160); Drag(At(m), Screen(plate7 + new Vector3(.045f, 0, -.03f)), 40, 10); Still(90); Drag(At(g), Screen(plate7 + new Vector3(.02f, 0, .045f)), 40, 10); Still(90); Shot("v-1-laid");
            Say2($"on the plate: meat {OnPlate(lump)}, mushroom {OnDish(m)}, herb {OnDish(g)}; chosen {spot == Plate}", OnPlate(lump) && OnDish(m) && OnDish(g) && spot == Plate);
            var cutB = FreeButtons().Where(b => b.Text == "皿の上を切る").Select(b => (Vector2?)new((b.At.X + 90) / 1920f, (b.At.Y + 45) / 1080f)).FirstOrDefault(); if (cutB is { } press) Tap(press); Still(110); Shot("v-2-above"); int pieces0 = soft.Pieces.Count, finds0 = l.Things.Count; Say2($"one button leads above the plate: armed {armed}, over it {plating}", armed && plating && Above());
            void CutAt(Vector2 mid, Vector2 half, string shot) { To(PointerEventKind.Move, mid - half); To(PointerEventKind.Down, mid - half); Frame(); for (int n = 1; n <= 16; n++) { To(PointerEventKind.Move, Vector2.Lerp(mid - half, mid + half, n / 16f)); Frame(); } Shot(shot + "-line"); To(PointerEventKind.Up, mid + half); Frame(); for (int n = 0; n < 200 && chop is not null; n++) Frame(); Still(40); Shot(shot); }
            CutAt(Seen(new(m.At.X, m.At.Z)), new(.004f, .11f), "v-3-mushroom"); int finds1 = l.Things.Count; CutAt(Seen(new(g.At.X, g.At.Z)), new(.004f, .13f), "v-4-herb"); int finds2 = l.Things.Count; CutAt(Screen(Mean(lump)), new(.004f, .14f), "v-5-meat"); int finds3 = l.Things.Count(OnDish);
            Say2($"cut on the plate: finds {finds0}, {finds1}, {finds2}; meat {pieces0} to {soft.Pieces.Count}; finds on the plate {finds3}", finds1 == finds0 + 1 && finds2 > finds1 && soft.Pieces.Count > pieces0 && finds3 >= 4);
            // Across what is cut already, and a slice of a slice.
            { var half7 = l.Things.Where(t => OnDish(t) && t.What == MeatLarder.Kind.Shiitake).First(); int before8 = l.Things.Count; CutAt(Seen(new(half7.At.X, half7.At.Z)), new(.075f, .004f), "v-6-quarter"); Say2($"a half is cut again: {before8} to {l.Things.Count}", l.Things.Count > before8); }
            Tap(new(150 / 1920f, 975 / 1080f)); Still(110); Shot("v-7-back"); var all8 = l.Things.Where(OnDish).ToArray(); var was8 = all8.Select(t => t.At).ToArray(); var meat8 = Mean(lump); Say2($"the knife is laid down, the whole camp is seen: {!armed}, {scene.Distance:F2} m", !armed && scene.Distance > 1.2f);
            // Carried about and let go somewhere: on the rock it does not stand, so it comes to the nearest level ground, with all that is on it.
            Drag(PlateRim(), new(.42f, .30f), 40, 20); Still(160); Say2($"let go over the rock, where there is no room, the plate goes back: {scene.Dish!.Moved.Length() * 1000:F1} mm off", scene.Dish.Moved.Length() < .001f && !scene.Dish.Held);
            Drag(PlateRim(), Screen(new(-.40f, scene.Dish.Ground, -.03f)), 40, 20); Still(160); var by8 = scene.Dish!.Moved; float slip = all8.Zip(was8, (t, w) => Vector3.Distance(t.At, w + by8)).Max(), slid = Vector3.Distance(meat8 + by8, Mean(lump)); Say2($"let go elsewhere the plate stands on the ground: {scene.Dish!.Moved.Length() * 1000:F1} mm off, held {scene.Dish.Held}; on it finds slipped {slip * 1000:F1} mm, meat {slid * 1000:F1} mm; served {served is not null}", MathF.Abs(scene.Dish.Base - scene.Dish.Ground - .017f) < .001f && !scene.Dish.Held && slip < .006f && slid < .008f && served is null);
            // The view comes nearer over the guest's place, and only there.
            {
                Vector2 now8 = PlateRim(); void Hand8(Vector2 to, int frames) { var a = now8; for (int n = 1; n <= frames; n++) { now8 = Vector2.Lerp(a, to, n / (float)frames); To(PointerEventKind.Move, now8); Frame(); } }
                var rim8 = now8; var ground8 = Level(rim8, scene.Dish!.Ground); To(PointerEventKind.Move, now8); To(PointerEventKind.Down, now8); Frame(); var seat8 = SeatAt(); float far8 = scene.Distance, turn8 = scene.Yaw + scene.Pitch; Hand8(seat8 + new Vector2(-.22f, 0), 30); Hand8(seat8 + new Vector2(.15f, .03f), 26); Hand8(seat8 + new Vector2(-.22f, 0), 26); float least8 = scene.Distance; Say2($"passing over the guest's place moves nothing: {far8:F2} to {least8:F2} m", least8 == far8);
                Hand8(seat8, 24); Still(6); var had8 = scene.Target; Still(6); Shot("v-8-a-before"); float fast8 = 0, slide8 = 0, was9 = scene.Distance; Vector2 Rim8(int n) => Screen(new(scene.Dish.Middle.X + MeatDish.Edge * MathF.Cos(n * .3927f), scene.Dish.Base, scene.Dish.Middle.Y + MeatDish.Edge * MathF.Sin(n * .3927f))); float On8() { var c = Screen(new(scene.Dish.Middle.X, scene.Dish.Base, scene.Dish.Middle.Y)); return ((now8 - c) * new Vector2(16f / 9, 1)).Length() / ((Enumerable.Range(0, 16).Select(Rim8).MaxBy(r => Vector2.Dot(Vector2.Normalize((r - c) * new Vector2(16f / 9, 1)), Vector2.Normalize((now8 - c) * new Vector2(16f / 9, 1)))) - c) * new Vector2(16f / 9, 1)).Length(); } float held8 = On8();
                var point8 = Screen(new(.32f, scene.Dish.Ground, .30f)); for (int n = 0; n < 110; n++) { Frame(); fast8 = Math.Max(fast8, was9 / scene.Distance - 1); was9 = scene.Distance; var p = Screen(new(.32f, scene.Dish.Ground, .30f)); slide8 = Math.Max(slide8, Vector2.Distance(p, point8)); point8 = p; } Shot("v-8-b-near"); float near8 = scene.Distance; var rims8 = Enumerable.Range(0, 16).Select(Rim8).ToArray(); bool whole8 = rims8.All(p => p.X is > .02f and < .98f && p.Y is > .02f and < .98f);
                Say2($"staying there brings it near: {far8:F2} to {near8:F2} m, turned {MathF.Abs(turn8 - scene.Yaw - scene.Pitch):F3}; at most {fast8 * 100:F1} % larger and {slide8 * 100:F1} % of the picture aside per picture; the whole plate is seen {whole8}, the finger {held8:F2}, then {On8():F2} of the way from its middle to its rim; {Vector2.Distance(scene.Dish.Middle, scene.Dish.Seat!.Value) * 1000:F1} mm off its place, served {served is not null}", near8 < .68f && turn8 == scene.Yaw + scene.Pitch && fast8 < .02f && slide8 < .02f && whole8 && On8() < 1.1f && Vector2.Distance(scene.Dish.Middle, scene.Dish.Seat.Value) < .003f && served is null);
                Hand8(now8 + new Vector2(.02f, -.02f), 20); Still(20); bool stays8 = scene.Distance == near8; Hand8(now8 + new Vector2(-.16f, -.02f), 30); Still(100); Shot("v-8-c-back"); float off8 = Vector2.Distance(Screen(new(scene.Dish.Middle.X, scene.Dish.Base, scene.Dish.Middle.Y)), now8 + hand.Grip);
                Say2($"a small movement leaves it near {stays8}; drawn back by a seventh of the picture the view is as before: {scene.Distance:F2} m, {Vector3.Distance(scene.Target, had8) * 1000:F2} mm off, the plate {off8 * 100:F2} % of the picture from where the finger holds it", stays8 && MathF.Abs(scene.Distance - far8) < .001f && Vector3.Distance(scene.Target, had8) < .001f && off8 < .03f && served is null);
                Hand8(seat8, 20); Still(110); bool again8 = scene.Distance < .68f; Hand8(seat8 + new Vector2(-.30f, 0), 40); Still(90); Say2($"brought back to the guest it comes near again {again8}, and far again {scene.Distance:F2} m", again8 && MathF.Abs(scene.Distance - far8) < .001f && served is null);
                Hand8(Screen(ground8), 40); Still(20); To(PointerEventKind.Up, now8); Still(160); Say2($"and let go elsewhere it is not served {served is null}, held {scene.Dish.Held}", served is null && !scene.Dish.Held); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide;
                // Let go somewhere else before the view is back: it finds back by itself.
                rim8 = now8 = PlateRim(); ground8 = Level(rim8, scene.Dish.Ground); To(PointerEventKind.Move, now8); To(PointerEventKind.Down, now8); Frame(); Hand8(SeatAt(), 40); Still(110); float in8 = scene.Distance; Hand8(now8 + new Vector2(-.30f, 0), 14); To(PointerEventKind.Up, now8); Still(200); Say2($"let go in haste: from {in8:F2} back to {scene.Distance:F2} m, served {served is not null}", in8 < .68f && scene.Distance > 1.2f && served is null && !scene.Dish.Held); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide;
            }
            // To the guest.
            { var from8 = PlateRim(); To(PointerEventKind.Move, from8); To(PointerEventKind.Down, from8); Frame(); for (int n = 1; n <= 45; n++) { To(PointerEventKind.Move, Vector2.Lerp(from8, SeatAt(), n / 45f)); Frame(); if (n == 22) Shot("v-8-carried"); } Still(30); Shot("v-9-over"); To(PointerEventKind.Up, SeatAt()); int took8 = 0; while (served is null && took8 < 300) { Frame(); took8++; } Still(130); Shot("v-10-given"); int along = all8.Count(OnDish); Say2($"carried to the guest it is served, {took8 / 60f:F1} s after letting go: {served?.Title}, {served?.Stars} stars, \"{served?.Reply}\"; {along} of {all8.Length} finds and the meat {OnPlate(lump)} came along; at the seat {scene.Dish.AtSeat(new(scene.Dish.Middle.X, 0, scene.Dish.Middle.Y), -.1f)}; pages {book!.Pages.Count}", served is { Eating: true, Pot: false } && along == all8.Length && OnPlate(lump) && took8 < 200 && book.Pages.Count == 1 && pictured); }
            { string who = guest.Name; Tap(B(1690)); Still(80); Shot("v-11-next"); Say2($"the next guest: {guest.Name}; the plate is home {scene.Dish.Moved.Length() < 1e-4f}, empty {!Served()}, finds {l.Things.Count}", guest.Name != who && scene.Dish.Moved.Length() < 1e-4f && !Served() && served is null && l.Things.Count == 8); }
            // An empty plate and an empty pot are not a dish.
            Drag(PlateRim(), SeatAt(), 40, 20); Still(160); bool none = served is null && scene.Dish.Moved.Length() < 1e-3f; var pot8 = l.Pot; Drag(Screen(l.Pot + new Vector3(0, .02f, MeatLarder.Inner)), SeatAt(), 40, 20); Still(200); Say2($"empty they are not served: plate {none}, pot {served is null}, back {Vector3.Distance(pot8, l.Pot) * 1000:F0} mm", none && served is null && Vector3.Distance(pot8, l.Pot) < .01f);
            { var t = Of(MeatLarder.Kind.Maitake)[0]; Drag(At(t), Screen(l.Pot + new Vector3(0, MeatLarder.Tall, 0)), 40, 10); Still(120); bool in8 = l.Inside(t); l.Temperature = 99; l.Boiled = 5; l.Flavour = .6f; t.Cooked = 1; Drag(Screen(l.Pot + new Vector3(0, .02f, MeatLarder.Inner)), SeatAt(), 50, 20); Still(260); Shot("v-12-pot"); Say2($"the pot too: something in it {in8}, {served?.Title}, {served?.Stars} stars", in8 && served is { Eating: true, Pot: true }); Tap(B(1690)); Still(80); Say2($"and it comes back empty: {!InPotNow()}, {Vector3.Distance(pot8, l.Pot) * 1000:F0} mm off", !InPotNow() && Vector3.Distance(pot8, l.Pot) < .02f); }
            // Nothing is eaten by the cook, however far down it is drawn.
            { Anew(); int own8 = Inner(4); double grams8 = Grams(own8); int bites8 = meal.Bites; Drag(On(own8), new(.45f, .98f), 40, 10); Still(160); var t = Of(MeatLarder.Kind.Shiitake)[1]; Drag(At(t), new(.40f, .98f), 40, 10); Still(120); Shot("v-13-down"); Say2($"drawn down to the edge nothing is eaten: {meal.Bites - bites8} bites, {grams8 - Grams(own8):F1} g gone, the mushroom {(t.Eaten < 0 ? "is there" : "is gone")}", meal.Bites == bites8 && !meal.Active && MathF.Abs((float)(grams8 - Grams(own8))) < .1f && t.Eaten < 0); }
            // However often one cuts, the picture goes on.
            { Anew(); for (int n = 0; n < 6; n++) { foreach (var t in l.Things.ToArray()) if (t.Drawn is not null) l.Part(t, t.At, Vector3.Normalize(new Vector3(MathF.Cos(n * 1.1f), 0, MathF.Sin(n * 1.1f))), MeatScene.Hash); Still(12); } Shot("v-14-many"); Say2($"cut again and again: {l.Things.Count} finds, still drawn", l.Things.Count == MeatLarder.Most); for (int n = 0; n < 4; n++) Anew(); Say2("and a new camp after it, four times", l.Things.Count == 8); }
            File.WriteAllText(Path.Combine(output!, "report.txt"), report.ToString()); return all;
        }
        if (!args.Contains("--plate"))
        {
        Anew(); var lies0 = Lying(); Tap(Screen(Vector3.Lerp(lies0.A, lies0.B, .5f))); Still(80); Say2($"the knife is the first thing touched: {armed}, above the rock {Above()}", armed && Above());
        Anew(); { var t = Of(MeatLarder.Kind.Shiitake)[0]; Drag(At(t), Screen(plate7), 50, 10); Still(100); Look(plate7); Tap(B(FreeButtons().First(b => b.Text == "皿の上を切る").At.X + 60)); Still(60); Say2($"a mushroom on the plate, then the button to cut: {armed}", OnDish(t) && armed); }
        foreach (int quick in new[] { 4, 12, 24 }) foreach (string where in new[] { "grate", "plate", "pot" })
        {
            Anew(); var t = Of(MeatLarder.Kind.Shiitake)[1]; Drag(At(t), Screen(where == "grate" ? net : where == "plate" ? plate7 : l.Pot + new Vector3(0, MeatLarder.Tall, 0)), quick); int took = 0; while (t.Held && took < 200) { Frame(); took++; } Still(60);
            bool there = where == "grate" ? f.OnNet(t.At) : where == "plate" ? OnDish(t) : l.Inside(t); Say2($"a mushroom flicked to the {where} in {quick / 60f:F2} s: there {there}, after {took / 60f:F2} s more", there && took < 90);
        }
        Anew(); { var all7 = Of(MeatLarder.Kind.Shiitake); Drag(At(all7[0]), Screen(net - new Vector3(.05f, 0, 0)), 5); Drag(At(all7[1]), Screen(net + new Vector3(.05f, 0, 0)), 5); Still(150); Say2($"two, one right after the other: {all7[..2].Count(t => f.OnNet(t.At))}", all7[..2].All(t => f.OnNet(t.At))); }
        // Every touch is answered: what it got hold of is named, and an empty place says nothing.
        Anew(); { string Press(Vector2 at, string shot = "") { To(PointerEventKind.Move, at); To(PointerEventKind.Down, at); Frame(); Frame(); Frame(); Frame(); if (shot.Length > 0) Shot(shot); string n = chosen.What != Got.Nothing ? Named(chosen) : $"{touched.Name}{(touched.Hit || touched.Name.Length > 0 ? "" : "-")}"; To(PointerEventKind.Cancel, at); Still(3); return n; }
            string said7 = string.Join(" ", Press(At(Of(MeatLarder.Kind.Shiitake)[0]), "f-mushroom"), Press(On(Inner(1)), "f-meat"), Press(Screen(l.Pot + new Vector3(0, .03f, MeatLarder.Inner)), "f-pot"), Press(MeatKitchen.On ? Look9() : Screen(new(scene.Dish!.Seat!.Value.X, scene.Dish.SeatTop, scene.Dish.Seat.Value.Y)), "f-seat"), Press(MeatKitchen.On ? new(.86f, .80f) : new(.94f, .46f), "f-nothing")); Vector2 Look9() { var to9 = MeatKitchen.Places[4]; (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (to9.Yaw, to9.Pitch, to9.Distance, to9.Target); return Screen(new(scene.Dish!.Seat!.Value.X, scene.Dish.SeatTop, scene.Dish.Seat.Value.Y)); } Say2($"touched: {said7}", said7 == "しいたけ 鹿肉 鍋 お客の席 -"); if (MeatKitchen.On) { (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide; Still(4); } }
        // Each place can be brought near by the player, and the button leads back.
        { var t = Of(MeatLarder.Kind.Shiitake)[0]; Drag(At(t), Screen(plate7), 40, 10); Still(80); var u = Of(MeatLarder.Kind.Shiitake)[1]; Drag(At(u), Screen(l.Pot + new Vector3(0, MeatLarder.Tall, 0)), 40, 10); Still(200); Shot("f-glass"); bool after7 = spot == Kettle, stay = roasting is null; string five7 = ""; bool ok7 = true; foreach (var (there7, g, name7) in new[] { (l.Pot, Kettle, "pot"), (plate7, Plate, "plate"), (new Vector3(f.Middle.X, f.Ground, f.Middle.Y), Blaze, "fire"), (new Vector3(-.10f, soft.BoardTop, .05f), Rock, "rock"), (new Vector3(l.Leaves.X, f.Ground, l.Leaves.Y), Herbs, "leaves") })
            {
                bool came = Look(there7); Shot("f-near-" + name7); bool right = came && roasting?.Grain == g; Tap(B(110)); Still(120); right &= roasting is null && scene.Distance > 1.2f; Shot("f-spot-" + name7); ok7 &= right; five7 += $" {name7} {right}";
            }
            Tap(new(.80f, .90f)); Still(5); bool gone7 = roasting is null; Say2($"let go over the pot the pot was the last place {after7}; brought near and back:{five7}; a tap on nothing moves nothing {gone7}", ok7 && stay && after7 && gone7); }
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
        while (MeatGuest.All[guests % MeatGuest.All.Length].Name != "きのこ採りの名人") guests++; guest = MeatGuest.All[guests % MeatGuest.All.Length]; if (scene.Dish is { } table9) table9.Guest = guests; Serve7((s, c) => { foreach (var t in s) On7(t, 1, .7f, .15f); }); HandOver(); Still(200); var kept7 = new MeatBook(Path.Combine(output!, "book")).Pages; Say2($"in the book on the disk: \"{kept7.LastOrDefault()?.Goal}\", as wished {kept7.LastOrDefault()?.Met}, {kept7.LastOrDefault()?.Stars} stars", kept7.Count == 1 && kept7[0] is { Met: true, Stars: 3 } p7 && p7.Goal == guest.Wish);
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
        Home(); Drag(At(cress[0]), Screen(plate6 + new Vector3(.06f, 0, .0f)), 50, 10); Still(100); bool wide8 = roasting is null; Tap(Screen(plate6 + new Vector3(-.02f, 0, .06f))); Still(100); wide8 &= roasting is null; Look(plate6); Say2($"the eye stayed, also when the plate was tapped, {wide8}; two fingers bring it close: {scene.Distance:F2} m", wide8 && roasting?.Grain == Plate); Shot("l-plate"); Home(); bool took8 = Dust9(Season.Salt, At(shii[0]), 60, 0, "l-salt"); Say2($"held for a second or so: {shii[0].Salt:F2} g on it, gauge {dosed:F2}, taken and laid down {took8}", took8 && shii[0].Salt > .02f && dosed > 0); foreach (var t in shii[1..]) Dust9(Season.Salt, At(t), 30); Look(plate6);
        Home(); Vector2 Seat8() => Screen(new(scene.Dish!.Seat!.Value.X, scene.Dish.SeatTop, scene.Dish.Seat.Value.Y)); { string who = guest.Name; Drag(Screen(plate6 + new Vector3(-.098f, .01f, .045f)), Seat8(), 50, 20); Still(260); Shot("l-given"); Console.WriteLine($"     {served?.Title}, {string.Join(" / ", served?.Lines ?? [])}"); Say2($"{who} got it: \"{served?.Reply}\", {served?.Stars} stars, as wished {served?.Page.Met}; pages {book!.Pages.Count}", served is { Eating: true, Stars: <= 2, Page.Met: false } && pictured && book.Pages.Count == 1); int before5 = l.Things.Count; Tap(B(1690)); Still(70); Shot("l-next"); Say2($"the next guest: {guest.Name}; plate empty {!Served()}, finds {before5} to {l.Things.Count}, seen from afar {roasting is null}", guest.Name != who && served is null && !Served() && l.Things.Count == 8 && l.Things.All(t => t.Cooked == 0) && roasting is null); } Still(60);
        // The pot goes over the fire with its water, then meat, mushroom and herbs go in.
        Drag(Screen(l.Pot + new Vector3(0, .06f, 0)), Screen(net), 60, 60); Still(260); { Shot("l-cold"); Still(60 * 11); Shot("l-warm"); } Say2($"the pot stands on the grate: {l.Hot}, {(l.Pot.Y - f.Top) * 1000:F0} mm above it, water {l.Temperature:F0} degrees", l.Hot && roasting is null); Shot("l-pot"); float afar = scene.Distance; int drawnIn = 0; Home(); Shot("l-camp");
        int[] fit = [.. new[] { three, two, one }.Where(Fits)]; Console.WriteLine($"     fits: {string.Join(" ", new[] { roast, one, two, three }.Select(g => $"{Grams(g):F0} g {Fits(g)}"))}"); int into = fit.FirstOrDefault(-1); if (into >= 0) { Drag(On(into), Screen(l.Pot + new Vector3(0, MeatLarder.Tall, 0)), 60, 50); Still(240); Shot("l-meat"); Say2($"meat in the pot: {l.Potted.Contains(soft.PieceOf(into))}, {(Mean(into).Y - l.Pot.Y) * 1000:F0} mm above its foot, {l.MeatGrams:F0} g", l.Potted.Contains(soft.PieceOf(into)) && Mean(into).Y < l.Rim); if (roasting is not null || scene.Distance != afar) drawnIn++; Home(); }
        var rest = l.Things.Where(t => !(t.What == MeatLarder.Kind.Shiitake)).Take(4).ToArray(); foreach (var t in rest) { Drag(At(t), Screen(l.Pot + new Vector3((Array.IndexOf(rest, t) - 1.5f) * .03f, MeatLarder.Tall, 0)), 50, 10); Still(90); if (roasting is not null || scene.Distance != afar) drawnIn++; Home(); } Say2($"the eye went to the pot by itself {drawnIn} times", drawnIn == 0); Say2($"finds in the pot: {l.Things.Count(l.Inside)} of {rest.Length}", rest.All(l.Inside));
        Tap(Screen(l.Pot + new Vector3(0, .02f, MeatLarder.Inner))); Still(100); bool wide9 = roasting is null; Look(l.Pot); Shot("l-start"); Say2($"a tap on the pot leaves the eye {wide9}, two fingers bring it close: {scene.Distance:F2} m", wide9 && roasting?.Grain == Kettle && scene.Distance < .7f); for (int n = 0; n < 60 * 42; n++) Frame(); Shot("l-boil"); Say2($"after 45 s: {l.Temperature:F0} degrees, boiled {l.Boiled:F0} s, broth {l.Flavour:F2}, meat core {(into < 0 ? 0 : scene.Heat.Peak[into]):F0}, finds {string.Join(" ", l.Things.Select(t => $"{t.Cooked:F1}"))}", l.Temperature > 98 && l.Flavour > .4f && rest.All(t => t.Cooked > .9f));
        Home(); Dust9(Season.Salt, Screen(l.Pot with { Y = l.Surface }), 130, 0, "l-potsalt"); Say2($"salted: {l.Seasoned:F2}, gauge {dosed:F2}", l.Seasoned is > .25f and < 1.6f); Home(); Drag(Screen(l.Pot + new Vector3(0, .02f, MeatLarder.Inner)), Seat8(), 60, 30); Still(260); Shot("l-stew"); Say2($"carried to the guest: {served?.Title}, {served?.Stars} stars, {string.Join(" / ", served?.Lines ?? [])}", served is { Pot: true, Eating: true });
Shot("l-thanks"); Say2($"{guest.Name} got it: \"{served?.Reply}\", {served?.Stars} stars, as wished {served?.Page.Met}; pages {book.Pages.Count}", served is { Page.Met: true, Stars: >= 1 } && book.Pages.Count == 2);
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
    Drag(On(one), Screen(new(f.NetMiddle.X, f.Top, f.NetMiddle.Y)), 60); Shot("2-carried"); Still(220); var lies = Mean(one); { var on3 = Screen(lies); bool far2 = roasting is null; Look(lies); on3 = Screen(lies); Shot("2a-close"); Say2($"laid on the grate the eye stays {far2}; brought near one sees it close by: {scene.Distance:F2} m, at {on3.X:F2} {on3.Y:F2}", far2 && Close() && Vector2.Distance(on3, new(.5f, .5f)) < .12f); } Back("the grate"); Say2($"a slice laid on the grate: {f.OnNet(lies)}, {(lies.Y - f.Top) * 1000:F0} mm above it", f.OnNet(lies) && held is null);
    var coals = new Vector3(f.Middle.X - .02f, 0, f.Middle.Y + .06f); { var a2 = On(two); To(PointerEventKind.Move, a2); To(PointerEventKind.Down, a2); Frame(); Frame(); Shot("2b-touched"); To(PointerEventKind.Cancel, a2); Frame(); } Drag(On(two), Screen(coals with { Y = f.Embers(coals.X, coals.Z) }), 60); Still(230); lies = Mean(two); bool far3 = roasting is null; Look(lies); Shot("2c-close"); Say2($"the embers too: {far3}, {scene.Distance:F2} m", far3 && Close()); Back("the embers"); Say2($"a slice laid on the embers: over them {f.Over(lies)}, {(lies.Y - f.Embers(lies.X, lies.Z)) * 1000:F0} mm above them", f.Over(lies) && lies.Y < f.Top - .02f && lies.Y > f.Embers(lies.X, lies.Z)); Shot("3-embers");
    // The knife.
    float far1 = scene.Distance; var knife = Lying(); Tap(Screen(Vector3.Lerp(knife.A, knife.B, .5f))); Say2($"a tap takes up the knife: {armed}", armed); var long1 = Mean(roast); var across = Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, .25f)); int pieces = soft.Pieces.Count;
    Still(80); bool all4 = Lumps().Where(l => l.High > scene.BoardTop && l.At.All(p => MathF.Abs(p.X) < soft.BoardHalf.X)).All(l => l.At.All(p => Seen(p) is { X: > .02f and < .98f, Y: > .02f and < .98f })); Say2($"that alone brings the eye straight above the meat: {scene.Pitch * 57.3f:F0} degrees, {far1:F2} -> {scene.Distance:F2} m, all of it on the rock in the picture: {all4}", Above() && scene.Pitch > 1.25f && all4);
    while ((tick - taken) % 144 != 66) Frame(); Shot("4-0-shown"); Tap(On(roast)); Still(90); Shot("4a-above"); var seen = Screen(Mean(roast)); Say2($"a press on the meat brings the eye straight above it: {scene.Pitch * 57.3f:F0} degrees, {far1:F2} -> {scene.Distance:F2} m, it lies at {seen.X:F2} {seen.Y:F2}", scene.Pitch > 1.25f && scene.Distance < .7f && Vector2.Distance(seen, new(.5f, .5f)) < .1f && armed);
    // Strokes as people draw them: careless about where they begin and end. Each has to do what it shows.
    void Slide(Vector2 a, Vector2 b, int n) { for (int k = 1; k <= n; k++) { To(PointerEventKind.Move, Vector2.Lerp(a, b, k / (float)n)); Frame(); } }
    var was = new int[volume.Inside.Length]; void Cut(string name, int grain, Vector2 from, Vector2 to, bool parts = true)
    {
        if (Mean(grain) is var lies2 && Screen(lies2) is var seen2 && (seen2.X is < .02f or > .98f || seen2.Y is < .02f or > .98f)) { Tap(new(150 / 1920f, 975 / 1080f)); Still(90); Tap(Screen(Vector3.Lerp(Lying().A, Lying().B, .5f))); Still(90); } /* out of the picture no finger reaches it: the knife is laid down and taken up again */ if (Vector2.Distance(Screen(Mean(grain)), new(.5f, .5f)) > .12f) { Tap(On(grain)); Still(90); } var m = Screen(Mean(grain)); from = Vector2.Clamp(m + from, new(.15f, .04f), new(.97f, .96f)); to = Vector2.Clamp(m + to, new(.15f, .04f), new(.97f, .96f)); for (int i = 0; i < was.Length; i++) was[i] = volume.Inside[i] ? soft.PieceOf(i) : -1; int links = volume.CutLinks, before2 = soft.Pieces.Count; float yaw2 = scene.Yaw;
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
    if (speared >= 0) { Drag(On(speared), Screen(new(f.Middle.X - .03f, f.Top, f.Middle.Y + .10f)), 70, 30); Still(220); Say2($"carried to the fire it stands there: {stick.Now}", stick.Now == MeatSpit.Hold.Planted); { bool far4 = roasting is null; Look(Mean(speared)); var m4 = Screen(Mean(speared)); Shot("6a-close"); Say2($"the eye stays {far4}, brought near one sees it close by: {scene.Distance:F2} m, at {m4.X:F2} {m4.Y:F2}", far4 && Close() && Vector2.Distance(m4, new(.5f, .5f)) < .25f); float r0 = stick.Roll; var held4 = On(speared); Drag(held4, held4 + new Vector2(.15f, 0), 30); Still(60); Say2($"drawn sideways it rolls under the finger: {(stick.Roll - r0) * 57.3f:F0} degrees, still there: {stick.Now}", MathF.Abs(stick.Roll - r0) > 1.5f && stick.Now == MeatSpit.Hold.Planted && Close()); } float roll = stick.Roll; Tap(On(speared)); Still(60); Say2($"a tap turns it: {(stick.Roll - roll) * 57.3f:F0} degrees", MathF.Abs(stick.Roll - roll - MathF.PI / 2) < .1f); Shot("6-planted"); Back("the stick"); }
    // Drawn down to the edge of the picture nothing is eaten; it lies where it was let go.
    int slice = Grams(roast) < 250 ? roast : Enumerable.Range(0, volume.Inside.Length).First(i => volume.Inside[i] && volume.Kind![i] == 4 && soft.PieceOf(i) != soft.PieceOf(roast)); var home = Mean(slice); double before = Grams(slice); Drag(On(slice), new(.5f, .97f), 60, 10); Still(160); Shot("7-down"); Say2($"nothing is eaten: {meal.Bites} bites, {before:F0} -> {Grams(slice):F0} g", meal.Bites == 0 && Math.Abs(Grams(slice) - before) < .1); Drag(On(slice), Screen(home + new Vector3(0, .02f, 0)), 50, 10); Still(120); Say2($"and it is taken back: {Vector3.Distance(home, Mean(slice)) * 1000:F0} mm from where it lay", Vector3.Distance(home, Mean(slice)) < .04f);
    int strewn = scene.Dish!.Strewn; var salt = Screen(scene.Dish.Heap); To(PointerEventKind.Down, salt); Frame(); var over1 = On(slice); for (int n = 0; n < 60; n++) { To(PointerEventKind.Move, Vector2.Lerp(salt, over1, Math.Min(1, n / 25f)) + new Vector2(.01f * MathF.Sin(n), 0)); Frame(); } To(PointerEventKind.Up, over1); Still(60); Say2($"salt from the heap falls on it: {scene.Dish.Strewn - strewn} grains, {scene.Dish.OnMeat} on meat", scene.Dish.OnMeat > 0);
    float grate = 0, bedded = 0; for (int n = 0; n < 60 * 50; n++) { if (n == 60 * 20) { (grate, bedded) = (Hottest(one, scene.Heat.Brown), Hottest(two, scene.Heat.Brown)); Tap(On(one)); } if (n == 60 * 23) { bool far5 = roasting is null; Shot("8a-far"); Look(new(f.Middle.X, f.Top, f.Middle.Y - .01f), .60f); bool all5 = new[] { one, two, speared }.Where(g => g >= 0).All(g => Screen(Mean(g)) is { X: > .1f and < .9f, Y: > .1f and < .9f }); Say2($"turned over on the grate the eye stays {far5}; the whole fire brought near: {scene.Distance:F2} m, all of it in the picture {all5}", far5 && roasting?.Grain == Blaze && Close() && all5); Shot("8b-close"); Back("it"); if (speared >= 0) { Tap(On(speared)); Still(30); Look(Mean(speared)); } } if (n == 60 * 49) { if (speared >= 0) { Shot("8c-close"); Say2($"the stick is watched again: {scene.Distance:F2} m", Close()); Tap(new(.06f, .30f)); } } if (n % 600 == 599) { Console.WriteLine($"  {(n + 1) / 60} s: grate {Hottest(one, scene.Heat.Brown):F2}, embers {Hottest(two, scene.Heat.Brown):F2}, stick {(speared < 0 ? 0 : Hottest(speared, scene.Heat.Brown)):F2}, rock {Hottest(slice, scene.Heat.Brown):F2}"); Console.WriteLine($"     stick at {stick.Angle:F2} rad, {stick.Far * 100:F1} cm; meat {Mean(speared) - new Vector3(f.Middle.X, f.Ground, f.Middle.Y)}, warmest {Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(speared)).Max(i => scene.Heat.Temperature[i]):F0}, aside {aside.Contains(soft.PieceOf(speared))}"); Shot($"8-{(n + 1) / 60}s"); } Frame(); }
    Say2($"after 50 s: brown on the grate {grate:F2} at 20 s and {Hottest(one, scene.Heat.Brown):F2} once turned over, on the embers {bedded:F2} and {Hottest(two, scene.Heat.Brown):F2}, on the stick {Hottest(speared, scene.Heat.Brown):F2}, raw on the rock {Hottest(slice, scene.Heat.Brown):F2}; none was taken away: {f.OnNet(Mean(one))}, {f.Over(Mean(two))}", grate > .2f && Hottest(speared, scene.Heat.Brown) > .03f && bedded > grate && Hottest(slice, scene.Heat.Brown) < .1f && f.OnNet(Mean(one)) && f.Over(Mean(two)));
    if (speared >= 0) { Back("the fire"); Drag(On(speared), Screen(new(scene.Dish.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y)), 70, 40); Still(260); Say2($"from the stick to the plate: {scene.Dish.Over(Mean(speared))}, stick {stick.Now}", scene.Dish.Over(Mean(speared)) && !stick.Loaded); { bool far6 = roasting is null; Look(Mean(speared)); var m6 = Screen(Mean(speared)); Say2($"the eye stays {far6}, brought near one sees the plate close by: {scene.Distance:F2} m, the meat at {m6.X:F2} {m6.Y:F2}", far6 && Close() && roasting?.Grain == Plate && Vector2.Distance(m6, new(.5f, .5f)) < .25f); Shot("8n-plate"); }
        // The roast is sliced where it lies, on the plate; the rock is a button away.
        int salt5 = scene.Dish.OnMeat; var heap5 = Screen(scene.Dish.Heap); To(PointerEventKind.Down, heap5); Frame(); var over5 = On(speared); for (int n = 0; n < 60; n++) { To(PointerEventKind.Move, Vector2.Lerp(heap5, over5, Math.Min(1, n / 25f)) + new Vector2(.01f * MathF.Sin(n), 0)); Frame(); } To(PointerEventKind.Up, over5); Still(40); Say2($"salted there: {scene.Dish.OnMeat - salt5} grains more on meat, the view stays: {Close()}", scene.Dish.OnMeat > salt5 && Close());
        { var cut5 = FreeButtons().First(b => b.Text == "皿の上を切る").At; Tap(new((cut5.X + 90) / 1920f, (cut5.Y + 45) / 1080f)); } Still(100); var m5 = Screen(Mean(speared)); Say2($"the knife goes to the roast on the plate: {armed}, {plating}, at {m5.X:F2} {m5.Y:F2}", armed && plating && Vector2.Distance(m5, new(.5f, .5f)) < .25f); Shot("8p-plate"); int parts5 = soft.Pieces.Count;
        for (int n = 0; n < 2; n++) { var big5 = Lumps().Where(u => scene.Dish.Over(new(Inner2(u).X, scene.Dish.Floor, Inner2(u).Y))).MaxBy(u => u.At.Length)!; var c5 = Seen(Inner2(big5)); To(PointerEventKind.Down, c5 - new Vector2(.01f, .25f)); Frame(); Slide(c5 - new Vector2(.01f, .25f), c5 + new Vector2(.01f, .25f), 16); To(PointerEventKind.Up, c5 + new Vector2(.01f, .25f)); Frame(); while (chop is not null) Frame(); Still(40); }
        Still(240); { double wet5 = scene.Juice.Dish!.WetArea * 1e4, grams5 = scene.Juice.Dish.Grams; Say2($"its juice stands on the plate: {grams5:F1} g over {wet5:F0} square cm", grams5 > 1.5 && wet5 > 12); }
        Shot("8q-sliced"); var on5 = Lumps().Count(u => scene.Dish.Over(new(Inner2(u).X, scene.Dish.Floor, Inner2(u).Y))); Say2($"sliced there: {parts5} -> {soft.Pieces.Count} pieces, {on5} on the plate", soft.Pieces.Count == parts5 + 2 && on5 >= 3);
        Tap(new(380 / 1920f, 975 / 1080f)); Still(100); Say2($"the button leads to the rock: {!plating}", armed && !plating && Above()); Tap(new(150 / 1920f, 975 / 1080f)); Still(100); Say2($"laid down, the eye is back at the plate: {scene.Distance:F2} m", !armed && Close()); Shot("8r-served");
        // One slice is put in order: carried over the plate it stays there, carried off it the eye goes with it.
        int g5 = Lumps().First(u => scene.Dish.Over(new(Inner2(u).X, scene.Dish.Floor, Inner2(u).Y))).Grain; var p5 = Mean(g5); Drag(On(g5), On(g5) + new Vector2(.02f, -.10f), 30); Still(100); Say2($"a slice moved on the plate: {Vector3.Distance(p5, Mean(g5)) * 1000:F0} mm, the view stays: {Close()}", Vector3.Distance(p5, Mean(g5)) > .015f && scene.Dish.Over(Mean(g5)) && Close()); Back("the plate"); }
    int bites = meal.Bites; Drag(On(two), Screen(new(.05f, scene.BoardTop + .02f, .10f)), 60, 10); Still(100); Shot("9-char"); { var kept = gauge!.Kept; foreach (var g in kept.GroupBy(k => (int)k.Grams)) Console.WriteLine($"     {g.Key} g (said/took): " + string.Join(" ", g.Where((_, n) => n % 12 == 0).Select(k => $"{k.Said:F0}/{k.Took:F0}"))); var ms = gauge.Took.Order().ToArray(); Console.WriteLine($"     reading the meat four times a second: median {ms[ms.Length / 2]:F2} ms, most {ms[^1]:F2} ms"); var off = kept.Where(k => k.Took >= 3).Select(k => MathF.Abs(k.Said - k.Took) / k.Took).Order().ToArray(); Say2($"the time said and the time it took (said/took): {off.Length} readings, half of them within {(off.Length > 0 ? off[off.Length / 2] : 9) * 100:F0} percent", off.Length > 20 && off[off.Length / 2] < .35f); } Say2($"out of the embers to the rock: {Floor(Mean(two)) == scene.BoardTop}, {meal.Bites - bites} bites", Floor(Mean(two)) == scene.BoardTop && meal.Bites == bites);
    Tap(new(1822 / 1920f, 74 / 1080f)); Shot("10-help"); Say2("the question mark explains", helping); Tap(new(.5f, .5f)); Say2("and goes away", !helping); Tap(Screen(new(f.Middle.X + .05f, f.Ground, f.Middle.Y + .25f))); Frame(); Shot("11-near"); Still(90); Say2($"a tap on nothing moves nothing: {scene.Distance:F2} m, said \"{touched.Name}\"", scene.Distance == Wide.Distance && scene.Yaw == Wide.Yaw && touched is { Name: "", Hit: false }); MapTouch(hand, "0", PointerEventKind.Down, PointerButton.Secondary, new(.5f, .6f)); for (int n = 1; n <= 20; n++) { MapTouch(hand, "0", PointerEventKind.Move, PointerButton.Primary, new(.5f + .005f * n, .6f)); Frame(); } MapTouch(hand, "0", PointerEventKind.Up, PointerButton.Secondary, new(.6f, .6f)); float turned3 = scene.Yaw - Wide.Yaw; Tap(new(.70f, .85f)); Still(120); Say2($"turned by {turned3 * 57.3f:F0} degrees, another tap brings it back: {(scene.Yaw - Wide.Yaw) * 57.3f:F1}", MathF.Abs(turned3) > .05f && MathF.Abs(scene.Yaw - Wide.Yaw) < .001f);
    float edge = scene.Target.X; var from9 = On(one); To(PointerEventKind.Move, from9); To(PointerEventKind.Down, from9); Frame(); for (int n = 1; n <= 100; n++) { To(PointerEventKind.Move, Vector2.Lerp(from9, new(.03f, .45f), Math.Min(1, n / 40f))); Frame(); } for (int n = 1; n <= 40; n++) { To(PointerEventKind.Move, Vector2.Lerp(new(.03f, .45f), new(.62f, .33f), n / 40f)); Frame(); } Still(40); To(PointerEventKind.Up, new(.62f, .33f)); Still(120); Say2($"carried to the left edge the view goes along, {(edge - scene.Target.X) * 100:F0} cm, and the meat lies on the rock: {Floor(Mean(one)) == scene.BoardTop}", edge - scene.Target.X > .2f && Floor(Mean(one)) == scene.BoardTop); Shot("12-edge"); shaping.Sort(); Console.WriteLine($"outline: {shaping.Count} times, median {shaping[shaping.Count / 2]:F2} ms, p95 {shaping[shaping.Count * 95 / 100]:F2} ms"); File.WriteAllText(Path.Combine(output!, "report.txt"), report.ToString()); return all;
}

// One sixtieth of a second for the meat, the turning and, ten times a second, the heat.
// The meat moves while the picture is still being put together; what else the picture shows waits until it is.
void Live(ManualResetEventSlim? gathered = null)
{
    if (turning is { } t) { if (!soft.Holding || t.Tick > HeatChecks.Turning) { soft.Release(); turning = null; } else { var (to, turn) = HeatChecks.TurnAt(t.Tick, t.From, t.Axis); soft.MoveHand(to); soft.TurnHand(turn); turning = t with { Tick = t.Tick + 1 }; } }
    if (turning is not null || held is { Settling: > 0 }) (calming, landing6) = (turning is not null ? 40 : 10, 150); else { if (calming > 0) calming--; if (landing6 > 0) landing6 = soft.AllAsleep ? 0 : landing6 - 1; } scene.Turns = MeatKitchen.Hunt && calming > 0; scene.Lands = MeatKitchen.Hunt && landing6 > 0; bool waits = served is not null || scene.Turns; /* while a dish is looked at and tasted, nothing cooks on: it is judged as it was */ if (scene.Larder is { } larder) larder.Waits = waits;
    meal.Step(); foreach (var one in scene.Spits) one.Step(); long lap = Lag.Now; soft.Step(); Lag.Lap("[motion]", ref lap); gathered?.Wait(); Lag.Lap("[held up]", ref lap); PoleTick7(true); scene.StepHides(); Lag.Lap("[hide]", ref lap); scene.Flow(MeatSoft.StepTime); if (!waits) cooking += MeatSoft.StepTime;
    if (free && !waits && (pole7?.Occupied != true || scene.Heat.ActiveGrains != 0 || gauge?.Lumps.Count > 0))
        gauge?.Step(Cooks, speed);
    if (cooking > .0999f) { float past = cooking * speed * (night?.Pace ?? 1); cooking = 0; if (MeatKitchen.Hunt) scene.CookSlowly(past); else scene.Cook(past); } if (MeatKitchen.Hunt && !scene.Turns) scene.CookOn();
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
        window.PumpEvents(); double moved = step?.Result ?? 0; long t0 = Stopwatch.GetTimestamp(); scene.Ready(); sound.Step(scene.Heat.Vents, 1 / 60f, scene.Juice.Sizzle + (scene.Larder?.Sizzle ?? 0)); var gathered = new ManualResetEventSlim(); step = Task.Run(() => { long s = Stopwatch.GetTimestamp(); Live(gathered); return Stopwatch.GetElapsedTime(s).TotalMilliseconds; }); scene.Follow(); double shape = Stopwatch.GetElapsedTime(t0).TotalMilliseconds; long t1 = Stopwatch.GetTimestamp(); var input = scene.Frame(tick++, null); if (frame >= 60) build.Add(Stopwatch.GetElapsedTime(t1).TotalMilliseconds); gathered.Set(); var shown = Show(input, hashes);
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
    if (walk > 1000) return []; var stage = MeatStage.All[t.At]; int n = walk - 100; if (stage.Start != "camp" && walk < 100) { walk = 100; n = 0; }
    if (n == 40) { string now = string.Join(' ', new[] { hunting ? "hunt" : mode, MeatFlank.On ? "--anywhere 55" : "", MeatFlank.Hip ? "--hip" : "", leg && mode == "play" ? "--leg" : "", furred && mode == "play" ? "--hide" : "", skinned && !furred ? "--skin" : "", kindle && mode == "play" ? "--kindle" : fire && mode == "play" ? "--fire" : "" }.Where(w => w.Length > 0)); t.Say($"{stage.Name}: runs as {now}", now == stage.Start); photo = $"stage-{t.At}"; if (mode == "night") Tap(960, 540); }
    if (mode == "play" && !kindle)
    {
        Vector3 mean = default; int many = 0; if (n is 44 or >= 60 and <= 90 or 200) { foreach (int i in volume.Some(97)) if (volume.Inside[i]) { mean += soft.At(i); many++; } mean /= many; } var on = Screen(mean) * new Vector2(1920, 1080);
        if (n == 50) { Tap(880, 1030); fallen = soft.Pieces.Count; sheeted = scene.Skin?.Points ?? 0; } if (n == 60) { To(PointerEventKind.Move, on.X + 20, on.Y - 330); To(PointerEventKind.Down, on.X + 20, on.Y - 330); } if (n is > 60 and <= 90) To(PointerEventKind.Move, on.X + 20, on.Y - 330 + (n - 60) * 22); if (n == 91) To(PointerEventKind.Up, on.X + 20, on.Y + 330);
        if (n == 150) { if (skinned) t.Say($"{stage.Name}: the sheet is scored with one finger, {sheeted} to {scene.Skin!.Points} points, the meat below stays whole {soft.Pieces.Count == fallen}", scene.Skin.Points > sheeted && soft.Pieces.Count == fallen); else t.Say($"{stage.Name}: cut with one finger, {fallen} to {soft.Pieces.Count} lumps", soft.Pieces.Count > fallen); photo = $"stage-{t.At}-cut"; } if (n == 195) Tap(1060, 1030); if (n == 200 && !skinned) Tap(on.X + 90, on.Y); if (n == 204 && !skinned) t.Say($"{stage.Name}: turned over by a press {turning is not null}", turning is not null);
    }
    if (hunting) { if (n == 60) { Tap(1766, 86); t.At++; } if (n > 60) walk = 1000; }
    else if (free) { if (n == 60) Tap(1822, 86); if (n == 70) photo = "stage-0-help"; if (n == 75) { Tap(876, 830); t.At++; walk = 0; } }
    else { if (n == 330) Tap(168, 1030); if (n == 340) { t.Say($"{stage.Name}: asks before it is left {asking}", asking); photo = $"stage-{t.At}-ask"; } if (n == 350) { Tap(196, 1030); t.At++; } }
    return [.. list];
}

void Play()
{
#if !WEB
    _ = Task.Run(() => { foreach (string _ in MeatSound.Prepare()) { } }); // each set of sounds is made once; on first use it would hold a picture up
#endif
    scene.InTurns = true; sound = new(true, args.Contains("--mute")); if (!free) { sound.Forest(.7f); sound.Music.Scene(MusicScene.CookA); } var hand = new Hand(); float wheel = 0; window.PresentationWheel += d => wheel += d; double owed = 0; scene.Distance = .85f; scene.Target = new(.17f, -.03f, 0); scene.Yaw = .30f; long last = Stopwatch.GetTimestamp(); Task? moving = null; if (free) NewCamp(); else if (evening) NewNight(); else if (scene.Kindle is not null) (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = scene.Kindle.View;
#if WEB
    Once = Round; // a page may not be kept waiting: it calls for every picture itself
#else
    if (args.Contains("--steps")) MemoryMap.Step("the deer made");
    if (args.Contains("--rate")) Rate(); else while (window.IsOpen && Round()) { }
    moving?.Wait();
#endif
#if !WEB
    // How evenly the pictures come while meat roasts: at each place for five seconds, then drawn along from end to end.
    // The stage of the deer, everything as a hand does it: pictures in time, then what the GPU needs for each place.
    void Slowly(string name, int many, Action<int> each)
    {
        // The same row, with what each part of a picture took: once for the pictures in time, once for the late ones.
        var rows9 = new List<(double All, Dictionary<string, double> Parts)>(); long was = Stopwatch.GetTimestamp();
        for (int n = 0; n < many; n++) { Lag.Begin(); var pause = GC.GetTotalPauseDuration(); var jit = System.Runtime.JitInfo.GetCompilationTime(); long t = Stopwatch.GetTimestamp(); each(n); Lag.Lap("hand", ref t); Round(); Lag.Add("(first use)", (System.Runtime.JitInfo.GetCompilationTime() - jit).TotalMilliseconds); long now = Stopwatch.GetTimestamp(); Lag.Add("(collections)", (GC.GetTotalPauseDuration() - pause).TotalMilliseconds); var took9 = Lag.End(); if (n >= 10) rows9.Add(((now - was) * 1000.0 / Stopwatch.Frequency, took9)); was = now; }
        var sorted = rows9.Select(q => q.All).Order().ToArray(); var late = rows9.Where(q => q.All > 20).ToList(); var fine9 = rows9.Where(q => q.All <= 20).ToList(); string Mean(List<(double All, Dictionary<string, double> Parts)> of) => of.Count == 0 ? "none" : $"{of.Average(q => q.All):F1} = " + string.Join(", ", Lag.Names.Select(k => (k, v: of.Average(q => q.Parts.GetValueOrDefault(k)))).Where(q => q.v >= .3).Select(q => $"{q.k} {q.v:F1}"));
        Console.WriteLine($"{name}: median {sorted[sorted.Length / 2]:F1}, p95 {sorted[(int)(sorted.Length * .95)]:F1}, worst {sorted[^1]:F1} ms, over 20 ms {late.Count} of {sorted.Length}\n    in time {Mean(fine9)}\n    late    {Mean(late)}"); if (late.Count > 0) Console.WriteLine($"    worst   {Mean([late.MaxBy(q => q.All)])}");
    }
    void RateHunt()
    {
        void Row(string name, int many, Action<int> each) { if (args.Contains("--slow")) { Slowly(name, many, each); return; } var all9 = new List<double>(); var pause9 = GC.GetTotalPauseDuration(); var (g0, g2) = (GC.CollectionCount(0), GC.CollectionCount(2)); long was = Stopwatch.GetTimestamp(); for (int n = 0; n < many; n++) { each(n); Round(); long now = Stopwatch.GetTimestamp(); if (n >= 10) all9.Add((now - was) * 1000.0 / Stopwatch.Frequency); was = now; } all9.Sort(); Console.WriteLine($"{name}: median {all9[all9.Count / 2]:F1}, p95 {all9[(int)(all9.Count * .95)]:F1}, worst {all9[^1]:F1} ms, over 20 ms {all9.Count(v => v > 20)} of {all9.Count}" + (args.Contains("--pauses") ? $"; {GC.CollectionCount(0) - g0} collections, {GC.CollectionCount(2) - g2} of them full, {(GC.GetTotalPauseDuration() - pause9).TotalMilliseconds:F0} ms" : "")); }
        void Touch(PointerEventKind kind, Vector2 at) { moving?.Wait(); MapTouch(hand, "0", kind, PointerButton.Primary, at); } Vector2 At(int grain) => Screen(Mid5(soft.PieceOf(grain)) + new Vector3(0, .006f, 0)); void Press(string name, Func<Vector2> at, int many = 120) => Row(name, many, n => { if (n == 10) Touch(PointerEventKind.Down, at()); if (n == 13) Touch(PointerEventKind.Up, hand.Last); });
        void Draw(string name, Func<Vector2> from, Func<Vector2> to, int steps, int many) { Vector2 a = default, b = default; Row(name, many, n => { if (n == 10) { a = from(); b = to(); Touch(PointerEventKind.Down, a); } else if (n > 10 && n <= 10 + steps) Touch(PointerEventKind.Move, Vector2.Lerp(a, b, (n - 10) / (float)steps)); else if (n == 40 + steps) Touch(PointerEventKind.Up, b); }); }
        if (MeatFlank.On)
        {
            // Measure each gesture separately.
            for (int n = 0; n < 60; n++) Round(); var set6 = scene.Kitchen!.LoinSet; Vector2 On(double x, double turn) => Screen(set6.To + Vector3.Transform(MeatFlank.Place(x, turn) - set6.From, set6.Turn)); Vector2 Blade() { var l = Lying(); return Screen(Vector3.Lerp(l.A, l.B, .4f) + Flat5(l.Along)); }
            void Way(string name, Func<Vector2[]> way, int still = 40) { Vector2[] w = []; Row(name, 70 + still + 10, n => { if (n == 10) { w = way(); Touch(PointerEventKind.Down, w[0]); } else if (n is > 10 and <= 70) Touch(PointerEventKind.Move, Along(w, (n - 10) / 60f)); else if (n == 71) Touch(PointerEventKind.Up, w[^1]); });
                if (solving6 is not null) Row("finishing the preview", 180, _ => { });
                if (solving6 is not null) throw new InvalidOperationException("Preview still pending");
            }
            static Vector2 Along(Vector2[] w, float s) { float at = s * (w.Length - 1); int n = Math.Min(w.Length - 2, (int)at); return Vector2.Lerp(w[n], w[n + 1], at - n); }
            Vector2[] Ring(double x, double turn, double wide, double high) => [.. Enumerable.Range(0, 41).Select(k => On(x + wide * Math.Cos(Math.Tau * k / 40), turn + high * Math.Sin(Math.Tau * k / 40) / .1))];
            Row("the whole deer", 100, _ => { }); Press("closer to the deer", () => Screen(set6.To)); Row("near the deer", 100, _ => { });
            void Mem(string when, bool deep = false) { if (!args.Contains("--memory")) return; moving?.Wait(); MemoryMap.Say(when, ((Action)Rate).Target, deep && args.Contains("--deep")); }
            Mem("at the start", true); if (args.Contains("--start")) goto spent;
            if (args.Contains("--pole") && pole7 is { } poleRate)
            {
                void Footprint(string name)
                {
                    moving?.Wait();
                    Console.WriteLine($"{name}, managed {GC.GetTotalMemory(false) / 1e6:F1} MB, " +
                        string.Join(" ", Shell($"footprint -p {Environment.ProcessId}").Split('\n').Where(l => l.Contains("Footprint")).Select(l => l.Trim())));
                    Mem(name);
                }
                Footprint("before mounting");
                var button = Sides6().Single(b => b.Text == "丸焼きにする").At;
                var point = new Vector2((button.X + button.Width / 2) / 1920, (button.Y + button.Height / 2) / 1080);
                Press("mounting the whole deer", () => point, 121);
                if (poleRate.Busy) Row("finishing the bindings", 64, _ => { });
                Footprint("after mounting");
                if (poleRate.Busy || !poleRate.Occupied) throw new InvalidOperationException("Mounting failed");
                for (int n = 0; glide != null && n < 300; n++) Round();
                Press("turning the handle", () => Screen(poleRate.Handle), 30);
                if (!poleRate.Auto) throw new InvalidOperationException("Handle missed");
                Row("whole deer turning for ten seconds", 610, _ => { });
                Footprint("after ten seconds");
                return;
            }
            if (args.Contains("--sawn"))
            {
                // The saw through the furry deer: the line, the cut, the big part drawn off, carried and turned over.
                Press("the saw taken", () => { var b = SawBox6(); return new((b.X + b.Width / 2) / 1920, (b.Y + b.Height / 2) / 1080); }, 60);
                Way("the line of the saw", () => [On(-.02, -1.5), On(-.02, 0), On(-.02, 1.5)]);
                Row("sawing", 170, n => { if (n == 10 && Choices6() is { Count: > 0 } c) Touch(PointerEventKind.Down, new((c[0].At.X + 40) / 1920, (c[0].At.Y + 40) / 1080)); if (n == 13) Touch(PointerEventKind.Up, hand.Last); });
                if (raised6.Count == 0) throw new InvalidOperationException($"nothing came loose: {Hint6()}");
                int part9 = raised6[0].Grain; Draw("the furry half drawn off", () => At(part9), () => new(.74f, .70f), 60, 200); Row("it settles on the rock", 200, _ => { });
                Draw("the furry half moved on the rock", () => At(part9), () => At(part9) + new Vector2(.06f, .02f), 60, 150);
                goto spent;
            }
            if (Drawn6())
            {
                // As it is played: the line, the button, the knife along it, and what came loose.
                void Button(string name, int which) => Row(name, 170, n => { if (n == 10 && Choices6() is var c && c.Count > which) Touch(PointerEventKind.Down, new((c[which].At.X + 40) / 1920, (c[which].At.Y + 40) / 1080)); if (n == 13) Touch(PointerEventKind.Up, hand.Last); });
                if (Flow6())
                {
                    string right7 = Array.IndexOf(args, "--right") is >= 0 and var r7 && r7 + 1 < args.Length ? args[r7 + 1] : "";
                    if (right7 == "both") { Way("the belly line", () => [.. Enumerable.Range(0, 61).Select(k => On(-.25 + .35 * k / 60, .95))]); Button("the knife along the belly", 0); }
                    if (right7 == "belly") Way("opening the hide", () => [.. Enumerable.Range(0, 61).Select(k => On(-.25 + .35 * k / 60, .95))]); else if (right7 != "") Way("opening the hide", () => [.. Enumerable.Range(0, 61).Select(k => On(.17, -1 + 2.0 * k / 60))]); else
                    Way("opening the hide", () => [On(-.14, -1), On(-.14, .05), On(-.07, .05), On(-.07, -1)]);
                    Button("the knife through the hide", 0);
                    for (int n = 1; n <= 8 && HideStage6() && PullLine6().Length == 2; n++) Way($"drawing the hide off {n}", PullLine6, 60);
                    if (HideStage6()) throw new InvalidOperationException($"Hide remains: {scene.Skin!.Drawn}");
                    Mem("after the hide");
                }
                Way("drawing a ring", () => Ring(-.01, -.35, .045, .035)); Button("the knife along it", 0); Way("drawing the piece off", () => [On(-.01, -.35), new(.75f, .45f)], 90); Press("closer", () => Screen(set6.To)); if (!Flow6()) { Way("drawing a flap", () => [On(-.14, -1.0), On(-.14, .05), On(-.07, .05), On(-.07, -1.0)]); Button("the knife through the hide", 1); Way("drawing the hide off", () => [On(-.105, 0), On(-.105, -1.3) - new Vector2(.05f, 0)], 90); }
                if (args.Contains("--rack"))
                {
                    // Three ribs out of the side, bones and all.
                    (double X, double T)[] c = [(-.255, -.98), (-.175, -.98), (-.175, .98), (-.255, .98), (-.255, -.90)]; Way("a ring round the ribs", () => [.. Enumerable.Range(0, 121).Select(k => { double u = k / 120.0 * 4; int n = Math.Min(3, (int)u); u -= n; return On(c[n].X + (c[n + 1].X - c[n].X) * u, c[n].T + (c[n + 1].T - c[n].T) * u); })]); Button("the knife round the ribs", 0); Way("drawing the ribs off", () => [On(-.215, 0), On(-.215, 0) + new Vector2(.22f, .06f), Screen(new(-.14f, scene.BoardTop, .02f))], 120); Row("then", 100, _ => { }); Console.WriteLine($"ribs out {Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Sum(l => soft.RibsOf(soft.PieceOf(l.Grain)).Count)}"); goto spent;
                }
                Way("across the root of the leg", () => [.. Enumerable.Range(0, 71).Select(k => On(.060 + .008 * Math.Sin(k * .3), -1.7 + 3.4 * k / 70)).Select((p, k) => k < 4 ? p - new Vector2(.02f - k * .005f, 0) : k > 66 ? p + new Vector2((k - 66) * .005f, 0) : p)]); Button("the knife through the root", 0); Way("drawing the leg off", () => [On(.19, .1), On(.19, .1) + new Vector2(.30f, .18f), Screen(new(-.14f, scene.BoardTop, .02f))], 120); Row("then", 100, _ => { }); Console.WriteLine($"lumps out {Lumps().Count(l => Out5(soft.PieceOf(l.Grain)))}, leg off {soft.LegOff}"); goto spent;
            }
            if (args.Contains("--garbage")) { using (var g = new MemoryMap.Garbage()) { Row("near the deer, watched", 120, _ => { }); g.Say("standing by the deer", 120); } Press("the knife", Blade, 60); using (var g = new MemoryMap.Garbage()) { Way("a ring", () => Ring(-.01, -.35, .045, .035)); g.Say("cutting", 120); } goto spent; }
            if (args.Contains("--limb"))
            {
                // The leg cut off at the joint, laid on the rock and cut up there.
                Press("the knife", Blade, 60); Vector2[] Root() => [.. Enumerable.Range(0, 71).Select(k => On(.060 + .008 * Math.Sin(k * .3), -1.7 + 3.4 * k / 70)).Select((p, k) => k < 4 ? p - new Vector2(.03f - k * .0075f, 0) : k > 66 ? p + new Vector2((k - 66) * .0075f, 0) : p)];
                for (int n = 0; n < 4 && soft.Limb().Count == 0; n++) Way($"across the root, {n + 1}", Root); Press("the knife back", Blade, 60); Vector2 by = default;
                Row("the leg drawn off and held", 110, n => { if (n == 10) Touch(PointerEventKind.Down, by = On(.19, .1)); else if (n is > 10 and <= 70) Touch(PointerEventKind.Move, by + new Vector2(.005f, .003f) * (n - 10)); }); bool off = soft.LegOff;
                Row("the leg laid on the rock", 180, n => { if (n < 60) Touch(PointerEventKind.Move, Vector2.Lerp(hand.Last, Screen(new(-.14f, scene.BoardTop, .02f)), .12f)); else if (n == 60) Touch(PointerEventKind.Up, hand.Last); });
                Press("the knife, over the rock", Blade); if (soft.LegBones() is { } legs) { var hip = legs.Is[0]; Vector3 along = Vector3.Normalize((legs.Is[1] - hip) with { Y = 0 }), aside = new(-along.Z, 0, along.X); Vector2[] Line(Vector3 p, Vector3 q) => [Screen(p with { Y = scene.Target.Y }), Screen(q with { Y = scene.Target.Y })]; foreach (float o in new[] { .034f, -.034f }) Way($"along the bone, {o * 1000:F0} mm", () => Line(hip + aside * o - along * .20f, hip + aside * o + along * .20f)); Way("across it", () => Line(hip - aside * .12f, hip + aside * .12f)); }
                Row("then", 100, _ => { }); Console.WriteLine($"leg off {off}, lumps {Lumps().Count()}, hide points {scene.Skin!.Points}, drawn {scene.Skin.Drawn}, cells {soft.CellCount}"); Mem("the leg cut up", true);
                if (args.Contains("--memory")) { Press("the knife back", Blade, 60); Row("a pause", 60, _ => { }); Mem("the knife laid down"); for (int turn = 0; turn < 3; turn++) { Go5(Deer5); for (int n = 0; n < 100; n++) Round(); if (!armed) Press("the knife", Blade, 60); for (int n = 0; n < 4; n++) { double at = -.16 + .055 * n, high = -.5 + .35 * turn; Way($"a ring, {turn} {n}", () => Ring(at, high, .024, .022)); } Mem($"after {4 * turn + 4} rings more", turn == 2); } }
                goto spent;
            }
            Press("the knife", Blade, 60);
            Way("opening the hide", () => [On(-.07, -1.0), On(-.07, .05), On(.05, .05), On(.05, -1.0)]); Press("the knife back", Blade, 60); Way("drawing the hide off", () => [On(-.01, 0), On(-.01, -1.3) - new Vector2(.05f, 0)], 90);
            Press("the knife", Blade, 60); Way("round bare meat", () => Ring(-.01, -.35, .045, .035)); Way("round it again", () => Ring(-.01, -.35, .045, .035)); Way("round, through the hide", () => Ring(.10, -.5, .04, .035)); Way("round that again", () => Ring(.10, -.5, .04, .035)); Press("the knife back", Blade, 60);
            Way("drawing bare meat off", () => [On(-.01, -.35), new(.75f, .45f)]); Press("closer", () => Screen(set6.To)); Way("drawing the other off", () => [On(.10, -.5), new(.75f, .45f)]); Row("then", 100, _ => { });
            Console.WriteLine($"lumps out {Lumps().Count(l => Out5(soft.PieceOf(l.Grain)))}, hide left {scene.Skin!.Stuck(soft.PieceOf(loin))} of {scene.Skin.Points}, cells {soft.CellCount}"); goto spent;
        }
        for (int n = 0; n < 60; n++) Round(); var k = scene.Kitchen!; Vector2 Loin() => Screen(k.LoinSet.To); Vector2 Knife() { var l = Lying(); return Screen(Vector3.Lerp(l.A, l.B, .4f)); } Row("the whole deer", 120, _ => { }); Press("closer to the deer", Loin); Row("near the deer", 100, _ => { });
        for (int n = 0; n < 4 && scene.Skin!.Stuck(soft.PieceOf(loin)) > 0; n++) Draw($"drawing the hide off, {n + 1}", () => Loin() + new Vector2(.09f, 0), () => Loin() - new Vector2(.36f, 0), 50, 170); Press("back", () => new(.07f, .5f)); Press("the knife", Knife); Draw("round the loin", () => Loin() + new Vector2(-.12f, -.24f), () => Loin() + new Vector2(-.12f, .24f), 20, 170); Draw("from the deer to the rock", Loin, () => new(.45f, .75f), 50, 200); Press("the knife, over the rock", Knife);
        for (int n = 0; n < 2; n++) { var r = Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Select(l => soft.RibsOf(soft.PieceOf(l.Grain))).MaxBy(q => q.Count)!; if (r.Count < 2) break; int m = r.Count / 2; Vector3 a = (r[m - 1].A + r[m].A) / 2, b = (r[m - 1].B + r[m].B) / 2, over = (b - a) * .25f; Draw($"cutting, {n + 1}", () => Screen(a - over), () => Screen(b + over), 20, 170); }
        Press("the knife back", Knife); if (armed) Down5(); Go5(Work5); for (int n = 0; n < 100; n++) Round(); int[] chops = [.. Lumps().Where(l => Out5(soft.PieceOf(l.Grain))).Select(l => l.Grain).Take(3)]; var f = scene.Fire!; for (int n = 0; n < chops.Length; n++) { int own = n; Draw($"to the grate, {n + 1}", () => At(chops[own]), () => Screen(new(f.NetMiddle.X + .035f * (own * 2 - 2), f.Top + .02f, f.NetMiddle.Y)), 35, 130); }
        Press("closer to the fire", () => Screen(new(f.NetMiddle.X + .14f, f.Ground + .03f, f.NetMiddle.Y + .15f))); if (args.Contains("--garbage")) { using var g = new MemoryMap.Garbage(); Row("grilling, watched", 500, _ => { }); g.Say("grilling", 500); } else Row("grilling", 500, _ => { }); Go5(Work5); for (int n = 0; n < 100; n++) Round(); if (chops.Length > 0) Draw("to the plate", () => At(chops[0]), () => Screen(new(MeatKitchen.HuntDish.X, scene.BoardTop + .02f, MeatKitchen.HuntDish.Y)), 35, 200); Console.WriteLine($"lumps out {chops.Length}, hide left {scene.Skin!.Stuck(soft.PieceOf(loin))}, on the plate {Food5(p => scene.Dish!.Over(p))}");
        spent:
        moving?.Wait(); presenter.EndPresent(); foreach (var (name, v) in new[] { ("the whole", All5), ("the deer", Deer5), ("the work", Work5), ("the fire", Fire5), ("the plate", Dish5) }) { (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = View5(v); var gpu = new List<double>(); for (int n = 0; n < 14; n++) { var t = presenter.PresentWithTimings(scene.Frame(tick++, null)); if (n >= 4) gpu.Add(t.Passes.Sum(p => p.GpuMilliseconds ?? 0)); } gpu.Sort(); Console.WriteLine($"GPU at {name}: {gpu[gpu.Count / 2]:F2} ms"); }
#if !IOS
        Console.WriteLine($"compiled beforehand: {Warm.Many} methods in {Warm.Took:F0} ms");
#endif
        Console.WriteLine(new string([.. Shell($"footprint -p {Environment.ProcessId}").Split('\n').Where(l => l.Contains("Footprint")).SelectMany(l => l.Trim())]));
    }
    void Rate()
    {
        if (MeatKitchen.Hunt) { RateHunt(); return; }
        for (int n = 0; n < 90; n++) Round(); moving?.Wait(); var f = scene.Fire!; int[] lumps = [.. Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) >= 0).GroupBy(soft.PieceOf).OrderBy(g => g.Count()).Take(2).Select(g => g.Key)]; for (int k = 0; k < lumps.Length; k++) soft.Put(lumps[k], Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), new(f.NetMiddle.X + (k - .5f) * .10f, f.NetMiddle.Y), f.Top + .001f);
        for (int n = 0; n < 240; n++) Round(); var said9 = new List<string>(); void Row(string name, int many, Action<int> each) { var all9 = new List<double>(); long was = Stopwatch.GetTimestamp(); for (int n = 0; n < many; n++) { each(n); Round(); long now = Stopwatch.GetTimestamp(); if (n >= 20) all9.Add((now - was) * 1000.0 / Stopwatch.Frequency); was = now; } all9.Sort(); Console.WriteLine($"{name}: median {all9[all9.Count / 2]:F1}, p95 {all9[(int)(all9.Count * .95)]:F1}, worst {all9[^1]:F1} ms, over 20 ms {all9.Count(v => v > 20)} of {all9.Count}"); }
        if (args.Contains("--ribs"))
        {
            // The loin on the rock: lying there, its hide pulled off, then cut between the ribs three times.
            foreach (int lump in lumps) soft.Put(lump, Quaternion.Identity, new(-2.6f, 1.2f + .3f * lump), f.Ground); foreach (int lump in Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && volume.Kind![i] is >= 1 and <= 3).Select(soft.PieceOf).Distinct().ToArray()) soft.Put(lump, Quaternion.Identity, new(-2.6f, 1.8f + .3f * lump), f.Ground);
            moving?.Wait(); soft.Put(RackPiece(0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, -1.22f), new(0, .02f), scene.BoardTop + .001f); soft.PrepareDrawing(); scene.Skin!.Curl(); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (.15f, .86f, .46f, new(0, scene.BoardTop + .02f, .02f)); for (int n = 0; n < 60; n++) Round();
            void Touch(PointerEventKind kind, Vector2 at) => MapTouch(hand, "0", kind, PointerButton.Primary, at); (Vector3 A, Vector3 B, int Rib)[] Bones() => [.. Enumerable.Range(0, 4).Select(rib => soft.RibsOf(RibPiece(rib)).First(q => q.Rib == rib)).Select(r => (r.A, r.B, r.Rib))];
            Row("the loin on the rock", 200, _ => { }); int all0 = scene.Skin!.Stuck(RackPiece(0));
            for (int pull = 0; pull < 4 && scene.Skin!.Stuck(RackPiece(0)) > 0; pull++) { moving?.Wait(); var hem = new List<Vector2>(); for (int i = 0; i < 64; i++) for (int j = 0; j < 36; j++) { var p = new Vector2((i + .5f) / 64, (j + .5f) / 36); if (Choose(p).What == Got.Hide) hem.Add(p); } if (hem.Count == 0) break; var mid = hem.Aggregate(Vector2.Zero, (s, p) => s + p) / hem.Count; var from = hem.MinBy(p => Vector2.Distance(p, mid)); var b = Bones(); var way = Vector2.Normalize(Screen(b[1].A) - Screen(b[1].B)); Row($"pulling the hide, {pull + 1}", 150, n => { if (n == 20) Touch(PointerEventKind.Down, from); else if (n is > 20 and < 130) Touch(PointerEventKind.Move, Vector2.Clamp(from + way * .42f * Math.Min(1, (n - 20) / 60f), new(.04f), new(.96f))); else if (n == 130) Touch(PointerEventKind.Up, Vector2.Clamp(from + way * .42f, new(.04f), new(.96f))); }); }
            Console.WriteLine($"hide left {scene.Skin!.Stuck(RackPiece(0))} of {all0}"); moving?.Wait(); { var k = Lying(); var at = Screen((k.A + k.B) / 2); Touch(PointerEventKind.Down, at); Touch(PointerEventKind.Up, at); } for (int n = 0; n < 90; n++) Round(); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (.15f, .86f, .46f, new(0, scene.BoardTop + .02f, .02f));
            for (int cut = 0; cut < 3; cut++) { moving?.Wait(); var b = Bones(); Vector3 end = (b[cut].A + b[cut + 1].A) / 2, tip = (b[cut].B + b[cut + 1].B) / 2, along = Vector3.Normalize(tip - end) * .03f; Vector2 p = Screen(end - along), q = Screen(tip + along); int was = soft.Pieces.Count; Row($"cutting between the ribs, {cut + 1}", 170, n => { if (n == 20) Touch(PointerEventKind.Down, p); else if (n is > 20 and <= 40) Touch(PointerEventKind.Move, Vector2.Lerp(p, q, (n - 20) / 20f)); else if (n == 41) Touch(PointerEventKind.Up, q); }); Console.WriteLine($"  lumps {was} to {soft.Pieces.Count}"); }
        }
        else if (args.Contains("--parts")) { } else if (!MeatKitchen.On) { Row("the camp as it was", 300, _ => { }); Row("drawn to and fro", 480, n => scene.Target = Inside(Wide.Target + new Vector3(.36f * MathF.Sin(n * MathF.Tau / 240), 0, 0))); }
        else { foreach (var to in MeatKitchen.Places) { (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = (to.Yaw, to.Pitch, to.Distance, to.Target); Row(to.Name, 300, _ => { }); } (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide; Row("drawn from end to end", 480, n => scene.Target = Wide.Target with { X = .18f - 1.45f * MathF.Cos(n * MathF.Tau / 480) }); }
        moving?.Wait(); presenter.EndPresent(); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide; var views = args.Contains("--ribs") ? [("the loin", (.15f, .86f, .46f, new Vector3(0, scene.BoardTop + .02f, .02f)))] : MeatKitchen.On ? MeatKitchen.Places.Select(p => (p.Name, (p.Yaw, p.Pitch, p.Distance, p.Target))).ToArray() : [("camp", Wide)]; if (!args.Contains("--parts")) foreach (var (name, v) in views) { (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = v; var gpu = new List<double>(); for (int n = 0; n < 16; n++) { var t = presenter.PresentWithTimings(scene.Frame(tick++, null)); if (n >= 4) gpu.Add(t.Passes.Sum(p => p.GpuMilliseconds ?? 0)); } gpu.Sort(); Console.WriteLine($"GPU at {name}: {gpu[gpu.Count / 2]:F2} ms"); }
        if (args.Contains("--parts")) { string[] sets = ["", "hair", "lights", "straw onions", "tree ends fuel hearth", "box letter rack fish", "hung", "hair lights straw onions tree ends fuel hearth box letter rack fish hung"]; var sum9 = sets.Select(_ => new List<double>()).ToArray(); (scene.Yaw, scene.Pitch, scene.Distance, scene.Target) = Wide; for (int turn = 0; turn < 12; turn++) for (int k = 0; k < sets.Length; k++) { MeatKitchen.Less = sets[k].Split(' '); for (int n = 0; n < 5; n++) { var t = presenter.PresentWithTimings(scene.Frame(tick++, null)); if (n >= 2) sum9[k].Add(t.Passes.Sum(p => p.GpuMilliseconds ?? 0)); } } for (int k = 0; k < sets.Length; k++) { sum9[k].Sort(); Console.WriteLine($"  without [{sets[k]}]: low quarter {sum9[k][sum9[k].Count / 4]:F2}, median {sum9[k][sum9[k].Count / 2]:F2} ms"); } MeatKitchen.Less = []; }
        Console.WriteLine(new string([.. Shell($"footprint -p {Environment.ProcessId}").Split('\n').Where(l => l.Contains("Footprint")).SelectMany(l => l.Trim())]));
    }
    static string Shell(string line) { var words = line.Split(' '); using var p = Process.Start(new ProcessStartInfo(words[0], words[1..]) { RedirectStandardOutput = true, RedirectStandardError = true })!; string all = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return all; }
#endif
    bool Round()
    {
        long lap = Lag.Now; var input = window.PumpEvents(); var pointers = window.TakePointerEvents(); Lag.Lap("events", ref lap); moving?.Wait(); Lag.Lap("waiting for the motion", ref lap); if (Tour is { } tour) pointers = [.. pointers, .. Walk(tour)]; bool exit = input["exit"].Pressed;
        if (leaving) { pointers = []; if (parting < 0) parting = Next is null ? 0 : 3; if (parting-- == 0) return false; } // a few pictures more, that say what is being waited for
        else if (exit && reading) reading = false; else if (exit && Chosen && !choosing) { if (free && !MeatKitchen.Hunt) { hand.Clear(); choosing = true; } else ToStages(); } else if (exit) return false; if (!window.IsOpen) return false;
        if (input["reset"].Pressed) { if (free) NewCamp(); else if (night is not null) NewNight(); else NewMeat(); hand = new() { Reach = hand.Reach }; turning = null; cooking = 0; }
        if (night is not null) { if (input["camp"].Pressed) Leave(hand); if (input["finish"].Pressed) { if (EndNight()) { said = null; sound.Praise(); } } }
        if (input["mute"].Pressed) sound.Mute(!sound.Muted);
        if (free)
        {
            foreach (var e in pointers) { var at = new Vector2(e.Position.X / Math.Max(1, e.SurfaceWidth), e.Position.Y / Math.Max(1, e.SurfaceHeight)); if (e.Kind == PointerEventKind.Down) finger = e.Pointer.Source == InputSource.Touch || OperatingSystem.IsIOS() || args.Contains("--finger"); MapTouch(hand, e.Pointer.ToString(), e.Kind, e.Button, at); } pointers = []; if (wheel != 0 && Roam6()) Zoom6(MathF.Exp(-wheel * .0008f), pointed); else if (wheel != 0 && !hand.Looking) { if (Mapped()) Nearer(MathF.Exp(-wheel * .0008f), pointed); } wheel = 0; FreeStep(hand); MapStep(hand);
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
        bool lighting = night is not null ? !night.Playing || night.Lighting : scene.Kindle is { Active: true }; if (input["eat"].Pressed && !lighting && !free) Eat(hand); if (input["turn"].Pressed && !lighting && !meal.Active) { hand.Lifted = null; StartTurning(hand); }
        if (wheel != 0) { scene.Distance = Math.Clamp(scene.Distance * MathF.Exp(-wheel * .0008f), .15f, 1.2f); wheel = 0; }
        if (meal.Active) foreach (var e in pointers) hand.Last = new(e.Position.X / Math.Max(1, e.SurfaceWidth), e.Position.Y / Math.Max(1, e.SurfaceHeight)); else foreach (var e in pointers) Pointer(hand, e.Kind, e.Button, new(e.Position.X / Math.Max(1, e.SurfaceWidth), e.Position.Y / Math.Max(1, e.SurfaceHeight)));
        Lag.Lap("steps", ref lap); Finish(hand); Lag.Lap("blade", ref lap); Serve(); soft.Braced = hand.Peeling; if (soft.Part() > 0) scene.Refresh(); Lag.Lap("parting", ref lap); scene.Ready(); Lag.Lap("ready", ref lap); var blade = Shown(); var gauge = lighting || free || night is not null ? null : Gauge(hand); var gathered = new ManualResetEventSlim();
        // The sound keeps up with the picture and plays on its own thread. The meat keeps real time; after a long pause it does not try to catch up.
        long now = Stopwatch.GetTimestamp(); owed = Math.Min(owed + Stopwatch.GetElapsedTime(last, now).TotalSeconds, 2.5 * MeatSoft.StepTime); last = now; int steps = 0; sound.Step(scene.Heat.Vents, 1 / 60f, scene.Juice.Sizzle + (scene.Larder?.Sizzle ?? 0)); if (scene.Fire is not null) sound.Burn(scene.Fire, 1 / 60f); if (scene.Kindle is not null) sound.Kindle(scene.Kindle, 1 / 60f); while (owed >= MeatSoft.StepTime * .98) { owed -= MeatSoft.StepTime; steps++; } if (choosing && begun) steps = 0; /* a dish under way waits */
        // Ten times a second the heat takes one step of cooking time. While a lump is turned over, the meat follows a fixed movement.
        moving = Task.Run(() =>
        {
            long lap2 = Lag.Now; for (int n = 0; n < steps; n++) Live(gathered); gathered.Wait(); Lag.Lap("[living]", ref lap2); scene.Prepare(); Lag.Lap("[sheet]", ref lap2);
        }); Lag.Lap("sound", ref lap); scene.Follow(); Lag.Lap("follow", ref lap); var frame = scene.Frame(tick++, blade) with { Overlay = Overlay() }; if (gauge is not null) frame = frame with { Ui = gauge }; Lag.Lap("frame", ref lap); gathered.Set(); double waited = presenter.InspectFramePacing().OwnerFenceWaitMilliseconds; presenter.BeginPresent(frame); Lag.Lap("present", ref lap); Lag.Add("of it waiting for the GPU", presenter.InspectFramePacing().OwnerFenceWaitMilliseconds - waited);
        if (photo is { } name) { moving.Wait(); presenter.EndPresent(); presenter.Present(frame, true); Png(Path.Combine(Tour!.Folder, name + ".png"), Taken(), 1920, 1080); photo = null; }
        return true;
    }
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
    Vector3 Middle(int piece) { Vector3 m = default; int left = 0; foreach (int i in volume.Some(5)) if (volume.Inside[i] && soft.PieceOf(i) == piece) { m += soft.At(i); left++; } return m / Math.Max(1, left); }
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
        var side = new Vector3(c.X + .04f, scene.BoardTop + .02f, Math.Min(.30f, c.Z + .20f)); Thrust(side, args.Contains("--two") ? .014f /* a thinner lump: well short of enough */ : .022f, 20, ""); To(PointerEventKind.Up, pointed); Frame(); string shallow = said?.Item2 ?? ""; Still(90); Say($"a shallow prick is refused: \"{shallow}\", the stick is back: {own.Now}, nothing on it {!own.Loaded}", shallow.Contains("浅い") && own.Now == MeatSpit.Hold.Lying && !own.Loaded);
        var was = c; Thrust(side, .16f, 110, "6b"); Shot("6b-through"); float depth = own.Depth, through = own.Through; To(PointerEventKind.Up, pointed); Frame(); Still(40); c = Middle(piece = soft.PieceOf(slice)); Say($"pushed {depth * 1000:F0} mm into {through * 1000:F0} mm, let go: {own.Now}, carries it {own.Carries(piece)}, the lump slid {Vector3.Distance(c, was) * 1000:F0} mm", own.Now == MeatSpit.Hold.Laid && own.Carries(piece) && Vector3.Distance(c, was) < .03f); if (!own.Loaded) return;
        // Taken by its end it hangs down. Put down again, drawn off, and speared lengthwise, which is how it roasts best.
        var hold = On(c); To(PointerEventKind.Down, hold); Frame(); for (int n = 1; n <= 40; n++) { To(PointerEventKind.Move, hold + new Vector2(.10f, -.10f) * Smooth(n / 40f)); Frame(); } Still(60); Shot("6c-hangs"); double Reach() => Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slice)).Max(i => own.At.Y - soft.At(i).Y); double hangs = Reach(); To(PointerEventKind.Up, pointed); Frame(); Still(90); bool laid = own.Now == MeatSpit.Hold.Laid; Click("棒から外す"); Still(230); c = Middle(soft.PieceOf(slice)); Shot("6c-off"); Say($"speared across near its end it hangs {hangs * 1000:F0} mm down; put down {laid}, drawn off: {own.Now}, on the board {c.X:F2} {c.Z:F2}", hangs > .06 && laid && own.Now == MeatSpit.Hold.Lying && !own.Loaded && c.X < .27f && c.Y > scene.BoardTop);
        Vector3 end = default; foreach (int i in volume.Some(5)) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(slice)) { var d = (soft.At(i) - c) with { Y = 0 }; if (d.LengthSquared() > end.LengthSquared()) end = d; } if (end.X * .5f + end.Z < 0) end = -end; was = c; Thrust((c + end + Vector3.Normalize(end) * .21f) with { Y = scene.BoardTop + .02f }, 2.1f * end.Length() + .02f, 170, "6b2"); Shot("6b2-through"); (depth, through) = (own.Depth, own.Through); To(PointerEventKind.Up, pointed); Frame(); Still(40); c = Middle(soft.PieceOf(slice)); Say($"lengthwise: {depth * 1000:F0} of {through * 1000:F0} mm, {own.Now}, the lump slid {Vector3.Distance(c, was) * 1000:F0} mm", own.Now == MeatSpit.Hold.Laid && through > .10f); if (!own.Loaded) return;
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
        string Carry(int i) { var a = Middle(soft.PieceOf(i)); said = null; var grate = new Vector3(.42f, scene.BoardTop + .03f, 0); Go([soft.At(volume.Inside.Select((b, n) => (b, n)).Where(p => p.b && soft.PieceOf(p.n) == soft.PieceOf(i)).MinBy(p => Vector3.DistanceSquared(soft.At(p.n), a)).n), a + new Vector3(0, .12f, 0), grate + new Vector3(0, .10f, 0), grate], 130); string words = said?.Item2 ?? ""; Still(260); return words; }
        bool Lies(int i) { var m = Middle(soft.PieceOf(i)); return m.X is > -.27f and < .27f && MathF.Abs(m.Z) < .25f && m.Y > scene.BoardTop && soft.PieceOf(i) != soft.PieceOf(bone); }
        int large = LegChecks.Skin(volume, surface, 2, new(-.02f, .05f, .02f)); for (int go = 0; go < 3 && soft.PieceOf(large) == soft.PieceOf(bone); go++) { var a = On(soft.At(large)); Drag([a, a + new Vector2(-.02f, -.16f), a + new Vector2(-.10f, -.30f)], 240, 20); Still(60); } Shot("o-1-large");
        Say($"a second muscle is off by hand: {Weight(large):F0} g beside {Weight(small):F0} g", soft.PieceOf(large) != soft.PieceOf(bone) && soft.PieceOf(large) != soft.PieceOf(small));
        string big = Carry(large); Shot("o-2-back"); bool heavy = Weight(large) > MeatSpit.Heaviest; Say($"{Weight(large):F0} g over the fire: \"{big}\", loaded {scene.Spit!.Loaded}, back on the board {Lies(large)}", heavy ? big.Contains("大きすぎ") && !scene.Spit.Loaded && Lies(large) : scene.Spit.Loaded);
        if (byHand)
        {
            // From the bare side round the leg, so that the point does not meet the small one on its way.
            var own = scene.Spit; var stock = On(own.At - Vector3.UnitX * .17f); var there = Middle(soft.PieceOf(large)) with { Y = scene.BoardTop + .02f }; said = null; To(PointerEventKind.Down, stock); Frame(); bool taken = own.Now == MeatSpit.Hold.Hand; var way = new[] { stock, On(new(.24f, scene.BoardTop + .02f, .20f)), On(new(.24f, scene.BoardTop + .02f, -.21f)), On(there + new Vector3(.24f, 0, -.03f)) };
            for (int leg = 1; leg < way.Length; leg++) for (int n = 1; n <= 70; n++) { To(PointerEventKind.Move, Vector2.Lerp(way[leg - 1], way[leg], Smooth(n / 70f))); Frame(); } for (int n = 0; n < 160 && !own.Refused && own.Now == MeatSpit.Hold.Hand; n++) { To(PointerEventKind.Move, On(there + new Vector3(.24f - n * .0015f, 0, -.03f))); Frame(); }
            Still(10); string during = night!.Hint; Shot("o-2-stick"); To(PointerEventKind.Up, pointed); Frame(); string no = said?.Item2 ?? ""; Still(120);
            Say($"the stick at the large one: taken {taken}, \"{no}\", then {own.Now}, nothing on it {!own.Loaded}", taken && no.Contains("大きすぎ") && during.Contains("大きすぎ") && own.Now == MeatSpit.Hold.Lying && !own.Loaded); Stab(small);
        }
        if (scene.Spit.Loaded && !byHand) { Click("串から外す"); Still(240); }
        string none = byHand ? "" : Carry(small); bool on = scene.Spit.Loaded && scene.Spit.Carries(soft.PieceOf(small)); if (night!.Near) Click("台を見る"); Still(170); string second = Carry(large); Shot("o-3-second"); Say($"the small one goes on ({on}, \"{none}\"); then the other: \"{second}\", the first stays {scene.Spit.Carries(soft.PieceOf(small))}, back on the board {Lies(large)}", on && second.Contains(scene.Spits.Length > 1 ? "大きすぎ" : "もう肉が") /* the other stick is free, so its weight is what keeps it off */ && scene.Spit.Carries(soft.PieceOf(small)) && Lies(large));
        bool off = Click(byHand ? "棒から外す" : "串から外す"); Still(260); Say($"taken off: {off}, both on the board {Lies(small)} {Lies(large)}", off && !scene.Spit.Loaded && Lies(small) && Lies(large));
        // Cut a scrap from the end of the small one, straight across.
        var m = Middle(soft.PieceOf(small)); Vector3 tip = default; foreach (int i in volume.Some(5)) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(small)) { var d = soft.At(i) - m; if (d.LengthSquared() > tip.LengthSquared()) tip = d; } var far = tip.Length(); var along = Vector3.Normalize(tip with { Y = 0 }); var wide = new Vector3(-along.Z, 0, along.X);
        var strokes = from end in new[] { 1f, -1f } from side in new[] { 1f, -1f } from w in new[] { .07f, .055f, .085f } select (Start: m + along * end * (far - .020f) + wide * side * w, Stop: m + along * end * (far - .020f) - wide * side * .07f); // the knife is set down on bare rock, not on the hide or the stick
        bool Bare(Vector3 p) { var (eye, way) = scene.Ray(On(p)); return Under(On(p)).Kind == What.Nothing && scene.Spit?.Under(eye, way) is null; } var stroke = strokes.FirstOrDefault(x => Bare(x.Start), strokes.First()); Go([stroke.Start, stroke.Stop], 60); Still(60); Shot("o-4-scrap"); int scrap = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && Vector3.Distance(soft.At(i), m) > .02f && soft.PieceOf(i) != soft.PieceOf(bone) && soft.PieceOf(i) != soft.PieceOf(large)).GroupBy(soft.PieceOf).Where(g => g.Count() > 200).Select(g => g.First()).MinBy(Weight);
        small = Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i] && soft.PieceOf(i) != soft.PieceOf(bone) && soft.PieceOf(i) != soft.PieceOf(large) && soft.PieceOf(i) != soft.PieceOf(scrap)).GroupBy(soft.PieceOf).MaxBy(g => g.Count())!.First(); /* its first grain may be in the scrap */
        double light = Weight(scrap); string little = Carry(scrap); Say($"a scrap of {light:F0} g: \"{little}\", loaded {scene.Spit.Loaded}, back on the board {Lies(scrap)}", light < MeatSpit.Lightest ? little.Contains("小さすぎ") && !scene.Spit.Loaded && Lies(scrap) : scene.Spit.Loaded);
        // Let go beside the rock, on the ground.
        { var p = Middle(soft.PieceOf(small)); said = null; Go([p, p + new Vector3(0, .12f, 0), new(.05f, scene.BoardTop + .10f, .42f)], 110); var let = Middle(soft.PieceOf(small)); bool fell = false; int gone = 0; string call = ""; for (int n = 0; n < 420; n++) { Frame(); fell |= Middle(soft.PieceOf(small)).Y < scene.BoardTop - .02f; if (!Lies(small)) gone++; if (said is { } w) call = w.Words; } Shot("o-5-picked"); Say($"let go beside the rock, its middle {(let.Z - soft.BoardHalf.Y) * 1000:F0} mm outside the edge: fell {fell}, off the rock for {gone / 60f:F1} s, \"{call}\", back on the board {Lies(small)}", (fell || gone > 20) && call.Contains("拾い") && Lies(small)); }
        // The advice for a lump too large must work: one stroke straight across, then the half goes on.
        { var c = Middle(soft.PieceOf(large)); Vector3 end = default; foreach (int i in volume.Some(5)) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(large)) { var d = (soft.At(i) - c) with { Y = 0 }; if (d.LengthSquared() > end.LengthSquared()) end = d; } end = Vector3.Normalize(end); var cross = new Vector3(-end.Z, 0, end.X); double whole = Weight(large); float side = new[] { .10f, -.10f, .13f, -.13f }.FirstOrDefault(w => Under(On(c + cross * w)).Kind == What.Nothing); /* the knife is set down on bare rock */ Go([c + cross * side, c - cross * side], 70); Still(60); Shot("o-6-halved"); double half = Weight(large); string goes = Carry(large); Shot("o-7-half"); Say($"cut across, {whole:F0} g becomes {half:F0} g and goes on: {scene.Spit.Loaded}, \"{goes}\"", half < .8 * whole && (byHand ? goes.Contains("木の棒に刺そう") && Loose().Any(i => soft.PieceOf(i) == soft.PieceOf(large)) : scene.Spit.Loaded)); }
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
    Still(30); string told = said?.Item2 ?? ""; Shot("6-freed"); Still(150); Say($"a muscle is off: \"{told}\", {night.OffBone:F0} g, {night.Now}, \"{night.Hint}\"", told.Contains("取れた") && night.Now == MeatNight.Aim.Grill);
    if (args.Contains("--knife")) { Knives(soft.PieceOf(grain)); return all; }
    if (args.Contains("--odd")) { Odd(soft.PieceOf(grain)); return all; }
    // A slice for the fire: two strokes across the loose muscle, from the bare board beside it.
    var big = Middle(soft.PieceOf(grain)); Vector3 long1 = default; foreach (int i in volume.Some(5)) if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(grain)) { var d = soft.At(i) - big; if (d.LengthSquared() > long1.LengthSquared()) long1 = d; } long1 = Vector3.Normalize(long1 with { Y = 0 }); var across = new Vector3(-long1.Z, 0, long1.X);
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
internal enum Got { Nothing, Box, Hide, Find, Meat, Pot, Stir, Plate, Knife, Jar, Stick, OnStick }
/// <summary>What a press takes hold of.</summary>
internal readonly record struct Grasp(Got What, MeatVolumePrototype.MeatLarder.Thing? Find = null, int Grain = -1, MeatVolumePrototype.MeatSpit? Stick = null, MeatVolumePrototype.Season Jar = default);
internal enum What { Nothing, Covered, Hide, Meat }
/// <summary>What lies under the pointer, the grain of the meat or the number of the sheet, and how far from there fingers may look for an edge of the hide.</summary>
internal readonly record struct Touch(What Kind, Vector3 At, int Grain, float Reach);
internal sealed class Hand
{
    /// <summary>Where the pointer took hold of the bow, or nothing.</summary>
    public float? Rubbing;
    /// <summary>How deep the blade goes, metres. The first cuts only the silverskin. The last one goes right through. Reach -1 lays the blade flat under the sheet.</summary>
    public static readonly float[] Reaches = [.0015f, .005f, .010f, .020f, .040f, float.PositiveInfinity]; public int Reach = Reaches.Length - 1; public float Skin;
    public Vector3? Slid; public bool Peeling, Holding, Looking, Cutting, Rolling, Staking, Shifting, Salting, Lining, Stirring, Seasoned; public Vector2 Sown, Grip; public bool Pouring; /* a spoon that is shaken: the last end of a stroke and the one before, which way it goes, where its middle is, how often it turned */ public Vector2 Turn, Turned, Swing, Aim; public int Shakes, ShookAt, Waited; public float Owed; /* what the last touch took up, for the checks */ public MeatVolumePrototype.MeatLarder.Thing? TookThing; public int TookGrain = -1;
    public (Action Begin, string Name, int? Released)? Pending; public float Pinch; public MeatVolumePrototype.MeatLarder.Thing? Thing; public bool Pot, Plate;
    /// <summary>One button: where and when the press began, whether it stayed there, what grain it took and where that was, and a blade that met nothing yet.</summary>
    public double[] Blade = new double[3]; // what the last move took: hide, meat, faces
    public Vector2 Began; public int BeganAt, Grain = -1; public bool Still, Unmet, Spent; public Vector3 From; public Vector2? Prior, Onset;
    public void Clear() { Pending = null; Spent = Still = Stirring = Seasoned = false; Sown = default; Peeling = Holding = Looking = Cutting = Unmet = Rolling = Staking = Shifting = Salting = Pouring = Lining = false; Owed = 0; Shakes = 0; if (Thing is { } t) t.Held = false; Thing = null; Pot = Plate = false; Rubbing = null; Next = null; Onset = null; Edge = null; Slid = null; Lifted = null; Grain = -1; }
     public float Depth; public Vector2 Last; public Vector2? Next; public (Vector3 A, Vector3 B)? Edge; public (Vector2 At, (Vector3 A, Vector3 B) Edge, float Skin, int Reach, Vector3 Eye, Vector3 Target)? Lifted;
}
