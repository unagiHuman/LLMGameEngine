# Render host の直接通知・Mesh copy 再利用の進捗

値更新／GPU upload割当の後続工程は [render-frame-allocation-progress](render-frame-allocation-progress.md)に確定した。以下の測定値・原本は保持し、末尾の旧「次」はこの工程時点の履歴として読む。

2026-10-08、`codex/render-thread` の `7115113` を基礎とする追加工程。公開契約は [render-host-publication-v1](../spec/render-host-publication-v1.md)。従来の長め計測と CPU Jobs 比較は [render-host-tail-progress](render-host-tail-progress.md) の原本・条件・結果を維持する。Windows CoreCLRのfocused CPU39／同製品比較36確認passed。通知とコピー量の局所改善を確認したが、全体throughputの高速化・安定60は認証しない。

## 今回の実装

- native 完了から公開 ticket までを内部 sink でつなぎ、既定経路の二重 async relay を外した。公開 Task の非 inline continuation、dispatch 中の保留と失敗優先、active 枠解放後の出版、Interlocked による exact-once admission 解放を維持する。
- typed GPU2 の私有 immutable Mesh を最大128件再利用する。exact source 参照で hit を判定し、成功 Fence／guard 後だけ Commit、成功削除を prune、失敗候補は旧成功集合を保持、退役 Clear 後は Count0と累積 counter を報告する。
- 実通知政策、Mesh copy 観測と退役後観測、native→通知→admission→publication→Main 採用→送信の小さい scalar を公開・Live report へ接続した。通常の画像転送、GPU query、毎 Frame の追加ログは増やしていない。
- constructor 固定の legacy 通知／copy 政策を比較用に残した。制作側の Scene／Shader／Pass／Resource／History、保存、GPU2 の FIFO／2枠、shared exact Release、Reload／Close／ALC 契約を維持する。

通常確認は以下の固定製品と代表比較で完了した。過去の成功済みGPU2／Console suiteは再実行していない。

## 比較条件と受入

新 helper は [measure-render-host-publication.ps1](../eng/measure-render-host-publication.ps1)。既存の成功済み GPU2／Console suite を繰り返す入口ではなく、今回の通知・copy 所有境界に絞った比較を行う。

| 条件 | 固定値／確認 |
| --- | --- |
| 実行製品 | 同じ built Windows CoreCLR Live／consumer と Shader。run 内で Restore／Build／DLL 置換なし、前後 hash 照合。 |
| Scene／時刻 | 同じ Tidal Cove source、fixed animationStep1/60、移動 Camera、4History。 |
| 比較順 | `ENGINE_RENDER_LEGACY_FRAME_RELAY=1` → `0`。実 `FrameCompletionMode` を照合。 |
| その他政策 | 両条件 CPU Jobs0／実 worker0、Mesh cache 有効、native GPU容量2、true NoProfile。 |
| 表示 | producer1920×1080／consumer1440×810縮小、同期1 Present context。 |
| 観測区間 | warmup120＋通常6000＋最後の診断1、合計6121 Publish。通常 seq121〜6120、reply分母5999。 |
| 診断 | seq8／最後の PNG bytes 一致。Capture と隣接 interval を通常比較から分離。最大16384 scalar／drop0。 |
| 所有 | GPU pending0、scheduled／completed History・Motion一致、通常画像転送0、Native／consumer／export／NT／ALC／host閉状態を別 receipt で照合。 |
| Mesh | 同じ owner、drain後 Count4／Hits>0、成功 published Frame だけの Commits、退役後 Count0／counter exact保持。初期 cold Draw は Commit 数へ加えない。 |

各runの reply throughput／p50・p95・p99・最大／16.667ms超、600 Frame 窓、通知・Main採用の外れ値を残す。Main wait は他 phase と重なるため、phase の合算から原因比率を作らない。publication は Task 完了開始前の時計で、caller wake 完了の直接時計ではない。

`CopiedPayloadBytes` は完了した私有 Mesh copy の量、Hits／Misses は Prepare 試行数であり、全 process 割当や成功 Frame 数とは違う。GC／総割当の process 観測には warmup・診断・drainと他threadの処理を含む。旧製品の11.346GB等は異なる製品runの記録として保持し、今回の通知政策や cache の速度・GC 因果改善に換算しない。

## 今回の最終結果

製品は `artifacts/render-host-publication-build-v1`。固定.NET10.0.401、locked Restore（PublishAot=true）後、CoreCLRをno-restore・単一MSBuild worker・shared compiler無効でBuildした。Live33.72秒／Probe38.97秒、両方警告0／error0。Build成功を未実行Targetの認証としない。

focused入口は built Probe DLL の `render-host-publication-api-probe`。[CPU原本](../artifacts/render-host-publication-api-v1/report.json)は39確認passed／failed0。capacity1の即完了再受付、dispatch例外／成功後例外／遅延例外、重複完了、公開continuation隔離、FIFO／Close／startup失敗、callback参照解放とMesh所有・置換・2pending・失敗旧版保持・削除・順序・上限・Clearを確認した。

