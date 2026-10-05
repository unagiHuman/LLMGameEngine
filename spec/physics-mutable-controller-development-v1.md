# 可変ControllerのGame／Lab／SDK Console接続 v1

2026-10-05の「次お願いします」による[Session v15の後続](../plans/physics-mutable-controller-progress.md)。原W43〜45／47、[MUTCTL15契約](physics-mutable-controller-v15.md)と[既存制作境界](physics-mutable-authoring-development-v3.md)を参照する。今回の限定事前契約。実行結果は専用進捗へ記録する。

新 `Samples.PhysicsMutableController` の公開ゲームがMUTCTL15を唯一のSimulation権威として持つ。単一identity直立kinematic Capsule／static・並進kinematic地形の専用sceneで、旧Game1〜3／PHYLAB12〜14／SDK5〜7を保つ。dynamic push／回転床／Jointは今回追加しない。

Game `MUTCGM01` は初期状態・現在値・全command tape・logic前後値を所有し、外部Loadは初期sceneと全accepted tapeの再実行により現在bytesを検査する。private Forkは受理済み状態を独立複製する。入力／床target／地形削除／Body CAS／Field変更のprimary tapeは元UUIDと完全handleを持ち、便利commandはこのprimaryへ展開する。Meshはowned canonical Cookを従来32引数／各64KiBの2chunk内で保存する。生成後handleは成功Step後に解決する。

新Lab scenario `MutableController`／完全 `PHYLAB15` は同じGameを所有し、LabのPauseをouterへ持ち、scene identityはmagicで、入力sequenceはGame tapeで保持する。地形削除・再生成、段差途中の解除、Capsule寸法／質量CAS、並進床、Jumpを整数commandから動かす。HUD／InspectはActor・Ground・StepTargetのUUID／index:generation／ColliderId／kind／定義hashとGrounded／垂直速度／Carry／段差開始Tick／保留FIFO・入力・床targetを表示する。

描画はowned Physics／pose mirrorから作者寸法・Cookに合うBody／Plane／Meshを生成し、各instanceへ完全Entity出所を付ける。Planeの無限衝突と有限表示を区別する。候補Game／Lab・完全Save・metadata予算・独立Asset／Renderer候補・実Capture／checkpoint準備が成功するまで旧ownerと旧画像を保持する。GPU floatをSimulationへ戻さない。

SDK8 `PhysicsMutableControllerDevelopment` はSampleと同じSource／公開API／保存を生成する。profile `physics-mutable-controller-v1`、serializer `DEVHOST1/MUTCGM01`、strict v1の限定契約。Consoleは新profile `controller` に同じ汎用Entity／Field、完全handle入力、所有地形／CAS、完全保存・Replay・Restart・Reloadを接続する。CoreCLRは同PID／MVIDで実Method変更、NativeAOTは実publish／新PIDへの全State復元と区別する。破損Load／不正C#／overlap・stale lifetime等の拒否は旧状態を保つ。

確認はSample／生成SDKの両Runtime CPUと別PID128Tick、Lab専用CPU／実window GPU、Sample／SDKの実Console主要操作・更新／再起動／失敗保持・正常資源回収。共有Build／GPUは排他、検証中の関連sourceは固定する。旧profileは共有入口に直接影響する範囲を確認し、全旧suite・長時間／性能・ARM64／他Target・G5／CI／正式保存点とは分ける。

通常描画はGameの派生Observationからowned Physics／Entity／支持値を取得する。ObservationはSimulationを進めず、返したWorld・配列を作者が変更しても権威Gameへ戻らない。公開Session getterと外部Loadは完全検査を維持する。受理済みGame／Session bytesのprivate cacheはcommand候補の最初で無効化し、成功時だけ交換する。返す保存bytesはcopyで、Loadの全tape再実行・canonical検査を省略しない。
