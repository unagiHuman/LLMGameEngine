# Console／SDKの静的Probe Asset Reload

2026-10-06。「つぎよろ」の対象。[独立SPB1](static-probe-asset-v1.md)を、既存の[Console／SDK描画Package交換](development-deferred-pipeline-v1.md)へ接続する。[実装・主要確認・残務](../plans/development-probe-pipeline-progress.md)を参照する。

## 作者の宣言と保存

`StaticProbePipelineAsset`は、作者が組み立てたowned DPV、1〜2個のSPB1、使用するCube Bindingへの明示参照を所有する。参照はMaterial defaultのMaterial ID／Cube名、またはDeferred lightingのproducer ID／Cube名と、Probe ID／DiffuseまたはSpecular成分を指定する。Shader製品を作り直したり、Pass列を固定したりせず、既存の型付き宣言とowned製品へ接続する。

TPB1として保存し、Consoleの`render-pipeline` EncodingVersion2へ渡す。旧EncodingVersion1のDPVはそのまま使う。同じVisual slotを使い、Simulation／Snapshot／wireのschemaとAsset数8／9を維持する。独立SPB1は1MiB、TPB1全体と内側DPVはそれぞれ512KiBで、同じ予算とみなさない。重複するCube bytesも実保存量に含め、上限超過を明示拒否する。

Create／Loadは全Probe／Packageを検査し、指定pathの存在、重複、成分、Cubeの全hashとshapeを照合する。Probeの位置・範囲等がShader式へ正しく反映されたことを、Cube Binding照合だけで再証明しない。Material defaultより明示Scene ProgramBindingが優先する既存契約を維持し、暗黙overrideしない。

```csharp
// 作者が組み立てたDeferred producer "scene"に、Probeの両成分を接続済みとする。
// Cube名は作者の宣言と一致させる。これは固定Pass列や必須の命名規約ではない。
var archive = StaticProbePipelineAsset.Create(job.SaveCurrent(session), [probeAsset], [
    new(StaticProbePipelineBindingTarget.DeferredLighting, "scene", "probe_0",
        probeAsset.DiffuseProbe.Id, StaticProbePipelineComponent.Diffuse),
    new(StaticProbePipelineBindingTarget.DeferredLighting, "scene", "reflection_0",
        probeAsset.DiffuseProbe.Id, StaticProbePipelineComponent.Specular)
]);
File.WriteAllBytes("room.tpb", archive.Save());

var current = StaticProbePipelineAsset.Load(File.ReadAllBytes("room.tpb"));
var updated = current.WithProbe(StaticProbeAsset.Load(File.ReadAllBytes("room.spb")));
// updated.Save()をrender-pipeline EncodingVersion2の候補として送る。
```

## 再Cookを必要としない更新

`WithProbe(candidate)`は、同じID／kind／位置／影響半径／parallax box／Cube shape・mipを持つProbeだけを置換する。Shaderへ埋め込まれる値はfloat bitsで同一を要求する。指定されたCube Bindingだけを変更し、他のCube、Uniform、Light、Shadow、Geometry／Shader製品、Pass／Resource／History宣言を保持した新DPV・TPB候補を返す。Compile／Cook／GPU処理をこの純粋な候補作成で実行しない。

同一の完全SPB保存hashなら、`WithProbe`自身が同じinstanceを返す。内DPVの圧縮表現を含め、元Archiveの全保存bytesを維持する。`Create`は入力DPVとcollectionを所有コピーし、`Save`／`OwnedPipelineBytes`はコピーを返す。

位置・範囲・parallax・shapeが変わる場合は、作者が公開C#の宣言から再Buildして新Archiveを作る。Probeの自動再Bake、任意Scene変更の暗黙追従、暗黙の代替表現は加えない。

## Consoleの更新・失敗・再接続

`--probe-file <probe.spb>`はTPB1の`--pipeline`と`--gpu-game-view`を必要とする。起動時はTPBを適用し、SPBは`Apply Probe`押下時に編集欄のpathから再読込する。初期SPBが欠損・破損していてもConsoleは起動でき、明示読込で診断する。

ConsoleでProbeファイルの明示再読込を行い、受理済みTPBから新候補を作って既存Asset transactionへ渡す。同じ保存bytesはno-opとし、通信・Epoch・History・共有接続を更新しない。成功候補はGame／入力記録／pending／CodeEpoch／SimEpochを保持してRenderEpochを進め、必要診断とwire予算を検査した後に公開する。通常Game Viewは受理したowned PackageからGPU共有資源を再接続する。

不正file、配置／shape違い、内部SPB／TPB破損、候補GPU／reply予算の失敗では、旧Snapshot、Color／Depth／ID、warm History、RenderEpoch、共有表示接続を保持する。ファイルを修正すれば同じ公開操作から再試行できる。拒否を成功として保存せず、具体的なCodeを出す。

完全SnapshotはTPBとSPB1の全bytes、recipeとprovenanceを所有する。保存後の復元／Runner再起動に元Probe file、Shader compiler、Capture source pathを要求しない。新RendererのGPU Historyはcoldで再開し、同じScene・tick・蓄積順のcold同士で比較する。正常終了時にはproducer／consumerのGPU資源・共有NT handle・processを回収する。

## Inspectと現在性

TPB／DPV／SPB／Cubeのhash、recipe／Capture・Shadow出所、明示Bindingを機械可読に取得できる。保存物Load／receiver表示はCapture Sourceの最新性を認証しない。現在性はcallerの明示Capture package／frameとSPB1の`RequireCurrentSource`で別に確認する。保存hashは完全性・依存識別であり、真正性や積分の再証明ではない。

## 今回の主要確認

小型Deferred＋History構成で、元Probe／更新ProbeのArchiveを作る。Sample CoreCLR／NativeAOTと生成SDK2 CoreCLRの実Consoleで、ファイル再読込→成功交換→Color変化／同Simulation→実1080p Present、壊れたfile後の旧warm保持とretry、完全Save・別PIDcold復元・exact Restart後の再表示を対象とする。通常画像readback／CPU画像転送0と正常回収を確認する。

一般GI品質／visibility／parallax、動的GI／多bounce／Probe streaming、自動file watcher／自動Bake、1080p再Bake性能・長期60、他Target、LLM制作pilot／DF5、全旧回帰／CI／正式保存点は別工程。
