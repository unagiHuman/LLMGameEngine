using System.Runtime.InteropServices;
using Engine.Rendering;

namespace MeatVolumePrototype;

[Flags] internal enum OvenFact
{
    Covered=1, Highlight=2, Dug=4, Vacant=8, Wrapped=16, OnLeaf=32, Opened=64,
    Hot=128, Ready=256, Cleared=512, Lined=1024, HoldingStone=2048, HasStone=4096,
    CoalA=8192, CoalB=16384, Blocked=32768
}
[Flags] internal enum TimerFact
{
    Sample=1, Shaft=2, Rack=4, Fire=8, Brief=16, Hot=32, Head=64, Wrap=128, Hanging=256, Inside=512
}
internal enum CookCaption { Hearth, Yard, Readout, Oven, Notice, Stop }

[Flags] internal enum OverlayFact
{
    Ending=1, Creating=2, WildFood=4, Deer=8, MovingCamera=16, InFrame=32, Kindling=64,
    MovingFood=128, Loaded=256, Selected=512, Offered=1024, Busy=2048, Pole=4096, Hot=8192, Auto=16384
}
internal enum RackAdvice { None, Kindle, Binding, Rack, Turning }
internal enum TimerView { Hidden, Hearth, Yard }

internal static unsafe class WebCookingHud
{
    [DllImport("__Internal", EntryPoint="web_cook_timers")]
    internal static extern TimerView Timers(OverlayFact facts);
    [DllImport("__Internal", EntryPoint="web_cook_advice")]
    internal static extern RackAdvice Advice(OverlayFact facts);
    [DllImport("__Internal", EntryPoint="web_cook_box")]
    private static extern void Box(CookingAction action, CookingSite site, int mode, int row, int* output);
    [DllImport("__Internal", EntryPoint="web_cook_oven")]
    private static extern int Oven(OvenFact facts, float width);
    [DllImport("__Internal", EntryPoint="web_cook_visible")]
    internal static extern int Visible(float ratio, int shaft, int previous);
    [DllImport("__Internal", EntryPoint="web_cook_priority")]
    internal static extern float Priority(int bits, float left);
    [DllImport("__Internal", EntryPoint="web_cook_caption")]
    private static extern int Caption(CookCaption op, int flags, int bits, int n, float a, float b, float c,
        char* text, int capacity);

    // Immutable rectangles only. Never cache the chosen part, callback or availability.
    private static readonly Dictionary<(CookingAction, CookingSite, int, int), UiBounds> boxes = [];
    internal static UiBounds Bounds(CookingAction action, CookingSite site, int mode, int row=-1)
    {
        var key = (action,site,mode,row);
        if (boxes.TryGetValue(key, out var saved)) return saved;
        int* r = stackalloc int[4];
        Box(action,site,mode,row,r);
        return boxes[key] = new(r[0],r[1],r[2],r[3]);
    }

    internal static CookingChoice[] Choices(MeatEarthOven oven)
    {
        int pair = Oven(oven.Facts, oven.Size.X);
        var first = (CookingAction)(pair & 255);
        if (first == CookingAction.None) return [];
        var second = (CookingAction)((pair >> 8) & 255);
        if (second == CookingAction.None) return [new(first)];
        return [new(first, Grain:oven.Grain, TooWide:(pair & 65536)!=0), new(second, Grain:oven.Grain)];
    }

    internal readonly record struct Label(string State, string Time, int Mood);
    private static readonly Label[] last = new Label[(int)CookCaption.Stop+1];
    private static string Copy(ReadOnlySpan<char> span, string? prior) =>
        span.IsEmpty ? "" : prior != null && span.SequenceEqual(prior) ? prior : new string(span);

    // Low byte: state length, second byte: time length, third byte: mood.
    internal static Label Read(CookCaption op, TimerFact flags=0, int bits=0, int n=0,
        float a=0, float b=0, float c=0) => Decode(op,(int)flags,bits,n,a,b,c);

    internal static string OvenText(OvenFact facts, float first, float second) =>
        Decode(CookCaption.Oven,(int)facts,0,0,first,second,0).State;

