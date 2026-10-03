# 新ゲームの開発Console・Reload統合

2026-10-03の最新追加依頼でログ改善3点を実装し、[ログ出力の進捗](log-output-progress.md)へ結果を記録した。Preview原本を3本へまとめ、typed Telemetryと旧Runnerの全State差分/返信前commitを使う。両Runtime/SDK生成ゲームの主要操作・完全復元・実Killと12 Renderer正常Disposeを確認。CoreCLRのlog5%と全5秒窓60表示は未達を保持する。既存の正式保存点とは区別する。

2026-10-02（日本時間）。ユーザーの追加依頼で、P6のGravity Gateと公開SDK生成ゲームへ開発操作・Reloadを接続する。[追加受入](../spec/p6-development-integration-acceptance.md)と詳細補遺v1〜v6を実装前または該当変更前に固定した。既存P6の保存Source `7cb0996` と旧検証は保持する。

保存Source `03c31864ca45334f20d5c69367f7d7bbc43a38b2` で、Windows x64のfresh clone両Runtime・実GPU・開発Consoleと[同Source CPU CI 36928867563](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36928867563)が成功した。現在の確認範囲で進行を止める重大な機能不具合は検出していない。

2026-10-02のユーザー指示「重要なバグや懸念点がなければ次に進みたい」に従い、追加の全保存物再監査・複製・統合凍結・ZIP作成は後回しにした。機能確認の成功と、未完の追加保存監査を区別する。以下の開発操作を使える。

- 別Runnerを操作するWin32開発Console。対象project、Play/Pause/Step/Reset/Capture、Object ID選択、Inspector、Source jump、RenderGraphとPass時間を表示する。
- 完全なGameSave、入力Tape/pending、編集Scene、実行Scene、Data/Code/Render epoch、journalを含むSnapshot。旧Runnerを保持したまま候補を構築・復元・検証して切り替える。
- 型付きData transactionとUndo、停止中の非進行境界と次Tickでの適用。不正な候補は旧Stateを保持する。
- CoreCLRは既知のgoal判定methodに実MetadataUpdaterを適用する。NativeAOTおよび対応外変更は実再ビルドと別PID復元を使う。型/layoutの一般変更は未対応。
- 対応Mesh、1texel Texture、固定Forward Shaderの実Vulkan更新。Fence完了後に旧資源を回収する。不正なSPIR-V/reflection/mesh/texture、実Shader compile失敗を拒否する。
- SDK v2の生成ゲームを公開ProjectReferenceから構築し、同じ開発経路で操作する。既存SDK v1と通常Buildは維持する。

先行試作ではCoreCLRの505検査が成功し、NativeAOTの反復で同一asset候補を誤って要求して失敗した。その後A/B変更へ修正した。候補CIのPID key型不一致・OSのPID再利用を取り違えるdriverも修正し、PID・generation・launch/Ready clockでinstanceを結合した。旧成功・失敗・reader修正の履歴は保持する。

旧fixtureと受入SHA、実PID・全Build file SHA、Source scope、request/replyと各操作のbefore/after、raw clock、GPU planes・native resource ledger・Frame key、実BMPを保存した。候補を完全復元してReadyを確認してから切り替え、compile/契約不一致時に旧Runnerを保持する。自己整合していても別modeの候補を拒否する対照も確認した。

## 機能確認の結果

同Sourceの新規clone `clean-20261001-232711-252` で一括 `eng/verify.ps1 -Gpu` が成功した。全体は27 commands / 14 checks / 28,331保存artifact。追加統合は26 commands / 72 checks / 3,144通信観測を記録した。機能reportと性能reportは別判定。

|ゲーム / Runtime|実GPU・Console検査|結果|
|---|---:|---|
|Gravity Gate / CoreCLR|1,033|成功|
|Gravity Gate / NativeAOT|925|成功|
|SDK v2 / CoreCLR|1,033|成功|
|SDK v2 / NativeAOT|925|成功|

- 全4ケースの独立State/physics/history/Code/Source/PID監査は4,588,486検査、同Source CIの4ケースは2,803,704検査で失敗0。各ローカルケースの59 Readyを全て対象にした。
- 実GPU保存物の監査は3,380フレーム、221,511,680 plane pixels、32 groups、Asset要求248件（正常232・拒否16）で欠落0。通常終了時のlive資源0と、意図的なprocess終了でowner Disposeを観測できない場合を区別する。
- 保存raw clockからの性能再計算は7,852検査で失敗0。旧P6の36 raw rolesは27,979検査、ローカルW28の既存helperは34,193検査で失敗0。
- CPU CIはsuccess。アップロード保存物21,766 files / 6,336,509,319 bytes、Source473 filesと報告artifactのSHA/size照合に差異0。CIのGPU/UI/audioは未実行。

## 性能と改善課題

操作・ゲーム・Runtimeごとに20warmupを除外し、32以上のsampleからnearest-rank p95を求めた。以下は事前に固定した負荷条件での同PCの1回の再現結果であり、あらゆる並行負荷での保証ではない。

|ゲーム / Runtime|Data p95 ms|Asset p95 ms|Code p95 ms|復元・切替 p95 ms|
|---|---:|---:|---:|---:|
|Gravity Gate / CoreCLR|197.6913|173.6540|220.8211|2163.1162|
|Gravity Gate / NativeAOT|132.3916|183.7757|非対応|932.7512|
|SDK v2 / CoreCLR|154.5125|162.4292|177.3744|1877.9822|
|SDK v2 / NativeAOT|174.4985|174.2635|非対応|910.5974|
|事前予算|200|2000|5000|15000|

