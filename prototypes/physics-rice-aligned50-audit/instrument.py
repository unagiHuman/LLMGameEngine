#!/usr/bin/env python3
"""Add coarse, overlapping private clocks to a disposable aligned50 source copy.

Usage: python instrument.py SOURCE_ROOT [--patch OUTPUT.patch] [--manifest OUTPUT.json]
The normal checkout and Git worktrees are refused. No build or engine is run.
Clocks/counts reset on every StepPersistent trial, not on the outer retry loop.
Original method attributes stay in place; try/finally can change inlining/JIT.
Never use this observer's elapsed time as an optimization speedup measurement.
"""
import argparse
import difflib
import hashlib
import json
from pathlib import Path
import re


PREFIX = "auditLoadAligned"
GRAINS = "src/Engine.Physics/Grains/"
METHODS = [
    ("RiceGrainSphereRows.cs", "private void SolveSphereCcdNormals(GrainScalar dt)", "SolveSphereCcdNormals"),
    ("RiceGrainSphereRows.cs", "private void SolveSphereCcdFriction()", "SolveSphereCcdFriction"),
    ("RiceGrainAdaptiveSupport.cs", "private void SolveAdaptiveSupportCoreWithRoster(GrainScalar dt, bool trackVelocity, int newCount, bool rosterPrepared)", "SolveAdaptiveSupportCoreWithRoster"),
    ("RiceGrainSphereRows.cs", "private void RelaxSphereCcdRows(GrainBowlPose pose, GrainScalar dt)", "RelaxSphereCcdRows"),
    ("RiceGrainContacts.cs", "private void EnsurePairs(ref int maximumPairs)", "EnsurePairs"),
    ("RiceGrainWorld.cs", "private bool PairMarginExhausted()", "PairMarginExhausted"),
    ("RiceGrainWorld.cs", "private void BuildPairs(GrainVector[] positions)", "BuildPairs"),
    ("RiceGrainContacts.cs", "private (long Pair, long Bowl) ContactResidual(GrainBowlPose pose, ref int maximumPairs, ref int tests)", "ContactResidual"),
]
SCOPES = [entry[2] for entry in METHODS] + ["FinalClassification", "RepairBowl"]
COUNTS = [
    "FinalClassificationBelow", "FinalClassificationEqual", "FinalClassificationAbove",
    "SupportCutoffPrepareCalls", "SupportCutoffZeroDivisorCalls",
    "SupportGateCalls", "SupportGateFastCalls", "SupportGateFallbackCalls", "SupportGateSecondClauseCalls",
]
FIELDS = [PREFIX + scope + suffix for scope in SCOPES for suffix in ("Ticks", "Calls")]
FIELDS += [PREFIX + name for name in COUNTS]
MARKER = "// aligned50 private coarse observer; scopes overlap"


def unique(text, needle):
    assert text.count(needle) == 1, ("expected one source anchor", needle, text.count(needle))
    return text.index(needle)


def close_brace(text, opening):
    """Match C# braces, ignoring comments and ordinary/verbatim/raw literals."""
    assert text[opening] == "{"
    depth, at = 1, opening + 1
    while at < len(text):
        if text.startswith("//", at):
            end = text.find("\n", at + 2)
            at = len(text) if end < 0 else end + 1
            continue
        if text.startswith("/*", at):
            end = text.find("*/", at + 2)
            assert end >= 0, "unterminated source comment"
            at = end + 2
            continue
        if text.startswith('@"', at):
            at += 2
            while at < len(text):
                if text.startswith('""', at):
                    at += 2
                elif text[at] == '"':
                    at += 1
                    break
                else:
                    at += 1
            continue
        if text.startswith('"""', at):
            width = len(re.match(r'"+', text[at:]).group())
            end = text.find('"' * width, at + width)
            assert end >= 0, "unterminated raw source string"
            at = end + width
            continue
        if text[at] in ('"', "'"):
            quote = text[at]
            at += 1
            while at < len(text):
                if text[at] == "\\":
                    at += 2
                elif text[at] == quote:
                    at += 1
                    break
                else:
                    at += 1
            continue
        if text[at] == "{":
            depth += 1
        elif text[at] == "}":
            depth -= 1
            if depth == 0:
                return at
        at += 1
    raise AssertionError("unterminated source body")