    private static Label Decode(CookCaption op, int flags, int bits, int n, float a, float b, float c)
    {
        const int capacity=128;
        char* text=stackalloc char[capacity];
        int result=Caption(op,flags,bits,n,a,b,c,text,capacity);
        int length=result & 255, size=(result >> 8) & 255;
        if (result < 0 || length+size > capacity) throw new InvalidOperationException("Invalid cooking label");
        ref var old=ref last[(int)op];
        return old=new(Copy(new(text,length),old.State),Copy(new(text+length,size),old.Time),result >> 16);
    }
}

internal readonly partial record struct MeatCookingUi
{
    private int Mode => (Finger ? 1 : 0) | (Thumb ? 2 : 0);
    internal UiBounds Plate(int row, bool bench) =>
        WebCookingHud.Bounds(CookingAction.None,CookingSite.Hearth,Mode | (bench ? 4 : 0),row);
    private static readonly string[] keys = Enum.GetValues<CookingAction>().Select(action => "@" + action).ToArray();
    internal CookingButton Button(CookingChoice choice, CookingSite site)
    {
        // Convert the command to its existing input identity for release validation.
        var kind = choice.Action switch
        {
            CookingAction.Kindle => ControlKind.MakeKindle,
            CookingAction.StopKindle => ControlKind.MakeKindle,
            CookingAction.Visit or CookingAction.Clearing => ControlKind.MakeView,
            CookingAction.Side => ControlKind.MakeSide,
            CookingAction.Overhead => ControlKind.MakeSide,
            CookingAction.Open => ControlKind.MakeOpen,
            CookingAction.Peek => ControlKind.MakePeek,
            CookingAction.Rotate => ControlKind.MakeTurn,
            CookingAction.Replace => ControlKind.MakeBack,
            CookingAction.Return => ControlKind.MakeBack,
            CookingAction.Dig => ControlKind.MakeDig,
            CookingAction.StopDig => ControlKind.MakeDig,
            CookingAction.Hang => ControlKind.MakeHang,
            CookingAction.Raise => ControlKind.MakeHang,
            CookingAction.Lower => ControlKind.MakeHang,
            CookingAction.Untie => ControlKind.MakeUntie,
            CookingAction.Undo => ControlKind.MakeUndo,
            CookingAction.Clear => ControlKind.MakeClear,
            CookingAction.Uncover => ControlKind.EarthUncover,
            CookingAction.StopUncover => ControlKind.EarthUncover,
            CookingAction.DigPit => ControlKind.EarthDig,
            CookingAction.StopDigPit => ControlKind.EarthDig,
            CookingAction.ReturnWrap => ControlKind.EarthBack,
            CookingAction.ReturnLeaf => ControlKind.EarthBack,
            CookingAction.TurnLeaf => ControlKind.EarthTurn,
            CookingAction.ToRock => ControlKind.EarthBack,
            CookingAction.Spin => ControlKind.Spin,
            CookingAction.StopSpin => ControlKind.Stop,
            CookingAction.Fast => ControlKind.Fast,
            CookingAction.Normal => ControlKind.Normal,
            _ => throw new ArgumentOutOfRangeException(nameof(choice))
        };
        return new(kind,keys[(int)choice.Action],WebCookingHud.Bounds(choice.Action,site,Mode),
            choice.TooWide ? "@TooWide" : null);
    }
}

internal sealed partial class MeatEarthOven
{
    internal OvenFact Facts =>
        (Covered ? OvenFact.Covered : 0) | (Highlight ? OvenFact.Highlight : 0) |
        (Dug ? OvenFact.Dug : 0) | (Vacant ? OvenFact.Vacant : 0) | (Wrapped ? OvenFact.Wrapped : 0) |
        (OnLeaf ? OvenFact.OnLeaf : 0) | (Opened ? OvenFact.Opened : 0) | (Hot ? OvenFact.Hot : 0) |
        (Ready ? OvenFact.Ready : 0) | (cleared ? OvenFact.Cleared : 0) | (Lined ? OvenFact.Lined : 0) |
        (hand == Hand.Stone ? OvenFact.HoldingStone : 0) | (HasStone ? OvenFact.HasStone : 0) |
        (places[0] == Place.Coals ? OvenFact.CoalA : 0) | (places[1] == Place.Coals ? OvenFact.CoalB : 0);

    internal string Caption(bool blocked) => WebCookingHud.OvenText(
        Facts | (blocked ? OvenFact.Blocked : 0),heat[0],heat[1]);
}
