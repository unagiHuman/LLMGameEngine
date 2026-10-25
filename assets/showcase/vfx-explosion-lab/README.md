preview GIFはローカルのみのLLM解析用で、リポジトリには含まれない。必要時に生成し、解析後は削除してよい。記録されたパスや録画情報は参照用で、ファイルの存在を保証しない。

# 爆発・体積火球から煙への遷移

白い点火から非対称な橙色火球が急展開し、明部と暗い穴が分かれた火球を、上昇する煙と暖色の火の粉へ引き継ぐ小型爆発Sample。地表の薄い衝撃wave ring、床と周囲のblockを照らす暖色光、Bloomを同期する。[実録画](preview.gif)／[AI参照metadata](ai-sample.json)／[Sample契約](../../../spec/vfx-hit-samples-v1.md)。

公開Bounded Volume／共有GPU Particle Effect／透明Temporal／Line Renderer／HDR Forward／MultiScale Bloomを組み合わせたゲーム側の制作。新しいEngine API、Backend、頂点ABI、保存schemaは追加しない。火球は作者が定義した発光・吸収fieldで、流体・燃焼simulationではない。

## 複製とLive入口

`explosion.json`と`Scene.cs`、`ExplosionVolume.cs`、`ExplosionAppearance.cs`、`Module.cs`を一緒に複製する。namespaceを変更する場合はmanifestの`type`も合わせる。Live hostには`explosion.json`を渡し、AI参照metadataの`ai-sample.json`とは区別する。

既存の受理済みCoreCLR／Line Renderer製品を使う入口例。repository rootから、新しい出力directoryを指定する。

```powershell
$env:ENGINE_SHOWCASE_RENDER_THREAD = '1'
$env:ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT = '1'
& .tools/dotnet/dotnet.exe artifacts/line-renderer/products/live-v2/Engine.GraphicsShowcase.Live.dll --engine-root . --shaders artifacts/ocean-quality-q1/fixed-shaders/a --watch --live-source assets/showcase/vfx-explosion-lab/explosion.json --output artifacts/vfx-hit-samples/my-explosion-run --frames 360 --animation-step 0.016666667 --save-pipeline false
```

## 演出とclock

0.65秒から一回だけ点火する。火球は約0.38秒で展開し、四つの異なるlobe、三次元value noiseを二尺度重ねた明暗、侵食する穴、短い白い核を作る。発光・吸収は1.85秒までに終了する。暖色の火の粉24個は0.65秒に出生し、2.30秒までに終わる。煙は0.74秒の14個burstから始まり、0.80〜1.10秒に追加出生し、寿命2.85秒で3.95秒までに終わる。地表ringは0.65〜1.29秒、周辺のPoint Lightは火球clockへ同期する。絶対clockをmoduloで繰り返さない。

`ExplosionLabScene.Frame(elapsed)`は効果とCameraへ同じclockを渡す。`FrameAt(effectTime, cameraTime, width, height, cameraOverride)`は時刻を分け、固定効果の多視点確認やCameraの差し替えができる。clockは有限0〜86,400秒。`Input(effectTime)`は共通clockの`GpuParticleEffectFrame`を、`VolumeAmount(effectTime)`は有限火球のAmountを返す。

Liveの`Parameters`は`Particles.PassId`へ`Particles.WithFrame(Input(elapsed))`、`Volume.IntegratePass.Id`へ`Volume.WithValues(elapsed, VolumeAmount(elapsed))`を渡す。Scene Frame、粒子packet、体積field、周辺光を同じ効果clockへ揃える。変更した作者recipeや密度式は新しい候補としてCookする。

## 構成と調整箇所

火球は固定world ellipsoid内を16 midpointで積分し、同Viewのopaque Depthで終端をclipする。ellipsoidは中心(0, 0.90, 0)m、半径(1.15, 1.30, 1.15)m。固定Bounds内の密度座標を時間で拡大・上昇させる。炎の明部だけをHDRへ強く残し、細部の吸収との差で立体的な見え方を作る。

煙64slotと火の粉32slotを、一つの128slot全球depth sortへまとめる。余り32slotは未使用。共有粒子History二つと透明View History二つを使用し、体積fieldはHistoryを追加しない。煙は出生点に基づく有限curl変位と風、ageによる拡大・回転・侵食で流す。逐次流体advectionではない。

original procedural煙atlasは4frame×64×64のstraight RGBA、火の粉atlasは24×24。煙はvalue noiseを重ねた曲がったbillow、穴、上側の明暗をCPUで生成してMaterialの所有素材にする。画像生成サービスや外部texture downloadは不要。色・opacity・HDRの寿命曲線は`CreateOptions`で指定する。

