# 輸送済み泡の現在状態から作る高さと空間勾配 v1

2026-10-10。[Coast materialの状態・輸送契約](foam-material-transport-v1.md)に、現在Fieldのcoverageと平均年齢から高さを制作する公開C# readerを加える。実装は[WaterCoastMaterialReliefAuthoring.cs](../src/Engine.Rendering.Vulkan/WaterCoastMaterialReliefAuthoring.cs)。高さを実Geometryへ接続できるが、泡の体積保存、気泡濃度、連続時間の輸送微分を計算するAPIではない。

## 公開入口

`WaterFoamAuthoring.SampleMaterialRelief`は二つの入口を持つ。

```csharp
// coastは先行Passで制作したWaterCoastMaterialComposition。
// worldとframeClockは、このshaderのGraphから作った式。
var relief = WaterFoamAuthoring.SampleMaterialRelief(shader, coast, world,
    new WaterCoastMaterialReliefOptions {
        MaximumHeight = .035f,
        AgeFadeStartSeconds = 1.5f,
        AgeFadeEndSeconds = 8
    }, expectedClock: frameClock, bindingName: "foamTail");

// 同じpackingを公開Computeから制作した場合も読める。
var authoredRelief = WaterFoamAuthoring.SampleMaterialRelief(shader,
    authoredField, world, materialOptions,
    expectedClock: frameClock, bindingName: "authoredFoamTail");
```

composition版は`composition.Field`と`composition.Options`を使い、Field版と同じ実装へ委譲する。built-in transport producerやTidal Cove固有のPass列を必須にしない。返り値`ShaderWaterCoastMaterialReliefSample`は、world単位の数値Float `Height`と、world軸へ展開した数値Float3 `WorldGradient`である。色や法線ではなく、どちらもsemanticは`None`。作者がこれらをGeometry、Normalや独自数値Computeへ接続する。

対応Shader kindは`Compute`と`Color`。`Material`への直接利用は具体的に拒否する。入力worldは同じGraphの`WorldPosition`、任意の`expectedClock`は同じGraphの数値Floatである。clockを別builderから借りない。

## Fieldと選択肢の契約

FieldはRetained、RGBA32F、幅`2R`・高さ`R`。`R`、Origin、正規直交AxisU／AxisV、metreのSize、Clear境界と各数値上限は`WaterCoastMaterialOptions`で宣言し、その既存Validateを通す。左tileは`(coverage, completedClock, groundWetness, valid)`、右tileは`(coverage*meanAge, coverage*birthU, coverage*birthV, 0)`。年齢は秒、出生座標はplane metreである。このreaderは未使用の出生U／V momentも検査し、壊れた状態を高さだけへ切り出して採用しない。

| Relief設定 | 既定 | 受理範囲 |
|---|---:|---|
| `MaximumHeight` | `.035` | 有限の0〜1 world単位 |
| `AgeFadeStartSeconds` | `1.5` | 有限、0以上 |
| `AgeFadeEndSeconds` | `8` | 有限、startより大きく86400以下 |
| fade幅 | `6.5` | end−startが`.0001`秒以上 |

高さ0は有効な明示選択で、入力Fieldの検査を省略しない。既存material側の年齢上限は`.0001〜86400`秒、出生座標の絶対値上限は`.001〜1000000`mでSize以上、live coverage閾値は0〜1。既定はそれぞれ64秒、2048m、`1e-6`。Repeatはmaterialの既存`WATER_COAST_MATERIAL_BOUNDARY`診断で拒否する。

同じShaderで読むmaterial Field群は同じResource ownerに属する。同名bindingへ別Fieldを渡すことも拒否する。同名・同Fieldの再利用は同じsamplerとNative宣言を共有するが、呼出しごとの式・tap費用をゼロにする契約ではない。

## 高さと空間微分

world位置を宣言planeへ射影し、tile内texel中心にclampする。同じ四隅から左metadataと右momentsを各4tap読む。coverage `q`とage moment `m`を同じbilinear係数で補間し、その後に割る。

