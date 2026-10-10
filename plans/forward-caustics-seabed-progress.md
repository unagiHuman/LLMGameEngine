# 浅瀬の前方投影caustics・屈折境界・素材

2026-10-09、描画制作10.75。ユーザー指定の順で、[海の品質ロードマップ](ocean-reference-quality-roadmap.md)の前方屈折ray格子→画面端fallback→水底素材を進める。公開標準C#のShader／Pass／Resourceで制作し、Tidal専用Backend分岐は追加しない。

## 実装

1. [汎用forward mapping／tent加算](../spec/forward-grid-caustics-v1.md)。`GridSplatAuthoring`でsource点の投影先と非負質量を記録し、bounded gatherでdestinationへ加算する。重なる光、空の領域、境界外への流出を扱う。`WaterForwardCausticsAuthoring.ProjectToHeightfield`が同波面Normal・SunからSnell rayを明示receiver heightfieldへ追跡する。R32または既存Material契約用のRetained RGBA32、CPU全source deposit oracle、一般ComputePairからの接続を公開する。
2. [同じ石の屈折fallback](../spec/seabed-refraction-boundary-v1.md)。53石の同じmesh／Worldから256²の静的上面・linear radianceをBakeし、512×256 Data atlasの半分へ格納する。残りへ同じ砂tileと共通terrainのexact float bytesを置き、従来fallbackSandと単独terrain Textureを置換する。同じSnell ray終点の高さと色を4回の有限補正で参照し、公開`RefractionDonorConfidence`から終点の画面端で既存donor confidenceを連続して減らす。Water Colorの8resourceと追加Pass／History0を維持する。
3. [水底素材](../spec/shallow-seabed-materials-v1.md)。53石／3mesh／9枚64²textureを維持し、7つの不規則な集積、埋まり、サイズ分布、砂紋・鉱物・vein／cavity、粗さを調整する。2尺度Albedoと緩やかなworld UV warpで繰り返しを減らし、CPU Bakeでも同じ素材参照を使う。

Tidalのcausticはworld16×16m／128²、深度0超〜1.5mのsource帯。同じCoast絶対clock、FFT height／slopeと8細波、同Sunを参照し、4 march／6 refinementで共通の海底上面へ投影する。最初は一定のflat1m投影をnominal offsetとして切り分け、残差8cell＝各軸1mを検査した。Beachでこの包絡を超えた履歴と、source帯の中心に相当するflat.75m候補の確認は下記へ分けて記録する。外れた投影をclampして受理しない。source footprint=.0625mを宣言し、格子で解像できない細波を濾過する。

現caustic mappingは減衰前のFFT height／slopeと共有細波からsource point／normalを作る。実水面Geometryのchoppy XZ変位、岸のtaper／runupを含む完全な変形と一致させる工程は未完了であり、「同FFTを参照する」を「描画水面と全source形状が一致する」へ拡張しない。

raw densityは非負質量の和であり、最終Materialのappearanceと区別する。Material側はdensity cap3.4、Strength.8、浅瀬・domain edge fade・Shadow／extinctionを明示する。正の差をSun diffuse相当Emissionへ、負の差をBaseColorへ移してSky UnitYで補償する限定近似である。点光源・specular・傾いた面のIBLにも影響し、部分Shadowでは完全な単一Sun成分交換ではない。連続面積の光束保存や物理的な全照明の完成としない。

公開`OceanFftSettings.ButterflyStagesPerPass`の0は旧1／2stage経路、1〜3は明示grouping。Tidal N64は3stageを選び、Spectrum＋2row＋2columnの5Computeとする。旧7Computeから空く2枠へmapping／densityを接続し、24Pass／4Historyと既存の32Native／4096node／256MiB数値容量・owned保存上限を維持する。seed／時間発展／正規化は変更しない。

## 確認

小GPU68確認、FFT／Catalog204確認passed。FFT N64のgroup0と3は、height／slopeとchoppyの両layout、t0／.37、各全4096texel／RGBAでbits一致し、独立double DFTにも一致する。旧default settings JSON／seed／時間発展IRは旧10.74 Productとexact一致。初回Catalog v74の全7Target出力は32,370bytes。原本は`artifacts/forward-caustics/`。Build、GPU、Source、Productを区別し、既存の全suiteは繰り返さない。

