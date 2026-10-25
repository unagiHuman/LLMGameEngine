# SDK templateの直接DLL検査

scene-uiのProgram／SceneGame／Pngをそのままlinkする3Compile・11 engine DLLのfixture。生成／配布の使用例は[scene-ui契約](../../spec/scene-ui-sdk-v1.md)、検証は[進捗](../../plans/instant-game-text-sdk-progress.md)。

EngineProductRootを指定してbuildし、`<base-and-overlay-shaders> <new-output> --self-test`で40Presentを実行する。この直接fixtureをSource不要consumerの認証には使わない。
