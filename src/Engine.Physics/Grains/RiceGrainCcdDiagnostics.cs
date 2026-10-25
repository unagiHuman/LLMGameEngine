namespace Engine.Physics.Grains;

public enum RiceCcdSubdivisionContext { WidthGrowth, PostImpulse }
public enum RiceCcdSubdivisionKind { Pair, Floor, Bowl }
public readonly record struct RiceCcdDiagnosticVector(long XRaw, long YRaw, long ZRaw);

/// <summary>First failed guard in one call. Raw values use the internal centimetre Q16 scale.
/// Pair Delta/Move are relative COM values; floor Delta points from the plane to the COM;
/// bowl values are relative to the spherical centre and its chord motion. Bowl GapRaw
/// uses the floor of that centre distance, not the inverse-rotation contact gap.</summary>
public readonly record struct RiceCcdSubdivisionReason(RiceCcdSubdivisionContext Context,
    RiceCcdSubdivisionKind Kind, int A, int B, long ClockRaw, long WidthRaw,
    RiceCcdDiagnosticVector Delta, RiceCcdDiagnosticVector Move, int DotSign, long GapRaw,
    long MoveL1Raw, long GuardMovementRaw, long BudgetRaw, long CurveRaw = 0,
    long RelativeMovementRaw = 0, long RotationMovementRaw = 0, long RoundingRaw = 0);

/// <summary>Immutable accepted-Tick diagnostic copy; excluded from snapshots and solver authority.</summary>
public sealed record RiceCcdSubdivisionDiagnostics(long Tick, bool Collected,
    int WidthGrowthCalls, int PostImpulseCalls, int WidthGrowthFailures, int PostImpulseFailures,
    int PairFailures, int FloorFailures, int BowlFailures,
    int ClosingFailures, int TangentialFailures, int SeparatingFailures, int TruncatedReasons,
    IReadOnlyList<RiceCcdSubdivisionReason> Reasons);

public sealed partial class RiceGrainWorld
{
    private const int CcdSubdivisionReasonCapacity = 32;
    private static readonly RiceCcdSubdivisionDiagnostics EmptyCcdSubdivisionDiagnostics
        = new(0, false, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, Array.Empty<RiceCcdSubdivisionReason>());
    private RiceCcdSubdivisionReason[] ccdSubdivisionReasons = [];
    private bool collectingCcdSubdivisionDiagnostics;
    private int ccdSubdivisionReasonCount, ccdWidthGrowthCalls, ccdPostImpulseCalls;
    private int ccdWidthGrowthFailures, ccdPostImpulseFailures, ccdPairFailures, ccdFloorFailures, ccdBowlFailures;
    private int ccdClosingFailures, ccdTangentialFailures, ccdSeparatingFailures;

    /// <summary>Optional diagnostics only. Does not affect guards, widths, statistics or Save bytes.</summary>
    public bool CollectCcdSubdivisionDiagnostics { get; set; }
    /// <summary>Most recent collected, accepted Tick. Disabled collection or refusal retains this immutable copy.</summary>
    public RiceCcdSubdivisionDiagnostics LastCcdSubdivisionDiagnostics { get; private set; }
        = EmptyCcdSubdivisionDiagnostics;

    private void BeginCcdSubdivisionDiagnostics()
    {
        collectingCcdSubdivisionDiagnostics = CollectCcdSubdivisionDiagnostics;
        ccdSubdivisionReasonCount = ccdWidthGrowthCalls = ccdPostImpulseCalls = 0;
        ccdWidthGrowthFailures = ccdPostImpulseFailures = ccdPairFailures = ccdFloorFailures = ccdBowlFailures = 0;
        ccdClosingFailures = ccdTangentialFailures = ccdSeparatingFailures = 0;
        if (collectingCcdSubdivisionDiagnostics && ccdSubdivisionReasons.Length == 0)
            ccdSubdivisionReasons = new RiceCcdSubdivisionReason[CcdSubdivisionReasonCapacity];
    }

    private void RecordCcdSubdivisionCall(RiceCcdSubdivisionContext context)
    {
        if (context == RiceCcdSubdivisionContext.WidthGrowth) ccdWidthGrowthCalls++;
        else ccdPostImpulseCalls++;
    }

    private void RecordCcdSubdivisionFailure(RiceCcdSubdivisionContext context, RiceCcdSubdivisionKind kind,
        int a, int b, long clock, GrainScalar dt, GrainVector delta, GrainVector move,
        long gap, long guardMovement, long budget, long curve = 0, long relative = 0, long rotation = 0, long rounding = 0)
    {
        if (context == RiceCcdSubdivisionContext.WidthGrowth) ccdWidthGrowthFailures++;
        else ccdPostImpulseFailures++;
        if (kind == RiceCcdSubdivisionKind.Pair) ccdPairFailures++;
        else if (kind == RiceCcdSubdivisionKind.Floor) ccdFloorFailures++;
        else ccdBowlFailures++;
        Int128 dot = (Int128)delta.XRaw * move.XRaw + (Int128)delta.YRaw * move.YRaw + (Int128)delta.ZRaw * move.ZRaw;
        int sign = dot < 0 ? -1 : dot > 0 ? 1 : 0;
        // Pair/floor distances close for negative dot. For the bowl's inner
        // membrane an outward radial move closes; outside it the sign reverses.
        int separatingSign = kind == RiceCcdSubdivisionKind.Bowl && gap >= 0 ? -sign : sign;
        if (separatingSign < 0) ccdClosingFailures++;
        else if (separatingSign == 0) ccdTangentialFailures++;
        else ccdSeparatingFailures++;
        if (ccdSubdivisionReasonCount == ccdSubdivisionReasons.Length) return;
        ccdSubdivisionReasons[ccdSubdivisionReasonCount++] = new(context, kind, a, b, clock, dt.Raw * 64,
            new(delta.XRaw, delta.YRaw, delta.ZRaw), new(move.XRaw, move.YRaw, move.ZRaw), sign, gap,
            Manhattan(move), guardMovement, budget, curve, relative, rotation, rounding);
    }

    private void PublishCcdSubdivisionDiagnostics()
    {
        if (!collectingCcdSubdivisionDiagnostics) return;
        var reasons = new RiceCcdSubdivisionReason[ccdSubdivisionReasonCount];
        ccdSubdivisionReasons.AsSpan(0, ccdSubdivisionReasonCount).CopyTo(reasons);
        LastCcdSubdivisionDiagnostics = new(Tick, true, ccdWidthGrowthCalls, ccdPostImpulseCalls,
            ccdWidthGrowthFailures, ccdPostImpulseFailures, ccdPairFailures, ccdFloorFailures, ccdBowlFailures,
            ccdClosingFailures, ccdTangentialFailures, ccdSeparatingFailures,
            ccdPairFailures + ccdFloorFailures + ccdBowlFailures - ccdSubdivisionReasonCount,
            Array.AsReadOnly(reasons));
    }
}
