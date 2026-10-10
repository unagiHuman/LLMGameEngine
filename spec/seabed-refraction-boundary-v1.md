# 静的海底の屈折終点・画面境界 v1

2026-10-09のTidal Cove制作。公開`WaterSurfaceAppearance.RefractedFallbackOpticalPath`と`FallbackRadiance`を同じColor Shader builderへ接続する。エンジンの固定Pass列や別Scene producerを追加せず、同Sceneの砂と53個の静的な海底石を画面外のbaselineへ参照する。実装は[RefractionRecipe](../assets/showcase/tidal-cove/RefractionRecipe.cs)。代表GPU・性能・画質の確定結果は親工程の進捗へ記録する。本書は実装契約で、確認済み結果ではない。

## 同じ制作データからの参照

`TidalCoveScene.SeabedStones`のimmutableなId、mesh variant、World、BaseColorを、実描画instanceとCPU lookup Bakeが共有する。`AppearanceAssets.CreateRock`の実triangleとsmooth normalをWorldへ変換し、上面の高さをXZ格子へrasterizeする。海底の高さは描画Geometryと同じ`WorldTerrainHeight`を基準にし、その上の石の高さ差を記録する。砂・石のalbedoは、同owned Textureと同world projectionを使う`SampleGroundAlbedo`から求める。

Lookupは512×256のRGBA8 Data Texture、524,288bytes、mipなし／linear／clamp。左256×256はworld X/Z `[-8,2]×[-8,2]m`の静的上面で、1cellは約3.91cm。RGBはlinear radianceを4で割った値、Aはterrain上の石の高さ差を1mで割った値を保存する。各値の範囲・有限値をBakeで検査し、上限超えやdomain外の石を拒否する。高さ差の量子化は約3.92mm、linear RGBの量子化は約0.0157radiance。RGBには同Sourceの直接Sun、baked diffuse skyと、上面fieldから32×0.08m以内の静的なSun遮蔽を適用する。右側の64×64領域は、同sand Textureの明示LOD2をlinear値で保存する。

右側のtexel origin `(256,96)`には、同`WorldTerrainHeight.Save()`の32byte headerを除いたexact RGBA float-byte knot blockをrow単位でコピーする。現在は97×97、対応上限129×129で、sand領域と重ならない。`WorldTerrainHeightAuthoring.BindAtlas`からGeometry／Coast／屈折／caustic投影のterrain読者を同owned atlasへ接続する。公開readerはtexel中心を読み、packed float bytesを復元してから従来と同じ三角形補間を行う。float byteの補間・再量子化は行わない。静的sceneが同じatlasを保持し、同じasset hashのTextureを共有してScene Graphのunique textureを1個減らす。追加のnumeric bufferや予算上限変更はない。

## 光路と色

光路callbackは現在のshading normalからエンジンが求めた正規化Snell方向を受け取る。最初にwater pointのtop heightから距離を求め、そのray上のXZで4回の有限な高さ補正を行う。距離は`[0, maximum]`へ制限する。`r.y>=-0.02`のclear／inactive pixel等はmaximumを返し、zeroや正方向の分母で発散しない。共通terrain readerと同lookupを同Shader owner内で再利用する。

Radiance callbackは水面pointのXZを直接使わず、その光路callbackで確定した同じray終点をSampleする。宣言順は光路→radianceで、同builderのtrace cacheを参照する。別builderの値を渡さず、光路未宣言のradiance呼出しは明示失敗する。Lookup domainの端0.12mで石高さとradianceを同じweightで砂へfadeする。Domain外では同ray終点のterrain normal、同Sun／Skyと同砂tileを使う。取得したRGBはwater absorption前のlinear radianceで、公開のfinite／nonnegative／HDR上限guardを維持する。

