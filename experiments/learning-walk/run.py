"""Train a random-initialized tiny Transformer against the real C# game.

No pretrained weights, network services, image observations or RL are used.
The engine receives only action 0/1; its existing input journal is authoritative.
"""
from __future__ import annotations

import argparse
import copy
import csv
import hashlib
import json
import os
from pathlib import Path
import random
import subprocess
import sys
import time
import traceback

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / ".tools/learning-python-packages"))
import torch
from torch import nn

S = 4294967296
STEP = S // 64
INSTRUCTIONS = ("右へ進め", "待て")
CHARS = {c: i + 3 for i, c in enumerate("右へ進め待て")}


def write_json(path, value):
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def rounded(raw, unit):
    return (int(raw) + unit // 2) // unit


def tokens(obs, instructed=True):
    # This is the complete policy input. Tick, seed, success, teacher label and
    # episodeStep are deliberately absent. Mask all four instruction positions.
    instruction = obs["instruction"]
    if instruction not in INSTRUCTIONS:
        raise ValueError("unsupported instruction")
    text = [CHARS[c] for c in instruction] + [0] * (4 - len(instruction))
    if not instructed:
        text = [1] * 4
    remaining = rounded(obs["remainingXRaw"], STEP)
    x = rounded(obs["xRaw"], S // 512)
    z = rounded(obs["zRaw"], S // 512)
    if not (-16 <= remaining <= 16 and -16 <= x <= 160 and -32 <= z <= 32):
        raise ValueError("numeric token range exceeded")
    return text + [16 + remaining + 16, 400 + int(obs["grounded"]),
                   64 + x + 16, 256 + z + 32, 2]


def teacher(obs):
    return int(obs["instruction"] == INSTRUCTIONS[0] and int(obs["remainingXRaw"]) > 0)


class Environment:
    def __init__(self, dotnet, dll, log):
        self.err = log.open("w", encoding="utf-8")
        self.closed = False
        self.process = subprocess.Popen([dotnet, str(dll)], stdin=subprocess.PIPE,
            stdout=subprocess.PIPE, stderr=self.err, text=True, encoding="utf-8",
            bufsize=1, env={**os.environ, "DOTNET_ROOT": str(Path(dotnet).parent)})

    def call(self, request):
        self.process.stdin.write(json.dumps(request, ensure_ascii=False) + "\n")
        self.process.stdin.flush()
        line = self.process.stdout.readline()
        if not line:
            raise RuntimeError(f"C# environment closed unexpectedly ({self.process.poll()})")
        response = json.loads(line)
        if not response["ok"]:
            raise RuntimeError(f"environment rejected request: {response}")
        return response

    def reset(self, seed, instruction, horizon):
        return self.call(dict(op="reset", seed=seed, instruction=instruction, horizon=horizon))

    def step(self, action):
        return self.call(dict(op="step", action=int(action)))

    def close(self):
        if self.closed:
            return
        if self.process.poll() is None:
            try:
                self.call(dict(op="close"))
                self.process.wait(timeout=10)
            finally:
                if self.process.poll() is None:
                    self.process.kill()
                    self.process.wait()
        self.err.close()
        self.closed = True
        if self.process.returncode != 0:
            raise RuntimeError(f"environment exit code {self.process.returncode}")


class TinyPolicy(nn.Module):
    def __init__(self, config):
        super().__init__()
        width = config["width"]
        self.embedding = nn.Embedding(512, width)
        self.position = nn.Parameter(torch.randn(1, 9, width) * .02)
        layer = nn.TransformerEncoderLayer(width, config["heads"], config["feedForward"],
            dropout=0., activation="gelu", batch_first=True)
        self.encoder = nn.TransformerEncoder(layer, config["layers"], enable_nested_tensor=False)
        self.head = nn.Linear(width, 2)

    def forward(self, inputs):
        hidden = self.embedding(inputs) + self.position
        return self.head(self.encoder(hidden)[:, -1])


def source_hashes():
    folders = ["experiments/learning-walk", "src/Samples.LearningWalk", "src/Samples.PhysicsWalk",
               "src/Engine.Physics.Session", "src/Engine.Physics", "src/Engine.Simulation",
               "src/Engine.Core", "src/Engine.Contracts"]
    paths = [ROOT / "Directory.Build.props", ROOT / "eng/learning-walk.ps1"]
    for folder in folders:
        paths.extend(p for p in (ROOT / folder).rglob("*")
            if p.suffix in (".cs", ".csproj", ".py", ".json", ".txt")
            and not {"obj", "bin", "__pycache__"}.intersection(p.parts))
    return {str(p.relative_to(ROOT)).replace("\\", "/"): sha(p) for p in sorted(set(paths)) if p.is_file()}


def collect(env, seeds, config, path):
    rows, episodes = [], []
    with path.open("w", encoding="utf-8") as stream:
        for seed in seeds:
            paired = []
            for instruction in INSTRUCTIONS:
                response = env.reset(seed, instruction, config["horizon"])
                initial = response["observation"]
                paired.append(initial)
                actions = []
                while not response["done"]:
                    obs = response["observation"]
                    action = teacher(obs)
                    row = dict(seed=seed, instruction=instruction, observation=obs, action=action)
                    stream.write(json.dumps(row, ensure_ascii=False) + "\n")
                    rows.append(row)
                    actions.append(action)
                    response = env.step(action)
                if not response["success"]:
                    raise AssertionError(f"teacher failed: {seed}/{instruction}: {response}")
                episodes.append(dict(seed=seed, instruction=instruction, initial=initial,
                    actions=actions, final=response))
            assert_pair(paired)
    return rows, episodes


def assert_pair(observations):
    first, second = [dict(o) for o in observations]
    first.pop("instruction")
    second.pop("instruction")
    if first != second or tokens(observations[0], False) != tokens(observations[1], False):
        raise AssertionError("instruction leakage: paired states/tokens differ")


def dataset_tensors(rows, instructed):
    return (torch.tensor([tokens(r["observation"], instructed) for r in rows], dtype=torch.long),
            torch.tensor([r["action"] for r in rows], dtype=torch.long))


def train(train_rows, val_rows, config, seed, instructed, output):
    torch.manual_seed(seed)
    random.seed(seed)
    model = TinyPolicy(config)
    x, y = dataset_tensors(train_rows, instructed)
    vx, vy = dataset_tensors(val_rows, instructed)
    optimizer = torch.optim.AdamW(model.parameters(), lr=config["learningRate"], weight_decay=.01)
    criterion = nn.CrossEntropyLoss()
    curve, best_loss, best_epoch, best_state = [], float("inf"), None, None
    started = time.perf_counter()
    for epoch in range(1, config["epochs"] + 1):
        model.train()
        order = torch.randperm(len(y))
        loss_sum = 0.
        for indices in order.split(config["batchSize"]):
            optimizer.zero_grad(set_to_none=True)
            loss = criterion(model(x[indices]), y[indices])
            if not torch.isfinite(loss):
                raise RuntimeError("non-finite training loss")
            loss.backward()
            nn.utils.clip_grad_norm_(model.parameters(), 1.)
            optimizer.step()
            loss_sum += loss.item() * len(indices)
        model.eval()
        with torch.no_grad():
            logits = model(vx)
            val_loss = criterion(logits, vy).item()
            accuracy = (logits.argmax(-1) == vy).float().mean().item()
        curve.append(dict(epoch=epoch, trainLoss=loss_sum / len(y), validationLoss=val_loss,
                          validationActionAccuracy=accuracy))
        if val_loss < best_loss:
            best_loss, best_epoch = val_loss, epoch
            best_state = copy.deepcopy(model.state_dict())
    name = ("instruction" if instructed else "masked") + f"-seed{seed}"
    checkpoint = output / f"{name}.pt"
    torch.save(dict(state=best_state, config=config, trainingSeed=seed, instructed=instructed,
                    selectedEpoch=best_epoch), checkpoint)
    model.load_state_dict(best_state)
    model.eval()
    loaded = torch.load(checkpoint, map_location="cpu", weights_only=True)
    restored = TinyPolicy(loaded["config"])
    restored.load_state_dict(loaded["state"])
    restored.eval()
    with torch.no_grad():
        if not torch.equal(model(x[:32]), restored(x[:32])):
            raise AssertionError("saved model logits differ after reload")
    with (output / f"{name}-loss.csv").open("w", newline="", encoding="utf-8") as stream:
        writer = csv.DictWriter(stream, fieldnames=list(curve[0]))
        writer.writeheader()
        writer.writerows(curve)
    result = dict(name=name, trainingSeed=seed, instructed=instructed, selectedEpoch=best_epoch,
        validationLoss=best_loss, parameters=sum(p.numel() for p in model.parameters()),
        seconds=time.perf_counter() - started, checkpoint=checkpoint.name, checkpointSha256=sha(checkpoint),
        curve=curve)
    print(f"trained {name}: {result['parameters']} parameters, validation loss {best_loss:.6f}, epoch {best_epoch}", flush=True)
    return restored, result


def evaluate(env, name, policy, seeds, config, output, frozen_starts, masked=False):
    episodes = []
    with (output / f"{name}-episodes.jsonl").open("w", encoding="utf-8") as stream:
        for seed in seeds:
            paired, pair_actions = [], []
            for instruction in INSTRUCTIONS:
                response = env.reset(seed, instruction, config["horizon"])
                if response["observation"] != frozen_starts[(seed, instruction)]:
                    raise AssertionError("test reset differs from frozen raw configuration")
                paired.append(response["observation"])
                trajectory, actions = [response["observation"]], []
                rng = random.Random(100000 + seed)
                while not response["done"]:
                    obs = response["observation"]
                    action = policy(obs, rng)
                    if action not in (0, 1):
                        raise AssertionError("policy action is not 0/1")
                    actions.append(action)
                    response = env.step(action)
                    trajectory.append(response["observation"])
                pair_actions.append(actions)
                episode = dict(policy=name, seed=seed, instruction=instruction, actions=actions,
                    trajectory=trajectory, success=response["success"], final=response)
                stream.write(json.dumps(episode, ensure_ascii=False) + "\n")
                episodes.append(episode)
            assert_pair(paired)
            if masked and pair_actions[0] != pair_actions[1]:
                raise AssertionError("masked policy took different actions for paired instructions")
    counts = {instruction: dict(successes=sum(e["success"] for e in episodes if e["instruction"] == instruction),
                                episodes=len(seeds)) for instruction in INSTRUCTIONS}
    successes = sum(e["success"] for e in episodes)
    if masked and successes > len(seeds):
        raise AssertionError("masked deterministic paired success exceeded 50%; evaluation leaked")
    print(f"evaluated {name}: {successes}/{len(episodes)} successful episodes", flush=True)
    return dict(name=name, successes=successes, episodes=len(episodes), successRate=successes / len(episodes),
                byInstruction=counts, trace=f"{name}-episodes.jsonl"), episodes


def learning_plot(output, trainings, results, episodes):
    # Standalone SVG keeps the result viewable without another plotting dependency.
    colors = ["#2563eb", "#16a34a", "#9333ea", "#ea580c", "#dc2626", "#0891b2"]
    parts = ['<svg xmlns="http://www.w3.org/2000/svg" width="960" height="620" viewBox="0 0 960 620">',
             '<rect width="960" height="620" fill="white"/>',
             '<g font-family="sans-serif" font-size="14" fill="#18212f">',
             '<text x="35" y="30" font-size="22">Tiny Transformer / real C# physics pilot</text>',
             '<text x="35" y="65">Validation cross entropy (checkpoint selected without test)</text>',
             '<path d="M55 90 V300 H450" fill="none" stroke="#8893a1"/>']
    for i, training in enumerate(trainings):
        points = " ".join(f"{55+(r['epoch']-1)*390/119:.1f},{300-min(r['validationLoss'],.8)*250:.1f}" for r in training["curve"])
        parts += [f'<polyline points="{points}" fill="none" stroke="{colors[i]}" stroke-width="1.5"/>',
                  f'<text x="55" y="{325+i*18}" fill="{colors[i]}">{training["name"]}</text>']
    parts += ['<text x="510" y="65">Closed-loop success / 16 held-out episodes</text>']
    for i, result in enumerate(results):
        y = 92 + i * 26
        parts += [f'<text x="510" y="{y+12}">{result["name"]}</text>',
                  f'<rect x="705" y="{y}" width="{result["successRate"]*180}" height="17" fill="{colors[i%6]}"/>',
                  f'<text x="900" y="{y+13}">{result["successes"]}/{result["episodes"]}</text>']
    parts += ['<text x="35" y="465">First held-out RIGHT episode: movement relative to initial X</text>',
              '<path d="M55 490 V585 H895" fill="none" stroke="#8893a1"/>',
              '<path d="M55 497 H895" stroke="#8893a1" stroke-dasharray="4 4"/>',
              '<text x="770" y="487">goal +0.125</text>']
    chosen = [e for e in episodes if e["seed"] == 1000 and e["instruction"] == INSTRUCTIONS[0]
              and e["policy"] in ("teacher", "instruction-seed17", "masked-seed17")]
    for i, episode in enumerate(chosen):
        initial = int(episode["trajectory"][0]["xRaw"])
        points = " ".join(f"{55+j*50:.1f},{585-(int(o['xRaw'])-initial)/S*700:.1f}" for j, o in enumerate(episode["trajectory"]))
        parts += [f'<polyline points="{points}" fill="none" stroke="{colors[i]}" stroke-width="2"/>',
                  f'<text x="{55+i*250}" y="612" fill="{colors[i]}">{episode["policy"]}</text>']
    parts += ['</g></svg>']
    (output / "results.svg").write_text("\n".join(parts), encoding="utf-8")


def run(args):
    output = Path(args.output).resolve()
    if output.exists():
        raise ValueError("output directory must be new; previous failures are retained")
    output.mkdir(parents=True)
    started = time.perf_counter()
    hashes = source_hashes()
    config_path = ROOT / "experiments/learning-walk/config.json"
    config = json.loads(config_path.read_text(encoding="utf-8"))
    write_json(output / "frozen-config.json", config)
    torch.set_num_threads(config["cpuThreads"])
    torch.use_deterministic_algorithms(True)
    env = Environment(args.dotnet, Path(args.environment).resolve(), output / "environment.stderr.log")
    try:
        write_json(output / "source-hashes.json", hashes)
        product_hashes = {p.name: sha(p) for p in Path(args.environment).parent.glob("*.dll")}
        write_json(output / "product-hashes.json", product_hashes)
        write_json(output / "runtime.json", dict(python=sys.version, torch=torch.__version__, cpuThreads=config["cpuThreads"],
                   device="cpu", pretrainedWeights=False, configSha256=sha(config_path)))
        # Probe test starts and freeze their actual raw configurations before training.
        test_initial = []
        for seed in config["testSeeds"]:
            pair = [env.reset(seed, instruction, config["horizon"])["observation"] for instruction in INSTRUCTIONS]
            assert_pair(pair)
            test_initial.append(dict(seed=seed, observations=pair))
        write_json(output / "frozen-test-starts.json", test_initial)
        train_rows, train_episodes = collect(env, config["trainSeeds"], config, output / "train.jsonl")
        val_rows, val_episodes = collect(env, config["validationSeeds"], config, output / "validation.jsonl")
        write_json(output / "teacher-episodes.json", train_episodes + val_episodes)
        initial_config = lambda o: (o["xRaw"], o["yRaw"], o["zRaw"], o["grounded"], o["remainingXRaw"])
        train_configs = {initial_config(e["initial"]) for e in train_episodes}
        validation_configs = {initial_config(e["initial"]) for e in val_episodes}
        test_configs = {initial_config(t["observations"][0]) for t in test_initial}
        if (train_configs & test_configs or train_configs & validation_configs or validation_configs & test_configs
                or len(test_configs) != len(config["testSeeds"])):
            raise AssertionError("split starting configurations overlap or test configurations duplicate")
        train_inputs = {tuple(tokens(r["observation"])) for r in train_rows}
        test_inputs = [tuple(tokens(o)) for t in test_initial for o in t["observations"]]
        dataset = dict(trainEpisodes=len(train_episodes), trainFrames=len(train_rows), validationEpisodes=len(val_episodes),
            validationFrames=len(val_rows), uniqueTrainStartConfigurations=len(train_configs),
            uniqueTestStartConfigurations=len(test_configs), rawTrainTestStartOverlap=0,
            uniqueValidationStartConfigurations=len(validation_configs), rawTrainValidationStartOverlap=0,
            testStartTokenOverlapWithTrainFrames=sum(t in train_inputs for t in test_inputs), testStartTokenCount=len(test_inputs),
            trainWaitLabels=sum(r["action"] == 0 for r in train_rows), trainRightLabels=sum(r["action"] == 1 for r in train_rows),
            trainSha256=sha(output / "train.jsonl"), validationSha256=sha(output / "validation.jsonl"))
        write_json(output / "dataset.json", dataset)
        print(f"dataset: {len(train_rows)} training / {len(val_rows)} validation frames, raw start overlap 0", flush=True)
        models, trainings = [], []
        for instructed in (True, False):
            for seed in config["trainingSeeds"]:
                model, training = train(train_rows, val_rows, config, seed, instructed, output)
                models.append((model, training))
                trainings.append(training)
        results, all_episodes = [], []
        policies = [("teacher", lambda obs, rng: teacher(obs), False),
                    ("always-wait", lambda obs, rng: 0, True),
                    ("always-right", lambda obs, rng: 1, True),
                    ("random", lambda obs, rng: rng.randrange(2), True)]
        for model, training in models:
            def infer(obs, rng, model=model, instructed=training["instructed"]):
                with torch.no_grad():
                    return model(torch.tensor([tokens(obs, instructed)], dtype=torch.long)).argmax(-1).item()
            policies.append((training["name"], infer, not training["instructed"]))
        frozen_starts = {(t["seed"], o["instruction"]): o for t in test_initial for o in t["observations"]}
        for name, policy, masked in policies:
            result, episodes = evaluate(env, name, policy, config["testSeeds"], config, output, frozen_starts, masked)
            results.append(result)
            all_episodes.extend(episodes)
        if results[0]["successes"] != results[0]["episodes"]:
            raise AssertionError("teacher test sanity failed")
        # Reissue the selected trained policy's recorded actions, without inference.
        selected = next(e for e in all_episodes if e["policy"] == "instruction-seed17" and e["instruction"] == INSTRUCTIONS[0])
        replay = env.reset(selected["seed"], selected["instruction"], config["horizon"])
        for i, action in enumerate(selected["actions"]):
            replay = env.step(action)
            if replay["observation"] != selected["trajectory"][i+1]:
                raise AssertionError("recorded action replay observation mismatch")
        if replay != selected["final"]:
            raise AssertionError("recorded action replay final mismatch")
        # A completion report must include successful protocol/process cleanup.
        env.close()
        if source_hashes() != hashes:
            raise AssertionError("source changed during experiment")
        report = dict(status="completed", scope=config["scope"], dataset=dataset,
            trainings=[{k: v for k, v in t.items() if k != "curve"} for t in trainings], evaluations=results,
            recordedActionReplayExact=True, savedWeightsReloadExact=True, pairedMaskInputsAndPathsEqual=True,
            sourceStable=True, device="cpu", seconds=time.perf_counter()-started)
        learning_plot(output, trainings, results, all_episodes)
        write_json(output / "report.json", report)
        print(json.dumps(report, ensure_ascii=False), flush=True)
    except BaseException:
        write_json(output / "failure.json", dict(status="failed", traceback=traceback.format_exc(), seconds=time.perf_counter()-started))
        raise
    finally:
        env.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", required=True)
    parser.add_argument("--environment", required=True, help="built Samples.LearningWalk.dll")
    parser.add_argument("--output", required=True, help="new evidence directory")
    run(parser.parse_args())
