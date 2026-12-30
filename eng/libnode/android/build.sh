#!/usr/bin/env bash
# Linux x86_64 -> Android API 33 arm64. Use a clean scratch directory.
set -euo pipefail
work=$1
dist=$2
logs=$3
dir=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$dist" "$logs"
mkdir "$work"
cd "$work"
src=$(jq -r .source.archive "$dir/../libnode.json")
curl --fail --location --retry 4 "$src" -o source.tar.gz
echo '19f035360123308b470a1f635390531b1147ada646bc5eb7e2652971b4cde071  source.tar.gz' | sha256sum -c -
tar xzf source.tar.gz --strip-components=1
cp LICENSE "$dist/LICENSE.v8-jsi.txt"
cd deps/nodejs
cp LICENSE "$dist/LICENSE.node.txt"

# Only use a preinstalled NDK. Prefer r28c.
ndk="$ANDROID_HOME/ndk/28.2.13676358"
if [[ ! -d $ndk ]]; then
  ndk=$(find "$ANDROID_HOME/ndk" -maxdepth 1 -type d -regextype posix-extended \
    -regex '.*/(28|29|30)\.[0-9.]*' | sort -V | tail -1)
fi
test -n "$ndk"
llvm=$ndk/toolchains/llvm/prebuilt/linux-x86_64
bin=$llvm/bin
cat "$ndk/source.properties" | tee "$dist/toolchain.txt"
"$bin/clang" --version | tee -a "$dist/toolchain.txt"
cat "$ndk/NOTICE" > "$dist/NOTICE.ndk.txt"
if [[ -f $llvm/NOTICE ]]; then cat "$llvm/NOTICE" >> "$dist/NOTICE.ndk.txt"; fi
for lib in libc.so libdl.so liblog.so libm.so libz.so libandroid.so; do
  "$bin/llvm-nm" -D --defined-only -j "$llvm/sysroot/usr/lib/aarch64-linux-android/33/$lib" \
    | sed "s/^/$lib /" >> "$dist/system-api33.txt"
done

export CC="$bin/aarch64-linux-android33-clang" CXX="$bin/aarch64-linux-android33-clang++"
export AR="$bin/llvm-ar" RANLIB="$bin/llvm-ranlib" NM="$bin/llvm-nm" READELF="$bin/llvm-readelf"
export CC_host=clang CXX_host=clang++ AR_host=ar NM_host=nm READELF_host=readelf
export GYP_CROSSCOMPILE=1 GYP_DEFINES="OS=android host_os=linux android_ndk_path=$ndk"
export CCACHE_BASEDIR=$work
export CCACHE_NOHASHDIR=1
export CCACHE_SLOPPINESS=include_file_ctime,include_file_mtime
"$CC_host" --version | tee -a "$dist/toolchain.txt"
python3 configure.py --dest-cpu=arm64 --dest-os=android --cross-compiling --shared --ninja \
  --without-node-snapshot --without-node-code-cache --without-npm --without-amaro \
  --without-ffi --without-sqlite --without-lief --without-inspector --without-intl \
  --disable-single-executable-application --openssl-no-asm \
  --experimental-enable-pointer-compression --v8-disable-temporal-support
cp config.gypi "$logs/"
python3 - <<'PY'
import ast
v = ast.literal_eval(open("config.gypi").read())["variables"]
for key, value in dict(host_arch="x64", target_arch="arm64", v8_enable_pointer_compression=1,
                       v8_enable_sandbox=0, v8_enable_lite_mode=0).items():
    print(key, v[key])
    assert v[key] == value
PY
cd out/Release
# Keep host generators cheap. Apply the Android linker options only to the target.
sed -i -E 's/^(cc|cxx|cc_host|cxx_host) = /\1 = ccache /; s@^(ld|ldxx) = (.*)$@\1 = \2 -static-libstdc++ -Wl,-z,defs,-z,max-page-size=16384,-z,common-page-size=16384@' build.ninja
find obj.host -name '*.ninja' -exec sed -i -E 's/-O[23]/-O0/g' {} +
find obj -name '*.ninja' -exec sed -i -E 's/-O3/-O2/g' {} +
cp build.ninja "$logs/"
head -25 build.ninja
ninja -t targets all | grep libnode | tail -15
trap 'ccache -s; df -h .' EXIT
ninja -j4 -k 6 libnode
so=$(find . -name libnode.so -type f -print -quit)
test -s "$so"
"$bin/llvm-strip" --strip-unneeded "$so" -o "$dist/libnode.so"
echo "unstripped $(stat -c %s "$so")" > "$dist/sizes.txt"
cd "$dist"
echo "stripped $(stat -c %s libnode.so)" >> sizes.txt
echo "gzip $(gzip -9nc libnode.so | wc -c)" >> sizes.txt
cat sizes.txt
sha256sum libnode.so | tee SHA256SUMS
"$READELF" -hldW libnode.so | tee elf.txt
"$NM" -D --defined-only -j libnode.so | sort > exports.txt
"$NM" -D --undefined-only libnode.so | sort > imports.txt
for symbol in node_embedding_platform_create node_embedding_runtime_create napi_create_external_arraybuffer napi_create_function; do
  grep -Fx "$symbol" exports.txt
done
grep -q 'Machine:.*AArch64' elf.txt
grep -q 'SONAME.*\[libnode.so\]' elf.txt
awk '$1 == "LOAD" { n++; if ($NF !~ /^0x(4000|8000|10000)$/) exit 1 } END { if (!n) exit 1 }' elf.txt
if grep 'NEEDED.*libc++_shared' elf.txt; then exit 1; fi
