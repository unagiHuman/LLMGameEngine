2026-10-24：[N2 GPU草の配置・選別・compaction／Indirect](nature-gpu-grass-indirect-progress.md)を追加。整数heightfield／seed配置、cameraとlightの独立した安定prefix scan、160byte instance／20byte indexed-indirect引数をGPUへ接続。owned Scene9／Web13／GBuffer package2、SDK33profile／1192payload・参照2374file。Sourceなし3空cache／空EM_CACHEの3Runtime各97条件、保存／PCM・Scene結果同byte。両Windows各180Present・renderer442/442／handle9/9、8PNG組同byte。227株のCPU参照一致、近景instance414→110・影414保持／各4Indirect call、選別有無のColor／Depth／ID／影完全一致・風影874texel変化。実Chrome23＋Scene66／Intel1088×520、418→120・影418保持／風影818texel変化、trusted12／近遠・右drag・W/S・保存復元・終了GPU0／audio closed。配布SDKのGPU端数／最大／単体／全除外／負高さ5条件も成功。GPU stage近／遠中央値Core3.271／2.761、Native2.523／2.893、Chrome24.707／24.379ms、Chrome追加Compute約0.20ms。旧481payloadと1MiB／64MiB／Web256MiB・配置診断4MiB枠保持、専用中間物／Temp論理4582121614byte整理。起動eng/play-nature-gpu-grass-indirect.ps1。単一map／opaque固定Mesh・16方向yawの限定対応。Hi-Z遮蔽・密度／材質／時間品質・N3以後／49カテゴリと写実品質・全frame60FPSは継続。

2026-10-24：[N2 GPU草・頂点風と一括描画](nature-gpu-grass-progress.md)を追加。根元固定matrix＋64Hz時計・二乗曲げ／法線を色とmasked影へ共通接続し、owned Scene8／Web12・SDK33profile／1175payload・参照2368fileを出力。Sourceなし3空cache／空EM_CACHEの3Runtime各94条件、保存／PCM同byte。両Windows各180Present・renderer422/422／handle9/9、8PNG組同byte。草414instanceの色4／影4drawと個別描画のColor／Depth／ID／影完全一致、clockのみのID18187pixel／影868texel変化・静的upload再利用。実Chrome23＋Scene63／Intel1088×520、草418instance／各4draw・影821texel変化、trusted12／右drag・W/S・近遠・保存復元・終了GPU0／audio closed。GPU stage近／遠中央値Core1.918／1.791、Native1.922／1.795、Chrome13.828／11.600ms。Native近景p95約49msを保持し、安定60FPS未達。旧466payloadと1MiB／64MiB／Web256MiB／診断4MiB枠保持、専用中間物／Temp論理4478423644byte整理。起動eng/play-nature-gpu-grass.ps1。配置・距離選別はCPU、Compute／compaction／Indirectは次工程。試作形状・密度／材質・風Motion／Temporal・impostor・N3以後／49カテゴリと写実品質は継続。

2026-10-24：[N2 入れ子LOD・草の連続密度](nature-vegetation-transition-progress.md)を追加。共通UV rank／主描画observerのSurfaceで色・影を連続coverage化し、完全fade＋保守半径の外側のみ詳細instanceを除去。SDK33profile／1160payload・参照2364file。Sourceなし3空cache／空EM_CACHEの3Runtime各84条件、保存／PCM同byte。両Windows各180Present・近遠／mouse／接地歩行・renderer422/422／handle9/9、8PNG組同byte。実Chrome18＋Scene53／trusted12・右drag／W/S往復・保存復元・終了GPU0／audio closed。固定camera／影投影で単調fadeと距離戻しのID／影完全一致、旧451payload保持。GPU stage近／遠中央値Core2.366／2.203、Native2.391／2.649ms（RTX1080p）、Chrome13.894／12.845ms（Intel1088×520）。1MiB／64MiB／Web256MiB／診断4MiB枠保持、専用中間物／Temp論理5386987650byte整理。共有export2領域は自動承認レビュー拒否のため保持。起動eng/play-nature-vegetation-transition.ps1。入れ子card限定で、実形状／材質・coverage mip／subpixelちらつき・風Motion／Temporal・impostor・N3以後／49カテゴリ・全frame60FPSは継続。

# LLMによるゲーム生成 — 共通制作基盤と優先ロードマップ

