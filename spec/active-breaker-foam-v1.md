# 活動中の巻き波へ局所化する泡の支持

2026-10-13。Tidal Cove の `SurfPacket Continuous` における制作契約。実画像の受理・参考品質・性能の評価は親工程の記録へ追記する。この文書の数値支持だけで画質の完成を判定しない。

## 修正する原因

旧 `SurfPacketRecipe.AeratedBodySupport` は packet の幅・fade と広い q 帯 `(-1.05,-.40,.20,.65)` を持つが、along-shore lobe density、巻き込みの活動時間、Collapse を含まなかった。Geometry の Fold は phase `1→2.6` で発達し `3.3→4.8` で消え、同じ Collapse によって lip も低下する。その後も広い光学支持が残り、波の内側全体へ白い面を貼る経路になっていた。

さらに Fresh の macro R による大きな孔は、活動中の巻き波を排水後の尾部と同じ穴模様へ変えていた。広い白い面と繰り返す孔の組合せは、泡の立体的な発生・崩れより、波面へ貼った texture として見える。支持の誤接続と細部 texture の役割をそれぞれ修正する。

## 同じ packet の q と clock

[CoastalRecipe.cs](../assets/showcase/tidal-cove/CoastalRecipe.cs) の `ShaderSurfPacketSample.CrestCoordinate` は、`SurfPacketRecipe.Sample` が既に計算した signed q をそのまま保持する。単位は m、正方向は岸側。q は元の sample point・packet phase・曲線・六 lobe の Offset から求める。fold 後の world XZ を逆写像した座標ではない。

property は任意で、旧五引数 constructor 呼び出しを維持する。`ContinuousBreakupRecipe.Sample` も同じ q expression を Packet へ引き継ぐ。q は実座標を調べる診断用にも保持するが、新支持は CrestFoam に含まれる既存帯を使うため、q の欠落を拒否する追加条件を設けない。代替座標や別 clock は推測しない。

`FreshAerationSupport(b,packet,rest,phase)` へは元の `SurfPacketRecipe.Sample` と同じ finite REST point・phase を渡す。Pipeline は GBuffer の SurfaceUv から元の REST triangle を再構成する。泡の age を packet clock に使用しない。Breakup が既に attenuate した CrestFoam を渡すと Collapse を二重適用するため、通常制作入口は元の packet を使う。

## 型付き C# の支持式

`S(v,a,b)` は `u=clamp((v-a)/(b-a),0,1)`、`u²(3-2u)` とする。新支持は次の積である。

```text
T = S(phase,1,2.6) × (1-S(phase,3.3,4.8))
C = ContinuousBreakupRecipe.Collapse(REST.x,phase).Value
FreshSupport = packet.CrestFoam × T × (1-.85×C)
```

`packet.CrestFoam` が既存の q 帯 `(-1.05,-.40,.20,.65)`・幅・packet fade・沿岸方向の lobe density を持つ。追加の狭い Q 帯 `(-.70,-.32,.06,.30)` は重ねない。最初の候補では二重制限によって、元の CrestFoam が存在する肩や前面も消していた。たとえば q=.40 の元の帯は約.583、q=-.85 は約.226だが、追加Qは両方を0にする。これは帯を無制限に広げる変更ではなく、CrestFoamの有限帯をそのまま使う変更である。

T は Fold と同じ活動時間、C は Geometry に使う同じ有限 patch と broad spill の union である。finite の有効入力では全支持が `[0,1]`、最後の keep が `[.15,1]` となる。phase `4.8` 以降の FreshSupport は 0 になる。これは意図的な活動中の光学支持であり、落下後に保存された泡を消す命令ではない。

Graph は公開の型付き C# 演算で構築する。新経路は value-only Ramp と Collapse を使用し、消費しない Gradient・Rate・Impact 式を生成しない。非有限入力を有限値へ塗り替える処理は追加せず、既存の検査を維持する。

## Fresh 細密度と尾部の表示

[Pipeline.cs](../assets/showcase/tidal-cove/Pipeline.cs) の Continuous Fresh は `m.Coverage=FreshSupport` とする。既存 atlas の G を visible Y を含む face chart で `.23m` scale に sampling し、次の bounded な細密度を掛ける。Fresh の大きな形を macro R の孔へ委ねない。