画面内のaccepted donorは従来の実Depth／Color／ray confidenceを維持する。公開`WaterSurfaceAppearance.RefractionDonorConfidence`をopt-inし、同Snell rayの確定fallback終点を現在のCameraへ投影する。終点が画面外なら追加confidenceを0、画面内なら端0.035UVのsmoothstepを返し、従来のconfidenceへ乗算する。Signalが投影失敗時に同UV donorを保持しても、この参照rayのconfidenceは画面端で連続して0へ減る。UVの境界でoptical radianceをworld baselineへblendし、UVや光路を混ぜない。通常の画像readback、追加Pass、History、別processは増やさない。既存の`fallbackSand`を`fallbackSeabed`へ1 resource置換するため、Water Colorの8 resource上限を維持する。

`WaterSurfaceRefractionDonorConfidence`の制作callbackはColor builder、WorldPosition、現在の正規化・RefractionStrength混合済みWorldDirection、authoring後のfallback optical pathを受け取る。返値は同builderのFloat／None、finite `[0,1]`。inactive／clear pixelを含めてeagerに評価し、checked Divideと範囲guardを通す。不正値を隠すsaturationは行わず、完全候補を拒否する。追加confidenceは既存のdepth／ray検査を緩和できない。default nullは旧グラフ・Shader IRを維持する。

## 限定範囲

これはcameraに依存しない静的海底appearance参照である。53石以外のoutcrop／pier／5個の大きなsubmerged rock、overhang、側面の一般ray hit、underside、動的caustics、点光源、完全PBR／全Shadowとの一致を記録していない。RGBの明示LOD2はGPU derivativeの推測ではなく、static照明とtop fieldの低解像度近似をaccepted画面へ混ぜる。4回の高さ補正は一般形状のfirst-hit保証やray traversalではない。Geometryの外縁、連続水中視点、全遮蔽物のoffscreen復元は別工程。

同Sceneで素材・石・Sunを変更した候補はlookupを再Bakeする。受理済み旧ownerのlookupは変更せず、候補成功時の一括交換に従う。完全owned保存の既存8MiB展開上限、24Pass／4History、32Native、4096IR、8Shader resource、256MiB numeric budgetは引き上げない。Lookupの追加保存費用と候補準備費用を、通常画像転送0やGPU代表passedへ置き換えない。

## 屈折だけの明示Baked height候補

`TIDAL_REFRACTION_HEIGHT=Exact|Baked`は制作Sceneを生成する**前**に固定する。null／空／Exactは従来のexact triangle terrain＋256²stone-height fieldを使い、未知値を拒否する。Bakedは近似を受け入れる明示選択であり、既定にしない。Sceneのlookupはimmutableなlazy cacheなので、同じSceneの生成後にenvを書き換える切替はサポートしない。設定変更には新Sceneによる完全候補のBake／Cookと成功後の交換を要する。Exactでは予約領域へ書き込まず、従来のAtlas bytesと高さShader入口を保つ。

Bakedの追加fieldは同Atlasのtexel `(384..511,128..255)`、128²。world X/Z `[-8,2]²m`を7.8125cm cellで扱い、既存256²fieldの2×2 sampleを平均する。平均前の各sampleは同exact terrain高さ、既存A8 stone-heightの量子化値、domainの0〜0.12m fadeを使う。海底mesh全体を新しい128²へ再rasterizeする処理ではない。完全immutable terrainの宣言Min／Maxと全256²source高さをfinite・`[-8,4]m`で検査し、範囲外を拒否する。Exact terrainのfloat-byte blockは変更せず、現在97²との非重複を維持する。Baked時は横129knotsが予約rectへ重なるため具体的に拒否し、Exactの従来129上限は保つ。owned Textureのextentと524,288bytesは増やさない。

高さcodeは`roundToEven((height+8)/12*65535)`をR高位／G低位へ保存する。Data／Linear／Clamp／mipなしで、linear sampleの復号は`(R*256+G)*255/65535*12-8`。RGBのsRGB変換を適用しない。B=75／A=255のencoding markerを全128²texelへ保存し、Shader宣言前にextent・ColorSpace・Filter・Address・mipと全markerを検査する。16bit knot量子化の間隔は約0.183mm、丸め誤差は最大約0.092mmであるが、平均・補間の空間誤差の上限ではない。小さい石の頂点や急な縁は平滑化で高さを失い得る。

