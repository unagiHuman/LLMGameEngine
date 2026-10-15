#!/usr/bin/env python3
"""Apply one exact arithmetic candidate to a disposable source copy; never build/run.

python arithmetic.py SOURCE_ROOT --mode cutoff|gap --patch NUMERIC.patch \
    [--fixtures --fixture-patch FOCUSED.patch] [--manifest TRANSFORM.json]

Numeric and focused patches are independent. --fixtures hooks the existing
--aligned50-fixtures entry and writes aligned50-arithmetic-fixtures.json too.
"""
import argparse
import difflib
import hashlib
import json
from pathlib import Path

GRAINS = "src/Engine.Physics/Grains/"
PROBE = "src/Engine.Physics.RiceProbe/"
STEPS = [20, 21, 40, 41, 81, 82, 163, 164, 327, 328, 655, 656, 1310, 1311]

CUTOFF = r'''namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private static bool TryAdaptiveSupportCutoffWithStep(long target, long gap, GrainScalar dt,
        long divisor, out long cutoff)
    {
        // Keep the established exact dyadic path and its overflow behavior.
        if (divisor != 0) return TryAdaptiveSupportCutoffDivisor(target, gap, divisor, out cutoff);
        cutoff = 0;
        if (dt.Raw <= 0 || dt.Raw > S
            || gap < long.MinValue + AdaptiveSupportMaximumSafeSpeed
            || gap > long.MaxValue - AdaptiveSupportMaximumSafeSpeed) return false;
        try
        {
            long limit = checked(-InternalDepth / 2 - gap);
            // RNE(v*D/S)<L iff v*D < S*L-S/2+(L&1).
            // D is positive; signed ceil(N/D) is trunc0 plus one only for r>0.
            long numerator = checked(checked(S * limit - S / 2) + (limit & 1));
            long boundary = Math.DivRem(numerator, dt.Raw, out long remainder);
            if (remainder > 0) boundary = checked(boundary + 1);
            cutoff = Math.Min(target, boundary);
            return true;
        }
        catch (OverflowException)
        {
            // A speculative preparation may never introduce a rejection.
            // The unchanged predicate retains target short-circuit and checked order.
            return false;
        }
    }

    private void PrepareAdaptiveSupportCutoffWithStep(int index, long divisor, GrainScalar dt)
    {
        if (divisor != 0)
        {
            PrepareAdaptiveSupportCutoffWithDivisor(index, divisor);
            return;
        }
        adaptiveSupportCutoffValid[index] = TryAdaptiveSupportCutoffWithStep(sphereNormalRows[index].TargetRaw,
            persistentGaps[index], dt, divisor, out adaptiveSupportCutoff[index]);
        // SupportCutoffDivisorReuses continues to count only the old dyadic
        // divisor sharing; these non-dyadic preparations do not increment it.
    }
}
'''

GAP_HEAD = r'''namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private static bool TrySphereGapTargetFixed50(long gap, GrainScalar dt, out GrainScalar target)
    {
        target = default;
        // The original -gap and checked(-gap*S), abs and final sign are all
        // safe here. Every other input retains the original expression/order.
        if (gap <= 0 || gap > long.MaxValue / S) return false;
        long numerator = checked(gap * S), quotient;
        switch (dt.Raw)
        {
'''
GAP_TAIL = r'''            default: return false;
        }
        // Constant quotients let the JIT lower each division independently.
        // q*D<=numerator, so the exact remainder cannot overflow or be negative.
        long remainder = checked(numerator - checked(quotient * dt.Raw));
        if (remainder > dt.Raw - remainder || remainder == dt.Raw - remainder && (quotient & 1) != 0)
            quotient = checked(quotient + 1);
        target = F(-quotient);
        return true;
    }
}
'''

