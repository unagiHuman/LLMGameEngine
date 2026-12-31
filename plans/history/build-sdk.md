2026-12-31：[Android の通信許可と固定部品の更新](../../spec/engine-android-module-v1.md)。ゲームの `android.json` に `"internet": true` と書いた時だけ APK に INTERNET の権限を一つ加え、署名後の権限がちょうど一致することを検査。固定部品を今の C# で作り直し、古い部品での梱包を止める検査を追加。Android は実機未確認の試験版のまま。

2026-12-31：[Android（ARM64）の APK を作るモジュール（実機未確認の試験版）](../../spec/engine-android-module-v1.md)。標準の js-three のゲームから署名済みのデバッグ APK を作る `engine modules add android-arm64`／`engine build -Target android-arm64` を追加。NativeAOT の本体と V8（ICU 入り）を固定した別 ZIP（約 50 MB）で配り、コアの増加は約 2 KB。描画・操作・音・保存・ホームからの復帰はエミュレーターの診断版だけで確認。通常版は、エミュレーターに Vulkan の 2 機能が無いため描画未確認。通信の許可は入っていない。統合時に Windows の保存 IR 280 件、代表画像 6 枚、WebGL2 50 ページが公開中の SDK と一致。Mac・iPhone は再確認が必要。

2026-12-30：[Mac 用 js-three 段 3](../engine-mac-module-stage3-progress.md)。製品部品、NativeAOT と ad hoc 署名、起動検査後の交換を実装。Windows で模擬導入・修復と locked restore を確認。実機での製品確認は未実施。

2026-12-30：[Mac 用 js-three 段 2](../engine-mac-module-stage2-progress.md)。物理を含む33件の追加、復元、更新と削除順を実装。Windows 配布版の依存表・代表選択と比較。実機の窓、初回取得、生成時間は Mac 側へ。

2026-12-30：[Mac 用 js-three 段 1](../engine-mac-module-stage1-progress.md)。コアの生成、検証付き導入、作成と保存更新の試験入口を追加。Windows で 17 lock と模擬配布、旧 Windows の依存解決を確認。実機確認待ち。

2026-12-30：[レビュー修正](../engine-review-fixes-progress.md)。JS の保存、物理、画像転送、監視、通信、製品の選別と退避、Web 部品、実入力の再開など22件を修正。見本1本で NativeAOT の目録と Web の読込を確認。統合と SDK 公開は別途。

2026-12-30：[Mac 用 js-three 段 0](../engine-mac-module-stage0-progress.md)。隔離した復元、開発窓の保存・復帰、NativeAOT と ad hoc 署名を一度で調べる入口を追加。Windows で 19 取得物と 18 lock、CoreCLR ビルドを確認。Mac 実行は未確認。

2026-12-30：[Windows 配布 ZIP の点検](../engine-package-hosted-progress.md)。Surface SDK の端末照会を固定宣言に変更し、配布 workflow で C# Web を再び作成。コア単体での JS 作成・Build・Web、4 ZIP の追加、破損拒否を隔離先で確認。修正版の hosted 実行は未確認。

2026-12-30：[SDK モジュール 第2段階 c](../engine-modules-stage2c-progress.md)。fir と modules remove を追加。配布用ランチャーの成功・拒否、Windows・Chrome 各12場面と既存画像の一致を確認。

2026-12-30：[SDK モジュール分離 第2段階 b](../engine-modules-stage2b-progress.md)。コア 102.25 MB と追加4種の配布、ゲーム別の依存解決・固定復元を実装。海の Web と NativeAOT、既存3ページの画像一致を確認。

2026-12-30：[SDK モジュール分離 第2段階 a](../engine-modules-stage2a-progress.md)。Windows 外部配布を本体 213.63 MB と NativeAOT 部品 255.02 MB に分けた。旧一括形式、ゲームの固定先、JS の配置を維持。SDK 出力の所属とコア JS の依存を検査する。

