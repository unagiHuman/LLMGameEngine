using System.Diagnostics;
using System.Security.Cryptography;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Nodes;

if (args.Length != 4) throw new ArgumentException("game.dll replay.json output.json gpu:true|false");
var output = new JsonObject { ["status"] = "failed", ["cases"] = new JsonArray() };
var cases = (JsonArray)output["cases"]!;
output["productSha256"] = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(args[0])));
void Flush() => File.WriteAllText(args[2], output.ToJsonString(new() { WriteIndented = true }));
Flush();
try
{
    string assemblyPath = Path.GetFullPath(args[0]);
    // Use the SDK-built game's own dependency closure, without loading its Main method.
    AssemblyLoadContext.Default.Resolving += (_, name) =>
    {
        string path = Path.Combine(Path.GetDirectoryName(assemblyPath)!, name.Name + ".dll");
        return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
    };
    var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
    var entry = assembly.GetType("MiniGameEntry", true)!;
    var create = entry.GetMethod("Create", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)
        ?? throw new Exception("CONTRACT_FACTORY");
    var replay = JsonNode.Parse(File.ReadAllText(args[1]))!.AsObject();
    foreach (var item in replay["cases"]!.AsArray())
    {
        var spec = item!.AsObject();
        var result = new JsonObject { ["id"] = spec["id"]!.GetValue<string>(), ["passed"] = false };
        cases.Add(result);
        object? game = null;
        var stages = new JsonObject(); result["stageSeconds"] = stages;
        string activeStage = "Simulation";
        var timer = Stopwatch.StartNew();
        void Stage(string next)
        {
            stages[activeStage] = (stages[activeStage]?.GetValue<double>() ?? 0) + timer.Elapsed.TotalSeconds;
            activeStage = next; timer.Restart();
            result["activeStage"] = next;
            result["stageStartedAt"] = DateTimeOffset.UtcNow.ToString("O");
            Flush();
        }
        foreach (string name in new[] { "Simulation", "SaveRestore", "Capture", "Dispose" }) stages[name] = 0.0;
        Stage("Simulation");
        try
        {
            game = create.Invoke(null, null) ?? throw new Exception("CONTRACT_NULL");
            var type = game.GetType();
            object? Call(string name, Type[] types, params object[] values) =>
                (type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance, types)
                    ?? throw new Exception("CONTRACT_METHOD_" + name)).Invoke(game, values);
            JsonObject State(long tick)
            {
                string json = (string)(Call("Inspect", Type.EmptyTypes) ?? throw new Exception("CONTRACT_INSPECT"));
                if (json.Length > 65536) throw new Exception("STATE_LIMIT");
                using var strict = JsonDocument.Parse(json);
                if (strict.RootElement.ValueKind != JsonValueKind.Object || strict.RootElement.EnumerateObject().GroupBy(p => p.Name).Any(g => g.Count() > 1))
                    throw new Exception("STATE_OBJECT_OR_DUPLICATE");
                var state = JsonNode.Parse(json)!.AsObject();
                if (state["tick"]!.GetValue<long>() != tick) throw new Exception("TICK_PROGRESS");
                foreach (string name in new[] { "Tick", "Won", "Lost", "Score" })
                {
                    var prop = type.GetProperty(name) ?? throw new Exception("CONTRACT_PROPERTY_" + name);
                    string key = name.ToLowerInvariant();
                    if (JsonSerializer.SerializeToNode(prop.GetValue(game))!.ToJsonString() != state[key]!.ToJsonString())
                        throw new Exception("STATUS_MISMATCH_" + name);
                }
                if (state["won"]!.GetValue<bool>() && state["lost"]!.GetValue<bool>()) throw new Exception("CONFLICTING_OUTCOME");
                if (state["score"]!.GetValue<int>() < 0) throw new Exception("NEGATIVE_SCORE");
                return state;
            }
            void Expect(JsonObject state, JsonObject expected)
            {
                foreach (var pair in expected)
                {
                    var actual = state[pair.Key] ?? throw new Exception("MISSING_STATE_" + pair.Key);
                    if (pair.Value is JsonObject range)
                    {
                        double value = actual.GetValue<double>();
                        if (!double.IsFinite(value) || range["min"] is { } min && value < min.GetValue<double>()
                            || range["max"] is { } max && value > max.GetValue<double>()) throw new Exception("EXPECT_RANGE_" + pair.Key);
                    }
                    else if (!JsonNode.DeepEquals(actual, pair.Value)) throw new Exception("EXPECT_" + pair.Key);
                }
            }
            long tick = 0;
            result["ticks"] = 0;
            var state = State(tick);
            Expect(state, spec["initial"]!.AsObject());
            foreach (var part in spec["segments"]!.AsArray())
            {
                var step = part!.AsObject();
                int count = step["ticks"]!.GetValue<int>();
                if (count is < 1 or > 4096) throw new Exception("REPLAY_TICKS");
                for (int i = 0; i < count; i++)
                {
                    Call("Step", [typeof(int), typeof(int), typeof(bool), typeof(bool)],
                        step["x"]?.GetValue<int>() ?? 0, step["z"]?.GetValue<int>() ?? 0,
                        step["primary"]?.GetValue<bool>() ?? false, step["reset"]?.GetValue<bool>() ?? false);
                    state = State(++tick);
                    result["ticks"] = tick;
                }
                if (step["expect"] is JsonObject expected) Expect(state, expected);
                if (step["saveRestore"]?.GetValue<bool>() == true)
                {
                    Stage("SaveRestore");
                    byte[] saved = (byte[])Call("Save", Type.EmptyTypes)!;
                    if (saved.Length is < 1 or > 1048576) throw new Exception("SAVE_SIZE");
                    string before = state.ToJsonString();
                    Call("Step", [typeof(int), typeof(int), typeof(bool), typeof(bool)], 0, 0, false, false);
                    State(tick + 1);
                    Call("Load", [typeof(byte[])], saved);
                    state = State(tick);
                    if (state.ToJsonString() != before || !saved.SequenceEqual((byte[])Call("Save", Type.EmptyTypes)!)) throw new Exception("SAVE_RESTORE_STATE");
                    Stage("Simulation");
                }
            }
            result["ticks"] = tick;
            result["final"] = state.DeepClone();
            Expect(state, spec["final"]!.AsObject());
            result["capture"] = spec["capture"]?.GetValue<bool>() != true
                ? "not requested by this replay case"
                : bool.Parse(args[3]) ? "requested: not completed" : "unverified: GPU check not requested";
            if (bool.Parse(args[3]) && spec["capture"]?.GetValue<bool>() == true)
            {
                Stage("Capture");
                string path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[2]))!, spec["id"]!.GetValue<string>() + ".ppm");
                Call("CapturePpm", [typeof(string)], path);
                ValidatePpm(path);
                result["capture"] = "passed: nonblack, nonsolid RGB8 capture";
            }
            result["passed"] = true;
        }
        catch (Exception e) { result["error"] = (e is TargetInvocationException ? e.InnerException ?? e : e).Message; }
        finally { Stage("Dispose"); try { (game as IDisposable)?.Dispose(); } catch (Exception e) { result["passed"] = false; result["disposeError"] = e.Message; } finally { Stage("Completed"); } }
    }
    output["status"] = cases.Count > 0 && cases.All(c => c!["passed"]!.GetValue<bool>()) ? "passed" : "failed";
}
catch (Exception e) { output["error"] = e.ToString(); }
File.WriteAllText(args[2], output.ToJsonString(new() { WriteIndented = true }));
return output["status"]!.GetValue<string>() == "passed" ? 0 : 1;

