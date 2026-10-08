# ConsoleのProbe配置・Capture条件変更と診断表

2026-10-06。ユーザーの「次はConsoleでのProbe配置・Capture条件変更と診断表」に対応した。[公開契約](../spec/development-probe-authoring-v1.md)。実装済み・主要経路確認済みの限定工程であり、UE相当GI全体や正式保存点の受入ではない。

## 制作とConsole操作

標準C#の`IStaticProbePipelineAuthor`が、明示したCapture package／Sceneと、新Probe・遮蔽Assetを使った完全な照明宣言を返す。`StaticProbeAuthoringJob.Inspect/Bake`は、検査→共有6面Capture→SPB1＋SPV1→作者照明のCook→所有TPB2候補へ接続する。新しい表現のために固定Lighting Pass列やSample分岐を編集する入口は追加していない。

初回対象はTPB2の一つのdonor、単一Deferred照明Target。ID、位置XYZ、半径、Capture／Diffuse／Specular size、Samples、near/farをConsoleで編集する。parallax boxはGUIでは保持し、公開Requestでは明示交換できる。複数Target、Material再authoring、kind／layout変更は具体的に拒否する。

`Inspect Probe`はGPU Capture／Cookを行わず、CPUの配置・予算・出所を検査する。`Bake and Apply`は共有Bakeと照明再Cookをworkerで実行し、完成候補を既存の一つのAsset transactionへ送る。操作中は自動Tickを止め、UIのmessage loopを維持する。明示操作ごとにC#変更bytesをCompileし、位置付きエラーを返す。file watcher／自動Bakeは追加していない。

Game View右側の診断欄と`probe-authoring-attempts.json`に次を表示・記録する。

|項目|値と意味|
|---|---|
|配置|実triangleの最近距離、最寄Mesh／triangle、near clipの可能性警告。最適配置やsolid内外の証明ではない|
|Captureと予算|実6面／pixel、HDR・Depthのlogical bytes、積分iteration、SPB＋SPV保存量、事前拒否Code|
|出所|旧receiptと明示Sourceの照合、新候補と同Sourceの照合を別表示。実Runner Sceneの自動証明ではない|
|時間|Compile、Capture、積分、Visibility、照明再authoring、操作全体の実wall。deadline予測ではない|
|候補|採用／拒否、C#のfile・行・列・Code、候補hash、唯一のCaptureTeardown|

Geometry／Guide／ID／View、独自Post・Compute、History、Buffer／Image、Profile／Capability／requirements、固定製品、他Asset／非対象Bindingを保持する。完全な照明式の意味は作者の責任で、他donorの寄与まで自動証明しない。

候補失敗時は旧Snapshot／frame／warm History／共有接続を保持する。成功時はRenderEpochを一度進め、Game／入力／CodeEpoch／SimEpochを維持する。新RendererのHistoryはcold開始する。採用TPB2は完全保存／別PID復元／Runner再起動へ所有され、復元に作者ModuleやCapture Source fileを要求しない。

CoreCLR ConsoleはNativeAOT Runnerも扱う。作者Moduleは開発時だけの依存で、NativeAOT RunnerはCook済み製品を使う。`project open --probe-authoring <manifest.json>`はCoreCLR frontendを選び、指定したRunner Runtimeを維持する。

## 主要経路の確認

Build／GPUを排他実行し、固定ShaderとCook済みC16／C32 Capture packageを使用した。今回の最小例は[FixedRoomProbeAuthor.cs](../assets/probe-authoring/FixedRoomProbeAuthor.cs)。斜め壁・柱・戸口を含む明示workshop Sourceであり、Gravity Gateの現在形状を自動取得したとは扱わない。例はC16／C32を明示対応し、他extentを拒否する。公開interfaceには別の作者実装を接続できる。

|構成|Console確認|helper確認|Runner Renderer回収|Capture回収|consumer回収|実1080p Present|
|---|---:|---:|---:|---:|---:|---:|
|Sample CoreCLR Runner／CoreCLR Console|26|35|10|2|4|13|
|Sample NativeAOT Runner／CoreCLR Console|26|35|10|2|4|13|
|生成SDK v2 CoreCLR Runner／CoreCLR Console|26|35|10|2|4|13|

