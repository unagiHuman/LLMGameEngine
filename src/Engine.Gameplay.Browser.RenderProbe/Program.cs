using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Browser;
using TemplateExports = BrowserRenderGameTemplate.BrowserExports;

internal static unsafe class Program
{
    private static readonly List<(string Name, bool Passed)> Checks = [];
    private static void Check(string name, bool passed) => Checks.Add((name, passed));
    private static bool Reject(Action action, string code)
    {
        try { action(); return false; }
        catch (GameException error) { return error.Code == code; }
    }
    private static BrowserRenderProposal ReadProposal(string json) =>
        JsonSerializer.Deserialize(json, BrowserRenderJson.Default.BrowserRenderProposal)
        ?? throw new GameException("PROBE_PROPOSAL_NULL");
    private static float[] Camera()
    {
        var values = new float[52];
        values[0] = values[5] = values[10] = values[15] = 1;
        values[16] = values[21] = values[26] = values[31] = 1;
        values[38] = -1; values[39] = 1; values[40] = 1;
        values[35] = values[43] = 1; values[49] = 1; values[51] = .001f;
        return values;
    }
    private static BrowserRenderInput Input() => new(.1, [new("move", .25f)], Camera());

    private sealed class Module : IBrowserRenderGame
    {
        public string InitialState => "0";
        public int Calls;
        public Func<BrowserRenderInput, BrowserRenderUpdate>? Override;
        public BrowserRenderUpdate Update(string acceptedState, BrowserRenderInput input)
        {
            Calls++;
            if (Override is { } callback) return callback(input);
            return new((int.Parse(acceptedState, System.Globalization.CultureInfo.InvariantCulture) + 1)
                .ToString(System.Globalization.CultureInfo.InvariantCulture), null, [], []);
        }
    }

