preview GIFはローカルのみのLLM解析用で、リポジトリには含まれない。必要時に生成し、解析後は削除してよい。記録されたパスや録画情報は参照用で、ファイルの存在を保証しない。

# 三連撃の斬撃・三日月リボン

剣の振りに同期する三日月状の斬撃Sample。薙ぎ、逆方向の斜め斬り、強い切り上げを、白い刃線とcyan／violetの内側、両端の先細り、短い火花、周辺照明、控えめなBloomで構成する。[6秒の実録画](preview.gif)／[AI参照metadata](ai-sample.json)。安定IDは`vfx.sword-slash-combo`。

公開Compute Geometry／Surface／HDR Forward／Bloomを再利用するゲーム側の制作で、エンジンDLL・Backend・頂点ABI・保存schemaを変更しない。画像atlasは不要。`slash.json`と4個のC#を一緒に複製して使う。

| 操作 | Source |
| --- | --- |
| 3連撃の開始時刻、速度、角度、軌道面、帯幅、尾、火花、HDR色 | `SlashRibbon.cs` |
| 剣と練習台、Camera、Bloom | `Scene.cs` |
| 斬撃に同期する青紫の周辺光 | `SlashAppearance.cs` |
| Live入口、毎Frame入力、Source Inspect | `Module.cs` |

開始は.55／2.30／4.10秒、剣の振りは.22／.24／.28秒。帯は直近.22秒の作者軌道を再生成し、最後の火花を含め4.86秒までに消える。絶対clockをmoduloで繰り返さない。各帯は64segmentの実connected stripで、外縁を剣先の過去位置に、内縁をradial方向へ狭めて三日月を作る。`EvaluatePose`のRoot／Tip／NormalをSceneの金属剣へ使い、GPUの帯と同じ軌道へ同期する。

3strip390頂点＋24spark96頂点＋未描画padding26頂点、固定512頂点。1ComputeからRGBA32Fの256×4 Bufferへ通常32byte Position／Normal／UVを生成する。火花は固定出生時刻と解析速度・重力で動き、現在Cameraから方向付きbillboardを組み立てる。通常Drawで粒子ごとのCPU更新や生成頂点／画像のreadbackを追加しない。既存Geometry guardの16bytes検査metadataは維持する。剣instanceのtransformと周辺光はCPUから更新する。

作者Planは8Pass／6Compute／8Buffer／0History。明示Bloomはthreshold.85／intensity.62／narrow3px／wide22px。Target Toneを含め既存24Pass／4History等の上限内に保つ。Opaque練習台と剣は通常Depthによって遮蔽する。帯は透明sortを必要としないAdditiveで、煙の吸収や局所影は含まない。

repository rootから新しい出力directoryを指定する。

```powershell
$env:ENGINE_SHOWCASE_RENDER_THREAD = '1'
$env:ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT = '1'
pwsh -File eng/engine.ps1 render showcase --watch --live-source assets/showcase/vfx-slash-lab/slash.json --output artifacts/vfx-slash-lab/my-new-run --frames 360 --animation-step 0.016666667 --save-pipeline false
```

独立focused検査は、公開APIを持つ受理済みCoreCLR DLL directoryを明示して実行する。エンジンSourceは再Buildしない。

```powershell
pwsh -File eng/verify-vfx-slash.ps1 -ProductDirectory artifacts/line-renderer/products/live-v2 -OutputDirectory artifacts/vfx-slash-lab/my-new-check
```

2026-10-10の限定Windows CoreCLR／HDR Forward／GPU1でfocused16（CPU／Cook含む）passed。独立doubleのGPU strip位置差最大4.54µm、同clock exact、描画後owned SaveCurrent236,632bytes、同じScene入力のbindingなしcold exact、失敗候補の旧版保持、全回収を確認した。保存するのはShader／入力clock／Material defaultsで、Scene Meshや武器pose履歴をPipelineへ自動保存するものではない。

最終video-v1／profile-v1は各360Frame／Camera359変更、1080p producerと1440×810共有Present、History0、通常画像転送0、正常回収。受理済みLine Rendererの5Engine DLLと4個のゲームC#は両runの前後・run間で一致する。Profileのwarm330件はnative17stage span中央値1.764288ms／p95 2.61384ms、頂点Compute中央値.005632ms。共有publication copy／consumer Presentを含まず、activeとidle clockを含む短いrunで、安定60FPSの証明ではない。[原本](../../../artifacts/vfx-slash-lab/performance-summary.json)／[進捗](../../../plans/vfx-slash-sample-progress.md)。

previewは実GPU Capture120枚から960×540へ縮小した6秒のGIF。生成画像や補間frameは使わず、50msの表示時間は録画のsimulation cadenceで実機FPSではない。短い手続き的斬撃の見本であり、全視点・長時間・完成したゲーム空間の品質認証ではない。

キャラクターanimationへ接続する未知の武器attachment履歴、Scene衝突／damage、火花の反発、前頂点Motion／Temporal、GPU2、SDK同梱、NativeAOT、他Targetは別工程。動く剣の任意履歴が必要なら、ゲーム側のpose記録とLine／Geometry入力などを追加する。
