# 三連撃の斬撃Sample・有限軌道の契約

2026-10-10。公開Compute Geometry／Additive Surface／Bloomから作るゲーム側Sample。[制作ガイド](../assets/showcase/vfx-slash-lab/README.md)／[進捗](../plans/vfx-slash-sample-progress.md)。新しいEngine APIやBackendを追加しない。

`Samples.VfxSlash.SlashRibbonDefinition`は`CreateMesh`、`Compose`、`WithTime`、`Material`、`Bounds`、`VertexExtent`、`PassId`を公開する。診断と金属剣の同期には`Start`、`Duration`、`IsActive`、`EvaluatePose`（Root／Tip／Normal）、`EvaluatePath`、`EvaluateRibbon`を使う。clockは有限0〜86,400秒、eventは0〜2、nodeは0〜64、edgeは0〜1を検査する。`SlashLabScene.FrameAt`は効果とCameraのclockを別々に受ける。

3eventは.55／2.30／4.10秒から.22／.24／.28秒の有限sweepを進む。角度の進行は端を保持したsmoothstep、軌道面と半径はeventごとに固定する。各stripの64segmentは現在headから最大.22秒前へ出生clockを補間し、そのclockで剣先の過去位置を評価する。外縁は剣先、内縁はradial方向へ最大半幅×2だけ狭める。sinの端taperとage幅を掛け、時間外は全indexed vertexを原点へcollapseする。24sparkは有限出生・解析速度と重力、currentViewの方向付きquadで、4.86秒までには全効果を消す。

固定512頂点＝strip390＋spark96＋unindexed padding26。1頂点の通常32byte Position／Normal／UVを2個のfloat4へpackし、RGBA32F 256×4のRetained Bufferから既存`GeometryVertices`へ接続する。Native24、作者8Pass／6Compute／8Buffer／History0、既存ABI／schema／Native32／24Pass／4History等の予算は維持する。通常Drawは生成頂点／画像をreadbackせず、既存16bytesのGeometry guardだけを使う。CPUの剣transformと光の更新、検証時の明示Tensor/Captureは別に扱う。

Materialはlane間を離したUVからevent／sparkを復号する。白い外側の刃線、cyan／violetの内側、寿命による減衰、短い白い火花をEmissionへcoverage一回で加える。Additive、identity World、CastShadow=false、Opaque Depth遮蔽。明示multiscale BloomとTarget Toneを使い、二重Bloomを追加しない。

保存は既存`SaveCurrent`のShader／clock／Material defaults、復元は同じcaller Scene入力で行う。GPU History checkpoint、Scene Mesh・CPU剣poseの自動Pipeline保存、任意animation attachmentの位置履歴を意味しない。Scene collision／damage、反発、物理破壊、前頂点Motion／Temporal、localShadow、GPU2、SDK同梱、NativeAOT、他Target、安定60は今回の範囲外。

限定focused16、生成stripの独立double誤差最大4.54µm、同clock exact、owned236,632bytesとbindingなしcold exact、無効候補旧版保持と全回収を確認。実1080p producer→1440×810共有360Present／Camera359変更・通常画像転送0を確認し、実Capture120枚の6秒GIFをSampleへ保存した。Root並行Source／全root Buildや旧工程の確認件数へ合算しない。
