using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game;

/// <summary>The C# half of js/engine/instances.js (InstancedLod): globalThis.__engineInstances on every page.
/// The page reads the results from arrays that belong to C#. Docs: spec/js-instanced-lod-v1.md.</summary>
internal sealed class JsInstances : IJsPageExtension
{
    public void Setup(JsPageExtensionContext context)
    {
        var global = context.Global;
        global["__engineInstances"] = JSValue.CreateFunction("engineInstances", a => Page(new LodChoice(a[0].GetValueInt32(), Copy<int>(a[1]), Copy<double>(a[2]), Copy<double>(a[3]), Copy<double>(a[4]), a[5].GetValueInt32())));
    }
    public bool Finish(JsPageExtensionContext context, Dictionary<string, object> summary) => true;

    private static T[] Copy<T>(JSValue v) where T : struct => ((JSTypedArray<T>)v).Span.ToArray();
    private static JSValue Share<T>(T[] v) where T : struct => new JSTypedArray<T>(v);
    private static JSValue List<T>(T[] v, Func<T, JSValue> item) { var list = JSValue.CreateArray(); for (int i = 0; i < v.Length; i++) list[i] = item(v[i]); return list; }
    private static JSValue Page(LodChoice c)
    {
        var o = JSValue.CreateObject();
        o["input"] = Share(c.Input); o["shown"] = Share(c.Shown); o["whole"] = Share(c.Whole);
        o["counts"] = Share(c.Counts); o["starts"] = Share(c.Starts); o["ends"] = Share(c.Ends);
        o["sources"] = List(c.Sources, Share); o["outputs"] = List(c.Outputs, l => List(l, Share)); o["slots"] = List(c.Slots, Share);
        o["update"] = JSValue.CreateFunction("update", _ => c.Update());
        return o;
    }
}

/// <summary>Which copies are drawn, with which level, near ones first. Step for step as Choice in js/instances.js, in the same
/// double precision, so that a page draws the same with and without the engine. Change both.</summary>
internal sealed class LodChoice
{
    private const int Keys = 256, Eye = 16, Focal = 19, Flat = 20, Farthest = 21, Budget = 22, ShadowDistance = 23, Changed = 24, InputCount = 25;
    private const double Keep = .87;
    private readonly int count, levels, shadowLevel;
    private readonly int[] sizes, heads = new int[Keys], next;
    private readonly double[] costs, pixels, sphere, balls, previous = new double[InputCount], planes = new double[24];
    private readonly byte[] wanted;
    private double reach = 1;

    public readonly double[] Input = new double[InputCount], Whole = new double[4];
    public readonly float[][] Sources;
    /// <summary>For each level, then the shadows (matrices alone): one array per source.</summary>
    public readonly float[][][] Outputs;
    public readonly int[][] Slots;
    public readonly int[] Counts, Starts, Ends;
    public readonly byte[] Shown;

    public LodChoice(int count, int[] sizes, double[] costs, double[] pixels, double[] sphere, int shadowLevel)
    {
        if (count <= 0 || sizes.Length == 0 || sizes[0] != 16 || costs.Length == 0 || pixels.Length != costs.Length || sphere.Length != 4 || shadowLevel >= costs.Length) throw new ArgumentException("JS_INSTANCED_LOD_ARGUMENTS");
        (this.count, this.sizes, this.costs, this.pixels, this.sphere, this.shadowLevel, levels) = (count, sizes, costs, pixels, sphere, shadowLevel, costs.Length);
        Input[Changed] = 1; Sources = [.. sizes.Select(s => new float[checked(count * s)])];
        int outputs = levels + (shadowLevel >= 0 ? 1 : 0);
        Outputs = [.. Enumerable.Range(0, outputs).Select(l => (l < levels ? sizes : [16]).Select(s => new float[count * s]).ToArray())];
        Slots = [.. Enumerable.Range(0, outputs).Select(_ => new int[count])];
        (Counts, Starts, Ends) = (new int[outputs], new int[outputs], new int[outputs]);
        balls = new double[count * 4]; next = new int[count]; wanted = new byte[count]; Shown = new byte[count];
        Array.Fill(wanted, (byte)255); Array.Fill(Shown, (byte)1);
    }

