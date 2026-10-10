# 枝分かれする落雷の制作Sample契約

2026-10-09。[Lightning Lab Source](../assets/showcase/lightning-lab/README.md)は、公開`RenderLineDefinition`、通常Material Surface、HDR Additive、MultiScale Bloomと公開Lightingを組み合わせるゲーム側の有限演出。エンジンの新API／Backend／packet／保存schemaを追加せず、受理済み`artifacts/line-renderer/products/live-v2`を再利用する。実測と確認範囲は[制作記録](../plans/lightning-sample-progress.md)へ保存する。

## 公開Sample入口

Live manifestは`assets/showcase/lightning-lab/lightning.json`、entryは`Samples.Lightning.LightningModule`。4個のC#をLiveでCompileする。`LightningLabScene.Frame(time)`は演出とCameraを同じ時刻で更新し、`FrameAt(effectTime, cameraTime)`は二つの時刻を明示できる。`Compose`はForwardと明示MultiScale Bloomを組み立て、TargetのToneへHDR Colorを返す。

`LightningGeometry.Start`／`Evaluate`／`Paths`／`Channel`／`Impact`／`Sparks`はSampleの制作helper。配布engineへ新しいGPU粒子APIを追加したものではない。時刻は有限の0〜86400秒、event indexは0か1。その他の値は契約例外で拒否する。

## 有限の時刻と点列

二つのeventは0.7秒／3.25秒から各1.5秒。leaderはevent開始後0.22秒で主経路の末端へ到達する。本放電は0.14秒、開始後0.25秒で0.075秒の再放電、0.49秒で0.105秒の再放電を行う。弱いchannel tail、接地、火花も同じevent ageから有限の減衰を評価する。開始前／event終了後は全gainと照明pulseを0へ戻す。絶対時刻をmoduloで繰り返さず、同じevent／時刻は同じ経路と値を返す。

主経路は35点、6枝は各9点。eventごとの固定seedを持ち、枝の先頭は主経路の選択した点へ一致する。上端3.85mから着地点0.17mへ下降し、放電中に経路を毎frame無関係な乱数へ置き換えない。leaderでは主経路だけを現在の伸長位置まで切り出し、本放電時に全経路と枝を使用する。

白い芯の主幅0.018m、青いhalo0.085m、枝の幅はそれぞれ0.52倍。公開helperのWidthCurve、bounded Miter、Round capでMeshを作り、芯とhaloを別々のAdditive Materialで描く。主経路と火花は明示したCameraでView alignment、接地の48点ringと9本arcはFixedNormal／UnitY。世界点をidentity Worldへ置き、既存32byte頂点ABIを使う。

火花は20本の作者ballistic streak。eventの経過時刻から現在位置と直近0.045秒の位置をCPUで評価する。作者の水平面より下へ落ちた線は有限の点へcollapseする。Sceneのcollision結果やGPU simulationのcheckpointを使わない。

## Material、照明と更新

`LightningAppearance.Emissive`は公開Material Native式でUV断面coverageを評価し、HDR radianceへ`lightningGain`とcoverageを一度掛けてEmissionへ出す。LightingRadianceは0で、白い芯、青いhalo、接地arc、暖色火花をunlit Additiveとして合成する。CastShadow=false、通常opaque Depthの遮蔽を利用する。

Stageは通常opaque Surface。固定night Directionalに、本放電と同期するDirectional／PointLightを加える。光の有限pulseは同じ`Evaluate`のIlluminationを使う。局所Shadowと電気的なエネルギー保存をこのSampleで保証しない。

毎frameの全Mesh候補をScene editより先に生成する。ひとつの`Scene.TryEdit`のdraft内でMaterial値とLightingも構成し、成功時にGeometry、scalar gain、LightingとCameraを一括採用する。Meshとscalar値だけの変更では同じCook済みMaterialを再利用する。HDR色や断面式を変えた場合は新Material候補をCookする。

Bloomはthreshold0.8、intensity0.65、narrow4px／wide26px、wide fraction0.42、downsample3／maximum prefilter1。`BloomEnabled=false`は比較検査用にForward Colorを直接返す。GPU History／Temporalは使用しない。

## 保存と転送、対象範囲

CPU点列から通常Meshを作り、GPUへuploadする。通常画像転送0の確認はCPU Mesh upload0を意味しない。GPU粒子simulation／NumericHistory／一般attachment履歴は使用しない。

`SaveCurrent`の保存対象は受理済みShader／Material defaults／uniform。focused-v2では現在の4個のgain・Material／light defaultsを225,649bytesへ所有し、新ownerのbindingなしcoldで同じcaller-supplied Scene Meshを渡してHDR／表示のexact復元を確認した。CPUの点列やScene MeshはPipelineへ自動保存されない。Scene込みの完全owned保存やGPU checkpointとして扱わない。

今回の対象はWindows CoreCLR／HDR Forward／GPU受付容量1。focused16（CPU6／Cookを含む）とGPU、実Live／Profileの共有表示・通常画像転送0・回収、保存・同Scene bindingなしcold・不正候補の旧owner保持を確認した。受理済みDLLを再利用したsample-only検査で、全root Buildの認証へ拡張しない。GPU2、NativeAOT、SDK同梱、他Target、安定60FPS、一般Scene collision、Temporal／前頂点Motion、局所Shadow、物理的な放電solverは今回の確認へ含めない。
