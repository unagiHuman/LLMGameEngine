# 海Sceneの積雲body・縁の照明契約 v1

2026-10-10。Tidal Cove 10.95の初回制作。雲のbodyと縁の細部、同じ太陽による明暗差、共通medium内のView積分精度を調整する。実装根拠は[凍結stage-v8](../artifacts/ocean-cloud-edge-quality/stage-v8/freeze.json)の`AtmosphereAppearance.cs`／`Scene.cs`／`Pipeline.cs`／`SkyCloudRecipe.cs`／`Module.cs`／`run.ps1`である。実施結果と画質所見は[制作進捗](../plans/ocean-cloud-edge-quality-progress.md)、限定Runtimeの原本は[summary-v8](../artifacts/ocean-cloud-edge-quality/summary-v8/summary.json)を参照する。CPU Inspect、実Runtime確認、制作品質の受理を区別する。

stage-v1／v2の滑らかな塊や面状の見た目は画質未受理。旧`summary-v1`のpassedはRuntime確認である。stage-v3のray clip試作は候補準備中の`SHADER_SEMANTIC_MISMATCH`、stage-v4は実候補準備中のShaderCompiler `0xC00000FD`（stack overflow）で失敗した。stage-v5の実画像には雲間の虫状の筋が現れ、weather group包絡によるsample配分を画質未受理として廃止した。各原本を保持する。stage-v6はCPU Inspectのみ、stage-v7は同じ制作実装に対するModuleのstep metadata修正である。stage-v7実Profileの雲transport中央値9.839632msを受け、View32は既定として費用未受理とし、stage-v8では明示品質へ分けてBalancedを16／8へ戻す。

最終workspaceはPipelineの改行形式だけを作業前へ復元し、[stage-v9](../artifacts/ocean-cloud-edge-quality/stage-v9/freeze.json)へ保存した。実GPUはstage-v8の原本を維持する。全24入力の改行正規化一致とCumulus／Legacy CPU Inspectの完全一致を[同値照合](../artifacts/ocean-cloud-edge-quality/source-equivalence.json)へ記録し、形式復元後のGPU再実行は行わない。

## 選択と従来分岐

`run.ps1 -CloudAppearance Auto|Legacy|Cumulus`、または`TIDAL_CLOUD_APPEARANCE`で選ぶ。未設定／空／`Auto`はReference Coast QualityのSurfaceで`Cumulus`を選び、それ以外は`Legacy`になる。明示`Legacy`／`Cumulus`はその指定を使い、不正な値は具体的に拒否する。

Legacyは従来のworld軸noise、`.034/.10/.19` per metreの三帯域、従来density bodyとbox、HG anisotropy `.55`、Sky mean fill `1.0`を保持する。Sceneのasset hashにはCumulusの場合だけ実装versionの`cloud-cumulus-v8`と帯域・tight supportのtagを加え、Legacyの従来hashを保持する。Cumulusへ既定解決するReference Surfaceの見た目は変更対象であり、全条件の旧画面一致を主張しない。

## 固定world密度

既存の9 ellipsoid lobeを一つの`CloudPuffs`定義へ共通化する。densityの形を決める元boxはworld座標で`(-80,16,-180)`〜`(80,56,-20)`m。三つのweather groupそれぞれで3 lobeの正の支持を加え、そのgroup間の最大値を`shape`として使う。lobeの配置・半径とheight／XZ edge profileのworld座標は元boxから計算し、今回変更しない。

Cumulusの積分用mediumだけを、同じ9 ellipsoidのsupport unionを包むAABBへ狭める。元boxを`Bmin/Bmax`、正規化された各lobeのcenter／radiusを`ci/ri`とすると、`Ci=Bmin+(Bmax-Bmin)*ci`、`Ri=(Bmax-Bmin)*ri`、`mediumMin=min(Ci-Ri)-.05m`、`mediumMax=max(Ci+Ri)+.05m`である。概数は`(-48.85,17.55,-175.25)`〜`(57.65,52.85,-71.15)`m、高さ約35.3m。実値はSourceのfloat計算に従う。これは矩形の積分領域であり、9形状を一つの塊へ埋める処理ではない。

View、Reflection、to-Sun LUTはこの同じtight mediumを使う。密度factoryの形は元boxに固定し、tight boxでlobeを縮小・移動しない。空領域を積分／LUTの範囲から除き、既存のsample数を支持領域へ配分する。

Cumulusの三つのvalue-noise latticeは`.024/.13/.26` per metreを使う。全帯域に同じ固定直交基底を適用し、Cameraやrayごとにnoiseを回転しない。

```text
u = .80*x + .60*z
v = .36*x + .80*y - .48*z
w = -.48*x + .60*y + .64*z
noiseAddress = (u,v,w)*frequency + bandOffset
```

hashとsmoothstep補間は既存の手続き型value noiseを使う。新しいtextureを生成・参照する方式ではない。以下の`S`はクランプした三次smoothstep、`low/medium/high`は三帯域のnoise値である。

```text
edgeSupport = 1 - S(.15,.9,shape)
body = S(0,.65,
    .70*min(shape,1.4) + .45*(low-.5) + 1.15*(medium-.5)
    + .70*(high-.5) - .18 - edgeSupport*(.05 + .22*(1-high)))
density = S(0,.22,shape) * body * baseProfile * topProfile * xzEdge
```

