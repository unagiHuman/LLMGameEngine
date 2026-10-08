# Render host の直接完了通知・私有 Mesh 再利用 v1

2026-10-08。専用 [Render thread](render-thread-v1.md) の有界受付と GPU2 を保ち、native 完了から公開 ticket までの ThreadPool relay と、immutable Mesh の反復 copy を減らす。CPU Jobs と既存 host 時計は [Render CPU Jobs v1](render-cpu-jobs-v1.md)、今回の検証状態は [進捗](../plans/render-host-publication-progress.md)を参照する。

Scene／Shader／Pass／Resource／History を標準 C# で組み立てる制作契約は維持する。この変更は実行基盤の通知・所有処理であり、描画方式、宣言、保存 schema、GPU2 の対応範囲を追加するものではない。

## 直接通知と公開 Task

既定経路は内部 `RenderThreadDeferredCompletion<TResult>` を lane の Frame command と native GPU slot で共有する。GPU2 は FIFO の Fence 観測・guard・completed state の確定後に、その sink へ成功／失敗を通知する。GPU1 の同期処理も同じ公開 sink を使う。`Task<Task<RenderFrameCompletion>>` を二度 await する relay を既定の通知経路から外す。

sink は engine 専用の admission 解放と immutable receipt の付与だけを行う。ゲーム作者の callback や ALC 内 delegate を owner の完了通知へ登録する公開 API は追加しない。公開 Task の `TaskCompletionSource` は `RunContinuationsAsynchronously` を使い、完了待ちに登録された caller continuation を owner 上で inline 実行しない。既に完了した Task の await が caller 自身で進む通常の挙動は維持する。

Frame dispatch 中の成功・失敗要求は sink 内へ保留し、lane が active Frame 枠を解放してから出版する。同期 GPU1 が即成功しても、capacity 1 の caller が ticket 完了を見た時点で、その command の active 枠は解放済みになる。成功要求の後、同じ dispatch が例外を出した場合は、まだ出版されていない成功を失敗で置き換える。出版済み ticket の二重解決はしない。

結果・例外の解決と admission 解放は exact-once とし、完了時には保留結果、operation、sink の内部 callback 参照を解放する。内部 settlement に例外が出た場合も公開 Task を fault とし、未完了のまま残さない。

## 有界受付・FIFO・退役

受付判断は従来の submission gate で直列化し、未完了 Frame 数を `Volatile.Read` で読む。加算と成功／失敗時の解放は `Interlocked` で行う。完了 callback から submission gate を取得しないため、lane の失敗処理と受付の lock 順序を逆転させない。

既定 Frame 2 枠、control 32 枠、Close 専用枠、FIFO、drop なしを維持する。Frame が未受理なら `TrySubmit` は `false`／ticket `null` とし、その Frame の入力・数値更新を採用しない。native GPU 容量、lane の active 枠、host の未完了 admission、consumer の共有 slot はそれぞれの所有境界で管理する。ticket 完了前に host admission は解放するが、consumer の共有 slot は exact Release まで再利用しない。

公開 ticket は producer の完了 receipt であり、consumer の Present／Release 完了ではない。Control／Barrier の既存 drain、Reload／退役前の FIFO 完了、shared import の exact retirement、Close／worker join を維持する。通常の画像転送や追加 GPU query は増やさない。

Submit 後の generated Geometry guard 失敗は owner と後続 ticket を終端化する既存契約に従う。最後の completed History／Motion／cache 情報を保持するが、書込済み GPU pixel の復元や同 owner での再開を保証しない。未出版の imported slot に exact Release がない場合の資源保持／process exit 境界も変更しない。新しい通知経路を理由に回収成功へ置き換えない。

## 私有 immutable Mesh copy cache

render host に結び付けた renderer は、最大128件の私有 Mesh copy を permanent owner 上で保持する。GPU2 の typed `RenderFramePacket` が持つ `RenderSceneFrame` 内部の immutable Mesh だけを対象にする。ID の ordinal 一致と source の参照一致で再利用し、hash、頂点数、同じ形状だけを根拠に hit としない。

| 境界 | 契約 |
| --- | --- |
| Prepare | source の ID・配列・重複・128件上限を検査し、hit は私有の旧 copy、miss は既存の trusted deep copier／join 済み CPU Job 出力を使う。公開配列と alias しない。 |
| pending Frame | owner・cache generation・単調な batch sequence と source 集合を保持する。先行2 Frame が同じ新 source を別々に copy することは許す。 |
| Commit | 成功 Fence と既存 guard／frame Finish の後に行う。成功した source 集合だけを採用し、消えた ID を prune、同 ID の新 source を置換する。後続成功が同じ source なら既に採用した安定 copy を維持する。 |
| 未成功 batch | copy できただけでは commit しない。未採用 batch の参照を解放し、旧成功 Mesh 集合を保持する。 |
| 退役 | owner 上の `Clear` で保持参照を空にし、generation を進める。累積 counter は退役 receipt に残す。 |

batch の owner／generation／未解決状態と commit 順を検査する。代表診断は `OWNED_MESH_COPY_CAPACITY`、`OWNED_MESH_COPY_INPUT`、`OWNED_MESH_COPY_PROOF`、`OWNED_MESH_COPY_BATCH`、`OWNED_MESH_COPY_COMMIT_ORDER`、`OWNED_MESH_COPY_OWNER_THREAD`。既存 Mesh128、instance4096、asset／Geometry／Material／Camera 検査、GPU 容量を緩めない。