2026-10-18：ユーザー提供のP0 20・P1 20・P2 9カテゴリを[ポン出し基盤の実装バックログ](instant-game-capability-roadmap.md)へ採用した。LG1〜LG5の具体的な不足・依存・完了条件を対応付け、Scene Graph → Prefab → GLB取込から順次実装する。既存機能を照合し、基盤の再実装を避ける。全カテゴリの完了は未達。

2026-10-08の「開発済み機能と現代的エンジンの不足」「LLM生成を考えると何が必要か」という議論を、ユーザーの依頼で追加計画へ反映する。対象は、LLMと生成ツールがC#・Scene・素材を制作し、実行結果を観測して修正する開発工程。LLMを配布ゲームの実行時依存にする計画とは別である。

## 1. 判断と既存計画との関係

最優先は、**生成したゲームを公開APIで動かし、結果を観測し、失敗から修正できる共通基盤**である。既存の公開C#・ECS・決定論的物理・Shader／Graph・CLI・Inspect・Capture・Replay・保存・Reloadを利用し、小型ゲームを同じSDK／Console／配布経路へ接続する。

LLMはゲームルール、Component／System、Scene配置、UI構成、敵の判断、演出、Shaderや手続きGeometryを制作できる入口を使う。エンジンは、その生成物を受け入れる型・寿命・座標・色空間・入力・保存・実行能力と、修正に使える診断を提供する。生成するコードの量を増やすことだけで、未対応の実行能力や制作効率の改善を達成済みとしない。

[LLM向け描画制作ロードマップ](llm-rendering-authoring-roadmap.md)の四層、公開Pass／Resourceによる自由な構成、Cook済み実行・NativeAOT・Simulation境界は維持する。本書は描画を含むゲーム制作全体の優先順を補う。[UE相当機能対応表](../spec/ue-rendering-capability-roadmap.md)の長期目標も維持し、初期の生成ゲームに必須な能力と、作品に応じて追加する能力を分ける。

2026-10-24の方針追加：[自然環境表現ロードマップ](nature-world-expression-roadmap.md)で、theHunter: Call of the Wildを具体的な制作基準に加える。共通SDKとLLMの制作・修正ループを使い、Terrain・植生・風・光／天候・広域World・動物・環境音を同じ歩行シーンへ接続する。UEの長期機能範囲と既存pilotの成果は維持し、今後の表現開発の着手順は同書のN0〜N7に従う。

[2026-09-30長期計画](CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)と[104週計画](CSharp_LLM_First_Engine_Weekly_Plan_104w.md)は原本として保持する。本書のLG0〜LG5はLLMゲーム生成の工程番号であり、原計画のGate番号とは別である。段階番号は依存順を示し、暦週・工数・完成予定日ではない。本書の保存は機能実装・branch統合・全工程着手・正式受入の完了を意味しない。

## 2. 再利用する現在の基礎と統合境界

以下は議論時点の実装・進捗への入口である。利用するSource／Product／checkoutと対応profileを着手時に確認し、異なる製品の成功結果を一つの統合済みSDKの証拠にしない。

| 基礎 | 現在利用する成果 | 今回の計画で補うこと |
|---|---|---|
| 実行・一般ECS・保存 | [一般ECS／SDK Console](physics-ecs-development-progress.md)、[Reload](w21-w28-progress.md)、[ゲーム制作基盤](p6-progress.md) | ゲーム独自State・入力・描画を対応schemaの範囲で共通SDK／Consoleへ接続。固定Sampleのfield追加や内部改変を通常制作の条件にしない |
| 公開描画 | [制作API](rendering-authoring-workflow-progress.md)、[描画Live制作](render-live-authoring-progress.md)、[最新の描画現在地](README.md) | 既存Shader／Compute／Image／GI／SSR／大気／海を再実装せず、新しいゲームからの構成・変更・保存・診断を接続 |
| 追加物理・SDK9 | [physics-nextの索引](../artifacts/physics-next/worktree/plans/README.md) | Dynamic push・回転床・複数Controller・Hull・追加Joint・共有ラグドール・限定Jobsの追加成果を確認。現在checkoutへの統合状態は別に記録 |
| 描画thread・複数frame・CPU Jobs | [render-threadのGPU2／History](../artifacts/worktrees/render-thread/plans/render-temporal-inflight-progress.md)、[割当改善](../artifacts/worktrees/render-thread/plans/render-frame-allocation-progress.md) | 開発済みの専用owner・非同期Submit／Complete・Jobsを共通製品へ接続。最新描画Sceneとの再統合・長期性能は別の確認 |
| Build・独立DLL配布SDK | [build-speedの配布SDK](../artifacts/worktrees/build-speed/plans/binary-game-sdk-progress.md)、[Build操作](../artifacts/worktrees/build-speed/plans/build-interface-progress.md) | 差分Build／cache・8テンプレート・ゲーム側Buildを利用。既存Build成功とConsole／GPU／他Target接続の受入を区別 |
| 学習によるゲーム操作 | [Learning Walk](learning-walk-distance-progress.md) | 小規模教師模倣の成果として保持。自由言語、汎用Navigation、生成制作の成功率、Neural Rendering全体の達成とは別 |

