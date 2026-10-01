using System.Collections.ObjectModel;
using System.Globalization;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Course;

/// <summary>
/// W11 bounded kinematic traversal. Static three-axis swept boxes, point-foot support and fixed recorded inputs.
/// This is not a general contact solver. Terminal collision records the attempted endpoint, not time-of-impact placement.
/// </summary>
public sealed class CourseSession
{
    private readonly string scenePath;
    private readonly string inputPath;
    public CourseSession(string scenePath, string inputPath)
    {
        this.scenePath = scenePath; this.inputPath = inputPath;
        Scene = CourseCompiler.RequireScene(CourseCommands.ReadText(scenePath, CourseSchema.MaximumSourceBytes));
        Input = CourseCompiler.CompileInput(CourseCommands.ReadText(inputPath, CourseSchema.MaximumInputBytes));
        State = MakeState(0, Scene.Player.Initial, "RUNNING", null, null, null);
    }
    internal CourseSession(CourseScene scene, CourseInputTape input)
    {
        scenePath = ""; inputPath = ""; Scene = scene; Input = input;
        State = MakeState(0, Scene.Player.Initial, "RUNNING", null, null, null);
    }
    public CourseScene Scene { get; private set; }
    public CourseInputTape Input { get; private set; }
    public CourseState State { get; private set; }
    public bool IsPlaying { get; private set; }
    public void Play() => IsPlaying = State.Status == "RUNNING";
    public void Pause() => IsPlaying = false;
    public bool Advance()
    {
        if (!IsPlaying || State.Status != "RUNNING") return false;
        Step(); return true;
    }
    public CourseState CaptureState() => State;
    public void Reset() { IsPlaying = false; State = MakeState(0, Scene.Player.Initial, "RUNNING", null, null, null); }
    public void Reload()
    {
        var candidateScene = CourseCompiler.RequireScene(CourseCommands.ReadText(scenePath, CourseSchema.MaximumSourceBytes));
        var candidateInput = CourseCompiler.CompileInput(CourseCommands.ReadText(inputPath, CourseSchema.MaximumInputBytes));
        Scene = candidateScene; Input = candidateInput; Reset();
    }
    public CourseState Step()
    {
        if (State.Status != "RUNNING") return State;
        var input = Input.Steps[State.Tick];
        if (input.DeltaX < -CourseSchema.MaximumDeltaRaw || input.DeltaX > CourseSchema.MaximumDeltaRaw ||
            input.DeltaZ < -CourseSchema.MaximumDeltaRaw || input.DeltaZ > CourseSchema.MaximumDeltaRaw)
            throw new CourseValidationException("COURSE_INPUT_RANGE");
        var tick = checked(State.Tick + 1);
        var position = new Vec3Raw(checked(State.Player.X + input.DeltaX), State.Player.Y, checked(State.Player.Z + input.DeltaZ));
        CourseBox? hit = null; Fraction? entry = null;
        foreach (var box in Scene.Boxes)
        {
            if (box.Kind != "obstacle" && (box.Kind != "door" || box.Open)) continue;
            var half = new Vec3Raw(checked(box.HalfExtents.X + Scene.Player.Half.X), checked(box.HalfExtents.Y + Scene.Player.Half.Y), checked(box.HalfExtents.Z + Scene.Player.Half.Z));
            if (Swept(State.Player, position, box.Center, half, out var candidateEntry) &&
                (entry is null || candidateEntry.CompareTo(entry.Value) < 0))
            { hit = box; entry = candidateEntry; }
            // Scene.Boxes is UUID-ordered; equal times retain the first stable UUID.
        }
        string status = "RUNNING"; string? failure = null; string? entity = null;
        if (hit is not null) { status = failure = hit.Kind == "door" ? "DOOR" : "OBSTACLE"; entity = hit.Id.ToString(); }
        else if (!Supported(position))
        {
            position = position with { Y = checked(position.Y - Fix64.Scale) };
            status = failure = "FALL";
        }
        else if (Scene.Boxes.Any(box => box.Kind == "goal" && Inside(position, box.Center, box.HalfExtents))) status = "SUCCESS";
        else if (tick == Input.Steps.Count) status = failure = "TIMEOUT";
        var candidate = MakeState(tick, position, status, failure, entity, failure is null ? null : tick);
        State = candidate;
        if (status != "RUNNING") IsPlaying = false;
        return State;
    }
    private bool Supported(Vec3Raw position)
    {
        var feet = checked(position.Y - Scene.Player.Half.Y);
        return Scene.Boxes.Any(box => (box.Kind is "support" or "bridge") &&
            feet == checked(box.Center.Y + box.HalfExtents.Y) &&
            position.X >= checked(box.Center.X - box.HalfExtents.X) && position.X <= checked(box.Center.X + box.HalfExtents.X) &&
            position.Z >= checked(box.Center.Z - box.HalfExtents.Z) && position.Z <= checked(box.Center.Z + box.HalfExtents.Z));
    }
    private static bool Inside(Vec3Raw position, Vec3Raw center, Vec3Raw half) =>
        position.X >= checked(center.X - half.X) && position.X <= checked(center.X + half.X) &&
        position.Y >= checked(center.Y - half.Y) && position.Y <= checked(center.Y + half.Y) &&
        position.Z >= checked(center.Z - half.Z) && position.Z <= checked(center.Z + half.Z);
    private static bool Swept(Vec3Raw start, Vec3Raw end, Vec3Raw center, Vec3Raw half, out Fraction entry)
    {
        entry = new(0, 1); var exit = new Fraction(1, 1);
        return Slab(start.X, end.X, center.X, half.X, ref entry, ref exit) &&
            Slab(start.Y, end.Y, center.Y, half.Y, ref entry, ref exit) &&
            Slab(start.Z, end.Z, center.Z, half.Z, ref entry, ref exit);
    }
    private static bool Slab(long start, long end, long center, long half, ref Fraction entry, ref Fraction exit)
    {
        var low = checked(center - half); var high = checked(center + half);
        Int128 delta = (Int128)end - start;
        if (delta == 0) return start >= low && start <= high;
        var first = new Fraction((Int128)low - start, delta); var last = new Fraction((Int128)high - start, delta);
        if (first.CompareTo(last) > 0) (first, last) = (last, first);
        if (first.CompareTo(entry) > 0) entry = first;
        if (last.CompareTo(exit) < 0) exit = last;
        return entry.CompareTo(exit) <= 0;
    }
    private readonly record struct Fraction
    {
        internal Fraction(Int128 numerator, Int128 denominator)
        { Numerator = denominator < 0 ? -numerator : numerator; Denominator = denominator < 0 ? -denominator : denominator; }
        private Int128 Numerator { get; }
        private Int128 Denominator { get; }
        // Numerator difference <= 2^64 and deltas <= 2^30 under the input bound, so products fit Int128.
        internal int CompareTo(Fraction other) => checked(Numerator * other.Denominator).CompareTo(checked(other.Numerator * Denominator));
    }
    private CourseState MakeState(int tick, Vec3Raw player, string status, string? failure, string? entity, int? failureTick)
    {
        var json = CourseWriting.Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("rule", CourseSchema.Rule);
            writer.WriteString("numericContract", Scene.NumericContract); writer.WriteString("sceneCanonicalSha256", Scene.Sha256);
            writer.WriteString("sceneRevision", Scene.Revision.ToString(CultureInfo.InvariantCulture)); writer.WriteString("sourceSha256", Scene.SourceSha256);
            writer.WriteString("inputSha256", Input.Sha256); writer.WriteString("ruleInputSha256", Input.RuleInputSha256);
            writer.WriteString("tickDeltaRaw", CourseSchema.TickDeltaRaw.ToString(CultureInfo.InvariantCulture)); writer.WriteString("tick", tick.ToString(CultureInfo.InvariantCulture));
            CourseWriting.Vector(writer, "playerRaw", player); writer.WriteString("status", status);
            writer.WriteString("failureCode", failure); writer.WriteString("failureEntityId", entity);
            writer.WriteString("failureTick", failureTick?.ToString(CultureInfo.InvariantCulture)); writer.WriteEndObject();
        });
        return new(tick, player, status, failure, entity, failureTick, json, CourseWriting.Hash(json));
    }
    public static ReadOnlyCollection<CourseState> Run(CourseScene scene, CourseInputTape input)
    {
        var session = new CourseSession(scene, input); var states = new List<CourseState> { session.State };
        while (session.State.Status == "RUNNING") states.Add(session.Step());
        return Array.AsReadOnly(states.ToArray());
    }
}