公開`WorldTerrainHeightAuthoring.BindAtlas`の独立確認は28項目passed。同Productの小GPUで旧単独Textureとatlas readerのHeight／Gradientがbits一致し、signed 3×3 terrainの64sampleは独立CPU oracleとの差0、旧Bind JSON、所有・型・exact bytes・配置拒否、通常画像転送0と回収を確認した。[原本](../artifacts/forward-caustics/atlas-focused-run/report.json)。Tidalでは同`WorldTerrainHeight.Save()`の32byte header後の97×97 knotを同atlasへexact bytesでコピーし、復元後に従来の三角形補間を行う。packed float bytesの補間や再量子化はしない。この97²のScene制作データと独立3×3 GPU確認の範囲を区別する。

初回統合はunique Graph resource 97個で既存96個上限に拒否された。terrainを同Data atlasへ共有した現構成は96個で、上限変更や独自Passの削除はしていない。後発の全7Target Catalogは32,380bytesで32KiB内だったが、これはconfidence helper追加前の履歴。helper追加後の最終Catalog v74は全7TargetでUTF8 32,366bytesを確認した。

公開donor confidenceの独立確認は59項目passed。default nullのCanonical JSON／generated Sourceは旧Product-v2とexact一致。confidence 0／1／.5、bad owner／範囲／overflow／inactive負値の拒否、失敗時の旧Revision／tensor／pixels保持、通常画像転送0、native1636／1636回収・live0／allocation0を確認した。原本は`artifacts/forward-caustics/donor-focused-run/`。小GPUでの契約確認であり、全Sceneの境界品質・性能認証ではない。

以上のfocused確認は68＋204＋28＋59＝359項目passed。個別Product／条件の記録を保ち、この件数を全Target・一般品質・最終Sceneの認証件数へ読み替えない。

caustic Sourceの8march／8refinementはSPV1,363,132bytesで既存1MiB package制限に拒否された。Tidal側の明示recipeを4march／6refinementへ調整し、4m domainでcoarse1m／refinement最大約1.56cmとする。薄い交差を見落とす限定は維持し、上限の引上げは行わない。水底のlookup格子間隔約3.91cmと区別する。

初回fixtureはState hashの誤りでGPU開始前に拒否された。fixtureを正しいcanonical stateのSHA256へ修正した。最大361候補の左深い加算はShader compilerのstack overflowを起こしたため、productionの加算を決定的な平衡木へ変更した。多数の連続分岐とinline検査も抑えるため、有効addressのread＋範囲外寄与0、公開outlined検査／literal proofを使い、最大構成のGPU一致と拒否／旧版保持は確認した。検査や既存上限は緩めない。失敗原本を保持する。

### 統合Sceneの途中結果

|条件・原本|結果と次の確認|
|---|---|
|Shallows固定時刻6秒、`candidate-profile-v5`→`candidate-profile-v6`|v5の画面下端の境界を、公開`RefractionDonorConfidence`による同Snell終点の投影・端0.035UVのfadeで改善。v6は120frame／実Present、4History世代1を保持して終了した。Camera変更0の限定条件であり、移動時・全角度の境界品質は未確定|
|Beach固定時刻6秒、`moving-profile`|initial Prepareで`PIPELINE_NONFINITE_RESULT: user-buffer-tidal-water-signal`となり、表示0frame。名前にmovingを含むが移動確認の成功結果ではない。nominal flat1mに対して浅い水のcaustic残差約1.05mが既存1m包絡を超えた。旧10.74 Sourceの同Product対照は成功し、failure原本を保持する|
|Beach固定時刻6秒、`centred-caustic-check`|Source copyのnominal offsetをflat.75m相当へ中心化した候補は120frame／実Present、4History世代1、producer806／806回収、通常画像転送0を確認。FixedTimeがAnimationStepより優先され、Camera変更0。その後productionへflat.75mを反映した|
|最終Source、Shallows固定6秒、`candidate-final`|120frame／実1920×1080描画、1440×810縮小共有Present、24Pass／4History。画面下端の直線境界を抑えた実Captureを保存。通常画像転送0・producer806／806・consumer／discovery／NT／export完全回収|
|最終Source、Beach時刻0から1/60秒更新、`moving-final`|120frame、Camera119変更、4History世代1／Frame121、通常画像転送0・全回収。短い移動条件の確認であり、全時刻・全角度の画質認証ではない|

