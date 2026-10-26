# 米と中華鍋の試作・性能結果

現在の接触処理改善は[米の接触反復・再計算削減](physics-rice-contact-progress.md)を参照。以下はv2初回試作の履歴で、v3は別の決定論的な軌道を持つ明示試用mode。

2026-10-10。チャーハン制作の可否を判断するため、米256／512／1,000粒と動く中華鍋を実装した。**限定した接触品質では動作するが、1,000粒の実時間64Hzは未達**。一般Rigid/Batched Worldの既定や品質を変更せず、明示的な粒子用試作として追加した。[数値・保存契約](../spec/physics-rice-prototype-v1.md)／[Lab操作](../src/Engine.Physics.RiceLab/README.md)。

## 実装

`RiceGrainWorld`は全長約5mm・半径約1mmの同質量Capsuleを扱う。1 unit = 1 cm、Q16.16のchecked整数演算、固定1/64秒で、公開姿勢はQ32へ正確に変換する。Capsule慣性・角Impulse・円摩擦、再利用する配列／空間grid、決定した粒index順の接触解決を実装した。描画floatを物理へ戻さない。

鍋は半径100mm・深さ30mmの開いた球面cap。32Tickの有限並進／傾斜運動と接触面速度を使う。米の移動に応じて4／8／16／32substepを選び、内壁の前後位置による横断guardを行う。品質失敗は元の受理状態から位置反復2→4→8→16→32を試し、最終失敗では状態とTickを保持する。侵入上限0.25mmは計測前に定義し、計測後に緩めていない。

初期Q32版256粒も384Tick通ったが約162〜279ms/Tickだった。粒子に限定したQ16契約と反復予算へ分離し、Capsule長軸まわりのspinを幾何sweepから除いた。途中の摩擦速度・鍋keyframe速度・候補再生成・法線norm補正も含むため、初期版と最終版の差を純粋な整数型だけの倍率にしない。初期／中間JSONは履歴として保存する。

## 必要なCPU確認の結果

Windows x64／CoreCLR Release、各384Tick＝物理6秒。最初2秒は固定鍋、入力Tick128・256であおり、各あおり後を観察する。独立した全pair幾何oracleを32Tickごとに実行し、この費用はStep計測へ含めない。新規全suiteやNativeAOT確認は行っていない。

|粒数|初期落下 平均ms|固定pile 平均ms|あおり・着地 平均ms|あおり・着地 p95 ms|最大米間侵入mm|15.625ms超過Tick／384|
|---:|---:|---:|---:|---:|---:|---:|
|256|19.429|20.392|23.034|50.452|0.249939|126|
|512|93.319|103.447|91.788|132.576|0.249481|384|
|1,000|392.437|380.017|391.593|500.846|0.249939|384|

全粒数でTick384まで拒否なし、流出0、境界侵入最大約0.000153mm。独立oracleの米間最大は順に0.249108／0.232841／0.249418mm。これは宣言した侵入上限内という結果であり、侵入ゼロ、実際の炊飯米の品質、一般的なあおりへの保証ではない。256粒も中央値だけを使って64Hz達成とは扱わない。

1,000粒は位置反復最大8、substep最大32、384Tick中280Tickで再試行した。受理attempt内で最大232,826回の接触解決、瞬間候補最大17,928組。失敗attemptの費用もStep時間に含む。定常割当は約16.5〜26.2bytes/Tickで、現段階の主な残課題は一時配列より多数接触の反復処理と再計算である。各counterは内訳profileではなく、どの計算が時間を支配するかの厳密な割合は未計測。

1,000粒だけ初期16Tickの再実行、Tick128の保存・読込後のあおり32Tick suffixで完全Save一致を確認した。公開姿勢copyの隔離、無効Axis／余剰保存byteの拒否、sweep予算拒否、候補容量の遅い失敗でSave／Tick保持も確認。256／512の再実行・Load一致は未確認。`RICEW02`保存は1,000粒で96,028bytes。

原本は`artifacts/physics-rice/final-256/report.json`、`final-512/report.json`、`final-1000/report.json`。保存Tick128とTick384は`final-1000`へ保持する。検証wrapperの1Tick／identity smokeは別の`wrapper-smoke`で、384Tickの再計測ではない。

## 実GPU表示・操作

既存Crowd `product-v2`のRendering／Vulkan DLLとShaderを再利用し、米用Labだけ追加した。実Capsule・球面cap・柄・tabletopをGPU描画する。鍋の外側と厚いrimは表示用で、物理は内側capだけ。床は物理と同じ鍋底の4cm下。

旧host v1の1,000粒録画は保存Tick128からTick160まで32Tick（新規物理0.5秒）、wall36.694秒。4個の実CaptureはTick128／136／144／152、GIFは25.320秒の実wall間隔を保存した。終端Tick160の絶対clock2.5秒を新規2.5秒の再生とは扱わない。表示付きcold runのStep平均1,103.972ms／最大2,334.784msはCPU単独384Tickの条件とは異なり、同じ性能比較には使わない。失敗なし、通常終了のNative回収guardも通過した。全6秒のGPU録画や実時間再生の証拠ではない。

最新host v2は各Tick間にUI／録画deadlineを確認し、Pause／Reset後の古い更新予算を破棄する。64Hz／最大8Tickのcatch-upは維持。256粒の1秒focused GPU確認ではwall1.069秒、Tick27、表示1920×1080、失敗なし・正常回収。1,000粒はTick128で停止中のLabを開いた。Spaceで再開、Tであおり、Nで1Tick、Rで新規生成・停止する。遅い1Tickの途中では処理を中断しない。

[実録画](../artifacts/physics-rice/live-1000/preview.gif)／[あおり中の実画面](../artifacts/physics-rice/live-1000/toss.png)。録画原本summaryは旧host v1、最新host v2とは区別して保持する。

```powershell
# physics checkoutから。最新製品を再利用し、保存したpileから操作する。
pwsh -File eng/physics-rice-lab.ps1 -Product artifacts/physics-rice-lab/product-20261010-182516-ba42b3 -Grains 1000 -Snapshot artifacts/physics-rice/final-1000/before-toss.rice.bin -Paused -AutoToss

# 再現が必要な場合の限定CPU検証。成功した384Tickを通常は再実行しない。
pwsh -File eng/verify-physics-rice.ps1 -Identity -OutputDirectory artifacts/physics-rice/new-check
```

## 次に必要な仕事

現在の逐次Capsule接触をそのまま1,000粒へ増やす構成は、平均で64Hz予算の約25倍。先に、毎substepの接触再解決・再試行を減らす粒子向け解法を比較する。候補は有界complianceを持つ粒状物用の位置拘束、同一接触のblock解法、休止／局所活動集合。米の見た目と貫通許容を明示した同条件で、小規模から選ぶ。SIMD／非競合Jobsはその計算単位へ適用し、単に並列化すれば25倍になるとは想定しない。今回この次工程は未着手。

米同士の一般CCD、厚いrim／外壁、有限質量の鍋・手、一般Rigid World／ECS／SDK／Jobs接続、熱・油・付着・他具材は未実装。既存の箱／ラグドールの受理性能を、この小粒密集Sceneへ読み替えない。短期・同機種CoreCLRの確認であり、長時間／他CPU／NativeAOTの決定性認証でもない。

今回の私有Build cache・旧Probe／旧Lab製品・PNG列は整理し、小JSON・保存二点・実GIF／代表PNG・最新Lab製品を残す。共有tools／packagesと他工程の原本は維持する。製品hashと削除量は`artifacts/physics-rice/completion.json`／`cleanup.json`へ記録する。
