# Console／SDKのProbe＋遮蔽Asset統合

2026-10-06。「ConsoleでProbeと遮蔽Assetをまとめて更新する統合」の対象。[実Depth visibility](static-probe-visibility-progress.md)の次工程。[公開契約・C#例](../spec/development-probe-visibility-v1.md)を参照する。

## 今回の範囲

TPB2がowned DPV、SPB1、SPV1、明示radiance／Visibility Cube Bindingを所有する。公開4引数Createと2引数WithProbeで同配置・Capture条件のpairをCookなしで候補交換する。TPB1／旧DPV互換、全保存／wire／Texture上限を維持する。

ConsoleのProbe＋Visibility fileを一つのApply操作で読み込み、一つの既存Asset transactionで反映する。片側破損や有効な組合せ違いを拒否し、旧Snapshot／frame／warm History／共有接続を保持する。同pairは通信なしno-op、修復後retryを可能にする。完全保存とRunner再起動へ全SPV recipe／receiptを接続する。

## 主要確認

最終原本は`artifacts/probe-visibility-development/acceptance-v1.json`と各子report。固定の既存2室Bake pairを読み込み、今回の統合工程で再Bakeはしていない。MaterialはForward、Console用はDeferred＋1 Historyを作者の公開C#から別々に構成した。Console側のcoverageは`WorldPosition * 0.1 + (0.03125,-0.1,0.25)`で保存済みportal領域を参照する。実更新の表示を確認するための作者の写像であり、GravityGateの形状がそのProbeへCaptureされた品質検証とは分ける。

|対象|最終結果|
|---|---|
|公開API・Material／Deferred|Windows x64 CoreCLR／NativeAOT各127検査。pair／path／Capture定数、strict TPB2 Load、no-Cook、no-op全bytes、旧warm保持、所有cold復元を確認|
|API資源|各12 Renderer、Created=Destroyed=1,615、live／allocation0。通常Draw画像readback0|
|Console／SDK|Sample CoreCLR／NativeAOT、生成SDK2 CoreCLR各36検査。frontendはCoreCLR。helper136検査|
|共有表示・再接続|各5別Runner接続・1 exact restart、各4 GPU producer／consumer。実1920×1080 Present、通常画像readback／CPU画像転送0|
|統合資源|計36 Renderer観測、Created=Destroyed=6,720、live／allocation0。12 producer／12 consumer、正常GPU／NT／process handle回収|
|旧TPB1|新ConsoleのSample CoreCLRで既存所有TPB1の24検査＋helper46検査。Encoding2の交換／保存／復元と正常回収を維持|
|公開CLI|生成SDK2 CoreCLRの`project open --visibility-file`が17検査。実受理Encoding3／全SPV receipt、正しい可視HWND、実1080p Present、保持OS handleでConsole／Runner exit0と正常回収|

同pair no-opはGPU共有接続・IPC・全Snapshot・warm Historyを保持。壊れたSPB、壊れたSPV、有効だが古い組合せの両方向を拒否し、全Snapshot／frame／warm History／Epoch／共有接続を保持した。修復retryは一つのAsset transaction／RenderEpoch+1で反映し、Game／入力／pending／CodeEpoch／SimEpochは維持する。旧候補の破損Archive／stale Epoch拒否も確認した。

完全保存後の2独立PID cold復元と、実Runner再起動後のcold表示を同じ蓄積順で比較した。元Probe／SPV file、Compiler、Capture Source pathを復元入力に要求しない。現在Source照合は別で、Inspectの`SourceCurrentVerified=false`を維持する。

最終APIの12対象ファイル（TPB／SPB／SPV／RGBA）はRuntime間全bytes一致。変更対象18 Source／template／helperの`source-before-v3.json`／`source-after-v3.json`は一致し、API helperのbuilt製品・固定8Shader・固定4Probe入力も実行前後一致。全依存を分離したsnapshotの認証とは扱わない。Catalog v22／21契約／全JSON32,654bytes、個別8KiB・全32KiB上限を維持した。Deferred TPB2はbaseline104,723／updated104,926bytes、SPB各10,031／SPV各24,956bytes。512KiB／Texture4／wire4MiBは変更しない。

## 失敗原本と修正

`integration-v1`の最初のConsole起動は、16pxのAPIで受理済みのfixtureを1080pへ拡大した際に`DEFERRED_MEMORY_BUDGET`で失敗した。既定64MiBでは標準G-buffer／照明等の約142MiBを保持できない。公開`compose.Deferred(..., memoryBudget: 256L * 1024 * 1024)`をfixtureが明示するよう修正した。エンジンの既定値・許可上限・容量検査は維持した。

修正前のAPI各127検査／製品と失敗Console原本を保持し、修正版fixtureをcore-v3／native-v2へ再Build、APIをapi-core-v2／api-native-v2で再確認、Consoleはintegration-v2で再実行した。初回Core Build後のread-only確認で発見したMaterial／Deferred Surface制約もfixtureで分離し、初回製品core-v1は未GPU実行の準備段階として残す。成功した原本を初回失敗の成功扱いへ置き換えていない。

## 再現と操作

APIは`eng/verify-static-probe-visibility-pipeline.ps1 -OutputDirectory <new> -ProductDirectory <built> -ShaderDirectory <fixed> -ProbeInputsDirectory <fixed-pairs> -Runtime CoreCLR -Gpu`。NativeAOTは対応built製品とRuntimeを渡す。helper自体はBuildしない。

Consoleは`eng/verify-development-probe-visibility.ps1`へbaseline／updatedのTPB・SPB・SPV、固定Shader／DevelopmentShaderを渡し、`-Runtime Both -SdkV2`で確認する。既存のbuilt Console／inputは`-ConsoleDirectory`／`-InputFile`で再利用できる。Build／GPUは直列化する。

通常起動は次の形。2fileの変更後、Consoleの同じApply操作で一度に再読込する。

```powershell
eng/engine.ps1 project open --path <SDK2-project> --runtime CoreCLR `
  --pipeline <room.tpb> --probe-file <room.spb> --visibility-file <room.spv> `
  --gpu-game-view
```

同配置・Cube shape・Capture定数の交換を対象とする。位置／解像度／near・far等を変える場合は作者が公開宣言から再構築する。自動watcher／自動Bakeを実装したとは扱わない。

## 次の工程

一般SceneのProbe配置／角度解像度／biasと実更新budget、geometry変更の出所・更新authorityが次。自動Bake／scheduler、動的GI／多bounce／streaming、1080p再Bake／長期60、LLM制作pilot／DF5、他Target／全旧回帰／CI／正式保存点は別工程に残す。
