# 活動中の巻き波と泡の光学支持

2026-10-13。[制作契約](../spec/active-breaker-foam-v1.md)。波の内側に規則的なtextureを貼った見た目を、Tidal Coveの標準C#制作経路から改善した。最終[候補v48](../artifacts/shoreline-quality-20261012/candidate-v48/receipt.json)の全景と近景を局所改善として受理する。参考品質の到達、真の泡体積、自然な破断は未達。

## 原因と候補

旧光学入口は `SurfPacketRecipe.AeratedBodySupport` の広いq帯を使用し、along-shore lobe density・巻き込みの活動時間・Collapseを含まなかった。Geometryのroll/lipが消えた後も波の内側へ白い面が残り、Freshのmacro Rによる孔が大きな穴を貼った白幕として読めた。

| 候補 | 変更と実画面の判断 |
| --- | --- |
| [v46](../artifacts/shoreline-quality-20261012/candidate-v46/receipt.json) | CrestFoamへ狭い追加q帯・同roll時間・同Collapseを掛け、Freshのmacro孔を外した。貼り絵は弱まったが白い波頭もほぼ消えた。既存CrestFoam帯への二重q制限を画質として受理しない。 |
| [v47](../artifacts/shoreline-quality-20261012/candidate-v47/receipt.json) | 追加q帯だけを除去し、既存CrestFoam×T×keepへ変更。有限の元帯、lobe density、同clock・Collapseを保持した。白さはまだ弱かった。 |
| [v48](../artifacts/shoreline-quality-20261012/candidate-v48/receipt.json) | 同支持から光学上の六層応答を作り、活動中の泡照明だけへ条件付きC1 noiseを追加。白bodyと細粒を回復し、旧macro孔を除去した。局所改善受理、reference qualityはfalse。 |

現在の支持は `S(v,a,b)=u²(3-2u)`、`u=clamp((v-a)/(b-a),0,1)` として次の通り。

```text
T = S(phase,1,2.6) × (1-S(phase,3.3,4.8))
C = 同REST.x・phaseのContinuousBreakupRecipe.Collapse.Value
support = packet.CrestFoam × T × (1-.85×C)
body = 1-(1-support)^6
FreshDetail = body × FreshPoreMask
```

CrestFoamには元のq帯 `(-1.05,-.40,.20,.65)`・幅・fade・六lobeのdensityがある。追加の狭いq帯は重ねない。bodyは有界で単調な作者の光学応答で、support=0なら厳密に0。六層は保存massや独立した六枚のGeometryではない。既存Gの細孔応答 `.85～1` を掛け、Freshの大きな形をRの孔へ委ねない。tailは同actual Normal.yの `S(.35,.80)` 作者proxyで急な内側面への貼付けを抑える。保存・輸送された泡量は変更しない。

v48の照明では、coverage×`S(actualY,.20,.55)` が `.004` を超える範囲にだけ静的world-positionのC1 noiseを組み立てる。既存Graphの実conditional scope内で評価し、`.065m` tileとview filterを使用する。泡照明のmicro Normalだけを変え、海水の反射・屈折・Geometry Normal・Motionへ接続しない。新texture・Pass・Historyは追加しない。これは作者による陰影の凹凸で、輸送cohort、実気泡の高さ、内部自己Shadowではない。

## q診断と座標の限界

同packetの既存qを任意 `CrestCoordinate` へ保持し、[独立q診断候補](../artifacts/shoreline-quality-20261012/diagnostic-q-v3/receipt.json)でFresh出力を `saturate((q+1)*.5)` に置換した。[実診断画像](../artifacts/shoreline-quality-20261012/active-breaker-q-v3/consumer/aureole-24.png)は固定2.7秒の表示である。

source auditではGeometryのpoint.XZはゼロchoppinessのREST.XZ、Foldは同REST、光学はRG32Float SurfaceUvから同REST mapを復元し、同phaseを使用していた。UVは固定32byte頂点のoffset24へ格納し、同rasterのperspective interpolationを使用する。169×193格子のREST mapのknotも整数頂点へ一致する。大きなXZ／clockの位置ずれを示す根拠は見つからなかった。

見える高い波形にはFFT／runupも加算されるため、見た目のcrest全体がpacket q=0や泡源に一致する保証はない。q診断もsaturated encodingと通常表示変換後であり、cyan／灰色から実qを厳密に採寸したり、位置ずれの証拠としたりしない。三角形上の値と連続した作者式の再評価も同一のGPU測定とはしない。

## 最終v48の実画面