対応14区分は予算内。Dataは37、Assetは38、CoreCLR Codeは33、復元・切替は35測定sample。NativeAOTの動的Code更新2区分が非対応なので総合performanceStatusは `partial` を維持する。Build/publish、cache reuse、CPU modeで省略するGPU操作、sample不足のCode系列は別scopeであり、上表へ成功として加えない。

最初の同Source fresh run `clean-20261001-212812-796` は機能確認を通過したが、Gravity Gate NativeAOTのData p95が219.3158msで200ms予算を超過した。原因は未特定。そのrawと独立監査の未達判定を保持する。Source・fixture・ケース順・warmup・最低sample数・予算を変更せず、重い並行監査を止めた再現を1回だけ事前記録して実行した。初回の置換や原因特定とは扱わない。今回のCoreCLR Dataも197.6913msと余裕が小さく、改善Backlogに残す。

Asset cacheのatomic `Directory.Move` がAccess deniedで失敗したため、Windowsの限定HRESULT5/32/33のみ最大6試行とした。要求sleep合計は775ms。全試行が失敗すれば構造化失敗としてpendingを残し、既存cacheを保持する。key/manifest/cooked bytesは変更しない。実HANDLE対照でWin32 32からの回復・6試行打切り・既存target183の即時拒否を実測した。5/33の実回復と元失敗の原因は未証明。775msはIO/OSを含む実時間上限ではない。属性読取のみの最初のHANDLE対照はrenameを妨げず失敗し、そのrawも保持した。

## 保存と後回しにした作業

原記録は上書きせず、次の場所で保持する。以下の監査/保存フォルダは `artifacts/windows-foundation/` 以下。

|場所|内容|
|---|---|
|`clean-20261001-232711-252/`|同Source bundleとfresh cloneの親記録・実行保存物。実行原本は `.cache/repro/clean-20261001-232711-252/artifacts/reproduction/`|
|`p6-dev-ci-36928867563/`|成功CI metadata、全ダウンロード保存物と照合結果|
|`p6-dev-independent-20261001-160611/`|新runの `controlled-03c3-232711-*` 独立結果と旧失敗/reader修正履歴|
|`p6-dev-gpu-formal-controlled-03c3186-20261001-232911-340/`|凍結済みGPU監査。summary SHA `419350c171cd2261270e2b34a89a6dee41a1f4f2fa06880479bd35bca34f33d7`、freeze SHA `0bd0a40a5d344bf538e5278e8870dbcfccb73413726e01cf0e721a1622b8c984`|
|`p6-dev-regression-20261001-200208-755/`|旧helper・原raw回帰結果・パス置換計画と失敗履歴|
|`p6-dev-controlled-fresh-preparation-03c3186-20261001-224733-895/`|再現開始前の条件固定。SHA `7626684eaffc70b4e8f50caaa72841240b21811934aed3219f09e22666b5571e`|
|`p6-dev-clean-20261001-212812-796/`|初回性能未達を含む原byte保存。新runの採用先とは区別|

ユーザー指示で、新runの全tree/Git/artifact再監査、追加stable copy、CI bundleの最終結合、最新counterの独立全join、旧whole回帰の残り、統合formal freezeと4 ZIP作成は未完のまま後回しにした。CI W28 readerの未生成top読取によるENOENTと、停止した監査も保持し、Runtime不具合や完了として扱わない。ローカル保存は外部バックアップ完了を意味しない。

## 今後の検証運用

通常は変更に対応する受入scriptを1回実行し、状態破損・重大な資源漏れ・実用上の支障がなければ次の実装へ進む。性能未達は条件・実測値・影響を改善Backlogへ残し、超過だけを理由に開発全体を止めない。一括 `eng/verify.ps1 -Gpu` とfresh cloneは広い変更や段階の節目で実行する。全SHA再監査・複製・ZIP再作成を毎回の進行条件にしない。既存証拠を保持し、未実行は明示する。「実装済み」「主要経路確認済み」「正式受入済み」を区別する。

Windows x64の限定契約が対象。人間の可視操作性、DPI/accessibility、実controller/touch、音の可聴評価、他GPU、Metal/Mobile/ARM64/XR、一般World Snapshot・game独自State schema、W29〜W64の汎用Physics/G5・他Host/G6、全Target G7は後続。DeviceLost・Fence待機失敗の故障経路は未実測。W20の実LLM/token/人間時間/first-cause指標とlog負荷≤5%も未達を引き継ぐ。

## Consoleの起動

プロジェクトルートのPowerShell 7で実行する。必要な固定SDK/Shaderを準備し、locked restoreとBuild後に可視Consoleを開く。ウィンドウを閉じるまでscriptは待ち、実PIDと選択したproject/input、stderr、操作とcaptureを新しい`artifacts/development-console/open-<UTC>/`へ保存する。

```powershell
pwsh -NoProfile -File .\eng\open-development.ps1
pwsh -NoProfile -File .\eng\open-development.ps1 -Game SdkV2
pwsh -NoProfile -File .\eng\open-development.ps1 -Runtime NativeAOT
```

