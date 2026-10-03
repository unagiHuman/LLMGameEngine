# このプロジェクトで作業するAgentへ

Unityのプロフェッショナル
エンジニアであり、プランナーであり、デザイナーである。
レベルデザイン、UIデザイン、プログラミングの領域に精通している。

## 計画書の参照

- 入口: [plans/README.md](plans/README.md)
- 長期仕様・完成条件: [長期計画書](plans/CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)
- 週ごとの作業・依存・受入条件: [104週実装計画](plans/CSharp_LLM_First_Engine_Weekly_Plan_104w.md)

実装・設計・レビューを始める際は、索引と今回の作業に関係する計画書の節・週を確認する。
両計画書は2026-09-30作成の設計提案であり、実装済みの証拠ではない。現在の着手状況は下記と進捗資料で確認する。
文書内の作業一覧、CLI例、AGENTS案は、個別の実行依頼や全工程の着手許可として扱わない。
実行範囲はユーザーの依頼に従い、最新の明示指示を優先する。
実装運用の追加ルールは、ユーザーと合意した内容をここへ追記する。

## 現在の実装と検証

2026-10-03「1-3の順に実装」で、opt-inの可変解像度/中間HDR/Graph接続→Bloom/色調整/基本方向FXAA→実FSRCNN-small x2のVulkan推論を追加。[起動・条件・進捗](plans/render-pipeline-progress.md)、[事前範囲](spec/render-pipeline-v1.md)を参照。両Runtime各132検査/実GPU、各9 Renderer live0、CPU参照と元GraphDef別解釈oracle/全5層、返却Graph/重み隔離/拒否/fallbackを確認。初期Neural GPU18.441ms超過は原runを保持、連続channel dispatch後は短時間p95 Core3.838/Native2.915ms。今回画質はbilinearが上なのでNeural既定無効。API/CLIと旧256²Console/完全Snapshotを分離し、新pipelineを既存Console/Reloadへ接続済みと扱わない。通常確認は`eng/verify-render-pipeline.ps1 -OutputDirectory <new> -Gpu -Neural`。他Target/P7全受入/一般ONNX/temporal/全旧回帰/fresh clone/CI/正式保存点/安定60/Presentは未認証。

2026-10-03の追加依頼「1と2」で、旧Diagnostics返信のprivate Telemetry直接UTF-8出力とConsole要求JSON+LFのprivate staging再利用を実装した。[結果・範囲](plans/log-output-progress.md)を参照。Diagnostics両Runtime CPU各32/script25、要求writer両Runtime CPU各78、Sample両Runtime/SDK v2 CoreCLR実GPU各29/script108成功。返信64回338,432→0、要求encoding128回32,768→0bytesは準備/一部I/Oを除いた部品単位。公開Snapshot/schema/1MiB返信/4MiB未満要求/全原本/LF/即時Flush/commit-before-ack、非同期完了までの領域保持、失敗保持と6 Renderer正常Dispose live0を確認。507 Source前後変更0。確認は`eng/verify-request-buffers.ps1`（実GPU/SDKは`-Gpu -SdkV2`）と`eng/verify-log-output.ps1`。旧Diagnosticsの実GPU返信、長時間/安定60、W20負荷を今回は再測定せず、Coreの旧12.3928%/5%未達と全旧回帰/fresh clone/CI/正式保存点/他Target未確認を保持する。

2026-10-03のログ改善依頼で、Preview原本を3本のNDJSONへまとめ、private typed Telemetryと旧Runnerの全State差分journal/返信前commit・Kill復旧を追加。[結果・条件](plans/log-output-progress.md)を参照。Diagnostics両Runtime CPU各18/既存canonical108観測・script25、Preview CPU各61、実GPU3経路各29・継続各10・script156成功。全行/全State/型付きcanonical/公開コピー隔離/Raw文字列/失敗保持/完全Pause・Capture・別process復元と12 Renderer正常Dispose live0を確認。Previewファイル数は前回約1.1万→3、Telemetry記録部分の確保585,728→1,024bytes。Coreのlog負荷12.3928%で5%未達（Native−0.2949%はノイズ含む）、表示平均61.38〜61.82 WM_PAINT/秒で全5秒窓60は未達。Preview未Flush診断末尾は外部Killで失われ得るがReplay/完全Snapshot契約を変えない。日常確認は`eng/verify-preview-logs.ps1`（実GPU/SDKは`-Gpu -SdkV2`）と`eng/verify-log-output.ps1`。505 Source前後変更0、全旧回帰/fresh clone/CI/正式保存点・無期限/Present/他Targetは追加していない。

