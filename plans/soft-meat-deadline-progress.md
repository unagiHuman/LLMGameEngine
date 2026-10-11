# 柔らかさと見た目を保つ肉Sample最適化

2026-10-11の追加候補は[処理構造の進捗](soft-meat-structure-progress.md)へ保存した。二候補の品質検証は完了し、他開発継続中のため最終の速度比較と採否は待機する。通常Sourceは本工程の受理済みv7を維持する。以下は本工程の保存時点の結果。

2026-10-10〜11、`codex/venison-butchery`。柔らかさ調整済み`c758ed7`を出発点とする。現在の係数、120Hz・6反復・4barrier、有限刃、切断guard、床と主肉proxyの接触、30frameの静止確認、材質と描画解像度を維持して処理を減らす。[再利用の契約](../spec/soft-meat-deadline-v1.md)／[Jobs契約](../spec/soft-meat-jobs-v1.md)。**切断から静止までの安定60FPSは、現時点で未達。**

最終の通常2worker再測定は切断〜静止357frameで中央値16.1711ms／p95 41.8564ms／最大71.1678ms、1000/60ms超過169frame。最良runの2超過という結果を再現できなかった。逐次・待機方式・GC停止・プロセス限定のCPU配置／優先度／QoSも検討したが、全期限を満たす再現性のある結果は得られず、性能の終了条件は残る。品質は旧版との全状態・cut・実画像の一致を確認した版へ戻して保存する。

## 採用する処理削減と品質の確認

- 成功revisionに従う境界Face、rest compliance、UV、診断のrest情報を再利用する。現在の位置・normal・guardは毎回更新する。Face入射数、fanの列挙順、分離の順序を保つ。
- 内部surface／Scene streamを再利用し、公開surfaceは独立した5配列を返す。診断の40回の剛体fitも式と順序を保ったままstack scratchへ移す。
- Vulkanの完了済みMeshは、native bufferとprivate snapshotの長さが厳密に同じときだけ再利用する。caller配列は保持せず、両Write完了後にsnapshotを更新する。不正入力の旧状態保持と失敗時poison、回収を保つ。
- 分離後の全componentを2〜4個の長いcallbackへまとめる。代表2片は19nodesから2nodes、一tickに1回Schedule。component内のtet順、各反復後の全体join／接触、最後の4barrierを維持する。
- CoreCLR Sampleは`TieredCompilation=false`。初回の最適化JIT費用は起動・初回操作に残る。PNG、latency、allocation、JobTimingは主測定で停止する。

厳密比較は10／15／20mm・自由切断2モード、各600frame。6809状態、500cut結果、3000surface／Forward入力を旧柔らかい版と比較し、v7は全て一致した。公開surface snapshotの次frame保持、JobTiming snapshotの書換え隔離、同じSceneのreset、入力ray／planeも確認した。`exact-v7-off`／`exact-v7-on`を保持する。

実Vulkanの`visual-v7`は600frameのうち300枚を保存した。柔らかさ調整版との全300画像・622,080,000画素が一致し、最大画素差0。captureのframe／tick／slice metadataも同じ。証拠は`artifacts/soft-meat-deadlines/visual-comparison-v7/comparison.json`。録画runのPNG費用を性能の根拠へ使わない。[同じ実動作のGIF](../assets/showcase/soft-meat-appearance/softer-preview.gif)も保持する。

既存39確認と独立Job故障注入290項目／9ケースを通過した。参加者の未入場、例外、中断、drain、旧状態保持、再利用、dt変更のalphaを確認する。5秒は欠けた参加者の失敗上限であり、任意の停止callbackの強制終了やframe予算ではない。

描画側は既存の受理済みPipelineProbe hostへ今回のEngine製品を組み合わせ、`cpu-preparation-gpu-probe`68項目を通過。mutable vertex更新、GBuffer／Guides／History／color、失敗時旧保持と全回収を確認した。同hostの旧集計native Created328から今回324、Destroyedも同数、live／bytes0。全root Probeの新buildは既存`OceanSurfaceRecipeApiChecks.cs:74`のCS0121で失敗し、その原本を残す。今回の成功を全root buildとしない。

