# Gameplay Tween／Curve／Easing

2026-10-19。P0-16の公開API。`Engine.Gameplay.Scene`に明示clockの`TweenPlayer`、不変の`ScalarAnimationCurve`、`TweenEasing`／`TweenInterpolation`を追加する。既存のSceneGraph／SceneTransformを利用し、GPU Particle固有の4点Curve契約は変更しない。[進捗と検証](../plans/instant-game-tween-progress.md)。

## 再生と時間

`TweenSettings`はDuration秒、初回だけのDelay秒、Iterations、Restart／PingPong、Ease、Reverse、AutoPlayを指定する。Durationは1µs〜10億秒、Delayと累積elapsedは0〜10億秒。Iterationsは0〜100万で、0は上記時間範囲内の無限繰返し、正数はtraversalの回数。PingPongの往復は2回。有限の終了時刻`Delay + Duration * Iterations`も上限内に収める。不正・非有限設定は生成時に拒否する。

`Advance(deltaSeconds)`へhostが選んだscaled／unscaled dtを渡す。ゲームをPauseする場合はAdvanceを止めるか、PlayerをPauseする。独自の時計・thread・OS timerは起動しない。大きなdtでは全通過cycle数をまとめて報告する。有限の最終時刻では最後のtraversalの終端を保ち、内部Restartの境界では次cycleの先頭へ移る。PingPongは境界の値を共有する。Reverseは正規化した進行方向へ適用する。

`TweenFrame`はelapsed、方向適用後のNormalizedTime、Ease後のValue、0始まりCycleIndex、Reversed、Waiting、PlaybackStateを持つ不変snapshot。`CyclesCrossed`／`JustCompleted`はその操作の通知で、次の停止中Advanceなどでは再発火しない。callbackは保持しない。ゲームが通知を共通Event等へ渡す場合は、そのframeを一度扱う。

|操作|動作|
|---|---|
|Pause|現在の値とclockで停止。終端状態は保つ|
|Play|Pausedなら再開。Completed／Cancelledなら0から開始|
|Restart|状態にかかわらず0から再生|
|Cancel|現在値を保ってCancelled。Advanceで進めない|
|Seek(elapsed)|初回Delayを含む絶対秒へ移動。有限の終端へclamp。元がPlayingなら継続、それ以外はPaused、終端ならCompleted|
|SampleAt(elapsed)|playerを変更せず絶対時刻をsample。通常Paused、終端Completedの観測を返す|

Seek／Restore／SampleAtはcycle／completion通知を再生しない。UI slider等のscrubと実再生を区別する。負のdt／時刻、非有限値、時間上限超過を拒否して旧stateを保つ。Frameと純粋なSampleAtは他threadから観測でき、再生・保存・復元は生成したwriter threadに限定する。

## EasingとCurve

`TweenEasing.Evaluate(ease, normalizedTime)`は有限入力を[0,1]へclampし、両端を厳密な0／1にする。Linear／SmoothStep／SmootherStepと、Quad／Cubic／Quart／Quint／Sine／Expo／Circ／Back／Elastic／BounceのIn／Out／InOut、計33種。OutとInOutはInの鏡映で定義する。Back／Elasticの意図したovershootを出力へ残す。

`ScalarAnimationCurve`は最大1024個の`ScalarCurveKey(Time, Value, Interpolation, InTangent, OutTangent)`をコピーして所有する。Timeは0〜10億秒の厳密な昇順、Valueとtangentは有限float。末尾外のsampleは最初／最後の値を保つ。単一keyも可能。keyのInterpolationはそのkeyから次keyへのsegmentを選ぶ。

- Stepは次keyの直前まで現在値を保ち、次keyの時刻で切り替える。
- Linearは時刻に比例し、double中間式で不要なfloat差分overflowを避ける。
- CubicHermiteは現在keyのOutTangentと次keyのInTangentを使う。tangentは値／秒でありsegmentの長さを掛ける。

