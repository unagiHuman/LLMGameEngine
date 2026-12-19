using System.IO.Compression;
using System.Text.Json;

namespace Samples.ThreeJs;

// J17a check: three.js environment light (PMREMGenerator -> CubeUV -> MeshStandardMaterial) against Chrome.
//   envlight-check <out.json> [--save <dir>] [--cases a,b]   (--cases: only these; the report lists what was skipped)
// The page js/pages/envlight (plain three.js r174) is drawn for each case of js/pages/envlight/chrome/baselines.json and compared
// with Chrome's screenshot of the same page and query (ANGLE D3D11, same PC). Tolerance, fixed before the J17a fix:
// mean |diff| <= 1.0 level, pixels with a channel > 8 levels <= 0.5 %, > 32 levels <= 0.05 %. Exit 1 when a case is outside.
// Cases: scene-env (spheres lit only by scene.environment), cubeuv (textureCubeUV over all directions and 6 roughnesses),
// depth-start (a quad at depth 0.5 drawn into a target whose depth renderbuffer is never cleared: WebGL starts it at 1.0),
// image (J16c: TextureLoader <img> textures, a JPEG and an RGBA PNG: sRGB, mipmaps, nearest, alpha blending, flipY true/false),
// a2c (J16d: Material.alphaToCoverage into a 4x multisampled target).
internal static class EnvLight
{
    private const double MeanMax = 1.0, Over8Max = 0.005, Over32Max = 0.0005;

    internal static int Check(string[] all)
    {
        var args = Program.Positional(all);
        string save = null; string[] only = null;
        for (int k = 0; k < all.Length - 1; k++) { if (all[k] == "--save") save = all[k + 1]; if (all[k] == "--cases") only = all[k + 1].Split(','); }
        string page = Path.Combine(AppContext.BaseDirectory, "js", "pages", "envlight");
        var baselines = JsonDocument.Parse(File.ReadAllText(Path.Combine(page, "chrome", "baselines.json"))).RootElement;
        string tmp = save ?? Path.Combine(Path.GetTempPath(), "envlight-check-" + Environment.ProcessId);
        Directory.CreateDirectory(tmp);
        var results = new Dictionary<string, object>();
        var skipped = new List<string>();
        bool ok = true;
        foreach (var c in baselines.GetProperty("cases").EnumerateObject())
        {
            if (only != null && !only.Contains(c.Name)) { skipped.Add(c.Name); continue; }
            string query = "?" + c.Value.GetProperty("query").GetString(), png = Path.Combine(tmp, c.Name + ".png");
            var o = SessionOptions.Parse(all, new() { PageDir = page, PageQuery = query, Width = 1280, Height = 720 });
            using (var s = new ThreeJsSession(o))
            {
                int i = 0;
                while (s.Js.Call("evaluate", "window.ready === true") != "true")
                {
                    if (i > 600) throw new InvalidOperationException("PAGE_NOT_READY after 600 frames: " + query);
                    s.Frame(i++);
                }
                s.Frame(i++); s.Drain();
                s.Capture(png); s.Drain();
            }
            var (cw, ch, chrome) = ReadPng(Path.Combine(page, "chrome", c.Name + ".png"));
            var (ew, eh, engine) = ReadPng(png);
            if (cw != ew || ch != eh) { results[c.Name] = new Dictionary<string, object> { ["pass"] = false, ["size"] = $"engine {ew}x{eh}, chrome {cw}x{ch}" }; ok = false; continue; }
            long sum = 0; int over8 = 0, over32 = 0, max = 0, n = cw * ch;
            for (int p = 0; p < n; p++)
            {
                int m = 0;
                for (int k = 0; k < 3; k++) { int d = Math.Abs(chrome[p * 4 + k] - engine[p * 4 + k]); sum += d; if (d > m) m = d; }
                if (m > 8) over8++;
                if (m > 32) over32++;
                if (m > max) max = m;
            }
            double mean = sum / (3.0 * n);
            bool pass = mean <= MeanMax && over8 <= Over8Max * n && over32 <= Over32Max * n;
            ok &= pass;
            results[c.Name] = new Dictionary<string, object> { ["pass"] = pass, ["query"] = query, ["size"] = $"{cw}x{ch}", ["mean"] = Math.Round(mean, 3), ["max"] = max, ["over8"] = over8, ["over32"] = over32 };
            Console.WriteLine($"{c.Name}: {(pass ? "PASS" : "FAIL")} mean {mean:0.000} max {max} >8 {over8} >32 {over32} of {n}");
        }
        if (save == null) Directory.Delete(tmp, true);
        File.WriteAllText(args[1], J.Write(new Dictionary<string, object>
        {
            ["pass"] = ok, ["tolerance"] = new Dictionary<string, object> { ["meanMax"] = MeanMax, ["over8MaxShare"] = Over8Max, ["over32MaxShare"] = Over32Max },
            ["chrome"] = baselines.GetProperty("chrome").GetString(), ["renderer"] = baselines.GetProperty("renderer").GetString(), ["cases"] = results, ["skipped"] = skipped,
        }));
        Console.WriteLine(ok ? "envlight-check: PASS" : "envlight-check: FAIL");
        return ok ? 0 : 1;
    }

