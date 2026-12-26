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
        o["hidden"] = Share(c.HiddenCount); o["occlude"] = JSValue.CreateFunction("occlude", _ => Share(c.Depths ??= new float[LodChoice.DepthSize]));
        o["update"] = JSValue.CreateFunction("update", _ => c.Update());
        return o;
    }
}

/// <summary>Which copies are drawn, with which level, near ones first. Step for step as Choice in js/instances.js, in the same
/// double precision, so that a page draws the same with and without the engine. Change both.</summary>
internal sealed class LodChoice
{
    private const int Keys = 256, Eye = 16, Focal = 19, Flat = 20, Farthest = 21, Budget = 22, ShadowDistance = 23, Occlusion = 24, Changed = 25, InputCount = 26;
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
    /// <summary>The picture of js/occlusion.js, all its levels; null until a scene has one.</summary>
    public float[] Depths;
    public readonly int[] HiddenCount = new int[1];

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
    }

    private void Add(int l, int i)
    {
        int n = Counts[l]++; int[] slot = Slots[l]; if (slot[n] == i) return;
        slot[n] = i; if (n < Starts[l]) Starts[l] = n; Ends[l] = n + 1;
        float[][] to = Outputs[l];
        for (int k = 0; k < to.Length; k++) { int s = sizes[k]; Sources[k].AsSpan(i * s, s).CopyTo(to[k].AsSpan(n * s, s)); }
    }

    // Step for step as DepthPicture (norms, ball, hides) in js/occlusion.js. Change both.
    private const int DepthWidth = 256, DepthHeight = 128, DepthLevels = 8;
    private static readonly int[] depthOffsets = [.. Enumerable.Range(0, DepthLevels).Select(l => Enumerable.Range(0, l).Sum(k => (DepthWidth >> k) * (DepthHeight >> k)))];
    public static readonly int DepthSize = depthOffsets[^1] + (DepthWidth >> (DepthLevels - 1)) * (DepthHeight >> (DepthLevels - 1));
    private readonly double[] norms = new double[5];
    private void Norms(double[] m)
    {
        for (int r = 0; r < 4; r++) norms[r] = Math.Sqrt(m[r] * m[r] + m[4 + r] * m[4 + r] + m[8 + r] * m[8 + r]);
        double x = m[3] - m[2], y = m[7] - m[6], z = m[11] - m[10]; norms[4] = Math.Sqrt(x * x + y * y + z * z);
    }
    private bool HiddenBall(float[] depths, double[] m, double x, double y, double z, double r)
    {
        double[] n = norms; double cw = m[3] * x + m[7] * y + m[11] * z + m[15], w0 = cw - n[3] * r, w1 = cw + n[3] * r; if (!(w0 > 0)) return false;
        double cz = m[2] * x + m[6] * y + m[10] * z + m[14]; if (cz - n[2] * r <= -w0) return false;
        double cx = m[0] * x + m[4] * y + m[8] * z + m[12], cy = m[1] * x + m[5] * y + m[9] * z + m[13], a = cx - n[0] * r, b = cx + n[0] * r, c = cy - n[1] * r, d = cy + n[1] * r, e = cw - cz + n[4] * r;
        return Hidden(depths, a / (a < 0 ? w0 : w1), c / (c < 0 ? w0 : w1), b / (b > 0 ? w0 : w1), d / (d > 0 ? w0 : w1), e / (e > 0 ? w0 : w1));
    }
    private static bool Hidden(float[] depths, double left, double bottom, double right, double top, double nearest)
    {
        static int At(double v, int size) => (int)Math.Max(0, Math.Min(size - 1, v));
        int x0 = At(Math.Floor(.5 + (left * .5 + .5) * (DepthWidth - 2)), DepthWidth), x1 = At(Math.Ceiling(.5 + (right * .5 + .5) * (DepthWidth - 2)), DepthWidth);
        int y0 = At(Math.Floor(.5 + (bottom * .5 + .5) * (DepthHeight - 2)), DepthHeight), y1 = At(Math.Ceiling(.5 + (top * .5 + .5) * (DepthHeight - 2)), DepthHeight), l = 0;
        double limit = nearest + Math.Abs(nearest) * 1e-4;
        while (l < DepthLevels - 1 && ((x1 >> l) - (x0 >> l) > 1 || (y1 >> l) - (y0 >> l) > 1)) l++;
        for (int k = 0; k < 3 && l >= 0; k++, l--)
        {
            int w = DepthWidth >> l, o = depthOffsets[l], xe = x1 >> l, ye = y1 >> l; bool hidden = true;
            for (int y = y0 >> l; y <= ye && hidden; y++) for (int x = x0 >> l; x <= xe; x++) if (!(depths[o + y * w + x] > limit)) { hidden = false; break; }
            if (hidden) return true;
        }
        return false;
    }

    /// <summary>false: nothing changed since the last call.</summary>
    public bool Update()
    {
        double[] input = Input, p = planes;
        int changed = (int)input[Changed]; if ((changed & 1) != 0) Measure(); if ((changed & 3) != 0) foreach (var s in Slots) Array.Fill(s, -1);
        if (changed == 0) { bool same = true; for (int k = 0; k < Changed && same; k++) if (input[k] != previous[k]) same = false; if (same) return false; }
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
        float[] depths = input[Occlusion] != 0 ? Depths : null; if (depths != null) Norms(input); HiddenCount[0] = 0;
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
            if (depths != null && HiddenBall(depths, input, x, y, z, r)) { HiddenCount[0]++; continue; }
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
