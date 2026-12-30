#!/usr/bin/env bash
# Run on Linux x64 with JDK 21 and the Android SDK/NDK already installed.
# The game-independent engine uses Node-API via dlopen. No Node CLI or NDK in the author pack.
set -euo pipefail
cd "$(dirname "$0")/../.."
out=$1
checks=$2
diagnostics=${3:-false}
[[ $diagnostics == true || $diagnostics == false ]]
mkdir -p "$out/notices" "$checks"
export JAVA_HOME=$JAVA_HOME_21_X64
ndk=$ANDROID_HOME/ndk/30.0.16248370
toolchain=$ndk/toolchains/llvm/prebuilt/linux-x86_64
export PATH="$toolchain/bin:$JAVA_HOME/bin:$PATH"
test -x "$toolchain/bin/aarch64-linux-android33-clang"
test "$(dotnet --version)" = 10.0.403
cat "$ndk/source.properties"
bash eng/android/platform/build-dex.sh "$out" "$diagnostics"
test -s "$out/classes.dex"
test -s "$out/AndroidManifest.xml"
work=$(mktemp -d)
flags=()
if [[ $diagnostics == true ]]; then flags+=(-DENGINE_ANDROID_DIAGNOSTICS); fi
aarch64-linux-android33-clang "${flags[@]}" -Os -Wall -Werror -fvisibility=hidden -fPIC \
    -fstack-protector-strong -c eng/android/platform/bridge.c -o "$work/bridge.o"
# Each project restores into its own intermediate directory (host.targets).
# Seed it from the reviewed Linux lock set, separate from Windows and Apple targets.
for file in eng/android/locks/*.lock.json; do
    project=$(basename "$file" .lock.json)
    mkdir -p "$work/obj/obj/$project"
    cp "$file" "$work/obj/obj/$project/packages.android-arm64.lock.json"
done
dotnet publish src/Engine.Js.Android/Engine.Js.Android.csproj -c Release \
    --source https://api.nuget.org/v3/index.json --artifacts-path "$work/obj" -o "$work/public" \
    -p:CustomAfterDirectoryBuildTargets="$PWD/eng/android/host.targets" \
    -p:RestoreLockedMode=true -p:EngineAndroid=true -p:EngineAndroidDiagnostics="$diagnostics" -p:AndroidBridge="$work/bridge.o" -p:RuntimeIdentifier=linux-bionic-arm64 \
    -p:PublishAotUsingRuntimePack=true \
    -p:PathMap="$PWD=/_/" -p:ContinuousIntegrationBuild=true -p:StripSymbols=true \
    -p:IlcGenerateMapFile=true
cp "$work/public/libengine.so" "$out/"
if [[ $diagnostics == true ]]; then
    mkdir -p "$out/diagnostics"
    cp eng/android/checks/{intl.mjs,required-node-symbols.txt} "$out/diagnostics/"
fi
if [[ -s "$work/public/libengine.so.dbg" ]]; then cp "$work/public/libengine.so.dbg" "$checks/"; fi
lib="$out/libengine.so"
llvm-readelf -hldnW "$lib" | tee "$checks/engine.elf"
llvm-nm -D --defined-only -j "$lib" > "$checks/exports.txt"
llvm-nm -D --undefined-only "$lib" > "$checks/imports.txt"
grep -q 'Machine:.*AArch64' "$checks/engine.elf"
grep -q 'SONAME.*\[libengine.so\]' "$checks/engine.elf"
grep -q 'Build ID:' "$checks/engine.elf"
grep -Eq '^Java_org_llmgameengine_android_GameActivity_dispatch(@|$)' "$checks/exports.txt"
awk '$1=="LOAD"{n++; if($NF !~ /^0x(4000|8000|10000)$/) exit 1} END {if(!n) exit 1}' "$checks/engine.elf"
if grep NEEDED "$checks/engine.elf" | grep -Ev '\[lib(android|aaudio|c|dl|log|m|z|vulkan)\.so\]'; then exit 1; fi
for lib in libc.so libdl.so liblog.so libm.so libz.so libandroid.so libaaudio.so libvulkan.so; do
    llvm-nm -D --defined-only -j "$toolchain/sysroot/usr/lib/aarch64-linux-android/33/$lib" \
        | sed "s/^/$lib /" >> "$checks/system-api33.txt"
done
for file in "$work"/obj/obj/*/packages.android-arm64.lock.json; do
    project=$(basename "$(dirname "$file")")
    cmp "$file" "eng/android/locks/$project.lock.json"
    cp "$file" "$checks/$project.lock.json"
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
node eng/android/host-inputs.cjs --record "$out"
cd "$out"
for f in notices/*.txt; do test -s "$f"; done
sha256sum host-inputs.json classes.dex AndroidManifest.xml libengine.so notices/*.txt > SHA256SUMS
if [[ $diagnostics == true ]]; then sha256sum diagnostics/* >> SHA256SUMS; fi
