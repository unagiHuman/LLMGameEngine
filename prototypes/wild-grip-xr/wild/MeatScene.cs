using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace MeatVolumePrototype;

/// <summary>Camera, board, knife and the drawn copy of the meat. Nothing here feeds back into the meat.</summary>
internal sealed partial class MeatScene
{
    private static int Chunk => MeatFlank.Both ? 8 : MeatFlank.On && MeatFlank.Long > .42 ? 6 : 4; // blocks per side of one GPU mesh, so a cut uploads only its neighbourhood
    internal const float Fov = .55f;
    internal static readonly string Hash = Convert.ToHexStringLower(SHA256.HashData("meat-volume"u8));
    private MeatVolume volume; private MeatSurface surface; public MeatSoft Soft;
    /// <summary>One GPU mesh: the uncut points, where they hang in the moving cells, and the copy drawn last.</summary>
    private sealed class Piecewise { public required SurfaceVertex[] Rest; public required Vector2[] Tissue; public required ForwardMesh Base { get; set; } public int[]? Cubes; public HashSet<int>? Damp; public (int[] Places, uint[] Faces)? Coated; public MeatSoft.Hook[] Hooks = []; public ForwardMesh Drawn = null!; public int[]? Cells; public int Since; /* the version of the meat its places were looked up in */ public bool Rests, Loose; public bool? Under; public int UnderAt; /* what held of the hide when it was looked up */ public Vector3 From, Till; public int Halves; /* 1: some of it is of the near side of the deer, 2: of the far one */ public required SurfaceVertex[] Uncut; public required Vector4[] Color; public bool Coarse, Touched, Fresh, Anew; public bool[]? Slept; /* which corners were last drawn on sleeping cells: they stay as they are */ /* The renderer copies what it is given, so the same list serves every picture. */ public ForwardVertex[]? Points, Wet; public Vector4[]? Tint; public Vector2[]? Shown; public ForwardMesh? Film, FilmOf; public float[]? Cling; public (float Deep, Vector3 Rise)[]? Juicy; public int JuicyAt; /* the film on every point, and which film that was */ public Fold[]? Pucker; public Vector3[]? Up; public Vector3 Low, High; public DrawingPose Pose; public ForwardMesh? Completed, Bounded; public (Vector3 Low, Vector3 High)[] PickBoxes = []; public int MarkAt; public byte[]? Marks;
        public int ShellAt = -1, ShellPiece;
        public MeatHeat.SampleTable?[]? HeatTables;
        public int RawVersion = -1, RawBody = -1, RawHeat = -1;
        // Keep the old sampling order for aiming, zoom and visibility. Only repeated points need a record.
        public (int At, int To)[] Repeats = [];
        public int OriginalCount => Rest.Length + Repeats.Length;
        public int Index(int original, ref int skipped)
        {
            while (skipped < Repeats.Length && Repeats[skipped].At < original) skipped++;
            return skipped < Repeats.Length && Repeats[skipped].At == original ? Repeats[skipped].To : original - skipped;
        }
    }
    private Dictionary<int, Piecewise> meshes = []; private int version = -1;
    private int markAt, liftedLegs, liftedFace;
    private readonly List<(MeatSoft.Grains Set, byte Mask)> packedMarks = [];
    private bool Lifted(int leg) => (liftedLegs & 1 << leg) != 0;
    private Vector3 sawShift;
    private List<int>? slit;
    internal void OpenCut(MeatSoft.Forecast cut)
    {
        slit = cut.Parts.Count == 0 ? cut.Banks : null;
        foreach (var part in cut.Parts) part.Banks = cut.Banks;
    }
    /// <summary>The hide on the pieces that were sawn off with it.</summary>
    internal MeatSkin? Pelts; private int peltsAt = -1; private readonly bool[] keeps7 = new bool[4];
    private IEnumerable<MeatSkin> Every7() => Pelts is null ? Hides : Hides.Append(Pelts);
    /// <summary>The saw takes the hide along: what lies on the cut pieces parts from the rest there and goes with them.</summary>
    internal int SawHide(MeatSoft.Forecast cut)
    {
        if (Hides.Length == 0 || Hides.All(h => h.Stripped)) return 0;
        Pelts ??= MeatSkin.Carried(Hides[0]); int count = 0;
        int Owner(int grain) { for (int k = 0; k < cut.Parts.Count; k++) if (cut.Parts[k].Own.Contains(grain)) return k + 1; return cut.Last ? 99 : 0; }
        foreach (var own in Hides) count += own.Give(Pelts, Owner); Pelts.Taken(); peltsAt = Soft.Version;
        // The hide of a lower leg is drawn apart. Where no other hide goes along with it, it stays on until it is asked for.
        for (int leg = 0; leg < kitchen!.LegCount; leg++) if (Soft.FootGrain(leg) is >= 0 and var foot && Owner(foot) > 0 && kitchen.Hairy(leg, .4f)) keeps7[leg] = true;
        return count;
    }
    internal bool Hidden7(int piece) => Pelts?.Covers(piece) == true || kitchen is { } k && Enumerable.Range(0, k.LegCount).Any(leg => keeps7[leg] && Soft.PieceOf(Soft.FootGrain(leg)) == piece);
    internal bool Bare7(int piece, int tick)
    {
        bool any = Pelts?.Bare7(piece, tick) == true;
        for (int leg = 0; leg < kitchen!.LegCount; leg++) if (keeps7[leg] && Soft.PieceOf(Soft.FootGrain(leg)) == piece) { keeps7[leg] = false; any = true; }
        return any;
    }
    private Paged<byte>? marks;
    internal void Mark(List<MeatSoft.Portion> raised, MeatSoft.Forecast? forecast)
    {
        if (forecast is { Parts.Count: 0 }) forecast = null;
        if (marks is null && raised.Count == 0 && forecast is null && slit is null) return;
        marks ??= new(volume.Inside.Length);
        marks.Clear();
        liftedLegs = liftedFace = 0; Pelts?.Lift7(raised);
        packedMarks.Clear();
        void MarkPart(MeatSoft.Portion part, byte mask)
        {
            // Only the visible anchors need the highlight. Keep the actual
            // knife selection intact for the later pull.
            if (part.Own.Packed || (part.Leg && mask == 2)) packedMarks.Add((part.Own, mask));
            else foreach (int i in part.Own) marks[i] |= mask;
        }
        // Store the narrow shadow independently of which side can be taken.
        if (slit is not null) foreach (int i in slit) marks[i] = 8;
        foreach (var part in raised)
        {
            byte lift = part.Leg ? (byte)5 : (byte)1;
            if (part.Tab is not null)
            {
                lift |= 32; sawShift = part.Shift;
                for (int i = 0; i < 4; i++) if (part.Own.Contains(Soft.FootGrain(i))) liftedLegs |= 1 << i;
                for (int i = 0; i < 7; i++) if (part.Own.Contains(Soft.FaceGrain(i))) liftedFace |= 1 << i;
            }
            MarkPart(part, lift);
            if (part.Banks is not null) foreach (int i in part.Banks) marks[i] |= 8;
        }
        if (forecast?.Stroke.Retained is { } skirt) foreach (int i in skirt) marks[i] |= 16;
        if (forecast is not null) foreach (var part in forecast.Parts) MarkPart(part, 2);
        markAt++;
        if (raised.Count == 0 && forecast is null && slit is null) marks = null;
    }
    private readonly ForwardMesh[] walls; private readonly ForwardMesh board, table, knife, plate; public readonly MeatHeat Heat; public readonly MeatSmoke Smoke; public readonly MeatJuice Juice; public bool ShowsSmoke = true, ShowsJuice = true, Filmed; private int looked = -1; private readonly MeatTissue tissue;
    private readonly ForwardMaterial[] materials;
    public readonly float BoardTop;
    /// <summary>The hide: on the deer one sheet for either side, of which the one is meant at which one works.</summary>
    public MeatSkin? Skin => Hides.Length == 0 ? null : Hides[MeatFlank.Near < 0 && Hides.Length > 1 ? 1 : 0]; internal readonly MeatSkin[] Hides = [];
    public float Yaw = .55f, Pitch = .50f, Distance = .62f; public Vector3 Target = new(0, -.01f, 0);
    public MeatFire? Fire { get; } public MeatKindle? Kindle { get; } public MeatSpit? Spit { get; set; }
    /// <summary>How many sticks an evening has.</summary>
    public static int Sticks = 2; /// <summary>A small grate stands over the same fire as the sticks.</summary>
    public static bool Net;
    /// <summary>All sticks; <see cref="Spit"/> is the one the player is busy with.</summary>
    public MeatSpit[] Spits { get; } = []; public bool Busy => Spits.Any(s => s.Busy); private readonly ForwardMesh? camp; private readonly MeatKitchen? kitchen; internal MeatKitchen? Kitchen => kitchen;
    public long UploadedVertices { get; private set; }
    public Vector3 Eye { get; private set; }

