# 砕波roller初回工程：Geometry Shader容量超過で停止

2026-10-25。[作業指示書](breaker-roller-workorder-v1.md)と[方式設計](breaker-roller-design.md)に従い、案Cの沿岸4mのroller一片を候補コピーへ実装した。**撮影前のCookでGeometry0が1MiBを超えたため、指示書の停止条件を適用した。描画・比較・画質受理は未実施。** 超過後の式の再調整、上限変更、洗い波の削減、追加起動は行っていない。

変更は[候補](../artifacts/breaker-roller-20261025/candidate-roller1/receipt.json)内のGeometry／Authoring／Materialの3fileのみ。[全差分](../artifacts/breaker-roller-20261025/source-diff.patch)。エンジンとassets、既存26製品を変更していない。EngineBuild0／componentBuild0、git commit／branch操作／pushなし。基準は現在の砕波v3／洗い波tex6。assets32入力・26製品・前工程進捗の59fileを[開始時](../artifacts/breaker-roller-20261025/protected-before.json)と[終了時](../artifacts/breaker-roller-20261025/protected-after.json)で照合し、全同byteを確認した。

## 候補に実装した契約

| 対象 | 候補の宣言・式 | 確認の限界 |
| --- | --- | --- |
| 拡張するstream | tile0／1の1 pairだけを256×508 float4、各65,024頂点／196,212 indexへ拡張。他4 tileは256×504、64,512／193,536を維持 | Mesh作成を含むLive Compileのインスタンス生成は成功。実GPU頂点の照合には未到達 |
| 予約内訳 | 48 ring×8断面＝384頂点、側面2,256＋両端36＝2,292 index。32 tetra×4＝128頂点／384 indexは非表示予約 | 飛沫は表示しない。tile1の追加512頂点も単位Normal・coverage0のplaceholder |
| 旧洗い波 | 先頭64,512頂点の生成ループと先頭193,536 indexの式を保持。末尾だけ追加 | 出力heightが508となるpairではデコードの高さ定数だけを変更。正規化UVの丸めも含む全6 tileの実GPU同値は未確認 |
| REST区間 | Cameraに依存しないX＝−5〜−1mの4m。既存CrestPath＋q=.015m、48 ringの固定ID | CPUによる近似水面位置・前frame位置・新しい位置stateは使わない |
| anchor | 現在frameのOceanGeometryCompositionへSampleRenderedSurfaceを接続。同じ三角形・重みでPosition／Normalを補間 | 実行前に停止したため接続誤差・frame整合のGPU実測はない |
| 軸 | 沿岸方向＋2cm、q方向＋2cmの現在水面補間とNormalから接線軸を構築 | 退化時の基底と接線の極小条件は実描画未確認。一般形状への保証ではない |
| 時刻 | 既存shore-foam-fieldの完了clockから7.5秒周期のphaseと周期番号を求める | author Uniform／HistoryClockの追加なし。現在場から水面までの依存を宣言 |
| 形 | 既存FreshAerationSupport、lobe支持、局所collapseで半径・寿命を変える。基準半径6〜12cm、端の連続縮小、ring／周期に固定した角度・太さ・偏心・くびれ | 一様な管を避ける意図の式。形の自然さや切れ目の見え方は未評価 |
| tag | 新頂点だけUV.x=−1−H、H=直径、UV.y=life。末尾と洗い波を結ぶ三角形は作らない | 補間tagによる材質分岐は描画未確認 |
| 材質 | 同一Material Programへ負tag分岐を追加。既存所有Textureの法線二乗重み三面投影、光学厚みの連続alpha。rollerは水際接触gateを通さない | 洗い波の元の色・接触・照明式を保持したが、実画素同値は未確認 |
| 照明 | 無彩色Sun係数8、wrap1、無彩色Sky係数2、厚みAO。Emission0、鏡面環境反射なし | 目標の芯RGB220〜235は未測定。明るさを達成したとはしない |
| bounds・描画順 | Yの上下を水面boundsから±.24mへ広げ、既存の水Temporal後→泡→Air／Lensを使う | 新History・Motion attachment・透明深度Pass・追加drawの宣言なし。自己重なりは未確認 |

3 Geometry Shaderの共通helperで、同じ現在場と同じ水面Bufferを同じ順序・extent・filterで宣言した。水面の3近傍は`rollerWaterA/B/C`という別binding名で同一Bufferを参照する。全3 Shaderに同じsample群を残すため、未拡張tileも水面結果の有限性を検査する構成とした。これらは新しいStorageBufferの宣言ではないが、sample metadataの容量は増える。**不変metadataが実際に共有されてUniform1件を維持することは未実測。** Geometry0のCook済みIRでは現在場1＋水面3の4 resource宣言を確認した。

## 起動試行と停止条件

[起動集約](../artifacts/breaker-roller-20261025/run-summary.json)／[停止記録](../artifacts/breaker-roller-20261025/stopped-result.json)。GPU操作は逐次。各試行は`-Frames 1 -CaptureEvery 0 -AnimationStep .04 -NoFreeCamera -Profile`を指定した撮影前gateだが、全て0 frameで終了した。中間確認撮影0回、本番0回。終端frameを自動Captureするhostであるため、引数だけを画像転送なしの実測条件とは扱わない。今回はframe自体が成立していない。