この cache は CPU storage の再利用であり、資産の妥当性や Shader の出力成功を代行しない。公開 mutable `ForwardFrameInput`／raw `RenderForwardFramePacket` の caller freeze、公開 Export の fresh copy は維持する。同期 GPU1 と初期 cold `DrawComposition` は従来の copy 経路を使うため、すべての Draw が cache hit／Commit の対象とは限らない。ゲーム側から内部 source 配列を変更する入口は追加しない。

## 公開 Observation

`RenderThreadHost.FrameCompletionMode` は実際の constructor 固定経路を `owner-publication` または `threadpool-relay` で返す。

`RenderThreadRenderer.InspectOwnedMeshCopiesAsync()` は `RenderOwnedMeshCopyObservation?` を返す non-draining control。owner が読む現在値であり、GPU 全 Frame の drain を要求しない。未接続／legacy copy 経路は null。成功退役後の `RenderThreadRendererRetirement.OwnedMeshCopies` は保持参照を Clear した観測を含む。

| field | 意味 |
| --- | --- |
| `OwnerThreadId` | cache の生成・操作・Clear を行う permanent owner。 |
| `Hits`／`Misses` | Prepare の累積試行数。成功 Frame 数とは異なる。 |
| `Commits` | 成功後に採用した batch 数。初期 cold Draw は含まない。 |
| `Count` | 現在 commit 済みの Mesh 件数。退役 Clear 後は0。 |
| `CopiedPayloadBytes` | 完了した私有頂点／index copy の累積 bytes。後で捨てた候補も含む。全 process 割当量ではない。 |

non-draining 観測は最後の成功／現在の準備を区別するための診断であり、全 ticket の成功や native／NT／ALC 回収の証明ではない。Clear 後の Count0 と counter 保持を、GPU・共有 consumer・export／NT・ALC の回収 receipt と別に照合する。

## 比較用の固定政策

| 環境値 | `1` | 未設定／`0` |
| --- | --- | --- |
| `ENGINE_RENDER_LEGACY_FRAME_RELAY` | 従来の async relay。 | owner から直接出版。 |
| `ENGINE_RENDER_LEGACY_OWNED_MESH_COPIES` | 従来の Frame ごとの私有 Mesh copy。 | 対応する typed GPU2 で immutable Mesh cache を使用。 |

通知政策は host、copy 政策は renderer の生成時に固定する。実行中の環境変更で既存 owner の経路を切り替えない。legacy は比較・切り分け用であり、保存された Plan の意味や公開完成条件を変更しない。

## scalar 時計

`ENGINE_RENDER_FRAME_TIMINGS=1` を生成前に設定すると、成功 ticket の `RenderFrameCompletion.Publication` に `RenderFramePublicationObservation` を付ける。無効時は null。engine の小さい host scalar のみで、追加 readback や GPU timestamp query を使わない。

| field／Live phase | 境界 |
| --- | --- |
| `NotificationStartedTicks` | direct sink の settlement 開始。legacy では inner ticket の await 後に relay が再開した地点。 |
| `AdmissionReleasedTicks` | host の未完了 admission を解放した直後。 |
| `PublicationStartedTicks` | immutable receipt の付与／公開 Task 完了を開始する直前。`TrySetResult` の戻り時刻ではない。 |
| `Frequency` | 同 process の Stopwatch ticks を秒へ変換する値。 |
| `MainAdoptStartedTicks` | Live FIFO の先頭 ticket を待つ前の入口。 |
| `MainAdoptedTicks` | Live が ticket の結果を取得した直後。 |

既存 native `Execution.CompletedTicks`／Live `DrawCompleteTicks` から通知、admission、publication、Main 採用、送信開始を分ける。公開 Task の完了処理と caller の wake は別の境界であり、publication→Main の値には receipt 投影・Task 完了・ThreadPool／Main の採用待ちが含まれる。Main の wait は native 完了前から始まり得るため、他 phase と重なる。区間を単純に合算して因果分解しない。

同 process／同 Frequency の host 時計から duration を計算し、別 process の絶対 ticks を差し引かない。native Submit→Fence 観測には poll／scheduling が含まれ、Shader の GPU 時間ではない。consumer の QueuePresent／copy Fence／retirement は実行・所有観測であり、physical scanout を認証しない。

Live の `ENGINE_SHOWCASE_FRAME_TIMINGS=1` は最大16384 receipt と dropped 数を明示する。既存の入力・watcher・backpressure・GC・consumer scalar と合わせ、run 終了後に集計する。毎 Frame の追加ファイル出力はしない。GC count／割当は他 thread を含む process 観測であり、同時発生だけで遅延原因を確定しない。

## 同製品比較

`eng/measure-render-host-publication.ps1` は固定 built Live／Shader／source を受け、legacy relay1→direct0を逐次実行する。両経路で CPU Jobs0、Mesh cache 有効、GPU2、fixed step1/60、true NoProfile、producer1920×1080／従来の同期 consumer1440×810・1 context を固定する。Build／Restore は helper に含めない。

既定は warmup120＋通常6000 Frame＋最後の診断1 Frame。seq8 と最後の Capture は通常区間外とし、診断と隣接する reply interval を通常集計へ入れない。通常区間は6000 receipt／5999 intervalで、percentile は nearest rank、600 Frame 窓と上位外れ値を残す。固定 DLL／JSON hash と同 source、同時刻 Camera／4History、通常転送0、実政策、cache の採用／退役、正常回収と Capture bytes 一致を照合する。

両経路で Mesh cache を有効にするため、この比較は通知政策の比較である。cache 無しの旧製品の割当量や速度と組み合わせて個別変更の因果改善率にしない。FPS は host reply throughput であり、安定60FPS、scanout、一般の海画質、LLM 制作評価の認証ではない。NativeAOT／正式SDK全 export／他Target、main 再統合、任意 consumer 異常終了回収は別工程。