既存SDK v2 projectは`-Game SdkV2 -SdkProject <workspace内のcsproj>`、既存入力Tapeは`-InputFile <workspace内のjson>`で選ぶ。入力指定を省略すると固定試験Tapeを生成し、Play後にその記録入力を進める。Console上のProject欄とOpen gameでも対象を切り替えられる。Inspectorのgate操作はRuntimeのEnabled編集、Undoは直前の対応transactionを逆適用する。Resetは保存した編集Sceneへ戻す。Hot goal 4はCoreCLRの対応method変更、Build goal 4は実再ビルド/復元を行う。NativeAOTのHot操作は非対応診断を返す。

追加範囲だけの確認は新しい出力先を指定して `eng/verify-development.ps1 -OutputDirectory <新run>` を使い、GPU確認が必要なら `-Gpu` を付ける。段階の節目では一括 `eng/verify.ps1 -Gpu` に含める。通常はlock更新を行わない。

## 2026-10-02：毎Tickの描画・転送待ちの改善

ユーザー依頼により、Consoleの再生を実時間の64Hz目標で最大16 Tickずつ進める`advance`へ変更した。全Tickの入力・raw物理・command journalを保持し、最後の状態だけを描画・転送する。Simulation/GPUは引き続きRunnerの単一所有スレッド。詳細・記録形式・復元上の注意は[固定Tick再生](../spec/development-realtime.md)を参照する。

[今回の結果](../artifacts/development-console/realtime-20261002-batch-v2/report.json)で、単独Tickとの全状態・履歴一致、Data、goal/入力終端、範囲・拒否保持の専用CPU確認が両Runtime各30項目成功。実GPUはSample CoreCLR/NativeAOTとSDK v2 CoreCLRの3経路、各7項目で再生、Pause、Capture、Texture更新、実再ビルドと最新バッチSnapshot/frame復元を確認した。

|条件|112 Tickの実時間|Simulation TPS|新フレームのWM_PAINT/秒|遅延最大Tick|
|---|---:|---:|---:|---:|
|Sample CoreCLR|1.8318秒|61.14|7.64|13|
|Sample NativeAOT|1.9236秒|58.22|10.40|9|
|SDK v2 CoreCLR|1.8686秒|59.94|8.03|11|

目標のSimulation時間は112/64=1.75秒。最後の状態を描画・転送・受信して停止するまでの時間を含む短い記録入力再生の測定であり、持続64 TPSや物理モニターのPresent FPSを認証したものではない。以前の既存Sampleセッションは連続tick返信約9.66回/秒でゲーム時間も同じ速度だった。条件の異なるセッションを同一の厳密benchmarkとは扱わない。今回ゲーム時間の遅れは縮小したが、60FPS表示は未達。

CoreCLRの初回再生では返信約2.9MB、全要求約94〜156ms、Serverの候補・描画・公開区間約39〜87msだった。表示側には全Visual payload/状態/画像のJSONコピー、画像readback、転送と完全検証が残る。次の性能改善候補は通常プレビューの転送・診断量を減らし、完全取得を明示操作へ寄せる設計。描画スレッド追加だけではこの負荷はなくならない。今回追加の実装・再測定はここまでとし、性能Backlogとして残す。

初回`realtime-20261002-batch-v1`は専用CPUスクリプトのCoreCLR Hot Reload環境変数不足で停止した。既存Consoleと同じ`DOTNET_MODIFIABLE_ASSEMBLIES=debug`を子プロセスへ設定し、別runのv2で確認した。失敗結果は保持した。実行は基点HEAD `903d629`上の変更を含む作業ツリーBuildで、各SourceScope hash/実Buildをrunに記録した。通常の主要経路確認であり、fresh clone/hosted CI/全旧回帰/正式保存点の受入は今回実行していない。

再現は `pwsh -NoProfile -File eng/verify-realtime.ps1 -Gpu -SdkV2`。次のCLI `project open`では今回のConsole再生方式を使用する。

## 2026-10-03：通常プレビューの転送・検証量を削減

ユーザー依頼「次よろしく」により、通常再生専用の`previewAdvance`と`DevPreviewReply`を追加した。GameStateとColor、識別子・hash・timingだけを返し、Visual payload、入力Tape/journal、Depth/ObjectId、Source/provenance、全native観測の返信を操作時へ移した。Rendererは検証済みのMesh/MaterialをVisual manifest/RenderEpochごとに保持する。単一RunnerによるSimulation/GPU所有を維持し、描画スレッドを増やさずに行った。Consoleは返信完了通知でUIを更新し、BGRA変換を画像受理時の1回へまとめた。詳細は[軽量プレビューの契約・復元上の注意](../spec/development-preview.md)。

Pause・Capture・編集・Reload・オブジェクト選択/Sourceは最新の完全Snapshot/frameへ同期してから実行する。Previewは別hash domainとframe counterで保持し、完全Checkpointとして復元しない。Renderer内部のDepth/ObjectId/shadow readbackは既存経路のまま。新規SDK v2 glueを更新し、非対応の既存glueは従来advanceへ戻る。

[主要経路run](../artifacts/development-console/preview-20261003-v1/report.json)は成功。新CPUの全Snapshot・履歴一致、Data fallback、goal/入力終端、範囲・拒否・候補独立性が両Runtime各36項目、共有経路の従来advanceも各30項目成功した。実GPUはSample CoreCLR/NativeAOTとSDK v2 CoreCLRの各23項目で、実Win32再生、完全取得、Pause/Capture/Source・選択、Texture交換、実再起動の全状態保持、意図的なcompile失敗で旧ゲーム保持を確認した。不正返信11種と正常対照は純粋なbinding検証で、実Physics/GPU実行の証拠とは分ける。