```text
fine = S(G,.62,.78)
P = .85 + .15 × lerp(fine,.84,S(footprint,.015,.060))
OpticalBody = 1-(1-m.Coverage)^6
FreshDetail = OpticalBody × P
```

P は `.85～1`、unresolved 側は `.976` へ寄せる。v47までの `m.Coverage×P` に対し、v48候補は同じ支持内の光学bodyだけを単調な `1-(1-support)^6` へ変更する。これは六層の未解像泡を重ねる作者の光学厚み近似であり、実際の六層Geometry・保存mass・測定した光路長ではない。有効support `[0,1]` でbodyも `[0,1]`、support 0は厳密に0であり、活動支持の外側へtextureで白さを戻さない。現在の depth gate と水際 Edge は別の既存経路として維持する。白幕の再発を抑えられるかは、支持だけでなく実画面で判定する。

保存泡は既存 material transport・age・R/B の排水孔を使う。Continuous の尾部表示へ `S(dot(actualNormal,Y),.35,.80)` を掛け、水平 coast sheet を急な内側／戻り面へ貼り続ける経路を抑える。これは作者による方向の表示 proxy であり、気体領域の判定、落下泡の移送、衝突、保存 mass の消失ではない。閉泡 Mesh はその別 raster・部分水没・照明経路を保つ。

## v48候補：泡の照明だけへ接続する局所凹凸

`Pipeline.cs` 末尾のゲームC# helper `ActiveFoamRadianceRelief` を、既存公開 `WaterSurfaceAppearance.FoamRadiance` callbackへ接続する。エンジンSourceや公開APIの追加は行わない。callbackへ渡される現WorldPosition・検査済みWorldNormal・最終raw coverageはそのまま使い、返すのは既存と同じunpremultiplied LinearColorである。IndependentCoverageの外側合成・Signal・Scattering・診断へのcoverage適用契約は変更しない。

```text
elevated = S(worldY,.20,.55)
exposed = finalCoverage × elevated
broad = normalize(waterNormal + 1.45×Y)
micro = When(exposed>.004,
             foamOnlyNormal(worldNoiseGradient,broad,elevated,.014m),
             broad)
```

これは活動中の高い白波を主な対象にする表示proxyである。ただしcallbackにはfresh支持・qそのものが渡らないため、`exposed`は同時刻の最終coverageと高さによる選別であり、freshだけの厳密な判定ではない。高い残留泡にも入り得る。water Normalそのもの、SharedShading、反射／屈折、WaterLightのcache、Geometry・Motionは変更せず、`micro`を泡の既存Sun cosine／Sky応答へだけ渡す。albedo、wrap、Sun／Sky係数、coverage cavity応答はv45を保つ。光学bodyの変更とは別の接続である。

fieldはworld座標を `.065m` tileで区切り、八cornerのscalar hashをC1 trilinear補間する。各軸 `t=frac(world/tile)`、補間重み `s=t²(3-2t)`、微分 `ds/dworld=6t(1-t)/tile` を公開typed C#で構築する。数値Float3／Float4は`None`、入力座標は`WorldPosition`、入力／返却法線は`WorldNormal`を維持する。法線は独立して正規化し、field勾配から法線方向成分を除く。

```text
gradTangent = grad - broad×dot(grad,broad)
foamOnlyNormal = normalize(broad - .014m×elevated×gradTangent)
```

`Field.Value`はscalar、`WorldGradient`はworld metre当たりの数値勾配である。現在の照明は勾配を使用し、値を新しいcoverageやGeometry高さへ転用しない。これは静的world-positionのfresh appearance fieldであり、material座標で輸送される模様、Cohortの追跡、泡の実高さや体積を表さない。

### Native・View filter・条件付き費用

Native宣言は `tidalActiveFoamNoiseCorner` の1件だけ、八corner呼出を同じ宣言へ送る。各呼出は `float4(frac(p),filteredCornerHash)` を返す。公開 `RenderViewShader.Eye(g)`／`TexelSize(g)` をNative引数として渡すため、footprint用の別Nativeや新しいsampled resourceを追加しない。既登録 `waterSharedShading` の名前lookupは公開されておらず、2回目の同名 `WaterSurfaceShadingData.Sample` は重複宣言、別名はresource増になるため採用しない。

