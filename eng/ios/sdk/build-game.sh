#!/bin/bash
# Build a game made by new-game.sh into a signed iPhone app.
#   ./build-game.sh <game folder> [--run] [--self-test] [--device <name or id>]
#   ./build-game.sh <game folder> --testflight [options of testflight.sh, such as --upload]
#   --run installs and opens it on the connected iPhone; --self-test opens it with that argument and waits for its result.
# Signing uses the development certificate and profile on this Mac.
set -euo pipefail
sdk="$(cd "$(dirname "$0")" && pwd)"; game=""; run=false; check=false; device=""; testflight=false; send=()
while [ $# -gt 0 ]; do
  case "$1" in
    --testflight) testflight=true; shift; send=("$@"); break ;;
    --run) run=true; shift ;;
    --self-test) run=true; check=true; shift ;;
    --device) device="${2:?--device needs a value}"; shift 2 ;;
    -*) echo "unknown option: $1" >&2; exit 2 ;;
    *) game="$(cd "$1" && pwd)"; shift ;;
  esac
done
[ -n "$game" ] || { echo "usage: $0 <game folder> [--run] [--self-test] [--device <name or id>]" >&2; exit 2; }
[ -f "$sdk/dotnet-path" ] || { echo "IOS_SETUP_MISSING: run $sdk/setup.sh once" >&2; exit 3; }
export DOTNET_ROOT="$(cat "$sdk/dotnet-path")" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 EngineIosSdk="$sdk/"
dotnet="$DOTNET_ROOT/dotnet"; out="$game/out"; mkdir -p "$out"; cd "$game"
# The Mac part: translate the game's render plan (an iPhone never compiles shaders) and draw its first image.
"$dotnet" build Cook/Cook.csproj -c Release --artifacts-path "$out/build" -v q -nologo
rm -rf "$out/game.new"; "$dotnet" "$out/build/bin/Cook/release/Cook.dll" "$sdk/cook" "$sdk/shaders" "$out/game.new"
rm -rf "$out/game"; mv "$out/game.new" "$out/game"
"$dotnet" publish App/App.csproj -c Release --artifacts-path "$out/build" -v q -nologo
app="$(find "$out/build/bin/App" -maxdepth 2 -name '*.app' -type d | head -1)"; [ -n "$app" ] || { echo "IOS_APP_MISSING" >&2; exit 4; }
codesign --verify --strict "$app"; "$sdk/check-app.sh" "$app"; echo "$app"
[ "$testflight" = false ] || exec "$sdk/testflight.sh" "$app" "$out/testflight" "${send[@]+"${send[@]}"}"
[ "$run" = true ] || exit 0
if [ -z "$device" ]; then
  xcrun devicectl list devices --json-output "$out/devices.json" >/dev/null
  device="$(python3 -I -c 'import json,sys; d=[x["identifier"] for x in json.load(open(sys.argv[1]))["result"]["devices"] if x["hardwareProperties"].get("platform")=="iOS" and x["connectionProperties"].get("pairingState")=="paired"]; print(d[0] if len(d)==1 else "")' "$out/devices.json")"
  [ -n "$device" ] || { echo "IOS_DEVICE: connect one paired iPhone or name it with --device" >&2; exit 5; }
fi
bundle="$(plutil -extract CFBundleIdentifier raw "$app/Info.plist")"
xcrun devicectl device install app --device "$device" "$app" --timeout 90 >"$out/install.log" 2>&1 || { tail -20 "$out/install.log" >&2; exit 6; }
if [ "$check" = false ]; then xcrun devicectl device process launch --terminate-existing --device "$device" "$bundle" >/dev/null; exit 0; fi
xcrun devicectl device process launch --console --terminate-existing --device "$device" "$bundle" --self-test >"$out/run.log" 2>&1 & launch=$!
for _ in $(seq 1 180); do grep -qE 'PROBE (PASS|FAIL)|IOS_GAME_FAILED' "$out/run.log" && break; kill -0 $launch 2>/dev/null || break; sleep 0.5; done
kill $launch 2>/dev/null || true
grep -oE '(PROBE|IOS_).*' "$out/run.log" || tail -20 "$out/run.log"
grep -q 'PROBE PASS' "$out/run.log"
