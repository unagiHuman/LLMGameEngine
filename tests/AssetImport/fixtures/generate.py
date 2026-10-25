"""Author the tiny decoder oracle with Pillow, independently of the engine's WIC adapter."""
from pathlib import Path
from PIL import Image

target = Path(__file__).resolve().parent
Image.new("RGB", (8, 8), (40, 120, 210)).save(target / "solid.jpg", quality=95, subsampling=0)
