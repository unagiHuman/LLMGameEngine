#!/bin/bash
# Prepare .tools/dotnet-ios: a copy of .tools/dotnet with the iOS workload version fixed in workload.json.
# The other dotnet stays as it is, so Mac and iOS builds cannot disturb each other.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
want=26.3; have="$(xcodebuild -version | sed -n 's/^Xcode //p')"
[ "$have" = "$want" ] || { echo "IOS_XCODE_VERSION: this workload needs Xcode $want, found $have" >&2; exit 2; }
[ ! -e "$root/.tools/dotnet-ios" ] || { echo "already prepared: $root/.tools/dotnet-ios"; exit 0; }
cp -Rc "$root/.tools/dotnet" "$root/.tools/dotnet-ios.new"
export DOTNET_ROOT="$root/.tools/dotnet-ios.new" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
cd "$root"
"$DOTNET_ROOT/dotnet" workload install ios --from-rollback-file "$root/eng/ios/workload.json"
mv "$DOTNET_ROOT" "$root/.tools/dotnet-ios"
