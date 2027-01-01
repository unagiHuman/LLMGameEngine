using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    private enum Adjust { Mode, Step, Minus, Plus, Absolute, Left, Right, Up, Down }
    private int turnStep = 15, moveStep = 10;
    private bool translating;
    internal MakePart? Editable => Creating && !Dragging && KindleId < 0 && !RackLoaded &&
        Selected >= 0 && Parts[Selected] is { Placed:true, Wrap:false, Lashed:false, InFire:false, OnPlate:false,
            Kind: MakeKind.Branch or MakeKind.Slab or MakeKind.Stone or MakeKind.Leaf or MakeKind.Coal } part &&
        (part.Kind != MakeKind.Coal || part.Dry) ? part : null;

    internal void AdjustControls(List<MeatControl> controls, int view)
    {
        if (Editable is not { } part) return;
        void Add(Adjust command, string text, int x, int width, ControlStyle style = ControlStyle.Button)
        {
            var kind = command == Adjust.Absolute ? ControlKind.MakeDial : ControlKind.MakeAdjust;
            var id = new ControlId(kind, (int)command, view, part.Id, Part:part.Id);
            controls.Add(new(id,text,new UiBounds(x,927,width,128),() => AdjustPart(command),style));
        }
        Add(Adjust.Mode, translating ? "回転へ" : "移動へ", 354, 204, ControlStyle.Main);
        Add(Adjust.Step, translating ? $"{moveStep}mm刻み" : $"{turnStep}°刻み", 570, 228, ControlStyle.Option);
        if (translating)
        {
            Add(Adjust.Left,"←",810,180);
            Add(Adjust.Right,"→",1002,180);
            Add(Adjust.Up,"↑",1194,180);
            Add(Adjust.Down,"↓",1386,180);
        }
        else
        {
            Add(Adjust.Minus,$"−{turnStep}°",810,168);
#if WEB
            Add(Adjust.Absolute,$"{part.Degrees}",990,396);
#else
            Add(Adjust.Absolute,$"{part.Degrees}° → 0°",990,396);
#endif
            Add(Adjust.Plus,$"＋{turnStep}°",1398,168);
        }
    }

#if WEB
    [System.Runtime.InteropServices.DllImport("__Internal", EntryPoint = "web_adjust")]
    private static extern int ResolveAdjustment(int command, int move, int step, int degrees, int value);
    internal void SetDial(int value) => AdjustPart(Adjust.Absolute, value);
#else
    private static int ResolveAdjustment(int command, int move, int step, int degrees, int value) =>
        (Adjust)command switch
        {
            Adjust.Mode => 1-move,
            Adjust.Step => move != 0 ? step switch { 10 => 5, 5 => 1, _ => 10 }
                : step switch { 15 => 5, 5 => 1, 1 => 45, _ => 15 },
            Adjust.Minus => (degrees+360-step)%360,
            Adjust.Plus => (degrees+step)%360,
            Adjust.Absolute => value,
            Adjust.Left or Adjust.Up => -step,
            _ => step
        };
#endif

    private void AdjustPart(Adjust command, int value = 0)
    {
        if (Editable is not { } part) return;
        int result = ResolveAdjustment((int)command, translating ? 1 : 0, translating ? moveStep : turnStep, part.Degrees, value);
        if (command == Adjust.Mode) { translating = result != 0; return; }
        if (command == Adjust.Step)
        {
            if (translating) moveStep = result; else turnStep = result;
            return;
        }
        if (command is Adjust.Left or Adjust.Right or Adjust.Up or Adjust.Down)
        {
            var (sin,cos) = MathF.SinCos(Scene.Yaw);
            var axis = command is Adjust.Left or Adjust.Right ? new Vector3(cos,0,-sin) : new Vector3(sin,0,cos);
            TransformPart(part,part.Degrees,axis*(result*.001f));
        }
        else if (result != part.Degrees && result is >= 0 and < 360) TransformPart(part,result,default);
    }

    // Edit in place. Re-seating as the newest part would put a support on top
    // of its own roof. Check the original stack before committing a single undo.
    private void TransformPart(MakePart part, int degrees, Vector3 shift)
    {
        var trial = part.Copy();
        trial.Orient(degrees);
        trial.At += shift;
        var e = trial.Extent;
        var d = trial.At-Center;
        if (Math.Abs(d.X)+e.X > RadiusX+.00001f || Math.Abs(d.Z)+e.Z > RadiusZ+.00001f)
        { MissedPlacement = true; return; }
        var stack = new List<MakePart>();
        foreach (var source in Parts.Where(OnBed).OrderBy(p=>p.Order))
        {
            var p = source == part ? trial : source.Copy();
            Rest(p,stack);
            if (p.Top > Center.Y + (p.Kind == MakeKind.Stone ? .282f : .36f) ||
                p == trial && Meat is { Suspension: > 0 } hanging && InStand(p,hanging) &&
                (p.Kind != MakeKind.Coal || p.Top > hanging.Bottom))
            { MissedPlacement = true; return; }
            stack.Add(p);
        }
        Scene.CookOn(true);
        Remember();
        Parts[part.Id] = trial;
        Changed();
        Selected = part.Id;
    }
}
