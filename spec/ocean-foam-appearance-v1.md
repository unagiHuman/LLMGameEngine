# 海岸泡の密度塊・短い尾部・残留片の制作契約 v1

2026-10-10。ユーザーの「参考映像に比べ、波打ち際の泡立った部分が達していない」という指摘に対応する、既存Tidal Coveの最初のappearance改修。基準は[10.91の受理済み構成](../plans/ocean-lod-filter-progress.md)、本仕様の初回候補は[凍結stage-v1](../artifacts/ocean-foam-appearance/stage-v1/freeze.json)の実コンパイルSourceである。最終[stage-v2](../artifacts/ocean-foam-appearance/stage-v2/freeze.json)はInspect文字説明だけを修正し、描画式は同じ。[実施結果・実画面・残務](../plans/ocean-foam-appearance-progress.md)は別途記録する。

変更対象は`AppearanceAssets.cs`末尾の`CoastalFoamDetail`、`Pipeline.cs`のReference foam source／appearance、`Module.cs`の制作診断。公開された型付きC# Shader／Texture／Foam APIで制作し、Engine API／Backend／保存schemaを追加しない。本仕様は制作式と区別すべき契約を記録する。GPU受理、参考映像と同等の品質、複数周期の時間品質を、このSource変更だけで認証しない。

## 改修する見た目

従来のReferenceは、固定4-cellのVoronoi edgeを白くするatlasを、新しい泡と輸送された泡の両方へ掛けていた。10.91の広い海岸画像では、この網が平面的な石畳として読める。現在の同Sun／Sky照明、8cmの出生shell、3.5cmの輸送尾部が存在することと、白波の塊や崩れる先端が読めることは別である。

今回の制作意図は、現在の瞬間入力を密なsheetへ、輸送された若い平均状態を穴の開いた短い尾部へ、より古い平均状態を低い不規則な残留片へ変えること。三つの保存cohortを新設する処理ではなく、瞬間入力と一つの輸送済み平均状態に異なる見た目の応答を与える。

## 一枚のowned atlas

実コンパイル元は[`AppearanceAssets.cs`](../assets/showcase/tidal-cove/AppearanceAssets.cs)に統合された`CoastalFoamDetail.Create(128, 731)`。別fileの`CoastalFoamDetail.cs`はLive manifestへ列挙しない。既存16 C# files上限を維持する。

| Channel | 今回の内容 | GPUでの扱い |
| --- | --- | --- |
| R | 面を持つ不規則な密度塊。大きい塊と中小尺度の欠け | 既存coverage／age erosionの閾値に使う |
| G | 非規則な小孔とgrainの減衰 | 既存bubble strengthと未解像時の面積平均に使う |
| B | 0 | 未使用 |
| A | 255 | coverageの保管場所ではない |

Rは二段の固定周期shearでUVを変形し、周期value-noiseの2／5／11／23帯域を`.48／.28／.16／.08`で混合する。17／31帯域を`.65／.35`で混合した小さい欠けを加え、`smoothstep(.24,.72,density+.18*(ragged-.5))`で0〜1の密度へ変える。cellの境界を一律に白くする操作は使わない。

```text
u' = u + .11*sin(6*pi*v+phase1) + .04*sin(2*pi*v+phase2)
v' = v + .08*sin(4*pi*u'+phase3) + .026*sin(6*pi*u'+phase4)
```

phaseと周期格子の値はseedのhashから決める。各value-noiseは整数周期の値をquintic補間し、二段shearも整数周期を持つ。連続式の各shearはdeterminant1であり、時間で模様を移動・貼り直さない。ただし有限tileの繰り返し自体は残る。連続式の可逆性を、RGBA8量子化や全閾値topologyの証明にしない。

Gは元UVの13／29帯域を`.60／.40`で混合した値から`.60〜.77`のporeを作り、43帯域のgrainを加える。`(.14+.86*(1-.90*pore))*(.82+.18*grainNoise)`を格納する。旧16-cellの同じringを反復する構成を変更するが、R／Gともに既存helperへ渡す有限・非負のData値である。未解像時の`BubbleMean`は新しいGの実area mipから取得する。

以下の公開経路で所有する。

```csharp
var texture = new Texture2DAsset(128, 128, pixels, TextureColorSpace.Data,
    TextureFilter.Linear, TextureAddress.Repeat, generateMips: true);
var atlas = FoamDetailTexture.Load(ForwardTexturePayload.Encode(texture));
```

