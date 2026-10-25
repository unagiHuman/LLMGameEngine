#!/usr/bin/env python3
"""Adapt existing RiceProbe oracles to the private 64-byte normal-row trial.

python layout_fixtures.py SOURCE --patch OUTPUT.patch [--manifest OUTPUT.json]
Apply impl.py layout first. Only fixture source is changed; no build/engine run.
Wall inputs and comparisons move to the same-slot sphereNormalWallVelocities;
all old numerical expressions, exception predicates and case counts remain.
"""
import argparse
import difflib
import hashlib
import json
from pathlib import Path

PROBE = "src/Engine.Physics.RiceProbe/"
NAMES = [
    "Program.AdaptiveGeometryFixtures.cs", "Program.AdaptivePreparationFixtures.cs",
    "Program.AdaptiveSupportFixtures.cs", "Program.AdaptiveSupportUnionFixtures.cs",
    "Program.SphereRowFixtures.cs", "Program.AdaptiveSupportRosterFixtures.cs",
    "Program.AdaptiveSupportTrackingFixtures.cs", "Program.SphereCcdFixtures.cs",
]
COLD = "sphereNormalWallVelocities"


def once(text, old, new):
    assert text.count(old) == 1, ("expected one fixture anchor", old, text.count(old))
    return text.replace(old, new)