def method_body(text, signature):
    start = unique(text, signature)
    opening = text.index("{", start + len(signature))
    return opening, close_brace(text, opening)


def timed_statement(statement, indent, scope):
    """Wrap a complete statement (method contents or loop) without changing it."""
    stamp = PREFIX + scope + "Started"
    lines = statement.strip("\n").rstrip().splitlines()
    wrapped = "\n".join("    " + line for line in lines)
    return (
        f"{indent}long {stamp} = System.Diagnostics.Stopwatch.GetTimestamp();\n"
        f"{indent}unchecked {{ {PREFIX}{scope}Calls++; }}\n"
        f"{indent}try\n{indent}{{\n{wrapped}\n{indent}}}\n"
        f"{indent}finally\n{indent}{{\n"
        f"{indent}    unchecked {{ {PREFIX}{scope}Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - {stamp}; }}\n"
        f"{indent}}}"
    )


def wrap_method(text, signature, scope):
    opening, closing = method_body(text, signature)
    signature_start = text.rfind("\n", 0, unique(text, signature)) + 1
    indent = text[signature_start:unique(text, signature)] + "    "
    body = timed_statement(text[opening + 1:closing], indent, scope)
    return text[:opening + 1] + "\n" + body + "\n" + indent[:-4] + text[closing:]


