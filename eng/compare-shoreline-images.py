"""Review imported real shoreline captures; no image synthesis or quality certification.

Requires Pillow, already included in the workspace Python runtime. The masks are
screen-space brightness/chroma proxies and cannot identify physical foam volume.
"""
from __future__ import annotations

import argparse
import hashlib
import io
import json
import math
import re
import statistics
import sys
from datetime import datetime, timezone
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFilter


MAXIMUM_PAIRS = 64
MAXIMUM_PIXELS = 16_777_216
MAXIMUM_RECEIPT_BYTES = 262_144
MAXIMUM_COMPONENT_RUNS = 524_288
PAIR_FIELDS = ("startTime", "stepSeconds", "warmupFrames", "time", "camera",
               "moduleReset", "historyPolicy")


def evidence(path: Path, data: bytes | None = None) -> dict:
    data = path.read_bytes() if data is None else data
    return {"path": str(path.resolve()), "bytes": len(data),
            "sha256": hashlib.sha256(data).hexdigest()}


def json_read(path: Path, data: bytes | None = None) -> dict:
    data = path.read_bytes() if data is None else data
    if len(data) > MAXIMUM_RECEIPT_BYTES:
        raise ValueError(f"Receipt exceeds {MAXIMUM_RECEIPT_BYTES} bytes: {path}")
    value = json.loads(data.decode("utf-8-sig"))
    if not isinstance(value, dict):
        raise ValueError(f"Receipt must be an object: {path}")
    return value


def natural_key(path: Path) -> list:
    return [int(part) if part.isdigit() else part.lower()
            for part in re.split(r"(\d+)", path.name)]


def discover(directory: str, pattern: str) -> list[Path]:
    root = Path(directory).resolve(strict=True)
    if not root.is_dir():
        raise ValueError(f"Capture directory required: {root}")
    # Accept the host run root or the consumer capture directory itself.
    root = root / "consumer" if (root / "consumer").is_dir() else root
    if "/" in pattern or "\\" in pattern:
        raise ValueError("--pattern must select files in one directory.")
    paths = sorted((p.resolve() for p in root.glob(pattern)
                    if p.is_file() and p.suffix.lower() == ".png"), key=natural_key)
    if not paths:
        raise ValueError(f"No PNG captures match {pattern!r} in {root}")
    return paths


def select_inputs(args: argparse.Namespace) -> tuple[list[Path], list[Path]]:
    if args.baseline_dir and args.candidate_dir:
        a = discover(args.baseline_dir, args.pattern)
        b = discover(args.candidate_dir, args.pattern)
        if args.sequences:
            sequences = {int(v) for v in args.sequences.split(",")}
            def selected(path: Path) -> bool:
                match = re.search(r"(\d+)$", path.stem)
                return match is not None and int(match.group(1)) in sequences
            a = [p for p in a if selected(p)]
            b = [p for p in b if selected(p)]
            for label, paths in (("baseline", a), ("candidate", b)):
                found = {int(re.search(r"(\d+)$", p.stem).group(1)) for p in paths}
                if found != sequences:
                    raise ValueError(f"Requested sequences missing from {label}: {sorted(sequences - found)}")
        if [p.name for p in a] != [p.name for p in b]:
            raise ValueError("Directory inputs need identical selected filenames. Use explicit image lists for other pairing.")
    elif args.baseline_images and args.candidate_images:
        if args.sequences:
            raise ValueError("--sequences applies only to directory input.")
        a = [Path(p).resolve(strict=True) for p in args.baseline_images]
        b = [Path(p).resolve(strict=True) for p in args.candidate_images]
    else:
        raise ValueError("Use two capture directories or two explicit image lists.")
    if not a or len(a) != len(b) or len(a) > MAXIMUM_PAIRS:
        raise ValueError(f"Require 1..{MAXIMUM_PAIRS} pairs with equal list lengths; got {len(a)} and {len(b)}.")
    if len(set(a)) != len(a) or len(set(b)) != len(b):
        raise ValueError("Image lists must not repeat a path within one side.")
    return a, b


