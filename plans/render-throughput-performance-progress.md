# 通常描画のmetadata・有限性検査・submissionの軽量化

2026-10-06。通常描画のCPU allocationと同期を減らす6項目を実装し、隔離copy `artifacts/render-performance/workspace` のWindows CoreCLR／NativeAOTで限定検証した。通常Sourceへ反映し、実Consoleと新規SDKゲームでも確認した。[実行・所有契約](../spec/render-throughput-optimization-v1.md)、先行する[少チャネルBuffer・Guide直読](render-packed-guide-shadow-progress.md)、[一時Buffer共有・外側計測](render-transient-and-profile-progress.md)の品質と所有契約を維持する。以下は保存済み原reportの結果で、長期安定60やphysical scanoutの認証とは分ける。

## 実装と既定値

|項目|実装|選択・既定|
|---|---|---|
|1. 通常metadata|共有Drawでは公開Capture／Graph配列の生成を省略。私有Graph、JSON／canonical hash、immutable入力に属する情報を再利用する。公開取得は配列とPass内Accesses／Afterを独立copyする。現在Shadow hashの変更時はGraphを更新する。|軽量経路が既定。`ENGINE_RENDER_LEGACY_FRAME_METADATA=1`は比較専用。|
|2. AO／SSRの条件付きfetch|AOの投影範囲外Depth、SSRの未使用Hi-Zを既存の条件付きSamplingで省略する。UV／LOD／fallbackのfinite検査、AO16、SSR16＋4、初回hit／coarse fallbackを維持する。|公開`ScreenSpaceEffectsOptions.ConditionalEffectFetches`は既定`false`。今回のwall悪化から自動選択しない。|
|3. 一時Bufferのinline finite scan|物理slotで後から上書きされる出力だけをproducer直後に検査。最後のslot保持値は候補／明示診断で全float検査する。CPU明示検査もstagingを一括copyして全値を走査する。|新経路が既定。旧validator無しowned製品は従来の物理保持。`ENGINE_RENDER_LEGACY_TRANSIENT_SCAN=1`は比較専用。|
|4. Deferred source batch|Geometry／optional Shadow／Lighting／GuideをPrepare→Record→Completeへ分離し、同じcommand bufferへ記録して1 submitで完了する。共有instanceのhost writeを先行し、Postによる並べ替えはsource Fence後に行う。跨QueryPoolの時間は連続Bottom差で集計する。|source batchが既定。Postは別submit。`ENGINE_RENDER_LEGACY_DEFERRED_SUBMISSIONS=1`は比較専用。|
|5. Present context|2／3個のbounded contextが個別のbinary semaphoreとmaintenance1 Fenceを所有する。Fence退役後にだけ再利用し、draw Fence／source releaseは同期のまま。Resize／再接続／停止／破棄はdrainし、receipt保持は512件まで。|`Present()`の同期完了が既定。明示`PresentPipelined(..., contextCount: 2 or 3)`、Consoleは`--gpu-present-contexts 2\|3`。|
|6. G-buffer draw|保守的な画面cullingと、元instance index順の可視・同mesh／material連続runだけのinstancing。Shadowは元配列の全CastShadowを使い、camera外casterを残す。|新経路が既定。`Instanced=false`で個別draw。`ENGINE_RENDER_LEGACY_DEFERRED_DRAWS=1`は比較専用。|

通常画像readback／CPU画像転送は0を維持する。History／View／Motionのcommit、現在frameの保持、完全Capture／Inspect、候補失敗時の旧Renderer／Revision／warm Historyを維持する。品質設定、解像度、samples／steps、少channelの全float4 guard、公開資源形式、DPV512KiB／wire上限は変更していない。

## 限定検証

CoreCLR原本は `workspace/artifacts/core-v2`、NativeAOTは `workspace/artifacts/native-v1`。各RuntimeでDeferred109検査／6 Renderer、条件fetch95検査／18 Renderer、一時Buffer85検査／20 Rendererがpassed。6case性能matrixは各9検査／6 producer Renderer、Present 2／3 contextの専用試験は各Runtime・各context48検査がpassed。正常ケースはCreated＝Destroyed、live／allocation＝0、producer／consumerのNT／process handle回収を確認した。CPU canonical hashの83検査も `cpu-hash-core-v2/report.json` に保存した。

