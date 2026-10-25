# 共通Event／Gameplay Kit／Scene FlowのSDK

2026-10-19。Windows x64、.NET 10.0.401、net10.0、CoreCLR／NativeAOT。G3の公開APIを既存scene-window DLL familyへ同梱し、次の独立ゲームを生成できる。binary SDK manifestのschemaVersionは従来の1を維持する。

|Template|templateId|game schemaVersion|Compile数|factory／serializer|
|---|---|---:|---:|---|
|scene-events|scene-events-v1|14|4|SceneGame.Create／MutableRigidSession|
|scene-kit|scene-kit-v1|15|4|SceneGame.Create／MutableRigidSession|
|scene-flow|scene-flow-v1|16|3|SceneGame.Definitions／GameplaySceneFlow|

11engine assemblyの公開閉包と既存Shader／UI overlay／Material packageを共有する。game projectは配布DLLをReference／HintPathで利用し、engineのProjectReferenceや参照SourceをCompileへ混ぜない。NativeAOTは配布ILとgameをILC／linkする。

```powershell
pwsh -File EngineSdk/new-game.ps1 -Template scene-kit -Name MyGame
pwsh -File EngineSdk/build-game.ps1 -Project MyGame -Runtime CoreCLR
# 表示された製品dirのDLLを使用。新規のrun dirを指定する。
dotnet <product>/MyGame.dll EngineSdk/shaders <new-run-dir> --self-test
```

NativeAOT製品はexeへ同じ実行引数を渡す。--self-testを外すと通常操作になる。各templateのREADMEにUIとキーを記載する。source用生成も同じdescriptor検証を通し、binary用生成はprofileをmanifestへ固定する。id／schema・source file順／個数・public project順・Shader一覧・factory／serializer／saveMigrationの不一致は生成前に拒否する。

終了はF10（既存Windows adapterのcontrol名は`key-79`）。self-testの最後にもF10の実Win32入力から終了Actionが届くことを検査する。scene-events／scene-kitのworld click検査は、実Cameraで静的な扉を投影し、同frameにDown／Upを送る。別frame間のOS MouseMoveや移動objectの遮蔽を、クリック経路の失敗と混同しない。

独立した実window runのUI Enter／Exit等はOSの到着時刻が異なり得る。各runの完全な履歴を保持し、その履歴から保存Logicを再生できることと、run間の物理／Logic／ゲーム結果の一致を検査する。異なる実入力履歴そのものの同byteを決定性の必須条件にしない。履歴を削ってからゲームへ渡す処理は行わない。

scene-eventsは世代付き物理／入力／UI event、条件合成、保存triggerを使う。scene-kitはHP／回復、Score、Timer、別Entityへの報酬、Door／Goalを既存Logicで合成する。両templateはevent列からLogicを再生し、PhysicsとLogicのsnapshotを別に保存する。

scene-flowは登録したfresh ownerを隔離して生成／復元・検証し、成功後に交換する。失敗時には現在sceneとmetadataを保つ。Pause／Title／GameOver中はゲーム更新を抑制し、UI／world captureとActionをホスト側でcancelする。例のcheckpointは既存PhysicsとLogicのsnapshotを包む。Camera／UI focus／音声は保存しない。

共通部品の詳しい契約は[Events](gameplay-events-v1.md)／[Gameplay Kit](gameplay-kit-v1.md)／[Scene Flow](gameplay-scene-flow-v1.md)。Web、全ownerを含む完全checkpoint、跨ownerのsimulation更新atomic commit、非同期scene読込、自然な接触描画・実時間60FPSは別の確認範囲である。

配布SDKの生成／Sourceなしconsumer・両runtime実行と互換の結果は[進捗](../plans/instant-game-gameplay-sdk-progress.md)へ記録する。
