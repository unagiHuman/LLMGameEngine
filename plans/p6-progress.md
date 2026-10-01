# P6 W65〜W76 Windows先行の進捗

2026-10-01。ユーザー依頼でP6へ着手。基点Source `4f2dfd4`。Windows先行実装と候補統合試験を進めている。保存Sourceのfresh clone・hosted CIの正式受入はまだ未取得。

[試験前受入](../spec/p6-windows-acceptance.md)と[契約詳細](../spec/p6-contract-details-v1.md)、`tests/p6/fixtures-v1.json`と`contract-details-v1.json`を実装前に凍結した。保存場所は`artifacts/windows-foundation/p6-preimplementation-20261001-121949-202/`、補遺は`p6-preimplementation-details-20261001-122835-136/`。独立レビューで整数接触・PBR/skinの参照値を固定し、原計画と旧goldenを変更しない。

2実装laneで描画とgame/SDK、rootで検証統合、別laneで独立レビューを進める。GPU操作はroot排他。CPUの新公開module、Vulkan forward、Windows adapter、別Gravity Gate project/templateを追加する。

|週|Windowsで追加した範囲|原計画との差・未確認|
|---|---|---|
|W65|Graph検証/compiled順序/lifetime、実Vk barrier/fence、pass/last writer/provenance|単一queue・一frame同期。alias/async computeなし|
|W66|opaque metallic-roughness、GGX/light/tonemap/sRGB、Slang208byte reflectionとC# binding|material-only glTF、明示1texel resolver。一般mesh/node/image import、IBL/transparencyなし|
|W67|shadow512 PCF3と128 tap1、ON/OFF・Ground ROI対照|MobilePreviewはWindows品質設定。Mobile実機なし|
|W68|CPU2joint/clip2key/interpolation/blend/inverseBind、post-skin実GPU geometry|floatは表示用。汎用animation/skeleton/Physics統合なし|
|W69|source/importer/settings/deps/domain/target cache、破損拒否、bounded stream|同期公開primitive。非同期/大規模GPU streamingなし|
|W70|prepared extraction/cull/stable sort、3 draw→1実indexed instance draw|固定小sceneのCPU/GPUを測る。全game/world予算は未認証|
|W71|title/play/pause/options/goal、Win32 controls、整数InputTape/raw packets、XInput/touch adapter、PCM waveOut|hidden自動操作と合成keyboard/touchを明示。物理device/human/可聴評価なし|
|W72|Scene/Prefab typed overrides、strict fullState/save、v1→v2と別PIDのsuffix復元|固定1sphere GameState/schema。一般World Snapshotなし|
|W73|別game project、公開4project API、static registry、テンプレート生成、CLR/AOT実build|固定State schemaとmigration。game独自schema/serializer拡張なし|
|W74|実Color/Depth/R32 ObjectId/PNG、candidate bundle hash、独立対照、readonly compare/adopt拒否|実承認baselineは未作成。他GPU/Target toleranceなし|
|W75|Object ID選択→field/source/実source snippet/code jump、pass profiler/resource表示|選択時snapshot。汎用debugger/継続Inspector更新なし|
|W76|Gravity Gate限定物理ゲーム、開始→112Tick clear、保存復元、NativeAOT配布候補|人間の操作性・可聴性・他Targetと全G7は未確認|

候補 `artifacts/windows-foundation/p6-integrated-20261001-135754-538/` は43 commands/447統合検査で成功した。両Runtime CPU、別PID復元・v1移行、公開APIだけの別生成game、実GPU17 capture/各85検査、candidate画像比較、live保存別PID再開、配布版の既定Shader/UI/PCMを通した。formal Source acceptanceではない。
検査後の目視でhidden PrintWindow BMPが黒一色と分かり、実HWNDのWM_PRINT/WM_PRINTCLIENTと個別native child control描画へ修正した。固定512×512 GameViewの全RGBと実GPU RGBAの整数2倍拡大が一致し、caption/rect/実描画・State保持も保存する。NativeAOTのprepared extraction測定40byte/goal未達は保持したまま、同じ測定経路を32warmupで初期化する方式に整理した。閾値変更やallocation差引きはしていない。

修正後の最終候補 `artifacts/windows-foundation/p6-final-candidate-20261001-141456-629/` は46 commands/502統合検査成功、性能は固定測定sceneの目標達成。両Runtimeの抽出allocation0、GPU p95はCLR0.165952/AOT0.161472ms、whole Capture p95はCLR14.0115/AOT15.2978ms。whole Captureはscene/binding/validation/preparation、command/submit/fence/query/readbackを含み、PNG・SHA・保存I/Oを除外する。raw CPU開始/終了tickとFrequency、actual GPU UInt64 query ticks/period/bits、32sample全列を保存した。全ゲーム/UIの60fps認証とは区別する。

最初の保存Source `524a7d5` の新規clone `clean-20261001-141925-103` と [CPU CI 36875373542](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36875373542) は旧W3のlocked restoreでNU1004となった。新共有Rendering参照を追加した旧4projectのlockへの反映漏れを修正し、package版は変更せずProject dependencyだけ更新する。Diagnostic RunnerのBuild metadataにも実transitive Rendering.dllを含めた。失敗runを保存し、修正したSourceのfresh clone/CPU CIで再確認する。
修正Source `a5ff4df` のclone `clean-20261001-142631-902` はW3/数値/Foundation成功、旧GameView harnessのapp file数11という旧期待で停止した。実12fileを要求し、追加Rendering.dllの必須存在と全実byte hashを維持する。CourseとDiagnostic harnessの同様の宣言も対応し、旧画像/State goldenや性能目標は変更しない。
`b40b724` のclone `clean-20261001-143626-903` はapp全12fileのhashを通した後、harnessのculture sortとproducerのOrdinal sortの違いでBuild aggregate hashが不一致となった。新旧Rendering名で初めて順序差が生じたため、validatorをproducerと同じOrdinal比較に統一し、duplicate名も拒否する。原hash preimageや保存物を正規化しない。
`9a330a5` のclean checkpointからのclone `clean-20261001-145845-076` はGameViewまで成功し、Course内の旧app file数11の自己検査で停止した。Course内部も12fileと必須Rendering.dllを要求するよう修正する。全State/画像/depth試験は元の値を維持する。別途編集中の資料を保持するため、保存commitだけのclean checkpointを起点にし、原verify-cleanを変更せず新規Source bundle/SDK展開/空cacheで再現する。

W29〜W64の汎用Physics/G5、Metal/Mobile/XR/G6は未実装・未認証。P6のWindows先行結果と全Target G7は分ける。[技術判断](../adr/0007-p6-windows-production-foundation.md)を参照する。旧G2の実LLM/token/人間/first-cause指標、log負荷≤5%未達、他Target・可視人間操作も引き継ぐ。
