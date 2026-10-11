# 海面の直接Sun・Fresnel接続 v1

2026-10-10、10.97の制作契約。Tidalの公開C#から直接Sunの角度接続とCameraLod限定の解析bridgeを実装した。最終stage-v3の実Cook／720共有Presentと限定数式確認、費用・小さい画質効果・残務は[進捗](../plans/ocean-solar-glint-quality-progress.md)へ記録する。参考画質と安定60は未達。制作順は[参考外観の計画](../plans/ocean-reference-appearance-plan.md)に従う。

## 現在の契約と修正対象

`Pipeline.Reflection`は同じSceneの`DirectSunIrradiance`に、Fresnelを含まないGGXのD／G kernelとgeometry Shadowを掛け、Skyのincident radianceへ足す。反射ray上のCloudを合成し、公開`WaterSceneReflectionAuthoring.BlendIncident`のconfidenceでSSRへ置換する。WaterSurfaceは`IncidentRadiance`として受け、同じshared Normalによる `Fmacro = F(clamp(N·V,0,1))` を反射全体へ一回適用する。Colorの光学項共有・非共有とも同じSchlick式である。

`V = -IncidentDirection` はsurface→eye、`L = SunDirection` はsurface→Sun、`H = normalize(L+V)`。直接Sunのmicrofacet反射は `Fhalf = F(clamp(V·H,0,1))` を必要とする。既存kernelへ単にFhalfを掛けると後段Fmacroとの二重適用になるため、**Solar項だけへ `R = Fhalf / Fmacro` を掛ける**。後段のWaterSurface構成を維持して `Fmacro * K * R = K * Fhalf` と接続する。

今回のTidalはWaterSurfaceOptionsの既定IOR **1.333**を使用している。`F0=((IOR−1)/(IOR+1))²=.020373187842`、`F(c)=F0+(1−F0)(1−c)⁵`。補償と受け側のIORは同じ制作設定から供給し、将来片方だけ変わる重複定数にしない。これは同じSchlickモデルの角度接続を直す候補であり、正確な誘電体Fresnel、全水光学のエネルギー保存を実装した主張ではない。

補償は近景の直接Sun項と、遠景背景海の直接Sun項へ接続する。Sky、Cloudの散乱、SSR、泡の照明へRを掛けない。遠景の固定roughness .18と明示5方向のSky filterはこの候補で変更しない。

## 角度の数値例

以下はCPU doubleの式例で、GPUや実Sceneの全画素の測定ではない。Nは上向き、Sun仰角28度、V仰角は水面からeyeを見た角度。「反対azimuth」はVの水平成分がSunと反対で、cameraからSun側を見る構図である。

| 条件 | N·V | V·H | Fmacro | Fhalf | R |
| --- | ---: | ---: | ---: | ---: | ---: |
| V仰角1度、反対azimuth | .017452 | .250380 | .917448 | .252255 | .274953 |
| V仰角1度、同azimuth | .017452 | .972370 | .917448 | .020373 | .022206 |
| V仰角28度、反対azimuthの鏡方向 | .469472 | .469472 | .061545 | .061545 | 1 |
| 仮定N·V=.02／V·H=.85 | .02 | .85 | .905878 | .020448 | .022572 |

Sun仰角とgrazingだけではV·Hは決まらない。最後の仮定をCoastSun全域へ当てはめない。解像したfacetでN=HならFmacro=Fhalf、R=1となり、正しく向いた輝点の峰を一律暗くする補償ではない。Rは別の角度では1を超え得るため、`Saturate(R)`による減光専用の形にしない。

## 水際・泡と既存の支持

補償はCloud Compositeより前のSolar項へ入れる。現在のCloud透過率をT、SSR置換confidenceをw、Film coverageをc、最終Signal.wの泡coverageをqとすると、既存構成の直接Sunの画面寄与は `c*(1−q)*(1−w)*T*DirectSunIrradiance*K*Fhalf` となる。geometry ShadowはKへの既存の係数として保持する。

cは同terrainと実描画高さの差から得る公開`WaterFilmAuthoring.Coverage`、qは瞬間・輸送済み泡と制作細部を合成した最終coverageである。水際のFilm支持や白い泡の面積はRで変更しない。泡照明、History、Geometryの厚み、接触分類、Film三角形の不一致も修正対象に含めない。

## 制作・数値・予算

LLMは公開の型付きShader／Pass／ResourceとWaterSurface／SSR／Cloud APIから全構成を組み立てる。ゲーム側の直接Sun kernelを置換し、新しい固定Sample用Backend経路やEngine APIを追加しない。24作者Pass／4History、Native32／nodes4096／resources8、既存の保存上限を維持する。

同じ有限unit Normal・V・Lを使用し、既存の `N·L>0` と `N·V>1e−4` のkernel支持を保持する。IOR1.333ならFmacroはF0以上で、分母の任意なepsilonによる光量変更は不要。公開WaterSurface全体はIOR=1も許すが、その場合のF0=0・0/0までこの固定Tidal候補の式で一般化しない。一般化する場合はzero-contrast材質の扱いを別に定義する。

