#!/bin/bash
# Mac side of a three.js game for iPhone: one script of the page and its modules, its translated shaders, its files and the notices.
#   eng/ios/build-js-game-package.sh <new output folder> [--game <folder with index.html>] [--asset <file> ...] [--notice "<title>=<license file>" ...]
#                                    [--tool <project>] [--three <three.js folder>] [--frames <n>] [--check-frames <n>] [--query "?a=1" ... | --only-query "?a=1"]
# Shaders are collected by running the page: once for --frames (600, ten seconds of play), and once more for each --query. Each picture in
# which a scene has something new is drawn with everything that is in the scene, hidden or out of view too (--collect-scenes): a run has to
# reach every scene, not everything in it. Then each of these runs is played for --check-frames (1800; 0: not at all) as the game is, with the
# collected shaders only, and a material that is still missing stops this script (JS_SHADER_MISSING) instead of the app.
# Translated shaders are kept in artifacts/ios/shader-cache: the next package translates only new and changed ones.
# --tool: the Mac project of a game with C# of its own; it imports eng/ios/js-game-tool/JsGameTool.props.
# --only-query <query>: this one run instead, for a game that plays itself through everything.
# With --query the first one also is the scene the packed game is checked with.
# Without --game: the sample src/Samples.ThreeJs.Ios/game.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"; out="${1:?usage: $0 <new output folder> [--game <folder>] ...}"; shift
game=""; tool="eng/ios/js-game-tool/JsGameTool.csproj"; three="$root/third_party/three/r174"; frames=600; check=1800; assets=(); notices=(); queries=(""); once=0
while [ $# -gt 0 ]; do
  [ $# -ge 2 ] || { echo "$1 needs a value" >&2; exit 2; }
  case "$1" in
    --game) game="$(cd "$2" && pwd)" ;; --asset) assets+=("$2") ;; --notice) notices+=("$2") ;; --three) three="$(cd "$2" && pwd)" ;;
    --tool) tool="$(cd "$(dirname "$2")" && pwd)/$(basename "$2")" ;;
    --frames) frames="$2" ;; --check-frames) check="$2" ;; --query) queries+=("$2") ;; --only-query) queries=("$2" "$2"); once=1 ;; *) echo "unknown option: $1" >&2; exit 2 ;;
  esac; shift 2
done
if [ -z "$game" ]; then
  game="$root/src/Samples.ThreeJs.Ios/game"; fox="$root/assets/models/fox"; assets+=("$fox/Fox.glb")
  notices+=("Fox model by PixelMannen (CC0), rigging and animation by tomkranis, glTF conversion by @AsoboStudio and @scurest - CC BY 4.0=$fox/CC-BY-4.0.txt")
