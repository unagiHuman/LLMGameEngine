#!/bin/bash
# Build a check app with NativeAOT, install it on the connected iPhone and run its checks.
#   eng/ios/run-probe.sh <output folder> [--app probe|scene|game|js|<iOS game project>] [--soak <seconds, game and js>] [--move, game only] [--query <"?a=1">, js only: opens the page with it, without checks] [--update-lock] [--build-only] [--device <name or id>]
# Signing uses the development certificate and profile already on this Mac; nothing is created in the Apple account.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
out=""; locked=true; build_only=false; soak=0; move=false; query=""; device=""; app_name=probe
while [ $# -gt 0 ]; do
  case "$1" in
    --update-lock) locked=false; shift ;;
    --build-only) build_only=true; shift ;;
    --move) move=true; shift ;;
    --soak) soak="${2:?--soak needs seconds}"; shift 2 ;;
    --app) app_name="${2:?--app needs a value}"; shift 2 ;;
    --query) query="${2:?--query needs a value}"; shift 2 ;;
    --device) device="${2:?--device needs a value}"; shift 2 ;;
    -*) echo "unknown option: $1" >&2; exit 2 ;;
    *) out="$1"; shift ;;
  esac
done
[ -z "$query" ] || [ "$app_name" = js ] || { echo "--query is for --app js" >&2; exit 2; }
[ -n "$out" ] || { echo "usage: $0 <output folder> [--update-lock] [--build-only] [--device <name or id>]" >&2; exit 2; }
export DOTNET_ROOT="$root/.tools/dotnet-ios" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
[ -x "$DOTNET_ROOT/dotnet" ] || { echo "IOS_WORKLOAD_MISSING: run eng/ios/setup.sh first" >&2; exit 3; }
case "$app_name" in
  probe) project="$root/eng/ios/probe/IosProbe.csproj"; bundle=dev.llmgameengine.iosprobe ;;
  scene) project="$root/eng/ios/scene/IosScene.csproj"; bundle=dev.llmgameengine.iosscene ;;
  game) project="$root/src/Samples.LanternTrail.Ios/Samples.LanternTrail.Ios.csproj"; bundle=dev.llmgameengine.lanterntrail
    [ -f "$root/artifacts/ios/game-package/game/trail.dpv" ] || { echo "GAME_PACKAGE_MISSING: run eng/ios/build-game-package.sh artifacts/ios/game-package first" >&2; exit 3; } ;;
  js) project="$root/src/Samples.ThreeJs.Ios/Samples.ThreeJs.Ios.csproj"; bundle=dev.llmgameengine.foxforest
    [ -f "$root/artifacts/ios/js-game-package/game/shaders.pkg" ] || { echo "GAME_PACKAGE_MISSING: run eng/ios/build-js-game-package.sh artifacts/ios/js-game-package first" >&2; exit 3; } ;;
  # A game's own project with checks of its own: it prints PROBE lines for --self-test and --soak, and PROBE PASS or FAIL at the end.
  *.csproj) project="$(cd "$(dirname "$app_name")" && pwd)/$(basename "$app_name")"; app_name=project
    bundle="$(sed -nE 's:.*<ApplicationId>([^<]+)</ApplicationId>.*:\1:p' "$project")"; [ -n "$bundle" ] || { echo "APPLICATION_ID_MISSING: $project" >&2; exit 2; } ;;
  *) echo "unknown app: $app_name (probe, scene, game, js or a .csproj)" >&2; exit 2 ;;
