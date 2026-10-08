"""Compare fixed-distance and mixed-distance imitation at equal training budgets."""
from __future__ import annotations

import argparse
import json
from pathlib import Path
import random
import shutil
import sys
import time
import traceback

import run as pilot

torch = pilot.torch
ROOT = pilot.ROOT
INSTRUCTIONS = pilot.INSTRUCTIONS
STEP = pilot.STEP


class Environment(pilot.Environment):
    def reset(self, seed, instruction, horizon, goal_steps=8):
        return self.call(dict(op="reset", seed=seed, instruction=instruction,
                              horizon=horizon, goalSteps=goal_steps))


def start_pose(obs):
    return (obs["xRaw"], obs["yRaw"], obs["zRaw"], obs["grounded"])


def cases(seeds, goals):
    return [(seed, goals[i % len(goals)]) for i, seed in enumerate(seeds)]


def collect(env, episode_cases, config, output):
    rows, episodes = [], []
    with output.open("w", encoding="utf-8") as stream:
        for seed, goal in episode_cases:
            pair = []
            for instruction in INSTRUCTIONS:
                response = env.reset(seed, instruction, config["horizon"], goal)
                pair.append(response["observation"])
                initial, actions = response["observation"], []
                while not response["done"]:
                    obs = response["observation"]
                    action = pilot.teacher(obs)
                    row = dict(seed=seed, goalSteps=goal, instruction=instruction,
                               observation=obs, action=action)
                    stream.write(json.dumps(row, ensure_ascii=False) + "\n")
                    rows.append(row)
                    actions.append(action)
                    response = env.step(action)
                if not response["success"]:
                    raise AssertionError(f"teacher failed: {seed}/{goal}/{instruction}")
                episodes.append(dict(seed=seed, goalSteps=goal, instruction=instruction,
                    initial=initial, actions=actions, final=response))
            pilot.assert_pair(pair)
            print(f"collected {output.stem}: {len(episodes)} episodes", flush=True)
    return rows, episodes


def reuse_fixed_data(baseline, config, output):
    report = json.loads((baseline / "report.json").read_text(encoding="utf-8"))
    old_config = json.loads((baseline / "frozen-config.json").read_text(encoding="utf-8"))
    for key in ("trainSeeds", "horizon", "width", "heads", "layers", "feedForward",
                "epochs", "batchSize", "learningRate", "trainingSeeds"):
        if old_config[key] != config[key]:
            raise AssertionError(f"baseline configuration differs: {key}")
    original = baseline / "train.jsonl"
    if report["status"] != "completed" or pilot.sha(original) != report["dataset"]["trainSha256"]:
        raise AssertionError("baseline teacher data/status mismatch")
    old_sources = json.loads((baseline / "source-hashes.json").read_text(encoding="utf-8"))
    prefixes = ("src/Engine.Core/", "src/Engine.Contracts/", "src/Engine.Physics/",
                "src/Engine.Physics.Session/", "src/Engine.Simulation/", "src/Samples.PhysicsWalk/")
    for relative, digest in old_sources.items():
        if relative.startswith(prefixes) or relative == "Directory.Build.props":
            if pilot.sha(ROOT / relative) != digest:
                raise AssertionError(f"baseline physics source changed: {relative}")
    rows = [json.loads(line) for line in original.read_text(encoding="utf-8").splitlines()]
    expected = {(seed, instruction) for seed in config["trainSeeds"] for instruction in INSTRUCTIONS}
    actual = {(row["seed"], row["instruction"]) for row in rows}
    if actual != expected or len(rows) != len(expected) * config["horizon"]:
        raise AssertionError("baseline teacher episode/frame budget differs")
    for row in rows:
        obs = row["observation"]
        if (int(obs["targetXRaw"]) - int(obs["initialXRaw"]) != 8 * STEP
                or row["action"] != pilot.teacher(obs)):
            raise AssertionError("baseline teacher task/action differs")
    shutil.copyfile(original, output)
    return rows, dict(directory=str(baseline), reportSha256=pilot.sha(baseline / "report.json"),
        fixedDataSha256=pilot.sha(original), physicsSourcesUnchanged=True,
        note="Prior teacher data is reused; both groups are retrained with the same new validation set.")


