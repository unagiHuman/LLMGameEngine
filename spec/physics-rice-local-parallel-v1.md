# 球形米の局所更新・探索並列の試験契約

2026-10-13。基準はb528705、明示SphereAdaptive／Sphere／W09、Q16／64Hz。局所Coverage receiptと独立Current predicate分担を別candidateで検証する。結果は[進捗](../plans/physics-rice-local-parallel-progress.md)、両candidateは通常採用見送り、[patch](../prototypes/physics-rice-local-parallel-candidates/README.md)として保存する。

## 共通の保持条件

- 数値式の丸め、checked例外・canonical mutation順、候補／solve順、warm、保存形式、公開29統計・Adaptive42／Coverage17／Geometry7と品質0.25mm／最大32repairを維持する。
- 同process独立ALCの二W09でwarm32→元bytes再Load→measured32。保存全byte／統計／独立品質、公開work全field、各自Replay32／Load16を検査する。private実処理counterと正式public workを区別する。
- runtime・GC・affinity・dtを維持、workerは候補ごと1／2／4。Step時計外のLoad・oracle等と時計内の自然GCを分ける。phaseは加算しない。

## 局所Coverage receipt

位置／origin／dtが同じ成功post-solve区間だけを有効寿命にする。全velocity成分±floor(Int64Max/Count)で旧checked prefix sumを保証し、dirty Body差分をInt128で合計する。commonが同じ場合はdirty box／pendingだけ再計算、異なる場合は全Bodyへ戻す。失敗前にreceiptを失効、成功完了時だけ再発行する。実速度の相殺はsnapshot比較で判定する。

成功normal／tangent書込直後のhookでdirtyを記録する。gravity／restore／advance／Begin／dt／単独pending／直接caller／拒否／終了を跨がない。既Coverage→Current／Future共有と公開logical workを維持する。追加payloadは28×Count＋8×ceil(Count/64)。同dt局所分岐のpartial product overflow・common変更でuntouched pending実変化・実Step拒否／外部retryを確認する。内部subdivision retryの専用注入とは区別する。

## 独立Current predicate

合法frontierの不変candidate位置・速度／dt／allowanceをworkerが読み、delta／axis／平方／FutureImpact又は例外を独立resultへ書く。全lane完了後、ownerが旧dense／queue順でallowance・proof／counter／Find／warm／Append／SetActiveと最初のchecked例外を反映する。Velocity solveへworkerのauthority書込を入れない。

閾値1,024、2／4粗callback。poolはcaller所有で全Loadへ設定、逐次worldで共有し全validation後にDisposeする。buffer／graphはworld寿命のderived stateでSnapshotへ入れない。v1 cell48bytes／3MiB、v2 cell16bytes／1MiB。v2のdelta再算出はworker成功済み同入力、axisNearの平方は3×25971²<2^31なのでAppendまで遅延しても新overflowを作らない。setupの時計外移設は費用削減と区別して別計測する。

内部mappingを壊した人工入力のfirst-exception型／prefix同一性は認定しない。未消費failureは次dispatch又はworld回収まで残る。private設定の試作であり、SphereAdaptiveの正式公開Jobs API／保存設定の追加とは扱わない。

## 計測のscope

wall timeが15.625ms予算の基準。caller CPU／allocationはworkerを含まない。Linux x64 ID2のprocess CPUは全threadと背景・近接clockを含み、process allocationもworkerとSample等近接bookkeepingを含む。cgroup CPU診断は全比較・検証を囲み、Step排他的CPUの証明には使わない。

短窓のhost／JIT変動を保持し、同DLL対照・各source・製品・入力・harness hashを結ぶ。旧日時・異なるsourceの結果を最終値へ付け替えず、利益を確認できなければ通常採用を見送る。Windows／GPU／NativeAOT／他CPU／50Hz変更／長期64Hzはこの確認から認証しない。