def load_rgb(path: Path, png_required: bool = True) -> tuple[Image.Image, dict]:
    data = path.read_bytes()
    with Image.open(io.BytesIO(data)) as original:
        if png_required and original.format != "PNG":
            raise ValueError(f"Capture input must be PNG: {path}")
        if original.width * original.height > MAXIMUM_PIXELS:
            raise ValueError(f"Image exceeds {MAXIMUM_PIXELS} pixels: {path}")
        original.load()
        if original.mode in ("RGBA", "LA") or "transparency" in original.info:
            alpha = original.convert("RGBA").getchannel("A")
            if alpha.getextrema() != (255, 255):
                raise ValueError(f"Opaque screenshot/reference required: {path}")
        image = original.convert("RGB")
    return image, {**evidence(path, data), "width": image.width, "height": image.height,
                   "provenance": "imported-image; GPU execution is not established by pixels"}


def crop_rect(value: str | None, size: tuple[int, int]) -> tuple[int, int, int, int]:
    rect = (0, 0, *size) if value is None else tuple(int(v) for v in value.split(","))
    if len(rect) != 4 or not (0 <= rect[0] < rect[2] <= size[0]
                              and 0 <= rect[1] < rect[3] <= size[1]):
        raise ValueError(f"Crop must be x0,y0,x1,y1 inside {size}; got {rect}.")
    return rect


def capture_receipt(path: Path, source: dict) -> dict | None:
    possible = [path.with_suffix(".json")]
    match = re.fullmatch(r"(.+)-\d+", path.stem)
    if match:
        possible.append(path.with_name(match.group(1) + ".json"))
    for receipt_path in possible:
        if not receipt_path.is_file():
            continue
        receipt_data = receipt_path.read_bytes()
        receipt = json_read(receipt_path, receipt_data)
        # Read only recognized Live Session capture receipts. A neighboring arbitrary
        # JSON document is not evidence of camera, source or clock identity.
        if not isinstance(receipt.get("capture"), dict) or "sha256" not in receipt:
            continue
        recorded_path = receipt.get("path")
        if not isinstance(recorded_path, str) or Path(recorded_path).name != path.name:
            continue  # Label receipt can now refer to a newer retained PNG.
        if not isinstance(receipt["sha256"], str) or receipt["sha256"].lower() != source["sha256"]:
            raise ValueError(f"Capture receipt SHA does not match image: {receipt_path}")
        if receipt.get("width") != source["width"] or receipt.get("height") != source["height"]:
            raise ValueError(f"Capture receipt dimensions do not match: {receipt_path}")
        return {"file": evidence(receipt_path, receipt_data), "record": receipt}
    return None


def history_scope(capture: dict) -> tuple | None:
    snapshot = capture.get("generationSnapshot")
    if snapshot is None:
        return None
    if not isinstance(snapshot, dict) or not isinstance(snapshot.get("clockPolicy"), str):
        return ("invalid-history-record",)
    cold, completed = snapshot.get("cold"), snapshot.get("completed")
    if not isinstance(cold, dict) or not isinstance(completed, dict):
        return ("incomplete-history-record",)
    def layout(clock: dict) -> tuple:
        values = clock.get("histories")
        if not isinstance(values, list) or any(not isinstance(h, dict)
                or any(key not in h for key in ("id", "resource", "source", "space", "frames")) for h in values):
            raise ValueError("Malformed History layout in recognized Capture receipt.")
        return tuple((h.get("id"), h.get("resource"), h.get("source"), h.get("space"), h.get("frames"))
                     for h in values)
    # Generation identities can differ between legitimate A/B source revisions.
    return (snapshot.get("clockPolicy"), layout(cold), layout(completed))


