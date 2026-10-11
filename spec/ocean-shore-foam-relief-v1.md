# 水際の泡支持・厚み・実Geometry Normalの制作契約 v1

2026-10-10。10.92の[泡appearance](ocean-foam-appearance-v1.md)に続く、Tidal Coveの薄い水際への初回改修。対象Sourceは[10.93の凍結stage-v2](../artifacts/ocean-foam-relief/stage-v2/freeze.json)であり、同stageの`Pipeline.cs`／`CoastalRecipe.cs`／`Module.cs`／`SkyCloudRecipe.cs`を契約の根拠にする。新しい描画結果、GPU受理、Filmの筋の解消、参考映像と同等の品質はこの仕様だけでは認証しない。実施結果と実画面の受理は別途記録する。

ゲーム側の公開型付きC#で、輸送泡の高さを薄い接触帯へ局所化し、そこから実頂点のNormalを作る。同時に、薄いFilmを一律に白く塗るappearanceを抑え、水際をCameraLodの密な領域へ寄せる。後続候補では`SkyCloudRecipe.cs`のclear背景の遠景海接続も現在格子へ対応する。新Engine API／Backend／保存schemaを追加する工程ではない。

## 同じ接触・地形を渡す

`CoastalTemporalSample`の結果へ、既に求めた`ShaderWorldTerrainHeightSample Ground`を追加する。`Contact`と`Ground`は同じincoming world XZから求められる。接触の高さはReference Runupの現在解析結果であり、Film、瞬間出生shell、近景Geometry細波、輸送泡の持上げより前の値である。

```text
d = max(contact.SurfaceHeight - ground.Height, 0)
∇d = contact.HeightGradient - ground.WorldGradient.xz
```

`d`は`contact.Thickness`として既に計算される。持上げ後のGeometryから支持を再計算せず、既存のcontact／groundを固定格子とCamera格子の両factoryへ渡す。追加FFT queryや追加Geometry terrain queryは不要になる。接触・泡源・輸送のproducerは引き続きunlifted surfaceを読み、Geometryが現在完了したCoast fieldを読む。持上げによって自身の泡源を増やす循環を作らない。

適用条件はReference Coast Quality、Spectral time、Material transport、かつGrid Geometry detailまたはCameraLodである。条件外は従来のsurfaceを返す。適用時は現在Geometry clockが必要で、未供給なら具体的に拒否する。

## 年齢付きreliefを薄水へ局所化する

公開`WaterFoamAuthoring.SampleMaterialRelief`を現在のsurface world位置へ一度だけ使う。既存のcoverageとcoverage-premultiplied mean ageを、同じ現在fieldの8 numerical tapsから読み、商微分を含む高さとworld勾配を得る。

```csharp
var relief = WaterFoamAuthoring.SampleMaterialRelief(
    builder, materialCoast, surface.Position,
    new WaterCoastMaterialReliefOptions
    {
        MaximumHeight = .035f,
        AgeFadeStartSeconds = 1.5f,
        AgeFadeEndSeconds = 8f
    }, currentGeometryClock, "tidalFoamTailMaterial");
```

以下で`r`はこのreaderの高さ、`∇r`はworld XZ勾配、`M=.035m`とする。有効なcoverage／mean ageでは`0≤r≤M`である。細部atlasのR／Gを高さへ再読取する処理ではない。

`S(a,b,x)`はclamped cubic smoothstep、`S'`はその同じclampを使う一階微分である。実Sourceは引数順を`depth,start,end`で構築する。

```text
A(d)  = S(.025m, .12m, d)
B(d)  = 1 - S(.18m, .6m, d)
C(d)  = d / (d + .1m)
E(d)  = A(d) * B(d) * C(d)

h     = (r*r/M) * E(d)
∇h    = (2*r/M) * E(d) * ∇r
        + (r*r/M) * E'(d) * ∇d

E'(d) = [A'(d)*B(d) - A(d)*S'(.18m,.6m,d)] * C(d)
        + A(d)*B(d) * .1m/(d+.1m)^2
```

