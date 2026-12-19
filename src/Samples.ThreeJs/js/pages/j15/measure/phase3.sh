# J15 phase 3: CPU profiles (A 10k, both sides), and 60 fps checks at the estimated limits (vsync on: engine product, Chrome capped).
. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/js-j9b/scripts/env.sh
M=C:/Users/tiger/UnityProj/games/j15-plain/measure; O=C:/Users/tiger/UnityProj/games/j15-plain/out
P=$(ls -d C:/Users/tiger/UnityProj/games/.build/J15Plain/CoreCLR-*[0-9a-f] | tail -1); cp C:/Users/tiger/UnityProj/games/j15-plain/src/* $P/src/
export J15_HTML=$P/src/index.html
mkdir -p $O/profile $O/fps
pwsh -NoProfile -File $M/power.ps1 -Out $O/profile/power.txt -Label "engine profile A-10000"
$GPU $S page-stats $J15_HTML $O/profile/engine.json --immediate --query "?stats=1&scene=A&n=10000&frames=300&probe=profile&profout=$O/profile/engine.cpuprofile" > $O/profile/engine.log 2>&1; echo "profile engine $?"
pwsh -NoProfile -File $M/power.ps1 -Out $O/profile/power.txt -Label "chrome profile A-10000"
PROFILE=$O/profile/chrome.cpuprofile $GPU node $M/chrome.cjs $O/profile/chrome.json "?stats=1&scene=A&n=10000&frames=300"
for c in "A 6000 A 12000" "C 3000 C 6000" "B 5000 B 10000" "D 6000 D 12000"; do
  set -- $c
  pwsh -NoProfile -File $M/power.ps1 -Out $O/fps/power.txt -Label "product $1-$2"
  $GPU $P/J15Plain.exe --stats $O/fps/engine-$1-$2.json --seconds 10 --size 1920x1080 --query "?scene=$1&n=$2" > $O/fps/engine-$1-$2.log 2>&1; echo "fps engine $1-$2 $?"
  pwsh -NoProfile -File $M/power.ps1 -Out $O/fps/power.txt -Label "chrome capped $3-$4"
  $GPU node $M/chrome.cjs $O/fps/chrome-$3-$4.json "?stats=1&scene=$3&n=$4&frames=600" capped
done
echo PHASE3-DONE