    public static MaterialProgramLibrary Cook(ShaderDevelopmentCooker cooker, bool plain, bool hide = false, bool fire = false, bool leg = false)
    {
        // Beside the fire the light comes from the scene's own lamps.
        MaterialShaderPackage Cook(ShaderProgram program) => (fire ? cooker.CookMaterial(program, default, sceneLighting: true) : cooker.CookMaterial(program)).Package;
        MaterialShaderPackage Lit(string name, string source, params string[] textures)
        {
            var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput); var glsl = GlslInputs.Material(graph, graph.Constant(0f), vertexColors: true);
            foreach (string t in textures) glsl.BindResource(t, graph.Texture2D(t, t is "noise" or "bump" ? ShaderSemantic.None : ShaderSemantic.LinearColor));
            return Cook(graph.BuildSurface(name, glsl.CompileLitMaterial(source, name + ".frag.glsl")));
        }
        // The smoke lights itself, so its program leaves out the fixed light with the shadow, which added nothing to it. It also runs without the checks
        // of every step, which keep the Mac's compiler from simplifying.
        MaterialShaderPackage Clear(string name, string source, bool quick, params string[] textures)
        {
            var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, quick ? ShaderNumericChecks.ThreeGpu : ShaderNumericChecks.FinalOutput); var glsl = GlslInputs.Material(graph, graph.Constant(0f)); foreach (string t in textures) glsl.BindResource(t, graph.Texture2D(t, ShaderSemantic.None));
            var surface = GlslOutputs.TranslucentMaterial(graph, glsl.CompileTranslucentMaterial(source, name + ".frag.glsl")); if (quick) surface = surface with { LightingRadiance = graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor) };
            return Cook(graph.BuildSurface(name, surface));
        }
        // What surrounds the night has the fire below. Meat that lies on the rock or on the plate has dark stone below it instead, and must not mirror the embers in its sides.
        string OnRock(string source) => !fire || plain ? source : source.Replace("materialBaseColor = color / max(vColor.rgb, vec3(0.05));", """
            vec3 view = normalize(vViewDirection);
            vec3 back = reflect(-view, materialWorldNormal);
            float stone = (1.0 - smoothstep(0.26, 0.34, vWorldPosition.x)) * (1.0 - smoothstep(-0.15, 0.35, back.y));
            """ + (leg ? MeatVenison.Light : "") + """
            materialRoughness = mix(materialRoughness, 1.0, stone);
            materialBaseColor = color / max(vColor.rgb, vec3(0.05));
            """).Replace("varying vec3 vWorldPosition;", "varying vec3 vWorldPosition;\n        varying vec3 vViewDirection;");
        string Night(string source) => fire ? source.Replace(MeatJuice.Mirror, MeatFire.Mirror) : source; var programs = new Dictionary<string, MaterialShaderPackage> { ["smoke"] = Clear("smoke", MeatSmoke.Glsl, true, "noise"), ["beads"] = Clear("beads", Night(MeatJuice.BeadGlsl), false, "noise"), ["pool"] = Clear("pool", Night(MeatJuice.PoolGlsl), false, "noise"), ["meat"] = Lit("meat", OnRock(plain ? MeatGlsl.Plain : leg ? MeatGlsl.Leg() : hide ? MeatGlsl.Skinned : MeatGlsl.Meat), plain ? ["fiber", "grain"] : ["fiber", "grain", "noise", "bump"]), ["board"] = Lit("board", plain ? MeatGlsl.Steel : MeatGlsl.Board, plain ? [] : ["noise"]), ["skin"] = Lit("skin", leg ? MeatSkin.Glsl.Replace("(vColor.rgb - 0.5) * 0.4;", "(vColor.rgb - 0.5) * 0.48;") : MeatSkin.Glsl, "noise"), ["iron"] = Lit("iron", plain ? MeatGlsl.Steel : MeatGlsl.Iron, plain ? [] : ["noise"]), ["table"] = Lit("table", plain ? MeatGlsl.Steel : MeatGlsl.Table, plain ? [] : ["noise"]) };
        if (fire) { programs.Remove("iron"); programs.Remove("table"); /* at most eight programs; "camp" draws all that stands around the fire */ programs["camp"] = Lit("camp", MeatCamp.Glsl, "noise"); programs["flame"] = Clear("flame", MeatFire.FlameGlsl, true, "noise"); } return new(programs);
    }

    public MeatScene(MeatVolume volume, MeatSurface surface, MeatSoft soft, bool plain = false, bool skin = false, bool hide = false, bool fire = false, bool kindle = false, bool spit = false, bool byHand = false, bool free = false)
    {
        (this.volume, this.surface, Soft) = (volume, surface, soft); tissue = MeatTissue.For(volume);
        float low = 0; foreach (var p in surface.Patches.Values) foreach (var c in p.Vertices) low = Math.Min(low, c.Position.Y); if (free) low = MeatLeg.Low;
        BoardTop = low; soft.BoardTop = low; soft.TableTop = low - .025f; soft.BoardHalf = new(.27f, volume.Kind is null ? .18f : .25f);
        table = Slab("table", new(-3f, low - .065f, -5f), new(3f, low - .025f, 1.5f));
        walls = [Slab("wall-back", new(-3, low - .03f, -5.1f), new(3, 2.5f, -5)), Slab("wall-front", new(-3, low - .03f, 1.5f), new(3, 2.5f, 1.6f)), Slab("wall-left", new(-3.1f, low - .03f, -5), new(-3, 2.5f, 1.5f)), Slab("wall-right", new(3, low - .03f, -5), new(3.1f, 2.5f, 1.5f))];
        board = Slab("board", new(-.27f, low - .025f, -soft.BoardHalf.Y), new(.27f, low, soft.BoardHalf.Y));
        if (free && MeatKitchen.Hunt) soft.BoardHalf = MeatKitchen.HuntBoard; soft.PlateMiddle = free && MeatKitchen.Hunt ? MeatKitchen.HuntFire : new(.425f, 0); soft.PlateHalf = new(.13f, .15f); soft.PlateTop = low; soft.Patient = MeatKitchen.Hunt; if (byHand) soft.Dish = Dish = new(low, low - MeatFire.Deep) { Seat = free && !MeatKitchen.Hunt ? MeatKitchen.On ? MeatKitchen.Guest : new(.530f, .452f) : null }; Heat = new(volume, soft) { Even = MeatKitchen.Hunt }; Smoke = new(Heat); Juice = new(volume, soft, Heat);
        plate = Slab("plate", new(.295f, low - .025f, -.15f), new(.555f, low, .15f));
        knife = Knife();
        if (fire) { Heat.Fire = Juice.Fire = Fire = new(soft, spit) { Stake = byHand, Net = byHand && (Net || free), Open = free }; if (free) soft.Bed = Fire.Bed; if (Fire.Net) soft.Net = (Fire.NetMiddle, MeatFire.NetHalf); soft.TableTop = Fire.Ground; if (spit && MeatKitchen.Hunt) soft.PlateOpen = true; else if (spit) { soft.PlateOpen = true; Spits = [.. Enumerable.Range(0, byHand ? Sticks : 1).Select(n => new MeatSpit(volume, soft, Fire, new(.17f, low + .055f, .15f), byHand, n) { Eager = free })]; Spit = Spits[0]; if (Spits.Length > 1) (Spits[0].Other, Spits[1].Other) = (Spits[1], Spits[0]); } Fire.Camp.Dish = Dish; if (free && Dish is not null) soft.Larder = Fire.Camp.Larder = Larder = new(Fire, Dish); camp = Fire.Camp.Still(Hash, soft.BoardHalf); if (free && MeatKitchen.On) { kitchen = new(Fire); if (MeatKitchen.Hunt) Fire.Hunt = kitchen.HuntLights; Fire.Extra.AddRange(kitchen.Flames()); } if (kindle) Kindle = new(Fire); }
        ForwardMaterial M(string id, float roughness, Dictionary<string, Texture2DAsset>? textures = null) =>
            new(id, Vector4.One, 0, roughness, [255, 255, 255, 255], Hash, "MeatScene") { ProgramBinding = new(id, textures: textures) };
        var meat = new Dictionary<string, Texture2DAsset> { ["fiber"] = Image("longitudinal"), ["grain"] = Image("cross-section") }; var wood = new Dictionary<string, Texture2DAsset>();
        if (!plain) { meat["noise"] = wood["noise"] = Noise(); meat["bump"] = Slopes.Value; }
        materials = [M("meat", .4f, meat), M("board", .7f, wood), M("skin", .3f, new() { ["noise"] = plain ? Noise() : wood["noise"] }), M("table", .5f, plain ? [] : new() { ["noise"] = wood["noise"] }), M("iron", .5f, plain ? [] : new() { ["noise"] = wood["noise"] }), M("smoke", 1, new() { ["noise"] = plain ? Noise() : wood["noise"] }) with { Blend = ForwardMaterialBlend.Premultiplied, AuthorOrderedPremultiplied = true }, M("beads", 1, new() { ["noise"] = plain ? Noise() : wood["noise"] }) with { Blend = ForwardMaterialBlend.Premultiplied, AuthorOrderedPremultiplied = true }, M("pool", 1, new() { ["noise"] = plain ? Noise() : wood["noise"] }) with { Blend = ForwardMaterialBlend.Premultiplied, AuthorOrderedPremultiplied = true }];
        if (fire) { materials[3] = M("camp", .8f, new() { ["noise"] = wood["noise"] }) with { Id = "camp-far" }; materials[4] = materials[3] with { Id = "camp-none" }; walls = [.. walls.Select(w => w with { Vertices = [.. w.Vertices.ToArray().Select(c => c with { Uv = new(6, 0), Position = c.Position.Y < low ? c.Position - new Vector3(0, .3f, 0) : c.Position })] })]; }
        if (fire) materials = [.. materials, M("camp", .8f, new() { ["noise"] = wood["noise"] }), M("flame", 1, new() { ["noise"] = wood["noise"] }) with { Blend = ForwardMaterialBlend.Premultiplied, AuthorOrderedPremultiplied = true }];
        if (skin && (hide || volume.Kind is null)) { Soft.PrepareDrawing(); Hides = MeatFlank.On && MeatFlank.Both ? [new(soft, surface, tissue, hide), new(soft, surface, tissue, hide, -1)] : [new(soft, surface, tissue, hide)]; } Refresh(all: true); Move();
    }

    /// <summary>One lookup gives two neighbouring layers of a three-dimensional noise: red repeats green, shifted by (37, 239).</summary>
    private static Texture2DAsset Noise()
    {
        var random = new Random(11); var value = new byte[256 * 256]; random.NextBytes(value); var rgba = new byte[256 * 256 * 4];
        for (int y = 0; y < 256; y++) for (int x = 0; x < 256; x++) { int i = (y * 256 + x) * 4; rgba[i] = value[(y + 239) % 256 * 256 + (x + 37) % 256]; rgba[i + 1] = value[y * 256 + x]; rgba[i + 3] = 255; }
        return new(256, 256, rgba, TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Repeat, generateMips: false);
    }

    /// <summary>Slopes of a repeating field of small wavy ridges, 28 across. Red and green: rise along the two directions, 0.5 = flat.</summary>
    private static readonly Lazy<Texture2DAsset> Slopes = new(() =>
    {
        const int n = 512; var random = new Random(23); var height = new float[n * n];
        var waves = Enumerable.Range(0, 90).Select(_ => { double a = random.NextDouble() * Math.Tau, k = 12 + 26 * random.NextDouble(); return ((float)Math.Round(k * Math.Cos(a)), (float)Math.Round(k * Math.Sin(a)), (float)(random.NextDouble() * Math.Tau)); }).ToArray();
        Parallel.For(0, n, y => { for (int x = 0; x < n; x++) { float h = 0; foreach (var (kx, ky, at) in waves) h += MathF.Sin(MathF.Tau * (kx * x + ky * y) / n + at); height[y * n + x] = MathF.Tanh(h / 9); } });
        var rgba = new byte[n * n * 4]; float At(int x, int y) => height[(y + n) % n * n + (x + n) % n];
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { int i = (y * n + x) * 4; rgba[i] = (byte)Math.Clamp(127.5f + 127 * 1.6f * (At(x + 1, y) - At(x - 1, y)), 0, 255); rgba[i + 1] = (byte)Math.Clamp(127.5f + 127 * 1.6f * (At(x, y + 1) - At(x, y - 1)), 0, 255); rgba[i + 3] = 255; }
        return new(n, n, rgba, TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Repeat, generateMips: false);
    });

    /// <summary>A dim kitchen with a window and a ceiling lamp. Wet meat looks wet only when it has something to reflect.</summary>
    private static readonly Lazy<ForwardEnvironment> Room = new(() => Surroundings(false)), Night = new(() => Surroundings(true));
    private static ForwardEnvironment Surroundings(bool night)
    {
        const int size = 64; var faces = new float[6][];
        for (int face = 0; face < 6; face++)
        {
            faces[face] = new float[size * size * 4];
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                float u = (x + .5f) / size * 2 - 1, v = (y + .5f) / size * 2 - 1;
                var d = Vector3.Normalize(face switch { 0 => new(1, -v, -u), 1 => new(-1, -v, u), 2 => new(u, 1, v), 3 => new(u, -1, -v), 4 => new(u, -v, 1), _ => new Vector3(-u, -v, -1) });
                var c = Vector3.Lerp(new(.030f, .022f, .016f), new(.070f, .052f, .038f), Math.Clamp(d.Y * .8f + .35f, 0, 1));
                float Panel(Vector3 at, Vector3 right, Vector3 up, float w, float h) { float t = Vector3.Dot(d, at); if (t <= 0) return 0; var o = d / t; float a = MathF.Abs(Vector3.Dot(o, right)), b = MathF.Abs(Vector3.Dot(o, up)); return Math.Clamp((w - a) * 12, 0, 1) * Math.Clamp((h - b) * 12, 0, 1); }
                Vector3 window = Vector3.Normalize(new(-.52f, .70f, -.49f)), side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, window));
                c += new Vector3(3.2f, 2.2f, 1.3f) * Panel(window, side, Vector3.Cross(window, side), .15f, .17f);
                c += new Vector3(4.2f, 3.2f, 2.1f) * Panel(Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, .42f, .10f);
                c += new Vector3(1.25f, .88f, .57f) * MathF.Pow(Math.Max(0, Vector3.Dot(d, Vector3.Normalize(new(.62f, .30f, .72f)))), 3); // the lit room behind the cook
                if (night)
                {
                    // Dark trees and sky, the fire below and around, and a faint warm glow from those who sit by it.
                    c = Vector3.Lerp(new(.014f, .016f, .022f), new(.050f, .075f, .125f), Math.Clamp(d.Y * .8f + .35f, 0, 1)); float low = MathF.Exp(-MathF.Pow((d.Y + .05f) / .28f, 2)); c += new Vector3(.20f, .10f, .045f) * low * (.6f + .4f * MathF.Sin(d.X * 7 + 1) * MathF.Sin(d.Z * 6)) + new Vector3(.50f, .19f, .055f) * Math.Clamp((-d.Y - .1f) / .6f, 0, 1);
                    // A soft patch of moonlight between trees, also in the reflections on wet surfaces.
                    c += new Vector3(.88f, 1.15f, 1.62f) * MathF.Pow(Math.Max(0, Vector3.Dot(d, window)), 138) + new Vector3(.42f, .25f, .13f) * MathF.Pow(Math.Max(0, Vector3.Dot(d, Vector3.Normalize(new(.30f, .55f, .72f)))), 3);
                }
                int i = (y * size + x) * 4; (faces[face][i], faces[face][i + 1], faces[face][i + 2], faces[face][i + 3]) = (c.X, c.Y, c.Z, 1);
            }
        }
        return new ForwardEnvironment(EnvironmentLighting.Cook(new TextureCubeAsset(size, faces), new() { SpecularSize = size }).Lighting);
    }

    private static Texture2DAsset Image(string name)
    {
        var assembly = typeof(MeatScene).Assembly; string full = assembly.GetManifestResourceNames().Single(n => n.EndsWith(name + ".rgba", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(full)!; var bytes = new byte[512 * 512 * 4]; stream.ReadExactly(bytes);
        return new(512, 512, bytes, TextureColorSpace.Srgb, TextureFilter.Linear, TextureAddress.Repeat, generateMips: true);
    }

    private const float CutRipple = .28f, FilmRipple = .68f;
    private bool IsRack(int grain) => volume.Ribs && volume.Kind![grain] is MeatRib.Loin or MeatLeg.Bone;

    private bool coreOpen;
    // The wall of the chest and the belly is left out while nobody can look in. Sawn across, all of it is drawn.
    private void OpenCore()
    {
        if (coreOpen || !Soft.Opened) return;
        coreOpen = true;
        foreach (var (k, patch) in surface.Patches)
            if (patch.Vertices.All(c => !c.IsCut && MeatFlank.Inner(c.Position))) { patch.Drawn = null; surface.Undrawn.Add(k); }
    }
    private bool hipOpen;
    internal void OpenHip()
    {
        hipOpen = true;
        // Formerly hidden pelvic patches can now face the eye.
        foreach (var (k, patch) in surface.Patches)
        {
            if (!patch.Vertices.Any(v => v.Position.X > .005f)) continue;
            patch.Drawn = null; surface.Undrawn.Add(k);
        }
    }
    /// <summary>A freed rib can be seen from inside.</summary>
    public void Uncover(int grain) { int piece = Soft.PieceOf(grain); foreach (var (k, patch) in surface.Patches) if (patch.Vertices.Any(c => Soft.PieceOf(c.Anchor) == piece)) surface.Undrawn.Add(k); }
    // Adjacent blocks solve the same boundary cells independently. Share only identical
    // corners of one mesh. A hash collision merely costs a chance to share a corner.
    private struct Slot { public int BlockPlusOne, Local, To; }
    private static int NumberCorners(List<SurfacePatch> list, int original, uint[] indices)
    {
        // A fresh triangle buffer has six entries per quad. Every vertex is used
        // by a quad, so its last 'original' entries fit the map. The zeroed prefix
        // is free for the hash slots. Neither survives the emission of triangles.
        int start = indices.Length - original;
        var slots = System.Runtime.InteropServices.MemoryMarshal.Cast<uint, Slot>(indices.AsSpan(0, start));
        if (slots.Length < 2) return original;
        int shift = 32 - Math.Min(12, BitOperations.Log2((uint)slots.Length));
        int count = 0;
        for (int b = 0; b < list.Count; b++)
        {
            var patch = list[b];
            var drawn = patch.Drawn!.Value;
            for (int j = 0; j < patch.Vertices.Count; j++)
            {
                var c = patch.Vertices[j];
                uint h = (uint)c.Anchor ^ BitConverter.SingleToUInt32Bits(c.Position.X)
                    ^ BitOperations.RotateLeft(BitConverter.SingleToUInt32Bits(c.Position.Y), 11)
                    ^ BitOperations.RotateLeft(BitConverter.SingleToUInt32Bits(c.Position.Z), 21);
                ref var slot = ref slots[(int)(unchecked(h * 2654435761u) >> shift)];
                if (slot.BlockPlusOne != 0)
                {
                    var other = list[slot.BlockPlusOne - 1];
                    int k = slot.Local;
                    if (other.Vertices[k] == c && other.Drawn!.Value.Points[k] == drawn.Points[j]
                        && other.Drawn.Value.Tissue[k] == drawn.Tissue[j])
                    {
                        indices[start + j] = (uint)slot.To;
                        continue;
                    }
                }
                slot = new() { BlockPlusOne = b + 1, Local = j, To = count };
                indices[start + j] = (uint)count++;
            }
            start += patch.Vertices.Count;
        }
        return count;
    }
    /// <summary>Gathers the points of blocks that a cut changed.</summary>
    public void Refresh(bool all = false) { long lag = Lag.Now; Team.During(() => Gather(all)); Lag.Lap("refresh", ref lag); }
    private void Gather(bool all)
    {
        int cx = (volume.Bx + Chunk - 1) / Chunk, cy = (volume.By + Chunk - 1) / Chunk;
        int Key((int Block, int Piece) k) => k.Block % volume.Bx / Chunk + cx * (k.Block / volume.Bx % volume.By / Chunk + cy * (k.Block / (volume.Bx * volume.By) / Chunk));
        OpenCore(); var dirty = (all ? surface.Patches.Keys : surface.Undrawn.AsEnumerable()).Select(Key).ToHashSet(); surface.Undrawn.Clear(); if (dirty.Count == 0) return;
        var parts = new Dictionary<int, List<SurfacePatch>>(); foreach (var (k, patch) in surface.Patches) { int key = Key(k); if (!dirty.Contains(key) || !coreOpen && MeatFlank.On && patch.Vertices.All(c => (!hipOpen || c.Position.X <= .005f) && !c.IsCut && MeatFlank.Inner(c.Position) && (!MeatFlank.Racks || Soft.NailedPiece < 0 && !Soft.ReleasedBody || Soft.PieceOf(c.Anchor) == Soft.NailedPiece))) continue; if (!parts.TryGetValue(key, out var list)) parts[key] = list = []; list.Add(patch); }
        foreach (int key in dirty) if (!parts.ContainsKey(key)) meshes.Remove(key);
        // The lattice keeps its old IDs. Only the moving pieces distinguish a freed rib.
        HashSet<int>? covered = null;
        if (volume.Ribs && volume.CutLinks > 0)
        {
            covered = [];
            foreach (var patch in surface.Patches.Values)
                foreach (var c in patch.Vertices)
                    if (volume.Kind![c.Anchor] == MeatRib.Loin) covered.Add(Soft.PieceOf(c.Anchor));
        }
        int LegPiece(int side) => hipOpen && Soft.ThighOf(side) is >= 0 and var thigh ? Soft.PieceOf(thigh) : -1; int nearLeg = LegPiece(1), farLeg = MeatFlank.Both ? LegPiece(-1) : -1;
        SurfacePatch[] undrawn = [.. parts.Values.SelectMany(l => l).Where(p => p.Drawn is null)]; Team.Each(undrawn.Length, at =>
        {
            var patch = undrawn[at];
            var points = new SurfaceVertex[patch.Vertices.Count]; var flesh = new Vector2[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                var c = patch.Vertices[i]; points[i] = tissue.Uneven(c); flesh[i] = tissue.At(c.Position);
                if (IsRack(c.Anchor))
                {
                    // Soften only the drawn normal. Hooks and paired cut rims keep their positions.
                    var normal = Vector3.Lerp(c.Normal, points[i].Normal, c.IsCut ? CutRipple : FilmRipple);
                    points[i] = points[i] with { Normal = Vector3.Normalize(normal) };
                    // On uncut racks the second coordinate carries exposed bone and marrow.
                    if (!c.IsCut) flesh[i].Y = volume.IsBone(c.Anchor) ? MeatRib.BoneColour(c.Position, covered is not null && !covered.Contains(Soft.PieceOf(c.Anchor))) : 0;
                    // A sawn end has zero depth everywhere along x. Measure across the loin instead.
                    else flesh[i].X = Math.Clamp((float)-MeatRib.Meat(P3.From(c.Position)), 0, .02f);
                    continue;
                }
                if (volume.Kind is not null && !c.IsCut && flesh[i].X > .004f) flesh[i].Y = .90f + .09f * Math.Clamp((flesh[i].X - .004f) / .010f, 0, 1);
                if (Skin is { Fur: false } && !c.IsCut) flesh[i].Y = Math.Min(flesh[i].Y, .40f);
                if (volume.IsBone(c.Anchor)) flesh[i].Y = 2;
                if (volume.DrawnHunt)
                {
                    // Keep the same displacement on both sides of every shared rim.
                    var pos = Vector3.Lerp(c.Position, points[i].Position, .34f);
                    var normal = Vector3.Normalize(Vector3.Lerp(c.Normal, points[i].Normal, c.IsCut ? .07f : .30f));
                    points[i] = c with { Position = pos, Normal = normal };
                    if (c.IsCut && c.Saw != 0)
                    {
                        // The integer is the face kind. Store depth before folding the long axis.
                        var q = P3.From(c.Position);
                        double insetSaw = -MeatFlank.ToBone(q);
                        double inner = c.Saw == 1 ? .0085 : .0035;
                        float core = (float)Math.Clamp((insetSaw + .001) / inner, 0, .80);
                        flesh[i] = new(c.Saw + .025f + Math.Clamp(flesh[i].X, 0, .02f) + core, 0);
                        continue;
                    }
                    if (!hipOpen || c.Position.X <= .005f) continue;
                    var local = P3.From(c.Position);
                    int half = MeatFlank.SideOf(local), legPiece = half > 0 ? nearLeg : farLeg; var d = local - MeatFlank.JointOf(half);
                    int owner = Soft.PieceOf(c.Anchor);
                    if (owner != Soft.NailedPiece && owner != legPiece) continue;
                    bool legSide = owner == legPiece;
                    // Raw shoulder of the cut. Cooking overwrites the cut tag with browning.
                    if (c.IsCut)
                    {
                        if (c.Position.X < .115f) flesh[i].Y = legSide ? 7 : 5;
                    }
                    else if (volume.IsBone(c.Anchor) || MeatFlank.Depth(local) > .004f)
                        flesh[i].Y = legSide ? 6 : 4;

                    double r2 = d.X * d.X + d.Z * d.Z;
                    if (r2 >= .021 * .021) continue;
                    double gap = MeatFlank.Cup(local);
                    if (Math.Abs(gap) >= .005) continue;
                    // Project the drawn rim onto the shared bowl, with a small rolled lip.
                    double radius = Math.Sqrt(r2);
                    double t = Math.Clamp((radius - MeatFlank.CupRadius) / .0045, -1, 1);
                    double roll = .00145 * (1 - t * t) * (1 - t * t);
                    float fit = (float)(Math.Clamp((.005 - Math.Abs(gap)) / .003, 0, 1) * Math.Clamp((.021 - radius) / .005, 0, 1));
                    var cap = c.Position with { Y = c.Position.Y + half * (float)(roll - gap) };
                    var g = MeatLeg.Slope(MeatFlank.Cup, local).ToVector3();
                    var radial = new Vector3((float)d.X, 0, (float)d.Z) / (float)Math.Max(radius, .0001);
                    g = Vector3.Normalize(g + radial * (float)(half * g.Y * 4 * .00145 / .0045 * t * (1 - t * t)));
                    if (legSide) g = -g;
                    points[i] = points[i] with { Position = Vector3.Lerp(pos, cap, fit),
                        Normal = Vector3.Normalize(Vector3.Lerp(normal, g, .94f * fit)) };
                    flesh[i].Y = (legSide ? 6 : 4) + (c.IsCut ? 1 : 0);
                }
            }
            patch.Drawn = (points, flesh);
        });
        bool shareCorners = Pelts is not null && MeatKitchen.Hunt && MeatFlank.Head;
        long packing = 0;
        uint[] scratch = [];
        foreach (var (key, list) in parts)
        {
            int original = list.Sum(p => p.Vertices.Count), quads = list.Sum(p => p.Quads.Count) / 4, v = 0, n = 0;
            if (original == 0) { meshes.Remove(key); continue; }
            var indices = new uint[quads * 6];
            long began = Lag.Now;
            int count = shareCorners ? NumberCorners(list, original, indices) : original;
            if (shareCorners && began != 0) packing += Stopwatch.GetTimestamp() - began;
            (int At, int To)[] repeats = count == original ? [] : new (int, int)[original - count];
            int skipped = 0;
            var rest = new SurfaceVertex[count]; var flesh = new Vector2[count]; var color = new Vector4[count]; var uncut = new SurfaceVertex[count];
            foreach (var patch in list)
            {
                uint first = (uint)v; var q = patch.Quads;
                var drawn = patch.Drawn!.Value;
                ReadOnlySpan<uint> local = default;
                if (repeats.Length == 0)
                {
                    drawn.Points.CopyTo(rest, v); drawn.Tissue.CopyTo(flesh, v);
                }
                else
                {
                    // Every remaining block also has at least as many triangle indices
                    // as points. Writing this block can only overtake its own map.
                    int start = indices.Length - original + v + skipped;
                    local = indices.AsSpan(start, patch.Vertices.Count);
                    if (n + q.Count / 4 * 6 > start)
                    {
                        if (scratch.Length < local.Length) scratch = new uint[Math.Max(256, local.Length)];
                        local.CopyTo(scratch);
                        local = scratch.AsSpan(0, local.Length);
                    }
                }
                for (int j = 0; j < patch.Vertices.Count; j++)
                {
                    if (repeats.Length != 0)
                    {
                        if (local[j] < v)
                        {
                            repeats[skipped] = (v + skipped, (int)local[j]);
                            skipped++;
                            continue;
                        }
                        rest[v] = drawn.Points[j]; flesh[v] = drawn.Tissue[j];
                    }
                    var c = patch.Vertices[j];
                    uncut[v] = c; var p = MeatVenison.Colour(c.Position, volume.ColourScale);
                    if (IsRack(c.Anchor)) p.Y += MeatRib.ColourTag;
                    color[v++] = new(p, c.IsCut ? .5f : 0);
                }
                for (int i = 0; i < q.Count; i += 4)
                {
                    // Split each quad along its shorter diagonal.
                    int a = q[i], b = q[i + 1], c = q[i + 2], d = q[i + 3]; var p = patch.Vertices;
                    if (Vector3.DistanceSquared(p[a].Position, p[c].Position) > Vector3.DistanceSquared(p[b].Position, p[d].Position)) (a, b, c, d) = (b, c, d, a);
                    uint ia = repeats.Length == 0 ? first + (uint)a : local[a];
                    uint ib = repeats.Length == 0 ? first + (uint)b : local[b];
                    uint ic = repeats.Length == 0 ? first + (uint)c : local[c];
                    uint id = repeats.Length == 0 ? first + (uint)d : local[d];
                    indices[n++] = ia; indices[n++] = ib; indices[n++] = ic;
                    indices[n++] = ia; indices[n++] = ic; indices[n++] = id;
                }
            }
            int halves = 0; foreach (var c in uncut) halves |= c.Position.Y < (float)MeatFlank.Core - .002f ? 2 : c.Position.Y > (float)MeatFlank.Core + .002f ? 1 : 0; var drawnOn = new ForwardVertex[count]; meshes[key] = new() { Points = drawnOn, Halves = halves, Repeats = repeats, Rest = rest, Tissue = flesh, Uncut = uncut, Color = color, Base = new ForwardMesh($"meat-{key}", drawnOn, indices, Hash, "MeatSurface") { VertexColors = color } };
        }
        if (packing > 0) Lag.Add("refresh: shared", packing * 1000.0 / Stopwatch.Frequency);
        version = looked = -1; drawnAt++;
    }

    /// <summary>
    /// Puts how cooked and how brown each point is into the drawn copy. The free places are few: cooked shares the
    /// alpha with "is a cut face" (0..0.49 and 0.5..0.99); brown takes the place of the skin depth outside and of the membrane on a cut face.
    /// </summary>
    /// <summary>In play the colours of one step of heat spread over three pictures: new ones come only ten times a second. Otherwise a picture shows the state at once.</summary>
    public bool InTurns; private readonly List<Piecewise> uncoloured = [];
    /// <summary>A lump goes over or to its place by itself: for that moment the cooking and its colours wait. Colours wait on until it lies still.</summary>
    public bool Turns, Lands;
    private void Colour()
    {
        cool++; if ((Turns || Lands) && InTurns && looked >= 0) return; if (looked != Heat.Version && !(MeatKitchen.Hunt && InTurns && looked >= 0 && uncoloured.Count > 0)) /* on the deer the meshes keep their turn, however slow the pictures */ { cool = 0; bool soon = looked < 0 || uncoloured.Count > 0; /* pictures come more slowly than heat: do not begin again with the same third */ looked = Heat.Version; uncoloured.Clear(); uncoloured.AddRange(meshes.Values); if (soon || !InTurns) share = uncoloured.Count; else share = MeatKitchen.Hunt ? (uncoloured.Count + 5) / 6 : (uncoloured.Count + 2) / 3; }
        if (uncoloured.Count == 0) return;
        Heat.ReadCorners(); // publish once, before the parallel vertex reads
        if (!InTurns && Soft.PoleHeat != null) share = meshes.Count;
        int many6 = Math.Min(share, uncoloured.Count);
        if (MeatFlank.Both && share < meshes.Count)
        {
            // The parts are large and uneven here: a sixth of the corners that change, not a sixth of the parts.
            int most = meshes.Values.Sum(m => m.Touched ? m.OriginalCount : 0) / (Soft.Pole?.Occupied == true ? 18 : 6), sum = 0; many6 = 0; while (many6 < uncoloured.Count && (many6 == 0 || sum < most)) { if (uncoloured[many6].Touched) sum += uncoloured[many6].OriginalCount; many6++; }
        }
        int deer = MeatFlank.Both ? Soft.NailedPiece : -1; var list = uncoloured[..many6]; uncoloured.RemoveRange(0, list.Count); var work = new List<(Piecewise Mesh, int From, Vector4[] Color, Vector2[] Tissue)>();
        foreach (var m in list)
        {
            // An unheated patch on the hanging body cannot become cooked
            // when another piece is over the fire. Recheck after every cut
            // and whenever the body itself becomes a heat source target.
            bool hanging = !m.Touched && !m.Coarse && deer >= 0 && !Heat.IsHot(deer)
                && Soft.Pole is not { Occupied: true };
            if (hanging && m.RawVersion == Soft.Version && m.RawBody == deer && m.RawHeat == Heat.ActiveRevision) continue;
            if (!m.Coarse && Soft.PoleHeat != null)
                for (int n = 0; n < m.Uncut.Length; n++) if (Heat.Roasted(m.Uncut[n].Anchor)) { m.Coarse = true; break; }
            bool any = m.Touched || m.Coarse;
            for (int n = 0; n < m.Uncut.Length && !any; n++)
            {
                int grain = m.Uncut[n].Anchor;
                if (hanging && Soft.PieceOf(grain) != deer) hanging = false;
                any = Heat.Temperature[grain] > Heat.Room + 15 || Heat.Cooked[grain] > 0;
            }
            if (!any)
            {
                m.RawVersion = hanging ? Soft.Version : -1;
                m.RawBody = deer;
                m.RawHeat = Heat.ActiveRevision;
                continue;
            }
            var color = m.Coarse ? m.Tint ??= new Vector4[m.Color.Length] : new Vector4[m.Color.Length];
            if (!m.Coarse) m.HeatTables ??= new MeatHeat.SampleTable?[(color.Length + Bundle / 4 - 1) / (Bundle / 4)];
            var tissue = m.Coarse ? m.Shown ??= new Vector2[color.Length] : new Vector2[color.Length]; for (int n = 0; n < color.Length; n += Bundle / 4) work.Add((m, n, color, tissue));
        }
        if (work.Count == 0) return; Parallel.For(0, work.Count, at =>
        {
            var (m, from, color, tissue) = work[at]; int to = Math.Min(color.Length, from + Bundle / 4);
            var table = m.Coarse ? null : (m.HeatTables![from / (Bundle / 4)] ??= new MeatHeat.SampleTable(to - from));
            for (int n = from; n < to; n++)
            {
                ref readonly var c = ref m.Uncut[n]; int own = Soft.PieceOf(c.Anchor); var (cooked, brown) = own == deer && deer >= 0 && Heat.Cooked[c.Anchor] <= 0 ? default : Heat.Look(c, own, table, n - from); /* what still hangs on the deer is raw */
                // Steam bleaches the fibres before a dry crust forms. Keep actual
                // browning and the shaft tag intact. A small negative value on
                // otherwise unseared faces carries only the film of condensation.
                if (Heat.SteamedAt(c.Anchor) > 0 && own != deer)
                {
                    float pale = Math.Clamp((Heat.PeakAt(c.Anchor) - 36) / (MeatGauge.Ready - 36), 0, 1);
                    cooked = Math.Max(cooked, pale);
                    if ((brown == 0 || Make != null && brown < .012f) &&
                        (c.IsCut || !m.Coarse || !Heat.PoleCell(c.Anchor)))
                        brown = -.03f * pale * Heat.Water[c.Anchor];
                }
                // A smoke tint remains with the surface after plating, but it isn't a sear for scoring.
                // A trace picked up before wrapping must not erase the condensation tag.
                if (Heat.SmokedAt(c.Anchor) is > 0 and var smoke && (brown >= 0 || smoke > .035f))
                    brown = Math.Max(0, brown) + smoke;
                color[n] = m.Color[n] with { W = (c.IsCut ? .5f : 0) + .49f * Math.Clamp(cooked, 0, 1) };
                tissue[n] = c.IsCut ? new(c.Saw != 0 ? m.Tissue[n].X : Math.Clamp(m.Tissue[n].X, 0, .02f), brown) :
                    new(brown + (m.Coarse && Heat.PoleCell(c.Anchor) ? 8 : 0), m.Tissue[n].Y);
            }
        });
        foreach (var (m, from, color, tissue) in work) if (from == 0)
        {
            m.Base = m.Base with { VertexColors = color }; m.Shown = tissue; m.Touched = true;
            if (m.Coarse && m.Rests && m.Marks == null && m.Drawn != null && m.Pucker == null &&
                !m.Fresh && !Soft.Moved(m.Cells) && m.Since == Soft.Version)
            {
                // Sleeping roast. Positions and normals are unchanged.
                var vertices = m.Points!;
                for (int i = 0; i < vertices.Length; i++) vertices[i] = vertices[i] with { Uv = tissue[i] };
                m.Drawn = m.Base with { Vertices = vertices };
            }
            else { m.Rests = false; m.Fresh = true; }
        }
    }
    private int share, cool; // pictures since the last step of heat, so that other rare work falls between two of them
    private int preparedPole = -1;
    private void PrepareFood()
    {
        // In the absence of other movers the whole geometry stays at angle zero.
        int stamp = Soft.Pole is { Occupied: true } pole && Soft.AllAsleep && Soft.Pieces.Count == pole.Loads.Count
            ? pole.Revision : -1;
        if (stamp < 0 || stamp != preparedPole || version != Soft.Version) Soft.PrepareDrawing();
        preparedPole = stamp;
    }

    /// <summary>Lets every drawn point follow the moving cells.</summary>
    public int MeshCount => meshes.Count; private int turn;
    public void Move(int every = 1) { Ready(every); Follow(); }
    private readonly List<(Piecewise Mesh, int From)> moving = [];
    // A new XR view may arrive before the next simulation step. Reuse only
    // geometry already completed by Follow, with the same contact surfaces.
    private readonly record struct DrawingPose(int Revision, bool Nailed, float Board, float Depth,
        bool PlateOpen, MeatDish? Dish, Vector3 Moved, Vector2 Half);
    private DrawingPose preparedPose;
    private bool Lasts(Piecewise m) { m.Cells ??= Soft.CellsOf(m.Hooks); foreach (int cell in m.Cells) if (!Soft.Lasts(cell, m.Since)) return false; return true; }
    /// <summary>The first half: takes from the meat all that the picture needs of it. Afterwards <see cref="MeatSoft.Step"/> may run beside <see cref="Follow"/> and <see cref="Frame"/>; heat, juice, smoke and skin may not.</summary>
    public void Ready(int every = 1)
    {
        long t = Stopwatch.GetTimestamp(); void Lap(int part) { long now = Stopwatch.GetTimestamp(); Took[part] = Stopwatch.GetElapsedTime(t, now).TotalMilliseconds; t = now; } Colour(); Lap(0); PrepareFood(); Lap(1); foreach (var own in Hides) own.FollowPrepared(); Pelts?.Follow(); Lap(2); bool hang = version != Soft.Version; version = Soft.Version; UploadedVertices = meshes.Values.Sum(m => m.Rest.Length);
        int only = turn++; moving.Clear(); drawnAt++;
        preparedPose = new(Soft.DrawingRevision, Soft.Nailed, BoardTop, Soft.BoardHalf.Y, Soft.PlateOpen,
            Soft.Dish, Soft.Dish?.Moved ?? default, Soft.Dish?.Half ?? default);
        foreach (var (key, m) in meshes)
        {
            if (m.MarkAt != markAt)
            {
                m.MarkAt = markAt;
                bool had = m.Marks is not null;
                if (had) Array.Clear(m.Marks!);
                bool any = false, lifted = false;
                if (marks is not null) for (int n = 0; n < m.Rest.Length; n++)
                {
                    int anchor = m.Rest[n].Anchor;
                    byte mark = marks[anchor];
                    foreach (var (set, mask) in packedMarks) if (set.Contains(anchor)) mark |= mask;
                    if (mark == 0) continue;
                    lifted |= (mark & 1) != 0;
                    (m.Marks ??= new byte[m.Rest.Length])[n] = mark; any = true;
                }
                if (!any) m.Marks = null;
                // The first highlight on an unchanged surface only changes UVs.
                // Never reuse an unfinished pose, lifted meat or a previous mark.
                if (any && !had && !lifted && every == 1 && !hang && !m.Fresh &&
                    m.Hooks.Length == m.Rest.Length && m.Cells is not null && !Soft.Moved(m.Cells) &&
                    m.Pose == preparedPose && m.Drawn is not null && ReferenceEquals(m.Completed, m.Drawn))
                {
                    var vertices = m.Points!;
                    var mask = m.Marks!;
                    for (int n = 0; n < mask.Length; n++)
                        if (mask[n] != 0) MarkUv(ref vertices[n].Uv, mask[n]);
                    m.Completed = m.Drawn = m.Base with { Vertices = vertices };
                    foodPicture?.Invalidate();
                    continue;
                }
                m.Fresh |= had || any;
            }
            if (m.Cells is null && m.Hooks.Length == m.Rest.Length && Soft.UsedSaw) m.Cells = Soft.CellsOf(m.Hooks);
            bool fresh = m.Fresh || Soft.Moved(m.Cells); m.Fresh = false; bool loose = m.Loose = m.Hooks.Length != m.Rest.Length || hang && !Lasts(m); if (every > 1 && !loose && !(volume.DrawnHunt && fresh) && (key + only) % every != 0) continue;
            // Only a mesh whose own cells were cut looks up its places again. Sleeping meat keeps its last picture, so nothing is sent to the GPU again.
            if (loose) m.Cells = null; else m.Cells ??= Soft.CellsOf(m.Hooks);
            if (every == 1 && !loose && !fresh && m.Marks is null && m.Drawn is not null &&
                m.Pose == preparedPose && ReferenceEquals(m.Completed, m.Drawn)) continue;
            bool rests = !loose && m.Drawn is not null && Array.TrueForAll(m.Cells!, Soft.Asleep); if (rests && m.Rests && !fresh && every == 1) continue; // every = 0: send all, for the cost test
            m.Rests = rests; m.Since = version; if (loose && m.Hooks.Length != m.Rest.Length) m.Hooks = new MeatSoft.Hook[m.Rest.Length]; m.Points ??= new ForwardVertex[m.Rest.Length]; m.Up ??= new Vector3[m.Rest.Length];
            m.Anew = fresh || loose || every != 1 || m.Slept is null; m.Slept ??= new bool[m.Rest.Length];
            if (m.Touched && !m.Coarse) m.Pucker ??= new Fold[m.Uncut.Length];
            if (!m.Coarse) m.Tint = m.Touched ? m.Base.VertexColors : null;
            for (int n = 0; n < m.Rest.Length; n += Bundle) moving.Add((m, n)); m.Drawn = m.Base with { Vertices = m.Points };
        }
        Soft.Drew(); Lap(3);
    }
    /// <summary>What the last picture took, milliseconds: colours, corners, hide, lists, points; sheet and film of the frame.</summary>
    public readonly double[] Took = new double[7];
    /// <summary>The second half: works out every drawn point.</summary>
    public void Follow()
    {
        long t = Stopwatch.GetTimestamp(); Vector3? tuck = Soft.Nailed && volume.Ribs /* the tips of the rack in the deer, not the ribs of its side */ ? Vector3.Transform(Vector3.UnitZ, kitchen!.LoinSet.Turn) : null; float deep = Soft.BoardHalf.Y; float floor = BoardTop + .0001f; Parallel.For(0, moving.Count, at =>
        {
            var (m, from) = moving[at]; int to = Math.Min(m.Rest.Length, from + Bundle); if (m.Loose) for (int n = from; n < to; n++) m.Hooks[n] = Soft.Attach(m.Rest[n]);
            var vertices = m.Points!; var shown = m.Shown ?? m.Tissue; var tint = m.Tint;
            for (int n = from; n < to; n++)
            {
                bool sleeps = m.Hooks[n].Cell >= 0 && Soft.Asleep(m.Hooks[n].Cell); if (sleeps && m.Slept![n] && !m.Anew) continue; m.Slept![n] = sleeps;
                var up = m.Rest[n].Normal; float done = 0;
                if (m.Pucker is { } folds)
                {
                    float alpha = tint![n].W;
                    done = Math.Clamp((alpha - (m.Uncut[n].IsCut ? .5f : 0)) / .49f, 0, 1);
                    if (done > 0)
                    {
                        // Pucker returns a unit direction even for a zero
                        // displacement. The zero vector marks an unused slot.
                        ref var f = ref folds[n];
                        if (f.Way == default) f = Pucker(m.Uncut[n].Position);
                        up = Vector3.Normalize(up - done * new Vector3(Vector3.Dot(f.X, up), Vector3.Dot(f.Y, up), Vector3.Dot(f.Z, up)));
                    }
                }
                m.Up![n] = up; var (p, normal, way) = m.Hooks[n].Cell < 0 ? (m.Rest[n].Position, up, done > 0 ? m.Pucker![n].Way : default) : done > 0 ? Soft.Deform(m.Hooks[n], up, m.Pucker![n].Way) : (Soft.Deform(m.Hooks[n], up) is var (p1, n1) ? (p1, n1, default(Vector3)) : default);
                // As long as the loin is part of the deer the ends of its ribs are inside the body.
                if (tuck is { } inward && m.Rest[n].Position.Z > .009f && volume.IsBone(m.Rest[n].Anchor)) p -= inward * (m.Rest[n].Position.Z - .009f);
                if (done > 0) p += done * way * m.Pucker![n].Far;
                if (p.Y < floor && p.Y > floor - .003f && (MathF.Abs(p.X) < .27f && MathF.Abs(p.Z) < deep || !Soft.PlateOpen && MathF.Abs(p.X - .425f) < .13f && MathF.Abs(p.Z) < .15f)) p.Y = floor; // contact points are 6 mm apart; hide what lies between them
                else if (p.Y < floor && Soft.Dish?.Top(p) is { } wood && p.Y < wood.High + .0001f && p.Y > wood.High - .004f) p.Y = wood.High + .0001f;
                var uv = shown[n];
                if (m.Marks is { } mask)
                {
                    byte tag = mask[n];
                    if ((tag & 1) != 0) p += (tag & 32) != 0 ? sawShift : Lift((tag & 4) != 0);
                    MarkUv(ref uv, tag);
                }
                vertices[n] = new(p, normal, uv);
            }
        });
        foreach (var (m, from) in moving)
            if (from == 0) { m.Pose = preparedPose; m.Completed = m.Drawn; }
        if (moving.Count != 0) foodPicture?.Invalidate();
        moving.Clear(); drawnAt++; Took[4] = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
    }
    private static void MarkUv(ref Vector2 uv, byte tag)
    {
        if ((tag & 2) != 0) uv.X = -1;
        else if ((tag & 16) != 0) uv.X = -.075f;
        else if ((tag & 8) != 0) uv.Y = (tag & 1) != 0 ? -.76f : -1;
    }
    internal static Vector3 Lift(bool leg) => leg ? new(0, .0045f, .016f) : new(.001f, -.0015f, .013f);
    private const int Bundle = 2048;

    /// <summary>
    /// Cooked meat is wrinkled along its fibres. The shift depends on the place alone, never on the face, so no gap opens at an edge or between two cut faces.
    /// X, Y and Z are the slopes of the shift along the three directions, for the normals.
    /// </summary>
    private readonly record struct Fold(Vector3 Way, float Far, Vector3 X, Vector3 Y, Vector3 Z);
    private static Fold Pucker(Vector3 p)
    {
        static Vector3 At(Vector3 p)
        {
            static float N(Vector3 p, float along, float across, float shift) => MeatJuice.Patch(new Vector3(p.X * along + shift, p.Y * across + shift * .7f, p.Z * across - shift), 1) - .5f;
            float y = .0019f * N(p, 38, 88, 3.1f) + .0004f * N(p, 90, 190, 17.3f), z = .0019f * N(p, 38, 88, 41.7f) + .0004f * N(p, 90, 190, 29.9f), x = .0012f * N(p, 60, 110, 57.1f);
            return new(x, y, z);
        }
        const float e = .0012f; var d = At(p); float far = d.Length();
        return new(far > 1e-7f ? d / far : Vector3.UnitY, far, (At(p + new Vector3(e, 0, 0)) - d) / e, (At(p + new Vector3(0, e, 0)) - d) / e, (At(p + new Vector3(0, 0, e)) - d) / e);
    }

    /// <summary>The wooden plate on its stump, in an evening with the stick.</summary>
    public MeatDish? Dish { get; private set; }
    /// <summary>Mushrooms, herbs and the pot, in the free camp.</summary>
    public MeatLarder? Larder { get; private set; }
    /// <summary>Lets cooking time pass.</summary>
    public void Cook(float seconds) { CookOn(true); Heat.Advance(seconds); Juice.Take(seconds); }
    private float cooks;
    /// <summary>The same, spread over the calls of <see cref="CookOn"/> that follow.</summary>
    public void CookSlowly(float seconds) { CookOn(true); Heat.Begin(cooks = seconds); }
    public void CookOn(bool all = false) { if (!Heat.Busy) return; do Heat.Go(); while (all && Heat.Busy); if (!Heat.Busy) Juice.Take(cooks); }
    // The XR grate samples the moving surface every 12 simulated ticks.
    // Keep the time balance even when fast forward delivers two ticks at once.
    internal void GrateTime(ref float clock, int ticks, float speed)
    {
        for (int i = 0; i < ticks; i++)
        {
            clock += MeatSoft.StepTime;
#if WEB
            const float period = .2f;
            if (clock >= period - 1e-5f)
            {
                CookSlowly(period * speed);
                clock = Math.Max(0, clock - period);
            }
#else
            if (clock > .0999f) { CookSlowly(clock * speed); clock = 0; }
#endif
            CookOn();
        }
    }

    /// <summary>Moves what floats and flows. Call after the meat moved, in real time.</summary>
    public void Flow(float dt) { Juice.Step(dt); Dish?.Step(Soft, dt, Heat, Larder); if (Fire is not null) { if (Kindle is { Active: true }) { Kindle.Advance(dt); foreach (var (at, thick, rise) in Kindle.Smoke) Smoke.Wisp(at, thick, rise); Kindle.Smoke.Clear(); } Fire.Step(dt); foreach (var (at, thick) in Fire.Fumes) Smoke.Burst(at, thick); Fire.Fumes.Clear(); Larder?.Step(Fire, Soft, Smoke, dt); } Smoke.Step(dt, Juice); ParcelSteam(dt); }

    internal static float XrFocus;
    public ForwardCamera Camera()
    {
        XrFocus = Distance;
        Eye = Target + Distance * new Vector3(MathF.Sin(Yaw) * MathF.Cos(Pitch), MathF.Sin(Pitch), MathF.Cos(Yaw) * MathF.Cos(Pitch));
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(Fov, 16f / 9, .02f, 8); projection.M22 *= -1;
        var toLight = Vector3.Normalize(new Vector3(-.75f, .85f, -.38f)); var light = Matrix4x4.CreateOrthographic(1.05f, .8f, .1f, 2); light.M22 *= -1;
        return new(Matrix4x4.CreateLookAt(Eye, Target, Vector3.UnitY) * projection, Eye, Vector3.Normalize(Eye - Target), false,
            Matrix4x4.CreateLookAt(toLight + new Vector3(.13f, 0, 0), new Vector3(.13f, 0, 0), Vector3.UnitZ) * light, toLight, Fire is null ? new(1, .82f, .60f) : new(.55f, .72f, 1), Fire is null ? 4.8f : .75f + 3.6f * (1 - Fire.Strength), 0, 1);
    }

    /// <summary>The line of sight through a window position given as 0..1 from the top left.</summary>
    public (Vector3 Origin, Vector3 Direction) Ray(Vector2 at)
    {
        Camera(); var forward = Vector3.Normalize(Target - Eye); var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY)); var up = Vector3.Cross(right, forward);
        float s = MathF.Tan(Fov / 2); return (Eye, Vector3.Normalize(forward + right * ((at.X * 2 - 1) * s * 16 / 9) + up * ((1 - at.Y * 2) * s)));
    }

    /// <summary>The drawn surface of one lump, as in the last picture.</summary>
    /// <summary>For every lump the grain that the picture shows nearest to a place, how far from it that is and how far the middle of the lump is, in heights of the picture.</summary>
    internal Dictionary<int, (int Grain, Vector3 Point, float Far, float Middle)> Beside(Vector2 at, float aspect)
    {
        var eye = Camera().ViewProjection; var full = new Vector2(aspect, 1); var found = new Dictionary<int, (int, Vector3, float, float)>(); var sums = new Dictionary<int, (Vector2 Sum, int Many)>();
        foreach (var m in meshes.Values)
        {
            if (m.Drawn is null) continue; var v = m.Drawn.Vertices;
            for (int i = 0, skipped = 0; i < m.OriginalCount; i += 3)
            {
                int n = m.Index(i, ref skipped);
                int grain = m.Rest[n].Anchor, piece = Soft.PieceOf(grain); if (piece < 0) continue; var c = Vector4.Transform(new Vector4(v[n].Position, 1), eye); if (c.W <= 0) continue;
                var p = new Vector2(c.X / c.W * .5f + .5f, c.Y / c.W * .5f + .5f); float far = ((p - at) * full).Length(); var s = sums.GetValueOrDefault(piece); sums[piece] = (s.Sum + p, s.Many + 1);
                if (!found.TryGetValue(piece, out var best) || far < best.Item3) found[piece] = (grain, v[n].Position, far, 0);
            }
        }
        foreach (var (piece, s) in sums) { var b = found[piece]; found[piece] = (b.Item1, b.Item2, b.Item3, ((s.Sum / s.Many - at) * full).Length()); }
        return found;
    }
    internal IEnumerable<Vector3> Shell(int piece)
    {
        foreach (var m in meshes.Values)
        {
            if (m.Drawn is null) continue;
            var v = m.Drawn.Vertices;
            for (int i = 0, skipped = 0; i < m.OriginalCount; i++)
            {
                int n = m.Index(i, ref skipped);
                if (Soft.PieceOf(m.Rest[n].Anchor) == piece) yield return v[n].Position;
            }
        }
    }

    // Ownership changes on a cut. The positions and the view can change on every picture.
    internal MeatAim Outline(int piece, Matrix4x4 view)
    {
        var aim = new MeatAim();
        const int mixed = -2;
        foreach (var m in meshes.Values)
        {
            if (m.Drawn is null) continue;
            if (m.ShellAt != Soft.Version)
            {
                int owner = Soft.PieceAt(m.Rest[0].Anchor);
                foreach (ref readonly var p in m.Rest.AsSpan(1))
                    if (Soft.PieceAt(p.Anchor) != owner) { owner = mixed; break; }
                m.ShellPiece = owner;
                m.ShellAt = Soft.Version;
            }
            if (m.ShellPiece == piece)
            {
                foreach (ref readonly var v in m.Drawn.Vertices.AsSpan()) aim.Plot(v.Position, view);
            }
            else if (m.ShellPiece == mixed)
            {
                var vertices = m.Drawn.Vertices;
                for (int n = 0; n < vertices.Length; n++)
                    if (Soft.PieceAt(m.Rest[n].Anchor) == piece) aim.Plot(vertices[n].Position, view);
            }
        }
        aim.Finish();
        return aim;
    }

    /// <summary>The meat under a window position: the point, and the grain it belongs to.</summary>
    public (int Grain, Vector3 Point)? Pick(Vector2 at) { long lag = Lag.Now; var on = Picked(at); Lag.Lap("look: meat", ref lag); return on; }
    private (int Grain, Vector3 Point)? Picked(Vector2 at)
    {
        // One press asks several times for the same place, and most parts of the meat lie nowhere near the line of sight.
        var (origin, direction) = Ray(at); if (pickedAt != drawnAt || parcelPicked != Parcel) { picked.Clear(); pickedAt = drawnAt; parcelPicked = Parcel; } if (picked.TryGetValue((origin, direction), out var known)) return known;
        float best = float.MaxValue; int grain = -1;
        foreach (var m in meshes.Values)
        {
            if (m.Drawn is null) continue; if (!ReferenceEquals(m.Bounded, m.Drawn)) { m.Bounded = m.Drawn; m.PickBoxes = []; m.Low = new(float.MaxValue); m.High = new(float.MinValue); foreach (ref readonly var c in m.Drawn.Vertices.AsSpan()) { m.Low = Vector3.Min(m.Low, c.Position); m.High = Vector3.Max(m.High, c.Position); } }
            if (!Meets(origin, direction, m.Low - new Vector3(1e-4f), m.High + new Vector3(1e-4f))) continue; var vertices = m.Drawn.Vertices; var indices = m.Drawn.Indices;
            // Reject consecutive groups without reordering equal-distance hits.
            const int block = 3 * 96;
            if (indices.Length > block && m.PickBoxes.Length == 0)
            {
                m.PickBoxes = new (Vector3, Vector3)[(indices.Length + block - 1) / block];
                for (int start = 0; start < indices.Length; start += block)
                {
                    var low = new Vector3(float.MaxValue); var high = new Vector3(float.MinValue);
                    int stop = Math.Min(start + block, indices.Length);
                    for (int j = start; j < stop; j++)
                    {
                        var pos = vertices[indices[j]].Position;
                        low = Vector3.Min(low, pos); high = Vector3.Max(high, pos);
                    }
                    m.PickBoxes[start / block] = (low - new Vector3(1e-4f), high + new Vector3(1e-4f));
                }
            }
            for (int start = 0; start < indices.Length; start += block)
            {
                if (m.PickBoxes.Length > 0)
                {
                    var box = m.PickBoxes[start / block];
                    if (!Meets(origin, direction, box.Low, box.High)) continue;
                }
                int stop = Math.Min(start + block, indices.Length);
                for (int i = start; i < stop; i += 3)
                {
                Vector3 a = vertices[indices[i]].Position, e1 = vertices[indices[i + 1]].Position - a, e2 = vertices[indices[i + 2]].Position - a;
                var p = Vector3.Cross(direction, e2); float det = Vector3.Dot(e1, p); if (MathF.Abs(det) < 1e-14f) continue;
                var s = origin - a; float u = Vector3.Dot(s, p) / det; if (u < 0 || u > 1) continue; var q = Vector3.Cross(s, e1); float v = Vector3.Dot(direction, q) / det; if (v < 0 || u + v > 1) continue;
                float t = Vector3.Dot(e2, q) / det; if (t > 0 && t < best && !Wrapped(m.Rest[indices[i]].Anchor)) { best = t; grain = m.Rest[indices[i]].Anchor; }
                }
            }
        }
        return picked[(origin, direction)] = grain < 0 ? null : (grain, origin + direction * best);
    }
    private readonly Dictionary<(Vector3, Vector3), (int Grain, Vector3 Point)?> picked = []; private int drawnAt = 1, pickedAt; // the drawn points moved: what was picked before no longer holds
    private static bool Meets(Vector3 from, Vector3 way, Vector3 low, Vector3 high)
    {
        float near = 0, far = float.MaxValue; for (int axis = 0; axis < 3; axis++) { if (MathF.Abs(way[axis]) < 1e-9f) { if (from[axis] < low[axis] || from[axis] > high[axis]) return false; continue; } float a = (low[axis] - from[axis]) / way[axis], b = (high[axis] - from[axis]) / way[axis]; near = Math.Max(near, Math.Min(a, b)); far = Math.Min(far, Math.Max(a, b)); } return near <= far;
    }

    /// <summary>The wet coat: the triangles of the drawn meat that carry juice, a hair outside it.</summary>
    /// <summary>For checks: the longest sides of drawn triangles, and what they hang on.</summary>
    public string Longest()
    {
        var all = new List<(float L, string What)>(); foreach (var m in meshes.Values) if (m.Drawn is { } d) for (int i = 0; i < d.Indices.Length; i += 3) for (int k = 0; k < 3; k++) { uint a = d.Indices[i + k], b = d.Indices[i + (k + 1) % 3]; float l = Vector3.Distance(d.Vertices[a].Position, d.Vertices[b].Position); if (l > .02f) { int g = m.Rest[a].Anchor, h = m.Rest[b].Anchor; all.Add((l, $"{l * 1000:F0} mm {d.Id} grains {g}/{h} pieces {Soft.PieceOf(g)}/{Soft.PieceOf(h)} cells {Soft.CellOf(g)}/{Soft.CellOf(h)} at {d.Vertices[a].Position} {d.Vertices[b].Position} rest {m.Rest[a].Position} {m.Rest[b].Position}")); } }
        foreach (var d in Hides.SelectMany(own => own.Mesh(Hash))) for (int i = 0; i < d.Indices.Length; i += 3) { var (a, b) = (d.Vertices[d.Indices[i]].Position, d.Vertices[d.Indices[i + 1]].Position); if (Vector3.Distance(a, b) > .03f) all.Add((Vector3.Distance(a, b), $"{Vector3.Distance(a, b) * 1000:F0} mm {d.Id} {a} {b}")); }
        return $"{all.Count} long sides, body {Soft.NailedPiece}\n" + string.Join("\n", all.OrderByDescending(q => q.L).Take(6).Select(q => "  " + q.What));
    }
    /// <summary>Which cube of 16 mm of the uncut shape each corner lies in.</summary>
    private static int[] Cubes(SurfaceVertex[] all) => Array.ConvertAll(all, c => { var p = (c.Position + new Vector3(2)) / .016f; return (int)p.X | (int)p.Y << 10 | (int)p.Z << 20; });
    public int FilmMeshes => meshes.Values.Count(m => m.Film is not null);
    private Vector2 juiceHalf;
    private int wetTurn; private ForwardMesh? onPlate, onBoard, inDish;
    private IEnumerable<ForwardMesh> Film()
    {
        // Where the meat rests, its coat is made anew only every sixth picture; the meshes take turns.
        if (wetTurn++ % (Filmed ? 3 : 6) == (InTurns ? -1 : 0) || InTurns && cool % 6 == 3) Juice.Spread(); var made = new ForwardMesh?[meshes.Count]; var list = meshes.ToArray(); int deer = MeatFlank.Both ? Soft.NailedPiece : -1; // no juice comes from what still hangs on the deer
        Parallel.For(0, list.Length, k =>
        {
            var m = list[k].Value; if (!m.Touched || m.Coarse) return; m.Cling ??= Array.ConvertAll(m.Uncut, c => MeatJuice.Patch(c.Position, 230)); if (ReferenceEquals(m.FilmOf, m.Drawn) && (wetTurn + k) % (Filmed ? 3 : 6) != 0) { made[k] = m.Film; return; } m.FilmOf = m.Drawn; m.Film = null; if (m.Juicy is null || m.JuicyAt != Juice.Spreads && (!(MeatKitchen.Hunt && InTurns) || (wetTurn + k) % 6 == 0)) /* the meshes take turns, so that no picture bears it all */ { m.JuicyAt = Juice.Spreads; m.Juicy ??= new (float, Vector3)[m.Uncut.Length]; for (int n = 0; n < m.Juicy.Length; n++) m.Juicy[n] = deer >= 0 && Soft.PieceOf(m.Uncut[n].Anchor) == deer ? default : Juice.FilmAt(m.Uncut[n].Position); } var from = m.Drawn.Vertices; var tint = m.Base.VertexColors!; var vertices = m.Wet ??= new ForwardVertex[from.Length]; bool any = false, more = false; if (MeatFlank.Both) m.Cubes ??= Cubes(m.Uncut); m.Damp ??= new HashSet<int>();
            for (int n = 0; n < from.Length; n++)
            {
                ref readonly var c = ref m.Uncut[n]; if (deer >= 0 && Soft.PieceOf(c.Anchor) == deer) { vertices[n] = new(from[n].Position, from[n].Normal, new(0, 2)); continue; } var (deep, rise) = m.Juicy[n]; float brown = m.Shown is null ? 0 : c.IsCut ? m.Shown[n].Y : m.Shown[n].X; var normal = from[n].Normal;
                // The film clings in patches, and fat keeps a browned crust moist.
                float cling = m.Cling[n]; if (deep > 0) deep = Math.Max(0, deep - .16f * cling); deep += .10f * Math.Clamp(brown * 1.5f - .1f, 0, 1) * cling; if (c.IsCut) { float done = (tint[n].W - .5f) / .49f; deep += .17f * Math.Clamp(done * 4, 0, 1) * (.35f + cling) * (1 - Math.Clamp(brown * 3, 0, 1)); } if (deep > .03f) any = true; if (deep > .01f && m.Cubes is { } cube) more |= m.Damp.Add(cube[n]);
                if (deep > .03f && m.Hooks[n].Cell >= 0 && rise != default) { var up = m.Up![n]; rise -= up * Vector3.Dot(rise, up); normal = Soft.DeformNormal(m.Hooks[n], Vector3.Normalize(up - rise * 1.1f)); }
                vertices[n] = new(from[n].Position + from[n].Normal * .00018f, normal, new(deep, 2 + Math.Clamp(brown, 0, 1)));
            }
            if (any && m.Cubes is { } at)
            {
                // Only the wet places get a coat: a coat over the whole deer would need as many corners again. A place once wet keeps it, so the list seldom changes.
                if (more || m.Coated is null) { var own = new int[from.Length]; Array.Fill(own, -1); var kept = new List<int>(); var sides = new List<uint>(); var all = m.Drawn.Indices; for (int i = 0; i + 2 < all.Length; i += 3) { if (!m.Damp.Contains(at[all[i]]) && !m.Damp.Contains(at[all[i + 1]]) && !m.Damp.Contains(at[all[i + 2]])) continue; for (int q = 0; q < 3; q++) { int n = (int)all[i + q]; if (own[n] < 0) { own[n] = kept.Count; kept.Add(n); } sides.Add((uint)own[n]); } } m.Coated = ([.. kept], [.. sides]); }
                var (places, faces) = m.Coated.Value; var coat = new ForwardVertex[places.Length]; for (int n = 0; n < coat.Length; n++) coat[n] = vertices[places[n]]; made[k] = m.Film = new ForwardMesh("film-" + list[k].Key, coat, faces, Hash, "MeatJuice");
            }
            else if (any) made[k] = m.Film = new ForwardMesh("film-" + list[k].Key, vertices, m.Drawn.Indices, Hash, "MeatJuice");
        });
        return made.Where(m => m is not null)!;
    }

    /// <summary>The eye glides to where the fire is made, step by step.</summary>
    public void Watch(float dt)
    {
        if (Kindle is not { } k) return; var (yaw, pitch, far, target) = k.View; float t = 1 - MathF.Exp(-dt / .9f); Yaw += (yaw - Yaw) * t; Pitch += (pitch - Pitch) * t; Distance += (far - Distance) * t; Target += (target - Target) * t;
    }

    /// <summary>For the cost test: 0 as in play, 1 the last sheet again, 2 without hair, 3 no sheet.</summary>
    public int SheetTest; private ForwardMesh[]? lastSheet;
    /// <summary>What of the next picture can be made already, once the hide has moved and the last picture is gathered.</summary>
    internal void StepHides() { if (Soft.Pole?.Occupied == true && legBeat % 45 == 0) Pelts?.SingeOnPole(Heat); if (Hides.Length > 1) for (int n = 0; n < 2; n++) (Hides[n].Twin, Hides[n].Across6) = (Hides[1 - n], Vector3.Transform(Vector3.UnitY, kitchen!.LoinSet.Turn)); foreach (var own in Hides) own.Step(); if (Pelts is { Stripped: false } && peltsAt != Soft.Version) { peltsAt = Soft.Version; Pelts.Settle(Soft.PieceOf); } if (MeatKitchen.Hunt && Hides.Length > 1) LegsBusy = kitchen!.StepLegs((leg, p) => { var own = Hides[MeatKitchen.SideOfLeg(leg) > 0 ? 0 : 1]; return keeps7[leg] || !own.Stripped && own.Under6(p) || Pelts?.Under6(p) == true; }, leg => Hides[MeatKitchen.SideOfLeg(leg) > 0 ? 0 : 1].Stripped, ++legBeat, _ => LegsDone++); }
    /// <summary>How many of the drawn legs lose their hide just now, and how many times one came off.</summary>
    internal int LegsBusy, LegsDone; private int legBeat;
    public void Prepare() { foreach (var own in Hides) own.Prepare(Hash); Pelts?.Prepare(Hash); }
    private ForwardMesh[] Sheet() { long t = Stopwatch.GetTimestamp(); foreach (var own in Hides) own.Unseen = Distance * .00018f; if (Pelts is not null) Pelts.Unseen = Distance * .00018f; var made = Sheets(); Lag.Add("frame: hide", Stopwatch.GetElapsedTime(t).TotalMilliseconds); Took[5] = Stopwatch.GetElapsedTime(t).TotalMilliseconds; return made; }
    // Read the same three sheets throughout the visibility pass. A frame with
    // no flesh to check need not walk the sheets at all.
    private struct Coverage
    {
        private bool ready;
        internal MeatSkin.Cover6 Near, Far, Off;
        internal void Read(MeatScene scene)
        {
            if (ready) return;
            Near = new(scene.Hides[0]); Far = new(scene.Hides[1]); Off = new(scene.Pelts);
            ready = true;
        }
        internal int Holds => Near.Tight + Far.Tight + Off.Tight;
        internal bool Opening(Vector3 low, Vector3 high) =>
            Near.Opening(low, high) || Far.Opening(low, high) || Off.Opening(low, high);
    }
    private readonly HashSet<string> bares = [];
    /// <summary>The first cut bares half a deer of flesh, most of it still under the hide. To send it all to the GPU in one picture held that picture up for a fifth of a second: so at once only what lies near an opening, and then one part a picture.</summary>
    private bool Bared(Piecewise m, ref int many, ref Coverage cover)
    {
        string id = m.Base.Id; if (bares.Contains(id)) return true; if (drawnAt < 30) { bares.Add(id); return true; }
        if (many > 0)
        {
            Vector3 from = new(9), till = new(-9);
            foreach (ref readonly var c in m.Uncut.AsSpan()) { from = Vector3.Min(from, c.Position); till = Vector3.Max(till, c.Position); }
            var wide = new Vector3(.02f);
            cover.Read(this);
            if (!cover.Opening(from - wide, till + wide)) return false;
        }
        many++; bares.Add(id); return true;
    }
    private int lookedUp = -1, heldAt = -1, heldFrom;
    // Flesh wholly under attached hide, at least 3 cm from any opening, cannot be seen.
    private bool Under(Piecewise m, ref Coverage cover)
    {
        if (Hides.Length < 2 || m.Under == false) return false;
        cover.Read(this);
        int holds = cover.Holds; if (holds != heldAt) (heldAt, heldFrom) = (holds, drawnAt); bool again = m.Under == true && m.UnderAt != holds && drawnAt - heldFrom > 8 && lookedUp != drawnAt; if (again) { lookedUp = drawnAt; m.Under = null; } /* hide that fell or was taken away leaves no edge behind: one part a picture is looked up again, roughly, and not while the knife is at work */
        if (m.Under is null)
        {
            m.UnderAt = holds;
            (m.From, m.Till, m.Under) = (new(9), new(-9), true); float mid = (float)MeatFlank.Core;
            for (int n = 0, skipped = 0; n < m.OriginalCount; n++)
            {
                var p = m.Uncut[m.Index(n, ref skipped)].Position; m.From = Vector3.Min(m.From, p); m.Till = Vector3.Max(m.Till, p); if (MathF.Abs(p.Y - mid) < .0025f || n % (again ? 24 : 3) != 0) continue;
                if (!(p.Y > mid ? cover.Near : cover.Far).Under(p) && !cover.Off.Under(p)) { m.Under = false; return false; }
            }
        }
        var wide = new Vector3(.03f); var (low, high) = (m.From - wide, m.Till + wide);
        if (cover.Opening(low, high)) { m.Under = false; return false; }
        return true;
    }
    // Visibility and budget checks should not materialize every procedural
    // hair. Query precisely the same sparse samples as the CPU mesh.
    private static int DrawnVertices(ForwardMesh mesh)
    {
#if WEB
        return mesh.VertexCount;
#else
        return mesh.Vertices.Length;
#endif
    }
    private static ForwardVertex DrawnVertex(ForwardMesh mesh, int index)
    {
#if WEB
        if (mesh.Fur is { } fur) return fur.Sample(index);
#endif
        return mesh.Vertices[index];
    }
    /// <summary>What was carried off, or has not come yet, lies far to the left, where nobody looks.</summary>
    private bool Here(ForwardMesh m, Piecewise? meat = null)
    {
        if (!MeatKitchen.On) return true;
        int count = meat?.OriginalCount ?? DrawnVertices(m);
        for (int i = 0, skipped = 0; i < count; i += 7)
            if (DrawnVertex(m, meat is null ? i : meat.Index(i, ref skipped)).Position.X > -2.1f) return true;
        return false;
    }
    private ForwardMesh[] Laid() { if (Hides.Length < 2) return Skin!.Mesh(Hash); Camera(); return [.. Every7().SelectMany(own => own.Mesh(Hash)).Where(m => !m.Id.StartsWith("hair") || Turned(m))]; }
    public static int Balded, Hidden;
    private float Toward(ForwardMesh m)
    {
        int count = DrawnVertices(m), many = 0; float sum = 0;
        for (int n = 0; n < count; n += 31, many++)
        {
            var v = DrawnVertex(m, n);
            sum += Math.Max(0, Vector3.Dot(v.Normal, Vector3.Normalize(Eye - v.Position)));
        }
        return sum / Math.Max(1, many);
    }
    // Hair that all grows away from the eye, round the far slope of the body, is not seen.
    private bool Turned(ForwardMesh m, Piecewise? meat = null)
    {
        int count = meat?.OriginalCount ?? DrawnVertices(m);
        for (int i = 0, skipped = 0; i < count; i += 13)
        {
            int n = meat is null ? i : meat.Index(i, ref skipped);
            var v = DrawnVertex(m, n);
            var to = Eye - v.Position;
            if (Soft.Pole is { Occupied: true } pole && MathF.Abs(v.Position.Z - pole.Centre.Z) < MeatPole.Height) return true;
            if (Vector3.Dot(v.Normal, to) > -.35f * to.Length()) return true;
        }
        return false;
    }
    private ForwardMesh[] Sheets() => SheetTest switch { 0 => lastSheet = Laid(), 1 => lastSheet ??= Laid(), 2 => Skin!.Mesh(Hash)[..1], _ => [] };

    // Once a point is on the inside of a plane, that plane cannot exclude the mesh.
    // Usually the first point settles all five. For an exclusion check every point,
    // including the very tips of the hair, in this picture's pose.
    private static bool Outside(ForwardMesh mesh, Matrix4x4 view)
    {
        int planes = 31;
        foreach (ref readonly var v in mesh.Vertices.AsSpan())
        {
            var p = Vector4.Transform(new Vector4(v.Position, 1), view);
            const float margin = .4f;
            if (p.X >= -4*p.W - margin) planes &= ~1;
            if (p.X <=  4*p.W + margin) planes &= ~2;
            if (p.Y >= -6*p.W - margin) planes &= ~4;
            if (p.Y <=  6*p.W + margin) planes &= ~8;
            if (p.W >= -margin) planes &= ~16;
            if (planes == 0) return false;
        }
        return true;
    }

    /// <summary>The most vertex data one picture held, bytes, and what it was made of. The renderer refuses more than 8,388,608 with all else.</summary>
    /// <summary>The most meshes in one picture: without a device budget the engine takes 128.</summary>
    private const long CornersMost = 523_000; public static long CornersPeak; public static int Thinned; public static int PartsPeak; public static string PartsAt = "";
    internal static int SharedPeak, OutsidePeak;
    public static long InputPeak; public static string InputAt = "";
    // Optional totals after culling, for input checks.
    private static readonly HashSet<string> huntNames = [];
    internal int Omitted { get; private set; }
    internal int LostFood { get; private set; }
    internal HashSet<string>? CheckedMeshes;
    internal int CheckedCorners;
    internal Matrix4x4? Bow;
    internal float RackScale = 1;
    public ForwardFrameInput Frame(int tick, (Vector3 A, Vector3 B, Vector3 Along)? blade = null, bool meat = true)
    {
        if (Soft.Pole != null) shownSteel = blade;
        var camera = Camera();
        long bytes = 0; var list = new List<ForwardMesh>(meshes.Count + 2); var instances = new List<ForwardInstance>(meshes.Count + 2);
        bool pool = Soft.Pole != null;
        var asked = new List<(ForwardMesh Mesh, int Material, Matrix4x4 World, bool Shadow)>();
        void Add(ForwardMesh mesh, int material, Matrix4x4 world, bool shadow = false)
        {
            if (pool && !HuntSlots.Fits(mesh))
            {
                foreach (var part in HuntSlots.Split(mesh)) asked.Add((part, material, world, shadow));
            }
            else asked.Add((mesh, material, world, shadow));
        }
        int air0 = materials.Length - 1; if (Fire is null) { Add(board, 1, Matrix4x4.Identity); Add(table, 3, Matrix4x4.Identity); Add(plate, 4, Matrix4x4.Identity); } else if (MeatKitchen.Hunt) { foreach (var part in HuntWithPlate(kitchen!.HuntMeshes(Hash)))
        if (MeatFlank.Head && MeatKitchen.FaceOf(part.Id) is >= 0 and var face)
        {
            int anchor = Soft.FaceGrain(face);
            if (Wrapped(anchor)) continue;
            if (Soft.UsedSaw && anchor >= 0 && Soft.PieceOf(anchor) < 0) continue;
            if ((liftedFace & 1 << face) != 0) Add(part, air0 - 1, Matrix4x4.CreateTranslation(sawShift), true);
            else if (Soft.UsedSaw && Soft.PieceOf(anchor) != Soft.NailedPiece && Soft.BoneOf(anchor) is { } skull)
                Add(part, air0 - 1, BonePose(skull) * (Soft.Pole?.PoseFor(anchor) ?? Matrix4x4.Identity), true);
            else if ((face < 3 || Eared((face - 3) & 1)) && InSight(part, camera.ViewProjection)) Add(part, air0 - 1, Matrix4x4.Identity);
        }
        else if (Soft.Opened && part.Id == "hunt-deer-body") { } // the dark core, which closed holes in a whole body, would hang out of it
        else if (Soft.Opened && (part.Id == "hunt-deer-legs" ||
            MeatKitchen.Sleeved && (part.Id is "hunt-deer-leg-coat" or "hunt-deer-far-legs") && Faces(part.Id)))
        {
            // The tail goes where the end of the back goes.
            int end = Soft.RumpGrain; if (end < 0 || Soft.PieceOf(end) < 0 || Wrapped(end)) continue;
            if (Soft.PieceOf(end) != Soft.NailedPiece && Soft.BoneOf(end) is { } back0) Add(part, air0 - 1, BonePose(back0) * (Soft.Pole?.PoseFor(end) ?? Matrix4x4.Identity), true); else if (InSight(part, camera.ViewProjection)) Add(part, air0 - 1, Matrix4x4.Identity);
        }
        else if (MeatKitchen.LegOf(part.Id) is >= 0 and var leg0)
        {
            if (Soft.FootGone(leg0) || Parcel >= 0 && Wrapped(Soft.FootGrain(leg0))) continue;
            bool off0 = Soft.FootOff(leg0) || Lifted(leg0), flesh = false;
            var mesh0 = Soft.PoleHeat == null ? kitchen.LegDrawing(leg0, Hash) : kitchen.LegMesh(leg0, Hash);
            if (Soft.PoleHeat != null) mesh0 = RoastedFoot(leg0, mesh0, out flesh);
            if (!ReferenceEquals(legsSeen[leg0], mesh0))
            {
                if (legsSeen[leg0] is { } gone0) boxes.Remove(gone0);
                legsSeen[leg0] = mesh0;
            }
            if (off0 || InSight(mesh0, camera.ViewProjection))
                Add(mesh0, flesh ? 0 : air0 - 1, off0 ? Soft.Pole?.Leg(leg0, FootPose(leg0)) ?? FootPose(leg0) : Matrix4x4.Identity, off0);
        }
        else if (part.Id == "hunt-grip") { if (blade is { } own && Matrix4x4.Invert(Steel(kitchen.HuntKnife), out var back)) Add(part, air0 - 1, back * Steel(own, RackScale)); } else if (part.Id.StartsWith("hunt-deer-") && !Faces(part.Id) || part.Id == "hunt-deer-loop" && (Soft.FootOff(0) || Soft.FootGone(0) || Lifted(0)) || part.Id == "hunt-deer-loop-far" && (Soft.FootOff(1) || Soft.FootGone(1) || Lifted(1))) { } else if (part.Id is "hunt-deer-shank" or "hunt-deer-shank-far") { int of = part.Id.EndsWith("far") ? -1 : 1; if (Soft.OffOf(of)) Add(part, air0 - 1, Shank(of), true); else if (InSight(part, camera.ViewProjection)) Add(part, air0 - 1, Matrix4x4.Identity); } else if (InSight(part, camera.ViewProjection)) Add(part, air0 - 1, Matrix4x4.Identity); Add(Fire.Bed(Hash), air0 - 1, Matrix4x4.Identity); Add(Dish!.ShadedWood(Hash, Soft), air0 - 1, Matrix4x4.CreateTranslation(Dish.Moved), true); } else { Add(camp!, air0 - 1, Matrix4x4.Identity); if (kitchen is not null) foreach (var part in kitchen.Meshes(Hash, Target.X, Distance)) Add(part, air0 - 1, Matrix4x4.Identity); if (kitchen is not null && MathF.Abs(MeatKitchen.Box.X - Target.X) < .30f + Distance * .60f) { var (lid, turned) = kitchen.Lidded(Hash); Add(lid, air0 - 1, turned, true); } Add(Fire.Bed(Hash), air0 - 1, Matrix4x4.Identity); if (Dish?.Table(Hash) is { } laid0) Add(laid0, air0 - 1, Matrix4x4.Identity); if (Dish?.Brought(Hash) is { } own0) Add(own0, air0 - 1, Matrix4x4.Identity); foreach (var stick in Spits) { var (mesh, world) = stick.Draw(Hash); Add(mesh, air0 - 1, world, true); } if (Larder is not null) foreach (var (mesh, world) in Larder.Draw(Hash, Eye)) Add(mesh, air0 - 1, world, true); if (Dish is not null) Add(Dish.Wood(Hash), air0 - 1, Matrix4x4.CreateTranslation(Dish.Moved), true); if (Dish?.Strewing(Hash, Heat) is { } salt) Add(salt, air0 - 1, Matrix4x4.Identity, true); if (Kindle is not null) foreach (var (mesh, world) in Kindle.Draw(Hash)) Add(mesh, air0 - 1, world, true); } foreach (var w in MeatKitchen.Hunt ? [] : walls) if (!MeatKitchen.Hunt || w.Vertices.Min(v => v.Position.Z) < 0) Add(w, 3, Matrix4x4.Identity);
        if (EarthMesh() is { } earth && !Outside(earth, camera.ViewProjection))
            Add(earth, air0 - 1, Matrix4x4.Identity, true);
        if (MakeMesh() is { } hearth && !Outside(hearth, camera.ViewProjection))
            Add(hearth, air0 - 1, Matrix4x4.Identity, true);
        if (MakeGhost() is { } ghost && !Outside(ghost, camera.ViewProjection))
            Add(ghost, air0 - 1, Matrix4x4.Identity, true);
        if (Soft.Pole is { } pole) foreach (var (mesh, world) in pole.Draw()) Add(mesh, air0 - 1, world, true);
        if (Bow is { } pose && MeatKitchen.Hunt) Add(kitchen!.BowSaw(Hash), air0 - 1, pose);
        int whole = 0; if (Hides.Length > 1) for (int n = 0; n < 2; n++) if (Hides[n].Whole6) whole |= 1 << n; /* below a hide that nobody has touched the flesh cannot be seen */ int bared = 0;
        Coverage cover = default;
        if (meat && whole == 3)
        {
            // While the deer is whole: what lies deep under the hide is looked up, a part a picture, and the flesh is drawn a few times behind the hide, so that the first cut need not wait for either.
            if (meshes.Values.FirstOrDefault(m => m.Under is null) is { } next9) Under(next9, ref cover); if (drawnAt < 24 && meshes.Values.Where(m => m.Drawn is not null).MinBy(m => m.OriginalCount) is { } first9) Add(first9.Drawn, 0, Matrix4x4.Identity);
        }
        int shared = 0;
        if (meat) foreach (var m in meshes.Values)
        {
            if ((m.Halves & ~whole) == 0 || Under(m, ref cover) || !Here(m.Drawn, m)) continue;
            if (Hides.Length >= 2 && (!Turned(m.Drawn, m) || !Bared(m, ref bared, ref cover))) continue;
            shared += m.Repeats.Length;
            if (Unwrapped(m.Drawn, m) is { } visible) PutFood(visible, 0, Add);
        }
        SharedPeak = Math.Max(SharedPeak, shared);
        if (meat && Skin is not null) foreach (var m in Sheet()) if (Here(m) && Unwrapped(m) is { } visibleHide) PutFood(visibleHide, 2, Add);
        if (Soft.Pole is not { Occupied: true }) banks = null;
        if (meat) foreach (var own in Every7()) if (own.Falling(tick) is { } fold) Add(fold.Mesh, 2, fold.World);
        if (blade is { } k)
        {
            Add(knife, 3, Steel(k, RackScale), true);
        }
        if (ShowsJuice) { bool now = Filmed || onPlate is null; if (now || (InTurns ? cool % 3 == 1 : tick % 3 == 0)) onPlate = Juice.Plate.Mesh("juice-plate", BoardTop, Hash); if (now || juiceHalf != (Dish?.Half ?? default) || (InTurns ? cool % 3 == 2 : tick % 3 == 0)) { juiceHalf = Dish?.Half ?? default; onBoard = Juice.Board.Mesh("juice-board", BoardTop, Hash); inDish = Dish is not null && (Dish.Out || Larder is not null) ? Juice.Dish!.Mesh("juice-dish", Dish.Floor - Dish.Moved.Y, Hash) : null; } if (onPlate is { } a) Add(a, 7, Matrix4x4.Identity); if (onBoard is { } b) Add(b, 7, Matrix4x4.Identity); if (inDish is { } h) Add(h, 7, Matrix4x4.CreateTranslation(Dish!.Moved)); if (meat) { long t = Stopwatch.GetTimestamp(); foreach (var f in Film()) if (Unwrapped(f) is { } film) Add(film, 6, Matrix4x4.Identity); Took[6] = Stopwatch.GetElapsedTime(t).TotalMilliseconds; } if (Juice.Mesh(Eye, Hash) is { } c) Add(c, 6, Matrix4x4.Identity); }
        if (!MeatKitchen.Hunt && Larder?.Broth(Hash) is { } broth) Add(broth, 7, Matrix4x4.Identity);
        if (Fire is not null) Add(Fire.Mesh(Eye, Hash, Juice), air0, Matrix4x4.Identity);
        if (ShowsSmoke && Smoke.Mesh(Eye, Target, Hash) is { } air) Add(air, 5, Matrix4x4.Identity);
        // The renderer takes 8 MiB of values that go with corners, 16 bytes each. Many cuts in a long body come near it: then the coat of the parts one does not cut goes first.
        int limit = pool ? HuntSlots.Count : 128;
        long corners = asked.Sum(m => (long)DrawnVertices(m.Mesh)); CornersPeak = Math.Max(CornersPeak, corners);
        bool carried = Pelts is not null && MeatKitchen.Hunt && MeatFlank.Head;
        if (carried && (corners > CornersMost || asked.Count > limit))
        {
            // On a large cut, exhaust the strictly off-screen meshes before the
            // fallback that estimates how much of a tuft faces the camera.
            int outside = 0;
            for (int i = asked.Count - 1; i >= 0 && (corners > CornersMost || asked.Count > limit); i--)
            {
                var item = asked[i];
                if (!Outside(item.Mesh, item.World * camera.ViewProjection)) continue;
                outside += DrawnVertices(item.Mesh);
                corners -= DrawnVertices(item.Mesh);
                asked.RemoveAt(i); Hidden++;
            }
            OutsidePeak = Math.Max(OutsidePeak, outside);
        }
        if (corners > CornersMost)
        {
            // First the hair that the body itself hides: it all turns away from the eye.
            foreach (var hair in asked.Where(q => q.Mesh.Id.StartsWith("hair")).Select(q => (Own: q, To: Toward(q.Mesh))).Where(q => q.To < .11f).OrderBy(q => q.To).ToArray()) if (corners > CornersMost) { corners -= DrawnVertices(hair.Own.Mesh); asked.Remove(hair.Own); Hidden++; }
            if (corners > CornersMost) { Thinned++; } foreach (string less in new[] { "hunt-deer-leg-coat", "hunt-deer-coat-2", "hunt-deer-coat-1", "hunt-deer-coat-0", "hunt-deer-far-legs", "hunt-deer-far-1", "hunt-deer-far-0", "hunt-deer-tree" }) if (corners > CornersMost) corners -= asked.Where(q => q.Mesh.Id == less).Sum(q => (long)DrawnVertices(q.Mesh)) is var n && asked.RemoveAll(q => q.Mesh.Id == less) > 0 ? n : 0; /* then the hair of the hide itself, where it turns away from the eye the most */ if (corners > CornersMost) foreach (var hair in asked.Where(q => q.Mesh.Id.StartsWith("hair")).OrderBy(q => Toward(q.Mesh)).ToArray()) if (corners > CornersMost) { corners -= DrawnVertices(hair.Mesh); asked.Remove(hair); Balded++; } }
        if (pool || MeatKitchen.Hunt && MeatFlank.Head)
        {
            // A close view of one end often excludes the other end altogether.
            // Moving meshes cannot use the permanent box cache.
            if (!carried) for (int i = asked.Count - 1; i >= 0 && (corners > CornersMost || asked.Count > limit); i--)
            {
                var item = asked[i];
                Vector3 low = new(float.MaxValue), high = new(float.MinValue);
                foreach (ref readonly var v in item.Mesh.Vertices.AsSpan())
                {
                    low = Vector3.Min(low, v.Position);
                    high = Vector3.Max(high, v.Position);
                }
                if (InView((low, high), item.World * camera.ViewProjection)) continue;
                corners -= DrawnVertices(item.Mesh);
                asked.RemoveAt(i); Hidden++;
            }
            if (pool && asked.Count > limit) HuntSlots.Pack(asked, limit);
            // Older stages use permanent mesh names.
            if (!pool) for (int i = asked.Count - 1; i >= 0; i--)
            {
                var mesh = asked[i].Mesh;
                if (huntNames.Contains(mesh.Id)) continue;
                if (huntNames.Count < (mesh.Id.StartsWith("film-") ? 118 : 128)) { huntNames.Add(mesh.Id); continue; }
                if (!mesh.Id.StartsWith("film-")) LostFood++;
                corners -= DrawnVertices(mesh); asked.RemoveAt(i); Omitted++;
            }
            if (asked.Count > limit || corners > CornersMost)
            {
                // Drop film and scenery before any of the food or tools.
                static int Rank(string id) => id.StartsWith("film-") ? 0 : id.StartsWith("hair") ? 1 :
                    id is "smoke" or "hunt-deer-tree" or "hunt-deer-trunk" || id.StartsWith("juice-") ? 2 :
                    id.StartsWith("meat-") || id.StartsWith("pole-") || id.StartsWith("hunt-leg-") || MeatKitchen.FaceOf(id) >= 0 ||
                    id is "knife" or "hunt-bow-saw" or "hunt-earth" or "hunt-make" or "hunt-make-ghost" ? 4 : 3;
                foreach (var item in asked.OrderBy(q => Rank(q.Mesh.Id)).ThenByDescending(q => DrawnVertices(q.Mesh)).ToArray())
                {
                    if (asked.Count <= limit && corners <= CornersMost) break;
                    if (Rank(item.Mesh.Id) == 4) LostFood++;
                    corners -= DrawnVertices(item.Mesh); asked.Remove(item); Omitted++;
                }
            }
        }
        if (pool) (huntSlots ??= new()).Reserve(asked);
        foreach (var item in asked)
        {
            var mesh = pool ? huntSlots!.Bind(item.Mesh) : item.Mesh;
            bytes += DrawnVertices(mesh) * 48L + mesh.Indices.Length * 4L; list.Add(mesh);
            instances.Add(new((uint)list.Count, list.Count - 1, item.Material, item.World, item.Shadow || item.Material is not (3 or > 4), mesh.Id));
        }
        if (CheckedMeshes is { } used)
        {
            int sent = 0;
            foreach (var mesh in list) { used.Add(mesh.Id); sent += DrawnVertices(mesh); }
            CheckedCorners = Math.Max(CheckedCorners, sent);
        }
        if (list.Count > PartsPeak) (PartsPeak, PartsAt) = (list.Count, string.Join(", ", asked.Select(q => q.Mesh).GroupBy(m => m.Id.Split('-')[0]).OrderByDescending(g => g.Count()).Take(5).Select(g => $"{g.Key} {g.Count()}")));
        if (bytes > InputPeak) (InputPeak, InputAt) = (bytes, $"at x {Target.X:F2}, {Distance:F2} m: " + string.Join(", ", asked.Select(q => q.Mesh).GroupBy(m => m.Id.Split('-')[0]).OrderByDescending(g => g.Sum(m => (long)DrawnVertices(m))).Take(7).Select(g => $"{g.Key} {g.Sum(m => DrawnVertices(m) * 48L + m.Indices.Length * 4L) / 1e6:F2}")));
        string state = $"tick={tick};pieces={Soft.Pieces.Count};cuts={volume.CutLinks}";
        var binding = new ForwardBinding("meat-volume", Hash, state, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state))), Hash, tick, 1, 1);
        if (Fire is not null) Fire.Seen = Distance < 1.6f ? Target.X : null; return new(binding, new([.. list], materials, [.. instances], camera) { Environment = Fire is null ? Room.Value : Night.Value, Lighting = Fire?.Lights() }, "Desktop", true, false, []) { DepthPrepass = true }; // without it every hidden cut face is shaded too
    }

    /// <summary>Ear and eye go with the hide of the head.</summary>
    private bool Eared(int half) { if (Hides.Length <= half) return false; var hide = Hides[half]; int side = half == 0 ? 1 : -1; bool Has(Vector3 p) => hide.Under6(p) || Pelts?.Under6(p) == true; return Has(MeatKitchen.EarAt(side)) && Has(MeatKitchen.EyeAt(side)); }
    /// <summary>Whether a part of the deer is on the side one looks at: the hair of the other side is not drawn, nor the trunk while it stands between.</summary>
    private bool Faces(string part)
    {
        float round = MathF.Abs(MathF.IEEERemainder(Yaw, MathF.Tau));
        if (part.StartsWith("hunt-deer-far")) return round > 1.0f; if (part.StartsWith("hunt-deer-coat")) return round < 2.3f;
        if (part != "hunt-deer-trunk") return true; var (at, wide) = kitchen!.Stem; var eye = new Vector2(Eye.X, Eye.Z); var to = new Vector2(Target.X, Target.Z) - eye; float along = Vector2.Dot(at - eye, to) / Math.Max(.0001f, to.LengthSquared());
        return along < -.25f || along > 1 || Vector2.Distance(at, eye + to * Math.Max(0, along)) > wide + .15f;
    }
    /// <summary>The balls of the drawn foot, in the places of the uncut meat.</summary>
    internal (Vector3 At, float Wide)[] Foot() { var hung = kitchen!.LoinSet; var back = Quaternion.Conjugate(hung.Turn); return [.. kitchen.ShankBalls().Select(b => (Vector3.Transform(b.At - hung.To, back) + hung.From, b.Wide))]; }

    private Matrix4x4 BonePose(MeatBone bone)
    {
        var hung = kitchen!.LoinSet;
        Matrix4x4.Invert(Matrix4x4.CreateTranslation(-hung.From) * Matrix4x4.CreateFromQuaternion(hung.Turn) * Matrix4x4.CreateTranslation(hung.To), out var uncut);
        return uncut * Matrix4x4.CreateFromQuaternion(bone.Pose.Turn) * Matrix4x4.CreateTranslation(bone.ToWorld(Vector3.Zero));
    }
    internal void PrepareFace()
    {
        if (!MeatFlank.Head || Soft.FacePoints is not null) return;
        var hung = kitchen!.LoinSet;
        var back = Quaternion.Conjugate(hung.Turn);
        var points = Soft.FacePoints = new Vector3[7][];
        foreach (var part in kitchen.HuntMeshes(Hash))
            if (MeatKitchen.FaceOf(part.Id) is >= 0 and var i)
                points[i] = [.. part.Vertices.Select(v => Vector3.Transform(v.Position - hung.To, back) + hung.From).Distinct()];
    }
    internal void PrepareForefoot()
    {
        if (!MeatKitchen.Sleeved || Soft.FrontFoot.Length > 0) return;
        var hung = kitchen!.LoinSet;
        var back = Quaternion.Conjugate(hung.Turn);
        var balls = Soft.FrontFoot = new (Vector3, float)[17];
        for (int n = 0; n < balls.Length; n++)
        {
            var (at, wide) = kitchen.LegAt(2, n / 16f);
            balls[n] = (Vector3.Transform(at - hung.To, back) + hung.From, wide);
        }
    }

    /// <summary>How far the drawn end of the leg went since the deer was whole.</summary>
    internal Matrix4x4 Shank(int side = 0)
    {
        if (side == 0) side = MeatFlank.Near;
        return FootPose(side > 0 ? 0 : 1);
    }
    internal Matrix4x4 FootPose(int leg)
    {
        if (Lifted(leg)) return Matrix4x4.CreateTranslation(sawShift);
        int side = MeatKitchen.SideOfLeg(leg);
        if (Soft.FootOff(leg) && Soft.BoneOf(Soft.FootGrain(leg)) is { } shin) return BonePose(shin);
        if (leg >= 2) return Matrix4x4.Identity;
        if (Soft.LegBones(side) is not { } b) return Matrix4x4.Identity; var set = kitchen!.LoinSet; static Matrix4x4 Of(Vector3 h, Vector3 k, Vector3 s) { var x = Vector3.Normalize(s - h); var y = k - (h + s) / 2; y = Vector3.Normalize(y - x * Vector3.Dot(x, y)); var z = Vector3.Cross(x, y); return new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, s.X, s.Y, s.Z, 1); }
        Vector3 Hung(int k) => set.To + Vector3.Transform(b.Was[k] - set.From, set.Turn); Matrix4x4.Invert(Of(Hung(0), Hung(1), Hung(2)), out var back); return back * Of(b.Is[0], b.Is[1], b.Is[2]);
    }
    private static Matrix4x4 Steel((Vector3 A, Vector3 B, Vector3 Along) k, float scale = 1) { Vector3 x = k.B - k.A, y = -Vector3.Normalize(k.Along) * (.035f * scale), z = Vector3.Normalize(Vector3.Cross(x, y)) * (.0012f * scale), o = (k.A + k.B) / 2 + y / 2; return new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, o.X, o.Y, o.Z, 1); }

    private readonly Dictionary<ForwardMesh, (Vector3 Low, Vector3 High)> boxes = []; private readonly ForwardMesh?[] legsSeen = new ForwardMesh?[4]; /* a leg whose hide is drawn off is a new mesh in every picture: only the last one is kept */
    /// <summary>Whether any of what stands still can be in the picture: its box is not wholly beyond one edge of it.</summary>
    private bool InSight(ForwardMesh m, Matrix4x4 view)
    {
        if (!boxes.TryGetValue(m, out var b)) { b = (new(9999), new(-9999)); foreach (var c in m.Vertices) b = (Vector3.Min(b.Low, c.Position), Vector3.Max(b.High, c.Position)); boxes[m] = b; }
        return InView(b, view);
    }
    private static bool InView((Vector3 Low, Vector3 High) b, Matrix4x4 view)
    {
        int left = 0, right = 0, under = 0, over = 0, behind = 0; for (int n = 0; n < 8; n++) { var p = Vector4.Transform(new Vector4((n & 1) == 0 ? b.Low.X : b.High.X, (n & 2) == 0 ? b.Low.Y : b.High.Y, (n & 4) == 0 ? b.Low.Z : b.High.Z, 1), view); if (p.X < -4*p.W-.4f) left++; if (p.X > 4*p.W+.4f) right++; if (p.Y < -6*p.W-.4f) under++; if (p.Y > 6*p.W+.4f) over++; if (p.W <= 0) behind++; }
        return left < 8 && right < 8 && under < 8 && over < 8 && behind < 8;
    }

    /// <summary>A hunter's knife in a unit box: the handle at -x, the tip at +x, the edge at -y.</summary>
    private static ForwardMesh Knife()
    {
        var v = new List<ForwardVertex>(); var idx = new List<uint>(); Shape([new(-.24f, -.42f), new(.16f, -.50f), new(.32f, -.42f), new(.43f, -.22f), new(.50f, .10f), new(.36f, .32f), new(.20f, .42f), new(-.24f, .42f)], .5f, 10); if (!MeatKitchen.Hunt) Shape([new(-.50f, -.30f), new(-.44f, -.38f), new(-.24f, -.30f), new(-.22f, -.48f), new(-.20f, -.48f), new(-.20f, .46f), new(-.24f, .46f), new(-.46f, .44f), new(-.50f, .34f)], 5, 20);
        return new ForwardMesh("knife", [.. v], [.. idx], Hash, "MeatScene") { VertexColors = [.. Enumerable.Repeat(Vector4.One, v.Count)] };
        void Shape(Vector2[] line, float thick, float mark)
        {
            foreach (float side in new[] { 1f, -1f }) { uint s = (uint)v.Count; foreach (var p in line.Prepend(new((line[0].X + line[^1].X + line[2].X) / 3, 0))) v.Add(new(new(p, thick * side), Vector3.UnitZ * side, new(mark + .05f + .8f * (p.X + .5f), p.Y + .5f))); for (uint n = 0; n < line.Length; n++) { uint a = s + 1 + n, b = s + 1 + (n + 1) % (uint)line.Length; idx.AddRange(side > 0 ? [s, a, b] : [s, b, a]); } }
            for (int n = 0; n < line.Length; n++) { Vector2 p = line[n], q = line[(n + 1) % line.Length]; var normal = Vector3.Normalize(new(q.Y - p.Y, p.X - q.X, 0)); uint s = (uint)v.Count; foreach (var c in new[] { new Vector3(p, -thick), new(q, -thick), new(q, thick), new(p, thick) }) v.Add(new(c, normal, new(mark + .05f + .8f * (c.X + .5f), c.Y + .5f))); idx.AddRange([s, s + 1, s + 2, s, s + 2, s + 3]); }
        }
    }
    private static ForwardMesh Slab(string id, Vector3 lo, Vector3 hi)
    {
        var v = new List<ForwardVertex>(); var idx = new List<uint>(); var c = (lo + hi) / 2; var h = (hi - lo) / 2;
        foreach (var n in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
        {
            var u = MathF.Abs(n.Y) > .5f ? Vector3.UnitX : Vector3.UnitY; var w = Vector3.Cross(n, u); uint s = (uint)v.Count;
            foreach (var (a, b) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }) v.Add(new(c + (n + u * a + w * b) * h, n, new(a, b)));
            idx.AddRange([s, s + 1, s + 2, s, s + 2, s + 3]);
        }
        return new ForwardMesh(id, [.. v], [.. idx], Hash, "MeatScene") { VertexColors = [.. Enumerable.Repeat(Vector4.One, v.Count)] };
    }
}