各構成の正常ownerはCreated=Destroyed=2,219、live／allocation0。合計48 owner、6,657／6,657。各構成4 producerのexport NT9／9・process handle1／1と4 consumerのNT回収、通常表示の画像readback／CPU画像転送0を確認した。必要時Captureは残す。13 Presentは機能確認で、60FPS・長期安定の測定ではない。

不正数値、近傍壁のnear警告、積分budget超過、配置・extent・near/far変更、二度の明示Bake、C#エラーと修復を確認。予算／Compile拒否はGPU Capture前で、旧完全値・warm Historyを保持した。採用は一候補につき一RenderEpoch。独自Pass・Historyを含む所有TPB2、完全Snapshot、各一別PIDcold復元とexact Restart後のRGBA一致・共有再表示を確認した。Runtime間の全画素同値は今回の受入に含めない。

Catalog v25／21契約で公開Jobを発見でき、実出力の既存32KiB予算内を確認した。CLI help／前提拒否、launcher引数とPowerShell parse、NativeAOT frontendのCompile／Live依存除外を別8項目で確認した。実際の公開`project open`による可視起動は今回再実施していない。NativeAOT Runnerは実publish・実行済みだが、NativeAOT frontendはCompile確認のみである。

## 更新時間

各構成で一回ずつ観測した値。初回Compile／Shader cache状態、Capture初期化、照明Cook、IPC、Renderer交換・共有再接続を含む。旧Capture-onlyの最適化比較と同じ範囲ではない。

|構成|C32操作全体 ms|C32 Capture ms|C32照明再authoring ms|C16再試行全体 ms|
|---|---:|---:|---:|---:|
|Sample CoreCLR|4,497.07|532.49|3,137.06|2,036.91|
|Sample NativeAOT|2,124.83|533.05|794.29|1,617.65|
|SDK v2 CoreCLR|2,264.39|586.31|812.88|1,808.60|

C32は実6面／6,144pixel、HDR logical98,304B／Depth logical24,576B、積分2,880、SPB＋SPV108,715B。C16は1,536pixel、同保存量34,987B。これを全VRAM・実全readback・frame内更新の保証と呼ばない。

## 原本・再実行

- [集約](../artifacts/probe-console-authoring/acceptance-v1.json)、[Core](../artifacts/probe-console-authoring/core-v2/report.json)、[Native Runner](../artifacts/probe-console-authoring/native-v1/report.json)、[SDK](../artifacts/probe-console-authoring/sdk-v1/report.json)、[CLI互換確認](../artifacts/probe-console-authoring/cli-compat-v1/report.json)。各runにattempt、commands、stdout／stderr、保存・復元・回収を残す。
- 対象Source／helper／例22fileのv3前後bytes一致、各runの固定入力／built Console製品の前後bytes一致を確認。生成SDKは新フォルダへコピーした。独立した全Source閉包や正式保存点ではない。
- 初回build-console-v1／v2は検証追加のusing不足で失敗した。修正後v3／v4は0警告／0エラー。初回core-v1はEditingのStepでwarm Historyを期待したfixtureの失敗を保持する。既存Play＋GPU advance＋Pauseへ修正し、core-v2を成功結果とした。baseline／予算を緩めていない。
- [確認helper](../eng/verify-development-probe-authoring.ps1)へ新OutputDirectory、built CoreCLR ConsoleDirectory、固定TPB2 Pipeline、ShaderDirectory／DevelopmentShaderDirectory、InputFile、Runner Runtimeを指定する。SDKはProjectを追加する。helperはCapture製品を再Cookせず、選択Runnerを内部Buildする。Build／GPUは排他で行う。

## 次の工程

実形状を基準に、Camera・roughness・receiver位置を変えて反射方向／Box parallaxの誤差と残る光漏れ・遮蔽を比較する。作者の公開式・Asset・診断に必要な変更を接続し、一般品質の問題をこのConsole操作確認と混ぜない。

この後続は[反射方向・Box parallax品質評価](static-probe-reflection-quality-progress.md)で実装・測定した。公開方向API、実triangle参照、Box有無・Camera・roughnessの比較を追加した。方向契約は確認済み、HDR照合2条件はfailedとして保持し、一般品質の完成とは分ける。

複数Target／Material制作接続、自動配置／scheduler、動的GI／多bounce／streaming、Console watcher、LLM制作評価、1080p再Bake／長期60、他Target、全旧回帰／CI／正式保存点は別工程である。