def compare_conditions(a: dict | None, b: dict | None) -> dict:
    if a is None or b is None:
        return {"status": "unknown", "reason": "Camera/clock capture receipts missing for one or both inputs."}
    x, y = a["record"]["capture"], b["record"]["capture"]
    missing = [key for key in PAIR_FIELDS if key not in x or key not in y]
    if missing:
        return {"status": "unknown", "reason": "Capture condition fields missing.", "missing": missing}
    different = [key for key in PAIR_FIELDS if x[key] != y[key]]
    try:
        hx, hy = history_scope(x), history_scope(y)
    except ValueError:
        return {"status": "unknown", "reason": "History receipt layout incomplete or malformed."}
    if hx != hy:
        different.append("historyLayoutOrClockPolicy")
    if different:
        return {"status": "different", "different": different,
                "scope": "Recorded conditions only; image layout remains useful for descriptive review."}
    invalid = hx is not None and hx[0] in ("invalid-history-record", "incomplete-history-record")
    if invalid:
        return {"status": "unknown", "reason": "History receipt incomplete or malformed."}
    return {"status": "matched-recorded", "historyObserved": hx is not None,
            "scope": "Matching recorded Camera/clock/reset conditions. Does not certify GPU execution, general simulation rollback, lighting or reference quality."}


def foam_mask(image: Image.Image, minimum_value: float, maximum_saturation: float) -> Image.Image:
    _, saturation, value = image.convert("HSV").split()
    bright = value.point([255 if i / 255 >= minimum_value else 0 for i in range(256)])
    neutral = saturation.point([255 if i / 255 <= maximum_saturation else 0 for i in range(256)])
    return ImageChops.multiply(bright, neutral)


def spans(row: bytes) -> list[tuple[int, int]]:
    result = []
    start = row.find(b"\xff")
    while start >= 0:
        end = row.find(b"\x00", start)
        end = len(row) if end < 0 else end
        result.append((start, end))
        start = row.find(b"\xff", end)
    return result


def components(mask: Image.Image) -> list[dict]:
    """8-connected components using native-resolution horizontal runs and union-find."""
    width, height = mask.size
    data = mask.tobytes()
    parent, area, bounds, previous = [], [], [], []
    def root(index: int) -> int:
        while parent[index] != index:
            parent[index] = parent[parent[index]]
            index = parent[index]
        return index
    def union(a: int, b: int) -> None:
        a, b = root(a), root(b)
        if a != b:
            parent[b] = a
    for y in range(height):
        current = []
        for left, right in spans(data[y * width:(y + 1) * width]):
            if len(parent) >= MAXIMUM_COMPONENT_RUNS:
                raise ValueError(f"Binary mask exceeds {MAXIMUM_COMPONENT_RUNS} component runs; select a smaller crop.")
            index = len(parent)
            parent.append(index); area.append(right - left); bounds.append([left, y, right, y + 1])
            current.append((left, right, index))
        scan = 0
        for left, right, index in current:
            while scan < len(previous) and previous[scan][1] < left:
                scan += 1
            other = scan
            # Exclusive-right spans connect diagonally when endpoints are equal.
            while other < len(previous) and previous[other][0] <= right:
                union(index, previous[other][2]); other += 1
        previous = current
    grouped = {}
    for i, pixels in enumerate(area):
        leader = root(i)
        rectangle = bounds[i]
        if leader not in grouped:
            grouped[leader] = {"pixels": 0, "bounds": rectangle.copy()}
        value = grouped[leader]; value["pixels"] += pixels
        box = value["bounds"]
        box[0] = min(box[0], rectangle[0]); box[1] = min(box[1], rectangle[1])
        box[2] = max(box[2], rectangle[2]); box[3] = max(box[3], rectangle[3])
    result = sorted(grouped.values(), key=lambda item: item["pixels"], reverse=True)
    for item in result:
        x0, y0, x1, y1 = item["bounds"]
        item["touchesCropBoundary"] = x0 == 0 or y0 == 0 or x1 == width or y1 == height
    return result


def quantile(values: list[int], q: float) -> float | None:
    if not values:
        return None
    values = sorted(values)
    position = (len(values) - 1) * q
    low = math.floor(position); high = math.ceil(position)
    return values[low] + (values[high] - values[low]) * (position - low)


def boundary_runs(mask: Image.Image, minimum: int) -> dict:
    boundary = ImageChops.subtract(mask, mask.filter(ImageFilter.MinFilter(3)))
    pixels = boundary.histogram()[255]
    result = {"boundaryPixels": pixels, "minimumRunPixels": minimum}
    for name, image in (("horizontal", boundary), ("vertical", boundary.transpose(Image.Transpose.TRANSPOSE))):
        data = image.tobytes(); widths = []
        for y in range(image.height):
            widths.extend(right - left for left, right in spans(data[y * image.width:(y + 1) * image.width]))
        long = [length for length in widths if length >= minimum]
        result[name] = {"longRunCount": len(long), "longestRunPixels": max(widths, default=0),
                        "longRunBoundaryFraction": sum(long) / pixels if pixels else None}
    result["scope"] = "Axis-aligned binary boundary runs include hole edges and raster/crop effects; not geometric straightness or foam thickness."
    return result