static void ValidatePpm(string path)
{
    var file = new FileInfo(path);
    if (!file.Exists || file.Length is < 16 or > 16777216) throw new Exception("CAPTURE_SIZE");
    byte[] bytes = File.ReadAllBytes(path);
    int cursor = 0;
    string Token()
    {
        while (cursor < bytes.Length && bytes[cursor] is 9 or 10 or 13 or 32) cursor++;
        int start = cursor;
        while (cursor < bytes.Length && bytes[cursor] is not (9 or 10 or 13 or 32)) cursor++;
        return System.Text.Encoding.ASCII.GetString(bytes, start, cursor - start);
    }
    if (Token() != "P6" || !int.TryParse(Token(), out int width) || !int.TryParse(Token(), out int height)
        || width is < 64 or > 4096 || height is < 64 or > 4096 || Token() != "255") throw new Exception("CAPTURE_HEADER");
    if (cursor >= bytes.Length || bytes[cursor++] != 10 || bytes.Length - cursor != (long)width * height * 3) throw new Exception("CAPTURE_PAYLOAD");
    var colors = new HashSet<int>(); long lit = 0;
    for (; cursor < bytes.Length; cursor += 3)
    {
        int color = bytes[cursor] << 16 | bytes[cursor + 1] << 8 | bytes[cursor + 2];
        colors.Add(color);
        if (bytes[cursor] + bytes[cursor + 1] + bytes[cursor + 2] > 24) lit++;
    }
    if (colors.Count < 16 || lit < (long)width * height / 100) throw new Exception("CAPTURE_BLACK_OR_SOLID");
}
