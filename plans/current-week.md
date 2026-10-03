# 現在の週と引継ぎ

更新日: 2026-10-03（日本時間）。現在: P6 W65〜W76のWindows制作基盤を実装し、保存Source `7cb0996` のfresh clone両Runtime/実GPU/ゲーム/配布版502検査と[同Source CPU CI 36881989751](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36881989751)成功を確認した。独立P6監査60,503・旧回帰/保存物監査85,272検査、4 ZIP全19,713file再展開照合まで完了。[P6進捗・起動](p6-progress.md)・[事前受入](../spec/p6-windows-acceptance.md)を参照。W29〜64の汎用Physics/G5・他Host/G6と全Target G7は未達として残す。直前のW21〜W28はSource `4f2dfd4`のfresh clone両Runtime/実GPU、hosted CPU CI、独立84,979検査・保存物43,571検査・全ZIP照合を確認済み。W20のG2未測定/log負荷5%未達と他Target未検証は引き継ぐ。実機詳細とARM64比較はユーザー指示で後回し。
全104週の暦日や週末を固定したものではない。

|項目|状態|
|---|---|
|W1の主目的|要件・C#所有境界・SDK/依存・Target/実機・CIを整理し、Windowsで空Coreを実起動する|
|実装方針|他Platformを意識しつつWindowsを基点に進める。実機詳細の棚卸しは後回し|
|W1全体|最低受入達成。GitHub CIと証拠保存完了、実機詳細は後回し|
|W2|Windows x64の試作を検証。各Runtime3155検査とraw一致。ARM64を含む原計画の全受入は未完了|
|W3|Windows最小受入完了。Commit4131fa4で両Runtimeの実GPU三角形・Shader交換、CoreCLR method更新、hosted CPU CI成功。既存Shader資産は未提供|
|Day 1受入|完了。Windows x64 CoreCLR/NativeAOTの空Core起動、locked restore、引数拒否、証拠を確認|
|現在の実装|Core＋Runner、Q32.32/1軸球運動、Vulkan描画/Compute、正規Scene/ECS/CLI、Win32 GameView、Component生成、Runtime限定編集、3Dコース、Repository/Roslyn/Context/MCP、Telemetry/glTF cook/別Runner/Checkpoint/Replay差分|
|数値候補|Int128中間演算、nearest ties-to-even、checked overflow。ADR0004でWindows初期使用。ARM64/正式性能予算は未検証|
|SDK|10.0.401固定 / runtime 10.0.12 / net10.0 / C#14|
|実行証拠|[Day 1報告](day1-report.md) / [W1の追加作業](w1-progress.md)とそこから辿るreport/log/生成物|
|W2証拠|[W2進捗](w2-progress.md) / [試作契約](../spec/numeric-prototype.md) / [採否記録](../adr/0002-w2-fixed-point-candidate.md)|
|W3証拠|[W3進捗](w3-progress.md) / [試作仕様](../spec/rendering-reload-prototype.md) / [判断記録](../adr/0003-w3-vulkan-and-reload-feasibility.md)|
|W4以降|[Windows核の進捗](windows-foundation-progress.md) / [試験前受入](../spec/windows-foundation-acceptance.md) / [使用範囲の判断](../adr/0004-windows-foundation-selection.md)|
|W11|[3Dコースの進捗・起動](w11-progress.md) / [受入](../spec/w11-course-acceptance.md) / [判断](../adr/0005-w11-kinematic-course.md)。Source `e1b2230`のfresh cloneで各Runtime116headless/35GPU-UI検査、13 replay/5 course frames/4 depth対照が成功。独立282検査成功|
|v1要件/Target状態|[要件](../spec/requirements.md) / [対応表](../spec/platform-matrix.md)|
|人間時間|週20時間は計画仮定。実績は未計測|
|再現/保存点|`2df6116`からGit bundle経由の新規cloneで両Runtime起動確認。空NuGet cache・新SDK展開、証拠ZIP保存|
|W1 Commit/CI|[CI run 36795773609](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36795773609)、Commit `25d9ccf`で両Runtime起動成功|
|W2 Commit/CI|[CI run 36799122436](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36799122436)成功、実装Commit `0826bab`。各3155検査、source23件/生成物16件のhash一致、ローカル/hosted raw全文一致|
|W3 Commit/CI|[CI run 36802347851](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36802347851)成功、実装Commit `4131fa4`。ローカルGPU/Shader交換・CoreCLR更新確認。CIはGPU未検証|
|W4〜W10保存点/CI|実装`3e2f836`のfreshclone実GPU成功。保存設定だけを直した`095ad25`の[CI run 36811598262](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36811598262)成功、artifact欠落0。共有204 source/CPU全文一致、原計画の全ゲート完了ではない|
|W11保存点/CI|Source `e1b2230`の[CI run 36822419084](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36822419084)成功。CPU/Shader生成を確認。CIのGPU/UIは未検証、詳細の照合と保存物は[W11進捗](w11-progress.md)|
|W12〜W20|[検索・診断の進捗](w12-w20-progress.md)と[事前受入](../spec/w12-w20-windows-acceptance.md)。`bae20ca`のfresh実GPU/CPU CI成功。検索87/診断82統合、各Runtime CPU52/UI19。検索p95達成、log≤5%/G2未達。CI欠落/余剰0、独立22,399検査成功|
|W21〜W28|[Reload Alpha進捗](w21-w28-progress.md)と[使用範囲](../spec/reload-alpha.md)。`4f2dfd4`のfresh実GPU/[CI 36853234079](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36853234079)成功。100実method更新、各Runtime100別process再起動/各資源100GPU交換、移行・失敗復帰を確認。Source313件/保存物欠落余剰0。一般World Snapshot・可視操作・他Targetは未認証|
|P6 W65〜W76|[Windows制作基盤・Gravity Gate](p6-progress.md)。Graph/PBR/shadow/skin/instancing、Input/UI/audio、Scene/Prefab/save/migration/cache、固定State SDK template、画像candidate/Inspector、独立物理パズルとNativeAOT配布候補を実装。Source `7cb0996` の新規clone実GPU/同Source CPU CI成功、独立監査・ZIP照合・保存完了|

