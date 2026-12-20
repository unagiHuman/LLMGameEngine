#!/usr/bin/env bash
# Adds the JS family's extra engine assemblies to a hand-made macOS SDK (2026-12-20).
#
# The engine cannot build a macOS SDK yet: eng/private/sdk-*.ps1 build win-x64 only (plans/engine-mac-port-progress.md,
# "SDK distribution" is not supported). A macOS SDK is made by hand, and Engine.Js.Offload was missing from one, so a
# game with converted TypeScript (offload/) could not build. This script builds the assemblies that
# eng/private/sdk-fast-soft.ps1 adds to lib/js on Windows, for osx-arm64, against the SDK's own engine DLLs
# (lib/scene-window/coreclr), and copies the missing ones (or all with --all) into lib/js/coreclr and lib/js/nativeaot.
#
# Run it from an engine checkout at the commit the SDK was made from:
#   eng/mac/sdk-add-js-extras.sh <EngineSdk folder> [--all] [--rid osx-arm64]
# Restore is not locked: the repository has no osx-arm64 lock for these SDK builds (packages.sdk-js.lock.json is
# win-x64). The lock is written to the temporary build folder, never into src/.
set -euo pipefail
sdk=""; all=0; rid=osx-arm64
while [ $# -gt 0 ]; do
  case "$1" in
    --all) all=1 ;;
    --rid) shift; rid="$1" ;;
    -h|--help) sed -n 2,15p "$0"; exit 0 ;;
    *) sdk="$1" ;;
  esac
  shift
done
[ -n "$sdk" ] || { echo "usage: $0 <EngineSdk folder> [--all] [--rid osx-arm64]" >&2; exit 2; }
sdk="$(cd "$sdk" && pwd)"
root="$(cd "$(dirname "$0")/../.." && pwd)"
shared="$sdk/lib/scene-window/coreclr"
[ -d "$shared" ] || { echo "SDK_LAYOUT: $shared not found (is $sdk an EngineSdk folder?)" >&2; exit 3; }
[ -d "$sdk/lib/js/coreclr" ] || { echo "SDK_LAYOUT: $sdk/lib/js/coreclr not found" >&2; exit 3; }
dotnet="${DOTNET:-dotnet}"
work="$(mktemp -d "${TMPDIR:-/tmp}/sdk-js-extras.XXXXXX")"
trap 'rm -rf "$work"' EXIT
# The same projects and assemblies as eng/private/sdk-fast-soft.ps1 (Export-SdkFastSoftPayload).
projects=(Engine.Js.Ecs.Fast Engine.Physics.SoftStep Engine.Physics.SoftStep.Session Engine.Physics.SoftStep.Fast Engine.Js.Offload Engine.Js.Physics)
assemblies=(Engine.Numerics.Deterministic:Engine.Js.Ecs.Fast Engine.Simulation.Fast:Engine.Js.Ecs.Fast Engine.Js.Ecs.Fast:Engine.Js.Ecs.Fast
  Engine.Physics.SoftStep:Engine.Physics.SoftStep Engine.Physics.SoftStep.Session:Engine.Physics.SoftStep.Session
  Engine.Physics.SoftStep.Fast:Engine.Physics.SoftStep.Fast Engine.Js.Offload:Engine.Js.Offload Engine.Js.Physics:Engine.Js.Physics)
need=()
for pair in "${assemblies[@]}"; do
  name="${pair%%:*}"
  for r in coreclr nativeaot; do
    if [ $all = 1 ] || [ ! -f "$sdk/lib/js/$r/$name.dll" ]; then need+=("$pair"); break; fi
  done
done
if [ ${#need[@]} = 0 ]; then echo "Nothing missing in $sdk/lib/js (use --all to rebuild and replace)."; exit 0; fi
echo "Building for $rid against $shared:"; printf '  %s\n' "${need[@]%%:*}"
for p in "${projects[@]}"; do
  wanted=0; for pair in "${need[@]}"; do [ "${pair##*:}" = "$p" ] && wanted=1; done
  [ $wanted = 1 ] || continue
  "$dotnet" build "$root/src/$p/$p.csproj" -c Release -r "$rid" -nologo -v:q -m:1 -nr:false \
    "-p:EngineSdkLibraries=$shared" -p:UseArtifactsOutput=true "-p:ArtifactsPath=$work" \
    -p:RestoreLockedMode=false "-p:NuGetLockFilePath=$work/lock-$p.json" -p:NuGetAudit=false -p:UseSharedCompilation=false \
    > "$work/build-$p.log" 2>&1 || { tail -40 "$work/build-$p.log" >&2; echo "SDK_JS_EXTRAS_BUILD_FAILED: $p" >&2; exit 4; }
done
for pair in "${need[@]}"; do
  name="${pair%%:*}"; out="$work/bin/${pair##*:}/release_$rid"
  for r in coreclr nativeaot; do
    for ext in dll xml; do cp "$out/$name.$ext" "$sdk/lib/js/$r/$name.$ext"; done
  done
  echo "added $name -> lib/js/{coreclr,nativeaot}"
done
grep -q 'Engine.Js.Offload' "$sdk/build/js.props" 2>/dev/null || echo "NOTE: $sdk/build/js.props has no Engine.Js.Offload reference; offload games need the js.props of an SDK built after J18."