roughnessと消失勾配分散、宣言1/60秒の露光、共通clock、Geometryのsigned残余、shared Normal／Footprint、Temporalの支持は保持する。[細波の時間品質](fine-wave-time-quality-v1.md)の有限帯域近似を、microfacet反射の正確な時間積分へ読み替えない。見かけのSun disk1.2度は投影立体角で正規化した表示設定であり、反射に使う物理Sun径約.536度と混同しない。有限Sunの分散floorはdisk積分へ変わらない。

同Sun・Exposure=1・同clockでTone前の直接Sun、Sky／SSR、WaterSurface後の反射を切り分け、旧式と補償式の積を比較する。鏡方向のR=1、角度依存の増減、reuse／nonreuse、薄膜・泡の最終支持、有限・非負と旧候補保持を対象にする。実画面はPSF前後、Temporal前後も確認し、白帯の改善を未測定の数値例から認証しない。

[Lens PSF](lens-psf-v1.md)の `HDR−fB+f*(PSF*B)` による光の再配分を保つ。Bloom、投影Sun halo、Exposureを増量して補償後の見た目を相殺しない。静止で輝点と暗部が読めた候補だけ短い移動とGPU費用へ進み、機能確認件数を参考映像の画質受理へ置き換えない。

## 候補2：3.2mの解析波による帯域の橋渡し

直接SunのF補償と分けて受理する追加候補。**Reference／Bands／CameraLod／Microfacet**の組合せに限定し、8modeの先頭波長を1.85mから3.2mへ置換する。Sun-only補償は保持し、他の7波長、方向、固定位相、clock、roughness係数、露光設定は保持する。Fixed／CameraHeightfieldのFFT2m開始の構成、Legacy／Coherent／旧Sun反射へ暗黙に適用しない。

先頭modeのraw slope power比率4%を維持する。8modeのraw Σs²約.006122と、独立位相ensembleの勾配分散.5Σs²約.003061を維持する。方向とraw比率を保ち、同位相モデルのcovariance XX／XZ／ZZも保つ。波長変更からgravity／capillaryのdispersionと宣言1/60秒の正確なsinc係数を再計算するため、露光・空間filter後のresolved covarianceやlost varianceまで旧値に固定しない。後者は同じ新係数から更新する。

選択した一つのimmutable spectrumを、公開C#による共通height／gradient／Hessian／固定world height rate、実Geometry、Normal、反射、集光、同Normal／FootprintのTemporalへ接続する。Geometryと岸windowの積微分、集光・Normalのsigned残余 `P−A*G` を保持し、consumerごとに別の3.2m波を足さない。

現在の方向と1.25 Nyquist余裕では、局所Geometryの選択は近3mode／中1modeを維持する。3.2m modeは遠景セルのNyquistも通るので、遠景の「support0」とは説明しない。現在の `gm*middleWindow+(gn−gm)*nearWindow` によりfar windowを0とする作者政策で、**遠景Geometryへの追加0**を維持する。accepted corner、既存C2 windowとその微分、前成功頂点Motionを継続する。これは新しい遠景波面のDepth／Motion接続ではない。

raw heightのL1包絡は既存25mm未満を保ち、局所nearのfiltered height boundは約13.897mmを候補の目安とする。実選択係数から外向きに丸めた高さ・勾配・rate包絡と各support countは、最終候補のInspect metadataへ記録する。包絡内という数値だけで薄膜・水際・動画品質を受理しない。

主FFTは4〜24mのまま。3.2mは2〜4mの不足へ入れる**1本の解析波**であり、局所FFTの復活、連続したFFT帯域／cascadeの実装と呼ばない。診断の分割も `bridge[2,4)=1mode／4%`、`middle[.85,2)=1mode／6%`、`fine[0,.85)=6mode／90%` とする。3.2mを旧middle2mode／10%へ数えたり、band分類から落としたりしない。

追加Texture／Buffer／Pass／Historyを作らず、8mode、近3／中1の評価数と既存Native／node／resource上限を維持する。SSRの拡大や異方性BRDF、広いPSFは同候補へ混ぜない。同clockのF補償単独画像と比較して、大きいfacetと細波の間の輝点分裂が改善した場合だけ移動・GPU費用へ進む。最終stage-v3で実Cookの6IR／19Constant変更、同24Pass／4History・Native32・通常転送0・正常回収を確認した。GPU中央値18.686368ms、近景輝点への効果は小さく白い峰／規則性は残る。現段階は角度契約と有限bridgeの接続であり、参考画質・60fps時間品質・局所FFT復活の完成ではない。


実装入口は `Pipeline.SolarKernelExpression` と `FineWaveRecipe.ActiveRippleSpectrum`。`-SolarReflection Auto|Legacy|Microfacet`、Inspectの `solarMicrofacetFresnel`／`solarGlintBridge`／`fineWaveBridgeModes`／`waterIndexOfRefraction` で選択を確認できる。受理済みProductの実Cook f0はfloat32演算に由来する.020373184で、上の理想doubleの.020373187842と区別する。Legacy author Inspectは新しい4scalar・1metadataを除き同条件の旧結果と一致、LegacyのGPU／IR／pixelsの認証は別工程。