    private static string Managed(string output)
    {
        var module = new Module();
        using var host = new BrowserRenderGame(module);
        string initial = host.AcceptedState;
        string first = host.Prepare(Input()); var proposal = ReadProposal(first);
        Check("prepare-does-not-accept-state-or-clock", proposal.SchemaVersion == 1 && proposal.Sequence == 1
            && proposal.Tick == 1 && proposal.TimeSeconds == .1 && proposal.State == "1"
            && host.AcceptedState == initial && host.AcceptedTick == 0 && host.AcceptedTimeSeconds == 0);
        Check("pending-blocks-prepare-dispose-and-wrong-ack", Reject(() => host.Prepare(Input()), "BROWSER_RENDER_PENDING")
            && Reject(host.Dispose, "BROWSER_RENDER_PENDING") && Reject(() => host.Commit(2), "BROWSER_RENDER_SEQUENCE")
            && host.ProposalJson == first && host.AcceptedState == initial);
        long before = GC.GetAllocatedBytesForCurrentThread(); host.Commit(1);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check("commit-swaps-clock-state-without-allocation", allocated == 0 && host.AcceptedState == "1"
            && host.AcceptedSequence == 1 && host.AcceptedTick == 1 && host.AcceptedTimeSeconds == .1 && host.PendingSequence is null);
        string second = host.Prepare(Input()); host.Discard(2);
        var third = ReadProposal(host.Prepare(Input()));
        Check("discard-retains-accepted-and-retry-has-fresh-sequence", host.AcceptedState == "1" && host.AcceptedTick == 1
            && host.AcceptedTimeSeconds == .1 && third.Sequence == 3 && third.Tick == 2 && third.TimeSeconds == .2
            && Reject(() => host.Commit(2), "BROWSER_RENDER_SEQUENCE"));
        host.Discard(3);

        int calls = module.Calls;
        bool invalidInput = Reject(() => host.Prepare(Input() with { DeltaSeconds = .100001 }), "BROWSER_RENDER_DELTA_SECONDS")
            && Reject(() => host.Prepare(Input() with { DeltaSeconds = double.NaN }), "BROWSER_RENDER_DELTA_SECONDS")
            && Reject(() => host.Prepare(Input() with { Input = [new("move", 1), new("move", 0)] }), "BROWSER_RENDER_INPUT_VALUE")
            && Reject(() => host.Prepare(Input() with { Input = [new("move", float.PositiveInfinity)] }), "BROWSER_RENDER_INPUT_VALUE")
            && Reject(() => host.Prepare(Input() with { FrameUniform = [0] }), "BROWSER_RENDER_FRAME_UNIFORM");
        Check("invalid-input-is-rejected-before-module", invalidInput && module.Calls == calls && host.AcceptedState == "1" && host.PendingSequence is null);
        string inputJson = JsonSerializer.Serialize(Input(), BrowserRenderJson.Default.BrowserRenderInput);
        Check("strict-input-json-required-unknown-duplicate", Reject(() => host.PrepareJson("{}"), "BROWSER_RENDER_INPUT_JSON")
            && Reject(() => host.PrepareJson(inputJson.Replace(",\"value\":0.25", "", StringComparison.Ordinal)), "BROWSER_RENDER_INPUT_JSON")
            && Reject(() => host.PrepareJson(inputJson.Replace("\"name\":\"move\",", "", StringComparison.Ordinal)), "BROWSER_RENDER_INPUT_JSON")
            && Reject(() => host.PrepareJson(inputJson.Replace("\"deltaSeconds\":0.1", "\"deltaSeconds\":0.1,\"unknown\":0", StringComparison.Ordinal)), "BROWSER_RENDER_INPUT_JSON")
            && Reject(() => host.PrepareJson(inputJson.Replace("\"deltaSeconds\":0.1", "\"deltaSeconds\":0.1,\"deltaSeconds\":0", StringComparison.Ordinal)), "JSON_DUPLICATE_PROPERTY"));

        module.Override = _ => throw new GameException("FIXTURE_MODULE_FAILURE");
        Check("module-failure-keeps-accepted-state-and-clock", Reject(() => host.Prepare(Input()), "FIXTURE_MODULE_FAILURE")
            && host.AcceptedState == "1" && host.AcceptedTick == 1 && host.AcceptedSequence == 1 && host.PendingSequence is null);
        module.Override = _ => new("bad", null, [new(0, new float[40])], []);
        bool invalidOutput = Reject(() => host.Prepare(Input()), "BROWSER_RENDER_INSTANCE_ID");
        module.Override = _ => new("bad", null, [], [new("pass", "gain", [float.NaN])]);
        invalidOutput &= Reject(() => host.Prepare(Input()), "BROWSER_RENDER_UNIFORM");
        module.Override = _ => new("bad", null, [], [new("pass", "gain", [1]), new("pass", "gain", [2])]);
        invalidOutput &= Reject(() => host.Prepare(Input()), "BROWSER_RENDER_UNIFORM");
        module.Override = _ => new("\0", null, [], []);
        invalidOutput &= Reject(() => host.Prepare(Input()), "BROWSER_RENDER_STATE_NUL");
        module.Override = _ => new("\ud800", null, [], []);
        invalidOutput &= Reject(() => host.Prepare(Input()), "BROWSER_RENDER_STATE_BOUNDS");
        Check("invalid-candidate-keeps-accepted-state", invalidOutput && host.AcceptedState == "1" && host.PendingSequence is null);

        int beforeLimits = module.Calls;
        bool limits = Reject(() => host.Prepare(Input() with { Input = Enumerable.Range(0, 33).Select(i => new BrowserRenderValue("i" + i, 0)).ToArray() }), "BROWSER_RENDER_INPUT_BOUNDS");
        limits &= module.Calls == beforeLimits;
        module.Override = _ => new("bad", null, Enumerable.Range(1, 33).Select(i => new BrowserRenderInstance((uint)i, new float[40])).ToArray(), []);
        limits &= Reject(() => host.Prepare(Input()), "BROWSER_RENDER_INSTANCE_BOUNDS");
        module.Override = _ => new("bad", null, [], Enumerable.Range(0, 97).Select(i => new BrowserRenderUniform("pass", "u" + i, [0])).ToArray());
        limits &= Reject(() => host.Prepare(Input()), "BROWSER_RENDER_UNIFORM_BOUNDS");
        Check("input-instance-uniform-capacities-preserve-state", limits && host.AcceptedState == "1" && host.PendingSequence is null);

        module.Override = _ => new(new string('a', BrowserRenderGame.MaximumUtf8Bytes + 1), null, [], []);
        bool stateBound = Reject(() => host.Prepare(Input()), "BROWSER_RENDER_STATE_BOUNDS");
        module.Override = _ => new(new string('\n', BrowserRenderGame.MaximumUtf8Bytes / 2), null, [], []);
        Check("state-and-serialized-proposal-byte-limits", stateBound && Reject(() => host.Prepare(Input()), "BROWSER_RENDER_PROPOSAL_BOUNDS")
            && host.AcceptedState == "1" && host.PendingSequence is null);

        var instanceValues = new float[40]; var uniformValues = new float[] { 2, 3 };
        var outputFrame = Camera();
        module.Override = input =>
        {
            input.FrameUniform[0] = 99;
            return new("owned", outputFrame, [new(7, instanceValues)], [new("color", "gain", uniformValues)]);
        };
        var sourceInput = Input(); string owned = host.Prepare(sourceInput);
        instanceValues[0] = uniformValues[0] = outputFrame[0] = 777;
        var copied = ReadProposal(owned);
        Check("module-input-and-candidate-arrays-owned-before-publication", sourceInput.FrameUniform[0] == 1
            && copied.FrameUniform![0] == 1 && copied.Instances[0].Values[0] == 0 && copied.Uniforms[0].Values[0] == 2
            && host.ProposalJson == owned && host.AcceptedState == "1");
        host.Discard(copied.Sequence);
        Check("source-generated-proposal-roundtrip", JsonSerializer.Serialize(copied, BrowserRenderJson.Default.BrowserRenderProposal) == owned);
        File.WriteAllText(Path.Combine(output, "owned-proposal.json"), owned);
        File.WriteAllText(Path.Combine(output, "input.json"), inputJson);
        File.WriteAllText(Path.Combine(output, "proposal.json"), first);
        _ = second;
        return inputJson;
    }

