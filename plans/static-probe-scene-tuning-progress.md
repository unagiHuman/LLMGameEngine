# 実SceneのProbe配置・遮蔽品質・更新予算

2026-10-06。「一般SceneでのProbe配置・遮蔽品質と更新予算の調整」の対象。[TPB2／Console統合](development-probe-visibility-progress.md)に続き、[公開契約・比較範囲](../spec/static-probe-scene-tuning-v1.md)を追加する。

## 今回の実装と確認

主要実装・主要確認を完了した。`StaticProbePlacement.Inspect`はtransform適用後の非退化triangleへのCPU clearance、出所と保守的near clip警告を返す。`StaticProbePairBakePlanning`はSPB／SPVの個別・合計予算、同じprivate Sourceによる明示Bake、Current／RebakeRequired、Validation／Radiance／Visibility／Totalの実wall観測を公開する。新しい表現を固定Passへ足さず、既存公開Scene／Shader／coverageと同じ入口を使う。

独立レビューで見つかった影なしCaptureのMaterial Binding事前検査不足も修正した。library無し、未登録Program、不正UniformをGPU前に拒否し、更新判断で無効Sourceをstaleへ隠さない。

Windows CoreCLR／NativeAOT各95検査passed。各21 Renderer、Created=Destroyed=2,836、live／allocation0。通常Drawの画像転送0、戸口変更のstale→再Bake、旧Asset bytes保持、個別／合計予算・cancel・Binding拒否、TPB2 owned cold復元を確認した。Catalog v23／21契約、全UTF8 32,556bytes、各8KiB未満。既存Shader／保存／Texture／wire上限を維持する。

## 実Sceneと参照

Workroom＋corridorの14 Instance／148 triangle。斜め壁、幅0.1の柱、幅0.5の戸口、移動するdoor leafと実floor／wallを、Captureと表示の同一Mesh／transformへ接続した。安全な位置は`(-2,-.3,1)`、近接位置は`(-.045,1.2,1)`。固定orthographic Camera、identity vertex、direct／emission-only Capture、Diffuse3／Specular8／Samples16、near .05／far12を使用する。

各Runtimeで4pair／48 Capture faceだけを作成した。分類は実receiverのdouble ray／全triangle交差と、既存SPVのtexel中心近似を分けて比較する。stable8地点とsilhouette近傍8地点の限定サンプルであり、全receiver品質の推定ではない。GPU比較は48×32のDeferred floor receiver、各710pixel。WorldPositionを別領域へ写像しない。

## 配置・解像度・biasの結果

bias .02の結果は両Runtimeで一致した。false-litは遮蔽される地点への寄与、false-blockedは可視地点の誤遮蔽である。

|recipe|clearance／near警告|stable false-lit／blocked（8地点）|silhouette false-lit／blocked（8地点）|
|---|---|---|---|
|安全位置 C16|.25194／なし|0／4|0／2|
|同位置 C32|.25194／なし|0／2|0／2|
|壁近傍 C32|.02500／あり|0／3|0／1|
|戸口を閉じて C32再Bake|.25194／なし|0／0|0／1|

同じ安全位置でC16→32はstableの誤遮蔽4→2。全地点の改善ではなく、狭い戸口／細い柱／床の有限角度誤差は残る。bias .2では安全位置C16のsilhouette false-lit2、C32のfalse-lit1、戸口閉C32のfalse-lit1が発生する。近接配置の今回16地点だけはbias .2で誤分類0だが、near clip領域を修復する証拠にはならない。

このSceneの出発点は**安全なclearanceを取ったC32／bias .02**とする。光漏れ回避が必要な地点には公開Box／HalfSpace coverageや別donorを明示併用し、大きいbiasで全体を補正しない。近接配置は`NearClipRisk`を確認して移動またはnear条件を再設計する。自動配置や全Scene共通のpresetは導入していない。

