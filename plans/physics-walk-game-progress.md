# Physics Walkのゲーム側・SDK接続

2026-10-04「進めてください」。固定Entity Sceneをゲーム側で構築し、入力記録・pose描画・完全Save/Load/Replayを通す最小サンプルと、SDK v3の明示profileを追加した。[事前契約](../spec/physics-walk-game-v1.md)、[ゲームSourceと起動](../src/Samples.PhysicsWalk/README.md)、[Session](physics-session-progress.md)、[前工程Lab](physics-session-lab-progress.md)、長期9章・W44/W47を参照する。

## 実装

`Samples.PhysicsWalk`がCapsule・並進床・6.25cm段差・壁・Trigger・Planeの6rootを公開Physics APIで作り、固定UUIDの`PhysicsSession`へ登録する。旧60Hz GravityGate・SDK schema1/2・開発Consoleを暗黙に置き換えない。手動方向/Jump、床の自動32Tick移動と手動targetを64Hzの受理入力として記録し、成功TickだけInput/Target2recordをcommitする。到達表示はGround101＋actor X>=1.25mから導く。

完全`PHYWALK1`は初期/current完全PHYSES10とUUID適用tapeを持つ。pendingはnested Sessionだけのauthority。固定fixture、UUID、kind/Tick/Sequence、全長/件数、hash/canonicalを検査し、tape再実行とpending再適用の全Save一致後にownerを交換する。Load/Restore/Step失敗は全State・pending・tapeを保持し、合法な無効果air Jumpの別履歴は受理する。4096Tick/8192record、nested2MiB/全5MiBを維持する。

Presentationは公開`RenderSceneBuilder`でgeometry/material/camera/light/instanceを構築し、owned Entity poseを一方向でfloat表示へ渡す。UUIDの出所を持つFrameと実Vulkan ColorをWin32へ描く。Run/Step、Walk/Jump/Floor、Save/Load/Replay/Resetを実controlへ接続した。`--load` / `project open --save`は正常Close後の完全保存も別Windowで開き、pendingを維持してpauseから再開する。

SDK v3 `physics-walk-v1`はゲーム8SourceとProjectを生成し、namespace置換だけで同じゲームを構築する。6公開Project参照、固定Shader一覧、各生成fileの実hash、factory、PHYWALK1/64Hzの範囲をmanifestへ残す。`project create --template PhysicsWalk` / `project open`で専用runnerへ明示dispatchする。Console用pipeline/GPU Game Viewは具体的な診断で拒否する。

## 検証

最終統合は[game-sdk-20261004-v2原本](../artifacts/physics-game/game-sdk-20261004-v2/report.json)。Windows x64・RTX 4070 Laptop GPUのSample/生成SDK×CoreCLR/NativeAOTが各451検査（CPU448＋GPU3）成功した。各433行/17,500,013bytesの完全ゲームSave・Session Save・mapped Trigger・Hitは全bytes一致し、SHA256は`09a4244d182a310fc891392e6745e2c0a50f0b128e5b41c3fd8344628d249f7c`。26子command、43件の全bytes比較、282Sourceの実行前後変更0を確認した。CLI本体はCoreCLRで、NativeAOTの実行確認はゲーム本体を対象とする。

|profile|runtime|main PID|通常再開 PID|段差途中再開 PID|
|---|---|---:|---:|---:|
|Sample|CoreCLR|38976|43760|58060|
|Sample|NativeAOT|57784|40420|29224|
|SDK|CoreCLR|30296|42480|57040|
|SDK|NativeAOT|26416|56724|53116|

通常Tick8/適用16record/5,469bytesと、低速段差途中Tick165/330record/35,846bytesは各pending2件を持つ。8つの別PIDがそれぞれ128Tick再開し、suffix全行と最終Saveを主processの期待値に一致させた。通常再開は30,080bytes、段差途中再開は60,381bytesの完全Saveに到達する。

各GPU runは実Windowの174成功操作・83 Step・175 Frameを確認した。Loadの巻き戻しがあるため最終Tick81と実Step83回を区別する。歩行/床carry/段差到達、Jump/Floorの保留SaveとLoad、Replay、方向入力のfocus解除、正常Closeを実controlへ通した。Runは切替操作の確認で、時間駆動64Hz継続性能の測定ではない。各RendererはCreated89/Destroyed89/live0/allocation0、peak4,492,064bytes、submitted/completed179、poisoned=false。最終RGBA SHA256は`fab0bdd2d397c9c7b61edb1356cd5ac71cd5b813fcd5dc98c94c00369e1fc33c`で全4run一致、GPU保留3,909bytes/最終19,465bytes・正常Close SaveとPNGも全bytes一致した。[段差到達の実画面](../artifacts/physics-game/game-sdk-20261004-v2/Sample-CoreCLR/goal-window.png)を参照する。