    private static string PointerText(nint pointer) => pointer == 0 ? "" : Marshal.PtrToStringUTF8(pointer)!;
    private static string CAbi(string inputJson)
    {
        delegate* unmanaged<int> init = &TemplateExports.Initialize, sequence = &TemplateExports.Sequence, dispose = &TemplateExports.Dispose;
        delegate* unmanaged<byte*, int, int> prepare = &TemplateExports.Prepare;
        delegate* unmanaged<nint> proposal = &TemplateExports.Proposal, state = &TemplateExports.State, error = &TemplateExports.Error;
        delegate* unmanaged<int, int> commit = &TemplateExports.Commit, discard = &TemplateExports.Discard;
        delegate* unmanaged<int, nint> alloc = &TemplateExports.Allocate;
        delegate* unmanaged<nint, void> free = &TemplateExports.Free;
        byte[] bytes = Encoding.UTF8.GetBytes(inputJson); nint input = alloc(bytes.Length + 1);
        if (input == 0) throw new GameException("PROBE_ALLOCATION");
        try
        {
            bytes.CopyTo(new Span<byte>((void*)input, bytes.Length));
            bool initialized = init() == 1 && PointerText(state()) == "0" && prepare((byte*)input, bytes.Length) == 1;
            int firstSequence = sequence(); nint pointer = proposal(); string first = PointerText(pointer);
            var value = ReadProposal(first);
            Check("actual-c-abi-factory-and-proposal", initialized && firstSequence == 1 && value.State == "1"
                && value.Tick == 1 && value.TimeSeconds == .1 && value.FrameUniform!.SequenceEqual(Camera()));
            bool blocked = init() == 0 && PointerText(error()) == "BROWSER_RENDER_PENDING"
                && dispose() == 0 && PointerText(error()) == "BROWSER_RENDER_PENDING" && commit(99) == 0;
            _ = state(); _ = error();
            Check("actual-c-abi-pending-and-dedicated-proposal-pointer", blocked && pointer == proposal() && PointerText(pointer) == first && sequence() == firstSequence);
            long before = GC.GetAllocatedBytesForCurrentThread(); int accepted = commit(firstSequence);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Check("actual-c-abi-commit-allocation-free", accepted == 1 && allocated == 0 && sequence() == 0 && proposal() == 0 && PointerText(state()) == "1");
            bool retry = prepare((byte*)input, bytes.Length) == 1; int secondSequence = sequence();
            retry &= discard(secondSequence) == 1 && PointerText(state()) == "1" && prepare((byte*)input, bytes.Length) == 1;
            int thirdSequence = sequence();
            retry &= thirdSequence > secondSequence && commit(secondSequence) == 0 && PointerText(state()) == "1" && discard(thirdSequence) == 1;
            Check("actual-c-abi-discard-and-stale-ack", retry);
            ((byte*)input)[0] = 0xff;
            Check("actual-c-abi-invalid-utf8-keeps-state", prepare((byte*)input, 1) == 0 && PointerText(error()) == "BROWSER_RENDER_INPUT_UTF8"
                && PointerText(state()) == "1" && sequence() == 0);
            Check("actual-c-abi-dispose-reinitializes-factory", dispose() == 1 && sequence() == 0 && init() == 1 && PointerText(state()) == "0" && dispose() == 1);
            return first;
        }
        finally { free(input); }
    }

    private static int Main(string[] args)
    {
        try
        {
            int index = Array.IndexOf(args, "--output");
            if (index < 0 || index + 1 >= args.Length) throw new GameException("CLI_ARGUMENT_--output");
            string output = Path.GetFullPath(args[index + 1]); GameFormat.NewDirectory(output);
            string input = Managed(output); string templateProposal = CAbi(input);
            int failed = Checks.Count(c => !c.Passed);
            using var stream = File.Create(Path.Combine(output, "coreclr.json"));
            using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("runtime", "CoreCLR");
            writer.WriteString("status", failed == 0 ? "passed" : "failed"); writer.WriteNumber("checks", Checks.Count); writer.WriteNumber("failed", failed);
            writer.WritePropertyName("templateProposal"); writer.WriteRawValue(templateProposal);
            writer.WriteStartArray("results"); foreach (var check in Checks) { writer.WriteStartObject(); writer.WriteString("name", check.Name); writer.WriteBoolean("passed", check.Passed); writer.WriteEndObject(); } writer.WriteEndArray(); writer.WriteEndObject();
            Console.WriteLine($"Browser render game CoreCLR / C ABI: {Checks.Count - failed}/{Checks.Count} passed");
            foreach (var check in Checks.Where(c => !c.Passed)) Console.Error.WriteLine(check.Name);
            return failed == 0 ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
