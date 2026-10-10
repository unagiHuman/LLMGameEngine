# 泡後流の連結細部と小型Sprayの制作契約 v1

2026-10-10、[10.88の白波制作](ocean-whitewater-refinement-v1.md)の次工程。既存Tidal CoveのReferenceをゲーム側の標準C#と公開Shader／Resource APIで調整する。泡の輸送・packing・平均物質座標・局所変形の契約は[輸送](foam-material-transport-v1.md)／[変形とfilter](foam-material-deformation-v1.md)を維持する。

最終結果は[10.89の制作進捗](../plans/ocean-followthrough-progress.md)を参照する。同stage-v6の固定1800／Camera格子480共有Present、既存予算と正常回収を確認した。初回main-v4の直線edge／cellは石畳に見えるため未受理とし、最終構成にRの固定周期warpとpatch縮小を加えた。規則的なmaskはまだ見え、参考動画の泡品質の完成とはしない。制作式、独立CPUモデル、Compose／Cookなしの入口Inspect、GPU実行、目視品質を分ける。

## コンパイルするSourceと原本

Live入口のC# files上限16を維持する。初回に追加3fileを列挙した19file候補は入口で拒否され、上限を変更せず次のようにnamespace後のbodyを既存Source末尾へ統合した。

| コンパイル元 | 統合したbodyの原本 |
| --- | --- |
| `assets/showcase/tidal-cove/CoastalRecipe.cs` | `CoastalFoamRelief.cs` |
| `assets/showcase/tidal-cove/AirRecipe.cs` | `CoastalSpray.cs` |
| `assets/showcase/tidal-cove/AppearanceAssets.cs` | `CoastalFoamDetail.cs` |

原本3fileは制作文書として保持し、全7 `live-*.json`のfilesには含めない。manifestは従来の16fileの順を維持する。同namespace／必要usingと、統合時のbodyの文字単位一致を確認した。原本と統合先を同時にコンパイルしない。以後の変更は実コンパイル元を確認し、原本だけの編集をLiveへ反映した扱いにしない。

## 連結した泡の細部atlas

`AppearanceAssets.cs`末尾のゲームhelper `CoastalFoamDetail.Create(128, 731)`がReference用のowned Data atlasを制作する。`Texture2DAsset`／`ForwardTexturePayload.Encode`／`FoamDetailTexture.Load`という既存公開経路で、Linear／Repeat／面積MipのRGBA8を供給する。engine helper、Backend分岐、保存schema、追加Pass／Historyを導入しない。

Rは周期的な4×4のjittered siteの最近接2点から、cell中心ではなくcell間のedgeを白くする。2点までの二乗距離差を2点間距離の2倍で割り、bisectorまでの距離を求める。site pairを対称にhashした幅`.14〜.21` cell単位を使い、`1-smoothstep(width*.25,width,distance)`で連結edgeへ変換する。これは制作した連結maskであり、保存した破断networkや泡粒子の隣接関係ではない。

Gは既存と同じ16×16のpore ringの構成と元UVを保持する。Bは0、Aは255。GPUでcoverageをatlasのAから推定しない。stored coverageは現在Coast fieldから読む。初回patchのtile period `.9m`は石畳模様が目立つため、次候補で`.6m`へ縮小する。bubbleは`.32m`、既存の明示world footprint／material differential／Mip filterを維持する。代表site間隔は約22.5→15cm／2cmで、物理泡半径やGeometry解像度の宣言ではない。縮小によるMipの寄与増加と遠方での細部消失は実画面で確認する。

Rだけに、atlas生成時の二つの固定周期shearを加える。4つのphaseはseedから決定し、時間やGPU world coordinateへ新しいwarpを加えない。

```text
f(v)  = .025*sin(4*pi*v+phase1) + .008*sin(2*pi*v+phase2)
u'    = u + f(v)
h(u') = .025*sin(4*pi*u'+phase3) + .008*sin(2*pi*u'+phase4)
v'    = v + h(u')
inverse: v = v' - h(u'), u = u' - f(v)
```

順次shearの連続写像はそれぞれdeterminant1と上記の逆写像を持ち、同時UV displacementで起きるfoldを避ける。Rのcell edgeを曲線化し、Gはwarpしない。最大component displacementは`.033`UVで、`.6m`periodなら約1.98cm。area Mipはwarp後のowned bytesから生成する。連続写像の可逆性を、float32／quantized atlasでの全閾値topologyやGPU filterの証明と扱わない。

`Pipeline.cs`のFoamAppearanceはReferenceだけ新atlasを選び、Legacyは従来atlasを維持する。一つのbindingを新しい泡と輸送泡で共有し、合計4texture readのまま使用する。新しいresourceを増やして二枚のatlasを同時に読む構成にはしない。

## 発生時と後流の見た目を分ける

現在の瞬間泡sourceをfresh、輸送した現在coverageをoldとして、両方をdetailで処理してから合成する。

```text
visible = 1 - (1 - shapedFresh) * (1 - shapedOld)
displayed = 1 - (1 - visible)^1.22
```

