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
        Action finish, Action<CookingChoice> apply, Action place, Action roast)
    {
        if (yard.PlansOpen || yard.Learning)
        {
            yard.PlanControls(controls, view);
            return;
        }
        bool soil = yard.Available(MakeKind.Soil) > 0;
        var mask = yard.Tools();
        bool Show(EditTool tool) => (mask & tool) != 0;
        bool meter = Show(EditTool.Menu);
        bool tools = meter && yard.Details;
        bool simple = meter && !tools;
        bool edit = yard.Editable != null;
        if (meter)
            controls.Add(new(new(ControlKind.MakeDetails,-1,view,yard.Selected),
                tools ? "閉じる" : edit ? "微調整" : "その他", new(Margin,927,Rail,128),
                yard.ToggleDetails, tools ? ControlStyle.Main : ControlStyle.Button));
        if (Show(EditTool.Heat))
        {
            controls.Add(new(new(ControlKind.MakeThermal,-1,view,-1),
                yard.ThermalView switch { 0 => "熱を見る", 1 => "放射へ", _ => "熱を隠す" },
                RightSlot(3),yard.ToggleThermal,
                yard.ThermalView == 0 ? ControlStyle.Button : ControlStyle.Main));
            if (Show(EditTool.Height))
                controls.Add(new(new(ControlKind.MakeHeight,-1,view,-1),$"高さ {yard.HeightCm}cm",
                    RightSlot(1),yard.ChangeHeight,ControlStyle.Option));
        }
        if (Show(EditTool.Snap))
            controls.Add(new(new(ControlKind.MakeSnap, yard.PlacingGrain, view, -1),
                yard.Snap ? "吸着入" : "吸着切", tools ? RightSlot(4) : new(Margin,927,Rail,128), yard.ToggleSnap,
                yard.Snap ? ControlStyle.Option : ControlStyle.Button));
        if (Show(EditTool.Confirm))
        {
            int grain = yard.PlacingGrain;
            controls.Add(new(new(ControlKind.MakeDone, grain, view, -1), "キャンセル",
                new(Margin, 20, Rail, 128), finish));
            controls.Add(new(new(ControlKind.MakePlace, grain, view, -1), yard.TripodPlan ? "枝に吊るす" : "ここに置く",
                RightSlot(0), place, ControlStyle.Main, yard.Landing == null ? "置けません" : null));
            controls.Add(new(new(ControlKind.MakeTurn, grain, view, -1), "90°回す",
                RightSlot(1), yard.RotatePlacement));
            if (Show(EditTool.Layer) && yard.Landing is { } landing && yard.PlacementLayer() is { } other)
                controls.Add(new(new(ControlKind.MakeLayer,grain,view,-1),
                    other.At.Y < landing.At.Y ? "下に入れる" : "上に置く",RightSlot(2),yard.SwitchPlacementLayer));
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
        if (Show(EditTool.Materials))
        {
            for (int i = 0; i < Materials.Length; i++)
                Material(Materials[i], new(Margin, 172 + 151 * i, Rail, 128));
            if (soil) Material(MakeKind.Soil, meter ? new(354,777,240,128) : RightSlot(3));
            if (Show(EditTool.Plans))
                controls.Add(new(new(ControlKind.MakePlan, -1, view, -1), "保存・見本",
                    new(354,927,Rail,128), yard.OpenPlans, ControlStyle.Option));
        }

        if (Show(EditTool.Ball | EditTool.Precision)) yard.AdjustControls(controls,view,mask);
        if (Show(EditTool.Layer) && yard.Selected >= 0 && yard.Parts[yard.Selected] is { } current &&
            yard.OtherLayer(current) is { } next)
            controls.Add(new(new(ControlKind.MakeLayer,-1,view,current.Id,Part:current.Id),
                next.At.Y < current.At.Y ? "下に入れる" : "上に移す",RightSlot(2),yard.SwitchLayer,ControlStyle.Main));
        foreach (var choice in MeatCookingFlow.Yard(yard, side, workshop:true))
        {
#if !WEB
            if (simple && (choice.Action == CookingAction.Clear ||
                edit && choice.Action is CookingAction.Rotate or CookingAction.Edge ||
                yard.Selected >= 0 && choice.Action == CookingAction.Dig)) continue;
            if (tools && (choice.Action == CookingAction.Undo || edit && choice.Action == CookingAction.Clear)) continue;
#endif
            switch (choice.Action)
            {
                case CookingAction.Bind:
                    controls.Add(new(new(ControlKind.Whole,-1,view,-1), "鹿をくくる", RightSlot(1),
                        roast, ControlStyle.Main, yard.RackBlock));
                    continue;
                case CookingAction.Assemble:
                    controls.Add(new(new(ControlKind.MakeRack,-1,view,-1), "竿を組む", RightSlot(1),
                        yard.ToggleRack, ControlStyle.Option));
                    continue;
                case CookingAction.Dismantle:
                    controls.Add(new(new(ControlKind.MakeRack,-1,view,-1), "竿を解く", RightSlot(2),yard.ToggleRack));
                    continue;
                case CookingAction.Edge:
                    var slab = yard.Parts[choice.Part];
                    controls.Add(new(new(ControlKind.MakeEdge,-1,view,-1,Part:slab.Id),
                        slab.Upright ? "寝かせる" : "壁に立てる",RightSlot(2),yard.StandSlab,ControlStyle.Option));
                    continue;
            }
            var button = Button(choice, CookingSite.Yard);
            UiBounds box = choice.Action switch
            {
                CookingAction.Side or CookingAction.Overhead => new(Right, 20, Rail, 128),
                CookingAction.Return or CookingAction.Untie => RightSlot(1),
                CookingAction.Dig or CookingAction.StopDig => RightSlot(2),
                CookingAction.Undo => simple ? new(1256,927,Rail,128) : RightSlot(4),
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
            if (p.Kind == MakeKind.Slab && !p.Upright && p.Covers(fire.At))
                covered = true;
            if (p.Kind != MakeKind.Stone || Math.Abs(delta.Z) > .09f || Math.Abs(delta.X) > .16f + p.Half.X) continue;
            if (delta.X < 0) left = true;
            if (delta.X > 0) right = true;
        }
        return ((left ? 1 : 0) + (right ? 1 : 0), covered);
    }

    private bool InPit(MakePart fire) => fire.Bottom < Center.Y - .02f;
    private bool ThreeBranches => Parts.Count(p => p.Kind == MakeKind.Branch && p.Placed) >= 3;

    private Vector3? Suggestion()
    {
        if (RackBuilt || Digging || KindleId >= 0 || Held >= 0 && Parts[Held].Placed) return null;
        var kind = Held >= 0 ? Parts[Held].Kind : Palette;
        if (Hottest is not { } fire)
            return (kind == MakeKind.Coal || kind == null && Selected < 0) && Tinder == null &&
                SpaceAt(Center, .05f) ? Center : null;
        if (kind == null && (InPit(fire) || ThreeBranches)) return null;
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
        if (PlansOpen) return;
        if (ThermalView != 0 && KindleId < 0 && !MovingPart && !Digging)
        {
            DrawThermal(layers);
            return;
        }
        Vector3 point;
        if (Learning) point = LessonPoint();
        else if (Suggestion() is { } suggested)
            point = suggested with { Y = Floor(suggested.X, suggested.Z) };
        else return;
        point.Y += .004f;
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

#if !WEB
    internal string CreateHint()
    {
        if (PlansOpen || Learning) return PlansHint();
        if (pending != null && TripodPlan) return Landing == null ?
            "広場の中央をタップして吊り位置に戻す" : "火から離して固定します　「枝に吊るす」で決定";
        if (pending != null && Landing != null && Landing.Order <= Revision) return "隙間に置きます　「ここに置く」で決定";
        if (pending != null) return Landing == null
            ? "置けません　枠の中をタップするか回転"
            : "緑は焼く部分　タップで位置を調整";
        if (KindleId >= 0) return FireHint(true)!;
        if (Digging) return "土をなぞって掘る　掘った土は左下の「土」から";
        if (MovingPart)
        {
            if (HeldPart.Wrap) return "離して葉を開く";
            if (Snap && HeldPart.Kind == MakeKind.Leaf && Meat is { } cut && !FitsLeaf(cut) && Ghost == null)
                return "包むには肉を小さく切り分けよう";
            if (Ghost is not { } ghost) return "枠の中へ移動　枠の外で離すとキャンセル";
            if (ghost.Wrap) return "離して肉を葉で包む";
            if (ghost.Order <= Revision && Wild) return "離すと隙間に入る";
            if (ghost.Bottom > Center.Y + .025f) return "離して上に重ねる";
            return "ここで離して置く";
        }
        if (MissedPlacement) return "ここには置けません　枠の内側でもう一度";
        if (ThermalView != 0 && Palette == null) return ThermalHint();
        if (Editable is { } edit)
        {
            var offset = (edit.At-Center)*1000;
            if (!Details && !edit.Spatial && edit.Kind == MakeKind.Slab &&
                Parts.Exists(b => OnBed(b) && b.Order < edit.Order && b.Top < edit.Bottom-Epsilon && Overlaps(edit,b)))
                return "平石　隠れた素材の位置をもう一度タップで選択";
            if (!Details && !edit.Spatial && Covered(edit) && OtherLayer(edit) != null)
                return $"{edit.Name}　隙間に配置　上に置くなら「上に移す」";
            if (!translating && edit.Spatial)
                return $"{edit.Name}　水平 {edit.Degrees}°　上下 {edit.Elevation}°　ひねり {edit.Twist}°";
            return translating ? $"{edit.Name}　中心から X {offset.X:0} / Z {offset.Z:0} mm　矢印で移動"
                : Details ? $"{edit.Name}　{edit.Degrees}°　軸を選んで＋−で回転" : $"{edit.Name}　{edit.Degrees}°　「微調整」で軸を選択";
        }
        if (Palette is { } kind)
            return kind switch
            {
                MakeKind.Coal => "火を起こしたい場所をタップ",
                MakeKind.Stone => "火の両側に置く　石の上をタップで積む",
                MakeKind.Slab => "平石を置いて、天板にするか壁に立てよう",
                MakeKind.Branch => "地面をタップ　吊るし焼きには長い枝が3本",
                MakeKind.Leaf => Snap ? "肉をタップして包む　土に置いて敷く" : "葉を敷く場所をタップ　包むときは吸着入",
                _ => "土をかぶせたい場所をタップ"
            };
        return SiteHint();
    }
    private string SiteHint()
    {
        if (RackBuilt && Selected < 0) return RackHint();
        if (Tinder != null) return "「火を起こす」を押して、左右にこする";
        if (Hottest is { } ember && InPit(ember) && Meat is { } roast && Overlaps(roast, ember) &&
            (Selected < 0 || Selected == Soil.Id || Selected == roast.Id))
        {
            if (OnBed(Soil) && Soil.Order > roast.Order && Overlaps(Soil, roast))
                return "穴焼き　土を動かすと肉を取り出せます";
            return OnBed(Soil) ? "穴焼き　土を肉の上に移そう" : "穴焼き　左下の「土」を肉にかぶせよう";
        }
        if (Selected >= 0)
        {
            var part = Parts[Selected];
            if (part.Kind == MakeKind.Branch)
            {
                int sticks = Parts.Count(p => p.Kind == MakeKind.Branch && p.Placed);
                if (sticks < 3) return $"吊るし焼き　長い枝 {sticks}/3本　あと{3-sticks}本置こう";
                if (TripodPlan) return "小肉用の三脚　「完了」で肉を取りに行こう";
                if (Meat == null) return "空いた地面をタップ　丸焼きなら「竿を組む」";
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
            if (part.Kind == MakeKind.Slab) return part.Upright ? "火に面した壁が熱を反射　空いた地面で選択解除" : Scene.Pitch < .61f
                ? "平石を動かして火との隙間を調整しよう"
                : "「横から」で平石の傾きや隙間を確認";
            if (part.Kind == MakeKind.Coal) return "火をドラッグで移動　素材に戻すと消火";
            return "ドラッグで移動　空いた地面をタップで選択解除";
        }
        if (Details) return "「閉じる」で素材の配置に戻る";
        if (Hottest is not { } heat) return "左の枯れ枝を置こう　迷ったら「保存・見本」";
        if (Meat == null)
        {
            var hearth = HearthAt(heat);
            if (hearth.Covered) return "「完了」で岩に戻り、肉を選んで「火の上へ」";
            if (InPit(heat)) return "「完了」で小さな肉を取り、穴の火にのせよう";
            if (TripodPlan) return "「完了」→ 岩で小さな肉を選択 →「枝に吊るす」";
            if (ThreeBranches) return "丸焼きは「竿を組む」　小さな肉は「完了」で取りに行く";
            if (hearth.Sides == 2 && Available(MakeKind.Slab) > 0) return "石の間に平石を渡すか「完了」で肉を取りに行こう";
            return "火の両側に石を置くか「完了」で肉を取りに行こう";
        }
        if (Meat.Suspension > 0) return "肉の高さを変えて火加減を調整";
        if (CanHang) return "「枝で吊るす」で肉を火から離す";
        if (HearthAt(heat).Covered) return "石のかまど　焼き加減を見て「完了」で岩へ戻ろう";
        if (ThreeBranches && !FitsStand(Meat)) return "吊るすには肉を小さく切り分けよう";
        return FireHint(true) ?? "素材をタップで選択　ドラッグで移動";
    }

    private string SlotLabel(int n)
    {
        if (slots[n] is not { } plan) return occupied[n] ? "読込不可" : "空き";
        int branches = 0;
        bool slab = false;
        foreach (var step in plan.Steps)
        {
            var kind = Parts[step.Id].Kind;
            if (kind == MakeKind.Branch) branches++;
            if (kind == MakeKind.Slab) slab = true;
        }
        string type = plan.Steps.Any(FramePart) ? "丸焼き" : plan.Pit ? "穴" : slab ? "平石" : branches >= 3 ? "枝" : "素材";
        return $"{type}・{plan.Steps.Length}点";
    }

    private string StepName => NextItem is { } item ? Parts[item.Id].Kind switch
    {
        MakeKind.Coal => "枯れ枝を置く", MakeKind.Stone => item.X < 0 ? "左に石を置く" : "右に石を置く",
        MakeKind.Slab => "平石を渡す",
        MakeKind.Branch when FramePart(item) => item.X == 0 ? "竿を渡して結ぶ" : item.X < 0 ? "左の支柱を用意" : "右の支柱を用意",
        _ => "長い枝を置く"
    } : "穴を掘る";

    private string PlansHint()
    {
        if (lesson != null)
            return $"{lessonStep + 1}/{lesson.Count}　{StepName}　光る輪をタップ";
        if (planMessage != null) return planMessage;
        if (selectedSlot < 0 && selectedExample < 0)
            return "左は見本　右は自分の調理場を保存・呼び出し";
        if (overwrite) return $"保存{selectedSlot + 1}を今の調理場で上書きしますか？";
        if (Meat != null) return "配置だけ保存できます　入れ替える前に肉を岩へ戻そう";
        if (selectedExample >= 0) return selectedExample switch
        {
            0 => "石のかまど　枯れ枝の両側に石を置き、平石を渡す",
            1 => "小肉用　岩で肉を選び「枝に吊るす」で固定",
            WholeExample => WholeAvailable ? "鹿を切らずに火を起こし、胴と脚を竿にくくる" : "丸焼きは鹿を切る前に選んでください",
            _ => "穴焼き　穴の底に火を起こし、肉を入れて土をかぶせる"
        };
        if (slots[selectedSlot] is not { } plan) return occupied[selectedSlot] ?
            "この保存は読み込めません" : hasBuild ? "今の配置と穴を保存します　肉と火は含みません" : "素材を置くか、穴を掘ってから保存しよう";
        return $"保存{selectedSlot + 1}　素材{plan.Steps.Length}点{(plan.Pit ? "・穴あり" : "")}　火は起こし直します";
    }

#endif
    internal void PlanControls(List<MeatControl> controls, int view)
    {
        void Button(int key, string text, float x, float y, Action action, bool main = false, string? why = null) =>
            controls.Add(new(new(ControlKind.MakePlan, -1, view, -1, Part: key), text,
                new(x, y, 408, 128), action, main ? ControlStyle.Main : ControlStyle.Button, why));
        const int left = 24, right = 1488;
        if (Learning)
        {
            Button(1, "ガイドを終了", left, 180, ClosePlans);
            Button(2, StepName, right, 180, NextStep, true);
            return;
        }
        if (selectedExample < 0 && selectedSlot < 0)
        {
            Button(3, "閉じる", left, 180, ClosePlans);
            for (int i = 0; i < Examples.Length; i++)
            {
                int n = i, y = 346 + i * 167;
                Button(10+i, Examples[i], left, y, () => SelectPlan(n, true), true);
                if (i < slots.Length) Button(20+i, $"保存{i+1}　{SlotLabel(i)}", right, y, () => SelectPlan(n, false));
            }
            return;
        }
        Button(4, "一覧に戻る", left, 180, OpenPlans);
        string? blocked = PlanRestriction;
        if (selectedExample >= 0)
        {
            Button(5, "見本を使う", right, 360, () => UsePlan(Example(selectedExample), false), true, blocked);
            Button(6, "一緒に作る", right, 538, () => UsePlan(Example(selectedExample), true), false, blocked);
        }
        else if (overwrite)
            Button(7, "上書きする", right, 360, RequestSave, true);
        else
        {
            if (slots[selectedSlot] is { } plan)
                Button(8, "呼び出す", right, 360, () => UsePlan(plan, false), true, blocked);
            Button(9, occupied[selectedSlot] ? "上書き保存" : "ここに保存", right, 538,
                RequestSave,
                !occupied[selectedSlot], hasBuild ? null : "配置が空です");
        }
    }
}
