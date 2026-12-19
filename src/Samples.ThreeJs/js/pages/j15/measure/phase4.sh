# J15 phase 4: probe=nogl and a normal run, A 10k and B 10k, both sides (uncapped).
. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/js-j9b/scripts/env.sh
M=C:/Users/tiger/UnityProj/games/j15-plain/measure; O=C:/Users/tiger/UnityProj/games/j15-plain/out
P=$(ls -d C:/Users/tiger/UnityProj/games/.build/J15Plain/CoreCLR-*[0-9a-f] | tail -1); cp C:/Users/tiger/UnityProj/games/j15-plain/src/* $P/src/
export J15_HTML=$P/src/index.html
for s in A B; do bash $M/run.sh $O/nogl $s 10000 "&probe=nogl"; done
for s in A B; do bash $M/run.sh $O/normal2 $s 10000; done
echo PHASE4-DONE
