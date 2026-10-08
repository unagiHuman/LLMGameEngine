# 静的Probeの反射方向・Box parallax品質評価

2026-10-06の後続は[色差の分解・反射先配置と遮蔽](probe-colour-and-reflection-placement-progress.md)。GPU部品の再合成が全点一致し、主差をCube samplingへ局在した。公開の重要hit診断とBox出口を追加し、donor配置・SPV／coverageを比較した。下記の未切り分け／次工程は本測定時点の履歴として読む。旧HDR2条件failedと基準は維持する。

2026-10-06。ユーザーの「次は反射方向・Box parallaxの品質評価」に対応した。[公開方向API・評価契約](../spec/static-probe-reflection-quality-v1.md)。評価実装と測定を完了した。方向契約は確認済みだが、GPU HDR照合2条件は未解決で、全検査成功として扱わない。

## 制作と独立参照

`MaterialSpecularProbe.SampleDirection`をForward Material／Deferred G-buffer照明へ公開した。既存`Radiance`と同じtyped `WorldDirection`を独自Cube読取や診断Shaderへ接続できる。重み・coverage・LOD・BRDFは方向APIに含めない。既存`Radiance`、Shader ABI、Bake積分、保存形式を変更していない。Catalog v26／21契約の実UTF8は32,753bytesで、既存32KiB制限内である。

標準C#の公開Scene／Camera／Material／Jobから、実receiver quadを描画した。閉じたAABB室（1instance／12triangle）と斜め壁・柱・戸口を含むworkshop（14instance／148triangle）の各C32 Captureを一度だけ行い、同じ保存Probeを使う。Diffuse3、Specular16／5mip、Samples32、near0.05／far12。各Sceneで2 orthographic Camera、3 roughness（0.1／0.45／0.85）、3 receiver、Box無し／有り／方向出力の18viewを測定した。計36 Forward viewに加え、Deferredの方向を一つ別対照で確認した。Captureは各Runtime合計12面で、Camera／roughnessごとには再Bakeしない。

反射rayは実receiver平面についてCamera ray originを鏡像へ移して求める。doubleの実triangle first-hitを方向の参照とし、Boxのproxyも12triangleの独立交差で求める。Probeから実hitが見えるかは別rayで検査する。receiverのtriangle edge近傍を除いたROIで、AABBは各Camera77pixel、workshopは各74pixel／3receiverを調べた。

## Box補正の効果と限界

角度は実形状の反射hitからCapture位置への方向との差。2 Cameraのhit数で重み付けした平均で、roughnessごとに同じ幾何方向を使う。missは角度平均へ混ぜず別に記録する。

|Scene|Box無し 平均／最大|Box有り 平均／最大|反射hit／miss|Probeから見えないhit|
|---|---|---|---|---|
|閉じたAABB室|24.313°／50.644°|0°／0°|154／0|0|
|workshop|48.701°／157.295°|5.282°／140.631°|117／31|27|

AABBの0°は独立した実形状とproxyが同一であるcontrolの結果で、GPUが全座標でexactという意味ではない。workshopはCamera0で平均8.187°／最大140.631°、Camera1で平均1.774°／最大64.471°。平均の改善に対し、非AABB形状や先行する遮蔽物、戸口から外へ抜けるrayに大きな残差がある。Camera0の64hit中27hitはCapture位置から見えず、一枚のCubeではその反射先を取得できない。

同じprefilter Cubeについて、選んだ方向と実hit方向から読むRGBの距離も記録した。これは受光点の真のradianceやpath tracing参照ではない。

|roughness|AABB Box無し→有り 平均RGB距離|workshop Box無し→有り 平均RGB距離|
|---|---|---|
|0.10|2.3671→0|0.96215→0.00422|
|0.45|1.9094→0|0.80688→0.03742|
|0.85|0.99637→0|0.44487→0.03586|

workshopではBox有りの色差がroughnessと単調には改善しない。畳み込みにより低解像度Cubeの色が似ても、隠れたhitや誤った幾何方向が直った証拠にはならない。単一補正方向＋既存GGX-prefilterは、receiver位置の全GGX lobe積分でもない。

