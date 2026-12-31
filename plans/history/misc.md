# misc の作業履歴

AGENTS.md から原文の段落を移動。日付の新しい順（同日は元の順）。原文の相対リンクは repository root 起点。過去の現在地・次・受入範囲は記録時点のもの。

2026-12-31：[ワイルドクッキングの火起こし](../wild-cooking-meat-volume-progress.md#森で一から火を起こす2026-12-31)。通常ステージの既設の焚き火・網・竿を撤去。広場に枯れ枝を運んでこすり、火を起こす。吊るし焼きには自分で集めた長い枝を3本使う。

2026-12-31：[ワイルドクッキングのThree.jsメモリ削減](../wild-cooking-meat-volume-progress.md#threejsのメッシュをgpuへ直接転送2026-12-31)。Mac Chrome の3場面で CPU 側の追加メッシュ配列が約18.8〜27.4 MiBから0、中央値16.7 ms。標準は WebGL2。実機は未確認。

2026-12-31：[ワイルドクッキングの全景負荷修正](../wild-cooking-meat-volume-progress.md#ブラウザ全景の初回入力前の負荷修正2026-12-31)。静止判定と鹿・毛皮の再計算を修正。Mac Chrome の初回入力前は両描画方式で中央値16.7 ms、20 ms超は各360回中1回。実機は未確認。

2026-12-31：[ワイルドクッキングの全景負荷調査](../wild-cooking-meat-volume-progress.md#ブラウザ全景の初回入力とメッシュ保持の調査2026-12-31)。Chrome で同じ全景のまま初回入力後に両描画方式とも中央値16.7 ms。音声開始などの寄与は未確定。

2026-12-31：[ワイルドクッキングのThree.js描画比較](../wild-cooking-meat-volume-progress.md#ブラウザ版のthreejs描画比較2026-12-31)。Chrome で近接と吊るし焼きは両方式とも中央値16.7 ms。Three.js はメッシュの保持量が増えたため WebGL2 を標準に維持。実機は未確認。

2026-12-31：[ワイルドクッキングの描画分離](../wild-cooking-meat-volume-progress.md#ブラウザ版の描画処理を分離2026-12-31)。TypeScript で描画データを読み、WebGL2 で描画。Chrome の844×390で吊るし焼き・撮影・再開を確認。Three.js は未導入。

2026-12-31：[ワイルドクッキングのブラウザHUD](../wild-cooking-meat-volume-progress.md#ブラウザ版の調理hudをtypescriptに移行2026-12-31)。調理HUDとボタンを TypeScript に移し、Chrome の親指用表示で調理から評価・再開まで確認。実機の指は未確認。

2026-12-31：[ワイルドクッキングのゲーム進行](../wild-cooking-meat-volume-progress.md#ゲーム進行とブラウザ操作の接続2026-12-31)。完成・評価・再開を分離し、TypeScript から操作する入口を追加。Chrome で調理から別の森への移動まで確認。

2026-12-31：[ワイルドクッキングの調理UIと進行](../wild-cooking-meat-volume-progress.md#調理uiとゲーム進行の分離2026-12-31)。調理操作の判定と表示を分け、Web 固有の表示を TypeScript に集約。Mac の既存検査と Chrome の調理から評価・再開までを確認。

2026-12-31：[ワイルドクッキングのブラウザ入力](../wild-cooking-meat-volume-progress.md#ブラウザの操作を-typescript-に分離2026-12-31)。操作・画面調整・フレーム呼び出しを TypeScript に移し、調理判定は C# で共有。Web 版の再生成と Chrome のマウス操作を確認。実機の指は未確認。

2026-11-26：[既知の失敗 6 件](../../artifacts/known-failures/report.md)。既定白は sRGB 丸めの 188、Gravity Gate は 50 Hz で tick 103、開発テクスチャは未対応の版 4 を検査。歩行開発の検証本体だけに実行時間に合う期限を適用。Deferred の CLI と GPU 検査が実レイアウトのフィールドを読み、glTF の拒否は診断のコード・場所・詳細を照合する。再現、負例、比較と公開結果は専用報告を参照。

2026-11-23：[GLSL ノイズ集の GPU 性能](../engine-glsl-notile-perf-progress.md)。Slang の Cook では関数共有を維持し、生成した SPIR-V では SDK ノイズ関数の DontInline を解除。B-9 の textureNoTile 版の forward-pass が 33.34／33.70 ms から 10.52／10.52 ms に短縮した。B-9 の画像は全バイト一致し、未変更版との時間差は 4.34／4.35 ms。

2026-10-17：[Lantern Trail共有GPU表示](plans/lantern-trail-gpu-view-progress.md)／[表示と編集版の契約](spec/lantern-trail-gpu-view-v1.md)。PR #5の作品3fileを保持し、既存Showcase Consumerを共有。通常366frameの画像読み戻し・CPU画像転送0、共有表示22条件＋旧制作25条件、旧画素保持・revision拒否・資源回収を確認。元ShowcaseのNativeAOT4Presentも確認。通常120frame中央値5.5309ms／p95 17.9384msで安定60は未認証。近景影品質・独立Windows配布・Webは後続。以下は履歴。

2026-10-16の[エンジン共通FixedUpdate](plans/engine-fixed-update-progress.md)／[契約](spec/engine-fixed-update-v1.md)：Core時計を既定50Hzにし、Windows/Browser/Development/RiceLabの固定更新制御を共通化。新規GameSessionと省略Rice/Labを50Hz、旧保存64Hzは保存tag/rateで復元。Browser独自60Hzを除去し、入力edgeと成功時credit消費、非同期receipt/epoch、catch-up8を保持。[最小例・focused](tests/Engine.FixedUpdate.Probe/README.md)。旧Rigid/Joint/Controller/Batchedの64Hz数値契約は互換profileのまま。検証結果と未確認範囲は進捗を参照。以下は各時点の履歴。

2026-10-15：[採用エンジン統合・海デモ](plans/engine-adopted-integration-progress.md)。別セッションの採用済みMesh hash／法線・描画準備・WebGPU／CLI／SDKとLive.Contracts分離を統合し、rootの新しい泡APIを保持。本rootの6project閉包をCoreCLRで再Build、最終46.80秒・警告0error0、新runtime26file。泡の32入力を変更せず、近景375＋遠景375の実1080p PNG・最終場／Geometryが旧v8と全byte一致、通常表示画像転送0・終了2run全回収。新DLLの操作可能windowを実Presentで確認。泡の画質未受理とNoProfile／60FPS未認証は継承。次の制作はartifacts/engine-adopted-integration-20261015/candidate-engine-v2と26製品対応run.ps1を使用し、旧23製品へ戻さない。保存点・実GIF・統合境界は専用進捗へ。以下は履歴。

# このプロジェクトで作業するAgentへ
## 描画品質：近景・遠景の制作と受理（2026-10-15・ユーザー指定）

2026-10-11の肉Sample追加候補：[実装・品質・参考測定と再開](plans/soft-meat-structure-progress.md)／[個別patch](prototypes/soft-meat-structure-candidates/README.md)。one-wayは主肉の6strain＋4barrier AABBを10不変slotで公開、bundle-onlyは4ID／4double質量を7拘束で共有。各Golden10314行厳密一致・既存39、one-way新432／10＋旧fallback290／9、bundle旧290／9を通過。CPU ABBA3block／14cycleの27230checkpoint一致、中央値2.7427→2.7420msで速度利益未確定。200ms observer付きGPU9runは外部再開5runを除外し、観測PASS4runも参考に留める。ユーザーの他開発継続回答に従い最終比較・採否は終了後待機、通常Jobsはv7 a5bbへbyte復元、focused build警告0／error0と既存39を確認。候補／実build／失敗原本・集約は保存済み、安定60未達。次は他開発終了後の同条件再測定、その後採用版の実PNG300比較。以下は各時点の履歴。

2026-10-11の肉Sample最適化：[実装と全測定原本](plans/soft-meat-deadline-progress.md)／[再利用・所有契約](spec/soft-meat-deadline-v1.md)。柔らかさ・材質・120Hz／6反復／4barrier・切断guardを保ち、境界Face／UV／Inspect／完了済みMesh bufferを再利用、代表19→2callbackへ削減。旧柔らかい版との6809状態／500cut／3000frame入力と実PNG300枚・全画素一致、既存39・故障注入290／9・受理済みProbe hostの描画68確認を通過。最終366入力と再build製品が凍結v7へ一致。通常frame割当中央値約80→16KB、最良runは357中2超過だが通常再測定169超過／p9541.8564ms、逐次171超過で安定60未達。待機変更／逆質量／NoGC／affinity／優先度／QoS候補を通常採用せず原本保持。全root Probe buildの既存CS0121、cold初回／SDK／Native／他Target・一般soft contact／皮骨調理は未認証。以下の鹿肉計画と過去値は各時点の履歴。

2026-10-11のデモ操作追加：[共通FreeCamera](plans/showcase-free-camera-progress.md)／[操作・公開契約](spec/showcase-free-camera-v1.md)。Windows CoreCLRの共通hostにWASD／右マウス相対look・QE／Shift・F切替を追加した。RenderSceneFrame.WithCameraと任意IRenderLiveViewでcamera依存値を通知し、海のCameraLodへ最終viewを接続。最終runtime-v4はcurrent105 Rendering inputs／Live／両hostの新Buildであり、旧海の19製品再利用とは別の閉包。CPU28＋IPC7、実1080p共有37frame／Camera13変更・raw mouse到達・Esc／focus解除・全回収を確認。一般Shadow map追従・Console内Game View・Native／SDK／他Target・安定60は別工程。

2026-10-10の鹿肉解体開発：[最小サンプル計画](plans/venison-butchery-sample-plan.md)。描画・VFX・最新物理・Buildの保存時点をmainへ統合し、`codex/venison-butchery` で骨付き一部位の切開・剥皮・脱骨・肉切断・調理を検討した。最初の制作は層と付着graph、マウス道具入力、CPU表面判定。皮の途中剥離と肉の実断面を終了条件へ含める。今回は計画であり実装済みとしない。独立C#／公開API／権威CPU状態と既存の検証方針を維持する。

他セッションからrootへ取り込んだ範囲・統合後の確認・再現原本は[2026-10-09の統合記録](plans/session-integration-2026-10-09.md)を参照する。

- 入口: [plans/README.md](plans/README.md)
- 独立ゲーム用バイナリSDK・AI参照ソース: [進捗](plans/binary-game-sdk-progress.md) / [契約](spec/binary-game-sdk-v1.md)。配布DLL／local feedと参照sourcesを分離する。既存source Console経路、全体NativeAOT link、受入範囲は進捗に従う。
- エンジンSDK／ゲームの通常ビルド: [操作](spec/build-workflow-v1.md) / [スキル](.agents/skills/llmgameengine-build/SKILL.md) / [確認](plans/build-interface-progress.md)。日常Buildに全回帰suiteを混ぜない。
- Consoleのゲーム・エンジンBuild分離: [進捗](plans/game-engine-build-separation-progress.md) / [契約](spec/game-engine-build-separation-v1.md)。共有engine IL・game-only MSBuildを両Runtime／SDKで確認。追加照合で総待ち時間は増加しており、高速化達成とはしない。
- Material field・沿岸の湿り保持と性能（10.59）: [進捗・結果・次](plans/material-fields-and-coast-progress.md) / [公開C#・所有・時間契約](spec/material-fields-and-coast-v1.md)
- 泡＋Motionの容量削減とConsole統合（10.56、主要経路確認済み（Windows CoreCLR））: [詳細結果・残務](plans/foam-motion-console-progress.md) / [公開C#・精度・寿命とConsole契約](spec/foam-motion-console-v1.md)
- 海の描画・優先順の追加実装（10.55、代表GPU・固定Motionの1080p計測済み）: [進捗](plans/ocean-rendering-priority-progress.md) / [公開C#・制作と所有契約](spec/ocean-rendering-priority-v1.md)
- World泡History・N256 FFT（最新10.54）: [進捗](plans/water-foam-and-large-fft-progress.md) / [公開C#・時刻・所有契約](spec/water-foam-and-large-fft-v1.md)
- 水面1080p容量削減・Console統合（10.53）: [進捗](plans/water-1080p-console-progress.md) / [公開C#・保存と表示契約](spec/water-1080p-console-v1.md)
- 屈折・水深の色・泡・GPU FFT（最新10.52）: [進捗](plans/water-surface-and-fft-progress.md) / [公開C#・同View Layer・所有と保存契約](spec/water-surface-and-fft-v1.md)
- 一般Compute→Geometry・Gerstner海面（10.51）: [進捗](plans/compute-geometry-and-ocean-progress.md) / [公開C#・GPU検査・所有と保存契約](spec/compute-geometry-and-ocean-v1.md)
- Console大気統合・雲影・Cloud Temporal（最新10.50）: [進捗](plans/development-atmosphere-and-cloud-progress.md) / [公開C#・所有と保存契約](spec/development-atmosphere-and-cloud-v1.md)
- 大気の背景GPU準備・雲照明LUT（最新10.49）: [進捗](plans/atmosphere-residual-progress.md) / [公開C#・世代と所有契約](spec/atmosphere-background-and-cloud-lighting-v1.md)
- Camera移動時CPU準備・Source／Post共通Fence（最新10.48）: [進捗](plans/render-60fps-priority-progress.md) / [公開C#・比較・計測契約](spec/render-60fps-priority-v1.md)
- 大気・雲の再利用LUTと低解像度評価（最新10.46）: [進捗](plans/atmosphere-volume-performance-progress.md) / [公開C#・cache契約](spec/atmosphere-volume-performance-v1.md)
- 大気LUT・複数散乱・動的世代・Volume Shadow・雲（最新10.45）: [進捗](plans/atmosphere-transport-progress.md) / [公開C#契約](spec/atmosphere-transport-v1.md)
- 物理大気の空・太陽光・環境光・RGB遠景（最新10.44）: [進捗](plans/atmosphere-sky-progress.md) / [公開C#契約](spec/atmosphere-sky-v1.md)
- GI更新の背景CPU準備・同期負荷削減（最新10.43）: [進捗](plans/gi-update-hitch-progress.md) / [公開契約・計測](spec/gi-update-background-preparation-v1.md)
- 常駐Probe Capture・共有consumerの再利用（最新10.42）: [進捗](plans/resident-probe-capture-progress.md) / [公開C#・所有と切替契約](spec/resident-probe-capture-v1.md)
- 受理済みSceneの自動GI・Console共有表示: [進捗](plans/development-automatic-gi-progress.md) / [公開C#・操作契約](spec/development-automatic-gi-v1.md)
- Probe背景更新・Console共有表示・host遅延: [進捗](plans/development-probe-background-progress.md) / [公開C#・操作契約](spec/development-probe-background-v1.md)
- 一般材質の照明成分・同G-buffer出力・Specular交換: [進捗](plans/surface-lighting-authoring-progress.md) / [公開C#・CLI](spec/surface-lighting-authoring-v1.md)
- 反射先検査の共有hit・負荷削減: [進捗](plans/screen-reflection-source-performance-progress.md) / [公開C#・CLI](spec/screen-reflection-hit-sharing-v1.md)
- SSR hit・反射先filter・Temporal: [進捗](plans/screen-reflection-quality-progress.md) / [公開C#・CLI](spec/screen-reflection-quality-v1.md)
- 実SceneのSSR＋Probe合成とfallback: [進捗](plans/screen-probe-hybrid-progress.md) / [公開C#契約](spec/screen-probe-hybrid-v1.md)
- 非AABBのDepth補正・fallback比較: [進捗](plans/probe-depth-parallax-progress.md) / [公開契約・C#例](spec/probe-depth-parallax-v1.md)
- Probe色差分解・反射先配置／遮蔽対策: [進捗](plans/probe-colour-and-reflection-placement-progress.md) / [公開契約・C#例](spec/probe-colour-and-reflection-placement-v1.md)
- 反射方向・Box parallax品質／残るHDR照合: [進捗](plans/static-probe-reflection-quality-progress.md) / [公開方向API](spec/static-probe-reflection-quality-v1.md)
- ConsoleのProbe配置・Capture条件・作者C#再authoring: [進捗](plans/development-probe-authoring-progress.md) / [公開契約](spec/development-probe-authoring-v1.md)
- 長期仕様・完成条件: [長期計画書](plans/CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)
- 週ごとの作業・依存・受入条件: [104週実装計画](plans/CSharp_LLM_First_Engine_Weekly_Plan_104w.md)
- 描画・Shader・LLM開発環境の長期設計: [C# / TSL型の設計](spec/llm-rendering-development-architecture.md)
- UE相当の機能領域・依存・段階: [UE機能対応表](spec/ue-rendering-capability-roadmap.md)
- 標準C#制作の現状と最新の優先順: [LLM向け描画制作ロードマップ](plans/llm-rendering-authoring-roadmap.md)
- DeferredのJob／Post／所有保存の現在地: [進捗](plans/deferred-pipeline-progress.md) / [公開契約・C#例](spec/deferred-pipeline-v1.md)
- Deferredの同frame guide／AO・SSR・Temporalの現在地: [進捗](plans/deferred-guides-progress.md)
- DeferredのConsole／SDK・Asset Reload／Runner再接続: [進捗](plans/development-deferred-pipeline-progress.md) / [統合契約](spec/development-deferred-pipeline-v1.md)
- 静的ProbeのConsole／SDK・明示Asset Reload／完全保存: [進捗](plans/development-probe-pipeline-progress.md) / [公開契約・C#例](spec/development-probe-pipeline-v1.md)
- 静的Probeの作者coverage・Bake見積もり／明示budget: [進捗](plans/static-probe-quality-progress.md) / [公開契約・C#例](spec/static-probe-quality-budget-v1.md)
- 静的Probeの実形状Depth visibility・SPV保存: [進捗](plans/static-probe-visibility-progress.md) / [公開契約・C#例](spec/static-probe-visibility-v1.md)

2026-10-08「今のうちにjobsystemはやっておきたい」で[決定論的Jobs・ECS接続](plans/deterministic-jobs-progress.md)／[公開C#と寿命](spec/deterministic-jobs-v1.md)を追加。Engine.Core.Jobsの専用worker1〜32・依存Graph／固定ParallelForと、EcsWorld／MutableRigidSession／EcsPhysicsSessionの明示StepJobs。私有候補のwave実行・宣言順merge、RNG／構造FIFO・失敗全保持・Dispose回収、worker1／2／4の完全保存一致を対象CoreCLR199確認で確認した。既存逐次Step・保存schema・物理Solver順を維持。物理Island並列、Game／Lab／Consoleの実Jobs利用、Native／他Target・速度改善率は未受入。今回専用Build／cacheは整理し、短い記録を保持する。以下は各工程時点の履歴。

2026-10-07のユーザー依頼により、プロジェクト固有のエンジンスキル置き場をrepository rootの `.agents/skills/` と定義する。追加方法と一覧は[エンジンスキル索引](.agents/skills/README.md)を参照する。

2026-10-07のCamera移動／FPS視点への依頼で10.48を追加。exact私有Mesh／Worldの旧成功頂点receiptに現在clip／light／Eye演算の保守的headroom proofを接続し、不足は旧full loopへ戻す。Normal1e-8境界・public可変Frame・完全成功後採用・4096上限・削除／failed edit保持を維持する。InspectValidationのCameraHeadroomReuses／Fallbacks、Frame.Camera、BuildFrameの明示selection Cameraを公開。Deferred Source／Post／通常共有copyを1Submit／owner Fenceへ接続し、208bytes Source Uniform／descriptorをPostから分離、成功Fence後だけmetadata／Query／History／cache／共有frameを確定する。moving-camera-v7 CPU／GPU182確認・2owner640／640、frame-submission-v7 117確認・4owner1,248／1,248、shared-copy-v8親9＋対照32／改善38確認passed。実定常Fenceはcopy分離2／統合1。

2026-10-06のユーザー合意により、機能開発を優先し、通常確認を次の範囲へ絞る。以下は既存資料の網羅的な品質評価・検証matrixを通常開発の必須条件と解釈する運用より優先する。既存の型・所有権・保存・資源寿命の契約とbaselineは維持する。

2026-10-03の追加依頼「1と2」で、旧Diagnostics返信のprivate Telemetry直接UTF-8出力とConsole要求JSON+LFのprivate staging再利用を実装した。[結果・範囲](plans/log-output-progress.md)を参照。Diagnostics両Runtime CPU各32/script25、要求writer両Runtime CPU各78、Sample両Runtime/SDK v2 CoreCLR実GPU各29/script108成功。返信64回338,432→0、要求encoding128回32,768→0bytesは準備/一部I/Oを除いた部品単位。公開Snapshot/schema/1MiB返信/4MiB未満要求/全原本/LF/即時Flush/commit-before-ack、非同期完了までの領域保持、失敗保持と6 Renderer正常Dispose live0を確認。507 Source前後変更0。確認は`eng/verify-request-buffers.ps1`（実GPU/SDKは`-Gpu -SdkV2`）と`eng/verify-log-output.ps1`。旧Diagnosticsの実GPU返信、長時間/安定60、W20負荷を今回は再測定せず、Coreの旧12.3928%/5%未達と全旧回帰/fresh clone/CI/正式保存点/他Target未確認を保持する。

2026-10-03のログ改善依頼で、Preview原本を3本のNDJSONへまとめ、private typed Telemetryと旧Runnerの全State差分journal/返信前commit・Kill復旧を追加。[結果・条件](plans/log-output-progress.md)を参照。Diagnostics両Runtime CPU各18/既存canonical108観測・script25、Preview CPU各61、実GPU3経路各29・継続各10・script156成功。全行/全State/型付きcanonical/公開コピー隔離/Raw文字列/失敗保持/完全Pause・Capture・別process復元と12 Renderer正常Dispose live0を確認。Previewファイル数は前回約1.1万→3、Telemetry記録部分の確保585,728→1,024bytes。Coreのlog負荷12.3928%で5%未達（Native−0.2949%はノイズ含む）、表示平均61.38〜61.82 WM_PAINT/秒で全5秒窓60は未達。Preview未Flush診断末尾は外部Killで失われ得るがReplay/完全Snapshot契約を変えない。日常確認は`eng/verify-preview-logs.ps1`（実GPU/SDKは`-Gpu -SdkV2`）と`eng/verify-log-output.ps1`。505 Source前後変更0、全旧回帰/fresh clone/CI/正式保存点・無期限/Present/他Targetは追加していない。

2026-10-02のユーザー合意。通常開発では変更の影響と失敗時の重大さに応じて検証を選ぶ。日常の機能確認と、リリース・保存点確定時の正式受入を分ける。この方針を、既存資料から毎回の網羅検証が必要と解釈する運用より優先する。

2026-10-01のユーザー依頼でP6 W65〜W76へ着手。2026-10-02（日本時間）に保存Source `7cb0996` の新規clone両Runtime/実GPUと[同Source CPU CI 36881989751](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36881989751)成功を確認。独立P6監査60,503・旧回帰/保存物監査85,272検査、4 ZIP全19,713file再展開照合と保存も完了。[P6進捗・起動](plans/p6-progress.md)、[事前受入](spec/p6-windows-acceptance.md)、[詳細補遺](spec/p6-contract-details-v1.md)、[ADR 0007](adr/0007-p6-windows-production-foundation.md)を参照する。新Rendering/Gameplay/Vulkan/Windows/Sample公開境界と限定sphere physics、固定StateのSDK templateを実装した。2つの新独立auditフォルダーも凍結済みで追記しない。未実装W29〜64/G5/G6・他Targetを今回の先行成功で認証済みにしない。初回visualはcandidate baselineで、compareとadoptionを分ける。別途追記された開発Console/Reload統合資料は保存Sourceの受入と区別し、未commitの共有編集を無断で戻さない。

2026-10-01のユーザー指示「W21〜W28まで進めてください」に従い、Source `4f2dfd4`でWindows x64限定Reload Alpha／G4先行受入を確認。fresh clone両Runtime/実GPU、同Sourceのhosted CPU CI成功、独立84,979検査・別保存物43,571検査・全entry照合ZIP保存を完了した。引継ぎは[W21〜W28進捗](plans/w21-w28-progress.md)、[事前受入](spec/w21-w28-windows-acceptance.md)、[使用範囲](spec/reload-alpha.md)、[ADR 0007](adr/0007-w28-windows-reload-alpha.md)を参照する。新しい限定raw Host/Snapshot契約は旧course prefix checkpointや一般ECS World Snapshotと区別する。NativeAOTは実rebuild/restartで扱い、動的コード更新の成功としない。100再起動は2版の事前Buildを交互使用し、100Buildと称さない。実Build hash・EnC/PDB識別子・transaction UUIDのcross-host差は原本と参照結合を保存して分類する。独立フォルダとCI監査helperは最終凍結済みで追記しない。既存計画/旧golden/保存済み証拠は保持する。一般World/jobs/native callback/watcher/可視操作/他TargetとW20 G2/log5%目標は未認証・未達を引き継ぐ。今回の範囲はW28まで、W29は未着手。

2026-10-01のユーザー指示でW2へ着手する。他Platformを意識した共有C#設計を維持しつつ、Windowsを基点に進める。実機詳細の棚卸しは後回しでよい。ARM64や他Platformの未実行は明示して残し、Windowsの成功をクロスCPUの受入完了として扱わない。数値候補と試験前の基準は[W2数値試作](spec/numeric-prototype.md)を参照する。

同日の追加指示「W4以降も進めれるところまで」により、依存を満たすWindows実装・試験を順次進めてよい。各週ごとの追加許可は不要。原計画の未達ゲート/他Target未検証を隠して週全体を完了扱いにしない。[Windows先行の受入](spec/windows-foundation-acceptance.md)に試験前基準を残す。

実装・設計・レビューを始める際は、索引と今回の作業に関係する計画書の節・週を確認する。
両計画書は2026-09-30作成の設計提案であり、実装済みの証拠ではない。現在の着手状況は下記と進捗資料で確認する。
文書内の作業一覧、CLI例、AGENTS案は、個別の実行依頼や全工程の着手許可として扱わない。
実行範囲はユーザーの依頼に従い、最新の明示指示を優先する。
実装運用の追加ルールは、ユーザーと合意した内容をここへ追記する。

2026-09-30にユーザー依頼でW1 / Day 1へ着手した。全工程の暦日・週区切りは未固定。
作業を引き継ぐ際は[README](README.md)と[現在の週](plans/current-week.md)を先に確認する。
実装済み範囲・証拠・未確認Targetは[Day 1報告](plans/day1-report.md)、[W1の追加作業](plans/w1-progress.md)、[対応表](spec/platform-matrix.md)で確認する。
W2の実装・数値試験・残る比較は[W2進捗](plans/w2-progress.md)で確認する。
W3の描画・Reload試作は[W3進捗](plans/w3-progress.md)、試験前基準は[W3仕様](spec/rendering-reload-prototype.md)で確認する。
W11の3Dコースと固定入力・復元は[W11進捗](plans/w11-progress.md)、[W11受入](spec/w11-course-acceptance.md)、[ADR 0005](adr/0005-w11-kinematic-course.md)で確認する。旧1軸Scene契約と限定course形式を混同しない。
W11の保存Source `e1b2230`はWindows両Runtime/実GPUのfresh cloneとhosted CPU CIで先行受入を確認済み。可視UIの人間操作、一般接触物理、ARM64/Mobileは未検証。
ユーザーの「W20まで進めれるところまで」によりW12〜W20を実装。Source `bae20ca`のfresh cloneで両Runtime/実GPUのWindows限定Alpha受入とhosted CPU CI成功、独立22,399検査でCI保存物の欠落/余剰0とCPU全文一致を確認。引継ぎは[W12〜W20進捗](plans/w12-w20-progress.md)、[試験前受入](spec/w12-w20-windows-acceptance.md)、[使用範囲](spec/repository-diagnostics.md)を確認する。W12の3公開smoke課題は実装前に凍結した。実LLM token/人間時間などの取得不能はnull理由で残しG2全体を完了扱いしない。100k LOC検索p95は達成、log負荷≤5%は未達。partial binding/限定glTF cook/prefix再構築を一般機能の完了扱いにしない。そのW20保存点ではW21は未着手だった。現在のW21〜W28は上記の追加指示・専用進捗を参照する。