実装済み、主要経路確認済み、統合済み、正式受入済みを分けて記録する。旧資料の「一般ECS未実装」「回転床／push／Jobs未実装」等を、その時点・profileを確認せず全体の不足へ転載しない。対応外の入力・形状・schema・Targetは具体的に拒否し、既存上限を一律拡大して受け入れない。

## 3. 初期の優先順と成果物

LG1・LG2を土台とし、LG3・LG4は代表ゲームが使う範囲から進める。性能・待ち時間・診断は各段階へ横断して接続する。以下はすべて追加計画であり、新しいAPI名やCLIコマンドの実装済み宣言ではない。

| 段階 | 制作するもの | 既存基礎・依存 | 最小成果物と完了判断 |
|---|---|---|---|
| LG0 | 現在の能力・製品・不足の照合 | 既存Catalog／仕様／進捗、上記checkout | 代表課題に使うSource／Product／SDK／Runtime、API版・対応入力・制限・統合不足を短く記録。対象成果を統合する場合も別作業branchへ切り替えず、対応checkoutで接続を確認 |
| LG1 | **共通のゲーム制作API／SDK接続** | ECS／ゲーム起動／保存／Reload／公開描画、既存配布SDK | 既存Sampleから派生しない小型ゲームの独自Component／System／State・Scene・入力・描画を公開契約だけでBuild・起動。Save／Load／別Runner再開と、直接関係する失敗Reload時の旧版保持を通す |
| LG2 | **生成→Build→試遊→観測→修正と探索・診断** | LG1、CLI／Inspect／Capture／Replay／検索 | 実装と同版のCatalogで能力を探索し、候補を実行、固定入力と状態・画像を取得、失敗の対象ID・Source位置・Expected／Actualへ辿って修正、保存・再開できる。非対応要求の拒否理由も返す |
| LG3 | **最小の汎用入力・画面内UI・文字・Audio** | LG1／LG2、既存Input／UI／PCM音 | ゲーム独自Action、可変解像度の文字・ボタン・HUD・focus、音声Asset・複数音・基本音量busを公開C#で制作。入力記録／Replay、設定保存、起動・終了と必要な資源回収を別ゲームで確認 |
| LG4 | **代表ゲームが使う生成素材の取り込み・更新** | LG1／LG2、Asset cache／glTF／Texture／CPU skin | 画像・font・音声、必要な3D／rig／clipを生成物から取り込み、型・形式・単位・座標・色空間・依存をInspectできる。Cook→変更依存のみ更新→Reload→完全保存／cold再開を通し、破損・非対応を具体的に拒否 |
| LG5 | **小型ゲーム生成・修正のpilot** | LG1／LG2と課題に必要なLG3／LG4 | 下記の固定課題を、エンジン内部・固定Sample・検証器を変更せずLLMが制作・修正・保存・配布実行。成功／失敗と修正回数・操作数・完成時間・人手介入を記録 |

共通SDKへの接続は、その製品の同一Source／Productで判断する。primaryのsource SDK、physics-nextのSDK9、build-speedの独立DLL SDKを区別し、どの組合せを確認したかを残す。CoreCLRを初期の代表Windows経路とし、NativeAOT固有・generator・SDK境界を変更する段階では直接関係する生成／配布経路も確認する。

反復の一連の操作では、Compile／Cook／Binding／候補反映を既存Jobとcacheへ接続し、低水準の手動配線を減らす。安定ID・Revision・owner・Source／Build／Frameの対応を保持し、古い候補・画像・診断を最新結果として混ぜない。人間のGameView・選択・InspectorとLLMのCLI／MCPは同じ公開契約・変更入口を使う。

## 4. 生成する部分と共通部品の境界