```text
delta = eye-world
grazing = max(abs(dot(delta,n)) / sqrt(max(dot(delta,delta),1e-12)), .13)
fp = sqrt((length(delta)×texel.y×1.04/grazing)^2 + .0001)
resolved = 1-S(fp/tile,.25,1)
filteredCornerHash = lerp(.5,cornerHash,resolved)
```

全cornerのfilterは同じworld point／normal／Viewから計算される。unresolved側の値はmean `.5`、補間勾配は0へ寄る。analytic gradientではこの幅を局所一定として扱い、View filter自体の位置微分を泡の法線へ含めない。これは現Tidal perspective向けのView駆動推定幅であり、既存SharedShadingのfootprintを再読した値ではない。係数 `1.04`、grazing下限 `.13`、最小幅 `.01m` は作者の設定であり、任意FOV／orthographicや全斜面の厳密なpixel footprintを保証しない。

八hash、typed補間・勾配、foam-only法線は `g.When` のbody内で生成する。false側では既存broadを返し、新演算を無条件に評価してからSelectする経路は使わない。Whenの内外へ出るのは返却WorldNormalだけで、内部field expressionは外へ持ち出さない。公開WhenはComputeの同型・同semanticを要求し、このcallbackもColorのCompute宣言である。

追加費用はNative宣言1／最大8呼出、sampled resource・Pass・History・Mesh 0。元Colorの31 Native／8 resourcesに対し32／8を想定し、4096nodes上限は維持する。実Cook後の総node／Native／resource数は親工程の製品receiptを根拠に確認する。body条件はpixelごとの実行を減らすが、Build/Cook時のnode容量を減らすものではない。

### 時間品質と受理範囲

`exposed>.004` はbinary branchであり、その直上では `elevated×.014m` の凹凸が作用するため、閾値を横切る瞬間の照明段差は残る。最終coverageが小さい画素では寄与も小さいが、時間品質の証明にはしない。hashはworld固定なので、移流する泡に同じ模様が付着する契約はなく、camera移動・world field上の移動・filter変化による見え方を実動画で確認する。C1のcell接続はC2接続や時間AAの保証ではない。

Source監査ではBuild／Cook／GPU／数値fixtureを新たに実行せず、semantic／条件scopeを読み取り確認した。その後、親工程がv48の実GPUを近景360／全景240Presentで確認し、旧macro孔の除去と白bodyの回復、泡限定の細部応答を局所受理した。実Colorは1570nodes／32Native／8resources、Signalは1799／30／8、24Pass／4Historyを維持。通常画像転送0、閉runの全資源回収を確認した。NoProfileで性能は未計測、棒／枕状の輪郭と自然破断・参考品質は未達である。[実結果と保存点](../plans/active-breaker-foam-progress.md)を参照する。CPU近似crest Mesh、新Geometry、engine/API拡張は今回へ含めない。

## 維持する範囲と限界

旧 Off／Curved／Breaking の泡選択、旧 `AeratedBodySupport`、水 Geometry の Position／接線／rate／Bounds／Motion、保存 foam source・transport・History は変更しない。新支持だけで Native・resource・Pass・History を追加せず、既存の atlas と制作構成を利用する。

独立した泡体積、落下中の gas／空洞、spray、泡内部の自己遮蔽・気泡間の Shadow は未実装。既存の Scene geometry Shadow と区別する。新支持は光学上の有界な制作 proxy であり、流体や気泡 solver、裏側の実光路、全時刻の参考品質を実現した契約ではない。見える高い波形にはFFT／runupも加算されるため、全ての見た目の crest が q=0 や packet の泡源に一致する保証はない。q診断のPNGも saturated なencodingと表示変換を通るため、画像の色だけから実qを厳密に採寸しない。追加Q除去後の白さと、広い白幕の再発の有無は実画像で確認する。

[独立数値 mirror](../artifacts/shoreline-quality-20261012/fresh-aeration-support-mirror.py) は現在の value 式を別の scalar 演算へ写した参考検査である。旧狭いQ候補の91 checksは親工程が確認した履歴であり、現在の候補の検証へ付け替えない。現在の候補だけを限定実行し、94 checks、support min 0／max 1、phase 6.6 の support 0、活動中の q=-.85／.40 の肩の支持約.226／.583を確認した。これは実 C# の Graph／Cook／GPU 出力の検証と同一視しない。実 GPU と参考画像への到達度は親工程が別に記録する。