Curveはclockを持たず、二分探索でsampleする。端の値へclampするのは時刻だけで、Hermiteのovershootは制限しない。最終float値が非有限なら`TWEEN_CURVE_VALUE`。key列は作者の不変定義として保持し、sampleで変更しない。PlayerのclockをCurve秒へ接続する倍率はゲームが明示する。

```csharp
var player = new TweenPlayer(new() {
    Duration = 2, Iterations = 0, Loop = TweenLoopMode.PingPong,
    Ease = TweenEase.InOutCubic
});
var height = new ScalarAnimationCurve([
    new(0, .5f, CurveInterpolation.CubicHermite, OutTangent: 3),
    new(1, 2.2f, CurveInterpolation.CubicHermite), new(2, .5f, InTangent: -3)
]);
var frame = player.Advance(dt);
float scoreDisplay = TweenInterpolation.Scalar(0, 100, frame.Value);
float y = height.Evaluate(frame.NormalizedTime * 2);
TweenInterpolation.ApplyLocal(graph, "moving", startTrs, endTrs, frame.Value);
```

## 数値・回転・Transform

`TweenInterpolation.Scalar`／`Vector`はfloat・Vector2／3／4を補間する。Amountはclampせずovershootを保ち、不正／非有限の入力・結果を拒否する。Vector4を色に使う場合の色空間・alphaと各propertyの合法範囲は呼出側が選ぶ。QuaternionのRotationは入力を正規化して短い経路のSlerpを行い、符号だけ違う同一回転も扱う。

`TweenTransform(Position, Rotation, Scale)`はTRSを明示し、`ToMatrix`は既存のrow-vector `S * R * T`を使う。`FromMatrix`はprojective／分解不能な入力、再構成が一致しないshearを拒否する。比較は各rowの相対誤差1e-5で、別axisの巨大scaleによって小axisのshearを隠さない。

`ApplyLocal`／`ApplyWorld`は毎回現在のSceneGraphとnode idを受け取り、候補matrixを既存のatomic SceneGraph更新へ渡す。親付きlocal／worldを区別し、world適用の親逆行列・対象欠落・非有限matrixの診断を保持する。target handleやsetter callbackを保存しない。対象削除／再生成時のTween停止・再bindingはゲームが明示する。複数Tweenで同じpropertyを書けば作者の呼出順になる。多owner一括commit、physicsのkinematic target生成、Layer blend、Sequence／Timelineは含めない。

SceneGraphではsingular scaleを保持できるが、描画など逆行列を必要とする受け口の制約は保つ。Rendererに渡すscaleが0を横断する場合などは、作者がvisibilityと合法なscaleを選ぶ。Tweenは受け口の検証を迂回しない。

## 保存と境界

`TWEEN001`は固定84byte（magic8＋設定SHA256 32＋elapsed double8＋state int4＋payload SHA256 32）。設定差・長さ・version・hash・enum・非有限時刻・不可能な終端状態を公開前に拒否する。Frameの通知は保存せず、復元時に静かなFrameを再構成する。Save→Restore→Saveは同じbyte。

保存するのはPlayerのclockとstate。Curve key／endpoint／target／SceneGraph／Camera／Physics／Logic／UI／Audioは別ownerであり、ゲームは同じ作者定義でPlayerを作り、復元後の値を現在のtargetへ適用する。presentationの浮動小数点APIであり、全platformのSimulation決定性やゲーム全体checkpointを保証しない。必要なauthoritative motionは既存のSimulation／Physics境界へ接続する。

主な診断は`TWEEN_SETTINGS`／`TWEEN_EASING`／`TWEEN_CURVE_*`／`TWEEN_VALUE`／`TWEEN_ROTATION`／`TWEEN_TRANSFORM*`／`TWEEN_DELTA_TIME`／`TWEEN_TIME_BOUNDS`／`TWEEN_THREAD`／`TWEEN_SNAPSHOT_*`。[独立例](../examples/TweenSceneStarter/README.md)、`eng/verify-tween.ps1`／`eng/verify-tween-scene.ps1`を利用する。
