# エンジン既定50Hzと固定更新制御

2026-10-16。ユーザー指定により、エンジン側の既定を50 Hzとし、Unity FixedUpdateと同様に描画と独立した固定更新をHostがエンジン時計へ通知する構成へ変更した。[契約](../spec/engine-fixed-update-v1.md)／[公開最小例と検証入口](../tests/Engine.FixedUpdate.Probe/README.md)。

Coreの`FixedStepLoop`は整数creditで0〜8回を実行し、各成功更新だけを消費する。false、例外、rate不一致、callback再入、Pause/Resume/Resetを扱う。Developmentの旧公開クラスはCore facadeへ移行した。非同期Hostは既存atomic batch・capture・GPU FIFOを保ち、認証されたreceiptの実Tick差だけをownerが消費する。旧epoch完了は新時計へ適用しない。

新規GameSessionを50 Hzへ変更し、保存済み64 Hzは既存PhysicsContractで区別する。Q32.32 dtは丸めた絶対境界の差で50 Tick=1秒。旧3引数SpherePhysics.Advanceは64 Hzの演算順を保持する。Windows/Browser/Developmentは保存rateへ時計を再束縛し、Browserの独自60 Hz accumulatorを除去した。Browserは0 Tick frame間のgateを数えて保持し、更新成功時だけ消費する。最大31pressを保持し、上限超過は拒否する。物理更新後の描画はbatchに対して1回。

Riceの省略constructor、Adaptive/Sphere、およびLabの省略solver/shapeをAdaptive/Sphere/50 Hz/Alignedへ統一した。旧solver明示指定と旧snapshotのrate・motion・Compatible/Refinedは保持する。旧数値oracleを持つRiceProbeの19ファイル39constructorとGameplay.Probeの固定64 fixtureは、旧rateを明示して期待値を維持した。一般Rigid/Joint/Controller/Batchedの64 Hz証明・保存契約は互換profileであり、今回50 Hz積分へ変換していない。

検証はSDK10.0.401/.NET10.0.12、Debian13 x64 cloud。Build/engine実行は直列、旧runを上書きしない。1552入力のv1を凍結し、consumerの期待修正・診断表示・CLI helpだけを更新したv2/v3を別保存した。v3はCLI content4入力を含む1556入力。Productionの時計・ゲーム・物理・Browser・Host本体はv1から不変。ConsoleのGPU測定report表示1行のみv3に含む。

- Core時計・BigInteger独立境界oracle・Development atomic batch: **147 checks成功**。
- GameSession/Browser/Rice統合: **38 checks成功**。30/60/144fpsの1秒=50 Tick・Save同一、旧64の正確な演算/Load/replay、未知tag/rate不一致の保持、入力再試行、2gate edge、hidden/UI pause/resume、goal停止、catchup8を確認。
- Linux x64 NativeAOTの実shared library C ABI: **69 checks成功**。実`engine_update(double,int,int,int)`、複数gate、50 Tick、保存/Load/rebase/逆行拒否/hiddenを確認。browser-wasmの実行とは区別する。
- Rice focusedのfixed50/aligned50/refined/adaptive/tangent-packing/sphere/preparation: **7 suite成功**、Failures全0。

一次統合Probeはgateのup raw packetもState.InputSequenceへ含めるというfixture誤期待で失敗した。既存InputRouterはgateのdownだけをactionへ変換するため、期待sequenceを1/2/3へ修正した。production/input規則/閾値は変えていない。原失敗をv1に保持し、v2は同じ5本のengine DLLをbyte一致で再利用してconsumerのみ再buildした。

Native publishの初回はsandboxのMSBuild TaskHost通信でMSB4216/4027。既存の同障害記録を照合し、同じ凍結source・同じoffline publishを承認された制限外経路で実行して成功した。初回失敗と復旧logを両方保持する。Consoleの初回restoreは共有cacheにSilk.NET.VulkanがなかったためNU1101。既存checkout側の同version cacheを追加sourceとして復旧し、依存versionを変更していない。

Windows Hostを含む統合consumer、Development、RiceProbe、Browser NativeAOT、Development Console、Lab、旧Gameplay.Probeの計8成功Build/publishは警告0・error0。ConsoleはEnableGameDevelopment=trueでlive経路を含むmanaged compile。Lab headlessは設定省略Adaptive/Sphere/50 Hz、明示Cached/Capsule/64 Hz、明示Adaptive/Sphere/64 Hzを各256粒1 Tickで確認した。旧Gameplayのfixed64 CPU suiteは344 checks成功。JavaScript構文とCRLFを考慮した差分検査も合格。小さい[集計](../tests/Engine.FixedUpdate.Probe/results.json)を保持する。原本はartifacts/engine-fixed50-cloud-20261016のv1/v2/v3で、SDK/cache/各製品はprivate領域に分離。

Windows可視UI/GPU/browser-wasm/他CPU/SDK配布は未実行。今回の合成時刻確認は処理時間20ms以下や安定50 Hz性能の証明ではなく、既存の米Refined42/100超過の性能結果を置き換えない。SDK/cache/製品/測定原本はGitへ送らず、再現driverと小さい集計だけを保存する。Actionsはユーザー指定に従いskipする。
