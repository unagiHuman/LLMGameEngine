# J15 phase 5: 60 fps checks one step below the misses of phase 3 (vsync on: engine product 1920x1080, Chrome capped).
. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/js-j9b/scripts/env.sh
M=C:/Users/tiger/UnityProj/games/j15-plain/measure; O=C:/Users/tiger/UnityProj/games/j15-plain/out
P=$(ls -d C:/Users/tiger/UnityProj/games/.build/J15Plain/CoreCLR-*[0-9a-f] | tail -1)
export J15_HTML=$P/src/index.html
for c in "A 5000" "D 5000"; do set -- $c
  pwsh -NoProfile -File $M/power.ps1 -Out $O/fps/power.txt -Label "product $1-$2"
  $GPU $P/J15Plain.exe --stats $O/fps/engine-$1-$2.json --seconds 10 --size 1920x1080 --query "?scene=$1&n=$2" > $O/fps/engine-$1-$2.log 2>&1; echo "fps engine $1-$2 $?"; done
for c in "A 10000" "B 8000" "C 5000"; do set -- $c
  pwsh -NoProfile -File $M/power.ps1 -Out $O/fps/power.txt -Label "chrome capped $1-$2"
  $GPU node $M/chrome.cjs $O/fps/chrome-$1-$2.json "?stats=1&scene=$1&n=$2&frames=600" capped; done
echo PHASE5-DONE
