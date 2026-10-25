# 密度・厚みを共有する低い沿岸泡層

2026-10-14。[制作契約](../spec/coastal-foam-density-layer-v1.md)。前工程は[丸い小cap v5](breaker-foam-round-cells-progress.md)。後方泡の主体を個別の丸粒と直線bridgeから、孔を持つ低い連結層へ変更した。共通の表示場と連結・開口・薄化を局所受理する。自然な厚薄、濡れの一体化、細かな気泡、参考品質は未達。

## 実装

[CoastalFoamLayerField](../assets/showcase/tidal-cove/CoastalFoamLayerField.cs) は同frameのCoast q／age／輸送material chart／wetnessから、density ρ、height H、drainage、Wetを生成する。REST領域16×6m、512×128 RGBA32F、約31×47mm間隔。非周期C1の連結支持と既存detail atlasを同chartで読み、孔を保ち、年齢とともに排水・薄化する。ρ=0でH／Wet=0、Hはρ²に応じて最大3cm。独立したsource／速度／Historyは追加していない。流れを反映した既存chartの表示であり、質量保存や独立泡粒子の速度ではない。

Geometry、閉泡Material、水のSignal、砂の残留泡とwetnessは同Fieldを参照する。共通光学係数を `A=1-exp(-220ρH)` とし、密度だけで薄い支持を大きな白面へ昇格させない。水はseat×`(A+(1-A)×.02Wet)`、砂は`.35×land×sandWeight×A`。body alphaは`saturate((A-.60)/.20)`で、Masked cutoff .5により理論A=.70以上だけをOpaqueとして表示する。Filmへも既存公開foam係数から接続する。

[CoastalFoamLayerGeometry](../assets/showcase/tidal-cove/CoastalFoamLayerGeometry.cs) は既存432body shellを48×9の低いcellへ再利用する。各頂点のRESTから現在GPU水面の実三角形を読み、同Hを加える。空cellは有限な小shellとして地下へ退役し、個別孔の頂点を地下へ落として白壁を作らない。活動中crest／childの旧形状は保持する。細孔はFragment maskで開けるため、全孔に沿う閉Geometryのtopologyは未実装。

最終v14のMaterialNormalは、同RESTに対応する現在水面の3corner＋同HをFragment側で読み、ddx／ddyのcrossから生成する。既存body NormalへHを二重加算せず置換し、層だけup wrap .30。既存水bufferを一bindingで共有する。MaterialNormal追加分は4Native／3tapで、新buffer／Pass／Historyは0。水instanceのidentity変換と対応Gridに限定したhelperである。

## 一般Masked API

[BuildMaskedSurface](../src/Engine.Rendering/MaskedMaterialAuthoring.cs) を公開C#入口へ追加した。専用ABI `engine-masked-surface-v1`、BaseColor.wの有限0〜1 coverage、cutoff .5を明示する。全Surface／linear HDR／half GBufferの検査をdiscard前に行い、低alphaの不正値を隠さない。生存RGBはpremultiplyせず、GBuffer coverageは1。旧OpaqueのIR／schema／生成物は維持する。

一般Maskedのauthored Temporal fields、非Opaque blend、Maskedを参照するinstanceのCastShadow=trueは明示拒否。現在のshadow rasterはMaterial fragment maskを評価できないため、Density経路のbreaker instanceはCastShadow=false。同Meshに残るcrest／childも影を失う。一般masked shadowを実装したとは扱わない。CastShadow拒否はSource監査のみであり、今回のCPU64と最終GPUでは拒否branchを実行していない。

## 試作の切り分け

v1〜v3はnamespace不足／water binding重複／internal Grid.ValidateアクセスでCompileまたはCompose失敗。v4のOpaque白板はalphaを書いても孔が開かず画質不採用。v5／v6はMaterial program名と重複UV inputを修正した。v7はtrue Maskedで孔を開けたが、広いlace sheetと矩形外周が残り不採用。v8の厚み閾値と外周featherだけでは広い平板感を解消できなかった。v9のFloat2 Dotは未対応演算でCompile失敗し、明示Nativeのmarkerへ修正した。

v10は非周期network、raw qの振幅、変動する縁幅で形状を改善した。[v11 body-offの実204](../artifacts/shoreline-quality-20261012/foam-layer-v11-body-off/consumer/aureole-204.png)はbodyのalphaだけを0とし、水／砂を保持した。それでも白面が残った。当初は光学表示の寄与と解釈したが、次工程のSource確認で旧CPU泡MeshもAutoで表示されていたと判明したため、水／砂だけが原因という証明には使わない。診断候補は採用しない。v12でρ／Hの共通Aへ変更、v13でhelperを共有、v14で実水面＋HのMaterialNormalへ接続した。v13はSource凍結だけでGPU結果を割り当てない。

失敗したCPU fixture v1のunused local functionと、各Compile／Compose／実画面候補の原本は[completion](../artifacts/shoreline-quality-20261012/foam-layer-completion.json)から辿れる。

## 最終Sourceと製品

