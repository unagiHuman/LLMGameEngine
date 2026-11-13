# 60FPSに向けたCPU準備・Compute二出力・共有送信 v1

2026-10-07。制作ロードマップ10.47〜10.48。公開C#から組み立てた描画を維持して、CPU準備、輸送の重複計算、画面効果の読み取り、共有表示の同期を順に減らす。
[結果・測定条件](../plans/render-60fps-priority-progress.md)を参照する。機能実装と安定60FPSの達成を区別する。

## CPU準備

通常Deferred Drawでは、作者から受けた可変Frameを一度隔離・検査し、同じ同期Draw内のGeometry／Shadowへ私有準備証明を渡す。次Drawや別ownerへ証明を使い回さない。
Meshは私有コピーとの全byte比較で変更を検知し、変更時だけ旧concatと同じSHA256を計算する。作者提供SHAやオブジェクト同一性だけでは変更を判定しない。
InstanceはGPUへ渡す全項目のf32 bitsを比較し、元Scene順と抽出順の二つまでの私有packingを保持する。Uniformも全payloadが同じ時だけGPU書き込みを省く。
通常の有限値／index／材質／所有権検査は維持する。

`ForwardRenderer.InspectCpuPreparation()` は比較・packing・uploadの回数を返す。回数はCPU時間や画質の証明ではない。
旧準備対照はRenderer生成前の `ENGINE_RENDER_LEGACY_CPU_PREPARATION=1`。通常制作で環境変数の設定は不要。

`RenderSceneBuilder.BuildFrame` の `RenderSceneFrame` は構築時に完全検査した私有Snapshotである。
`DrawComposition`／`CaptureComposition` と共有表示の次のoverloadは、外部へ公開しない一度のコピーへ内部証明を付け、Rendererでの同じ完全検査・再隔離を省ける。

```csharp
var frame = scene.BuildFrame(binding, cameraId);
var publication = renderer.DrawSharedGpuFrame(frame, sceneId, sequence);
```

Backend Material／View／Motion、実Shadow投影、現在ownerとScene／Camera契約は引き続きRendererで検査する。
`ToForwardFrameInput()` は可変配列のfresh copyを返し、従来の公開Frame入力は完全検査する。外部配列へ証明を付けるAPIは提供しない。
Builder変更やhelperで作った別Frameは新しいSnapshotとして検査し、以前のFrameは保持する。比較環境変数はtyped overloadでも旧コピー・検査経路を選ぶ。

Builderは直近の成功Frameについて、instanceごとの頂点検査結果を最大4,096件まで保持する。
10.47では登録時にコピーした変更不能の私有Meshと、World／ViewProjection／LightViewProjection／Eyeの全f32 bits、Orthographicが一致する場合の頂点loopを省く。
2026-11-13の区切り2では、10.48のCamera変更時のheadroom再利用を停止した。区切り3では下記の保守的境界証明を追加し、区切り4では変更後のposeと法線変換にも証明を広げる。Mesh変更、証明不足、LOD crossfadeは従来の完全loopを実行する。正常な大座標cancellationを境界不足だけで拒否しない。shape／重複ID／index／静的資産／Camera／inverse／clip matrix／Binding／UIの検査は毎回残す。
完全Frame成功後だけ次receiptを採用し、instance削除／Geometry交換は関連receiptを除く。失敗Frameや失敗TryEditの候補を旧cacheへ混ぜない。
公開可変Frameの検査にはこのcallbackを渡さない。`RenderSceneFrame.WithCamera` はBuilderの完全成功済み私有Frameから作った、同じMesh／instance配列に結び付いたreceiptを所有するとき、Mesh／World／Camera依存値の完全一致、または同じMesh／Worldの旧成功結果と現在Cameraの下記の証明を使う。証明がないFrame、変化を証明できない入力、LOD crossfadeでは従来の完全走査へ戻る。新しいCamera・Cascade選択Cameraとshape／material／instance／Binding／UIの規則は引き続き検査する。receiptは成功済みの私有Frameにだけ付属し、呼出し側の可変exportから指定できない。他のwith helperは従来どおり完全検査する。

### 区切り3：頂点境界の保守的証明

