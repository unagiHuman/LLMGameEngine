2027-01-02：[ワイルドクッキングのクリエイトの作り直し](plans/wild-cooking-craft-redesign.md)。置いてある材料と道具を自分の手で組み合わせ、4 通りの火起こしと、竿・三脚・石のかまど・穴の蒸し焼きを作る。4 種の森で材料が変わり、どの森でも作れることを `web/craft-check.mjs` で検査する（Mac の Chrome で自動の操作だけ、人の指と iPhone では未確認）。

2026-12-31：[ワイルドクッキングの火起こし](plans/wild-cooking-meat-volume-progress.md#森で一から火を起こす2026-12-31)。通常ステージの既設の焚き火・網・竿を撤去。広場に枯れ枝を運んでこすり、火を起こす。吊るし焼きには自分で集めた長い枝を3本使う。

2026-12-22：[iOS 対応の段 1〜6-5](plans/engine-ios-port-progress.md)。Mac の窓で C# の場面を NativeAOT で表示し、iPhone の画面に C# の場面を MoltenVK で表示して負荷を計測。指の操作・音・保存・中断と復帰を足し、C# のゲーム 1 本を iPhone で実行し、10 分の動作で 60 fps とメモリを確認。iPhone 用 SDK の生成（`eng/ios/build-sdk.sh`）、ライセンス画面、プライバシーの申告を追加し、Mac とシミュレーターで確認。three.js のゲームは JavaScriptCore で動くアプリにまとめ、小さな見本を iPhone で 10 分 60 fps で確認。魚群ゲームの写しも iPhone で動いたが、340 匹は GPU の軽量化後に 10 分 60 fps、2 万匹は止まったカメラで短時間なら 60 fps、群れが密集すると約 18 fps。340 匹で泳ぎ続けても 10 分ほぼ 60 fps。大量の物の描き分け（`InstancedLod`）と解像度の自動調整をエンジンに追加（6-6 の途中）。描画の途中の転送を前へ回して描画を 1 回にまとめ、340 匹・720 行で 10 分遅れなし。メモリを削減し、iPhone の 340 匹で約 1.80 → 1.36 GB、60 fps のまま。ASTC の画像に対応し、小さい C# のゲームの作業用メモリも削減（Mac だけで確認）。[TestFlight へ送る仕組み](plans/engine-ios-testflight.md)を追加し、魚群ゲームの公開版 `sim-62` を送信（iPhone で遊べることを確認、速さとメモリは未計測）。続けてゲームの main も送信（iPhone では未確認）。続きは[引き継ぎメモ](plans/engine-ios-handoff-2026-12-23.md)。Windows での再確認と残作業は専用報告を参照。

2026-12-20：[SoftStep の凸多面体と箱のすり抜け修正](plans/physics-softstep-convex-box-fix-progress.md)。箱の辺の表の誤りを修正。確認と未確認は専用報告を参照。

2026-12-19：[macOS 対応](plans/engine-mac-port-progress.md)。three.js のゲームを Mac の窓で実行（入力・画像・文字）。JS ホストの毎コマのメモリ漏れも修正。Windows での再確認と残作業は専用報告を参照。

2026-12-02：[主ビューの受影と深度先行描画](plans/engine-main-view-cost-2-progress.md)。名前付き材質の受影の版と、切り抜きに対応する深度先行描画を追加。

2026-12-02：[フレーム準備の再利用](plans/engine-frame-prep-cache-progress.md)。GPU1 の区間診断と、選別・材質解決・影の詰め直しの再利用を追加。計測と検証は専用報告を参照。

2026-12-02：[静的メッシュのデバイスローカル配置](plans/engine-device-local-geometry-progress.md)。通常の頂点・index・接線を VRAM に置き、影と共有する。測定と互換性の記録は専用報告を参照。

2026-12-02：[Forward 影の draw 結合と頂点配置](plans/engine-shadow-draw-merge-progress.md)。段別 Vulkan 統計と Coverage の結合、影専用のデバイスローカル配置を追加。計測・回帰・候補 SDK は専用報告を参照。
2026-12-02：[切り抜き材質の影用深度版](plans/engine-shadow-depth-variant-progress.md)。Windows Forward の coverage Cook と骨組みの光源投影 mip を追加。計測・互換性・候補 SDK は専用報告を参照。
2026-12-02：[値を更新する場面の TAA 履歴](plans/engine-taa-history-progress.md)。主ビューの履歴と作者の History のリセット条件を分け、渓流の比較と検証を記録。

2026-12-02：[骨組みの草・probe・空と雲](plans/engine-skeleton-connect-progress.md)。地形の shader 入力と GPU 粒子を含む作例、接続条件、検証記録への入口。

2026-12-01：[カスケード影の GPU 費用 B1](plans/engine-shadow-gpu-cost-progress.md)。影の材質・メッシュ別の GPU 区間と、連続する同一材質の bind 省略を追加。切り分け、撮影、回帰は専用報告を参照。

2026-12-01：[主ビューの TAA と追加ビュー、GLSL の受光](plans/engine-taa-views-shadow-progress.md)。反射・cube・出力ビューと主レイヤーを TAA に接続し、半透明と Color pass で影の可視率を読めるようにした。

2026-12-01：[インスタンスを描く GPU 費用 G1](plans/engine-gpu-instance-cost-progress.md)。主カメラのレイヤー選択と提出三角形数の診断を追加。実測と検証は専用報告を参照。

2026-12-01：[静的インスタンス S1](plans/engine-static-instances-progress.md)。不変の集合を再宣言し、主ビューと追加ビューで詰めた行を再利用する。計測と検証は専用報告を参照。

2026-11-30：[GLSL の制御フローと後処理画像](plans/engine-threejs-post-water-2-progress.md)。分岐と早期終了を GPU に残し、骨組みで画像を保存・復元して読む。確認と計測は専用報告を参照。

2026-11-30：[材質単位のカスケード影 PCF](artifacts/material-shadow/m1/report.md)。Windows Forward で材質とビューの指定のうち小さい半径を使う。検証と計測は専用報告へ。

2026-11-30：[主 HDR 色の RGBA16F](artifacts/hdr-half-color/h1/report.md)。Windows Vulkan Forward の主色と MSAA 色を選択できる。検証と実測は専用報告を参照。

2026-11-28：[B-2 のフレーム費用 第4回](plans/engine-b2-frame-cost-progress.md#第4回)。GPU1 Forwardで検証済みの場面を再利用し、描画入力のコピーと追加ビュー・材質の変更時の再検査を削減。計測と公開は専用報告へ。

2026-11-28：[骨組みの材質プログラムと切り抜き影](plans/engine-skeleton-material-capacity-progress.md)。PostModule の入力予算、インスタンス属性を使った影、開発セッションの拒否診断、Windows NativeAOT の工具検出を接続。

2026-11-28：[エンジン固定 GPU 費用 P2・S4b](plans/engine-fixed-gpu-cost-progress.md#s4b)。Vulkan の主ビューを描画別に計測し、対応する tone＋FXAA と抽出＋Bloom を既定で融合。実測・互換性・公開は専用報告を参照。

2026-11-28：[GLSL 関数化と骨組み S2・S3](plans/engine-shader-real-functions-progress.md)。GLSL の数値 uniform を関数引数として渡し、SDK の骨組み用材質・post 雛形の設定を更新。計測と公開は専用報告を参照。

2026-11-27：[骨組みの技法検索 C1](artifacts/technique-combo/c1/report.md)。目的別の入口、診断コード、自由文検索と SDK の採点を追加。撮影と公開は専用報告を参照。

2026-11-27：[骨組みの場面保持 W2](plans/engine-skeleton-retained-scene-progress.md)。静的メッシュの私有スナップショットを再宣言する入口を追加。計測・検証・SDK 公開は専用報告を参照。

2026-11-27：[G10b の glTF モーフ](plans/engine-threejs-morph-progress.md)。名前付きウェイト、ミキサー、共有 Vulkan 頂点変形。確認と SDK 公開は専用報告を参照。
2026-11-27：[G10a-4 の実行時テクスチャ](plans/engine-threejs-physical-extras-4-progress.md)。Windows Forward の RGBA8 全体・矩形転送と Media Foundation 動画。比較、検証、SDK 公開は専用報告を参照。

2026-11-26：[Three.js G9 再開 1](plans/engine-threejs-common-gaps-progress.md#再開-1)。材質単位の霧と七つの材質、PCF の画質改善、平行光 PCF・spot cookie。比較と検証は専用報告を参照。

2026-11-26：[既知の失敗 6 件](artifacts/known-failures/report.md)。色出力・Gravity Gate・開発テクスチャの期待値、歩行ランチャー、Deferred CLI と GPU 検査、glTF 作例の診断照合を修正。検証・統合・公開の結果は専用報告を参照。

2026-11-26：[Three.js G5 の GLSL 対応範囲](plans/engine-threejs-glsl-range-progress.md)。区切り1の型付き整数・ビット演算、組み込み、プリプロセッサと関数引数を追加。比較画像、検証・統合・SDK 公開は専用報告を参照。

2026-11-25：[Three.js G7 のビューと環境光](plans/engine-threejs-render-views-progress.md)。Windows HDR Forward の追加カメラ、平面鏡、GPU cube と環境光、画面分割と小窓。検証・統合・SDK 公開は専用報告を参照。

2026-11-24：[game-skeleton の素材差し替え](plans/engine-dev-asset-reload-progress.md)。Windows 開発 session の asset tier と環境光・照明付き GLSL・標準 PBR の接続を追加。検証と公開は専用報告を参照。

2026-11-24：[照明付き GLSL 材質と切り抜き影](plans/engine-threejs-lit-glsl-progress.md)。Windows HDR Forward の標準照明と GLSL の色・影の切り抜きを接続。検証と公開は専用報告を参照。

2026-11-23：[GLSL ノイズ集の GPU 性能](plans/engine-glsl-notile-perf-progress.md)。SDK ノイズ関数の Vulkan ドライバー側インライン化を許可し、B-9 の textureNoTile の forward-pass を約 23 ms 短縮。検証と公開は専用報告を参照。

2026-11-23：[GLSL ノイズ集と材質の明示微分](plans/engine-glsl-noise-library-progress.md)。材質フラグメントの画面微分と、固定 GLSL ノイズ集を追加。互換性・画質・統合と公開は専用報告を参照。

2026-11-22：[GLSL の RGBA16F と mip](plans/engine-glsl-half-mip-progress.md)。数値テクスチャの明示 LOD と材質フラグメントの暗黙 LOD を追加。検証・統合・公開は専用報告を参照。

2026-11-22：[SDK 骨組みの既定 FXAA](plans/engine-default-aa-progress.md)。Windows の通常 Forward と作者 GLSL に `fxaa-v1` を接続し、opt-out と DisplaySrgb の最終パス契約を追加。検証・統合・公開の結果は専用報告を参照。

2026-11-18：[GLSL 半透明材質の段 c](plans/engine-glsl-translucent-c-progress.md)。両ランタイムの公式 GPU 回帰と GLSL プローブ、既存画像・生成物、B-2／B-4 と候補 SDK を確認。統合・公開と製品画像は専用報告を参照。

2026-11-18：[GLSL 頂点・段 c](plans/engine-glsl-vertex-c-progress.md)。公式両 Runtime GPU 回帰、既存生成物と画像、B-2 Cook／B-4 画像、候補 SDK を確認。統合・公開と製品画像は専用報告を参照。

2026-11-18：[GLSL 関数化](plans/engine-glsl-functions-progress.md#段-d2026-11-18)。段 b・c は受入済み、公式回帰・画像・B-2・候補 SDK を確認。統合・公開結果は専用報告を参照。

2026-11-17：[大きな GLSL 第6回](plans/engine-glsl-large-progress.md#第6回rendershaderbuilder-の最終出力検査作業中)。RenderShaderBuilder の選択と範囲拒否を追加、主要 GPU・既定互換は確認。出力先の明確化後、候補 SDK の完全検証と旧 reader 拒否を確認。正式回帰と代表画像も成功。統合・公開は進行中。

2026-11-16：[GPU2 の frame 間隔調査](plans/engine-gpu2-even-pacing-progress.md)。Live の方式伝達・NativeAOT 版取得を修正。既存上限2では固まりが再発し、根本修正は未達、GPU1／FIFO／off を維持。

2026-11-16：[水際作例の見た目修正 第２回](plans/engine-shoreline-fix2-progress.md)。視点 9 の白帯を切り分けて作例を調整。網の反復・硬さと水際のぼけは残り、画質は未受理。確認・統合・公開結果は専用報告を参照。

2026-11-16：[Color 出力契約](plans/engine-color-output-contract-progress.md)。SceneLinear 既定を維持し DisplaySrgb と tone なしを追加。旧画像一致、白の指定 187 に対し旧新とも実測 188。確認と統合・公開の結果は専用報告を参照。

2026-11-15：[.NET 10.0.14 更新](plans/engine-dotnet-10.0.14-progress.md)。隔離 SDK・新規ゲーム2本の実 GPU と foundation を確認。統合・公開結果は専用報告を参照。

2026-11-15：[開発 session 修正](plans/engine-dev-session-fixes-progress.md)。予約フォルダ通知、Shader 同時交換、候補 crash 診断と文書を修正し、実 GPU・cold-restart・製品を代表確認。統合・公開結果は専用報告、作者 Shader の製品 Cook と長期性能は未対応・未受理。

2026-11-14：[開発用 Shader Reload 区切り3](plans/engine-dev-shader-reload-progress.md#2026-11-14-区切り3)。限定された資源寸法変更の私有検査・一括交換とHistory reset、非有限native定数の診断、実窓計測・画像・20交換を確認。一般のnative式と対象外の資源形状は継続、正式受入・統合・公開なし。

2026-11-11：[見た目の部品 区切り1d](plans/engine-visual-parts-stage1d-progress.md)。10秒後の泡History黒化と水平線の暗点を切り分け、公開沿岸部品を調整。近遠画質は未受理。

2026-11-11：[SDK試行時間 区切り2c](plans/engine-sdk-iteration-speed-progress.md)。ゲーム所有Shader cacheを接続、logic変更の全hitとShader変更の各1 miss・出力一致を確認。WebGPU cache総量の自動退役は未実装。次区切りは追加指示後。

2026-11-11：[profile のトーンマップと露出](plans/engine-standard-parts-profile-tonemap-progress.md)。明示方式・露出の保存／再CompileとBコピーを確認、既定画像維持。B画質未受理、統合・公開なし。

2026-11-11：[トーンマップ選択](plans/engine-standard-parts-tonemap-progress.md)。直接作者PlanのReinhard／ACES、保存・色式・既定画像とGPUを確認。profile最終段は未接続、統合・公開なし。

2026-11-10：[Shader式の入口](plans/shader-expression-compiler-progress.md)。型付きGraphへの式変換、SDK発見性、CoreCLR／NativeAOT各80条件、B水面と全体Cook、GPU出力一致・旧版保持・回収を確認。統合・公開なし。

2026-11-01：[水面作者 Shader の場面予算](plans/water-authoring-device-budget-progress.md)。水面・海の便利 API を DeviceBudget に接続し、旧 preset と固定 recipe の時間更新を保持。統合・公開結果は専用報告を参照。

2026-10-31：[Composition Inspect予算化](plans/composition-inspect-budget-progress.md)を実装・主要確認。旧preset互換と大規模Live候補拒否を確認、統合・公開結果は専用報告を参照。

2026-10-27：[エンジン上限 第2段階b](plans/engine-limits-phase2b-progress.md)。Materialの明示予算ABIと代表GPU・保存を確認。統合・公開結果は専用報告を参照。

2026-10-26：[エンジン上限 第2段階a](plans/engine-limits-phase2a-progress.md#再開4の最終確認)。DeviceBudgetでMesh／Scene／Instance／Motion／Texture／UIを容量予算と実deviceへ接続。Scene10／library7、Catalog v92、旧preset・既定・旧保存形式を保持。工具／NuGet cache復旧後、CoreCLR／NativeAOT各46条件、A・B各79、C保存119／本体46、D API83／Live12＋復元4条件成功。代表3PNG同byte・15 ownerのnative確保ピーク／生成数一致。統合・push・SDK公開の結果は共通rootの `artifacts/engine-limits-phase2a-last-message.md` を参照。共有engine worktreeへ書込みなし。Material ABI／大容量Reload／WebGPU・自然環境増量・画質／全frame60FPSは対象外。

2026-10-26：[lock分離とSDK公開](plans/engine-infra-lock-publish-progress.md)。通常Source／Liveのlock不整合とdetached公開を修正。PhysicsのGameplay追加意図を履歴・仕様で確認し、DLL名完全一致と固定lock許可リストを修正、bundle33条件成功。統合・SDK公開の最終結果は共通rootの `artifacts/engine-infra-lock-publish-last-message.md` を参照。共有engine worktreeへ書込みなし。

2026-10-26：[第1段階D GPU選択修正](plans/engine-limits-phase1d-progress.md#2026-10-26gpu選択の番号依存を修正)。実ドライバー選択・UUID重複排除を追加。今回の確認・公開結果は専用報告を参照。

2026-10-26：[エンジン上限 第1段階D](plans/engine-limits-phase1d-progress.md)を実装。LiveのModule明示予算・背景Reload・I診断、ConsoleのDPV7／TPB3・予算継承・保存復元、Catalog v91／Color Plan36、公開取得APIとSourceなしSDK例を接続。旧preset・const・既定・親予算は維持し、WebGPUの新方式は明示拒否。
Catalog／API83条件・全体31,603byte、Live12＋別process復元4条件、Console新DPV7／TPB3各10・旧DPV1 7条件、NativeAOT Console＋CoreCLR runnerのTPB3 10条件、A・B75／C41条件と全回収を確認。Sourceなし・新規cacheのSDK例はCoreCLR／NativeAOT各141資源／139Pass・画像hash一致・全回収。brk1は32入力の予算宣言1行だけ変更し4Present・29作者Pass／5History・全回収。画質・時間品質・全frame60FPSは未受理。
作業はcodex/engine-limits-phase1d／artifacts/worktrees/engine-limits。ユーザー指定によりこのbranchへのcommitのみ。engineへのmerge、push、SDK公開なし。通常locked Buildの基点依存不整合、長期メモリ逼迫、他Target等は専用進捗へ保持する。

2026-10-26：[エンジン上限 第1段階C](plans/engine-limits-phase1c-progress.md)を実装。Shader製品の明示入力予算、DPV7／TPB3、保存／展開／byte-plane一時量、Cook／driver cacheの予算と退役を接続。旧preset・既定・旧writer・親checkpoint／wireの上限は維持。
CoreCLR／NativeAOTの各46＋保存代表200＋A・B75条件、各38 teardownのlive／allocation0を確認。Source1,256,118byte、合成SPIR-V1,200,000byte、25Shader／展開21,949,373byteの保存・別process復元・実GPU、拒否時の旧owner／History保持。旧DPV1〜6／TPB1・2／SPB・SPVの25fileは新旧DLLの結果とhash一致、新形式は旧readerでsizeまたはmagic／version拒否。
roller v3の最大Shader相当を専用コピーでDeviceBudget Cookし1,037,404byte。画質・時間品質・60FPSは未受理。Catalog／Console・Liveの親encoding／SDK・Web公開統合、IR2MiB・Material実ABI等の残る包絡はD以後へ継続。
作業はcodex/engine-limits-phase1c／artifacts/worktrees/engine-limits。今回のユーザー指定によりこのbranchへのcommitのみ。engineへのmerge、push、SDK公開なし。

2026-10-26：[エンジン上限 第1段階A・B](plans/engine-limits-phase1ab-progress.md)を実装。実device能力・heap budget、明示DeviceBudgetと旧owner重複を含む確保検査、Graph／作者／Shaderの件数枠から入力・メモリ予算への切替を追加。旧preset・既定・旧schema／binary入口は維持。
CoreCLR／NativeAOT各75条件・両GPUの353資源／180Pass、Native33／nodes4097／資源9、33Buffer／7History、再利用index0／32／64、候補拒否と旧History保持・各8全回収を確認。旧2例47／88条件・PNG3枚／Graph／native量は基点1292d4cと一致。
海brk1相当は専用コピーのpreset宣言だけを変更し4Present、29作者Pass／5History、producer952／952・consumer25／25・全回収。画質・時間品質・60FPSは未受理。Shader／保存／cacheとLive／Catalog／SDK反映はC・Dへ継続。
作業はcodex/engine-limits-phase1ab／artifacts/worktrees/engine-limits。ユーザーの今回指定によりこのbranchへのcommitのみ。engineへのmerge、push、SDK公開なし。
Unityのプロフェッショナル
エンジニアであり、プランナーであり、デザイナーである。
レベルデザイン、UIデザイン、プログラミングの領域に精通している。

2026-12-02：[主ビューと平面反射の描画費用](plans/engine-main-view-cost-progress.md)。不透明描画の Vulkan 統計と切り分け、カラーのカスケード影 PCF 半径上限を追加。

## エンジンスキル

配置と一覧は[エンジンスキル索引](.agents/skills/README.md)、通常Buildは[buildスキル](.agents/skills/llmgameengine-build/SKILL.md)を参照する。

- 物理Controllerの試遊・通常テスト・詳細調査のログ切替: [llmgameengine-physics-logging](.agents/skills/llmgameengine-physics-logging/SKILL.md)。Console／Lab／SDK9のログ運用に適用する。
- Nsight Graphicsの接続・GPU負荷計測・結果照合: [llmgameengine-gpu-profiling](.agents/skills/llmgameengine-gpu-profiling/SKILL.md)。接続確認、Shader分析、同条件の速度比較を目的に応じて選ぶ。
- 「TestFlightでビルドして」「TestFlightに上げて」と頼まれた時の、iPhone用のビルド・検査・送信: [llmgameengine-testflight](.agents/skills/llmgameengine-testflight/SKILL.md)。送信はユーザーがそのゲームについて頼んだ時だけ行う。
- スキルの配置先と実装checkoutは別に確認する。別作業中のbranchを切り替えず、対応する既存worktreeを再利用する。スキル文書は全手順の実行許可を意味しない。

## 計画書の参照

入口は[計画索引](plans/README.md)、[長期計画](plans/CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)、[描画制作](plans/llm-rendering-authoring-roadmap.md)、[自然環境](plans/nature-world-expression-roadmap.md)。関連する節を読む。計画・CLI例は全工程の実行許可や実装の証拠ではない。実行範囲と最新の明示指示を優先する。

2026-11-01：[History appearance 初期化](plans/engine-history-appearance-scope-progress.md)。既定契約を維持し、History単位の明示保持と原因診断を追加。確認・統合・公開結果は専用報告を参照。

## 現在地

- [保持型 Scene 区切り2](plans/engine-retained-scene-2-progress.md)。骨組みの登録と更新の入口、変更行の範囲更新、検証済み Scene の再利用を接続。

- [GPU1 のフレーム間隔 第3回](plans/engine-cpu-gpu-overlap-3-progress.md)。空きスロットで標準の出力パックを先行記録し、Immediate の表示呼び出しを次の描画提出と重ねる。計測、照合、候補 SDK の結果は専用報告を参照。

- B-2 のフレーム費用は[専用進捗](plans/engine-b2-frame-cost-progress.md#第8回)に記録。GPU1 Immediate で追加ビューのCPU検査と可視判定を前フレームのフェンス待ち前に実行する。製品と開発セッションの計測、公開と残作業は第8回の報告を参照。

- Three.js G8：Forward SSAO を線形視深度差で判定し、接地と平面の検査を追加。比較画像・検証・SDK反映は[修正報告](artifacts/ssao-fix/report.md)、ほかの後処理は[G8報告](artifacts/threejs-postfx/report.md)を参照。

- 描画 API：[G9 進捗](plans/engine-threejs-common-gaps-progress.md)。明示の Vulkan スキニングと前姿勢、複数 emitter の明示予算・加算合成を追加。実測、互換性照合、公開の結果は[残りの作業報告](artifacts/threejs-common-gaps-rest/report.md)を参照。 [渓流 C2](plans/engine-skeleton-technique-combo-progress.md)は、半透明水面の平面反射と渓流の骨組み作例を追加。 [GLSL の予算 S4](artifacts/shader-budget/s4/report.md)は、大規模な透過 GLSL の PerNode コンパイルを修正。確認、公開と残りは専用報告を参照。

- GLSL レンダリング資源の段 c は、両ランタイムで公式 GPU 回帰と段 2a・2b・2c のプローブ、3 作例の画像を確認。[進捗](plans/engine-glsl-render-target-c-progress.md)と共通 root の作業報告を参照。
- GLSL入口：型付きGraph変換、GPU数値・5例の1080p画像、標準Post入力、候補SDKの同一PID更新・NativeAOT配布と指定検査を確認。統合・公開は進行中。[進捗](plans/engine-glsl-entry-progress.md)。
- Build／SDK：[骨組みの修正と撮影 W3](plans/engine-skeleton-fix-loop-progress.md)。開発セッションと製品の一括撮影、CoreCLR 増分ビルド、計測と公開は専用報告を参照。大きな GLSL に最終出力のみを検査する明示選択を追加。B-2 の1080p user-post は平均8.618／p95 9.251 ms、既定の生成・IR・代表保存物と両 Runtime の拒否・保持を確認。画像は旧版と882画素差、画質・長期速度は未受理。統合・公開結果は[進捗](plans/engine-glsl-large-progress.md)と専用報告を参照。作者 Shader のGPU2未対応、固定 .NET audit 失敗を保持。[従来進捗](plans/engine-author-shader-release-progress.md)／[履歴](plans/history/build-sdk.md)。

- 開発 Reload：区切り1は主要経路を受入。[段3短縮](plans/engine-dev-hot-reload-progress.md#2026-11-14区切り3の追加確認と残課題)は並行準備・入力移送、表示設定、限定 host logic・managed package と NativeAOT lock を代表確認。停止0.269〜0.310秒、全体12.744〜13.274秒で時間目標と host 残部は未達。



- 最終目標：自然環境で鹿肉をバーベキューするゲーム。[評価計画](plans/llm-3d-minigame-evaluation-plan.md)。
- 当面の目標：改善v2のr4は10/10、v3のr5は9/10。既存記録で平均token+21.8%・時間+2.7%、検索の署名空行・m2正式30秒timeout・m5追加入力検査の負担を特定。r5途中のSDK差と少数試行で因果効果は未確定、新LLM runなし。[第4回分析](artifacts/llm-minigame-eval/round4/report.md)。

- 描画：[動く太陽・統合 S4](plans/engine-moving-sun-progress.md#統合-s4)でDeferred・雲の地面影・3 cascadeの一括更新と作例の自己遮蔽低減を確認。対応範囲・公開結果・未受理は専用報告参照。水面signal／colour／reflectionを個別Full／Halfで構築・再構成し、colour Halfのα丸め超過を修正。[進捗](plans/water-surface-low-resolution-progress.md)／[履歴](plans/history/rendering.md)。細い泡の品質、SSGI境界・少数ray品質、60FPSは継続。 [見た目部品1d](plans/engine-visual-parts-stage1d-progress.md)は第2回統合 R3、反映・公開結果は専用報告参照。画質・弱いコースティクスとWebGPU沿岸作例は継続。 [GPU2・Mailbox](plans/engine-gpu2-mailbox-progress.md)は条件未達で既定をGPU1／FIFO・上限offに維持。 名前付き材質・post 深度の段 d は回帰照合済み。候補 SDK は既存の容量検査で停止し、統合・公開は保留（[段 d 報告](artifacts/engine-glsl-skeleton-materials/report.md#段-d)）。 Three.js G1 の HDR・場面環境光・背景・GLSL cube と粗い金属の多重散乱は[進捗](plans/engine-threejs-environment-progress.md#粗い金属の環境光)を参照。 [Three.js G5 再開3](plans/engine-threejs-glsl-range-progress.md)は型付きループ・集約、2〜4出力・配列/3Dデータ・不透明材質の深度・A5を実装。実機確認、既存出力の照合、統合・公開の記録は専用報告を参照。 [Three.js G10a-3](plans/engine-threejs-physical-extras-3-progress.md)は異方性、薄膜干渉、クリアコート・鏡面反射マップと lit GLSL の物理出力。比較・回帰・SDK 公開は専用報告参照。 [Three.js G10c](plans/engine-threejs-rectarea-text-progress.md)は矩形光の LTC と DirectWrite の押し出し文字。比較・検証・公開の結果は専用報告を参照。 [本格比較前の夜景 SSR](plans/engine-precompare-fixes-progress.md)は半球光と環境背景の併用に対応。撮影・検証・公開は専用報告を参照。 [Forward SSR の品質改善](plans/engine-ssr-quality-progress.md)は既定の夜景の濡れた路面で縞・段差・欠けを改善。比較画像、GPU 時間、回帰と公開は専用報告を参照。 [骨組みの太陽と影 W1](plans/engine-skeleton-scene-light-progress.md)では名前付き lit GLSL の場面光と局所影、PCF 正射影ヘルパーと空の影の警告を追加。 [GLSL の材質予算 S1](artifacts/shader-budget/s1/report.md)は名前付き材質の FinalOutput を明示選択可能。計測・互換性・公開は専用報告を参照。 [骨組みの太陽影 C3](plans/engine-skeleton-cascade-progress.md)は主カメラのカスケード影、post の太陽影参照、追加ビューの変換のみのインスタンスを追加。検証・公開は専用報告を参照。 [B-2 フレーム費用 第6回](plans/engine-b2-frame-cost-progress.md#第6回)で描画後の固定待機を省き、GPU1 Immediateの提示フェンスを次フレームの再利用時に確認。フレーム内訳と統合・公開結果は専用報告を参照。
- 海：水際作例の網目・濡れ・縞を４回調整。[進捗](plans/engine-shoreline-fix-progress.md)／[履歴](plans/history/ocean.md)。視点 9 の長い白線、硬い網、ぼけ・弱い乾湿差は残り、画質は未受理。
- ワイルドクッキング：[つながりを持つ体積の肉](plans/wild-cooking-meat-volume-progress.md)。切り口と柔らかい運動を Mac で確認。中央値は切っている最中の 8 回目まで 60 fps、コマ落ちが残る。鉄板での焼き（熱・色・硬さ・縮み）と煙・音・肉汁・脂のはねを追加し、実写とモンハンの映像に合わせて見た目を修正。膜 1 枚を切ってはがす試作と、毛皮を刃ではぐ試作を追加。焼いた肉をかじって食べる動作と、焼き加減の判定・音・言葉を追加。焚き火の網で焼き、垂れた肉汁で炎と煙が上がる場面と、弓ぎりで火を起こす操作を追加（速さは未計測）。骨と 6 つの筋肉を持つ鹿の後ろ脚を追加し、毛皮をはぎ、骨から肉を外して焼いて食べるまでをつないだ（速さは未計測）。筋肉を手で引いて丸ごと外せるようにした。煙の描画を軽くし、火起こしから「今夜の一皿」までを案内付きで通して遊べる `night` を追加（人の手での通しは未確認）。木の串で焼く形と焼き加減の目盛りを追加。木の棒を自分で刺して火のそばに立てる形を標準にし、木皿への盛り付け（切る・並べる・塩）を追加。棒を 2 本にし、焼き分けて同じ皿に盛れるようにした（火の前と皿は p95 17 ms 以下、切っている最中は、切る所だけの測定で p95 28.4／19.8 → 16.8 ms、通しでは未確認）。実際の窓での自動の通しは、全場面で中央値 16.7 ms・p95 17.3 ms 以下（かじる瞬間などに 20 ms 超えが残る）。棒を火のまわりの好きな所に立てて動かせるようにし、iPhone で一晩を通した（1280×720 で中央値 17〜28 ms、熱は Serious まで。人の指での操作は未確認）。手順・指示・採点のない自由な場面 `camp` を追加し、網・棒・炭のどれでも焼けるようにした（iPhone での速さと指での操作は未確認）。きのこ・野草・鍋、押さえている間かかる塩、「できあがり」での仕上げを追加（Mac だけで確認、速さは未計測）。焼いた肉の汁が皿に溜まるようにし、鍋を煤けた鋼に作り直し、火の上の物に焼き加減と残り時間の札を付けた（速さは未計測）。置いた野菜を見えている所ならどこでもつかみ直せるようにし、鍋の水を描き直した（Mac だけで検査、速さは未計測）。置いた物をつかみやすくし、ランタンの光を足して水・野菜の色ときのこの形を直し、最後を「お客に出す」形にした（iPhone での見え方と速さは未確認）。最初にステージ選択画面を出し、本ステージと試作 6 つを選べるようにした。iPhone に古いシェーダーが入り続けていたのを直した（iPhone では未確認）。外部レビューで見つかった不具合 7 件（始めてすぐ包丁を取ると止まる、など）を直した。皿をお客の席へ運んで出す形にし、皿の上でも切れるようにした。お客のレビュー（文章と星）を追加し、キャンプを地図のようになぞって動かす形にした（Mac で検査、人の指では未確認）。味付けに味噌と山椒を足した（Mac で検査、速さは未計測）。焼いている最中でも鍋を火にかけられるようにし、操作の総当たりで見つけた「何も起きない」組み合わせを 283 から 3 に減らした（Mac で検査、人の指では未確認）。調理場を広げ、木箱・石のかまど・音楽と、ブラウザ版（WebGL 2）を追加。毛皮付きの鹿のリブロースを、はぐ・骨の間で切る・焼く試作を作り、毛皮と肉の見た目を Astra 6.3 で磨いた（Mac と Chrome で検査、はぐ・切る間の中央値 16.7 ms。人の指と iPhone では未確認、近景の画質は制作中）。鹿 1 頭から切り出して焼き、皿に盛るステージ「鹿をさばく」を追加（Mac と Chrome で自動の通しを確認、人の指と iPhone では未確認）。胴の片側 34 cm を好きな線で切り、はぎ、切り取れる試しと、胴から後ろ脚へまたいで切れる 55 cm の試しを追加（同じく自動の確認だけ）。後ろ脚を関節で外し、岩で切り分ける試しを追加。使用メモリーを 55 cm の版で約 2 GB から約 1.1〜1.2 GB へ減らした（絵は同じ。目安の 1.0 GB は未達、自動の確認だけ）。Mac 版の標準を 1472×828 で描いて FSR1 で拡大する形に変え、最大約 1.13〜1.18 GB にした。脚を引く時と切る時のコマ落ちを直し、20 ms 超えを 1410 コマ中 136〜245 から 56〜68 に減らした（最大メモリーは約 1.18〜1.24 GB、切っている最中の遅れは残る、エンジンの直しは手元の SDK だけ）。遊ぶ人に出すのは鹿の解体だけにし、起動するとすぐ始まる（前のステージは作る人用の `menu` に残した）。切り方を、なぞって線を残し、確かめてからボタンで切る形に変えた（Mac と Chrome で自動の確認だけ、人の指では未確認）。皮をはいでから切る通しを確かめ、あばらを骨ごと外し、岩で 1 本ずつに分けられるようにした（同じく自動の確認だけ）。皮を全部はいでから肉を切る 2 段の流れにし、切る前に取れる部位と重さを示し、脚を外した跡を肉と関節の形に直した（Mac と Chrome で自動の確認だけ、人の指では未確認、近景の画質は制作中）。皮の縁をつかみやすくし、腹を縦か後ろ脚を横に切ると皮が大きくきれいにめくれるようにした。残りが 3 割以下になれば細切れは落ちて肉へ進む。切れた肉は縁が光り、軽く引くだけで取り出せるようにした。腹側と背中側へ回れるようにし、岩の包丁を持って切り分けられるようにした（同じく自動の確認だけ）。岩を鹿 1 頭が乗る広さにし、岩の上で後ろ脚を骨ごと断てるようにした（同じく自動の確認だけ）。皮はどこを切っても 1 回の引きで一気にめくれ、肉はざっとした線から部位を推し量って切れるようにした（同じく自動の確認だけ）。自由な移動とズームを戻し、鹿を一周でき、切った肉が落ちて押し合い、皮に脂肪の厚みを付けた（同じく自動の確認だけ）。肉を押してボタンで網や皿へ運べるようにし、厚い肉も数分で中まで焼けるようにした（同じく自動の確認だけ）。頭・首・肩まで皮をはいで肉を切れるようにし、皮は引けば自動でむけ、皿の完成はボタンで選ぶ形にした（同じく自動の確認だけ、使用メモリーは増えた）。焼く時の札を戻し、足先の皮もひづめまで脱がせられるようにし、もも・お尻・肩ロース・胸の部位を足した（同じく自動の確認だけ、後ろ脚を焼く間のカクつきは残る）。使用メモリーを、ブラウザ版で 784 → 544 MB、Mac で約 1.35 → 約 1.15 GB に減らし、ブラウザ版が始まるまでを約 14 → 8 秒にした（同じく自動の確認だけ）。のこぎりを足し、吊るした鹿のまま脚・あばら・背骨・頭・胴を骨ごと切れ、最後の脚を切れば岩へ落ちるようにした（同じく自動の確認だけ）。のこぎりなら皮をはがなくても切れ、皮が付いたまま外れるようにした（同じく自動の確認だけ）。大きな肉と鹿の丸焼き用に、縄で縛って回せる竿の焼き台を足し、「配信を終了」を外して終わりは皿の「これで完成」だけにした（同じく自動の確認だけ）。頭や丸焼きなど何でも皿にのせられ、どこからでも「鹿を切る」で鹿へ戻れるようにし、視点の移動を約 0.4 秒に速めた（同じく自動の確認だけ）。竿の肉を「回し続ける」ボタン、完成時の星の評価、写真の撮影・アルバム・共有、皿の上で肉を細かく動かす・回す・吸い付かせる・くっつける操作を足した（同じく自動の確認だけ、共有の送信は未確認）。鹿と夜の森の見た目を描き直し、鹿の丸焼きや大きな肉を大きな木の長皿に盛って見せる完成場面を作った（同じく自動の確認だけ、近景の画質は制作中）。生肉の皿では焼くボタンを先に出し、切れる範囲を切る前に見せ、スマホのボタンと文字を大きくし、焼き始めに肉へ寄り、焼く間の早送り（丸焼き約 7 分 → 約 50 秒）を足した（同じく自動の確認だけ）。ボタンと押せる場所を 1 つの一覧にまとめて誤爆を減らし、焼き時間の札を肉の真上に出し、網に並べた肉を選び分けられるようにした（同じく自動の確認だけ）。
- 自然：N2樹木品質v2まで。[進捗](plans/nature-tree-quality-progress.md)／[履歴](plans/history/nature.md)。形状・時間品質、写実品質と全frame60FPSは継続・未受理。
- VFX：参照画像へ向けた夜の焚き火。[進捗](plans/vfx-campfire-reference-progress.md)／[履歴](plans/history/vfx.md)。限定受入・未対応を維持。
- 物理：[J11b 角速度の制限](plans/physics-angular-clamp-j11b-progress.md)／[履歴](plans/history/physics.md)。作者の超過入力は拒否し、内部の解は16 rad/s以内に制限。既定の積み箱は接触残差で停止。水平四点解は明示選択、64 Hz未達。
- Gameplay／Web：G7 LOD crossfadeと追加入力確認まで。[進捗](plans/instant-game-lod-crossfade-progress.md)／[履歴](plans/history/gameplay-instant-game.md)。全49カテゴリの完成とは区別。
- Thread／Live：[session の冷間起動・撮影視点](plans/engine-dev-session-progress.md#比較検査の準備sdk-方針と撮影視点)を隔離 SDK で代表確認。公開と比較準備は専用報告参照。[開発用Shader Reload 区切り1途中](plans/engine-dev-shader-reload-progress.md)。CoreCLR workerと準備probeを試作、単一postの常駐reflectionをpackage検査、常駐統合・実表示・Material交換・SDK確認は未完了。[第3回統合 S6](plans/engine-round3-integration-progress.md#区切り-s6)でframe費用削減と保守的証明・fallbackを統合。静止400系の欠測と計測前失敗1件、Bの対象数差で全条件の表示取りこぼしは未確認、copy fence原因・全frame 60 FPS・画質も未受理。確認・公開の結果は専用報告を参照。 `WithCamera` と GPU2 の renderer 専用 frame copy は、検証済み私有Mesh／頂点receiptを完全一致の証明後に再利用し、変更・証明不足時は全検査へ戻す。主要確認と統合状況は[進捗](plans/render-owned-validation-copy-progress.md)／[履歴](plans/history/render-thread-live.md)。 [GPU2既定化・区切り5](plans/engine-gpu2-default-progress.md)は軽量Sceneのloop tailを改善したが入力平均差が1 frameを超え、templateはGPU1既定・`--gpu2`明示。実device lossとpresent-wait非対応device等は継続。 [第2回統合 R2](plans/engine-round2-integration-progress.md)の反映・公開確認は専用報告参照。
- Build／SDK：[第3回統合 S8](plans/engine-round3-integration-progress.md#区切り-s8)で開発用 Shader・C# Reload と pipeline cache を統合、代表確認・公開結果は専用報告参照。Shader の各 host 接続と開発 session の既定化は後続。[第3回統合・区切りS7](plans/engine-round3-integration-progress.md#区切り-s7)の自作 Cook 通知・明示 .NET host の統合、確認・公開と残件は専用報告参照。[cache 超過の案内と配布時 .NET 指定 区切り1](plans/engine-cache-oversize-diagnostic-progress.md)の確認と残件は専用報告参照、統合・公開なし。[第3回統合・区切りS5](plans/engine-round3-integration-progress.md#区切り-s5)の標準配布検証・旧adapterの確認、統合・公開と残件は専用報告参照。[第3回統合・区切りS3](plans/engine-round3-integration-progress.md#区切り-s3)の統合・検証・公開と残件は専用報告を参照。[API・診断の発見性 区切り2](plans/engine-llm-api-discovery-progress.md)の確認・未確認は専用報告を参照。[第3回統合・区切りS2](plans/engine-round3-integration-progress.md#区切り-s2)でDeviceBudget製品のcache上限を製品予算に対応。skeleton交換と単一Build診断を維持、統合・公開と残件は専用報告参照。[SDK の入口・区切り1c](plans/engine-sdk-entry-docs-progress.md#区切り1c)で診断・template・性能・配布の入口を整備。検索・代表実行と既存検査の失敗、残件は専用報告参照。R4 の統合・公開結果は専用報告参照。[最終検証・ZIP速度 区切り1](plans/engine-release-verify-speed-progress.md)の明示cacheと検査共有もR4へ統合。[第2回統合 R2](plans/engine-round2-integration-progress.md)で新規 game の初回 restore と lock 照合を修正。統合・公開 SDK の結果は専用報告参照。[速度と標準部品 I3](plans/engine-speed-parts-integration-progress.md)の条件と残件は専用報告参照。[Build速度 区切り3途中](plans/engine-build-speed-progress.md)：標準ゲームの常駐Reloadと再起動を主要確認。B独自host・汎用保存・一般C#作者宣言、5秒／10秒目安は未完了。[骨組みv5](plans/engine-llm-skeleton-v5-progress.md)項目1〜3を実装・主要確認（骨組み／check／manifest v7、統合・公開SDK証拠は専用報告）。[負担軽減v4](plans/engine-llm-burden-v4-progress.md)1〜5を実装・主要確認（manifest v6、公開証拠は専用報告）。[LLM burden v3](plans/engine-llm-burden-v3-progress.md)を1〜7の順で実装・主要確認。物理preview／Text50／receipt7経路／checkpoint14、公開SDKの結果は専用報告へ。 [LLM friction改善](plans/engine-llm-friction-progress.md)1〜7の主要経路を確認、SDK公開証拠は報告参照。SDK v5／Showcase 2本／CPU28成功。公開SDKで参照5本の全10case・GPU／通常入力、負例5本・隔離ダミーを確認、LLM run0。[校正報告](artifacts/llm-minigame-eval/calibration-v1/report.md)／[履歴](plans/history/build-sdk.md)。 [v2進捗](plans/engine-llm-friction-v2-progress.md)：作業指示1〜6を実装・代表確認、統合／公開SDKの結果は専用報告へ。
- UI事前検査：容量診断・残数 API と通常起動 smoke を実装し候補 SDK・主要回帰を確認。[進捗](plans/engine-ui-preflight-progress.md)／[履歴](plans/history/build-sdk.md)。統合・公開は専用報告を参照。
- その他：[現在の週](plans/current-week.md)／[履歴](plans/history/misc.md)。過去の「現在地」「次」は各時点の記録。

- シェーダー：[S4c](plans/engine-shader-budget-s4c-progress.md) で開発セッションの材質を自動再検査し、式の位置と所要時間を JSON と Hint に出す。確認・公開は[専用報告](artifacts/shader-budget/s4c/report.md)を参照。

作業の結果は専用の進捗文書と plans/history/ に書き、AGENTS.md には現在地の1行だけを更新する。

## 描画開発の基本ルール

2026-10-04のユーザー合意。「Three.jsのように、LLMが描画全体を自由に組み立てられること」を描画設計の基礎に置く。詳細は[公開描画APIの基礎](spec/render-composition-v1.md)と[長期設計](spec/llm-rendering-development-architecture.md)を参照する。

- Scene、Camera、Geometry、Material、Light、Shader、Pass、Resourceの構築・接続・変更をゲーム側の公開C# APIから行える方向で設計する。人間とLLMは同じAPIと機械可読のCLI診断を使う。
- 新しい表現を追加する通常の制作で、エンジン内部の固定Pass列、Shader文字列、特定Sampleの分岐を編集することを要求しない。型付きノード、再利用可能な関数、宣言した入出力とCapabilityから組み立てる。新しいBackend能力そのものの実装はエンジン拡張として区別する。
- 組み立てた宣言は実際のGPU実行、必要時Capture、出所Inspectへ接続する。APIやGraphが存在するだけで自由な描画制作を実現済みとしない。
- 方式やエフェクトを固定した便利APIは汎用の公開契約の上に置く。未対応の入力・形式・Stage・Targetは具体的な診断を返し、無視や暗黙の代替をしない。現在のProfile制限を将来の設計上限にしない。
- 所有権、色空間、資源の依存・寿命、候補失敗時の旧版保持を公開境界で検査する。Cook済み実行とNativeAOTを維持し、GPU結果を権威あるSimulationへ直接戻さない。
- 描画機能の追加時は、ゲーム側だけで制作できる最小例とCLI/Inspectによる発見方法を残す。専用エフェクトだけを増やして公開の組み立てAPIを後回しにしない。
- 2026-10-04の設計見直しに従い、標準C#の制作API→型付き宣言→実行計画→開発支援の四層を維持する。通常の制作のCook/Package/Binding/同期は自動化する方向とし、詳細制御用の公開Pass/Resourceも同じ検査・保存・候補交換へ接続する。Three.js 向けの入口（Engine.Three）は、Three.js（WebGL2）の綴りと挙動に合わせる（2026-12 のユーザー方針）。合わせられない所は黙って違えず、変更の入口で具体的に止めるか、「黙って違う所」の一覧に載せる。エンジン独自の能力も、同じ契約・検査・保存へ接続する。
- 新しい描画能力の優先選定では、制作工程の自動化、自然な変更API、実装に一致する探索・修正用診断、一般Pass/Resource・画面データの公開を確認する。実装済みの限定Compute/BufferやTarget offline Compileを未実装として再開しない。Godotを参考にしたScene再利用はゲーム制作層の別工程として扱う。
- LLM向け能力は同じ制作課題の成功率・修正回数・操作数・完成時間で評価する。GPU数値検査と制作評価を区別し、未測定を改善済みとしない。評価問題/検証器/承認baselineを評価Agentが書き換えて成功扱いしない。詳細は上記ロードマップを参照する。
- 2026-10-04の新規引継ぎ[公開Render Graph・Target構成案](spec/render-target-composition-proposal.md)に従い、既存Pipelineを公開宣言から生成する実行計画へ段階的に一般化する。Forward等は公開契約上の構成テンプレートとし、Scene/Material/Shaderを共通に保ち、表現要求・実Device Capability・公開Target Profileから選ぶ。独自Passを暗黙に削除・置換せず、必須不足・許可されない代替を具体的に拒否する。実装済みの初回範囲は[公開Forward・Target Profile v1](spec/render-target-composition-v1.md)で、一般Pass/RHI・新方式・他Targetの完成とは区別する。
- 2026-12-20のユーザー決定に従い、将来Metalへ移ることを見込んで描画を作る。まずMoltenVKで動かし、薄い共通の層を少しずつ作り、計測で必要と分かればMetal版を足す。新しい描画機能では、Vulkanの型と呼び出しを新しい場所へ広げない。詳細は[Metalを見込んだ進め方](plans/engine-metal-migration-plan.md)を参照する。

## 描画品質：近景・遠景の制作と受理（2026-10-15・ユーザー指定）

今後の描画の制作・変更・統合には、[近景・遠景の品質ルール](spec/render-distance-quality-review-v1.md)を適用する。履歴中の「実装済み」「実Present成功」「全域支持」は、その機能・数値上の確認であり、自然な絵の受理とは区別する。

- 近景と遠景の両方で、形・材質・接触・光・動きに目立つ違和感がない絵を目指す。近景の破綻を遠景の構図で、遠景の欠落や反復を近景の良い部分で隠して完成扱いにしない。
- 実 Camera を近づけた native 等倍画像と全景を確認し、短い Camera 移動で中間距離・LOD／filter／Temporal のつながりも見る。遠景画像の拡大や縮小 GIF だけを近景の証拠にしない。
- 同じ Source／runtime・Scene・照明／露出／色処理・時刻・History 条件・解像度を記録し、Camera 以外の条件差や未確認を明記する。全水際などの生成範囲は Camera と独立に確認する。
- 写実を目標にする対象は実写と比較し、観察した違和感と原因仮説を分ける。機能動作・有限性・資源回収・速度を、画質の合格の代わりにしない。近景または遠景が不自然なら画質は制作中・未受理とし、具体的な欠陥を次の修正へ残す。
- 日常は変更に関係する代表 Scene・近遠・短い移動に絞る。明確な画質不良を確認したら、その時点で未受理と記録して修正へ進む。合格探しの大量撮影や無関係な全 suite は不要。文書だけの変更には Build を要求しない。

## 現在の実装と検証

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

通常開発では機能開発を優先し、変更の影響に応じた主要確認へ絞る。この方針を既存資料の網羅検証の指示より優先する。型・所有権・保存・寿命とbaselineは維持する。

- 着手時に変更に直結する主要経路と終了条件を短く決める。通常は対象Build、代表的な成功操作、変更に関係する重大な失敗時の旧状態保持、必要なGPU資源回収を確認する。新機能の公開C#最小例・診断入口は残すが、検証件数を増やすこと自体を目標にしない。
- まずWindowsの代表構成で確認する。NativeAOT固有のコード・source generation・interop・配布経路を変更した場合は該当NativeAOT経路を、SDK templateや生成ゲームとの接続を変更した場合は該当SDK経路を確認する。変更に関係のないRuntime／SDKの全組合せや、同じ確認の重複実行を毎回必須にしない。
- 通常の描画品質確認は少数の代表SceneとCamera移動で、重大な光漏れ・反射のずれ・境界破綻・ちらつきなど、今回の変更に関係する問題を見る。重大な問題がなければ次の機能へ進み、細かな画質調整、多数Scene／設定／Targetの比較、独立参照による全画素・全Tensor・跨Runtimeの網羅比較は品質改善工程や正式受入へまとめる。保存形式・数値契約・互換性を変更する場合の直接関係する厳密比較は省略しない。
- 描画量・資源・同期・演算負荷を変える場合は、代表条件でGPU時間・メモリと必要なCPU／draw統計を短く測る。UI配線や文書だけの変更で再度の性能matrixを要求しない。長期安定60FPS、大量Scene、全Targetの性能認証は専用工程とし、未測定は明示する。
- 検証器やfixture側の不具合を直した場合は、影響する確認を再実行する。production変更がないのに無関係な成功済みsuiteまでやり直さない。検証対象や許容値を成功するように緩めず、失敗原本は保持する。
- 決めた主要確認が通り、状態破損・重大な資源漏れ・実用上の描画破綻などの継続を妨げる問題がなければ、その工程の通常確認を終えて次へ進む。残る軽微な問題・未確認範囲はBacklogへ記録する。追加検証は具体的な失敗・新しい懸念・直接影響する変更・ユーザー依頼がある場合に限り、解消する疑問と最小範囲を示して行う。

- Console・Reloadの通常確認は、主要操作、更新・再起動後の状態保持、失敗時の旧ゲーム保持、変更に関係するGPU資源の安全な回収を中心とする。Runtime／SDKの選定は上記の変更影響に従う。文書だけの変更は差分確認で足りる。
- 全旧機能の回帰、新規cloneでの全体再現、独立した全状態・全画素監査、保存物の多重コピー・全ファイルhash照合・ZIP再展開は、リリースや保存点の正式受入時にまとめる。通常開発へ追加するのは、具体的な不具合・影響範囲の不確実性・ユーザーの明示依頼がある場合に限り、目的と範囲を示す。
- 性能予算やbaselineは緩めない。性能未達は実測値・条件・影響を記録して改善Backlogへ残す。性能目標の超過だけを理由に開発全体を止めず、状態破損・重大な資源漏れ・実用上の支障など、継続を妨げる問題を優先して直す。成功するまで再測定して失敗結果を置き換えない。
- 証拠は今回の変更・実行結果・既知問題・次の作業を追える量を保存する。既存runは保持し、通常開発で網羅的な証拠複製やアーカイブを必須にしない。
- 「実装済み」「主要経路確認済み」「正式受入済み」を区別する。省略した検証や未確認Targetを成功扱いにせず、正式受入を宣言する際は該当する事前条件を満たす。

## ブランチ運用

エンジン変更は `engine` に集約する。ゲーム・実験はそこから分岐し、共通変更を小さく戻す。同時利用worktreeは原則3以下。詳細は[運用仕様](spec/git-branch-workflow-v1.md)。ブランチ削除にはユーザー承認を要する。

2026-10-25・ユーザー指定：**エンジン本体の改良や、他セッションの作業でエンジンに反映すべき部分は、必ず `engine` へマージする。マージ・push後は `eng/publish-engine-sdk.ps1` でビルドしたSDKを `C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\engine-sdk\` へ公開する。どのセッションでもゲームを作成するときは `artifacts/engine-sdk/current.json` が指す公開済みエンジンビルドを参照する**（エンジンsourceを直接参照してゲームを作らない）。手順は[エンジンビルドの公開・参照](spec/engine-sdk-publication-v1.md)。

## 証拠の保存

残すのは要約JSON・代表画像・失敗原本の最小限とする。Build出力・cache・中間生成物・一時録画は恒久保存せず、GIF／producer ndjsonは解析後に削除してよい。参照と再生成条件を確認し、ユーザーの削除禁止指示を優先する。今回の[容量棚卸し](plans/artifacts-inventory-2026-10-25.md)では削除しない。

AI用素材のpreview GIFはローカルのみのLLM解析用とし、リポジトリには含めない。
