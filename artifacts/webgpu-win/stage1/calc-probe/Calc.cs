using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Physics.SoftStep;
using Engine.Simulation.Fast;

internal static class Calc
{
    public static void Main(string[] args) => Console.WriteLine(Run(args.Length == 0 ? 0 : int.Parse(args[0])));

    [UnmanagedCallersOnly(EntryPoint = "calc_run")]
    public static nint Export(int mode) => Marshal.StringToCoTaskMemUTF8(Run(mode));

    [UnmanagedCallersOnly(EntryPoint = "calc_free")]
    public static void Free(nint value) => Marshal.FreeCoTaskMem(value);

    // 0 measures; -1 traces every save; positive values dump one tick for comparison.
    private static string Run(int mode)
    {
        using var output = new MemoryStream();
        using var json = new Utf8JsonWriter(output);
        json.WriteStartObject();
        json.WriteString("runtime", RuntimeInformation.FrameworkDescription);
        json.WriteString("version", Environment.Version.ToString());
        json.WriteString("architecture", RuntimeInformation.ProcessArchitecture.ToString());
        json.WriteBoolean("vector128", Vector128.IsHardwareAccelerated);
        json.WriteNumber("frequency", Stopwatch.Frequency);
        try
        {
            using var ev = new AutoResetEvent(false);
            json.WriteBoolean("autoResetEvent", true);
        }
        catch (Exception ex) { json.WriteString("autoResetEventError", ex.ToString()); }
        foreach (string scene in new[] { "swarm", "cube" })
        {
            json.WriteStartObject(scene);
            try
            {
                if (scene == "swarm") Bees(json, mode);
                else Cube(json, mode);
            }
            catch (Exception ex) { json.WriteString("error", ex.ToString()); }
            json.WriteEndObject();
        }
        json.WriteEndObject();
        json.Flush();
        return Encoding.UTF8.GetString(output.ToArray());
    }

    private static void Measure(Utf8JsonWriter json, int mode, int count, Action step,
        Func<byte[]> save, Func<int> threads, Action<int>? prepare = null)
    {
        long[] elapsed = new long[count];
        string[] trace = mode == -1 ? new string[count] : [];
        for (int tick = 0; tick < count; tick++)
        {
            prepare?.Invoke(tick);
            long start = Stopwatch.GetTimestamp();
            step();
            elapsed[tick] = Stopwatch.GetTimestamp() - start;
            if (mode == -1) trace[tick] = Convert.ToHexString(SHA256.HashData(save()));
            if (mode == tick + 1) json.WriteBase64String("bytes", save());
        }
        json.WriteNumber("threads", threads());
        json.WriteNumber("ticks", count);
        byte[] state = save();
        json.WriteNumber("saveBytes", state.Length);
        json.WriteString("sha256", Convert.ToHexString(SHA256.HashData(state)));
        if (mode == -1)
        {
            json.WriteStartArray("trace");
            foreach (string hash in trace) json.WriteStringValue(hash);
            json.WriteEndArray();
        }
        if (mode != 0) return;
        json.WriteStartArray("rawTicks");
        foreach (long ticks in elapsed) json.WriteNumberValue(ticks);
        json.WriteEndArray();
        Array.Sort(elapsed);
        double us = 1e6 / Stopwatch.Frequency;
        json.WriteNumber("medianUs", (elapsed[(count - 1) / 2] + elapsed[count / 2]) * 0.5 * us);
        json.WriteNumber("p95Us", elapsed[(count * 95 + 99) / 100 - 1] * us);
        json.WriteNumber("maxUs", elapsed[^1] * us);
    }

    // Engine.Simulation.Fast.Probe/Example.cs
    private static void Bees(Utf8JsonWriter json, int mode)
    {
        var b = new FastWorldBuilder();
        var bee = b.Table("bee", 10_000);
        var px = bee.Float("px"); var py = bee.Float("py"); var vx = bee.Float("vx"); var vy = bee.Float("vy");
        b.System("swarm", bee.Handle, new Swarm(px, py, vx, vy), reads: [px, py, vx, vy], writes: [px, py, vx, vy]);
        using var world = b.Build(threads: 1);
        for (int i = 0; i < 10_000; i++)
        {
            var e = world.Create(bee.Handle);
            world.Set(e, px, i % 100 - 50f);
            world.Set(e, py, i / 100 - 50f);
            world.Set(e, vy, (i % 7) - 3f);
        }
        Measure(json, mode, 64, world.Step, world.Save, () => world.Threads);
    }

    // Engine.Physics.SoftStep.Probe/Example.cs
    private static void Cube(Utf8JsonWriter json, int mode)
    {
        var world = new SoftWorld(new SoftWorldSettings { Gravity = new(0f, -9.81f, 0f) },
            [new SoftPlane(1, SoftVector3.UnitY, 0f, SoftMaterial.Default)]);

        // A 0.5 m cube of 2 kg, dropped from 3 m with a little spin, and a static step.
        world.AddBody(SoftBodyDefinition.Box(10, new(0.25f, 0.25f, 0.25f), 2f, SoftMaterial.Default),
            new SoftBodyState(new(0f, 3f, 0f), SoftQuaternion.FromAxisAngle(new(0f, 0f, 1f), 0.3f), default, new(0f, 1f, 0f)));
        world.AddBody(SoftBodyDefinition.StaticBox(11, new(1f, 0.1f, 1f), SoftMaterial.Default), SoftBodyState.At(new(2.5f, 0.1f, 0f)));
        Measure(json, mode, 128, () => world.Step(), world.Save, () => world.LastStatistics.Workers,
            tick => { if (tick == 64) world.ApplyLinearImpulse(10, new(1f, 0f, 0f)); });
    }

    private sealed class Swarm(FastColumn<float> px, FastColumn<float> py, FastColumn<float> vx, FastColumn<float> vy) : IFastSystem
    {
        private float cx, cy;

        public void Prepare(in FastSystemContext ctx)
        {
            var x = ctx.Read(px); var y = ctx.Read(py);
            float sx = 0f, sy = 0f;
            for (int i = 0; i < x.Length; i++) { sx += x[i]; sy += y[i]; }
            cx = sx / x.Length; cy = sy / x.Length;
        }

        public void Run(in FastChunk c)
        {
            var x = c.Read(px); var y = c.Read(py); var u = c.Read(vx); var v = c.Read(vy);
            var ox = c.Write(px); var oy = c.Write(py); var ou = c.Write(vx); var ov = c.Write(vy);
            const float dt = 1f / 64f;
            for (int r = 0; r < c.Count; r++)
            {
                int i = c.Start + r;
                float nu = (u[i] + (cx - x[i]) * 0.5f * dt) * 0.99f, nv = (v[i] + (cy - y[i]) * 0.5f * dt) * 0.99f;
                ou[r] = nu; ov[r] = nv; ox[r] = x[i] + nu * dt; oy[r] = y[i] + nv * dt;
            }
        }
    }
}
