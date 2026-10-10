# 共通海面の時間微分・沿岸contact v1

2026-10-09。[海ブラッシュアップB1](../plans/ocean-brushup-roadmap.md)の、主波の正確な時間微分と共通contact／flowを制作する契約。[共通波面](ocean-surface-consistency-v1.md)、[近景Geometryと残余Normal](ocean-geometry-detail-v1.md)、[六工程の設計](ocean-brushup-design-v1.md)を継続する。

ゲーム側の標準C#から、同じ型付きShader／Pass／Resource／recipeをGeometry、沿岸contact、泡source、光学consumerへ接続する。専用固定Pass列への変更を通常の制作入口にしない。本資料は実装の契約を記す。GPU、画像、性能、保存量、回収の確認結果は実測の進捗資料で別に判断し、本資料から合格を推定しない。

## 微分と速度の意味

`OceanSurfaceTemporalExpressions`は、現在の`OceanSurfaceExpressions`と`ParameterTimeDerivative`を持つ。後者は、変形前parameterを固定した`∂Position(q,t)/∂t`、単位m/sである。接線は正規化UVではなく、変形前のworld-X/Z基底で微分する。

| 出力 | 固定するもの／意味 |
|---|---|
| `ParameterTimeDerivative` | 変形前parameter。choppy水平変位の時間微分も含む |
| `ToWorldHeight().HeightRate` | world XZ。水平座標が移動する効果を除いた高さの時間微分 |
| `Contact.Flow` | 既存のshoreward方向・斜面・速度上限による水際速度proxy。泡を運ぶ作者モデル |
| Geometry Motion | 前の成功頂点と現在頂点、Cameraの対応に基づく画面運動 |

これらから水粒子の物理速度が自動的に得られるとはしない。正確なFFT微分を入力しても、Runupの`Flow`は保存則を解く浅水流ではない。泡の現在flowと位相速度を同一視せず、Motionを高さの時間微分へ代用しない。

`OceanSurfaceTemporalAuthoring.ToWorldHeight`は、同じ再構築の接線`tx`、`tz`とparameter微分`v`から次を返す。

```text
J = tx.x*tz.z - tz.x*tx.z
gx = (tx.y*tz.z - tz.y*tx.z) / J
gz = (tz.y*tx.x - tx.y*tz.x) / J
fixedWorldHeightRate = v.y - gx*v.x - gz*v.z
```

`Height`、`Gradient`、`HeightRate`、`HorizontalJacobian`は同じ面に属する。finiteの正の`J`だけを受け入れる。0、負、overflow、壊れた接線やrateはGPU拒否用nonfiniteを返し、平均平面、0速度、別のNormalへ黙って置換しない。GPU候補検査と成功Bindingの既存境界を使い、候補失敗時に旧版を保持する。正の局所Jだけで、全域の逆写像の一意性・反復収束・非折返しを証明したとはしない。

CPU診断`EvaluateFixedWorldHeightRate`もnonfinite／非正Jを拒否する。主な診断は`OCEAN_SURFACE_TEMPORAL_JACOBIAN`／`OCEAN_SURFACE_TEMPORAL_RATE`。CPU診断はGPUの権威あるSimulationへのreadbackではない。

## 主FFTのcurrentとrate atlas

`OceanFftDefinition.ComposeTemporalFields(composer, prefix)`は明示opt-in。各producerをRGBA32Fの`2N×N`へ広げ、左N×Nへ現在field、右N×Nへその係数の正確な時間微分fieldを置く。同じabsolute clock、seed、分散係数、row／column butterfliesを使う。

```text
H(k,t) = h0(k)*exp(i*omega*t) + conjugate(h0(-k))*exp(-i*omega*t)
dH/dt  = i*omega*[h0(k)*exp(i*omega*t) - conjugate(h0(-k))*exp(-i*omega*t)]
```

`omega`には宣言したsigned `TimeScale`を含む。0ではrate0、負では逆向きの微分になる。DC／Nyquist軸を0とする既存の係数政策を維持する。左tileのlayoutは旧`HeightAndSlopes`または`HeightAndHorizontalDisplacement`。右tileは同layoutのmodal時間微分を変換したもので、`SampleTemporalSurface`がchoppinessを含むPositionの微分へ変換する。raw channelを物理速度として読まない。