登録時にcaller入力の従来検査を行った後、Builder所有の頂点／indexコピーを同じ検査で再確認しながら、各軸の `b_i = max_v |position_i|` をdoubleで得る。証明はこのprivate meshの参照identityに結び付け、外部の可変配列・作者hashだけでは発行しない。寿命はweak keyでmesh所有者に従い、Geometry交換・削除や候補破棄で旧meshを保持しない。index／normal／UV・予算・provenanceの検査と診断は維持する。

各instanceについて従来どおりWorldの有限性・逆行列、Cameraと `C = World * ViewProjection`、`L = World * LightViewProjection` を検査する。旧frameで同一private meshの全頂点検査が成功した後、現在の `transpose(inverse(World))` に対して次を試す。単位行列では各normalは1と0との乗算・加算で同一値を保ち、登録時の `LengthSquared >= 1e-8` の検査を変えない。他の行列は区切り4の法線証明を行い、証明できなければ全走査する。

`M` を World、実際に計算されたC、Lの各行列とし、各出力成分kについて `T_k(M) = |M_4k| + b_x |M_1k| + b_y |M_2k| + b_z |M_3k|` をdoubleで評価する。全4成分について `T_k < float.MaxValue / 64` が必要。4積と最大3加算のbinary32丸め誤差は、通常値では単位丸め `u=2^-24` に対して `(1+u)^7 < 1.000001` の係数内、非正規数では有限回の演算による絶対誤差が `1e-40` 未満である。doubleの積和の誤差もこの余裕に含める。FMAの有無・順序にかかわらず積と部分和も絶対和を超えず、64倍の余裕によってfloat overflowを起こさない。

PerspectiveではWorldの実出力の絶対値を `2*T_k(World)+1e-40` で上から包み、`E_k=|Eye_k|+2*T_k(World)+1e-40` とする。`E_x²+E_y²+E_z² < float.MaxValue / 64` のときだけEye差とその `LengthSquared` のfloat演算も有限と証明する。Orthographicでは元のvalidatorと同じくEye差の検査を要求しない。この余裕はdouble評価、差・二乗・加算のfloat丸めを含む。いずれかが非有限、上界外、または証明対象外なら拒否せず旧頂点loopへ渡し、旧診断codeを維持する。

rendererの隔離済みmutable入力では、完全frame検査が成功した後に私有頂点の境界を保存する。次frameは頂点全byte・object IDの一致とLODなしを確認し、現在のWorldとCameraを同じ式で証明できたinstanceだけ走査を省く。以前の完全一致結果をそのまま使う場合はWorldとCameraも完全一致が必要。証明を保存する際はmeshごとの境界metadata 64 byteを既存のoptional 16 MiB枠内に算入し、4,096 instanceの上限も維持する。入力の予算・上限は変えず、枠に収まらない場合は旧完全検査を使う。

### 区切り4：法線変換の保守的証明

同じ私有meshから法線の実数二乗長の最小 `m` と最大 `M` をdoubleで保存する。`N` は元の検査に渡されるbinary32の逆転置3×3そのものとし、`G=N Nᵀ`、`F=trace(G)` をdoubleで計算する。理想的な逆行列を仮定せず、実際に使われる逆転置の係数について証明するので、逆行列計算自体の誤差をさらに加える必要はない。`g=min_i(G_ii-Σ_{j≠i}|G_ij|) - 1e-12 F - 1e-280` をGershgorinの下界、`U=M F (1+1e-12)` を二乗長の上界とする。doubleの積和・消去の誤差は係数 `1e-12` で安全側へ包む。

`g>0`、有限の `U<float.MaxValue/64`、`sqrt(m g (1-1e-12)) - (1e-5 sqrt(U)+1e-40) > 0.00010001` のすべてが成立するときのみ、元のfloat変換と二乗長が有限で閾値 `1e-8f` 以上と証明する。係数 `1e-5` と絶対値 `1e-40` は3積・2加算のbinary32丸めと非正規数を包み、閾値側の追加余裕は二乗長計算の丸めを包む。対角優勢でない行列、特異に近い行列、overflowや閾値付近等は拒否せず従来loopへ戻す。変更したWorldは完全一致の結果を再利用せず、この証明を現在の行列に対して実行する。

