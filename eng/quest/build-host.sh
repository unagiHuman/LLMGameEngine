#!/usr/bin/env bash
# Linux x64. The build contains engine code only. DEX, assets and signing stay on the author PC.
set -euo pipefail
cd "$(dirname "$0")/../.."
out=${1:?runtime output}
mkdir -p "$out/notices"
work=$(mktemp -d)
ndk="$ANDROID_HOME/ndk/30.0.16248370"
export PATH="$ndk/toolchains/llvm/prebuilt/linux-x86_64/bin:$PATH"
test -x "$ndk/toolchains/llvm/prebuilt/linux-x86_64/bin/aarch64-linux-android33-clang"
test "$(dotnet --version)" = "10.0.403"
for part in eng/android/platform/bridge.c eng/quest/quest.c; do
    aarch64-linux-android33-clang -Os -Wall -Werror -fvisibility=hidden -fPIC -fstack-protector-strong \
      -c "$part" -o "$work/$(basename "$part" .c).o"
done
dotnet publish src/Engine.Js.Quest.Android/Engine.Js.Quest.Android.csproj -c Release \
  --source https://api.nuget.org/v3/index.json --artifacts-path "$work/obj" -o "$work/public" \
  -p:CustomAfterDirectoryBuildTargets="$PWD/eng/quest/host.targets" \
  -p:EngineAndroid=true -p:AndroidBridge="$work/bridge.o" -p:QuestBridge="$work/quest.o" \
  -p:RuntimeIdentifier=linux-bionic-arm64 -p:PublishAotUsingRuntimePack=true \
  -p:PathMap="$PWD=/_/" -p:ContinuousIntegrationBuild=true -p:StripSymbols=true
lib="$out/libengine.so"
cp "$work/public/libengine.so" "$lib"
llvm-readelf -hldnW "$lib" | tee "$out/engine.elf"
llvm-nm -D --defined-only -j "$lib" > "$out/exports.txt"
grep -q 'Machine:.*AArch64' "$out/engine.elf"
grep -q 'SONAME.*\[libengine.so\]' "$out/engine.elf"
for entry in runQuest lifecycle; do
    grep -Eq "^Java_org_llmgameengine_android_GameActivity_$entry(@|$)" "$out/exports.txt"
done
awk '$1=="LOAD"{n++; if($NF !~ /^0x(4000|8000|10000)$/) exit 1} END {if(!n) exit 1}' "$out/engine.elf"
if grep NEEDED "$out/engine.elf" | grep -Ev '\[lib(android|aaudio|c|dl|log|m|z|vulkan)\.so\]'; then exit 1; fi
git rev-parse HEAD > "$out/revision"
mkdir -p "$out/locks"
for file in "$work"/obj/obj/*/packages.android-arm64.lock.json; do
    cp "$file" "$out/locks/$(basename "$(dirname "$file")").lock.json"
done
notices=$out/notices
runtime=$NUGET_PACKAGES/microsoft.netcore.app.runtime.nativeaot.linux-bionic-arm64/10.0.14
cp LICENSE "$notices/engine.txt"
cp src/Engine.Rendering/Fonts/OFL.txt "$notices/lato.txt"
cp src/Engine.Rendering/Ltc/THREE-LICENSE.txt "$notices/three-ltc.txt"
cp third_party/three/r174/LICENSE "$notices/three-r174.txt"
for dep in silk.net-2.23.0 amd-fidelityfx-fsr1-1.0.2 amd-fidelityfx-fsr2-2.2.1 nvidia-image-scaling-1.0.3; do
    cp "third_party/$dep/LICENSE.md" "$notices/$dep.txt"
done
for dep in microsoft.dotnet.platformabstractions-3.1.6 microsoft.extensions.dependencymodel-9.0.9; do
    cat "third_party/$dep/LICENSE.TXT" "third_party/$dep/THIRD-PARTY-NOTICES.TXT" > "$notices/$dep.txt"
done
cp "$runtime/LICENSE.TXT" "$notices/dotnet.txt"
cp "$runtime/THIRD-PARTY-NOTICES.TXT" "$notices/dotnet-third-party.txt"
# The NuGet carries an MIT expression only. Reuse the same pinned license as the Mac SDK.
cp eng/mac/core/NodeApi-LICENSE.txt "$notices/node-api-net.txt"
cd "$out"
sha256sum revision engine.elf exports.txt libengine.so locks/*.json notices/*.txt > SHA256SUMS
