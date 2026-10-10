# 着弾・小型爆発Sampleの有限clockと保存契約

2026-10-10。公開APIを使う二つのゲーム側制作Sample。[着弾ガイドと実録画](../assets/showcase/vfx-impact-lab/README.md)／[爆発ガイドと実録画](../assets/showcase/vfx-explosion-lab/README.md)／[限定結果と残務](../plans/vfx-hit-samples-progress.md)。新しいEngine API、Backend、頂点ABI、保存schemaは追加しない。検査入口は`eng/verify-vfx-hit-samples.ps1`。

## Live Sourceとclock

| Sample | manifest／entry型 | 複製するC# |
| --- | --- | --- |
| 着弾 | `assets/showcase/vfx-impact-lab/impact.json`／`Samples.VfxImpact.ImpactModule` | `Scene.cs`、`ImpactGeometry.cs`、`ImpactAppearance.cs`、`Module.cs` |
| 爆発 | `assets/showcase/vfx-explosion-lab/explosion.json`／`Samples.VfxExplosion.ExplosionModule` | `Scene.cs`、`ExplosionVolume.cs`、`ExplosionAppearance.cs`、`Module.cs` |

両Sceneの`Frame`は効果とCameraへ同じ経過時刻を与える。`FrameAt`は`effectTime`と`cameraTime`を分け、効果時刻を保持したCamera変更を扱う。両clockは有限0〜86,400秒、描画幅・高さは正の値。Sampleは絶対clockから有限演出を組み立て、modulo／自動repeatを使わない。Live manifestとAI用`ai-sample.json`は用途が異なる。

## 着弾の作者契約

`Samples.VfxImpact.ImpactGeometry`は`CreateMesh`、`Compose`、`WithTime`、`Material`、`Bounds`、`VertexExtent`、`PassId`を公開する。診断用には`Start`、`Target`、`ProjectileStart`、`SparkLife`、`SparkVelocity`、`EvaluateSpark`、`Pulse`を使う。eventは0／1、event内sparkは0〜31。診断用のCPU式とGPU Native式の定数は変更時も整合させる。

0.65秒と3.00秒に固定位置へHitする。各eventの0.26秒前からtracerが接近し、Hitで短い白い閃光、48segment ring、32火花を発生する。閃光0.095秒、ring0.24秒、火花は約0.28〜0.66秒の異なる寿命。全演出は3.85秒までに終わる。

固定512頂点に二つの連結ring、64火花、二つの閃光と二つのtracerを配置する。通常32byte Position／Normal／UVをRGBA32F 256×4のRetained Bufferへ生成し、既存`GeometryVertices`へ接続する。火花は解析初速と重力で移動し、currentViewへ速度を投影してquadの長手方向を決める。時間外のindexed頂点はcollapseする。高さ0.08mより下の火花を終える条件は作者の水平面処理で、一般Scene collisionではない。

MaterialはAdditive、identity World、CastShadow=false。UV内のevent／形状情報と共通clockからHDR色、断面coverage、寿命減衰を得る。暖色の金属Hitと青白いエネルギーHitでPoint Lightを切り替え、通常opaque Depth、明示MultiScale Bloom、Target Toneを使う。Historyは宣言しない。

`ImpactLabScene.Input(time)`は`Geometry.WithTime(time)`を返す。Liveは`Geometry.PassId`へこの定義を更新し、`FrameAt`が同じ効果clockのMaterialとLightingを供給する。作者Hit位置・時刻はSampleの定数であり、ゲームの命中結果から自動決定されない。

## 爆発の作者契約

`Samples.VfxExplosion.ExplosionLabScene`は`Options`、`Controller`、`Particles`、`Material`、`View`、`Temporal`、`Volume`、`Bloom`、`Input`、`VolumeAmount`、`Frame`、`FrameAt`、`Compose`を公開する。`Input(time)`は共通clockの`GpuParticleEffectFrame`、`VolumeAmount(time)`は有限fireballのAmountを返す。Liveは`Particles.WithFrame`と`Volume.WithValues`を対応Passへ渡す。

