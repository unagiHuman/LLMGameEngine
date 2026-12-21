using System.Diagnostics;
using System.Security.Cryptography;
using Engine.Js.Ecs.Fast;
using GuineaHerd;

internal sealed class Trial : IDisposable
{
    readonly Options options;
    readonly Tape tape;
    readonly Pasture game;
    readonly FastRenderBridge bridge;
    readonly bool tour;
    readonly List<Command> commands = [];
    readonly List<long> step = [], write = [];
    readonly List<(int tick, string hash)> hashes = [];
    int finish, bridgeTicks, ballTicks, savedTick;
    internal byte[]? Saved;
    internal int Tick => commands.Count;
    internal Trial(int count)
    {
        tour = count == 0;
        options = new Options(tour
            ? ["--scene","run","--auto","--start","30000","--threads","1"]
            : ["--scene","run","--auto","stride","--start",count.ToString(),"--threads","1"]);
        game = Create();
        tape = new Tape(options);
        bridge = game.Render();
        bridge.WriteThreads = 1;
        bridge.Rebuild();
    }

    Pasture Create() => new(options.Threads, options.Start, false, options.From, options.Count, options.SimLod);
    static string Hash(byte[] state) => Convert.ToHexString(SHA256.HashData(state));

    internal bool Advance()
    {
        var cmd = tape.Next(game, default);
        long start = Stopwatch.GetTimestamp();
        game.Step(cmd, true);
        long split = Stopwatch.GetTimestamp();
        bridge.Snapshot();
        bridge.Sync();
        bridge.Write(.5f);
        long end = Stopwatch.GetTimestamp();
        step.Add(split - start);
        write.Add(end - split);
        commands.Add(cmd);
        int mode = (int)game.Get(game.H.Mode);
        if (mode == 1) bridgeTicks++;
        if (mode == 2) ballTicks++;
        if (game.Page is Chapter.Results or Chapter.Lost) finish++;
        bool done = tour ? finish >= 200 || Tick == 135 * Tuning.Hz : Tick == 448;
        if (Tick % 64 == 0 || done)
        {
            var state = game.Save();
            hashes.Add((Tick, Hash(state)));
            if (tour && mode == 2 && game.Get(game.H.Air) > .66f && Saved is null)
            {
                Saved = state;
                savedTick = Tick;
            }
        }
        return done;
    }

    Pasture? copy;
    int replayTick;
    readonly List<(int tick, string hash)> local = [], imported = [];
    List<(int tick, string hash)>? replay;

    internal void Load(byte[]? external = null)
    {
        byte[] state = external ?? Saved ?? throw new InvalidOperationException("保存点なし");
        replay = external is null ? local : imported;
        copy = Create();
        copy.Load(state);
        replayTick = savedTick;
        replay.Add((savedTick, Hash(copy.Save())));
    }

    internal bool Replay()
    {
        copy!.Step(commands[replayTick++]);
        if (replayTick % 64 == 0 || replayTick == Tick)
            replay!.Add((replayTick, Hash(copy.Save())));
        if (replayTick < Tick) return false;
        copy.Dispose();
        copy = null;
        return true;
    }

    internal string Result(long firstUs = 0, long peakBytes = 0)
    {
        using var bytes = new MemoryStream();
        using var json = new System.Text.Json.Utf8JsonWriter(bytes);
        json.WriteStartObject();
        json.WriteString("runtime", Environment.Version.ToString());
        json.WriteString("route", tape.Route);
        json.WriteNumber("start", options.Start);
        json.WriteNumber("threads", game.W.Threads);
        json.WriteNumber("writeThreads", bridge.WriteThreads);
        json.WriteNumber("tick", Tick);
        json.WriteNumber("warmup", tour ? 0 : 64);
        json.WriteNumber("finalCount", game.N);
        json.WriteNumber("bridgeTicks", bridgeTicks);
        json.WriteNumber("ballTicks", ballTicks);
        json.WriteNumber("wallHits", game.Dam.Hits);
        json.WriteString("page", game.Page.ToString());
        json.WriteNumber("goal", game.Get(game.H.Goal));
        json.WriteNumber("finish", finish);
        json.WriteNumber("frequency", Stopwatch.Frequency);
        json.WriteNumber("firstUs", firstUs);
        json.WriteNumber("peakBytes", peakBytes);
        json.WriteNumber("savedTick", savedTick);
        json.WriteNumber("savedBytes", Saved?.Length ?? 0);
        void Times(string key, List<long> values)
        {
            json.WriteStartArray(key);
            foreach (var n in values) json.WriteNumberValue(n);
            json.WriteEndArray();
        }
        void States(string key, List<(int tick, string hash)> values)
        {
            json.WriteStartObject(key);
            foreach (var item in values) json.WriteString(item.tick.ToString(), item.hash);
            json.WriteEndObject();
        }
        Times("step", step);
        Times("bridge", write);
        States("hashes", hashes);
        States("local", local);
        States("imported", imported);
        json.WriteEndObject();
        json.Flush();
        return System.Text.Encoding.UTF8.GetString(bytes.ToArray());
    }

    public void Dispose()
    {
        copy?.Dispose();
        bridge.Dispose();
        tape.Dispose();
        game.Dispose();
    }
}