| 試行 | Live Compile | 結果 |
| --- | --- | --- |
| gate-roller1 | 失敗・3,963.4ms | 同名sample／Cubeの重複登録によりSHADER_SYMBOL_DUPLICATE。診断とログを保持 |
| gate-roller1b | 成功・2,373.9ms、警告0／エラー0 | pairの二つの出力構築でsampleを再登録し、authoring時にSHADER_SYMBOL_DUPLICATE。失敗候補を別保存 |
| gate-roller1c | 成功・2,554.5ms、警告0／エラー0 | sample宣言をShaderごとに1回へまとめた後、Geometry0のPOST_PACKAGE_SIZEで停止 |

最初の重複登録は材質の同じCubeと水面sample名、次の重複はpairの両出力で共通helperを呼んだことによる。これらは容量の停止条件が出る前の作者コードの誤りとして修正した。容量拒否が出た後は修正していない。最初の候補Sourceは[SHA照合付き再構成物](../artifacts/breaker-roller-20261025/gate-roller1/reconstructed-source/tidal-cove/ShoreFoamIntegrationAuthoring.cs)として保存し、当時から保存したログと区別した。2回目の候補は`candidate-roller1b-failed/`、容量超過候補は`candidate-roller1/`に保持する。

| 停止条件 | 今回の結果 |
| --- | --- |
| Native≤32／nodes≤4096／resources≤8 | 停止したGeometry0は30／2,701／4。全Shader・材質の最終確認は未完了 |
| 各Shader＜1MiB | **Geometry0が1,050,056 byte。上限1,048,576 byteを1,480 byte超過し拒否** |
| Mesh上限65,536頂点／196,608 index | 候補の宣言65,024／196,212は枠内。描画までの確認は未実施 |
| 数値256MiB | 設計小計204,539,968＋raw／safe増分65,536＝204,605,504 byteの見込み。実GPU確保は未測定 |
| 作者Pass29／History5 | 追加・削除の宣言なし。今回の適用済みrenderer結果はなく実測未確認 |
| 撮影対応の合成資源≤128／Pass≤64 | **合成gateへ未到達。今回の実件数は未取得**。128資源／57 Passは設計と宣言差分による条件付き見込みのみ |
| metadata共有 | Source上は全3 Shaderで同じ宣言順と入力寸法。共有後Uniform件数の実測なし |

拒否箇所は[PostShaderPackage.cs](../src/Engine.Rendering.Vulkan/PostShaderPackage.cs)の`post.comp.spv`読込時の1MiB検査。[失敗SPIR-V原本](../artifacts/breaker-roller-20261025/gate-roller1c/cook/cook-0006/post.comp.spv)のSHA256は`716ed55a3ae8af40821980c8c34042f4d9cad1a0a9bab0d1a86e7a14f99a75b6`。[IR・Source・reflection・compiler出力](../artifacts/breaker-roller-20261025/gate-roller1c/cook/cook-0006/ir-manifest.json)も保持した。Slangの生成診断は空で、バイナリ生成後のpackage読込で拒否された。Native数やnodes数が枠内でも、SPIR-V容量の合格にはならない。

[取得できた5 Compute Shaderの費用](../artifacts/breaker-roller-20261025/shader-costs.json)を保存した。cook-0001の共通Material packageも別途保持する。残る2 Geometry pairとroller材質を含む全33 ShaderのCook完走、完全Backend Graph一覧、129資源拒否の有無は今回未確認。従来の成功runの数値を今回の合格値として流用しない。

各試行のcleanupFailureはなし。discoveryは76生成／76破棄、live0／allocation0、未回収candidate資源一覧は空、retired contextのlive0。producerのGPU描画ownerとconsumerは起動しておらず、producerTeardownsは空、consumerPid0、consumerTeardownなし。**producer／consumer／共有handle／5Historyの本番回収を確認したとは扱わない。**

## 比較・数値と未受理項目

[比較保存先の説明](../artifacts/breaker-roller-20261025/compare/README.md)。停止条件を通過していないため、Breaker／Scene各375frame、40／65／90／120／180のbrk0｜v3｜roller1三列、実写比較、55〜100の連番縮小シート、近景166の保持確認は作成・実行していない。既存brk0とv3の画像でroller1列を代用しない。GIFや生成画像も作っていない。

roller芯RGB／彩度、黒画素、白飛び、GPU stage時間は全て未測定。今回0frameのため、既存v3の約39msやRGB値をrollerへ転記しない。PNG連続撮影を外した性能測定も停止対象とした。

| 要求された画像判定 | 判定 | 理由 |
| --- | --- | --- |
| (a) 立体感 | 未評価 | rollerの描画画像がない |
| (b) 水面との接続 | 未評価 | 現在水面sampleは宣言したが、隙間・貫通・浮きの画像確認がない |
| (c) 白さ | 未評価 | 芯RGB／彩度・白飛びが未測定 |
| (d) 形の自然さ | 未評価 | 白管の反復・くびれ・断面の実表示がない |
| (e) 出現・消退 | 未評価 | 連続区間を描画していない |
| (f) Scene全景 | 未評価 | 遠景の投影面積と量感が未確認 |

「改善／変化なし／悪化」の三択は実画像比較が前提であり、画像がない今回は未評価とした。**画質・写実・連続時間品質・全frame60FPSは未受理／未認証。** v3の白管・孔の反復とScene40／65の明度不足、tex6の遠景前縁の既存残務を維持する。