`RenderSceneBuilder.InspectValidation()` は `RenderSceneValidationObservation` のMode／VertexScans／VertexScanReuses／CachedInstancesを返す。
Scans／Reusesはinstance頂点loopの回数で、頂点数やGPU時間ではない。失敗試行の検査回数も含む。
`CameraHeadroomReuses`は上の保守的境界証明により頂点loopを省いた回数、`CameraHeadroomFallbacks`は証明できず元のloopを選んだ回数で、いずれもエラー数ではない。
Builder生成時の `ENGINE_RENDER_LEGACY_BUILDER_VALIDATION=1` は比較用に頂点loop再利用を無効にする。通常制作で設定は不要。
CLIの公開API Catalogは `scene.forward` からこの観測とtyped共有Drawを発見できる。

`RenderSceneFrame.Camera`は現在の値Cameraを返す。sealed recordにはscalar／Vector／Matrixだけがあり、可変配列を公開しない。
明示Cascade選択Cameraを通常Snapshotの検査に含める場合は、次を使う。nullは従来どおりraster Cameraを選択する。

```csharp
var frame = scene.BuildFrame(binding, cameraId,
    directionalShadowSelectionCamera: cascadeSelection);
var currentRasterView = frame.Camera;
```

`WithDirectionalShadowSelectionCamera`の既存検査を迂回するAPIではなく、同じ完全owned Frame検査を一回で行う入口である。bounded first-person sampleは固定選択Cameraと毎Frame変わるraster Cameraを明示する。任意長距離移動へのCascade自動配置を提供する契約ではない。

## 公開Compute二出力

```csharp
var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
var g = shader.Graph;
var gain = shader.Uniform("gain", 2f);
var shared = g.Scale(g.Constant(new Vector4(1f, 2f, 3f, 4f)), gain.Expression);
var definition = shader.BuildComputePair("pairValue",
    new ShaderComputeOutput("first", shared),
    new ShaderComputeOutput("second", g.Scale(shared, g.Constant(.5f))));
var first = composer.Resources.StorageBuffer("first", RenderBufferExtent.Render);
var second = composer.Resources.StorageBuffer("second", first.Extent);
composer.ComputePair("pair", definition,
    new RenderComputeOutputBinding("first", first),
    new RenderComputeOutputBinding("second", second));
```

同じGraphのFloat4／Noneを二つ、順序付きの名前で宣言する。二つの名前、owner、RGBA32F形式、extent、lifetimeを接続時に検査する。
出力同士のalias、入力と出力のalias、重複writer、名前不一致、未対応Targetを具体的に拒否し、一つ目だけを登録して失敗しない。
二出力は一般の公開Computeであり、大気やSample専用GPU分岐はない。

二出力を使うShaderだけIR19／pair-v1 Binding ABI、ColorPlanだけschema18。
`numeric-compute-pair-v1` を宣言し、Windows Vulkanで実device／Target検査に接続する。
単出力の旧IR／ABI／保存bytesは維持する。既存上限も維持する。
既存storage slot2と4へ一度のdispatchから出力し、sampled slot5以降をずらさない。
両rootと共通中間値のfinite guardを共有し、一方が非有限なら両出力を不正値とする。候補全体のGPU finite検査は別に行い、失敗時は旧ownerを保持する。

Graphでは一つのPassが二つのResourceを書き、寿命解析は同時に生きる二出力を別slotへ割り当てる。
Retainedかつ許可された依存なら `RenderComputeUpdateMode.WhenInputsChange` を選べる。
二出力は一つのgenerationとしてdirty／実行／再利用／Reset／Fence後commitを扱う。owned coldは両出力を再生成し、GPU結果を保存しない。
InspectはPassの `ComputeOutputs` と再利用観測の `Outputs` に名前／Resourceを返す。

## 大気・雲と画面効果の明示選択

```csharp
var quality = new VolumeTransportResolutionOptions {
    DownsampleLevel = 2, RelativeDepthTolerance = .05f,
    UseComputePair = true
};
// qualityをAtmosphereLowResolutionAuthoring／VolumetricCloudLowResolutionAuthoringへ渡す。
```

