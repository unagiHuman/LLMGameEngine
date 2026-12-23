#!/bin/bash
# The SDK for iPhone games: engine DLLs, shaders, tools, notices and an example, usable without this repository.
#   eng/ios/build-sdk.sh <new output folder>     (after eng/ios/setup.sh)
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"; out="${1:?usage: $0 <new output folder>}"
[ ! -e "$out" ] || { echo "OUTPUT_EXISTS: $out" >&2; exit 2; }
mkdir -p "$out"/{lib,lib-ios,build,app,cook/eng,cook/.tools,moltenvk}; out="$(cd "$out" && pwd)"; cd "$root"
export DOTNET_ROOT="$root/.tools/dotnet-ios" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
work="$(mktemp -d "$root/artifacts/ios/sdk-build.XXXXXX")"; trap 'rm -rf "$work"' EXIT
eng/ios/compile-shaders.sh "$out/shaders" & shaders=$!
# PathMap: no folder of this Mac inside the DLLs. The graph is the one of the iPhone game, with its locks.
for project in Engine.Platform.Ios Engine.Assets Engine.Gameplay.Scene Engine.Rendering.Vulkan; do
  "$DOTNET_ROOT/dotnet" build "src/$project/$project.csproj" -c Release --artifacts-path "$work" -v q -nologo -p:NuGetLockFilePath=packages.ios-arm64-native.lock.json -p:RestoreLockedMode=true \
    -p:DebugType=none "-p:PathMap=$root=/_/" -p:CopyLocalLockFileAssemblies=true
done
wait $shaders
for dll in "$work"/bin/*/release*/*.dll; do
  name="$(basename "$dll" .dll)"; to="$out/lib"; [ "$name" != Engine.Platform.Ios ] || to="$out/lib-ios"
  case "$name" in Engine.*) [ "$(basename "$(dirname "$(dirname "$dll")")")" = "$name" ] || continue ;; esac
  cp "$dll" "$to/"; [ ! -f "${dll%.dll}.xml" ] || cp "${dll%.dll}.xml" "$to/"
done
if grep -lF "$root" "$out"/lib/* "$out"/lib-ios/*; then echo "SDK_LOCAL_PATH: a file above names $root" >&2; exit 3; fi
# The part of the source tree that the shader translator opens, with the compiler files it verifies.
cp eng/shader-toolchain.json "$out/cook/eng/"; mkdir -p "$out/cook/assets/shaders"; cp -R assets/shaders/w66-forward assets/shaders/pipeline "$out/cook/assets/shaders/"
slang=slang-2026.19-macos-aarch64; mkdir -p "$out/cook/.tools/$slang"/{bin,lib}
cp ".tools/$slang/bin/slangc" "$out/cook/.tools/$slang/bin/"; cp -P ".tools/$slang"/lib/*.dylib "$out/cook/.tools/$slang/lib/"; cp -R third_party/slang-2026.19 "$out/cook/.tools/$slang/licenses"
cp -R .tools/moltenvk-ios-1.4.2/. "$out/moltenvk/"; cp eng/ios/privacy/App.xcprivacy "$out/app/PrivacyInfo.xcprivacy"
eng/ios/write-notices.sh "$out/THIRD-PARTY-NOTICES.txt"; cp LICENSE "$out/"
cp eng/ios/sdk/*.props eng/ios/workload.json global.json "$out/build/"; cp eng/ios/sdk/{setup,new-game,build-game,check-app,testflight}.sh eng/ios/sdk/README.md "$out/"
sed -i '' "s/@DOTNET_SHA512@/5893c66b48ea3674c7da18501059d606e96f3672fabe4d5e41762e692c7c83df3ee0b2b9dc5a0786191da2dc413d7335158101c14c935ab217f31ac2529770f3/" "$out/setup.sh"
cp -R eng/ios/sdk/example "$out/example"; cp src/Samples.LanternTrail/*.cs "$out/example/Game/"
cp src/Samples.LanternTrail.Ios/*.cs src/Samples.LanternTrail.Ios/Info.plist "$out/example/App/"; cp eng/ios/game-tool/Program.cs "$out/example/Cook/"
cp -R src/Samples.LanternTrail.Ios/Assets.xcassets "$out/example/App/"
cp assets/templates/scene-audio/AudioAssets.cs.template "$out/example/App/AudioAssets.cs"; cp assets/templates/scene-window/Png.cs.template "$out/example/App/Png.cs"
printf 'out/\nbin/\nobj/\n' >"$out/example/.gitignore"
dirty=false; [ -z "$(git status --porcelain --untracked-files=no)" ] || dirty=true
printf '{ "engineCommit": "%s", "uncommittedChanges": %s, "dotnetSdk": "10.0.403", "iosWorkload": "26.2.10233", "xcode": "26.3", "moltenVk": "1.4.2" }\n' "$(git rev-parse HEAD)" "$dirty" >"$out/sdk.json"
(cd "$out" && find . -type f ! -name files.sha256 -print0 | sort -z | xargs -0 shasum -a 256 >files.sha256)
echo "IOS_SDK $(ls "$out/lib" | grep -c '\.dll$') libraries, $(du -sh "$out" | cut -f1), $out"