旧既定SDK v2のserializerと生成を保持し、新SDK v3の8Sourceはnamespace置換だけでSampleと一致、9生成fileの実hashと6公開Project参照を検査した。不正templateは出力を作らず拒否し、PhysicsWalkにConsole用GPUオプションを渡した場合も起動前に拒否した。Sampleのlocked restoreと、生成SDKの初回restore後のlocked restoreに成功し、既存外部依存のversion/contentHashは変更していない。

追加の[CLI実起動・保存再開原本](../artifacts/physics-game/open-proof-20261004-v2/report.json)も成功した。CoreCLR CLI PID54572/39464が生成SDKのCoreCLR game PID44336/NativeAOT game PID13448を別processで開き、CLI終了後の可視Window存続とHWND所有PIDを確認した。正常WM_CLOSE前にkernel process handleを保持し、wait成功・取得成功・実終了コード0を確認した。各3Frame、Renderer89/89/live0/allocation0、submitted/completed7。Tick8のpending2件を含む5,469bytesの全SaveはClose後も一致し、SHA256は`ab5e550e0f0ceae5e7714f2d4545634db99e2c4b0188aa1a0ba9d24d1dc97243`。登録済み282Sourceも追加実行前後変更0。

日常確認は`eng/verify-physics-game.ps1 -OutputDirectory <new> -Gpu`。可視起動は`eng/engine.ps1 physics game --output <new>`、SDKは`eng/engine.ps1 project create --template PhysicsWalk --name MyWalk --path games/MyWalk`から`project open --path games/MyWalk`。保存再開には`physics game --load <save> --output <new>`または`project open --path games/MyWalk --save <save>`を使う。起動後はpause、矢印/Spaceと画面controlで操作する。

## 事前run・失敗原本

事前CoreCLR `artifacts/physics-game/preflight-20261004-v3`は447検査成功、433行/17,500,013bytes。直接Sessionの全State/pose/Trigger/Hit一致、25cm carry・段差・Jump、描画のUUID/姿勢と所有隔離、hash/re-hashしたheader/tape/nested pendingの拒否保持、合法pendingでcarry S/8＋walk S/64がcontroller変位上限を超えるStep拒否保持、保留2件と段差途中から各128Tickの同process再開を確認した。Library57Sourceは前Lab v3のSource記録と変更0。

初回preflight v1はPNG包装fileの追加前にcompileが失敗し、追加後CPUはFrame canonical文字列とraw bytesのhash混同をFRAME_STATE_HASHで検出した。v2はこの修正後、床の合法上昇を拒否と誤認した検証を検出し、実際に上限を超えるcarry＋walkの負対照へ修正した。v3成功後の差分は実資源identity hash、合法別履歴の検査、interactive再開とSDK/CLIに関するもの。失敗原本は保持する。

統合`artifacts/physics-game/game-sdk-20261004-v1`はCLI生成・旧既定v2生成・不正template/Consoleオプション拒否・shader/locked restore/Buildが成功したが、PowerShellの単一引数prefixがstringへ展開されDLLとオプションが結合した。ゲーム子processは実行されていない。prefixをstring配列として修正し、このrunを機能検査の成功に数えない。282Source変更0を記録した。

追加CLI proofの[v1失敗原本](../artifacts/physics-game/open-proof-20261004-v1/failure.json)は、CoreCLR Windowの正常Close後に検証helperのProcess.ExitCode判定が失敗した。ゲーム自身のreportはpassed/closed・資源0、完全Saveも元と一致したが、helperが観測した終了コードの実値は保存していないため原因は断定しない。v2 helperで終了要求前のkernel handle保持・HWND所有PID・native wait/exit codeを記録し、両ゲームRuntimeの実終了コード0を確認した。production Sourceは変更していない。

## 範囲

固定6root・単一controllerのゲーム/SDK sampleであり、一般mutable ECS/構造変更、複数controller、dynamic push、回転platform、SDK Console/Reload、長期性能/ARM64/他OS/G5、全旧回帰/fresh clone/CI/正式保存点は追加認証しない。表示はVulkan readback→Win32/GDIで、GPU直接Present/性能とは分ける。
