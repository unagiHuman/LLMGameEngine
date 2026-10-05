# Physics Walk：ゲーム側Session・SDK v3

2026-10-04「進めてください」。固定Entity Physics Sessionをゲーム側で構築し、入力記録・pose描画・完全保存を通す最小ゲーム。長期9章、W44/W47、[Session v10](physics-session-v10.md)、[Lab接続](physics-session-lab-v10.md)を継承する。

- 新しい`Samples.PhysicsWalk`は公開Core/Contracts/Physics/Session/Rendering/Vulkanだけに依存する。旧60Hz GravityGate/schema1/2/Consoleを維持し、64Hzの単一直立Capsuleと動く床、6.25cm段差、壁、Trigger、Planeの6rootをゲーム側で登録する。
- `PhysicsWalkGame`は固定fixture Sessionと適用済みUUID入力・床target tapeを所有する。未指定入力はzero、床は最初32TickだけX 1/128m。手動入力は整数定数で作り、float表示・GPU・壁時計から物理値を作らない。床の自動移動も適用targetとして記録する。段差101へ接地しX>=1.25mで到達を表示する（Sessionからの導出）。
- `PHYWALK1`はversion1、count/initialLength/currentLengthの24byte header、固定初期/current完全PHYSES10、1Tickにつき193byteのInput/Target record2件、SHA256。4096Tick/8192record/5MiB/nested2MiB以内。pending authorityはnested Sessionのみ。fixture一致、UUID・kind・Tick/Sequence・件数/長さ・canonical・適用tape再実行＋pending再適用の全Save一致を検査して交換する。合法な別履歴が同じStateに到達する場合は受理する。失敗時全ゲームSaveを保持する。
- Presentationは公開RenderSceneBuilderでScene/Camera/Material/Instanceを組み立て、Sessionの所有poseを一方向でfloatへ変換する。実Vulkan Color readbackをWin32で表示する。物理入力に描画結果を戻さず、GPU直接Present/性能の認証と分ける。
- SDK schema3 `physics-walk`を明示選択し、ゲーム側Source一式を複製・namespace置換する。公開Project参照、固定Shader一覧、実Source hash、64Hz/保存Contractをmanifestへ記録する。既定SDK schema2の生成は維持する。project openは専用Window runnerへ明示dispatchし、旧開発Consoleへ暗黙に接続しない。`project open --save <phywalk>` / `physics game --load <phywalk>`は完全保存から別Windowへ読み込み、実pendingも保持してpause状態から始める。

受入は直接Sessionとの全State/pose/Trigger一致、carry/段差/Jump、実pendingと段差途中の別PID128Tick全suffix/final、破損/無効入力/late failureの保持、CoreCLR/NativeAOTと生成SDKの全byte一致、実Window操作・画面・正常Renderer回収、旧schema2生成を確認する。Library数値/旧Labは変更しない。一般ECS構造変更・複数controller・dynamic push・SDK Console/Reload・長期性能・他Target/G5・全旧回帰/fresh clone/CI/正式保存点はこの最小接続の受入外。
