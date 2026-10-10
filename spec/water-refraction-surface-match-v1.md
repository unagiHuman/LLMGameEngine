# 水面の屈折donor・同じ表面の照合 v1

2026-10-09。`WaterSurfaceAppearance.RefractionDonorSurfaceConfidence`は、既存の同View Depth／ray検査を通したdonorへ、公開C#から追加のconfidenceを与える任意の入口である。既定はnullで、未使用時は旧Shaderの宣言・生成経路を追加しない。実装は[公開helper](../src/Engine.Rendering.Vulkan/WaterSurfaceRefractionSurfaceAuthoring.cs)と[水面合成](../src/Engine.Rendering.Vulkan/WaterSurfaceAppearance.cs)。本書は契約であり、実GPUの確認結果は親工程の台帳に記録する。

## 制作API

`WaterSurfaceRefractionDonorContext`は、Water World位置、同じshading Normalから求めた屈折World方向、fallback光路、Color採取用の`DonorUv`、Depth復元用の`DonorTexelUv`、復元したdonor World位置・linear ViewDepth・device depth、既存の`DonorValid`を公開する。ColorのUVは線形Color採取の座標であり、DepthのUVはtexel中心へsnapした座標である。両者を同一の値として扱わない。

callbackはfallbackの光路・輝度authoringの後にColor builderでeagerに呼ぶ。結果は有限の0〜1であり、既存confidenceへ乗算する。既存の同View・背景Layer・Depth・ray残差検査を緩めず、donorのUVやsignalを変更しない。旧`RefractionDonorConfidence`と両方を指定した場合は両方の倍率を順に適用する。

0を返すとfallback、1を返すと既存confidenceを保つ。1を返しても既存検査が拒否したdonorは使えない。clear／非水面などで`DonorValid`がfalseでも数値contextと結果の有限性は検査する。負値・1超・NaN・Infを無効画素で隠せない。別Shader ownerの式も拒否する。失敗候補を採用せず旧ownerを保持する既存契約を変えない。

## 同じ表面の照合helper

`WaterRefractionSurfaceMatchAuthoring.Confidence(builder, referenceWorldPosition, donor, options)`は、制作側が既知の表面終点を渡す任意のhelperである。Color／Compute builderで使用でき、同じViewの`RenderViewShader.ProjectWithDepth`から参照UV・linear ViewDepth・Validを取得する。追加のtexture採取・Pass・History・Resourceはない。使用時にだけ投影DepthのIR／Capabilityを宣言する。

倍率は、参照位置とdonorのWorld距離、linear ViewDepth差、Color UVと参照投影UVの差、画面端のfadeから構成する。World／ViewDepth toleranceは固定metre値に`RelativeTolerance × max(abs(referenceDepth), abs(donorDepth))`を足す。差がtoleranceの25%以下では1、tolerance以上では0、その間はsmoothstepで接続する。参照投影またはdonorが無効なら0とする。UV toleranceは現在のViewのtexel単位で、Depth採取UVではなくColor採取UVを照合する。

| option | 既定 | 受理範囲 |
| --- | ---: | --- |
| WorldDistanceTolerance | .12m | .00001〜100m |
| ViewDepthTolerance | .08m | .00001〜100m |
| RelativeTolerance | .01 | 0〜1 |
| UvToleranceTexels | 8 | .5〜100 |
| EdgeFadeUv | .035 | .00001〜.25 |

optionはCPUで有限性と範囲を検査する。helperは16個のNative引数へ数値contextをまとめ、World位置の有限性・絶対値100万以内、正のtexel幅、光路0以上、device depth0〜1を検査する。条件の結果が無効でも有限性を先に検査し、失敗はchecked Divideのguardへ渡す。callbackがcontextを参照しない場合も、水面側の別guardが公開contextの有限性を検査する。Native32／Resource8など既存上限は引き上げない。

これは表面の一致を調べるconfidenceであり、first-hit ray tracerではない。制作側のreferenceが同じSceneの表面を表す必要がある。粗い高さ場・上面だけのfield・固定回数のray補正による誤差を隠さない。深い段差・側面・overhang・動的meshを完全に解くものではない。

## 比較と確認

[focused fixture](../artifacts/ocean-quality-stability/surface-focused/README.md)はnull／0／1／.5、同じdonor位置／ずらした参照位置、wrong owner、範囲外・overflow・無効領域での不正値を対象にする。nullの旧Canonical／生成Source比較は旧Productが出力した原本を明示して行う。画像一致・旧候補保持・回収は実行結果で判断し、Source実装だけをpassedと呼ばない。

Tidal Coveの追加field・比較mode・限定は[静的海底の屈折境界](seabed-refraction-boundary-v1.md)を参照する。現時点の目標は二つの異なる表面をblendして石の輪郭を分離させる状況を減らすことであり、Temporalの残像・60FPS・Clearwaterと同じ見た目の達成とは分けて評価する。
