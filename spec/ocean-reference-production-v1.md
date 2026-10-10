# 海のReference制作recipe v1

2026-10-10、10.85。既存Tidal Coveの水平線、沿岸の波頭、波頭から生まれる泡を、標準C#の公開Shader／Pass／Resource APIで調整する制作工程。最終Sourceは[stage-v10の凍結台帳](../artifacts/ocean-reference-production/stage-v10/freeze.json)。追加prefilter Cubeを使う先行候補はmerged RenderGraphの`GRAPH_BOUNDS`で拒否され、同じ上限へ収めるため共有Skyの角度filterへ変更した。最終候補はCPU Inspect／Cook／実GPU受理、1080p描画と共有720Present、正常回収を確認した。参照動画の品質達成、広域海面の実Geometry、安定60FPSの認証とは区別する。

描画全体をLLMが公開APIから組み立てられる基礎を維持する。今回の変更はゲーム側の[Scene](../assets/showcase/tidal-cove/Scene.cs)、[沿岸recipe](../assets/showcase/tidal-cove/CoastalRecipe.cs)、[Pipeline](../assets/showcase/tidal-cove/Pipeline.cs)、[空・雲合成](../assets/showcase/tidal-cove/SkyCloudRecipe.cs)であり、新しいBackendの海専用分岐を追加しない。[制作ロードマップ](../plans/ocean-brushup-roadmap.md)／[ブラッシュアップ設計](ocean-brushup-design-v1.md)と併読する。

## 選択と再現

`run.ps1 -CoastalQuality Reference|Legacy`が`TIDAL_COAST_QUALITY`へ接続する。既定は`Reference`。環境変数の未知値は`TIDAL_COAST_QUALITY: Expected Reference or Legacy.`で拒否する。

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1 -Mode Surface -View Runup `
  -CoastalQuality Reference -CameraMotion Moving -Frames 120 `
  -AnimationStep 0.016666667 -CaptureEvery 120
