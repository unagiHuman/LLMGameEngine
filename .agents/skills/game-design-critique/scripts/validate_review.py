#!/usr/bin/env python3
"""Validate a game-design review record's structure and evidence links.

This does not test or score whether a game is fun. It checks the review contract.
Requires only Python 3 standard library.
"""
from __future__ import annotations

import argparse
import copy
import json
from pathlib import Path
import sys

DIMENSIONS = (
    "target_experience",
    "core_loop",
    "meaningful_choices",
    "feedback",
    "risk_reward",
    "mastery_pacing",
    "balance",
    "replay_motivation",
)
RISK = {"high", "medium", "low", "unknown"}
CONFIDENCE = {"high", "medium", "low"}
EVIDENCE = {"source", "inference", "playtest", "telemetry"}
MODES = {"desk", "playtest", "mixed"}


def check(data: object) -> list[str]:
    errors: list[str] = []
    if not isinstance(data, dict):
        return ["review root must be an object"]

    if data.get("schema_version") != 1:
        errors.append("schema_version must be 1")
    if data.get("review_mode") not in MODES:
        errors.append("review_mode must be desk, playtest, or mixed")
    if any(key in data for key in ("fun_score", "overall_fun", "proven_fun")):
        errors.append("subjective global fun score or proof is not supported")

    for field in ("project", "reviewed_ref", "target_experience"):
        if not isinstance(data.get(field), str) or not data[field].strip():
            errors.append(f"{field} must be nonempty text")

    evidence = data.get("evidence")
    if not isinstance(evidence, list) or not evidence:
        errors.append("evidence must be a nonempty array")
        evidence = []
    evidence_ids: set[str] = set()
    evidence_kinds: set[str] = set()
    for i, entry in enumerate(evidence):
        if not isinstance(entry, dict):
            errors.append(f"evidence[{i}] must be an object")
            continue
        identifier = entry.get("id")
        if not isinstance(identifier, str) or not identifier.strip() or identifier in evidence_ids:
            errors.append(f"evidence[{i}] id must be nonempty and unique")
        else:
            evidence_ids.add(identifier)
        if entry.get("kind") not in EVIDENCE:
            errors.append(f"evidence[{i}] kind is invalid")
        else:
            evidence_kinds.add(entry["kind"])
        for field in ("ref", "description"):
            if not isinstance(entry.get(field), str) or not entry[field].strip():
                errors.append(f"evidence[{i}].{field} must be nonempty")

    if data.get("review_mode") == "desk" and evidence_kinds & {"playtest", "telemetry"}:
        errors.append("desk reviews cannot claim measured/observed evidence")
    if data.get("review_mode") == "playtest" and "playtest" not in evidence_kinds:
        errors.append("playtest reviews need playtest evidence")

    def reference_ids(entry: dict, context: str) -> None:
        refs = entry.get("evidence_ids")
        if not isinstance(refs, list) or not refs:
            errors.append(f"{context}.evidence_ids must be nonempty array")
        elif any(not isinstance(v, str) or v not in evidence_ids for v in refs):
            errors.append(f"{context}.evidence_ids has unknown reference")

    criteria = data.get("criteria")
    if not isinstance(criteria, dict):
        errors.append("criteria must be an object")
        criteria = {}
    if set(criteria) != set(DIMENSIONS):
        missing = sorted(set(DIMENSIONS) - set(criteria))
        extra = sorted(set(criteria) - set(DIMENSIONS))
        errors.append(f"criteria dimensions mismatch: missing={missing} extra={extra}")
    for dimension in DIMENSIONS:
        v = criteria.get(dimension)
        if not isinstance(v, dict):
            continue
        if v.get("risk") not in RISK:
            errors.append(f"criteria.{dimension}.risk invalid")
        if v.get("confidence") not in CONFIDENCE:
            errors.append(f"criteria.{dimension}.confidence invalid")
        if not isinstance(v.get("reason"), str) or not v["reason"].strip():
            errors.append(f"criteria.{dimension}.reason missing")
        reference_ids(v, f"criteria.{dimension}")

    issues = data.get("issues")
    if not isinstance(issues, list):
        errors.append("issues must be an array")
        issues = []
    issue_ids: set[str] = set()
    for i, issue in enumerate(issues):
        if not isinstance(issue, dict):
            errors.append(f"issues[{i}] must be an object")
            continue
        key = issue.get("id")
        if not isinstance(key, str) or not key.strip() or key in issue_ids:
            errors.append(f"issues[{i}].id must be unique")
        else:
            issue_ids.add(key)
        if issue.get("severity") not in RISK - {"unknown"}:
            errors.append(f"issues[{i}].severity invalid")
        if issue.get("dimension") not in DIMENSIONS:
            errors.append(f"issues[{i}].dimension invalid")
        for field in ("fact", "inference"):
            if not isinstance(issue.get(field), str) or not issue[field].strip():
                errors.append(f"issues[{i}].{field} missing")
        reference_ids(issue, f"issues[{i}]")

    for field in ("mda", "experiments"):
        if not isinstance(data.get(field), list) or not data[field]:
            errors.append(f"{field} must be nonempty array")

    mda = data.get("mda") if isinstance(data.get("mda"), list) else []
    for i, row in enumerate(mda):
        if not isinstance(row, dict):
            errors.append(f"mda[{i}] must be object")
            continue
        for field in ("mechanic", "dynamics_prediction", "target_aesthetics", "test"):
            if not isinstance(row.get(field), str) or not row[field].strip():
                errors.append(f"mda[{i}].{field} missing")
        reference_ids(row, f"mda[{i}]")

    experiments = data.get("experiments") if isinstance(data.get("experiments"), list) else []
    experiment_ids: set[str] = set()
    for i, exp in enumerate(experiments):
        if not isinstance(exp, dict):
            errors.append(f"experiments[{i}] must be object")
            continue
        identifier = exp.get("id")
        if not isinstance(identifier, str) or not identifier.strip() or identifier in experiment_ids:
            errors.append(f"experiments[{i}].id must be unique")
        else:
            experiment_ids.add(identifier)
        related = exp.get("issue_ids")
        if not isinstance(related, list) or not related or any(v not in issue_ids for v in related):
            errors.append(f"experiments[{i}].issue_ids invalid")
        for field in ("intervention", "predicted_dynamics", "target_experience",
                      "test_plan", "decision_rule"):
            if not isinstance(exp.get(field), str) or not exp[field].strip():
                errors.append(f"experiments[{i}].{field} missing")
        if not isinstance(exp.get("metrics"), list) or not exp["metrics"] or any(
            not isinstance(v, str) or not v.strip() for v in exp["metrics"]
        ):
            errors.append(f"experiments[{i}].metrics invalid")
        if not isinstance(exp.get("side_effects"), list) or not exp["side_effects"]:
            errors.append(f"experiments[{i}].side_effects missing")
        if exp.get("status") not in {"not_run", "in_progress", "observed"}:
            errors.append(f"experiments[{i}].status invalid")
        if data.get("review_mode") == "desk" and exp.get("status") != "not_run":
            errors.append(f"experiments[{i}] desk review cannot report execution")
        reference_ids(exp, f"experiments[{i}]")

    if not isinstance(data.get("unknowns"), list):
        errors.append("unknowns must be an array")
    return errors