`.1m=M/.35`である。`d≥0`なので分母は正で、有効入力の高さは`0≤h≤M`かつ`h≤.35*d`となる。coverageが小さい尾部は二乗により低くなる。dry、`d≤.025m`、`d≥.6m`、空coverage、年齢fade終了後は高さ0になる。深い水へ尾部reliefを無制限に広げない。

支持のdepth方向の値と一階微分は帯域端で連続する。`d=max(...,0)`がclampされる範囲では`E=E'=0`のため、実Sourceの`∇d`に明示clamp微分を足す必要がない。このC1支持を、bilinear Coast stateのcell境界や全地形・全時刻のC1保証に読み替えない。

`.35*d`はunlifted contact depthに対する上限であり、持上げ前の薄いFilmの表示厚みに対する35%上限ではない。最大3.5cmは保守的な宣言上限で、全支持帯で3.5cmを出す設定ではない。保存foam volume、砕波の体積保存、個々の泡のidentityを表す量ではない。

## 高さ・Normal・Motionを同じGeometryへ接続する

`OceanSurfaceAuthoring.AddWorldHeight(builder,surface,h,gradient)`で現在surfaceのYと二つの接線へ加える。world勾配は各接線のXZとの内積でparameter方向へ変換される。固定格子のchoppy mapでworld勾配をparameter勾配として扱わず、CameraLodの恒等水平mapと混同しない。

incoming contactは既存`OceanSurfaceTemporalAuthoring.ToWorldHeight`の有限・正horizontal Jacobian検査を通る。今回のmodifierはYだけを変え、XZ mapとhorizontal Jを変えない。折れたmapを平坦なsurfaceへ代替しない。

実接線から作られたNormalが同Sun／Sky照明を受ける。別の8-tap material bumpや新しいNormal textureは加えず、泡reliefをshadingへ二重に足さない。既存の細波signed残余とfilterは維持する。atlasの小孔や密度の細部を個々のGeometry孔として彫る処理ではなく、reliefは輸送coverage／mean ageを格子上で再構築した形状である。

Coastは離散stateであり、reliefへ架空の連続時間rateを付けない。現在fieldの空間微分を使い、前成功の実頂点と現在頂点から既存Motionを作る。sample-and-holdの更新、Camera格子のworld対応、新stripの無効化を引き続き扱う。

## 薄いFilmの最終foam appearance

Reference Materialのfresh／stored mean-cohort細部、age応答、union、display gainを10.92から維持し、その最終coverageに実描画位置のdepth応答を掛ける。

```text
renderedDepth = currentRenderedWorldY - exactTerrainHeight(currentWorldXZ)
visibleFoam   = previousDetailedVisibleFoam
                * S(.01m, .07m, renderedDepth)
```

地形は既存`OpticalGround(builder)`のatlas binding／Native関数を共有して読む。Geometryの支持に使うunlifted contact depthとは異なる。最薄1cm以下ではfoam colourのcoverageを0にし、7cm以上で既存のappearanceを全量残す。これは水際のwhite paintを抑える作者応答で、true birth、一般contact、破断を分類しない。厚みgateを掛けてもDepth、triangle、shadow、Motionを消す処理にはならない。

eagerな`WaterSurfaceAppearance.FoamCoverage`のfinite／0〜1 guardを維持する。inactive画素、clear depth、診断経路でもcallbackの契約を弱めない。既存のinactive／clear背景選択、Filmの`SurfaceCoverageFromPosition`と背景compositeも維持する。無効fieldや地形をゼロcoverageへ黙って代替しない。

## 水際へCameraLodの密度を寄せる

CameraLodだけ、Camera offsetを`(0,-14)`から`(0,-2)m`、許されるmaximum cornerを`(-24,-32)`から`(-24,-24)m`へ変える。minimum corner`(-40,-48)`、Snap anchor`(-32,-40)`、64×56m、単一97×97の共有頂点、近／中／遠のcell尺度`.5／1／2`、SmoothCell trackingは維持する。

world Z上限は`-24+56=32m`になる。描画の`CoastalBounds`とSceneのShadow fitが同じboundsを使い、Y側も従来の細波と8cm出生shell＋3.5cm尾部の保守的包絡を維持する。CameraHeightfieldは旧offset／配置範囲を維持する。