|条件|112 Tickの実時間|Simulation TPS|新フレームのWM_PAINT/秒|遅延最大Tick|平均Preview返信bytes|
|---|---:|---:|---:|---:|---:|
|Sample CoreCLR|1.8028秒|62.13|30.51|5|353,067|
|Sample NativeAOT|1.7834秒|62.80|31.40|3|353,069|
|SDK v2 CoreCLR|1.7852秒|62.74|30.25|5|353,068|

返信は前回の約2.9MBから約0.35MBへ減った。描画回数は前回の約8〜10回/秒から約30〜31回/秒へ改善したが、60FPSは未達。今回の計時はgoalのPreview受理までで、完全診断取得は区間外。前回の最終完全返信までの計時とは条件差がある。同じ112 Tick入力の短時間観測であり、持続64 TPS・モニターのPresent FPS・長時間性能を認証しない。

限定レビューで、内部Clientへ負のTick数を渡すと拒否返信を通信異常扱いしてRunnerを止める端の挙動を見つけた。拒否の進行数0と保持状態を独立に検証するよう修正し、[別runのCoreCLR実GPU](../artifacts/development-console/preview-20261003-bounds/gpu-sample-coreclr/report.json)で0/-1/17の実拒否と旧Runner保持を含む25項目が成功した。Backend/Renderer/SDK templateは追加修正していない。この最後のClient境界修正をNativeAOT/SDK v2で再実行したとは扱わない。追加runの同じ計測は1.8114秒・61.83 TPS・30.92 WM_PAINT/秒・最大遅延6 Tick・平均353,064 bytesで、初回を置き換えず併記する。

実行は基点HEAD `19eb509`上の変更を含む作業ツリーBuild。CPU SourceScopeは`a6151a083daa8c3f18b2a2626bcaad81bdc28359e8d2b504b734bc1e61c8bd34`、各ゲームの実Build/Sourceと通信原本をrunへ保存した。通常の主要経路確認であり、fresh clone/hosted CI/全旧回帰/正式保存点受入は追加していない。

再現は `pwsh -NoProfile -File eng/verify-preview.ps1 -Gpu -SdkV2`。次にCLIでゲームを開いた際はこの軽量再生を使用する。残る性能候補はColor専用readback、JSON/Base64転送・コピー削減、共有画像バッファ/Texture。完全取得前のRunner終了では最新Previewから全履歴・pendingを復元できない点も維持する。これらの追加実装・測定を今回の完了条件へ際限なく追加しない。

## 2026-10-03：Color専用GPU readbackを採用

追加依頼「次に改善候補を試して」で、通常再生の`CaptureDevelopmentPreview`を独立型`ForwardColorCapture`へ接続した。shadow描画・samplingとDepth/ObjectId attachmentは維持し、GPUからのcopy/mapとCPU側の補助plane変換・複製を省く。描画Graph、Fence完了、単一所有、完全Capture/Asset更新の診断契約は保つ。既存readback bufferを使い、新GPU資源は増やさない。直接Renderer APIでReloadする利用者も、preview後は先に完全Captureを取得する必要がある。

[今回の実GPUrun](../artifacts/development-console/color-readback-20261003-v1/report.json)は成功。同じ新コードの従来full readback対照を先に1回、ColorのSample CoreCLR/NativeAOTとSDK v2 CoreCLRを続けて各1回実行した。各Console25項目、script側115項目で、完全取得時の色・状態一致、Pause/Capture/選択・Source、Texture交換、実再起動/全状態復元、0/-1/17拒否後の旧Runner保持、compile失敗時保持、full↔preview切替、実copy/map範囲・Fence・正常Disposeを確認した。前回のClient境界修正もNativeAOT/SDK v2で確認した形になる。変更していないSimulationのCPU同値試験は再実行せず、前回の証拠を保持した。

実Vulkan観測では、Desktop D32のfullは4copy/map 1,835,008 bytes、Colorは1copy/map 262,144 bytesで、約86%削減した。Sample CoreCLRのtracked GPU allocationはどちらの経路も4,475,976 bytesを保持しており、GPU確保メモリ削減とは扱わない。8個の正常終了したRendererでlive資源0を確認。DevReadback ledgerはmode/epoch切替だけを最大64件保持し、毎frameの診断JSON保存を増やさない。

|条件|112 Tickの実時間|Simulation TPS|新フレームのWM_PAINT/秒|要求往復平均ms|Server区間平均ms|遅延最大Tick|
|---|---:|---:|---:|---:|---:|---:|
|Sample CoreCLR / full対照|1.7980秒|62.29|29.48|22.81|16.14|5|
|Sample CoreCLR / Color|1.7717秒|63.21|55.31|10.66|4.98|7|
|Sample NativeAOT / Color|1.7681秒|63.35|62.78|7.50|2.76|2|
|SDK v2 CoreCLR / Color|1.8088秒|61.92|54.73|10.37|4.85|3|

[比較の要約](../artifacts/development-console/color-readback-20261003-v1/comparison.json)は初回goal再生だけを対象とし、後のmanual操作を混ぜない。返信サイズは全条件約353KBで、転送形式・解像度を変更していない。対照/ColorのSample goal GameState hashとColor hashは一致した。CoreCLRの平均Server区間は約69%短縮、描画回数は約1.88倍。最初の描画/JITなどの影響で最大遅延Tickは5→7となり、全ての指標が改善したとはしない。各1回・約1.8秒の固定入力観測なので、因果の厳密な統計試験・長時間安定性能・モニターPresent FPSは未認証。CoreCLRの60回/秒表示は未達、NativeAOTの短時間WM_PAINT観測だけが60回/秒を超えた。