def transform(original):
    source = dict(original)
    assert all(PREFIX not in value and MARKER not in value for value in source.values()), "already instrumented"

    support_path = GRAINS + "RiceGrainAdaptiveSupport.cs"
    support = source[support_path]
    signature = "private void PrepareAdaptiveSupportCutoffWithDivisor(int index, long divisor)"
    opening, _ = method_body(support, signature)
    inserted = (f"\n        unchecked {{ {PREFIX}SupportCutoffPrepareCalls++; "
                f"if (divisor == 0) {PREFIX}SupportCutoffZeroDivisorCalls++; }}")
    support = support[:opening + 1] + inserted + support[opening + 1:]

    signature = "private bool AdaptiveSupportUnsafeAtSpeed(int index, long speed, GrainScalar dt)"
    opening, closing = method_body(support, signature)
    body = support[opening + 1:closing]
    original_fast = "            return speed < adaptiveSupportCutoff[index];"
    unique(body, original_fast)
    body = body.replace(original_fast,
        f"        {{\n            unchecked {{ {PREFIX}SupportGateFastCalls++; }}\n"
        + original_fast + "\n        }")
    original_fallback = "        return speed < sphereNormalRows[index].TargetRaw"
    unique(body, original_fallback)
    body = body.replace(original_fallback,
        f"        unchecked\n        {{\n            {PREFIX}SupportGateFallbackCalls++;\n"
        f"            if (speed < sphereNormalRows[index].TargetRaw) {PREFIX}SupportGateSecondClauseCalls++;\n"
        "        }\n" + original_fallback)
    body = f"\n        unchecked {{ {PREFIX}SupportGateCalls++; }}" + body
    support = support[:opening + 1] + body + support[closing:]
    source[support_path] = support

    persistent_path = GRAINS + "RiceGrainPersistentContacts.cs"
    persistent = source[persistent_path]
    classification_anchor = "            int airborne = 0, escaped = 0;"
    anchor = unique(persistent, classification_anchor)
    loop_start = persistent.index("            for (int i = 0; i < Count; i++)", anchor)
    opening = persistent.index("{", loop_start)
    closing = close_brace(persistent, opening)
    statement = persistent[loop_start:closing + 1]
    local_anchor = "                var local = pose.InverseRotate(candidatePosition[i] - pose.Position);"
    unique(statement, local_anchor)
    statement = statement.replace(local_anchor, local_anchor + (
        f"\n                unchecked\n                {{\n"
        f"                    if (local.YRaw < BowlDepth) {PREFIX}FinalClassificationBelow++;\n"
        f"                    else if (local.YRaw == BowlDepth) {PREFIX}FinalClassificationEqual++;\n"
        f"                    else {PREFIX}FinalClassificationAbove++;\n                }}"))
    persistent = persistent[:loop_start] + timed_statement(statement, "            ", "FinalClassification") + persistent[closing + 1:]

    bowl_loop = "                for (int i = 0; i < Count; i++) SolveBowl(i, pose, pose, false);"
    unique(persistent, bowl_loop)
    persistent = persistent.replace(bowl_loop, timed_statement(bowl_loop, "                ", "RepairBowl"))
    signature = "private void StepPersistent(bool toss, int ccdWidthLimit = 0)"
    opening, _ = method_body(persistent, signature)
    # Keep the existing reentrancy check first. Retry-count zero must be checked
    # by the consumer before interpreting these trial-local counters as a Tick.
    reset_anchor = "        stepping = true;"
    at = persistent.index(reset_anchor, opening)
    assert at < persistent.index("        try", at), "unexpected StepPersistent entry"
    reset = "\n" + "\n".join(f"        {name} = 0;" for name in FIELDS)
    persistent = persistent[:at + len(reset_anchor)] + reset + persistent[at + len(reset_anchor):]
    source[persistent_path] = persistent

    for filename, signature, scope in METHODS:
        path = GRAINS + filename
        source[path] = wrap_method(source[path], signature, scope)

    world_path = GRAINS + "RiceGrainWorld.cs"
    world = source[world_path]
    class_anchor = "public sealed partial class RiceGrainWorld\n{"
    unique(world, class_anchor)
    fields = "\n    " + MARKER + "\n"
    fields += "\n".join("    private long " + name + ";" for name in FIELDS) + "\n"
    world = world.replace(class_anchor, class_anchor + fields)
    source[world_path] = world
    assert all(source[path] != original[path] for path in source), "an intended file was not changed"
    for name in FIELDS:
        assert source[world_path].count("private long " + name + ";") == 1
        assert source[persistent_path].count(name + " = 0;") == 1
    return source


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("sourceRoot", type=Path)
    parser.add_argument("--patch", type=Path)
    parser.add_argument("--manifest", type=Path)
    args = parser.parse_args()
    root = args.sourceRoot.resolve()
    normal = Path(__file__).resolve().parents[2]
    assert root != normal and not (root / ".git").exists(), "instrument only a disposable source copy"
    paths = sorted({GRAINS + entry[0] for entry in METHODS} | {GRAINS + "RiceGrainPersistentContacts.cs"})
    original = {path: (root / path).read_bytes().decode("utf-8") for path in paths}
    source = transform(original)  # Complete all source assertions before any write.
    patch = "".join("".join(difflib.unified_diff(original[path].splitlines(keepends=True), source[path].splitlines(keepends=True),
        fromfile="a/" + path, tofile="b/" + path)) for path in paths)
    manifest = {
        "scope": "private overlapping method/scope clocks; StepPersistent-trial counters; no per-row clock",
        "fields": FIELDS,
        "overlap": ["RelaxSphereCcdRows includes its own per-row normal/friction work, outside the separately timed batch methods", "ContactResidual includes EnsurePairs",
            "EnsurePairs may include PairMarginExhausted and BuildPairs", "pair/repair/Velocity scopes are not additive"],
        "limits": ["try/finally and retained AggressiveInlining attributes can change JIT/inlining",
            "all observer counters reset per StepPersistent; require successful Tick RetryCount == 0",
            "support gate second-clause counter deliberately repeats the pure speed<Target comparison",
            "classification counts include only grains reached after original Bound/axis checks",
            "no speedup claim from instrumented elapsed time"],
        "files": {path: {"before_sha256": hashlib.sha256(original[path].encode()).hexdigest(),
            "after_sha256": hashlib.sha256(source[path].encode()).hexdigest()} for path in paths},
    }
    for path in paths:
        (root / path).write_bytes(source[path].encode("utf-8"))
    if args.patch:
        args.patch.parent.mkdir(parents=True, exist_ok=True)
        args.patch.write_text(patch, encoding="utf-8")
    if args.manifest:
        args.manifest.parent.mkdir(parents=True, exist_ok=True)
        args.manifest.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"instrumented_files": len(paths), "private_fields": len(FIELDS), "sourceRoot": str(root)}))


if __name__ == "__main__":
    main()
