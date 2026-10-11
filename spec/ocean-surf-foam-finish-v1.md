# 沿岸波の泡輪郭・立体感・薄膜尾部 v1

2026-10-10、海制作10.99。`artifacts/ocean-surf-foam-finish/stage-v4/source` のゲームSourceを基準に、既存Tidal CoveのSurfPacketを仕上げる制作契約を記す。stage-v3は実画像の尾部が薄すぎるため画質未受理として保持し、stage-v4で保存泡の可視密度を再調整した。最終版の実GPU受理、画質所見、性能、回収の結果は [制作進捗](../plans/ocean-surf-foam-finish-progress.md)を参照する。この仕様だけで参考映像への到達や安定60FPSを認定しない。

## C#での制作入口

`run.ps1 -SurfPacket Curved` で明示的に選ぶ。今回の実行対象はReference Surface、Spectral時間、Material泡、通常表示、HeightOnlyのCameraLod＋Gridである。既定の `Off` は以前の波・泡・Film・照明経路を使う。他の格子、Underwater、他Targetへ今回の実行結果を広げない。

`CoastalRecipe.cs` の `SurfPacketRecipe` と `Pipeline.cs` の泡方針を標準C#で編集する。公開 `ShaderGraphBuilder` の型付き演算、`OceanSurfaceTemporalAuthoring`、`WaterFilmAuthoring`、`WaterFoamAuthoring`、`OceanSurfaceAuthoring.AddWorldHeight/Normal` を組み合わせるゲーム側recipeであり、専用Backend分岐や新しいエンジンAPIを必要としない。24作者Pass／4History、Native32／nodes4096／resources8、Liveの16 C#入力を制作予算とし、同じ19 Engine／Live製品を再利用する。Surf時のAsset recipe識別子は `curved-surf-packet-v3;breaker-lobes-retained-wet-tail`、Off時の旧識別経路は保つ。

## 同じ波面から輪郭とrollerを作る

20m幅、中心X=-3m、周期7.5秒、岸向き+Zへ1m/sの一本の波を保つ。基底波高は最大.65m、前面幅.85m、背面幅2.8m。左右の支持と出現・消失各.7秒のfadeを含め、周期端では高さと一階微分が0になる。

6個の `BreakerLobes` は、中心・半径・波頭Z偏位・泡密度を持つ。`u=(x-centre-.08*phase)/radius` に対する `bell=max(1-u²,0)³` は支持端で二階微分まで0となるcompact C2形状である。同じbellを湾曲した波頭のoffsetと密度へ使い、独立した模様を別の時間で貼り付けない。密度は積で重ね、[.12,1]を保つ。

`q=z-frontZ-.012*(x+3)²-offset` を全出力で共有する。rollerはqの `(-.8,-.25,.05,.6)m` のsmooth bandと密度から作り、最大.16mを基底波へ加える。波＋rollerの包絡は.81mである。Surf時には従来の瞬間crest shellを重ねない。波頭泡は同qの `(-1.05,-.40,.20,.65)m` の支持と同じ密度を使うため、白い輪郭と実高さの位置が対応する。

`Sample` はHeight、world XZ Gradient、固定world HeightRate、CrestFoam、TailFoamを返す。qのoffset微分、密度微分、rollerのq微分、左右・時間fadeの積微分を含む。Geometry、接触、光学読取、泡出生とfresh表示へ同式を接続し、集光は既存の実頂点を参照する。泡支持は保存coverageや物理的な出生率そのものではない。sourceはCrestFoamにunlifted contactのwet支持(.035→.12m)を掛ける。fresh表示だけは `1-(1-CrestFoam)²` で同じ輪郭のcoverageを強め、sourceやGeometryの波高を変更しない。この変換は支持0/1と[0,1]範囲を保つ。

## 輸送時計と作者flow

Geometry、Coast producer、Water appearanceへ、同elapsedから計算した `PhaseSeconds(elapsed)` を `tidalSurfPhase` の `HistoryClockUniform` として送る。絶対FFT clockと `waterFoamTime` は巻き戻さない。周期のたびに年齢・物質座標・coverageを破棄せず、phaseはdispatch依存に残したままappearance signatureから除外する。

固定world HeightRateは高さの正確な微分としてFilmと描画に渡す。一方、packetの背面やfadeの下降を泡の強制逆流とみなさない。packet加算前の基底height rateから既存flowを求め、`1-(1-CrestFoam)*(1-TailFoam)` の支持で岸向き1m/sへ混ぜる。coast weightとcontactは最後に一度掛け、既存2.8m/s上限内を保つ。これは作者波のmaterial輸送方針で、流体の速度場ではない。TailFoamを毎frameの表示coverageとして貼り直さず、尾部は既存Historyが保持する。