`RefractionHeight`はColor／Computeだけへ接続し、fallback光路の最初＋4補正の高さ読取りを置き換える。caustic投影の`SeabedHeight`、radianceのexact terrain gradient、DonorConfidenceと同View donor検査は従来のまま。Native1個のpacked recordでpointの全XYZ finite、絶対値1,000,000以内、signed domain端距離、smooth weightとtexel中心までclampしたsafe UVを求める。record全成分を公開checked Divideへ通してからBoolへ縮約する。domain端距離0.08m以下／外側はExact、0.24m以上はBaked1sample、間だけsmoothstepで両方をblendする。公開Whenのfallbackはeagerなので両fallbackを0にし、Exact readerを常時fallbackへ置かない。不正assetやpointをinactive branchの内側に隠さない。

新しいResource・Pass・HistoryやBackend分岐は増やさず、同`fallbackSeabed` bindingを共有する。Bakedは公開When／成分取得のIRを使うため、実WaterColorのNative32／4096node／8resourceを全候補Cookで検査する。OpticalTerms等の別opt-inと組み合わせた容量超えを暗黙にLegacyへ戻さない。単独height IRだけでは全WaterColor容量を保証しない。

限定[CPU／IR fixture](../artifacts/ocean-time-glare/height-focused/README.md)は、全cellの中心・端・subcell、実53石の頂点／edge付近とdomain bandで、同Exact readerに対するmax／RMS／biasを記録する。CPU helperは事前検査済みimmutable atlasを入力する参照であり、GPUのhardware linear補間精度や全世界の誤差上限を証明しない。誤差・石の屈折輪郭・時間品質とWaterColorの実費用を親工程で比較し、品質が不適切なら採用しない。全Scene・全時刻のfirst-hit保証、参考動画品質、安定60FPSの完成とは区別する。

## 大きな海底石と表面照合の明示候補

上記の53石だけを記録する構成は`TIDAL_REFRACTION_BOUNDARY=Legacy`として保つ。null／空もLegacyであり、既定を変更しない。`SurfaceMatched|DonorOnly|WorldOnly`は、追加の広域上面fieldと公開[donor表面照合](water-refraction-surface-match-v1.md)を使用する比較候補である。未知値を拒否する。Sceneの生成前に設定を固定し、生成後のenv変更による同じimmutable lookupの再利用はサポートしない。

| mode | 追加donor倍率 | 広域field |
| --- | --- | --- |
| Legacy | 旧fallback終点の画面端confidence | なし、旧atlas bytesを保持 |
| SurfaceMatched | 同じ終点と現在donorのWorld／ViewDepth／UV照合 | あり |
| DonorOnly | 1。既存Depth／ray confidenceは維持する | あり |
| WorldOnly | 0。屈折背景をworld参照へ固定する | あり |

DonorOnlyという診断名でも、既存検査に失敗したdonorを採用する意味ではない。WorldOnlyでも水面のFresnel・反射・吸収は既存の構成を保つ。追加倍率はoptical radianceの選択に作用し、二つのUVや光路を混ぜない。SurfaceMatchedでは旧callbackをnullにしてrich-context callbackへ置き換え、旧端検査と新照合を余分に重ねない。

`TidalCoveScene.SubmergedStones`は既存の大きな5石のId・3種類の実mesh・World・Materialをimmutableに宣言する。実instanceとBakeが同じrecordを読む。53石・既存terrainを移動せず、5石のgeometry、transform、material、object順序、Shadow宣言も保つ。旧lookup外のZ=-10／-14mにあるこれらを、広域fieldへ追加する。