S＋deviceDepthとRGB T＋alpha1の二つのrecordを、一回の同じ型付きraymarchで作る。
大気の5Passは4Pass、雲の3Passは2Pass。解像度、step数、Depth-aware合成、薄形状のidentity fallbackは同じ契約を使う。
`UseComputePair=false` は従来の二dispatch。旧保存製品を暗黙に変換しない。
関連値を変更する場合は完全候補を再制作する。二出力のatomic実行は、別Passを含む全レシピのallocation-free値更新を意味しない。

画面効果は既存 `RenderDeferredGuideStorage.GBufferImage` で同G-bufferのguideを借用できる。
新しい `ScreenSpaceEffectsOptions.ReuseSpatialCenterFetches=true` は3×3 kernelの中央Signal／Guide／Identity／ViewDepthを共有する。
九つのtap、重み、加算順、有限値検査を維持し、sample宣言30→27。既定falseでは旧生成IRを維持する。
既存 `ConditionalEffectFetches` は独立した選択とし、同Sceneで性能を比較してから採用する。サンプル数や品質設定を自動で下げない。

## 共有表示と計測

共有Frameでは、接続import、sequence、空きslot、exact release ackをDraw前に検査する。予約でslotを公開しない。
Post command末尾へ共有imageのcopyとownership barrierを記録し、Released待ち／Ready signalを同じSubmitへ接続する。
成功Fence後に共有slot／sequenceとcache／History／View／Motionを確定する。Submit受理後の失敗はRendererをpoisonし、再作成を要求する。
非共有Captureと旧Forward経路は既存経路を使う。対照はRenderer生成前の `ENGINE_RENDER_LEGACY_SHARED_COPY=1`。
10.47のSource batch FenceとPost Fenceの二段階は、10.48のDeferredで一つのowner Submit／Fenceへ接続する。Source Geometry／Lighting／追加出力の後へPostと通常共有copyを記録する。
Source用208bytes Uniform／descriptorを分離し、Post optionのhost書き込みがSource shaderから参照されないようにする。instance順は同じまま、Source metadata／QueryとHistory／View／Motion／compute cache／publicationは共通Fence成功後に確定する。Submit受理後の失敗で未完了資源を再使用しない。
公開`DeferredFrameSubmissionMode`とprofileの`DeferredFrameSubmission`は`frame-batch`、比較経路は`source-post`。owner生成前の`ENGINE_RENDER_LEGACY_DEFERRED_FRAME_SUBMISSION=1`で二段階へ戻す。`ENGINE_RENDER_LEGACY_DEFERRED_SUBMISSIONS=1`の既存serial Source対照も維持する。
cold History初期化、explicit reset、診断Captureは別Submitを使う。GPU timestampは宣言したSource／Postの完了を記録し、同command内のstage overlapを二重に足さない。共有copy tailのGPU時間はその最後のPost timestampに含めない。
真の複数frame同時進行にはUniform／descriptor／History／transient／query等のframe別所有が必要で、この工程と分ける。

Live hostの `ENGINE_SHOWCASE_FRAME_TIMINGS=1` は最大4,096frameの時刻をメモリへ記録し、終了時に出力する。通常の画像readbackや毎frameログを追加しない。
入力・watcher、Renderer、Present返信、連続した成功Present ack間隔を区別する。返信間隔は共有表示の処理速度であり、モニターのphysical scanoutを証明しない。
GPU profiler付きの各Pass内訳と、profiler無しの動画Scene測定を分ける。Capture及び隣接間隔は通常FPSから除外する。
10.47のNoProfile指定v5／v6は空環境変数を有効扱いする不具合によりProfilerが動いていた。元数値は保持し、Profiler無し認証へ使わない。10.48では`ENGINE_GPU_PROFILE_DIRECTORY`のempty／whitespaceを無効とし、PowerShell launchでnullをunsetする場合は`[NullString]::Value`を使う。`IsGpuProfilingEnabled`はowner生成時の実状態を返す。無効時はper-frame metadata／queryを追加しない。

