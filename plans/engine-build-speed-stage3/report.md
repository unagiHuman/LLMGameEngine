# Build速度改善：区切り3の実装と残件

## 範囲と結果

`codex/build-speed`、`artifacts/worktrees/engine-iteration`。標準browser-surfaceに常駐試行hostと試行専用Buildを追加し、新規ゲームの主要経路を確認した。Bの独自hostへの接続と汎用ゲーム保存は未完了であり、区切り3全体の完了・正式受入は宣言しない。公開SDK、他worktree、指定されたゲームは変更せず、merge・push・SDK公開はしていない。

`dev-game.ps1` はstdinのJSON一行を明示操作とし、自動watchはしない。試行Shaderを既定とし、候補の検査・GPU準備・交換は既存のゲーム所有Reloadを呼ぶ。入力をSHA-256で照合し、安全に分類できないC#変更は変更fileを示す `GAME_DEV_REBUILD_REQUIRED` で実Build・再起動する。標準テンプレート全体とprojectの一致を条件に、Surfaceの特定emission定数だけはShader宣言として扱う。外部の `plan.json`／`scene.json` も指定できるが、実行中host所有のcameraとsphere LODの編集は診断して拒否する。一般のC# Shader／Scene編集は現状再Buildであり、任意の作者C#全体を常駐交換できるものではない。

試行Buildは毎回SDKを全量検査し、同じBuild内のCookとMSBuildへ既存receiptを共有する。試行に限り製品一覧・製品receiptとrender世代の製品への複製を省略する。Release／NativeAOT／ZIPの入口は変更せず、通常の `run-game.ps1` はreceiptのない試行成果物を `GAME_RUN_PRODUCT_STALE` で拒否した。最終試行世代の配布用Shader走査も `GAME_SHADER_ITERATION_NOT_RELEASABLE` で拒否した。固定tickによる比較用captureを追加した。Desktop再起動時にはcamera・tickとSceneの切替状態を保存復元する。任意ゲームの保存とGPU Historyのcheckpointは実装していない。

## 変更から絵まで

全dotnet processに指定の3環境変数を設定した。GPUを使う間は共有lockを自己tokenで取得し、他者のlockは30秒ごとに待機し、消去していない。各時刻のCPU・lock・他Build候補は `*-load.jsonl`、全計測の要約は `timing-summary.json`。監視はsamplingであり短い重複を見逃す可能性がある。※は別Buildを観測。lock待ちと人間の編集時間は含まない。

| 新規ゲーム、操作 | 区切り1 | 区切り2 | 区切り2b | 区切り3 | 区切り3のCPU・lock・別Build |
|---|---:|---:|---:|---:|---|
| Shader変更1回目→絵 | 37.578秒 | 42.844秒 | 43.597秒※ | 11.848秒 | 19.2–35.7%、owned、重複未観測 |
| Shader変更2回目→絵 | — | — | — | 11.974秒 | 21.6–32.8%、owned、重複未観測 |
| C#ロジック変更→再起動→絵 | 35.040秒 | 38.569秒 | 29.630秒 | 34.060秒 | 3.5–28.6%、owned、重複未観測 |
| 材質宣言変更→絵 | — | — | — | 6.629秒 | 14.0–39.2%、owned、重複未観測 |
| Scene宣言変更→絵 | — | — | — | 6.618秒 | 29.4–30.7%、owned、重複未観測 |

区切り2b・3のShaderはiteration、区切り1・2は通常設定であり、同条件の速度差とは限らない。各値は単回でcache・負荷も異なる。最終ロジック34.060秒のBuild内訳は先頭SDK全量検査4.657秒、Cook wrapper 8.570秒（内訳：receipt照合1.185、exporter Build 2.772、export 2.628、surface Cook 1.941）、restore 0.695秒、ゲームcompile 10.789秒。Build先頭の `SDK_BINARY_FULL_VERIFICATION` 1回と内側の `SDK_BINARY_RECEIPT_MATCH` 2回を確認し、製品一覧は0.001秒だった。残りはprocess・停止／再起動・撮影等。Shader 10秒目安に約1.85–1.97秒、ロジック5秒目安に29.06秒届いていない。次は作者exportとprocess起動、C# compile、SDK全量検査を安全に短縮する設計が要る。

