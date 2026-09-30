# v1要件とDay1の範囲

更新日: 2026-09-30。これは計画書から抽出した要件の索引であり、実装済み一覧ではない。
2026-09-30にユーザー依頼でW1 / Day1へ着手。全工程の暦日・週区切りは未固定。

参照: [計画書の索引](../plans/README.md)、長期計画書の§1・3・9〜12・16〜17・22、週次計画のW1。

## 目標と検証時期

|ID|v1要件|主な検証時期・証拠|
|---|---|---|
|REQ-01|CPU側のEngine所有コードをC#にし、Unity/Unreal/Three.jsをRuntimeやEditorのホストにしない。|W1: 独立した空のCoreのCoreCLR/NativeAOT実行。W94・101: ABIとclean build。|
|REQ-02|CoreCLR開発経路と対応TargetのNativeAOT配布経路を同じ共有logicから生成する。|W1: Windows起動。W4・月次canary・W64・102: [対応表](platform-matrix.md)の各対象の実行証拠。|
|REQ-03|固定Tick、明示的入力、RNG、ECS、Snapshot/Replayを提供する。|W6: ECSと入力再実行。W19・44: 完全State復元。|
|REQ-04|同じSimulation仕様・初期State・入力・物理Assetで、認証したx64/ARM64・CoreCLR/AOT構成の正規Stateがbit一致する。|W2: 数値raw比較。W45・48・102: Tickごとのhash、Snapshot再開、構成を明記したReport。|
|REQ-05|Managed C#の限定3D物理Solver、Queries、Joint、限定CCDを提供する。決定性と物理的妥当性は別々に検証する。|W29〜48: 解析可能な運動、貫通、Joint誤差、摩擦、stack、長時間試験。|
|REQ-06|CLI-firstの操作と本物のゲーム画像を表示するC# Debug Consoleを提供する。|W7〜12: inspect/patch/run/test/capture、Play/Pause/Step、画面とStateの対応。|
|REQ-07|Scene等を型・単位・範囲で検証し、Dry Run、expectedRevision、差分、原子的保存、復元を提供する。保存StateとRuntime実験を分離する。|W5・7・10: 不正/競合変更の拒否、失敗時の部分更新防止、Reset。|
|REQ-08|全文・Roslyn意味検索とCode/Asset/Test関係、Revision付き結果、上限付きContext Packを提供する。|W13〜16: 変更直後のIndex、同名Symbol、依存関係、省略とcursor。|
|REQ-09|安定ID、構造化ログ、Trace、Replay、FrameBundleでBuild・Tick・画像・State・ソースを対応付ける。|W17〜20: first divergence、失敗Artifact、Runner異常終了時の診断。|
|REQ-10|Data/Asset更新、CoreCLRの対応Code Reload、Layout移行、再起動復元を提供し、非対応変更を明示する。|W3・21〜28: 成功/失敗復帰と100回更新。NativeAOTは再ビルド/再起動経路。|
|REQ-11|C# RenderGraphとVulkan/Metal経路、Forward/PBR、基本Shadow・Skinningを提供する。描画/MLはPresentation Snapshotを読み、正規Stateへ直接書き戻さない。|W3〜4: Backend成立性。W51・59・65〜76: 実フレームと資源/性能。|
|REQ-12|実際の学習済みモデル1系統をGPU描画へ統合し、CPU参照・可視比較・非NN fallbackを提供する。|W77〜88: モデル/データ/ライセンス、誤差、holdout画質、GPU時間、メモリ、端末別fallback。|
|REQ-13|入力、Camera、最低限UI、Audio、Scene遷移、Prefab、save/load、Asset/Packageを提供する。|W49〜76・90: 小型ゲームの開始→clear/save→再開、配布版での再現。|
|REQ-14|指定Windows/macOS/Linux/Android/iOS/Quest 3を、公開した必須matrixで実機検証する。実験Targetは区別する。|W4・月次canary・W49〜64・102: Lifecycle、描画、入力、性能、配布/署名。|
|REQ-15|LLMが検索→変更→Build→実行→画像/State/Trace確認→不具合再現でき、他の開発者がEngine内部patchなしでゲームを作り配布できる。|W12: 基準値。W89〜100: サンプル、固定条件のLLM評価、外部利用。W101〜104: clean build、対応表、依存情報、既知問題。|

ここにある検証時期は相対週の計画であり、Day1で全要件を実装する依頼ではない。速度・画質・LLM成功率等の数値目標は長期計画書§17の設計値であり、まだ実測値ではない。

## C#所有境界

- Engine Core、Gameplay、ECS、Physics、Renderer制御、CLI、Console、Platform AdapterのCPU側所有ソースはC#。
- Physics SolverはManaged C#。Native PhysX/Joltへの差し替えをREQ-05の達成として扱わない。
- .NET、OS、GPUドライバ、OpenXR loader、署名ツール、Shader compilerは外部基盤。必要なABI/SDK stubは生成元と再生成方法を管理する。手書きC++ Hostを暗黙に必須化しない。
- ShaderはSlang/HLSL/MSL等の専用GPU資産を許容し、ソース・compiler版・hashを管理する。
- 外部依存はmanaged/system-native/optional-nativeに分類し、導入時に版・ライセンス・AOT/ARM64・所有権・診断可能性を確認する。
- LLMは開発クライアントであり、Shipping Runtimeの必須依存ではない。

## 限定範囲と未決定事項

v1物理は動的Sphere/Box/Capsule/Compound、静的Plane/Box/限定Triangle Mesh、Ball Socket/Hinge/limit/限定Motor、Raycast/overlap/限定shape cast、明示した形状・速度域のCCDを対象とする。

64bit固定小数点と`Int128`中間演算はW2で試す候補。形式・丸め・overflow・精度/性能の採否は未決定で、W4のADRで固定する。Vulkan/Metalは計画上の描画経路であり、Bindingと初期Backendの採否もW3〜4の実行証拠を待つ。

Unity同等の総合Editor、独自C# Shaderコンパイラ、全Android端末保証、コンソールSDK、Web配布、任意ONNX、全vendorのNeural SDK、独自分散学習、ラグドール歩行学習、流体/布/変形体、動的凹Mesh、全形状CCD、ネットワークサービス運営はv1範囲外。

## Day1の受入範囲

1. 要件・所有境界・Targetと現在の環境を記録する。
2. SDKを固定し、必要最小限の独立C# CoreとWindows Runnerを作る。
3. Windows CoreCLRとNativeAOTを実際に起動し、コマンド・環境・終了結果を保存する。
4. 実機/署名の未確認事項とW1の残作業を記録する。

空のCoreが起動しても、ECS・物理・描画・ゲーム制作機能の対応証拠にはならない。結果は実行Reportと[対応表](platform-matrix.md)で確認する。
Day1の結果は[実施報告](../plans/day1-report.md)を参照。W1全体の完了とは分けて扱う。