三帯域でbodyを彫り、追加の縁の侵食を`edgeSupport`へ局所化する。highはbody項と既存height profileにも使うため、highの影響をsilhouetteだけに限定した契約ではない。既存の下端・上端height profileとXZ box端のfadeを保持する。

Cumulus／Legacyとも既存のlobe group Nativeで`max(0,1-dot(relative,relative))`をgroupごとに加える。hash plane／noise／lobe group／densityの4 Native宣言を維持する。試作の公開Dotによるlobe置換とray offset Nativeは最終候補から除去する。

有効なpointでは各支持の積によってdensityを`[0,1]`に保つ。lobe支持がない領域ではdensityは0で、三帯域noiseの評価を公開`When`で省く。最終point guardは省略せず、各成分の絶対値`≤1,000,000m`を要求する。NaN／Infinity／範囲外はNaN sentinelで既存の出力検査へ伝え、正常な空のdensityへ置き換えない。

## 共通mediumでの積分

View／Reflection／to-Sun LUTは全9 supportを包む同じglobal tight mediumを使う。従来の公開`VolumetricCloudShader`によるlayer交差と積分へ戻し、rayが交差するweather groupの組合せに応じて入口・出口・sample配置を切り替える処理は入れない。`ClipToWeatherGroups`本体と全呼出し、専用RayOffset／checkedLengths／専用outline指定は除去する。

密度の有限性と既存layer／ray検査を保つ。既定BalancedはView16／Reflection8。Viewの積分stepだけを増やす比較には`run.ps1 -CloudQuality VisibleHigh`、ViewとReflectionの両方を増やす比較には`High`を明示する。step増加は有効区間内の数値積分精度の制作選択であり、alias防止や速度改善の保証ではない。

## View・Reflection・照明LUTの共有

Pipelineの生成時に`AtmosphereAppearance.CreateDensity(scene.Cloud, scene.CumulusAppearance)`を一度呼び、一つの`VolumetricCloudDensityFactory`を保持する。同じfactoryをView transport、Reflection ray、to-Sun lighting LUTへ渡す。Cumulus factoryは元shape box、Legacy factoryは従来medium boxを選択とともにimmutable snapshotとして捕捉し、Shader builderごとに同じdensity宣言を作る。densityや積分用mediumの変更はLUTと全consumerを含む候補全体の再制作として扱う。

公開`VolumetricCloudShader.Integrate`／`VolumetricCloudLightingLutAuthoring`／`VolumeTransportAuthoring`へ型付きC#で接続する。Cumulusでも既存のBeer-Lambert transport、extinction `.18/m`、single-scattering albedo `.97`、Coverage `.85`を維持する。雲の太陽方向・SolarIrradianceはSceneの同じAtmosphere／Sunから供給し、LUTによる雲内部のto-Sun透過を使う。

CumulusのHenyey-Greenstein anisotropyは`.68`。同じowned Sky radiance cubeの立体角付き平均を、solar discを含まないSky近似として求め、明示係数`.4`でambientへ渡す。ViewとReflectionは同じambientを使う。これは遮蔽なしの等方Sky fill近似であり、雲のmultiple scatteringや正規化した複数phase lobeを解く処理ではない。

## 固定予算と今回の限界

`CloudQuality`／`TIDAL_CLOUD_QUALITY`の解決はCumulus／Legacy共通で、次のstep数を使う。不正な品質名は具体的に拒否する。

| 品質 | View | Reflection | 選択 |
| --- | --- | --- | --- |
| Balanced | 16 | 8 | 既定 |
| VisibleHigh | 32 | 8 | 明示 |
| High | 32 | 16 | 従来の明示品質 |

Viewは既存の半解像度transportとDepth対応upsample、最大ray距離220m。to-Sun LUTはretained `16×16×32`／Sun16 stepsを維持する。global tight boxに応じてLUTのworld cell幅とrayの有効区間は変わるが、LUT texel数は増やさない。密度fieldは静的で、別のCloud Temporal Historyを追加しない。

通常構成の24作者Pass／4History、Native32／nodes4096／resources8の既存上限を維持する。新Engine API／Backend／保存schema／texture／Pass／Historyを追加せず、凍結manifestの19 Engine／Live製品を完全hash一致で再利用し、Engine Buildを行わない。

stage-v8のBalancedを実CoastSun・Moving・Profile720 frameで確認し、Camera719変更、通常画像readback／CPU転送0、24作者Pass／4History、資源回収を記録した。producerの`peakAllocationBytes`は859,700,048bytes、終了時のlive資源と確保bytesは0である。このピーク値を保存owned容量やShader Native宣言数の予算と混同しない。

warmupとCapture frameを除いた632件の実Profileでは、雲transport中央値1.588912ms／p95 2.773856ms、全GPU stage中央値19.227648ms／Draw wall中央値23.06905ms。GPU stageは共有publication copy／Presentを含まず、Capture近傍の影響も残り得るため、安定60FPSの証明ではない。VisibleHigh／HighのView32は明示の費用増加を伴う選択であり、Balancedと同費用とは主張しない。

実View16画像はbodyの改善を部分的な制作単位として受理するが、16-stepの帯とLUTの面状の見え方が残る。帯域や積分領域、step数を調整してもalias防止を保証することはできない。雲の銀色rim、細かい縁の時間安定性、反射との見た目の整合は引き続き制作対象であり、参考映像のCloud品質、Cloud Temporal、multiple scattering、一般Target対応、安定60FPSの完成を認証しない。
