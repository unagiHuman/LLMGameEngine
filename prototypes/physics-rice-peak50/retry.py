#!/usr/bin/env python3
"""Remove an identical second Adaptive rollback after a refused motion guard.

python retry.py SOURCE --patch NUMERIC.patch [--manifest OUTPUT.json] \
    [--fixtures --fixture-patch FOCUSED.patch]

Only a disposable source copy is changed. No build or engine is run.
The numerical patch adds no field/array and keeps every solve/preparation.
Focused cases prove rollback idempotence; real Step-path reachability must be
verified separately by the private observer and full numerical comparisons.
"""
import argparse
import difflib
import hashlib
import json
from pathlib import Path

PERSISTENT = "src/Engine.Physics/Grains/RiceGrainPersistentContacts.cs"
ADAPTIVE = "src/Engine.Physics/Grains/RiceGrainSphereAdaptive.cs"
PROBE = "src/Engine.Physics.RiceProbe/"

OLD = '''                    if (width == S / 32) throw new RigidBodyException("RICE_SWEEP_SPEED");
                    segmentVelocity.CopyTo(candidateVelocity, 0); segmentMomentum.CopyTo(candidateMomentum, 0);
                    if (SolverMode == RiceSolverMode.SphereAdaptive) RestoreAdaptiveTrialWarm();
                    width /= 2; segmentRetries++; resetSweep = true; predictionAttempts = 0;'''
NEW = '''                    if (width == S / 32) throw new RigidBodyException("RICE_SWEEP_SPEED");
                    // Adaptive guard failures already restored bodies and warm
                    // values above. No write intervenes before this half-width
                    // retry; the coverage-failure route continued separately.
                    if (SolverMode != RiceSolverMode.SphereAdaptive)
                    {
                        segmentVelocity.CopyTo(candidateVelocity, 0); segmentMomentum.CopyTo(candidateMomentum, 0);
                    }
                    width /= 2; segmentRetries++; resetSweep = true; predictionAttempts = 0;'''

DOMINATING_RESTORE = '''                        if (fits && !needsReplay) break;
                        segmentVelocity.CopyTo(candidateVelocity, 0); segmentMomentum.CopyTo(candidateMomentum, 0);
                        if (SolverMode == RiceSolverMode.SphereAdaptive) RestoreAdaptiveTrialWarm();
                        if (SolverMode != RiceSolverMode.SphereAdaptive && covered && needsReplay && fits && predictionAttempts++ < 8)
                        { spherePredictionRestarts++; resetSweep = false; continue; }
                    }
                    else if (SegmentMotionFits(dt, moving, Tick * S + clock, proposedToss, relativeBowl: true)) break;
'''
COVERAGE_RESTORE = '''                        segmentVelocity.CopyTo(candidateVelocity, 0); segmentMomentum.CopyTo(candidateMomentum, 0);
                        if (SolverMode == RiceSolverMode.SphereAdaptive) RestoreAdaptiveTrialWarm();
                        if (SolverMode == RiceSolverMode.SphereAdaptive) BeginAdaptiveCoverage(resetWork: false);
                        width /= 2; segmentRetries++; resetSweep = true; predictionAttempts = 0; continue;'''
RESTORE_BODY = '''    private void RestoreAdaptiveTrialWarm()
    {
        adaptiveTrialWarm.AsSpan(0, adaptiveTrialWarmCount).CopyTo(workingPersistentContacts);
        for (int i = adaptiveTrialWarmCount; i < workingPersistentContactCount; i++)
        {
            ref var contact = ref workingPersistentContacts[i];
            contact.NormalImpulse = contact.TangentImpulse0 = contact.TangentImpulse1 = contact.PreviousStep = 0;
        }
    }'''