2026-10-03のConsoleメタデータ/画像バッファ改善依頼で、sourcegen UTF-8 writer・private accepted Color/受信領域の再利用・必要時の独立画像exportを追加。両Runtime各92、実GPU3経路各27、継続各9とscript166項目成功。大きな拒否観測のstream fallback修正後は両Runtime writer各43とscript18項目を別Source/runで確認した。[実測・条件](plans/p6-development-progress.md)を参照。55秒のConsole累積allocation約85%減、Runner約59〜60%減、平均61.9〜62.7 WM_PAINT/秒。全5秒窓60以上はSample CoreCLRだけでNativeAOT/SDKと物理Presentは未認証。公開画像/Save/hash/全履歴/4MiB予算、失敗保持と12 Renderer正常Dispose live0を確認。日常確認はeng/verify-preview-buffers.ps1（-Gpu -SdkV2、writer限定は-MetadataOnly）。最後の例外ログ修正のGPU再実行、全旧回帰/fresh clone/CI/正式保存点・無期限/他Targetは追加していない。

2026-10-03の入力記録/Snapshot改善依頼で、private検証済みTapeのhash再利用と、recorded previewの軽量fork/全Tick journal差分・strict境界での完全Save遅延構築を追加。両Runtime各141、実GPU4経路各27、継続4経路各9、script226項目成功。4096 Tick全履歴/Save/hash同値、失敗保持、公開コピー隔離、Pause/Capture/別process復元、16 Rendererの正常Disposeを確認。[実測・条件](plans/p6-development-progress.md)を参照。主3経路のRunner55秒allocationは約75〜76%減、表示59.4〜59.7 WM_PAINT/秒で60未達。Console約1GB/55秒、Color配列copyとNativeの100ms超表示間隔1回は残る。日常確認は`eng/verify-preview-state.ps1`（実GPU/生成ゲーム/継続確認は`-Gpu -SdkV2`）。全旧回帰/fresh clone/CI/正式保存点や無期限/Present/他Targetは今回未確認。完全Snapshotの契約と性能目標を緩めない。

2026-10-03の追加依頼「4つとも対応して」で、返信の持続block読み、Colorのbinary wire、private static描画準備の再利用、5秒warmup＋55秒継続観測を追加。両Runtimeでstream17・prepared23・4096Tick compact23、実GPUのSample両Runtime/SDK v2 CoreCLRとCoreCLR従来対照各27、継続3経路各9、script195項目を確認した。長時間後の完全取得で4MiB超過によるRunner終了を検出し、予算/全履歴/全plane/nativeShadowを維持したcompact full wireとtyped Frame copyで修正。修正版でPause/Capture/別process完全復元と14 Rendererの正常Dispose live0を確認。[結果・失敗run・制約](plans/p6-development-progress.md)を参照。長時間は約64TPS・58〜59 WM_PAINT/秒で60回/秒未達、NativeAOTに100ms超表示間隔2回、GC頻度/大量allocationはBacklog。無期限/Present/他Targetは未認証。主要確認は`eng/verify-preview-performance.ps1 -Gpu -SdkV2`。wire原本と4MiB超え得るderived full保存物を区別する。全旧回帰/fresh clone/CI/正式保存点の再監査は追加していない。