## GPU数値照合と残る2条件

Windows／RTX 4070 Laptop GPU、Vulkan 1.4.341。同じ固定Shader入力とsource段階でCoreCLR／NativeAOTを排他実行した。

|確認|CoreCLR|NativeAOT|
|---|---|---|
|全数値観測|37条件中35条件が基準内|37条件中35条件が基準内|
|Forward方向 最大encoded RGB差|0.00008270未満（基準0.0003）|0.00008270未満（基準0.0003）|
|Deferred方向 最大encoded RGB差|0.00005863未満（基準0.0003）|0.00005863未満（基準0.0003）|
|AABB Box／roughness0.1 HDR 最大RGB距離|Camera0: 0.01437345／Camera1: 0.01526463|Camera0: 0.01437345／Camera1: 0.01526443|
|正常Renderer回収|21、Created=Destroyed=2,027、live0／allocation0|同左|
|通常Draw|画像／tensor readback0|画像／tensor readback0|
|owned cold復元|代表AABB BoxのHDR／RGBA全値一致|同左|

HDRの基準0.006を上の2条件が超えるため、両Runtimeの`report.json`／helperは**failedを維持**した。方向13条件と他HDR22条件は全て基準内。全36view、Deferred、回収を先に保存してから元の数値条件を判定するため、最初の失敗で残りの品質観測を失わない。`report.checks`は最初のfailedで112件、全37条件の判定は`summary.gpuContractObservations`にある。

最初のcore-v1では高roughnessのCube corner参照差を見つけ、評価専用Samplerを[Vulkanの推奨3 incident corner平均](https://docs.vulkan.org/spec/latest/chapters/textures.html)へ修正した。既知1px面値1／4／9→14/3で参照を確認した。仕様は別corner処理も許すため、現在Deviceの限定照合とする。旧`TextureCubeAsset.Sample`／Bake／旧oracleと許容値は維持する。

core-v2／v3で残る低roughnessの差は、実GPU方向を参照へ入れても最大約0.0128で残った。反射符号／Box exitの重大不具合は見つからなかったが、色sampling／有限補間／BRDFのどれが残差を作るかは未確定である。座標fit・許容値拡大・旧製品変更を行って成功扱いしない。

## 原本と再実行

- 最終原本: `artifacts/probe-reflection-quality/core-v3`／`native-v3`。summary、HDR raw、PNG、Capture DPV、SPB、owned DPV、製品／Shader hash、実コマンド、teardownを保持する。
- `core-v1`／`core-v2`のfailed原本と、corner・sampling・position感度・実GPU方向の診断解析を保持する。Python解析は固定Asset／ROIの切り分け専用で、汎用codecや受入検証器ではない。
- 最終Core Buildは0警告／0エラー。Native publishも成功。8担当fileの最終Build／GPU前後hashは変更0。全エンジン依存の独立snapshot認証とは区別する。公開CLIのCPU53検査、重複引数／固定Shader欠落の拒否、PS parseを確認した。
- [確認helper](../eng/verify-static-probe-reflection-quality.ps1)はbuilt製品と固定Shaderを受け、一度だけ実行する。例は公開契約に記載。全数値条件が満たされるまでは終了code1を返す。

## 次の判断

1. 低roughnessの残るHDR差をGPU Cube sampling・BRDF・raster補間の単位で切り分ける。方向差だけの原因とせず、確認できた契約だけを修正する。
2. 同workshopで重要な反射先をCapture位置から見られるdonor配置・明示coverageを比較する。1〜2 donorと現SPVは選択に利用できるが、receiver visibilityを反射hit visibilityの保証としない。
3. 複数法線／斜めreceiver、Box内外・境界の実GPU品質へ拡張し、必要なSceneでは公開Depth資源を使うparallax補正やSSR等の明示fallbackを選ぶ。追加手法は実hit・画面外／隠れた面・時間／容量を同じ参照で評価する。

本工程では新Console UIやwatcherを追加しない。動的Probe／多bounce／streaming、一般GIの完成、1080p品質・長期60、他GPU／Target、LLM制作評価、全旧回帰／CI／正式保存点は別受入である。