## 原因と次の提案

直接の原因はGeometry0のSPIR-V容量超過。候補は旧洗い波の二出力の式を保持した上で、3近傍それぞれに完全な水面Position／Normal補間とREST曲線を構築し、共通roller結果と洗い波の選択を最後に行っている。Geometry0は基準748 nodes／Native18／資源1から2,701／30／4へ増えた。**最終選択以前の計算と生成・検証コードの膨張が容量を押し上げた可能性が高いが、個別項目のbyte寄与は分離測定していない。** metadata共有分裂やGraph資源129件が原因と確定したわけではない。

次回の別工程では、同じwater Bufferを1 bindingで共有する補間helper、中央だけのNormal補間、近傍はPositionのみの読み出し、REST曲線とanchorの共通化を検討する。旧洗い波の先頭領域を保持したまま末尾だけを条件付き評価する構成にし、未拡張Shaderのsampleを脱落させない方法を先に確認する。1,480 byteだけ削れば十分とはせず、材質・残りpair・共有metadata・全Shader容量まで余裕を確認してから合成gateへ進む。エンジンの上限変更や旧洗い波を削る回避は提案しない。

その後の順序は、局所片の接続と全6 tile保持→固定近遠の静止・短い連続比較→必要なら6 Meshへ分割した全幅化→予約slotの少量飛沫→独立出生位置・着水と泡量引継ぎの契約である。現在の支持式は物理的な出生・弾道・着水供給ではない。今回の停止後にこれらを実装していない。


## v2 工程（2026-10-25）：容量・合成gate通過、比較完了、洗い波保持と画質は未受理

[v2作業指示書](breaker-roller-workorder-v2.md)を実行した。**Geometry0を1,050,056→799,500 byte（250,556 byte・23.86%削減、1MiBへ23.75%の余裕）にし、実初期化と撮影対応の128資源／57Passを通過した。Breaker／Scene各375frameを1回ずつ比較したが、洗い波の完全保持は不合格、rollerの自然さも未受理である。** assetsへ採用していない。

変更は[新候補candidate-roller2](../artifacts/breaker-roller-20261025/candidate-roller2/receipt.json)内のAuthoringとGeometry。Materialはv1候補と同byteで、v3／tex6からの差分は引き続き候補3fileだけ。[v1からの最終差分](../artifacts/breaker-roller-20261025/source-diff-v2.patch)。v1超過候補・失敗SPIR-V・全旧runを保持した。エンジンDLL／26製品のBuild0、補助診断CLIだけを作成。git commit／branch操作／pushなし。

### 容量の内訳：軽量化前のCookのみの感度測定

保存済みv1の生成Sourceを部分除去し、同じSlang 2026.19／SPIR-V1.3／O2でCookした。[測定原本](../artifacts/breaker-roller-20261025/capacity-v2/result.json)と[再集計入口](../artifacts/breaker-roller-20261025/measure-v2.py)。基準は失敗原本と同じSHA `716ed55a…99a75b6`、1,050,056 byteを再現した。GPU・撮影・package実行はしていない。指定node範囲を有限定数へ置換した感度であり、項目間に重複と最適化の相互作用がある。**差分を足してbyte内訳の厳密な分配とはしない。**

| 除去した範囲 | SPIR-V byte | 基準から減ったbyte |
| --- | ---: | ---: |
| 基準 | 1,050,056 | 0 |
| 近傍Normal除去 | 1,046,168 | 3,888 |
| 沿岸近傍の曲線と補間除去 | 1,036,000 | 14,056 |
| 前方近傍の曲線と補間除去 | 1,036,080 | 13,976 |
| 支持とcollapse除去 | 1,027,912 | 22,144 |
| 断面生成除去 | 1,046,468 | 3,588 |
| 洗い波二出力除去 | 89,128 | 960,928 |

近傍Normalだけでは約3.9KBしか減らず、既存洗い波の二出力を展開する部分が支配的だった。洗い波を削る案は採らず、同じ式の呼出し共有と、同じ3回の輪郭探索の非展開化へ進めた。試作の970,828→948,188→799,500 byteを保存し、1,480 byteだけ削る対応で終わらせなかった。

### 軽量化した内容と契約

- 水面のbindingを3別名から`rollerWater`1件へ統一。三角形選択・重み・座標変換を共通helper／非展開Nativeへまとめた。元の対角線、補間Normalの有限性と単位化を維持した。中央はPosition／Normal、沿岸＋2cmと前方＋2cmはPositionだけを読み、近傍Normalのload／nodeを生成しない。
- 中央とq方向のREST曲線を共有し、沿岸近傍は正確な別REST曲線を評価する。phase・周期seed・中央anchorは共有。支持計算に用いる従来の`SurfPacketRecipe.Sample`内部の式まで単一の曲線評価へ統合したわけではなく、その整理は残る。
- 既存`When`で洗い波領域だけ旧洗い波を評価し、tile0末尾だけrollerを評価する。残りの末尾は非表示placeholder。全pairで既存水面の小さい有限性probeを実行し、水面sampleの脱落を防いだ。実GPUのGeometry用Uniformは3Shader合計**1件・128byte**。新author Uniform／Historyなし。
- 旧洗い波の輪郭探索は**同じ3回・同じ順序**を`FoldRange(3)`の1本体へまとめ、純粋Nativeを非展開にした。形を間引いたり、探索回数・index・断面数・材質・照明の係数を変更していない。ただし**コンパイラの展開と浮動小数点演算の差による実出力差が生じたため、同じ値の保持を達成したとはしない。**
- 4m／48ring×8断面、65,024頂点／196,212index、負UVtag、半径・lobe／collapse・連続alpha、bounds、飛沫life0はv1のまま。ローラー形状の仕様変更は行わなかった。実画像で見えた板・尖った白塊を軽量化成功と混同しない。