- DeferredのGeometry／Lighting／Guide＋Postは4→2 submit。代表Transient recipeのinline scanは5→1。全有限性検査の省略ではなく、上書き前flagと最後のslotを両方検査する。
- 元順を観測できるcoplanar fixtureは18→3 draw、可視14／不可視4。`Instanced=false`は14 draw。SortedDictionaryの元順を保つ `z-overlap-00..11` を使用した。
- cold／warm／移動／非instancedのColor、全保持Tensor、4 History、Depth、exact ObjectId、全G-buffer attachmentのbytesがlegacyと一致。移動・Refit・camera外casterを含む別Shadow比較でも全cascade Map／Color／保持値が一致し、Graphは受理した現在projection hashを示す。
- 上書きされるNaNと最後のslotのNaNを候補段階で拒否し、旧Revision／warm Historyを保持する。late readerによるslot共有拒否、旧owned fallback、公開snapshotのcaller mutation隔離も確認した。
- 条件fetchは64×48／65×49、cold／warm／移動の全保持値を比較した。実1080pでもAO occlusion／SSR hitを確認し、各Runtime内で両選択の要求RGBA hashが一致した。この限定一致を一般画質／全旧回帰の認証へ広げない。

## 実1080p・6case比較

同じowned Buffer Guide／AO16／SSR16＋4／Hi-Z／空間filter／4 History、同じ固定入力。各caseは2秒warmup＋3秒測定、opt-in profile有効、通常画像転送0。warmup終了と測定終了に既存Presentだけをdrainし、最後のdrain時間も回数／秒の分母へ含める。原集計は [CoreCLR summary](../artifacts/render-performance/workspace/artifacts/matrix-core-v1/summary.json) と [NativeAOT summary](../artifacts/render-performance/workspace/artifacts/native-v1/frame-throughput-probe/summary.json)。

|case|Core GPU平均ms|Core退役receipt/秒|Core frame p95 ms|Native GPU平均ms|Native退役receipt/秒|Native frame p95 ms|
|---|---:|---:|---:|---:|---:|---:|
|legacy|10.374|69.424|17.309|10.389|72.930|15.960|
|metadata|10.443|73.733|15.969|10.437|71.299|17.795|
|finite-scan|10.133|74.456|16.142|10.029|75.436|15.768|
|source-batch（既定）|10.175|75.497|15.757|10.113|77.442|15.041|
|present-2（opt-in）|10.261|75.079|16.028|10.195|74.572|15.908|
|present-3（opt-in）|10.128|76.537|15.374|10.150|49.299|51.892|

caseはmetadata→finite-scan→source-batchの累積変更、最後2行はsource-batchにPresent contextを追加する。AO／SSR条件fetchはこのmatrixへ入れない。2quadのmatrixはG-buffer culling／instancingの速度寄与を測っていないため、18→3 drawの別fixture結果と分ける。

|DrawSharedGpuFrame内・平均CPU allocation/frame|legacy|metadata|減少率|
|---|---:|---:|---:|
|CoreCLR|391,889 bytes|164,900 bytes|57.9%|
|NativeAOT|393,763 bytes|172,977 bytes|56.1%|

入力準備とIPCを除く当該threadのCPU allocation比較であり、VRAM削減量ではない。source-batchでもCore165,023／Native172,964 bytes程度。全caseの要求RGBA hashは一致した。Nativeのmetadata単独やPresent context追加はwall性能が一律に改善しておらず、Native present-3は49.299 receipt/秒まで悪化した。既定は同期Presentを維持する。今回のpeak pendingは1であり、実重複や3frame並列化の速度向上を認定しない。

maintenance1 FenceはPresent資源とsemaphoreの再利用を許す退役証拠である。`PresentCount`、receipt時刻、上表の回数／秒はphysical presentation／scanout完了の証明ではない。短時間平均60超も長期安定60とは分ける。

## 条件fetchの測定と失敗原本

同品質の別1080p比較では、CoreCLRのGPU平均10.415→10.157msに対し退役receipt/秒75.301→25.624、frame p95 15.343→104.983ms。NativeAOTもGPU10.052→9.907msに対し77.824→51.372 receipt/秒、p95 14.807→51.369msだった。GPU区間の小さな低下と全wall悪化を分け、原因を断定しない。`ConditionalEffectFetches=false`を既定に保ち、条件fetchは明示選択とする。

失敗runは成功へ置き換えていない。`core-v1/deferred-throughput-probe/report.json` は元ID順により期待draw数が合わなかった例外を保持し、fixtureのIDを修正して `core-v2` で再検証した。`present-core-v1-2` の `MOTION_IDENTITY_REQUIRED` は既存guardを維持してowned入力fixtureへ修正し、`present-core-v2-2/3` を成功原本として分ける。既存DPV製品とfixed Shaderを使い、品質許容やvalidatorを緩めていない。

