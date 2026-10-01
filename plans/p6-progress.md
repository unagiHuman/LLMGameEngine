# P6 W65〜W76 Windows先行の進捗

2026-10-01にユーザー依頼でP6へ着手、2026-10-02（日本時間）更新。基点Source `4f2dfd4`。保存Source `7cb0996c349fb5ea92c841ae2a48e24b29b16802` のWindows x64 CoreCLR/NativeAOT fresh clone・実GPU・同Source hosted CPU CI、独立原データ監査、全ZIP照合まで成功した。Windows先行分の受入と保存を完了。原計画の全Target受入は未完了。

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

## 保存Sourceの実行結果

|対象|結果・証拠|
|---|---|
|受入Source|`7cb0996c349fb5ea92c841ae2a48e24b29b16802`。修正後のCourse単独両Runtime実GPU試験も成功|
|fresh clone|`eng/verify-clean.ps1 -Gpu`成功。新Source bundle、新SDK/Slang展開、空NuGet cache、生成物持越しなし。同じPC上の再現|
|ローカル保存先|`artifacts/windows-foundation/p6-clean-20261001-150939-199/`。原`reproduction.json`/全execution/Source bundleのパスとbytesを保持した安定コピー|
|全体|schema8、26 commands/13統合検査。W3/数値/Foundation/GameView/Course/Repository/Diagnostics/Reload/P6が成功。負例は期待した失敗として別保存|
|P6統合|46 commands/502検査、GPU/game成功。性能は固定測定fixtureで目標達成|
|P6各Runtime CPU|Rendering65検査、Gameplay343検査。Physics480行（3case×160）、Game全State160行、Save64/別PID再開/v1移行、公開template実build/startを保存|
|P6各Runtime GPU|85検査/17capture。実Color/Depth/ObjectId/shadow/PNG、barrier/native binding/fence/資源回収、PBR/skin/instancing対照|
|UI/配布|両RuntimeとNativeAOT配布版の実hidden Win32操作、全512×512 GameView RGBとGPU整数2倍拡大の一致、native control画像、PCM完了、live保存→別PIDの全State復元|
|CPU CI|[36881989751](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36881989751)成功、同Source。P6は35 commands/328検査。取得原本は`artifacts/windows-foundation/p6-ci-36881989751/`。GPU/UI/audioは未実行|

最終freshのprepared extractionは各Runtime allocation0、GPU p95はCLR0.159200/AOT0.156576ms、whole Capture p95はCLR13.0638/AOT10.9522ms。32sampleの実query/monotonic tick・Frequencyと32warmup/256sample全allocation列を保存した。Desktop/MobilePreviewのshadow ROI差は遮蔽0.3882352941、非遮蔽0。固定小sceneの試験であり、全game/UI/診断処理のCPU/GC/60fps予算、Mobile性能、driver全memoryやvalidation layerは未認証。

独立監査でSource384fileのGit原byteとScope SHA256 `357d2f92082585b20159bcd16076327182911309eb8c0cea0dfefd7452c6a048`を確認した。fresh/CI execution原filesは11,123/8,371、欠落・余剰・SHA/size不一致0。同じSourceのCPU raw111file/6,451,206byteと新Shader10fileは全文一致。NativeAOT実binaryやPID/Build/EnC transactionなどhost固有metadataは各run原本と参照関係を検証し、binaryのcross-host bit再現とは称さない。CIのdotnet host exe原byteは保存されておらず、ローカルの同名パスで代用しない。

P6の採用独立監査は40件/60,353検査＋最終結合150検査、全成功。`artifacts/windows-foundation/p6-independent-20261001-122652/final-adopted-audits-7cb0996.json`（SHA `ebafc7dbed62ecf3771ce4aa49b1f4c81405b08c740aad70b2411ac274917e31`）と`freeze.json`（SHA `d580564e74aff8149cc1ab708f44d818f10fc56143bd9474546f39bdc26cb1e1`）で138file/77,675,005byte（freeze自身を除く）を凍結した。追記しない。数学6fileの事前method manifest、旧W28凍結47fileも変更なし。

旧回帰と保存物の別独立監査は8正式監査＋13結合検査、85,272検査成功。W11/W20/W28の同Source CI比較、全19,494 execution原fileを確認した。`artifacts/windows-foundation/p6-regression-audit-20261001-142433-467/final-summary.json`（SHA `31b08d3ca01eed1b04c84eff0949b316d7a10b1f36bf7318ff874f2caf755fe0`）、`freeze.json`（SHA `25653cea18952d56794bf6d49005cab7480c2449da33fa92f5a9cbd4a0ca0d01`）で68file/74,874,170byte（freeze自身を除く）を凍結した。追記しない。修正前Source/CI、欠けた旧helper補助fileの失敗と補完を別履歴として保持し、正式成功へ混ぜない。