広域fieldは同512×256 Atlasのtexel `x320..511/y0..95`、192×96で、world X/Z `[-12,10]×[-16,-7]m`を扱う。cell幅はX約11.46cm、Z約9.375cm。既存のsand `x256..319/y0..63`、terrain float-byte `x256..352/y96..192`（現在97²）、Baked height `x384..511/y128..255`と重ならない。旧extent・asset byte数・GPU binding数は増やさない。Legacyではこの予約域は旧ゼロbytesのままである。

実triangleを上面へrasterizeし、同albedo／Sun／SkyでRGB radianceをBakeする。RGBのscaleは4、Aのterrain上の高さ差は最大2mで、1mの旧fieldへ無条件にclampしない。有限性・transformの非特異性・normal・完全domainへの5石の包含・全cellのradianceとliftの範囲をCPUで検査し、範囲超えを拒否する。A8量子化の間隔は約7.84mm。既存256²近景fieldが内側で優先し、広域fieldはその外側を補う。広域の端0.24mで高さとradianceを連続してterrainへfadeする。

fallbackの初期＋4回補正、causticのreceiver高さは同じ広域fieldを参照する。Baked heightの近景128²は従来のまま、近景domain外のExact経路は広域追加を参照する。radiance gradientは同terrainから求める。追加fieldも静的な上面・低解像度のLambert参照であり、動的caustics、完全PBR、実Shadow全体、overhang／側面のfirst hit、一般Sceneの遮蔽物まで一致させるものではない。CPU準備費用、追加texture採取、実Shader上限と時間品質を親工程で確認する。

比較では同Product・同Scene・同Camera／時刻条件を揃え、Legacy／SurfaceMatchedの画面と、DonorOnly／WorldOnlyによる光学分離を確認する。石の輪郭に不一致が残る場合はfieldの空間近似、固定回数のray補正、線形Color donorとDepth texel、照明差を分けて判断する。単一CaptureだけでTemporal残像やちらつきの改善は認証しない。

### 大きな石の側面での参照モデル信頼政策

SurfaceMatchedだけへ、5個の大きな石でtop-height参照を適用しない範囲を追加する。同じ`SubmergedStones`のimmutable Worldと`CreateRock`の全world頂点から各石のXZ AABBをCPUで求める。固定のworld座標を手入力せず、頂点の有限性・絶対値100万以内・非空の正のboundsと5個のsnapshotを検査する。このboundsは保守的なモデル適用範囲であり、物理collisionや新しいray tracerではない。

現在donorのWorld位置またはfallback終点がいずれかのAABB内にあるとき、追加の表面照合倍率を1にする。top fieldは側面・undersideのfirst-hitを表せず、誤った参照終点との差で実donorを拒否し、異なるfallback輪郭を混ぜ得るためである。AABB外側の0.24mではsmoothstepで元の表面照合へ戻す。距離はXZのsigned box距離に使う最小軸距離で、各AABBと両endpointの最大を採る。world／ViewDepth／UVの照合toleranceは変更しない。

元の公開matchを先にeagerに評価し、その結果と両endpointのfinite／rangeを1個のNativeで検査してから、`lerp(match,1,modelAmbiguity)`を求める。最終checked DivideとCoreの全context検査を保持する。倍率1は既存のstrict Depth／ray／donor confidenceを維持するだけであり、既存検査に失敗したdonorを採用しない。invalid matchやinactive contextの不正値を1で隠さない。Legacy／DonorOnly／WorldOnlyは従来のまま、追加Pass・Texture・Resource・Historyはなく、実WaterColorの31 Nativeへ1個を加えて既存32上限内を目指す。実Cookで上限を判断する。

この制作政策は、offscreenの側面／overhangを復元しない。AABBにはtopを正しく近似できる部分も含まれ、そこでも追加matchを使わない保守的な選択である。画面外や既存donor拒否では引き続き静的fallbackの形状／照明差が残る。画像で分離輪郭が減るかは同じCamera・時刻の親比較で判断し、first-hit品質・Temporal・60FPSの完成とは区別する。[政策と比較原本](../artifacts/ocean-quality-stability/donor-top-reference-policy.md)。
