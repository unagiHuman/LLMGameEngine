using System.Numerics;

namespace MeatVolumePrototype;

internal sealed partial class MeatEarthView
{
    // The smoke and the dark slit start on the same patch, whatever the thickness
    // of the concealed cut. The few millimetres above the soil clear the crumbs.
    private static (int X, int Z) Fissure(int i) => i switch { 0 => (2, 6), 1 => (8, 5), _ => (4, 3) };
    private static float Crown(MeatEarthOven o) => o.MeatBase.Y + o.Size.Y + .024f;
    internal static Vector3 Vent(MeatEarthOven o, int index)
    {
        var (x, z) = Fissure(index);
        var p = LoamPoint(o, x, z, false);
        return p + Vector3.UnitY * .004f;
    }

    // Map a square of shared vertices to an oval. The boundary is also the
    // first course of the wall. No radial fan or pole in either mound.
    private static Vector2 Disc(float x, float z) =>
        new(x * MathF.Sqrt(1 - .5f * z * z), z * MathF.Sqrt(1 - .5f * x * x));

    private static Vector3 LoamPoint(MeatEarthOven o, int x, int z, bool pile)
    {
        int m = pile ? 3 : 5, seed = x * 397 + z * 71;
        float u = (x - m) / (float)m, v = (z - m) / (float)m;
        var d = Disc(u, v);
        float r2 = d.LengthSquared();
        float h = Grain(seed + 95) - .5f;
        float open = o.Dig * (1 - o.Soil);
        Vector3 c = pile ? o.Pile : o.Pit;
        float y;
        if (pile)
            y = o.Ground + open * (.061f - .032f * r2 + .014f * h + .006f * d.X - .005f * d.Y);
        else
        {
            // Shallow, slightly curved furrows run across the crown, like
            // fingertips drawing the loose dirt over the last exposed edge.
            float sweep = .0032f * MathF.Cos(10 * v + 2.9f * u * u + u);
            float dome = float.Lerp(o.Ground + .076f, Crown(o), o.Soil);
            float cap = dome + .009f * h + sweep - (.014f + .24f * o.Size.Y * o.Soil) * r2;
            float ground = o.Ground + .004f + .0035f * h + r2 * .002f;
            y = float.Lerp(cap, ground, open);
        }
        float jitter = .006f * (1 - r2);
        return new(c.X + .092f * d.X + jitter * h, y, c.Z + .061f * d.Y + jitter * (Grain(seed + 8) - .5f));
    }

