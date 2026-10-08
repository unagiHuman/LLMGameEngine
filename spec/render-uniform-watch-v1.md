# Uniform準備の再利用と背景Reload監視 v1

2026-10-08、`codex/render-thread` の追加工程。[Shader値更新・slot upload](render-frame-allocation-v1.md)の次に、受理済みUniformのowner内準備とLiveのソース監視を改善する。公開C# Shader／Pass／Resource／Historyの制作入口、保存schema、GPU2の完了／exact Release契約を維持する。確定結果は [専用進捗](../plans/render-uniform-watch-progress.md)へ記載する。

## immutable DefinitionからGPU値を準備する

制作側は従来の `WithParameter`／`RenderShaderParameterUpdate` を使う。公開 `Uniforms`／`Samples`／`HistoryClockUniforms` 等はfresh exportのままで、内部の管理割当削減を公開の可変参照へ置き換えない。

rendererはShader Passごとに初期layout（Uniform名・幅・offset）、private受理済み値辞書、packed float payloadとscratch payloadを保持する。`SetShaderParameters` はimmutable DefinitionのKind／IR／Clock／Resource／Producer所有を照合し、公開exportを経ずに有限な値をscratchへpackする。同じ見た目のforeign Producerを受理しない。構造変更は完全候補を要求する。

native WriteまたはGPU2 slotへの即snapshotが成功した後だけ、scratchを受理済み辞書・packed payloadへ反映する。準備・Write失敗時は旧値を保持する。GPU2のPending slotは独立したsnapshotを持ち、後続の値更新で上書きしない。公開 `SetColorUniforms` の任意可変辞書は従来の完全検査・copyを維持し、同じ受理済みstateへ接続する。

GPU2では、更新Passの後に全Shader Passの受理済み値を再送する既存修復を維持する。受理済みpacked payloadから再送し、再検査・辞書copy・packingを繰り返さない。未Submit録画失敗がCPU受理値とnative内容の間に差を残しても、次のFrameで再送できる。再送をdirtyだけへ限定したり、GPU完了を省略したりしない。

`ENGINE_RENDER_LEGACY_UNIFORM_PREPARATION=1` はrenderer生成時に旧export／検査／再packing政策を固定する。未設定／0は再利用。両政策は公開入力検査、再送量、Shader・GPU出力の契約を共有する。

## 観測

`InspectUniformPreparation()`／threaded `InspectUniformPreparationAsync()` はownerの小さい管理観測を返す。threaded入口はnon-draining controlで、GPU完了を保証しない。通常退役後も累積counterを取得できる。

| field | 意味 |
| --- | --- |
| OwnerThreadId／Mode | 専用ownerと固定政策。`legacy-export`／`validated-packed`。 |
| PassCount／StorageBytes | 現在のprivate stateとfloat payload容量。辞書・layout metadataとnative Buffer容量は含めない。 |
| DefinitionUpdates／PublicUniformUpdates | Write成功後の各受理数。GPU Frameの完了数ではない。 |
| LegacyExports／ValidatedDefinitionPacks | 旧Definition exportと、新Definition packingの観測。 |
| PackedBuilds／AcceptedReplays | packingと受理済み再送の観測。準備後のFrame失敗もあり得る。 |

正常teardownはprivate参照を解放し、PassCount／StorageBytesを0にする。counterはretirement receiptからLiveへ渡す。管理storage0だけでnative／consumer／ALC全回収の証明にはしない。

## Liveソース監視

Liveは起動時に一度だけ同期fingerprintを作り、通常Frameでは既存immutable出版値を読む。変更通知は最新1件へ集約し、専用background workerで有界のbyte読込・SHAを行う。既定2秒の完全byte照合で通知漏れや同じ長さ・mtimeの編集も確認する。順序付きpath＋bytes、1MiB超のoversize、IOException時のunavailable sentinelというfingerprintの意味を維持する。

通知は25msの短い集約と、集約による追加待ち100ms以内の上限を持つ。実行中hash／IO／OS schedulingを含む通知から完了までの100ms保証ではない。イベント数に比例してTaskやキューを増やさない。読込handleはWrite／Delete共有を許可し、編集と原子的なfile置換を妨げない。複数fileを原子的にCompilerへ渡す機能ではなく、読込中の編集は次の通知／再照合で確認する。監視directoryの欠落や通知エラーは背景で修復／再照合し、エラーと状態を小さい観測へ残す。workerはpath文字列・私有読込buffer・scalarだけを保持し、Game／compiler／Renderer／collectible ALCを保持しない。

Mainの150ms編集debounce、完全候補の検査、旧版保持、候補切替前のdrainは維持する。手動 `reload.request` は背景再確認ticketを発行し、そのrequestを取り込んで開始したhashが完了してからReloadする。既に実行中の古いhashをforced確認へ流用しない。待つ間も通常Frameを進め、最新1件のforce requestを保持する。

`ENGINE_SHOWCASE_LEGACY_SOURCE_POLL=1` は生成時に旧Mainの100ms／forced polling政策を固定する。未設定／0は背景通知＋照合。両政策でhashの意味と有界読込を共有するため、比較は監視の場所・頻度の差であり旧製品全体を再現するものではない。Mainの既存request-file確認や、候補Compile／Cook／切替自体は今回背景化していない。

Disposeは新規受付を止め、workerをjoinし、FileSystemWatcherと読込bufferを解放する。閉後の観測を返し、Pending／Running／WatchedDirectoriesが0となる。Hash回数・byte数・CPU tick等は監視lifetime全体（初期準備を含む）で、正常Frameだけの性能値とは分ける。背景異常を隠したり、最終Errorがある状態を正常hash完了としてforcedへ採用したりしない。

## 今回の確認入口

- built Probeの `render-uniform-preparation-api-probe`：値・旧版・export・資源／Clock拒否、layout・packing・warm割当・再送境界。
- built Liveの `source-monitor-check --output <new>`：実ファイル編集、欠落／復旧、rename、IO、oversize、通知を使わない完全照合、force集約、出版／退役・Main読取割当。
- [同製品3条件比較](../eng/measure-render-uniform-watch.ps1)：旧Uniform＋Main poll→Uniform再利用＋Main poll→Uniform再利用＋背景監視。固定GPU2／Jobs0／true NoProfile・1080p producer／既存1440×810 consumer。Buildしない。
- [限定Reload確認](../eng/verify-render-uniform-watch-reload.ps1)：私有Tidal Cove sourceで失敗旧版保持→成功編集→同sourceのforced再確認→Close。既存Console suiteの再実行ではない。

process累積管理割当、現threadの小さいCPU loop割当、保持RAMとnative容量を区別する。GPU待ちの観測はGPU Shader時間ではない。比較順・外部負荷・温度を分離していないhost FPSから安定60やGPU高速化を断定しない。main再統合、故障同process回収、NativeAOT／正式SDK全export／他Target、海の参照動画品質・LLM制作評価は別工程とする。