証拠保存先は`artifacts/windows-foundation/archives-p6-7cb0996-20261001-155349-577/`。4 ZIP全19,713fileのdecompressed streamと実再展開でSHA/size一致、元4root全file不変を確認した。検証用再展開も保持。`archive-content-validation.json`（4,679,170byte、SHA `4b7423855029132d9adcfa9819cb8333001725aeb24fe7b49fffeb892f383c44`）へ全entryを記録する。各audit ZIPはfresh/CI両方を含み、host別の監査フォルダーではない。CI ZIPのSource bundleはローカルfresh原本のコピーで、CI生成物とは称さない。SDK/cacheを含めず、ローカル保管とGitHub Source保存の範囲。外部長期backupは未整備。

|ZIP|files|bytes|SHA256|
|---|---:|---:|---|
|p6-local-windows-gpu.zip|11,131|230,383,302|`44ce8d0f04a2b67fe05990a4d1168f1e153d9b7dbad68d0fbc4e89c082f019bf`|
|p6-hosted-cpu-ci-36881989751.zip|8,374|222,823,512|`3c01f6591be49097b823e1298822adfa024573c293fe9b68f3ca503f403fb5ef`|
|p6-production-independent-audit.zip|139|4,328,602|`a07c4262e5ed90e8cdc6b763bd4ccc03946e8e61f81150753a5c27ef67100b10`|
|p6-regression-independent-audit.zip|69|6,010,829|`8c52a1a0c2b53e49a6514e25836bf54d0bf442aba2eb2467fa8fa88527167a5a`|

Forwardの17captureは凍結したPBR/skin/depth/shadow基準、game UIは実GPU→native全RGB・全17UI transition・raw input・PCM sampleを照合した。game State→Depth/ObjectIdの3補助監査はSourceから導いたcamera/geometry参照であり、事前oracleや承認画像baselineの代用にしない。CI routes旧adapterが同名dotnet pathをローカル実体として比較した26失敗は保持し、hostを区別したv5と保存metadataの結合を採用した。waveOut handle close結果、外部PCM収録/聴取、cache実reparse、物理device、人間の操作性は未検証。

共有作業ツリーには別途`spec/p6-development-integration-acceptance.md`と既存2資料への未commit追記が現れたため、その編集を保持し、保存Sourceだけのclean checkpoint `.cache/p6base2/`から原verify-cleanを実行した。追加の開発Console/Reload統合はこのSourceの受入結果に含めない。凍結受入の原SHAは保存Source側で確認する。共有作業ツリーの未commit変更を含めた検証とは区別する。

## Gravity Gateの起動

プロジェクトルートでPowerShell 7を使う。実検証済みの配布候補にはShader・Content・実Module source copy・ライセンスを同梱した。

```powershell
& './artifacts/windows-foundation/p6-clean-20261001-150939-199/execution/p6/distribution/Samples.GravityGate.exe' --output './artifacts/play/gravity-gate-7cb0996'
```

Startで開始。左右キーで球を動かし、Gでゲートを操作して青いゴールへ進む。PauseからSave/Load、Optionsでゲーム音量・mute・描画品質・移動キー設定を変更する。音量はこのゲームのPCMにだけ適用する。InspectorはSphere/Gate/Goalの選択時field/sourceと実source snippetを表示する。継続的なState追従は未実装。実controller接続、可視UIの人間操作、聴取は後続確認。

保存Sourceの再現はclean checkoutで`eng/bootstrap.ps1`、`eng/bootstrap-shaders.ps1`、`eng/verify-clean.ps1 -Gpu`を実行する。通常の`eng/verify.ps1 -Gpu`は現在の作業ツリーを対象とする。P6だけの再検証は`eng/verify-p6.ps1 -Gpu -OutputDirectory <新しいworkspace内の証拠directory>`。配布candidateから承認済み画像baselineへの採用はまだ行っていない。

W29〜W64の汎用Physics/G5、Metal/Mobile/XR/G6は未実装・未認証。P6のWindows先行結果と全Target G7は分ける。[技術判断](../adr/0007-p6-windows-production-foundation.md)を参照する。旧G2の実LLM/token/人間/first-cause指標、log負荷≤5%未達、他Target・可視人間操作も引き継ぐ。
