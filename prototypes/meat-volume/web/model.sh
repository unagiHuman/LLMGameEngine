#!/bin/bash
# model.sh [--keep] [--serve port]: the deer in the model viewer of the engine, in artifacts/mac/meat-web/model.
# --keep first saves the deer built last as the one to compare with. --serve shows the page on this computer until Ctrl+C.
set -euo pipefail
cd "$(dirname "$0")"; web=$PWD; root=$(cd ../../.. && pwd -P); out=${MODEL_OUT:-$root/artifacts/mac/meat-web/model}; light=${LIGHT:-$root/artifacts/mac/meat-web/game/light}
engine=e124ea03 # the viewer belongs to the engine; take it from the version that Meat uses
keep= port=
while [ $# -gt 0 ]; do case $1 in --keep) keep=1;; --serve) port=$2; shift;; *) echo "unknown: $1" >&2; exit 1;; esac; shift; done
mkdir -p "$out/model" "$out/view" "$out/src"
if [ -n "$keep" ]; then cp "$out/view/deer.js" "$out/view/before.js"; fi
node_modules/.bin/tsc -p tsconfig.model.json --noEmit false --outFile "$out/deer.part.js"
{ echo "import * as THREE from 'three';"; cat "$out/deer.part.js" model-entry.js; } > "$out/view/deer.js"; rm "$out/deer.part.js"
[ -f "$out/view/before.js" ] || cp "$out/view/deer.js" "$out/view/before.js"
cp "$light/night.bin" "$light/table.bin" ../Assets/venison-longitudinal.rgba ../Assets/venison-cross-section.rgba "$out/view/"
for f in viewer model panel; do git -C "$root" show "$engine:tools/model-viewer/$f.js" > "$out/model/$f.js"; done
# the hint of the panel names the command of the Windows engine; here the address holds the shot
node -e 'const fs=require("fs"),f=process.argv[1],s=fs.readFileSync(f,"utf8"),hint=/help\.textContent=.engine model .*$/m;if(!hint.test(s))throw Error("the panel changed");fs.writeFileSync(f,s.replace(hint,"help.textContent=\"撮影条件をこのページのアドレスに保存しました。同じアドレスを開くと同じ姿になります\""))' "$out/model/panel.js"
cp model-settings.js "$out/model/settings.js"
cp node_modules/three/build/three.{core,module}.js "$out/"; cp node_modules/three/LICENSE "$out/three-LICENSE.txt"
cp model.html "$out/index.html"
echo "$out"
[ -z "$port" ] || exec python3 -m http.server "$port" --bind 127.0.0.1 --directory "$out"
