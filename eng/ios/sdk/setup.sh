#!/bin/bash
# Once per Mac: the .NET that builds iPhone apps, in <SDK>/dotnet (about 2.7 GB).
#   ./setup.sh                      downloads .NET and its iOS part from Microsoft
#   ./setup.sh --dotnet <folder>    uses a .NET that already has them
set -euo pipefail
sdk="$(cd "$(dirname "$0")" && pwd)"; version=10.0.403; given=""
[ "${1:-}" != --dotnet ] || given="$(cd "${2:?--dotnet needs a folder}" && pwd)"
want=26.3; have="$(xcodebuild -version | sed -n 's/^Xcode //p')"
[ "$have" = "$want" ] || { echo "IOS_XCODE_VERSION: this SDK needs Xcode $want, found $have" >&2; exit 2; }
check() { # the version and the iOS part
  [ -d "$1/sdk/$version" ] && ls -d "$1"/packs/Microsoft.iOS.Sdk.net10.0_26.2/26.2.10233 >/dev/null 2>&1; }
if [ -n "$given" ]; then
  check "$given" || { echo "IOS_DOTNET: $given is not .NET SDK $version with iOS workload 26.2.10233" >&2; exit 3; }
  echo "$given" >"$sdk/dotnet-path"
elif ! check "$sdk/dotnet"; then
  [ ! -e "$sdk/dotnet" ] || { echo "IOS_DOTNET: $sdk/dotnet exists and is not complete; move it away first" >&2; exit 3; }
  work="$sdk/dotnet.new"; [ ! -e "$work" ] || { echo "IOS_DOTNET: $work is left from an interrupted run; move it away first" >&2; exit 3; }
  mkdir "$work"; archive="$work/dotnet.tar.gz"
  curl -fL --progress-bar -o "$archive" "https://builds.dotnet.microsoft.com/dotnet/Sdk/$version/dotnet-sdk-$version-osx-arm64.tar.gz"
  echo "@DOTNET_SHA512@  $archive" | shasum -a 512 -c - >/dev/null || { echo "IOS_DOTNET_HASH: the archive is not the recorded one" >&2; exit 4; }
  tar -xzf "$archive" -C "$work"; rm "$archive"
  (cd "$sdk/build" && DOTNET_ROOT="$work" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 "$work/dotnet" workload install ios --from-rollback-file "$sdk/build/workload.json")
  mv "$work" "$sdk/dotnet"; echo "$sdk/dotnet" >"$sdk/dotnet-path"
else echo "$sdk/dotnet" >"$sdk/dotnet-path"; fi
[ -e /opt/homebrew/lib/libMoltenVK.dylib ] || echo "IOS_MAC_MOLTENVK: the first image on the Mac needs MoltenVK: brew install molten-vk" >&2
echo "ready: $(cat "$sdk/dotnet-path")"
