#!/usr/bin/env python3
"""V2: prune inactive edges from the private topology.py candidate.

python topology_pruned.py PRIVATE_V1_SOURCE --patch NUMERIC.patch \
    --manifest OUTPUT.json [--fixtures --fixture-patch FOCUSED.patch] [--dry-run]

The parent must already contain the frozen topology.py helper and fixtures.
Only validated adjacency storage changes. Original numerical cold preparation,
canonical solve order and dt-dependent state remain untouched. No engine runs.
"""
import argparse
import difflib
import hashlib
import json
from pathlib import Path

HELPER_PATH = "src/Engine.Physics/Grains/RiceGrainRetainedTopology.cs"
FIXTURE_PATH = "src/Engine.Physics.RiceProbe/Program.RetainedTopologyFixtures.cs"

OLD_RESTORE = r'''    private bool TryRestoreRefinedSupportTopology()
    {
        if (AdaptiveSolverProfile != RiceAdaptiveSolverProfile.Refined || !refinedSupportTopologyRetained) return false;
        refinedSupportTopologyRetained = false;
        if (adaptiveSupportTopologyGeneration == int.MaxValue
            || refinedSupportTopologyGeneration != adaptiveSupportTopologyGeneration
            || refinedSupportTopologyCount > activePersistentCount) return false;
        // OrderSphereActiveContacts constructs a unique active roster from
        // activePersistentFlags. Retain every old edge only if that same slot
        // is still active with exactly the same endpoints. Extra active rows
        // are registered below by the original canonical full-scan path.
        for (int at = 0; at < refinedSupportTopologyCount; at++)
        {
            int index = refinedSupportTopologySlots[at];
            if ((uint)index >= (uint)workingPersistentContactCount || !activePersistentFlags[index]
                || adaptiveSupportTopologyMembership[index] != adaptiveSupportTopologyGeneration
                || refinedSupportTopologyKeys[index] != RefinedSupportTopologyKey(sphereNormalRows[index].A, sphereNormalRows[index].B))
            { auditLoadTopologyRejectedEdges++; return false; }
        }
        auditLoadTopologyRestoreCalls++;
        auditLoadTopologyRetainedRows += refinedSupportTopologyCount;
        return true;
    }
'''

NEW_RESTORE = r'''    private bool TryRestoreRefinedSupportTopology()
    {
        if (AdaptiveSolverProfile != RiceAdaptiveSolverProfile.Refined || !refinedSupportTopologyRetained) return false;
        refinedSupportTopologyRetained = false;
        if (adaptiveSupportTopologyGeneration == int.MaxValue
            || refinedSupportTopologyGeneration != adaptiveSupportTopologyGeneration) return false;
        // Validate ALL old edges before touching any chain, including inactive
        // edges. A changed endpoint or membership always takes the cold path.
        // Active-count shrinkage alone is safe: those edges can be unlinked.
        bool prune = false;
        for (int at = 0; at < refinedSupportTopologyCount; at++)
        {
            int index = refinedSupportTopologySlots[at];
            if ((uint)index >= (uint)workingPersistentContactCount
                || adaptiveSupportTopologyMembership[index] != adaptiveSupportTopologyGeneration
                || refinedSupportTopologyKeys[index] != RefinedSupportTopologyKey(sphereNormalRows[index].A, sphereNormalRows[index].B))
            { auditLoadTopologyRejectedEdges++; return false; }
            prune |= !activePersistentFlags[index];
        }
        if (prune)
        {
            // Every body chain is visited once. Each edge occurs at most twice
            // (wall edges once), so even malformed/cyclic chains are bounded by
            // 2E visits and fall back to the original full rebuild. If a late
            // chain check fails, that rebuild overwrites all partially spliced
            // heads/next links before the graph can be consumed.
            int remaining = refinedSupportTopologyCount * 2;
            for (int body = 0; body < Count; body++)
            {
                int previous = -1;
                for (int index = adaptiveSupportHeads[body]; index >= 0;)
                {
                    if (remaining-- == 0 || (uint)index >= (uint)workingPersistentContactCount
                        || adaptiveSupportTopologyMembership[index] != adaptiveSupportTopologyGeneration)
                    { auditLoadTopologyRejectedEdges++; return false; }
                    auditLoadTopologyPruneVisits++;
                    ref var row = ref sphereNormalRows[index];
                    bool atA = row.A == body;
                    if (!atA && row.B != body) { auditLoadTopologyRejectedEdges++; return false; }
                    int next = atA ? adaptiveSupportNextA[index] : adaptiveSupportNextB[index];
                    if (activePersistentFlags[index]) previous = index;
                    else if (previous < 0) adaptiveSupportHeads[body] = next;
                    else if (sphereNormalRows[previous].A == body) adaptiveSupportNextA[previous] = next;
                    else adaptiveSupportNextB[previous] = next;
                    index = next;
                }
            }
            // Keep only surviving edges. Clear removed membership AFTER every
            // chain was walked (a pair has two incidences). If a removed slot is
            // active again later, the original canonical registration must add
            // it back instead of mistaking its stale membership for a live edge.
            int kept = 0;
            for (int at = 0; at < refinedSupportTopologyCount; at++)
            {
                int index = refinedSupportTopologySlots[at];
                if (activePersistentFlags[index]) refinedSupportTopologySlots[kept++] = index;
                else { adaptiveSupportTopologyMembership[index] = 0; auditLoadTopologyPrunedRows++; }
            }
            refinedSupportTopologyCount = kept;
        }
        // Extra active edges and rank changes are handled by the unchanged
        // original canonical registration below BeginAdaptiveSupportTopology.
        auditLoadTopologyRestoreCalls++;
        auditLoadTopologyRetainedRows += refinedSupportTopologyCount;
        return true;
    }
'''