FIXTURE = r'''using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;

internal sealed record RiceAligned50ArithmeticReport(bool Passed, string Mode, int CutoffCases,
    int CutoffFastCases, int NonDyadicFastCases, int CutoffFallbackCases, int CutoffOverflowCases,
    int CutoffHalfTieCases, int GapCases, int GapHelperHits, int GapOverflowCases, int GapZeroCases, string[] Failures);
[JsonSerializable(typeof(RiceAligned50ArithmeticReport))]
internal partial class RiceAligned50ArithmeticJson : JsonSerializerContext { }

internal static partial class Program
{
    private delegate bool Aligned50TryGap(long gap, GrainScalar dt, out GrainScalar target);

    private static int RunAligned50ArithmeticFixtures(string output)
    {
        const long s = 65536, safe = long.MaxValue / s;
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        var failures = new List<string>();
        int cutoffCases = 0, fastCases = 0, nonDyadicFastCases = 0, fallbackCases = 0, overflowCases = 0, ties = 0;
        int gapCases = 0, gapHelperHits = 0, gapOverflow = 0, gapZero = 0;
        var type = typeof(RiceGrainWorld);
        bool cutoffCandidate = type.GetMethod("TryAdaptiveSupportCutoffWithStep", statics) is not null;
        var gapHelper = type.GetMethod("TrySphereGapTargetFixed50", statics)?.CreateDelegate<Aligned50TryGap>();
        bool gapCandidate = gapHelper is not null;
        string mode = cutoffCandidate ? "cutoff" : gapCandidate ? "gap" : "baseline";
        var world = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50);
        var rows = (Array)type.GetField("sphereNormalRows", instance)!.GetValue(world)!;
        var gaps = (long[])type.GetField("persistentGaps", instance)!.GetValue(world)!;
        var valid = (bool[])type.GetField("adaptiveSupportCutoffValid", instance)!.GetValue(world)!;
        var cutoffValues = (long[])type.GetField("adaptiveSupportCutoff", instance)!.GetValue(world)!;
        var rowType = type.GetNestedType("GrainSphereNormalRow", BindingFlags.NonPublic)!;
        var targetField = rowType.GetField("TargetRaw", instance)!;
        var prepare = type.GetMethod("PrepareAdaptiveSupportCutoff", instance)!.CreateDelegate<Action<int, GrainScalar>>(world);
        var predicate = type.GetMethod("AdaptiveSupportUnsafeAtSpeed", instance)!.CreateDelegate<Func<int, long, GrainScalar, bool>>(world);
        var gapTarget = type.GetMethod("SphereGapTarget", statics)!.CreateDelegate<Func<long, GrainScalar, long, GrainScalar>>();
        long internalDepth = (long)type.GetField("InternalDepth", statics)!.GetRawConstantValue()!;
        long h = -internalDepth / 2;
        long[] steps = [20,21,40,41,81,82,163,164,327,328,655,656,1310,1311];
        void Check(bool condition, string label) { if (!condition && failures.Count < 40) failures.Add(label); }
        static long Rne(BigInteger numerator, BigInteger denominator)
        {
            bool negative = numerator.Sign < 0; numerator = BigInteger.Abs(numerator);
            BigInteger q = BigInteger.DivRem(numerator, denominator, out var r);
            if (r * 2 > denominator || r * 2 == denominator && !q.IsEven) q++;
            return (long)(negative ? -q : q);
        }
        static long Ceil(BigInteger numerator, BigInteger denominator)
        {
            BigInteger q = BigInteger.DivRem(numerator, denominator, out var r);
            return (long)(q + (r.Sign > 0 ? 1 : 0));
        }
        void Cutoff(long d, long gap, long target, long speed)
        {
            object row = rows.GetValue(0)!; targetField.SetValue(row, target); rows.SetValue(row, 0); gaps[0] = gap;
            var dt = new GrainScalar(d);
            try { prepare(0, dt); } catch (Exception error) { Check(false, "preparation-threw-" + error.GetType().Name); return; }
            bool fast = valid[0] && unchecked((ulong)(speed + safe)) <= 2UL * (ulong)safe;
            if (fast) { fastCases++; if (d > 0 && (d & (d - 1)) != 0) nonDyadicFastCases++; }
            else fallbackCases++;
            bool expected = false, actual = false; string? expectedError = null, actualError = null;
            try
            {
                if (speed < target)
                {
                    long product = checked(speed * d);
                    if (BigInteger.Abs(new BigInteger(product)) % s == s / 2) ties++;
                    expected = checked(gap + Rne(product, s)) < h;
                }
            }
            catch (OverflowException) { expectedError = nameof(OverflowException); }
            try { actual = predicate(0, speed, dt); }
            catch (OverflowException) { actualError = nameof(OverflowException); }
            Check(expectedError == actualError && (expectedError is not null || expected == actual), $"cutoff-{d}-{gap}-{target}-{speed}");
            if (expectedError is not null) overflowCases++;
            if (valid[0] && d > 0 && d <= s)
            {
                BigInteger l = (BigInteger)h - gap;
                long expectedBoundary = Math.Min(target, Ceil(s * l - s / 2 + (long)(l & 1), d));
                Check(cutoffValues[0] == expectedBoundary, "cutoff-boundary");
            }
            cutoffCases++;
        }
        foreach (long d in steps)
            foreach (long l in Enumerable.Range(-16, 33).Select(i => (long)i).Concat(new[] { -s, s }))
            {
                long gap = h - l;
                long boundary = Ceil((BigInteger)s * l - s / 2 + (l & 1), d);
                foreach (long speed in new[] { boundary - 1, boundary, boundary + 1 })
                    foreach (long target in new[] { long.MinValue, boundary - 1, boundary, boundary + 1, long.MaxValue })
                        Cutoff(d, gap, target, speed);
            }
        long[] exceptionalSteps = [s, s/2, 1, 0, -1, 3, 5, s-1, s+1, long.MinValue, long.MaxValue, 20, 1311];
        long[] exceptionalGaps = [long.MinValue, long.MinValue+safe-1, long.MinValue+safe,
            long.MaxValue-safe, long.MaxValue-safe+1, long.MaxValue, 0, h-((1L<<47)-1), h+(1L<<47)];
        long[] exceptionalSpeeds = [long.MinValue, -safe-1, -safe, -s, -1, 0, 1, s, safe, safe+1, long.MaxValue];
        foreach (long d in exceptionalSteps) foreach (long gap in exceptionalGaps) foreach (long speed in exceptionalSpeeds)
        { Cutoff(d, gap, long.MaxValue, speed); Cutoff(d, gap, speed, speed); }

        static long OriginalGap(long gap, long d, long speedScale)
        {
            if (speedScale != 0 && gap <= safe) return checked(-gap * speedScale);
            long negative = checked(-gap);
            if (d == 0) throw new DivideByZeroException();
            long numerator = checked(negative * s);
            // Match the original abs checks before the independent BigInteger oracle.
            _ = Math.Abs(numerator); _ = Math.Abs(d);
            bool negativeResult = (numerator < 0) != (d < 0);
            long magnitude = Rne(BigInteger.Abs(new BigInteger(numerator)), BigInteger.Abs(new BigInteger(d)));
            return negativeResult ? -magnitude : magnitude;
        }
        void Gap(long gap, long d, long? forcedScale = null)
        {
            long scale = forcedScale ?? (d > 0 && d <= s && (d & (d - 1)) == 0 ? s / d : 0);
            long expected = 0, actual = 0; string? expectedError = null, actualError = null;
            try { expected = OriginalGap(gap, d, scale); }
            catch (Exception error) when (error is OverflowException or DivideByZeroException) { expectedError = error.GetType().Name; }
            try { actual = gapTarget(gap, new GrainScalar(d), scale).Raw; }
            catch (Exception error) when (error is OverflowException or DivideByZeroException) { actualError = error.GetType().Name; }
            Check(expectedError == actualError && (expectedError is not null || expected == actual), $"gap-{gap}-{d}-{scale}");
            if (gapHelper is not null)
            {
                bool admitted = gapHelper(gap, new GrainScalar(d), out var helperResult);
                Check(admitted == (gap > 0 && gap <= safe && steps.Contains(d)), "gap-helper-admission");
                if (admitted)
                {
                    gapHelperHits++;
                    Check(helperResult.Raw == -Rne((BigInteger)gap * s, d), "gap-helper-result");
                }
            }
            if (expectedError == nameof(OverflowException)) gapOverflow++;
            if (expectedError == nameof(DivideByZeroException)) gapZero++;
            gapCases++;
        }
        foreach (long d in steps)
        {
            for (long gap = 1; gap <= 4096; gap++) Gap(gap, d);
            foreach (long gap in new[] { safe-1, safe, safe+1, -safe-1, -safe, -1, 0, long.MinValue, long.MaxValue }) Gap(gap, d);
        }
        foreach (long d in exceptionalSteps)
            foreach (long gap in new[] { long.MinValue, long.MinValue+1, -safe-1, -safe, -1, 0, 1, safe, safe+1, long.MaxValue })
            { Gap(gap, d); Gap(gap, d, 0); }
        Gap(1, 0, 2); Gap(long.MinValue, 20, 2); // Preserve the original leading fast-branch order too.
        Check(fastCases > 0 && fallbackCases > 0 && overflowCases > 0 && ties > 0, "cutoff-coverage");
        Check(!cutoffCandidate || nonDyadicFastCases > 0, "new-cutoff-path-reached");
        Check(gapOverflow > 0 && gapZero > 0, "gap-exception-coverage");
        Check(!gapCandidate || gapHelperHits > 0, "new-gap-path-reached");
        var report = new RiceAligned50ArithmeticReport(failures.Count == 0, mode, cutoffCases, fastCases,
            nonDyadicFastCases, fallbackCases, overflowCases, ties, gapCases, gapHelperHits, gapOverflow, gapZero, failures.ToArray());
        File.WriteAllText(Path.Combine(output, "aligned50-arithmetic-fixtures.json"), JsonSerializer.Serialize(report, RiceAligned50ArithmeticJson.Default.RiceAligned50ArithmeticReport));
        Console.WriteLine($"aligned50 arithmetic {report.Passed} mode={mode} cutoff={cutoffCases} fast={fastCases} gap={gapCases}");
        return report.Passed ? 0 : 1;
    }
}
'''