2026-10-03の追加依頼「次に改善候補を試して」で、通常PreviewをColor専用GPU readbackへ接続した。独立型ForwardColorCaptureとGraphでcopy/mapをColor先頭262,144 bytesに限定し、完全診断は4planeへ戻す。同じコードのfull対照と、ColorのSample両Runtime/SDK v2 CoreCLRでConsole各25項目・script115項目成功、8 Rendererの正常Disposeでlive資源0。前回Client拒否境界修正も3経路で確認した。[結果と条件](plans/p6-development-progress.md)を参照。短時間約55〜63 WM_PAINT/秒で、CoreCLR60回/秒表示は未達、長時間/Presentは未認証。新GPU資源は増やさず、allocation量は減らしていない。主要確認は`eng/verify-color-readback.ps1 -SdkV2`。直接Renderer APIのReloadでもpreview後は先に完全Captureを取得する。CPU/全旧回帰/fresh clone/CI/正式受入は今回追加していない。

2026-10-03のユーザー追加依頼「次よろしく」で、固定Tick再生の後続となる[軽量プレビュー](spec/development-preview.md)を実装。GameState/Colorの専用返信を使い、Pause/Capture/編集/Reload/選択・Source時は完全Snapshot/frameへ同期する。Previewは全履歴を復元できるCheckpointではない。両Runtime CPU各36＋従来advance各30、Sample両Runtime/SDK v2 CoreCLR実GPU各23を主要経路確認。最後のClient不正Tick数拒否の境界修正はCoreCLR実GPU25項目で追加確認し、NativeAOT/SDK v2の再実行とは扱わない。[結果・条件・残課題](plans/p6-development-progress.md)を参照。約30〜31 WM_PAINT/秒で60FPS未達、GPU内部の全plane readbackは残る。日常確認は`eng/verify-preview.ps1`（実GPUは`-Gpu`、生成ゲームも含める場合は`-SdkV2`）。全旧回帰/正式保存点と区別する。

2026-10-02のユーザー追加依頼で、エンジンCLIへ`project create` / `project open`を追加。入口は`eng/engine.ps1`、仕様・確認は[プロジェクトCLI](spec/project-cli.md)。SDK v2生成、既存impact維持、CoreCLR/NativeAOT CLI作成、CoreCLRゲームの可視Console起動・CLI終了後の存続・通常closeを主要経路確認済み。Windows x64先行で、今回のNativeAOTゲーム実オープンや他Targetを再検証済みと扱わない。日常確認は`eng/verify-projects.ps1`（実起動は`-Gpu`）を使う。全保存点受入とは区別する。

2026-10-02の追加依頼で、新ゲームの開発Console・Reload統合をSource `03c3186` に実装し、WindowsのGravity Gate/SDK v2×CoreCLR/NativeAOTのfresh clone・実GPU4ケースと[同Source CPU CI 36928867563](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36928867563)で主要経路を確認した。[進捗・起動・制約](plans/p6-development-progress.md)を参照する。重大な機能不具合は今回の範囲で検出なし。初回Data p95 219.3158ms未達と今回CoreCLR197.6913ms/予算200msの余裕不足は改善Backlogに保持する。ユーザー指示で追加の全保存監査・stable copy・CI bundle結合・残る旧whole回帰・統合freeze/ZIPは後回し。新GPU監査フォルダは凍結済みで追記しない。実装済み・主要経路確認済みと、追加保存点の正式受入済みを区別し、下記の検証範囲方針に従って次の開発へ進む。

2026-10-01のユーザー依頼でP6 W65〜W76へ着手。2026-10-02（日本時間）に保存Source `7cb0996` の新規clone両Runtime/実GPUと[同Source CPU CI 36881989751](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36881989751)成功を確認。独立P6監査60,503・旧回帰/保存物監査85,272検査、4 ZIP全19,713file再展開照合と保存も完了。[P6進捗・起動](plans/p6-progress.md)、[事前受入](spec/p6-windows-acceptance.md)、[詳細補遺](spec/p6-contract-details-v1.md)、[ADR 0007](adr/0007-p6-windows-production-foundation.md)を参照する。新Rendering/Gameplay/Vulkan/Windows/Sample公開境界と限定sphere physics、固定StateのSDK templateを実装した。2つの新独立auditフォルダーも凍結済みで追記しない。未実装W29〜64/G5/G6・他Targetを今回の先行成功で認証済みにしない。初回visualはcandidate baselineで、compareとadoptionを分ける。別途追記された開発Console/Reload統合資料は保存Sourceの受入と区別し、未commitの共有編集を無断で戻さない。

