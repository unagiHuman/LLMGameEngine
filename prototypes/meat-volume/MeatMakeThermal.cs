using System.Numerics;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    // Game material parameters. Heat is excess temperature in units of 260 K.
    private const float Radiance = 21600;
    private static float Capacity(MakePart p)
    {
        float volume = 8 * p.Half.X * p.Half.Z * p.Thickness;
        bool slab = p.Kind == MakeKind.Slab;
        float mass = volume * (slab ? 2450 * .90f : 2650 * .66f);
        return mass * (slab ? 820 : 900);
    }
    private static float Reflectivity(MakePart p) =>
        (p.Kind == MakeKind.Slab ? .28f : .14f) * (1 - .78f * p.Soot);

    private readonly record struct Patch(MakePart Fire, MakePart Wall, Vector3 Point, Vector3 Normal,
        float Area, float Incident);
    private readonly List<Patch> patches = [];
    private readonly List<(MakePart A, MakePart B, float Conductance)> contacts = [];
    private Vector3[] impinging = [];
    private float[] watts = [];
    private readonly List<HeatPath> delivery = [];
    private readonly int[] surface = new int[6];

    private static float ContactArea(MakePart a, MakePart b)
    {
        if (a.Spatial || b.Spatial)
        {
            if (a.Order < b.Order) (a,b) = (b,a);
            if (!Overlaps(a,b) || Math.Abs(SupportHeight(a,b,a.Slope)-a.At.Y) > .003f) return 0;
            // Estimate the conductive patch by sampling the common projected
            // footprint. Edge and corner contacts have a small finite area.
            var lo = Vector3.Max(a.At-a.Extent,b.At-b.Extent);
            var hi = Vector3.Min(a.At+a.Extent,b.At+b.Extent);
            int hits = 0;
            for (int x=0;x<10;x++)
            for (int z=0;z<10;z++)
            {
                var q = lo + (hi-lo)*new Vector3((x+.5f)/10,0,(z+.5f)/10);
                if (a.Column(q,out float low,out _) && b.Column(q,out _,out float high) &&
                    Math.Abs(a.At.Y+low-b.At.Y-high) < .003f) hits++;
            }
            return Math.Max(.00001f,(hi.X-lo.X)*(hi.Z-lo.Z)*hits*.01f);
        }
        Vector3 overlap = Vector3.Min(a.At + a.Extent,b.At + b.Extent) - Vector3.Max(a.At - a.Extent,b.At - b.Extent);
        if (Overlaps(a,b))
        {
            if (a.At.Y < b.At.Y) (a,b) = (b,a);
            if (Math.Abs(Clearance(a,b,a.Slope) - (a.At.Y-a.Thickness)) < .003f)
                return ContactPatch(a,b) * (a.Slope*a.Along == b.Slope*b.Along ? 1 : .15f);
        }
        if (a.Fine != 0 || b.Fine != 0 || overlap.Y <= 0 || a.Tilt != 0 || b.Tilt != 0) return 0;
        if (Math.Abs(overlap.X) < .004f && overlap.Z > 0) return overlap.Y * overlap.Z;
        if (Math.Abs(overlap.Z) < .004f && overlap.X > 0) return overlap.Y * overlap.X;
        return 0;
    }

    private static int Major(Vector3 a) => a.X > a.Y && a.X > a.Z ? 0 : a.Y > a.Z ? 1 : 2;

    private void ArrangeThermals()
    {
        if (impinging.Length != Parts.Count)
        {
            impinging = new Vector3[Parts.Count];
            watts = new float[Parts.Count];
        }
        Array.Clear(impinging);
        patches.Clear();
        contacts.Clear();
        BuildPlumes();
        ArrangeRackHeat();
        foreach (var fire in fuel) fire.Draft = 1 - .58f * MathF.Pow(Shelter(fire.At), 2);
        foreach (var wall in rock)
        {
            if (!OnBed(wall) || wall.Id == PeekId) continue;
            foreach (var b in rock)
            {
                if (b.Id >= wall.Id || !OnBed(b) || b.Id == PeekId) continue;
                float area = ContactArea(wall,b);
                if (area > 0) contacts.Add((wall,b,area * 320));
            }
            // Approximate a rough stone by one diffusely reflecting face per source.
            foreach (var fire in fuel)
            {
                var d = wall.Local(fire.At - wall.At);
                var half = wall.Half with { Y = wall.Thickness };
                int axis = Major(Vector3.Abs(d) - half);
                Vector3 normal = default;
                normal[axis] = MathF.CopySign(1,d[axis]);
                var at = wall.At + wall.World(normal * half);
                if (axis == 1 && wall.Tilt != 0)
                {
                    normal[(wall.Angle & 1) == 0 ? 0 : 2] = -normal.Y * wall.Slope;
                    normal = Vector3.Normalize(normal);
                }
                normal = wall.World(normal);
                var ray = at - fire.At;
                float cosine = -Vector3.Dot(normal,ray) / Math.Max(.001f,ray.Length());
                if (cosine <= 0) continue;
                float incident = cosine * NearSource(fire,at,.115f) * Passage(fire.At,ray,wall);
                float area = 4 * half[(axis+1)%3] * half[(axis+2)%3];
                if (incident > 0) patches.Add(new(fire,wall,at,normal,area,incident));
            }
        }
        delivery.Clear();
        if (Meat is not { } food) return;
        for (int i = 0; i < surface.Length; i++)
        {
            Vector3 normal = default;
            normal[i/2] = (i&1) == 0 ? -1 : 1;
            var point = food.At + normal * food.Half;
            surface[i] = SurfaceCell(point,normal);
            Paths(point,normal,delivery,out _);
        }
    }

    internal int SurfaceCell(Vector3 point, Vector3 normal)
    {
        if (Meat is not { } meat) return -1;
        int axis = Major(Vector3.Abs(normal));
        point[axis] = meat.At[axis] + MathF.CopySign(meat.Half[axis] + (axis == 1 ? .011f : .017f),normal[axis]);
        return AirCell(point);
    }

    private float Delivered()
    {
        float peak = 0, total = 0;
        foreach (int cell in surface) peak = Math.Max(peak, HotAir(cell));
        foreach (var link in delivery)
        {
            float power = link.Power;
            peak = Math.Max(peak,power);
            total += power;
        }
        return UnitHeat(peak + .06f * total);
    }

    private void Reflections(Vector3 point, Vector3 normal, List<HeatPath> paths)
    {
        foreach (var p in patches)
        {
            var ray = point - p.Point;
            float squared = ray.LengthSquared();
            if (squared < 1e-7f) continue;
            var direction = ray / MathF.Sqrt(squared);
            float outCos = Vector3.Dot(p.Normal,direction);
            float inCos = normal == default ? 1 : -Vector3.Dot(normal,direction);
            if (outCos <= 0 || inCos <= 0) continue;
            float view = outCos * inCos * p.Area / (p.Area + MathF.PI * squared);
            float strength = view * p.Incident * Passage(p.Point,ray,p.Wall);
            if (strength > .0001f) paths.Add(new(p.Fire,strength,p.Wall));
        }
    }

    private void AdvanceThermals(float seconds)
    {
        mapAge += seconds;
        Vector3 output = default;
        for (int i = 0; i < fuel.Count; i++)
        {
            var fire = fuel[i];
            fire.Heat = Math.Max(0, fire.Heat - seconds * fire.Draft / 240);
            output[i] = fire.Output;
        }
        Power = output;
        Array.Clear(watts);
        foreach (var p in patches)
            watts[p.Wall.Id] += Radiance * p.Area * p.Incident * p.Fire.Output * (1 - Reflectivity(p.Wall));
        foreach (var (a,b,g) in contacts)
        {
            float flow = g * 260 * (b.Heat - a.Heat);
            watts[a.Id] += flow;
            watts[b.Id] -= flow;
        }
        foreach (var p in rock)
        {
            float plumeHeat = Vector3.Dot(impinging[p.Id], Power);
            float area = 8 * (p.Half.X * p.Half.Z + (p.Half.X + p.Half.Z) * p.Thickness);
            float excess = 260 * p.Heat;
            float loss = area * (10 * excess + 5e-8f * (MathF.Pow(293 + excess,4) - MathF.Pow(293,4)));
            float net = watts[p.Id] + 3400 * plumeHeat * (1 - .48f * p.Heat) - loss;
            // Compress stone heating time to match the game's cooking clock.
            p.Heat = UnitHeat(p.Heat + 24 * seconds * net / (260 * Capacity(p)));
            p.Soot = UnitHeat(p.Soot + seconds * plumeHeat / 30);
        }
        StoneAir(seconds);
    }
}
