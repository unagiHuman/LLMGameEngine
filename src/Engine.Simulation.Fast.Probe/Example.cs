using Engine.Simulation.Fast;

namespace Engine.Simulation.Fast.Probe;

/// <summary>The minimal public example (spec/ecs-fast-path-v1.md section 8): 10,000 bees that steer to the swarm's
/// centre, on 4 threads, 64 ticks. Same code, same bits on 1 thread.</summary>
internal static class Example
{
    internal static int Run(bool describe)
    {
        var b = new FastWorldBuilder();
        var bee = b.Table("bee", 10_000);
        var px = bee.Float("px"); var py = bee.Float("py"); var vx = bee.Float("vx"); var vy = bee.Float("vy");
        b.System("swarm", bee.Handle, new Swarm(px, py, vx, vy), reads: [px, py, vx, vy], writes: [px, py, vx, vy]);
        using var world = b.Build(threads: 4);
        for (int i = 0; i < 10_000; i++)
        {
            var e = world.Create(bee.Handle);
            world.Set(e, px, i % 100 - 50f);
            world.Set(e, py, i / 100 - 50f);
            world.Set(e, vy, (i % 7) - 3f);
        }
        for (int tick = 0; tick < 64; tick++) world.Step();
        Console.WriteLine($"tick {world.Tick}, bee 0 at ({world.Current(px)[0]}, {world.Current(py)[0]}), save {world.Save().Length} bytes");
        if (describe) Console.WriteLine(world.Describe());   // the diagnostic entry: tables, columns, systems, tick, statistics
        return 0;
    }

    /// <summary>Prepare (one thread) finds the centre in row order; Run (each chunk, any thread) steers its own rows.</summary>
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
