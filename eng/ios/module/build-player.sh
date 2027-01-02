#!/bin/bash
# The parts of the ios-arm64 pack that need this repository, Xcode and the iOS workload:   eng/ios/module/build-player.sh <new folder> [--update-lock]
# (after eng/ios/setup.sh). They go to eng/mac/verify-core.sh --ios-parts <folder>, which makes ios-arm64-<id>.zip.
#   player/  the one app program of every game, compiled but not linked: the owner's own Xcode links it with Apple's SDK.
#            Nothing of Apple is inside. The owner needs neither .NET for iOS nor its 2.7 GB workload.
#   tool/    the Mac program that collects a game's shaders and plays the packed game.
set -euo pipefail
root="$(cd "$(dirname "$0")/../../.." && pwd)"; here="$root/eng/ios/module"; out="${1:?usage: $0 <new folder> [--update-lock]}"; update="${2:-}"
[ ! -e "$out" ] || { echo "OUTPUT_EXISTS: $out" >&2; exit 2; }
[ -x "$root/.tools/dotnet-ios/dotnet" ] || { echo "IOS_WORKLOAD_MISSING: run eng/ios/setup.sh first" >&2; exit 3; }
mkdir -p "$out"; out="$(cd "$out" && pwd)"; cd "$root"
# NativeAOT hands its static libraries to clang without quotes: no spaces in this path.
# PARTS_WORK=<folder without spaces> keeps the compiled libraries and the tool there for the next try (not for a pack that leaves this Mac).
if [ -n "${PARTS_WORK:-}" ]; then work="$PARTS_WORK"; mkdir -p "$work"; rm -rf "$work/app" "$work/out"
else work="$(mktemp -d /private/tmp/llmgameengine-ios-XXXXXX)"; trap 'rm -rf "$work"' EXIT; fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
# The engine's analyzers run where the same sources are built for the SDK (eng/mac/verify-core.sh).
flags=(-c Release -v q -nologo -nr:false -p:UseSharedCompilation=false -p:DebugType=none -p:RunAnalyzers=false "-p:PathMap=$root/=/_/%2C$work/=/_w/")
if [ ! -d "$work/libs" ]; then
  DOTNET_ROOT="$root/.tools/dotnet" .tools/dotnet/dotnet build eng/ios/js-game-tool/JsGameTool.csproj -o "$work/tool" "${flags[@]}" & tool=$!
  DOTNET_ROOT="$root/.tools/dotnet-ios" .tools/dotnet-ios/dotnet build src/Engine.Js.Ios/Engine.Js.Ios.csproj --artifacts-path "$work/libs" -p:CopyLocalLockFileAssemblies=true "${flags[@]}"
  wait $tool
fi
libs="$(dirname "$(find "$work/libs/bin/Engine.Js.Ios" -name Engine.Js.Ios.dll | head -1)")"
app="$work/app"; mkdir -p "$app/lib"
cp "$libs"/*.dll "$app/lib/"; cp "$here"/Player.csproj "$here"/Program.cs global.json "$app/"
cp -R .tools/moltenvk-ios-1.4.2/MoltenVK.xcframework "$app/"
for kind in props targets; do echo '<Project/>' >"$app/Directory.Build.$kind"; done
lock=packages.ios-arm64-native.lock.json; locked=true
if [ "$update" = --update-lock ]; then locked=false; else cp "$here/$lock" "$app/"; fi
(cd "$app" && DOTNET_ROOT="$root/.tools/dotnet-ios" "$root/.tools/dotnet-ios/dotnet" publish Player.csproj "${flags[@]}" "-p:RestoreLockedMode=$locked" --artifacts-path "$work/out")
[ "$locked" = true ] || cp "$app/$lock" "$here/$lock"
bin="$work/out/bin/Player/release_ios-arm64"; obj="$work/out/obj/Player/release_ios-arm64"; player="$out/player"; mkdir "$player"
packs="${NUGET_PACKAGES:-$HOME/.nuget/packages}/microsoft.netcore.app.runtime.nativeaot.ios-arm64"
runtime="$(ls -d "$packs/$(python3 -I -c 'import json,sys; print(next(d["Microsoft.DotNet.ILCompiler"]["resolved"] for d in json.load(open(sys.argv[1]))["dependencies"].values() if "Microsoft.DotNet.ILCompiler" in d))' "$here/$lock")"/runtimes/ios-arm64/native)"
ios="$(ls -d "$root"/.tools/dotnet-ios/packs/Microsoft.iOS.Runtime.ios-arm64.net10.0_26.2/*/runtimes/ios-arm64/native 2>/dev/null | tail -1)"
cp "$obj/native/Player.o" "$obj/nativelibraries/main.arm64.o" "$obj/nativelibraries/registrar.o" "$bin/libbootstrapperdll.o" "$player/"
for name in libRuntime.WorkstationGC libSystem.IO.Compression.Native libSystem.Native libSystem.Net.Security.Native libSystem.Security.Cryptography.Native.Apple \
  libaotminipal libbrotlicommon libbrotlidec libbrotlienc libeventpipe-disabled libstandalonegc-disabled libstdc++compat; do cp "$runtime/$name.a" "$player/"; done