比較対象を`ComposeFields(..., includeChoppyMetrics:false)`とすると、evolutionとgrouped butterfliesのPass数・Buffer数は同じ。通常のgroup数を`g`とすれば、各axisは`ceil(log2(N)/g)`、合計は`1+2*ceil(log2(N)/g)`である。Temporal入口自身はGeometry、choppy metrics、Historyを追加しない。各fieldの容量は旧16N²から32N²bytesへ2倍になる。`LogicalFieldBufferBytes`はこのFFT producer群だけで、seed texture、Geometry、consumer資源を含まない。

`Stages`、`TimePassId`、`WithTime(seconds)`、`SpatialBuffer`を公開し、ゲーム側が通常のParameters更新へ接続する。旧`ComposeFields`／`Compose`を維持し、Temporalへの暗黙移行をしない。

## FFT atlasの再構築

`SampleTemporalSurface(shader, paramUv, prefix)`はCompute／numeric parameterの入口。各tile内で整数knotを周期wrapし、current4tap、rate4tapを明示bilinearで読む。atlas全体へのLinear／Repeatは使用しない。右tileと左tileの境界を混ぜない。

整数読取は[既存公開`LoadBufferTexel`](atmosphere-background-and-cloud-lighting-v1.md)を使用する。その既存IR20契約・座標検査を再利用し、Temporal専用の読取operationや保存schemaを追加しない。

Positionは同current4tapのbilinear値、TangentX/Zはその**同じPosition再構築のcell微分**である。旧`SampleSurface`の別勾配field／central difference補間とは区別する。格子knotではX/Z増加側のcellを選ぶ。cell境界で接線が不連続になることは契約に含む。可視Raster三角面の補間とbilinear再構築も別である。

`SampleParameterPosition`は同じcurrent4tapだけを読む入口。逆写像の有限反復で使え、不要なrate／接線読取を宣言しない。同Shader・同prefix・同fieldはBindingを共有する。別fieldを同prefixへ接続すると`OCEAN_FFT_TEMPORAL_BINDING_CONFLICT`で拒否する。layout違いは`OCEAN_FFT_TEMPORAL_BUFFER_LAYOUT`。

`EvaluateParameterTimeDerivative(uv,seconds)`は独立double-complex DFTによる診断。格子間では連続modal式を評価するため、GPUのbilinear再構築と一致すると主張しない。通常frameのCPU全合成には使わない。

## Ring／Wakeのsignalとrate atlas

`OceanInteractionAuthoring.BuildTemporal(composer,id,events,options,initialTime)`も明示opt-in。1Compute・1Retained Bufferの`2R×R`を使う。

| tile | RGBA |
|---|---|
| 左 | 旧signal `(height, analytic dHeight/dX, analytic dHeight/dZ, foam injection)` |
| 右 | `(fixed-XZ HeightRate,0,0,0)` |

旧`Signal.w`は泡sourceのまま。rateをこのchannelへ上書きしない。原8event・24個のfloat4 Uniformと同clockから、Ring／Wakeの幅、進行、指数減衰、sin²寿命fadeを解析微分する。時間差分、別event snapshot、暗黙の固定stepは使わない。

`WithState(events,seconds)`は完全event snapshotとclockを供給する。旧slot更新のappearance-change政策を維持する。継続event ID、rolling stream、毎tickのevent追加でも全Historyを保持する政策は今回追加していない。

`Sample(shader,worldXZ,prefix)`は各tile内へclampしたnearest4tapを手動bilinearで混ぜ、`Signal`、`HeightRate`、`HeightGradient`を返す。世界domain外は同tileの端texel値を返す。domain外で解析eventを再評価した結果ではない。

**`HeightGradient`は`Signal.yz`と役割が異なる。** `Signal.yz`は各texelで解析した勾配の補間。`HeightGradient`は読んだ`Signal.x`の4cornerから、実際のbilinear高さを微分する。

```text
p = clamp(uv*R - .5, 0, R-1)
f = frac(p)
gx = lerp(h10-h00, h11-h01, f.y) / (Size.x/R)
gz = lerp(h01-h00, h11-h10, f.x) / (Size.y/R)
```

clampされた軸は微分0とする。最初／最後のtexel centreでは外側の0微分を選び、内部knotは前方cellの片側を選ぶ。高さ、rate、勾配は同current4tap／同clockを参照し、読取は計8回。choppyで動く点へevent高さを加えるchain ruleには`HeightGradient`を渡す。

