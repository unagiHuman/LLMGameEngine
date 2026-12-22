#!/bin/bash
# A new iPhone game: a copy of the example (Lantern Trail) with your names.
#   ./new-game.sh <new folder> <Name> <bundle id>      ./new-game.sh ~/Games/Fireflies Fireflies com.example.fireflies
set -euo pipefail
sdk="$(cd "$(dirname "$0")" && pwd)"; out="${1:?usage: $0 <new folder> <Name> <bundle id>}"; name="${2:?a name}"; id="${3:?a bundle id}"
[[ "$name" =~ ^[A-Z][A-Za-z0-9]{0,39}$ ]] || { echo "GAME_NAME: letters and digits, starting with a capital letter" >&2; exit 2; }
[[ "$id" =~ ^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$ ]] || { echo "GAME_BUNDLE_ID: like com.example.mygame" >&2; exit 2; }
[ ! -e "$out" ] || { echo "OUTPUT_EXISTS: $out" >&2; exit 2; }
mkdir -p "$(dirname "$out")"; cp -R "$sdk/example" "$out"; out="$(cd "$out" && pwd)"
find "$out" -type f \( -name '*.cs' -o -name '*.csproj' -o -name '*.md' \) -print0 | xargs -0 sed -i '' -e "s/Samples\.LanternTrail/$name/g" -e "s/dev\.llmgameengine\.lanterntrail/$id/g" -e "s/<ApplicationTitle>Lantern Trail</<ApplicationTitle>$name</"
printf '<Project>\n  <!-- Where the engine SDK is. build-game.sh passes its own folder; change this when an editor builds the game. -->\n  <PropertyGroup><EngineIosSdk Condition="'"'"'$(EngineIosSdk)'"'"' == '"''"'">%s/</EngineIosSdk></PropertyGroup>\n</Project>\n' "$sdk" >"$out/Directory.Build.props"
echo "$out"; echo "next: $sdk/build-game.sh $out"