### Compile・停止条件の結果

[全33 Shaderの費用とbinary対応](../artifacts/breaker-roller-20261025/all-shader-costs-v2.json)。今回使用したIRを保存Cook／検査済みcacheへ対応付け、全Shaderでnodes≤4096、Native≤32、resources≤8、各SPIR-V＜1MiBを確認した。以下のMaterialは同じ候補のまま初めてCook完走した値で、v1停止時にはbyteを取得していなかった。

| Shader | v1実測nodes／Native／資源／byte | v2実測nodes／Native／資源／byte |
| --- | --- | --- |
| Geometry0 | 2,701／30／4／1,050,056・拒否 | **2,188／32／2／799,500** |
| Geometry2 | v1はCook未到達 | 702／20／2／736,536 |
| Geometry4 | v1はCook未到達 | 702／20／2／736,504 |
| rollerを含む共通Material | v1はCook未到達 | 571／26／4／301,960 |
| 全33 Shader最大 | v1は全体未完走 | **892,116 byte、1MiBへ14.92%の余裕** |

[完全な撮影対応Graph](../artifacts/breaker-roller-20261025/gpu-preservation-v2b/candidate-capture-graph.json)を直接保存した。全128資源／57Pass・barrier／lifetimeを含む。撮影なしGraphも旧新それぞれ127資源／55Passの実一覧を保存した。従来の条件付き推定だけを今回の値へ転記していない。

| 停止条件 | 結果 |
| --- | --- |
| Shader上限 | 全33件通過。Geometry0のNativeは32で件数余裕0 |
| sampler metadata共有 | 実GPUで1件を保持。共有分裂なし |
| 合成資源≤128／Pass≤64 | **128／57。129拒否なし** |
| Mesh上限65,536／196,608 | 拡張pairは65,024／196,212、他4tileは64,512／193,536 |
| 数値256MiB | raw数値Buffer＋Geometry安全化・検査は**204,605,504／268,435,456 byte**。History二重buffer等の全native確保とは別の小計 |
| 作者Pass／History | 全本番29／5を保持 |

停止条件に該当する新たな超過・共有分裂・129拒否は出なかったので比較へ進めた。CPU試作中のAPI／補助CLI設定の誤り、仮のcapabilities不足、最初の頂点診断で通常offscreenへ1080pを渡した`PIPELINE_EXTENT`の失敗は原本を保存した。受理済みhostと同じ明示1080p経路へ診断CLIを直しただけで、エンジン上限を変更していない。

### 実行範囲・回収

[本番と確認の集計](../artifacts/breaker-roller-20261025/run-summary-v2.json)。全て固定Camera・1920×1080・`.04秒`・FreeCameraなし。同じ初期History条件を使った。中間PNG確認はBreaker65の1runだけ（hostの自動8frame画像も残る）。本番はBreaker375とScene375を各1run、近景166を1run。これ以外のPNG撮影、合格探しの再本番、GIFは作っていない。

全4runでLive Compile成功・警告0／エラー0、failure／cleanupFailureなし。producer／consumerのCreated＝Destroyed、live0／allocation0。共有handleは各9 opened／9 closed、outstandingSlots0、consumer終了確認、retired context0、5Historyの進行・回収を確認した。別途の全tile照合はPNGなしの旧新各65frameを逐次実行し、両ownerの正常回収を確認した。完全Graph取得のため最後に候補だけ1回RGBAをreadbackし、8,294,400byte、PNG保存0。これは計時と頂点採取の後である。

### 比較・数値と画質判定

[比較索引](../artifacts/breaker-roller-20261025/compare-v2/README.md)。40／65／90／120／180の**brk0｜砕波v3｜roller v2**のBreaker全景・波頭native等倍crop・Scene全景、前工程と同じ実写の対比、55〜100の両Camera連番縮小シートを保存した。追加の100〜125消退シートも既存本番PNGから作った。画像の補色・生成補完はしていない。実写はCamera／露出／照明／scaleが一致する品質oracleではない。

[芯のmaskと数値](../artifacts/breaker-roller-20261025/compare-v2/image-metrics.json)はv3との差分>12の画素のうち輝度上位25%を取った表示PNG上の代理で、厳密なroller alpha／HDR測光ではない。16画素未満の差分を芯とせず、120／180は測定対象なしとした。目標RGB220〜235に対し、Breaker65／90とScene65は上側へはみ出す。

| view・frame | 芯代理RGB | 平均彩度 | 芯白飛び画素 |
| --- | --- | ---: | ---: |
| breaker 40 | 227.22／227.46／227.50 | 0.002201 | 0 |
| breaker 65 | 237.85／237.86／237.88 | 0.000283 | 0 |
| breaker 90 | 236.70／236.75／236.82 | 0.000562 | 0 |
| scene 40 | 223.74／224.42／225.34 | 0.007142 | 0 |
| scene 65 | 235.46／235.57／235.72 | 0.001096 | 0 |
| scene 90 | 234.24／234.38／234.59 | 0.001520 | 0 |

