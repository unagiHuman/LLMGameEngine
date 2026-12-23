#!/bin/bash
# Images of a three.js game as ASTC textures (.ktx2) for Apple GPUs: a quarter (4x4) to a ninth (6x6) of the GPU memory of a JPEG or PNG.
#   eng/ios/compress-textures.sh <output folder> <4x4|5x5|6x6|8x8> <image> ...
# The rows are flipped, as three.js's TextureLoader uploads images (flipY), and the smaller sizes (mipmaps) are inside. Needs Xcode.
# No name or folder of this Mac goes into the files. Colour stays as it is in the file: the game chooses sRGB or not with texture.colorSpace.
set -euo pipefail
[ $# -ge 3 ] || { echo "usage: $0 <output folder> <4x4|5x5|6x6|8x8> <image> ..." >&2; exit 2; }
out="$1"; block="$2"; shift 2; mkdir -p "$out"
[[ "$block" =~ ^(4x4|5x5|6x6|8x8)$ ]] || { echo "ASTC_BLOCK: 4x4, 5x5, 6x6 or 8x8, not $block" >&2; exit 2; }
tool="$(xcrun -f TextureConverter 2>/dev/null)" || { echo "ASTC_TOOL_MISSING: Xcode's TextureConverter" >&2; exit 3; }
for image in "$@"; do
  name="$(basename "${image%.*}")"; log="$(mktemp)"
  "$tool" --compression_format="ASTC$block" --compressor=ARM --channel_weighting=Linear --compression_quality=Production --mipmap_filter=Box --wrap_mode=Repeat --flip_y \
    --disable_annotation --file_format=KTX2 --output="$out/$name.ktx2" "$image" >"$log" 2>&1 && [ -s "$out/$name.ktx2" ] || { cat "$log" >&2; echo "ASTC_FAILED: $image" >&2; exit 4; }
  rm -f "$log"; echo "$name.ktx2 $(stat -f %z "$out/$name.ktx2") bytes"
done
