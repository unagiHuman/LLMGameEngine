# 可変地形のCapsule Controllerゲーム

独立C#エンジンの `MutableControllerSession` を権威WorldとするWindows x64のSample。単一の直立kinematic Capsule、static／並進kin地形、UUID／完全handle付き接地と段差経路、所有地形CookとBody定義CASをゲーム側の公開APIから制作する。

`PhysicsMutableControllerGame` は `IDevelopmentGameFork` を実装する。完全 `MUTCGM01` は初期 `MUTCTL15`、現在値、展開済みprimary command tape、各StepのScoreロジック結果を所有し、外部Loadで全履歴を再実行する。`DEVHOST1` はコード世代とConsole制御を含む。旧固定Walk／Game1〜3保存の移行は行わない。

入力／地形target／削除／Body CASは完全UUID・slot・generationを保存する。Mesh commandは最大65,536＋38,344文字のcanonical Cook 2chunk。非物理ECSとScoreを扱い、構造FIFOは次StepのScore用に1枠を予約する。支持地形は編集／削除可能で、actorだけ削除を拒否する。

`--verify --output <new>` はCPUの主要経路、完全保存・Replayと128Tick継続を確認する。`--resume128 <pending.devhost> --output <new>` は別PIDで同じ継続を検査する。`--gpu --shaders <directory>` は要求時Vulkan readbackと独立Renderer候補の回収を確認する。`--development-runner --output <new> --shaders <directory>` は既存DPDEV002 Consoleへ接続する。CoreCLRは実Method更新、NativeAOTは再publish・新PID交換を使用する。

表示は要求時Color readbackを含む。dynamic押し返し／回転床、一般品質・性能、他Target、正式物理Alphaの受入とは分ける。
