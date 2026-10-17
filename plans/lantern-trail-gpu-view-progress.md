# Lantern Trail：既存共有GPU表示への接続（2026-10-17）

PR #5の`codex/llm-collect-game`、`16ceb55aa3c186a407faa5fd23f2d114f3259533`から後続branch `codex/lantern-trail-gpu-view`を作成。PR #5を未マージのまま基点にする。元の作業ツリーのHEAD／indexと未コミット611entryは保持し、専用worktreeで実装した。

## 今回変わったこと

毎frameの`Session.Capture → RGBA/BGRA変換 → GDI`を、既存の`DrawSharedGpuFrame → external image → SharedGpuPresenter`へ変更。1920×1080で描画し、既存の1440×810 WindowへGPU表示する。Game／Scene／Lookの作品固有3fileはPR #5と同byte。新しい低水準GPU APIや汎用エンジンは追加していない。

既存ShowcaseのConsumer／Window／wire型を`GraphicsShowcaseConsumer.cs`へ抽出し、Showcase・Live Showcase・Lantern Trailから共有する。ゲームのheld／pressedキーはConsumerからゲーム所有threadへ返信し、入力・固定Tick・公開Logic・Scene・GPU表示を接続する。通常表示から画像取得を外し、明示Capture・Inspect・Preview・Accept・Revertを維持した。

Previewは私有Sessionと表示GPUを準備し、Consumerの再接続が成功してから採用する。import拒否では旧接続と旧画素を保持。IPC障害は再起動が必要な障害として扱い、Consumer終了確認前に共有画像を破棄しない。ホスト独自の単調なrevisionを追加し、キーボードによる変更でも進める。JSON編集の`expectedRevision`不一致をCook前に拒否する。Sequenceの二重実行防止は別に維持する。

操作と最小要求例は[ゲームREADME](../src/Samples.LanternTrail/README.md)、所有権・拒否・測定条件は[契約](../spec/lantern-trail-gpu-view-v1.md)。起動は従来どおり`pwsh -File eng/lantern-trail.ps1 -Action Play`。`Smoke`は共有表示の通常確認、`Verify`はoffscreen制作の回帰確認。

## 最終検証

ローカル証拠のrootは`C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/lantern-trail-gpu-view-20261017/`。最終製品・runは`final-v6/`、集計は`summary.json`と`ordinary-profile-selected.json`。過去のattempt／Native失敗原本は保持した。

|対象|結果|
|---|---|
|Lantern Trail Windows CoreCLR閉包7project|最終Build 10.56秒、警告0／error0、locked restore|
|実GPU共有表示の通常確認|`final-v6/run/gpu-report.json`、22条件passed|
|入力→回収→開門→クリア|共有GPU通常表示を通し、同じ入力テープのSaveが独立ゲームと一致|
|実時間の試遊ループ|`realtime-smoke.json`、実際の`--play` accumulatorで自分のWindowへキー入力、JSON pause／resume、Window close、画像転送0・正常回収を確認|
|通常転送|366frame、producerのreadback Copy0／HostMappedBytes0、consumerの画像読み戻し・CPU画像転送0|
|昼夜・取り消し|共有表示の実画素差、同TickのRevertで元の1080p PNGへ完全一致|
|候補失敗|不正Tintと実Consumer import拒否で旧Save・接続・revision・画素を保持|
|revision／Sequence|人のキー変更後の古い版、負数、long.MaxValue、欠落を拒否。拒否時Cook／再接続0。重複Sequenceは再実行しない|
|JSON操作|Preview／Accept／Capture／Inspect／Resumeとresponseを確認|
|旧制作回帰|`final-v6/offscreen-regression/report.json`、25条件passed／10Capture／全14owner回収|
|元Showcase|`showcase-native-v5/`でNativeAOT Publish成功、実4Present・Capture・正常終了。producer472／472、consumer23／23、NT9／9|
|Live Showcase|`live-host-compat/`、CoreCLR対象Build警告0／error0。Liveの全Reload suiteは範囲外|

共有表示の終了時は全producer／consumerのLive0・allocation0・Created=Destroyed。ConsumerのNT handleは45／45（通常4接続＋拒否1）、producerのexport・process handleも均衡。正常再接続3回、明示表示診断Capture4回は通常366frameと分けた。ConsumerのPresent退役Fence370／370、pending0。これは物理scanout完了の認証ではない。

## 通常フレームの参考性能

RTX 4070 Laptop GPU、1920×1080 producer／1440×810 FIFO consumer。固定64Hz入力を1step／frameとして、24frame準備後の120frameを記録。Logic、Scene binding、GPU draw/share、IPC、ConsumerのPresent退役返信を含む。起動・候補生成・Capture・pacing・実時間accumulatorは測定外。GPU profileを有効にした代表runであり、長時間60FPSやphysical scanoutを認証しない。

|作業／計測|中央値|p95|
|---|---:|---:|
|入力更新からPresent返信まで|5.5309ms|17.9384ms|
|Logic更新|0.1123ms|0.2551ms|
|producer DrawSharedGpuFrame|2.9650ms|4.5707ms|
|宣言されたGPU passの時間合計|2.1003ms|3.7156ms|
|Consumer Present呼び出し|0.2993ms|12.9122ms|

全体の平均6.0538ms／最大18.5339ms。p95は16.67msを超え、Present待ちに変動がある。GPU pass合計には共有copy・swapchain表示の全GPU時間を含めない。active producerのnative allocationは356,823,312byte。候補生成中の総同時使用量とは別の値。

## 画質・残務

同じScene・照明・Save・Tick・Camera・History0／準備2frameの全景・近景1080p PNGを確認。PR #5最終v7の画像とファイルhash一致：全景`347c3a75…`、近景`3115e1f4…`。低解像度画像の拡大ではない。近景の影の縞・段差と材質上の細かなパターンは残り、画質完成は未受理。表示経路の改善を画質改善と扱わない。短いCamera移動は旧制作回帰内の512×288 Captureで再確認し、共有表示での移動Camera品質は新たに認証していない。

ソース走査・PipelineProbe由来の共有source link・512制作Session／256package／1080表示の区別は残る。次はビルド時manifestと必要なDLL／Cook済み描画データからの独立Windows配布、その後このゲームが使う機能のWeb経路。Lantern Trail自体のNativeAOT、他Target、物理キーボードによる人の試遊、一般物理、長時間性能は未確認。

初回sandbox restore、nullable compile、抽出時のJSON context重複の失敗ログを保持した。Native-v1〜v3はpublish前の工具検索で失敗したため、出力は会話記録と`tooling-failure-notes.md`の観察メモに残し、存在しないpublishログを成功記録へ補っていない。工具PATHはビルド子プロセスで短縮し、repoの工具設定を変更していない。JSON contextはwireとreportを分離して修正し、元NativeAOTホストの実行で再確認した。
