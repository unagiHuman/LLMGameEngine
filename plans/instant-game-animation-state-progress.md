# G5 — Animation State Machine

2026-10-20。ユーザーの依頼により、P1-25の状態遷移を[既存Mixer](instant-game-animation-mixer-progress.md)へ接続し、CoreCLR／NativeAOTで動作確認した。[公開契約](../spec/animation-state-machine-v1.md)、[独立DLLゲーム](../examples/AnimationStateStarter/README.md)。新SDK／Web・全49カテゴリの完了ではない。

`AnimationStateMachineDefinition` に最大64state／64parameter／256transition、各transition16conditionを宣言する。Boolean／Int32／Number／Trigger、AND条件、Any State、優先度と同点の定義順、累積normalized exit gate、明示self遷移を公開。再生設定はstateごとに持ち、同じClipでもloop再生と単発・速度を分けられる。

`GltfAnimationStateMachine` は候補Mixerを先に進め、正のAdvanceごとに最大1遷移を選ぶ。通常はfade完了を待ち、選ばれたTriggerだけを消費する。ImmediateCutはfade中も割り込み可能で、3voice blendは行わない。単発stateは最後の姿勢で停止し、終了条件から復帰できる。Pause／Play・silent Seek・owned instanceへの明示Apply、状態変更edgeとmarker列を公開する。marker上限超過等ではstate・parameter／Trigger・両時計・fade・前回frameを全て保持する。

`SKELS001` は素材／定義hash・現在／source state・全parameter・Mixer・SHA256を保存し、候補Restoreで対応を検査する。最大1197byte。marker／状態変更は再発火しない。例の保存は709byte、終了時473byte。UIカウンタ／音声／Simulationまで含む全game checkpointではない。

Mixerへ`CrossfadeWithPlayback`を追加し、voiceごとの速度・有限回数／Loop／Reverseと再生設定保存に対応した。従来の共有設定`SKELM001`329／529byteを維持し、時計設定が異なるときだけ`SKELM002`347／565byteを使う。200byte Player形式は変更していない。

## 製品と動作確認

最終runtimeは `artifacts/instant-game-animation-state-20261020/runtime-v3`。基準は前回Mixer runtime-v2の15DLLで、Scene DLLだけを更新、他14DLL・固定Shaderは同byte。限定Scene Build8.61／8.65秒、各警告0error0。最初のnullable診断は修正し、次のfixture Buildで見つけたtarget-typed newとoverloadの解決問題は、設定付きAPIを別名にして解消した。失敗Build・旧runtimeを保持する。

|最終run|結果|
|---|---|
|cpu-coreclr-v2|53条件、2C#／0ProjectReference|
|cpu-native-v1|同じ53条件、NativeAOT実exe|
|window-coreclr-v1|4game Compile／0ProjectReference、180Present|
|window-native-v1|同じ180Present、GPU timestamp付き|
|legacy-mixer-v1|既存compiled Mixer fixture49条件、新しいエンジンBuildなし|

CPUではAND／型付き値、Any State／優先度／同点順、fade待機Trigger・消費、単発終了と最後の姿勢、Pause再開・completedを再始動しないこと、cut／self遷移／大きいdtの1遷移制限、silent Seek、切替中の保存復元と継続を確認した。型違い／NaN／未知名、不正定義、破損保存／定義違い／stateとClipの不整合、marker容量超過、別threadからの操作も拒否し、旧状態保持と所有データを確認している。

WindowはFoxのSurvey／Walk／RunをIdle／Walk／Runに対応させ、同じRunの単発・1.4倍速をDashに使用。攻撃判定やObjectの移動ではなく、presentationの単発状態である。右個体は独立Survey。入力はWindows messageを実Window adapterへ送り、ActionMapからparameter／Triggerへ結線する。人間による物理keyboard／mouseの手操作認証とは区別する。

両runtimeで4state・10遷移、Dash開始3／割込みcut1、Pause／Play各1、Save／Load各1、12marker／footstep10、124Pose／12Camera。frame18のTriggerはbusyなWalk fade中に保持、frame20でDashへ入って消費。単発はframe57にWalk、frame117にIdleへ戻る。frame82はDash fade中のReset cut。保存frame24／復元frame30はDash時計0.18666666666666665秒・weight0.8888889・同じPoseで再開し、復元edgeは0。型違いparameterと破損保存の2候補を拒否、F10終了もWindow入力結線で検査した。

各runでrenderer1522/1522、presenter23/23、NT handle9/9、Font4051/4051を回収。通常最終画像readback／CPU画像転送は0。CPU Skinningのvertex uploadは別に発生する。ゲーム／fixtureのBuildは全て成功し、ログにwarning／error診断なし。

CPU2binary・Window4binary・遷移／event traceの8組はruntime間で全byte一致。全180frameのstate・source・時計・fade・Pause／Trigger列が一致した。Pose JSONは最大1e-6、Window保存Poseは最大1e-8の行列成分差を保持し、Simulationの決定論と区別する。PNG14組のhashは10一致・4不一致、今回の全画素比較は未実施。旧compiled Mixerで作った2保存も前回製品の保存と全byte一致した。製品／入力hash・結果・差は `completion.json`。

## 近遠と費用

実1920×1080で近128／移動136／遠146を保持し、NativeAOTの3構図を直接閲覧した。CoreCLRの近景と切替中の姿勢も閲覧した。同じSource／最終15DLL・Scene・照明／色処理、外部Temporal Historyなし。右dragとD移動をWindowへ入力し、Camera接続を確認。左Idle時計は0.3667→0.6333→0.9667秒と継続するため、Camera以外にも時刻差がある。

関節の大きな破綻・mesh欠落は観察しなかった。low-poly素材と単純な床の機能例であり、Root Motion／足の接地補正・接触影・自然な移動品質は未実装／未受理。右個体の脚は近景HUDに一部隠れるが左は頭から足まで確認できる。海の泡の画質未受理も継承する。

NativeAOTの2体Pose更新CPU中央値1.0031ms、別区間のFrame準備＋Present2.6428ms、GPU peak allocation98,879,744byte。CoreCLRは4.6833／14.3236msだが別fixtureのNativeAOT Compileと並行したため、公平なruntime速度比較には使わない。

NativeAOTのtimestamp180frameからwarm20と以後の診断Capture11frameを除く149標本で、Forward pass中央値0.080896ms・最大0.106496ms。UI／shared copy／presenterを含まない代表区間で、全GPU frame／60FPSの認証ではない。生記録は `gpu-profile-native-v1/`。

## 次工程

試遊は `eng/play-animation-state.ps1`、NativeAOTは `-Runtime NativeAOT`。素材は前回の公式Foxとライセンスをそのまま再利用した。

次はG5のSkeleton／Clip／Mixer／State Machineを配布SDK templateへ統合する。階層state／blend tree／additive／mask／非zero fade割込み、GPU Skinning、Root Motion／物理結合、Web・全game checkpoint等は[49カテゴリ](instant-game-capability-roadmap.md)で継続する。
