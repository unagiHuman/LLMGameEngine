using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    private enum Adjust { Mode, Step, Minus, Plus, Absolute, Left, Right, Up, Down, Axis, Reset }
    private static readonly string[] AxisNames = ["水平","上下","ひねり"];
    private int AxisDegrees(MakePart part) => rotationAxis switch { 1 => part.Elevation, 2 => part.Twist, _ => part.Degrees };
#if !WEB
    private int rotationAxis;
    private int turnStep = 15, moveStep = 10;
    private bool translating;
    internal bool Details { get; private set; }
    internal void ToggleDetails()
    {
        Details = !Details;
        translating = false;
    }
    internal MakePart? Editable => Creating && !Dragging && KindleId < 0 && !RackLoaded &&
        Selected >= 0 && Parts[Selected] is { Placed:true, Wrap:false, Lashed:false, InFire:false, OnPlate:false,
            Kind: MakeKind.Branch or MakeKind.Slab or MakeKind.Stone or MakeKind.Leaf or MakeKind.Coal } part &&
        (part.Kind != MakeKind.Coal || part.Dry) ? part : null;

#endif
    internal void AdjustControls(List<MeatControl> controls, int view, EditTool tools)
    {
        if (Editable is not { } part) return;
#if !WEB
        if ((tools & EditTool.Precision) == 0)
        {
            controls.Add(new(new(ControlKind.MakeAdjust,(int)Adjust.Plus,view,part.Id,Part:part.Id),
                $"{AxisNames[rotationAxis]} ＋{turnStep}°",new(1586,927,310,128),() => AdjustPart(Adjust.Plus)));
            return;
        }
#endif
        void Add(Adjust command, string text, int x, int width, ControlStyle style = ControlStyle.Button)
        {
            var kind = command == Adjust.Absolute ? ControlKind.MakeDial : ControlKind.MakeAdjust;
            var id = new ControlId(kind, (int)command, view, part.Id, Part:part.Id);
            controls.Add(new(id,text,new UiBounds(x,927,width,128),() => AdjustPart(command),style));
        }
#if WEB
        if ((tools & EditTool.Precision) == 0)
        {
            controls.Add(new(new(ControlKind.MakeBall,turnStep,view,part.Id,Part:part.Id),
                $"{part.Pose}",new(1591,613,300,300),() => {}));
            Add(Adjust.Step,$"{turnStep}°刻み",1586,310,ControlStyle.Option);
            return;
        }
#endif
        Add(Adjust.Mode, translating ? "回転へ" : "移動へ", 354, 172, ControlStyle.Main);
        Add(Adjust.Step, translating ? $"{moveStep}mm刻み" : $"{turnStep}°刻み", 538, translating ? 260 : 198, ControlStyle.Option);
        if (translating)
        {
            Add(Adjust.Left,"←",810,180);
            Add(Adjust.Right,"→",1002,180);
            Add(Adjust.Up,"↑",1194,180);
            Add(Adjust.Down,"↓",1386,180);
        }
        else
        {
            Add(Adjust.Axis,AxisNames[rotationAxis]+" ↻",748,192,ControlStyle.Main);
            Add(Adjust.Minus,"−",952,124);
            int angle = AxisDegrees(part);
#if WEB
            Add(Adjust.Absolute,$"{angle}",1088,342);
            if ((tools & EditTool.Ball) != 0)
                controls.Add(new(new(ControlKind.MakeBall,turnStep,view,part.Id,Part:part.Id),
                    $"{part.Pose}",new(1262,607,300,300),() => {}));
#else
            Add(Adjust.Absolute,$"{angle}° → 0°",1088,342);
#endif
            Add(Adjust.Plus,"＋",1442,124);
            controls.Add(new(new(ControlKind.MakeAdjust,(int)Adjust.Reset,view,part.Id,Part:part.Id),
                "角度リセット",new(1292,466,270,120),() => AdjustPart(Adjust.Reset)));
        }
    }

#if WEB
    internal void SetBall(int pose, bool continuation)
    {
        if (Editable is not { } part || translating) return;
        if (pose == part.Pose) { MissedPlacement = false; return; }
        TransformPart(part,pose%360,default,pose/360%360,pose/129600,ball:true,continuation:continuation);
    }
    internal void SetDial(int value) => AdjustPart(Adjust.Absolute, value);