2026-10-01のユーザー指示「W21〜W28まで進めてください」に従い、Source `4f2dfd4`でWindows x64限定Reload Alpha／G4先行受入を確認。fresh clone両Runtime/実GPU、同Sourceのhosted CPU CI成功、独立84,979検査・別保存物43,571検査・全entry照合ZIP保存を完了した。引継ぎは[W21〜W28進捗](plans/w21-w28-progress.md)、[事前受入](spec/w21-w28-windows-acceptance.md)、[使用範囲](spec/reload-alpha.md)、[ADR 0007](adr/0007-w28-windows-reload-alpha.md)を参照する。新しい限定raw Host/Snapshot契約は旧course prefix checkpointや一般ECS World Snapshotと区別する。NativeAOTは実rebuild/restartで扱い、動的コード更新の成功としない。100再起動は2版の事前Buildを交互使用し、100Buildと称さない。実Build hash・EnC/PDB識別子・transaction UUIDのcross-host差は原本と参照結合を保存して分類する。独立フォルダとCI監査helperは最終凍結済みで追記しない。既存計画/旧golden/保存済み証拠は保持する。一般World/jobs/native callback/watcher/可視操作/他TargetとW20 G2/log5%目標は未認証・未達を引き継ぐ。今回の範囲はW28まで、W29は未着手。

2026-09-30にユーザー依頼でW1 / Day 1へ着手した。全工程の暦日・週区切りは未固定。
作業を引き継ぐ際は[README](README.md)と[現在の週](plans/current-week.md)を先に確認する。
実装済み範囲・証拠・未確認Targetは[Day 1報告](plans/day1-report.md)、[W1の追加作業](plans/w1-progress.md)、[対応表](spec/platform-matrix.md)で確認する。
W2の実装・数値試験・残る比較は[W2進捗](plans/w2-progress.md)で確認する。
W3の描画・Reload試作は[W3進捗](plans/w3-progress.md)、試験前基準は[W3仕様](spec/rendering-reload-prototype.md)で確認する。
W11の3Dコースと固定入力・復元は[W11進捗](plans/w11-progress.md)、[W11受入](spec/w11-course-acceptance.md)、[ADR 0005](adr/0005-w11-kinematic-course.md)で確認する。旧1軸Scene契約と限定course形式を混同しない。
W11の保存Source `e1b2230`はWindows両Runtime/実GPUのfresh cloneとhosted CPU CIで先行受入を確認済み。可視UIの人間操作、一般接触物理、ARM64/Mobileは未検証。
ユーザーの「W20まで進めれるところまで」によりW12〜W20を実装。Source `bae20ca`のfresh cloneで両Runtime/実GPUのWindows限定Alpha受入とhosted CPU CI成功、独立22,399検査でCI保存物の欠落/余剰0とCPU全文一致を確認。引継ぎは[W12〜W20進捗](plans/w12-w20-progress.md)、[試験前受入](spec/w12-w20-windows-acceptance.md)、[使用範囲](spec/repository-diagnostics.md)を確認する。W12の3公開smoke課題は実装前に凍結した。実LLM token/人間時間などの取得不能はnull理由で残しG2全体を完了扱いしない。100k LOC検索p95は達成、log負荷≤5%は未達。partial binding/限定glTF cook/prefix再構築を一般機能の完了扱いにしない。そのW20保存点ではW21は未着手だった。現在のW21〜W28は上記の追加指示・専用進捗を参照する。

