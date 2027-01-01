using Engine.Rendering;

namespace MeatVolumePrototype;

// A layout has no reference to the simulation, sound or command handlers.
// The same rectangles are used to paint the buttons and to accept a press.
internal readonly record struct CookingButton(ControlKind Kind, string Text, UiBounds At, string? Reason = null);
internal readonly partial record struct MeatCookingUi(bool Finger, bool Thumb)
{
#if !WEB
    private UiBounds Tool => Finger ? new(1616, 730, 280, 126) : new(1624, 792, 272, 92);
    private UiBounds Back => Thumb ? new(864, 24, 308, 128) : new(1070, 42, 292, 94);
    private UiBounds View => Thumb ? new(1196, 24, 288, 128) : new(1376, 42, 114, 94);
    private UiBounds Hang => Finger ? new(24, 332, 308, 126) : new(48, 318, 272, 92);
    private UiBounds Pit(int row) => Finger ? new(24, 338 + row * 152, 300, 128) : new(48, 326 + row * 118, 260, 94);

    private UiBounds Speed(CookingSite site) => site switch
    {
        CookingSite.Yard => Finger ? new(1616, 580, 280, 126) : new(1624, 676, 272, 92),
        CookingSite.Pit => Finger ? new(24, 490, 300, 128) : new(48, 444, 260, 94),
        _ => Thumb ? new(1610, 908, 270, 128) : new(1590, 664, 260, 92)
    };

    internal CookingButton Button(CookingChoice choice, CookingSite site) => choice.Action switch
    {
        CookingAction.Kindle => new(ControlKind.MakeKindle, "火を起こす", Finger ? new(24, 632, 308, 126) : new(48, 550, 272, 92)),
        CookingAction.StopKindle => new(ControlKind.MakeKindle, "やめる", Tool),
        CookingAction.Visit or CookingAction.Clearing => new(ControlKind.MakeView, choice.Action == CookingAction.Clearing ? "調理場を作る" : "作る場所へ", Thumb ? new(548, 24, 292, 128) : new(796, 42, 254, 94)),
        CookingAction.Side => new(ControlKind.MakeSide, "横から", View),
        CookingAction.Overhead => new(ControlKind.MakeSide, "上から", View),
        CookingAction.Open => new(ControlKind.MakeOpen, "葉を開く", Tool),
        CookingAction.Peek => new(ControlKind.MakePeek, "のぞく", Tool),
        CookingAction.Rotate => new(ControlKind.MakeTurn, "向きを変える", Tool),
        CookingAction.Replace => new(ControlKind.MakeBack, "取りかえる", Back),
        CookingAction.Return => new(ControlKind.MakeBack, "戻す", Back),
        CookingAction.Dig => new(ControlKind.MakeDig, "掘る", Tool),
        CookingAction.StopDig => new(ControlKind.MakeDig, "やめる", Tool),
        CookingAction.Hang => new(ControlKind.MakeHang, "枝で吊るす", Hang),
        CookingAction.Raise => new(ControlKind.MakeHang, "高くする", Hang),
        CookingAction.Lower => new(ControlKind.MakeHang, "低くする", Hang),
        CookingAction.Untie => new(ControlKind.MakeUntie, "下ろす", Finger ? new(24, 482, 308, 126) : new(48, 434, 272, 92)),
        CookingAction.Undo => new(ControlKind.MakeUndo, "ひとつ戻す", Back),
        CookingAction.Clear => new(ControlKind.MakeClear, "ぜんぶ片づける", Finger ? new(1588, 902, 308, 126) : new(1624, 926, 272, 92)),
        CookingAction.Uncover => new(ControlKind.EarthUncover, "掘り出す", Pit(0)),
        CookingAction.StopUncover => new(ControlKind.EarthUncover, "やめる", Pit(0)),
        CookingAction.DigPit => new(ControlKind.EarthDig, "穴を掘る", Pit(0)),
        CookingAction.StopDigPit => new(ControlKind.EarthDig, "やめる", Pit(0)),
        CookingAction.ReturnWrap => new(ControlKind.EarthBack, "包みを戻す", Pit(0)),
        CookingAction.ReturnLeaf => new(ControlKind.EarthBack, "葉を戻す", Pit(0)),
        CookingAction.TurnLeaf => new(ControlKind.EarthTurn, "向きを変える", Pit(0), choice.TooWide ? "穴から出る大きさ" : null),
        CookingAction.ToRock => new(ControlKind.EarthBack, "岩に戻す", Pit(1)),
        CookingAction.Spin => new(ControlKind.Spin, "回し続ける", Thumb ? new(1610, 756, 270, 128) : new(1590, 540, 260, 92)),
        CookingAction.StopSpin => new(ControlKind.Stop, "止める", Thumb ? new(1610, 756, 270, 128) : new(1590, 540, 260, 92)),
        CookingAction.Fast => new(ControlKind.Fast, "早送り", Speed(site)),
        CookingAction.Normal => new(ControlKind.Normal, "通常速度", Speed(site)),
        _ => throw new ArgumentOutOfRangeException(nameof(choice))
    };

    internal UiBounds Plate(int row, bool bench) => Thumb
        ? new(1540, row == 0 && bench ? 250 : 624 + row * 152, 356, 128)
        : new(1500, row == 0 && bench ? 280 : 648 + row * 122, 330, row == 2 ? 92 : 104);
#endif
}

// A read-only sample for the label. The thresholds for "ready" and "over"
// come from the same gauge as the other cooking methods.
internal readonly record struct CookingReadout(int Suspension, bool Wrapped, bool Inside,
    float Heat, float Wet, float Enclosed, float Core, float Brown, bool Unlit)
{
#if WEB
    internal string Text => WebCookingHud.Read(CookCaption.Readout,
        (Wrapped ? TimerFact.Wrap : 0) | (Inside ? TimerFact.Inside : 0) | (!Unlit ? TimerFact.Fire : 0),
        MeatGauge.Read(Core, brown: Brown).Bits, Suspension, Heat, Wet, Enclosed).State;
#else
    private string Method => Suspension > 0 ? (Suspension == 1 ? "吊るし・低　" : "吊るし・高　") :
        Wrapped ? "葉包み　" : Inside ? "囲いの中　" : "";
    private string Fire => Heat < .035f ? Unlit ? "火なし" : "火が遠い" : Wet > .4f ? "蒸し焼き" :
        Enclosed > .47f ? "熱がこもる" : Heat > .7f ? "強火" : "弱火";
    private string Status
    {
        get
        {
            var reading = MeatGauge.Read(Core, brown: Brown);
            return reading.Scorched ? "焦げ" : !reading.Warming ? "生" :
                !reading.Ready ? "火が通りかけ" : !reading.Over ? "そろそろ" : "よく火が通った";
        }
    }
    internal string Text => string.Concat(Method, Fire, "　", Status);
#endif
}