freshへ生のcoverageを追加unionして穴を埋める経路を戻さない。freshの座標は宣言したFoam planeのorigin／AxisU／AxisVから求め、age0とidentity differentialを与える。oldは現在のmass-mean出生座標、age、局所mapと支持confidenceを使う。時間にflowを掛けて模様を周期的に貼り直す処理を追加しない。

後流ではcell内の低い光学応答と、より明るい連結edgeを残す。年齢と伸長が増えたときに穴と見た目の消散を進める。freshには従来の強い穴の係数を維持する。Referenceのatlasそのものは新しくなるため、旧画像の全texel一致を意味するものではない。

| 設定 | fresh | old／後流 |
| --- | --- | --- |
| Breakup strength | `.86` | `.58` |
| Bubble strength | `.64` | `.34` |
| Coverage erosion | `.55` | `.42` |
| Split stretch start／end | `1.05／2.6` | `1.2／3.2` |
| Split age start／end | `.15／2.8s` | `.75／4.5s` |
| Split erosion／最大loss | `.42／.18` | `.35／.24` |

age erosionは`.85〜6.5s`、最大coverage loss`.62`。freshは明示age0なので、このage／split応答は発生直後の穴へ追加消散を掛けない。低いcarrier応答はstored coverageが存在する範囲に限る。空のoldからcoverageを作らず、Historyの密度・moments・wetness・流れを更新する処理でもない。

oldのmapは全cohortを一つへ平均した現在mapである。新しい泡が混ざると座標や年齢も変わる。局所変形・filterはこの平均mapの契約を維持するが、個々の泡群のidentity、物理strain、保存した分裂を表現しない。連続した後流の模様という制作目標と、真のnetworkを輸送する実装を区別する。

## 8個の水際Sprayを現在のAirへ合成する

`AirRecipe.cs`末尾の`IntegrateCoastalSpray`は、既存のAir Transport evaluate callbackへ小さな現在層を加える。ReferenceでMaterial coastが存在し、Air modeがCoastalのときにだけ有効とする。Half／Quarterの同evaluateとDirectの同Color内で実行する。Air Off／Physical、Legacy、Material coastが存在しない経路へsprayを暗黙に加えない。

8支持点のXは`-8.4 + index*2.4m`。候補作成時に同じ三角補間Groundから高さ`-.12m`の水際を探索する。中心の基準YはRunupの平均水面であり、実crest頂点からの放出位置ではない。固定点の近傍だけに小さいellipsoidを置き、浜全体を覆うbox fogや密度fieldの代用にはしない。

各支持点で現在の2R×R coast atlasのmeta tileとmoment tileを同じslot-local Linear UVで読む。左は`(coverage, completed clock, wetness, valid)`、右は`(coverage*age, coverage*materialU, coverage*materialV, 0)`である。ageは右のpremultiplied値をcoverageで割り、clock channelを年齢と扱わない。Clear領域UVはC#で検査し、各tileのhalf-texel clampを使う。

Spray支持はcoverage `.08→.4`のsmoothstepと、平均age `.25→1.75s`で1→0になる応答の積である。valid0／空のrecordは0支持を返す。既存age／material envelopeに対する相対`1e-5`の丸めmarginと、全channelのfinite／range／reserved zeroを検査する。不正なmetaやmomentsはray missでもNaN sentinelへ接続し、見えない位置だから受理する処理を作らない。

現在coastのcompleted clockを使い、`u=frac(clock/1.65+phase)`で短い局所cycleを制作する。各点のphaseは`(index*.173)%1`。水平offsetは最大X`.12m`／Z`.08m`、中心の高さは平均水面上`.10〜.46m`、半径は`(.14,.07,.09)m`。pulseは`sin(pi*u)^2`でcycle端の応答をゼロへ寄せる。中心を過去から保存せず、そのframeの値として再生成する。この動きは実crestのejection、弾道粒子、継続した粒子寿命ではない。

### 同View Depthで切る有限chord

`VolumeFogShader.Ray`が現在の同UV opaque Depthで終端を決める。透過背景のDepthへ置き換えず、変形した水や岸の前後関係を使う。rayの距離上限は既存Airの180mで、Spray自体の支持は上記の小さい水際領域である。

```text
q = (rayOrigin - center) / radii
d = rayDirection / radii
a = dot(d,d), b = dot(q,d), c = dot(q,q)-1
D = b*b-a*c
entry = max(0, (-b-sqrt(max(D,0)))/a)
exit  = min(opaqueDistance, (-b+sqrt(max(D,0)))/a)
chord = D>0 ? max(0,exit-entry) : 0
tau_i = chord * 1.8 * sourceSupport * sin(pi*u)^2
T = exp(-sum(tau_i))
S = sourceRadiance * (1-T)
```

短いchordを解析積分するので、180mを8分割する既存大気marchのmidpointで小Sprayを偶然拾う方式にはしない。rayのfinite、方向長、距離、半径、係数、discriminant、最終S／Tも検査する。接線・miss・opaque面より後ろだけのellipsoidは0chord。invalidやoverflowを0へ隠してmissと扱わない。