黒画素（全RGB≤1）は全10枚0。芯の白飛び（いずれか≥254）は全測定0だが、反射等を含む固定ROI全体の白飛びは0ではない。Breaker40／65／90／120／180で1,385／1,471／54／2,232／81画素、Sceneで311／134／94／200／274画素を保存した。芯0を全画面の白飛び0へ読み替えない。

画像を実際に見た判定は次のとおり。比較対象は砕波v3。全体の受理・写実・時間品質は別で、**総合未受理**とする。

| 項目 | 判定 | 所見 |
| --- | --- | --- |
| (a) 立体感 | 改善 | 峰に投影面積と厚みが加わった。ただし巻いた泡より白い板・尖った塊に見える |
| (b) 水面との接続 | 変化なし | 代表画像で大きな浮遊gapは見えない。同frameの実水面参照を保持したが、白い塊の根元の硬さと貫通の一般保証は残る |
| (c) 白さ | 改善 | Scene40は芯220を超え、65も白く見える。Breakerの237台は目標上限超過 |
| (d) 形の自然さ | **悪化** | v3の細い白管から、局所的な三角の山・均一な白面へ変わった。実写の細かな崩れ・巻いた芯には届かない |
| (e) 出現・消退 | 変化なし | 55〜100、100〜125では波とともに動いて小さくなり、大きな瞬断は見えない。新しい自然な分裂・飛沫・着水への引継ぎはない。subpixel時間品質は未認証 |
| (f) Scene全景 | 改善 | 局所の白波が遠景でも読みやすい。一方、4mだけの白い尖りが強く、全体の自然さを受理しない |

### 洗い波の保持：不合格を明記

[実GPU頂点・indexの照合](../artifacts/breaker-roller-20261025/preservation-result-v2.json)。旧v3と候補を同じBreaker・65frameへ再生し、**全6tile×先頭64,512頂点**を実GPU値で比較した。全tileの先頭193,536indexはbyte一致。一方、頂点の完全一致は全tileで失敗した。位置成分最大差は38.147µm、Normal成分最大差は0.000434697。小さい差でも保持条件を緩めて合格にしない。

| tile | 異なるfloat成分数 | 位置成分の最大差µm | Normal成分の最大差 | index先頭 |
| --- | ---: | ---: | ---: | --- |
| 0 | 53,785 | 3.815 | 0.000006895 | 一致 |
| 1 | 43,976 | 2.384 | 0.000012715 | 一致 |
| 2 | 30,300 | 1.848 | 0.000012279 | 一致 |
| 3 | 57,619 | 38.147 | 0.000013240 | 一致 |
| 4 | 57,405 | 9.090 | 0.000434697 | 一致 |
| 5 | 30,528 | 12.398 | 0.000019252 | 一致 |

近景166も[比較](../artifacts/breaker-roller-20261025/compare-v2/near-166-two.png)で**2,780／2,073,600画素（0.1341%）が異なり、最大20階調差**。PNGのSHAは不一致。縮小画像ではほぼ区別できなくても、全画素同一・洗い波不変と報告しない。輪郭探索のループ化・Native非展開化に伴う演算差と整合するが、各変更の寄与は分離していない。候補Sourceの旧式維持だけを実出力同値の証明にしない。

### GPU時間・残る問題・次の提案

確認runはCaptureEvery0で、自動PNGの8／65を除く**31〜64の34sample**を使った。GPU stage中央値**32.1603ms**、p95 **34.2772ms**、最大34.4637ms。連続PNGを含む本番はBreaker中央値37.0811ms／Scene36.1977msで別条件の値として保存する。PNGなし旧新照合CLIの戻りtimestampは空だったため、旧新の速度比を作っていない。GPU stageは共有copy／consumer Present／全frame時間ではなく、**全frame60FPSは未達／未認証**。

次は、今回保持した旧新の実頂点差を用い、輪郭探索の反復とNative呼出し共有を1項目ずつCookで切り分け、**容量余裕を保ったまま洗い波の実出力同値を回復する工程**を先に行う。位置差が小さいことを根拠に現在の候補をassetsへ採用しない。その後、白い山・板状の見え方、芯の明るさ超過、局所rollerの断面と透過重なりを対象にする。全幅化・飛沫・独立出生位置・物理的着水と泡量注入は引き続き別工程。

[保護対象照合](../artifacts/breaker-roller-20261025/protected-after-v2.json)でassets32入力・26製品・前工程進捗の59fileは開始時と全同byte。AGENTSは先頭要約だけ更新し、v1の詳細履歴と原本を保持した。今回の容量・gate・比較完了を、洗い波保持や画質の合格として扱わない。


## v3 工程（2026-10-25）：洗い波の全bit保持を回復、前方断面と陰影を比較、画質は未受理

[v3作業指示書](breaker-roller-workorder-v3.md)を、洗い波修復→形状→専用照明→比較の順に実行した。**全6tileの先頭64,512頂点／193,536 indexが全bit一致し、近景166もtex6とPNG同SHA・差分0。容量・合成gateを保ったまま工程1を通過した後、前へ垂れる断面と陰影を加えた。Breaker／Scene各375frameを各1回完走したが、長い樋状の帯・硬い端部とSceneの白さ不足が残り、総合画質は未受理。**

