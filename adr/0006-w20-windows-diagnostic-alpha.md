# ADR 0006: Windows診断Alphaの初期境界

日付: 2026-10-01。状態: 実装前判断。W12〜W20のユーザー依頼と[事前受入](../spec/w12-w20-windows-acceptance.md)に従う。

## 判断

Repositoryのimmutable query/APIとRoslyn cookerを分ける。Cookerは固定SDKに含まれるRoslynを使うCoreCLRの開発tool、queryはCoreCLR/NativeAOT共通。新しいcompiler/NuGet/クラウド検索/embedding依存を追加しない。SDK compiler本体は一般MSBuildWorkspaceを含まないので、明示compile集合とpartial/未解決を返し、一般C# projectの全semantic対応を主張しない。

IndexはGit/filesから再構築する。scope/file hashの確認を省略して古い結果を返さない。Query/Page/Contextは版を持ち、ID/位置/生成元/未解決/省略を返す。Componentの実descriptorとsource-mapに依存Graphの根拠を持たせ、手書きCourseは別形式として扱う。

Consoleの通常診断modeは実Runnerを別processにする。RunnerがC# SimulationとGPUを所有し、bounded IPCから低頻度でraw画像/Stateを送り、Consoleはそれを表示する。既存W11のin-process受入は回帰用に保持する。GPU floatをSimulationへ戻さない。

ReplayとTelemetryを別保存する。Telemetryはbounded/loss countersを持つ。限定CourseのCheckpointはSource/input/Stateをprefix再構築で検証してからsuffixを続ける。一般ECS/allocator/RNG/任意Moduleの直接Snapshot復元とは区別する。

glTF2の初期import subsetはMesh triangles/POSITION/index/baseColorFactorに限定し、壊れたoffset/stride/値/URIをcook前に拒否する。モデルの表示用floatはSimulation契約ではない。Source/dependency/importer/settingsのhashを保持する。Importer成功とGameViewがglTFを表示したことは別の受入。

## 実測と未達

W12の3公開smoke課題を事前固定し、実行/修正/失敗/command wall-clockを保存する。実LLM token数、モデルID、人間介入時間を取得できない場合はnull理由のまま残す。G2全体や30未公開課題の成功率は未達。Contextの保守的byte-based budgetは実LLM token計測ではない。

W20はclosed-door Scene設定の既存対照で、metadata差Tick0とGameplay差Tick36を分ける。synthetic100k LOC検索とlog ON/OFFの測定は固定条件を保存し、p95/5%目標を達成したと無条件に扱わない。

ARM64/Mobile、実機型番/OS、可視UIの人間操作、一般contact physicsはこの受入から認証しない。元のゲートを達成済みへ書き換えない。

## 一次資料

- [Khronos glTF 2.0仕様](https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html): accessor/bufferView alignment、primitive/material、非有限値、URIの基準。
- fixed SDK/Roslynの実体と既存generated codecはこのrepositoryのlock/Source/buildで確認する。外部ライブラリの最新版を推定で追加しない。