B写しの区切り1／2／2bはロジック16.177／18.668／19.140秒、Shader 50.733／18.818／34.399秒。Bは独自host・独自Cookで標準ゲーム所有Reloadの接続口がなく、今回 `GAME_DEV_HOST_UNSUPPORTED` と具体的に診断した。Bのadapter、常駐時間、変更後画像比較は未実施。

## 候補失敗、資源と画像

無効な材質は `MATERIAL_UNSUPPORTED` でCook拒否し、次の正しい材質で復帰した。材質復帰6.682秒（CPU 18.6–22.8%、lock owned、別Build未観測）。camera変更は `GAME_DEV_REBUILD_REQUIRED` で拒否した。破損候補は受理済みgenerationを変更せず、呼出し直前・直後のLOD crossfade History保存byteも一致し、続く正常候補を受理した。これはCPUのLOD Historyについての直接確認であり、このSceneで未使用のGPU temporal History全種を検証したわけではない。

既存のWindows self-testでも、候補GPU描画の `CAMERA_LIGHT_INVALID` と表示接続の `RELOAD_TEST_CONNECTION_FAILURE` を注入し、いずれも旧世代保持・回収を確認した。9.452秒、CPU 20.1–28.8%、lock owned、別Build本体は未観測だがcompiler/serverの活動候補あり。

同一processでさらに20回Reloadし、各段のrenderer live資源212、論理割当223,108,576 byteが一定だった。回収された21旧世代はrenderer・presenter・handleの生成／破棄が一致した。`nvidia-smi` のGPU全体使用量は初期1288 MiB、20回の標本1287 MiBで、継続増加は観測しなかった。他processを含むGPU全体値であり、process単位の厳密な割当証明ではない。

同じiteration条件・固定tick 10の1920×1080画像は、Shader変更後、ロジック再起動後、材質／Scene変更後の各々で通常Build画像と全画素一致した。通常Build 14.969秒（CPU 9.2–40.0%、lock owned、別Build未観測）、通常hostのself-test撮影8.496秒（CPU 15.4–32.6%、同条件）。Scene画像の通常比較には同じ世代と描画経路の先行版hostを使った。単一Scene・時刻の機能比較であり、画質・時間品質の受理ではない。

## その他の確認と残件

最終templateの開発Buildは成功、警告・エラー0。17.028秒、CPU 17.6–47.7%、lock other、別Buildと重複。生成ゲームのCPU Host 31条件・Scene 84条件は成功（6.865秒、CPU 23.3–32.9%、lock other、別Buildと重複）。hash分類fixtureは同じmtimeのShader変更、別C#追加、project変更、外部Scene変更を検査。camera／sphere LODの変更を検出し、材質変更はその対象外であることも確認した。標準Buildに開発用 `AuthoringDirectory` を渡す負例は拒否した。

実GPU hostのrestart fixtureはtick 40から41へ、camera、localLights／castShadows／polished／forceDetail／crossfadeLodを復元した（2.313秒、CPU 14.9%、lock owned、別Build未観測）。これはDesktop自身の状態であり、別の `HostLab` 40-byte保存や任意ゲーム状態の実行中復元を証明しない。Bのadapterと保存契約、一般の作者C#の安全な切分け、GPU temporal Historyの失敗時直接確認が残る。

最終版を反映した非公開SDKコピーで検査したが、新たな完全SDK export、NativeAOT実行、全Target・長期性能・画質の正式受入は行っていない。共有GPU lockに記されたPIDが一時見えず、所有処理が不明な間は変更せず30秒ごとに待機し、解放後に最終確認を実施した。
