# 大気の背景GPU準備・雲照明LUTの進捗

2026-10-07。ユーザーの5段階ロードマップの未進行部分を進める依頼。工程10.49。

公開契約: [大気背景準備と雲照明LUT](../spec/atmosphere-background-and-cloud-lighting-v1.md)。前工程: [初回5段階](atmosphere-transport-progress.md)／[Retained・低解像度](atmosphere-volume-performance-progress.md)／[移動Cameraと1Submit](render-60fps-priority-progress.md)。本資料は初回実装済みを再着手せず、その残務の追加範囲を記録する。

## 5項目の現在地

| 項目 | 実装済み | 本工程と残務 |
|---|---|---|
| 1 GPU透過率LUT | 型付きCompute、Retained／入力世代、実GPU／cold保存 | 完了した初回範囲を維持。一般大気条件・他Targetは後続 |
| 2 複数散乱・地表反射 | local isotropic approximation／Lambert ground | 非局所の多bounce、大気・雲のjoint transportは後続 |
| 3 Sun／Sky／IBL完全世代 | 背景CPU bundle、旧GPU保持、成功Ack | **背景GPU候補準備／idle採用を追加**。Console共有、連続Source lag／age、係数別表reuseは後続 |
| 4 大気へのShadow | named world Shadowが直接geometry in-scatteringへ適用 | 一般配置の品質、大気全体のshadowingは後続。天空／isotropic項を全体暗転させない |
| 5 公開C#のCloud | typed density／大気透過／world Shadow、低解像度paired S/T | **Retained packed XYZ lighting LUTを追加**。雲→地表Shadow、Temporal、3D weather、雲のmultiple scatteringは後続 |

## 変更

`VolumetricCloudLightingLutAuthoring.Build`から32KiB既定のXYZ太陽側透過率格子を作り、通常／低解像度Cloudのoptional `lightingLut`へ接続する。新Backend能力を要求せず、数値Buffer・typed Shader・公開Pass依存とowned保存を使う。カメラ・太陽energyはLUT生成依存から外し、shared係数／density変更は完全candidateへ限定する。旧LUT無しの直接積分は維持し、新経路だけNative関数を縮約して大気透過・world Shadowと併用できる上限を守る。

一般API `ShaderGraphBuilder.LoadBufferTexel`を追加した。有限な整数x/yのbase texelを補間せず読み、範囲外はsticky GPU診断へ接続する。Color／数値Compute・paired出力で使用時だけIR20となる。旧IR1〜19／Binding ABI／Plan18を維持し、packed R32／RG32／RGBA32に接続する。雲readerの8 tapはこの操作から組み立て、全tap検査とtrilinearを維持した。G-buffer Lighting本体の一般Buffer読取追加とは別の範囲である。

`AtmosphereRuntimeAuthoring.PrepareUpdate/TryCommitPrepared`から、既存の単一背景laneで私有Job／Cooker／owned DPV／GPU検査を準備し、Ready後の短いidle移譲だけをownerで行う。同Source／lease／revisionと成功Ackを維持し、取消はjoinしない。完成ticketはpackage／全frameの重量参照を外し、CompletionでGPU回収を観測する。今回の更新APIは受理済みoffscreen Session限定で、共有Game Viewのstaged再接続は含まない。

ゲーム側の制作例は[PRISM ATRIUM](../assets/showcase/prism-atrium/Pipeline.cs)と[移動Camera付きLUT manifest](../assets/showcase/prism-atrium/live-cloud-lighting-lut.json)。既存のLUT無し比較manifestを維持し、明示したCompute producerを1つ追加する。

## 主要確認

Windows CoreCLR、NVIDIA GeForce RTX 4070 Laptop GPU／Vulkan 1.4.341。対象PipelineProbe／LiveのRelease Buildは警告0／エラー0。API133、LUT／raw Bufferの実GPU付き47確認（CPU16を含む）、背景大気の実GPU付き27確認を通過した。出力原本は`artifacts/atmosphere-residual`、入口は[helper](../eng/verify-atmosphere-residual.ps1)。Vulkan validation layerは無効で、全旧回帰・他Targetの確認とは区別する。