    // 8-bit RGB / RGBA PNG, not interlaced (Chrome's screenshots and the engine's capture) -> RGBA, top row first.
    internal static (int W, int H, byte[] Rgba) ReadPng(string path)
    {
        var b = File.ReadAllBytes(path);
        int pos = 8, w = 0, h = 0, type = 0;
        using var idat = new MemoryStream();
        while (pos < b.Length)
        {
            int len = b[pos] << 24 | b[pos + 1] << 16 | b[pos + 2] << 8 | b[pos + 3];
            string name = System.Text.Encoding.ASCII.GetString(b, pos + 4, 4);
            if (name == "IHDR")
            {
                w = b[pos + 8] << 24 | b[pos + 9] << 16 | b[pos + 10] << 8 | b[pos + 11]; h = b[pos + 12] << 24 | b[pos + 13] << 16 | b[pos + 14] << 8 | b[pos + 15];
                type = b[pos + 17];
                if (b[pos + 16] != 8 || (type != 2 && type != 6) || b[pos + 20] != 0) throw new InvalidDataException(path + ": only 8-bit RGB/RGBA, not interlaced");
            }
            else if (name == "IDAT") idat.Write(b, pos + 8, len);
            pos += 12 + len;
        }
        int bpp = type == 6 ? 4 : 3, stride = w * bpp;
        var raw = new byte[(stride + 1) * h];
        idat.Position = 0;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress)) z.ReadExactly(raw);
        var cur = new byte[stride]; var prev = new byte[stride]; var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            int f = raw[y * (stride + 1)];
            for (int x = 0; x < stride; x++)
            {
                int v = raw[y * (stride + 1) + 1 + x], a = x >= bpp ? cur[x - bpp] : 0, up = prev[x], c = x >= bpp ? prev[x - bpp] : 0;
                int pred = f switch
                {
                    0 => 0, 1 => a, 2 => up, 3 => (a + up) >> 1,
                    4 => Paeth(a, up, c),
                    _ => throw new InvalidDataException(path + ": PNG filter " + f),
                };
                cur[x] = (byte)(v + pred);
            }
            for (int x = 0; x < w; x++) { for (int k = 0; k < 3; k++) rgba[(y * w + x) * 4 + k] = cur[x * bpp + k]; rgba[(y * w + x) * 4 + 3] = bpp == 4 ? cur[x * bpp + 3] : (byte)255; }
            (cur, prev) = (prev, cur);
        }
        return (w, h, rgba);
    }
    private static int Paeth(int a, int b, int c)
    {
        int pa = Math.Abs(b - c), pb = Math.Abs(a - c), pc = Math.Abs(a + b - 2 * c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