2026-11-29：[B-2のフレーム費用 第7回](../engine-b2-frame-cost-progress.md#第7回)。開発セッションの `stats` でFPS、分位点、CPU区間、GPUパスを計測する。製品との比較とSDK公開は専用報告を参照。

2026-11-28：[シェーダーの非有限値 S4c](../engine-shader-budget-s4c-progress.md)。開発セッションで FinalOutput の材質を自動再検査し、GLSL の位置と所要時間を報告。互換確認と統合・公開は専用報告を参照。

2026-11-28：[骨組みのシェーダー設定 S2・S3](../engine-shader-real-functions-progress.md)。数値 uniform を参照する GLSL 関数を明示引数で扱い、SDK の骨組みの材質・post 雛形に DeviceBudget と FinalOutput を選択。計測、確認、公開結果は専用報告を参照。

2026-11-27：[骨組みの技法検索 C1](../../artifacts/technique-combo/c1/report.md)。SDK 内の目的別索引と診断の対処手順を自由文・識別子で検索できるようにした。開発セッション、CoreCLR、NativeAOT の撮影と統合・公開は専用報告を参照。

2026-11-27：[骨組みの修正と撮影 W3](../engine-skeleton-fix-loop-progress.md)。開発セッションと製品の一括撮影、CoreCLR 増分ビルド、SDK の日常手順を更新。測定と公開は専用報告を参照。

2026-11-27：[骨組みの場面保持 W2](../engine-skeleton-retained-scene-progress.md)。静的メッシュを私有スナップショットとして再宣言する入口と作例を追加。渓流の計測、開発 session と SDK 公開の結果は専用報告を参照。

2026-11-17：[大きな GLSL 第5回](../engine-glsl-large-progress.md#第5回最終出力の数値検査)。明示した GLSL 出力だけ最終値を検査し、B-2 の user-post は平均8.618／p95 9.251 ms。既定の生成・IR、両 Runtime の拒否・旧版保持と保存復元を確認。画像差と統合・公開結果は専用報告を参照。

2026-11-17：[大きな GLSL 第4回](../engine-glsl-large-progress.md#第4回大規模-glsl-の-gpu-時間)。大規模生成の保護を維持しつつ B-2 の user-post を平均4,799→586 msへ短縮。既定画像・両 Runtime・非有限拒否を確認、WebGL の2倍以内と Nsight counter は未達・未取得。統合・公開結果は専用報告を参照。

2026-11-17：[大きな GLSL 第3回](../engine-glsl-large-progress.md#第3回標準-cook-と大きな生成関数)。4,096 node 超の生成関数を分割し、B-2 の通常 O2 Cook と固定 uniform の1080p描画を確認。GPU は平均約4.8秒／frame、詳細・未確認と公開結果は専用報告を参照。

2026-11-15：[GLSL入口](../engine-glsl-entry-progress.md)。型付き演算・Graph変換、GPU数値、5例の1080p画像、旧式package同byte、SceneColor／時刻接続、候補SDKの同一PID更新・NativeAOT配布と指定検査を確認。統合・公開は進行中。

2026-11-15：[作者 Shader の配布](../engine-author-shader-release-progress.md)。共通構成・Standard Cook・製品 binding を追加し、既定／作例／浜辺、負例、ZIP／受領書と診断を代表確認。画質未受理、GPU2未対応と固定 .NET の audit 失敗を保持。統合・公開結果は共通 root の専用報告。

2026-11-15：[完全検証とZIPの再利用](../engine-final-verification-progress.md)。受領書の鍵・参照画像・`-NoReuse`、NativeAOTの決定的設定を接続。skeletonとBの主要経路・GPU計測を確認し、Bのbyte不一致を保持。統合・公開と失敗原本は共通rootの専用報告。

2026-11-15：[開発 session 修正](../engine-dev-session-fixes-progress.md)。予約フォルダの通知、Material／post の一括交換、候補 crash の診断と生成文書を修正し、実 GPU・製品・cold-restart を代表確認。統合・公開と失敗原本は共通 root の専用報告。

2026-11-14：[開発 session 接続 1c](../engine-dev-session-progress.md#接続-1c)。骨組みの Material／post の交換・段3・失敗保持、logic と画像、隔離 SDK／製品を代表確認。独自 host／B と作者 Shader の製品 Cook は未対応。詳細と失敗原本は共通 root の専用報告。

2026-11-14：[開発 session の接続途中](../engine-dev-session-progress.md)。単発制御・保存監視・骨組みの frame 統計と C# 代表確認を実施。Shader／独自 host／B は未接続、全体受入なし。詳細は共通 root の専用報告。

2026-11-14：[第3回統合 S8](../engine-round3-integration-progress.md#区切り-s8)。開発用 C#・Shader Reload、SDK内の開発toolと pipeline cache を統合し代表確認。公開・未確認は共通rootの専用報告。

2026-11-14：[開発用 Shader Reload・区切り1](../engine-dev-shader-reload-progress.md)。常駐 compiler と限定 pipeline 交換を実窓で計測、未確認と統合・公開なしを維持。

2026-11-14：[開発中の C#／Shader 差し替え・区切り3追加確認](../engine-dev-hot-reload-progress.md#2026-11-14区切り3の追加確認と残課題)。並行準備・入力移送、表示設定、限定 host logic と managed package／NativeAOT lock を代表確認。停止0.269〜0.310秒、全体12.744〜13.274秒で時間目標と host 残部は未達。条件・失敗原本は共通 root の `artifacts/engine-dev-hot-reload/stage3/report.md`。

2026-11-14：[開発中の C#／Shader 差し替え・区切り3続行](../engine-dev-hot-reload-progress.md#2026-11-14区切り3の並行準備と計測)。旧画面を維持する候補準備・入力移送、常駐 Build／restore 再利用、cache と同一 process の表示設定を代表確認。5回の停止0.249〜0.375秒、全体13.839〜14.496秒で目標未達。host／managed package の段2化は未実装。条件・限界・原本は共通 root の `artifacts/engine-dev-hot-reload/stage3/report.md`。

2026-11-14：[開発中の C#／Shader 差し替え・区切り3途中](../engine-dev-hot-reload-progress.md#2026-11-14区切り3の計測と途中経過)。段3の内訳、開発用 pipeline cache と同一 process の window resize を確認。並行準備・入力引継ぎ・最終5回は未完了。詳細は共通 root の専用報告。

2026-11-14：[開発中の C#／Shader 差し替え・区切り1続行](../engine-dev-hot-reload-progress.md)。既定 rules の限定範囲で実ゲームの段1・2、状態・入力・失敗保持と各5回の Present を確認。修正済み隔離 SDK の標準生成でも段1・2を各5回、NativeAOT 製品の self-test と開発部品の非混入を確認。一般 C#、GPU History と長期 memory は別途確認。engine への merge・push・SDK 公開なし。測定・失敗原本は共通 root の専用報告。

2026-11-13：[開発中の C#／Shader 差し替え・区切り1途中](../engine-dev-hot-reload-progress.md)。三段の設計、開発用 delta の単独 CPU fixture と従来 process 交換の5回測定を記録。skeleton への接続・状態と入力の保持・実 GPU／SDK 検証は未完了。engine への merge・push・SDK 公開なし。

2026-11-13：[第3回統合・区切り S7](../engine-round3-integration-progress.md#区切り-s7)。cache 超過の自作 host 向け通知と配布時の明示 .NET host を統合。確認・公開の結果と残件は共通 root の専用報告を参照。

2026-11-13：[cache 超過の案内と配布時 .NET 指定・区切り1](../engine-cache-oversize-diagnostic-progress.md)。自作 host の通知と明示 host の伝播を扱う。確認結果と制約は共通 root の専用報告を参照。この区切り自体は engine への merge・push・SDK 公開なし。

2026-11-13：[第3回統合・区切り S5](../engine-round3-integration-progress.md#区切り-s5)。標準配布検証と既存 adapter の両経路を統合。実行・公開の結果と残件は共通 root の専用報告を参照。

2026-11-13：[標準の配布前検証・区切り1](../engine-standard-release-verify-progress.md)。宣言、製品 hash に結び付く receipt と ZIP 照合、任意 hook を追加。旧 adapter と Shader guard を維持し、実行結果・範囲は共通 root の専用報告を参照。engine への merge・push・SDK 公開なし。

2026-11-12：[第3回統合・区切り S2](../engine-round3-integration-progress.md#区切り-s2)。DeviceBudget 製品の cache 上限を製品予算に合わせ、旧形式・明示予算・S1 の診断を維持。統合・公開の結果と残件は専用報告参照。

2026-11-12：[第3回統合・区切り S1](../engine-round3-integration-progress.md)。skeleton 交換と失敗診断を統合、診断の二重 Build を除去。画像・交換・失敗時保持・Shader Reload、既知失敗を確認。統合・公開の証拠と残件は専用報告参照。

2026-11-12：[Build 失敗の修正候補・区切り 1](../engine-build-failure-hints-progress.md)。既存予算・検査を維持し、SDK 索引に基づく候補、cache 超過、作者診断と exporter の案を追加。成功／失敗と隔離 SDK を確認。失敗時の診断用再実行、独自 host と元の全失敗の未確認範囲は専用報告参照。merge・push・公開なし。

2026-11-11：[SDK 入口と最終検証の統合 R4](../engine-round2-integration-progress.md#r4sdk-入口と最終検証の統合)。容量上限を守り診断・予算・検査共有を統合。実行・公開結果と残件は共通rootの専用報告を参照。

2026-11-11：[SDK の入口・区切り1c](../engine-sdk-entry-docs-progress.md#区切り1c)。診断索引35→68、template・性能・配布の入口を整備。実 SDK の検索・代表実行と既存検査の失敗は共通rootの専用報告を参照、engineへのmerge・push・SDK公開なし。

2026-11-11：[SDK の入口・区切り1b](../engine-sdk-entry-docs-progress.md#区切り1b)。変更前の文書容量超過・旧 SDK との署名差を再現し、formal 準備は候補と変更前で各成功。前回失敗の原因は未確定。条件・原本は共通rootの専用報告を参照、engineへのmerge・push・SDK公開なし。

2026-11-11：[SDK の入口・区切り1](../engine-sdk-entry-docs-progress.md)。QUICKSTART の目的別案内、全作例の一覧と既存の文書容量内への整理。実行結果は共通rootの専用報告を参照、engineへのmerge・push・SDK公開なし。

2026-11-11: [最終検証・ZIP速度 区切り1](../engine-release-verify-speed-progress.md)。B独自監査とSDKを分離して実測し、明示Shader cacheと同一実行内SDK検査共有を追加。容量診断・配布拒否を維持し、前後各2回の主要検証を確認。engine統合・push・SDK公開なし。

2026-11-11：[第2回統合 R2](../engine-round2-integration-progress.md)。初回 restore の lock 生成と後続変更検出を両立。実行・統合・公開の結果と制約は共通rootのR2報告を参照。

2026-11-11：[第2回統合 R1](../engine-round2-integration-progress.md)。build-speed、GPU2、visual-parts `c73d257` を隔離 branch へ順次統合。FXAA／overlay／GPU2 と SDK 契約を合わせ、代表検証・失敗原本・残件を共通rootのR1報告に記録。engineへのmerge、push、SDK公開なし。

2026-11-11：[速度と標準部品の統合](../engine-speed-parts-integration-progress.md)。cache・Cook再利用・日常／配布入口の代表計測とB完全検証を記録。深いパスのNativeAOT失敗と短いパスの診断、反映・公開結果は共通rootのI2／I3報告を参照。

2026-11-11：[SDK試行時間 区切り2c](../engine-sdk-iteration-speed-progress.md)。ゲーム所有native／WebGPU Shader cache、logic変更で全hit、Shader変更で各1 miss、cacheあり／なし出力一致と破損拒否を確認。WebGPU総量の自動退役は未実装。詳細は共通rootの専用報告へ。engine merge、push、SDK公開なし。

2026-11-11：[SDK試行時間 区切り2b](../engine-sdk-iteration-speed-progress.md)。Cook入力のhash差分を診断し、Scene identityの出力依存を確認。Bは明示cache予算で再Cook 14 hit、日常receiptは新配布入口で拒否。履歴・残件は共通rootの専用報告へ。engine merge、push、SDK公開なし。

2026-11-11：[SDK試行時間 区切り2](../engine-sdk-iteration-speed-progress.md)。package cacheとCook再利用を実装し起動・cache破損拒否・資源回収を確認。B独自Cookおよび生成ゲームの日常Buildでは自動再利用が未達。失敗原本と制約は共通rootの専用報告へ。engine merge、push、SDK公開なし。

2026-11-10：[SDK試行時間 区切り1](../engine-sdk-iteration-speed-progress.md)。Bの記録と公開SDKの実測、改善候補・未確認は共通rootの専用報告へ。engine本体変更、merge、push、SDK公開なし。

2026-10-26：[骨組みv5](../engine-llm-skeleton-v5-progress.md#3-evaluation-harness-v7)項目3。Prepareの汎用骨組み＋薄いadapter、check.ps1のBuild1回と同じ正式Runner／30秒枠、manifest v7／旧v6保存。5負例・10caseの意味的拒否、adapter保存／実GPUと凍結PPM判定器、既定GPU委譲、互換selfcheck・正式引数6条件を確認。課題等17入力hash維持、新LLM runなし。

2026-10-26：[骨組みv5](../engine-llm-skeleton-v5-progress.md#2-one-command-check)項目2。生成check.ps1のBuild1回・自己確認・任意GPU／smoke／Script、短い要約と全ログ、成功時ALL PASSを追加。4成功／失敗経路、最大6行、失敗後の停止と診断を確認。

2026-10-26：[骨組みv5](../engine-llm-skeleton-v5-progress.md)項目1。課題を含まないgame-skeleton既定、作者15行のGameRules、64Hz／入力端／HUD／保存／Inspect／offscreen Capture、任意Physicsとproduction previewを追加。主要確認と統合・公開の結果は専用報告を参照。旧template・上限・チェックは維持。

2026-10-26：第1段階DのGPU選択修正。確認側はvendor・種別・実ドライバー名・UUIDで選択し、製品側は実ドライバーを優先する。明示indexと設計の実機値は維持。検証と公開結果は [D進捗](../engine-limits-phase1d-progress.md#2026-10-26gpu選択の番号依存を修正) と共通rootの artifacts/engine-limits-phase1d-gpuselect-last-message.md を参照。

2026-10-26：[負担軽減v4](../engine-llm-burden-v4-progress.md)の作業指示1〜5を順に実装。署名検索、正式30秒枠selfcheckとmanifest v6、汎用Window入力／Inspect receipt、独立QUICKSTART、Text advice保持／物理診断重複縮小。主要確認・engine統合／SDK公開の証拠は[報告](../../artifacts/engine-llm-burden-v4/report.md)を参照。課題・replay・期待値・上限は保持、新LLM runなし。

2026-10-25：[LLM friction v2](../engine-llm-friction-v2-progress.md)の作業指示1〜6を順に実装。寸法・shape・Text/Inputの事前検査、smoke失敗分類と製品出所、狭いAPI検索・template実名・状態例への導線を追加。対象Build・代表検証と統合／公開SDKの結果は[報告](../../artifacts/engine-llm-friction-v2/report.md)。評価課題・上限・baselineは保持、新LLM runなし。

# build-sdk の作業履歴

AGENTS.md から原文の段落を移動。日付の新しい順（同日は元の順）。原文の相対リンクは repository root 起点。過去の現在地・次・受入範囲は記録時点のもの。

2026-10-26：第4回LLM制作評価r5a／r5bを既存記録だけでr4a／r4bと比較。合格10/10→9/10、1周平均token16,302,415.5→19,857,439.5（+21.8%）、agent時間4,486.06→4,608.53秒（+2.7%）。r5b m2は正式Check／Finishの30秒timeoutで、制限のないSelfCheck成功と区別。失敗時も正式FinishのGPU画像が残る。v3 find-apiの型付きMember引数とmemberループ変数の衝突による署名空行を、既存transcriptと読み取り専用probeで確認。m5は最初のGPU自己確認成功後にも両run約705秒を使い、独自Win32入力確認の探索・待機修正が残る。guideは16,558→27,513byte、索引command59→63。入力／extent／shape検査の利用増を残す一方、検索表示修正・同じ時間条件の自己確認・通常入力導線・短い入口を次候補とした。r5a/r5bはc54bc73/bc66a95の異なるSDKで因果効果は未確定。凍結入力4条件一致、旧r4指標一致、原本hash、正式Finish10枚の全RGB一致を確認。新LLM run・再採点・Build・ゲーム実行・課題／ハーネス／エンジンsource変更なし。[報告](../../artifacts/llm-minigame-eval/round4/report.md)。

2026-10-26：第3回LLM制作評価r4a／r4bを既存記録だけでr2／r3と比較。改善v2 SDKで10/10合格、agent合計4138.08／4834.05秒、token13719403／18885428。find-api・状態例本体は全10本、Window非依存Captureも全10本、Measure/Fitは8本で利用。全文索引出力・Text高さ不足・m2の角速度/接触数/境界の往復は残る。m2のr4bは初回Build後→成功自己確認呼出まで約920秒、r4aは約211秒。正式Finishの10枚はすべて256pxで画素無変更PNGを保存し、r3とのCapture寸法差・少数試行・r2のハーネス版差から因果効果と順序効果を未確定とした。凍結task/replay10組の4条件一致、817入力hash・123非zero分類・10枚全RGB一致を検証。新LLM run・再採点・Build・ゲーム実行・エンジン本体変更なし。[報告](../../artifacts/llm-minigame-eval/round3/report.md)。

2026-10-25：第2回LLM制作評価r3を既存記録だけでr2と比較。r2 4/5→r3 5/5、agent合計4280.87→4575.33秒、token 16,636,472→23,331,532。改善1〜7の実使用を照合し、CreateDefault全5本、Text実値診断による修正、Fit/ValidateBody/状態例の利用未確認を区別。速報のreflection0はm1のEngine.Rendering.dll probeで訂正。m3は初回成功後のCapture/Window/入力修正とsmoke timeout、m4は初回実装量と表示確認増を記録。凍結task/replay10組同byte、正式Finishの5PNGを画素無変更で保存。新LLM run・再採点・Build・ゲーム実行・エンジン本体変更なし、単発比較の因果効果は未断定。[報告](../../artifacts/llm-minigame-eval/round2/report.md)。

2026-10-25：初回LLM評価r2を読取り解析し、元Workspace/保護runを維持したr2-regradeコピーへ固定ハーネスBuild→Check→Finish -Gpuを実行。両者4/5合格、m2は状態/保存成功後のForwardRenderer引数不整合で不合格を維持。GPU未伝達という指示書の仮説は4本の実Captureとm2例外で否定し、case撮影対象外/失敗表示を修正。manifest v5、GPU selfcheck指定、Build専用回数の分離、引数6条件とm2 CPU/GPU・m3 GPUの自己確認を追加。元480file変更0、task/replay/期待値不変、成功4本のnative256px PNGを保存。5本transcript/差分からSDK探索・起動・UI・物理等の候補を根拠付きで整理、新LLM run/エンジン本体の修正なし。[報告](../../artifacts/llm-minigame-eval/round1/report.md)。

2026-10-25：ミニゲーム校正と隔離runnerを専用worktreeで実行。公開SDK 20261025-042722-d57b31e、参照5本の全10case・GPU Capture、実Window native入力、空ゲーム負例5本、sandbox内Build/selfcheck・書込み拒否とダミー通し確認を完了。task/replay/checker・期待値・30秒枠は不変、manifest v4と旧版・失敗原本を保持。参照解答はeval/minigame-referencesへ単独pushしengineへ含めない。実LLM run0、実agent起動・画質・性能・他Runtimeは未確認。[報告](../../artifacts/llm-minigame-eval/calibration-v1/report.md)。

2026-10-25：Phase 1/2停止記録だけをengineの5063f1eへcommit後、codex/llm-minigame-eval専用worktreeへ指定draft24fileをSHA256照合して移動。負例Workspaceを保護領域外へ修正しguard維持、checkerの親AOT設定継承を遮断。新規v3で空ゲーム5本を各警告0/エラー0のBuild・headless後に期待したゲーム条件で拒否し、checker Compile・累積回数・変更行数・時刻・人/token field・集計を確認。v2のchecker Compile失敗原本は保持。評価計画・AGENTS目標2行を追加、LLM run0、正解校正/GPU/制作能力は未確認。[報告](../../artifacts/llm-minigame-eval/report.md)。

2026-10-25：通常SDK v5・Showcase CoreCLR 2本・CPU28確認を成功し、e7958bfをorigin/engineへ通常push。評価基盤は5課題／凍結replay／入口をdraft作成したが、検証Workspaceを保護領域内へ指定した配置ミスで最初の空ゲーム準備がexit1。指示に従い修正retry・Phase2 commit／pushは停止。game生成・checker・LLM runは0。開始時のtracked lock259本は不変。[報告](../../artifacts/engine-followup/report.md)。

2026-10-25：Surface SDK exporterのbug修正を明示許可により再開。既存RIDなしCook lockを全ProjectReferenceへglobal指定しlocked restoreへ変更、Engine.Assetsの専用Cook lockは既存通常lockと同byteで補完。AOT lock・入力再照合・hash・checkerを維持。通常SDK v5はexit0、Showcase CoreCLR 2本は各警告0／エラー0、free-camera-checkは28CPU checks passed。tracked lock全259本が開始時と同hashでgit status clean。結果と製品・証拠は[報告](../../artifacts/engine-followup/report.md)。

2026-10-25：HDR統合漏れの修正を再開。元commit `264eafa36b1e9d6d4609d345d5b8f0b954555e77` の `hdr.slang` だけを `git apply --3way --index` で適用し、`bbbd5c3` にSource-Commit付きで保存。実SHA256と `MaterialShaderPackage.FixedHdrSha256` はともに `ac84eebf3306e69bfa7b0d4c64dc83ff00172c01be703016d6edd5455f9eab36`。新規 `EngineSdk-consolidation-v4` の通常SDK BuildはMaterial Cookを通過したが、最後のbundle入力再照合でexit 1。Surface toolの非locked restoreが通常lock 4本からILCompiler／RID graphを除去しており、失敗時bytesとdiffを保存して開始時へ復元した。対になる元commitの取り込み漏れとして証明できないため、指示どおり追加修正・retry・Showcase／CPU確認・push・評価基盤・LLM runを行わず停止。[報告](../../artifacts/engine-followup/report.md)と新規 `phase1-20261025-v4/` に記録。固定hash・検証器の変更、削除、main更新、root checkoutへの書込みなし（engine専用index／commitの共有Git metadataを除く）。

2026-10-25：engine follow-up Phase 1再開。固定Slang ZIPのSHA256一致とtemplate shader工程通過を確認。通常SDKを新規 `EngineSdk-consolidation-v3` へBuildし、8 Buildは警告0・エラー0、generator locked restoreも成功したが、既定Material Cookで `MATERIAL_WRAPPER_SOURCE`、全体exit 1。`fd85aed` がHDR固定hashだけを取り込み、元commit `264eafa` の対になるShader変更を含んでいないことを確認。実HDRは7af887…、固定hashはac84ee…。[報告](../../artifacts/engine-followup/report.md)へ追記。失敗時分岐に従いShowcase／CPU再確認・push・Phase 2・LLM評価runは未実施。production変更、削除、main更新、root書込みなし。

2026-10-25：engine follow-up D。[artifacts棚卸し](../artifacts-inventory-2026-10-25.md)はrootを読み取りのみで走査し、325,776,545,210byte／1,624,740file、直下・1段下5,652行、111.157秒、エラー0。上位50・全件JSONと候補理由を保存。AGENTSは最終14,979byte、元522段落のhash欠落0。削除・pushなし、SDKのSlang配布ZIP欠落は未解決。

2026-10-25：engine follow-up C。[ブランチ運用](../../spec/git-branch-workflow-v1.md)と[棚卸し](../branch-inventory-2026-10-25.md)を作成。全63ref／16worktree、固定engine基点の差分と保持・整理候補を読み取りだけで記録し、削除・tag作成・worktree変更なし。

2026-10-25：[engine follow-up](../../artifacts/engine-followup/report.md)。A は3つの通常lockを origin/main と同byteへ戻し generator の NU1004 を解消。通常SDKはSlang固定配布ZIP欠落で失敗、指示どおりpushしない。B はAGENTSの履歴508段落を領域別へ移動、保持14段落と合わせ元522段落のSHA-256欠落0。規則・現在地索引へ整理。

2026-10-25：`engine` は `origin/main` を起点に既存エンジン機能を集約する統合ブランチ。learning-walk とエンジン専用ブランチの履歴を merge し、ゲームブランチからは共通エンジン部分だけを取り込む。main と既存ゲームブランチを変更せず、Windows CoreCLR Build と CPU 起動確認後に origin/engine へ通常 push する。統合判断と検証は artifacts/engine-branch-consolidation/report.md を参照。

2026-10-05の「初期化の待ち時間は削減できますか」で[Renderer初期化の計測とVulkan Pipeline Cache](plans/build-startup-performance-investigation.md)を追加。opt-inのCPU初期化stage／Shader hash別vkCreate時間、driver／device／pipelineCacheUUIDを分離するbounded・hash検査済みopaque Cacheを公開Rendererへ接続し、Showcaseでは既定で使用する。同Source比較verification-v1のRenderer8.390秒→warm0.305／repaired0.278秒、first Present10.960→2.877／2.832秒。Cache破損はdriverへ渡す前に拒否し再生成、全5caseの1920×1080 GPU PNG全bytes一致・通常画像CPU転送0・正常GPU／NT／process handle回収を確認した。Create失敗時のundefined handleを破棄しないレビュー修正後、CoreCLR Build0警告／0エラーと最終default-v2のRenderer0.275秒／first Present2.794秒、19 Shader hit・Slang0・回収とPNG同値を確認。非zero LoadedBytesを個別Pipeline hit証明とせず、native driver cache host容量とengine管理DeviceMemoryを区別する。初回／driver更新／新ShaderのCompileは残る。確認はeng/verify-renderer-startup.ps1 -OutputDirectory <new> [-CompareUncached]（GPU専用）。NativeAOT／他GPU・Target／全旧回帰／CI／正式保存点は追加認証していない。以下のRenderer約9〜10秒未分解は直前工程の履歴として読む。

2026-10-05のCoreCLR起動短縮「実装よろしく」で[Shader CacheとCLI製品再利用](plans/build-startup-performance-investigation.md)を追加。[開発Cook Cache契約](spec/shader-cook-cache-v1.md)の4 family永続owned製品、Job内工具全bytes検証1回とread-lock、入力／製品hashによるRestore／Build省略、小型Engine.GraphicsShowcase hostを実装した。Windows CoreCLRの同Sceneでfirst Present40.242秒→初回29.935秒→再起動12.584／最終13.115秒、再起動は19 disk hit・0 Cook／Slang・工具検証1回。1920×1080描画から1440×810子窓へ8実Present、全PNG bytes一致・通常画像CPU転送0、正常GPU／NT／process handle回収を確認。verification-v2は全比較passed、最終v3は不正name:null entryだけ再Cook・次PID全hitと通常default Cache経路passed。変更なしCoreCLR CLI準備約0.3〜0.5秒、壊れた製品やtimestampを保持したSource変更は再Buildする。製品subdirectoryがある構成はreuseを無効化する。残るRenderer初期化8.6〜10.4秒は内訳未分解。確認はeng/verify-startup-cache.ps1 -OutputDirectory <new> -Gpu。Shader品質／AOT Analyzerは維持し、今回NativeAOT／他Target／全旧回帰／CI／正式保存点は追加認証していない。

2026-10-02のユーザー追加依頼で、エンジンCLIへ`project create` / `project open`を追加。入口は`eng/engine.ps1`、仕様・確認は[プロジェクトCLI](spec/project-cli.md)。SDK v2生成、既存impact維持、CoreCLR/NativeAOT CLI作成、CoreCLRゲームの可視Console起動・CLI終了後の存続・通常closeを主要経路確認済み。Windows x64先行で、今回のNativeAOTゲーム実オープンや他Targetを再検証済みと扱わない。日常確認は`eng/verify-projects.ps1`（実起動は`-Gpu`）を使う。全保存点受入とは区別する。

2026-10-25: LLM friction item 1 adds a source-free metadata API index and XML summaries. See [progress](../engine-llm-friction-progress.md).

2026-10-25: LLM friction item 2 adds run-game.ps1, bounded GameWindow smoke, key scheduling and generated launch instructions; 43 input checks passed.

2026-10-25: LLM friction item 3 adds text measurement / fit and field diagnostics plus input semantics documentation. Text checks passed on CoreCLR / NativeAOT.

2026-10-25: LLM friction item 4 adds public physics preflight / profile tables and body/value diagnostics; 13 targeted checks passed with limits unchanged.

2026-10-25: LLM friction item 5 adds renderer factories, keeps old constructors and reports missing pipeline argument pairs; targeted Build / five checks passed.

2026-10-25: LLM friction item 6 makes scene failures identify instance/objectId/reason and documents PrimitiveScene.Bind ids; 61 targeted checks passed.

2026-10-25: LLM friction item 7 adds a generic Step/display/Inspect/checkpoint example and existing-example index; 14 checks passed on CoreCLR / NativeAOT. Final SDK / launch / publication receipts are linked in the report. No evaluation tasks, answers, limits or baselines changed.

2026-10-26: [LLM burden v3](../engine-llm-burden-v3-progress.md) started from ff95dcb; local physics diagnostics and tuning guide. See report for measured checks.

2026-10-26: [LLM burden v3](../engine-llm-burden-v3-progress.md) items1–7 implemented: physics local diagnostics/production-Step preview, pinned SDK locator/candidate search, minimum-font canvas advice, staged run receipts, 6899-byte short reference and existing preflight at authoring boundaries. Physics owner retention/direct-Step equality, Text50/native GPU images, launcher7 isolated paths, checkpoint14/Window16 passed. Final SDK identity and published consumer Build/GPU evidence are linked in the dedicated report. LLM evaluation and all-target/performance acceptance remain unmeasured.

2026-11-13: 第3回統合 S3 は API・診断発見性の `89fd6c3` までを対象とする。統合・検証・公開と残件は共通 root の `artifacts/engine-round3-integration/S3/report.md` を参照。

2026-11-14: C# 開発 reload 区切り1は未完了。候補 ALC の共有依存と隔離 owner の例外後継続を CPU fixture で確認、既定 skeleton の接続と実ゲーム検証は未実施。共通 root の `artifacts/engine-dev-hot-reload/stage1/report.md` を参照。

2026-11-14：C# 開発 reload 区切り1を継続。logic 代表・checkpoint 復元・最終隔離 SDK の各5回、20回交換、SDK 例、struct state の NativeAOT を確認。合成 method の連続 delta では CLR アクセス違反を再現し段2へ退避、全 method body の段1対応は未達。全測定・失敗原本は共通 root の `artifacts/engine-dev-hot-reload/stage1/report.md`。merge・push・SDK 公開なし。

2026-11-15： [.NET 10.0.14 更新](../engine-dotnet-10.0.14-progress.md)。SDK 10.0.403／runtime 10.0.14 の隔離 SDK と新規ゲーム2本の実 GPU、手動 audit、reload 等を確認。初回 foundation の既存 CLI lock 不整合は再開指示に従い既存依存の版・hash を照合して修復し、locked restore と再実行は成功。統合・公開結果は専用報告を参照。
# 2026-11-15: Three.js の知識からの SDK 探索

区切り 1 の対応表・検索・検査器と GLSL 実現可能性試験は [進捗](../engine-threejs-map-progress.md) と共通 root の `artifacts/engine-threejs-map-1/report.md` を参照。API wrapper や GLSL の製品入口は追加しない。34 行・代表 3 GPU と主要な SDK 検査を確認。再開時に子 process 内の PATH 設定が許可され、標準 NativeAOT Release・完全検証・ZIP・指定画像を確認。統合と公開結果は専用報告参照。

2026-11-17：[大きな GLSL](../engine-glsl-large-progress.md) の容量・内訳診断、コスト読取、検索と Fold raymarch 作例を追加。検証・公開の詳細は共通 root の `artifacts/engine-glsl-large/report.md` を参照。複数 accumulator と実関数化は対象外。


2026-11-17：[大きな GLSL 第6回](../engine-glsl-large-progress.md#第6回rendershaderbuilder-の最終出力検査作業中)。RenderShaderBuilder の明示選択と G-buffer の範囲拒否を追加。既定互換・両 Runtime の主要 GPU 確認は成功、SDK 出力先の指示と既存検査が衝突し、正式回帰・統合・公開は未実施。

2026-11-28：骨組みの名前付き材質を入力予算へ接続。切り抜き影の頂点属性・GLSL の拒否診断と、NativeAOT の標準 vswhere 検出を追加。[進捗](../engine-skeleton-material-capacity-progress.md)。

2026-11-17：[UI 事前検査](../engine-ui-preflight-progress.md)。容量診断・残数 API と製品の通常起動 smoke を追加し、候補 SDK・B-4 コピー・主要回帰を確認。統合・公開と既存削除状態は専用報告を参照。

# 2026-11-23: Three.js の知識からの SDK 探索 G0

glTF・骨格、画像、LOD、線、粒子、環境光、文字などへの検索入口を追加。既定テンプレートの制約と、対応しない Three.js の書き方・公開 API で可能な代替を対応表へ記載した。作例と統合結果は[G0 の進捗](../engine-threejs-discoverability-progress.md)を参照。
