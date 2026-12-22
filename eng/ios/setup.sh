#!/bin/bash
# Prepare .tools/dotnet-ios: a copy of .tools/dotnet with the iOS workload version fixed in workload.json.
# The other dotnet stays as it is, so Mac and iOS builds cannot disturb each other.
# Also fetch the official iOS build of MoltenVK, the version the Mac port was verified with.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
want=26.3; have="$(xcodebuild -version | sed -n 's/^Xcode //p')"
[ "$have" = "$want" ] || { echo "IOS_XCODE_VERSION: this workload needs Xcode $want, found $have" >&2; exit 2; }
mvk=1.4.2; sha=b5d947b1660e6e9fed40b9cd2387e160aaab9e80b775c0cef7e14059405178c1
if [ ! -d "$root/.tools/moltenvk-ios-$mvk" ]; then
  work="$(mktemp -d "${TMPDIR:-/tmp}/moltenvk.XXXXXX")"; trap 'rm -rf "$work"' EXIT
  curl -fsSL -o "$work/ios.tar" "https://github.com/KhronosGroup/MoltenVK/releases/download/v$mvk/MoltenVK-ios.tar"
  echo "$sha  $work/ios.tar" | shasum -a 256 -c - >/dev/null || { echo "IOS_MOLTENVK_HASH: the archive is not the recorded one" >&2; exit 3; }
  mkdir "$work/out"; tar -xf "$work/ios.tar" -C "$work/out" MoltenVK/LICENSE MoltenVK/MoltenVK/dynamic
  mkdir -p "$root/.tools"; mv "$work/out/MoltenVK/MoltenVK/dynamic" "$root/.tools/moltenvk-ios-$mvk"
  mv "$work/out/MoltenVK/LICENSE" "$root/.tools/moltenvk-ios-$mvk/LICENSE"
fi
cp "$root/eng/ios/privacy/MoltenVK.xcprivacy" "$root/.tools/moltenvk-ios-$mvk/MoltenVK.xcframework/ios-arm64/MoltenVK.framework/PrivacyInfo.xcprivacy"
[ ! -e "$root/.tools/dotnet-ios" ] || { echo "already prepared: $root/.tools/dotnet-ios"; exit 0; }
cp -Rc "$root/.tools/dotnet" "$root/.tools/dotnet-ios.new"
export DOTNET_ROOT="$root/.tools/dotnet-ios.new" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
cd "$root"
"$DOTNET_ROOT/dotnet" workload install ios --from-rollback-file "$root/eng/ios/workload.json"
mv "$DOTNET_ROOT" "$root/.tools/dotnet-ios"
