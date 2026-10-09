# 反射方向と粗さによるTemporal appearance response v1

`TemporalAppearanceAuthoring.ReflectionConfidence` は作者が選択した現在／前回のguide Normalとincident unit ray、前回Viewの有効性、**現在のfiltered perceptual roughness**を受け取り、0〜1のHistory重み係数を返す。`EvaluateReflectionConfidence` は同契約の独立double診断である。Pass／Resource／Historyを生成しない。既存Color／Normal confidence、Depth／identity／Motionのdonor判定を置換しない。

`TemporalSurfaceAppearanceContext.MotionContext` はcompositionが既に使うMotion samplerであり、`RenderPreviousViewShader.IncidentDirectionAtUv(graph,motion,HistoryUv)`で同じnearest donor UVの前回成功Camera rayを読む。原点だけ移動した現在World位置から前回視線を推測しない。これは前回geometry／流体の再構築ではない。Cold／cut／有限off-viewの前回rayは`Valid=false`と厳密ゼロを返す。

## 入力・失敗契約

- guideはFloat4/Noneで`(deviceDepth,normalXYZ)`。visibleはdepth `[0,1)`、Normal長さ二乗`.99〜1.01`、背景は厳密`(1,0,0,0)`。両guideを有限／形状検査し、背景はconfidence0。
- raysはFloat3/WorldDirection、valid時は同じunit検査。現在rayは常にvalid。前回`Valid=false`では厳密ゼロだけを許しconfidence0。非finite／非zero invalid rayはcoldでも拒否する。
- roughnessはFloat/None、有限`[0,1]`。所有／意味の不一致はauthoring拒否。動的な不正入力はCompute／Colorのchecked Divideを通して候補GPU guardへ到達する。失敗候補から旧ownerへ値を採用しない。
- Normal選択自体は作者の政策である。detail Normalによるdonor判定を旧geometric Normal判定より厳しいと主張しない。この係数は選択済みguideのaccepted重みを下げるだけである。

## 応答の定義と限界

unit `i,n` の反射方向は `r=i-2 dot(i,n)n`。decoded old unit NormalのEuclidean error boundを`E`とすると、同じincident rayに対する反射方向の誤差は高々`2E`である。`d=max(length(rCurrent-rPrevious)-2E,0)`を使い、量子化のみを真の変化と扱わない。これは前回Camera rayの誤差、geometry誤差、反射先や照明の変化を保証しない。

[Walter et al.のGGX NDF](https://www.cs.cornell.edu/~srm/publications/EGSR07-btdf.pdf)と[Filamentのperceptual roughness規約](https://google.github.io/filament/main/filament.html)を参照し、`alpha=max(roughness,MinimumPerceptualRoughness)^2`とする。NDFの相対半値 `D(theta)/D(0)=1/2` から独立に導出した `sin²(thetaHalf)=(sqrt(2)-1)alpha²/(1-alpha²)` を `[0,1]`へ飽和し、mirror反射方向のchord目安を `w=2sin(thetaHalf)`とする。

応答は`1-smoothstep(FullConfidenceLobeScale*w,RejectionLobeScale*w,d)`。既定scaleは`.5／2`、roughness floorは`.02`、error boundは0。作者はscaleを有限`0<=full<reject<=8`、floorを`.0001〜1`、Eを`0〜2`として宣言する。roughness1の半値なしの場合はwidth2へ飽和する明示制作政策である。

このwidthは**GGX NDFを使うappearance heuristic**であり、完全BRDFの半値幅・energy cutoff・grazingや環境の高周波の保証ではない。GGXの長いtailも、複数反射lobeもこの閾値へ還元できない。previous roughnessは保存／追跡せず、current filtered roughnessだけを使う。材質や非clock構成の更新は既存appearance epochをcoldにする。全品質／全時刻／参考動画／60FPSの受入とは区別する。

## Tidal Coveでの明示選択

`TIDAL_WATER_TEMPORAL=Legacy|FineWave|Reflection`、直接起動の既定はLegacy。ReflectionはFineWaveのColor×Normal応答へ水identity1だけのreflection応答を乗算する。非水の旧Color confidence／HistoryWeight `.56`は維持する。Pack／Resolveの同clock detail Normalとfootprintを一度ずつ評価し、Whenの返却Float4を使ってfootprintをscope外へ渡す。反射描画と同じ現在filtered roughness／Solar角半径を使う。

4 History／24 Pass／Graph96／32 Native／8 Shader Resource／4096 nodeの上限は変更しない。PreviousView ray使用時だけ新IR30／Capabilityを宣言し、LegacyとFineWaveの旧生成IRに新ノードを追加しない。Motion tableのtailは同View metadataの一部であり、新しい全解像度画像ではない。環境設定はScene生成前に固定する。

前View rayの生成は確認対象の`slang-2026.19 / spirv / spirv_1_3`へ限定し、別Compiler／Backend／Profileは`SHADER_TARGET_UNSUPPORTED`で具体的に拒否する。旧ProjectだけのIR21やFoldだけのIR29へこの新しい条件を追加しない。明示Capability profileは`previous-view-ray-v1`を個別に要求する。

限定fixtureは[`artifacts/ocean-quality-stability/reflection-focused/README.md`](../artifacts/ocean-quality-stability/reflection-focused/README.md)。実GPU／moving Sceneの結果は親工程が記録する。Source準備を成功測定や一般Temporal品質と扱わない。
