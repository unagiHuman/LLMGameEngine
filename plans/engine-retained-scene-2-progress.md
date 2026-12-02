# 保持型 Scene 区切り2

新規 game-skeleton は SetupScene で登録し、UpdateScene で編集する。既存の Describe は互換入口として残す。所有ハンドル、登録順、診断、フォールバックの検査は RenderSceneBuilder の契約を使用する。

- [制作 API と依存表](../eng/binary-sdk/docs/retained-scene.md)
- [作業報告](../artifacts/retained-scene/r2/report.md)