| 変更したい内容 | 主な入口 |
| --- | --- |
| 点火時刻と火球の終了 | `ExplosionVolume.StartSeconds`／`FireDurationSeconds`／`Amount`と密度Native式 |
| 火球の位置・包絡・品質 | `ExplosionVolume.Options`／`Medium`のlobe、noise、侵食、発光・吸収式 |
| 煙の出生、寿命、流れ、サイズ、opacity | `ExplosionLabScene`のconstructor／`CreateOptions` |
| 煙の形と穴、火の粉texture | `ExplosionAppearance.SmokeAtlas`／`EmberAtlas` |
| 火の粉の数、速度、重力、色、減衰 | `ExplosionLabScene`のconstructor／`CreateOptions` |
| 地表ringの位置、幅、速度、色 | `ExplosionLabScene.Shockwave`／`ShockwaveGain`、`ExplosionAppearance.Ring` |
| 周辺光 | `ExplosionAppearance.Lighting`／`LightAmount` |
| 台座、構図、露光、Bloom | `ExplosionLabScene`のconstructor／`Camera`／`Compose` |

火球の開始時刻・寿命はCPU側のAmountだけでなくNative式にも定数がある。変更時は両方を揃え、粒子scheduleと光も同じ意図へ合わせる。発光を上げるだけで白い球へ潰さず、吸収、穴、光る面積、Bloomと露光を一緒に調整する。

地表ringは公開Line RendererからCPU Meshを作り、通常GPU Mesh uploadを行う。減衰を頂点UV.xへ入れ、Material bindingを固定して煙のappearance Historyを毎frame変えない。UV.xはこのSampleではgainとして使うため、長手方向のtexture用UVへ移植するときは契約を変更する。

## 保存と確認範囲

`SaveCurrent`は受理済みShader、finite particle packet、体積のclock／Amount、Material／light defaultsと所有atlasを保存する。GPU History checkpointは保存しない。cold復元では有限出生から粒子を再構成し、透明View Historyは新規に始まるため、warm状態との画像比較には同clock／CameraでHistoryを落ち着かせる必要がある。

cold復元には同じcaller-supplied SceneのMesh、instance、Cameraを渡す。CPU ring Meshや舞台GeometryはPipelineへ自動保存されない。火球は透明煙をresolveした後へ重ねるため、煙と体積を同時積分するjoint opticsは近似である。局所影、燃焼、爆風圧力、物理破壊、rigidbody破片、一般Scene collision、damageは含まない。

独立Probe入口は以下。受理済みEngine DLLを直接参照し、着弾と爆発の公開Sampleを検査する。新しい出力directoryを指定する。

```powershell
pwsh -File eng/verify-vfx-hit-samples.ps1 -ProductDirectory artifacts/line-renderer/products/live-v2 -OutputDirectory artifacts/vfx-hit-samples/my-new-check
```

Sampleの対象はWindows CoreCLR／HDR Forward／GPU1。既存の保存容量・Pass／History／Native等の上限内で制作し、上限を引き上げる契約を追加しない。1080pの体積recordには既存Extended resource profileと128MiB Storage budgetを明示する。録画の表示間隔を実機FPSへ読み替えず、全root Build、安定60FPS、全視点・長時間の品質認証には拡張しない。GPU2、SDK同梱、NativeAOT、他Targetは別工程。

2026-10-10の限定focused14（CPU／API／Cook含む）と所有者回収passed。作者20Pass／15Compute／20Buffer／4History、体積積分Native26。描画後owned SaveCurrent479,604bytesは両atlasと現在defaultsを所有する。同clock numerics exact・同Scene bindingなしcold exact（16回の固定clock History warmup後）・不正候補の旧版保持を確認した。

最終実録画と同SourceのNoCapture Profileは各360Frame／Camera359変更、1080p producer→1440×810共有Present、4History世代1、通常画像転送0・正常回収。Native35stageのwarm330件はspan中央値5.034688ms／p95 7.352736ms、共有copy／consumer Presentを含まずactive／idleを含む。[詳細結果](../../../plans/vfx-hit-samples-progress.md)。Sampleの`preview.gif`は実Capture120枚の6秒GIFで、生成画像・補間frameを使わない。安定IDは`vfx.explosion-fireball-smoke`。

最終実画像でノイズの硬いセル境界を解消し、煙の規則的な格子模様を減らした。火球の細かな破断・自然な煙の分裂、立体照明と時間方向の品質には改善余地がある。self shadowと局所影は含まない。
