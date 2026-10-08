# Console／SDKのProbe＋遮蔽Asset更新

2026-10-06。「ConsoleでProbeと遮蔽Assetをまとめて更新する統合」の対象。[SPV1の公開制作契約](static-probe-visibility-v1.md)と[既存TPB1統合](development-probe-pipeline-v1.md)を使う。[実装結果と残務](../plans/development-probe-visibility-progress.md)を参照する。

## 一つの候補として所有する

`StaticProbePipelineAsset`の4引数Createは、owned DPV、1〜2 SPB1、使用するSPV1、明示Cube BindingをTPB2に保存する。Bindingの`Component.Visibility`はMaterial defaultまたはDeferred LightingのTarget／Cube名とProbe IDを指定する。既存3引数CreateとTPB1の保存・読込は維持し、SPV receiptのないTPB1へのVisibility Shader接続は引き続き拒否する。

TPB2全体と内側DPVは各512KiB、独立SPV1は512KiB、SPB1は1MiB。重複するCubeを全保存量へ含める。Texture合計4、Asset数、Snapshot／wire予算を引き上げず、超過は具体的に拒否する。新しい固定照明PassやSample専用分岐を要求しない。

Create／LoadはSPVのexact linked Diffuse Probe、recipe、指定Cubeの全hash／shape、Targetを含むpath、重複と未使用receiptを検査する。公開`StaticProbeVisibility.Factor`が読むCubeを対応するVisibility bindingへ接続し、宣言から辿れない入力や保存recipeと異なるCapture定数を明示拒否する。この初回保存経路は公開helperの宣言形を対象とし、任意に改造したNative式の意味やGPU Captureの真正性を証明しない。

```csharp
// 作者が公開C#から構築済みのDeferred producer "scene"を保存。
// namesはその宣言と一致させる。固定命名規則ではない。
var archive = StaticProbePipelineAsset.Create(job.SaveCurrent(session),
    [probe], [visibility], [
        new(StaticProbePipelineBindingTarget.DeferredLighting, "scene", "probe_0",
            probe.DiffuseProbe.Id, StaticProbePipelineComponent.Diffuse),
        new(StaticProbePipelineBindingTarget.DeferredLighting, "scene", "reflection_0",
            probe.DiffuseProbe.Id, StaticProbePipelineComponent.Specular),
        new(StaticProbePipelineBindingTarget.DeferredLighting, "scene", "probeDepth",
            probe.DiffuseProbe.Id, StaticProbePipelineComponent.Visibility)
    ]);
File.WriteAllBytes("room.tpb", archive.Save());

var current = StaticProbePipelineAsset.Load(File.ReadAllBytes("room.tpb"));
var next = current.WithProbe(
    StaticProbeAsset.Load(File.ReadAllBytes("room.spb")),
    StaticProbeVisibilityAsset.Load(File.ReadAllBytes("room.spv")));
// next.Save()全体を既存Asset候補として送る。
```

## 再Cookしないpaired更新

2引数`WithProbe`は、Probeとそのexact SPVを一つの新Archiveへ交換する。ID／kind／位置／半径／parallax／Cube shape・mip、SPV CaptureSize／near／farはShaderに埋め込まれるため保持する。同じ配置でCapture geometry／照明から再Bakeした値を受理し、変更した配置やCapture条件は作者が公開宣言から再Buildする。

明示したradiance／VisibilityのCubeだけを交換し、他のProbe、Cube、Uniform／Light／Shadow、Shader製品、Pass／Resource／History宣言を保持する。純粋な候補作成でCook／GPUを起動しない。両Assetの完全hashが同じなら元instance／元Archive全bytesを返す。

Visibilityを所有するProbeの1引数`WithProbe`は、完全同一SPBのno-op以外を`PROBE_PIPELINE_VISIBILITY_PAIR_REQUIRED`で拒否する。古いSPVを残したradiance単独更新を防ぐ。組合せ違いは既存`PROBE_VISIBILITY_PROBE_MISMATCH`等の具体的Codeで拒否する。

## Consoleでの操作

`--pipeline <TPB2> --probe-file <SPB1> --visibility-file <SPV1> --gpu-game-view`で開く。PowerShell入口は`-Pipeline`／`-ProbeFile`／`-VisibilityFile`／`-GpuGameView`。遮蔽fileの指定にはProbe fileとTPB2が必要である。起動時にTPB2を適用し、編集欄の2fileは同じApply操作で明示再読込する。最初からfileが破損／欠損していても起動でき、読込時に診断する。

両fileをbounded readし、pairと新Archiveを検査してから、既存の一つのAsset transactionへ渡す。順次fileを書き換える途中で古い組合せを読んでも、Probe associationが違えば拒否する。任意の外部file writerに対するfilesystem transactionを提供したとは扱わない。

同pairは通信・Epoch・History・GPU共有接続を変更しない。成功時はSimulation／Game／入力履歴／pending／CodeEpoch／SimEpochを保ち、RenderEpochを一度進める。GPU候補とreply容量を検査して公開し、受理済みPackageからGame ViewのGPU共有を再接続する。

Game Viewは1920×1080で実行するため、作者のDeferred宣言もその解像度に必要な予算を明示する。今回の最小構成は`compose.Deferred(..., memoryBudget: 256L * 1024 * 1024)`を使用し、既定64MiB／許可上限256MiBは変更しない。低解像度の候補受理を1080pの容量認証とは扱わない。

SPB片側破損、SPV片側破損、有効だが対応しないpair、配置／recipe不一致、GPU／reply予算拒否では、旧Snapshot／frame／warm History／RenderEpoch／共有接続を保つ。fileを修復すれば同じApply操作で再試行できる。

## 完全保存と現在性

`render-pipeline` EncodingVersion3がTPB2の全bytesを所有する。旧1=DPV、2=TPB1を維持し、Simulation／Snapshot／wire schemaを変更しない。完全Save、別PID復元、Runner再起動に元SPB／SPV fileやcompiler／Capture source pathを要求しない。新RendererのHistoryはcoldから始め、cold同士を同じScene／Tick／蓄積順で比較する。

InspectはArchive、内DPV、全SPB／SPV、Cube、Bindingとrecipe／出所を区別する。保存物を表示してもCapture Sourceの最新性は認証せず、`SourceCurrentVerified=false`を維持する。最新性はcallerが現在Capture package／Sourceを渡して明示照合する。Scene変更の自動検出、毎Tick再Bake、atomicな複数donorの自動再Captureは別の工程である。

今回の主要確認はMaterial／DeferredのAPI交換、Sample CoreCLR／NativeAOTと生成SDK2 CoreCLRのConsole操作、旧版保持、同pair no-op、完全Save／cold復元／Runner再接続、通常画像転送0と正常資源回収に限る。一般Scene品質、1080p再Bake性能／長期60、他Target／全旧回帰／CI／正式保存点は別受入。
