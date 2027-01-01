using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
#if !WEB
    internal int ThermalView { get; private set; }
    private static readonly int[] Heights = [6, 12, 20, 30, -4, 2];
    private int heightIndex;
    internal int HeightCm => Heights[heightIndex];
#endif
    private Vector3 probeOffset;
    private Vector3 Probe => Center + probeOffset + Vector3.UnitY * (.01f * HeightCm);
    private readonly List<HeatPath> meterPaths = [];
    private (int Mode, int Revision, Matrix4x4 Camera, Vector3 Point, UiLayer? Map) meter;
    private float mapAge;

    internal void ToggleThermal()
    {
        if (ThermalView == 0 && Hottest is { } fire)
            probeOffset = (fire.At - Center) with { Y = 0 };
#if WEB
        Edit(EditorEvent.Thermal);
#else
        ThermalView = (ThermalView + 1) % 3;
#endif
    }
#if !WEB
    internal void ChangeHeight() => heightIndex = (heightIndex + 1) % Heights.Length;
#endif
    private void ProbeAt(Vector2 at)
    {
        var offset = Level(at,Probe.Y) - Center;
        probeOffset = new(Math.Clamp(offset.X,-RadiusX,RadiusX),0,Math.Clamp(offset.Z,-RadiusZ,RadiusZ));
    }

    private (float Direct, float Reflected) Reading(Vector3 point)
    {
        meterPaths.Clear();
        Paths(point,default,meterPaths,out _);
        float direct = 0, reflected = 0;
        foreach (var link in meterPaths)
        {
            if (link.Source.Kind != MakeKind.Coal) continue;
            if (link.Reflector == null) direct += link.Power;
            else reflected += link.Power;
        }
        return (direct,reflected);
    }

#if !WEB
    private string ThermalHint()
    {
        if (ThermalView == 2)
        {
            var (direct,bounce) = Reading(Probe);
            return $"放射　直達 {direct*Radiance:0}　反射 {bounce*Radiance:0} W/m²";
        }
        if (Selected >= 0 && Parts[Selected] is { Kind: MakeKind.Stone or MakeKind.Slab } p)
            return $"{p.Name} {20+260*p.Heat:0}℃　熱容量 {Capacity(p):0} J/K　反射 {100*Reflectivity(p):0}%";
        int cell = AirCell(Probe);
        int block = plume?.Block[cell] ?? 0;
        if (block < 0) return "地中　高さを変えるか、穴の位置をタップ";
        if (block > 0)
        {
            var part = Parts[block-1];
            return part.Kind is MakeKind.Stone or MakeKind.Slab ?
                $"測定点は{part.Name}の中　{20+260*part.Heat:0}℃" : $"測定点は{part.Name}の中　高さを変更";
        }
        return $"熱気 {20+196*HotAir(cell):0}℃　空いた場所をタップして測定";
    }

#endif
    private void DrawThermal(List<UiLayer> layers)
    {
        var view = Scene.Camera().ViewProjection;
        if (meter.Mode == ThermalView && meter.Revision == Revision && meter.Camera == view &&
            meter.Point == Probe && mapAge < .2f && meter.Map != null)
        {
            layers.Add(meter.Map);
            return;
        }
        mapAge = 0;
        var canvas = new UiCanvas(1920,1080);
        Vector2 Project(Vector3 p)
        {
            var v = Vector4.Transform(new Vector4(p,1),view);
            return new(960 + 960*v.X/v.W,540 + 540*v.Y/v.W);
        }
        bool side = Scene.Pitch < .61f;
        Vector3 dx = Vector3.UnitX * Step;
        Vector3 dy = side ? -Vector3.UnitY * Rise : Vector3.UnitZ * Step;
        for (int row = -5; row <= 5; row++)
        for (int col = -6; col <= 6; col++)
        {
            var at = side ? new Vector3(Center.X,Center.Y+.16f,Probe.Z) : Center with { Y = Probe.Y };
            at += 2 * (col*dx + row*dy);
            int cell = AirCell(at);
            if (plume?.Block[cell] != 0) continue;
            Vector4 colour;
            if (ThermalView == 1)
            {
                float strength = UnitHeat(1.45f * HotAir(cell));
                if (strength < .015f) continue;
                colour = new(1, .08f + .78f*strength,.04f,.18f + .52f*strength);
            }
            else
            {
                var (direct,bounce) = Reading(at);
                float strength = UnitHeat(direct + bounce);
                if (strength < .003f) continue;
                colour = Vector4.Lerp(new(1,.47f,.03f,1),new(.14f,.81f,1,1),UnitHeat(5*bounce/strength));
                colour.W = .68f*MathF.Sqrt(strength);
            }
            var a = Project(at-dx-dy);
            var b = Project(at+dx-dy);
            var c = Project(at+dx+dy);
            var d = Project(at-dx+dy);
            if (a.X < 334 || b.X > 1586 || a.Y < 148 || c.Y > 1080) continue;
            canvas.AddImageQuad(MeatWords.White,new(a,b,c,d),colour);
        }
        var cross = Project(Probe);
        if (MeatCookingUi.InWorkspace(cross/new Vector2(1920,1080)))
        {
            canvas.AddPanel(new(cross.X-20,cross.Y-3,40,6),Vector4.One);
            canvas.AddPanel(new(cross.X-3,cross.Y-20,6,40),Vector4.One);
        }
        var map = canvas.Build();
        meter = (ThermalView,Revision,view,Probe,map);
        layers.Add(map);
    }
}