同sourceの[全景GIF](../artifacts/shoreline-quality-20261012/active-breaker-v48-scene/recording/shoreline.gif)と[近景GIF](../artifacts/shoreline-quality-20261012/active-breaker-v48-close/recording/shoreline.gif)を保存した。全景240frame／21PNG、近景360frame／31PNG。実Captureを連結した記録であり、実scanout FPS、strict cold-History A/B、60FPSやちらつき解消の測定ではない。

[近景156](../artifacts/shoreline-quality-20261012/active-breaker-v48-close/consumer/aureole-156.png)で白い波頭とfine grainは戻ったが、画面上端がcropされる。[216](../artifacts/shoreline-quality-20261012/active-breaker-v48-close/consumer/aureole-216.png)には平らな水際の白帯、[264](../artifacts/shoreline-quality-20261012/active-breaker-v48-close/consumer/aureole-264.png)には薄い残留泡の列が残る。全景では旧macro孔が消えた。棒・枕状の輪郭、体積のある砕波、自然な破断、飛沫、泡内部の自己Shadowは未達。参考品質はfalseのまま、波打ち際制作の工程1を継続する。再利用沿岸部品化・画像比較による自動修正の工程2／3を完成扱いにしない。

## 対象製品・検証・費用

最終の全景／近景は同じ凍結source aggregate SHA256 `460afb12489a05860df8c99fd2e6601dcde7d5c2b4063dfb7c3ae3fed62fe295`。19入力を凍結し、受理済み23runtimeをhash照合して再利用した。本工程のEngine Buildは0。receiptの過去3buildはruntimeの由来であり、今回の新build数へ加算しない。

| 実run | Compile | Authoring | Renderer準備 | 初回Present | Present／PNG |
| --- | ---: | ---: | ---: | ---: | ---: |
| [Scene](../artifacts/shoreline-quality-20261012/active-breaker-v48-scene/summary.json) | 1666.5ms | 14644.0908ms | 13220.5973ms | 34001.7086ms | 240／21 |
| [Close](../artifacts/shoreline-quality-20261012/active-breaker-v48-close/summary.json) | 1582.1ms | 3052.222ms | 627.425ms | 8993.8869ms | 360／31 |

Sceneの新CookはSignal 1799nodes／30Native／8resources、Color 1570／32／8。Closeは同製品のcacheを使用し、新Cook0。24作者Pass／4History、4096nodes／32Native／8resourcesの上限を保持する。両runとも通常画像readback／CPU転送0、資源回収成功、producer peak 884,889,232bytes／consumer peak 34,836,480bytes。これらは実tracked allocationで、owned／Deferredの論理予算と同一視しない。NoProfile実行のためGPU時間・60FPS・高速化は未測定。初回待ちのrun差を本変更による性能改善とも認定しない。

[独立scalar mirror](../artifacts/shoreline-quality-20261012/fresh-aeration-support-mirror.py)は現在のsupport式だけを限定実行し、94確認、min0／max1、phase6.6で0、q=-.85／.40の肩の支持約.226／.583を確認した。実C# Graph／Cook／GPU出力の検証ではなく、六層応答やnoiseの実認証へ合算しない。

[CPU-v33](../artifacts/shoreline-quality-20261012/cpu-v33-carrier/receipt.json)とのbyte照合ではScene.cs・AppearanceAssets.cs・FoamShapeChecks.csだけが最終候補と一致する。その同じMesh／atlas／fixture source範囲の結果を継承し、成功済みsuiteは再実行しない。CoastalRecipe.csは変更されているため、旧aggregate source・検査数をv48の全入力検証へ付け替えない。今回のtyped shader変更は上記の実Compose／Cook／Drawと分けて記録する。

## 次に進める制作

次は同frameのGPU波面・法線・活動支持へ泡Geometryの発生位置を接続する。現在のCPU閉泡は岸のwash座面用で、活動crestのFFT／runup／Foldを完全に再現する入力を持たない。CPUのpacket高さだけで波頭へ移すと、露出位置とMotionが実波面から外れるため、同波面へ追従した実装とは扱わない。

同じ生成データを読む入口を用意した後、固定identityを持つ不均一な小群でlipの厚みと崩れる輪郭を作り、着水した断片を保存泡の輸送へ接続する。泡専用の陰影だけではsilhouette・落下・分裂を作れない。別の反復textureや照明係数の変更を繰り返す工程から、形状と発生・着水の接続へ進む。前成功頂点Motion、部分水没、退役時の回収、容量とGPU費用も同じ制作契約で扱う。

[最終保存点v48](../artifacts/shoreline-quality-20261012/checkpoint-v48.json)／[現在の保存点](../artifacts/shoreline-quality-20261012/latest-checkpoint.json)。インタラクティブ表示は `demo-active-breaker-v48`。初期19作者入力は凍結v48からコピーし、受理済み23runtimeを使う。WASD移動、右マウスの視点変更、Q／E上下移動が可能。
