using System.Diagnostics;
using System.Text;
using System.Text.Json;

internal static class Benchmark
{
    public static void Main(string[] args) => Console.WriteLine(Run(int.Parse(args[0])));

    internal static string Run(int count)
    {
        const int warm = 64, samples = 384;
        using var scene = new Scene(count);
        long[] step = new long[samples], write = new long[samples];
        scene.Update(0);
        long before = 0;
        for (int i = 0; i < warm + samples; i++)
        {
            if (i == warm) before = GC.GetAllocatedBytesForCurrentThread();
            if (scene.Update((i + 1.5) * Scene.Period) != 1) throw new InvalidOperationException();
            long t = Stopwatch.GetTimestamp();
            nint ptr = scene.Frame();
            long duration = Stopwatch.GetTimestamp() - t;
            if (ptr == 0) throw new InvalidOperationException();
            if (i < warm) continue;
            step[i - warm] = scene.Durations[0];
            write[i - warm] = duration;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        using var bytes = new MemoryStream();
        using var json = new Utf8JsonWriter(bytes);
        json.WriteStartObject();
        json.WriteString("runtime", Environment.Version.ToString());
        json.WriteNumber("threads", scene.Flock.World.Threads);
        json.WriteNumber("count", count);
        json.WriteNumber("tick", scene.Flock.World.Tick);
        json.WriteNumber("warmup", warm);
        json.WriteNumber("frequency", Stopwatch.Frequency);
        json.WriteNumber("allocatedBytes", allocated);
        json.WriteString("sha256", scene.Hash());
        json.WriteStartArray("step");
        foreach (long n in step) json.WriteNumberValue(n);
        json.WriteEndArray();
        json.WriteStartArray("write");
        foreach (long n in write) json.WriteNumberValue(n);
        json.WriteEndArray();
        json.WriteEndObject();
        json.Flush();
        return Encoding.UTF8.GetString(bytes.ToArray());
    }
}