## 次に進める作業

2026-10-03の追加依頼「1-3の順に実装」で、可変解像度/Graph接続→HDR/Bloom/色調整/FXAA→実学習済みFSRCNN-small x2の順にWindowsへ追加。両Runtime各132検査と実GPU主要経路、各9 Rendererのlive0を確認した。[起動・結果・範囲](render-pipeline-progress.md)を参照。Neural短時間GPU p95約2.9〜3.8msだが今回の画質はbilinearが上で選択式。公開API/CLIで利用でき、既存Console/Reloadへの新pipeline統合と他Target/P7全受入は後続。原計画全工程完了とはしない。

追加の「1と2」は実装済み・主要経路確認済み。旧Diagnostics返信はprivate Telemetryから直接UTF-8出力し、Console要求JSON+LFは非同期送信完了までprivate領域を保持して再利用する。両Runtimeの診断CPU各32と要求writer各78、Sample両Runtime/SDK v2 CoreCLRの短い実GPU各29に成功。限定encoding確保は返信64回338,432→0、要求128回32,768→0bytesで、全engineのGCや60表示の達成とは区別する。確認は`eng/verify-request-buffers.ps1`（実GPU/SDKは`-Gpu -SdkV2`）と`eng/verify-log-output.ps1`。[結果・条件](log-output-progress.md)を参照。長時間・W20負荷・旧Diagnostics実GPU返信・正式保存点は再実行していない。

