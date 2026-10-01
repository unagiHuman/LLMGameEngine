# P6 新ゲーム開発統合 — tick/Step 分離補遺 v3

2026-10-01。v1/v2とそれぞれのfixture/freezeは変更しない。coordinatorが実runtime実装前に採用した追加制御境界の転記であり、Source追加開始後の補遺と明示する。

payloadなし `tick` はDevRunMode=`playing` かつGameState.Phase=`playing` のときだけ、一つの実InputFrameを消費してTick/cursorを一つ進め、DevRunMode=`playing`を保持する。payloadなし user `step` はDevRunMode=`paused` かつGameState.Phase=`playing` のときだけ同じ一fixedTickを進め、DevRunMode=`paused`を保持する。他のmode/phaseではstructured拒否し、原GameSave/pending入力/Data/epochsを保持する。

Consoleの壁時計はchildへのtick要求をscheduleするためだけに使う。各受理tick/stepのSimulation dtは既存1/64であり、OS/GPU float時刻をphysicsへ戻さない。Start/title等のUI操作は別の既存game操作境界とし、tick/stepがtitle/goal/options/game内pausedを暗黙で進めない。accepted tick/step mutationもv2 CommandJournalの一受理一recordに従う。