最終候補は[candidate-roller3-shade2](../artifacts/breaker-roller-20261025/candidate-roller3-shade2/receipt.json)。候補のAuthoring／Geometry／Materialの3fileだけを変更し、他29入力は基準と同byte。[全差分](../artifacts/breaker-roller-20261025/source-diff-v3.patch)。assetsへ採用せず、エンジン本体・26製品・波の形・水の光学・海／砂／空／Air／露出・全上限を維持した。EngineBuild0／componentBuild0、git commit／branch操作／pushなし。エンジン変更がないためengineへのマージ・SDK再公開も行っていない。

### 1. 最優先の洗い波修復：変更を順に切り分けた

| 候補 | 直前からの変更 | Geometry0 byte | 実GPU全6tileの結果 |
| --- | --- | ---: | --- |
| v2原本 | 既存軽量化版 | 799,500 | 頂点不一致、index一致 |
| roller3a | 輪郭探索のFoldRangeを旧C#の3回展開へ戻す | 945,012 | 全tileでv2と同じ出力。旧版との不一致は変わらない |
| roller3b | 洗い波Nativeの非展開指定を全て撤去 | 1,034,456 | tile0／1／2／4／5が全bit一致。tile3だけ17,746 float成分のbitが不一致、位置成分最大0.017166mm |
| roller3c | 未拡張pairの洗い波を条件scopeから旧無条件評価へ戻す | 1,034,456 | **6tile全て全bit一致** |
| 最終shape／shade2 | 工程1通過後にrollerだけを変更 | **1,037,420** | **最終候補でも6tile全て全bit一致を再確認** |

[loop単独診断](../artifacts/breaker-roller-20261025/loop-isolation-v3.json)では、Native非展開を残した条件で旧3回展開へ戻してもv2と全bit同じだった。これを「ループ化が全条件で無関係」という一般保証にはしない。その後Nativeの関数境界を旧版へ戻す変更で5tileが回復し、未拡張pairの条件scopeを外して残るtile3も回復した。**原因は、同じ作者式でもNativeの展開方法と条件scopeを変えたことで生じたコンパイラ出力の演算・丸め差に切り分けられた。FMA命令単位の寄与までは分離していない。**

拡張pairだけは末尾を分けるWhenを保持する。未拡張pairは旧洗い波を無条件評価し、水面probeで同じmetadataを残す。水面binding共有・中央だけNormal補間・補間helperの非展開は維持し、旧洗い波の式・探索回数・index・密度／接触／照明係数は変えていない。条件と関数境界を元に戻すため容量はv2より237,920 byte増えた。

[最終の全bit照合](../artifacts/breaker-roller-20261025/gpu-preservation-v3-final/preservation-result.json)は、同じ初期History・Breaker・65frameを旧新それぞれ再生し、全6tile×64,512頂点×8 floatを、符号付きzeroも含むbyteで比較した。Position／Normal／UVの最大差はいずれも0、先頭indexも全tile一致。旧版の再採取はv2時点の保存原本とも全同SHAだった。

工程1の近景166と、形状・照明変更後の[最終近景166](../artifacts/breaker-roller-20261025/compare-v3/near-166.json)は、両方ともtex6と同じSHA **`58b982390c24d4e621d4882844f9c133fb1d77f00b741f17639132a60653a27f`**、2,073,600画素の差分0・最大階調差0。PNGは同じhost再生条件同士で照合した。host終端tensorと別CLIのprefixを混ぜた初回診断assertは条件不一致として撤回し、[診断記録](../artifacts/breaker-roller-20261025/diagnostic-fixture-failure-v3.json)へ残した。最終の同一CLI条件の旧新照合を代わりの根拠とする。

### 2. 前へ巻く断面と陰影の式

4m／48ring×8点＝384頂点、飛沫予約128頂点はlife0、旧index・Mesh寸法・資源・Passを維持した。[断面表](../artifacts/breaker-roller-20261025/roller-cross-section-v3.json)は後部接続→後部上面→丸い峰→前上面→下垂lip→内側先端→内側天井→後部内側の順で閉じる。半径単位の(Z,Y)は `(-.25,0),(-.32,.65),(.35,1),(1.2,.7),(1.5,-.25),(1.1,-.4),(.85,.38),(0,.35)`。

既存の現在水面anchorへ、鉛直Yと岸方向+Zの断面を加える。局所水面の傾いたNormalを断面の「上」としていたv2から分け、上向きの板を避けた。位相進行 `p=saturate(.65*smoothstep(1,3.4,phase)+.35*collapse)` によりZを`.65+.35p`倍、前側slot3〜5を最大`.35r*p`だけ下げる。基準半径`.13〜.18m`に既存support・collapse・両端fadeを掛け、ring／周期固定の低周波sinで太さを変える。v2の強い細かな半径の山と沿岸方向の断面ずらしは外した。出生位置stateや真の弾道・着水判定は追加していない。

Normalは基準断面の両隣の辺の外向き単位Normalを平均し、上面と内側天井を区別する。位相によるZ伸長・前側落下後の厳密な面Normalへ毎回再計算しているわけではなく、この近似は残務である。同じ所有泡TextureをNormal二乗重みで三面投影し、1.8mm相当の高さの画面微分から最大.18の微小法線摂動を加えた。新画像の焼成・新sample資源はない。