def evaluate(env, name, policy, config, starts, output):
    episodes = []
    with (output / f"{name}-episodes.jsonl").open("w", encoding="utf-8") as stream:
        for seed in config["testSeeds"]:
            for goal in config["testGoals"]:
                pair = []
                for instruction in INSTRUCTIONS:
                    response = env.reset(seed, instruction, config["horizon"], goal)
                    if response["observation"] != starts[(seed, goal, instruction)]:
                        raise AssertionError("test reset differs from frozen configuration")
                    pair.append(response["observation"])
                    trajectory, actions = [response["observation"]], []
                    while not response["done"]:
                        action = policy(response["observation"])
                        if action not in (0, 1):
                            raise AssertionError("policy output is not a discrete 0/1 action")
                        actions.append(action)
                        response = env.step(action)
                        trajectory.append(response["observation"])
                    episode = dict(policy=name, seed=seed, goalSteps=goal, instruction=instruction,
                        actions=actions, trajectory=trajectory, success=response["success"], final=response)
                    stream.write(json.dumps(episode, ensure_ascii=False) + "\n")
                    episodes.append(episode)
                pilot.assert_pair(pair)
        def score(subset):
            return dict(successes=sum(e["success"] for e in subset), episodes=len(subset))
        result = dict(name=name, **score(episodes),
            byInstruction={i: score([e for e in episodes if e["instruction"] == i]) for i in INSTRUCTIONS},
            byGoal={str(g): score([e for e in episodes if e["goalSteps"] == g]) for g in config["testGoals"]},
            rightByGoal={str(g): score([e for e in episodes if e["goalSteps"] == g and e["instruction"] == INSTRUCTIONS[0]]) for g in config["testGoals"]},
            trace=f"{name}-episodes.jsonl")
        print(f"evaluated {name}: {result['successes']}/{result['episodes']}, RIGHT by goal {result['rightByGoal']}", flush=True)
        return result, episodes