def metrics(mask: Image.Image, minimum_component: int, minimum_run: int) -> dict:
    width, height = mask.size; white = mask.histogram()[255]
    groups = components(mask)
    selected = [c for c in groups if c["pixels"] >= minimum_component]
    sizes = [c["pixels"] for c in selected]
    grid = []
    for y in range(4):
        for x in range(4):
            tile = mask.crop((width * x // 4, height * y // 4,
                              width * (x + 1) // 4, height * (y + 1) // 4))
            grid.append(tile.histogram()[255])
    shares = [count / white for count in grid] if white else []
    entropy = -sum(p * math.log(p) for p in shares if p) / math.log(16) if shares else None
    return {"maskPixels": white, "cropPixels": width * height, "whiteAreaFraction": white / (width * height),
            "components8Connected": len(groups), "minimumReportedComponentPixels": minimum_component,
            "reportedComponents": len(selected), "componentAreaPixels": {
                "minimum": min(sizes) if sizes else None, "median": statistics.median(sizes) if sizes else None,
                "p90": quantile(sizes, .9), "p99": quantile(sizes, .99), "maximum": max(sizes) if sizes else None},
            "largestComponentWhiteShare": groups[0]["pixels"] / white if white else None,
            "largestComponents": groups[:32],
            "spatialConcentration": {"grid": [4, 4], "tileMaskPixels": grid,
                                     "maximumTileWhiteShare": max(shares) if shares else None,
                                     "normalizedEntropy": entropy},
            "axisAlignedBoundaryRuns": boundary_runs(mask, minimum_run)}


def thumbnail(image: Image.Image, width: int) -> Image.Image:
    return image.resize((width, max(1, round(image.height * width / image.width))), Image.Resampling.LANCZOS)


def pair_panel(a: Image.Image, b: Image.Image, width: int, label: str, conditions: str) -> Image.Image:
    left, right = thumbnail(a, width), thumbnail(b, width)
    panel = Image.new("RGB", (2 * width, max(left.height, right.height) + 44), (23, 27, 33))
    panel.paste(left, (0, 44)); panel.paste(right, (width, 44))
    draw = ImageDraw.Draw(panel)
    draw.text((8, 5), f"Baseline / {label}", fill="white")
    draw.text((width + 8, 5), f"Candidate / {label}", fill="white")
    draw.text((8, 23), f"Conditions: {conditions} | brightness/chroma proxies; no quality score", fill=(200, 205, 215))
    return panel


def temporal_delta(previous: Image.Image | None, current: Image.Image) -> dict | None:
    if previous is None:
        return None
    changed = ImageChops.difference(previous, current).histogram()[255]
    return {"maskXorFraction": changed / (current.width * current.height),
            "scope": "Previous listed image to this image; optical flow/camera alignment and physical foam age are unknown."}


def write_json(path: Path, value: dict) -> None:
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2, allow_nan=False) + "\n", encoding="utf-8")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    baseline = parser.add_mutually_exclusive_group(required=True)
    baseline.add_argument("--baseline-dir"); baseline.add_argument("--baseline-images", nargs="+")
    candidate = parser.add_mutually_exclusive_group(required=True)
    candidate.add_argument("--candidate-dir"); candidate.add_argument("--candidate-images", nargs="+")
    parser.add_argument("--pattern", default="aureole-*.png")
    parser.add_argument("--sequences", help="Comma-separated directory capture suffixes, e.g. 216,360,516.")
    parser.add_argument("--crop", help="Native capture rectangle x0,y0,x1,y1; defaults to full image.")
    parser.add_argument("--reference", nargs="*", default=[], help="Optional external photos or frames; never strict A/B pairs.")
    parser.add_argument("--reference-crop", help="Rectangle applied to each reference only; otherwise full reference.")
    parser.add_argument("--output", required=True, help="New directory; existing directories are refused.")
    parser.add_argument("--minimum-value", type=float, default=.78)
    parser.add_argument("--maximum-saturation", type=float, default=.20)
    parser.add_argument("--minimum-component-pixels", type=int, default=6)
    parser.add_argument("--minimum-boundary-run-pixels", type=int, default=12)
    parser.add_argument("--thumbnail-width", type=int, default=640)
    args = parser.parse_args()
    for value in (args.minimum_value, args.maximum_saturation):
        if not math.isfinite(value) or not 0 <= value <= 1:
            raise ValueError("Thresholds must be finite in 0..1.")
    if not (1 <= args.minimum_component_pixels <= MAXIMUM_PIXELS
            and 1 <= args.minimum_boundary_run_pixels <= MAXIMUM_PIXELS
            and 128 <= args.thumbnail_width <= 1920):
        raise ValueError("Invalid component/run/thumbnail bounds.")
    output = Path(args.output).resolve()
    if output.exists():
        raise ValueError(f"Output directory already exists: {output}")
    baseline_paths, candidate_paths = select_inputs(args)
    sources, receipts, dimensions = {}, {}, None
    # Verify every screenshot and native resolution before creating output files.
    for path in baseline_paths + candidate_paths:
        image, source = load_rgb(path)
        try:
            if dimensions is None:
                dimensions = image.size
            if image.size != dimensions:
                raise ValueError(f"All A/B screenshots must have identical dimensions: {path}, {image.size} != {dimensions}")
            sources[path] = source; receipts[path] = capture_receipt(path, source)
        finally:
            image.close()
    crop = crop_rect(args.crop, dimensions)
    if crop[2] - crop[0] < 4 or crop[3] - crop[1] < 4:
        raise ValueError("Crop must be at least 4x4 for the concentration grid.")
    reference_paths = [Path(p).resolve(strict=True) for p in args.reference]
    if len(reference_paths) > 8:
        raise ValueError("At most eight external references are accepted.")
    reference_sources = {}
    for path in reference_paths:
        image, source = load_rgb(path, png_required=False)
        try:
            rectangle = crop_rect(args.reference_crop, image.size)
            if rectangle[2] - rectangle[0] < 4 or rectangle[3] - rectangle[1] < 4:
                raise ValueError("Reference crop must be at least 4x4.")
            reference_sources[path] = {**source, "crop": rectangle}
        finally:
            image.close()
    output.mkdir(parents=True, exist_ok=False)
    report = {"schemaVersion": 1, "status": "reviewed", "createdUtc": datetime.now(timezone.utc).isoformat(),
              "scope": "Imported screenshots; masks are screen-space proxies, not foam identification, geometry, physical accuracy, reference-quality certification or FPS measurement.",
              "qualityVerdict": "not-assessed", "crop": crop, "dimensions": dimensions,
              "maskPolicy": {"space": "Pillow HSV over encoded RGB; no HDR/linear conversion",
                             "minimumValue": args.minimum_value, "maximumSaturation": args.maximum_saturation,
                             "connectivity": 8},
              "frameInterpolation": False, "script": evidence(Path(__file__).resolve()),
              "pairs": [], "externalReferences": [], "outputs": []}
    previous_a = previous_b = None
    selected_panels = []
    # The contact sheet remains bounded; individual A/B panels and metrics include
    # every requested pair, never invented or interpolated intermediate frames.
    sheet_indexes = {round(i * (len(baseline_paths) - 1) / min(11, len(baseline_paths) - 1))
                     for i in range(min(12, len(baseline_paths)))} if len(baseline_paths) > 1 else {0}
    try:
        for index, (ap, bp) in enumerate(zip(baseline_paths, candidate_paths)):
            a, actual_a = load_rgb(ap); b, actual_b = load_rgb(bp)
            if actual_a["sha256"] != sources[ap]["sha256"] or actual_b["sha256"] != sources[bp]["sha256"]:
                raise ValueError("Capture input changed during review.")
            ca, cb = a.crop(crop), b.crop(crop); a.close(); b.close()
            ma = foam_mask(ca, args.minimum_value, args.maximum_saturation)
            mb = foam_mask(cb, args.minimum_value, args.maximum_saturation)
            conditions = compare_conditions(receipts[ap], receipts[bp])
            am = metrics(ma, args.minimum_component_pixels, args.minimum_boundary_run_pixels)
            bm = metrics(mb, args.minimum_component_pixels, args.minimum_boundary_run_pixels)
            am["previousListedMaskChange"] = temporal_delta(previous_a, ma)
            bm["previousListedMaskChange"] = temporal_delta(previous_b, mb)
            if previous_a is not None: previous_a.close()
            if previous_b is not None: previous_b.close()
            previous_a, previous_b = ma, mb
            pair = {"index": index, "conditions": conditions,
                    "baseline": {"input": sources[ap], "captureReceipt": receipts[ap], "metrics": am},
                    "candidate": {"input": sources[bp], "captureReceipt": receipts[bp], "metrics": bm},
                    "deltas": {"whiteAreaFraction": bm["whiteAreaFraction"] - am["whiteAreaFraction"],
                               "reportedComponents": bm["reportedComponents"] - am["reportedComponents"]}}
            panel = pair_panel(ca, cb, args.thumbnail_width, str(index), conditions["status"])
            panel_path = output / f"comparison-{index:03d}.png"
            panel.save(panel_path); report["outputs"].append(evidence(panel_path))
            ma.save(output / f"baseline-mask-{index:03d}.png"); mb.save(output / f"candidate-mask-{index:03d}.png")
            for mask_path in (output / f"baseline-mask-{index:03d}.png", output / f"candidate-mask-{index:03d}.png"):
                report["outputs"].append(evidence(mask_path))
            if index in sheet_indexes: selected_panels.append(panel.copy())
            panel.close(); ca.close(); cb.close(); report["pairs"].append(pair)
        sheet = Image.new("RGB", (2 * args.thumbnail_width, sum(p.height for p in selected_panels)), (23, 27, 33))
        y = 0
        for panel in selected_panels:
            sheet.paste(panel, (0, y)); y += panel.height
        sheet.save(output / "contact-sheet.png"); sheet.close()
        report["outputs"].append(evidence(output / "contact-sheet.png"))
        for index, path in enumerate(reference_paths):
            image, actual = load_rgb(path, png_required=False)
            if actual["sha256"] != reference_sources[path]["sha256"]:
                raise ValueError("Reference input changed during review.")
            rectangle = reference_sources[path]["crop"]
            cropped = image.crop(rectangle); image.close()
            mask = foam_mask(cropped, args.minimum_value, args.maximum_saturation)
            reference = {"input": reference_sources[path], "conditions": {"status": "external-reference-unmatched"},
                         "metrics": metrics(mask, args.minimum_component_pixels, args.minimum_boundary_run_pixels),
                         "scope": "Reference composition, camera, clock, exposure and color processing are unknown. Metrics do not form a strict A/B pair."}
            preview = thumbnail(cropped, args.thumbnail_width)
            preview_path = output / f"reference-{index:03d}.png"; preview.save(preview_path)
            report["outputs"].append(evidence(preview_path)); report["externalReferences"].append(reference)
            preview.close(); cropped.close(); mask.close()
        report["contactSheetPairIndexes"] = sorted(sheet_indexes)
        report["conditionsSummary"] = {status: sum(p["conditions"]["status"] == status for p in report["pairs"])
                                       for status in ("matched-recorded", "different", "unknown")}
        write_json(output / "review.json", report)
    except Exception as error:
        write_json(output / "failed.json", {"status": "failed", "message": str(error),
                                          "scope": "Partial artifacts are not an accepted review."})
        raise
    finally:
        for image in selected_panels: image.close()
        if previous_a is not None: previous_a.close()
        if previous_b is not None: previous_b.close()
    print(json.dumps({"status": "reviewed", "output": str(output), "pairs": len(report["pairs"]),
                      "conditions": report["conditionsSummary"], "qualityVerdict": "not-assessed"}))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, json.JSONDecodeError, Image.DecompressionBombError) as error:
        print(f"SHORELINE_REVIEW: {error}", file=sys.stderr)
        sys.exit(2)