internal static class MeatGlsl
{
    /// <summary>
    /// Made to match photographs of raw venison: lean, almost even red-brown muscle, one or two seams of connective tissue
    /// that swell and fade, a wet fine-grained cut face, and patches of blue-grey silverskin outside.
    /// The pattern lives in the uncut shape, so a cut face continues what is seen on the outside.
    /// </summary>
    public const string Meat = """
        varying vec3 vNormal;
        varying vec3 vWorldPosition;
        varying vec2 vUv;
        uniform sampler2D fiber;
        uniform sampler2D grain;
        uniform sampler2D noise;
        uniform sampler2D bump;
        float fast(vec3 x) {
            vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
            vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
            return mix(two.x, two.y, f.z);
        }
        vec2 relief(vec2 face, vec2 along, vec2 many, float shift) {
            vec2 g = vec2(0.0), at = face * along;
            if (many.x > 0.0) g += (textureLod(bump, at * 9.0, 0.0).rg - 0.5) * many.x;
            if (many.y > 0.0) g += (textureLod(bump, (at.yx + shift) * 31.0, 0.0).gr - 0.5) * many.y;
            return g * along;
        }
        void main() {
            vec3 p = (vColor.rgb - 0.5) * 0.4;
            float cut = step(0.4975, vColor.a), cooked = clamp((vColor.a - 0.5 * cut) / 0.49, 0.0, 1.0);
            float brown = cut > 0.5 ? vUv.y : vUv.x, membrane = cut > 0.5 ? 0.0 : vUv.y;
            float dew = cooked > 0.02 && brown > -0.04 ? smoothstep(0.0, 0.025, -brown) : 0.0;
            // Raw meat carries its own membrane value on a cut face, which is not a crust.
            if (cooked < 0.02) brown = 0.0; brown *= smoothstep(0.02, 0.2, cooked);
            vec3 n = normalize(vNormal);
            vec3 px = dFdx(p), py = dFdy(p), wx = dFdx(vWorldPosition), wy = dFdy(vWorldPosition);
            float pixel = max(length(px), length(py));
            // The pattern must not swim when the meat turns, so its planes are chosen in the uncut shape.
            vec3 flat0 = cross(px, py); vec3 still = flat0 / max(length(flat0), 1e-12);
            // Fibres run along x and wander a little.
            vec3 q = p + 0.0022 * vec3(0.0, sin(p.x * 61.0 + p.z * 47.0), sin(p.x * 53.0 - p.y * 58.0 + 1.7));
            vec3 w = pow(abs(still) + 0.0001, vec3(5.0)); w /= w.x + w.y + w.z;
            // Each picture is read only where its plane counts, at a level chosen by hand so that this may sit in a branch.
            float level = max(0.0, log2(pixel * 4200.0)), fine = 0.0;
            if (w.x > 0.03) { vec2 u = q.zy / 0.11; fine += w.x * (textureLod(grain, u, level).g - textureLod(grain, u, 5.0).g); }
            if (w.y > 0.03) { vec2 u = q.xz / 0.13; fine += w.y * (textureLod(fiber, u, level).g - textureLod(fiber, u, 5.0).g); }
            if (w.z > 0.03) { vec2 u = q.xy / 0.13 + 0.37; fine += w.z * (textureLod(fiber, u, level).g - textureLod(fiber, u, 5.0).g); }
            fine *= 14.0; fine = fine > 0.0 ? 0.14 * fine / (0.14 + fine) : 0.34 * fine / (0.34 - fine);
            float cloud = fast(q * vec3(16.0, 38.0, 38.0) + 5.0), strand = 0.5;
            vec3 color;
            if (cut > 0.5) {
                color = mix(vec3(0.200, 0.020, 0.015), vec3(0.285, 0.032, 0.024), cloud) * 0.96;
            } else {
                strand = fast(q * vec3(24.0, 260.0, 260.0));
                color = mix(vec3(0.120, 0.015, 0.013), vec3(0.215, 0.030, 0.025), 0.45 * cloud + 0.55 * strand);
            }
            color *= 1.0 + fine;
            // The rim of a cut: the skin drags over the edge and fibre ends fray, so it is ragged, brighter and rounded. It is pale only under silverskin.
            float rim = 0.0, dome = 0.0;
            if (cut > 0.5) {
                if (vUv.x < 0.0034 + pixel) {
                    float torn = fast(q * vec3(300.0, 620.0, 620.0) + 3.0), patchy = fast(q * vec3(60.0, 110.0, 110.0) + 11.0);
                    float reach = 0.0004 + 0.0022 * torn * smoothstep(0.25, 0.85, patchy);
                    rim = (1.0 - smoothstep(reach, reach + 0.0004 + pixel, vUv.x)) * (1.0 - 0.85 * cooked);
                    vec3 edge = mix(vec3(0.340, 0.050, 0.038), vec3(0.420, 0.180, 0.165), smoothstep(0.55, 0.8, patchy));
                    color = mix(color, edge, rim * mix(0.25, 0.75, patchy));
                }
                // Bundles two or three millimetres wide bulge a little; the hollows between them are darker.
                float cell = 0.65 * fast(q * vec3(60.0, 330.0, 330.0) + 21.0) + 0.35 * fast(q.xzy * vec3(90.0, 610.0, 610.0) + 4.0);
                float depth = clamp(vUv.x / 0.0028, 0.0, 1.0);
                dome = 0.00075 * cell - 0.0011 * (1.0 - depth) * (1.0 - depth);
                color *= 0.84 + 0.22 * smoothstep(0.22, 0.62, cell);
            } else {
                // Outside the same bundles are seen from the side: ridges along the fibres with dark furrows between.
                float ridge = 0.7 * fast(q * vec3(17.0, 290.0, 290.0) + 21.0) + 0.3 * strand;
                dome = 0.00125 * ridge * (1.0 - 0.7 * smoothstep(0.48, 0.62, membrane));
                color *= 0.62 + 0.46 * smoothstep(0.20, 0.55, ridge);
            }
            // Two sheets between muscles. The second branches off the first. They swell, thin out and vanish.
            float bendA = 0.0060 * sin(p.x * 19.0 + p.z * 34.0 + 0.6) + 0.0030 * sin(p.y * 83.0 - p.x * 31.0);
            float bendB = 0.0050 * sin(p.x * 23.0 - p.y * 41.0 + 2.0) + 0.0026 * sin(p.z * 97.0 + p.x * 27.0);
            float a = p.y * 0.42 + p.z * 0.907 - 0.010 + bendA, b = p.y * 0.90 - p.z * 0.436 + 0.012 + bendB;
            float uneven = fast(q * 95.0), seam = 0.0;
            if (min(abs(a), abs(b)) < 0.0045 + pixel) {
                float life = fast(q * vec3(20.0, 42.0, 42.0) + 9.0);
                float thick = 0.00004 + 0.0007 * uneven * smoothstep(0.30, 0.80, life) + 0.0013 * exp(-(a * a + b * b) * 26000.0);
                // Torn edges: the muscle bundles bite into the sheet.
                float bite = 0.0011 * (fast(q * vec3(150.0, 520.0, 520.0) + 2.0) - 0.5); a += bite; b += bite;
                float soft = 0.00055 + 0.5 * thick + pixel;
                seam = (1.0 - smoothstep(thick, thick + soft, abs(a))) * smoothstep(0.20, 0.48, life);
                seam = max(seam, (1.0 - smoothstep(thick, thick + soft, abs(b))) * smoothstep(-0.0006, 0.0006, a) * smoothstep(0.34, 0.60, life));
                seam *= min(1.0, (thick + 0.0003) / soft) * mix(0.55, 1.0, cut);
                color = mix(color, vec3(0.50, 0.235, 0.200) * (0.80 + 0.4 * uneven), seam * (0.52 + 0.45 * uneven));
            }
            // Silverskin: a thin translucent film, bluish where it is thick, streaked along the fibres.
            float film = (1.0 - cut) * smoothstep(0.50, 0.63, membrane + 0.10 * (strand - 0.5) + 0.05 * (uneven - 0.5));
            color = mix(color, vec3(0.330, 0.205, 0.215) * (0.75 + 0.5 * strand), film * (0.22 + 0.30 * cloud));
            // Cooking: the red turns pink, then grey-brown. The crust starts on the ridges, turns golden, dark, and at last black.
            float crust = 0.0;
            if (cooked > 0.0) {
                // Where a cut meets an outside that was drawn off, the two reds differ, but heat makes them one brown: each is measured against its own red.
                float light = 0.30 + 0.70 * clamp(dot(color, vec3(1.1, 1.6, 1.6)) / mix(0.26, 0.36, cut), 0.0, 1.25), fat = clamp(seam + 0.6 * film * (1.0 - 0.75 * cooked), 0.0, 1.0);
                float blotch = fast(q * vec3(48.0, 92.0, 92.0) + 57.0), weave = fast(q * vec3(70.0, 420.0, 420.0) + 9.0); light *= mix(1.0, (0.62 + 0.55 * blotch) * (0.72 + 0.48 * weave), cooked);
                // Heat tightens the fibres: the smooth face becomes pebbled long before it browns.
                float pebble = fast(q * vec3(95.0, 250.0, 250.0) + 71.0); dome += cooked * (0.0010 * pebble + 0.0006 * weave + 0.0002 * fast(q * vec3(420.0, 760.0, 760.0) + 5.0)); light *= mix(1.0, 0.70 + 0.45 * smoothstep(0.15, 0.65, pebble), cooked);
                vec3 pink = mix(vec3(0.360, 0.128, 0.100), vec3(0.440, 0.098, 0.086), cut), grey = mix(vec3(0.300, 0.150, 0.085), vec3(0.330, 0.185, 0.118), 0.35 * cut + 0.45 * blotch);
                grey = mix(grey, vec3(0.45, 0.325, 0.24) * (0.93 + 0.14 * weave), dew);
                light = mix(light, 0.48 + 0.75 * light, dew);
                vec3 done = cooked < 0.5 ? mix(color, pink * light, smoothstep(0.0, 0.5, cooked)) : mix(pink, grey, smoothstep(0.5, 0.95, cooked)) * light;
                color = mix(done, vec3(0.52, 0.40, 0.25) * (0.7 + 0.5 * uneven), fat * cooked * 0.7);
                float spots = 0.6 * fast(q * vec3(130.0, 210.0, 210.0) + 31.0) + 0.4 * uneven; crust = max(0.0, brown * (0.45 + 1.1 * spots));
                color = mix(color, vec3(0.215, 0.072, 0.026) * light, smoothstep(0.04, 0.50, crust));
                color = mix(color, vec3(0.062, 0.021, 0.010) * light, 0.88 * smoothstep(0.42, 1.5, crust));
                color = mix(color, vec3(0.010, 0.008, 0.007), smoothstep(1.9, 3.4, crust));
                float seared = smoothstep(0.08, 0.45, crust);
                if (seared > 0.0) {
                    float lump = fast(q * vec3(150.0, 230.0, 230.0) + 51.0), blister = fast(q * vec3(420.0, 560.0, 560.0) + 17.0), grit = fast(q * 1150.0 + 5.0), wide = fast(q * vec3(42.0, 78.0, 78.0) + 77.0), high = 0.40 * wide + 0.30 * lump + 0.22 * blister + 0.08 * grit;
                    dome += seared * (0.0014 * lump + 0.0006 * blister + 0.00015 * grit);
                    // Roast glaze
                    color = mix(color, vec3(0.320, 0.110, 0.032) * light, 0.60 * seared * smoothstep(0.55, 0.28, high));
                    color = mix(color, vec3(0.034, 0.011, 0.005), 0.88 * seared * smoothstep(0.45, 0.68, high + 0.10 * min(crust, 1.5)));
                    // End glaze
                }
            }
            // Bumps fade before they become smaller than a pixel; what is lost becomes roughness.
            float near = 1.0 - smoothstep(0.30, 0.85, pixel * 1000.0), mid = 1.0 - smoothstep(0.30, 0.85, pixel * 260.0);
            // "bump" holds ready-made slopes, so a layer costs one read. Fibres stretch the bumps along x outside.
            vec3 rise = vec3(0.0); vec2 many = vec2(mid * mix(0.42, 0.55, cut), near * mix(0.34, 0.66, cut)) * mix(0.58, 1.0, max(1.0 - cut, cooked)); // raw, a cut is wet and nearly smooth
             float shift = 0.0007 * uneven;
            if (w.x > 0.03) { vec2 g = relief(q.zy, vec2(1.0), many, shift); rise += w.x * vec3(0.0, g.y, g.x); }
            vec2 along = vec2(mix(0.28, 1.0, cut), 1.0);
            if (w.y > 0.03) { vec2 g = relief(q.xz, along, many, shift); rise += w.y * vec3(g.x, 0.0, g.y); }
            if (w.z > 0.03) { vec2 g = relief(q.xy, along, many, shift); rise += w.z * vec3(g, 0.0); }
            rise *= (1.0 - 0.72 * film) * (1.0 - 0.45 * smoothstep(0.1, 0.5, crust));
            vec3 r1 = cross(wy, n), r2 = cross(n, wx); float area = dot(wx, r1);
            float ease = 1.0 - smoothstep(0.30, 0.85, pixel * 500.0);
            vec3 lean = ((dot(rise, px) + dFdx(dome) * ease) * r1 + (dot(rise, py) + dFdy(dome) * ease) * r2) * sign(area) / max(abs(area), 1e-14);
            lean *= min(1.0, 0.9 / max(length(lean), 1e-5));
            materialWorldNormal = normalize(n - lean);
            float rough = mix(mix(0.40, 0.24, film), mix(0.31, 0.38, seam), cut) + 0.10 * (cloud - 0.5);
            rough = mix(rough, 0.40, cooked * (1.0 - smoothstep(0.1, 0.8, crust))); rough = mix(rough, 0.29, smoothstep(0.2, 0.9, crust)); rough = mix(rough, 0.75, smoothstep(1.9, 3.2, crust));
            rough = mix(rough, 0.235 + 0.05 * cloud, dew);
            materialRoughness = clamp(sqrt(rough * rough + 0.045 * (1.0 - near) + 0.02 * (1.0 - mid)), 0.16, 0.8);
            // The engine multiplies by the vertex colour, which carries the position here; undo that.
            materialBaseColor = color / max(vColor.rgb, vec3(0.05));
        }
        """;
    public const string Board = """
        varying vec3 vWorldPosition;
        uniform sampler2D noise;
        float fast(vec3 x) {
            vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
            vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
            return mix(two.x, two.y, f.z);
        }
        void main() {
            vec3 p = vWorldPosition;
            float bend = fast(p * vec3(3.0, 9.0, 14.0));
            float ring = 0.5 + 0.5 * sin((p.z * 260.0 + p.y * 130.0) + bend * 11.0);
            float pore = fast(p * vec3(60.0, 900.0, 900.0));
            materialBaseColor = mix(vec3(0.33, 0.19, 0.095), vec3(0.47, 0.30, 0.165), 0.55 * ring + 0.45 * pore);
            materialRoughness = 0.62 + 0.12 * pore;
        }
        """;
    public const string Table = """
        varying vec3 vWorldPosition;
        uniform sampler2D noise;
        float fast(vec3 x) {
            vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
            vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
            return mix(two.x, two.y, f.z);
        }
        void main() {
            if (vUv.x > 15.0) { materialBaseColor = vec3(0.075, 0.034, 0.015); materialMetallic = 0.0; materialRoughness = 0.55; } // its handle
            else if (vUv.x > 5.0) { materialBaseColor = vec3(0.62, 0.64, 0.67); materialMetallic = 0.6; materialRoughness = 0.28; } // the knife shares this program
            else {
            float speck = fast(vWorldPosition * 520.0), cloud = fast(vWorldPosition * 21.0);
            materialBaseColor = vec3(0.030, 0.019, 0.012) * exp(-1.6 * max(length(vWorldPosition.xz - vec2(0.2, 0.0)) - 0.25, 0.0)) * (0.7 + 0.6 * cloud) * (0.9 + 0.2 * speck);
            materialRoughness = 0.62 + 0.1 * cloud; materialMetallic = 1.0; }
        }
        """;
    /// <summary>A black iron plate with a thin film of fat.</summary>
    public const string Iron = """
        varying vec3 vWorldPosition;
        uniform sampler2D noise;
        float fast(vec3 x) {
            vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
            vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
            return mix(two.x, two.y, f.z);
        }
        void main() {
            float cloud = fast(vWorldPosition * vec3(17.0, 17.0, 17.0)), fine = fast(vWorldPosition * 600.0), wipe = fast(vWorldPosition * vec3(30.0, 30.0, 420.0));
            materialBaseColor = vec3(0.019, 0.016, 0.013) * (0.7 + 0.6 * fine);
            materialRoughness = 0.50 + 0.16 * cloud + 0.10 * wipe; materialMetallic = 1.0;
        }
        """;
    /// <summary>For cost comparisons only.</summary>
    public const string Plain = """
        uniform sampler2D fiber;
        uniform sampler2D grain;
        void main() { materialBaseColor = texture(fiber, vColor.rg * 3.0).rgb + texture(grain, vColor.gb * 3.0).rgb * 0.2; materialRoughness = 0.5; }
        """;
    /// <summary>Meat just out of its hide still wears its membrane: darker, purple flesh under a blue-silver film with a white web.</summary>
    public static readonly string Skinned = Meat.Replace("color = mix(color, vec3(0.330, 0.205, 0.215) * (0.75 + 0.5 * strand), film * (0.22 + 0.30 * cloud));", """
        float web = smoothstep(0.55, 0.90, 0.6 * fast(q * vec3(38.0, 260.0, 260.0) + 63.0) + 0.4 * strand); film = (1.0 - cut) * smoothstep(0.30, 0.56, membrane + 0.10 * (strand - 0.5)); color *= mix(vec3(1.0), vec3(0.80, 0.62, 0.72), 1.0 - cut);
            color = mix(color, vec3(0.250, 0.235, 0.330) * (0.70 + 0.6 * strand), film * (0.30 + 0.40 * cloud)); color = mix(color, vec3(0.430, 0.400, 0.460), (1.0 - cut) * web * 0.30 * film);
        """);
    /// <summary>
    /// A leg: every muscle has its own shade, white loose tissue fills the seams, towards the shank the meat ends in pale tendon, and bone is bone.
    /// </summary>
    public static string Leg()
    {
        // Whole deer mark the sawn bone on their cut faces. The older half side
        // reconstructs bone from leg axes and never needs the whole-deer pattern.
        // A shared phone package (Hip off at cook time) still needs the pattern.
        bool oldLeg = MeatFlank.Hip && !MeatFlank.Head;
        string s = Skinned.Replace("smoothstep(0.30, 0.56, membrane", "smoothstep(0.47, 0.66, membrane").Replace("film * (0.30 + 0.40 * cloud)", "film * (0.10 + 0.62 * smoothstep(0.30, 0.70, 0.6 * cloud + 0.4 * strand))").Replace("web * 0.30 * film", "web * 0.22 * film").Replace("vec3(0.250, 0.235, 0.330) *", "vec3(0.255, 0.205, 0.225) *");
        int from = s.IndexOf("float cloud = fast(q * vec3(16.0, 38.0, 38.0)", StringComparison.Ordinal);
        int sheets = s.IndexOf("// Two sheets between muscles", StringComparison.Ordinal);
        int to = s.IndexOf("float web = smoothstep", StringComparison.Ordinal);
        string fibre = s[from..sheets].Replace("float cloud = fast(q * vec3(16.0, 38.0, 38.0) + 5.0), strand = 0.5;", "float strand = 0.5;")
            .Replace("vec3 color;", "").Replace("float rim = 0.0, dome = 0.0;", "float rim = 0.0;")
            .Replace("fast(q * vec3(24.0, 260.0, 260.0))", "bundle").Replace("fast(q.xzy * vec3(90.0, 610.0, 610.0) + 4.0)", "bundle")
            .Replace("fast(q * vec3(17.0, 290.0, 290.0) + 21.0)", "bulge").Replace("fast(q * vec3(60.0, 330.0, 330.0) + 21.0)", "bulge");
        s = s[..from] + """
            float cloud = fast(q * vec3(16.0, 38.0, 38.0) + 5.0), uneven = fast(q * 95.0);
            vec2 own = vec2(0.0);
            if (!stag) own = rack ? vec2(0.0, loinEye(p)) : muscle(p);
            float steep = length(vec2(dFdx(own.y), dFdy(own.y))) / max(pixel, 1e-7);
            float bone = (1.0 - cut) * (rack ? clamp(vUv.y, 0.0, 1.0) : step(1.2, vUv.y));
            // Choose coordinates before sampling. The leg keeps both original patterns.
            vec3 pattern = rack
                ? (bone > 0.0 ? q * vec3(210.0, 330.0, 330.0) + 13.0 : q * mix(vec3(38.0, 410.0, 410.0), vec3(435.0, 680.0, 680.0), cut))
                : (cut > 0.5 ? q.xzy * vec3(90.0, 610.0, 610.0) + 4.0 : q * vec3(24.0, 260.0, 260.0));
            float bundle = fast(pattern);
            float dome = 0.0, seam = 0.0, film = 0.0, rackRough = 0.28;
            vec3 color = vec3(0.0);
            float cartilage = 0.0, rawGloss = 0.3, border = 0.0;
            """ + (oldLeg ? "" : "\nif (stag) {\n" + MeatVenison.Flesh + "\n} else ") + """
            {
            if (rack) {
                // One field runs along the meat and breaks into short grain on a cut.
                float silverAmount = 0.145, filmStart = 0.405, fatAmount = 0.25, fibreContrast = 0.80;
                float eyeHalf = 0.00034, eyeTint = 0.637, grainHeight = 0.00012;
                float cap = smoothstep(0.018, 0.041, p.y);
                float detail = (bundle - 0.5) * clamp(1.25 - pixel * 950.0, 0.0, 1.0);
                float fatBand = cap * smoothstep(0.48, 0.82, cloud + 0.15 * (uneven - 0.5)) * (1.0 - smoothstep(0.002, 0.008, abs(p.z + 0.091)));
                fatBand = max(fatBand, 0.64 * smoothstep(0.005, 0.014, p.z) * smoothstep(0.40, 0.86, uneven));
                if (cut > 0.5) {
                    float width = eyeHalf * (0.30 + 0.70 * uneven);
                    float feather = 0.00008 + 0.58 * pixel;
                    float edge = abs(own.y + 0.00038 * (uneven - 0.5));
                    seam = (1.0 - smoothstep(width - feather, width + feather, edge)) * min(1.0, width / feather);
                    seam *= smoothstep(0.32, 0.64, 0.64 * cloud + 0.36 * uneven) * smoothstep(0.35, 0.95, steep);
                    color = vec3(0.094, 0.004, 0.007) * (0.91 + 0.18 * uneven + 0.30 * detail + 0.45 * fine);
                    color = mix(color, vec3(0.470, 0.338, 0.310), eyeTint * seam);
                    float rimFat = 1.0 - smoothstep(0.00035, 0.00135 + pixel, vUv.x);
                    fatBand = max(fatBand, rimFat * smoothstep(0.48, 0.75, uneven + 0.18 * detail));
                    dome = grainHeight * detail;
                } else {
                    film = smoothstep(filmStart, filmStart + 0.18, 0.62 * cloud + 0.38 * uneven + 0.045 * cap + 0.42 * detail + 0.30 * fine);
                    color = mix(vec3(0.062, 0.005, 0.011), vec3(0.112, 0.011, 0.014), uneven);
                    color = mix(color, vec3(0.222, 0.215, 0.235), silverAmount * film);
                    color *= 1.0 + fibreContrast * (fine + 0.46 * detail) * (0.75 + 0.25 * film);
                    dome = 0.00038 * detail + 0.00011 * uneven;
                }
                rackRough = 0.285 + 0.20 * cut - 0.04 * film - 0.18 * detail - 0.19 * fine;
                color = mix(color, vec3(0.620, 0.502, 0.416), fatAmount * fatBand);
            } else {
                float bulge = fast(q * mix(vec3(17.0, 290.0, 290.0), vec3(60.0, 330.0, 330.0), cut) + 21.0);
            """ + fibre + """
                float shade = fract(own.x * 0.618); color *= mix(vec3(0.60, 0.74, 1.00), vec3(0.82, 0.92, 1.12), shade) * mix(vec3(1.0), vec3(0.66, 0.60, 0.80), cut);
                if (own.y < 0.012 + 2.0 * pixel) {
                    float life = fast(q * vec3(24.0, 42.0, 42.0) + 9.0), wide = mix(0.0022, 0.0014, cut) * (0.35 + 1.5 * uneven * smoothstep(0.15, 0.75, life)) + 0.0011 * (fast(q * vec3(150.0, 520.0, 520.0) + 2.0) - 0.5);
                    seam = (1.0 - smoothstep(max(wide, 0.0), max(wide, 0.0) + 0.0012 + pixel, own.y)) * smoothstep(0.35, 0.95, steep) * mix(0.45, 1.0, cut); // a face that runs along the sheet does not show its edge: lean meat has no pale clouds
                    color = mix(color, mix(vec3(0.440, 0.200, 0.185), vec3(0.640, 0.500, 0.450), life) * (0.80 + 0.4 * uneven), seam * (0.25 + 0.60 * uneven) * mix(smoothstep(0.10, 0.45, life), 1.0, cut));
                }
                // Tendon: pale, tight and streaked.
                float tendon = smoothstep(-0.118, -0.158, p.x + 0.016 * (strand - 0.5) + 0.018 * (cloud - 0.5)); color = mix(color, vec3(0.560, 0.430, 0.360) * (0.72 + 0.5 * strand), 0.85 * tendon);
            """ + s[to..];
        s = s.Replace("vec3 p = (vColor.rgb - 0.5) * 0.4;", FormattableString.Invariant($"bool rack = vColor.g > {(MeatFlank.On ? 9.0 : .66):0.0#}; /* the side of a deer has no racks, and reaches further out than their mark */ vec3 p = (vColor.rgb - 0.5) * 0.48; if (rack) p.y -= {MeatRib.ColourTag * MeatLeg.Scale:0.0#####};")).Replace("float brown = cut > 0.5 ? vUv.y : vUv.x, membrane = cut > 0.5 ? 0.0 : vUv.y;", "float brown = cut > 0.5 ? vUv.y : vUv.x, membrane = cut > 0.5 ? 0.0 : clamp(vUv.y, 0.0, 1.0);");
        s = s.Replace("void main() {", MeatLeg.Glsl() + MeatRib.Glsl() + (oldLeg ? MeatFlank.Glsl() : MeatVenison.Oval) + "void main() {")
            .Replace("float cut = step", (oldLeg ? "bool stag = false;" : MeatVenison.Decode) + "\n    float cut = step")
            .Replace("vec3 w = pow", (oldLeg ? "" : MeatVenison.Grain) + "\n    vec3 w = pow")
            .Replace("// Cooking: the red turns pink", """
            float parted = (1.0 - cut) * (1.0 - bone) * smoothstep(0.78, 0.90, membrane);
                if (parted > 0.0) {
                    // Reuse the broad fields for the fine web on a parted muscle.
                    float inside = smoothstep(0.90, 0.99, membrane), patch1 = fast(q * vec3(13.0, 27.0, 27.0) + 91.0), fringe = fast(q * vec3(52.0, 390.0, 390.0) + 17.0), fray = uneven;
                    vec3 bare = vec3(0.086, 0.017, 0.031) * (0.55 + 0.55 * strand + 0.45 * fringe) * mix(0.85, 1.15, cloud);
                    float left1 = smoothstep(0.50, 0.66, patch1 + 0.16 * (strand - 0.5) + 0.10 * (fray - 0.5));
                    bare = mix(bare, vec3(0.235, 0.165, 0.225) * (0.65 + 0.7 * fringe), left1 * (0.35 + 0.35 * cloud));
                    vec2 net = abs(fract(vec2(q.x * 0.55 + q.z + 0.5 * q.y, q.x * 0.30 - q.z + 0.7 * q.y) * vec2(23.0, 17.0) + 1.3 * vec2(patch1, cloud)) - 0.5); float wide1 = 0.012 + 20.0 * pixel; vec2 on = (1.0 - smoothstep(vec2(0.3 * wide1), vec2(wide1), net)) * smoothstep(vec2(0.50), vec2(0.68), vec2(cloud, patch1));
                    float thread = max(on.x, 0.8 * on.y) * min(1.0, 0.022 / wide1);
                    bare = mix(bare, vec3(0.520, 0.370, 0.370), 0.55 * thread);
                    float rim = (1.0 - smoothstep(0.10, 0.75, inside + 0.8 * (fray - 0.5))) * smoothstep(0.30, 0.55, cloud + 0.3 * (fray - 0.5)); bare = mix(bare, vec3(0.470, 0.275, 0.255) * (0.75 + 0.5 * fray), 0.70 * rim);
                    color = mix(color, bare, parted); film = mix(film, 0.25 + 0.55 * left1, parted); seam *= 1.0 - parted; dome = mix(dome, 0.00055 * fringe + 0.00045 * strand + 0.0006 * rim * fray, parted);
                }
                if (bone > 0.5) {
                    // Living bone is not white: ivory with a pink cast, thin red threads of meat left on it, bluish gristle at its ends.
                    float pit = fast(q * vec3(210.0, 330.0, 330.0) + 13.0), left = smoothstep(0.56, 0.80, 0.55 * strand + 0.45 * cloud), gristle = smoothstep(0.150, 0.162, p.x) + smoothstep(-0.172, -0.180, p.x);
                    color = mix(vec3(0.600, 0.450, 0.360), vec3(0.700, 0.580, 0.470), 0.6 * uneven + 0.4 * pit); color = mix(color, vec3(0.480, 0.190, 0.160), 0.45 * smoothstep(0.45, 0.80, cloud)); color = mix(color, vec3(0.300, 0.040, 0.032), 0.75 * left);
                    color = mix(color, vec3(0.640, 0.640, 0.640), 0.7 * min(gristle, 1.0)); dome = 0.00012 * pit; film = 0.35; seam = 0.0;
                }
            }
            // Cooking: the red turns pink
            """.TrimEnd());
        s = s.Replace("// Bumps fade", """
            if (rack && bone > 0.0) {
                // Ivory shaft, a little marrow in the sawn end. Bone scorches more slowly.
                vec3 ivory = mix(vec3(0.48, 0.445, 0.425), vec3(0.680, 0.547, 0.482), 0.76 * uneven + 0.24 * bundle);
                ivory = mix(ivory, vec3(0.410, 0.184, 0.160), 0.64 * max(0.0, vUv.y - 1.0));
                if (cooked > 0.0) {
                    float tan1 = clamp(brown * (0.6 + 0.8 * uneven), 0.0, 3.0);
                    ivory = mix(ivory, vec3(0.560, 0.430, 0.290) * (0.8 + 0.3 * uneven), 0.8 * cooked);
                    ivory = mix(ivory, vec3(0.210, 0.105, 0.045), smoothstep(0.05, 0.9, tan1));
                    ivory = mix(ivory, vec3(0.022, 0.015, 0.012), smoothstep(0.8, 2.6, tan1));
                }
                color = mix(color, ivory, bone);
                dome = mix(dome, 0.000065 * uneven, bone);
                crust *= 1.0 - bone;
            }
            if (stag && crust > 0.0) {
                float searEdge = smoothstep(0.04, 0.46, crust) * (1.0 - smoothstep(1.7, 3.1, crust));
                color *= 1.0 - 0.32 * border * searEdge;
                runWet = max(runWet, searEdge * smoothstep(0.41, 0.84, uneven + 0.23 * (bundle - 0.5) + 0.18 * film));
            }
            if (cut > 0.5 && !rack) {
            """ + (oldLeg ? """
                // A bone of the leg that was parted: a hard pale ring round dark red marrow.
                float deepIn = sawSection >= 1.0 ? 9.0 : legBone(p), edge1 = 0.03 + 60.0 * pixel; float sawn = (1.0 - hip) * (1.0 - smoothstep(1.0 - edge1, 1.0 + edge1, deepIn));
                if (sawn > 0.0) {
                    float core1 = 1.0 - smoothstep(0.50, 0.66, deepIn + 0.10 * (uneven - 0.5));
                    vec3 ring = mix(vec3(0.560, 0.470, 0.390), vec3(0.720, 0.630, 0.530), uneven), pith = mix(vec3(0.300, 0.060, 0.045), vec3(0.460, 0.170, 0.120), cloud);
                    vec3 end1 = mix(ring, pith, core1); end1 = mix(end1, vec3(0.400, 0.260, 0.150) * (0.7 + 0.5 * uneven), 0.7 * cooked); end1 = mix(end1, vec3(0.022, 0.015, 0.012), smoothstep(1.2, 2.6, brown) * cooked);
                    color = mix(color, end1, sawn); dome = mix(dome, 0.00006 * uneven, sawn); crust *= 1.0 - sawn;
                }
            """ : "") + """

                if (sawSection >= 1.0) {
                    float faceKind = floor(sawSection);
                    float inset = fract(sawSection) - 0.045;
                    float maskSaw = smoothstep(0.02, 0.15, inset);
                    float pore = fast(q * vec3(520.0, 790.0, 610.0));
                    float cells = smoothstep(0.39, 0.66, pore + 0.24 * (bundle - 0.5));
                    float score = sin(dot(p, vec3(3850.0, 2210.0, 5840.0)) + 0.7 * cloud);
                    vec3 shell = mix(vec3(0.56, 0.46, 0.33), vec3(0.78, 0.67, 0.51), uneven);
                    vec3 centre = mix(vec3(0.39, 0.12, 0.045), vec3(0.66, 0.38, 0.12), cloud);
                    float marrow = smoothstep(0.38, 0.52, inset + 0.055 * (pore - 0.5));
                    if (faceKind > 1.5) {
                        centre = mix(vec3(0.105, 0.009, 0.008), vec3(0.46, 0.084, 0.050), cells);
                        marrow = smoothstep(0.26, 0.43, inset);
                        if (faceKind > 2.5) {
                            float ridge = abs(fract((p.y + p.z * 0.41 + 0.002 * cloud) * 247.0) - 0.5);
                            float threadSaw = 1.0 - smoothstep(0.022, 0.11, ridge);
                            centre = mix(centre, shell, threadSaw * 0.79);
                            float canal = length(vec2((abs(p.y) - 0.006) * 530.0, (inset - 0.72) * 3.4));
                            centre = mix(centre, vec3(0.029, 0.002, 0.001), 1.0 - smoothstep(0.80, 1.05, canal));
                        }
                    }
                    vec3 crossSaw = mix(shell, centre, marrow);
                    crossSaw *= 1.0 + 0.048 * score * (1.0 - smoothstep(0.0003, 0.001, pixel));
                    crossSaw = mix(crossSaw, vec3(0.33, 0.17, 0.071), 0.60 * cooked);
                    crossSaw = mix(crossSaw, vec3(0.030, 0.015, 0.012), smoothstep(1.2, 2.6, brown) * cooked);
                    if (stag) {
                        // Soften the shallow shelves along a sawn rib, keeping its marrow.
                        float shaft = faceKind == 2.0 ? 0.38 + 0.31 * marrow : 0.82;
                        maskSaw *= shaft * smoothstep(0.012, 0.32, inset + 0.055 * (uneven - 0.5));
                    }
                    color = mix(color, crossSaw, maskSaw);
                    dome = mix(dome, 0.000055 * pore + 0.000010 * score, maskSaw);
                    crust *= 1.0 - maskSaw;
                }
            }
            // Bumps fade
            """.TrimEnd()).Replace("float shift = 0.0007 * uneven;", "if (rack) many *= mix(mix(vec2(0.38), vec2(0.15, 0.36), cut), vec2(1.0), cooked) * (1.0 - bone); float shift = 0.0007 * uneven;")
            .Replace("rough = mix(rough, 0.40, cooked", "if (rack) rough = mix(rackRough, 0.40, bone); rough = mix(rough, 0.40, cooked");
        s = s.Replace("float bone = (1.0 - cut)", "float hip = smoothstep(2.1 + 2.0 * cut, 3.9 + cut, vUv.y); hip *= 1.0 - cut * smoothstep(0.01, 0.10, cooked); float bone = (1.0 - hip) * (1.0 - cut)")
            .Replace("// Cooking: the red turns pink", """
            }
            """ + MeatVenison.Socket + """

            // Cooking: the red turns pink
            """.TrimEnd())
            .Replace("0.9 / max(length(lean)", "(stag ? 0.52 : 0.9) / max(length(lean)")
            .Replace("materialWorldNormal = normalize(n - lean);", """
                float reliefScale = stag ? 0.76 - 0.55 * max(cut, hip) : 1.0;
                materialWorldNormal = normalize(n - lean * reliefScale * (1.0 - 0.91 * cartilage));
                """)
            .Replace("rough = mix(rough, 0.40, cooked", """
                if (stag) rough = rawGloss;
                rough = mix(rough, 0.54 + 0.05 * cut, hip);
                rough = mix(rough, 0.74, cartilage);
                rough = mix(rough, 0.40, cooked
                """.TrimEnd());
        s = s.Replace("vUv.x", "depthOrBrown").Replace("bool rack = vColor.g", """
            float sawSection = vColor.a >= 0.4975 && vUv.x >= 1.0 ? vUv.x : 0.0;
            bool spitSkin = vColor.a < 0.4975 && vUv.x >= 7.99;
            float depthOrBrown = spitSkin ? max(0.0, vUv.x - 8.0) : (vUv.x < -0.04 ? 0.0 : (sawSection > 0.0 ? clamp(fract(sawSection) - 0.025, 0.0, 0.02) : vUv.x));
            bool rack = vColor.g
            """.TrimEnd())
            .Replace("materialBaseColor = color /", """
                float groove = dew > 0.0 ? 0.0 : smoothstep(0.0, 0.95, -vUv.y);
                color = mix(color, vec3(0.019, 0.0016, 0.003) * (0.65 + 0.6 * bundle), groove);
                materialRoughness = mix(materialRoughness, 0.63, groove);
                // The apron left above the rib ends stays flesh coloured.
                float kept = smoothstep(0.04, 0.07, -vUv.x) * (1.0 - smoothstep(0.08, 0.18, -vUv.x));
                color = mix(color, vec3(0.39, 0.11, 0.075), 0.62 * kept);
                color = mix(color, vec3(0.98, 0.44, 0.055), 0.57 * smoothstep(0.1, 0.8, -vUv.x));
                materialBaseColor = color /
                """.TrimEnd());
        // Grain follows the roast. Wet runs bend with it but drain vertically.
        return s.Replace("float crust = 0.0;", "float crust = 0.0, runWet = 0.0;")
            .Replace("color = mix(color, vec3(0.215,", """
                if (spitSkin) {
                    float fleck = smoothstep(0.66, 0.91, 0.54 * blotch + 0.46 * spots);
                    crust *= 0.64 + 0.24 * pebble + 0.28 * fat + 0.62 * fleck;
                    float trickle = fast(vWorldPosition * vec3(188.0, 12.0, 55.0) + vec3(1.4 * blotch, 0.0, 0.0));
                    runWet = smoothstep(0.54, 0.79, trickle + 0.12 * (weave - 0.5)) * smoothstep(0.08, 0.46, cooked) * (1.0 - smoothstep(1.4, 2.9, crust));
                    dome += 0.00027 * runWet;
                }
                color = mix(color, vec3(0.215,
                """.TrimEnd())
            .Replace("// Roast glaze", """
                if (spitSkin) {
                    // Keep these marks in the grain, even when taken off the shaft and rolled onto the platter.
                    float raised = 0.42 * high + 0.35 * wide + 0.23 * pebble;
                    float toast = smoothstep(0.24, 0.80, raised + 0.085 * (crust - 0.85));
                    vec3 honey = mix(vec3(0.300, 0.098, 0.022), vec3(0.120, 0.030, 0.008), toast);
                    honey *= (0.55 + 0.46 * light) * (0.80 + 0.37 * weave + 0.13 * fat);
                    float tips = max(border, smoothstep(0.48, 0.91, abs(still.x)));
                    float dark = smoothstep(0.69, 0.88, raised + 0.15 * tips + 0.12 * (crust - 0.80));
                    honey = mix(honey, vec3(0.045, 0.012, 0.004), 0.80 * dark);
                    color = mix(color, honey, seared * (1.0 - smoothstep(1.72, 2.86, crust)));
                } else {
                """)
            .Replace("// End glaze", "}")
            .Replace("materialRoughness = clamp(sqrt(rough", """
                if (spitSkin) rough = mix(rough, mix(0.50, 0.275, runWet * smoothstep(0.18, 0.92, n.y)), cooked * (1.0 - smoothstep(1.7, 3.1, crust)));
                else if (stag) rough = mix(rough, 0.20, 0.8 * runWet);
                materialRoughness = clamp(sqrt(rough
                """.TrimEnd());
    }
    public const string Steel = """
        void main() { materialBaseColor = vec3(0.62, 0.64, 0.67); materialMetallic = 0.6; materialRoughness = 0.28; }
        """;
}