#else
    private static int ResolveAdjustment(int command, int move, int step, int degrees, int value) =>
        (Adjust)command switch
        {
            Adjust.Axis => (degrees+1)%3,
            Adjust.Mode => 1-move,
            Adjust.Step => move != 0 ? step switch { 10 => 5, 5 => 1, _ => 10 }
                : step switch { 15 => 5, 5 => 1, 1 => 45, _ => 15 },
            Adjust.Minus => (degrees+360-step)%360,
            Adjust.Plus => (degrees+step)%360,
            Adjust.Absolute => value,
            Adjust.Left or Adjust.Up => -step,
            _ => step
        };

    private void AdjustPart(Adjust command, int value = 0)
    {
        if (Editable is not { } part) return;
        if (command == Adjust.Reset)
        {
            rotationAxis = 0;
            if (part.Pose != 0) TransformPart(part,0,default,0,0);
            return;
        }
        int angle = AxisDegrees(part);
        int result = ResolveAdjustment((int)command, translating ? 1 : 0, translating ? moveStep : turnStep,
            command == Adjust.Axis ? rotationAxis : angle, value);
        if (command == Adjust.Axis) { rotationAxis = result; return; }
        if (command == Adjust.Mode) { translating = result != 0; return; }
        if (command == Adjust.Step)
        {
            if (translating) moveStep = result; else turnStep = result;
            return;
        }
        if (command is Adjust.Left or Adjust.Right or Adjust.Up or Adjust.Down)
            ShiftPart(part,command,result);
        else if (result != angle && result is >= 0 and < 360)
            TransformPart(part, rotationAxis == 0 ? result : part.Degrees, default,
                rotationAxis == 1 ? result : part.Elevation, rotationAxis == 2 ? result : part.Twist);
    }

#endif
    private void ShiftPart(MakePart part, Adjust command, int millimeters)
    {
        var (sin,cos) = MathF.SinCos(Scene.Yaw);
        var axis = command is Adjust.Left or Adjust.Right ? new Vector3(cos,0,-sin) : new Vector3(sin,0,cos);
        TransformPart(part,part.Degrees,axis*(millimeters*.001f));
    }

    // Edit in place. Re-seating as the newest part would put a support on top
    // of its own roof. Check the original stack before committing a single undo.
    private bool TransformPart(MakePart part, int degrees, Vector3 shift, int? elevation = null, int? twist = null, bool ball = false, bool continuation = false)
    {
        var trial = part.Copy();
        trial.Orient(degrees,elevation ?? part.Elevation,twist ?? part.Twist);
        trial.At += shift;
        var e = trial.Extent;
        var d = trial.At-Center;
        if (Math.Abs(d.X)+e.X > RadiusX+.00001f || Math.Abs(d.Z)+e.Z > RadiusZ+.00001f)
        { miss = PlacementMiss.Boundary; return false; }
        var stack = new List<MakePart>();
        bool under = Wild && Covered(part) && OtherLayer(part) != null;
        foreach (var source in Parts.Where(OnBed).OrderBy(p=>p.Order))
        {
            var p = source == part ? trial : source.Copy();
            Rest(p,stack);
            if (under && source.Order > part.Order && p.At.Y > source.At.Y+Epsilon)
            { miss = PlacementMiss.Roof; return false; }
            if (p.Top > Center.Y + (p.Kind == MakeKind.Stone ? .282f : .36f))
            { miss = PlacementMiss.Height; return false; }
            if (p == trial && Meat is { Suspension: > 0 } hanging && InStand(p,hanging) &&
                (p.Kind != MakeKind.Coal || p.Top > hanging.Bottom))
            { miss = PlacementMiss.Hanging; return false; }
            stack.Add(p);
        }
        Scene.CookOn(true);
#if WEB
        if (!ball || !GroupTurn(part.Id,continuation)) Remember();
#else
        Remember();
#endif
        Parts[part.Id] = trial;
        Changed();
        Selected = part.Id;
        return true;
    }
}
