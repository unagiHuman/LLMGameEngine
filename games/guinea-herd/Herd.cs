using Engine.Simulation.Fast;
using Engine.Js.Ecs.Fast;
using static GuineaHerd.Tuning;

namespace GuineaHerd;

sealed class Pigs(FastTableBuilder t)
{
    public readonly FastTable Table = t.Handle;
    public readonly FastColumn<float> X = t.Float("x"), Y = t.Float("y"), Z = t.Float("z"),
        Vx = t.Float("vx"), Vz = t.Float("vz"), Ax = t.Float("ax"), Az = t.Float("az"),
        HomeX = t.Float("homeX"), HomeZ = t.Float("homeZ"),
        FromX = t.Float("fromX"), FromY = t.Float("fromY"), FromZ = t.Float("fromZ"),
        Dx = t.Float("dx"), Dz = t.Float("dz", -1f), Phase = t.Float("phase"), Gait = t.Float("gait"), Pitch = t.Float("pitch"),
        Coat = t.Float("coat"), Hidden = t.Float("hidden"), Packed = t.Float("packed");
    public readonly FastColumn<int> Slot = t.Int("slot", -1);
}

sealed class Boss(FastTableBuilder t)
{
    public readonly FastTable Table = t.Handle;
    public readonly FastColumn<float> X = t.Float("x"), Y = t.Float("y"), Z = t.Float("z"),
        InputX = t.Float("inputX"), InputZ = t.Float("inputZ"),
        Dx = t.Float("dx"), Dz = t.Float("dz", -1f), State = t.Float("state");
    public readonly FastColumn<float> Turn=t.Float("turn"), Phase=t.Float("phase"), Shadow=t.Float("shadow");
    public readonly Foot[] Feet=[new(t,0),new(t,1),new(t,2),new(t,3)];
    public FastColumn<float>[] Stride => [Turn,Phase,Shadow,.. Feet.SelectMany(f=>new[]{f.X,f.Y,f.Z,f.Angle})];

    public FastRenderAttribute Soles(string name, Func<Foot,FastColumn<float>> get) =>
        new(name,Feet.Select(get).ToArray(),[FastInterpolation.Linear,FastInterpolation.Linear,
            FastInterpolation.Linear,FastInterpolation.Linear]);
    public readonly FastColumn<int> Age = t.Int("age"), Toggle = t.Int("toggle");
}

sealed class Herd : IDisposable
{
    public readonly FastWorld World;
    public readonly Pigs P;
    public readonly Boss B;
    public readonly Positions Shape;
    readonly FastEntity boss;
    public readonly Grid Grid;

    public Herd(Options config)
    {
        int n = config.Count;
        Shape = new Positions(config.GiantCount);
        var b = new FastWorldBuilder();
        P = new(b.Table("pig", n));
        B = new(b.Table("boss", 1));
        Grid = new Grid(P, B, Shape, n);
        b.System("grid", P.Table, Grid,
            [P.X,P.Y,P.Z,P.Coat,P.Slot,P.Packed,B.X,B.Z,B.Dx,B.Dz,B.State,B.Age,B.InputX,B.InputZ,B.Toggle,.. B.Stride], [], n);
        var homes=Home.Place(n,Grid);
        b.System("pigSense", P.Table, new PigSense(P, Grid, homes, Shape.Spots.Length),
            [P.X,P.Z,P.Vx,P.Vz,P.HomeX,P.HomeZ,P.Phase,P.Slot], [P.Ax,P.Az]);
        b.System("pigMove", P.Table, new PigMove(P, Grid, Shape, homes),
            [P.X,P.Y,P.Z,P.Vx,P.Vz,P.Ax,P.Az,P.Dx,P.Dz,P.HomeX,P.HomeZ,P.FromX,P.FromY,P.FromZ,P.Phase,P.Slot],
            [P.X,P.Y,P.Z,P.Vx,P.Vz,P.Dx,P.Dz,P.Gait,P.Pitch,P.FromX,P.FromY,P.FromZ,P.Phase,P.Slot,P.Hidden,P.Packed]);
        b.System("giant", B.Table, new Giant(B, Grid), [], [B.X,B.Z,B.Dx,B.Dz,B.Age,B.State,.. B.Stride]);
        World = b.Build(config.Threads);
        boss = World.Create(B.Table);
        // Prime the scheduler before publishing any entities to the bridge.
        Spawn(homes);
        var initial=World.Save();
        World.Step();
        World.Load(initial);
    }

    void Spawn(Home[] homes)
    {
        int n=homes.Length;
        var coats = Shape.Coats(n);
        for (int i = 0; i < n; i++)
        {
            var e = World.Create(P.Table);
            var (x,z,dx,dz)=homes[i];
            World.Set(e,P.Dx,dx); World.Set(e,P.Dz,dz);
            World.Set(e,P.HomeX,x); World.Set(e,P.HomeZ,z);
            World.Set(e,P.X,x); World.Set(e,P.Z,z);
            World.Set(e,P.Phase,Noise(3*i+2)); World.Set(e,P.Coat,(float)coats[i]);
        }
    }

    public void Input(Controls controls)
    {
        World.Set(boss,B.InputX,controls.X);
        World.Set(boss,B.InputZ,controls.Z);
        World.Set(boss,B.Toggle,controls.Toggle ? 1 : 0);
    }

    public FastRenderBridge Render() => new(World, [
        new FastRenderKind(0,"pig",P.Table,new FastRenderPose(P.X,P.Y,P.Z))
        {
            Attributes = [
                new FastRenderAttribute("fur",[P.Phase,P.Coat,P.Hidden,P.Packed],
                    [FastInterpolation.Cyclic(1),FastInterpolation.Current,FastInterpolation.Current,FastInterpolation.Current]),
                new FastRenderAttribute("heading",[P.Dx,P.Dz,P.Gait,P.Pitch],
                    [FastInterpolation.Linear,FastInterpolation.Linear,FastInterpolation.Linear,FastInterpolation.Linear])]
        },
        new FastRenderKind(1,"boss",B.Table,new FastRenderPose(B.X,B.Y,B.Z))
        {
            Attributes = [new FastRenderAttribute("lead",[B.Dx,B.Dz,B.State,B.Shadow],
                [FastInterpolation.Linear,FastInterpolation.Linear,FastInterpolation.Current,FastInterpolation.Linear]),
                B.Soles("soleX",f=>f.X),B.Soles("soleY",f=>f.Y),B.Soles("soleZ",f=>f.Z),
                new FastRenderAttribute("stride",[B.Phase,B.Turn],[FastInterpolation.Cyclic(1),FastInterpolation.Linear])]
        }], [new FastRequest("drive","ffi") { Min = -1, Max = 1 }]);

    public void Dispose() => World.Dispose();
}