## 保存泡のcoreと薄膜の可視化

Surfの保存densityは既存同donorで輸送し、DecayRateを.55→.20へ変更する。年齢fadeを `F=1-S(1.5,8,meanAge)`、`e=q*F` として、appearanceとGeometryで共通の `core=e*(1.8-.8e)` を使う。coreの微分は `1.8-1.6e`。e∈[0,1]では導関数が.2〜1.8の正値となり、coreは単調に0〜1を保つ。元のmaterial座標、変形、confidence、Historyの意味は保つ。

stored detailは1.5m patch／.12m pore、CoverageErosion .58、年齢1.2→6.5秒で最大.40のcoverage lossを使い、年齢による残留opacityは最小.72とする。fresh側は別の1m patch／.12m pore、BreakupStrength .60、CoverageErosion .30を使う。同owned R密度／G細孔atlasと既存footprint filterを共有し、密度を増すための新TextureやHistoryを作らない。

Reference FilmのGeometry transition .2mとDrySeparation .002mは保ち、SurfのCoverageThicknessを.015mとする。泡の深さgateはunion前に分け、freshは実rendered depth .01→.07m、storedは.001→.012mを使う。最終Film coverageは引き続き合成全体へ掛かる。薄膜の尾部と瞬間の白波を同じ厚さ基準で消さないための制作方針であり、乾いた砂へcoverageを無条件で描く処理ではない。

## 地表に沿うwet residue

既存material reliefからeと空間勾配を得る。通常の尾部reliefはunlifted contact depthの.008→.06m支持、沖側.18→.6m fade、`d/(d+.1)` capを使い、最大高さ.035mのcoreを掛ける。地表と接触は同じincoming sampleを使い、新しいFFT・terrain queryを増やさない。

さらに保存cohortが残る範囲だけ、`held=e/(e+.01)`、`target=ground+.018*held+.035*core` を作る。heldの導関数は `.01/(e+.01)²`、targetはground+.053m以下である。この上限はresidueの目標高さであり、既存波峰の高さを制限しない。現在のFilm＋reliefの高さをH、`delta=target-H` として、ε=.003mのC1正値関数を使う。

```text
t = clamp(delta/ε, 0, 1)
positive(delta) = ε*t²*(2-t)  (delta < ε)
                  delta       (delta >= ε)
lift = positive(delta)*held
```

liftは非負で、最終高さは現在Hとtargetの間に収まる。empty e=0では何も加えない。targetへの完全なsnapではないため、非常に少ない保存泡が必ず砂の上に見えるとは限らない。held、core、target、positive、liftの空間積微分を同じ式から求め、`OceanSurfaceAuthoring.Normal` から現在の正J heightfieldのworld slopeを復元して、公開 `AddWorldHeight` へ渡す。heldの微分上限100による粗格子の輪郭変化も、最終実画像で判断する。

このwet residueは保存泡の可視Geometryである。元の接触・泡sourceへ戻さず、自己生成するwet／foamの循環を作らない。離散Historyに連続した時間微分を創作せず、実際の変化は前成功頂点による既存Motionで扱う。opaque SandのMaterialを上書きする方式ではなく、別の薄い水面を地表上へ保持するため、粗格子の輪郭や時間品質は実画像で判断する。

## 同じ光源を受ける泡

SurfのFoamRadianceは `normalize(normal+.75*Up)` の幅広いmicro方向を使い、同Sun irradiance／πと同geometry Shadowから拡散光を求める。Skyは既存の法線方向応答45%と、同Sceneの上向きDiffuseCube平均55%を混ぜる。coverageに応じた有界のcavity応答を掛け、albedo(.82,.87,.88)で非premultiplied radianceを返す。coverageの適用は従来のWater合成で一度行う。

これは丸い多孔質白波の照明を制作する近似で、発光、別のSun、露出増幅、完全な体積散乱モデルではない。`BreakerLobes` とroller高で大きな輪郭、detail設定で細部、core／Decay／Film gateで尾の寿命と厚さ、micro方向とSky混合で明暗をC#から調整できる。

3D overturning、保存型の砕波solver、液体体積の保存、sprayの流体計算、自然なfracture、一般cohortの完成は別工程である。今回の実画像・録画と限定実行条件を [制作進捗](../plans/ocean-surf-foam-finish-progress.md)に残し、数式・機能確認を画質達成へ置き換えない。