esac
product="$(basename "$project" .csproj)"; lock=packages.ios-arm64-native.lock.json
[ "$locked" = false ] || [ -f "$(dirname "$project")/$lock" ] || { echo "NATIVE_LOCK_MISSING: $lock (run once with --update-lock)" >&2; exit 3; }
mkdir -p "$out"; out="$(cd "$out" && pwd)"
# The iOS SDK makes the output relative to the project, which fails between folders without a common parent (/private/tmp).
case "$out" in "$root"/*) ;; *) echo "IOS_OUTPUT: use a folder inside $root, such as artifacts/ios/probe" >&2; exit 2 ;; esac
restore=(-p:RestoreLockedMode=$locked); [ "$locked" = true ] || restore+=(-p:RestoreForceEvaluate=true)
cd "$root"
"$DOTNET_ROOT/dotnet" publish "$project" -c Release "-p:NuGetLockFilePath=$lock" "${restore[@]}" --artifacts-path "$out/build" -nologo -v q
app="$(find "$out/build/bin" -maxdepth 4 -name "$product.app" -type d | head -1)"
[ -n "$app" ] || { echo "IOS_APP_MISSING under $out/build" >&2; exit 4; }
codesign --verify --strict "$app"
[[ "$app_name" != game && "$app_name" != js && "$app_name" != project ]] || "$root/eng/ios/sdk/check-app.sh" "$app"
echo "$app"
[ "$build_only" = false ] || exit 0
if [ -z "$device" ]; then
  xcrun devicectl list devices --json-output "$out/devices.json" >/dev/null
  device="$(python3 -I -c 'import json,sys; d=[x["identifier"] for x in json.load(open(sys.argv[1]))["result"]["devices"] if x["hardwareProperties"].get("platform")=="iOS" and x["connectionProperties"].get("pairingState")=="paired"]; print(d[0] if len(d)==1 else "")' "$out/devices.json")"
  [ -n "$device" ] || { echo "IOS_DEVICE: connect one paired iPhone or name it with --device" >&2; exit 5; }
fi
xcrun devicectl device install app --device "$device" "$app" --timeout 90 >"$out/install.log" 2>&1 || { tail -20 "$out/install.log" >&2; exit 6; }
if [ -n "$query" ]; then
  xcrun devicectl device process launch --terminate-existing --device "$device" "$bundle" --query "$query" >"$out/run.log" 2>&1 || { tail -20 "$out/run.log" >&2; exit 6; }
  echo "opened with $query"; exit 0
fi
# The app stays open after its checks; stop watching when the last line appears or after a minute (plus the soak time).
: >"$out/run.log"
arguments=(); [[ "$app_name" != game && "$app_name" != js && "$app_name" != project ]] || arguments=(--self-test)
[ "$soak" = 0 ] || arguments=(--soak "$soak")
[ "$move" = false ] || arguments=(--move)
xcrun devicectl device process launch --console --terminate-existing --device "$device" "$bundle" "${arguments[@]+"${arguments[@]}"}" >"$out/run.log" 2>&1 &
launch=$!; half_seconds=120; [ "$app_name" != project ] || half_seconds=360
for _ in $(seq 1 $((half_seconds + soak * 3))); do
  grep -qE 'PROBE (PASS|FAIL)|IOS_GAME_FAILED' "$out/run.log" && break
  kill -0 $launch 2>/dev/null || break
  sleep 0.5
done
# The game also has to survive a real trip to the background: open Settings over it and come back.
if [[ "$app_name" = game || "$app_name" = js ]] && [ "$soak" = 0 ] && [ "$move" = false ] && grep -q 'PROBE PASS' "$out/run.log"; then
  xcrun devicectl device process launch --device "$device" com.apple.Preferences >/dev/null 2>&1; sleep 3
  xcrun devicectl device process launch --device "$device" "$bundle" >/dev/null 2>&1
  for _ in $(seq 1 20); do grep -q 'PROBE back' "$out/run.log" && break; sleep 0.5; done
fi
kill $launch 2>/dev/null || true
grep -oE 'PROBE .*|IOS_.*|FAIL .*|[0-9]+ passed.*' "$out/run.log" || tail -20 "$out/run.log"
# Images and measurements the app wrote; the calculation probe writes none.
if [ "$app_name" != probe ]; then
  rm -rf "$out/files"; mkdir -p "$out/files"
  xcrun devicectl device copy from --device "$device" --domain-type appDataContainer --domain-identifier "$bundle" \
    --source Documents --destination "$out/files" >"$out/copy.log" 2>&1 || { tail -5 "$out/copy.log" >&2; exit 7; }
fi
grep -q 'PROBE PASS' "$out/run.log"
[[ "$app_name" != game && "$app_name" != js ]] || [ "$soak" != 0 ] || [ "$move" = true ] || grep -qE 'PROBE back: [1-9][0-9]* new images, [1-9][0-9]* new frames of sound, paused False, same game True' "$out/run.log"
