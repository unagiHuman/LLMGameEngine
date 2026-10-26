"""Encode actual Crowd Lab GPU readbacks with their recorded wall-clock timing.

Requires Pillow. Adjacent identical frames are coalesced; elapsed time is retained.
No simulated poses, generated imagery, or synthetic animation frames are added.
"""
import argparse
import hashlib
import json
from pathlib import Path

from PIL import Image


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("run", type=Path)
    parser.add_argument("--width", type=int, default=1280)
    args = parser.parse_args()
    run = args.run.resolve()
    summary = json.loads((run / "summary.json").read_text(encoding="utf-8-sig"))
    captures = summary["Captures"]
    if not captures or not 320 <= args.width <= 1920:
        raise ValueError("No captures or invalid width")
    frames, durations, source_hashes = [], [], []
    for index, capture in enumerate(captures):
        source = (run / capture["File"]).resolve()
        if not source.is_relative_to(run):
            raise ValueError("Capture escaped run directory")
        with Image.open(source) as rgba:
            if rgba.size != (summary["Width"], summary["Height"]):
                raise ValueError("Capture extent mismatch")
            actual_hash = hashlib.sha256(rgba.convert("RGBA").tobytes()).hexdigest()
            if actual_hash != capture["RgbaSha256"]:
                raise ValueError("GPU readback hash mismatch")
            image = rgba.convert("RGB")
            image.thumbnail((args.width, args.width * 9 // 16), Image.Resampling.LANCZOS)
        end = captures[index + 1]["WallSeconds"] if index + 1 < len(captures) else captures[-1]["WallSeconds"] + .1
        duration = max(10, round((end - capture["WallSeconds"]) * 1000 / 10) * 10)
        if source_hashes and source_hashes[-1] == actual_hash:
            durations[-1] += duration
            continue
        source_hashes.append(actual_hash)
        frames.append(image)
        durations.append(duration)
    palette = frames[0].quantize(colors=192, method=Image.Quantize.MEDIANCUT)
    quantized = [image.quantize(palette=palette, dither=Image.Dither.NONE) for image in frames]
    target = run / "preview.gif"
    quantized[0].save(target, save_all=True, append_images=quantized[1:], duration=durations,
                      loop=0, optimize=True, disposal=1)
    receipt = {
        "origin": "Actual Vulkan GPU RGBA readbacks; wall-clock timing; duplicate holds coalesced",
        "sourceFrames": len(captures), "distinctFrames": len(frames),
        "firstTick": captures[0]["Tick"], "lastTick": captures[-1]["Tick"],
        "width": quantized[0].width, "height": quantized[0].height,
        "durationMilliseconds": sum(durations), "failure": summary["Failure"],
        "gifSha256": hashlib.sha256(target.read_bytes()).hexdigest(), "bytes": target.stat().st_size,
    }
    (run / "gif-receipt.json").write_text(json.dumps(receipt, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps(receipt, ensure_ascii=False))


if __name__ == "__main__":
    main()
