# J15 phase 2 (after the main pass): engine C-50000 (shorter), WebGL call counts (Chrome), per-call cost probe (both),
# the N sweep 2k/5k/20k (both, uncapped), and the JS game product --stats (the real entry) for A.
. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/js-j9b/scripts/env.sh
M=C:/Users/tiger/UnityProj/games/j15-plain/measure; O=C:/Users/tiger/UnityProj/games/j15-plain/out
P=$(ls -d C:/Users/tiger/UnityProj/games/.build/J15Plain/CoreCLR-*[0-9a-f] | tail -1); cp C:/Users/tiger/UnityProj/games/j15-plain/src/* $P/src/
export J15_HTML=$P/src/index.html
mkdir -p $O/c50 $O/count $O/glcost $O/sweep $O/product
pwsh -NoProfile -File $M/power.ps1 -Out $O/c50/power.txt -Label "engine C-50000 short"
$GPU $S page-stats $J15_HTML $O/c50/engine-C-50000.json --immediate --query "?stats=1&scene=C&n=50000&warm=10&frames=40" > $O/c50/engine.log 2>&1; echo "c50 $?"
for s in A B C D; do $GPU node $M/chrome.cjs $O/count/chrome-$s-10000.json "?stats=1&scene=$s&n=10000&warm=30&frames=60&count=1"; done
for side in engine chrome; do
  pwsh -NoProfile -File $M/power.ps1 -Out $O/glcost/power.txt -Label "$side glcost"
  q="?stats=1&scene=A&n=10000&warm=30&frames=60&probe=glcost"
  if [ $side = engine ]; then $GPU $S page-stats $J15_HTML $O/glcost/engine.json --immediate --query "$q" > $O/glcost/engine.log 2>&1; echo "glcost engine $?"
  else $GPU node $M/chrome.cjs $O/glcost/chrome.json "$q"; fi
done
for n in 2000 5000 20000; do for s in A B C D; do bash $M/run.sh $O/sweep $s $n; done; done
for n in 1000 10000; do
  pwsh -NoProfile -File $M/power.ps1 -Out $O/product/power.txt -Label "product A-$n"
  $GPU $P/J15Plain.exe --stats $O/product/A-$n.json --seconds 10 --query "?scene=A&n=$n" > $O/product/A-$n.log 2>&1; echo "product A-$n $?"
done
echo PHASE2-DONE