直接の`SampleTemporalExpressions`は連続解析式なので、`HeightGradient`は元の解析Gradientと同じ。`EvaluateTemporal`は旧signalと独立double算術のrateを返すCPU診断である。eventの出生・終了でheightは0、sin²fadeにより両片側の高さ微分も0とする。更新するeventパラメータを固定した時間微分であり、パラメータの差替えによる不連続をrateへ含めない。

event field容量は旧16R²から32R²bytesへ2倍。`Options.Resolution`は一つのtileのRであり、atlas幅を渡さない。旧`Build`／`SampleExpressions`／GPU envelope／Nyquist／clock上限は維持する。

## 静的岸taper・World高さのchain rule

`BlendHorizontal(shader, rest, sample, factor, factorGradientXZ)`はrest、factorとそのparameter勾配が**時間に依存しない**契約。水平微分はfactor倍、Y微分は保持する。位置と接線には旧積微分を使う。時間依存taper、動くrest、terrain変形のrateを自動推定しない。

`AddWorldHeight`／`SetWorldHeight`へ渡すrateは固定world XZの微分。水平parameterが動く効果を含めて更新する。

```text
Add: newVy = oldVy + fixedWorldRate + dot(worldGradient, oldVxz)
Set: newVy =           fixedWorldRate + dot(worldGradient, oldVxz)
```

Gradientは宣言した高さの再構築そのものを微分する。別のNormal fieldからrateを推定しない。static terrainの高さ／勾配、固定filter幅を使い、同graph／Compute／座標semanticの既存検査を維持する。

## Runup／Filmと共通沿岸result

`CoastalRunupAuthoring.SampleTemporalExpressions`は旧`ShaderCoastalRunupSample`と、同height選択の固定world `HeightRate`を返す。offshoreとgain付きcapped excursionの同blendを微分する。excursion上限／下限のちょうど境界ではcap側微分0を選ぶ。既存contact／thickness／shoreward flow上限を維持する。

`WaterFilmAuthoring.TemporalSurface`は旧Film高さ・勾配と、その固定world rateを返す。静的groundに対して`H=ground-separation+w(thickness)*(thickness+separation)`を同smoothstepで微分し、dry部はrate0。濡れ／乾きHistoryやcoverageを新たに確保しない。

`OceanCoastalSurfaceAuthoring.SampleExpressions(shader,source,signedGroundHeight,groundGradientXZ,runup,film)`は、world高さへの変換→同Runup→同Film→同parameter面へのSetを、これらの公開契約で組み立てる。`ShaderOceanCoastalSurface`は次を返す。

- `Surface`: Film後のPosition、接線、parameter時間微分。
- `Contact`: Film前のRunupのthickness、contact、shoreward Flow。
- `Film`: 描画用高さ／勾配。
- `FixedWorldHeightRate`: Film後の固定world rate。

Runupに渡すPositionは明示`WorldPosition`、groundは同world XZに属する静的signed height／勾配とする。FFT numeric座標を使う制作では、identity worldという前提を明示したWorldPositionのrestから`BlendHorizontal`を構成する。nonnegative bathymetryでland heightを切り捨てない。Filmの描画高さから接触・流体量を勝手に再定義しない。

## 共有recipeと最小C#接続

`OceanSurfaceRecipe`は時間付きfactoryを受け取るoverloadを追加する。`SampleParameter`は同factoryのSurface、`SampleTemporalParameter`は時間付きresultを返す。sampling自身はPass／Buffer／History／clockを確保しない。spatial-only factoryに時間付きsamplingを求めると`OCEAN_SURFACE_TEMPORAL_UNAVAILABLE`で拒否し、rate0へ補完しない。

次は既存の`RenderAuthoringComposer c`内で、同seed・clock・event snapshotを共有し、Geometryと数値診断へつなぐ最小例。instanceのWorldはidentity、grid／boundsは同recipeのものとする。Scene、Material、光学Passは通常の公開制作APIで別に接続する。