def transform(original):
    source = dict(original)
    assert all(COLD not in text for text in source.values()), "fixtures already adapted"

    path = PROBE + "Program.AdaptiveGeometryFixtures.cs"
    s = source[path]
    old_fields = '"A", "B", "Direction", "WallVelocity", "TargetRaw", "ImpulseRaw", "InverseMassRaw", "Prepared"'
    assert s.count(old_fields) == 2
    s = s.replace(old_fields, '"A", "B", "Direction", "TargetRaw", "ImpulseRaw", "InverseMassRaw", "Prepared"')
    s = once(s,
        '            return ((long[])Field("persistentGaps").GetValue(actual)!)[0] == ((long[])Field("persistentGaps").GetValue(reference)!)[0]',
        '            return ((GrainVector[])Field("' + COLD + '").GetValue(actual)!)[0] == ((GrainVector[])Field("' + COLD + '").GetValue(reference)!)[0]\n'
        '                && ((long[])Field("persistentGaps").GetValue(actual)!)[0] == ((long[])Field("persistentGaps").GetValue(reference)!)[0]')
    s = once(s, 'bytes == 88', 'bytes == 64')
    s = once(s,
        '''            for (int index = 0; index < count; index++)
                foreach (string name in new[] { "A", "B", "Direction", "TargetRaw", "ImpulseRaw", "InverseMassRaw", "Prepared" })
                    passed &= Equals(Row(name).GetValue(aRows.GetValue(index)), Row(name).GetValue(bRows.GetValue(index)));''',
        '''            for (int index = 0; index < count; index++)
            {
                foreach (string name in new[] { "A", "B", "Direction", "TargetRaw", "ImpulseRaw", "InverseMassRaw", "Prepared" })
                    passed &= Equals(Row(name).GetValue(aRows.GetValue(index)), Row(name).GetValue(bRows.GetValue(index)));
                passed &= ((GrainVector[])Field("sphereNormalWallVelocities").GetValue(bowl)!)[index]
                    == ((GrainVector[])Field("sphereNormalWallVelocities").GetValue(oldBowl)!)[index];
            }''')
    source[path] = s

    path = PROBE + "Program.AdaptivePreparationFixtures.cs"
    s = source[path]
    s = once(s,
        '                access.Row("WallVelocity").SetValue(normal, new GrainVector(-FixtureUnit, 0, 0));',
        '                access.Get<GrainVector[]>(world, "' + COLD + '")[0] = new GrainVector(-FixtureUnit, 0, 0);')
    s = once(s,
        '(GrainVector)access.Row("WallVelocity").GetValue(row)!',
        'access.Get<GrainVector[]>(reference, "' + COLD + '")[slot]')
    s = once(s,
        '                actualRows.SetValue(row, slot); referenceRows.SetValue(row, slot);',
        '                actualRows.SetValue(row, slot); referenceRows.SetValue(row, slot);\n'
        '                access.Get<GrainVector[]>(actual, "' + COLD + '")[slot]\n'
        '                    = access.Get<GrainVector[]>(reference, "' + COLD + '")[slot] = default;')
    s = once(s,
        '            PreparationCheck(failures, $"friction-checked-order-{scenario}", passed); cases++;',
        '            passed &= access.Get<GrainVector[]>(actual, "' + COLD + '")[0]\n'
        '                == access.Get<GrainVector[]>(reference, "' + COLD + '")[0];\n'
        '            PreparationCheck(failures, $"friction-checked-order-{scenario}", passed); cases++;')
    source[path] = s

    path = PROBE + "Program.AdaptiveSupportFixtures.cs"
    s = source[path]
    s = once(s,
        '        var wallField = RowField("WallVelocity"); var targetField = RowField("TargetRaw"); var impulseField = RowField("ImpulseRaw");',
        '        var targetField = RowField("TargetRaw"); var impulseField = RowField("ImpulseRaw");')
    s = once(s,
        '            var referenceRows = (Array)Field("sphereNormalRows").GetValue(reference)!;',
        '            var referenceRows = (Array)Field("sphereNormalRows").GetValue(reference)!;\n'
        '            var actualWalls = (GrainVector[])Field("' + COLD + '").GetValue(actual)!;\n'
        '            var referenceWalls = (GrainVector[])Field("' + COLD + '").GetValue(reference)!;')
    s = once(s,
        '                wallField.SetValue(row, new GrainVector(0, s / 3, 0));',
        '                actualWalls[index] = referenceWalls[index] = new GrainVector(0, s / 3, 0);')
    s = once(s, '(GrainVector)wallField.GetValue(row)!', 'referenceWalls[index]')
    s = once(s,
        '''                for (int index = 0; index <= rows; index++)
                    passed &= (long)impulseField.GetValue(actualRows.GetValue(index)!)!
                        == (long)impulseField.GetValue(referenceRows.GetValue(index)!)!;''',
        '''                for (int index = 0; index <= rows; index++)
                {
                    passed &= (long)impulseField.GetValue(actualRows.GetValue(index)!)!
                        == (long)impulseField.GetValue(referenceRows.GetValue(index)!)!;
                    passed &= actualWalls[index] == referenceWalls[index];
                }''')
    source[path] = s

    path = PROBE + "Program.AdaptiveSupportUnionFixtures.cs"
    s = source[path]
    s = once(s,
        '            Access.Row("WallVelocity").SetValue(row, new GrainVector(0, FixtureUnit / 3, 0));\n', '')
    s = once(s,
        '                Access.Get<Array>(world, "sphereNormalRows").SetValue(row, index);',
        '                Access.Get<Array>(world, "sphereNormalRows").SetValue(row, index);\n'
        '                Access.Get<GrainVector[]>(world, "' + COLD + '")[index] = new GrainVector(0, FixtureUnit / 3, 0);')
    s = once(s,
        '                same &= a.GetValue(index)!.Equals(b.GetValue(index)!);',
        '                same &= a.GetValue(index)!.Equals(b.GetValue(index)!)\n'
        '                    && Access.Get<GrainVector[]>(Actual, "' + COLD + '")[index]\n'
        '                        == Access.Get<GrainVector[]>(Reference, "' + COLD + '")[index];')
    source[path] = s

    path = PROBE + "Program.SphereRowFixtures.cs"
    s = source[path]
    s = once(s,
        '(GrainVector)Row("WallVelocity").GetValue(normal)!',
        '((GrainVector[])Field("' + COLD + '").GetValue(reference)!)[index]')
    s = once(s,
        '            actualRows.SetValue(row, index); referenceRows.SetValue(row, index);',
        '            actualRows.SetValue(row, index); referenceRows.SetValue(row, index);\n'
        '            ((GrainVector[])Field("' + COLD + '").GetValue(actual)!)[index]\n'
        '                = ((GrainVector[])Field("' + COLD + '").GetValue(reference)!)[index] = default;')
    s = once(s,
        '        int eligible = (int)Field("sphereFrictionCount").GetValue(actual)!;',
        '        passed &= ((GrainVector[])Field("' + COLD + '").GetValue(actual)!).AsSpan()\n'
        '            .SequenceEqual((GrainVector[])Field("' + COLD + '").GetValue(reference)!);\n'
        '        int eligible = (int)Field("sphereFrictionCount").GetValue(actual)!;')
    source[path] = s

    path = PROBE + "Program.AdaptiveSupportRosterFixtures.cs"
    s = source[path]
    s = once(s,
        '            Access.Get<Array>(world, "sphereNormalRows").SetValue(row, slot);',
        '            Access.Get<Array>(world, "sphereNormalRows").SetValue(row, slot);\n'
        '            Access.Get<GrainVector[]>(world, "' + COLD + '")[slot] = default;')
    s = once(s,
        '            for (int slot = 0; slot < Count; slot++) same &= actualRows.GetValue(slot)!.Equals(referenceRows.GetValue(slot)!);',
        '            for (int slot = 0; slot < Count; slot++)\n'
        '                same &= actualRows.GetValue(slot)!.Equals(referenceRows.GetValue(slot)!)\n'
        '                    && Access.Get<GrainVector[]>(Actual, "' + COLD + '")[slot]\n'
        '                        == Access.Get<GrainVector[]>(Reference, "' + COLD + '")[slot];')
    source[path] = s

    path = PROBE + "Program.AdaptiveSupportTrackingFixtures.cs"
    s = source[path]
    s = once(s,
        '            actualRows.SetValue(row, slot); referenceRows.SetValue(row, slot);',
        '            actualRows.SetValue(row, slot); referenceRows.SetValue(row, slot);\n'
        '            access.Get<GrainVector[]>(actual, "' + COLD + '")[slot]\n'
        '                = access.Get<GrainVector[]>(reference, "' + COLD + '")[slot] = default;')
    s = once(s,
        '                passed &= actualRows.GetValue(actualRanks[rank])!.Equals(referenceRows.GetValue(referenceRanks[rank])!);',
        '                passed &= actualRows.GetValue(actualRanks[rank])!.Equals(referenceRows.GetValue(referenceRanks[rank])!)\n'
        '                    && access.Get<GrainVector[]>(actual, "' + COLD + '")[actualRanks[rank]]\n'
        '                        == access.Get<GrainVector[]>(reference, "' + COLD + '")[referenceRanks[rank]];')
    source[path] = s

    path = PROBE + "Program.SphereCcdFixtures.cs"
    source[path] = once(source[path], 'lateGeometry.NormalRowBytes == 88', 'lateGeometry.NormalRowBytes == 64')
    assert all(source[path] != original[path] for path in source)
    assert all('"WallVelocity"' not in text for text in source.values()), "unadapted row reflection"
    return source


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--patch", type=Path, required=True)
    parser.add_argument("--manifest", type=Path)
    args = parser.parse_args()
    root = args.source.resolve()
    assert root != Path(__file__).resolve().parents[2] and not (root / ".git").exists(), "only a disposable source copy is allowed"
    numeric = (root / "src/Engine.Physics/Grains/RiceGrainSphereRows.cs").read_bytes().decode("utf-8")
    assert 'private GrainVector[] ' + COLD in numeric, "apply impl.py layout before adapting its fixtures"
    original = {PROBE + name: (root / (PROBE + name)).read_bytes().decode("utf-8") for name in NAMES}
    source = transform(original)
    patch = "".join("".join(difflib.unified_diff(original[path].splitlines(keepends=True), text.splitlines(keepends=True),
        fromfile="a/" + path, tofile="b/" + path)) for path, text in sorted(source.items()))
    manifest = {"scope": "fixture-only same-slot cold WallVelocity adaptation; all numerical oracles retained",
        "normal_row_bytes": 64, "files": {path: {"before_sha256": hashlib.sha256(original[path].encode()).hexdigest(),
            "after_sha256": hashlib.sha256(text.encode()).hexdigest()} for path, text in source.items()},
        "preserved": ["original wall input values and slots", "target/checked gap/RNE predicates and short-circuit order",
            "row.Equals checks plus separate same-slot cold comparison", "geometry partial-failure comparison",
            "all original case counts, overflow requirements, Save and public-state checks"]}
    for path, text in source.items():
        (root / path).write_bytes(text.encode("utf-8"))
    args.patch.parent.mkdir(parents=True, exist_ok=True)
    args.patch.write_text(patch, encoding="utf-8")
    if args.manifest:
        args.manifest.parent.mkdir(parents=True, exist_ok=True)
        args.manifest.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"fixture_files": sorted(source), "normal_row_bytes": 64}))


if __name__ == "__main__":
    main()