実行は基点HEAD `8de190d`上の変更を含む作業ツリーBuildで、SourceScopeは`49b3438348d362f7bdc8c6a6932e9adbe85d57daa2d774e61b0fdb531e3936d9`。各ゲームの実Build/Source、通信原本、copy/mapと資源回収を新runへ保存。fresh clone/hosted CI/全旧回帰/正式保存点受入は今回追加していない。対照は試験用環境変数でのみ選ぶ。再現は `pwsh -NoProfile -File eng/verify-color-readback.ps1 -SdkV2`。

今回の改善を通常再生の既定にした。完全取得前のRunner終了ではPreviewだけから全履歴/pendingを復元できない制約は変わらない。次の候補はConsoleの1byteずつのJSON行受信をblock読みへ変更することと、画像転送・コピー量の削減。これらの追加実装は今回の範囲へ広げず、主要経路が通った時点で検証を区切る。

## 2026-10-03：4つの改善と継続計測

追加依頼「4つとも対応して」により、次を実装・確認した。契約・試験前の範囲は[軽量プレビュー仕様](../spec/development-preview.md)。

1. Consoleのstdout受信を持続64KiB bufferへ変更。JSONの改行より後のbytesを保持し、同じbufferでbinary返信を読む。全応答の30秒期限、EOF・長さ・hash・binding拒否後の切断を維持する。
2. 通常ColorはJSON metadata＋長さ付きRGBAへ変更。Base64/大きなJSON文字列を通常経路から省き、UIは独立した再利用BGRA bufferへコピーする。metadata/requestを保存し、最初の4返信だけRGBAを別保存する。全bodyは長さ・SHAを確認するが、全画素原本を保存した正式監査とはしない。累積preview exchange一覧の毎frame書き直しも省いた。
3. Renderer所有のprepared handleとprivate static Mesh/Materialを使い、通常previewではCamera/Instance/UI/Bindingのみコピー・検証する。成功Asset交換・native資源変更で旧handleを失効する。一般の全入力Captureの完全検証は保持する。Instance bufferのClearも使用部分＋paddingへ限定した。単一Runner所有・GPU確保量は維持する。
4. 4096 frameのidle入力で5秒warmup＋55秒観測を追加。11個の5秒窓のTPS/描画/返信・Server時間、表示間隔、両processのallocation/GC/managed heap/working set/private bytesを保存する。Pause/Capture/別process完全復元は計測区間外で行う。

最初の実継続runでは、約1分後の完全取得で`JSON_BOUNDS`によりRunnerが終了した。全tick journalが増えると、同じcanonical StateをSnapshot・Reply・Frameに重複して載せたJSONが4MiBを超える不具合だった。GameSave自体の1MiB制限ではない。上限や全履歴を減らさず、能力対応したFull wireだけから重複canonical文字列を省き、ConsoleでSnapshotから決定的に再計算して従来検証へ渡す修正を追加した。完全Snapshot・hash・Color/Depth/ObjectId・nativeShadowは保持する。typed Frame copyはObjects/Passesの配列を独立させ、既に検証したローカルFrameへwire上限を適用しない。

両Runtimeの本物4096 Tick CPU回帰では、Play/Pauseを含む全4098 journalを保持した。CoreCLRのfull Stateは1,328,921 bytes、従来Frameは4,522,253 bytes、従来Replyは7,763,216 bytes。compact JSONLは3,949,989 bytesで、4,194,304 bytes予算の残り244,315 bytes。256²の3planeと512² shadow・512 submission rowsはCPUの合成形状であり、実GPU証拠とは区別する。4MiB超のローカルFrame複製、全文再展開同値、Snapshot/Capture/Restore、改変拒否・配列独立を確認した。最大512² Frame全般の予算達成とはしない。

[修正版の主要経路run](../artifacts/development-console/preview-performance-20261003-v4/report.json)は成功。両Runtimeそれぞれstream17・prepared23・compact23、実GPUの従来JSON/static準備対照と最適化Sample両Runtime/SDK v2 CoreCLRの各27、継続3経路の各9とscript195項目を確認した。資産更新後の新prepared preview→完全Color一致、拒否body検証、Pause/Capture/選択・Source、実再ビルドと失敗時保持も確認した。14 Rendererの正常Disposeでlive0、copy/map範囲と実Fence完了を確認した。継続後の実Full wire最大はSample CoreCLR3,841,042、NativeAOT3,837,112、SDK3,840,476 bytesで4MiB以内。完全Snapshot/全履歴・Colorを別processへ復元した。

|短い移動/goal112入力|Simulation TPS|WM_PAINT/秒|平均wire bytes|往復平均ms|Server平均ms|
|---|---:|---:|---:|---:|---:|
|CoreCLR / 従来JSON・static準備|63.14|60.32|353,142|8.13|4.32|
|CoreCLR / binary・prepared|63.25|60.99|265,564|4.43|2.64|
|NativeAOT / binary・prepared|63.14|62.58|265,564|3.31|1.95|
|SDK v2 CoreCLR / binary・prepared|63.13|58.62|265,564|4.94|2.88|