def main(args):
    output = Path(args.output).resolve()
    if output.exists():
        raise ValueError("output directory must be new")
    output.mkdir(parents=True)
    started = time.perf_counter()
    baseline = Path(args.baseline).resolve()
    config_path = ROOT / "experiments/learning-walk/config-distance.json"
    config = json.loads(config_path.read_text(encoding="utf-8"))
    hashes = pilot.source_hashes()
    baseline_files = [p for p in baseline.iterdir() if p.is_file()]
    baseline_hashes = {p.name: pilot.sha(p) for p in baseline_files}
    pilot.write_json(output / "baseline-hashes-before.json", baseline_hashes)
    pilot.write_json(output / "frozen-config.json", config)
    pilot.write_json(output / "source-hashes.json", hashes)
    pilot.write_json(output / "product-hashes.json", {p.name: pilot.sha(p) for p in Path(args.environment).parent.glob("*.dll")})
    pilot.write_json(output / "runtime.json", dict(python=sys.version, torch=torch.__version__, device="cpu",
        cpuThreads=config["cpuThreads"], pretrainedWeights=False, tokenizer="unchanged pilot v1",
        configSha256=pilot.sha(config_path)))
    torch.set_num_threads(config["cpuThreads"])
    torch.use_deterministic_algorithms(True)
    env = Environment(args.dotnet, Path(args.environment).resolve(), output / "environment.stderr.log")
    try:
        starts, frozen = {}, []
        old_starts = json.loads((baseline / "frozen-test-starts.json").read_text(encoding="utf-8"))
        old_poses = {start_pose(o) for t in old_starts for o in t["observations"]}
        for seed in config["testSeeds"]:
            for goal in config["testGoals"]:
                pair = [env.reset(seed, i, config["horizon"], goal)["observation"] for i in INSTRUCTIONS]
                pilot.assert_pair(pair)
                if start_pose(pair[0]) in old_poses:
                    raise AssertionError("test pose was already evaluated in the prior pilot")
                frozen.append(dict(seed=seed, goalSteps=goal, observations=pair))
                for obs in pair:
                    starts[(seed, goal, obs["instruction"])] = obs
        if len({start_pose(t["observations"][0]) for t in frozen}) != len(config["testSeeds"]):
            raise AssertionError("test start poses duplicate")
        pilot.write_json(output / "frozen-test-starts.json", frozen)
        fixed_rows, baseline_info = reuse_fixed_data(baseline, config, output / "fixed-train.jsonl")
        mixed_rows, mixed_episodes = collect(env, cases(config["trainSeeds"], config["trainingGoals"]), config, output / "mixed-train.jsonl")
        val_rows, val_episodes = collect(env, cases(config["validationSeeds"], config["validationGoals"]), config, output / "validation.jsonl")
        pilot.write_json(output / "teacher-episodes.json", mixed_episodes + val_episodes)
        if len(fixed_rows) != len(mixed_rows):
            raise AssertionError("training frame budgets differ")
        train_poses = {start_pose(e["initial"]) for e in mixed_episodes}
        val_poses = {start_pose(e["initial"]) for e in val_episodes}
        test_poses = {start_pose(t["observations"][0]) for t in frozen}
        if train_poses & val_poses or train_poses & test_poses or val_poses & test_poses:
            raise AssertionError("raw start poses overlap between splits")
        if set(config["testGoals"]) & (set(config["trainingGoals"]) | set(config["validationGoals"])):
            raise AssertionError("test initial goals occur in mixed train/validation")
        dataset = dict(fixedTrainingFrames=len(fixed_rows), mixedTrainingFrames=len(mixed_rows), validationFrames=len(val_rows),
            framesEqual=True, rawStartOverlap=0, priorPilotTestPoseOverlap=0, testGoalsAbsentFromTrainValidationInitialGoals=True,
            fixedTrainSha256=pilot.sha(output / "fixed-train.jsonl"), mixedTrainSha256=pilot.sha(output / "mixed-train.jsonl"),
            validationSha256=pilot.sha(output / "validation.jsonl"),
            fixedRightLabels=sum(r["action"] == 1 for r in fixed_rows), mixedRightLabels=sum(r["action"] == 1 for r in mixed_rows))
        test_tokens = [tuple(pilot.tokens(o)) for o in starts.values()]
        for group, rows in (("fixed", fixed_rows), ("mixed", mixed_rows)):
            train_inputs = {tuple(pilot.tokens(r["observation"])) for r in rows}
            dataset[group + "TestStartTokenOverlap"] = sum(t in train_inputs for t in test_tokens)
            dataset[group + "ObservedRemainingSteps"] = sorted({pilot.rounded(r["observation"]["remainingXRaw"], STEP) for r in rows})
        dataset["testStartTokenCount"] = len(test_tokens)
        pilot.write_json(output / "dataset.json", dataset)
        pilot.write_json(output / "baseline.json", baseline_info)
        models, trainings = [], []
        for group, rows in (("fixed", fixed_rows), ("mixed", mixed_rows)):
            group_dir = output / group
            group_dir.mkdir()
            for seed in config["trainingSeeds"]:
                model, training = pilot.train(rows, val_rows, config, seed, True, group_dir)
                training["name"] = f"{group}-seed{seed}"
                training["group"] = group
                training["checkpoint"] = group + "/" + training["checkpoint"]
                models.append((model, training))
                trainings.append(training)
        policies = [("teacher", pilot.teacher),
            ("fixed-eight-ticks", lambda o: int(o["instruction"] == INSTRUCTIONS[0] and o["episodeStep"] < 8))]
        for model, training in models:
            def infer(obs, model=model):
                with torch.no_grad():
                    return model(torch.tensor([pilot.tokens(obs)], dtype=torch.long)).argmax(-1).item()
            policies.append((training["name"], infer))
        results, episodes = [], []
        for name, policy in policies:
            result, traces = evaluate(env, name, policy, config, starts, output)
            results.append(result)
            episodes.extend(traces)
        if results[0]["successes"] != results[0]["episodes"]:
            raise AssertionError("teacher holdout sanity failed")
        # Replay both holdout distances from the first mixed model, even if it failed.
        for goal in config["testGoals"]:
            selected = next(e for e in episodes if e["policy"] == "mixed-seed17" and e["goalSteps"] == goal and e["instruction"] == INSTRUCTIONS[0])
            response = env.reset(selected["seed"], selected["instruction"], config["horizon"], goal)
            for i, action in enumerate(selected["actions"]):
                response = env.step(action)
                if response["observation"] != selected["trajectory"][i+1]:
                    raise AssertionError("recorded action replay differs")
            if response != selected["final"]:
                raise AssertionError("recorded action replay final differs")
        env.close()
        if pilot.source_hashes() != hashes:
            raise AssertionError("source changed during the experiment")
        after = {p.name: pilot.sha(p) for p in baseline_files}
        if after != baseline_hashes:
            raise AssertionError("prior pilot artifacts changed")
        report = dict(status="completed", scope=config["scope"], dataset=dataset,
            trainings=[{k: v for k, v in t.items() if k != "curve"} for t in trainings], evaluations=results,
            sharedValidation=True, matchedTrainingBudget=True, priorArtifactsUnchanged=True,
            sourceStable=True, recordedActionReplayExact=True, savedWeightsReloadExact=True,
            testEpisodesPerPolicy=len(starts), independentTestConfigurations=len(config["testSeeds"]),
            seconds=time.perf_counter()-started)
        pilot.write_json(output / "report.json", report)
        print("completed distance pilot: " + str(output / "report.json"), flush=True)
    except BaseException:
        pilot.write_json(output / "failure.json", dict(status="failed", traceback=traceback.format_exc(), seconds=time.perf_counter()-started))
        raise
    finally:
        env.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", required=True)
    parser.add_argument("--environment", required=True)
    parser.add_argument("--baseline", required=True, help="Prior completed pilot experiment directory")
    parser.add_argument("--output", required=True)
    main(parser.parse_args())