- `cpu-v4.json`: 新raw操作の単一／二出力、Cube／View／conditional sampling併用、Color、旧schema拒否とowner検査。従来のIR／source／manifest／wrapperのfrozen goldenを維持。Catalog v48／21契約／32,605bytesで32KiB上限内。
- `cloud-v3/report.json`: 3形式のpacked BufferをLinear／Repeat binding下でも整数texelで厳密読取、全element／出力bit一致、owned cold一致。fraction／負／x=width／y=heightを含むGPU候補を拒否し、旧Revision／package／pixelsを保持。
- 同LUTは全512 texelと全1,536 queryを独立oracleで確認。斜め太陽を含む格子最大誤差1.19e-7／query1.79e-7。Camera／energy変更はproducer再dispatch・Cookなし、関連Sun／densityの独立更新は拒否。完全候補のSun変更はno-Cook。低解像度level0 pairedと通常Cloudを既存2e-6条件内で照合し、空mediumのidentityを全HDR／alphaで確認した。
- GPU density不正、重み0の不正tap、箱外queryを拒否し旧版を保持。119,319bytesのowned保存から別GPU ownerの全LUT／HDR／RGBAが一致。通常Drawの画像転送／新native allocationは0。15回収観測のCreated=Destroyed=1,813、live／allocation0。
- `shader-products.json`: 同じLUT宣言のgeneric sampler版からraw版へ、通常CloudのSPIR-V 935,392→205,820bytes、paired 1,114,128→389,072bytes。1MiB上限を変えず両構成を受理した。最初の`cloud-v1/v2`容量超過report、初回CPUのNative／Catalog拒否は失敗原本として保持する。
- `background-v2/report.json`／`timing.json`: E2完全世代、GPU不正、Source stale、revision競合、非blocking取消、成功Ack、owned coldを確認。約630msの背景準備中に旧Draw277回、owner Prepare2.78ms／採用1.08ms／取消0.0041ms、背景Cook0／cache hit3。旧Draw中央値0.336／p95 0.875／最大23.84ms。7回収観測880／880、live／allocation0。初回同期Apply4.03秒はcold Cook込みで、採用時間との改善比較には使わない。前の`background-v1`も保存する。

均一密度48×32のLUT対直接積分のHDR平均絶対差1.76e-7／最大2.86e-6は品質観測で、一般密度／風／格子解像度の全品質を証明しない。

同じ最終製品で[移動Cameraサンプルの実GPU画面](../artifacts/render-60fps-priority/atmo-lut-first-person-v1/consumer/aureole-240.png)を取得した。1920×1080 producer／capture、1440×810 consumer Swapchainへ240 Present、239 frameでCamera変更、通常CPU画像転送0。最初の32 frameとCapture／隣接間隔を外した207間隔で、peer Present ack中央値15.25ms／平均15.63ms（約63.98FPS）／p95 19.60ms／最大25.48ms、16.67ms超43件。profiling無効の実測であり、物理scanoutや安定60FPSとは区別する。producer561／561、consumer23／23、discovery76／76、残存allocation0、export9／9・NT9／9・process1／1、outstanding slot0。全native producer peak662.03MiBはPost／shared／診断を含む値で、LUTの論理32KiBとは別である。

製品16file／対象5projectのsource390fileは`artifacts/render-60fps-priority/product-render-atmo-v1.json`／`source-final-atmo-v1.json`、Probe製品／Sampleは`artifacts/atmosphere-residual/product-sample-final-v1.json`へhashを保存した。Build後のGPU前後不変確認はこの明示集合に限り、外部Compiler／Runtime／全依存閉包の証明ではない。

受入oracleは独立double Beer–Lambertの箱出口距離／全XYZ knot、独立8 tap trilinear、既存完全世代の全HDR energy／IBL oracle。LUTの直接積分に対する差は新近似の品質観測であり、古い承認閾値を緩めて成功扱いしない。

## 次

1. shared Console／Game Viewの完全大気Asset採用と明示更新scheduler。連続Sourceはstrictのstarvation、最大age、time blendを別契約で扱う。
2. 係数依存CPU表の再利用とGPU候補Device／最終採用の残る費用。背景化だけでGPU contentionや無hitchを証明しない。
3. Cloud lighting格子の密度・格子解像度／Sun方向／風／移動品質と費用、薄形状の低解像度fallback。
4. Direct成分だけに適用する雲→地表Shadowの公開制作。現G-buffer Lightingは数値Bufferの一般sample未対応で、全shaded色を暗くする代替は採用しない。
5. Cloud Temporal、weather streaming、joint transport／多bounce。NativeAOT全GPU・SDK・他Target・長期60・LLM制作評価・全旧回帰・CIは別受入。