    private static void Earth(CampShape s, MeatEarthOven o)
    {
        float fill = o.Soil, hollow = o.Dig * (1 - fill);
        var dry = new Vector3(.167f, .122f, .098f);
        var damp = new Vector3(.091f, .072f, .064f);
        var deep = new Vector3(.067f, .057f, .053f);
        // Colour channels below .05 are attenuated again by the existing camp
        // material. Keep enough sky fill in the damp earth to stop it going red.
        void Add(Vector3 p, Vector3 colour, float light, float rough, float inside)
        {
            if (inside > 0 && o.HasStone)
            {
                for (int n = 0; n < o.StoneCount; n++)
                {
                    float near = 1 - Ramp(.019f, .094f, Vector3.Distance(o.Stone(n), p));
                    colour += new Vector3(.073f, .023f, .007f) * (near * inside * Heat(o, n) / 32f);
                }
            }
            var relative = p - o.Pit;
            float fire = Math.Clamp(.43f - 1.54f * relative.X - 1.16f * relative.Z, 0, 1);
            colour *= new Vector3(.95f + .27f * fire, .94f + .18f * fire, .97f + .10f * fire);
            s.V.Add(new(p, default, new(18 + rough, 30)));
            s.C.Add(new(Vector3.Max(new(.046f), colour * light), 1));
        }

        void Bank(bool pile)
        {
            int m = pile ? 3 : 5, size = m * 2 + 1, sides = m * 8;
            int start = s.V.Count, firstFace = s.I.Count;
            for (int x = 0; x < size; x++)
            for (int z = 0; z < size; z++)
            {
                var p = LoamPoint(o, x, z, pile);
                int seed = 997 * x + 277 * z;
                float fleck = Grain(seed);
                float trough = .5f + .5f * MathF.Cos((z - m) * 2 + .116f * (x - m) * (x - m) + .2f * (x - m));
                float light = .67f + .45f * fleck + .23f * trough;
                var top = Vector3.Lerp(damp, dry, (.26f + .52f * Grain(seed + 5)) * (pile ? .66f : 1));
                float wet = pile ? 0 : hollow;
                Add(p, Vector3.Lerp(top, deep, wet), light, .47f - .105f * wet, wet);
            }
            Faces(s, start, size, size);
            int ring = s.V.Count;
            int Perimeter(int i)
            {
                int edge = size - 1, k = i % edge;
                return start + ((i / edge) switch
                {
                    0 => k * size, 1 => edge * size + k,
                    2 => (edge - k) * size + edge, _ => edge - k
                });
            }
            int Id(int row, int k) => row < 0 ? Perimeter(k) : ring + sides * row + k;
            // Several narrow ledges inside the opening are exposed as the
            // ground falls away. Each has its own height and an eroded lip.
            int rows = pile ? 1 : 7;
            for (int j = 0; j < rows; j++)
            for (int k = 0; k < sides; k++)
            {
                var edge = s.V[Perimeter(k)].Position;
                var c = pile ? o.Pile : o.Pit;
                var dir = new Vector2((edge.X - c.X) / .092f, (edge.Z - c.Z) / .061f);
                float lobes = .025f * MathF.Sin(k * .94248f) + .022f * MathF.Sin(k * .47124f + 2);
                float noise = Grain(293 * k + 73 * j) - .5f;
                float cut = Grain(k + 91) - .5f;
                float strata = .005f * MathF.Sin(.47124f * k + .37f * j) + .004f * cut;
                float radius = pile ? 1 : j switch { 0 => .855f, 1 => .9f, 2 => .946f, 3 => 1.016f, 4 => 1.148f, 5 => 1.376f, _ => 1.63f };
                radius *= 1 + lobes + .051f * cut + .048f * noise;
                var tint = Vector3.Lerp(damp, dry, .18f + .33f * Grain(k + 61 * j));
                float y = -.003f;
                float wet = 0;
                if (!pile && j < 6)
                {
                    float summit = float.Lerp(.076f, Crown(o) - o.Ground, fill);
                    float top = summit - (.013f + .23f * o.Size.Y * fill);
                    float lip = .065f + .008f * hollow + strata;
                    if (j < 3)
                    {
                        float layer = j switch { 0 => .011f, 1 => .033f, _ => .052f };
                        wet = hollow;
                        y = float.Lerp(float.Lerp(top, lip, (j + 1) * .22f), layer + strata, wet);
                        var clay = j == 1 ? new Vector3(.109f, .079f, .066f) : deep;
                        tint = Vector3.Lerp(tint, clay, wet);
                    }
                    else y = j switch { 3 => lip, 4 => lip - .005f, _ => .036f + strata };
                    y += noise * (j < 3 ? .007f : .014f);
                }
                float spread = pile ? .119f : .12f;
                var p = new Vector3(c.X + dir.X * radius * spread, o.Ground + y, c.Z + dir.Y * radius * .08f);
                Add(p, tint, .96f + .61f * noise, .46f - .092f * wet, wet);
            }
            for (int j = 0; j < rows; j++)
            for (int k = 0; k < sides; k++)
            {
                int b = (k + 1) % sides;
                uint a = (uint)Id(j - 1, k), d = (uint)Id(j, b);
                s.I.Add(a); s.I.Add((uint)Id(j - 1, b)); s.I.Add(d);
                s.I.Add(a); s.I.Add(d); s.I.Add((uint)Id(j, k));
            }
            SoilNormals(s, start, firstFace);

            if (!pile && o.Highlight)
            {
                int band = s.V.Count;
                for (int j = 0; j < 2; j++)
                for (int i = 0; i <= sides; i++)
                {
                    int k = i % sides;
                    var p = Vector3.Lerp(s.V[Id(3, k)].Position, s.V[Id(4, k)].Position, .24f + .34f * j);
                    s.V.Add(new(p + .003f * Vector3.UnitY, Vector3.UnitY, new(18.24f, -4)));
                    s.C.Add(new(.95f, .70f, .24f, 1));
                }
                Faces(s, band, sides + 1, 2);
            }

            // Small aggregates are sunk into the actual slope. The undercut
            // side is shaded, and the occasional quartz or slate chip is grey.
            int many = pile ? 10 : 34;
            for (int i = 0; i < many; i++)
            {
                int row = i < 22 ? i % 7 : 5 + i % 2;
                int k = (i * 17 + 7) % sides;
                int id = pile ? (i < 6 ? Perimeter(k) : start + 2 * size + (i - 6) * size + i % 4 + 1) : row < 1
                    ? start + (2 + i / 7 * 2 % 7) * size + (2 + i * 5 % 8)
                    : Id(row - 1, k);
                var v = s.V[id];
                int seed = i * 547 + (pile ? 445 : 131);
                float scale = (.0034f + (row >= 4 ? .0118f : .0088f) * Grain(seed)) * (pile ? hollow : 1);
                Crumb(s, v.Position, v.Normal, scale, seed, i % 5 == 1);
            }

            if (pile) return;
            if (hollow > .76f)
            {
                // Two tapering, bent rootlets run down the damp back wall.
                for (int k = 2; k <= 8; k += 6)
                {
                    int at = s.V.Count;
                    for (int j = 0; j < 4; j++)
                    {
                        var v = s.V[Id(3 - j, k)];
                        var along = s.V[Id(3 - j, k + 1)].Position - v.Position;
                        var p = v.Position + v.Normal * .002f + along * (j == 2 ? .29f : .08f);
                        var w = Vector3.Normalize(along) * ((4 - j) * .00048f * hollow);
                        s.V.Add(new(p - w, v.Normal, new(18.36f, 0)));
                        s.V.Add(new(p + w, v.Normal, new(18.43f, 0)));
                        s.C.Add(new(.263f, .164f, .097f, 1));
                        s.C.Add(new(.134f, .095f, .066f, 1));
                    }
                    Faces(s, at, 2, 4, true);
                }
            }
            if (fill > .8f)
            {
                // Slits follow grid edges, including the dips between clods.
                for (int i = 0; i < 3; i++)
                {
                    int at = s.V.Count;
                    var (x, z) = Fissure(i);
                    for (int j = -2; j <= 2; j++)
                    {
                        int zi = z + (j is 1 or 2 ? 1 : j == -2 ? -1 : 0);
                        var p = s.V[start + (x + j) * size + zi].Position;
                        // Narrow ends stop well short of the lip and nearby vents.
                        if (Math.Abs(j) == 2)
                        {
                            int step = Math.Sign(j);
                            var bend = s.V[start + (x + step) * size + z + (step > 0 ? 1 : 0)].Position;
                            p = Vector3.Lerp(bend, p, .18f + .42f * Grain(i * 8 + j));
                        }
                        p.Y += .00054f;
                        var w = new Vector3(0, 0, j == 0 ? .00135f : Math.Abs(j) == 1 ? .00056f : .00012f);
                        s.V.Add(new(p + w, Vector3.UnitY, new(18.37f, 0)));
                        s.V.Add(new(p - w, Vector3.UnitY, new(18.47f, 0)));
                        s.C.Add(new(.042f, .037f, .032f, 1));
                        s.C.Add(new(.073f, .061f, .051f, 1));
                    }
                    Faces(s, at, 2, 5, true);
                }
            }
        }
        Bank(false);
        if (hollow > .05f) Bank(true);
    }