FIXTURE = r'''using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;

internal sealed record RicePeakRetryFixtureReport(bool Passed, string Scope, int Cases,
    int RestoredRows, int ZeroedRows, string[] Failures);
[JsonSerializable(typeof(RicePeakRetryFixtureReport))]
internal partial class RicePeakRetryJson : JsonSerializerContext { }

internal static partial class Program
{
    private static int RunPeakRetryFixtures(string output)
    {
        const long s = 65536;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var failures = new List<string>(); int cases = 0, restoredRows = 0, zeroedRows = 0;
        var type = typeof(RiceGrainWorld);
        var backup = type.GetMethod("BackupAdaptiveTrialWarm", flags)!;
        var restore = type.GetMethod("RestoreAdaptiveTrialWarm", flags)!;
        void Check(bool condition, string label) { if (!condition && failures.Count < 40) failures.Add(label); }
        GrainPersistentContact Contact(int slot, int seed) => new()
        {
            A = slot % 3, B = slot % 2 == 0 ? -1 : (slot + 1) % 3, Feature = slot % 2 == 0 ? 2 : 0,
            ParameterA = seed, ParameterB = -seed, Normal = new(seed + 1, seed + 2, seed + 3),
            AxisA = GrainVector.UnitZ, AxisB = GrainVector.UnitY,
            PositionA = new(seed + 4, seed + 5, seed + 6), PositionB = new(seed + 7, seed + 8, seed + 9),
            NormalImpulse = seed + 10, TangentImpulse0 = -seed - 11, TangentImpulse1 = seed + 12, PreviousStep = 41,
        };
        foreach (int oldCount in new[] { 0, 1, 4 })
        foreach (int newCount in new[] { 0, 1, 7 })
        {
            var once = new RiceGrainWorld(3, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50);
            var twice = new RiceGrainWorld(3, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50);
            byte[] authority = once.Save(); int total = oldCount + newCount;
            var expected = new GrainPersistentContact[total];
            foreach (var world in new[] { once, twice })
            {
                var rows = (GrainPersistentContact[])type.GetField("workingPersistentContacts", flags)!.GetValue(world)!;
                for (int slot = 0; slot < oldCount; slot++) rows[slot] = expected[slot] = Contact(slot, slot * 17);
                type.GetField("workingPersistentContactCount", flags)!.SetValue(world, oldCount);
                backup.Invoke(world, null);
                for (int slot = 0; slot < oldCount; slot++) rows[slot] = Contact(slot, 500 + slot * 13);
                for (int slot = oldCount; slot < total; slot++)
                {
                    rows[slot] = Contact(slot, 1000 + slot * 19);
                    var value = rows[slot];
                    value.NormalImpulse = value.TangentImpulse0 = value.TangentImpulse1 = value.PreviousStep = 0;
                    expected[slot] = value;
                }
                type.GetField("workingPersistentContactCount", flags)!.SetValue(world, total);
                type.GetField("workingPersistentStepRaw", flags)!.SetValue(world, 41L);
                type.GetField("activePersistentCount", flags)!.SetValue(world, total);
                type.GetField("adaptiveSupportGeneration", flags)!.SetValue(world, 101L);
                type.GetField("adaptiveSupportCacheValid", flags)!.SetValue(world, true);
                var velocity = (GrainVector[])type.GetField("candidateVelocity", flags)!.GetValue(world)!;
                var momentum = (GrainVector[])type.GetField("candidateMomentum", flags)!.GetValue(world)!;
                var savedVelocity = (GrainVector[])type.GetField("segmentVelocity", flags)!.GetValue(world)!;
                var savedMomentum = (GrainVector[])type.GetField("segmentMomentum", flags)!.GetValue(world)!;
                for (int body = 0; body < 3; body++)
                {
                    velocity[body] = new(s, 2*s, 3*s); momentum[body] = new(4*s, 5*s, 6*s);
                    savedVelocity[body] = new(body, -body, long.MaxValue - body);
                    savedMomentum[body] = new(long.MinValue + body, body + 3, body + 4);
                }
            }
            void Rollback(RiceGrainWorld world)
            {
                ((GrainVector[])type.GetField("segmentVelocity", flags)!.GetValue(world)!).CopyTo(
                    (GrainVector[])type.GetField("candidateVelocity", flags)!.GetValue(world)!, 0);
                ((GrainVector[])type.GetField("segmentMomentum", flags)!.GetValue(world)!).CopyTo(
                    (GrainVector[])type.GetField("candidateMomentum", flags)!.GetValue(world)!, 0);
                restore.Invoke(world, null);
            }
            Rollback(once); Rollback(twice); Rollback(twice);
            var aRows = (GrainPersistentContact[])type.GetField("workingPersistentContacts", flags)!.GetValue(once)!;
            var bRows = (GrainPersistentContact[])type.GetField("workingPersistentContacts", flags)!.GetValue(twice)!;
            bool same = once.Save().AsSpan().SequenceEqual(authority) && twice.Save().AsSpan().SequenceEqual(authority)
                && once.LastStatistics == twice.LastStatistics && once.LastTimings == twice.LastTimings
                && once.LastAdaptiveWork == twice.LastAdaptiveWork && once.LastAdaptiveCoverageWork == twice.LastAdaptiveCoverageWork
                && once.LastAdaptiveGeometryWork == twice.LastAdaptiveGeometryWork;
            for (int slot = 0; slot < total; slot++)
                same &= aRows[slot].Equals(expected[slot]) && aRows[slot].Equals(bRows[slot]);
            foreach (string name in new[] { "candidateVelocity", "candidateMomentum" })
                same &= ((GrainVector[])type.GetField(name, flags)!.GetValue(once)!).AsSpan()
                    .SequenceEqual((GrainVector[])type.GetField(name, flags)!.GetValue(twice)!);
            foreach (var world in new[] { once, twice })
            {
                same &= (int)type.GetField("workingPersistentContactCount", flags)!.GetValue(world)! == total
                    && (int)type.GetField("activePersistentCount", flags)!.GetValue(world)! == total
                    && (long)type.GetField("workingPersistentStepRaw", flags)!.GetValue(world)! == 41
                    && (long)type.GetField("adaptiveSupportGeneration", flags)!.GetValue(world)! == 101
                    && (bool)type.GetField("adaptiveSupportCacheValid", flags)!.GetValue(world)!;
            }
            Check(same, $"single-vs-double-rollback-{oldCount}-{newCount}");
            cases++; restoredRows += oldCount; zeroedRows += newCount;
        }
        var report = new RicePeakRetryFixtureReport(failures.Count == 0,
            "Rollback idempotence at fixed counts; full Step branch reachability and numerical equality require the independent observer/runtime comparison.",
            cases, restoredRows, zeroedRows, failures.ToArray());
        File.WriteAllText(Path.Combine(output, "peak-retry-fixtures.json"), JsonSerializer.Serialize(report, RicePeakRetryJson.Default.RicePeakRetryFixtureReport));
        Console.WriteLine($"peak retry {report.Passed} cases={cases} restored={restoredRows} zeroed={zeroedRows}");
        return report.Passed ? 0 : 1;
    }
}
'''