roller専用照明は `7*Sun輝度*max(N・L,0)*visibility/pi` とSky拡散。v2のNormal上向きbiasとwrap1を外す。Skyは初回のRGB主体・係数1.6で濃青だったため、2回目に `2.8*(.8*Sky輝度+.2*SkyRGB)*( .97,1,1.035 )` とした。下面方向の`.72〜1`とTexture rankの`.86〜1`によるAO近似を掛ける。これは実際の幾何学的内部遮蔽を積分したAOではない。縁の厚みとcoverageは既存の連続alpha、裏面の二重加算は既存の片面gateを使う。Emission0・鏡面環境反射なし、洗い波の旧材質分岐は維持した。

### 3. 容量・合成gate・停止条件

[全33 ShaderのSPIR-V容量とIR対応](../artifacts/breaker-roller-20261025/all-shader-costs-v3.json)はCPU Cookと両本番の全IR一致まで確認した。

| Shader | nodes | Native | 資源 | SPIR-V byte |
| --- | ---: | ---: | ---: | ---: |
| shoreEulerianGeometry0 | 2,254 | 32 | 2 | 1,037,420 |
| shoreEulerianGeometry2 | 762 | 20 | 2 | 969,512 |
| shoreEulerianGeometry4 | 762 | 20 | 2 | 967,368 |
| enginePremultiplied_tidalIntegratedShoreFoamSurface | 572 | 27 | 4 | 302,900 |

全33件でnodes≤4096／Native≤32／resources≤8、各Shader＜1MiB。最大はGeometry0の**1,037,420 byte**、余裕**11,156 byte（約1.064%）**。Native32は余裕0。全Cookで容量拒否・129拒否・metadata共有の分裂は出ず、停止条件に該当する超過を回避するための上限変更は行っていない。

最終候補の[完全な撮影対応Graph](../artifacts/breaker-roller-20261025/gpu-preservation-v3-final/candidate-capture-graph.json)は**128資源／57Pass**。通常Graph127／55、Geometry sampler Uniformは3Shaderで**1件・128byte**。raw数値Buffer＋Geometry安全化／検査は**204,605,504／268,435,456 byte**。これは全native allocationではない。作者29Pass／5History、拡張pair各65,024頂点／196,212 index、他4tile各64,512／193,536を保持した。

### 4. 撮影・数値・回収

全て固定Camera、1920×1080、`.04秒`、FreeCameraなし、同じHistory初期条件。[run集約](../artifacts/breaker-roller-20261025/run-summary-v3.json)。中間確認はBreaker65の**2run**で終了（host自動8frame画像も各1枚）。本番はBreaker375＋Scene375を**各1run**、近景166は工程1と最終の各1run。合格探しの再本番・GIF・飛沫・全幅化は行っていない。別途4組の旧新65frame全tile診断はPNG保存0で、各組の最後に撮影対応Graph取得用のRGBAを1回だけreadbackした。これらのGraph診断を中間の見た目確認画像として流用していない。

全6runでLive Compile成功・**警告0／エラー0**、failure／cleanupFailureなし。producer／consumerのCreated＝Destroyed・live0／allocation0、各runの共有handle9 opened／9 closed・outstandingSlots0、consumer終了確認、retired context0、5History完了・回収を確認した。4組のoffscreen旧新ownerも全回収。通常描画の性能測定と、明示のPNG／tensor readbackを混同しない。

65の実GPU末尾384頂点を固定CameraへCPU投影し、透視補正Normalの`N・Sun≥.25`を太陽側、`≤0`を影側とした。元砕波v3との差>12を併用する表示PNG上の**代理測光**で、alpha・水面の深度・微小Normal・Shadow・AA・toneを厳密分離していない。SceneはCamera非依存の同時刻頂点を再投影する。maskを各JSONの隣に保存した。

| 条件 | 太陽側画素 | 太陽側平均RGB | 同・明るい上位25% | 影側画素 | 影側平均RGB |
| --- | ---: | --- | --- | ---: | --- |
| Breaker・65 | 3,644 | 217.15／217.78／219.29 | 229.59／229.86／230.76 | 15,343 | 111.15／119.30／135.93 |
| Scene・65 | 199 | 204.49／207.49／212.77 | 221.45／222.47／224.35 | 1,143 | 114.48／122.78／141.15 |

太陽側の全平均を芯と扱わない。Breakerの上位25%は225〜240に入るが、**SceneではR/Gが225未達**。太陽側・影側mask内の黒画素（全RGB≤1）／白飛び（いずれか≥254）は両Cameraとも0。5時刻×両Cameraの全画面黒画素も0。固定ROIの反射等を含む白飛びは0ではなく、[全数値](../artifacts/breaker-roller-20261025/compare-v3/image-metrics.json)に保持した。差分上位25%による旧来の芯代理maskは、今回の投影maskとは別の統計である。

[連続PNGなしの計時](../artifacts/breaker-roller-20261025/performance-v3.json)は第2中間確認の31〜64、34sample。GPU stage中央値**30.280896ms**、p95 **30.737046ms**、最大**30.829024ms**。owner total中央値**44.6958ms**はGPU待ちを含む描画処理の壁時計で、純CPU時間ではない。共有copy・consumer Present・全frame時間とも別。旧v2の32.1603msとは別run・clock条件のため速度比を認定せず、**全frame60FPSは未達／未認証**。