def one(text, old, new):
    assert text.count(old) == 1, ("pruned topology parent anchor changed", old, text.count(old))
    return text.replace(old, new)


def transform(root):
    original = {HELPER_PATH: (root / HELPER_PATH).read_text()}
    text = one(original[HELPER_PATH], OLD_RESTORE, NEW_RESTORE)
    text = one(text,
        "    private long auditLoadTopologyRejectedEdges, auditLoadTopologyColdGraphs, auditLoadTopologyRetainedRows;",
        "    private long auditLoadTopologyRejectedEdges, auditLoadTopologyColdGraphs, auditLoadTopologyRetainedRows;\n"
        "    private long auditLoadTopologyPrunedRows, auditLoadTopologyPruneVisits;")
    text = one(text,
        "        auditLoadTopologyRejectedEdges = auditLoadTopologyColdGraphs = auditLoadTopologyRetainedRows = 0;",
        "        auditLoadTopologyRejectedEdges = auditLoadTopologyColdGraphs = auditLoadTopologyRetainedRows = 0;\n"
        "        auditLoadTopologyPrunedRows = auditLoadTopologyPruneVisits = 0;")
    return original, {HELPER_PATH: text}


def focused(root):
    original = {FIXTURE_PATH: (root / FIXTURE_PATH).read_text()}
    text = original[FIXTURE_PATH]
    text = one(text,
        '"append-front", "remove", "endpoint", "membership", "empty", "wrap", "begin"',
        '"append-front", "remove", "remove-wall", "remove-many", "remove-append", "reactivate", '
        '"endpoint", "membership", "inactive-endpoint", "inactive-membership", "empty", "wrap", "begin"')
    text = one(text,
        'bool expectedRestore = scenario is "same-dt" or "changed-dt" or "dt-only" or "rank-permutation" or "append-front";',
        'bool expectedRestore = scenario is "same-dt" or "changed-dt" or "dt-only" or "rank-permutation" or "append-front"\n'
        '                or "remove" or "remove-wall" or "remove-many" or "remove-append" or "reactivate" or "empty";')
    text = one(text, 'if (scenario == "append-front")', 'if (scenario is "append-front" or "remove-append")')
    text = one(text,
        '            if (scenario is "remove" or "empty")',
        '            if (scenario is "remove" or "remove-wall" or "remove-many" or "remove-append" or "reactivate"\n'
        '                or "inactive-endpoint" or "inactive-membership" or "empty")')
    text = one(text,
        '''                    if (scenario == "empty") Array.Clear(a.Get<bool[]>(world,"activePersistentFlags"));
                    else a.Get<bool[]>(world,"activePersistentFlags")[1] = false;
                    a.Set(world,"activePersistentCount",scenario == "empty" ? 0 : twin.Count-1); twin.Order(world);''',
        '''                    var flags = a.Get<bool[]>(world,"activePersistentFlags");
                    if (scenario == "empty") Array.Clear(flags);
                    else if (scenario == "remove-many") { flags[0]=flags[1]=flags[4]=false; }
                    else flags[scenario is "remove-wall" or "inactive-endpoint" or "inactive-membership" ? 0 : 1] = false;
                    a.Set(world,"activePersistentCount",scenario == "empty" ? 0 : twin.Count-(scenario == "remove-many" ? 3 : 1));
                    twin.Order(world);''')
    text = one(text,
        '            if (scenario == "endpoint")',
        '            if (scenario is "endpoint" or "inactive-endpoint")')
    text = one(text,
        '''                    var row = rows[0]; row.A = 12; rows[0] = row; twin.Order(world);''',
        '''                    var row = rows[0]; row.A = 12; rows[0] = row;
                    if (scenario == "inactive-endpoint")
                    {
                        var normal = a.Get<Array>(world,"sphereNormalRows"); object prepared = normal.GetValue(0)!;
                        a.Row("A").SetValue(prepared,12); normal.SetValue(prepared,0);
                    }
                    twin.Order(world);''')
    text = one(text,
        '            if (scenario == "membership")',
        '            if (scenario is "membership" or "inactive-membership")')
    text = one(text,
        '''            Check(twin.Same() && reused == expectedRestore,"topology-"+scenario);
            if (expectedRestore) restores++; else cold++;''',
        '''            Check(twin.Same() && reused == expectedRestore,"topology-"+scenario);
            if (scenario is "remove" or "remove-wall" or "remove-many" or "remove-append" or "reactivate" or "empty")
            {
                int removed = scenario == "empty" ? twin.Count : scenario == "remove-many" ? 3 : 1;
                long pruned = a.Get<long>(twin.Actual,"auditLoadTopologyPrunedRows");
                long visits = a.Get<long>(twin.Actual,"auditLoadTopologyPruneVisits");
                Check(pruned == removed && visits > 0 && visits <= 2*twin.Count,"pruned-linear-"+scenario);
                if (scenario == "reactivate")
                {
                    long priorRestore = a.Get<long>(twin.Actual,"auditLoadTopologyRestoreCalls");
                    foreach (var world in twin.Worlds)
                    {
                        a.Get<bool[]>(world,"activePersistentFlags")[1]=true;
                        a.Set(world,"activePersistentCount",twin.Count); twin.Order(world);
                    }
                    twin.FullPrepare(new(1311));
                    Check(twin.Same() && a.Get<long>(twin.Actual,"auditLoadTopologyRestoreCalls")==priorRestore+1,
                        "reactivated-edge-registers-again");
                }
            }
            if (expectedRestore) restores++; else cold++;''')
    return original, {FIXTURE_PATH: text}