    private void Measure()
    {
        float[] m = Sources[0]; double sum = 0, x0 = double.PositiveInfinity, y0 = x0, z0 = x0, x1 = double.NegativeInfinity, y1 = x1, z1 = x1, sx = sphere[0], sy = sphere[1], sz = sphere[2];
        for (int i = 0; i < count; i++)
        {
            var o = m.AsSpan(16 * i, 16); int b = 4 * i;
            double m0 = o[0], m1 = o[1], m2 = o[2], m4 = o[4], m5 = o[5], m6 = o[6], m8 = o[8], m9 = o[9], m10 = o[10];
            double x = m0 * sx + m4 * sy + m8 * sz + o[12], y = m1 * sx + m5 * sy + m9 * sz + o[13], z = m2 * sx + m6 * sy + m10 * sz + o[14];
            double a = m0 * m0 + m1 * m1 + m2 * m2, c = m4 * m4 + m5 * m5 + m6 * m6, d = m8 * m8 + m9 * m9 + m10 * m10, s = a;
            if (c > s) s = c; if (d > s) s = d;
            double r = sphere[3] * Math.Sqrt(s);
            balls[b] = x; balls[b + 1] = y; balls[b + 2] = z; balls[b + 3] = r; sum += r;
            if (x - r < x0) x0 = x - r; if (y - r < y0) y0 = y - r; if (z - r < z0) z0 = z - r;
            if (x + r > x1) x1 = x + r; if (y + r > y1) y1 = y + r; if (z + r > z1) z1 = z + r;
        }
        reach = sum > 0 ? 40 * sum / count : 1;
        double dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
        Whole[0] = (x0 + x1) / 2; Whole[1] = (y0 + y1) / 2; Whole[2] = (z0 + z1) / 2; Whole[3] = Math.Sqrt(dx * dx + dy * dy + dz * dz) / 2;
        foreach (var s in Slots) Array.Fill(s, -1);
    }

    private void Add(int l, int i)
    {
        int n = Counts[l]++; int[] slot = Slots[l]; if (slot[n] == i) return;
        slot[n] = i; if (n < Starts[l]) Starts[l] = n; Ends[l] = n + 1;
        float[][] to = Outputs[l];
        for (int k = 0; k < to.Length; k++) { int s = sizes[k]; Sources[k].AsSpan(i * s, s).CopyTo(to[k].AsSpan(n * s, s)); }
    }

    /// <summary>false: nothing changed since the last call.</summary>
    public bool Update()
    {
        double[] input = Input, p = planes;
        if (input[Changed] != 0) Measure();
        else { bool same = true; for (int k = 0; k < Changed && same; k++) if (input[k] != previous[k]) same = false; if (same) return false; }
        input[Changed] = 0; input.CopyTo(previous, 0);
        for (int k = 0; k < 6; k++)
        {
            int row = k >> 1; double sign = (k & 1) == 0 ? 1 : -1;
            double x = input[3] + sign * input[row], y = input[7] + sign * input[4 + row], z = input[11] + sign * input[8 + row], w = input[15] + sign * input[12 + row], s = 1 / Math.Sqrt(x * x + y * y + z * z);
            p[4 * k] = x * s; p[4 * k + 1] = y * s; p[4 * k + 2] = z * s; p[4 * k + 3] = w * s;
        }
        for (int l = 0; l < Counts.Length; l++) { Counts[l] = 0; Starts[l] = count; Ends[l] = 0; }
        Array.Fill(heads, -1);
        double ex = input[Eye], ey = input[Eye + 1], ez = input[Eye + 2], focal = input[Focal], farthest = input[Farthest], shadows = input[ShadowDistance], last = costs[levels - 1], extra = input[Budget]; bool flat = input[Flat] != 0;
        for (int i = 0; i < count; i++)
        {
            if (Shown[i] == 0) continue;
            int b = 4 * i; double x = balls[b], y = balls[b + 1], z = balls[b + 2], r = balls[b + 3], dx = x - ex, dy = y - ey, dz = z - ez, d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (shadowLevel >= 0 && d - r <= shadows) Add(levels, i);
            if (d - r > farthest) continue;
            bool seen = true;
            for (int k = 0; k < 24; k += 4) if (p[k] * x + p[k + 1] * y + p[k + 2] * z + p[k + 3] < -r) { seen = false; break; }
            if (!seen) continue;
            double size = flat ? r * focal : d > r ? r * focal / d : focal; int was = wanted[i], l = 0;
            while (l < levels && size < pixels[l] * (l == was ? Keep : 1)) l++;
            wanted[i] = (byte)l;
            if (l == levels) continue;
            extra -= last;
            int key = (int)Math.Min(Keys - 1, Math.Floor(Keys * d / (d + reach)));
            next[i] = heads[key]; heads[key] = i;
        }
        // Near ones first: they hide what is behind them, and they get the triangles when there are not enough.
        for (int key = 0; key < Keys; key++) for (int i = heads[key]; i >= 0; i = next[i])
        {
            int l = wanted[i];
            while (l < levels - 1 && costs[l] - last > extra) l++;
            extra -= costs[l] - last;
            Add(l, i);
        }
        return true;
    }
}
