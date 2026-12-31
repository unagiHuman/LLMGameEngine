using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

internal readonly partial record struct MeatCookingUi
{
    // Keep both rails fixed when the selected part or the viewpoint changes.
    private const int Margin = 24, Rail = 310, Right = 1920 - Margin - Rail;
    private static UiBounds RightSlot(int row) => new(Right, 172 + row * 151, Rail, 128);
    internal static bool InWorkspace(Vector2 at) =>
        at.X * 1920 is > (Margin + Rail) and < Right && at.Y is > (148f / 1080) and < 1;

    private static readonly MakeKind[] Materials =
        [MakeKind.Coal, MakeKind.Stone, MakeKind.Slab, MakeKind.Branch, MakeKind.Leaf];

    private static string MaterialName(MakeKind kind) => kind switch
    {
        MakeKind.Coal => "枯れ枝", MakeKind.Branch => "長い枝", MakeKind.Stone => "石",
        MakeKind.Slab => "平石", MakeKind.Leaf => "葉", MakeKind.Soil => "土",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal void Workshop(List<MeatControl> controls, MeatMake yard, int view, bool side,
        Action finish, Action<CookingChoice> apply, Action place)
    {
        if (yard.KindleId < 0)
            controls.Add(new(new(ControlKind.MakeSnap, yard.PlacingGrain, view, -1),
                yard.Snap ? "吸着 ON" : "吸着 OFF", new(Margin, 927, Rail, 128), yard.ToggleSnap,
                yard.Snap ? ControlStyle.Option : ControlStyle.Button));
        if (yard.PlacingGrain is >= 0 and var grain)
        {
            controls.Add(new(new(ControlKind.MakeDone, grain, view, -1), "キャンセル",
                new(Margin, 20, Rail, 128), finish));
            controls.Add(new(new(ControlKind.MakePlace, grain, view, -1), "ここに置く",
                RightSlot(0), place, ControlStyle.Main, yard.Landing == null ? "置けません" : null));
            controls.Add(new(new(ControlKind.MakeTurn, grain, view, -1), "90°回す",
                RightSlot(1), yard.RotatePlacement));
            return;
        }
        void Material(MakeKind kind, UiBounds box)
        {
            int left = yard.Available(kind);
            bool active = yard.Palette == kind;
            var id = new ControlId(ControlKind.MakeMaterial, -1, view, -1, Part: (int)kind);
            controls.Add(new(id, $"{MaterialName(kind)} ×{left}", box, () => yard.Choose(kind),
                active ? ControlStyle.Main : ControlStyle.Option, left == 0 ? "残りなし" : null));
        }
        controls.Add(new(new(ControlKind.MakeDone, -1, view, -1), "完了", new(Margin, 20, Rail, 128),
            finish, ControlStyle.Main));
        if (yard.KindleId < 0)
        {
            for (int i = 0; i < Materials.Length; i++)
                Material(Materials[i], new(Margin, 172 + 151 * i, Rail, 128));
            if (yard.Available(MakeKind.Soil) > 0) Material(MakeKind.Soil, RightSlot(3));
        }

        foreach (var choice in MeatCookingFlow.Yard(yard, side))
        {
            var button = Button(choice, CookingSite.Yard);
            UiBounds box = choice.Action switch
            {
                CookingAction.Side or CookingAction.Overhead => new(Right, 20, Rail, 128),
                CookingAction.Return or CookingAction.Untie => RightSlot(1),
                CookingAction.Dig or CookingAction.StopDig => RightSlot(2),
                CookingAction.Undo => RightSlot(4),
                CookingAction.Clear => RightSlot(5),
                _ => RightSlot(0)
            };
            string label = choice.Action switch
            {
                CookingAction.Rotate => yard.HalfTurn ? "180°回す" : "90°回す",
                CookingAction.Return => "素材に戻す",
                CookingAction.StopDig => "掘るのをやめる",
                CookingAction.Dig => "穴を掘る",
                CookingAction.Clear => "全部片づける",
                _ => button.Text
            };
            var id = new ControlId(button.Kind, -1, view, -1, choice.Action, choice.Part);
            controls.Add(new(id, label, box, () => apply(choice),
                choice.Action is CookingAction.Kindle or CookingAction.Hang or CookingAction.StopDig
                    ? ControlStyle.Main : ControlStyle.Button));
        }
    }
}

internal sealed partial class MeatMake
{
    // Suggestions do not reserve a position or create a support. The same bed and
    // actual placed pieces are used after moving the fire, orbiting or undoing.
    private bool SpaceAt(Vector3 spot, float half)
    {
        if (Math.Abs(spot.X - Center.X) > RadiusX - half || Math.Abs(spot.Z - Center.Z) > RadiusZ - half) return false;
        foreach (var part in Parts)
            if (OnBed(part) && Math.Abs(part.At.X - spot.X) < part.Half.X + half &&
                Math.Abs(part.At.Z - spot.Z) < part.Half.Z + half) return false;
        return true;
    }

    private (int Sides, bool Covered) HearthAt(MakePart fire)
    {
        bool left = false, right = false, covered = false;
        foreach (var p in Parts)
        {
            if (!OnBed(p)) continue;
            var delta = p.At - fire.At;
            if (p.Kind == MakeKind.Slab && Math.Abs(delta.X) < p.Half.X && Math.Abs(delta.Z) < p.Half.Z)
                covered = true;
            if (p.Kind != MakeKind.Stone || Math.Abs(delta.Z) > .09f || Math.Abs(delta.X) > .16f + p.Half.X) continue;
            if (delta.X < 0) left = true;
            if (delta.X > 0) right = true;
        }
        return ((left ? 1 : 0) + (right ? 1 : 0), covered);
    }

    private Vector3? Suggestion()
    {
        if (Digging || KindleId >= 0 || Held >= 0 && Parts[Held].Placed) return null;
        var kind = Held >= 0 ? Parts[Held].Kind : Palette;
        if (Hottest is not { } fire)
            return (kind == MakeKind.Coal || kind == null && Selected < 0) && Tinder == null &&
                SpaceAt(Center, .05f) ? Center : null;
        if (kind != MakeKind.Stone && !(kind == null && Meat == null && Available(MakeKind.Stone) > 0 &&
            (Selected < 0 || Parts[Selected].Kind == MakeKind.Stone))) return null;
        if (HearthAt(fire).Covered) return null;
        for (int sign = -1; sign <= 1; sign += 2)
        {
            var spot = fire.At + Vector3.UnitX * (.13f * sign);
            if (SpaceAt(spot, .062f)) return spot;
        }
        return null;
    }

    private (Vector3 Point, Matrix4x4 View, UiLayer? Ring) guide;
    internal void DrawGuide(List<UiLayer> layers, MeatWords words)
    {
        if (pending != null)
        {
            DrawPlacement(layers, words);
            return;
        }
        if (Suggestion() is not { } point) return;
        point.Y = Floor(point.X, point.Z) + .004f;
        if (Ghost != null && Vector3.DistanceSquared(Ghost.At, point) < .0064f) return;
        var view = Scene.Camera().ViewProjection;
        if (guide.Point == point && guide.View == view && guide.Ring != null)
        {
            layers.Add(guide.Ring);
            return;
        }
        Vector2 Project(Vector3 p)
        {
            var v = Vector4.Transform(new Vector4(p, 1), view);
            return new(.5f + .5f * v.X / v.W, .5f + .5f * v.Y / v.W);
        }
        if (!MeatCookingUi.InWorkspace(Project(point))) return;
        var arcs = new UiLayer[4];
        for (int arc = 0; arc < arcs.Length; arc++)
        {
            var points = new Vector2[9];
            for (int n = 0; n < points.Length; n++)
            {
                var (sin, cos) = MathF.SinCos((arc + .12f + .095f * n) * MathF.PI / 2);
                points[n] = Project(point + new Vector3(cos, 0, sin) * .058f);
            }
            arcs[arc] = words.Shine(points, false, .85f, 4);
        }
        var ring = UiLayer.Compose(arcs);
        guide = (point, view, ring);
        layers.Add(ring);
    }

    internal string CreateHint()
    {
        if (pending != null) return Landing == null
            ? "置けません　枠の中をタップするか回転"
            : "緑は焼く部分　タップで位置を調整";
        if (KindleId >= 0) return FireHint(true)!;
        if (Digging) return "土をなぞって掘る　掘った土は右の「土」から";
        if (MovingPart)
        {
            if (HeldPart.Wrap) return "離して葉を開く";
            if (Snap && HeldPart.Kind == MakeKind.Leaf && Meat is { } cut && !FitsLeaf(cut) && Ghost == null)
                return "包むには肉を小さく切り分けよう";
            if (Ghost is not { } ghost) return "枠の中へ移動　枠の外で離すとキャンセル";
            if (ghost.Wrap) return "離して肉を葉で包む";
            if (ghost.Bottom > Center.Y + .025f) return "離して上に重ねる";
            return "ここで離して置く";
        }
        if (MissedPlacement) return "ここには置けません　枠の内側でもう一度";
        if (Palette is { } kind)
            return kind switch
            {
                MakeKind.Coal => "火を起こしたい場所をタップ",
                MakeKind.Stone => "火の両側に置く　石の上をタップで積む",
                MakeKind.Slab => "石と石の間をタップして平石を渡す",
                MakeKind.Branch => "地面をタップ　吊るし焼きには長い枝が3本",
                MakeKind.Leaf => Snap ? "肉をタップして包む　土に置いて敷く" : "葉を敷く場所をタップ　包むときは吸着 ON",
                _ => "土をかぶせたい場所をタップ"
            };
        if (Tinder != null) return "「火を起こす」を押して、左右にこする";
        if (Selected >= 0)
        {
            var part = Parts[Selected];
            if (part.Kind == MakeKind.Branch)
            {
                int sticks = Parts.Count(p => p.Kind == MakeKind.Branch && p.Placed);
                if (sticks < 3) return $"吊るし焼き　長い枝 {sticks}/3本　あと{3-sticks}本置こう";
                if (Meat == null) return "長い枝がそろった！「完了」で肉を取りに行こう";
                if (Meat.Suspension > 0) return "肉は吊るし焼き中　地面をタップで高さ調整へ";
                if (Meat.Wrap) return "吊るすには先に葉を開こう";
                if (!FitsStand(Meat)) return "吊るすには肉を小さく切り分けよう";
                if (CanHang) return "空いた地面をタップして「枝で吊るす」";
                return "肉を中央に寄せ、周りの石をどけよう";
            }
            if (part.Kind == MakeKind.Food && !part.Wrap) return part.Suspension > 0
                ? "地面をタップして吊るす高さを調整" : HalfTurn ? "縦には収まらないので、前後を入れ替えます"
                : "肉をドラッグで移動　「90°回す」で向きを調整";
            if (part.Wrap) return "葉包みを選択中　「葉を開く」で中を確認";
            if (part.Kind == MakeKind.Stone)
            {
                if (Hottest is { } fire && Available(MakeKind.Slab) > 0)
                {
                    if (HearthAt(fire) == (2, false)) return "かまどにするなら石の間に平石を渡そう";
                    if (Suggestion() != null) return "反対側にも石を置こう　重ねると高くなる";
                }
                return "石をドラッグで移動　上に石を置くと積める";
            }
            if (part.Kind == MakeKind.Slab) return Scene.Pitch < .61f
                ? "平石を動かして火との隙間を調整しよう"
                : "「横から」で平石の傾きや隙間を確認";
            if (part.Kind == MakeKind.Coal) return "火をドラッグで移動　素材に戻すと消火";
            return "ドラッグで移動　空いた地面をタップで選択解除";
        }
        if (Hottest is not { } heat) return "左の枯れ枝を枠の中にドラッグしよう";
        if (Meat == null)
        {
            var hearth = HearthAt(heat);
            if (hearth.Covered || Parts.Count(p => p.Kind == MakeKind.Branch && p.Placed) >= 3)
                return "「完了」で肉を取りに行こう　あとから再編集できます";
            if (hearth.Sides == 2 && Available(MakeKind.Slab) > 0) return "石の間に平石を渡すか「完了」で肉を取りに行こう";
            return "火の両側に石を置くか「完了」で肉を取りに行こう";
        }
        if (Meat.Suspension > 0) return "肉の高さを変えて火加減を調整";
        if (CanHang) return "「枝で吊るす」で肉を火から離す";
        return FireHint(true) ?? "素材をタップで選択　ドラッグで移動";
    }
}