xamarin="$(find "$root/.tools/dotnet-ios/packs" -path '*ios-arm64*' -name libxamarin-dotnet-nativeaot.a | head -1)"; cp "$xamarin" "$player/"
cp "$obj/mtouch-symbols.list" "$player/symbols.list"; cp "$obj/runtimeconfig.bin" "$player/"
xcrun strip -S -x "$player/Player.o"; xcrun strip -S "$player"/{main.arm64,registrar,libbootstrapperdll}.o
cp -R "$app/MoltenVK.xcframework/ios-arm64/MoltenVK.framework" "$out/"
mkdir "$out/tool"
# The game brings Node, shaderc, the Mac's MoltenVK and the page's scripts from its own SDK.
(cd "$work/tool" && find . -maxdepth 1 -type f \( -name '*.dll' -o -name '*.runtimeconfig.json' -o -name JsGameTool.deps.json \) -exec cp {} "$out/tool/" \;)
cp src/Engine.Js/bundle/bundle.mjs "$out/"; cp "$(find "$work/tool/js" -path '*jsc/web.js' | head -1)" "$out/web.js"
# A game's C# plugins (plugins/<name>) become a library of their own on the owner's Mac: the compiler and the runtime for an iPhone, 37 MB as they come.
mkdir "$out/packages"; cache="${NUGET_PACKAGES:-$HOME/.nuget/packages}"; version="$(basename "$(dirname "$(dirname "$(dirname "$runtime")")")")"
for id in microsoft.dotnet.ilcompiler runtime.osx-arm64.microsoft.dotnet.ilcompiler microsoft.net.illink.tasks microsoft.netcore.app.runtime.nativeaot.ios-arm64; do
  cp "$cache/$id/$version/$id.$version.nupkg" "$out/packages/"
done
cp eng/ios/privacy/App.xcprivacy "$out/PrivacyInfo.xcprivacy"; cp "$here"/{Info.plist,ios.ps1} eng/binary-sdk/game-product.ps1 eng/mac/product/{build,bundle,release}.ps1 "$out/"
eng/ios/write-notices.sh "$out/THIRD-PARTY-NOTICES.txt" "three.js r174 - MIT=$root/third_party/three/r174/LICENSE" \
  "AMD FidelityFX Super Resolution 1, inside Engine.Rendering.WebGL2 - MIT=$root/third_party/amd-fidelityfx-fsr1-1.0.2/LICENSE.md" \
  "AMD FidelityFX Super Resolution 2, shader sources inside Engine.Rendering.WebGL2 - MIT=$root/third_party/amd-fidelityfx-fsr2-2.2.1/LICENSE.md" \
  "node-api-dotnet 0.9.47 - MIT=$root/eng/mac/core/NodeApi-LICENSE.txt"
# No folder of this Mac may leave it (the libraries of .NET name their own build machines).
if LC_ALL=C grep -rlaF -e "$HOME/" -e "$work/" -e "$root/" "$out"; then echo "IOS_PRIVATE_PATH: the files above name a folder of this Mac" >&2; exit 4; fi
printf '{"revision":"%s","changed":%s,"xcode":"%s","sdk":"%s"}\n' "$(git rev-parse HEAD)" "$([ -z "$(git status --porcelain -- src eng assets third_party js Directory.Build.props global.json | grep -v 'packages.osx-arm64.lock.json$')" ] && echo false || echo true)" \
  "$(xcodebuild -version | sed -n 's/^Xcode //p')" "$(xcrun --sdk iphoneos --show-sdk-version)" >"$out/parts.json"
du -sh "$out"/*; cat "$out/parts.json"