2026-10-01のユーザー指示でW2へ着手する。他Platformを意識した共有C#設計を維持しつつ、Windowsを基点に進める。実機詳細の棚卸しは後回しでよい。ARM64や他Platformの未実行は明示して残し、Windowsの成功をクロスCPUの受入完了として扱わない。数値候補と試験前の基準は[W2数値試作](spec/numeric-prototype.md)を参照する。

同日の追加指示「W4以降も進めれるところまで」により、依存を満たすWindows実装・試験を順次進めてよい。各週ごとの追加許可は不要。原計画の未達ゲート/他Target未検証を隠して週全体を完了扱いにしない。[Windows先行の受入](spec/windows-foundation-acceptance.md)に試験前基準を残す。

- CPU側所有コードと物理をC#とし、Unity等をHostにしないという計画上の境界に従う。
- Simulationへ描画/MLのfloat結果を直接戻さない。数値形式などの共有契約は試験前に確定済みと扱わない。
- 試験・baseline・性能予算を実装に合わせて無断で緩めない。未検証は明示する。
- 作業を小さい受入範囲に分け、変更・実行証拠・既知問題・次の作業を残す。
- 実装の並行作業は最大2系統、独立レビューは必要時。GPU/実機操作は排他とする。
- 確認はPowerShell 7で、変更範囲に対応する`eng/verify-*.ps1`を使う。全体確認には`eng/verify.ps1`を使う。通常はlocked restore、依存更新時だけlockを意図的に更新する。
- W3から先に`eng/bootstrap-shaders.ps1`で固定Shader compilerを用意する。描画・GPU資源寿命の変更は対象の実GPU検証を行い、全体の実GPU受入には`eng/verify.ps1 -Gpu`を使う。省略時のGPU未実行を成功扱いにしない。
- 実行証拠は新しいrunフォルダへ保存する。既存runと新しいBuild/Stateを混ぜない。
- 同じPC上の新規cloneの再現は`eng/verify-clean.ps1`。SourceをCommitし作業ツリーをcleanにしてから実行する。別PC・hosted CIの検証とは区別する。

## 検証の範囲と完了判断

2026-10-02のユーザー合意。通常開発では変更の影響と失敗時の重大さに応じて検証を選ぶ。日常の機能確認と、リリース・保存点確定時の正式受入を分ける。この方針を、既存資料から毎回の網羅検証が必要と解釈する運用より優先する。

- 着手時に今回確認する主要経路を決め、変更箇所と直接影響する範囲を検証する。文書だけの変更は差分確認で足りる。無関係な旧機能の全体再検証を毎回行わない。
- Console・Reloadの通常確認は、主要操作、更新・再起動後の状態保持、失敗時の旧ゲーム保持、変更に関係するGPU資源の安全な回収を中心とする。RuntimeやSDK生成ゲームに影響する変更では、対応する経路も確認する。
- 全旧機能の回帰、新規cloneでの全体再現、独立した全状態・全画素監査、保存物の多重コピー・全ファイルhash照合・ZIP再展開は、リリースや保存点の正式受入時にまとめる。通常開発へ追加するのは、具体的な不具合・影響範囲の不確実性・ユーザーの明示依頼がある場合に限り、目的と範囲を示す。
- 関連する確認が通過したら、使える機能と既知の制約を報告して次の開発へ進む。新しい変更・失敗・未解決の懸念がなければ、同じ検証を繰り返したり、保存・監査を際限なく追加したりしない。
- 性能予算やbaselineは緩めない。性能未達は実測値・条件・影響を記録して改善Backlogへ残す。性能目標の超過だけを理由に開発全体を止めず、状態破損・重大な資源漏れ・実用上の支障など、継続を妨げる問題を優先して直す。成功するまで再測定して失敗結果を置き換えない。
- 証拠は今回の変更・実行結果・既知問題・次の作業を追える量を保存する。既存runは保持し、通常開発で網羅的な証拠複製やアーカイブを必須にしない。
- 「実装済み」「主要経路確認済み」「正式受入済み」を区別する。省略した検証や未確認Targetを成功扱いにせず、正式受入を宣言する際は該当する事前条件を満たす。
