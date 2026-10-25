preview GIFはローカルのみのLLM解析用で、リポジトリには含まれない。必要時に生成し、解析後は削除してよい。記録されたパスや録画情報は参照用で、ファイルの存在を保証しない。

# 着弾・金属火花とエネルギーHit

金属板へ飛ぶ短いtracer、白い瞬間閃光、長さと寿命が異なる方向付き火花、薄い拡張ring、周辺光とBloomを組み合わせた着弾Sample。一回目は暖色の金属Hit、二回目は青白いエネルギーHit。[実録画](preview.gif)／[AI参照metadata](ai-sample.json)／[Sample契約](../../../spec/vfx-hit-samples-v1.md)。

公開Compute Geometry／Surface／HDR Forward／MultiScale Bloomで作るゲーム側の制作素材。新しいEngine API、Backend、頂点ABI、保存schemaは追加しない。素材atlasは使わず、形とHDR色をC#で定義する。

## 複製とLive入口

`impact.json`と`Scene.cs`、`ImpactGeometry.cs`、`ImpactAppearance.cs`、`Module.cs`を一緒に複製する。namespaceを変更する場合はmanifestの`type`も合わせる。Live hostへ渡すのは`impact.json`で、`ai-sample.json`はAI向けの参照metadata。

既存の受理済みCoreCLR／Line Renderer製品を使う入口例。repository rootから、新しい出力directoryを指定する。

```powershell
$env:ENGINE_SHOWCASE_RENDER_THREAD = '1'
$env:ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT = '1'
& .tools/dotnet/dotnet.exe artifacts/line-renderer/products/live-v2/Engine.GraphicsShowcase.Live.dll --engine-root . --shaders artifacts/ocean-quality-q1/fixed-shaders/a --watch --live-source assets/showcase/vfx-impact-lab/impact.json --output artifacts/vfx-hit-samples/my-impact-run --frames 360 --animation-step 0.016666667 --save-pipeline false
```

## 演出とclock

0.65秒と3.00秒の二つの作者eventを再生する。tracerは各着弾の0.26秒前からターゲットへ移動し、着弾時に消える。白い閃光は0.095秒、ringは0.24秒。各Hitの32火花は出生時刻をわずかにずらし、約0.28〜0.66秒の異なる寿命と解析速度・重力で広がる。全演出は3.85秒までに終了する。絶対clockをmoduloで繰り返さない。

`ImpactLabScene.Frame(elapsed)`は効果とCameraへ同じclockを渡す。`FrameAt(effectTime, cameraTime, width, height)`は効果の時刻を固定したままCameraを動かせる。clockは有限0〜86,400秒。`Input(effectTime)`で作る定義を`Geometry.PassId`へ渡すことで、GPU頂点とMaterialの効果時刻を揃える。Liveの更新例は`Module.cs`にある。

固定512頂点のGPU Meshに64火花、二つの48segment連結ring、閃光とtracerを配置する。通常32byteのPosition／Normal／UVをRetained RGBA32F Bufferへ生成し、既存`GeometryVertices`へ接続する。火花とtracerは現在Cameraへ速度方向を投影した細長いquad。ringと閃光は金属板に合わせた固定面を使い、opaque Depthの遮蔽を受ける。identity World、Additive、CastShadow=false。

火花の高さが作者の水平面0.08mを下回ると頂点をcollapseする。これは床からの反発やScene衝突ではなく、サンプルの有限演出を終える条件。通常Drawでは生成頂点や画像のreadbackを追加せず、既存Geometry guardの検査metadataを維持する。Scene側のMaterial／周辺光はCPUで更新する。

## 調整する場所

| 変更したい内容 | 主な入口 |
| --- | --- |
| 発生時刻、着弾位置、tracerの始点 | `ImpactGeometry.Start`／`Target`／`ProjectileStart`と対応するNative式 |
| 火花の初速、寿命、重力、方向、太さ | `ImpactGeometry.SparkLife`／`SparkVelocity`／`EvaluateSpark`と頂点Native式 |
| 閃光、ring、暖色／青白色のHDRと減衰 | `ImpactGeometry.Material` |
| GPU点列の保守Bounds | `ImpactGeometry.Bounds` |
| 金属板、台座、構図、露光、Bloom | `ImpactLabScene`のconstructor／`Camera`／`Compose` |
| 着弾と同期するPoint Light | `ImpactAppearance.Lighting` |
| Live更新、対応Target、Source Inspect | `Module.cs` |

CPU診断用の軌道とGPU Native式を変える場合は同じ条件へ揃える。火花数やring分割数を変える場合は固定頂点配置、index topology、Buffer extent、Boundsも更新する。

## 保存と確認範囲

`SaveCurrent`は受理済みShader、入力clock、Material／light defaultsを保存する。cold復元には同じcaller-supplied SceneのMesh、instance、Cameraを渡す。Sceneの形状や着弾位置をPipelineへ自動保存する契約ではない。このSampleはGPU Historyを使わず、History checkpointも作らない。

対象変更だけの独立Probe入口は以下。受理済みEngine DLLを直接参照し、着弾と爆発の公開Sampleを検査する。新しい出力directoryを指定する。

```powershell
pwsh -File eng/verify-vfx-hit-samples.ps1 -ProductDirectory artifacts/line-renderer/products/live-v2 -OutputDirectory artifacts/vfx-hit-samples/my-new-check
```

Sampleの対象はWindows CoreCLR／HDR Forward／GPU1。録画の表示間隔は実機FPSを表さない。Sourceと実録画の確認を、全root Build、安定60FPS、全視点・長時間・完成したゲーム空間の品質認証へ拡張しない。一般Scene collision、damage、実弾の物理挙動、壁面normalへの自動接続、火花のbounce、局所光の影、GPU2、SDK同梱、NativeAOT、他Targetは別工程。

2026-10-10の限定focused14（CPU／API／Cook含む）と所有者回収passed。作者8Pass／6Compute／8Buffer／0History、頂点Native20。描画後owned SaveCurrent234,815bytes・同clock exact・同Scene bindingなしcold exact・不正候補の旧版保持を確認した。

最終実録画と同SourceのNoCapture Profileは各360Frame／Camera359変更、1080p producer→1440×810共有Present、通常画像転送0・正常回収。Native17stageのwarm330件はspan中央値1.770688ms／p95 2.561536ms、共有copy／consumer Presentを含まずactive／idleを含む。[詳細結果](../../../plans/vfx-hit-samples-progress.md)。Sampleの`preview.gif`は実Capture120枚の6秒GIFで、生成画像・補間frameを使わない。安定IDは`vfx.impact-sparks`。