## 再現入口と残務

`eng/verify-render-throughput.ps1 -OutputDirectory <new> -ProductDirectory <built-probe> -ShaderDirectory <fixed-shaders> -EngineRoot <engine-root> -GuidePackage <owned-buffer-guide.dpv> -ShadowPackage <owned-cascade.dpv> -Runtime CoreCLR|NativeAOT [-Present]`。Buildは別工程、GPU／Buildは排他。`commands.json` に実PID・引数・exit codeを保持する。使用したGuideは `artifacts/render-packed-guide/final-core-v1/guide-buffer-probe/buffer.dpv`、Shadowは `artifacts/render-shadow-projection/integration-core-v2/shadow-projection-values/deferred-cascade/current.dpv`、fixed Shaderは `artifacts/render-resources/shaders-v1/a`。

6caseは `frame-throughput-probe --payload <owned-buffer-guide.dpv> --output <new>`、Present contextのresize／reconnect／同期API復帰／診断境界は `present-throughput-probe producer-pipelined --payload <owned-buffer-guide.dpv> --contexts 2|3 --output <new>` で確認する。後者はMotion identityを持つ公開fixtureを渡す。環境変数のlegacy比較値は試験後に元へ戻す。

## 通常SourceのConsole／SDK統合

通常Sourceへの描画差分は `artifacts/render-performance/integration-source.json` に記録。並行作業のLearning Walk Sourceと索引は保持した。Sample／SDKへprivate identity hashの再利用を接続し、公開CLI／起動scriptから `--gpu-present-contexts 2|3` を渡せる。CoreCLR Console本体のBuildはwarning／errorとも0。CLIの選択・拒否・SDK生成・script構文は7検査がpassed。

|実Console・ゲームRuntime／context|結果|確認範囲・原本|
|---|---|---|
|Sample CoreCLR／3|30検査passed|1080p／Resize／Runner再起動／Texture Reload／失敗Build時の旧版保持。`console-main-core-v1/report.json`。|
|Sample CoreCLR／3・Bloom／FXAA|10検査passed|2秒warmup＋8.002秒で512 Tick／Fence receipt、63.983回/秒、gap p95 19.023ms／最大22.641ms、100ms超0。通常画像readback／CPU画像転送／診断0。3 consumerすべて回収。`console-main-memory-v3/report.json` と `gpu-memory-performance.json`。|
|Sample NativeAOT／2・Deferred|51検査passed|4 History／同G-buffer／保存・別PID cold復元／非advance診断／Resize／Asset Reload／再起動／失敗候補保持。3 consumer・14 Present、全GPU／NT資源回収。`console-main-native-v1/report.json`。|
|新規SDK v2 CoreCLR／3・Deferred|51検査passed|通常CLIで生成した `sdk-v2-main/PipelinedGate.csproj` を使用し、同じ統合経路・3 consumer・14 Present・全回収。`console-main-sdk-v1/report.json`。|

Console原本はすべて `artifacts/render-performance/<run>`。Core／Nativeの速度を異なるScene間で比較していない。Memoryの8秒結果はBloom／FXAAで、AO／SSR／Cascadeを含む全制作Sceneの安定60を意味しない。Native／SDKの51検査は性能測定ではない。Console本体のNativeAOTとSDKゲームのNativeAOTは今回別受入として残す。

Memory初回／再試験 `console-main-memory-v1/v2` は、最後のconsumer数assertionだけfailedのまま保持した。全4接続のnative回収は正常で、追加接続の原因はPlayでの余分なexact Runner再構築だった。`SourceFiles` のWindows絶対path順と保存済みcanonical相対path順を `SequenceEqual` しており、`Samples.PhysicsMutable`／`Samples.PhysicsMutableController` の前後関係が逆転していた。`SourcesMatch` の両側をcanonical Path ordinalに揃え、hash／bytes／集合検査を維持した。修正後v3はPlay追加switch0、consumer期待数3の元assertionでpassed。基準を緩めていない。

既存Consoleのdevelopment lockに欠けていた内部Project（Physics、Native側Development）を補い、両Runtimeのlocked restoreを確認した。外部packageのversionは変えていない。誤った入力pathのCPU hash初回失敗と、Native wrapper外側の古いLASTEXITCODE誤判定も原logを保持し、実子processのexit codeと分けた。

長期安定60、別GPU／Target、一般品質／DF5、全旧回帰、CI／正式保存点は別受入。複数frameのproducer並列化、Postとsourceのinstance storage分離、専用描画threadは今回の実装範囲に含めない。