最新のログ改善3点は実装済み・主要経路確認済み。Previewの要求/返信/観測は接続ごと3本へまとめ、64KiBと追記中250ms、strict/拒否/失敗/終了境界でFlushする。typed Telemetryは座標を内部Int64のまま記録し、旧Runnerは全観測Stateの差分commitを返信前に保存する。両RuntimeのCPU・実Kill復旧、Sample両Runtime/SDK v2 CoreCLR実GPU各29・継続各10を確認。CoreCLR総合log負荷12.3928%で5%未達、3経路の表示平均61.38〜61.82 WM_PAINT/秒で全5秒窓60は未達。元の予算とlossless/完全Snapshot契約は維持する。[結果・未達・日常確認](log-output-progress.md)を参照。全旧回帰/fresh clone/CI/正式保存点・物理Present/他Targetは追加していない。

最新のConsoleメタデータ/画像バッファ改善は実装済み・主要経路確認済み。sourcegen UTF-8 writerとprivate Color/受信領域を再利用し、公開画像だけ必要時に独立コピーする。両Runtime各92、実GPU3経路各27、継続各9・script166項目成功。拒否ログのdefault展開に対するstream fallback修正後はwriter CPU各43を別runで確認。Console55秒allocationは約85%減、Runner約59〜60%減、平均61.9〜62.7 WM_PAINT/秒。全5秒窓60以上はSample CoreCLRのみ、NativeAOT/SDKと物理Presentは未認証。[結果・次の候補](p6-development-progress.md)を参照。通常確認はeng/verify-preview-buffers.ps1、実GPU/SDK/継続は-Gpu -SdkV2。旧回帰/fresh clone/CI/正式保存点は追加していない。

最新の追加依頼「入力記録のハッシュを再利用し、毎Tickの完全Snapshotコピーを減らす」に対応。private Tape SHA再利用、軽量候補Fork、全Tick journal差分を使い、完全Saveはstrict境界でsealedにする。両Runtime各141・実GPU4経路各27・継続4経路各9とscript226項目成功。4096 Tick完全履歴/正規State/hash同値、失敗/放棄保持、公開コピー隔離、Pause/Capture/別process復元を確認した。主3経路の55秒Runner累積確保量は約11.7〜11.9GBから2.86〜2.88GBへ約75〜76%減、約64TPS・59.4〜59.7 WM_PAINT/秒で60目標は未達。Console約1GB/55秒、Color/bodyのcopyとNativeの100ms超表示間隔1回は残る。[最新結果・条件・後続](p6-development-progress.md)を参照。今回の確認は`eng/verify-preview-state.ps1 -Gpu -SdkV2`。固定物理と完全Snapshot契約/全履歴/4MiB予算は維持。全旧回帰/fresh clone/CI/正式保存点、無期限/Present/他Targetは追加確認していない。P7への着手とは区別する。

先のユーザー依頼「4つとも対応して」により、[軽量プレビュー](../spec/development-preview.md)へ持続block受信・Color binary wire・static描画準備cache・5秒warmup＋55秒継続観測を追加した。両Runtimeでstream17/prepared23/4096Tick compact23、実GPU4経路各27、継続3経路各9とscript195項目を確認。履歴増加後の完全取得で4MiB超過によりRunnerが終了する不具合を検出し、重複canonicalだけをwireから省く修正で、全履歴/診断plane/nativeShadow/4MiB予算を維持した。長時間後のPause/Capture/別process完全復元と14 Rendererの正常Disposeを確認した。継続観測では約64 TPS、約58〜59 WM_PAINT/秒で60目標は未達、NativeAOTの100ms超表示間隔2回・GC頻度/大量allocationをBacklogへ残す。[結果・失敗run・測定条件](p6-development-progress.md)を参照。日常確認は `eng/verify-preview-performance.ps1 -Gpu -SdkV2`。Previewは完全Checkpointではなく、完全取得前の終了では最後の完全Snapshotからのみ全履歴を復元できる。無期限/物理Present/他Target、全旧回帰/fresh clone/CI/正式保存点は今回未検証。P7への着手とは区別する。

前のユーザー依頼による`project create` / `project open` はSDK v2と開発Consoleへ接続し、CLI両Runtimeの作成とCoreCLRゲームの実オープン・CLI終了後の継続・正常終了を確認済み。[コマンド・確認範囲](../spec/project-cli.md)を参照する。P7への着手はこれらの追加機能と別に判断する。