```text
aRaw = m / q
a = min(aRaw, MaximumAgeSeconds)
F = 1 - smoothstep(AgeFadeStartSeconds, AgeFadeEndSeconds, a)
h = MaximumHeight * q * F

Da = (Dm - aRaw * Dq) / q       // 年齢上限未満
Dh = MaximumHeight * (Dq * F + q * F'(a) * Da)
WorldGradient = AxisU * DhU + AxisV * DhV
```

`Dq`と`Dm`は実際に使ったbilinear cellの導関数で、`R/Size`を掛けてplane metre当たりへ変換する。年齢上限に達した方向の`Da`は0。coverageが`MinimumLiveCoverage`以下ならHeightとGradientは0とし、除算には安全な分母を選ぶ。通常の有効coverageでは高さは0〜MaximumHeightに収まる。

最初と最後のtexel中心を含むclamp方向の導関数は0。内部のcell境界では次のcellを選ぶ。Clear領域は`0 <= uv < 1`で、領域外は高さ・勾配とも0となる。これはpiecewise bilinear再構築の選択された局所微分であり、すべてのcell境界やClear外周でC1連続とは限らない。法線を追加のclampで隠すことや、粗い格子を高解像度の実体積と扱うことは、このAPIの意味に含めない。

## completed clockと失敗の扱い

四隅がすべて検査済みvalid0ならcoldな空として0を返す。四隅がvalid1ならcompleted clockの完全一致を要求する。valid0／1の混在、clock不一致、nonfiniteのUVやrecord、coverage／wetnessの範囲違反、moment envelope違反はNaN sentinelを返す。相対`1e-5`のmoment丸め余裕は既存material契約と同じで、復号年齢の上限補正もその契約に従う。

`expectedClock`を指定すると、valid1のcompleted clockとcallerの現在clockの完全一致を追加で要求する。clockの有限性と絶対値86400以内も検査する。coldはcompleted epochを持たないので、有限なexpectedClockに対して空を返せる。省略時も四隅同士のepoch一致は維持する。許容差や暗黙の前frame採用はしない。同じelapsed値をCoast更新とreaderのUniformへ渡す。

Clear外側でも、clampされた四隅の状態検査は先に行う。外側の0や空coverageで壊れたmetadata、moment、clockを隠さない。不正値は既存の候補検査へ接続し、成功旧版を保持する。通常Drawで全Fieldを毎回readbackする仕組みは追加しないため、候補準備の全field検査を全実行時刻の数値認証と扱わない。

主な制作時の診断は次の通り。

| 条件 | 診断 |
|---|---|
| Relief設定不正 | `WATER_COAST_MATERIAL_RELIEF_OPTIONS` |
| 非対応Shader kind | `WATER_COAST_MATERIAL_RELIEF_SHADER_KIND` |
| extent／format／lifetime／field owner不一致 | `WATER_COAST_MATERIAL_FIELD` |
| worldの意味／Graph owner不一致 | `WATER_COAST_MATERIAL_WORLD` |
| expectedClockの型・意味・owner／定数上限不正 | `WATER_COAST_MATERIAL_RELIEF_CLOCK` |
| 同名bindingへ別Field | `WATER_COAST_MATERIAL_BINDING_CONFLICT` |

動的なmoment／clock破損はCPUの型検査と区別し、GPU出力のnonfiniteとして拒否される。専用fixtureでは`COLOR_PASS_NONFINITE_RESULT`を照合する。

## 実行順と時間の意味

reader自身はPass、Buffer、Historyを追加しない。現在Fieldを制作するPassを、Geometryなどのreader Passより前に宣言する。未制作Bufferは既存`RENDER_BUFFER_PRODUCER_REQUIRED`で拒否される。Historyの旧状態、現在Fieldの制作、現在FieldのGeometry利用、成功frameのHistory commitを区別する。泡源が持上げ後Geometryを読んで同じCoast producerへ戻る循環を作らない。