### 5. 実画像での判定と残務

[比較索引](../artifacts/breaker-roller-20261025/compare-v3/README.md)へ、40／65／90／120／180の**砕波v3｜roller v2｜roller v3**のBreaker全景・native等倍crop・Scene全景、実写との1枚、両Cameraの55〜100連番シートを保存した。補色・生成画像による補完はない。実写はCamera・露出・照明・scaleの一致する数値oracleではない。最初の実写／近景比較の1箇所ずつに旧v2への参照残りがあり、参照先を修正して保存済み画像だけから再生成した。誤ラベル画像／誤path JSONとログは診断原本として残し、最終比較から除いた。

| 項目 | v2に対する判定 | 実画像と証拠の所見 |
| --- | --- | --- |
| (a) 洗い波の保持 | **改善** | 全6tileの指定先頭領域が全bit一致、近景166はtex6と同じPNG SHA。v2の保持不合格を解消。これは検査した時刻・条件の結果で、全時刻・全Cameraの同値認証ではない。 |
| (b) 前へ巻く形 | **改善** | 65／90で上向きの白い山・切り紙が減り、丸い上面、前下へ垂れる縁、内側の暗部を読める。ただし4mの長い樋・薄殻の帯に見え、端部と8点断面の硬さが残る。写実的rollerの受理には至らない。 |
| (c) 陰影・立体感 | **改善** | 明るい上面と青灰の前面・下面を分離できた。初回の濃青は第2確認で弱めた。AOとNormalは近似であり、実際の内部遮蔽や多重散乱を完成扱いにしない。 |
| (d) 水面との接続 | **変化なし** | 同frameの実水面anchorを維持し、代表画像では大きな隙間・浮遊は見えない。後ろ側・端の硬い接続、貫通の全時刻評価は残る。 |
| (e) 出現・消退 | **変化なし** | 55〜100で波とともに連続移動し、120ではほぼ消退する。大きな瞬断は見えないが、自然な分裂・着水の膨らみ・泡量引継ぎはない。subpixel時間品質は未認証。 |
| (f) Scene全景 | **悪化** | v2の白い尖りは抑えたが、遠景の明るい面積・量感が弱まった。Scene65は太陽側上位25%でもR/Gが225未満。形の改善と引き換えに遠景の白さが後退しており、全景の改善とは判定しない。 |

**写実品質・全周期の自然さ・時間品質・全frame60FPSは未受理／未認証。assetsへ採用していない。** 次は、保持済みの洗い波経路を固定したまま、長い樋状の帯と硬い端部を小さく不均等な厚い塊・丸い下垂lipへ分けること、変形後Normalの整合、Sceneの投影面積と太陽側の白さを対象とする。Shader余裕が11,156 byte、Native余裕0なので、次の実装前に容量寄与を再測定する。全幅化・飛沫・独立出生位置・衝突を伴う着水泡量注入、一般Cameraの透過順、Motion／subpixelの時間品質は別工程。今回禁止された機能を追加した扱いにしない。

[保護照合](../artifacts/breaker-roller-20261025/protected-after-v3.json)の96fileは、許可されたAGENTS要約と本進捗の更新を除き全同byte。assets32入力・26製品・旧v2候補・前工程進捗を保持した。v1の容量超過停止、v2の保持不合格と全失敗原本はそのまま残す。

## 停止の判断（2026-10-25）

ユーザー判断および[保存点指示書](breaker-whitewater-savepoint-workorder.md)に従い、rollerの制作をここで一旦停止する。案Cの沿岸4m一片をv1〜v3で試作した。v1はShader容量超過、v2は洗い波の全bit保持不合格、v3で撮影対応128資源／57Pass・全6tileの指定頂点／index先頭領域の全bit一致と近景166のPNG同SHAを回復した。しかし白い樋状の帯・硬い端部、Sceneの白さ・量感の不足が残り、総合画質は未受理。assetsへは採用しない。採用するのは水面の白波v3のPipeline.csのみで、洗い波tex6のGeometry／Authoring／Materialは維持する。

試作原本は `artifacts/breaker-roller-20261025/` に保持する。初回は `candidate-roller1`（追加失敗は `candidate-roller1b-failed`）、v2は `candidate-roller2`、v3の切分けは `candidate-roller3a`／`3b`／`3c`、形状版は `candidate-roller3`、最終は `candidate-roller3-shade2`。各receipt・失敗ログ・比較・保持検査は削除しない。

最大Shaderは1MiBに対し1,037,420byteで余裕11,156byte（約1%）、Native32は余裕0。再開するなら、エンジンの資源・Shader上限の見直しを含めた方式の再設計を先に行う。上限を単に上げる採用決定ではなく、洗い波の同値、容量・実行費用、樋状形の解消と変形後Normal、遠景の白さを両立する方針が必要。全幅化・飛沫・衝突を伴う着水供給は別工程とする。今回の保存点作業でエンジン変更・Build・pushは行わない。

以下は90frameの代表比較の縦横50%縮小版（1MB以下）。左から砕波v3｜roller v2｜roller v3。原寸cropは既存compare-v3へ保持し、縮小画像をnative等倍の証拠に読み替えない。

![roller90frameの比較・縮小版](images/breaker-whitewater/roller-v3-breaker-90.png)