| 領域 | ゲーム側・LLMが制作する部分 | エンジンまたは再利用Moduleが提供する部分 |
|---|---|---|
| ルール・イベント | 勝敗、鍵・扉・アイテム、クエスト、イベント反応 | Component／System、Entity寿命、入力・イベント順序、保存・Replay・移行 |
| Scene・レベル | 配置、生成規則、難易度、Geometry／Material／Lightの構成 | 再利用可能なScene／参照、必要な保存・依存・衝突・到達可能性検査。対応するC#関数／Moduleによる再利用から始める |
| UI・音・入力 | HUD・menu flow・見た目、binding、効果音を鳴らす条件 | 文字・layout・focus・画像表示、device入力とAction、音声再生・音量・寿命 |
| Animation | 遷移条件、blend制御、手続き動作、演出 | 対象作品に必要なrig／clip import・再生・blend・event。Physics／Root Motionへ渡す入力はSimulationの量子化・記録契約を通す |
| Navigation・AI | 巡回・追跡・逃走・戦術の判断 | Physics Queryと経路探索の再利用部品。小型作品は格子／waypoint等から選び、必要な場合にNavMesh・動的障害・回避を追加 |
| VFX・素材 | 粒子の規則、Shader・色・形、発生条件 | 対象作品に必要な合成方式・透明描画・Depth・資源／寿命・診断。既存Compute／Geometry／Passを利用し、不足するBackend能力だけ拡張 |

ゲーム固有のロジックを毎回エンジン機能へ固定しない。一方、同じ入力・資源・保存・同期処理を生成ゲームごとに独自実装させる構成は避け、繰り返し必要になる契約を共通化する。作品用コードの自動生成と、未対応Backend・実行能力の追加を区別する。

## 5. 作品に応じて追加する能力

| 能力 | 優先する条件 | 初期の範囲 |
|---|---|---|
| キャラクターAnimation | rig付き人物・生物の作品 | import／clip／blend／eventを先行。高度IK・retarget・motion matching・完全get-upは要求する作品で追加 |
| Navigation／群集 | 移動するNPC・敵・複雑な通路 | 小さな経路表現とQueryを先行。大規模NavMesh・群集・動的更新は必要規模に合わせる |
| 透明・粒子・decal | ガラス、煙、火、魔法、spray等 | 作品に必要な公開合成・粒子Moduleから追加。幾何形状の小型パズルを作る必須条件にはしない |
| 高度な音響・UI | 空間音・長い音楽、多言語・touch／gamepad中心の作品 | 基本文字／focus／音声Assetから拡張。日本語表示、必要device、解像度に応じた最小品質は初期課題で確認 |
| World streaming・Terrain・foliage・HLOD | メモリへ全Sceneを載せられない広域作品 | 小Scene／再利用から始め、必要な容量・移動範囲・LOD／streaming契約を事前に定める |
| Game network・online | multiplayer作品 | transport・権威・同期／prediction／rollback・sessionを別契約で追加。開発IPCとReplayだけで対応済みとしない |
| 他OS・ARM64・Mobile・XR | 対象作品の配布先 | Windows成功を流用せず、選んだTargetのHost／入力／Present／lifecycle／配布を確認 |
| 総合Editor・node editor・Timeline・共同制作 | 可視操作・演出編集・複数人の工程が必要 | 初期優先を下げるが、GameView・選択・Inspector・比較は維持。GUI専用にしかない保存変更を増やさない |

一般透明材質、local light Shadow、高度GI／RT／virtual geometryなど、現代的エンジンとの機能差は長期対応表へ残す。LLM生成を理由に削除せず、初期生成ゲームの必須能力と分離する。現在の海・大気の品質／性能工程も専用進捗で追い、本文の追加をその達成扱いにしない。

自然環境の代表課題では、上表のTerrain／foliage・World streaming、四足動物のAnimation／移動と環境音を優先する。従来の「作品に応じて追加」は維持しつつ、今回その対象作品を明示して前へ進める。狩猟の全ゲームルールやonline機能は、この表現課題の初回必須条件には含めない。

## 6. 代表制作課題と判定

初回pilot候補は、単一の小Sceneで**移動→鍵を拾う→扉を開く→目標へ到達**する3Dゲーム。title／pause、HUD、効果音、設定、Save／Loadを含め、複雑なrig・Navigation・広域Worldを初期必須にしない。これは次の実装範囲を選ぶための提案であり、今回ゲームを生成・実行した結果ではない。

