#!/bin/bash
# Compiles src/Engine.Rendering.WebGL2/Shaders/canvas-upscale.slang into the .spv files beside it (commit both). --check: only compares.
set -euo pipefail
cd "$(dirname "$0")/.."; dir=src/Engine.Rendering.WebGL2/Shaders; out="$(mktemp -d)"; trap 'rm -rf "$out"' EXIT
slangc=.tools/slang-2026.19-macos-aarch64/bin/slangc
for entry in vertexMain:vertex:vert easuMain:fragment:easu rcasMain:fragment:rcas; do IFS=: read -r name stage file <<<"$entry"
  "$slangc" "$dir/canvas-upscale.slang" -target spirv -profile spirv_1_3 -entry "$name" -stage "$stage" -o "$out/canvas-upscale.$file.spv"
  if [ "${1:-}" = --check ]; then cmp "$out/canvas-upscale.$file.spv" "$dir/canvas-upscale.$file.spv"; else cp "$out/canvas-upscale.$file.spv" "$dir/"; fi
done
echo "CANVAS_UPSCALE ok"