def replace_one(text, old, new):
    assert text.count(old) == 1, ("expected one source anchor", old, text.count(old))
    return text.replace(old, new)


def numeric_transform(root, mode):
    before = {}
    if mode == "cutoff":
        path = GRAINS + "RiceGrainAdaptiveSupport.cs"
        before[path] = (root / path).read_bytes().decode("utf-8")
        text = replace_one(before[path],
            "=> TryAdaptiveSupportCutoffDivisor(target, gap, SphereGapSpeedScale(dt), out cutoff);",
            "=> TryAdaptiveSupportCutoffWithStep(target, gap, dt, SphereGapSpeedScale(dt), out cutoff);")
        text = replace_one(text,
            "// S is a power of two: every positive power-of-two step <=S divides\n        // it exactly. Invalid steps retain the original false/fallback path.",
            "// Preserve the dyadic divisor path; admit other bounded positive\n        // steps through an exact integer cutoff, retaining the old fallback.")
        old = "PrepareAdaptiveSupportCutoffWithDivisor(index, cutoffDivisor)"
        assert text.count(old) == 2
        text = text.replace(old, "PrepareAdaptiveSupportCutoffWithStep(index, cutoffDivisor, dt)")
        new_path = GRAINS + "RiceGrainAdaptiveCutoffArithmetic.cs"
        assert not (root / new_path).exists(), "candidate already applied"
        return before, {path: text, new_path: CUTOFF}
    path = GRAINS + "RiceGrainSphereRows.cs"
    before[path] = (root / path).read_bytes().decode("utf-8")
    old = """        => speedScale != 0 && gap <= long.MaxValue / S ? F(checked(-gap * speedScale)) : -F(gap) / dt;"""
    new = """    {
        if (speedScale != 0 && gap <= long.MaxValue / S) return F(checked(-gap * speedScale));
        if (TrySphereGapTargetFixed50(gap, dt, out var target)) return target;
        return -F(gap) / dt;
    }"""
    text = replace_one(before[path], old, new)
    text = replace_one(text,
        "// or rounding exists. Keep the general arithmetic for any other dt.",
        "// or rounding exists. Other admitted 50 Hz steps use exact constant quotients.")
    new_path = GRAINS + "RiceGrainFixed50GapArithmetic.cs"
    assert not (root / new_path).exists(), "candidate already applied"
    helper = GAP_HEAD + "".join(f"            case {d}: quotient = numerator / {d}; break;\n" for d in STEPS) + GAP_TAIL
    return before, {path: text, new_path: helper}