`ExplosionVolume.Options`はworld中心(0, 0.90, 0)m、半径(1.15, 1.30, 1.15)m、16stepの固定ellipsoidを宣言する。`Medium`はその中へ四つの非対称lobe、時間で拡大・上昇する座標、三次元hashのtrilinear補間を二尺度重ねたvalue noise、侵食する穴、短い白い核、橙色の明部、非負の吸収／発光を構成する。同Viewのopaque Depthで積分区間をclipし、火球は0.65〜1.85秒の有限Amountだけを使用する。密度・発光はartisticな解析fieldであり、流体・燃焼の保存状態ではない。

共有Particle Effectは煙64slot、火の粉32slotを128slotの一つのglobally sorted Meshへまとめ、余り32slotは使わない。火の粉24個は0.65秒に出生し、寿命1.65秒で2.30秒までに終わる。煙は0.74秒の14個burstと0.80〜1.10秒のRate35追加出生、寿命2.85秒で3.95秒までに終わる。煙のwind／curlは出生位置・時刻に基づく有限解析変位で、逐次advectionではない。

所有素材は煙の4frame×64×64、火の粉24×24のData／Linear／Clamp straight RGBA atlas。煙の重ねたvalue noise、billow、侵食と明暗はCPUで生成する。寿命の色／opacity／radiance／size／回転は公開Optionsへ宣言し、GPU頂点とMaterialへ接続する。共有粒子History二つと透明View History二つを使い、体積fieldはHistoryを追加しない。

地表の衝撃waveは64点のLoop LineをCPUで作り、通常Mesh uploadを行う。0.65〜1.29秒で拡大・消失する。減衰を頂点UV.xへ保存し、Materialは静的bindingに保つ。長手方向textureのUV.x契約を使うLineとは異なるSample用の意味づけである。衝撃waveは通常opaque Depth遮蔽を受け、床への物理作用は与えない。

Forward→透明Temporal→Bounded Volume→明示MultiScale Bloom→Target Toneの順に合成する。透明History weightは0.15。体積を透明煙のresolve後へ重ねるため、煙／火球のjoint opticsとself shadowは完成した物理モデルではない。1080pの体積recordには既存Extended resource profileと128MiB Storage budgetを明示する。既存の保存容量、Pass／Buffer／History／Native等の上限は変更しない。

## 保存・復元と対象範囲

保存は既存`SaveCurrent`の受理済みShader、parameter入力、Material／light defaults、所有atlasを使う。PipelineはScene Mesh、CPUで作る衝撃wave、instanceやCameraを自動保存しない。cold復元にも同じcaller-supplied Sceneを与える。ゲーム側は復元後も効果clock、Scene入力と必要なPass parameterを継続して供給する。

GPU History checkpointは保存しない。爆発の有限birth stateは保存入力から再構成し、透明View Historyはcoldで新規に始まる。warm画像とcold画像の比較は同clock／CameraでHistoryを落ち着かせて行い、初回の過去CameraやMotionが有効なことを前提にしない。体積は独立した現在fieldの積分で、過去の燃焼状態を復元するものではない。

確認対象はSampleの公開C#、有限clock、Cook、既存予算、対象GPU描画、所有保存とcold入力、拒否時の旧版保持、資源回収へ限定する。実録画は`preview.gif`へ置き、実画面と機能確認を分けて評価する。Source・製品・実runの確認範囲は制作記録で固定し、全root Buildや別工程の成功件数へ拡張しない。

Windows CoreCLR／HDR Forward／GPU1のSampleであり、Scene collision、damage、rigidbody破片、爆風圧力、物理破壊、火花の反発、一般surface normalへの自動接続、local-light shadow、流体／燃焼solver、GPU2、SDK同梱、NativeAOT、他Target、安定60FPSと全視点・長時間の完成品質は別工程。既存海Sceneとの同時合成や各Sampleの予算を単純加算する契約も追加しない。