fi
[ -f "$game/index.html" ] || { echo "JS_GAME_HTML_MISSING: $game/index.html" >&2; exit 2; }
[ ! -e "$out" ] || { echo "OUTPUT_EXISTS: $out" >&2; exit 2; }
command -v node >/dev/null || { echo "NODE_MISSING: Node 24 or newer packs the modules" >&2; exit 3; }
mkdir -p "$out/shaders"; out="$(cd "$out" && pwd)"; cd "$root"
export DOTNET_ROOT="$root/.tools/dotnet" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
eng/ios/compile-shaders.sh "$out/shaders" & shaders=$!
"$DOTNET_ROOT/dotnet" build "$tool" -c Release -o "$out/run" -v q -nologo -nr:false
wait $shaders; rm "$out"/shaders/{hdr.frag,effects.comp}.spv*
"$out/run/JsGameTool" cook-material "$root" "$out/shaders/material-default"
# The page as a Mac game runs it.
mkdir -p "$out/run/node_modules"; cp -R "$three" "$out/run/node_modules/three"; cp -R "$game" "$out/run/src"; cp -R "$out/shaders" "$out/run/shaders"
for asset in "${assets[@]+"${assets[@]}"}"; do cp "$asset" "$out/run/src/"; done
# GPU kernels in TypeScript (src/**/*.compute.ts), as the SDK's build does it.
if [ -n "$(find "$out/run/src" -name '*.compute.ts' -print -quit)" ]; then
  mkdir "$out/compute"; cp tools/compute/*.mjs third_party/typescript-5.7.3/typescript.js "$out/compute/"
  SOURCE="$out/run/src" TOOL="$out/compute/run.mjs" node --input-type=module -e '
    const {SOURCE: source, TOOL} = process.env; globalThis.__toolInput = JSON.stringify({source, target: source}); await import(TOOL);
    const r = JSON.parse(globalThis.__toolOutput); for (const f in r.kernels) console.log("JS_COMPUTE src/" + f + ": " + r.kernels[f].join(", ")); for (const e of r.errors) console.error(e); process.exit(r.errors.length ? 4 : 0);'
fi
# npm packages: what the page imports from the node_modules beside the --game folder, as a browser would load it.
if [ -d "$game/../node_modules" ]; then
  node tools/packages/run.mjs "$out/run/src" "$game/../node_modules" "$out/run/node_modules" || { echo "JS_PACKAGES_FAILED: see above" >&2; exit 4; }
fi
packed="$out/game"; mkdir -p "$packed/js/engine/jsc"
node --experimental-import-meta-resolve src/Engine.Js/bundle/bundle.mjs --root "$out/run" --html src/index.html --out "$packed/page.bundle.js"
for query in "${queries[@]:$once}"; do
  "$out/run/JsGameTool" --capture "$out/shaders-run.png" --frames "$frames" ${query:+--query "$query"} --js-bundle "$packed/page.bundle.js" --shader-package-out "$packed/shaders.pkg" --collect-scenes --shader-cache "$root/artifacts/ios/shader-cache" >"$out/shaders-run.log" 2>&1 \
    || { tail -20 "$out/shaders-run.log" >&2; exit 4; }
  grep -E 'JS_GAME_(COLLECT_SCENES|SHADER_PACKAGE|SHADER_CACHE)' "$out/shaders-run.log"
done
if [ "$check" -gt 0 ]; then
  missing=0
  for query in "${queries[@]:$once}"; do
    "$out/run/JsGameTool" --self-test --frames "$check" ${query:+--query "$query"} --js-bundle "$packed/page.bundle.js" --shader-package "$packed/shaders.pkg" >"$out/shaders-check.log" 2>&1 && continue
    if grep -q WEBGL2_SHADER_NOT_PACKAGED "$out/shaders-check.log"; then missing=1; echo "JS_SHADER_MISSING in ${query:-the page without a query}:" >&2; grep -oE 'WEBGL2_SHADER_NOT_PACKAGED .* is not in' "$out/shaders-check.log" | sort -u >&2
    else tail -20 "$out/shaders-check.log" >&2; exit 4; fi
  done
  [ $missing = 0 ] || { echo "Reach the scene that adds these materials: a --query for it, or more --frames" >&2; exit 4; }
  echo "JS_SHADERS_COMPLETE $((${#queries[@]} - once)) runs, $check frames each"
fi
# Without the cook's own records: nothing reads them, and they name folders of this Mac.
cp -R "$out/shaders" "$packed/shaders"; find "$packed/shaders" \( -name '*.source-map.json' -o -name '*.compiler.log' \) -delete; cp "$out/run/js/engine/jsc/web.js" "$packed/js/engine/jsc/"
# The page's files without its scripts, which are in page.bundle.js.
(cd "$out/run" && find src -type f ! -name '*.js' ! -name '*.mjs' ! -name '*.ts' ! -name '*.map' ! -name '.*' | cpio -pdm --quiet "$packed")
eng/ios/write-notices.sh "$out/THIRD-PARTY-NOTICES.txt" "three.js (the game's version) - MIT=$three/LICENSE" "AMD FidelityFX Super Resolution 1, inside Engine.Rendering.WebGL2 - MIT=$root/third_party/amd-fidelityfx-fsr1-1.0.2/LICENSE.md" "AMD FidelityFX Super Resolution 2, shader sources inside Engine.Rendering.WebGL2 - MIT=$root/third_party/amd-fidelityfx-fsr2-2.2.1/LICENSE.md" "node-api-dotnet 0.9.47 - MIT=$root/eng/ios/licenses/node-api-dotnet-LICENSE.txt" "${notices[@]+"${notices[@]}"}"
"$out/run/JsGameTool" screen "$packed" "$out/check" 1280x720 120 "${queries[1]:-}" | tee "$out/check.log" | grep -E 'ok  |FAIL|WEBGL2_|JS_|TOUCH|script|error' ; grep -q 'JS_SCREEN PASS' "$out/check.log"
# The graphics pipelines the check used: the app makes them on several threads while the page loads (after each update a phone compiles them anew).
# The other scenes come after them: only the first one is what the app begins with.
awk 1 "$out/check/pipelines.txt" >"$out/pipelines.txt"; grep JS_PIPELINES "$out/check.log"
for query in "${queries[@]:$once}"; do
  [ "$query" != "${queries[1]:-}" ] || continue
  "$out/run/JsGameTool" screen "$packed" "$out/check-more" 1280x720 120 "$query" >"$out/check-more.log" 2>&1 || true
  # A scene that only takes a moment may fail the checks of fingers and sound; its pipelines count all the same.
  [ -f "$out/check-more/pipelines.txt" ] || { tail -20 "$out/check-more.log" >&2; exit 4; }
  tail -n +2 "$out/check-more/pipelines.txt" | awk 1 >>"$out/pipelines.txt"; rm "$out/check-more/pipelines.txt"
done
awk '!seen[$0]++' "$out/pipelines.txt" >"$packed/pipelines.txt"; echo "JS_PIPELINES_ALL $(($(wc -l <"$packed/pipelines.txt") - 1))"
echo "JS_GAME_PACKAGE $(du -sh "$packed" | cut -f1) $packed"