def one(text, old, new):
    assert text.count(old) == 1, ("unexpected retry source anchor", old, text.count(old))
    return text.replace(old, new)


def transform(root):
    original = {PERSISTENT: (root / PERSISTENT).read_bytes().decode("utf-8")}
    text = original[PERSISTENT]
    assert DOMINATING_RESTORE + OLD in text, "the preceding Adaptive restore/control flow changed"
    assert text.count(COVERAGE_RESTORE) == 1, "coverage refusal must retain its own restoration and continue"
    adaptive = (root / ADAPTIVE).read_bytes().decode("utf-8")
    assert adaptive.count(RESTORE_BODY) == 1, "recheck idempotence if warm restoration changes"
    assert 'private bool SphereCcdFamily => SolverMode is RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive;' in (
        root / "src/Engine.Physics/Grains/RiceGrainSphereCcd.cs").read_bytes().decode("utf-8"), "Adaptive must always enter the CCD branch"
    return original, {PERSISTENT: one(text, OLD, NEW)}


def focused(root):
    path = PROBE + "Program.Aligned50Fixtures.cs"
    new_path = PROBE + "Program.PeakRetryFixtures.cs"
    original = {path: (root / path).read_bytes().decode("utf-8")}
    assert not (root / new_path).exists(), "retry focused fixture already exists"
    anchor = "    private static int RunAligned50Fixtures(string output)\n    {"
    text = one(original[path], anchor, anchor + "\n        if (RunPeakRetryFixtures(output) != 0) return 1;")
    return original, {path: text, new_path: FIXTURE}


def diff(original, changed):
    return "".join("".join(difflib.unified_diff(original.get(path, "").splitlines(keepends=True), text.splitlines(keepends=True),
        fromfile="a/" + path if path in original else "/dev/null", tofile="b/" + path)) for path, text in sorted(changed.items()))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--patch", type=Path, required=True)
    parser.add_argument("--manifest", type=Path)
    parser.add_argument("--fixtures", action="store_true")
    parser.add_argument("--fixture-patch", type=Path)
    args = parser.parse_args()
    root = args.source.resolve()
    assert root != Path(__file__).resolve().parents[2] and not (root / ".git").exists(), "only a disposable source copy is allowed"
    assert args.fixtures or args.fixture_patch is None, "--fixture-patch requires --fixtures"
    original, changed = transform(root)
    fixture_original, fixture_changed = focused(root) if args.fixtures else ({}, {})
    patch, fixture_patch = diff(original, changed), diff(fixture_original, fixture_changed)
    all_original, all_changed = original | fixture_original, changed | fixture_changed
    manifest = {"scope": "same-state redundant Adaptive rollback only; preserve all preparations, solves and guards",
        "extra_arrays": 0, "extra_fields": 0, "numeric_files": sorted(changed), "fixture_files": sorted(fixture_changed),
        "proof": ["Adaptive always enters CCD branch", "postguard failure first restores bodies/warm before unchanged minimum-width throw",
            "no intervening body/warm/count writes on the Adaptive path", "coverage failure restores then continues separately",
            "second identical restore cannot throw after its unchanged successful predecessor", "nonAdaptive second-copy order retained"],
        "files": {path: {"before_sha256": hashlib.sha256(all_original[path].encode()).hexdigest() if path in all_original else None,
            "after_sha256": hashlib.sha256(text.encode()).hexdigest()} for path, text in all_changed.items()}}
    for path, text in all_changed.items():
        (root / path).write_bytes(text.encode("utf-8"))
    args.patch.parent.mkdir(parents=True, exist_ok=True)
    args.patch.write_text(patch, encoding="utf-8")
    if args.fixture_patch:
        args.fixture_patch.parent.mkdir(parents=True, exist_ok=True)
        args.fixture_patch.write_text(fixture_patch, encoding="utf-8")
    if args.manifest:
        args.manifest.parent.mkdir(parents=True, exist_ok=True)
        args.manifest.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"numeric_files": sorted(changed), "fixture_files": sorted(fixture_changed)}))


if __name__ == "__main__":
    main()
