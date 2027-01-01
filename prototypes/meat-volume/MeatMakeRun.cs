#if !IOS
using System.Diagnostics;
using System.Numerics;
using Engine.Gameplay;
using static Engine.Gameplay.PointerEventKind;
using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

// Only the initial cuts and the host's restart are fixtures. All construction,
// recovery and serving use the same pointer and button dispatch as the game.
internal sealed class MeatMakeRun(MeatScene scene, MeatVolume volume, Func<Vector3, Vector2> screen,
    Action<int> advance, Action<int> look, Action<PointerEventKind, Vector2, int> input,
    Func<List<MeatControl>> inspect, Func<int> quads, Func<string?> replay, Action<MeatWildSite> reset,
    Action<int> simulate, MeatFastForward fast, string[] args)
{
    private MeatMake Yard => scene.Make!;
    private readonly MeatSoft soft = scene.Soft;
    private readonly Stopwatch watch = Stopwatch.StartNew();
    private readonly string folder = Path.Combine(Path.GetTempPath(), "meat-make-" + Environment.ProcessId);
    private string stage = "start";
    private readonly bool thick = !args.Contains("--thin");
    private int checks, frames, peak, single, partsPeak, smokePeak, uiPeak;
    private readonly List<(float Core, float Water, float Brown, float Spread, float Enclosed)> samples = [];

    private void Require(bool ok, string what)
    {
        checks++;
        if (!ok) throw new InvalidOperationException(what);
    }

    private void Shot(string name, bool angles = true)
    {
        // Idle waits skip rendering. Flush all colour batches before taking
        // this one frame, including the last cut in a group of meshes.
        bool deferred = scene.InTurns;
        scene.InTurns = false;
        try { scene.Move(); }
        finally { scene.InTurns = deferred; }
        var draw = scene.Frame(++frames).Scene;
        var mesh = scene.MakeMesh()!;
        int count = draw.Meshes.Length;
        partsPeak = Math.Max(partsPeak, mesh.Vertices.Length + (scene.MakeGhost()?.Vertices.Length ?? 0));
        smokePeak = Math.Max(smokePeak, scene.Smoke.Count);
        uiPeak = Math.Max(uiPeak, quads());
        single = Math.Max(single, draw.Meshes.Max(m => m.Vertices.Length));
        peak = Math.Max(peak, count);
        Require(partsPeak <= 6000 && smokePeak <= 200 && uiPeak <= 512,
            $"{name}: parts {partsPeak}, smoke {smokePeak}, UI {uiPeak}");
        Require(single <= 65536 && count <= 128 && scene.CheckedCorners is > 0 and <= 524288 &&
            scene.CheckedMeshes!.Count <= 128 && scene.LostFood == 0,
            $"{name}: meshes {count}, vertices {scene.CheckedCorners}, lost {scene.LostFood}");
        if (name.Length == 0) return;
        var path = Path.Combine(folder, stage + "-" + name);
        MeatEarthPreview.Save(scene, path + ".png");
        if (name == "plate") MeatEarthPreview.Angles(scene, path, plate: true);
        else if (angles) MeatMakePreview.Angles(scene, path);
    }

    private void Tap(Vector2 p)
    {
        input(Down, p, 1);
        input(Up, p, 1);
    }

    private void Press(ControlKind kind, int wait = 0)
    {
        var controls = inspect();
        var b = controls.FirstOrDefault(c => c.Id.Kind == kind);
        Require(b.Do != null && b.Enabled, $"missing {kind} {b.Reason}");
        var p = new Vector2((b.At.X + b.At.Width / 2) / 1920, (b.At.Y + b.At.Height / 2) / 1080);
        Require(MeatControl.Hit(controls, p)?.Id == b.Id, $"covered {kind}");
        Tap(p);
        if (wait > 0) advance(wait);
    }

    private void Drag(Vector2 from, Vector2 to, int cancel = 0, bool preview = false)
    {
        input(Down, from, 1);
        for (int i = 1; i <= 7; i++) input(Move, Vector2.Lerp(from, to, i / 7f), 1);
        if (preview)
        {
            Require(Yard.Dragging && Yard.Ghost != null, $"missing shadow {from} -> {to}");
            Shot("shadow");
        }
        if (cancel == 1) input(CancelAll, to, 1);
        else if (cancel == 2)
        {
            input(Down, new(.34f, .23f), 2);
            input(Up, new(.34f, .23f), 2);
            input(Up, to, 1);
        }
        else input(Up, cancel == 3 ? new(1.08f, .55f) : to, 1);
    }

    private Vector3 World(float x = 0, float z = 0, float h = 0) => Yard.Center + new Vector3(x, h, z);
    private Vector2 Aim(float x = 0, float z = 0, float h = 0) => screen(World(x, z, h));
    private MakePart Part(MakeKind kind, int index = 0) => Yard.Parts.Where(p => p.Kind == kind).ElementAt(index);
    private MakePart Find(int id) => Yard.Parts.First(p => p.Id == id);
    private static Vector3 Top(MakePart p) => p.At + Vector3.UnitY * p.Half.Y;
    private Vector2 Pick(MakePart p)
    {
        if (p.Kind == Branch && p.Placed) return screen(p.At);
        var point = Top(p);
        // Pick the raised end, not the empty top centre of a tilted bounding box.
        if (p.Tilt != 0)
        {
            int axis = p.Angle % 2 == 0 ? 0 : 2;
            point[axis] += p.Tilt * .75f * p.Half[axis];
            point.Y -= (p.Half.Y - .016f) * .25f;
        }
        return screen(point);
    }
    private float Height(MakePart p) => Top(p).Y - Yard.Center.Y;

    private MakePart Put(MakeKind kind, int n, float x = 0, float z = 0, float h = 0, bool preview = false)
    {
        var part = Part(kind, n);
        var from = Pick(part);
        var to = Aim(x, z, h);
        var id = part.Id;
        var before = part.At;
        Require(MeatControl.Hit(inspect(), from) == null, $"{kind} {n} obscured at {from}");
        Drag(from, to, preview: preview);
        var placed = Find(id);
        Require(placed.Placed && !placed.InFire && before != placed.At && !Yard.Dragging && Yard.Stable(),
            $"put {kind} {n} from {from} to {to}, now {placed.At - Yard.Center} stable={Yard.Stable()}");
        return placed;
    }

    private void Return(MakePart part)
    {
        int id = part.Id;
        // Aim at the visible grain of a bent stick. The top of its support
        // box can project onto a stone behind it rather than onto the bark.
        Vector2 point = Pick(part);
        Tap(point);
        Require(Yard.Selected == id, $"select {part.Kind} {id} at {point} picked {Yard.Selected}");
        Press(ControlKind.MakeBack);
        Require(!Find(id).Placed && Yard.Stable(), $"return {part.Kind}");
    }

    private void Uncover(int grain, MakePart cover)
    {
        Tap(Cut(grain));
        Require(Yard.Selected == cover.Id && inspect().All(b => b.Id.Kind != ControlKind.Plate),
            $"picked through {cover.Kind}");
        Return(cover);
    }

    private Vector2 Cut(int grain)
    {
        var (lo, hi) = soft.BoundsOf(soft.PieceOf(grain), Quaternion.Identity, default);
        return screen(new((lo.X + hi.X) / 2, hi.Y - .001f, (lo.Z + hi.Z) / 2));
    }

    private void Prepare(int grain)
    {
        look(2);
        soft.Put(soft.PieceOf(grain), Quaternion.Identity, new(.12f, .07f), scene.BoardTop + .002f);
        advance(12);
        Console.WriteLine($"{stage} at {watch.Elapsed.TotalSeconds:F1}s: rock {Cut(grain)}, bench target {Aim()}");
        if (stage=="01-stone")
        {
            Shot("work",false);
            foreach (var p in Yard.Parts.Where(p=>p.Half.X>0))
                foreach (float z in new[]{-1f,1f})
                {
                    var end=screen(p.At+new Vector3(p.Half.X,p.Half.Y,z*p.Half.Z));
                    Require(end.X is > 0 and < 1 && end.Y is > 0 and < 1,$"offscreen {p.Id} at {end}");
                }
        }
        Press(ControlKind.MakeView, 30);
    }

    private void Transfer(int grain, bool direct, float height)
    {
        Press(ControlKind.Bench, 36);
        if (direct)
        {
            Drag(Cut(grain), Aim(h: height));
            Require(Yard.Piece == soft.PieceOf(grain), $"drag from rock {Cut(grain)}");
        }
        else
        {
            Tap(Cut(grain));
            Press(ControlKind.MakePlace);
        }
        Require(Yard.Meat is { Placed: true } && Yard.Piece == soft.PieceOf(grain), "wrong cut");
        Require(Yard.Stable(), "cut unsupported");
        Press(ControlKind.MakeView, 30);
        Console.WriteLine($"{stage} seated {Yard.Meat!.At - Yard.Center}");
    }

    private void Supports()
    {
        const float z = .048f;
        var left = Put(Stone,0,-.129f);
        Put(Stone,1,.129f);
        for (int i=0; i<4; i++)
        {
            var beam = Put(Branch,i,0,-z+.010f*i,Height(left));
            Require(Math.Abs(beam.Bottom-left.Top)<.001f, $"beam {i} lost support");
            for (int k=0;k<i;k++)
                Require(Math.Abs(beam.At.Z-Part(Branch,k).At.Z)>.027f,"stacked beams");
        }
        Require(Part(Branch,0).At.Z <= Yard.Center.Z-.043f,"missed far edge");
        var nearest = Put(Branch,3,0,.048f,Height(left));
        Require(nearest.At.Z >= Yard.Center.Z+.043f && Math.Abs(nearest.Bottom-left.Top)<.001f,"missed near edge");
        Shot("four-branches");
        Press(ControlKind.MakeClear);
        for (int i=0;i<4;i++) Put(Stone,i,i%2==0 ? -.129f : .129f,i<2 ? -.09f : .09f);
        var back = Put(Slab,0,0,-.080f,.08f);
        var front = Put(Slab,1,0,.080f,.08f);
        Require(front.At.Z-back.At.Z >= .179f && Math.Abs(front.Top-back.Top)<.001f &&
            front.Tilt == 0 && back.Tilt == 0, "adjacent flat stones");
        Shot("two-slabs");
        Press(ControlKind.MakeClear);
    }

    private void Hands()
    {
        var target = Yard.Center;
        var stone = Part(Stone);
        Console.WriteLine($"making: center {Aim()}, stone {Pick(stone)}, flat {Pick(Part(Slab))}, branch {Pick(Part(Branch))}, leaf {Pick(Part(Leaf))}, coal {Pick(Part(Coal))}");
        Shot("supplies");
        var view = (scene.Target, scene.Distance, scene.Yaw, scene.Pitch);
        Tap(Aim(.106f));
        Require(view == (scene.Target, scene.Distance, scene.Yaw, scene.Pitch), "tap on empty soil moved the camera");
        var homes = Yard.Parts.Select(p => (p.Id, p.At)).ToArray();
        Drag(Aim(-.08f), Aim(.08f));
        Require(Yard.Floor(target.X, target.Z) == target.Y && homes.SequenceEqual(Yard.Parts.Select(p => (p.Id, p.At))),
            "unarmed ground moved a part or dug");
        look(2);
        Press(ControlKind.MakeView, 30);
        for (int i = 1; i <= 3; i++)
        {
            Drag(Pick(stone), Aim(), i, i == 1);
            Require(!Yard.Dragging && homes.SequenceEqual(Yard.Parts.Select(p => (p.Id, p.At))), $"rollback {i}");
        }
        var lo = Put(Stone, 0);
        var hi = Put(Stone, 1, h: Height(lo));
        float top = hi.At.Y;
        Require(top >= Top(lo).Y, "two tiers");
        Shot("stack");
        Press(ControlKind.MakeUndo);
        Require(Find(lo.Id).Placed && !Find(hi.Id).Placed, "undo top tier");
        hi = Put(Stone, 1, h: Height(lo));
        // The lower stone is visible from the near side of the stack.
        var lower = screen(lo.At + Vector3.UnitZ * (lo.Half.Z * .92f));
        Drag(lower, Aim(.19f, .13f));
        Require(Find(hi.Id).At.Y < top - .02f && Find(lo.Id).At.X > target.X + .1f && Yard.Stable(),
            $"pull support from {lower}");
        Shot("settled");
        Press(ControlKind.MakeClear);
        Require(homes.SequenceEqual(Yard.Parts.Select(p => (p.Id, p.At))), "clear");
        Put(Stone, 0, -.13f);
        var slab = Put(Slab, 0);
        Require(slab.Tilt < 0 && Yard.Stable(), "leaning slab");
        Shot("lean");
        Tap(Pick(slab));
        Require(scene.MakeOutline(slab.Id).Length>2,"missing stone outline");
        Press(ControlKind.MakeTurn);
        Require(Find(slab.Id).Angle == 1 && Yard.Stable(), "turned slab");
        Return(Find(slab.Id));
        Press(ControlKind.MakeClear);
        Press(ControlKind.Bench, 36);
        Drag(screen(Yard.Fire), Aim());
        Require(Part(Coal).Placed && Yard.Stable(), "scoop from fire");
        Drag(Pick(Part(Coal)), screen(Yard.Fire));
        Require(!Part(Coal).Placed && Part(Coal).Heat == 1, "replenish");
        Drag(Pick(Part(Leaf)), screen(new(scene.Dish!.Middle.X, scene.Dish.Floor, scene.Dish.Middle.Y)));
        Require(Part(Leaf).OnPlate, "leaf on plate");
        Shot("leaf-plate", false);
        Press(ControlKind.MakeClear);
        Press(ControlKind.MakeView, 30);
    }

    private void Dig()
    {
        Press(ControlKind.MakeDig);
        Drag(Aim(-.11f), Aim(.11f), 2);
        Require(Yard.GridY(12, 10) == Yard.Center.Y && !Yard.Dragging, "rollback dig");
        if (!Yard.Digging) Press(ControlKind.MakeDig);
        Drag(Aim(-.11f), Aim(.11f));
        Require(Yard.GridY(12, 10) < Yard.Center.Y && Yard.GridY(12, 2) == Yard.Center.Y &&
            Part(Soil).Half.X > 0, "local dig");
        Require(Yard.Digging,"dig stopped on first stroke");
        Drag(Aim(-.08f,.072f),Aim(.08f,.072f));
        Require(Yard.Digging && Yard.GridY(12,15) < Yard.Center.Y-.03f &&
            Part(Soil).Half.X >= .06f, "second stroke did not extend hole");
        Shot("dig");
        Press(ControlKind.MakeDig);
        Require(!Yard.Digging,"stop digging");
        Press(ControlKind.MakeDig);
        Press(ControlKind.MakeView, 30);
        Require(!Yard.Digging,"view change left digging armed");
        Press(ControlKind.MakeDig);
        var soil = Put(Soil,0,.226f);
        Require(!Yard.Digging && soil.At.X > Yard.Center.X+.19f,"rim pile or grab during dig");
        Shot("rim",false);
        Press(ControlKind.MakeUndo);
        Require(!Part(Soil).Placed && Yard.GridY(12,10)<Yard.Center.Y,"undo rim pile");
        Press(ControlKind.MakeDig);
    }

    private void Heat(int grain)
    {
        // The first half-second uses live input frames (the move to the close
        // view). For idle waits tick the same heat solver at its regular cadence.
        int elapsed = 5;
        bool checkSpeed = stage == "01-stone";
        Require(inspect().Any(b=>b.Id.Kind==ControlKind.Fast && b.Enabled),"missing fast button");
        if (checkSpeed)
        {
            Press(ControlKind.Fast);
            Require(fast.Active && inspect().Any(b=>b.Id.Kind==ControlKind.Normal),"no fast mode");
            Press(ControlKind.Normal);
            Require(!fast.Active, "manual speed reset");
            Press(ControlKind.Fast,3);
            Require(fast.Active && fast.Ticks == 2,"fast did not advance two ticks");
            elapsed++;
        }
        int ready = 0;
        bool sound = false, spray = false;
        var food = Yard.Piece;
        while (elapsed < 300 || ready == 0 && elapsed < 600)
        {
            int steps = 5-elapsed%5;
            simulate(steps);
            elapsed += steps;
            sound |= scene.Heat.Vents.Any(v=>v.Piece == food && v.Contact > 1e-5f && v.Boiling > 0);
            spray |= scene.Juice.Specks > 0;
            if (ready == 0 && Yard.Core >= MeatGauge.Ready) ready = elapsed;
            if (elapsed != 300) continue;
            samples.Add((Yard.Core, Yard.Water, Yard.Brown, Yard.Spread, Yard.Enclosed));
            Console.WriteLine($"{stage} 30s: core {Yard.Core:F2} C, spread {Yard.Spread:F2} C, water {Yard.Water:F4}, brown {Yard.Brown:F4}, enclosed {Yard.Enclosed:F3}, wet {Yard.Wet:F3}, smoke {Yard.SmokeLevel:F3}, bottom {Yard.BrownBottom:F4}, top {Yard.BrownTop:F4}, stains {Yard.Stains.Count}, specks {scene.Juice.Specks}");
            Require(Yard.Core > 20 && Yard.Water is > 0 and <= 1 && Yard.Piece == food &&
                soft.PieceOf(grain) == food, "heat/identity");
        }
        Console.WriteLine($"{stage} ready {ready * .1f:F1}s, {Yard.Core:F2} C");
        if (checkSpeed)
        {
            Require(!fast.Active && fast.Reason != null,"missing automatic stop");
            Console.WriteLine($"fast: {fast.Reason}; audible vent={sound}, fat={spray}");
            Require(sound && spray && Yard.Stains.Count>0,"no cooking feedback");
        }
        if (stage is "01-stone" or "04-branches")
            Require(Yard.BrownBottom > .22f && Yard.BrownBottom > Yard.BrownTop*1.6f,
                $"weak browning {Yard.BrownBottom}/{Yard.BrownTop}");
        else if (stage=="02-oven")
            Require(Math.Min(Yard.BrownTop,Yard.BrownBottom)>.12f, "pale oven");
        else Require(Yard.Brown < .02f, "steamed crust");
        advance(30);
        Shot("cooked");
        Require(ready >= (thick ? 200 : 120) && ready <= 350, $"ready outside target at {ready*.1f:F1}s");
    }

    private void Serve(int grain)
    {
        var piece = soft.PieceOf(grain);
        Tap(Cut(grain));
        Require(inspect().Any(b => b.Id.Kind == ControlKind.Plate && b.Id.Piece == piece),
            $"cut not accessible at {Cut(grain)}");
        Press(ControlKind.Plate, 100);
        Require(soft.IsServed(piece) && Yard.Meat == null, "not served");
        Shot("plate");
        Press(ControlKind.Finish, 150);
        Require(inspect().Any(b => b.Id.Kind == ControlKind.OtherForest) &&
                inspect().Any(b => b.Id.Kind == ControlKind.MakePhoto), "finished with photo option");
        Shot("finished", false);
        if (stage == "01-stone")
        {
            var original = (scene.Yaw,scene.Pitch,scene.Distance,scene.Target);
            Yard.FrameDish();
            Shot("with-workshop", false);
            (scene.Yaw,scene.Pitch,scene.Distance,scene.Target) = original;
            scene.Camera();
        }
    }

    private void Cook(int grain, string name)
    {
        stage = name;
        Prepare(grain);
        if (name == "01-stone") { Hands(); Supports(); }

        if (name == "03-steam")
        {
            Dig();
            var coal = Put(Coal, 1, h: Yard.GridY(12, 10) - Yard.Center.Y);
            Transfer(grain, false, Height(coal));
            Require(Yard.Meat!.Bottom < Yard.Center.Y, "meat outside pit");
            var leaf = Put(Leaf, 1, h: Height(Yard.Meat!));
            Require(leaf.Wrap && !Yard.Digging, "leaf wrap or digging");
            Drag(Pick(leaf), Aim(.12f));
            Require(Yard.OpenLeafId == leaf.Id && !Yard.Meat!.Wrap,"pull open");
            Press(ControlKind.MakeUndo);
            Require(Find(leaf.Id).Wrap, "restore parcel");
            Shot("wrap");
            var lid = Put(Soil, 0, h: Height(leaf));
            Require(lid.Half.X>lid.Original.X && lid.Half.Y<lid.Original.Y &&
                lid.Bottom>=Yard.Meat!.Top-.001f,"loose soil did not cover parcel");
            Heat(grain);
            Uncover(grain, Part(Soil));
            Tap(Pick(Part(Leaf,1)));
            Require(Yard.Selected == leaf.Id && inspect().All(b=>b.Id.Kind!=ControlKind.Plate),"picked through leaf");
            Press(ControlKind.MakeOpen,18);
            Require(Yard.Opened is > 0 and < 1 && Yard.LeafJuice>0 && scene.Smoke.Count>0, "missing steam or juice");
            Shot("opening");
            advance(28);
            Require(Yard.Opened==1 && Yard.OpenLeafId==leaf.Id && !Yard.Meat!.Wrap, "failed reveal");
        }
        else
        {
            var left = Put(Stone, 0, -.129f);
            Put(Stone, 1, .129f);
            if (name == "02-oven") Put(Stone, 2, 0, -.122f);
            // Both gaps below the bars should show embers from the player's
            // oblique viewpoint. Keep the fuel centred under the slab.
            Put(Coal, 1, z: name == "01-stone" ? 0 : -.016f);
            float deck = Height(left);
            if (name == "01-stone")
            {
                var slab = Put(Slab, 0, h: deck);
                Require(Find(slab.Id).Heat == 0, "stone should start cold");
                Shot("cold");
                if (args.Contains("--preheated"))
                {
                    simulate(180);
                    Require(Find(slab.Id).Heat > 0, "cold slab");
                    Shot("preheat");
                }
                Transfer(grain, true, Height(slab));
                Require(Math.Abs(Yard.Meat!.Bottom - slab.Top) < .002f, "missed hot slab");
            }
            else
            {
                var bar = Put(Branch, 0, 0, .018f, deck);
                var other = Put(Branch, 1, 0, -.018f, deck);
                Require(Math.Abs(bar.At.Y - other.At.Y) < .003f && bar.Top > left.Top, "spaced branches");
                Transfer(grain, false, Height(bar));
                Require(Math.Abs(Yard.Meat!.Bottom - bar.Top) < .002f, "missed branches");
                if (name == "04-branches")
                {
                    // Aim off centre, on the near bar alone. A drop in the
                    // middle would pass without testing the attraction.
                    Drag(Cut(grain), Aim(.014f,.029f,Height(bar)));
                    Require(Yard.Meat.At.X > Yard.Center.X+.01f &&
                        Math.Abs(Yard.Meat.At.Z-Yard.Center.Z)<.002f,"did not snap back to pair");
                }
                Require(Math.Abs(Yard.Meat.At.Z-bar.At.Z) < .027f && Math.Abs(Yard.Meat.At.Z-other.At.Z) < .027f,
                    "not spanning two branches");
                if (name == "02-oven")
                {
                    var upper = Put(Stone, 3, -.129f, 0, Height(bar));
                    Put(Stone, 4, .129f, 0, Height(bar));
                    var roof = Put(Slab, 0, h: Height(upper));
                    Require(roof.Bottom > Yard.Meat!.Top, "roof over meat");
                }
            }
            Heat(grain);
            if (name == "02-oven")
            {
                Require(Yard.EnclosedCut(Cut(grain)), "missing cover indicator");
                Tap(Pick(Part(Slab)));
                var peek = inspect().Single(b=>b.Id.Kind==ControlKind.MakePeek).At;
                var key = new Vector2((peek.X+peek.Width/2)/1920,(peek.Y+peek.Height/2)/1080);
                float before = Yard.Enclosed;
                input(Down,key,1);
                advance(8);
                Require(Yard.Peeking && Yard.Enclosed < before-.05f,"lid did not vent");
                Shot("peek");
                input(Up,key,1);
                advance(3);
                Require(!Yard.Peeking && Yard.Enclosed > before-.03f,"lid stayed open");
                input(Down,key,1);
                input(CancelAll,key,1);
                Require(!Yard.Peeking,"peek cancellation");
                Uncover(grain, Part(Slab));
            }
            if (name == "01-stone")
            {
                Tap(Cut(grain));
                var menu = inspect().Where(b=>b.Id.Piece==Yard.Piece).Select(b=>b.Id.Kind);
                Require(menu.SequenceEqual(new[] {ControlKind.Plate,ControlKind.Flip,ControlKind.Rock,ControlKind.Net}),"meat menu");
                float below = Yard.BrownBottom;
                Press(ControlKind.Flip, 18);
                Require(Yard.Piece == soft.PieceOf(grain) && Yard.BrownTop > below*.8f &&
                    Yard.BrownTop>Yard.BrownBottom, "seared side did not turn up");
                Shot("flip");
            }
        }
        Shot("open");
        Serve(grain);
    }

    private void Scatter(int grain)
    {
        stage = "05-scatter";
        Prepare(grain);
        Transfer(grain, false, 0);
        var random = new Random(1818);
        var ids = Yard.Parts.Select(p => p.Id).ToArray();
        int moved = 0, tries = 0;
        while (moved < 60 && ++tries <= 300)
        {
            var kind = (MakeKind)random.Next(5);
            var choices = Yard.Parts.Where(q => q.Kind == kind).ToArray();
            var p = choices[random.Next(choices.Length)];
            Vector2 at = Pick(p);
            if (MeatControl.Hit(inspect(), at) != null) continue;
            var before = Yard.Parts.Select(q => q.At).ToArray();
            float x = (.30f - p.Half.X) * (2 * random.NextSingle() - 1);
            float z = (.25f - p.Half.Z) * (2 * random.NextSingle() - 1);
            Drag(at, Aim(x, z));
            Require(ids.SequenceEqual(Yard.Parts.Select(q => q.Id)) &&
                Yard.Parts.All(q => (q.Placed || q.At == q.Home) && (q.Kind == Soil || q.Half.X > 0)),
                $"missing part after {moved} drops");
            Require(Yard.Stable(), $"unstable scatter {moved} from {p.Id} at {at} to ({x},{z})");
            Require(Yard.Piece == soft.PieceOf(grain), $"lost cut after {moved} drops");
            if (before.SequenceEqual(Yard.Parts.Select(q => q.At))) continue;
            if (++moved % 20 == 0) Shot($"random-{moved}");
        }
        Require(moved == 60, $"only {moved} successful drops");
        Console.WriteLine($"random: {moved} successful drops in {tries} attempts");
        // Reach the cut through the visible top layer, not via clear/undo.
        int removed = 0;
        while (Yard.Parts.Where(p => p.Placed && p.Kind != Food && p.Top > Yard.Meat!.Bottom + .001f)
            .MaxBy(p => p.Top) is { } top)
        {
            Require(++removed < ids.Length, "blocked cut");
            Return(top);
        }
        Serve(grain);
    }

    private void FoodLayers(int grain)
    {
        // The older --make bench has no layer controls. Isolate the woodland
        // editor and its physical cut from the four timed cooking comparisons.
        var woods = scene.LayerCheckScene();
        var yard = woods.Make = new MeatMake(woods, Yard.Site);
        woods.Target = yard.Center;
        woods.Pitch = 1.569f;
        woods.Distance = 1.2f;
        var middle = new Vector2(.5f);
        int piece = woods.Soft.PieceOf(grain);
        woods.Soft.Put(piece, Quaternion.Identity, new(.12f,.07f), woods.BoardTop+.002f);
        yard.Creating = true;
        foreach (var (label, high, filled) in new[] {
            ("neither", true, true), ("both", false, false), ("lower only", true, false) })
        {
            yard.BuildLayerCheck(high, filled);
            var roof = yard.Parts.First(p => p.Kind == Slab);
            float original = roof.Bottom;
            float top = yard.Parts.Where(p => p.Placed).Max(p => p.Top);
            var half = yard.SizeFor(grain);
            Require(half.Y > 0 && 2*half.Y < original-yard.Ground && yard.Stable() &&
                (top + 2*half.Y > yard.Ground+.36f) == high, $"layer fixture {label}");
            yard.StartPlacement(grain);
            Require(yard.PlacingGrain == grain, $"missing physical cut {label}");
            yard.AimPlacement(middle);
            bool Lower(MakePart? p) => p != null && p.Order <= yard.Revision &&
                Math.Abs(p.Bottom-yard.Ground) < .001f && p.Top < original;
            bool Upper(MakePart? p) => p != null && p.Order > yard.Revision && Math.Abs(p.Bottom-top) < .001f;
            if (filled)
                Require(yard.Landing == null && yard.PlacementLayer() == null && yard.Meat == null, "blocked cut");
            else
            {
                if (!high)
                {
                    Require(Upper(yard.Landing) && Lower(yard.PlacementLayer()), "prefer top, offer lower");
                    yard.SwitchPlacementLayer();
                    Require(Lower(yard.Landing) && Upper(yard.PlacementLayer()), "switch below roof");
                    yard.SwitchPlacementLayer();
                    Require(Upper(yard.Landing), "switch back above roof");
                    yard.SwitchPlacementLayer();
                }
                else Require(Lower(yard.Landing) && yard.PlacementLayer() == null, "only the opening fits");
                Require(yard.Landing != null && yard.Put(grain, yard.Landing) && yard.Piece == piece &&
                    Lower(yard.Meat) && Math.Abs(roof.Bottom-original) < .001f && yard.Stable(), $"insert {label}");
                var box = woods.Soft.BedBounds(piece, Quaternion.Identity, true);
                Require(Math.Abs(box.Low.Y-yard.Ground) < .001f && box.High.Y < original, $"physical fit {label}");
            }
            Console.WriteLine($"food layers: {label}, cut {2000*half.Y:F1} mm, stack {1000*(top-yard.Ground):F1} mm");
            yard.Creating = false;
            yard.Clear();
            yard.Creating = true;
        }
    }

    private void Replay()
    {
        int names = 0;
        for (int step = 0; step < 10; step++)
        {
            var expected = Yard.Site.Other();
            Press(ControlKind.OtherForest);
            var command = replay();
            Require(command != null && command.Split(' ').Contains("--make") &&
                MeatWildSite.Start(command.Split(' '), true) == expected, "lost make/woods");
            reset(expected);
            var mesh = scene.MakeMesh()!;
            Require(mesh.Id == "hunt-make" && ReferenceEquals(mesh, scene.MakeMesh()), "mesh reuse");
            Shot("");
            if (step == 3) names = scene.CheckedMeshes!.Count;
        }
        Require(scene.CheckedMeshes!.Count == names, "mesh name growth");
        Console.WriteLine($"other forest x10: mesh names at visits 4/10 = {names}/{scene.CheckedMeshes.Count}");
    }

    internal bool Run()
    {
        try
        {
            Directory.CreateDirectory(folder);
            Console.WriteLine($"make previews (CPU): {folder} {string.Join(" ", args)}");
            scene.CheckedMeshes = [];
            var grains = MeatControlFixture.Grains(volume, soft, thick);
            // The central portion occupies one more column in the 3 mm lattice.
            // Match the four other fresh portions by actual mass.
            int[] cuts = [grains[0], grains[1], grains[3], grains[4]];
            var weights = cuts.Select(g => volume.Some(1).Count(i => soft.PieceOf(i) == soft.PieceOf(g))).ToArray();
            Require(weights.Distinct().Count() == 1, $"unequal portions: {string.Join(',', weights)}");
            Console.WriteLine($"matched cuts: {weights[0]} grains, {weights[0] * Math.Pow(volume.H, 3) * 1.06e6:F1} g");
            stage = "food-layers";
            FoodLayers(grains[2]);
            string[] variants = ["01-stone", "02-oven", "03-steam", "04-branches"];
            for (int i = 0; i < variants.Length; i++)
            {
                Cook(cuts[i], variants[i]);
                Press(ControlKind.Resume, 36);
                // The player can re-use hot stones. For the comparison keep
                // initial temperatures fixed by starting each bench cold.
                reset(Yard.Site);
            }
            Require(samples.Count == 4 && samples[1].Enclosed > samples[3].Enclosed, "oven leaks like open grate");
            Require(samples[2].Brown < samples[0].Brown && samples[2].Water > samples[0].Water, "dry steam");
            for (int i = 0; i < 4; i++)
                for (int j = i + 1; j < 4; j++)
                {
                    var a = samples[i]; var b = samples[j];
                    Require(Math.Abs(a.Brown - b.Brown) > .01f || Math.Abs(a.Water - b.Water) > .005f ||
                        Math.Abs(a.Core - b.Core) > 1 || Math.Abs(a.Spread - b.Spread) > 1, $"indistinct {i}/{j}");
                }
            Scatter(grains[2]);
            Replay();
            Console.WriteLine($"make: {checks} checks, mesh peak {peak}, names {scene.CheckedMeshes.Count}, vertices {scene.CheckedCorners}, single {single}, parts {partsPeak}/6000, smoke {smokePeak}/200, UI {uiPeak}/512 at shots, {watch.Elapsed.TotalSeconds:F2}s");
            return true;
        }
        catch (Exception e)
        {
            foreach (var p in Yard.Parts.Where(p => p.Placed))
                Console.WriteLine($"{p.Id} {p.Kind} at {p.At - Yard.Center}, half {p.Half}, tilt {p.Tilt}, heat {p.Heat:F2}");
            Console.WriteLine($"FAIL {stage}, controls {string.Join("/", inspect().Select(b => b.Text))}: {e}");
            return false;
        }
    }
}

internal sealed partial class MeatScene
{
    internal MeatScene LayerCheckScene() => new(volume, surface, new MeatSoft(volume, surface),
        fire: true, spit: true, byHand: true, free: true, wild: true);
}

internal sealed partial class MeatMake
{
    internal void BuildLayerCheck(bool high, bool filled)
    {
        Placement Part(MakeKind kind, int n, float x = 0, int angle = 0) =>
            new(Parts.Where(p => p.Kind == kind).ElementAt(n).Id, angle, x, 0);
        List<Placement> layout = [Part(Stone,0,-.12f), Part(Stone,1,.12f)];
        if (filled) layout.Add(Part(Stone,2));
        layout.Add(Part(Slab,0));
        // 80 mm supports + 32 mm roof + 180 mm wall + two 28 mm branches.
        // 12 mm of headroom cannot take even the thinner fixture cut.
        if (high) layout.AddRange([Part(Slab,1,angle:4), Part(Branch,0), Part(Branch,1)]);
        UsePlan(new(new float[NX * NZ], [.. layout]), false);
    }
}
#endif
