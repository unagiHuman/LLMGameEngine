# WindowReplayStarter

scene-windowの3ソースをそのまま独立DLL参照でCompileする、SDK出力前の確認用project。配布先での入口はSDKの`new-game.ps1 -Template scene-window`と`build-game.ps1`を使う。

EngineProductRootは入力記録／Logic API入りの9DLL、PlatformProductRootはPointer adapter入りのWindows DLL、VulkanProductRootは対応Renderer DLLを含むdirを指定する。engine ProjectReferenceは0、Compile対象はProgram／SceneGame／Pngの3file。

実行引数は`shaders-directory new-output-directory [--self-test] [--replay input.json]`。操作・保存範囲と再生の契約は[Scene Window SDK v1](../../spec/scene-window-sdk-v1.md)、実結果は[操作・再生SDK進捗](../../plans/instant-game-interaction-sdk-progress.md)を参照する。
