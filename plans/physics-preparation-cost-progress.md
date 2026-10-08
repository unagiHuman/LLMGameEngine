# 物理の疎行列分解・接触準備・Body配列の再利用

2026-10-08。ユーザーの「順番に手をつけてください」に従い、[前工程](physics-coupled-solve-cost-progress.md)の`2bce347`から3段階を実装した。物理専用`codex/physics-controller-next`で、長期計画8／9章、W46の最適化とraw回帰、W47の代表Sceneに対応する。既存643の固定小数点計算順、残差上限、保存schema／fingerprint／公開APIを維持する。

## 変更と所有

1. `CoupledFactor.TryCreate`の数値LDL分解は、既存の昇順Forward列をjとpivotに再利用し、内側kは2行の構造列の昇順intersectionだけを辿る。denseでは元の直接loop。numeric zero、元のFix64積・減算順、pivot／完全metric残差・世代失効は維持し、追加のpair別index配列は作らない。
2. `ProjectContact`のfree responseを最大2 Bodyの`SparseResponse`にし、無関係なJoint行は毎回RHSを0で上書きする。endpoint行は元のA／B・Linear／Angular・XYZ順で計算。不要なworkspace.Free配列と全Bodyのclearを除く。projected Motionは全要素を書き直し、nullspace／effective／Body ID／workspace guardを維持する。元のB上書きは内部self-rowでも保持する。最終版では共通`DotSparse`も数値0の積・加算だけ省き、非zeroのchecked順と最後のRNEを維持する。
3. 既存`VelocityPhaseWorkspace`にlazy BodyMath ownerを持たせ、Step内の後続substepでEntry配列とDictionary容量を再利用する。Serialと各Island slotは別ownerで、Job drain後だけ次phaseが再使用する。phase終了でGeometry参照・数値receipt・ID map・busyをclearし、rosterを再構築。disabled／empty scopeは外側receiptを停止・復帰し、active ownerのnested利用は別temporaryを使う。初期化失敗はCurrent公開前に回収する。global poolやStep／保存を跨ぐ数値cacheはない。元の`Begin(candidate,bool)`と全数値演算・key・対象条件も維持する。

## 必要な確認

Windows x64、SDK10.0.401／CoreCLR10.0.12 Release、最小6projectの成功Buildは各警告0／error0。初回の私有restoreをserial MSBuild・既存win-x64 development-CoreCLR lockへ合わせて修正し、repository lock／共有packageを変更していない。GPU／Console／Native／SDK／CI／全旧mode／長期運転は再実行していない。

|確認|結果と範囲|
|---|---|
|分解30確認|旧full ascending数値loopを独立oracleにし、lower／diagonal全rawとpivot拒否／overflow途中状態・出力非採用を一致。chain／branch／dense／numeric zero／64row／halfwayを含む。工程1で実行|
|接触14確認|元のdense Response／Dotから全RHS・Row・projected Motion・effectiveと一接触の最終poseを比較。反転A/B／Plane／無関係な行／連続scratch／Apply失敗・retryを含む。工程2と最終zero-skip修正後に実行|
|BodyMath20確認|配列・辞書容量再利用、roster縮小／並べ替え／増大、enabled／disabled／empty nesting、worker分離、算術overflowの非採用・回収・retry。工程3で実行。3つのproduction sourceは最終版までhash不変|
|既存focused54|最終版でSolve／初回解receiptの寿命・拒否・retryを再確認|
|最終混在128Tick|逐次128／4worker128／Tick64保存から64Tick再開の完全pairとevent各320比較一致。元の全128Tick hash、位置反復536／最大11／fallback0も同じ|
|短い同順比較|工程別は共有ECS4worker各8区間、最終は32clean＋4phase。計60区間の実測event480Tick、終端Physics60・完全pair40比較一致|

新しい境界確認は64種類。接触14を最終修正後に再確認し、既存54と合わせた実行assertionは132。算術失敗は私有fixtureであり、一般Worldの全failure atomicityを新しく証明したとは扱わない。clean測定中の中間stateは直接取得せず、別の非計測companionで原本の完全pair／eventへ照合する。

## 最終比較と限界

[実測原本](../artifacts/physics-preparation-cost/final/report.json)／[独立集計](../artifacts/physics-preparation-cost/analysis.json)。変更前`2bce347`と最終版を同一hostの独立ALCへ読み、同じ受理Tick90を各区間で復元。warm91～92／timed93～100、AB／BA／BA／AB各4組、`DOTNET_TieredCompilation=0`・ServerGC=false。setup／warm後の強制GCは比較の制御条件であり、試遊の運用に入れない。外部保存・hash・JSONは区間後、typed StepだけのWallを使う。