```

比較は同じView／clock／Camera／照明／エンジン製品で`-CoastalQuality Legacy`を選ぶ。`-SourceDirectory`と`-ProductDirectory`で凍結Sourceと製品を明示できる。出力条件には`coastalQualityRequested`、SourceのCPU診断には`referenceCoastQuality`と`coastalProduction`を記録する。診断scalarをGPUの受理証拠に読み替えない。

| 選択 | 制作内容 |
|---|---|
| Reference・Surface | 遠景のclear背景海、滑らかな非対称高さprofile、沿岸の高さ・傾き・contactを用いた泡源を選ぶ |
| Legacy・Surface | 従来の有限海域、hard-capのrunup、圧縮／contact／event泡源、空背景を選ぶ |
| Underwater | `ReferenceCoastQuality=false`。既存の平均平面による水中合成を使う |

ReferenceはAirの`Off`／`Direct`指定時も、遠景を含む既存のfused Sky／Cloud合成へ接続する。実水面の光学・影の診断は既存の分岐を維持し、遠景の完成確認と区別する。

## 遠景海面と水平線

近景は64×56m／97×97の実生成Geometryを維持する。遠景は**既存SkyCloud Color合成内の明示背景近似**とする。追加MeshでSceneやshadow fittingの範囲を広げない。

- `depth==1`、Eyeが水面より0.05m超上、rayが下向きの場合だけ背景海を評価する。実地形や島のDepth／radianceは保持する。
- mean-plane rayの交点を求め、同current FFTの高さから一回だけray位置を補正する。横方向のworld逆写像や最初の波面命中を解いたものではない。
- 世界座標を近景と同じ原点`(-32,-40)`、寸法`(64,56)`へ写す。Nearest samplerの4texel中心をtile内で個別にwrapし、手動bilinearで最初のcurrent高さを復元する。
- Spectralの`2N×N` atlasでは左のcurrent slotのみ読む。whole-atlas Repeat／Linearを使わず、右の時間微分slotと混色させない。Proxyでは従来の`N×N` current fieldを読む。
- 補正後の位置では、周期4×4近傍の必要12tap（内側4tapを再利用）からcornerの中心差分をbilinearし、filtered choppy TangentX／ZとNormalを作る。最初の高さ4tapと合わせ16reads。同係数・同完了FFT clockを参照し、新しいclock／Historyを宣言しない。cellを跨ぐNormalの値を接続するfilterであり、補正高さの厳密微分やC1の実Geometryを表すものではない。
- ray位置の評価距離は最大4096mへ明示的に制限する。これは背景位相の評価上限であり、CameraのfarClipや海Geometryの距離ではない。水平線へ近づくrayで除算を無制限に増やさない。
- 40〜160mでNormalを上向きへsmoothstepする。遠距離の未解像FFT模様を実GeometryのLODや厳密な分散filterとして認証しない。
- 既存の同Sky cubeを中心とcone四方向からLOD0で読む。coneのslope半径は`2*.18²=.0648`、中心weightは0.5、四方向は各0.125で正規化する。単一mipをLODだけでぼかしたという説明をせず、有限の角度appearance filterとして明示する。厳密なGGX convolutionではない。同Sun方向・直接照度、IOR1.333のSchlick Fresnel（F0≈0.0203731878）、roughness0.18の有限GGX太陽応答、近景と同じ散乱色`(.012,.15,.24)`を合成する。遠景のdeep色は無限水深近似で、海底donorや近景の砂fallbackを外挿しない。
- 近景矩形の内側2mから外縁へ背景のblendを設ける。中心部は抑制し、実水面や地形を上書きしない。変形した近景silhouetteの隙間と色差は実画像で確認する対象であり、連続Geometryのseam proofではない。

Referenceの景観は既存の七つのisland instanceを、左側の五pieceによる岩壁／岬と右側の控えた二島へ配置し直す。既存rock0〜2とstone／chalk材質を再利用し、Mesh／Material／Texture／Passを増やさない。左の塊はおおむねX=-25、Z=-25〜-38mで接続し、上面は約4.4〜6.4m、足元は既存Terrainと水面へ重ねる。中央の海と水平線を開ける構図とする。Legacyの旧七島配置、Camera／Eye／Sun／Light／farClipは維持する。shadow fitは普通のScene Geometryに従って再計算される。最終CPU診断では範囲79.8231×67.7951×52.8152m、岬追加前から幅約0.70%増を確認した。同じShadow解像度での密度変化を参照画質の完成としない。新しいnear-field状態やoffscreen地形solverは追加しない。

## 滑らかな沿岸波頭

Referenceは、既存のsource／地形包絡guardと沿岸weightを使い、鉛直のrunup profileを公開型付きC#演算で変更する。横変位、正水平Jacobian、world逆写像の残差検査を維持する。

mean水面からの高さを`h`、`a=0.18m`、skewを0.28として、まず次を作る。

```text
s(h) = h * (1 + 0.28*h/sqrt(h²+a²))
e(h) = 2.5*s(h)
c(h) = e(h)/sqrt(1+(e(h)/L)²)
L = h<0 ? 0.28m : 0.65m
H = mean + (1-W)*h + W*c(h)
```

正の波頭を相対的に持ち上げ、負側はbackwashの範囲へ滑らかに収める。hard clippingの平らな頂部を避ける高さprofileであり、岸側／沖側の斜面の前後非対称、砕け返るlip、overturningを表すものではない。両側の`h=0`で一次微分を接続する。

勾配には`(c-h)*∇W`を含める。static groundの固定world height rateは`((1-W)+W*c'(h))*hRate`を使う。Referenceのcontact／水厚／上限付きshore flowを同じ高さから計算し、Geometryでは`WaterFilmAuthoring.TemporalSurface`の高さ・勾配・rateへ接続する。細波Geometryはその後の共通処理へ渡す。Spectralは既存の正確なFFT／event時間微分、Proxyは明示した旧rate近似を使う。

ReferenceのFFT方向軸は`(.25,1)`、Legacyは`(.8,.3)`。現在のspectrumは方向とのalignmentの二乗で重み付けするため、岸法線方向の波の割合を増やす選択である。向き反転でも同じspectrumとなり、沖から岸への一方向進行を保証しない。8解析細波の旧方向軸とpower配分は今回変更しない。

## 泡の生成と蓄積

Referenceの`FoamSource`は従来のcontact／水平Jacobian圧縮／event sourceへ、次の沿岸波頭sourceをunionで加える。

```text
tilt = 1 - 1/sqrt(1 + dot(heightGradient,heightGradient))
crest = smoothstep(.025m,.16m,surfaceHeight)
      * smoothstep(.008,.06,tilt)
      * (1-smoothstep(.8m,1.5m,waterThickness))
      * contact
source = 1-(1-crest)*(1-oldSource)
```

高さ・勾配・contactは共通の沿岸profileの結果を読む。tiltは無次元の`1-cos(angle)`で、勾配の長さや角度そのものではない。浅い、正の高さを持つ傾いた波頭を選ぶ作者proxyであり、実際の砕波エネルギーや気泡発生を解かない。

既定Material経路は既存の`BuildCoastMaterial`へ接続する。current coverage、age、birth-plane material座標、flow、wetness、same-clock保持／cold政策を再利用する。生成3.2/s、減衰0.55/s、Clear境界、128×128の物理領域を維持する。模様の伸長・穴・分裂応答は既存のmean-cohort deformation readerとdetailであり、個々の泡のidentity、物理strain／fractureや質量保存solverではない。泡色と通常水面の光学mixは既存の経路を保ち、遠景へ泡を外挿しない。

ReferenceのGradient Material表示は、detail textureのpatch tile周期を1.2m、bubble tile周期を0.6mとする。これらはtextureを配置する周期であり、個々の泡の直径ではない。BreakupStrength .85、BubbleStrength .75、CoverageErosion .5を使い、age／deformation後のdetail coverage `c`へ `R(c)=1-(1-c)^1.7` を適用する。0／1を保持する柔らかい光学応答で、蓄積密度・生成量・寿命・座標を変更しない。新Nativeは追加せず、公開Subtract／Powを使う。硬いsaturateでinvalid値を有効な白へ置き換える構成に依存しない。Legacyの設定・応答は維持する。Mean／Legacy transportの細部を全て新設定へ移したという意味ではない。

制作設定はSource Inspectの`referenceCoastQuality`、`coastFoamDisplayGain`、`coastFoamPatchMetres`、`coastFoamBubbleMetres`と`foamDisplayCoveragePolicy`から確認できる。scalarは選択したReference profileの設定であり、実pixelのcoverageや泡の物理半径の測定値ではない。

## 容量・確認範囲

新たな作者Pass／Buffer／History／clock、engine API、Backend、保存schemaを追加しない方針。既存の16制作C#、24作者Pass／4Historyと各容量上限を維持する。Public ColorのNativeは現BackendのCompute Stage契約に合わせる。

遠景の追加はNative12本／FFT sampler1個。追加Cubeは0で、共有済みSky bindingを使う。最終stage-v10の実CookではCompositeはNative24/32、nodes329/4096、resource6/8。全Shaderの最大はNative32、nodes3256、resource8。Shader単体の上限だけでなく、統合Graphの受理も実Rendererで確認した。既存resource上限96を維持し、速度改善や全画質の認証とは区別する。

| 確認項目 | 実結果 |
|---|---|
| 最終CPU／Cook／GPU受理 | stage-v10 Reference／Legacy CPU Inspect passed、Reference Cook24・実Renderer受理 |
| 1080pと水平線・景観 | 1920×1080 Capture、広いRunup視点で海の連続表示と左岬・右2島を確認。地平線の灰色帯・材質の色差は残る |
| 波頭・泡の時間画像 | Moving Camera719変更、720frame／12秒clock、実PNG60枚から5fps GIF。低視点・3周期／長時間の全品質認証は未実施 |
| 通常画像転送・History・回収 | 通常画像readback／CPU転送0、4History、producer800/800・consumer／共有回収passed。末尾のみ泡atlas512KiBを明示取得、全値finite |
| 時間と容量 | 最終NoProfile、GPU query未計測。Captureを除く短いDraw wall中央値20.569ms、診断込みnative peak860,223,744bytes。安定60・保存8MiBは未達／未認証 |

原本と再実行条件は[制作進捗](../plans/ocean-reference-production-progress.md)／[最終集計](../artifacts/ocean-reference-production/recording-summary-v10/summary.json)を参照する。

遠景には実三角形、Depth／identity、SSR donor、変形Motion、集光、地形接触、泡History、水中交差を追加していない。近景の実三角形参照や既存SSRを消したという意味ではない。広域Camera追従LOD、変形波面による水上／水中切替、部分水没、overturning／shoaling solver、spray、船の相互作用、泡の照明は後続工程として残る。
