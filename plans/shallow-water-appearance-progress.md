# 浅瀬の砂底・細波・集光・太陽きらめきの進捗

2026-10-09の後続10.75：[前方投影caustics・屈折境界・素材の統合進捗](forward-caustics-seabed-progress.md)。本資料の10.70で残した3工程をSourceへ接続した。実装範囲と最新の受入結果は後続の専用進捗へ記録し、以下の10.70の画像・性能・失敗原本を維持する。

|順|10.75で実装したもの|確認範囲と残る制限|
|---:|---|---|
|1|同Coast clock／FFT／8細波・Sunからheightfieldへ前方Snell rayを投影し、公開`GridSplatAuthoring`でscalar point tentを加算する。Tidalはworld16m／128²、4march／6refinementの明示recipe|汎用基盤の小GPUはpassed。Beach固定6秒のflat1m包絡失敗をflat.75m候補で切り分け、固定120を確認。最終Beach120／Camera119変更は確認済み。choppy／岸taper／runupまで含むsource一致は未完了。連続triangle／RGB分散／有限Sun、一般mesh rayと完全な光束・照明交換は未完成|
|2|同53石の実triangle／WorldとCPU素材参照から静的上面と放射をBakeし、画面外の同Snell終点へ有限4回補正とedge fadeで接続する。同Data atlasへterrain97²のexact float bytesも格納してTextureを共有|BindAtlas28確認passed、Graph97個の拒否から96個へ削減。confidence helperでv5下端を改善したv6 Shallows固定120を確認。最終移動Cameraは確認済み。全色差・一般動画品質は未確定。上面field／明示LOD／静的SunとSkyの近似であり、側面・overhang・動的caustics・全遮蔽物／照明を復元しない|
|3|53個／3mesh／64²の9枚素材を保ち、7つの非整列gravel pocket・サイズ分布・埋まり、砂紋／鉱物／vein／cavity、2尺度Albedoと粗さを調整する|Sceneとlookupは同immutable石record・同owned素材を参照する。contact haloは美術的Albedo項。最終Shallowsの実画面を保存し、短期GPU費用を専用進捗へ記録。一般制作品質の完成とは区別する|

[前方投影契約](../spec/forward-grid-caustics-v1.md)、[画面外屈折契約](../spec/seabed-refraction-boundary-v1.md)、[水底素材契約](../spec/shallow-seabed-materials-v1.md)を参照する。公開N64の3stage FFTで旧7→5Computeとし、空く2Passへmapping／densityを置く。FFTのseed／時間発展と全field対照、confidence helper59確認／旧default null一致を含むfocused計359確認passed。既存24Pass／4History、32Native／4096IR、Graph／numeric／owned保存上限を拡張しない。全7Target Catalogの32,380bytesはconfidence追加前の履歴で、最終v74の32,366bytesを確認した。flat.75m中心化は全時刻の残差包絡proofではなく、既存各軸1m guardを保持する。同Productの最終1080p固定比較はGPU中央値19.024→20.021ms、native約.80MiB増。最終Beach120／Camera119変更・通常転送0・全回収を確認した。全Save量は再測定せず、過去の数値から保存残務の解消を推定しない。Clearwaterの動画品質、完全owned8MiB、安定60、NativeAOT／SDK／他Targetは残務。

## 10.70の実装・検証履歴

2026-10-09の制作工程10.70。rootのTidal Cove／描画10.69を基礎に、Clearwaterを参考とした「水底→細波と連動する集光→太陽のきらめき→Glare」の4工程をゲーム側の公開C#で実装した。既存の[Q4光学](water-time-and-optics-progress.md)と[参照品質ロードマップ](ocean-reference-quality-roadmap.md)を再利用し、24Pass／4Historyで代表GPU検査・移動共有表示・回収を確認した。完全owned保存は8MiBの展開上限内へ収まらず未完了。`final-motion`／`final-profile`はGlare修正前の履歴として残し、太陽重複像の修正後の最終確認は末尾に分けて記録する。

## 実装した4工程

