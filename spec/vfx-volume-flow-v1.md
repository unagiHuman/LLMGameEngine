# 有界の炎体積と煙の解析流れ

2026-10-09。公開C#の一般Volumeと粒子Shapeを組み合わせる初回範囲。Windows CoreCLR／HDR Forward／GPU1の検証結果は[専用進捗](../plans/vfx-volume-flow-progress.md)でSource／Productごとに記録する。

## Volume

`BoundedVolumeAuthoring.Build(composer,id,input,depth,options,medium)`は通常のCompute積分とHDR Color合成の2Pass、Render extentのRGBA32F Buffer1個、追加History0。Backendに炎の種類を追加しない。`BoundedVolumeOptions`はworld軸に沿うellipsoidのCenter／Radii、8または16のmidpoint step、MaximumDistance、初期Clock／Amount。Centerは±1,000,000、Radiiは.001〜1,000、距離は.001〜1,000,000、時刻は0〜86,400秒、Amountは0〜1で有限値を検査する。

ゲームの`BoundedVolumeMediumBuilder`は資源／Uniformを一度宣言し、`ShaderBoundedVolumePoint`を受ける式のfactoryを返す。WorldPosition／LocalPosition／RayDirection／Distance／StepLengthから、非負のExtinction（逆metre）とLinearColorのEmissionPerMetreを作る。式は既存Compute Foldの1bodyとして保持する。CLR callbackをGPUのstepごとに呼ばない。

同Viewのnear planeを始点とし、opaque DepthまたはMaximumDistanceまでのrayとellipsoidの共通区間だけを積分する。内部Camera・near clip・orthographicも同じ区間を使う。recordは関連付け済み線形RGBとtransmission。segmentではBeer–Lambert減衰と、その区間内で一定とする発光を積分し、Extinction0の純発光も扱う。miss／区間0／Amount0はrecord(0,0,0,1)、合成は入力RGBAをそのまま返す。alphaは変更しない。負／非有限の媒体は検査対象の非有限値へ伝播させる。

`composition.WithValues(time,amount,current?)`を`IntegratePass.Id`へ通常の値更新として渡す。Clockは明示HistoryClockUniform、Amountは通常Uniform。GPU checkpointを保存しない。一般複数View、動的bounds、光線の屈折、散乱の多重反射、流体／燃焼solver、体積のMotion／Temporalは今回の範囲外。

## 粒子のCurlFlow

`GpuBillboardShapeOptions.CurlFlow`はopt-inの`GpuParticleCurlFlowOptions`。World WindVelocity（各成分±2m/s）、CurlAmplitude（各成分±.5m）、SpatialFrequencyPerMetre（.1〜64rad/m）、FrequencyHz（0〜8Hz）を検査する。出生座標は±1,000,000m、出生時刻0〜86,400秒、経過0〜60秒。

出生位置に評価したsine vector potentialのcurlを、出生時刻と現在時刻の差として足す。出生では変位0、Windは経過に比例する。birth座標に関するcurl displacementの発散は0。これは出生点での解析変位であり、動く空間のvelocityを反復積分するfluid advectionではない。既存ballisticとswayに加え、現在と前のshapeを同じ式から再構成する。追加History、通常の粒子readback、CPUの粒子ごとの更新を増やさない。

各axisの絶対変位上限は`abs(wind)*lifetime + 2*(他2axisのabs(amplitude)の和)`。既存rotation/aspect/size/swayのCameraを含むBoundsへ足す。GPU current／previous shape、global sort、生成verticesに同じcenterを渡す。高い座標・長い時刻におけるfloat32の位相精度は有限の芸術的応答であり、任意精度を保証しない。

nullは旧生成Shaderを保持する。共有Effectのstrict JSONはFlow使用時だけschema2へ進み、全Shapeにnullable curlFlowを保存する。旧schema1のfieldとwrite順は保持。schema2の新recipeもclock／epoch／有限操作をowned保存し、coldでは同じ出生と解析軌道を再生成する。

## Campfireへの接続

旧`CampfireLabScene`の標準constructorとrecipeを比較用に維持し、Live Moduleでvolume／flowを明示選択する。炎固有の密度／色式はSampleに置く。体積炎を使うときは従来の炎spriteを無発光／opacity0とし、clock／Stop残り寿命と局所光の制御は有限Emitterから引き続き得る。

順序はForward→透明Temporal→Volume→Heat→Bloom→Target Tone。既存raw View guardと4Historyを保ち、21Pass／15Compute／20Buffer。新Sampleは16step、128×128／16frameの煙atlas、wide Bloom32pxを選ぶ。64px／9tapの疎な光点は実画面で16px周期の格子に見えたため、Sampleの選択を32pxへ調整した。旧recipeのwide64は保持する。

体積recordを追加する1080p構成は、既存の公開StorageBudgetで128MiBを明示選択する。既定64MiB・最大256MiB・24Pass／4History・owned512KiBの上限は変更しない。煙／火花のspriteと炎体積を一緒に深度順積分するjoint transportは未実装で、この順序の光学合成は限定近似。煙自体は破れたwispsのatlasとCurlFlowを使うbillboardである。局所光は明示PointLight、局所影は追加しない。
