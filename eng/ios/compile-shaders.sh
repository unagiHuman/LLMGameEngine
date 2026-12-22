#!/bin/bash
# The fixed shaders of the engine's forward renderer, for iPhone apps.   eng/ios/compile-shaders.sh <new or empty folder>
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"; out="${1:?usage: $0 <folder>}"; mkdir -p "$out"; out="$(cd "$out" && pwd)"; cd "$root"
[ -z "$(ls -A "$out")" ] || { echo "OUTPUT_EXISTS: $out" >&2; exit 2; }
slangc=.tools/slang-2026.19-macos-aarch64/bin/slangc
compile() { "$slangc" "assets/shaders/$2" -target spirv -profile spirv_1_3 -entry "$3" -stage "$4" -o "$out/$1" -reflection-json "$out/$1.reflection.json"; }
compile forward.vert.spv w66-forward/forward.slang vertexMain vertex &
compile forward.frag.spv w66-forward/forward.slang fragmentMain fragment &
compile shadow.vert.spv w66-forward/forward.slang shadowMain vertex &
compile ui.vert.spv w66-forward/ui.slang vertexMain vertex &
compile ui.frag.spv w66-forward/ui.slang fragmentMain fragment &
compile ui-overlay.vert.spv ui-overlay/ui.slang vertexMain vertex &
compile ui-overlay.frag.spv ui-overlay/ui.slang fragmentMain fragment &
compile hdr.frag.spv pipeline/hdr.slang fragmentHdrMain fragment &
compile effects.comp.spv pipeline/effects.slang effectsMain compute &
wait
[ "$(ls "$out"/*.spv | wc -l)" -eq 9 ] || { echo "SHADER_COMPILE_FAILED" >&2; exit 3; }