def fixture_transform(root):
    path = PROBE + "Program.Aligned50Fixtures.cs"
    before = {path: (root / path).read_bytes().decode("utf-8")}
    new_path = PROBE + "Program.Aligned50ArithmeticFixtures.cs"
    assert not (root / new_path).exists(), "focused candidate already applied"
    anchor = "    private static int RunAligned50Fixtures(string output)\n    {"
    text = replace_one(before[path], anchor, anchor + "\n        if (RunAligned50ArithmeticFixtures(output) != 0) return 1;")
    return before, {path: text, new_path: FIXTURE}


def diff(before, after):
    return "".join("".join(difflib.unified_diff(before.get(path, "").splitlines(keepends=True), text.splitlines(keepends=True),
        fromfile="a/" + path if path in before else "/dev/null", tofile="b/" + path)) for path, text in sorted(after.items()))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("sourceRoot", type=Path)
    parser.add_argument("--mode", choices=("cutoff", "gap"), required=True)
    parser.add_argument("--patch", type=Path, required=True)
    parser.add_argument("--fixtures", action="store_true")
    parser.add_argument("--fixture-patch", type=Path)
    parser.add_argument("--manifest", type=Path)
    args = parser.parse_args()
    root = args.sourceRoot.resolve()
    assert root != Path(__file__).resolve().parents[2] and not (root / ".git").exists(), "only a disposable source copy is allowed"
    assert args.fixtures or args.fixture_patch is None, "--fixture-patch requires --fixtures"
    original, numeric = numeric_transform(root, args.mode)
    fixture_before, fixture = fixture_transform(root) if args.fixtures else ({}, {})
    changes = numeric | fixture
    manifest = {"mode": args.mode, "sourceRoot": str(root), "numeric_files": sorted(numeric), "fixture_files": sorted(fixture),
        "extra_arrays": 0, "fixed50_steps": STEPS,
        "files": {path: {"before_sha256": hashlib.sha256((original | fixture_before)[path].encode()).hexdigest()
            if path in (original | fixture_before) else None, "after_sha256": hashlib.sha256(text.encode()).hexdigest()}
            for path, text in changes.items()}}
    numeric_patch, fixture_patch = diff(original, numeric), diff(fixture_before, fixture)
    for path, text in changes.items():
        (root / path).write_bytes(text.encode("utf-8"))
    args.patch.parent.mkdir(parents=True, exist_ok=True)
    args.patch.write_text(numeric_patch, encoding="utf-8")
    if args.fixture_patch:
        args.fixture_patch.parent.mkdir(parents=True, exist_ok=True)
        args.fixture_patch.write_text(fixture_patch, encoding="utf-8")
    if args.manifest:
        args.manifest.parent.mkdir(parents=True, exist_ok=True)
        args.manifest.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"mode": args.mode, "numeric_files": sorted(numeric), "fixture_files": sorted(fixture)}))


if __name__ == "__main__":
    main()
