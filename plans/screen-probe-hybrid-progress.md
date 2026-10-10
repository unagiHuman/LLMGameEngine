# 実後続のhit精度・反射先filter／Temporalは[最新進捗](screen-reflection-quality-progress.md)で代表確認を完了した。以下は合成・fallback比較時点の記録である。

SceneのSSR＋Probe合成とfallback比較

2026-10-06。ユーザーの「実SceneでSSR＋Probeの合成とfallback比較」に対応。[公開契約・C#例](../spec/screen-probe-hybrid-v1.md)。Windowsの代表構成で実装・通常確認を完了した。2 Probeの完全保存容量はユーザー判断により後回しとする。

## 公開C#と実Scene

`ScreenReflectionComposition.SpecularWeight`は既存Probeと同じanalytic split-sum応答、`BlendShaded`は反射項の交換と明示weightを公開する。SSRのhit先HDRへreceiver応答を一度掛け、BRDF適用済みProbeとの`lerp`へ接続する。missはProbeへ戻す。Confidenceは作者が指定し、暗黙に二度掛けない。Graph所有権・LinearColor／Float契約とmissで隠れた非finite値の候補拒否を維持する。既存の加算helper、Shader ABI、保存形式、Profile容量を変更しない。

ゲーム側の公開Scene／Camera／Material／Deferred／Compute／Colorから、壁3面・柱・斜め板・色panel2枚・box・床の9instanceを構成した。同じ実形状からC32／Diffuse3／Specular8／Samples32の単一Probeを一度Bakeして再利用する。床はroughness0.1の反射専用metal、他Surfaceは既知emission。exact ObjectId low／highとvalid Depthで床だけの反射を交換し、他Surface HDRは保持する。通常材質のbase／direct／diffuse／specular自動分離を実装済みとはしない。

Capture Sourceは32×32のForward package、表示は256×144のDeferred。単一G-buffer照明へ2D screen入力を持ち込まず、SSRと最終合成は作者の独立Passで接続する。SSRのRGB／Confidenceとhit情報は公開Bufferへ保存する。現在の例では診断のhit情報を得るためTraceを2つのComputeで実行する。Probe-onlyも同じSSR Graphを実行するため、SSR無効の速度baselineとはしない。

Catalog v29、21契約、Target情報付きJSON 32,743bytes。既存32KiB／entry8KiB以内。`screen-space.effects`から新APIと制作例を発見できる。

## 4方式の画質比較

独立double triangle first-hitを反射先の参照とし、projectionとEyeからの別visibility rayでvisible／offscreen／hiddenを分類する。固定疎ROIは2Cameraで29点、実hit25点／physical miss4点。visible24点、offscreen1点、hidden0点。今回はhidden領域の品質を評価できていない。SSR Hitを参照幾何にせず、材質Emissionとanalytic receiver応答からlinear HDR色を比較した。

|Camera|床pixel／SSR hit|Probeのみ MAE|SSRのみ MAE|hard hybrid MAE|confidence hybrid MAE|
|---|---:|---:|---:|---:|---:|
|0|10,380／2,992|0.244543|0.278775|0.202947|0.222026|
|1|6,133／3,352|0.002733|0.088773|0.001053|0.002185|

MAEは各Cameraの参照実hit（14／11点）のRGB平均絶対誤差。疎ROIの結果であり、全画面・一般Sceneの順位を保証しない。今回の両Cameraではhard／confidenceともProbe-onlyより誤差が小さく、hardの方が小さい。confidenceによる画面端・時間方向の安定性はこの静止比較で証明しない。

Camera1の画面外1点はSSR-onlyが黒になり、誤差0.195300。hard／confidenceはProbeへ戻り、いずれも0.002139だった。physical miss4点中のSSR誤hitは0だが、全Sceneの誤hit／誤UVがないという保証ではない。全SSR hitのConfidenceは0より大きく0.95未満、床全体の平均screen weightは0.130603／0.177741。

合成式のGPU最大差1.1920929e-7（基準0.0003）、非床SurfaceのHDR変化0。SSRの筋・階段状の欠落、Probeのにじみが実画像に残る。16step／4refineの薄面・交差精度、roughnessに沿うscreen filter、Temporalと動的変更時の品質は次の工程へ残す。HDR応答を掛けただけでGGX screen convolutionを完成したとはしない。

## 通常確認と短時間の観測

Windows CoreCLR／NVIDIA RTX 4070 Laptop GPU。Core-v10 Buildは0警告／0エラー。主要13確認passed。代表owned DPVは190,434bytes、元CookやProbe fileに依存しないcold復元RGBA一致。通常Drawは画像／診断readback0。不正blend weight候補では旧Revisionと旧pixelsを保持した。観測7 RendererのCreated＝Destroyed＝1,255、live0／allocation0。

通常Drawは2frame warm後8frameのwall平均3.3942ms。別の8CaptureのPost GPU Pass合計平均0.44846msはreadbackを含み、Deferred Geometry／Lighting／Guideのsource GPU時間を含まない。DrawはGPU時間metadataを返さないため、この値を全描画GPU時間に見せない。native peak allocationは11,740,544bytes（約11.197MiB）。256×144の短時間観測であり、1080p／実Present／長期60FPSの認証ではない。

新しいsource generation、SDK、interop／配布経路は変更していないため、ユーザー合意の通常確認方針に従い、今回NativeAOT／SDK全matrixは再実行していない。独立レビューで合成前`extracted`の取得誤りを指摘され、実行比較前に最終`user-color-hybrid-composite`へ修正した。

## 原本と入口

- 実GPU比較: `artifacts/screen-probe-hybrid/gpu-core-v10/report.json`／`summary.json`／`comparison.html`／8PNG／6raw／`hybrid.dpv`／`room.spb`。
- 実行製品・Build: `artifacts/screen-probe-hybrid/products/core-v10`／`build-core-v10.log`。
- 公開入口: `eng/engine.ps1 render probe ssr-hybrid --output <new> --shaders <fixed-directory>`。
- Build済み製品の補助入口: `eng/verify-probe-ssr-hybrid.ps1 -OutputDirectory <new> -ProductDirectory <built> -ShaderDirectory <fixed>`。今回helperは構文とpreflightを確認し、同じGPU比較をhelper経由で重複実行していない。

初回のfixture誤り（HDR BaseColor、保存extent、Capture package extent、Material lighting recipe、Compute出力意味、Native／entry名衝突）とCatalog確認文字列・Build括弧誤りを各旧run／logに残した。契約・基準を緩めず制作宣言を修正した。最終13確認を全旧回帰／正式保存点の受入へ拡張しない。

## 次の範囲

優先は同じ公開SSR＋Probe構成のhit精度・薄面／画面端の安定性、roughness filter／Temporal、重要反射先とhidden領域の少数代表評価。その後に必要なConsole制作用操作を接続する。2donor保存容量は後回し。一般材質の反射項分離、全Deferred品質、動的GI／多bounce／streaming、1080p性能／他Target／LLM制作評価／全旧回帰／CI／正式保存点は別工程。