|順|変更と共有する入力|現在地|
|---:|---|---|
|1|同一`TerrainHeight`からGeometry／Ground／Bathymetryを作り、砂棚・砂紋・実Geometryの水底石53個と3種類の鉱物色を接続。砂・鉱物を含む制作Textureは64×64とし、明示mip／footprintを使う。Shallows Camera、同Source Sun約29°、FFT RMS `.065`を制作条件にする|実装・代表画面／GPU確認済み|
|2|共通8本の解析細波からheight／slope／Hessianを求め、反射・屈折のDetailNormalと局所receiver Snell causticsへ接続。FFTの6tapは維持し、細波の解析微分を加算。同frameのCoast公開G clockをMaterial側の時刻に利用する|実装・CPU微分／代表GPU確認済み|
|3|同Source Sun／Shadowと共通細波Normalを使うGGXのきらめき。有限な太陽角とfootprintで失われる細波分散を粗さへ接続する|実装・代表GPU確認済み|
|4|公開Targetのbuiltin `optionalBloom`を明示omitし、Temporal後の1 HDR Color Pass `authoredGlare`へ置換。Tone／FXAAへ接続し24Pass／4Historyを維持する|実装・太陽重複像の修正後も代表GPU確認済み|

地形・海底深度・受光面の高さは同じTerrainHeightを基準にする。水底stoneは明示Shadow bindingで砂と同じcaustics programへopt-inし、`sandWeight=0`で石の材質応答を保つ。Coast fieldを1回宣言してwetnessとGのabsolute clockを読み、追加Material時刻Uniformや毎frameのHistory resetを増やさない。細波は8方向の位相固定sinをfootprintで抑制し、同じheight／微分／時刻を共有する。旧Native式の括弧上限内へ収めるため、低周波phase warpと振幅変調は採用していない。

制作Sourceは[Scene](../assets/showcase/tidal-cove/Scene.cs)、[Material／共通細波／太陽反射](../assets/showcase/tidal-cove/Pipeline.cs)、[素材](../assets/showcase/tidal-cove/AppearanceAssets.cs)、[局所caustics](../assets/showcase/tidal-cove/CausticsRecipe.cs)、[Glare](../assets/showcase/tidal-cove/GlareRecipe.cs)。Source inspectionの制作値と、下記の測定済み数値を区別する。

## 予算と今回の確認範囲

24Pass／4History、Native関数32、IR4096、完全owned保存の圧縮512KiB／展開8MiB、数値資源256MiBの既存上限を維持する。構成変更を理由に上限を拡張していない。既存10.69のAir／Cloudと公開C#による制作・資源所有・候補失敗時の旧版保持を継承する。公開`OutlineComputeValidation`による検査呼出し共有とTexture縮小を行ったが、完全保存の展開上限は未解決。

確認はWindows CoreCLRの受理済みProductを再利用し、今回の変更に直接関係するCPU微分診断、Shallowsの候補GPU検査、代表画面、短い移動／時刻更新、通常画像転送と資源回収に絞った。full suiteは行っていない。Buildの成立、画面の見た目、時間品質、性能、完全保存を別々に記録する。

## Clearwaterとの関係