各セル32Tick。MBは10進の全thread managed割当で、常駐量や描画込み時間ではない。

|経路|平均ms：前→後|最大ms：前→後|15.625ms超：前→後|割当MB/Tick：前→後|
|---|---:|---:|---:|---:|
|World逐次|10.9596→10.8896|16.3175→16.4915|3→3|1.602692→1.572627|
|World4worker|14.7425→12.4233|51.3093→23.4281|11→7|1.678168→1.649482|
|共有ECS逐次|14.9215→13.1697|25.9565→22.1860|14→10|3.084254→3.054064|
|共有ECS4worker|12.9569→11.4325|20.1480→16.7698|9→2|3.176051→3.147237|

最終短窓の平均と割当は減った。平均が短い組はWorld逐次2／4、他の3経路3／4で、毎組の改善ではない。World逐次の平均差は約0.070msと小さく最大は増加し、World4worker旧側にはGC pause0の51ms外れ値がある。短窓のWallから原因や一般高速化率を断定しない。各3段階の改善率も加算しない。全thread割当は約28.7～30.2KB/Tick減るが、共有ECSはまだ約3.05～3.15MB/Tick。

工程別の[分解](../artifacts/physics-preparation-cost/factor/report.json)／[接触初回](../artifacts/physics-preparation-cost/contact/report.json)／[BodyMath](../artifacts/physics-preparation-cost/body-math/report.json)も保持する。分解だけの平均10.8582→11.1438ms（速い0／4）、接触初回11.7598→13.8861ms（0／4）、BodyMath12.0325→12.3360ms（1／4）と、各工程の短窓時間は遅くなった。接触のzero成分の演算を省く修正後に最終版を直接変更前と比較したが、それだけで初回悪化の全原因を特定したとは扱わない。最終3段階の割当削減と短窓の平均改善を採用理由とし、個別変更の速度改善を認証しない。好都合なrunだけを残さず、中間版と最終版を区別する。

最終最大は全経路で15.625msを超える。自然GC・描画／host込み・通常tiered・長期安定64Hzは未達／未測定のまま。内部phase4区間はタイマー費用付き補助観測に限定し、重複するsubphaseを足して総時間を作らない。

## 再現・記録と整理

CoreCLR専用`Engine.Physics.CostProbe`の既存`--mode coupled-projection`に`--before-name`／`--after-name`と、工程境界の`--preparation-check factor/contact/body-math`を追加した。cell選択時も指定した境界だけ実行でき、既存のdefault診断を維持する。公開物理APIやNativeAOTへReflectionを追加していない。

最小6projectのsource mirrorで`-c Release -r win-x64 -m:1 -nr:false -p:EnableGameDevelopment=true -p:PublishAot=false -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false --artifacts-path <task-private>`を使った。元の共有工具とNuGet容量を利用する。

```powershell
$env:DOTNET_TieredCompilation = '0'
& .tools/dotnet/dotnet.exe $finalHostDll --mode coupled-projection `
  --before $beforeProductDirectory --after $finalProductDirectory `
  --before-name before2bce347 --after-name final-preparation `
  --checkpoint $absoluteOriginalTick64Path --reference $absoluteOriginalPassedReportPath `
  --output $newAbsoluteOutputDirectory --preparation-check contact
# 一工程だけの場合は --cell shared-ecs-session:4 と対応preparation-checkを指定。
```

全pathは絶対path、出力先は未作成directory。5つの`product-*.json`に実際のsource／DLL／Build結果を、[完了記録](../artifacts/physics-preparation-cost/completion.json)に入力hash・検証数・対象範囲を残す。私有source mirror／Build／CLI cache計1,848file／68,693,089bytesを削除し、受理原本と13個のJSON計約704KBを保持する。解決済みtargetのtask内包含、全祖先・子孫のreparse不在、runner Close成功・Buildとprobeの全session終了、削除対象消滅、入力hash不変を確認した。補助的なCIM process一覧は権限で取得できなかったため、全process不在を証明したとは扱わない。整理結果は[cleanup.json](../artifacts/physics-preparation-cost/cleanup.json)、`JsonElement.DeepEquals`で全値を維持する空白圧縮は[storage.json](../artifacts/physics-preparation-cost/storage.json)を参照する。