同日の「既存のゲームを起動してみてください」で、サンプル判定のWindowsパス区切り文字比較を修正した。CLIから既存`Samples.GravityGate.csproj`をCoreCLRで開き、可視Consoleと別ゲームPIDのReadyを確認し、ユーザー操作用に開いたままにした。[起動選択](../artifacts/development-console/project-open-20261002-021551-569-d01b8e1a/selection.json)・[ゲームReady](../artifacts/development-console/project-open-20261002-021551-569-d01b8e1a/console-session/connection-0001/ready-observation.json)を保存。初期状態はpaused/title、Playで記録済み入力の再生を開始する。描画・ゲーム内部は変更せず、この起動経路に確認を限定した。

追加依頼「新ゲームの開発Console・Reload統合も次の段階でやってね」に従い、Gravity GateとSDK v2生成ゲームへ別Runner開発Console、Data/Undo、Asset/Shader更新、CoreCLR method更新、再ビルド/全State復元を接続した。Source `03c3186` のfresh clone両Runtime・実GPU4ケースと[同Source CPU CI 36928867563](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36928867563)で主要経路確認済み。[追加統合の進捗・起動](p6-development-progress.md)を参照。現在の確認範囲で重大な機能不具合は検出していない。初回Data p95 219.3158msの未達と今回CoreCLR197.6913msの余裕不足は改善Backlogとして保持する。

2026-10-02のユーザー合意により、追加の全保存物監査・stable copy・CI bundle結合・残る旧whole回帰・統合freeze/ZIPは後回しとする。通常は変更範囲の主要経路を確認して次の実装へ進み、性能超過だけで全開発を停止しない。既存のP6正式保存点と追加の主要経路確認を区別する。その時点ではP7未着手だったが、2026-10-03に上記の限定モデル/Windows実推論を追加した。P7全Target正式受入は未達。

P6保存点の範囲はユーザーが指定したW65〜W76のWindows先行分。[P6進捗](p6-progress.md)へ週別実装・実行・制限を記録する。その保存点はW29〜W64/P7 MLを認証しない。2026-10-03の追加指示による限定Windows Neuralは別の[進捗](render-pipeline-progress.md)を参照。人間の可視操作/可聴性、実controller/touch、他GPU・Metal/Mobile/XR、一般Physicsとgame独自State schema拡張は後続。旧残務のG2実LLM/token/人間/first-cause測定、log負荷≤5%、partial semantic binding、一般ECS Snapshot/layout、Course/Consoleへの一般Reload統合、watcher/OS native callbackも残す。旧1軸proxy・kinematic Course・限定Reload Host・新1sphere Physicsを区別し、各run内のactual Build/State/raw/hashとcross-host同一性の範囲を分ける。全Target G0/G5/G6/G7は未認証。既存Shader資産の移行は提供後に検証する。最低OS/GPU条件・各端末の起動も後続。
型番・OS・署名環境の回答が揃うまで、未確認のTargetを成功・非対応と断定しない。
Quest 3/iPhone/Androidに加え、MacとApple署名環境はユーザー確認済み。GitHub保存先は決定済み。最後のADB棚卸しでは接続0台。
他CPUでも同じfixtureとCLIを使い、`eng/compare-numeric.ps1`でrawを照合できる経路を維持する。未実行Targetを認証済みとして扱わない。

## 再現コマンド

プロジェクトルートでPowerShell 7を使う。

```powershell
pwsh -File .\eng\bootstrap.ps1
pwsh -File .\eng\bootstrap-shaders.ps1
pwsh -File .\eng\verify.ps1 -Gpu
```

新規結果は`artifacts/windows-foundation/run-<UTC時刻>/`へ保存。`-Gpu`なしはGPU未検証。Windows初期使用範囲と未固定の正式契約はADR 0004に記録する。
長期計画書の原本は変更せず、現在の実装・成否・次の作業をこのファイルとDay報告へ記録する。
