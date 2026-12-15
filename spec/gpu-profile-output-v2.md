# GPU profile出力の保持writer

2026-10-05。opt-inの`ENGINE_GPU_PROFILE_DIRECTORY`によるNDJSON計測だけを対象とする。通常の画像転送・GPU同期・Query・Pass・全メモリ配置receiptを変更しない。実測結果は進捗資料へ別途記録する。

- Renderer／PresenterがUTF8 stagingとJsonWriterを所有し、同じprocess・pathの複数ownerは一つのappend handleを共有する。成功したJSON全体とLFを一回のappendへ渡す。各recordを即時Flushし、順序・全件・UTF8 BOMなしを維持する。非同期queueや遅延receiptは導入しない。
- serialization失敗はファイル変更前に返す。I/O失敗は呼出し元へ返し、成功扱いやrecordの間引きをしない。FlushはOSからの即時読取を保証するためで、従来と同様にfsync／停電時の永続性を追加保証しない。
- 生存中のwriterを読む場合は`FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)`を使う。Windowsの既定`File.ReadAllBytes`／`ReadLines`は既存write handleを許可しないため、通常の読込は最後のownerのDispose後に行う。directory切替・output無効化・最後のownerのDisposeでhandleを閉じる。
- 計測内側のGPU／Renderer時間からJSON出力を除く既存契約を維持する。RPC／producer外側時間には同期出力費用が含まれる。writerの部品測定をGPU速度や長期60FPSの達成として扱わない。
- producerは固定の`transientBufferReuse`を一度観測して全receiptへ保存する。`memory`はlogical resourceごとの行で、alias時の`allocationBytes`を行合計すると同じ物理bufferを重複計上する。実確保はproducer全体の`allocationBytes`とreuse観測のphysical slot／削減量から確認する。

`gpu-profile-output-probe --output <new>`は全receipt bytes、live共有読取、失敗保持とretry、複数owner、handle解放、同receipt256回の旧／新allocationと時間を確認する。GPUは作成しない。

`GpuSharingProbe.Read`のheadless producer側はpipe completionで待機解除する。consumerのHWND pumpは維持する。production Consoleは既存の`Stream.ReadAsync`と高解像度timer／completion messageを維持し、このprobeの1ms pollingをproduction遅延と混同しない。

## Windows Vulkan Forward の描画別計測

`ENGINE_GPU_PROFILE_DIRECTORY` と `ENGINE_GPU_PROFILE_DRAWS=1` を指定すると、GPU1 producer の `detailTimestamps` に主ビューの描画、添付画像の開始・終了、背景、インライン UI、MSAA guide resolve の区間が出る。描画は材質・プログラム・最初の Object ID・instance 数・面で識別する。主ビューと描画の時間をフレーム合計に重複して足さない。タイムスタンプによる負荷は、描画別設定を外した計測で評価する。

`ENGINE_GPU_PROFILE_DRAW_COVERAGE=1` を加えると、精密 occlusion query 対応 GPU で `drawCoverage` に各 draw の通過サンプル数が出る。単一サンプルで同じ画素を複数の draw が通過した場合は複数回数える。深度で棄却された fragment shader の実行や、複数 draw のカバー面積の和集合を評価する場合は別の観測が要る。描画時間と通過数は別走行で取る。

同期 Windows Vulkan Forward パイプラインでは `ENGINE_GPU_PROFILE_SCENE=1` を加えると、`sceneWork` に投入インスタンス数、主・追加ビューのCPU抽出結果、カラー draw 数とそのうちのバッチ draw 数を記録する。`preparationPhases` は `validate-assets-scene-uniforms` の部分区間で、追加ビューの visibility とインスタンス転送はビューごとに記録する。`shadowPasses` はカメラの互換シャドウとシーンライトの各面に実際に記録した draw 数とインスタンス数を含む。シーンライトの配列は `lightId` と `face` で識別できる。独立した Directional Shadow 製品の draw 数は `InspectDirectionalShadows` で確認できる。

`sceneWork.rasterPasses` は主ビュー、追加のオフスクリーンビュー、独立した透過パスの draw 数と、発行したメッシュインスタンス数を記録する。背景の全画面描画は draw 数に含む。さらに `ENGINE_GPU_PROFILE_VIEWS=1` を指定すると、`detailTimestamps` の `shadow/<lightId>/<face>` が各影マップの描画区間を示す。カメラ互換マップでは `lightId` に `camera` を使う。影とビューの部分区間は、対応するパスの計測に含まれる。

`sceneWork.attributeStorage` は追加の頂点属性とインスタンス属性を格納するバッファのバイト数、メモリ種別、ヒープ、フラグを示す。`PipelineMemoryObservation()` では `frame-attributes` の行に相当する。CPU から書けるコヒーレントなデバイスローカルメモリを優先し、該当する種類がない場合やヒープの予算・空きが不足する場合は従来のマップ可能なメモリを使う。比較時は `ENGINE_GPU_PROFILE_DIRECTORY` と `ENGINE_GPU_PROFILE_HOST_ATTRIBUTES=1` を指定すると従来の選択順になる。統合メモリなどでは同じ種類が選ばれる場合がある。