`pixels`は上記RGBA8の作者payloadである。`FoamDetailTexture.Load`のData／Linear／Repeat／square／面積Mip契約を維持し、Saveからはowned pixelsを復元する。Legacyの`FoamDetailTexture.Create(128,731)`は変更しない。base RGBAは65,536bytes、128→1のRGBA mip全体は87,380bytesで、別atlasやchannelを追加する構成ではない。

## 瞬間画面入力と保存された泡源を区別する

[`Pipeline.cs`](../assets/showcase/tidal-cove/Pipeline.cs)の`WaterSurfaceAppearance.FoamCoverage`へ渡されるcoverageは、同frameの水面とscreen donorから作られる浅さ／傾斜の瞬間結果である。Material transportでは`accumulatedFoam`をこの入口へ渡していないため、保存されたCoast coverageではない。また`FoamSource`や`WhitewaterCrestBirth`の値でもない。

今回は、この入力へ高さと前面のappearance gateを掛ける。

```text
crest = smoothstep(.025m, .18m, worldY - meanWaterHeight)
front = smoothstep(.025, .20, dot(callbackNormal, shorewardHorizontal))
instantSupport = crest * (.18 + .82*front)
freshCoverage = incomingScreenCoverage * instantSupport
```

`callbackNormal`はこのcallbackへ渡された現在normal、shorewardHorizontalはRunupで宣言した水平岸方向である。値域を保つ型付きC#演算で構築し、新しいNative／terrain sample／material readを加えない。低く平らな浅水画素へ一律に密な白sheetを掛けることを抑えるための作者proxyである。

このgateは水深を読まず、接触や砕波を分類しない。正高さ・normalの向きだけでtrue birthや破断を証明せず、waterのFilm coverage／Depth／数値guardを置き換えない。Geometry shellを含む現在位置の高さが入力になることも明示する。ここで得たfresh coverageにage0とidentity differentialを与えるのは見た目の宣言であり、実際にその地点で出生した保存粒子の証拠ではない。

freshの座標は現在World位置を宣言したFoam planeのOrigin／AxisU／AxisVへ射影したもの。輸送泡は同frameで完了したCoastのcoverage-premultiplied mean age／出生座標を使う。Gradient選択では同じ現在recordの商微分と支持confidenceを使用し、Mean選択では通常のmaterial readerを使う。両選択とも未解像footprintとMipの契約を維持する。

## sheet・尾部・残留片の応答

新しいR／Gを同じbindingから読み、freshと輸送泡を細部処理してからunionする。freshへ処理前のcoverageを再unionして穴を埋めない。

| 設定 | fresh appearance | 輸送済みmean-cohort |
| --- | --- | --- |
| Patch world size | `1.4m` | `2.4m` |
| Bubble world size | `.18m` | `.23m` |
| Breakup strength | `.26` | `.94` |
| Bubble strength | `.14` | `.24` |
| Coverage erosion | `.16` | `.86` |
| Split stretch start／end | `1.05／2.6` | `1.2／3.2` |
| Split age start／end | `.15／2.8s` | `.75／4.5s` |
| Split erosion／最大loss | `.42／.18` | `.35／.24` |

age erosionは`.7〜5.5s`、最大loss`.78`を宣言する。freshはage0で、この消散を受けない。輸送泡には同じreaderで得た平均年齢から、さらに次の光学応答を掛ける。

```text
residueStage = smoothstep(.9s, 4.5s, transportedMeanAge)
oldVisible = detailedTransported * (1 - .45*residueStage)
union = 1 - (1 - detailedFresh)*(1 - oldVisible)
visible = 1 - (1 - union)^1.10
```

残留応答の`.55`は最終の係数であり、保存coverageをその値へ切り詰める処理ではない。既存のage／split erosionと合わせてappearanceを減らす。空の輸送fieldから泡を作らず、Historyに格納したcoverage／moments／wetnessへこのappearanceを戻さない。

mean-cohortは引き続き一つである。新しい泡が混ざると平均年齢や出生座標も変わる。若い後流と古い小片を独立に追跡する分布、物理的strain、保存された分裂、個々の泡のidentityは追加していない。sheet／tail／residueという見た目の段階を、三群の厳密な状態輸送として説明しない。