Coast状態は離散的なadvection／birth／decay recurrenceで、現在frame内ではsample-and-holdである。返すGradientはその現在Fieldを空間再構築した微分。時間rate、固定worldの`dHeight/dt`、粒子速度や気泡体積の輸送率は返さない。前frameとの差を連続時間微分として偽装しない。

Geometryへ加える場合、空間modifierでPositionとTangentを同じHeight／Gradientから更新する。前成功frameの実頂点を保持するMotion経路を使えば、現在状態との差を対応付きで表現できる。連続波のrateを返すTemporal recipeへ、この離散状態の高さだけを混ぜることは避ける。

## 費用とTidal Coveの制作政策

readerは一回につき8tap、4個のNative宣言、material Field用の1sampler Resourceを使う。Nativeはcell、tap UV、record検査、epoch／domain検査。残りのbilinear、商微分と高さlawは型付きC#式へ展開する。Composition入口もField入口も同じ費用であり、追加の入口用Nativeはない。宣言上限32Native／4096nodes／8resources、Native式長4096・括弧64と既存のPass／History／保存上限を維持する。

Tidal CoveのReference Spectral＋Gridでは、現在Coast materialの尾部に最大`.035m`の高さを加える。ゲーム側の[CoastalRecipe.cs](../assets/showcase/tidal-cove/CoastalRecipe.cs)で、水深`.2〜.4m`のC1支持weightを掛け、その積微分にincoming waterとgroundの勾配を含める。薄いFilmでは尾部の高さと勾配を0にする。これはゲームの岸・格子解像度・Filmに合わせた政策で、公開readerに水深、地表atlas、Filmや太陽を固定しない。

Referenceの瞬間crest shell最大`.08m`とtail最大`.035m`を足した`.115m`をGeometry Boundsへ反映する。current CoastはGeometryより前に制作し、泡源とcontactは未持上げ側を維持する。Normal・保持頂点を読む集光・前成功頂点Motionは追加した実形状を使う。これは平均coverage／ageから作者が作る表面reliefで、泡の保存体積solver、overturning、sprayや内部bubble lightingの完成ではない。LiveのSource数制限に合わせ、tail modifierは別helper原本とbody一致でCoastalRecipe末尾へ統合している。

## 限定確認の原本

[専用relief GPU-v2 report](../artifacts/ocean-followthrough/relief-gpu-v2/report.json)はWindows CoreCLR／Vulkanの小さい合成Fieldで30確認passed、CPU18を含む。28既存Nativeを予約した上で32Native・1Resource、保存IR roundtrip、契約拒否、有限Field・cold・agedの実結果と独立oracleを確認した。有限Fieldの最大差は`1.119e-9`。負のage moment、出生座標moment上限、混在clock、expectedClock不一致の4候補で、旧save／画面／revisionを保持し、観測ownerの全回収を確認した。通常表示の画像転送0と、明示的な診断tensor readを分けている。

[GPU-v1失敗原本](../artifacts/ocean-followthrough/relief-gpu-v1/report.json)はfixtureのCanonicalStateとSHA256不一致`FRAME_STATE_HASH`によるScene作成時の失敗で、GPUに到達していない。修正後のv2へ結果を置換せず保持する。

[最終wet支持の独立数式receipt](../artifacts/ocean-followthrough/tail-relief-math-checks.json)はdouble精度のcell商微分、一定年齢の相殺、`.2〜.4m`支持の積微分、clamp方向を対象とする。最大差はそれぞれ`3.079e-10`、`2.082e-17`、`7.435e-12`、0。GPUのf32全状態や離散輸送の時間品質を証明しない。旧`.14〜.34m`支持のreceiptは別scopeとしてhashを保持し、件数を合算しない。原本の独立helperはLive統合前のbodyを指すので、凍結実行Sourceとの対応は当該工程のmanifestで照合する。

この小さいreader確認から、実海の全時刻有限性、参考映像相当の泡品質、3周期の水際品質、B4広域LOD、全root／SDK／NativeAOT／他Target、安定60FPSの完成を推論しない。