## このPCでの測定条件

i7-13620H・16 logical CPU、RTX4070 Laptop GPU・8188MiB、driver610.78。Windows CoreCLR、HDR Forward、1920×1080 producer／1440×810 consumer、FIFO・3 Present contexts、60Hz pacing、2×120Hz物理更新。15mm、600frame warmup＋1800frameを測る。3周期の切断開始から静止確認まで357frame、刃操作終了後174frame。基準は1000/60ms。通常画像readback0、終了時producer／consumer正常回収。

Workは入力・切断・物理と診断・surface・Draw／共有・consumer返信を含み、pacing・起動・測定記録の後処理を含まない。開始間隔を別途保存する。Present完了と実ディスプレイのscanoutは同一ではなく、scanoutは測らない。自分のGPU／CPU検証・Buildは排他実行する。外部アプリやWindows全体の動作を変更していない。

## 測定原本と未採用候補

表は切断〜静止のWork。主条件と異なる短期・診断・OS局所実験は明示する。単一runで期限超過0でも、再試験で失敗した候補を安定60FPSと認定しない。全原本は`artifacts/soft-meat-deadlines`へ保存する。

| Run | frame | 中央値ms | p95ms | 最大ms | 16.67ms超過 | 判断 |
|---|---:|---:|---:|---:|---:|---|
| baseline-main-v1、旧柔らかい版 | 357 | 10.0418 | 20.0949 | 32.3177 | 34 | 同条件の出発点 |
| candidate-main-v1、cut／surface／buffer reuse | 357 | 9.2158 | 18.7297 | 36.4443 | 35 | tail残る |
| candidate-main-v3、長いcallback | 357 | 7.7631 | 16.0093 | 34.8908 | 16 | 開始近傍freeze重複の限定あり |
| candidate-main-v4、限定inline | 357 | 7.9807 | 15.0362 | 37.6223 | 16 | tail残る |
| candidate-no-gc-v5、512MiB NoGC・短期 | 119 | 9.7413 | 16.1028 | 21.8167 | 5 | GC停止だけでは解消しない |
| candidate-affinity-v5-corrected、Pcore FFF限定 | 357 | 9.5758 | 19.1440 | 64.8800 | 30 | 通常不採用 |
| candidate-jit-v6、2worker | 357 | 7.9048 | 18.3693 | 35.4147 | 27 | cut最大4.2436ms |
| candidate-jit-v6-worker1、1worker | 357 | 9.4909 | 14.3637 | 25.8788 | 10 | 逐次でも全期限は未達 |
| final-main-v7-1、通常2worker | 357 | 7.7217 | 11.6256 | 25.7610 | 2 | 最良runでも未達 |
| candidate-job-diagnostic-v7、短期観測ON | 119 | 8.8785 | 12.5287 | 14.9765 | 0 | 診断・一周期、安定60の証明ではない |
| candidate-job-diagnostic-v7-main、観測ON | 357 | 8.8030 | 15.4497 | 48.8821 | 16 | 待機と実行中断の調査 |
| candidate-main-v8、adaptive Sleep1 | 357 | 30.8336 | 40.9117 | 46.8738 | 220 | 不採用 |
| candidate-main-v9、Sleep1なしyield | 357 | 7.4486 | 12.6706 | 15.0895 | 0 | 次の再試験で失敗 |
| final-main-v9-repeat2 | 357 | 13.8752 | 41.2294 | 1063.1956 | 112 | 不採用 |
| candidate-main-v10、Monitor通知 | 357 | 15.0082 | 28.8392 | 58.2306 | 139 | 不採用、開始時CPU確認重複の限定あり |
| candidate-main-v11、spin＋Monitor | 357 | 16.7228 | 69.9721 | 186.3957 | 180 | 不採用 |
| candidate-priority-v7-abovenormal、局所優先度 | 357 | 13.7943 | 18.8507 | 26.7319 | 38 | 通常不採用 |
| candidate-main-v12、逆質量乗算 | 357 | 13.9757 | 41.5172 | 76.6493 | 141 | 品質比較・採用へ進める実測利益なし |
| final-normal-v7-repeat2、通常2worker再測定 | 357 | 16.1711 | 41.8564 | 71.1678 | 169 | 最良runを再現できず未達 |
| final-normal-v7-worker1、通常逐次 | 357 | 16.3189 | 35.0385 | 58.9222 | 171 | 同期を除いても未達 |
| candidate-highqos-v7、局所HighQoS | 357 | 11.4749 | 15.4743 | 26.6158 | 10 | 期限超過が残る |
| candidate-perfcores-v7、HighQoS＋AboveNormal＋555 | 357 | 10.3615 | 16.8983 | 30.3560 | 21 | 通常不採用 |