GPU比較は [summary・製品hash](../artifacts/render-host-publication-comparison-v1/summary.json)、[旧relay分析](../artifacts/render-host-publication-comparison-v1/legacy-relay/analysis.json)、[direct分析](../artifacts/render-host-publication-comparison-v1/direct-publication/analysis.json)、各 `live.json` を原本として保持。36確認passed／failed0。同一source／製品で各6121 Publish、通常6000 receipt／5999 intervalを観測した。値はすべてhost時計のmsで、FPSはreply throughput。

| 観測 | 旧relay | owner直接通知 |
| --- | ---: | ---: |
| reply throughput FPS | 80.79287 | 76.77204 |
| reply p50／p95／p99／最大 | 12.1990／15.2708／17.6771／31.0408 | 12.8604／15.8918／17.1906／28.6971 |
| reply16.667ms超／5999 | 93 | 87 |
| native完了→通知 p95／p99／最大 | .0745／.1337／2.5639 | .0105／.0203／.2230 |
| publication開始→Main採用 p95／p99／最大 | .0748／.1386／7.0099 | .1003／.1942／4.2737 |
| native完了→送信 p95／p99／最大 | .1373／.2447／7.1136 | .1111／.2131／4.2975 |
| process総割当bytes | 6,698,500,736 | 6,699,426,184 |
| Gen0／1／2の回数差 | 536／535／1 | 536／535／1 |

直接通知は通知p95を短縮し、旧relayへのThreadPool依存を外した。Main採用のp95は増え、全体平均FPSは約5%低下したため、今回の比較から全体高速化を宣言しない。nativePending平均18.1187→19.3766msとcapacityWait平均10.8291→11.4892msの増加が遅いcadenceと整合する一方、owner資産・準備・record平均の合計差は約.0476ms、consumerFrame平均は.7613→.7551msだった。phaseは重なるので合算による原因比率にはしない。

600Frame窓のreply平均は旧relay11.8391→13.0221ms、direct12.5392→13.6523msと両runで後半が遅く、順序交絡がある。nativePendingはGPU queue／実行／host観測を含み、GPU時計・温度・外部負荷は今回測っていない。直接通知がGPUを遅くした、温度やGCが原因、と断定しない。通知の依存を減らす既定経路を維持し、旧relayを比較用に残す。CPU Jobsは0のまま。

Meshは両mode同じ実counterで、Hits24,476／Misses8／Commits6,121／Count4、payload copy1,515,968bytesだった。最初の2pendingだけ4meshずつcopyし、以後は成功集合を再利用した。固定Sceneの1回のpayload757,984bytesを6121回copyする旧方式なら4,639,620,064bytesとなるが、これは配列量からの算出で別のcache-off runを実測した値ではない。前回製品Jobs0のprocess割当11,345,920,792bytesに対し今回は約6.70GB。異なる製品の履歴比較であり、通知単独の効果やGC停止削減率にはしない。保持RAM／native peakの削減とも区別する。

4Historyは世代1／完了frame6122、Camera6120変更、scheduled／completed History・Motionの一致を確認。seq8と6121のPNGは両mode byte一致、通常画像readback／CPU転送0。Mesh退役後Count0で累積counter保持、producer687／687・discovery76／76・consumer23／23、NT9／9、native live0／allocation0、ALC0、owner／worker閉を各receiptで確認した。独立資源の総数やpeakとして観測件数を合算しない。

[completion・製品hash](../artifacts/render-host-publication-comparison-v1/completion.json)と[Source inventory](../artifacts/render-host-publication-comparison-v1/source-inventory.json)を保持。inventory1128ファイルはCompile／全回帰の範囲ではなく、実際のBuildはLive／Probeだけである。GPU Shader時間、physical scanout、参照映像品質、LLM制作の成功率は今回のhost比較と別に評価する。

## 結果後の進め方

1. 約6.70GB残るprocess割当のうち、Time等の値更新でShader宣言全体を複製する経路と、GPU2 upload snapshotの反復配列確保を減らす。値・所有・失敗旧版保持・slot Fence前の非再利用を維持する。
2. watcher／入力制作・owner CPU準備の外れ値を調整する。今回最大replyは旧relay seq5611でwatcher11.8763ms、direct seq4147で入力4.8742ms／watcher6.6468msを伴った。directにはownerQueue最大12.9748msも残る。同時GCの有無だけで原因は決めない。
3. nativePending／capacity待ちのcadenceとconsumer copy Fenceを対象別に調べる。今回consumer Present最大は3.0858msで、大きい外れ値を再現しなかった。過去の37ms観測を消さず、根拠なくconsumer方式だけを替えない。

main 再統合、NativeAOT／正式SDK全export／他Target、任意consumer異常終了回収、長期安定60／一般画質・LLM制作評価は別工程。海の制作は [参照映像品質ロードマップ](ocean-reference-quality-roadmap.md)を維持する。