一次参考は[Clearwater repository](https://github.com/Aureliengmz/clearwater)、[公開デモ](https://aureliengmz.github.io/clearwater/)。[一次実装](https://github.com/Aureliengmz/clearwater/blob/main/index.html)では、屈折ray gridを海底へ前方投影してadditive causticsを蓄積し、lens diffraction glareをFFT convolutionで求める。

本制作のcausticsは共通細波の局所微分をreceiverの接平面へ投影するSnell footprint近似である。前方光線格子を海底へ投影して光束を蓄積する方式やflux保存は実装していない。最短波長約6cmの細波はshading用のvirtual normalで、Geometryの実変位ではない。Glareも少数tapと明示した太陽近傍の美術的応答であり、lens diffractionやFFT convolutionではない。

Clearwaterとの同一Camera・照明・解像度・実行時間による受入比較は未実施。砂底の可視性や集光模様の改善を、参考デモと同じ動画品質、光束保存、一般の浅水波輸送の達成へ置き換えない。offscreen fallbackは砂の近似放射を使い、水底石や実遮蔽を復元できない。画面下端の水面境界も残る。NativeAOT／SDK／他Target、連続水中視点、長期時間品質、安定60FPSは未認証。

## 確認済みの原本と結果（Glare修正前）

移動とProfileのSource SHA-256は共通で`74c1df537e64f6399ea0066709870924cbcc6cfd290b2b5e1676a2aa54b96263`。Productは`artifacts/session-integration-20261009/build/products/Engine.GraphicsShowcase.Live`、固定Shaderは`artifacts/ocean-quality-q1/fixed-shaders/a`を再利用した。AirはCoastal／Half、ShadowはInterpolated、CloudはBalanced、Surface／Shallows条件。原本の[移動条件](../artifacts/shallow-water-appearance/final-motion/run-conditions.json)と[Profile条件](../artifacts/shallow-water-appearance/final-profile/run-conditions.json)を参照する。Profileは周期Capture指定なしだが、Liveの起動／終了の明示Captureを保存している。明示Captureは通常画像転送と別で、下記の転送0はPresent counterの観測値。両runは以下のGlare修正前の測定であり、現SourceのFPS測定ではない。

|確認項目|状態|実測値／原本|
|---|---|---|
|細波CPU微分|passed|324点（18位置×6時刻×3footprint）。heightのみの独立13点12次中心差分でgradient最大誤差`8.47383e-8`、Hessian最大誤差`3.75237e-5`、対称誤差0。観測height最大`.01280825m`は宣言上限`.01629057m`内。[report](../artifacts/shallow-water-appearance/cpu-check/report.json)|
|Source候補／Graph|受理|候補GPU検査passed、24Pass／4History。追加Material時刻Uniformなし。CPU診断自体はGPU／完全Compose／画質の検査ではない。[compile](../artifacts/shallow-water-appearance/final-motion/live-compile.json)／[live](../artifacts/shallow-water-appearance/final-motion/live.json)|
|移動とHistory|確認済み|`final-motion`はTimeを`1/60s`ずつ進め120frame、Camera119変更、parameter720更新。4Historyともframe121・世代1。1920×1080 producer→1440×810共有Present120件。[原本](../artifacts/shallow-water-appearance/final-motion/live.json)／[最終画面](../artifacts/shallow-water-appearance/final-motion/consumer/aureole-120.png)|
|通常画像転送／回収|確認済み|通常imageReadback／cpuImageTransferとも0。移動runのproducer800／800・consumer25／25・NT9／9、live資源0、ALC残存0。台帳件数は独立寿命の総数として合算しない。[原本](../artifacts/shallow-water-appearance/final-motion/live.json)|
|短期Profile|確認済み・Glare修正前|固定`t=6`、Camera変更0、120frameのうちsequence≥20の101件。GPU中央値`24.131104ms`、Draw中央値`27.3276ms`。reflection`6.820864ms`、water signal`3.054592ms`、Lens`0.755712ms`。これらは同じ区間の各中央値であり、Pass中央値の和を全GPUへ一致させない。安定60未達。[原本](../artifacts/shallow-water-appearance/final-profile/live.json)|
|完全owned保存|未完了|初期候補が`DEV_PIPELINE_EXPANDED_SIZE`（展開8MiB）で失敗。上限を緩和せず、公開失敗旧版保持の既存契約を継承する。今回実測したのは候補applied=false、rejected producer837／837・live0・allocation0、ALC残存0の正常回収で、failed edit Reloadによる旧版との比較は未実行。[原本](../artifacts/shallow-water-appearance/complete-static-v7/live.json)|

CPU診断のNative2式は開き括弧16／11個で上限64内。CPUの微分対応とGPUのfinite検査が成立しても、集光の物理保存や動画の同品質を認証するものではない。移動runは短期の時間更新と回収の確認であり、長期60FPSの証明ではない。

## Glare修正後の最終代表GPU結果

上記の測定後、太陽付近に重複像を作るGlareの±12／28pxの4tapを削除した。[glare-fixed-beach原本](../artifacts/shallow-water-appearance/glare-fixed-beach/live.json)の固定`t=6`・8frameがpassedし、円形Sunを確認。修正後の`glare-fixed-shallows`も移動120frame／Profile／40frame周期Captureで正常終了した。旧固定Camera測定とは条件が異なるため、性能差を同条件A/Bの改善量として扱わない。

修正後ShallowsのSource SHA-256は`d67aac3aa48ab7ceadadf95f50f3d08cd8492b6e80e77c82249e00d0c99055e5`。Product／Air／Shadow／Cloudの選択は上記と共通。[最終条件](../artifacts/shallow-water-appearance/glare-fixed-shallows/run-conditions.json)、[実行原本](../artifacts/shallow-water-appearance/glare-fixed-shallows/live.json)、[集計原本](../artifacts/shallow-water-appearance/completion.json)を参照する。集計方法は既存原本を読む[summarize.py](../artifacts/shallow-water-appearance/summarize.py)で、sequence≥20の101件に対しp95はnearest-rankを使う。

|項目|修正後の結果|
|---|---|
|Source／候補受理|候補GPU検査passed、24Pass／4History。[最終Source inspection](../artifacts/shallow-water-appearance/source-inspection-final.json)はcompileSucceeded／candidateDisposedともtrue、passed。Source hashは最終GPU原本と一致。制作Source・manifest・専用進捗の末尾空白／競合markerは0|
|移動とHistory|Timeを`1/60s`ずつ進め120frame、Camera119変更。4Historyとも世代1・frame121を維持。実1920×1080 producer→1440×810共有Present120件|
|代表画面|Shallowsの40／80／120frame Captureを保存。[最終画面](../artifacts/shallow-water-appearance/glare-fixed-shallows/consumer/aureole-120.png)。太陽重複像は別のBeach固定画面で円形Sunを確認|
|GPU／Draw短期Profile|sequence≥20の101件。GPU中央値`23.885632ms`／p95 `24.878624ms`／最大`26.043392ms`。Draw中央値`27.382ms`／p95 `31.6104ms`／最大`34.4985ms`|
|主要Pass GPU中央値|reflection `6.727680ms`、water signal `3.019776ms`、Lens `0.608256ms`。Passの個別中央値を全GPUへ合算しない|
|通常転送／回収／native peak|Present counterのimageReadback／cpuImageTransferとも0。producer804／804、consumer25／25、export handle9／9・consumer NT9／9、live／allocation0、ALC残存0。producer peak `840,635,296bytes`、consumer peak `34,836,480bytes`|
|完全owned保存|展開8MiBの失敗は未解決。上限を維持し、完全保存／cold owned再開の受入を代表描画passedへ含めない|

CPU診断後に変更したSourceは`GlareRecipe.cs`の4tap削除と`Module.cs`の対応metadataの2ファイルで、波のheight／slope／Hessianの計算はexactに同じ。[completionのCPU差分記録](../artifacts/shallow-water-appearance/completion.json)へ出所を残し、CPU診断を最終Source全体の再compile済み確認として扱わない。

代表GPU・共有表示・短期の動きは確認済みだが、上記GPU／Draw時間は安定60FPSの受入を満たしていない。4工程の制作実装と代表検査はここで一区切りとし、別のエンジン機能には着手しない。

次の性能・保存工程では、反射／water signal／water colourで繰り返す8細波評価の費用共有（現reflection約6.73ms／signal約3.02ms）と、完全owned payloadの重複削減を一般公開契約の上で検討する。単純なProfile変更や上限緩和で受入済みとはしない。品質はforward屈折光線格子からterrain／stoneへの受光、offscreen fallback／画面下端境界、素材／Glare PSFの順に扱う。光束保存・diffraction、NativeAOT／SDK／他Targetと長期性能は後続とする。
