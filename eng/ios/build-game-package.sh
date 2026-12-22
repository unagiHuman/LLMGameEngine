#!/bin/bash
# Mac side of the iPhone game: compile the fixed shaders, translate the game's render pipeline into one package and check
# the first image and the audio output.   eng/ios/build-game-package.sh <new output folder>
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"; out="${1:?usage: $0 <new output folder>}"
[ ! -e "$out" ] || { echo "OUTPUT_EXISTS: $out" >&2; exit 2; }
mkdir -p "$out/shaders"; out="$(cd "$out" && pwd)"; cd "$root"
eng/ios/compile-shaders.sh "$out/shaders"
export DOTNET_ROOT="$root/.tools/dotnet" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
"$DOTNET_ROOT/dotnet" build eng/ios/game-tool/GameTool.csproj -c Release --artifacts-path "$out/build" -v q -nologo
eng/ios/write-notices.sh "$out/THIRD-PARTY-NOTICES.txt"
"$DOTNET_ROOT/dotnet" "$out/build/bin/GameTool/release/GameTool.dll" "$root" "$out/shaders" "$out/game"
