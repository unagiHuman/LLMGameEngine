#!/bin/bash
# Mac side of the iPhone game: compile the fixed shaders, translate the game's render pipeline into one package and check
# the first image and the audio output.   eng/ios/build-game-package.sh <new output folder>
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"; out="${1:?usage: $0 <new output folder>}"
[ ! -e "$out" ] || { echo "OUTPUT_EXISTS: $out" >&2; exit 2; }
mkdir -p "$out/shaders"; out="$(cd "$out" && pwd)"; cd "$root"
slangc=.tools/slang-2026.19-macos-aarch64/bin/slangc
compile() { "$slangc" "assets/shaders/$2" -target spirv -profile spirv_1_3 -entry "$3" -stage "$4" -o "$out/shaders/$1" -reflection-json "$out/shaders/$1.reflection.json"; }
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
[ "$(ls "$out/shaders"/*.spv | wc -l)" -eq 9 ] || { echo "SHADER_COMPILE_FAILED" >&2; exit 3; }
export DOTNET_ROOT="$root/.tools/dotnet" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
"$DOTNET_ROOT/dotnet" build eng/ios/game-tool/GameTool.csproj -c Release --artifacts-path "$out/build" -v q -nologo
"$DOTNET_ROOT/dotnet" "$out/build/bin/GameTool/release/GameTool.dll" "$root" "$out/shaders" "$out/game"
