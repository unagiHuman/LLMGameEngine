# J15 main pass: 4 scenes x 3 sizes, engine and Chrome alternating, uncapped (Immediate / no vsync).
O=${1:-C:/Users/tiger/UnityProj/games/j15-plain/out/main}
for n in 1000 10000 50000; do for s in A B C D; do bash $(dirname $0)/run.sh $O $s $n; done; done
echo MAIN-DONE