[集計と条件](../artifacts/development-console/preview-performance-20261003-v4/comparison.json)は最初の112 Tickだけを対象とし、manual操作を含めない。従来対照も新block readerを使い、`ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT=legacy`/`ENGINE_DEVELOPMENT_PREVIEW_PREPARE=legacy`だけを切り替えた。CoreCLRのwireは約24.8%減、往復平均は8.13→4.43ms、Server区間は4.32→2.64ms。goalのGameState/Color SHAは対照と一致し、両Runtime/SDKも同じ値だった。各1回の短い比較なので、全差分を単独要因の厳密な因果・統計効果と扱わない。

|継続観測（warmup5秒＋計測55秒）|TPS|WM_PAINT/秒|最小5秒窓/秒|表示間隔p95/max ms|100ms超の間隔|Gen2増加 Console/Runner|
|---|---:|---:|---:|---:|---:|---:|
|Sample CoreCLR|63.990|57.99|55.13|31.16 / 81.73|0|136 / 533|
|Sample NativeAOT|63.996|58.94|56.13|30.48 / 124.92|2|153 / 1048|
|SDK v2 CoreCLR|64.031|58.19|53.40|31.03 / 82.90|0|139 / 531|

長時間の60 WM_PAINT/秒は3経路とも未達。実表示Present FPSではなく、unique frame keyを描いたWin32 WM_PAINTの頻度である。idleでも毎frameの実GPU描画・転送・検証を行い、固定Tickを飛ばしていない。長いTapeの再hash/コピー/検証とjournal増加があるため、160 frameの短い移動入力と同じ負荷ではない。各1回・約1分の範囲であり、無期限・実操作・他Targetの性能証明ではない。

GC/メモリは全サンプルを各long reportへ保存。55秒の累積allocationはConsole約1.04GB、Runner約11.7〜11.9GBで、GC頻度が高い。測定終了までに全processのprivate bytesはwarmup境界より減少し、CoreCLR Runnerのmanaged heapは約32.8→46.5MiB、NativeAOT14.9→19.7MiB、SDK CoreCLR43.6→31.3MiBだった。履歴・receiptの増加と一時配列を含み、強制GCはしていない。無期限の漏れなしを認証せず、5秒サンプルの最大を連続ピークとはしない。NativeAOTの2表示停止がGCに由来するかは未追跡。残る改善候補は検証済みTapeのhash/copy再利用、preview bodyの安全なcopy削減、表示停止のprofiling。状態破損やGPU資源漏れは今回の範囲で検出せず、同じ計測を成功まで繰り返さない。

失敗runは保持した。`preview-performance-20261003-v1`は制限下のNuGet脆弱性データ取得失敗、v2は新helperの既存AOT-inclusive lockに合わないrestore設定で停止（lock変更せず設定を修正）。v3はCPU/短いCoreCLR主要経路を通過後、継続の完全取得サイズ不具合を検出した。v3の55秒CoreCLR観測は64.003 TPS/58.97 WM_PAINT秒だが、完全取得失敗を含むrunであり成功へ置き換えない。v4は不具合を修正したSourceで全主要経路を確認した。

実行は基点HEAD `8155099`上の作業ツリーBuild、CPU SourceScope `2cb7a23536035072ea5dfa5f2bddcb0a6084afda792b794ba8d25f4c9c6469fb`。各実Build/PID/Source・通信原本・shader・snapshot・GPU回収を保存した。compact Fullの`*.json.wire.json`が転送制限内の原本で、`reply-*.json`/Capture bundleは再展開したderived fullとして4MiBを超え得る。完全Snapshotファイル自体は4MiB以内で従来ReadSnapshotに対応する。

通常の確認は `pwsh -NoProfile -File eng/verify-preview-performance.ps1`、今回同等の実GPU/SDK生成・継続確認は `pwsh -NoProfile -File eng/verify-preview-performance.ps1 -Gpu -SdkV2`。旧全回帰、fresh clone、hosted CI、全画素/保存物監査、正式保存点受入は追加していない。従来のShader/Renderer全CPU回帰やSimulationの既存36/30同値確認は前runの証拠を保持し、今回再実行したとはしない。実装済み・今回の主要経路確認済みであり、全Targetの認証ではない。

## 入力記録ハッシュの再利用・完全Snapshotの遅延構築（2026-10-03）

ユーザー追加依頼「入力記録のハッシュを再利用し、毎Tickの完全Snapshotコピーを減らす」に対応した。GameSessionは検証済みのprivate TapeとSHAを所有し、不変の録画入力では毎Tickの全Tape JSON/hashを省く。liveの追記・BindRecording・Restoreは全候補の検証後にTape/hash/State/pendingを交換する。公開Tape/Pending/Snapshotは独立コピーを維持する。

通常のrecorded previewは、小さなprivate GameSession候補をforkし、Tapeだけを共有する。Scene/pendingは独立、全TickのGameState/hash/journal差分を保持し、履歴配列を毎Tick全コピーしない。完全GameSaveのTapeコピーとContentSha計算はSnapshot/Canonical/StateShaやPause/Capture/編集/Reloadのstrict境界まで遅らせる。未sealedなSaveは公開しない。失敗・放棄した候補は旧gameとpending/journalを保持する。読み取りsealではpublication tokenを変えず、同じ実行状態からの候補を有効に保つ。成功Commit/Restoreではtokenを交換し、古い候補を拒否する。queued Data/liveは従来strictへ戻す。完全Save/Snapshotの形式・hash・全履歴・4MiB wire予算、固定64Hzの物理は変更していない。