    private static void SoilNormals(CampShape s, int start, int firstFace)
    {
        // Area weighting keeps the border smooth where the grid meets the bank.
        for (int t = firstFace; t < s.I.Count; t += 3)
        {
            int a = (int)s.I[t], b = (int)s.I[t + 1], c = (int)s.I[t + 2];
            var normal = Vector3.Cross(s.V[b].Position - s.V[a].Position, s.V[c].Position - s.V[a].Position);
            s.V[a] = s.V[a] with { Normal = s.V[a].Normal + normal };
            s.V[b] = s.V[b] with { Normal = s.V[b].Normal + normal };
            s.V[c] = s.V[c] with { Normal = s.V[c].Normal + normal };
        }
        for (int i = start; i < s.V.Count; i++)
        {
            var n = s.V[i].Normal;
            s.V[i] = s.V[i] with { Normal = n.LengthSquared() > 1e-18f ? Vector3.Normalize(n) : Vector3.UnitY };
        }
    }

    private static void Crumb(CampShape s, Vector3 p, Vector3 n, float scale, int seed, bool pebble)
    {
        var a = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.X) < .85f ? Vector3.UnitX : Vector3.UnitZ));
        var b = Vector3.Cross(n, a);
        var colour = pebble ? new Vector3(.21f, .195f, .18f) : new Vector3(.17f, .123f, .086f);
        colour *= .69f + Grain(seed + 53) * .63f;
        uint tip = (uint)s.V.Count;
        var top = p + scale * (n * (.31f + .45f * Grain(seed + 11)) + a * .16f - b * .22f);
        s.V.Add(new(top, n, new(18.4f, 0)));
        s.C.Add(Pigment(colour, 1.17f));
        for (int i = 0; i < 4; i++)
        {
            var (u, v) = MathF.SinCos(MathF.PI * .5f * i + seed);
            var d = a * u * .71f + b * v * (.73f + .4f * Grain(seed + 33 * i));
            s.V.Add(new(p + scale * (d - n * .17f), Vector3.Normalize(d + n * .67f), new(18.46f, 0)));
            s.C.Add(Pigment(colour, .61f + .13f * u));
            s.I.Add(tip); s.I.Add(tip + 1 + (uint)((i + 1) % 4)); s.I.Add(tip + 1 + (uint)i);
        }
    }

    private static void Stone(CampShape s, MeatEarthOven o, int stone)
    {
        bool small = o.Site.SmallStones;
        int sides = small ? 10 : 14, rows = small ? 6 : 8;
        float r = small ? .027f : .04f, heat = Heat(o, stone) / 32f;
        var centre = o.Stone(stone);
        int start = s.V.Count, first = s.I.Count;
        // A matte mineral surface keeps its cool flecks even when hot. Only
        // the underside and a single split in the crust catch the ember light.
        for (int j = 0; j <= rows + 1; j++)
        for (int i = 0; i < (j == 0 || j > rows ? 1 : sides); i++)
        {
            var (sn, cs) = MathF.SinCos(i * MathF.Tau / sides);
            var (ring, up) = MathF.SinCos(MathF.PI * j / (rows + 1));
            int seed = i + 71 * j + 91 * stone;
            float chip = Grain(seed), ash = Ramp(.56f, .89f, Grain(seed + 16));
            float radius = r * MathF.Pow(MathF.Max(0, ring), .81f) * (.906f + .165f * chip + .064f * cs * sn);
            var p = centre + new Vector3(cs * radius * 1.04f, r * up * (1 + .11f * ring * cs), sn * radius * .94f);
            var clay = new Vector3(.156f, .151f, .146f) * (.68f + .68f * chip);
            float red = heat * Ramp(.15f, .85f, -up + .59f * chip) * (.3f + .72f * Grain(seed + 71));
            var tint = Vector3.Lerp(clay, new(.492f, .426f, .365f), ash * heat * .84f);
            tint = Vector3.Lerp(tint, new(.635f, .127f, .052f), red);
            s.V.Add(new(p, default, new(18.38f + .08f * ash, 34 + heat)));
            s.C.Add(new(tint, 1));
        }
        uint Id(int j, int i) => (uint)(start + 1 + j * sides + i % sides);
        for (int i = 0; i < sides; i++)
        {
            s.I.Add((uint)start); s.I.Add(Id(0, i + 1)); s.I.Add(Id(0, i));
            s.I.Add((uint)(s.V.Count - 1)); s.I.Add(Id(rows - 1, i)); s.I.Add(Id(rows - 1, i + 1));
            for (int j = 1; j < rows; j++)
            {
                uint a = Id(j - 1, i), b = Id(j, i + 1);
                s.I.Add(a); s.I.Add(Id(j - 1, i + 1)); s.I.Add(b);
                s.I.Add(a); s.I.Add(b); s.I.Add(Id(j, i));
            }
        }
        SoilNormals(s, start, first);

        int seam = s.V.Count;
        for (int j = 0; j < rows; j++)
        {
            int i = sides / 4 - 1 + (j + stone) / 3;
            var v = s.V[(int)Id(j, i)];
            var along = s.V[(int)Id(j, i + 1)].Position - s.V[(int)Id(j, i + sides - 1)].Position;
            float u = j / (float)(rows - 1);
            var w = Vector3.Normalize(along) * (r * (.008f + .027f * MathF.Sin(MathF.PI * u)));
            var p = v.Position + v.Normal * .00064f;
            float glow = heat * Ramp(.02f, .79f, u);
            s.V.Add(new(p - w, v.Normal, new(18.37f, 0)));
            s.V.Add(new(p + w, v.Normal, new(18.4f, 0)));
            s.C.Add(new(Vector3.Lerp(new(.04f), new(.82f, .22f, .065f), glow), 1));
            s.C.Add(new(Vector3.Lerp(new(.07f), new(.47f, .087f, .036f), glow), 1));
        }
        Faces(s, seam, 2, rows);
    }
}