v6のallocation診断では通常frameの中央値が約79,944→16,400bytesに減り、Inspect中央値.0318ms／slice Inspect .0085ms。GCなしでも物理tailが残る。v7のJobTimingではleaderのtet計算合計約1.7msに対して最初のphase待機38.66msという例を記録した。raw thread cyclesとwall時間の差から実行中断を推測できるが、callback絶対入場時刻は測らず、CPU配置や別アプリを原因と断定しない。後の候補にはDraw wallの遅延もある。

## 残る作業と範囲

v12は、質量だけをrevision毎に逆数cacheしSolveColumnの8除算を乗算へ変えた独立候補。実測改善を確認できなかったため採用せず、double丸めを保つv7へSourceをbyte復元した。v12の全trajectory・実画像の同品質認証は行っていない。候補Sourceと実測原本、未実行のNumericProbe準備を保持する。通常起動へNoGC、affinity、優先度変更、adaptive／Monitor待機を入れない。

最終Sourceはv7の全Sample／Engine凍結入力と一致する。復元時の旧timestampによる増分build取り違えをhash照合で検出し、Sourceのtimestampを更新して再compileした。最終build3.43秒・警告0・error0、実Sample製品SHAも`5d31ec9d9419c3fd4c5fd92459817737490425714a6d72ca98e94dcf8dc5c54e`へ再一致した。

HighQoSは[Microsoftの公開API](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-setprocessinformation)によるプロセス限定実験。開始時のControlMask0／StateMask0からControlMask1／StateMask0へ指定し、そのbefore／afterを保存した。従来がEcoQoSだった証明ではない。通常Sourceへ指定を追加していない。

最終Sourceの測定は、同一状態と資源回収を保っても169／357期限超過で60FPS未達。1workerも171／357超過し、phase待機だけが残る問題ではない。2worker再測定の超過はPhysicsが最大stageの157frame、Drawが12frame。逐次はPhysics163／Draw8frame。高性能指定とPcoreの片側SMTへ制限した555 maskの組合せも21／357超過し、採用しない。中央値だけの高速化や最良一回の値を再現性ある改善としない。初回からの安定60FPSとcold first-cutの新規合格を主張しない。

最終保存は`artifacts/soft-meat-deadlines/completion.json`（全29 runのreport hashと条件）、`final-source-product-match.json`（366入力と実再build製品のv7一致）。主測定は`final-main-v7-1`と`final-normal-v7-repeat2`を両方保持し、再測定の不利な結果も含める。準備済みGoldenReplayProbeと実装前停止のNumericProbeは未実行で、成功検査数へ数えない。

SDK／NativeAOT／他Target、一般self/contact、皮・骨・調理の完成、全root buildと長期安定60は今回の認証に含めない。現在の矩形試作と主肉AABB proxyは従来の限定仕様を維持する。
