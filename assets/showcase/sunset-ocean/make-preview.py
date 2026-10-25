"""Make a presentation GIF and review sheet from actual engine PNG captures (Pillow)."""
from pathlib import Path
import argparse
import json
from PIL import Image, ImageDraw

p = argparse.ArgumentParser()
p.add_argument("run", type=Path)
p.add_argument("--output", type=Path, required=True)
p.add_argument("--duration", type=int, default=100)
args = p.parse_args()
files = sorted((args.run / "consumer").glob("aureole-*.png"), key=lambda f: int(f.stem.split("-")[-1]))
if not files:
    raise SystemExit("No engine captures found")
args.output.mkdir(parents=True, exist_ok=True)
frames = []
for file in files:
    with Image.open(file) as im:
        frame = im.convert("RGB").resize((960, 540), Image.Resampling.LANCZOS)
        frames.append(frame.quantize(colors=192))
frames[0].save(args.output / "sunset-ocean.gif", save_all=True, append_images=frames[1:],
               duration=args.duration, loop=0, optimize=False, disposal=2)
sheet = Image.new("RGB", (1440, 860), "#18222b")
draw = ImageDraw.Draw(sheet)
for i in range(9):
    at = min(len(files)-1, round(i*(len(files)-1)/8))
    with Image.open(files[at]) as im:
        sheet.paste(im.convert("RGB").resize((480, 270), Image.Resampling.LANCZOS), ((i%3)*480, (i//3)*286+16))
    draw.text(((i%3)*480+8, (i//3)*286+2), f"engine frame {files[at].stem.split('-')[-1]}", fill="white")
sheet.save(args.output / "travel-review.jpg", quality=94)
(args.output / "media-conditions.json").write_text(json.dumps({
    "sourceRun": str(args.run.resolve()), "sourceFrames": len(files), "sourceResolution": [1920,1080],
    "gifResolution": [960,540], "frameDurationMilliseconds": args.duration,
    "timing": "Authored clock playback from engine captures; not measured rendering FPS",
    "firstFrame": files[0].name, "lastFrame": files[-1].name
}, indent=2), encoding="utf-8")
print(f"Saved {len(files)} actual frames to {args.output}")