```csharp
var fft = OceanFftAuthoring.Build(new OceanFftSettings {
    Resolution = 32, Size = new(8, 8), MaximumAmplitude = .2f,
    Choppiness = .4f, Seed = 1
});
var fields = fft.ComposeTemporalFields(c, "waves");
OceanInteractionEvent[] events = [new() {
    Position = new(0, 0), Amplitude = .05f,
    Wavelength = 1, Width = .5f, Lifetime = 3
}];
var options = new OceanInteractionOptions {
    Origin = new(-4, -4), Size = new(8, 8), Resolution = 32,
    MinimumWavelength = .5f, MinimumWidth = .25f,
    MaximumHeightDisplacement = .1f
};
var interaction = OceanInteractionAuthoring.BuildTemporal(c, "events", events, options);
var shared = new OceanSurfaceRecipe((b, uv) => {
    var s = fields.SampleTemporalSurface(b, uv);
    var g = b.Graph;
    var xz = g.Components<ShaderFloat2>(g.Compose(s.Surface.Position, g.Constant(0f)), 0, 2);
    var e = interaction.Sample(b, xz);
    return OceanSurfaceTemporalAuthoring.AddWorldHeight(b, s,
        g.Component(e.Signal, 0), e.HeightGradient, e.HeightRate);
});
var geometry = OceanGeometryAuthoring.Build(c, fft.Grid, "water", "water-vertices",
    options.ExpandBounds(fft.Bounds), shared.SampleParameter);

// 同じ共有recipeを、独立する公開Computeへ接続する。
var diagnostic = new RenderShaderBuilder(RenderShaderKind.Compute);
var graph = diagnostic.Graph;
var world = OceanSurfaceTemporalAuthoring.ToWorldHeight(diagnostic,
    shared.SampleTemporalParameter(diagnostic, graph.Input<ShaderFloat2>("uv")));
var rgb = graph.Add(graph.Scale(graph.Constant(Vector3.UnitX), world.Height),
    graph.Scale(graph.Constant(Vector3.UnitY), world.HeightRate));
var output = c.Resources.StorageBuffer("surface-rate", new(32, 32));
c.Compute("surface-rate", output,
    diagnostic.Build("surfaceRate", graph.Compose(rgb, world.HorizontalJacobian)));
// RGBA=(高さ, fixed-world rate, 0, J)。必要時のtensor Capture／Inspectで読む。
```

Parameters更新では同frameの秒数を`fields.WithTime(seconds)`と`interaction.WithState(events,seconds)`へ渡す。FFTの更新先は`"user-" + fields.TimePassId`、eventは`interaction.PassId`。旧成功Binding／FenceとClock／Historyの受理政策を使う。各consumerが独自clockを作って異なる世代のfieldを読む構成を成功扱いしない。

## Tidal Coveの選択・予算・残務

`run.ps1 -SurfaceTimeModel Auto|Proxy|Spectral`／`TIDAL_SURFACE_TIME_MODEL`を公開する。

| 選択 | 解決 |
|---|---|
| 未指定／空／`Auto` | `Surface`かつ`CausticSurface=Rendered`なら`Spectral`、それ以外は`Proxy` |
| `Spectral` | 上記対応条件を必須とする。水中やLegacy集光との組合せを`TIDAL_SURFACE_TIME_MODEL`で拒否 |
| `Proxy` | 旧のrate=`-worldGradient dot (1.3,1.8)`と旧field経路を維持 |

Spectralではcurrent＋rate FFT、event atlas、静的岸taper、Runup、Filmを同公開factoryで共有する。Gridの細波heightもFilm後の同固定world rateを積微分で加える。泡contactは有限world逆写像の残差検査を残し、逆写像失敗をTemporalデータで隠さない。Rendered集光、旧成功頂点Motion、同frameのShading共有は維持する。

同Pass／Buffer数でもfield幅と処理texel数は2倍になる。新atlas分の論理容量、全native allocation、Shader Native／Uniform／Resource、Graph、保存製品を個別に確認する。作者24Pass／24Buffer／4History、数値／Deferred256MiB、owned expanded8MiB等の既存上限を引き上げない。定常GPU時間、p95、host／Present、完全保存の成立は実測前に改善済みとしない。

新しいIR operation、Backend stage、History種類、保存schemaをこの入口のために追加しない。既存のtyped C#、Uniform／HistoryClock metadata、Compute、Buffer、通常の検査・保存を使う。History clock値の更新と、event snapshotのappearance変更を区別し、成功Bindingで保持／交換する既存所有契約を継続する。

これはB1の時間微分・公開resultの基盤である。画像品質の完成、一般contactと全域逆写像の保証、物理速度、動くterrain、折返し波、B2の泡年齢／物質座標／strain、継続event、保存8MiB、長期60FPS、他Targetの認証は残務とする。
