#!/bin/bash
# build.sh [--check]: the page, in artifacts/mac/meat-web/game/page. --check only asks the C# compiler, --page only lays out the page again.
# Nothing is fetched: the tools and packages lie in .tools (see plans/wild-cooking-meat-volume-progress.md). Only the last compiler runs in the small Linux machine "wasm".
set -euo pipefail
cd "$(dirname "$0")"; web=$PWD; root=$(cd ../../.. && pwd -P)
export WASM_TOOLS=$root/.tools WebOut=${WEB_OUT:-$root/artifacts/mac/meat-web/game}
export DOTNET_ROOT=$WASM_TOOLS/dotnet EMSDK=$WASM_TOOLS/emsdk LIMA_HOME=$WASM_TOOLS/lima
own=$WebOut/local; mkdir -p "$own/home" "$own/tmp" "$own/packages" "$own/em" "$WebOut/page"
[ -e "$own/em/sysroot" ] || cp -R "$EMSDK/upstream/emscripten/cache/." "$own/em/" 2>/dev/null || true
export DOTNET_CLI_UI_LANGUAGE=en DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true MSBuildEnableWorkloadResolver=false
export DOTNET_CLI_HOME=$own/home NUGET_PACKAGES=$own/packages NUGET_HTTP_CACHE_PATH=$own/nuget TMPDIR=$own/tmp EM_CACHE=$own/em PYTHONDONTWRITEBYTECODE=1
export PATH=$EMSDK/upstream/emscripten:$DOTNET_ROOT:$PATH
common=(-p:Configuration=Release -p:RuntimeIdentifier=browser-wasm -p:NETCoreSdkPortableRuntimeIdentifier=linux-arm64 "-p:IlcLauncher=$web/ilc.sh" "-p:WasmOptimizationSetting=-O3 -msimd128" -p:EmccExtraArgs=-msimd128)
run() { local name=$1; shift; dotnet "$@" > "$WebOut/$name.log" 2>&1 || { grep -E "error|rror:" "$WebOut/$name.log" | sort -u | cut -c1-400 | head -80; exit 1; }; echo "$name ok"; }
if [ "${1:-}" != --page ]; then
run restore restore Meat.csproj --disable-build-servers "${common[@]}"
run compile msbuild Meat.csproj -t:Build,WriteIlcRspFileForCompilation -p:BenchPreflight=true -m:1 -nr:false "${common[@]}"
[ "${1:-}" != --check ] || exit 0
export EMSDK_NODE=$(ls "$EMSDK"/node/*/bin/node | tail -1) EMSDK_PYTHON=$(ls "$EMSDK"/python/*/bin/python3 | tail -1)
lima=$WASM_TOOLS/lima-2.3.2/bin/limactl; started=
[ "$("$lima" list --format '{{.Status}}' wasm)" = Running ] || { "$lima" start --tty=false wasm > "$WebOut/linux.log" 2>&1; started=1; }
trap '[ -z "$started" ] || "$lima" stop wasm >> "$WebOut/linux.log" 2>&1' EXIT
rm -f "$WebOut"/bin/Release/net10.0/browser-wasm/native/Meat.* # the linker does not look whether imports.js changed
run publish publish Meat.csproj --no-restore -c Release --disable-build-servers -o "$WebOut/site" "${common[@]}"
fi
page=$WebOut/page; rm -f "$page"/*.js; cp "$WebOut/site/Meat.js" "$WebOut/site/Meat.wasm" draw.js ring.js sound.js store.js album.js "$WebOut"/light/*.bin "$page/"
sizes=$(cd "$page" && for f in Meat.wasm night.bin room.bin table.bin; do printf '"%s":%s,' $f $(stat -f %z $f); done)
sed "s|/\*sizes\*/{}/\*\*/|{${sizes%,}}|" page.html > "$page/index.html"
rm -f "$WebOut/meat-web.zip"; (cd "$page" && zip -q -9 "$WebOut/meat-web.zip" index.html *.js Meat.wasm *.bin)  # itch.io wants index.html at the top
ls -l "$page" "$WebOut/meat-web.zip"