最終v14 Source SHAは `fbdb58d28a475f049d3e86cf800bd1db4054b2a7c7174a8b427fe4111e0c6507`。27Live入力すべてがrootと凍結byteで一致する。10個のgame manifestへ新2fileを追加し、各24C#、Liveの32file／16MiB上限を維持した。

Engineは受理済みSourceへMaskedの9file差分だけを載せ、Rendering／Vulkanの2DLLを限定Build。4.14／6.86秒、警告0／error0。Rendering112入力／Vulkan256入力のmanifestと使用製品を保存し、runtime23file中19を同byte再利用、2DLL／2PDBだけ交換した。広いdirty tree、全root、SDKはBuildしていない。stage receiptのengineBuilds=10は旧工程からの累計であり、今回の2Buildとは別。

Build receiptのreason文字列に`matching shadow discard`とあるが、実装はmasked shadow非対応の明示拒否である。原本は保存し、完成記録にこの訂正を残した。生成GPU製品と実Sourceの照合に、この誤ったreasonを根拠として使わない。

限定CPU fixture v2は64条件passed。coverageの境界／非有限／範囲外、alpha0でも不正Surfaceの拒否、専用ABI／IR roundtrip、検査→discardの順、ScreenData／GBufferの保持、authored Temporal拒否を確認した。旧plain／texture／fieldの3Opaque familyは旧／新IR・生成Source・Forward・ScreenData・GBufferのhashが一致。fixtureのDLLと実GPUのruntimeを照合した。

## 実GPUと表示

最終同Sourceの近景288＋全景288、限定データ204Presentを実行した。producer Capture1920×1080、共有Game View1440×810、通常画像readback／CPU画像転送0。すべて閉鎖・全資源回収、6Historyは各runの全frame completed。CaptureとField診断用readbackは通常表示の転送0とは分ける。

| 実Shader | authored nodes | Native定義 | resources |
| --- | ---: | ---: | ---: |
| 共通Field | 257 | 8 | 2 |
| 泡Geometry | 3107 | 26 | 5 |
| 泡Motion | 264 | 16 | 5 |
| Masked泡Material | 232 | 19 | 3 |
| 水Signal | 2595 | 25 | 7 |

全inspect対象は4096nodes／32Native／8resources以内。作者Passは旧footprint3Passを新Field1Passへ置換し30→28、History6、464shell／33,408頂点／194,880indicesを維持する。新Field論理1MiBは旧footprint約2.33MiBとの置換。owned論理の絶対値は未exportで推定しない。producer peakは近景893,397,792bytes／全景892,349,232bytesで、診断stagingを含むnative値でありowned256MiB上限とは別。

実データ204のField／Worldは有限、ρとdrainの0〜1、H≤.030001ρ²、Wet∈[.25ρ,ρ]、ρ0でH／Wet0の7条件を確認した。最大ρ=.908、H=15.61mm、Wet=.905。同stored nodeのdouble参照A最大.955、A≥.70は12,621node。これはrasterで見える画素数ではない。288ではH最大6.80mm、A最大.641でOpaque支持は消えており、薄部の光学支持は残る。遅いbodyの持続を認定しない。

- [実近景GIF](../artifacts/shoreline-quality-20261012/foam-layer-v14-breaker/recording/shoreline.gif)
- [実全景GIF](../artifacts/shoreline-quality-20261012/foam-layer-v14-scene/recording/shoreline.gif)
- [最終製品・回収・失敗のcompletion](../artifacts/shoreline-quality-20261012/foam-layer-completion.json)／[最新保存点](../artifacts/shoreline-quality-20261012/latest-checkpoint.json)／[旧v5保存点](../artifacts/shoreline-quality-20261012/checkpoint-foam-round-v5.json)

GIFは実49Captureの7.2秒作者clock preview。NoProfileでGPU時間／表示FPSは未計測、60FPS認証ではない。初回Presentは近景39.50秒／全景43.87秒、authoring32.17／36.67秒。今回の画質制作で初回待ち時間は短縮していない。

## 局所受理と残務

実24／72／156／204／228／270を観察した。左の幅ある低い連結body、孔の開口、同局所の204→228→270での開口・薄化を局所受理する。流れの保存、自然破断の完成、全animationの滑らかさは未認定。

広い白面の紙・塗膜らしい平板感、灰色Filmとの材質差、細いcell継ぎ目と角張り、厚薄やwet edgeの見え方、近景の細泡の接触網、自然な裂け方は残る。表示場の共通化だけで濡れの一体化や参考品質を受理しない。今回の密なOpaque支持はmaterial age約3.4秒以後に消えるため、遅い残留も十分な厚みを保つ品質は別途制作する。

次はこの共通ρ／H／Aを維持し、低いbodyの平板感・cellの継ぎ目と孔縁を修正してwet edgeの照明を合わせる。その上に近景の小泡を密度に応じた細部として配置する。既存水面の旧4mm／8mm tail reliefは残っており、水側高さも新Fieldと完全統一したとは扱わない。画質工程1を続け、再利用沿岸部品と画像自動修正の工程2／3を完了扱いにしない。
