#if !IOS
using System.Numerics;
using Engine.Gameplay;
using static Engine.Gameplay.PointerEventKind;

namespace MeatVolumePrototype;

/// <summary>While the parcel is buried, grill a different cut and saw through the hanging deer.</summary>
internal static class MeatEarthInterlude
{
    internal static bool Run(MeatScene scene, MeatVolume volume, Func<Vector3, Vector2> screen,
        Action<int> advance, Action<PointerEventKind, Vector2, int> input, Func<List<MeatControl>> inspect, Func<Vector2?> grip)
    {
        var soft = scene.Soft;
        var fire = scene.Fire!;
        var oven = scene.Earth!;
        int parcel = oven.Grain;
        bool Buried() => scene.Earth == oven && oven.Covered && parcel >= 0 && oven.Grain == parcel;
        bool Fail(string why)
        {
            Console.WriteLine($"FAIL earth interlude: {why}, parcel {parcel} -> {oven.Grain}, covered {oven.Covered}, " +
                $"controls {string.Join("/", inspect().Select(b => b.Text))}");
            return false;
        }
        void Tap(Vector2 at)
        {
            input(Down, at, 1);
            advance(2);
            input(Up, at, 1);
            advance(1);
        }
        bool Press(ControlKind kind, int frames)
        {
            var key = inspect().FirstOrDefault(b => b.Id.Kind == kind);
            if (key.Do == null || !key.Enabled) return Fail($"missing {kind}");
            var b = key.At;
            Tap(new((b.X + b.Width / 2) / 1920, (b.Y + b.Height / 2) / 1080));
            advance(frames);
            return Buried() || Fail($"parcel changed on {kind}");
        }

        // Only the initial position of the spare piece is staged, as in the controls check.
        if (!Buried()) return Fail("not buried");
        int spare = MeatControlFixture.Grains(volume, soft)[4];
        if (soft.PieceOf(spare) == soft.PieceOf(parcel)) return Fail("spare is the parcel");
        soft.Put(soft.PieceOf(spare), Quaternion.Identity, default, scene.BoardTop + .002f);
        advance(20);
        float Hottest()
        {
            // The fixture is 18 mm thick. Sample the column through its centre, including the lower face.
            int radius = (int)Math.Ceiling(.010 / volume.H);
            float hottest = float.MinValue;
            for (int dy = -radius; dy <= radius; dy++)
            {
                int i = spare + dy * volume.Nx;
                if (volume.Inside[i] && soft.PieceOf(i) == soft.PieceOf(spare))
                    hottest = Math.Max(hottest, scene.Heat.Temperature[i]);
            }
            return hottest;
        }
        var (lo, hi) = soft.BoundsOf(soft.PieceOf(spare), Quaternion.Identity, default);
        float cold = Hottest();
        Tap(screen(new((lo.X + hi.X) / 2, hi.Y - .001f, (lo.Z + hi.Z) / 2)));
        if (!Press(ControlKind.Net, 90)) return false;
        if (!fire.OnNet(soft.At(spare))) return Fail("spare missed the grate");
        float hot = Hottest();
        if (!(hot > cold)) return Fail($"spare temperature {cold} -> {hot}");

        if (!Press(ControlKind.Deer, 40)) return false;
        float side = scene.Yaw;
        if (!Press(ControlKind.Back, 40)) return false;
        float turned = MathF.Abs(MathF.IEEERemainder(scene.Yaw - side, MathF.Tau));
        if (!(turned > 1)) return Fail($"yaw change {turned}");
        if (!Press(ControlKind.Side, 40) || !Press(ControlKind.Saw, 12)) return false;

        // Same near shin as --saw --furry. Begin just inside the visible edge of its hide.
        var shin = MeatKitchen.LegBones()[^1];
        var bone = shin.A + (shin.B - shin.A) * ((.257 - shin.A.X) / (shin.B.X - shin.A.X));
        var set = scene.Kitchen!.LoinSet;
        var centre = screen(set.To + Vector3.Transform(bone.ToVector3() - set.From, set.Turn));
        bool NearShin(Vector2 point)
        {
            if (scene.Pick(point) is not { } hit) return false;
            int i = hit.Grain;
            return soft.PieceOf(i) == soft.NailedPiece &&
                MeatFlank.SideOf(volume.Position(i % volume.Nx, i / volume.Nx % volume.Ny, i / (volume.Nx * volume.Ny))) == 1;
        }
        var from = centre - new Vector2(.075f, 0);
        while (from.X < centre.X - .003f && !NearShin(from)) from.X += .002f;
        from.X += .002f;
        var to = centre + new Vector2(.087f, 0);
        int before = volume.CutLinks;
        input(Down, from, 1);
        advance(1);
        for (int i = 1; i <= 44; i++)
        {
            input(Move, Vector2.Lerp(from, to, i / 44f), 1);
            advance(1);
        }
        input(Up, to, 1);
        advance(20);
        for (int i = 0; i < 600 && !inspect().Any(b => b.Id.Kind == ControlKind.Cut); i += 10) advance(10);
        if (!Press(ControlKind.Cut, 110)) return false;
        for (int i = 0; i < 500 && grip() == null; i += 10) advance(10);
        if (grip() is not { } ring) return Fail("no grip after the saw");
        input(Down, ring, 1);
        var point = ring;
        for (int i = 1; i <= 52; i++)
        {
            point = ring + new Vector2(.16f, .097f) * (i / 52f);
            input(Move, point, 1);
            advance(1);
        }
        advance(30);
        int severed = volume.CutLinks - before;
        if (!soft.UsedSaw || severed <= 0 || !soft.FootOff(0) || soft.FootOff(1))
            return Fail($"saw severed {severed} links, feet {soft.FootOff(0)}/{soft.FootOff(1)}");
        var rock = screen(new(-.26f, scene.BoardTop, -.122f));
        for (int i = 1; i <= 60; i++)
        {
            point = Vector2.Lerp(point, rock, .12f);
            input(Move, point, 1);
            advance(1);
        }
        input(Up, point, 1);
        advance(105);
        if (inspect().Any(b => b.Id.Kind == ControlKind.Bench) && !Press(ControlKind.Bench, 40)) return false;
        if (!fire.OnNet(soft.At(spare)) || !inspect().Any(b => b.Id.Kind == ControlKind.Deer && b.Id.Place == 2))
            return Fail("return to workbench");
        Console.WriteLine($"earth interlude: still buried {parcel}, grate {cold:F2} -> {hot:F2} C, yaw {turned:F2}, shin {severed} links");
        return true;
    }
}
#endif