def diff(original, changed):
    return "".join("".join(difflib.unified_diff(original[path].splitlines(keepends=True), text.splitlines(keepends=True),
        fromfile="a/"+path, tofile="b/"+path)) for path, text in sorted(changed.items()))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--patch", type=Path, required=True)
    parser.add_argument("--manifest", type=Path, required=True)
    parser.add_argument("--fixtures", action="store_true")
    parser.add_argument("--fixture-patch", type=Path)
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args()
    root = args.source.resolve()
    assert root != Path(__file__).resolve().parents[2] and not (root/".git").exists(), "only a disposable source copy is allowed"
    assert args.fixtures or args.fixture_patch is None, "--fixture-patch requires --fixtures"
    original, changed = transform(root)
    fixture_original, fixture_changed = focused(root) if args.fixtures else ({}, {})
    before, after = original | fixture_original, changed | fixture_changed
    manifest = {
        "parent": "frozen topology.py v1 source; base e291f63/gain100",
        "scope": "Refined topology storage only; inactive edges unlinked and retained list compacted",
        "numeric_files": sorted(changed), "fixture_files": sorted(fixture_changed),
        "additional_arrays": 0, "parent_array_payload_bytes": 393216,
        "complexity": "validate E old edges; if any inactive, walk Count body heads plus <=2E incidences and compact E slots",
        "identity": ["all old slot endpoints and membership checked before mutation", "inactive memberships cleared after all chains",
            "active ranks and new edges registered by unchanged canonical loop", "original cold numerical/gate/velocity behavior retained"],
        "fallback": ["endpoint or membership mismatch including inactive", "generation max/mismatch", "out-of-range or bounded malformed chain"],
        "allowed_public_work_differences": ["SupportTopologyBuildRows", "SupportTopologyReuseRows"],
        "required_public_work_identity": "BuildRows+ReuseRows sum; all other work/statistics; full Save",
        "new_private_counters": ["auditLoadTopologyPrunedRows", "auditLoadTopologyPruneVisits"],
        "observer_scope": "reset by BeginAdaptiveSupport, same as v1; no clock",
        "source_modified": not args.dry_run,
        "files": {p: {"before_sha256": hashlib.sha256(before[p].encode()).hexdigest(),
            "after_sha256": hashlib.sha256(t.encode()).hexdigest()} for p,t in after.items()}}
    args.patch.parent.mkdir(parents=True, exist_ok=True); args.patch.write_text(diff(original, changed))
    if args.fixtures:
        fixture_path = args.fixture_patch or args.patch.with_name(args.patch.stem+"-fixtures"+args.patch.suffix)
        fixture_path.parent.mkdir(parents=True, exist_ok=True); fixture_path.write_text(diff(fixture_original, fixture_changed))
        manifest["fixture_patch"] = str(fixture_path)
    args.manifest.parent.mkdir(parents=True, exist_ok=True); args.manifest.write_text(json.dumps(manifest,indent=2)+"\n")
    if not args.dry_run:
        for p,t in after.items(): (root/p).write_text(t)
    print(json.dumps({"numeric_files": sorted(changed), "fixture_files": sorted(fixture_changed), "source_modified": not args.dry_run}))


if __name__ == "__main__":
    main()