[主要経路run](../artifacts/development-console/preview-state-20261003-v2/report.json)は成功。両Runtime各141項目（advance30/preview36/compact23/入力cache・fork30/遅延State22）、実GPUのSample両Runtime/SDK v2 CoreCLRと既存full-readback短時間対照の各27、継続4ケース各9、script226項目を確認した。4096 Tickを完全取得なしで蓄積し、独立したsingle Tick列の全journal/GameSave/完全Stateとの全文一致、読み取りseal中の候補保持、公開コピー改変の隔離、部分batch失敗、goal112/有限入力/queued Data、Pause/Capture/別process完全復元を確認。16 Rendererの正常Disposeとlive0も既存helperで確認した。GPUを変更していないが、変わったState公開からColor/完全復元までを実GPUで確認した。短いgoalのGameState/Color SHAは前回と3経路すべて一致した。

同じ4096 frame、32 warmup＋64 timed TickのCPU比較では、CoreCLRの候補準備/Commitのallocationが147,869,312→619,024 bytes（99.58%減）、NativeAOT147,933,344→622,096 bytes（99.58%減）。両対照の完全State SHAは同一。必須の最後の完全sealは別計測し、CoreCLR4,455,560→4,944,544 bytes/9.50→8.31ms、NativeAOT4,452,536→4,944,584 bytes/3.35→3.83ms。sealの費用を定常区間へ隠していない。legacy対照も今回のTape hash cacheを使うため、旧Source全体の代用とはしない。GameSession単体の追加観測でも、64 Stepの再hash対照約20.7MBに対してcache約0.33MB、32候補の完全Snapshot/Restore約58.1MBに対してprivate fork約0.18MB。これらはCPUの限定区間で、エンジン全体の99.58%減や0 allocationを主張しない。[集計と条件](../artifacts/development-console/preview-state-20261003-v2/comparison.json)を参照。

|5秒warmup＋55秒観測|Runner累積確保量 前回→今回（GB、10進）|減少率|Runner Gen2 前回→今回|今回TPS|今回WM_PAINT/秒|最小5秒窓/秒|100ms超の表示間隔|
|---|---:|---:|---:|---:|---:|---:|---:|
|Sample CoreCLR|11.739→2.879|75.48%|533→157|64.003|59.69|56.60|0|
|Sample NativeAOT|11.934→2.864|76.00%|1048→225|64.032|59.43|54.67|1|
|SDK v2 CoreCLR|11.762→2.863|75.66%|531→119|64.013|59.45|52.89|0|

前回performance-v4と同じ4096 idle frame、5秒warmup＋55秒観測で、各1回の履歴比較。すべて同じPCの別実行なので、全差分を単独要因の厳密な因果・統計効果と扱わない。平均・各5秒窓の60 unique WM_PAINT/秒目標は3経路とも未達。物理Present FPSではない。Consoleの累積確保量は今回も約1.05〜1.07GBで、前回から大きく減っていない。NativeAOTには124.25msの表示間隔が1回残り、GC停止との直接対応は未追跡。全processのprivate bytesは観測の終了時にwarmup境界より減少した。Runner managed heap終値はCoreCLR約36.5MiB、NativeAOT17.5MiB、SDK36.1MiB。強制GCは計測していない。無期限の漏れなしや0定常allocationは認証しない。

主3経路の最後の完全wire最大は3,840,460/3,836,257/3,840,432 bytesで既存4MiB以内。完全sealing/Capture/別process復元は性能計測の外にあり、全履歴・次のpendingとColorを保存・復元した。既存helperから継承されたfull-readback短時間対照と、追加CoreCLR color継続観測もrunに保持した（継続59.43 WM_PAINT/秒、Runner2.861GB/Gen2 118）。主3経路の結果をこの追加観測で置き換えない。

最初のv1は、整理したHTTP cacheの再取得で制限下のNuGet脆弱性情報取得に失敗（NU1900）。依存lock/監査設定を緩めず、必要なネットワークを使ったv2で主要経路を実行した。v1を成功へ上書きしていない。実行基点HEADはf93b1d0、変更を含むCPU SourceScopeは `9d451e9bf654c66e69e67807a4e79a87278abbefbecd4db9cbe7a43c4c0c9ebd`。終了後の495 sourcefile照合で変更0。通常確認は `eng/verify-preview-state.ps1`、実GPU/SDK生成/今回の継続確認は `eng/verify-preview-state.ps1 -Gpu -SdkV2`。無関係な全旧回帰・fresh clone・hosted CI・独立全画素監査・ZIP・正式保存点受入は追加していない。

今回の入力記録/Snapshot改善は実装済み・主要経路確認済み。残る改善候補は、所有権を保ったColor readback/reply/body配列の再利用・copy削減、Console側の一時JSON/metadata/UI確保、表示停止とGC/スケジューリングのprofiling。GC設定や性能目標は変更していない。機能整合性と資源回収が通ったため、同じ性能測定や保存監査を繰り返さない。

## Consoleメタデータ・内部画像バッファの再利用（2026-10-03）