全19,968 texel中心ray／Runtimeのhit flag不一致0。stable距離参照差の最大は.00149718。実receiver ray品質の誤遮蔽は上表に残し、Raster契約一致から品質合格へ置き換えない。4つの実Deferred recipeでは独立位置参照差最大2.3842e-7、HDR差最大4.4719e-8。sphere対照とvisibilityで337pixelのHDRが変わり、最大channel差.189586。2 Diffuse＋2 Visibilityの4 Cubeも同じ公開合成で動作した。

## 更新費用と予算の選択

Cook済みCapture packageからの同期Pair Bakeを各recipe一回ずつ観測した。次は総wall時間であり、GPU時間・期限保証・CoreとNativeの速度比較ではない。

|recipe|独立SPB＋SPV bytes|HDR tensor／decoded Depth bytes|CoreCLR ms|NativeAOT ms|
|---|---:|---:|---:|---:|
|安全位置 C16|34,959|24,576／6,144|765.69|713.69|
|同位置 C32|108,687|98,304／24,576|721.05|681.95|
|壁近傍 C32|108,691|98,304／24,576|727.05|706.99|
|戸口閉 C32|108,687|98,304／24,576|726.67|690.82|

C32安全位置の内訳はRadiance360.57／Visibility360.36ms（Core）、337.05／344.79ms（Native）。固定初期化と二つのCapture jobの費用を含み、pixel量4倍からwall4倍と推定しない。今回の測定では変更直後の明示更新として扱い、毎frameの更新へ置かない。

このrecipeの積分は3,744 iterations。公開例の作者budgetをHDR98,304、Depth24,576、積分4,096、SPB16KiB／SPV128KiB、独立合計128KiBへ絞った。確認suiteは各見積もりと等しいinclusive境界、1単位超過の拒否を確認する。現時点で12面CaptureとSpecularのDiffuse積分二回は維持する。資源確保・全readback・実行TPB全保存量は別予算。今回のsingle-donor TPB2は191,782bytesで、独立保存量108,687bytesと混同しない。

## 原本と再実行

- [集約](../artifacts/static-probe-scene-tuning/acceptance-v1.json)、[Core結果](../artifacts/static-probe-scene-tuning/core-v1/probe-scene-tuning/summary.json)、[Native結果](../artifacts/static-probe-scene-tuning/native-v1/probe-scene-tuning/summary.json)。各report／helper／commands／stdout／stderrも同runへ保存。
- 両Runtimeの観測raw／PNG42fileは全hash一致。SPB／SPVの出所には異なるhost製品hashを含むため、独立Asset全bytes一致の主張とは分ける。
- scopedな変更Source／helper8fileの前後bytes一致、各runのbuilt製品と固定8 Shaderの前後bytes一致。独立した全Source閉包の保存や正式受入を意味しない。
- 実行は`eng/verify-static-probe-scene-tuning.ps1 -OutputDirectory <new> -ProductDirectory <built> -ShaderDirectory <fixed8> -Runtime CoreCLR|NativeAOT -Gpu`。Build／他GPU実行と排他。APIとScene例は[公開契約](../spec/static-probe-scene-tuning-v1.md)から参照する。

## 次の工程

1. **主要確認済み**：[Capture共有・積分重複削減](static-probe-shared-capture-progress.md)。同じ出力・出所・予算を維持し、実Capture12→6面、更新コストを削減。
2. Consoleの配置変更・Capture条件変更を公開再authoringへ接続し、clearance警告・予算・実wallをpreviewへ表示。現在の同配置pair Reloadとは別工程。
3. 真のreceiver rayで残る有限角度誤差、specular parallax／反射方向の実Scene品質を比較し、必要な補正契約を選ぶ。

動的GI／多bounce／streaming、1080p再Bake・長期60、透明／変形、他Target、LLM制作成功率、全旧回帰／CI／正式保存点は本工程で認証していない。既存Consoleの主要統合を繰り返すmatrixは実施していない。
