# ConsoleのProbe配置・Capture条件と診断

2026-10-06。[TPB2更新](development-probe-visibility-v1.md)と[共有Capture](static-probe-shared-capture-v1.md)の上へ、作者のC#照明宣言を呼び直す開発入口を追加する。現時点の対象はWindowsのCoreCLR Console、TPB2、単一Deferred照明Targetへ接続した一つのdonorである。

## 作者の公開契約

`IStaticProbePipelineAuthor.GetCaptureSource(current, request)`は、明示したCapture packageと`ForwardFrameInput`を返す。TPB2のreceiptだけから現在のゲーム形状やC#制作関数を復元しない。作者は要求したCaptureSizeと一致するpackage、現在の形状・Material・Shadow Bindingを用意する。

`CreateLighting(current, nextProbe, nextVisibility)`は、新しい位置・半径・Cube shape・near/farで照明の完全な型付き宣言を作る。標準C#のProbe／Visibility APIと独自Shader式を使い、既存Cube pathを新しいAssetへ接続する。任意の数値定数やNative関数名を検索して書き換える方式は使わない。

```csharp
public sealed class MyProbeAuthor : IStaticProbePipelineAuthor
{
    public MyProbeAuthor(string identity) { /* Sceneの所有境界へ接続 */ }
    public StaticProbeAuthoringSource GetCaptureSource(
        StaticProbePipelineAsset current, StaticProbeAuthoringRequest request) { /* 公開C#で用意 */ }
    public RenderGBufferLightingDefinition CreateLighting(
        StaticProbePipelineAsset current, StaticProbeAsset probe,
        StaticProbeVisibilityAsset visibility) { /* 作者の照明式を構成 */ }
}
```

上のmethod bodyは契約説明用の省略である。実際にCompileできる最小例は`assets/probe-authoring/FixedRoomProbeAuthor.cs`を参照する。Probe専用の固定Lighting PassやSample分岐を制作入口に要求しない。

## GPU前の診断と明示更新

`StaticProbeAuthoringRequest`で既存Probe ID、位置、CaptureSize、near/farを指定する。半径、Diffuse／Specular size、Samplesは省略時に旧値を保持する。kindは変更しない。parallaxは保持が既定で、公開APIのReplaceParallaxBoxで新しいboxまたはnullを明示できる。Consoleの初回編集欄はboxを保持し、移動先が旧boxの許容外なら具体的に拒否する。

`StaticProbeAuthoringJob.Inspect`は旧Archiveを独立所有し、Sourceをprivate copyして、recipe、Material／Shadow、package extent、配置clearance、near clip警告、個別・合計budget、旧receiptの現在性を検査する。GPU Capture／Cookは行わない。near clipは警告で、作者の位置を自動補正しない。Source現在性は明示したCapture Sourceについてだけの証明で、実Runner Sceneの自動照合ではない。

`Bake`は同じ検査済みSourceから6面HDR／Depthを共有取得し、SPB1＋exact SPV1を生成する。作者の新しい照明宣言を検査してCookし、そのDeferred lightingだけをowned packageへ戻す。Geometry、Guide、ID／Scene／View、Post／Compute Pass、History、Buffer／Image、Profile／Capability／requirements、固定製品、他Probeと非対象Bindingを保持する。宣言hashは新しい照明に合わせて再計算する。

保存量・Texture・wire上限を維持し、未対応Material Target、複数Target、layout／kind変更、不関連Cube／Uniform／Light／Shadow変更は具体的に拒否する。完成TPB2だけを返し、旧Assetやfileを暗黙に書き換えない。Capture後の失敗でも唯一のCaptureTeardownを返し、回収観測を失わない。

照明の完全な式は作者の新宣言である。他donorのAsset／CubeとBindingは保持するが、作者が再記述した式の意味まで自動証明しない。必要な寄与・合成・代替は同じC#側で明示する。

## Console操作とC#診断

`eng/engine.ps1 project open --path <game.csproj> --pipeline <room.tpb> --probe-authoring <manifest.json> --gpu-game-view`で開く。manifestは次の形で、type／filesの集合とbudgetは起動時に固定する。相対C# pathはmanifest directoryから解決する。

```json
{
  "type": "MyGame.MyProbeAuthor",
  "files": ["ProbeAuthor.cs"],
  "probeId": "room",
  "budget": {
    "probe": { "maximumCaptureRadianceTensorBytes": 98304, "maximumConvolutionIterations": 4096, "maximumSavedAssetBytes": 16384 },
    "visibility": { "maximumDepthReadbackBytes": 24576, "maximumSavedAssetBytes": 131072 },
    "maximumCombinedSavedBytes": 131072
  }
}
```

数値は作者が選ぶ上限で、時間や全VRAMの予測ではない。manifestは64KiB、C#は既存Live Compilerの1〜16file／各1MiB、固定SDKと位置付き診断、警告拒否を使う。明示操作のたびに変更bytesをCompileし、同bytesのEmitとShader製品はCacheを利用する。file watcherや自動Bakeは追加しない。

編集欄でID、X/Y/Z、半径、Capture／Diffuse／Specular size、Samples、near/farを指定する。`Inspect Probe`はGPUなしの診断、`Bake and Apply`は明示更新である。Compile／Capture／Cookはworkerで直列実行し、UIのmessage loopは維持する。操作中は自動Tickを一時停止し、採用後に必要な共有表示を再接続する。

診断表示と`probe-authoring-attempts.json`へclearance／最寄triangle／near clip警告、実Capture面・pixel、HDR／Depth logical bytes、積分iteration、独立保存量、予算拒否Code、Source照合、位置付きC#診断、Capture／積分／Visibility／再authoring／全wallと回収を記録する。全logical量を実時間・全readback・常駐VRAMと呼ばない。

候補を完成してから現在Archiveを再照合し、一つの既存Asset transactionへ送る。成功時はRenderEpochを一度進め、Game／入力／CodeEpoch／SimEpochを維持する。候補失敗時は旧Snapshot／frame／warm History／共有接続を保持する。新RendererのHistoryはcold開始し、GPU History移行を約束しない。完全保存と再起動には採用したTPB2を所有し、C# ModuleやCapture Source fileを復元入力に要求しない。

CoreCLR ConsoleでNativeAOT Runnerも扱う。作者Moduleは開発時だけの依存で、Shipping／NativeAOT RunnerはCook済み製品を使う。従来のProbe file ReloadとNativeAOT Consoleの既存経路を維持する。

自動配置／scheduler、複数Target／Material再authoring、動的GI／多bounce／streaming、一般品質／LLM制作評価、長期60と他Targetは後続工程である。

主要経路の結果と費用は[進捗](../plans/development-probe-authoring-progress.md)、対象だけの再実行は[確認helper](../eng/verify-development-probe-authoring.ps1)を参照する。CoreCLR ConsoleからSample CoreCLR／NativeAOT Runnerと生成SDK2 CoreCLRの各26項目を確認した。helperはbuilt Consoleと固定Capture／Shader製品を受け取り、選択Runnerを内部Buildする。正式保存点や一般Scene品質の認証とは分ける。
