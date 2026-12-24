#!/bin/bash
# Build a game of this repository and prepare it for TestFlight; --upload sends it.
#   eng/ios/testflight.sh game|js|<iOS game project> [--upload] [--external] [--version <1.2>] [--build <number>] [--settings <file>]
# The result goes to artifacts/ios/testflight/<project>/<build number>. Options and signing: eng/ios/sdk/testflight.sh.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"; which="${1:?usage: $0 game|js|<iOS game project> [--upload] ...}"; shift
case "$which" in game|js) name="$which" ;; *.csproj) name="$(basename "$which" .csproj)" ;; *) echo "unknown app: $which (game, js or a .csproj)" >&2; exit 2 ;; esac
out="$root/artifacts/ios/testflight/$name"; mkdir -p "$out"
# From nothing: a build over an earlier one keeps files in the app that the game no longer has.
rm -rf "$out/app"
"$root/eng/ios/run-probe.sh" "$out/app" --app "$which" --build-only | tee "$out/build.log"
exec "$root/eng/ios/sdk/testflight.sh" "$(grep '\.app$' "$out/build.log" | tail -1)" "$out" "$@"
