# 粒子の出生点軌道と魔法弾

2026-10-09。公開C#の有限Emitterに出生点軌道を選択する。新しいエフェクト制作の結果と実映像は[専用進捗](../plans/vfx-magic-flight-progress.md)へ記録する。これは固定容量の粒子残光を作る契約であり、頂点を連結するribbonではない。

`GpuParticleEmitterOptions.BirthPath`はnullableな`GpuParticleBirthPathOptions`。`StartTime`／`EndTime`は0〜86,400秒、長さは.001〜60秒。`StartOffset`／`ControlOffset`／`EndOffset`は各成分±1,000,000の有限world-axis offset。identity Instance.Worldの現在の粒子座標系を使う。`Validate()`、`Evaluate(float birthTime)`と保守的な`OffsetBounds`を公開する。

出生clockをb、u=clamp((b−StartTime)/(EndTime−StartTime),0,1)とすると、offsetは `(1−u)² StartOffset + 2(1−u)u ControlOffset + u² EndOffset`。実出生点は保存されたsection Origin＋offset＋SpawnExtentの乱数。Moveは新しいsection Originへ軌道全体を平行移動する。現在clockで過去の出生点を動かさない。

`GpuParticleBirthPathAuthoring.Evaluate(ShaderGraphBuilder, ShaderExpr<ShaderFloat>, GpuParticleBirthPathOptions)`はCompute stageだけで使う公開Shader helper。同じ有限optionsを検査し、shader expressionからworld-axis offsetを返す。Resource／Historyを追加せず、Emitterのstandaloneと共有Effectもこのhelperを使う。

standaloneと共有Effectのstate Computeは、出生時刻を解決してから軌道を一度評価し、Birth.xyzへ保存する。現在と前の位置／shape、透明Motion／sortは同じ保存Birthを使う。追加History0、通常の粒子readback0、粒子ごとのCPU更新0。rateのsectionを毎frame Moveして軌道を疑似生成する構成を要求しない。

Boundsは3制御点のhullと浮動小数の保守pad、宣言したOrigin範囲、spawn、速度／重力、寿命、sprite／Flowの包絡を含む。旧dead fallbackのOriginもunionする。boundsを軌道hullだけへ置き換えてdead頂点を外へ出さない。

nullの経路は旧生成Shaderと旧Emitter／Effect snapshot schema1／2を保持する。pathを含むsnapshotだけschema3で保存し、pathなしのschema3は拒否する。ShapeのCurlFlowとpathを組み合わせる場合は、Origin範囲＋pathの保守hull＋SpawnExtentがCurlFlowの出生座標域±1,000,000以内であることを検査する。clock／epoch／有限操作を保存し、coldは同じ出生時刻から再構成する。GPU History checkpointは追加しない。

初回Sampleは、飛行中の青白いcore、世界に残る青紫の粒子trail、宣言した着弾時刻のburstを同じEffectに置く。core16／trail64／impact32の112slotとpadding16を一つの128slotへ収める。trailは出生軌道を使い、coreのvelocity／gravityは同じBezierの二次式から求める。3Emitterの共通sort、粒子2＋透明View2の4Historyと、既存Forward／Bloom／Toneを使う。着弾の位置／時刻は明示timelineで、Scene collisionの結果ではない。

一般任意Curve、attachmentのruntime pose履歴、連結ribbon、衝突、indirect／大量粒子、GPU2／NativeAOT／SDK／他Targetの確認はこの初回範囲へ含めない。