Live hostの `ENGINE_SHOWCASE_PIPELINED_PRESENT=1` は、成功Fence後の共有Frameを最大2件のFIFOへ置き、consumer返信のreadと次のproducer Drawを重ねる。
GPU操作とrelease Ackはowner threadだけで行い、reply readerだけを非同期にする。GPU DrawのFenceは維持する。
pendingは実際のRenderer／Connection／slot／sequence／Revisionを保持し、headのexact releaseだけをそのownerへ渡す。
Source変更検出、Reload／owner交換、保存、Closeの前に全pendingを処理する。controlsの適用時に残り得る送信済みFrameは一つ。
consumer終了を確認できない失敗ではGPUownerの明示破棄を省き、未回収資源を失敗reportへ記録する。正常回収として扱わない。

`FrameSentTicks` はhostのpipe flush後、`PresentReplyReadCompleteTicks` はhostでのread／parse後、`PresentAckTicks` はownerによるexact release Ack後。
FIFOでは返信を読んでからownerが処理するまで次Draw分の遅れが生じるため、Ackまでの経過時間をIPC待ち時間と呼ばない。
consumerの返信生成時刻とモニターのscanout時刻は取得していない。最大4,096件のscalar記録という容量は維持する。
Live host自体の既定は同期。PRISM ATRIUMの起動scriptはFIFOを明示選択し、`-SynchronousPresent` で同期対照を選べる。
`ENGINE_SHOWCASE_LEGACY_SCENE_INPUT=1` は同じビルドで従来の可変Frame入口を比較するためのhost設定で、通常制作では不要。


## immutable Material検査の再利用（10.48追加）

Device ownerごとに、材料ID・exact ShaderProgram参照・immutable resolved MaterialProgramBinding参照の成功検査を最大128件保持する。Shader/Binding契約、immutable Texture/Cubeのbackend検査、容量subtotalだけを再利用する。ShadowありBindingは対象外。現Camera/Cascade、可変Mesh UV、BaseTexture、合計64MiB予算は毎Draw検査する。hashだけで入力を証明せず、別参照の同値Bindingも再検査する。
このproofはGPU成功Frameの採用とは別の私有情報。削除IDのproofを回収し、候補失敗で旧GPU結果/Historyを変更しない。比較用はowner構築前の `ENGINE_RENDER_LEGACY_MATERIAL_VALIDATION=1`。通常制作の新しい設定や保存schemaは不要。

一人称のゲーム側最小例は `assets/showcase/prism-atrium/live-first-person.json`。`run.ps1 -FirstPerson` で起動する。bounded Camera移動と明示Cascade選択を使い、任意の移動範囲への影自動配置やControllerの入力契約を追加したものではない。
Live hostの `--animation-step` は0超〜.1秒を受け、pause中は進めず、それ以外は各frameに同じstepを与える。制作の既定は壁時計。比較は同じstep、同Product、同Sourceで行い、`--fixed-time` の停止測定と区別する。Live reportは実 `gpuProfilingEnabled`、`deferredFrameSubmissionMode`、`cameraChangedFrames`、初期/最終Capture Camera値を記録し、通常のscalar観測上限4096は維持する。

連番撮影で `ENGINE_SHOWCASE_CONTINUE_UNFOCUSED=1` を明示した場合だけフォーカス喪失による自動pauseを抑止する。手動pauseと入力解除は維持し、未指定時のpause契約は変わらない。Live reportの `focusLossCount` と `pausedClockFrames` で条件を確認する。詳細は[Live撮影](render-live-parameters-v1.md)。

### Surface resourceを含む既存schemaの読込（2026-11-01）

Surface samplingを含むComputeは、G-bufferならschema 14、cascade併用なら15、ComputePairなら19をwriterが選択できる。readerもそれらのresourceを受理し、stage・resource・pairの既存検査は引き続き適用する。schema 6以外の旧schemaへの偽装は受理しない。writer・canonical JSON・既存保存形式・生成Shaderは変更しない。`eng/verify-shader-surface-schema.ps1` はschema 14／15／19と旧schemaを別process間で保存・再読込し、schema 19の2出力を同一入力のCPU参照・生成source・cache keyで照合する。
