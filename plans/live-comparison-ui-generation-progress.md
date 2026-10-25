# Live比較UIとclock・History世代の記録

2026-10-12。前工程の[Live差分反映・比較Session](live-authoring-session-progress.md)と[resource付き部品診断](ocean-resource-components-inspection-progress.md)に続く、制作支援の工程。[画面操作](../spec/live-comparison-ui-v1.md)／[世代記録](../spec/live-session-generation-v1.md)を参照する。

## 実装

Windows CoreCLRのGraphicsShowcase Liveで、Kキーまたは `eng/render-session.ps1 -Command show` から比較画面を開く。Pause／Play、Seek、Camera保存・復元、Authored／Free、Capture A／B、比較HTMLへの入口を追加した。入力途中の文字列をclock更新で上書きせず、数値・revision・容量の検査はCLIと同じSession処理へ送る。

命令IDが一致する返信までmutationを無効にする。Captureのacceptedでは解除せず、実Present／PNGのcompletedまたはrejectedを待つ。UI返信をconsumerが受け取るまでCLIを待機させ、同時命令による返信消失を防ぐ。Reloadのmetadata更新は未送信のPause／Camera同期指示を保持する。Game ViewのSpace／F／RMBも同じSession命令へ接続し、Camera変更は受理後に適用する。RMBは受理時まで押され、Game Viewにfocusがある場合にlookを開始する。

Capture時だけ、GPU Historyのreset直後と最終Draw完了後のId・Resource・Source・Space・Generation・Frames、clock列、実sequenceをコピーする。ColdはFrames=0、最後はWarmup+1。途中resetや観測位置のズレは具体的なCodeで拒否する。最終tokenはそのDrawのownerから採り、同じPresent ACKまで保持する。世代検査の失敗はCaptureだけを拒否し、旧labelとLive hostを維持する。

A/B間の実Generation番号は別でもよい。各Capture内の世代一貫性、同じlayoutとclock列を検査する。旧receiptは観測なしのscopeとして明示し、新receiptとの混在を拒否する。Tidalは現在CPU reset hookを提供しないため、ModuleReset=falseを正しく記録する。GPU Historyとclockの再生を、任意Simulationのrollbackと扱わない。

## 対象製品と確認

固定製品は `artifacts/live-session-ui-20261012/build-v5/products`。Liveだけのfocused BuildでMSBuild 7.48秒、wall 7.784秒、警告0／error0。Core／Rendering／Vulkan／Rendering.Liveの4 DLLは前工程の固定製品をhash一致で再利用し、Liveの36入力を保存した。全SDK／全root／NativeAOT／他TargetのBuildではない。

新CPU確認は世代44項目（build-v3、`cpu-generation-v2`）とUI43項目（最終build-v5、`cpu-ui-v3`）。世代checker／SessionのSourceはv3からv5で同一、後続変更はnative入力・通知に限る。旧Session23項目や部品の旧suiteを再実行・合算しない。

実機の初回 `gpu-v1` は66確認を通過し、67番目のfixture `A12-clock-policy` で停止した。実A receiptのclock・4History・Cold0／Final13・generation8は正しかったが、fixtureが未実装のModuleReset hookをtrueと要求していた。hostは正常終了し、producer863／863・consumer25／25・共有handle9／9、process1／1、retired context0を確認した。このrunの失敗原本と対象製品を保持する。

Static Cameraでは通常のreportを毎frame保存しない。初回harnessの120Present待ちは古いmetadata reportを見て停止したため、rootが同じowned比較画面のshowを要求して次のmetadataを取得した。原本は `gpu-v1/run-integration-observed.ps1` と `root-show-note.txt` に保存し、再現用harnessは最初の実Presentからshowするよう修正した。

残る実機確認だけを `run-remaining.ps1` と新しい `gpu-v2` で行い、成功済みのUI操作一式は反復しなかった。A/B・条件拒否・再表示・正常終了まで66確認がpassed。67番のfixture `frame-timings-disabled` はTidal wrapperが要求した環境変数0を1へ上書きするためfailedとなった。実記録は180 CPU frame timing／容量4096で、GPU profileは要求していない。失敗原本を保持し、終了済み記録から残る回収を別検査する。環境変数0で計測が無効になったとは主張しない。

| Capture | 実sequence | 最終clock | 4Historyのcold→final | Generation |
| --- | --- | --- | --- | --- |
| A12 | 61 | .20000002 s | 0→13 | 3 |
| B12 | 91 | .20000002 s | 0→13 | 5 |
| B13 | 143 | .21666668 s | 0→14 | 7 |

A12／B12の1920×1080 PNG SHAは双方 `438e2460e3f12e1c97cf59418eba26abca2e04d62184fb12ad2a6c6ef4219999`。このrunではGPU cold replayから同じ実画面になった。CPU reset hookはfalseであり、一般CPU状態の再現保証ではない。Warmup13のB13は別PNG SHAになり、Compareは `LIVE_SESSION_COMPARISON_CONDITIONS` を返した。旧比較HTML／JSONのhashを保持した。

[自己完結の実A/B比較](../artifacts/live-session-ui-20261012/final-verification/comparison.html)と保存PNGを残した。共有表示は1440×810、producer Captureは1920×1080。主Game Viewは180Present、通常画像readback／CPU画像転送0。K画面をhide／showして同じowned HWNDを再利用し、主表示の継続を確認した。native本文は569→1702文字へ変化し、実GetWindowTextのSHAを観測した。外部browserを自動操作していない。

24作者Pass／4Historyを維持し、新Cook0／Shader compiler0／persistent cache hit35。初回Presentは60.523秒で、この工程で初期化高速化やGPU時間・60FPSを認証しない。gpu-v1のUI／CLI命令ケースは両reply完了を確認したが、CLI publish時のpending観測はfalseだったため、実競合タイミングが成立したとは主張しない。重複ACK／旧sequence／CLI待機の条件は新CPU checkerで確認した。

`verify-closed.ps1` は終了済みgpu-v2の記録だけを読み、66確認passed。旧suiteやGPUの再実行ではなく、wrapperが有効にしたCPU frame timing、3PNGとreceipt、凍結game入力18fileのhash、比較保持、資源回収の照合である。producer863／863・consumer25／25、共有handle9／9、process1／1、live資源／allocation0、consumer終了確認、retired context0。結果は [final-verification/summary.json](../artifacts/live-session-ui-20261012/final-verification/summary.json)、Build／Source／製品／CPU／実runの索引は [completion.json](../artifacts/live-session-ui-20261012/completion.json) に保存した。gpu-v1とgpu-v2のraw summaryはfixture failedのまま保持し、成功結果へ書き替えていない。

途中Build-v1の4件のnullable compile errorは修正し、失敗logを保存した。v2／v3／v4の途中製品とCPU対象を最終v5へ付け替えない。初回CPU実行でsystem .NET 8のapphostが.NET 10を見つけなかったため、固定工具 `.tools/dotnet/dotnet.exe` とDLLから実行した。現行runtimeやSDKをインストールし直していない。

## 負荷と次工程

通常frameのGraph走査・History snapshot・画像readbackは追加していない。開いている比較画面のclockは最大250msごと、status本文は操作／Reload／Capture完了時だけ更新する。clockだけの更新ではlive.jsonを保存しない。画像は明示Capture／比較だけで読む。

次は保存したCamera・Capture条件・receiptの永続復元と互換検査、その後、同じ制作課題で実LLMの成功率・修正回数・操作数・時間を測る。GPU構造差分、全DebugConsole profile、一般Simulation checkpoint／rollback、海の参照品質・高速化・60FPSは残務として維持する。