### 同Sun／Skyと共通Shadow

source radianceは同SceneのDiffuseCube上方sampleを`.35`倍したambientと、同Physical SkyのDirect Sun irradianceに既存正規化HG phase（anisotropy`.55`）を掛けた値から作り、albedo`.97`を適用する。Coastal Airが既に持つSun Shadow samplerを共有する。

8個へ一つの中央水際点のShadow visibilityを使い、個別の遮蔽変化を省く。これは費用を抑える明示近似で、各Sprayの自己Shadow／局所Shadowではない。8個のtauを加え、共通sourceでSとTを作るため個別粒子sortを追加しない。複数散乱、droplet lens／Glare、空気との完全joint opticsは未実装である。

既存physical air→marine hazeへ、その後Sprayの現在層を`S = oldS*sprayT + sprayS`、`T = oldT*sprayT`で合成する。AirのRGB scattering／transmissionを保ち、単に白色をalpha加算する処理にはしない。Directも同じS／T recordを`VolumeFogShader.Composite`へ渡す。全距離に対する厳密な媒体の並び順を解く一般volume solverではない。

## 予算と制作上の制限

| 変更 | 正味予算 |
| --- | --- |
| Reference network／fresh-tail細部 | 既存atlasを選択交換、4 detail read、追加Resource／Native／Pass／History 0 |
| 8 smallSpray | 追加current-coast Resource 1、16固定atlas taps、共通Shadow visibility 1、追加Native 4 |
| Spray Native | Center／Coefficients／Chord／Record。既存Airの27→31、上限32維持 |
| Airとの合成 | 追加作者Pass／Buffer／History 0。24作者Pass／4History維持 |
| Live Source | 上限16files維持。原本3fileを列挙しない |

SprayのNativeは既存公開`OutlineComputeNativeFunctions`で再利用callを選び、8 chordのguardを巨大式として複製しない。4関数に分けてNativeの式長4096／左括弧64、nodes4096、resources8を維持する。tableのresourceはshader bindingの増分であり、既存current coast fieldを複製して確保するものではない。16texel sampleや追加Shadow、chordのGPU費用がゼロであることも意味しない。

通常GPU particle effectの2Historyなどを海へ単純追加する予算は残っていない。このSpray制作はcurrent-layer方式であり、retained particle buffers、粒子sorting、Scene衝突、wind transport、実crest放出、persistent wake、保存したspray状態、Temporal reprojectionを提供しない。低解像度AirのDepth-aware upsampleによる小さなSprayの再構築品質も別途目視確認が必要である。

## 確認の意味

[network CPU receipt](../artifacts/ocean-foam-tail/network-policy-checks-v1.json)の14確認は、独立double scalar／atlas構成モデルを対象にpassed。R>.5の周期8近傍モデルでは旧cell中心の9島に対し新edgeが1成分、400周期座標caseの最大誤差約`7.29e-14`、12,000 scalar caseでbounded fresh-tail unionを確認した。fresh穴、空tailの非再充填、後流age／stretchの消散、Legacy atlas保持を含む。

base RGBAは65,536bytes、面積Mip込み87,380bytesというモデルの容量確認も含む。receiptのモデルSHAを実C#のfloat32／quantized owned bytesのSHAと扱わない。C# byte一致、GPU sampler／Mip、実画面の連続後流、physical network、cohortの正しさをこの14確認だけで認証しない。

[warp CPU receipt v2](../artifacts/ocean-foam-tail/network-policy-checks-v2.json)は、独立doubleのfinite／periodic／analytic inverseの3確認だけをpassedとした。有限16,384点、周期400caseの最大誤差`5.55e-16`、逆写像400caseの最大誤差`4.44e-16`。コンパイル元と原本のnormalizeしたbody一致とGの元UVを記録する。旧v1の14確認を再実行・合算せず、新warpの全atlas topology、C# float32 bytes、Shader Compile／GPU、画像品質をこの3確認へ含めない。

stage-v3 Fixed／CameraHeightfield CPU Inspectは入口の受理であり、Compose／CookやGPU予算受理の確認ではない。初回main-v4の実GPUはpassedでも、[frame840](../artifacts/ocean-followthrough/recording-fixed-v4/consumer/aureole-840.png)の直線networkは石畳に見えるためappearanceを未受理として保持する。最終warp／`.6m`構成は[実run](../artifacts/ocean-followthrough/recording-fixed-v6/live.json)／[30秒分の実録画](../artifacts/ocean-followthrough/recording-summary-fixed-v6/preview.gif)／[集計](../artifacts/ocean-followthrough/recording-summary-fixed-v6/summary.json)でGPU受理・表示・回収を確認した。追加Sprayの実AirはNative31／nodes724／resources4。GPU全体中央値19.08096ms、通常画像転送0、正常回収。小型Sprayの鮮明さや3回の水際品質は未認証。成功済み旧suiteを繰り返して今回の範囲を拡張せず、安定60FPS、参考動画品質、一般Scene／Target、完全owned8MiB、retained spray／真の破断networkの完成を宣言しない。