def self_test(payload: dict) -> list[str]:
    failures: list[str] = []
    if check(payload):
        failures.append("valid fixture did not pass")
    mutations = [
        ("unknown evidence", lambda v: v["criteria"]["core_loop"]["evidence_ids"].append("E404")),
        ("invalid risk", lambda v: v["criteria"]["balance"].update(risk="perfect")),
        ("false completed playtest", lambda v: v["experiments"][0].update(status="observed")),
        ("missing dimension", lambda v: v["criteria"].pop("feedback")),
        ("unsupported fun score", lambda v: v.update(fun_score=99)),
    ]
    for name, mutate in mutations:
        altered = copy.deepcopy(payload)
        mutate(altered)
        if not check(altered):
            failures.append(f"invalid fixture accepted: {name}")
    return failures


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "review", nargs="?", type=Path,
        default=Path(__file__).resolve().parent.parent / "examples" / "lantern-trail-review.json"
    )
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()
    try:
        data = json.loads(args.review.read_text(encoding="utf-8"))
    except (OSError, ValueError) as exc:
        print(f"ERROR: cannot read review: {exc}", file=sys.stderr)
        return 2
    errors = check(data)
    if args.self_test and isinstance(data, dict):
        errors += self_test(data)
    if errors:
        for error in errors:
            print(f"FAIL: {error}", file=sys.stderr)
        return 1
    print("PASS: schema/evidence/experiment consistency only (not playtesting)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
