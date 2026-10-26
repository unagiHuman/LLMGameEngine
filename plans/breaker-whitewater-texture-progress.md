**最新状況：v3を水面の白波の保存点としてassetsへ採用。assets直接読込のLive Compile・Breaker66Present・正常回収を確認。rollerは採用せず停止。暗い丸い孔の反復、Sceneの白さ不足、立体感・時間品質は未受理。末尾の「v3 保存点」を参照。v1〜v3の実装時点の記録は履歴として保持する。**

# 砕波の頭の白波：経路特定・試作と上限による停止

2026-10-25。[作業指示書](breaker-whitewater-texture-workorder.md)を実行し、**参照を整理した候補も合成グラフ上限で拒否されたため、指示書の停止条件を適用した**。新版の本番撮影・画質比較・assets反映は未実施。実装試作を画質改善・正式受理として扱わない。git commit／branch操作・push・エンジン変更／Buildは行っていない。

基準は[水際tex6の保存点](tidal-foam-texture-lighting-progress.md#v7保存点を-tex6-へ差し替え)。assets全32入力をtex6-v4と照合して[変更なしcandidate-brk0](../artifacts/breaker-whitewater-texture-20261025/candidate-brk0/receipt.json)へ凍結した。集約SHAは`fc95538712c680293fa523a049b55f2afaf615bac56b1492b01d9d2d03e0e492`。既存の26製品を同SHAで再利用し、EngineBuild0／componentBuild0。

## 実装前に特定した経路

[実装前の診断](../artifacts/breaker-whitewater-texture-20261025/diagnosis-before-implementation.md)。指示書の背景には、現在の統合シーンに当てはまらない点があった。

| 対象 | 現在の実際の経路 | 確認結果 |
| --- | --- | --- |
| 旧砕波Mesh | Scene.csのIntegratedShoreFoam分岐でActiveBreakerFoam=false | BreakerFoamGeometryの閉じたshellは表示されない。再有効化していない |
| 水面の泡coverage | Pipeline.csのWaterSurfaceAppearance→FoamCoverageWithVisibility→FoamAppearance | 統合時は冒頭で0を返す。crestの光学泡も現在はない |
| 泡の照明 | FoamRadiance→Sun／6軸Sky・cavity・旧局所起伏 | coverage0のため現在の波頭の白さには寄与しない |
| 現在の明るい波面 | WaterScatteringRadiance／CrestTransmissionRadianceと既存の反射・屈折 | 泡の専用照明ではなく水の経路。今回保持した |
| 旧泡模様 | ShoreFoamPattern.AeratedBodyCoverage／ActiveFoamRadianceRelief | 統合時の波頭には表示されない。旧coastsun-v2の102に見える灰色のマーブル模様を現状の再現不具合と断定しない |
| 波形・lip | CoastalRecipe.csのSurfPacketRecipe／ContinuousCrestRecipe.Foldと既存relief | Geometry、packetの動き、lobe・高さを変更していない |

変更なしのBreaker／Sceneを各375frame撮影した。比較時刻は40（発達中）／65（巻き込み最大付近）／90（崩壊中）／120（消退）／180（次周期前）に固定した。基準には白い波頭がないため、白く崩れる5時刻を選ぶことはできない。消退後の時刻も除外しない。

基準Breaker全景5時刻と40の原寸、Scene40、旧coastsun-v2の102、既存NOAA写真と新規自由利用写真を閲覧した。現在の波頭は青緑の透明な滑らかな壁で、前方のtex6洗い波と別物である。旧画像の白い筒は確認できるが、現在の基準にはない。実写には、不揃いなlip、下へ落ちる細い筋・小孔、厚い塊、飛沫と透けた水がある。現在はその立体量と飛沫が不足する。

新規実写は[Wave breaking at beach／Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Wave_breaking_at_beach.jpg)。Public Domain Imagesによるpublic domainの権利表示を確認し、[原本](../artifacts/breaker-whitewater-texture-20261025/reference-breaking-wave.jpg)を保存した。既存の`artifacts/shoreline-quality-20261012/reference-noaa-seafoam.jpg`も使用した。Camera・照明・露出・スケールは一致せず、実写の色を測光の合格値にはしない。

## 試作した式とファイル

変更はartifact内の候補だけ。assetsへは反映していない。[最終試行差分](../artifacts/breaker-whitewater-texture-20261025/source-diff-final-attempt.patch)。

| ファイル | 試作内容 |
| --- | --- |
| Pipeline.cs | 統合時の泡coverage0をIntegratedBreakerCoverageへ接続。統合時のFoamRadianceを専用拡散照明へ接続。既存の水の光学式は保持 |
| ShoreFoamIntegrationMaterial.cs | 所有FoamTextureを波頭でも参照するgetterだけ追加。洗い波の材質式・Binding・Texture焼成は保持 |

可視三角形の既存surface-uvからRESTを復元し、同じphaseでSurfPacketRecipe.SampleとFreshAerationSupportを評価する。後者は既存crest帯・巻き込みの時間窓・崩壊の残存率を含む。新しい泡の年齢StateやHistoryは追加していない。REST Xと前線相対qで座標を作り、R／Bの二帯域を0.60×1.20m、0.17×0.38mで読む。Aは密度のばらつきに使う。Computeには画素微分がないため、距離・法線・視線・texelによる保守的な明示mipを使った。

```text
density = saturate((1 − exp(−5 × support))
          × (.70 + .29 × smoothstep(−.40, .10, q))
          × (1 − .30 × smoothstep(3.0, 4.8, phase))
          × (.96 + .08 × (A − .5)))
target = 1 − sqrt(1 − density)
bandAlpha = smoothstep(1−target−.025, 1−target+.025, rank)
          × (.15 + .85 × smoothstep(0, .20, rank−(1−target)))
coverage = 1 − (1−R帯alpha) × (1−B帯alpha)
```

未解像の帯域は厚みalphaの解析平均へ移す。lip側を密に、後方・消退時を疎にし、流下方向へ伸ばした帯域と孔を作る意図である。筋・網への変化やmipの時間品質は、実画像がないため未確認。

泡の照明は無彩色のSun＋既存6軸Sky、wrap、coverage依存のAOのみ。鏡面環境反射・Emissionを追加しない。洗い波の式を変えず、その係数に合わせた別のCompute用式を試作した。

```text
wrap = saturate((dot(normalize(N), normalize(L)) + .45) / 1.45)
AO = .90 + .10 × sqrt(saturate(coverage))
radiance = .97 × [luminance(Sun) × 4.5 × wrap × Shadow / π
                  + luminance(SkyIrradianceOverPi(N))] × AO
```

これは多重散乱の厳密解ではない。RGB220〜235／彩度≤.035の達成は測定できていない。

## 実行結果と停止条件

GPU実行は全て逐次。基準は`-Frames 375 -CaptureEvery 1 -AnimationStep .04 -NoFreeCamera -Profile`、実1920×1080。中間候補は各125frameを要求したが、両方とも初期化で拒否され0frame。中間runは2回、実際の中間撮影は0回。本番は開始していない。

| run | 実frame／Present | Live Compile | 警告／エラー | 結果 |
| --- | ---: | ---: | --- | --- |
| breaker-brk0 | 375／375 | 4.466秒 | 0／0 | 基準、正常終了・回収 |
| scene-brk0 | 375／375 | 2.973秒 | 0／0 | 基準、正常終了・回収 |
| breaker-brk1-preview | 0／0 | 3.377秒 | 0／0 | 合成グラフ129資源／上限128で拒否 |
| breaker-brk2-preview | 0／0 | 2.241秒 | 0／0 | 参照整理後も129資源／上限128で拒否 |

最初の候補は`GRAPH_BOUNDS`、`resourceCount=129, resourceLimit=128, passCount=57, passLimit=64`。作者側の29Passとは、Deferred等を統合した57Passを区別する。

次に波頭coverageの追加地形参照を除き、Signalの既存水面可視性と持ち上がった高さのgate（.08〜.22m）を使うよう式を整理した。[参照整理差分](../artifacts/breaker-whitewater-texture-20261025/resource-correction.patch)。この高さgateは外観上の制限であり、厳密な接触判定ではない。しかし合成資源数は129のままで、地形参照を除いても全体の資源を減らせなかった。最初に重複Texture登録の可能性も調べたが、単にBinding名を揃えれば解決するという根拠は得ていない。

既存実装ではCompute側の所有Texture参照は`sample-texture-<content SHA>`としてグラフへ入る。Material側の入力集約との自動共有を作者の式から指定できることは確認できなかった。これは全ての別方式が不可能という証明ではなく、今回の2候補が許容枠へ収まらなかったという結果である。

指示書の「上限に当たった場合は式を整理する。それでも無理なら停止して報告する」を適用し、上限を引き上げたり、エンジン・26製品・Pass／History・洗い波を変更して継続していない。[停止記録と失敗原本](../artifacts/breaker-whitewater-texture-20261025/stopped-result.json)。

基準の正常2runはfailure／cleanupFailureなし、5History各376、29作者Pass。producer各947／947、consumer各25／25、live／allocation0、共有handle9／9、consumer終了を確認した。Native32／nodes4096／resources8、最大shader967,616bytes＜1MiBを確認した。[正常run集約](../artifacts/breaker-whitewater-texture-20261025/run-summary.json)。

拒否2runはLive Compile成功・警告0／エラー0、cleanupFailureなし、discovery76／76・live／allocation0、未回収candidate一覧は空、retired contextのlive0。最大Cook済みshaderは各967,616bytes。ただし成功したproducerのteardown記録はなく、これを本番GPU全資源回収の成功とは数えない。撮影前の失敗原本を上書きしていない。

基準のGPU stageは先頭30を除く345標本で、Breaker中央値38.908／p95 54.385ms、Scene38.659／55.236ms。PNG連続撮影を伴う区間であり、全frame時間・性能比・安定60FPSの認証ではない。全旧suite・他Runtimeは実行していない。

## 比較画像・数値と判定

[画像の索引](../artifacts/breaker-whitewater-texture-20261025/compare/README.md)に5時刻の基準全景とnative等倍cropを保存した。`baseline-views-65.png`等は**基準Breaker｜基準Scene**であり、基準｜新版ではない。新版は0frameのため要求された二列比較・実写｜新版の画像は作れない。存在しない新版画像を生成・代用していない。

![変更なしのBreakerとScene・65frame](../artifacts/breaker-whitewater-texture-20261025/compare/baseline-views-65.png)

[基準画素計測](../artifacts/breaker-whitewater-texture-20261025/baseline-image-metrics.json)。黒は1920×1080全画素の全RGB≤1、clipは固定波頭ROIでいずれかの成分≥254。ROIはBreaker(0,420)〜(1920,750)、Scene(250,490)〜(1500,720)。

| frame | 基準黒画素：Breaker／Scene | 基準ROI clip：Breaker／Scene |
| ---: | --- | --- |
| 40 | 0／0 | 1729／312 |
| 65 | 0／0 | 1483／134 |
| 90 | 0／0 | 97／74 |
| 120 | 0／0 | 2232／102 |
| 180 | 0／0 | 81／259 |

基準ROIのclipには水面の太陽反射が含まれ、泡の白飛びではない。基準には波頭の光学泡がなく、新版には画像がないため、**波頭の芯RGB・彩度、新版の黒画素・白飛びは未測定**。水や反射の明るい画素を泡芯へ読み替えない。

| 判定対象 | 判定 | 理由 |
| --- | --- | --- |
| 白さ | 未評価 | 新版が描画されていない |
| 模様の自然さ・規則的な縞 | 未評価 | 現在の基準に旧泡模様はなく、新しいTextureの実画像もない |
| 縁・内部の濃淡 | 未評価 | 半透明の式は試作したが実画素で未確認 |
| 遠目の見え方 | 未評価 | 新版Scene本番を開始していない |

画像が存在しないため「改善／変化なし／悪化」のいずれかを推測で割り当てない。画質・写実・連続時間品質・全frame60FPSは未受理／未認証。

## 保持と次の候補

[assets保持照合](../artifacts/breaker-whitewater-texture-20261025/assets-preserved.json)で全32入力は開始時のtex6-v4と同byte、26製品も同SHA。失敗候補はartifact内だけに保存した。旧runは変更せず、今回の基準750PNGも保持した。git commit／branch操作・pushは実行していない。

次は実装前に、既存の泡描画層で同じ水面を重ねる案、またはMaterial／Compute間の共通Texture所有・参照を公開する案について、合成資源数とPass／Historyを先に設計する。今回これらを実装・検証しておらず、エンジン改修が必要なら別工程として扱う。容量上限の緩和を既定案にしない。

波頭の立体的なroller、飛沫、着水の泡、表面座標の伸び・反復、半透明縁、mipと時間品質、実写に近い厚みは残務。洗い波tex6の滑らかな外形／角片・遠景前縁の小さい退行もそのまま引き継ぐ。

## v2 工程

2026-10-25。[v2指示書](breaker-whitewater-texture-workorder-v2.md)を実行した。安全に外せる既存資源は特定できず、**削除0・追加資源0のShader内2段Worley**を採用した。Breaker・Scene各375frame、近景166の保持確認、非統合Compile、比較・計測を終えた。assetsのPipeline.csだけを検証済み候補と同byteで作業版へ更新した。**芯の明度と模様の自然さは未達で、画質は未受理**。git commit／branch操作／push、エンジン変更・Buildは行っていない。

### 資源の棚卸しと方式の選択

[棚卸しの索引](../artifacts/breaker-whitewater-texture-20261025/inventory-v2/README.md)、[brk0の69論理接続](../artifacts/breaker-whitewater-texture-20261025/inventory-v2/brk0-resources.md)、[brk2の70論理接続](../artifacts/breaker-whitewater-texture-20261025/inventory-v2/brk2-resources.md)を保存した。既存Inspect／宣言から取得できる名前・種類・所有者・読み書きを列挙した。さらに実GPU profileに出る[基準94 Buffer](../artifacts/breaker-whitewater-texture-20261025/inventory-v2/brk0-gpu-buffers.md)と[新版94 Buffer](../artifacts/breaker-whitewater-texture-20261025/inventory-v2/v2-gpu-buffers.md)を採取した。

論理接続数／実Buffer数を合成Graphの資源数に読み替えない。拒否されたbrk2の完全なBackend私有資源一覧は既存出力に保存されず、未取得である。Materialの論理sample名がComputeと同じSHAでも、自動共有されたGPU資源とは断定しない。基準の全33 Shader IRは、読み取り診断と保存済み本番Inspectで一致した。

| 候補 | 統合時のSource上の根拠 | 結論 |
| --- | --- | --- |
| landing／breaker-detach／Footprint | Scene.cs:190でActiveBreakerFoam=false。PipelineのHistory／breakerFoam／Footprint生成はその実体がある場合だけ | 既にGraphへ登録されない。追加で外せる枠なし |
| 旧光学ShoreFoamPattern | FoamAppearanceの統合分岐から旧光学経路へ入らない | 旧光学の不使用は確認できる |
| 同じ旧泡Textureの形状用途 | CoastalRecipe.csのApplyCohortRelief→geometryOnly ShoreFoamPattern→RearGeometryが水面reliefを作る | 外すと波形が変わるため保持 |
| 旧ActiveFoamRadianceRelief | 旧FoamRadianceの整数式。今回の統合用照明では呼ばない | 削除できる所有Textureではない |
| current contact／coast／History | 洗い波、砂のWetness・集光、Air、Geometry、Motion／Temporal、History保存が読む | coverage 0でもScene全体への寄与は0ではない |
| shore-lab頂点6本 | sample一覧にはなくてもPremultiplied Rasterが読む | 読み手なしと誤判定せず保持 |
| tidal-caustics-density／temporal-surface | 材質FieldとHistory保存の読み手がある | 同上 |
| 未配置Material／同内容Texture | 配置済み岩と共通Program・Backend集約を使用。削除で合成枠が減る証拠なし | 見た目と所有を変更しない |

| 段階 | 合成資源 | 合成Pass | 根拠 |
| --- | ---: | ---: | --- |
| 前工程brk2・棚卸し前 | 129／128 | 57／64 | 既存の拒否診断の実数 |
| 棚卸し後のbrk2 | 129／128 | 57／64 | 既存資源の削除0なので変化なし |
| 基準brk0 | 128／128 | 57／64 | brk2との差分が追加Compute泡Texture 1件であることから導出 |
| 新版brk12-v2 | 128／128 | 57／64 | brk2の追加Compute泡Textureを採らず、既存attachmentとuniform枠を使用するため導出。初期化時の合成上限gateを通過 |

合成128／57の数値は、拒否診断とSource差分による導出であり、取得できていない完全なBackend一覧を実測したとは扱わない。作者29Pass／5Historyは実runで確認した。[94 Bufferの同名照合](../artifacts/breaker-whitewater-texture-20261025/inventory-v2/gpu-buffer-comparison.json)では、水面Signalのuniform容量だけ412→480byte。他の既存上限を緩めていない。

### 変更した式とファイル

[最終候補](../artifacts/breaker-whitewater-texture-20261025/candidate-brk12-v2/receipt.json)／[基準との差分](../artifacts/breaker-whitewater-texture-20261025/source-diff-v2.patch)／[assets反映照合](../artifacts/breaker-whitewater-texture-20261025/assets-result-v2.json)。32入力中の差分はPipeline.csだけ。残る31入力、洗い波Material／Authoring、26製品は同byte。エンジンBuild0／componentBuild0。

統合時のFoamAppearanceをIntegratedBreakerCoverageへ、FoamRadianceをIntegratedBreakerRadianceへ分岐した。非統合の式と登録条件は保持した。可視三角形のsurface-uvからRESTを復元し、同じphaseのFreshAerationSupportを使う。新しいState／Historyや形状変更はない。

```text
chart = (REST.x − .11 × phase, crest相対q)
broad = Worley(chart × (17/.60, 17/1.20), 整数seed719)
fine  = Worley(chart × (37/.17, 37/.38) + offset, 整数seed1907)
```

各帯域は9近傍。整数xor／乗算／shiftと24bitの数値受け渡しでhashを構成し、滑らかに補間した整数hash noiseをdomain warpへ使った。セルjitterは95%。2帯域に抑え、3段目は追加していない。Worleyの距離を`rank = saturate(1 − exp(−3.6 × distance²))`で単調変換する。これはTexture版の厳密なヒストグラムrank化ではなく、費用を抑えた近似である。

brk2の支持・密度・閾値・薄い縁を継承し、最終coverageは`broadAlpha × (.92 + .08 × fineAlpha)`。未解像の細帯域が大きな孔を灰色で埋めないよう、細帯域は既存の泡内の厚み変化に限定した。基準から白面を増やしたことと、模様が自然になったことは区別する。

距離・視線・法線・texelから保守的な明示LODを計算し、1.5〜4の範囲で解析平均へ移す。LOD≥4では各帯域のWorleyを実条件scopeで評価しない。平均coverageへの連続移行を式で確保したが、全375frameにわたるsubpixelちらつきの不在を認証したわけではない。

泡専用の拡散法線を`normalize(N + 1.45 × up)`とし、無彩色のSun＋既存6軸Sky・wrap・coverage依存AOで照明した。鏡面環境反射とEmissionは泡照明へ加えていない。水の法線・反射・屈折、海・砂・空・Air・露出の式は変更していない。泡を水へ合成する結果として、泡のある画素だけ水の見え方は変わる。

| 水面Shader | 基準nodes／Native／資源 | 新版nodes／Native／資源 | SPIR-V基準→新版 |
| --- | --- | --- | ---: |
| Signal | 283／15／3 | 1310／25／4 | 84,240→292,288byte |
| Color | 1786／32／8 | 1557／32／8 | 851,008→846,160byte |

Nativeは宣言関数数であり、呼び出し回数とは異なる。全ShaderをNative32／nodes4096／resources8以下と照合した。全体の最大SPIR-Vは両版とも967,616byte＜1MiB。[費用とサイズ](../artifacts/breaker-whitewater-texture-20261025/shader-size-v2.json)。追加Textureを使わず収めた代わりに、Signalの命令・nodes・SPIR-Vが増えた。

### 実行・回収・保持確認

GPUは全て逐次。中間の実撮影はbrk10／11／12の3回だけ、65と90付近（最終91）を確認した。最初の大孔・暗面、次の灰色の幕を順に修正した。それ以前の7試行はC#の型制約5回、Nativeの許可構文／式上限2回で、全て0frame。[失敗原本の集約](../artifacts/breaker-whitewater-texture-20261025/failed-attempts-v2.json)を保持し、撮影成功や画質確認に数えていない。

本番はBreaker・Scene各1回、`-Frames 375 -CaptureEvery 1 -AnimationStep .04 -NoFreeCamera -Profile`、実1920×1080。比較時刻40／65／90／120／180は前工程のまま。

| run | frame／Present | Live Compile | 警告／エラー | 結果 |
| --- | ---: | ---: | --- | --- |
| breaker-brk10-v2-preview | 91 | 2.723秒 | 0／0 | 正常終了・全回収 |
| breaker-brk11-v2-preview | 91 | 2.382秒 | 0／0 | 正常終了・全回収 |
| breaker-brk12-v2-preview | 91 | 6.641秒 | 0／0 | 正常終了・全回収 |
| breaker-brk12-v2-final | 375 | 2.988秒 | 0／0 | 正常終了・全回収 |
| scene-brk12-v2-final | 375 | 3.207秒 | 0／0 | 正常終了・全回収 |
| close-brk12-v2-check | 167 | 3.887秒 | 0／0 | 正常終了・全回収 |

全6撮影runはfailure／cleanupFailureなし、producer／consumerのCreated=Destroyed、live／allocation0、共有handle9／9・consumer終了を確認した。本番2runは各producer947／947・consumer25／25、5History各376。[run集約](../artifacts/breaker-whitewater-texture-20261025/run-summary-v2.json)。非統合は`TIDAL_SHORE_FOAM_INTEGRATION=0`で**1回だけ**Compileし、3.072秒・警告0／エラー0。宣言と水面Signal式生成も成功し、非統合のGPU描画は行っていない。

[洗い波・近景166比較](../artifacts/breaker-whitewater-texture-20261025/compare-v2/near-166-two.png)はPNG SHA `58b982390c24d4e621d4882844f9c133fb1d77f00b741f17639132a60653a27f`まで一致。全画面の差分画素0／最大成分差0。特定ROIだけの保持判定ではない。

本番のGPU stageは先頭30を除く各345標本で、Breaker中央値38.419／p95 65.625ms、Scene35.356／52.661ms。PNG連続撮影を伴う区間であり、全frame時間・同clock性能比・安定60FPSとは扱わない。今回の主要経路以外のRuntime／旧suiteは実行していない。

### 比較画像・数値・判定

[比較の索引](../artifacts/breaker-whitewater-texture-20261025/compare-v2/README.md)へ、全5時刻の基準brk0｜新版を二列で保存した。Breaker全景、波頭のnative等倍crop、Scene全景、[実写との比較](../artifacts/breaker-whitewater-texture-20261025/compare-v2/reference-and-final.png)がある。色補正・生成補完は行っていない。実写は前工程で保存した写真を再利用し、撮影条件差を維持した。

![基準とv2・65frame](../artifacts/breaker-whitewater-texture-20261025/compare-v2/breaker-65-two.png)

[画素計測](../artifacts/breaker-whitewater-texture-20261025/image-metrics-v2.json)。芯は固定波頭ROIで新版が線形輝度+.05かつ最大成分差>12を与えた画素の、明るい上位25%を同一maskとして測った代理値。半透明・未解像の影響を含む表示PNGであり、厳密な泡alpha／HDR測光ではない。目標値を得るためにmaskを選び直していない。

| frame | Breaker芯RGB／彩度 | Scene芯RGB／彩度 |
| ---: | --- | --- |
| 40 | (196.93,198.83,199.90)／0.01560 | (173.12,177.13,181.00)／0.04501 |
| 65 | (196.65,197.17,197.73)／0.00567 | (183.49,184.78,186.40)／0.01604 |
| 90 | (200.98,201.41,201.78)／0.00407 | (182.44,185.13,188.44)／0.03203 |
| 120 | なし | なし |
| 180 | なし | なし |

**芯RGB220〜235は未達。Scene40は彩度≤.035も未達**。120／180は新しい泡が消え、芯を測らない。120にはTemporal等の微差がBreaker72／Scene5画素残るが明るい新泡の対象画素は0、180は両Viewとも全画面差分0。

全5時刻×両Viewの新版黒画素（全RGB≤1）は0。測定した芯のclip（いずれかの成分≥254）も0。固定波頭ROI全体のclipは次のとおりで、既存の太陽反射を含むため泡の白飛びと同一視しない。

| frame | Breaker ROI clip：基準→新版 | Scene ROI clip：基準→新版 |
| ---: | ---: | ---: |
| 40 | 1729→1728 | 312→312 |
| 65 | 1483→1483 | 134→134 |
| 90 | 97→96 | 74→74 |
| 120 | 2232→2232 | 102→102 |
| 180 | 81→81 | 259→259 |

| 対象 | 基準brk0との判定 | 画像で見た理由と限界 |
| --- | --- | --- |
| 白さ | 改善 | 青緑だけだった波頭に低彩度の白波が現れた。ただし芯の明度目標を満たさず、洗い波と同程度の白さとは認めない |
| 模様の自然さ | 悪化 | 新たに似た大きさの縦孔・カーテン状の筋が目立つ。中間候補の大孔・灰膜は弱まったが、brk0に対する自然さの改善とは判定しない |
| 縁 | 悪化 | 連続alphaによる透けは機能するが、新しい白い下端が針状に揃い、実写の細かな破断・飛沫と異なる |
| 崩れとの位置・時刻 | 改善 | 既存crest支持へ限定され、40〜90で現れ、120／180の滑らかな波面には新泡が残らない。ただし巻いた厚いlipそのものはない |
| 遠目 | 改善 | Scene全景で白波を識別できる。灰色寄りの細い帯と平板な壁の印象は残る |

実写には不規則な厚い塊、立体roller、飛沫と着水後の泡がある。今回の水面上の模様ではそれらを再現していない。**画質・写実・連続時間品質は未受理／未認証**。全frame60FPSも未認証。作業版への反映を品質受理と読み替えない。

次の残務は、明度不足を泡の厚み・照明・合成・距離filterへ分けて確認すること、縦孔・針先・反復を崩すこと、後方の網と前面の流下筋の差、立体roller／飛沫／着水泡、時間品質である。今回の撮影上限を越えて合格探しを続けていない。洗い波tex6の既存の遠景前縁等の残務もそのまま引き継ぐ。

## v3 工程

2026-10-25。[v3作業指示書](breaker-whitewater-texture-workorder-v3.md)を実行した。崩れたlipと前縁の二帯へ範囲を限定し、実水面XYZ上の2帯域3D Worleyへ変更した。泡の無彩色拡散照明と厚い芯の不透明度を上げた。中間撮影3回、本番Breaker／Scene各375frame、洗い波保持の近景166を確認した。追加資源0、EngineBuild0／componentBuild0。検証済み候補のPipeline.csだけを作業版へ反映し、git commit／branch操作／pushは実行していない。**範囲・縦筋・白さはv2から改善したが、白い細帯・丸い孔・平板さが残り、画質は未受理**。

### 範囲を決める信号と二帯

[最終候補の出所](../artifacts/breaker-whitewater-texture-20261025/candidate-brk4c-v3/receipt.json)／[v2からの全差分](../artifacts/breaker-whitewater-texture-20261025/source-diff-v3.patch)／[assets反映・保持照合](../artifacts/breaker-whitewater-texture-20261025/assets-result-v3.json)。変更は統合時にだけ呼ばれるIntegratedBreakerCoverage／Pattern／Radianceの三関数内。前後のコードは一致し、非統合分岐・波の形・水の光学・洗い波の材質を保持した。全33 Shader中31のIRもv2と一致する。

| 信号・Source | 実際の意味 | v3での使用 |
| --- | --- | --- |
| surface-uv→ContinuousCrestRecipe.RestFromRecord | 実際に見えている三角形のREST。折れたworld XZの逆解ではない | 同じRESTでpacketとqを取得 |
| SurfPacketRecipe.Sample.CrestCoordinate | 同じphaseの曲がった峰からの岸方向距離q（m） | lipのq約−.22〜.22m、前縁のq .40〜.76m |
| packet.CrestFoam | 有限幅・packet fade・q帯・沿岸lobe密度 | 基本支持として保持 |
| FreshAerationSupport | CrestFoam×巻き込み時間窓×(1−.85×collapse) | 崩れる前・消退後の厳密ゼロと、落ちたlipの弱化 |
| phase 1→2.6／3.3→4.8秒 | Foldと共通の立ち上がり・終了 | 白さだけを別時刻に発生させない |
| ContinuousBreakupRecipe.Collapse | 局所パッチと3.4→5.2秒の広域崩壊。形状の高さ／lipも使う | FreshAerationSupport内で利用。新しい崩壊stateを作らない |
| Foldのlean/lift・normal・packet Gradient | 波形・接線・法線 | 形状を変更せず、模様の測定とfootprintに使用。傾き／曲率だけでは発生させない |
| 既存water visibility／world height | 現在の水面可視性と持ち上がった高さ | 可視性と.08→.22mの高さgateを保持。高さは厳密な接触判定ではない |

```text
lip = smooth(-.22, -.10, q / (.60 + .40 × noise))
      × [1 − smooth(.08, .22, q / (.60 + .40 × noise))]
front = smooth(.40, .50, q) × [1 − smooth(.65, .76, q)]
        × smooth(2.55, 3.20, phase)
region = max(lip, front)
coverage = broadAlpha × (.92 + .08 × fineAlpha)
           × region × elevated × supportGate × visibility
```

帯外はregionが厳密に0になる。lipの幅は最大44cm、noiseで狭まり、実際の不透明な芯はさらに細い。前縁は崩壊後にだけ増し、既存CrestFoamのq .65終端と高さgateによりさらに狭まる。これは現行の形状信号へ合わせた作者の光学帯であり、実流体の衝突・着水検出ではない。谷・滑らかな中腹・背面へ一様な白を供給しない。

[91frameの帯外率](../artifacts/breaker-whitewater-texture-20261025/diagnostic-v3/region-metrics.json)は、同じ実GPU頂点をCPUで同じ三角形・Cameraへ投影してqへ分類した目安。brk0より線形輝度+.05かつ成分差>12の画素を数えた。v2→v3は**56.04%→3.25%**、境界を±.04m拡張した場合は38.95%→2.68%。v3は74,553対象画素中2,420が帯外判定。Post／Temporal／FXAAとCPU補間の差を含み、独立GPU alphaの漏れ測定とはしない。[白＝帯内・赤＝帯外の表示](../artifacts/breaker-whitewater-texture-20261025/diagnostic-v3/region-v3-91.png)。

### 縦縞の原因と3D網への修正

v2の座標はworld XZそのものではなく、`(REST.x−.11×phase, q)`だった。大帯域は横17/.60・縦17/1.20セル/mで、初めから縦のセルが2倍長い。その上、qは表面の弧長ではなく、折れた前面で実長へ引き伸ばされる。[実GPU頂点による伸び率](../artifacts/breaker-whitewater-texture-20261025/diagnostic-v3/stretch-final.json)を保存した。

| 91frame・REST x≈−3m | v2表面セル 横／縦 | 表面の縦／横 | 画面の縦／横 |
| --- | --- | ---: | ---: |
| q≈−.127（峰の裏側近傍） | .03606／.09994m | 2.771 | .0083（ほぼ接線方向で潰れる） |
| q≈.076（峰） | .03602／.03756m | 1.043 | .5001 |
| q≈.482（前面） | .03579／.13406m | 3.745 | 3.4696 |
| q≈.584（前面下部） | .03574／.12533m | 3.507 | 3.3539 |

表面と画面の伸びを混同しない。中間brk4の高さ投影は前面で改善したが、峰の一部で4.08／5.47倍に退化したため最終方式にしなかった。brk4bで3D化し、brk4cでrank・三線形warp・後方の疎な密度へ整理した。

```text
coordinate = (world.x − .11 × phase, world.y, world.z)
broad = 3D Worley(coordinate / .065m, seed719)
fine  = 3D Worley(coordinate / .020m + offset, seed1907)
rank ≈ 1 − exp(−(4π/3) × distance³)
density = saturate((1−exp(−10×support))
          × (.60+.22×smooth(−.16,.10,q)+.10×noise.x)
          × (1−.12×smooth(3.4,4.8,phase)) × (.96+.08×(noise.y−.5)))
```

各帯域27近傍、95% jitter、整数xor／乗算／shiftのhash。低周波の8格子三線形noiseを最大.40セルのwarpへ使う。XYZのセル寸法は各方向同一なので、2D投影の特異点を作らない。表面の任意接方向の基準セル長は6.5cm／2cm。ただしwarp後の孔形状や画面上の見かけが厳密に等方という認証ではない。rankは3D点過程の近似変換で、厳密なヒストグラム均一化ではない。後方は低い閾値密度から大きい孔へ崩れ、芯側は密な網となる。

閾値近傍±.025を半透明にし、内部の厚みalphaは.15→1の連続式。細帯域は主網のalphaを.92〜1の範囲で変え、小泡を加える。LOD1.5→4で厚み関数の解析平均へ戻し、LOD≥4では各27近傍を実条件scopeで評価しない。v2の256基準のfootprintが新しい手続きセルに過大だったため、実セル約18/mのfootprintへ直した。新しいState／Historyはない。XYZに固定した模様の泳ぎや全frameのsubpixel時間品質は未認証。

### 白さの分解と照明

[代表3画素の全診断値](../artifacts/breaker-whitewater-texture-20261025/diagnostic-v3/lighting-components.json)。最終候補91frameの明るい代表点で、実水面頂点をCPU補間し、同じhash・支持・閾値・LOD・alphaを再計算した。照明は同じCoastalDayの実Sun／6軸Sky、shadow=1。下地はbrk0 PNGをsRGB逆変換し、露出・contrast・saturation1のReinhardを逆変換したHDR推定。Air・Lens・Temporal・FXAA・量子化と法線補間の差を含むため、**GPU各項の直接readback／厳密なHDR収支ではない**。モデル値と実表示の残差を保持した。

| 代表画素 | alpha v2→v3 | LOD v2→v3 | v3 Sun寄与 | v3 Sky寄与 | 透けた下地RGBの推定 |
| --- | --- | --- | ---: | ---: | --- |
| (491, 533) | 0.1096→0.9993 | 3.161→0.000 | 7.3992 | 0.1827 | (0.000102, 0.000176, 0.000219) |
| (928, 530) | 0.2231→0.9993 | 3.092→0.000 | 7.4066 | 0.1808 | (0.000076, 0.000166, 0.000215) |
| (1434, 557) | 0.6051→0.7731 | 2.711→0.000 | 5.5372 | 0.1383 | (0.019791, 0.046952, 0.051329) |

これらは最高輝度付近の局所標本で、芯全体の平均値ではない。例えば(491,533)のモデル合成HDRは約7.582、PNG逆変換は約(6.774,6.774,7.307)で一致していない。この残差をゼロ扱いしない。v2の明度不足はSunだけでなく、LOD平均と薄いalphaで青緑の水が透けた寄与も大きいと推定した。

泡専用法線`normalize(N+1.45×up)`を保持し、Sun係数4.5→8、wrap `(N·L+.45)/1.45`→`(N·L+1)/2`、無彩色Sky係数1→2。albedo .97とAO `.90+.10×sqrt(alpha)`を保持した。これは泡の多重散乱を作者側で近似した拡散照明。Emissionと鏡面環境反射は加えず、水・海・砂・空・Air・露出を変更していない。

### 本番・保持・費用

中間実撮影はbrk4／brk4b／brk4cの計3回、各91frameで65／90付近を確認した。本番はそれぞれ1回、`-Frames 375 -CaptureEvery 1 -AnimationStep .04 -NoFreeCamera -Profile`、実1920×1080。近景は同じ作者clock・FreeCameraなし、167frameの166だけを保持確認に使った。GPUは全て逐次。[実行・回収の集約](../artifacts/breaker-whitewater-texture-20261025/run-summary-v3.json)。

| run | frame／Present | Live Compile | 警告／エラー |
| --- | ---: | ---: | --- |
| breaker-brk4-v3-preview | 91 | 3.004秒 | 0／0 |
| breaker-brk4b-v3-preview | 91 | 5.211秒 | 0／0 |
| breaker-brk4c-v3-preview | 91 | 3.322秒 | 0／0 |
| breaker-brk4c-v3-final | 375 | 3.696秒 | 0／0 |
| scene-brk4c-v3-final | 375 | 4.440秒 | 0／0 |
| close-brk4c-v3-check | 167 | 3.548秒 | 0／0 |

全6runはfailure／cleanupFailureなし。producer／consumerはCreated=Destroyed・live／allocation0、共有handle9／9・consumer終了を確認した。本番のproducerは各947／947、consumer25／25、5History各376。作者29Pass／5Historyを維持した。非統合構成の追加GPU／Compileは行わず、専用三関数外のSource一致で保持を確認した。

[洗い波の近景166](../artifacts/breaker-whitewater-texture-20261025/compare-v3/near-166-two.png)はtex6とPNG SHAまで一致し、全画面の差分画素0／最大成分差0。SHA `58b982390c24d4e621d4882844f9c133fb1d77f00b741f17639132a60653a27f`。残る31作者入力・26製品は開始時と同byte。水面Geometryを含む31 Shader IRも保持した。

合成128資源／57Passはv2の拒否診断・Source差分からの導出を継承し、追加・削除資源0で実初期化gateを通過した。完全Backend一覧の直接計測とはしない。実profileの94 Buffer名は一致し、容量差も0。上限の引き上げはない。[Shader費用](../artifacts/breaker-whitewater-texture-20261025/shader-size-v3.json)。

| 水面Shader | v2 nodes／Native／資源 | v3 nodes／Native／資源 | SPIR-V v2→v3 |
| --- | --- | --- | ---: |
| Signal | 1310/25/4 | 1953/26/4 | 292,288→503,008byte |
| Color | 1557/32/8 | 1557/32/8 | 846,160→846,148byte |

全ShaderはNative32／nodes4096／resources8以下、最大967,616byte＜1MiB。Nativeは定義数であり呼び出し数ではない。3D化でSignalの費用が増えた。
Breaker本番の先頭30を除く345標本はGPU stage中央値39.016／p95 58.968ms。
Scene本番の先頭30を除く345標本はGPU stage中央値39.077／p95 53.410ms。
PNG連続撮影を含む区間であり、全frame時間・同clock性能比・安定60FPSの認証ではない。他Runtime／全旧suiteは追加実行していない。

### 三列比較・画素値・判定

[比較の全索引](../artifacts/breaker-whitewater-texture-20261025/compare-v3/README.md)へ、brk0｜v2｜v3の固定5時刻のBreaker全景・波頭native等倍crop・Scene全景と[実写比較](../artifacts/breaker-whitewater-texture-20261025/compare-v3/reference-and-final.png)を保存した。全景の縮小以外は色処理を変更していない。実写は前工程のpublic domain写真を再利用し、Camera・照明・露出・スケールの差を保持した。

![brk0・v2・v3の65frame](../artifacts/breaker-whitewater-texture-20261025/compare-v3/breaker-65-three.png)

[画素計測](../artifacts/breaker-whitewater-texture-20261025/image-metrics-v3.json)。芯は従来と同じ固定波頭ROI・brk0より線形輝度+.05かつ最大成分差>12の対象から、v3の明るい上位25%を選ぶ代理値。三版に同一maskを適用した。v2の前節はv2自身のmaskなので、maskの違いを厳密な同画素速度／測光比にしない。

| frame | Breaker芯RGB／彩度 | Scene芯RGB／彩度 |
| ---: | --- | --- |
| 40 | (233.65, 233.95, 234.13)／0.00218 | (214.59, 216.66, 217.80)／0.01649 |
| 65 | (228.62, 229.01, 229.27)／0.00316 | (201.09, 203.71, 206.06)／0.02633 |
| 90 | (232.88, 233.01, 233.11)／0.00105 | (223.54, 224.21, 224.89)／0.00619 |
| 120 | なし | なし |
| 180 | なし | なし |

芯RGB220〜235・彩度≤.035の目安は、測定した両View40／65／90で一部未達（表の原数値を優先）。120／180は新しい白波の芯がなく測らない。局所の最高輝度が235以下という条件や全frameの合格ではない。

| frame | Breaker ROI clip：brk0／v2／v3 | Scene ROI clip：brk0／v2／v3 |
| ---: | --- | --- |
| 40 | 1729／1728／1728 | 312／312／311 |
| 65 | 1483／1483／1483 | 134／134／134 |
| 90 | 97／96／97 | 74／74／74 |
| 120 | 2232／2232／2232 | 102／102／102 |
| 180 | 81／81／81 | 259／259／259 |

全5時刻×両Viewのv3黒画素（全RGB≤1）は0、測定した芯のclip（いずれかの成分≥254）も0。ROI全体のclipは既存の太陽反射を含むため泡の白飛びと同一視しない。

| v3の課題 | v2との判定 | 実画像の観察と残務 |
| --- | --- | --- |
| 1：範囲 | 改善 | 滑らかな中腹は青緑で残り、lipと崩壊後の前縁へ分かれた。40〜90の形と時刻に追従し、120／180へ白を残さない。lipの白い細帯が長く続く箇所は人工的 |
| 2：縦縞・網 | 改善 | 一様な縦長の孔・針状の下端が弱まり、90前縁は丸い孔の網へ変わった。孔の大きさの偏り・斑点／穴あき帯・反復、峰がビーズ／白い管に見える箇所が残る。洗い波と完全に同じ自然さには未達 |
| 3：白さ | 改善・目標は一部未達 | Breaker40／65／90とScene90は目安内。Scene40／65は約215〜218／201〜206でRGB220に届かない。彩度は全6標本で目安内。遠景の細いlip・薄い前縁は弱く見える。投影面積と合成filterが疑われるが、Scene各項の寄与は未分解。実写の厚み・濡れた接触まで改善したとはしない |

実際に固定5時刻の両全景・native crop・実写比較を閲覧した。形状を変えない今回の範囲では、立体roller・巻いた厚い先端・飛沫・着水泡を再現していない。全375frameの連続視聴、短い中間距離Camera移動、模様の泳ぎ・subpixelちらつきの不存在は未確認。**画質・写実・連続時間品質・全frame60FPSは未受理／未認証**。確認枠を超えて追加の合格探しはしていない。

次は峰の均一な白管・丸い孔の反復を弱め、既存の折れと局所崩壊に合わせた不規則な厚い塊・roller／飛沫／着水泡と時間品質を扱う。水面上の手続き模様だけで立体形状の不足を解消したとは扱わない。洗い波tex6の遠景前縁等の既存残務も保持する。

## v3 保存点（2026-10-25）

[保存点指示書](breaker-whitewater-savepoint-workorder.md)に従い、水面の白波v3を採用した。`codex/tidal-foam-texture` のtex6保存点 `975f4d7` に対するassetsの変更は `tidal-cove/Pipeline.cs` だけ。全32入力を本番撮影Source `candidate-brk4c-v3/source` と照合し、全同SHAを確認した。Pipeline.csのSHA-256は `78e902fb4ee510db01f2ec11bd3766d28b42fba435c8f47a00134498a70ea7ec`。tex6基準 `candidate-brk0` に対して残る31入力は同byteで、Geometry／Authoring／Materialを含めroller候補の変更は採用していない。26製品を再利用し、エンジン変更・Build・engineへのマージ・SDK再公開は行っていない。

[今回の実行証拠](../artifacts/breaker-whitewater-savepoint-20261025/breaker-assets-check/live.json)と[条件](../artifacts/breaker-whitewater-savepoint-20261025/breaker-assets-check/conditions.json)。候補コピーではなく `assets/showcase/tidal-cove` を直接読込み、Windows CoreCLR・Breaker固定Camera・AnimationStep .04・FreeCameraなしで66frame／66Presentを1回確認した。producer1920×1080／共有Present1440×810。Live Compileは2,967.199msで成功、警告0／エラー0、failure／cleanupFailureなし。29作者Pass／5History（終端各67）を維持し、最大Shaderは967,616byte。producer947／947、consumer25／25・live／allocation0、共有handle9／9・outstandingSlots0・consumer終了を確認した。

[65frame実画像](../artifacts/breaker-whitewater-savepoint-20261025/breaker-assets-check/consumer/aureole-65.png)で峰の白波と手前の洗い波の泡を確認した。同PNGはv3本番65frameと同SHA `ea9d252228fff985e0506bcf04b56447c8e17ad5b41aa4fc1dbbc517db27bbc6`。この短い起動確認を全周期・全Camera・全frame60FPSの認証とはしない。暗い丸い孔の反復、Sceneでの白さ不足、立体感の欠如、飛沫／着水泡・時間品質は残務。保存点としての採用と画質の正式受理は区別する。

代表比較を原本の縦横50%へ縮小し、各1MB以下でリポジトリに保存した。列は左から基準brk0｜v2｜採用v3。縮小版はnative等倍の評価原本ではなく、原本は既存compare-v3に保持する。

![砕波90frameの比較・縮小版](images/breaker-whitewater/whitewater-v3-breaker-90.png)

![Scene90frameの比較・縮小版](images/breaker-whitewater/whitewater-v3-scene-90.png)

AGENTS.mdは先頭を洗い波tex6維持・砕波v3採用・roller停止の4行へ整理した。他工程に内容の削除・書換えはなく、一部行の改行コードだけの差をHEAD原本へ戻した。[roller停止の判断](breaker-roller-progress.md#停止の判断2026-10-25)と指示書・設計・進捗・代表画像を同じ追加1commitに保存する。無関係の作業指示書3fileは対象外、pushなし。

## 最新engineへの統合（2026-10-26）

作業指示書 `ocean-whitewater-devicebudget-workorder.md` に従い、rootの `codex/tidal-foam-texture` に取得時の origin/engine `6dba26b` を統合した。AGENTS.mdはengine側の構成を採り、洗い波tex6・砕波v3・roller停止の詳細を `plans/history/ocean.md` へ移した。Pipeline.csの衝突はCRLF/LF差で、engine側には共通祖先から意味上の変更がないため海の採用版を保持した。READMEのengine側の追記は保持した。統合を妨げた未追跡文書6件は `artifacts/ocean-whitewater-devicebudget-20261026/untracked-originals/` へ保全した。

最新SourceのLive閉包6projectをWindows CoreCLR／win-x64でlocked restore・Release Build（54.23秒、警告0／エラー0）。中間物・NuGet書込先を専用artifactsへ隔離し、共有packageはfallback読取りとした。最初のRIDなしrestoreはNU1004で失敗し、固定lockのwin-x64指定で解消した。Liveの `--inspect-source` による32入力のCPU Compile／初期化も成功（`compile-merged.json`）。この確認はGPUを起動しない。GPU解放ファイル待ちの間に実施した。

## v4 工程（DeviceBudget と泡テクスチャ）

2026-10-26。**CPU側の実装・Compile／Cook／Plan生成まで。GPU解放条件が未成立のため、基準の再撮影・新版の撮影・画質判定は未実施。v4の画質採用／保存点の確定ではない。** 旧採用版tex6＋砕波v3は `artifacts/ocean-whitewater-devicebudget-20261026/baseline/` に32入力を凍結してある。前節のmerge `feb672c` 後のSourceを比較基準とし、旧engineで撮影した画像を今回のbaselineへ代用しない。

### 実行の入口

追跡する入口を `eng/play-tidal-cove-foam.ps1` とした。標準Liveの `Engine.GraphicsShowcase.Live.dll` を直接使い、旧runのCoastSun／Continuous／CoastalDay／Spectral／Material／Reflection／Air Half／Lens Low設定を明示する。Close／Overview／Breaker／Sceneの固定Camera、Frames／CaptureEvery／AnimationStepを公開し、FreeCameraは明示した場合だけ有効。GPU起動前に `artifacts/engine-limits-phase2b-last-message.md` の存在を必須とし、存在しない場合の起動前拒否・出力未作成を実際に確認した（`gpu-guard.json`）。CompileOnlyはGPUを作成しない。

```powershell
$taskRun = 'artifacts/ocean-whitewater-devicebudget-20261026'
pwsh -NoProfile -File eng/play-tidal-cove-foam.ps1 -CompileOnly -Camera Breaker `
  -ProductDirectory "$taskRun/runtime" -OutputDirectory "$taskRun/compile-new.json"

# 以下はGPU解放報告の作成後にだけ実行する。
pwsh -NoProfile -File "$taskRun/capture-baseline.ps1"
pwsh -NoProfile -File eng/play-tidal-cove-foam.ps1 -Camera Breaker `
  -Frames 91 -CaptureEvery 1 -AnimationStep .04 -Profile `
  -ProductDirectory "$taskRun/runtime" -ShaderDirectory "$taskRun/fixed-shaders/a" `
  -OutputDirectory "$taskRun/preview-v4-1"
```

`capture-baseline.ps1` は凍結v3のBreaker／Scene／Closeを各375frameで逐次撮影する。比較対象はBreaker／Sceneのframe40／65／90／120／180、Closeの166／365。新版の中間撮影はまだ0回で、残り上限3回。中間画像で調整を終えた後、新版のBreaker／Sceneを各375frame、Closeを375frameで撮り、同じframeを比較する。native等倍cropと両全景の2列比較を作り、代表3〜4枚を各1MB以下で `plans/images/breaker-whitewater-v4/` へ保存する。この撮影・比較画像作成は未実施。

ビルドの再生成はrootで次のように行う（出力先は新規名を使う）。共有 `.tools`／`.cache` には書き込まない。固定工具と共有NuGet packageを読取り、書込み先は専用artifactsへ分離する。

```powershell
$taskRun = Join-Path (Get-Location) 'artifacts/ocean-whitewater-devicebudget-20261026'
$env:DOTNET_CLI_HOME = "$taskRun/dotnet-home"
$env:NUGET_PACKAGES = "$taskRun/packages"
& ./.tools/dotnet/dotnet.exe restore src/Engine.GraphicsShowcase.Live/Engine.GraphicsShowcase.Live.csproj `
  -r win-x64 --locked-mode --artifacts-path "$taskRun/build" `
  "-p:RestoreFallbackFolders=$(Join-Path (Get-Location) '.cache/nuget/packages')" `
  -p:NuGetAudit=false --disable-parallel -m:1
& ./.tools/dotnet/dotnet.exe build src/Engine.GraphicsShowcase.Live/Engine.GraphicsShowcase.Live.csproj `
  -r win-x64 -c Release --no-restore --artifacts-path "$taskRun/build" -o "$taskRun/runtime" -m:1
pwsh -NoProfile -File eng/build-pipeline-shaders.ps1 -OutputDirectory "$taskRun/fixed-shaders"
```

これは既存showcaseのSource／Live確認であり、新しい独立ゲームの生成やSDK参照の変更ではない。今回エンジン本体を改良しておらず、engineへの追加merge・SDK再公開・pushは行わない。

### 白波の候補変更

- 統合PipelineとCoastSun Live moduleにnative 4GiB／入力64MiBの `RenderBudgetPolicy` を明示。旧構成の数値StorageBudgetは256MiBのまま。
- Shader内の各27近傍3D Worleyを撤去し、洗い波の同じ所有Data Textureを共有するgetterだけを追加。Textureの生成・R／B／Aの内容・mipと洗い波材質の実装は保持した。
- v3の世界XYZ（Xのみphase×.11mを引く）を保持し、3面へ同じ世界尺度で投影。法線絶対値の4乗を正規化してblendする。大帯域.60m／小帯域.17m、低周波9.6mで、R／Bのrank済み多段WorleyとAを使用。3D Textureではなく三面投影であり、投影blendと遠景mipの画質は未確認。
- 孔を薄膜alpha約.173へ連続に残し、芯へ向かって厚くする。非解像時は密度による平均へ戻す。実際に孔の下の水が明るく透けるかは実画像で未確認。
- 泡だけの無彩色拡散項をSun8→12.5／Sky2→2.6とした。水・空・砂・露出・Emissionは変更しない。Scene芯RGB220〜235へ届くか、近景の白飛びが増えないかは未計測。
- v3のlip／前縁のq・phase・支持・高さ・可視性gateは保持。Geometry／History／洗い波の流送・厚み・年齢は変更しない。

### CPU確認と未実施範囲

[証拠フォルダ](../artifacts/ocean-whitewater-devicebudget-20261026/)。32入力のCompile成功後、公開 `RenderAuthoringComposer.InitializeDeclarations` で実際の宣言を組み立て、GPUなし／compiler起動0・27個のPass IDを確認した。これはDeferred等を含む合成BackendのPass総数ではない。初回に同じTexture名の二重登録を検出し、1ハンドルを両帯域へ渡す修正後に成功した。

`ShaderDevelopmentCooker` と `RenderAuthoringJob.Build` で凍結v3と新版をCPU Cook／Plan生成した。仮の能力宣言であって実device照会ではない。両版とも成功・authoring診断0、全33 Shader中31のIR hashが一致し、変化はwater-signal／water-colourだけ。洗い波のMaterialはgetter1行を除き全文一致（`wash-source-preservation.json`）。

| CPU確認 | v3 | v4候補 |
| --- | ---: | ---: |
| water-signalの作者nodes／Native定義／資源 | 1953／26／4 | 1243／21／5 |
| water-colourの作者nodes／Native定義／資源 | 1557／32／8 | 1557／32／8 |
| 1080pの既知論理payload | 954,818,896byte | 954,818,896byte |
| 既知byte枠 | 範囲内 | 範囲内 |

論理payloadはnative確保／全VRAMではなく、外部Material／Scene Texture等を除く公開Inspectの値。資源総数・合成Pass数・GPU stage時間・全回収・芯RGB／彩度・黒画素・白飛びはGPU未実行につき未計測。模様、孔の透け、白さ、範囲、遠目の改善／変化なし／悪化は全て**未判定**。既存代表画像は再閲覧したが、それを新版の評価と扱わない。

補助CPU harnessでは、最初のidentity不正、失敗processによる再Build先ロック、仮deviceのfeature宣言不足、Cube付きPlanを既定JSON writerへ渡したexport拒否を記録した。harnessを修正し、最終 `cook-v3.json.build.json`／`cook-v4-final.json.build.json` と論理予算Inspectが成功した。エンジンの検査を緩めて通してはいない。失敗原本を保持した。

未完了は指示書の工程3（基準の実GPU再撮影）と工程4の実GPU比較・必要な調整・代表画像・画素値／GPU時間・回収確認。連続時間品質、写実、立体roller／飛沫／着水泡、全frame60FPS、既存tex6の遠景前縁の残務も引き続き未受理／未認証。

### GPU再開・調整と比較（2026-10-27）

GPU解放報告を確認後、rootの `codex/tidal-foam-texture` に `origin/engine` 4395764をマージした。衝突はAGENTS.mdのみで、engine側の構成・新規記録を採り、海の現在地の1行を保持した。共有engine worktreeには書き込まず、共有 `.tools` と `.cache` は読取りに使用した。専用出力 `artifacts/ocean-whitewater-devicebudget-20261027/` でLive 6 projectをlocked restore・Windows CoreCLR win-x64 Release Build（警告0／エラー0）、固定Shaderを再生成した。以前のruntimeは使っていない。

`eng/play-tidal-cove-foam.ps1` を使用し、凍結v3と変更後のassetsを同じruntime・固定Shader・CoastalDay・1920×1080・固定Camera・animation step .04・履歴初期化条件で撮影。Breaker／Scene／Closeを各375 frame、各frameをPNG保存、Profile有効。v3の90 frameは既存縮小代表画像の波形・白波位置・構図と目視上ほぼ同等で、旧原本が消失しているため厳密な画素一致は未確認。最初のv4候補は90の前縁が一様な白帯になった。別コピーで目標密度を.72倍、薄膜下限と未解像平均を.05へ下げて91 frameの中間撮影1回を行い、網の再出現を確認してassetsへ反映し、最終3カメラを撮影した。最初の調整起動は隣接Source不足でGPU起動前にCompile失敗、原本を保持し、共通Sourceの複製後に再実行した。

再現は上記入口へ `-ProductDirectory artifacts/ocean-whitewater-devicebudget-20261027/runtime -ShaderDirectory artifacts/ocean-whitewater-devicebudget-20261027/fixed-shaders/a -Camera Breaker -Frames 375 -CaptureEvery 1 -AnimationStep .04 -Profile -OutputDirectory <新規出力先>` を渡す。基準はさらに `-SourceDirectory artifacts/ocean-whitewater-devicebudget-20261026/baseline/tidal-cove` を指定する。新規出力先を用い、同時にGPUを起動しない。

全5時刻の[Breaker全景・等倍crop・Scene全景の2列比較](../artifacts/ocean-whitewater-devicebudget-20261027/compare/)は左がv3、右が調整v4。Close166／365も同所に保存。代表4枚は縮小版、各1MB未満。

![Breaker 90](images/breaker-whitewater-v4/breaker-90.png)

![波頭 90](images/breaker-whitewater-v4/breaker-crop-90.png)

![Scene 90](images/breaker-whitewater-v4/scene-90.png)

![Close 166](images/breaker-whitewater-v4/close-166.png)

| 観察項目 | v3との判定 | 根拠・残務 |
| --- | --- | --- |
| 網・孔 | 改善 | 90の規則的な濃い丸孔が細かく不規則な網に変わる。ただし細孔が密で、下の均一な灰白色膜も目立つ。立体的な泡ではない |
| 孔の透け | 改善 | 90で孔は真っ黒ではなく、下地が灰青色に見える。ただし薄膜と下地の寄与を分離計測していない |
| 白さ | 改善、一部過剰 | Scene 40／65の明部が明るくなった一方、Breaker 65／90の明部代理値は235を超える。局所白さの範囲全体を認証したものではない |
| 範囲 | ほぼ変化なし | 40〜90は峰と前縁、中腹は青く残る。120／180では両版とも対象の白波が消える。ただし膜で前縁の見える面積は増加 |
| 遠目 | 悪化 | Scene 90で前縁が滑らかな白帯になり、40／65でも峰が連続した細い白線に見える。自然な不規則さが不足 |

固定した波頭付近の矩形で、RGB各成分180以上・成分差12以下・各成分254未満の画素の輝度上位25%を明部の代理として集計した。領域と画素選択は[集計JSON](../artifacts/ocean-whitewater-devicebudget-20261027/core-proxy-metrics.json)に記載。泡だけの分離maskではなく、両版で選択画素も異なるため従来のbrk0差分maskの芯値と直接比較できず、目標達成の証明ではない。120／180に対象の泡芯はない。

| frame | Breaker v3 → v4 RGB／彩度 | Scene v3 → v4 RGB／彩度 |
| ---: | --- | --- |
| 40 | 233.3,233.7,233.9／.003 → 228.1,228.8,229.1／.004 | 226.2,227.3,228.3／.009 → 232.4,233.0,233.6／.005 |
| 65 | 236.3,236.5,236.6／.001 → 238.0,238.2,238.3／.001 | 221.5,222.8,224.2／.013 → 226.3,227.2,228.3／.009 |
| 90 | 235.9,236.0,236.1／.001 → 239.4,239.6,239.7／.001 | 228.3,228.7,229.1／.004 → 227.5,227.9,228.5／.004 |

両View・全5時刻の全画面黒画素（全RGB≤1）は両版とも0。波頭の固定ROI内の成分≥254の画素は、Breaker 40／65／90／120／180でv3 1728／1483／97／2232／81、v4 1728／1483／96／2232／81、Sceneはv3 311／134／74／102／259、v4 312／134／74／102／259。太陽反射を含むので泡の白飛び数とは扱わない。上記狭い明部ROI内のclipはBreaker 90のv3で1、他は0。Close 166／365の基準・最終PNGは各々SHA-256一致し、洗い波に画像差はない。

実GPUはRTX 4070、全6本375 Present、failure／cleanupFailureなし。作者Passは両版29、History 5。producer profileの先頭frameのPass記録はv3 46／v4 58、メモリ記録は各94（これらは計測記録数でありGraph総資源数ではない）。CPU計画の既知論理payloadの項目は各99、実GPU Graph総資源数はこの記録から確定できていない。producer nativeピークはv3 1,000,513,872／v4 1,000,865,168 byte、作成／破棄はv3 947／947、v4 952／952、consumerは各25／25、全live／allocation 0、handle 9／9。先頭30を除く345 frameのGPU stage中央値／p95はBreaker v3 36.77／52.57ms、v4 36.48／52.91ms、Scene v3 35.88／55.84ms、v4 37.29／52.41ms。PNG連続保存・同一PCの目安で、厳密な速度比や全frame60FPSではない。

調整版は実行可能な候補として保存するが、遠景白帯・均一膜が残るため画質採用・写実・連続時間品質は未受理。次は被覆の空間変動と遠景filterを改善し、実写・短いCamera移動・時間的ちらつきを確認する。立体roller／飛沫／着水泡と全Target・60FPSも未認証。
