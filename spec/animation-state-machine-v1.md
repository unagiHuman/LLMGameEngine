# Animation State Machine v1

2026-10-20。G5 P1-25。既存の[glTF Mixer](gltf-animation-mixer-v1.md)を所有し、入力条件による状態遷移をpresentation側で制御する。Simulationへfloat姿勢／eventを自動反映しない。

`AnimationStateMachineDefinition` は最大64state／64parameter／256transition、各transition最大16conditionのowned immutable定義。state名等はUTF-8最大128byte。各stateはClipと`GltfAnimationSettings`を参照し、同じClipでも速度／有限回数／Loop／Reverseを変えられる。AutoPlayはtrueとし、停止はmachine全体で行う。Clipと設定の適用可否はmachine生成時に素材に対して検査する。

parameterはBoolean／Int32／Number／Trigger。Numberは有限±1e9。型付きsetter／getterで扱い、型違い・未知名・NaN等は変更前に拒否する。conditionはAND、bool／triggerはIsTrue／IsFalse、数値はEqual／NotEqual／大小比較。Triggerは明示Setまでfalse、選ばれたtransitionのIsTrue条件だけが消費し、それ以外はResetまたは後続遷移まで保持する。

transitionのFrom=nullはAny State。優先度の大きい順、同点は定義順で選ぶ。`ExitNormalizedTime`は現在stateの累積Clip時計÷Clip.Durationであり、周回ごとのfractionではない。1回再生stateは最後の姿勢で止まり、終了gateから戻れる。self遷移はAllowSelf指定時のみ。複数conditionのORは別transitionで表現する。

正の`Advance(dt)`で候補Mixerを先に進め、その時点の条件を最大1回評価する。選択したtransitionはdtの終端で開始し、target stateとその時計0を公開する。非zero fadeは次のAdvanceから進む。大きなdtも中間stateを連鎖実行しない。frameは現在state・fade中のsource・state時計・Mixer・状態変更edge・marker列を含む。状態変更frameでも、その直前のAdvanceで発生したmarkerを保持する。

通常はfade中の遷移を待機し、Triggerを保持する。`ImmediateCut`はFadeSeconds=0のみ許可し、fade中も即座に切り替える。3voiceへの割込みblend／pose凍結は行わない。Pauseは両voice／fade／条件評価を止め、Playはcompleted単発を再始動せずresumeする。dt=0はmarker／状態変更を発生しない。Seekは単一voice時のみで通知を発生しない。

全Advanceは候補をstageする。marker容量超過・時計上限等で失敗したらstate・全parameter／Trigger・両時計・fade・前回frameを保持する。`CreatePose`／`Apply`は明示操作で、描画への適用と状態更新全体のtransactionではない。single writer thread。

`SKELS001`保存は素材／定義hash、現在・source state、全parameter、Mixer保存、SHA256。marker／状態変更edgeは保存せずRestoreで再発火しない。形・定義・素材・clock設定・stateとClipの対応・parameter型域を候補で検査し、失敗時は全旧状態を保持する。最大1197byte。UI／音声／Simulation等の全game checkpointではない。

Mixerへ`CrossfadeWithPlayback`を追加し、voiceごとの速度／Loop／有限回数を使用する。既存の共有設定は従来`SKELM001`の329／529byteとbyte互換。再生時計の設定が異なる場合は`SKELM002`の347／565byteで各voiceの設定も保存する。200byte Player形式は変更しない。

Windowsの独立DLLゲームと直接関係するCPU条件をCoreCLR／NativeAOTで確認する。階層state／blend tree／additive／mask／非zero割込み、Root Motion／物理結合、新G5 SDK／Webは別工程。
