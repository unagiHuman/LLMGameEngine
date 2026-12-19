# J15: one measurement pair, engine then Chrome (alternating), each under the GPU lock, with a power line before each.
#   bash run.sh <outDir> <scene> <n> [extra query, e.g. &count=1] [capped]
. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/js-j9b/scripts/env.sh
M=C:/Users/tiger/UnityProj/games/j15-plain/measure
export J15_HTML=$(ls -d C:/Users/tiger/UnityProj/games/.build/J15Plain/CoreCLR-*[0-9a-f] | tail -1)/src/index.html
out=$1; scene=$2; n=$3; extra=$4; capped=$5; mkdir -p $out
q="?stats=1&scene=$scene&n=$n$extra"; tag=$scene-$n$(case "$extra" in *count=1*) echo -count;; esac)$( [ -n "$capped" ] && echo -fifo )
pwsh -NoProfile -File $M/power.ps1 -Out $out/power.txt -Label "engine $tag"
$GPU $S page-stats $J15_HTML $out/engine-$tag.json $( [ -z "$capped" ] && echo --immediate ) --query "$q" > $out/engine-$tag.log 2>&1
echo "engine $tag exit $? $(python -c "
import json,sys
try:
  d=json.load(open('$out/engine-$tag.json'));s=d['pageFrameStats']['ms'];e=d['engineMs']
  print('frame',s['frame']['median'],'interval',s['interval']['median'],'logic',s['logic']['median'],'render',s['render']['median'],'record',e['record (WebGL2 commands -> Vulkan)']['median'] if isinstance(e['record (WebGL2 commands -> Vulkan)'],dict) else e['record (WebGL2 commands -> Vulkan)'],'gpu',d['engineGpu']['gpuMeanMs'])
except Exception as x: print('?',x)
" 2>&1 | tr -d '\r')"
pwsh -NoProfile -File $M/power.ps1 -Out $out/power.txt -Label "chrome $tag"
$GPU node $M/chrome.cjs $out/chrome-$tag.json "$q" $capped
