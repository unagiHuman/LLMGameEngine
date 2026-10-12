# 米の変更範囲最適化で通常採用しなかった候補

2026-10-12。[全試行と最終採用の進捗](../../plans/physics-rice-range-progress.md)。基準`819dc7f2b22be5bae25457faf49a8b890e3c7591`へ独立に適用するpatchを保存する。同時適用は意図せず、通常sourceには組み込まない。各patchは専用fixtureとCLIを含む。

| patch | 試した削減 | 対象phase平均ms 初回／二回目 旧→新 | 見送り理由 |
| --- | --- | --- | --- |
| [current-geometry.patch](current-geometry.patch) | Currentのaxis／距離平方／drift評価を同位置で共有 | CurrentDiscovery 4.965335→5.087307／4.235904→4.254365 | 評価量は減るが両窓の対象phaseが悪化し、scratchが1MiB増える |
| [tree-simd-v1.patch](tree-simd-v1.patch) | 訪問nodeをVector256へ詰めてsigned整数AABB判定 | CoverageTreeQuery 2.106128→2.379920／1.269145→1.491163 | 対象queryが両窓約13～18%悪化 |
| [tree-simd-v2.patch](tree-simd-v2.patch) | Build／実Refit時にnodeのVector256を準備し訪問時にload | CoverageTreeQuery 1.908328→1.631327／1.129844→1.278695 | 二窓の利益が一貫せず、node64→128bytes、1,000Bodyで127,936bytes増 |

managed Linux x64／SDK10.0.401／CoreCLR10.0.12／worker1、W09二窓の各warm32→元入力再Load→measured32で、全Save／29統計と既存公開work・品質、各自Replay32／Load16suffixは一致した。結果をSIMD一般の効果や全Stepの確定改善率へ広げない。全Step・p95・最大の悪化、失敗Build、traceと原本の条件は専用進捗へ残す。

current-geometryの測定製品は凍結v1。patchでは古いprivate CCD fixtureが直接trial-warm helperを呼ぶ際の新witness hookをAdaptive限定に修正している。測定v1のsource／DLL hashは変更しない。修正後patchはapply検査済みだが、このpatch製品の時間・CCD fixture結果をv1へ付け替えない。

適用先は新しい隔離checkoutとし、`git apply --check <absolute-patch>`を先に使う。`--solver adaptive --shape sphere --ticks 1`へ各々`--current-geometry-fixtures`または`--coverage-tree-simd-fixtures`と新規`--output`を渡す。AVX2非対応CPUと旧CCDはscalarへ戻る。数値をfloatへ変換せず、signed比較のmaskの抽出だけをbit reinterpretで行う。通常版の契約・保存・旧solverは変更しない。
