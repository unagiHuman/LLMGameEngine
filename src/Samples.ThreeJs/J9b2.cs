using System.Numerics;
using System.Text.Json;
using Engine.Gameplay;
using PointerSample = Engine.Gameplay.PointerSample;

namespace Samples.ThreeJs;

// J9b-2 measurement: an unchanged HTML page (e.g. a three.js example) on the engine, its own scripts run as a browser
// runs them (import map, module scripts with src or inline), captured at a frame the harness module decides.
//   j9b-example <page.html> <query> <out.png> <out.json> [--preload <module.js>] [--input <events.json>] [--max-frames N] [--size WxH]
// The preload module (the harness, outside the engine) sets globalThis.__shot {state: 'loading' | 'running' | 'paused' |
// 'done', frame, resume()}. While 'paused', the input of that frame (events.json {"<frame>": [event, ...]}) is sent as
// GameWindow values (no OS input), then resume() is called. At 'done' the drawing buffer is written as out.png at once.
// Events: {"t":"move"|"down"|"up","x","y","b":0|1|2}, {"t":"wheel","dy":-100,"x","y"}, {"t":"key","down":true,"key","code"}.
// out.json: frames run, state, console (errors included), page notes, the first error, three.js / WebGL unknown calls.
internal static class J9b2
{
    internal static int Example(string[] all)
    {
        var args = Program.Positional(all);
        string preload = null, input = null;
        int maxFrames = 1800, w = 1280, h = 720;
        for (int k = 0; k < all.Length - 1; k++)
        {
            if (all[k] == "--preload") preload = all[k + 1];
            if (all[k] == "--input") input = all[k + 1];
            if (all[k] == "--max-frames") maxFrames = int.Parse(all[k + 1], System.Globalization.CultureInfo.InvariantCulture);
            if (all[k] == "--size") { var wh = all[k + 1].Split('x'); w = int.Parse(wh[0], System.Globalization.CultureInfo.InvariantCulture); h = int.Parse(wh[1], System.Globalization.CultureInfo.InvariantCulture); }
        }
        string html = Path.GetFullPath(args[1]), query = args[2], png = Path.GetFullPath(args[3]);
        if (query.Length > 0 && query[0] != '?') query = "?" + query;
        JsonElement events = input == null ? default : JsonDocument.Parse(File.ReadAllText(input)).RootElement;
        var r = new Dictionary<string, object> { ["page"] = html, ["query"] = query, ["size"] = $"{w}x{h}" };
        var logs = new List<JsonElement>();
        string state = "none";
        int i = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var o = SessionOptions.Parse(all, new() { PageDir = html, PageQuery = query, Width = w, Height = h, Preload = preload, ReportErrors = true });
            using var s = new ThreeJsSession(o);
            r["loadSeconds"] = Math.Round(clock.Elapsed.TotalSeconds, 2);
            var mouse = new PointerKey(InputSource.Mouse, "mouse0");
            long seq = 0;
            int pausedDone = -1;
            for (; i < maxFrames; i++)
            {
                s.Frame(i);
                logs.AddRange(JsonDocument.Parse(s.Js.Call("takeLogs")).RootElement.EnumerateArray());
                state = s.Js.Call("evaluate", "globalThis.__shot ? __shot.state : 'none'").Trim('"');
                if (state == "done") { s.Drain(); s.Capture(png); s.Drain(); break; }
                if (state != "paused") continue;
                int at = int.Parse(s.Js.Call("evaluate", "__shot.frame"), System.Globalization.CultureInfo.InvariantCulture);
                if (at == pausedDone) continue;
                pausedDone = at;
                if (events.ValueKind == JsonValueKind.Object && events.TryGetProperty(at.ToString(System.Globalization.CultureInfo.InvariantCulture), out var list))
                {
                    foreach (var e in list.EnumerateArray())
                    {
                        string t = e.GetProperty("t").GetString();
                        float x = e.TryGetProperty("x", out var xv) ? xv.GetSingle() : 0, y = e.TryGetProperty("y", out var yv) ? yv.GetSingle() : 0;
                        var b = e.TryGetProperty("b", out var bv) ? bv.GetInt32() switch { 1 => PointerButton.Middle, 2 => PointerButton.Secondary, _ => PointerButton.Primary } : PointerButton.Primary;
                        switch (t)
                        {
                            case "move": s.Js.Pointer(new PointerSample(++seq, mouse, PointerEventKind.Move, new Vector2(x, y), b, w, h)); break;
                            case "down": s.Js.Pointer(new PointerSample(++seq, mouse, PointerEventKind.Down, new Vector2(x, y), b, w, h)); break;
                            case "up": s.Js.Pointer(new PointerSample(++seq, mouse, PointerEventKind.Up, new Vector2(x, y), b, w, h)); break;
                            // deltaY 100 per notch in the engine (Windows delta 120): dy -100 = one notch away from the user.
                            case "wheel": s.Js.Wheel((int)Math.Round(-e.GetProperty("dy").GetDouble() * 1.2), x, y); break;
                            case "key": s.Js.Key(e.GetProperty("down").GetBoolean(), e.GetProperty("key").GetString(), e.GetProperty("code").GetString()); break;
                            default: throw new InvalidOperationException("j9b-example: unknown input event " + t);
                        }
                    }
                }
                s.Js.Call("evaluate", "__shot.resume()");
            }
            r["frames"] = i;
            r["state"] = state;
            r["shotFrame"] = JsonDocument.Parse(s.Js.Call("evaluate", "globalThis.__shot ? __shot.frame : null")).RootElement;
            logs.AddRange(JsonDocument.Parse(s.Js.Call("takeLogs")).RootElement.EnumerateArray());
            var fin = JsonDocument.Parse(s.Js.Call("finish")).RootElement;
            r["pageNotes"] = fin.GetProperty("pageNotes");
            r["unknownGl"] = fin.GetProperty("unknown");
            r["title"] = fin.GetProperty("title");
            if (s.Backend.Unsupported() is { Length: > 0 } notes) r["glNotes"] = notes;
            if (s.Backend.SharedTargetMemory is { Targets: > 0 } st) r["discardedTargets"] = new Dictionary<string, object> { ["targets"] = st.Targets, ["ownBytes"] = st.OwnBytes, ["bytes"] = st.Bytes };
        }
        catch (Exception e)
        {
            r["frames"] = i;
            r["state"] = state;
            r["exception"] = e.Message;
        }
        r["seconds"] = Math.Round(clock.Elapsed.TotalSeconds, 2);
        r["console"] = logs;
        var firstError = logs.FirstOrDefault(l => l.GetProperty("level").GetString() == "error");
        if (firstError.ValueKind == JsonValueKind.Object) r["firstError"] = firstError.GetProperty("text").GetString();
        r["png"] = File.Exists(png) && state == "done" ? png : null;
        File.WriteAllText(args[4], J.Write(r));
        Console.WriteLine($"j9b-example {Path.GetFileName(html)}: {state} after {i} frames" + (r.TryGetValue("exception", out var ex) ? " EXCEPTION " + ex : "") + (r.TryGetValue("firstError", out var f) ? " ERROR " + f : ""));
        return state == "done" ? 0 : 1;
    }
}