confidence helperは既存のdepth／ray検査へ追加confidenceを乗算し、終点が画面外なら0、画面端なら連続して0へ減らす。UVやoptical pathを混合しない。default nullは旧Shaderグラフを保持し、追加Pass／History／画像転送はない。下端の一条件の改善を全donor一致や全screen／fallback色差の解決としない。

flat.75mはsource帯の中心化であり、全時刻・全receiverに対する残差包絡のproofではない。source深度の1.5m制限は投影先receiverまでの深度を直接制限せず、既存Packの各軸1m残差guardは継続する。一般包絡の宣言、source LOD、splat格子の時間・画質は後続に残す。

公開CPU Evaluateの[flat帯域診断](../artifacts/forward-caustics/residual-diagnostic/flat-envelope-v3.json)は3項目passed。Beach／Shallowsの各1025深度で旧1mと新.75mの中心を比較し、旧Beachの浅い有効点が8cellを超え、新中心は平坦帯域で収まることを確認した。波・地形を含む全時刻proofには拡張しない。診断scriptの配列算術とPowerShellの先頭dot小数によるnull入力の失敗も原本として残し、production GPUの失敗と混ぜない。

### 最終表示と費用

同じ凍結Product-v3で旧10.74 Sourceと最終Sourceを比較した。Shallows固定6秒、各120Present、warm sequence20〜120の101観測。画質制作データが変わる比較であり、RGBA一致を要求する高速化比較ではない。

|費用|旧Source|最終Source|
|---|---:|---:|
|GPU frame中央値／p95|19.02384／19.96848ms|20.02080／20.62464ms|
|host Draw中央値／p95|22.0401／25.3750ms|23.2420／27.1142ms|
|全native allocation|873,812,896bytes|874,649,824bytes|

全GPU中央値は約5.24%増、追加nativeは836,928bytes（約.80MiB）。mappingは中央値.101376ms、densityは.672768ms、計約.77ms。densityのp95は2.448384msで外れ値が残る。動くBeachはGPU中央値14.64832／p95 16.679072ms、host Draw18.7226／24.4336msで、構図が異なるためShallowsの改善率へ合算しない。通常の画像転送は両条件とも0。producer1080p／共有Swapchain1440×810の短期観測であり、長期60FPSやscanoutの証明ではない。

このrunの初回候補準備は旧約41.97秒／最終約71.89秒（最終authoring約50.44秒、renderer約19.27秒）、動くBeach約78.68秒だった。Cook cache hit条件・Sceneは記録原本に残し、定常GPU費用や変更後のwarm Reload時間へ読み替えない。全owned Save量は再測定しておらず、既存8MiBの残務を解消扱いしない。

[最終画面](../artifacts/forward-caustics/candidate-final/consumer/aureole-120.png)、[比較JSON](../artifacts/forward-caustics/comparison.json)、[最終Source／Product照合](../artifacts/forward-caustics/completion.json)を保存した。ゲームSource17fileとProduct19fileを凍結し、今回のエンジン7Sourceは実ProductのPDB checksumへ一致。known root overlayの製品であり純mainではない。並行VFXの`GpuParticleShapeAuthoring.cs`はbuild後のSource変更を別欄へ記録し、このProductの実装内容と混ぜない。

## 残務

RGB分散、有限太陽円盤、continuous triangle splat、一般mesh／overhang交差、動的画面外caustics／照明、source格子の時間品質とさらに細い集光、全角度のscreen／fallback色差、Glare PSFは後続。静的lookupは約4cmの上面格子・高さ差8bit量子化を持ち、一般first-hit ray tracingではない。

完全ownedの8MiB展開容量、長期60FPS、一般Scene／動画品質とLLM制作評価、NativeAOT／SDK／他Target、全旧回帰／全GPU suiteは本工程で完了扱いしない。