ユーザーの追加依頼に対応し、[REDox](https://github.com/CAPCOM-TD-OSS/REDox)の再利用writer・必要時の展開を設計参考にした。依存を追加せず、既存System.Text.Json source generationで通常metadata/JSONL/観測JSONを再利用UTF-8 writerへ直接出力する。保持bufferは64KiB以下とし、大きいstrict出力後に巨大領域を残さない。binary metadata 65,536bytes、full wire 4MiB、正規Save/Snapshot/hashと全履歴は維持する。

Runnerはprivate accepted Colorを再利用し、書込/Flush後に次の要求を読む同期Serveでは公開用Colorコピーを省く。公開ExecutePreviewとRenderer/providerのColor captureは独立配列を維持する。Consoleもprefix/metadata/Colorのprivate受信領域を再利用し、binding/長さ/SHA検証成功後だけprivate acceptedへコピーする。UIは既存BGRAへコピーし、公開Previewの画像/Passes/Timingsは取得時に独立コピーを構築する。公開した過去画像の保持、provider/caller改変の隔離、不正body/拒否時の旧画像保持を確認した。GPU資源/Fence/所有thread、GC設定は変更していない。

[主要run](../artifacts/development-console/preview-buffers-20261003-v1/report.json)は成功。両Runtime各92項目（writer39/compact23/受信30）、実GPUのSample両Runtime・SDK v2 CoreCLR各27、継続各9、script166項目を確認した。metadataのbyte同値・Unicode・上限前後/reset、断片化/連結/body LF/EOF/失敗原本、全履歴の完全取得・Pause/Capture/別process復元、実再Build/失敗保持を確認。12 Rendererの正常Dispose live0、copy/mapとFence完了を確認した。goal112のGameState/Color SHAは3経路とも前回と一致。主3経路の完全wire最大は3,840,202/3,836,272/3,840,713 bytesで4MiB以内。

CPU限定比較では、16 warmup後の64返信（256x256）のConsole受信/非公開publication allocationがCoreCLR17,104,384→263,168 bytes、NativeAOT17,119,752→263,168 bytes、約98.46%減。公開画像を毎返信exportしない内部経路の比較であり、UI/全エンジンの減少率ではない。metadata単体の128返信ではCoreCLR1,519,616→83,968 bytes、NativeAOT1,520,640→83,968 bytes、約94.47%減（同じsourcegen、16 warmup、11KiBの合成metadata、counting sink、再利用側はheader/stream書込も含む）。zero allocationを主張しない。

|5秒warmup＋55秒計測|Console累積確保 GB 前回→今回|Runner累積確保 GB 前回→今回|Gen2 Console / Runner 前回→今回|TPS|平均WM_PAINT/秒|最小5秒窓/秒|100ms超間隔|
|---|---:|---:|---:|---:|---:|---:|---:|
|Sample CoreCLR|1.069→0.159（85.08%減）|2.879→1.170（59.34%減）|143→1 / 157→30|63.994|62.61|61.25|0|
|Sample NativeAOT|1.052→0.160（84.78%減）|2.864→1.174（59.02%減）|110→1 / 225→29|64.012|62.70|58.39|0|
|SDK v2 CoreCLR|1.052→0.158（85.01%減）|2.863→1.157（59.57%減）|57→1 / 119→29|63.996|61.90|58.13|0|

[比較原本と条件](../artifacts/development-console/preview-buffers-20261003-v1/comparison.json)。前回preview-state-v2と同じ4096 idle Tape・各1回の別run比較で、全差分を単独要因の厳密な因果効果としない。強制GCはしていない。平均60目標は3経路で超えたが、全5秒窓が60以上なのはSample CoreCLRだけ。NativeAOT/SDKは安定60回/秒が未達で、物理モニターPresent FPS・無期限/他Targetは未認証。表示間隔p95/maxはCoreCLR16.79/83.42ms、NativeAOT16.92/68.39ms、SDK17.01/63.65ms。100ms超の間隔は今回0で、GC停止との直接対応をprofilingした結果ではない。NativeAOT Consoleのprivate bytesはwarmup→終了で約0.61MiB増、他processは減少。累積確保量は常駐メモリ量と異なる。履歴/receipt増加、Rendererの公開Color新規配列・Parse/DTO/UI等の確保は残る。

追加レビューで、拒否要求のDTO既定値展開により観測JSONがstaging上限を超える場合を確認した。観測だけ大きい場合にsourcegen stream出力へ切り替え、通常writer/全wireの上限を維持する修正を加えた。[修正後の限定CPU run](../artifacts/development-console/preview-buffers-20261003-observation-fix/report.json)で両Runtime writer各43（小さいdefault展開でfallbackを再現する4項目を追加）・script18項目を確認。通常のGPU経路に影響しないこの例外ログ境界修正のために、GPU/性能測定を繰り返していない。

実行基点HEADは6b5613c上の作業ツリー。主runのSourceScopeは84f4a250946ba4abcf06d4ce21f2430b1c99daa500ada960c28dfd59d994322f、最後のログ修正CPUはadd65c37390858331319e6e7bc3d3d5761cc29aa189ebb909c7cfc0ea377d388。各run終了後の499 sourcefile照合で変更0を確認し、異なるBuild/Stateを混ぜていない。通常確認はeng/verify-preview-buffers.ps1、実GPU/生成ゲーム/継続は-Gpu -SdkV2、writerだけの境界修正は-MetadataOnly。無関係な全旧回帰・fresh clone・CI・保存物複製/ZIP・正式保存点は追加していない。今回の変更は実装済み・主要経路確認済み。次の改善候補はRenderer公開Colorを保持するAPIの所有設計、残るParse/DTO/UI確保、NativeAOT/SDKの低い5秒窓とGC/スケジューリングのprofiling。
