#if !IOS
using System.Diagnostics;
using System.Numerics;
using Engine.Gameplay;
using static Engine.Gameplay.PointerEventKind;

namespace MeatVolumePrototype;

// The prepared fillets come from the same lattice as the deer. Only their initial
// placement, the camera reset before each forest and the host's replay are fixtures.
internal sealed class MeatEarthRun(MeatScene scene, MeatVolume volume, Func<Vector3, Vector2> screen,
    Action<int> advance, Action<int> look, Action<PointerEventKind, Vector2, int> input,
    Func<List<MeatControl>> inspect, Func<int> quads, Func<string?> replay, Action<MeatWildSite> reset, Func<Vector2?> grip, string[] args)
{
    private readonly MeatSoft soft = scene.Soft;
    private MeatEarthOven Pit => scene.Earth!;
    private readonly int[] grains = MeatControlFixture.Grains(volume, scene.Soft);
    private readonly Stopwatch watch = Stopwatch.StartNew();
    private readonly string folder = Path.Combine(Path.GetTempPath(), "meat-earth-" + Environment.ProcessId);
    private int checks, frames, peak, width, earthWidth, smokePeak, uiPeak, pass;
    private bool firstForest = true;
    private void Require(bool pass, string what)
    {
        checks++;
        if (!pass) throw new InvalidOperationException(what);
    }
    private void Shot(string name)
    {
        scene.Move();
        var draw = scene.Frame(++frames).Scene;
        int count = draw.Meshes.Length;
        earthWidth = Math.Max(earthWidth, scene.EarthMesh()!.Vertices.Length);
        smokePeak = Math.Max(smokePeak, scene.Smoke.Count);
        uiPeak = Math.Max(uiPeak, quads());
        Require(uiPeak <= 512, $"UI {name}: {uiPeak}");
        Require(earthWidth <= 2048 && smokePeak <= 200, $"budget {name}: earth {earthWidth}, smoke {smokePeak}");
        width = Math.Max(width, draw.Meshes.Max(m => m.Vertices.Length));
        peak = Math.Max(peak, count);
        Require(width <= 65536 && count <= 128 && scene.CheckedCorners is > 0 and <= 524288 &&
            scene.CheckedMeshes!.Count <= 128 && scene.LostFood == 0, $"budget {name}, lost {scene.LostFood}");
        if (name.Length == 0) return;
        var path = Path.Combine(folder, $"woods{Pit.Site.Number}-{pass}-{name}");
        MeatEarthPreview.Save(scene, path + ".png");
        if (!firstForest) return;
        bool angles = pass == 1 && name is "00-cold" or "02-stones" or "04-wrapped" or "06-steam";
        if (angles || pass <= 2 && name is "07-opening" or "08-open" or "09-leaf-plate")
            MeatEarthPreview.Angles(scene, path, name == "09-leaf-plate");
    }
    private void Tap(Vector2 p)
    {
        input(Down, p, 1); input(Up, p, 1);
    }
    private void Press(ControlKind key, int wait = 0)
    {
        var b = inspect().FirstOrDefault(c => c.Id.Kind == key);
        Require(b.Do != null && b.Enabled, $"missing {key} {b.Reason}");
        Tap(new((b.At.X + b.At.Width / 2) / 1920, (b.At.Y + b.At.Height / 2) / 1080));
        if (wait > 0) advance(wait);
    }
    private void Drag(Vector2 start, Vector2 end, int cancel = 0, string? preview = null)
    {
        input(Down, start, 1);
        for (int i = 1; i <= 6; i++)
        {
            input(Move, Vector2.Lerp(start, end, i / 6f), 1);
            if (preview != null && i == (preview == "04-fold" ? 2 : 3)) Shot(preview);
        }
        if (cancel == 1) input(CancelAll, end, 1);
        else if (cancel == 2)
        {
            input(Down, new(.27f, .25f), 2); input(Up, new(.27f, .25f), 2); input(Up, end, 1);
        }
        else input(Up, cancel == 3 ? new(1.01f, .5f) : end, 1);
    }
    private Vector2 Top(int grain)
    {
        var (lo, hi) = soft.BoundsOf(soft.PieceOf(grain), Quaternion.Identity, default);
        return screen(new((lo.X + hi.X) / 2, hi.Y - .001f, (lo.Z + hi.Z) / 2));
    }
    private void Prepare()
    {
        look(2);
        var pit = screen(Pit.Pit);
        var side = new Vector2(.072f, 0);
        Console.WriteLine($"forest {Pit.Site.Number}, Work5 pit {pit}, stone {screen(Pit.Stone(0))}, leaf {screen(Pit.Leaf)}, {watch.Elapsed.TotalSeconds:F1}s");
        Require(pit.X is > .04f and < .96f && pit.Y is > .1f and < .92f && MeatControl.Hit(inspect(), pit) == null, "pit reachable");
        var yaw = scene.Yaw; var target = scene.Target;
        Shot("00-cold");
        Drag(pit, pit - side);
        Require(!Pit.Dug, "unarmed soil moved");
        look(2);
        Drag(new(.32f, .29f), new(.41f, .32f));
        Require(!Pit.Dug && (scene.Target != target || scene.Yaw != yaw), "ground pans");
        look(2);
        if (args.Contains("--thumb") || args.Contains("--finger"))
        {
            int last = Pit.StoneCount - 1;
            var near = screen(Pit.Stone(last)) + new Vector2(80f / 1920, 0);
            input(Down, near, 1);
            Require(Pit.DragStone == last, $"stone finger margin {near}");
            input(CancelAll, near, 1);
        }
        Drag(screen(Pit.Stone(0)), screen(Pit.Coals(0)), 2);
        Require(Pit.Stone(0) != Pit.Coals(0) && !Pit.Dragging, "second contact cancelled stone");
        for (int i = 0; i < Pit.StoneCount; i++)
        {
            Require(Pit.Heat(i) == 0, "cold start");
            Drag(screen(Pit.Stone(i)), screen(Pit.Coals(i)));
            Require(Pit.Stone(i) == Pit.Coals(i), $"coal {i}");
        }
        advance(301);
        Require(Pit.Heat(0) is > .7f and < 1, "heating");
        Press(ControlKind.EarthDig);
        if (args.Contains("--thumb") || args.Contains("--finger"))
        {
            var near = pit + new Vector2(0, 78f / 1080);
            input(Down, near, 1);
            Require(Pit.Dragging, $"dig finger margin {near}");
            input(CancelAll, near, 1);
        }
        Drag(pit, pit - side, 1);
        Require(!Pit.Dug && Pit.Highlight, "dig cancelled");
        Drag(pit, pit - side, preview: "01-dig");
        Require(Pit.Dug, "dig");
        advance(65);
        for (int i = 0; i < Pit.StoneCount; i++)
        {
            Require(Pit.Heat(i) >= .99f, "six seconds");
            Drag(screen(Pit.Stone(i)), screen(Pit.Pit + new Vector3(Pit.StoneCount == 1 ? 0 : i == 0 ? -.032f : .032f, 0, 0)));
            Require(Vector3.Distance(Pit.Stone(i), Pit.Pit) < .10f, $"stone {i} in pit");
        }
        Shot("02-stones");
        Drag(screen(Pit.Leaf), pit, 3);
        Require(!Pit.Lined, "outside cancelled");
        Drag(screen(Pit.Leaf), pit);
        Require(Pit.Lined, "lining");
        Shot("03-leaf");
    }
    private void Open()
    {
        var pit = screen(Pit.Pit);
        var edge = new Vector2(.078f, 0);
        Press(ControlKind.EarthUncover);
        Drag(pit, pit - edge);
        Require(!Pit.Covered && Pit.Hidden, "clear");
        Drag(pit, pit - edge, 2);
        Require(!Pit.Opening && Pit.Hidden, "open cancelled");
        Drag(pit, pit - edge);
        Require(Pit.Opening, "open");
        advance(42); Shot("07-opening");
        advance(52); Shot("08-open");
        Require(Pit.Opened && !Pit.Hidden && Pit.OnLeaf, "opened");
    }
    private void Bury()
    {
        var pile = screen(Pit.Pile); var pit = screen(Pit.Pit);
        Drag(pile, pit, 1);
        Require(!Pit.Covered && Pit.Wrapped, "bury cancelled");
        Drag(pile, pit);
        Require(Pit.Covered && Pit.Hidden, "buried");
        Shot("05-covered");
        advance(94);
        Require(Pit.Steam > 0 && scene.VisibleMeat().All(m => m.Piece != Pit.Piece), "steaming, parcel hidden");
        Shot("06-steam");
    }
    private int Weight(int grain)
    {
        int piece = soft.PieceOf(grain);
        return volume.Some(1).Count(i => soft.PieceOf(i) == piece);
    }
    private void Cook(int grain, bool interlude, bool repeat)
    {
        int weight = Weight(grain), count = soft.Pieces.Count;
        Tap(Top(grain));
        var menu = inspect().Where(c => c.Id.Piece == soft.PieceOf(grain)).ToArray();
        Require(menu.Length <= 4 && menu.FirstOrDefault().Id.Kind == ControlKind.EarthLeaf, "leaf first");
        Press(ControlKind.EarthLeaf, 52);
        Require(Pit.OnLeaf && Pit.Piece == soft.PieceOf(grain), "on leaf");
        var edge = screen(Pit.MeatBase - Vector3.UnitX * .065f);
        var over = screen(Pit.MeatBase + Vector3.UnitX * .065f);
        Drag(edge, over, 2);
        Require(!Pit.Hidden && Pit.Fold == 0, "cancelled fold");
        Drag(edge, over, preview: "04-fold");
        Require(Pit.Wrapped, "fold");
        Shot("04-wrapped");
        Bury();
        Require(soft.Pieces.Count == count && weight == Weight(grain), "mass/portions");
        if (interlude)
        {
            Press(ControlKind.Bench, 30);
            Require(MeatEarthInterlude.Run(scene, volume, screen, advance, input, inspect, grip), "parallel actions");
            count = soft.Pieces.Count;
        }
        if (repeat)
        {
            Open();
            Tap(Top(grain));
            Press(ControlKind.EarthRewrap);
            Bury();
        }
        Press(ControlKind.Fast);
        advance(96);
        if (pass == 2)
        {
            // This is the reheated, previously opened fillet. Stop at the game's
            // actual hint rather than guessing a duration from the first pass.
            int ticks = 96;
            while (Pit.Hot && !Pit.Ready && ticks < 1800)
            {
                advance(12);
                ticks += 12;
            }
            Require(Pit.Status == "そろそろ" && scene.Heat.SteamCore >= MeatGauge.Ready,
                $"reheated {Pit.Status} at {scene.Heat.SteamCore:F2} C after {ticks} ticks");
        }
        if (inspect().Any(c => c.Id.Kind == ControlKind.Normal)) Press(ControlKind.Normal);
        Require(soft.Pieces.Count == count && Weight(grain) == weight && scene.Heat.SteamCore > 20,
            $"steaming {scene.Heat.SteamCore}, mass {Weight(grain)} vs {weight}");
        Console.WriteLine($"steam core {scene.Heat.SteamCore:F2} C, water {scene.Heat.SteamWater:F3}, {weight} grains");
        Open();
        Tap(Top(grain));
        Press(ControlKind.Plate, 100);
        Require(soft.IsServed(soft.PieceOf(grain)) && Pit.PlateGrains.Any(g => soft.PieceOf(g) == soft.PieceOf(grain)), "leaf on dish");
        Shot("09-leaf-plate");
        if (pass == 2)
        {
            var raw = soft.UncookedOnPlate(scene.Heat);
            Require(raw.Grain < 0, $"ready fillet offered for grilling on plate: {raw.Grain}");
            Console.WriteLine($"reheated: そろそろ at {scene.Heat.SteamCore:F2} C, plate uncooked={raw.Grain >= 0}");
        }
        Require(Weight(grain) == weight, "served mass");
        var dish = MeatVerdict.Of(volume, soft, scene.Heat);
        Require(dish.Steamed, "steam retained on plate");
        if (soft.ServedCount > 1 && scene.Heat.SteamCore < 45)
            Require(dish.Stars < 5, "raw slice among cooked pieces");
        Press(ControlKind.Finish, 150);
        Require(inspect().Any(b => b.Id.Kind == ControlKind.SameForest), "finished");
    }
    private void Replay()
    {
        int names = 0;
        for (int i = 0; i < 12; i++)
        {
            var before = Pit.Site;
            var key = i == 0 ? ControlKind.SameForest : i == 1 ? ControlKind.Restart : ControlKind.OtherForest;
            if (i == 1) Press(ControlKind.Review);
            Press(key);
            var command = replay();
            Require(command != null, $"replay {i}");
            var next = MeatWildSite.Start(command!.Split(' '), true);
            Require(i == 0 ? next == before : (before.LongLeaf != next.LongLeaf) != (before.SmallStones != next.SmallStones), "forest materials");
            reset(next);
            if (i == 1) Press(ControlKind.CloseReview);
            var mesh = scene.EarthMesh()!;
            Require(mesh.Id == "hunt-earth" && ReferenceEquals(mesh, scene.EarthMesh()), "stable id and mesh reuse");
            Shot("");
            if (i == 5) names = scene.CheckedMeshes!.Count;
        }
        Require(names == scene.CheckedMeshes!.Count, "mesh name growth on repeated replay");
        Console.WriteLine($"other forest x10: mesh names after 4/10 visits {names}/{scene.CheckedMeshes.Count}");
    }
    internal bool Run()
    {
        try
        {
            Directory.CreateDirectory(folder);
            Console.WriteLine($"earth previews (CPU): {folder} {string.Join(" ", args)}");
            scene.CheckedMeshes = [];
            var start = Pit.Site;
            Require(MeatSteamHeat.Check(), "heat gradient");
            for (int n = 0; n < 4; n++)
            {
                firstForest = n == 0;
                if (n != 0) { start = start.Other(); reset(start); }
                int grain = grains[n];
                soft.Put(soft.PieceOf(grain), Quaternion.Identity, new(.12f, .07f), scene.BoardTop + .002f);
                advance(12);
                pass = 1;
                Prepare();
                // Cut the shin in the last forest so the detached leg and the extra
                // fire do not keep simulating during unrelated cold starts.
                Cook(grain, n == 3, n == 0);
                if (n == 3) { Replay(); break; }
                Press(ControlKind.Resume, 36);
                if (n != 0) continue;
                for (pass = 2; pass <= 3; pass++)
                {
                    Tap(Top(grain));
                    Press(ControlKind.Rock, 90);
                    Require(Pit.Dug && Pit.Lined && Pit.HasStone, "reusable oven");
                    if (pass == 2)
                    {
                        Press(ControlKind.EarthBack);
                        Drag(screen(Pit.Stone(0)), screen(Pit.Coals(0)));
                        advance(365);
                        Require(Pit.Heat(0) >= .99f, "reheated");
                        Drag(screen(Pit.Stone(0)), screen(Pit.Pit));
                        Drag(screen(Pit.Leaf), screen(Pit.Pit));
                    }
                    Cook(grain, false, false);
                    Press(ControlKind.Resume, 36);
                }
            }
            Console.WriteLine($"earth: {checks} checks, mesh peak {peak}, names {scene.CheckedMeshes.Count}, vertices {scene.CheckedCorners}, single {width}, earth {earthWidth}/2048, smoke {smokePeak}/200, UI {uiPeak}/512 at shots, {watch.Elapsed.TotalSeconds:F2}s");
            return true;
        }
        catch (Exception e)
        {
            Console.WriteLine($"FAIL woods {Pit.Site.Number}, pass {pass}, hint {Pit.Hint}, controls {string.Join("/", inspect().Select(b => b.Text))}: {e}");
            return false;
        }
    }
}
#endif