`ENGINE_GPU_PROFILE_WORK=1` を追加すると `rasterPasses[].submittedMeshTriangles` と通常のローカル影の `shadowPasses[].submittedTriangles`、`cutoutDrawCalls` を記録する。インデックス数を 3 で割った値に draw の instance 数を掛ける。クリップと深度判定より前の値。背景、UI、GPU indirect の三角形と再利用した影の map はこの値の対象外。

`ENGINE_GPU_PROFILE_SHADOW_DRAWS=1` は互換シャドウと Forward シーンライトの影を、連続する材質・プログラム・メッシュ・面向きごとの GPU 区間に分ける。`detailTimestamps` の ID は `shadow-draw/<light>/<face>/<material>/<program>/<mesh>/<mirrored>`。同じ ID の区間は離れた描画を集計するときに合算する。1 フレーム当たり 2048 区間まで記録し、`ENGINE_GPU_PROFILE_SCENE=1` の `omittedDrawTimings` は各マップで上限を超えた区間数を示す。マップ全体の時間と画質・性能の比較には描画別計測を外す。

`ENGINE_GPU_PROFILE_SHADOW_STATISTICS=1` は Vulkan の `pipelineStatisticsQuery` が使える同期 Forward で、マップ単位の `shadowStatistics.maps` を記録する。各レコードは `lightId`、`face`、`size`、`result` と、`inputPrimitives`、`vertexInvocations`、`fragmentInvocations` を持つ。利用不可のカウンターは null。対応しないデバイスは `shadowStatistics.supported=false` を返す。再利用したマップにはクエリを発行しない。統計クエリの費用が混ざらないよう、時間の比較は統計を外した別走行で取る。

`ENGINE_GPU_PROFILE_COLOR_STATISTICS=1` は同じ Vulkan 機能で主ビューとオフスクリーンビューの不透明メッシュを数える。`colorStatistics.views` の各レコードは `passId`、`width`、`height`、`result`、`inputPrimitives`、`vertexInvocations`、`clippingPrimitives`、`fragmentInvocations` を持つ。追加の出力ビューポートとスキップしたビューは対象外。ビューの実ピクセル領域を分母にしてフラグメント起動数を比較する。計測時だけ有効な実験は [SDK の性能ガイド](../eng/binary-sdk/docs/render-performance.md#color-view-pipeline-statistics) を参照。

色ビューの `view-publication/<id>` はオフスクリーン描画後の画像遷移と形式変換の区間で、`view-offscreen-<id>` に内包される。`ENGINE_GPU_PROFILE_DRAWS=1` は分離された半透明パスにも `transparent-draw/<material>/<program>/<object>/<instances>/<face>` を記録する。追加ビューの色描画は `view-draw/<view>/<material>/<program>/<object>/<instances>/<face>`、同じ描画の深度先行分は `view-depth-draw/` で始まる同形式の ID で記録する。

切り分け用に `ENGINE_GPU_PROFILE_SHADOW_REBIND=1` は連続する同一材質の再 bind を強制する。`ENGINE_GPU_PROFILE_SHADOW_SORT=1` は提出済みのバッチをプログラム・メッシュ順に並べる。`ENGINE_GPU_PROFILE_SHADOW_OPAQUE=1` は名前付き材質の影から切り抜きフラグメントを外す。後二者は深度結果や画質が変わり得る比較専用の設定。いずれも `ENGINE_GPU_PROFILE_DIRECTORY` を指定した場合だけ有効。

`BeginPresent` で GPU1 の送信と完了が分かれるフレームでは、`draw-submit` と `draw-fence-and-commit` を個別に出す。両区間の間に実行したゲーム側の処理は producer の `totalMilliseconds` に含めない。呼び出し時に実際に残っていたフェンス待ちは `fenceWaits`、GPU のパス時間は `passes` に記録する。

## ローカル Forward のパス計測

Three の描画先をバッファから画像へ転送する場合、`target-copy/<resource>` はレイアウト遷移とバリアを含む区間、内側の `buffer-to-image/<resource>` はコピー命令の区間。どちらも書き込みパスの時間に含まれる。主色の mip 生成は `resolved-mips` で確認する。

`ENGINE_GPU_PROFILE_INTERVAL_DIRECTORY` と `ENGINE_GPU_PROFILE_PASS_WORK=time` を指定すると、合成パイプラインのパスとビューに `work-start/<id>`／`work-end/<id>` を追加する。既存の提出区間と同じ NDJSON へ記録し、1 フレームと 2 フレームの両方で既存のフェンスの後に取得する。親区間（全 Forward、主ビュー、影など）は内部の区間を含む。区間ごとのタイムスタンプの影響を避けてフレーム全体を比較するには、`ENGINE_GPU_PROFILE_PASS_WORK` を外す。

`ENGINE_GPU_PROFILE_PASS_WORK=statistics` はパス内の Vulkan 計数と発行した draw コマンドの件数を追加する。頂点・フラグメント・compute の値はシェーダーの起動数。入力 primitive 数はクリップ前の値で、対象の Forward メッシュでは三角形数に当たる。draw 件数は CPU 側で数え、indirect は発行単位で数える。親区間の計数は重複する Vulkan クエリを避けるため子区間から集計する。再利用された影の段は draw が発行されず、個別の区間も出ない。デバイス非対応や従来の色／影統計との併用では Vulkan 計数が null になる。走行を分けて time と statistics を採取する。