| 確認すること | 実行・観測すること |
|---|---|
| ゲームの成立 | 固定入力で開始からclearまで進む。鍵取得前後で扉の状態が変わり、床抜け・不正参照・進行不能がないことを状態／event／Physics Queryから判定 |
| 見た目・操作感 | 同じBuild／FrameのGameView・固定Camera Capture・必要なDepth／ID／ROIを使う。重大な表示破綻と操作応答を確認し、人間による見た目・遊びの評価を状態検査と分ける |
| 保存・再開・更新 | ゲーム独自State・入力・RNG・保留command・Asset／構成を対応する完全保存へ接続。別Runnerで再開し、直接関係する失敗候補で旧版を保持 |
| 自己修正 | 課題と評価器を事前固定し、誤った型・参照・接続等の少数代表失敗を診断から修正。非対応能力は推測した出力で成功扱いしない |
| 制作・配布経路 | 公開API／SDKから独立したゲーム製品をBuild・実行。通常制作のためにエンジン内部や固定Sampleを編集しない |

状態・操作の検査で判定できる要件と、画質・楽しさ・演出などの人間評価を分ける。ゲーム固有の制作中テストは生成できるが、制作評価に使う固定検証器・課題・承認baselineを評価Agentが書き換えて通すことは成功に数えない。

初回でSample依存・共通API不足を洗い出し、その後、必要に応じて別ジャンルの小型課題で再利用を確認する。少数一回の成功は汎用生成能力・統計的優位・第三者利用の正式受入としない。

## 7. 性能・制作効率と通常確認

各段階で、代表ゲームの通常操作・生成素材・保存履歴に関係するCPU／GPU／入力返信／Present、memory／allocation、Compile／Cook／Load／Reload待ちを短く測る。低下の原因と変更範囲を分解し、既存cache・Jobs・描画threadの成果を再利用する。性能の確認を最後の段階だけへ先送りしない。

作品のScene・解像度・品質・必要な性能予算を確認前に固定する。短い平均FPS、GPU単体時間、WM_PAINT回数、host throughputを安定60FPSへ置き換えない。未達・未測定は残し、予算やbaselineを結果に合わせて緩めない。

制作評価は[描画制作の評価計画](llm-rendering-authoring-roadmap.md#7-llmフレンドリーであることの評価)と接続する。課題・検証器・Source／API／SDK版、Agent／model／prompt／tool、時間・token予算を対応付け、全試行の成功率、修正回数、操作数、完成時間、Build／試遊待ち、人手介入を記録する。GPU数値検査件数やLearning Walkの成功率で制作効率を代用しない。

通常開発の確認は[AGENTSの方針](../AGENTS.md#検証の範囲と完了判断)に従い、対象Build、代表操作、直接関係する失敗時保持・保存・回収・短い性能へ絞る。無関係な全Runtime／全Target／全旧suite、clone・証拠複製を各段階へ毎回追加しない。長期安定性・全Target・第三者／未公開課題の本試験・正式配布受入は対応する専用工程で行う。

## 8. 元の週次計画・機能対応表への接続

| 本書の対象 | 元計画・長期能力との接続 |
|---|---|
| LG0／LG1 共通制作・SDK・保存 | W21〜28のReload、W72〜73のScene／Save／SDK。E01／E02／E17／E18 |
| LG2 探索・試遊・診断 | W13〜16の検索／Context、W19〜20のConsole／Replay、W74〜75の画像／診断。A15／A18、E13／E17 |
| LG3 入力・UI・Audio | W71のゲーム基盤。E09／E10／E11 |
| LG4 Asset・必要Animation | W68〜69のAnimation／Asset cache。E05、Asset／制作能力A07／A11 |
| LG5 制作pilot・評価 | W76の小型ゲーム、W90／W92／W98の作品・LLM・外部利用。pilotと正式受入を分ける |
| 条件付き拡張・横断性能 | E06／E07／E08／E12／E16、W70／W94／W96／W102など。機能追加と製品性能／対応Targetを別に判定 |

[N0の固定／N1のTerrain・地表・接地歩行](nature-terrain-progress.md)はSourceなし3Runtime／実ブラウザーまで限定受入。[N2のseed配置・風・cutout影・離散LOD／密度](nature-vegetation-progress.md)も限定受入。次は[自然環境N2](nature-world-expression-roadmap.md)の形状・材質と時間品質、密度／LOD crossfade・impostorと風Motionを進める。LG1／LG2の制作・観測を共通経路として使い、未接続の機能は接続工程、新しい実行能力は一般公開APIとして追加する。初期の小型pilotとLG0〜LG5の未達は継続して管理する。