## 符号付き岸方向flowによる源の調整

Referenceの`FoamSource`は、従来の`abs(flow)`応答を、岸へ進むflowを優先する有限係数へ変更する。

```text
advance = .12 + .88*smoothstep(0m/s, .9m/s, signedShorewardFlow)
shoreline = contact * smoothstep(.015m,.06m,thickness)
            * (1 - smoothstep(.08m,.24m,thickness)) * advance
```

既存の正高さ／tilt／浅さ／contactによるcrest項にもadvanceを掛け、compression Jacobian／event項とのunionは残す。Spectralで加える`WhitewaterCrestBirth`項にも同じ`.12〜1`のflow係数を掛ける。backwashの源を完全に消すのではなく、低い`.12`応答を残す。Legacy sourceは変更しない。

ここで使う`state.z`は**符号付き岸方向flow速度**であり、height rateではない。現Runupが静的岸勾配とfixed-world height rateから作った水際速度proxyを最大±2.8m/sへ制限したもの。水粒子の速度、砕波の散逸、one-wayな波の伝播を宣言しない。`ProductionRate=3.2/s`、`DecayRate=.55/s`、Coast境界Clear、mass／moment更新式は維持する。今回は注入sourceの場所と量を調整するため、以前と全coverage／age値が一致するという意味ではない。

## 公開C#と実行予算

正規入口は既存の`WaterFoamAuthoring.BuildCoastMaterial`、`SampleMaterial`／`SampleDeformation`、`WaterFoamDetailAuthoring.Bind`、`SampleMaterialCoverage`／`SampleDeformedMaterialCoverage`と`WaterSurfaceAppearance.FoamCoverage`である。同Sun／Skyの`FoamRadiance`とshaderの通常output guardを保持する。独自言語やsample専用Backend分岐を必要としない。

| 項目 | 今回の変更範囲 |
| --- | --- |
| Reference detail texture | 一枚を内容交換。新しいsampler／texture追加0 |
| detail read | fresh2＋輸送泡2＝4のまま |
| material field | 現在の同epoch readerを一度使い、ageを再利用。追加field read0 |
| 作者Pass／History | Source上の構成は24／4を維持。追加0 |
| Native | sourceは既存Nativeの式変更、stage gateは型付き演算。新しい宣言0 |
| shader上限 | Native32／nodes4096／resources8を引き上げない |
| Live／Engine | 16 C# files、受理済み10.91 DLL／Live hostを再利用 |

Coast状態の実解像度は128×128で約`.50×.44m/cell`。256×128のMaterial atlasは二つの128-planeを横へpackingしたもので、256解像度の泡simulationへ拡張した意味ではない。

既存のGeometry出生shell最大8cm・三方向lobes、輸送tail relief最大3.5cm、共通wet support`.2〜.4m`、Film`.2/.002/.06m`は今回変更しない。sourceのadvance係数は注入を調整するが、Geometry shellの高さへ同じ係数を追加した構成ではない。薄いFilm域の泡厚み、CameraLodのChoppiness0、主FFT4m cutoff、小型Sprayの固定支持点という制限も維持する。

## 確認と残る制作

[atlasの独立数値mirror](../artifacts/ocean-foam-appearance/texture-review.json)はbinary64でseed決定性、周期性、有限・0〜1、area mipを確認する補助資料。[手続き型preview](../artifacts/ocean-foam-appearance/texture-preview.svg)は旧Rと新R／Gの見比べであり、実C# float32のowned bytes、GPU samplerや水面の実画像ではない。新Gの平均が旧ringと変わるため、同じbubble係数でも光学応答が変わる。

実施結果はSource／製品／実GPU／録画／目視品質を分けて記録する。Sourceの式と上限維持の意図を、Cook／GPU受理済みの証拠にしない。画面の目標は、現在の広いCoastSunと低い水際近景で、白波の密なsheet、短い不規則な尾部、消える小片を読み分けられること。少なくとも水際3周期を含めた静止・移動の実録画で、広い平面網や白塗り、Film筋、反復する泡群の平均化の破綻を確認する。

新atlasだけで砕ける波、体積泡、複数cohortや時間品質の完成を宣言しない。薄い水際のGeometry／法線、crestと源の位相、実crestからのSpray、参考映像の品質、安定60FPS、完全owned8MiB、SDK／NativeAOT／他Targetは後続である。