Moduleの初期`SnapCamera`と水際代表点`(-2,3)`の診断はCPU配置metadataである。全海岸・全移動frameが最密cellに入ることや、GPUの実格子をそれだけで認証しない。FFTのRepeat、terrainのClamp、CoastのClear domainは固定のまま。新たに届く格子外周でCoastをRepeatして泡を作らない。

## clear背景の遠景海を現在格子へ接続する

初回stage-v1の`DistantSeaSeam`は固定corner`(-32,-40)`、64×56mを使っていた。Camera格子を移動すると、実Geometryの外周と遠景appearanceを始める場所が異なる。後続の`SkyCloudRecipe.cs`候補は、`cameraLattice`が存在するCameraLod／CameraHeightfieldで現在の完了Geometryからcornerを読み、同じ2m幅の接続を評価する。

```csharp
var origin = graph.LoadBufferTexel(
    builder.Buffer("distantSeaGeometryOrigin", cameraLattice.Geometry.Vertices,
        TextureFilter.Nearest), graph.Constant(Vector2.Zero));
```

`Geometry.Vertices`は既存のRetained Rgba32Float numerical bufferであり、最初のtexelは`(position.xyz,normal.x)`を持つ。Tidalのidentity WorldとCamera HeightOnlyではそのXZが実cornerに等しく、Camera Uniformを別に再推定しない。整数texel読取は補間・Mip・UV addressingを使わず、範囲外／非有限recordを既存GPU候補拒否へ接続する。

```text
edge = max(cornerX-pointX, pointX-cornerX-sizeX,
           cornerZ-pointZ, pointZ-cornerZ-sizeZ)
seam = S(-2m, 0m, edge)
```

既存の`tidalDistantSeaSeam`一つをCamera分岐で別signatureへ構築し、Native数を増やさない。cornerにはfinite検査を残す。cornerのdomain／alignment／Historyと現在Geometryのfinite検査は既存producerが担当する。buffer bindingとbase texel読取を一つずつ増やすため、Sky compositeのresource上限を実Cookで照合する。Pass、History、Geometry allocationは追加しない。

現在GeometryからSky compositeへのread依存を宣言する。GeometryはFFT／contact／Coastを読み、Sky compositeを読まないためproducer循環を作らない。Geometryを読み終えるまでの既存同期は実行計画が扱う。

`cameraLattice`がnullの固定Geometryは従来のNative宣言／call／固定cornerを保持する。FFT UVと位相の基準`(-32,-40)`、rayの一回の高さ補正、旧clear Depth／下向きray条件の`When`、opaque geometryの表示は変更しない。遠景海は引き続きclear背景appearanceであり、Depth／identity／Motionや遠景SSR／集光を出力しない。格子移動に対する接続位置の修正を、近景と遠景の波面・色・Normal全体の一致や、一般の非矩形choppy silhouetteの解決に拡張しない。

## 維持する制作予算と残る受理

今回の制作は24作者Pass／4History、Native32／nodes4096／resources8を維持する範囲で行う。既存MaterialRelief readerの8 numerical tapsと4 Native宣言を保持し、追加の尾部reader／Geometry terrain query／8-tap Normal bumpを加えない。appearanceの地形は同atlas／同bindingを使う。後続の遠景接続はSky compositeの既存Geometry buffer read一つを追加する。式変更による実GPU費用がゼロとは宣言しない。

10.92のR密度塊／G小孔のowned atlasとdetail read構成、Foam source／signed flow、coverage／mean age／出生座標／wetnessの輸送、出生shell最大8cmとwet支持`.2〜.4m`、Film transition`.2m`／dry separation`.002m`／coverage`.06m`は変更しない。追加Pass／History／Buffer／Engine APIは不要で、既存保存上限も引き上げない。

初回候補は24入力／16 C#の凍結Sourceと受理済み10.91の19製品を選択する。範囲を限定した値域・積微分・world接線・cold／Clear／invalidの確認と、低いShoreの同clock実画面・移動時の輪郭を別々に受理する。数値確認の件数をFilm筋や参考画質の合格にしない。長期60FPS、完全owned8MiB、全root Build、SDK／NativeAOT／他Target、物理的泡体積、空・太陽・雲の参考品質は別工程である。
