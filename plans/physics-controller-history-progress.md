# Controllerの長時間実行・直近履歴

動的SceneのBody／Joint／地形編集との統合は、後続の[v22進捗](physics-controller-scene-editing-progress.md)／[公開契約](../spec/physics-controller-scene-editing-v22.md)を参照。以下はfixed21の実装・確認時点の記録である。

2026-10-07の「履歴は1秒前からでよい」「ではこれで進めてください」に対応した。公開契約・保存の信頼境界・C#／CLI例は[v21](../spec/physics-controller-history-v21.md)。[v20制作接続](physics-controller-production-progress.md)と[ログ切替](physics-controller-production-progress.md#2026-10-07-試遊通常テストのログ切替)の次工程として扱い、旧結果は履歴として残す。

## 現在地

Game・host・Lab・Console／SDKの実装と、直接関係するWindows x64のCPU確認を終えた。4096Tickを越える実走と、新保存からのCoreCLR／NativeAOT再開を確認した。実GPU表示・長期品質・64Hz性能の再認証は行っていない。

- 新ControllerのPHYCGM21／PHYLAB21に、完全numeric checkpointと保持したlossless一次入力を接続した。
- 既定1sは64Tickごとに2世代checkpointを更新し、開始／Reset直後を除き64〜127Tickを保持する。5s／10s／Fullも明示選択できる。
- 新Gameの4096Tick制限を外した。64bit権威Tickを維持し、描画の32bit counterを循環表示へ分けた。長期性能・安定性を実証した意味ではない。
- rolling hostはControl v2で単一active Sourceを保持し、Game cutoff変更時は現在の受理Stateへjournalをrebaseする。旧Method境界を現在Sourceで再演しない。
- Console・ControllerProduction Lab・新規生成SDK9の `--history`、InspectとHUDの保持範囲へ接続した。診断 `--log-level` は独立。
- ResetでGameの履歴を区切る。新v21は旧PHYCGM20／PHYLAB20を自動移行せず拒否する。旧Lab15以下の4096Tick契約・旧numeric Solverは維持する。

FullでもGameの8192command／16MiB予算を維持する。rollingも同じcommand／保存上限を持ち、Stepなしで大量の入力を送った場合の容量制限は残る。Detailed診断は全operationを記録するため、保存の再生範囲を短くしてもディスク全体が一定になるとはしない。

## 対象確認の結果

- `tests/Engine.Physics.ControllerHistory.Probe` のCoreCLRは60条件passed。Dynamic16／Joint18安定化の63／64／127／128／129TickをFullのnumeric全bytesと比較し、Yaw17を4097Tickまで実走した。5s／10s、pending、Reset、rehashed不正Score／sequence／checkpoint、旧20拒否・失敗旧State保持を確認した。
- 1sのYaw17保存はTick129と4097で同じ6,195bytes。Tick4097では基点4032、保持65Tick／65command。この代表Sceneの保存量がsession年齢で増えない結果であり、任意Scene・入力密度の容量を同じ値へ保証しない。
- pending入りのTick4097保存から、別PIDのCoreCLRとNativeAOTを各8Tick再開。各3条件passedで、Tick4105の完全保存6,587bytesがproducerの予測と一致した。NativeAOTはこのcodec／短いnumeric再開だけで、NativeのConsole・GPU全経路とは区別する。
- `Engine.Development.Probe --bounded-history-only` は34条件passed。fake gameで17,000操作・70Source境界、bounded rebaseとFull v1互換、不正metadata拒否を確認した。実物理hostでもMethod Source境界後の外部Load／cached Replayの全保存一致を確認した。fakeの70境界は実IL Reloadの70回実行ではない。
- `Engine.Physics.Lab --production-history-only` はDynamic16／非安定化の10条件passed、129Tick。GPUを起動せずCPUの公開Frame、pending保存、Fork、Capture採用前失敗、Reset、旧Lab15を確認した。
- CoreCLRの新Probe／Lab／Console／CLI／生成SDK9は警告0・エラー0でBuild。SDK9生成はserializer `DEVHOST1/PHYCGM21`。生成SDKの実CPU Runnerは既存短いログhelper80条件passedで、4ログ設定の完全保存一致と別PID exact restartを確認した。

- 生成SDK Runnerの追加21条件passed。明示5s／playの1Step保存から別PIDへhistory指定を省略して再開し、保持policyと完全DEVHOST bytesが一致した。明示1sの不一致は `CONTROLLER_GAME_LAUNCH_HISTORY` でready前に拒否した。built CLI／Consoleの不正history・旧profileは追加3条件で準備／UI開始前に拒否。PowerShellのparse2件と準備前拒否5件も確認した。

実行の短いreportと必要な再開checkpointは `artifacts/history21` に残す。Scene／Solverの全旧回帰、複数CPU、長期seedの追加は行わない。

Labはbuilt製品の `--production-history-only --controller-profile Dynamic16 --stabilized false --output <new>` に専用129TickのCPU確認を用意した。1sの64..129Tick保持、pending保存、Fork隔離、採用前Capture失敗の全保持、Replay全保存一致、旧20拒否、Reset、旧Lab15保持に限定し、GPUを起動しない。生成したPHYLAB21は既存の短いresume入口へ渡せる。

対象文書・PowerShellの読み取り／parseは編集段階の確認であり、数値実行の成功やGPU表示の証拠には数えない。追加の長期seed・NativeAOT全制作経路／他CPU・全旧回帰・CI・正式保存点は今回の確認と分ける。

## 残る範囲

checkpoint以前の到達経緯は全再演して証明しない。外部保存の復元基点を信頼する範囲と、保持区間内の厳密再実行を区別する。過去の全Source／任意時刻へ戻るtime travel、署名付き外部checkpointの生成履歴認証、旧v20の保存移行は本工程に含めない。

長時間の実Scene品質・64Hz性能、live可変ECSとの新Controller統合、Controller機能の合成、一般品質／他Target、物理Alpha全体の正式受入は後続。今回の進捗を原W48／G5全体の完了と扱わない。

## 原計画との対応

[長期計画](CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)§6のlossless Replay／lossy Telemetryの区別、§9の完全numeric Stateと再現性・妥当性の分離、§17の実測評価、§22の認証範囲を参照した。[104週計画](CSharp_LLM_First_Engine_Weekly_Plan_104w.md)W17／W19のring診断とSnapshot、W44の完全保存・再開、W47のLab、W48の長時間・再起動受入に関係する。原計画の文書は設計提案で、今回の実装だけで各週全体を完成扱いしない。

## 実行時の補足

最初のprivate restoreは既存lockと競合してNU1005で失敗した。専用NuGetLockFilePathを指定して修正し、Sourceの既存lockは変更していない。skill-creatorのquick_validateはこのPythonのPyYAML不在で起動できなかったため、既存frontmatterと実在する仕様／CLIの受理条件を直接確認した。依存Packageの追加は行わない。

## 後片付け

確認終了後、今回のbuild／publish製品・生成SDK・Runnerの詳細packet／code製品・重複保存・checkout内dotnet-homeを削除した。削除1,724file／553,452,127bytes（約528MiB）。短いreport・SDK manifest・必要なGame／Lab／SDK checkpointだけを約67KB残す。共有junctionの.tools／NuGet、既存受入証拠、別作業のcacheは対象外。集約はartifacts/history21/acceptance-summary.json。
