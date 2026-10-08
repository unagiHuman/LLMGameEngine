# Probe色差の切り分けと反射先を考慮した配置・遮蔽

2026-10-06の「次は色差の切り分け、その後にProbe配置・遮蔽対策」で実装・測定した。[公開契約・標準C#例](../spec/probe-colour-and-reflection-placement-v1.md)、[前工程の方向／Box品質](static-probe-reflection-quality-progress.md)、[制作ロードマップ10.28](llm-rendering-authoring-roadmap.md#1028-probe色差分解と反射先の配置遮蔽)を参照する。

色差はGPUのCube sampling部品へ局在した。反射先も調べるGPUなし配置Inspectと型付きBox出口を公開し、作者が既存SPV／coverageと組み合わせられるようにした。新しい対策の式はGPUと一致するが、Box gateは正常寄与も落とす。既定へ一律適用せず、従来の色差2条件もfailedのまま保持する。

## 色差の分解結果

前工程のAABB SPBをそのまま入力し、7公開Material構成×2Cameraを描画した。新Bakeはしない。48×32／3receiver、各77重要pixelで部品を比較した。固定Shaderと同SPBを用いてCoreCLR／NativeAOTを排他実行した。

|観測|Camera0|Camera1|
|---|---:|---:|
|通常HDRとGPU Cube×GPU BRDF×GPU重みの最大RGB距離|0|0|
|GPU BRDFとCPU参照|2.9802e-8|2.9802e-8|
|GPU重みと実GPU位置からの参照|2.0648e-7|2.0648e-7|
|GPU Cubeと実GPU方向からのCPU sampling参照|0.0414002|0.0385710|
|CPU Cube＋GPU BRDF／重みと通常HDR|0.0128247|0.0126782|
|通常HDRと幾何参照（CoreCLR）|0.01437345|0.01526463|

全154点で部品の再合成が完全一致し、BRDF／重みの差は小さい。残る主要差はCube samplingである。位置・反射方向の微差だけでは説明できない。これはsampling部品への切り分けであり、driver不具合やエンジンの色空間誤りを証明した結果ではない。

別のsynthetic ramp Cubeで、隣接mip両方のfootprintが同face内部にある55／53点を測定した。全108点のmip値は0.3984375=102/256で、要求0.4との差は約0.001562506。UV距離差の最大は0.000571795／0.000488290。実DeviceはRTX 4070 Laptop GPU、Vulkan 1.4.341、SubTexelPrecisionBits／MipmapPrecisionBitsは8／8だった。新nullable DeviceInfoでこの値を取得できる。

これらは有限精度の投影／補間を観察した事実である。8bitのfraction精度だけを使う解析範囲は全HDR残差を覆わないため、全sampling段階の仕様適合や旧基準違反の解消は未証明。元のHDR0.006、旧Cube Sample／Bake／oracleを変更しない。旧`core-v3`／`native-v3`の2条件failedを保存し、新診断passedと区別する。

同SPBからの両Runtimeの14 raw、計344,064bytesは全bytes一致。全108 ramp点・部品指標も一致した。幾何CPU参照派生値には最大約1e-6の差があり、GPU差とは分ける。

## 配置候補と公開API

`StaticProbeReflectionPlacement.Inspect`は明示したreceiver位置／法線／toward-eyeと候補CaptureOptionsを受け取る。opaque・両面・affine Sourceの実triangle first-hit、候補からreceiverと実反射hitへの可視性、遮蔽物の出所、Capture近遠範囲／sphere influence、Box方向誤差、clearanceとpair予算をGPUなしで返す。query最大256／候補最大8は計画用で、実描画1〜2 donorは維持する。

同Workshopの14instance／148triangle、2Cameraの148queryを使った。反射hit117、miss31。

|候補|位置|隠れた実hit|隠れたreceiver|
|---|---|---:|---:|
|baseline|(-2, -0.3, 1)|27|0|
|east|(-0.7, -1.6, 1)|11|0|
|north|(-2, 2, 1)|13|52|

2026-10-06の後続で、northの隠れたreceiver欄を実Inspectorの全148query出力52へ訂正した。旧38はGPU評価側の別座標・交差診断との混同だった。raw／reportと下段のdonor／GPU寄与指標は変更していない。

後続の「次は非AABB形状の補正とfallbackの比較よろしく」は[Depth補正・fallback比較](probe-depth-parallax-progress.md)へ記録した。保存pairを再Bakeせず、donor方向を公開C#で構成し、形状別の改善・悪化とfirst-hit shellの制約を比較する。以下の次工程はこの資料確定時点の履歴である。

east＋northの候補集合では117hit全てに、receiverと実hitの両方を見られる候補があった。これはtriangleによる上限であり、有限SPVが実行時に正しく選べた保証ではない。候補位置は作者が明示し、自動配置・自動選択へ変えていない。

`MaterialSpecularProbe.ProjectedPosition`はForward Material／Deferred照明builderへ型付きPosition（WorldPosition）とValid（None／0か1）を返す。Box内は宣言AABB出口、外はreceiver位置／Valid0、Box無しは具体的に拒否する。作者はSPV Factorの入力位置を公開contextのwith式で変更し、receiver Factorと出口Factor、部屋mask、outsideRadianceを標準C#で構成できる。実GPU確認は今回Forward経路。Deferred builderの公開／Stage契約と、Deferred全GPU品質の追加受入を区別する。

## 実Captureによる対策の比較

3候補それぞれを既存共有pair Bakeで6面ずつCaptureし、5構成×2Camera、48×32／roughness0.1を描画した。C32／Diffuse3／Specular8（4mip）／Samples32／near0.05／far12／SPV bias0.02を全構成で揃えた。新比較のSpecular8は明示的な品質選択。C32／Specular16の2pairはCubeの重複所有だけで525,888bytesとなり既存TPB2 512KiBを超えるため、旧Specular16色差入力を変えず別対照にした。

|構成|隠れたdonor受理|正常donor拒否|hitの無donor|平均の隠れ寄与重み|
|---|---:|---:|---:|---:|
|baseline／receiver gate|26|1|2|0.154522|
|east／receiver gate|8|17|20|0.038165|
|east＋north／receiver gate|14|22|6|0.041081|
|2配置＋Box出口gate|1|92|38|0.003178|
|さらに作者領域mask|0|114|54|0|

「隠れた」は候補Capture位置から実反射hitが見えないこと。「正常」はreceiverと実hitの両方が見えるdonor。「受理／拒否」は実Capture SPVと独立triangle参照による寄与式の診断で、直接GPU branch計測ではない。最終HDRをGPUへ照合した。件数はdonor単位、無donorはquery単位であり、合算して同じ母数にしない。平均重みはsphere×coverageを合計重みmax(1, sum)で正規化し、全148query（31missを含む）で平均する。

2配置にBox gateを追加すると隠れ寄与重みは約92.26%減るが、正常donor拒否22→92、無donor6→38に増える。maskはさらに正常寄与も失う。したがってBox gate／maskは明示選択のままとし、薄い壁・戸口・画面外の情報不足を完全解決したとしない。明示outsideRadiance=(0.025, 0.04, 0.055)でfallbackを確認した。

## 限定受入と原本

|確認|CoreCLR|NativeAOT|
|---|---:|---:|
|色部品診断|39検査／14 Renderer|同左|
|色診断正常回収|Created=Destroyed=1,245／live0／allocation0|同左|
|配置・遮蔽CPU＋GPU|88検査／16 Renderer|同左|
|配置・遮蔽正常回収|Created=Destroyed=1,720／live0／allocation0|同左|
|全10 HDR条件|最大0.005735855＜既存0.006|同左|
|代表TPB2保存／cold復元|326,370bytes／HDR・RGBA・保存全bytes一致|326,383bytes／同じRuntime内で一致|
|通常Draw画像／tensor readback|0|0|

Runtime間の全10viewの件数／平均隠れ重みは一致した。PNGは10/10全bytes一致。新Bakeを別々に行ったHDR rawは9/10全bytes一致し、baseline Camera0だけ4float／4pixel、最大7.4506e-9の差があった。SPVのDistanceCube3個は全値一致、Diffuse／Specular Cube6個には56float／最大1.4901e-8の差がある。出所を含む独立SPB／SPV archiveの全bytes一致は主張しない。

各pairの独立保存見積もりは約108.7KB。CoreCLRの単回同期Bake wallは398.2／379.0／371.9msであり、性能改善の対照やframe内更新の保証ではない。Catalog v27／21契約／32,733bytes、既存各8KiB・全32KiB内で新APIを発見できる。新公開CLIのGPUなし比較59検査passed、実Catalogの新API出力、重複引数／固定Shader欠落／入力欠落の3拒否、PS parse0を確認した。

原本は`artifacts/probe-colour-and-placement`配下。最終製品は`products/integrated-core-v1`／`integrated-native-v1`。色は`colour-integrated-core-v1`／`colour-integrated-native-v2`、配置は`placement-integrated-core-v1`／`placement-integrated-native-v1`。raw・PNG・SPB／SPV・TPB2・Cook製品・report／summaryとread-only分析を保持する。初回Buildの内部API使用失敗、存在しない製品起動、Native色入力path誤記のGPU前failed原本も保持する。

CoreCLR Build／Native publish成功。11担当source／CLI fileの最終Build・GPU前後hashは変更0。全エンジンの依存閉包snapshot証明とは区別する。新APIのread-only数学レビューでは重大な不具合は見つからなかった。新Console UI／再authoring統合をこの工程では追加していない。

## 次の工程

1. 非AABB形状に対する補正／fallbackを比較する。重要hitが無い領域でBox gateを厳しくするだけでは暗化するため、公開Depth資源を使う補正、部屋別donor、SSR等の明示fallbackを同じhit・miss参照で選ぶ。
2. 斜め法線、Box内外・境界を含めてGPU品質を広げ、必要なSceneのConsole制作へ候補診断と選んだ対策を接続する。自動の最適配置は別の評価課題とする。
3. 旧色差2条件はsampler投影／filter精度に沿った独立誤差評価ができるまで未解決として管理する。元HDRからのfitや無根拠な許容値拡大をしない。

動的Probe／多bounce／streaming、一般GI・UE相当全体、1080p品質／長期60、他GPU／Target、LLM制作評価、全旧回帰／CI／正式保存点は別受入である。
