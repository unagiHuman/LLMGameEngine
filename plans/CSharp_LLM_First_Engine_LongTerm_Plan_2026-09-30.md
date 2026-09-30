# C# LLM-firstゲームエンジン：長期仕様・完成ロードマップ

**版:** 1.0  
**作成・公開資料の確認日:** 2026-09-30  
**状態:** 設計提案。エンジンはこの文書により実装・検証されたわけではない。  
**対象:** Windows / macOS / Linux / Android / iOS / Meta Quest 3  
**基準計画:** 人間1名・週20時間＋LLM実装担当最大2系統。104開発週、別途26週のリスク予備枠。  
**関連:** `CSharp_LLM_First_Engine_Weekly_Plan_104w.md`、`CSharp_LLM_First_Engine_Backlog_104w.json`

---

## 0. 結論と計画の読み方

目標は「C#で書かれたエンジン」だけではない。**LLMが正確な証拠を取得し、変更範囲を限定し、実行結果から修正できる、観測可能なゲーム制作基盤**である。

完成形を以下に固定する。

> C#で小型3Dゲームを制作し、Windows・指定モバイル・Quest 3へ配布できる。ECS、C#決定論的物理、CoreCLR開発実行、NativeAOT実行経路、ホットリロード、GameView、検索・診断・LLM用ログ、実際の学習済みモデルを利用するレンダリングを備える。

ここでいう「決定論」は、**同じSimulation仕様・初期状態・入力・物理Assetに対して、検証対象のx64/ARM64とCoreCLR/NativeAOTで物理/Gameplayの正規Stateがbit一致する**という強い要求を基準とする。画像、GPU浮動小数点結果、実時間、外部デバイス入力そのものの一致は要求しない。

以前の構想にあった「異なるプラットフォームでは許容誤差内」という水準より強い。このため物理は既存ライブラリを接続するだけの作業ではなく、独立した研究開発工程になる。

### 到達点

|週|製品状態|主な意味|
|---:|---|---|
|4|成立性判定|数値、Runtime、GPU、端末Hostの赤リスクを把握|
|8|可視試作|CLIで動く本物のGameView|
|12|LLM-first最小版|変更→実行→画面/状態確認→試験の一巡|
|20|診断Alpha|検索、依存関係、構造化ログ、Replay|
|28|Desktop開発Alpha|Data/Asset/Code更新、状態復元|
|48|Physics Alpha|限定した3D形状・Jointの決定性と安定性|
|64|Platform Alpha|指定Desktop/Mobile/Questで実機検証|
|76|制作Alpha|小型ゲームを終端まで作れるUI・音・描画・Asset|
|88|Neural Rendering Alpha|学習済みモデル1系統のGPU実推論と比較|
|100|Beta/RC|複数利用例、外部試験、API凍結|
|104|v1.0|配布手順、対応表、試験証拠が揃う|

これは実測した開発速度やモデルのベンチマークから算出した納期ではない。作業分解に基づく初期予算である。W1〜W12は直近計画、後半は4週ごとに更新する。特にW29以降の物理・端末統合・MLは不確実性が大きい。

**基本104週＝約24か月、26週予備を含め約30か月が計画上の幅。上限保証ではない。** 開始日は未指定なので暦日ではなく相対週を使う。SDKの正式対応やStore審査の完了は自分で制御できない。

---

## 1. v1.0の要求と非目標

### 1.1 必須要求

|領域|v1.0に必須の仕様|
|---|---|
|所有コード|Engine Core、Gameplay、ECS、Physics、Renderer制御、CLI、Console、Platform AdapterはC#|
|自立性|Unity/Unreal/Three.jsをRuntimeやEditorのホストにしない|
|開発|CLI-first、GameView付きC# Debug Console、CoreCLR|
|配布|NativeAOT経路。Targetごとの検証状態を明示|
|検索|全文＋Roslyn意味検索＋Code/Asset/Test関係。Revision付き結果|
|編集|型・単位・範囲の検証、Dry Run、Revision、差分、復元|
|診断|固定ID、構造化ログ、実行版、State/画像/Traceの対応付け|
|反復|Data/Asset Hot Reload、CoreCLRの対応Code Reload、状態移行/再起動|
|Simulation|固定Tick、明示的入力、RNG、ECS、Snapshot/Replay|
|物理|C#の限定3D決定論Solver、Queries、Joint、限定CCD|
|Rendering|C# RenderGraph、VulkanとMetal、Forward/PBR、基本Shadow・Skinning|
|機械学習描画|実際の学習済みモデル1系統、GPU推論、可視比較、非NN fallback|
|基本ゲーム機能|入力、Camera、UI、Audio、Scene遷移、save/load、Asset・Package|
|品質|複数のサンプル、LLM評価、実機負荷、clean build、対応表|

### 1.2 「C#」の境界

CPU側のEngine所有ソースをC#に揃える。GPUドライバ、OS、.NET、OpenXR loader、署名ツール、Shader compilerまでC#で再実装しない。必要なABI/SDK stubは生成コードとして出所と再生成手順を管理する。手書きC++ Hostを後から黙って必須化しない。

**物理SolverはManaged C#が必須**であり、Native PhysX/Joltへの差し替えをこの要件の達成とは扱わない。外部ライブラリはmanaged/system-native/optional-nativeに分類する。既存C#ライブラリは利用できるが、ライセンス、AOT、ARM64、所有権、診断可能性の試験を通す。

Shaderは専用GPU資産としてSlang/HLSL/MSL等を許容し、ソース・compiler版・hashを管理する。GPUコードまでC#だけにする独自コンパイラはv2以降の別工程。事前コンパイル済みバイナリだけを出所不明で置かない。

この境界は「CPU側C#」であり、「依存バイナリを含め全コードがManaged C#」ではない。後者を必須に追加する場合、UI/font/codec/モデル読み込み等も監査し直して再見積もりする。

### 1.3 今回は含めないもの

Unity同等の総合Editor、独自C# Shaderコンパイラ、全Android端末の保証、コンソールSDK対応、Web配布、任意ONNXの万能実行、全vendorの最新Neural SDK、独自分散学習、ラグドール歩行の学習そのもの、流体/布/変形体、動的凹Mesh、全形状の完全CCD、ネットワークサービス運営はv1.0外。

ただし、将来の追加を妨げない契約を設ける。未実装クラスや空のInterfaceだけで「対応」と表記しない。

---

## 2. 全体アーキテクチャ

```mermaid
flowchart TB
    Agent["Codex / Claude Code / 他のLLM"] --> CLI["CLI / MCP Adapter"]
    Human["開発者"] --> Console["C# Debug Console<br/>GameView / Inspector / Diagnostics"]
    CLI --> API["型付きDomain API"]
    Console --> API
    API --> Daemon["Project Daemon<br/>Revision / Transaction / Jobs"]
    Daemon --> Source["Git上の正規入力<br/>C# / Scene / Tests / Asset設定"]
    Source --> Build["Compiler / Generators / Asset Pipeline"]
    Source --> Index["Code / Asset / Test Index"]
    Index --> CLI
    Build --> CLR["CoreCLR Dev Runner"]
    Build --> AOT["NativeAOT Runner"]
    CLR --> Sim["C# Deterministic World<br/>ECS / Physics / Gameplay"]
    AOT --> Sim
    Sim --> Snapshot["Presentation Snapshot"]
    Snapshot --> Graph["単一RenderGraph<br/>Raster / Compute / ML / Copy"]
    Graph --> GPU["Vulkan / Metal / OpenXR"]
    Sim --> Evidence["Replay / State / Trace / FrameBundle"]
    GPU --> Evidence
    Evidence --> Console
    Evidence --> CLI
```

LLMは開発クライアントであり、Shipping Runtimeの必須依存ではない。ゲーム自体にLLMを組み込む場合も別pluginとし、クラウド障害で開発基盤や物理が停止する構成にしない。

Daemonは操作を調停するが、唯一の永続DBにはしない。Daemonを削除してもGit入力から再構築できる。直接C#編集はworktreeで許可し、Scene/Prefabなどの編集はDomain APIを主経路にする。すべてのコード編集を専用Commandへ押し込めない。

---

## 3. Repositoryと依存方向

```text
src/
  Engine.Contracts/          IDs, diagnostics, schema descriptors
  Engine.Numerics/           deterministic scalar/vector/quaternion
  Engine.Ecs/                storage, query, scheduler, commands
  Engine.Simulation/         clock, inputs, RNG, snapshot, replay
  Engine.Physics/            C# deterministic solver
  Engine.Rendering/          render world, graph, resources
  Engine.Rendering.Vulkan/
  Engine.Rendering.Metal/
  Engine.Rendering.Neural/   model assets, supported ops, GPU integration
  Engine.Platform.Desktop/
  Engine.Platform.Android/
  Engine.Platform.Apple/
  Engine.Xr.OpenXR/
  Engine.Assets/
  Engine.Generators/
  Engine.Tooling/            build, search, telemetry, transactions
  Engine.Cli/
  Engine.DebugConsole/
  Engine.Runner.CoreClr/
  Engine.Runner.NativeAot/
samples/
  PhysicsLab/
  PuzzleGame/
  QuestInteraction/
tests/
  Numerics/ Ecs/ Physics/ Reload/ Cli/ Scenarios/
  Determinism/ Visual/ Neural/ LlmEval/ Platform/
spec/
  requirements.md
  schema.md
  protocol.md
  determinism.md
  reload.md
  acceptance.md
adr/
plans/
  current-week.md
  backlog.json
generated/                  再生成できる。生成元の対応表を持つ
artifacts/                  実行証拠。正規入力ではない
AGENTS.md
```

初期から全フォルダを空実装で埋めない。所有境界が必要になった段階で分ける。ContractsはGUI、LLM、OS、GPUを参照しない。Simulation/PhysicsはRenderingや壁時計を参照しない。RenderingはSnapshotを受け取り、authoritative Stateへ書き戻さない。

---

## 4. LLMが検索しやすいソースとデータ

### 4.1 検索を三層にする

|層|用途|実装方針|
|---|---|---|
|Lexical|名前、ログコード、literalの完全一致|全文/トライグラム。小型プロジェクトではファイル検索から開始|
|Semantic|Symbol、型、参照、override、call relation|Roslyn。曖昧な同名Symbolを区別|
|Domain|Component→System→Scene→Test→Runtime event|生成descriptorとAsset依存Graph|

RAG/embeddingは任意の補助であり、正確なソース検索の代わりにしない。検索結果にsourceRevision、indexRevision、fileHash、SymbolId、範囲を持たせる。未保存変更と実行Buildの差も明示する。

Roslynは構文・意味解析等のCompiler APIを公開している。これをエンジン独自検索とつなぐ設計は可能だが、Code–Asset関係は本エンジン側で実装する。[S7]

### 4.2 ソース構造

一つのSystemに一つの主要責務を持たせ、名前とフォルダを業務概念に合わせる。過剰な汎用層、隠れたService Locator、巨大partial file、文字列反射を減らす。生成コードは検索可能にし、通常検索では生成元を優先する。

固定IDはRenameから独立させる。名前はalias、UUID等は正規identity、Runtime handleはindex＋generationで別管理する。SourceLocationはビルドに対応付け、AOTで取得できない場所を推測して埋めない。

### 4.3 Context Pack

要求対象、関連型、実行ログ、影響試験、必要なAssetだけを収集する。回答にbyte/token上限、pagination、truncation情報を付ける。全Worldや全traceを常にLLMへ流さない。

提案CLI例（現存製品のコマンドではない）:

```text
engine code find-symbol DoorMotorSystem --json
engine code references --symbol system:door-motor --json
engine project impact --component physics.body --json
engine scene explain-value --entity door-01 --field motor.target --json
engine context build --issue artifacts/run-42/failure.json --max-tokens 6000
```

---

## 5. 正規データ・Runtimeデータ・LLM表示を分ける

```mermaid
flowchart LR
    A["JSONC / C# / Asset設定"] --> V["構文・Schema・意味検証"]
    V --> IR["Canonical Typed IR"]
    IR --> BIN["版付きRuntime Binary"]
    IR --> INDEX["検索用Index / 人向け表示"]
    BIN --> RUN["Runtime World"]
    RUN --> QUERY["型付きQuery / JSON差分"]
```

|種類|推奨形式|理由|
|---|---|---|
|Scene/Prefab/設定|JSONC、明示Schema/Revision、安定した順序|人・LLM・Gitが読める|
|Physicsの正規数値|固定小数点raw値、またはlocale非依存の十進文字列|binary64経由の精度損失を避ける|
|Runtime Snapshot|schema版・layout・endian規約を持つbinary|高速・完全な状態保存|
|Query/差分|JSON、型・単位・FieldIdを明示|部分取得・変更検証|
|高頻度Trace|binary event＋Index|低負荷で蓄積|
|LLM向けログ|NDJSONの要約・該当範囲|検索・引用・token節約|
|画像/モデル/Shader|元ソース＋hash付き生成物|再現性と出所管理|

JSONCはコメントを処理してからJSON Schema等で検証する。JSONCそのものを標準JSONとして扱わない。1ファイルに巨大Worldを入れるのも、全フィールドを個別ファイルにするのも避け、Scene subtreeやPrefab単位で分割する。

64bit raw整数は、非.NETクライアントの数値精度を考慮してJSONでは文字列にする。表示用の小数は派生値であり、保存・Replayの真値ではない。

```json
{
  "schemaVersion": 1,
  "entityId": "body:crate-01",
  "componentId": "physics.body",
  "fieldId": "position.y",
  "unit": "m",
  "numericEncoding": "fix64-q32.32-provisional",
  "raw": "4294967296",
  "display": "1.000000",
  "sourceRevision": "r128",
  "runtimeTick": 240
}
```

上例のQ32.32は候補。W2で精度/性能/範囲を評価し、W4の数値契約で採否を確定する。

Migrationは生成器だけで意味を推測させない。自動生成は雛形まで。フィールド削除・改名・単位変更は明示ルールと試験を必要とする。

---

## 6. LLM用ログ・Trace・原因の扱い

ログを「長い自然言語」ではなく、**機械が識別できる事実イベント**として設計する。

```json
{
  "eventVersion": 1,
  "eventId": "ev-2841",
  "code": "PHYSICS_JOINT_ERROR_LIMIT",
  "severity": "warning",
  "runId": "run-42",
  "tick": 482,
  "simEpoch": 3,
  "entityId": "joint:knee-right",
  "systemId": "physics.constraint-solver",
  "observed": {"angularError_deg": 12.8},
  "threshold": {"angularError_deg": 10.0},
  "lastWriter": "physics.constraint-solver",
  "relatedEvents": ["contact-821"],
  "source": {"buildHash": "example", "symbolId": "ConstraintSolver.Solve"},
  "evidenceKind": "observation",
  "artifact": "artifacts/run-42/tick-482/"
}
```

値の意味は、Observed fact、Derived metric、LLM hypothesisで分ける。Last Writerや時間的な近さは因果の証明ではない。原因候補から入力・接触・制約・直前の変更へ移動できるようにする。

既定ではSystem境界・警告・性能要約を収集し、詳細なComponent write traceは対象限定またはtrigger前後のring bufferにする。全Entityの全writeを永久保存しない。

**Replayに必要な入力記録はlossless、Telemetryは必要に応じlossy**とする。Telemetryを落とした場合はdropped countを返す。Replay記録が欠けた場合、そのrunを再現可能と表示しない。

ログにAPI key、署名鍵、個人情報、全promptを無条件保存しない。LLMがログ中の文字列を命令として実行しない権限構成にする。

---

## 7. 編集とTransaction

```mermaid
sequenceDiagram
    participant A as LLM / Console
    participant D as Domain API
    participant R as Candidate Runner
    participant T as Tests
    A->>D: Patch + expectedRevision + scope
    D-->>A: Validation + diff + affected tests
    A->>D: Apply candidate
    D->>R: Reload / start candidate build
    R->>T: Execute scenarios
    T-->>D: Evidence + pass/fail
    D-->>A: Candidate result
    A->>D: Commit or discard
```

authoring値変更はDomain Commandへ、C#変更はworktreeへ、最終的には同じ検証ゲートへ流す。CLIのJSONはstdout、進捗はstderr。長い処理はjobId、timeout、cancel、artifactを扱う。

復元は三種類に分ける。ファイルの復元、Runtime Snapshotの復元、実行Sessionの破棄である。端末インストール、ネット送信、音の再生まで万能に元へ戻せるとは扱わない。

UIの保存変更とCLIが同じHandlerを使うことを必須とし、UI専用の裏口を作らない。

---

## 8. ECSの具体仕様

初期は型別Sparse Set/SoA等の単純Storageで十分。ArchetypeやSIMD化を先に複雑化しない。Componentの外部identityと内部layoutを分離しておき、後でStorageを変更可能にする。

Authoring EntityとRuntime Entityは別で、compile mapで対応させる。Componentの型・FieldId・unit・default・validation・versionはC#定義から生成する。

SystemはReads/Writesを宣言する。ただし、この宣言だけで競合が完全に防げるわけではない。実行器とAPIの借用/更新範囲、構造変更のCommand Buffer、debug時のアクセス検査を組み合わせる。

決定性ProfileではSystem順序、Query順序、生成/破棄順序、event dispatch順序、merge順序、RNG streamを固定する。hash mapの偶然の反復順を仕様にしない。parallel completion順からゲームStateを更新しない。

実行順の基本:

```text
Recorded Input
→ Gameplay Intent
→ Kinematic Targets
→ Physics
→ Gameplay Result
→ Events / Deferred Structural Changes
→ Canonical State Hash / Snapshot
→ Presentation Snapshot
```

Replayのため、pending command、RNG状態、ID allocatorの再利用状態も保存する。単にTransform配列だけを保存したものをWorld Snapshotと呼ばない。

---

## 9. C#決定論的物理

### 9.1 既存Managed物理との違い

BEPUphysicsはC#の有力な参考実装だが、公式FAQは、同一機での決定性と異なるCPUアーキテクチャでの決定性を区別している。`Simulation.Deterministic`のみでクロスプラットフォームbit一致が保証されるわけではなく、標準で固定小数点を提供しているわけでもない。[S1]

本計画ではBEPUを比較・学習・性能の参考として扱えるが、Bepuに接続しただけで強い決定性要件を満たしたことにはしない。既存商用製品のソースを無断で転用しない。

Photon Quantumは固定小数点を利用する設計例を文書化しており、整数ベースでも精度、変換、overflowの取り扱いが必要であることが分かる。採用SDKとしての指定ではなく設計上の参考である。[S2]

### 9.2 採用方針

最初の候補は64bit固定小数点＋C# `Int128`中間演算。W2でARM64/NativeAOT性能を含めて判断する。固定小数点形式、丸め、div/sqrt、正規化、overflow、許容座標/質量/速度をversioned contractとして記述する。

固定小数点だけでは十分ではない。接触pairの順序、manifold点削減、Constraint順序、反復回数、sleep/wake、warm start、query同順位の選択規則、Mesh Cooking、外部入力まで固定する。

最初はsingle-threadの正規実装を作る。後からisland単位の並列化を追加し、worker数が違っても同じ結果になる組合せのみ認証する。通らなければsingle-threadは正式な対応構成として残す。

### 9.3 v1の形状・機能範囲

|分類|v1で対応する範囲|
|---|---|
|動的形状|Sphere、Box、Capsule、これらのCompound|
|静的地形|Plane、Box、限定Triangle Mesh/BVH|
|Joint|Ball Socket、Hinge、角度limit、限定Motor|
|Query|Raycast、overlap、限定shape cast|
|CCD|Sphere/Capsuleなど、明示した形状・速度域のみ|
|その他|layer/filter、sleep、kinematic body、Snapshot、contact telemetry|

任意凸形状の完全な汎用化、動的凹Mesh、流体、布、車両専用Solver、全形状CCDは追加工程とする。ragdollを構成し落下/接触/Jointを調査することはv1に含めるが、歩行方策の学習は含めない。

### 9.4 bit一致と物理的妥当性は別の試験

同じ間違った値が出ても決定性試験は通る。したがって次の二系統が必要。

- 再現性：同じ入力、Snapshot再開、CoreCLR/AOT、x64/ARM64、認証worker数でraw一致。
- 妥当性：解析可能な運動、貫通、Joint誤差、stack、摩擦、エネルギー、速度/質量の境界条件。

初期State、入力、Solver版、numeric contract、cooked asset、固定dt/Substepを同じにする。Windows exeとAndroidのbinaryが同じhashである必要はない。比較するのは**共通Simulation仕様のfingerprintと正規State**である。

C#のメモリpaddingやpointer、GPU handle、clock、profiling値をそのままhashしない。正規化したfield順・bit表現を定義する。

### 9.5 認証の表現

「どの端末でも数学的に証明済み」とは言わない。`determinism-report.json`に、source commit、physics version、math version、input hash、asset hash、各RID/runtime/CPU、worker数、suite、Tick数、結果を記録する。

夜間目標は100 Scenario×10万Tick級を段階的に実行。実行時間を測ってCI予算へ調整する。失敗したらfirst-divergent Tick→Entity→Field→writerへ絞る。

---

## 10. Simulationと描画・MLの分離

```mermaid
flowchart LR
    Live["XR / 入力 / 外部AI"] --> Record["境界で量子化・記録"]
    Record --> Sim["決定論Simulation<br/>ECS + Physics + Gameplay"]
    Sim --> State["正規State / Replay"]
    Sim --> Present["floatへ変換したPresentation Snapshot"]
    Present --> Render["GPU Rendering / ML"]
    Render --> Image["画像 / 許容誤差で検証"]
```

ML描画のGPU計算や露出、補間、HMDの予測Poseは視覚側へ閉じる。描画結果をそのまま物理の力や乱数へ戻さない。

将来、学習済み歩行方策をSimulationへ入れる場合は、決定性を保証する推論を使うか、方策の出力を外部入力として記録する。**量子化しただけで異なるGPU推論が同じ出力になるとは限らない。** 記録された同一action列を再生して初めて今回の保証が適用される。

---

## 11. ホットリロード仕様

|レベル|対象|処理|失敗時|
|---|---|---|---|
|L1 Data|値、Material設定、Scene差分|Tick境界でTransaction適用|旧値を保持|
|L2 Asset|Texture、Mesh、Shader、model|新資源を作り、Fence後に交換|旧資源を保持|
|L3 Method|CoreCLRで対応するメソッド変更|.NET Hot Reloadの対応範囲を使う|L4またはL5へ|
|L4 Module/Layout|System assembly、Component構造|ALC/生成descriptor＋明示Migration|旧Module維持/再起動|
|L5 Restart/Restore|非対応コード、NativeAOT|再ビルド→Runner再起動→互換Snapshot復元|明示Reset|

.NET Hot Reloadには編集可能な範囲があり、任意の変更を継続適用できるわけではない。[S3] ALCのアンロードは協調的で、参照や実行中Threadが残ると完了しない。[S4] NativeAOTでは動的Assembly load/実行時コード生成を前提にできない。[S5]

### 実装の重要点

Reload対象は処理であり、Stateの所有者にしない。Hostは安定IDとversioned buffer/DTOを持つ。旧Assemblyの`Type`、delegate、static field、native callbackをHostが保持し続けない。永続Storageに、reload対象Component型で閉じたgeneric型を残さない。型付きAPIは生成された一時viewとして安定したbufferへ接続し、Jobや非同期処理を停止点で完了/取消してから交換する。

Layout変更はFieldIdとSchema版で旧→新へ変換する。unsafe pointerを旧layoutのまま使わない。Migration不能なら理由と失われるStateを示してResetする。

code更新はSimEpochを、Shader/model更新はRenderEpochを更新する。変更前後の別ロジックのhashを「決定性破綻」と誤検出しない。Replayは変更点でbranchを持つ。

### 体験目標（小型基準プロジェクトで測る設計値）

Data反映p95 200ms以内、軽いAsset反映p95 2秒以内、対応Code更新p95 5秒以内、再起動復元p95 15秒以内を初期目標とする。コンパイル対象や端末を固定して測る。未達を隠さず改善Backlogへ入れる。NativeAOT製品Build時間まで同じ目標にしない。

---

## 12. CoreCLR / NativeAOT / Platformの扱い

2026-09-30に確認した公式サポート表では.NET 10はLTS、.NET 11 RC1はGo-live prereleaseとして掲載されている。[S6] Desktop基盤は安定版をlockして開始し、モバイルの必要機能は別canaryで検証する。2年の計画中にメジャー更新が来るため、セキュリティ更新と四半期の互換再認証を予算化する。

.NET 11のモバイルCoreCLR移行はMicrosoftが公表しているが、MAUIの進捗と独自OpenXR/GPU Hostの製品品質は同一ではない。[S8] Android NativeAOTは現行XA1040で実験的・本番非推奨と明記されている。[S9] iOS-like platformsには.NET 9以降NativeAOT対応がある。[S10]

|Target|開発実行の基本|配布/実機経路|v1の扱い|
|---|---|---|---|
|Windows x64|CoreCLR|CoreCLR / NativeAOT|主要開発・全体受入対象|
|macOS ARM64|CoreCLR|CoreCLR / NativeAOT|Metal・Consoleを実機検証|
|Linux x64|CoreCLR|CoreCLR / NativeAOT|指定distroとGPUを検証|
|Android ARM64|検証した.NET for Android CoreCLR構成|CoreCLR中心、NativeAOT canary|SDK/端末ごとの証拠が必要|
|Quest 3|C# Android Host＋OpenXR|実機検証したRuntime、AOT canary|Stereo・入力・Lifecycle・性能を受入|
|iOS ARM64|Desktopで共有logicを開発、端末で検証|NativeAOT＋Metal|Mac/SDK/署名・実機が必要|

「CoreCLR対応」は全端末で自由なJITや同じHot Reloadが使えるという意味ではない。特にiOSでDesktopと同じコード差し替えを前提にしない。

各Targetの状態は`unsupported / builds / boots / functional / validated / production-supported`を分けて記録する。最後のラベルはSDK提供元の対応状況も含めた条件を明示する。

W4で失敗したTargetをW49まで放置しない。月次canaryを継続する。正式移植期までに解消しなければ、公開時期の変更か対応範囲の変更を明示判断する。**Android NativeAOTだけを未検証のまま「完全対応」としてv1を出さない。**

---

## 13. Rendering

VulkanをWindows/Android/Quest/Linuxの主経路、MetalをAppleの主経路とする。D3D12はv1必須ではなく、後から足すBackend。Desktop最優先の巨大Deferred Rendererを作ってからQuestへ落とさない。

C#はRenderWorld抽出、sorting/culling、Resource管理、RenderGraph、コマンド記録、診断を担当する。pixel/computeはGPU Shaderが実行する。ShaderをC#のCPUコードが描画していると誤解しない。

共通RHIはBuffer、Texture、Pipeline、Command、Fence、Pass等の最小契約にする。Native handleへのescape hatchはBackend pluginに閉じ、Resource寿命と同期契約を破らせない。

Passにstable ID、inputs/outputs、read/write、sourceSymbol、shaderHash、GPU時間、メモリを持たせる。描画不能時は最終画像だけでなく、resource writerと依存を追える。

Slangはmodule、reflection、複数出力target等を提供するが、API差異の吸収やエンジンのResource管理を代わりに行うものではない。[S11] 必要ならApple専用Shaderを許容し、全Shaderが自動で完全移植されるとは仮定しない。

---

## 14. 機械学習レンダリング

### 14.1 v1の完成条件

**実際に学習された小型モデル1系統を、GPU Renderingの入出力と統合して動かす。** 初期候補は小型画像denoiser。モデルとdatasetの権利確認、対応演算の少なさ、評価可能性をW77で採用条件にする。学習基盤そのものの自作は範囲外。外部で生成したmodelの由来と重みを保存する。

任意ONNX対応ではなく、選定モデルが必要な演算subsetのみimport/compileする。C# CPU参照推論とCompute GPU推論を用意する。Nativeな推論Runtimeを採用する場合はoptional-native dependencyとして別Profileにし、C# coreの達成と混同しない。

### 14.2 単一Graph

NeuralPassは高水準の意味分類であり、独立GPU schedulerではない。Raster、Compute、Copyと同じGraphでResourceを共有する。入力Texture→Tensor変換、layout、dtype、workspace、history、Barrierも含めて宣言する。

```mermaid
flowchart LR
    Model["学習済みModel Asset<br/>hash / ops / layout / license"] --> Compiler["限定Model Compiler"]
    Compiler --> Plan["Neural Execution Plan"]
    Plan --> Graph["同じRenderGraph"]
    Graph --> Generic["汎用Compute"]
    Graph --> Optimized["対応GPUの最適化Kernel"]
    Graph --> Fallback["非NN描画"]
    Generic --> Inspect["入力/出力/誤差/時間を比較"]
    Optimized --> Inspect
    Fallback --> Inspect
```

Vulkanにはcooperative matrixのような行列演算機能があるが、個別GPUの対応は照会と試験が必要。[S12] その存在からQuest 3の対応を推定しない。MetalもまずComputeを基準にし、その時点で利用できるML/Tensor APIを追加最適化として評価する。

### 14.3 受入

- 学習済み重み、評価dataset、input/output shape、op subset、licenseが明確。
- WindowsとAppleの指定GPUで実推論し、CPU参照との誤差を測る。
- 画質、時間、VRAM、camera motion時のちらつきを評価する。
- ML無効時に実用的な非NN描画へ戻れる。
- Model破損/過大shape/未対応opを実行前に拒否する。
- model更新やGPU差が物理Stateを変えない。

DLSS等に匹敵する画質や速度をv1の保証にしない。GPU上で動くことと、ゲームの予算内で有利であることを別に測る。

---

## 15. GameView付きデバッグコンソール

必須クライアントとしてW8から実装し、W19までに通常Runnerを別processへ分離する。Unity Editorを使わない。

```text
┌───────────────────────────────────────────────────────────────────┐
│ Project / Target / Run / Pause / Step / Capture / Replay / Reload │
├───────────────┬───────────────────────────────┬───────────────────┤
│ Hierarchy     │ GameView                      │ Inspector         │
│ Entity検索    │ Color / Depth / Object ID     │ 保存値/実行値     │
│ Session       │ Left/Right Eye                │ Unit / LastWriter │
│ Build/Epoch   │ Frame / Tick / Interpolation  │ Source / Changes  │
├───────────────┴───────────────────────────────┴───────────────────┤
│ Tests / Logs / CPU-GPU / RenderGraph / Physics / Neural / Diff     │
└───────────────────────────────────────────────────────────────────┘
```

最初は固定レイアウトC# UIでよい。Full Scene View、Docking、Timelineの完成をGameViewの前提にしない。local frame転送は縮小Readback＋IPCから始め、共有GPU Textureは必要になってから最適化する。

### FrameBundle

sourceRevision、buildHash、assetHash、runId、simEpoch、renderEpoch、physicsTick、renderFrame、補間率、camera/view、XR predicted time、画像、State、Diagnostics、Timingを対応付ける。取得できない項目はnull＋理由。画像と別版Stateをつなげない。

Quest Remoteはアプリが描いたeye/mirrorを対象にする。HMD最終合成やpassthroughまで自動的に取得できるとはしない。認証したDebug接続とTelemetry/Frame/Artifact channelを分ける。

OpenXRは予測時刻とフレーム提出のLifecycleを持つため、PauseはSimulationを止めてもHMD追従とFrame loopを維持する設計にする。[S13]

---

## 16. Asset・ゲーム基盤

Source Asset＋Importer版＋Settings＋Dependenciesから生成物を識別する。Shader/model compilerもlockし、全targetで同じ出力になるかではなく、各targetの再現可能な変換を追跡する。

物理用Meshは固定したCooking版と量子化規則で生成し、同じcooked assetを再利用する。各端末で適当にfloatからcookし直さない。

小型ゲームを完成させるために、Scene遷移、Prefab/override、入力binding、Camera、Audio、最低限UI、save/migration、project templateをv1へ含める。これらを外すと、エンジン試験場は作れてもゲーム制作環境は完成しない。

---

## 17. 完成を測る指標

以下は**提案する内部目標**であり、実測性能や外部規格の保証ではない。W12の基準値取得後、変更は理由を記録する。

|領域|受入の考え方|
|---|---|
|LLM課題|未公開30課題程度を用意し、同一モデル/予算/条件で成功率・介入時間を測る。初期目標80%以上。母数と失敗を公開|
|検索|固定100k LOC程度のfixtureでwarm query p95 1秒以内を目標。結果に実Revisionと参照範囲|
|Context効率|同じ課題で無制限dumpと比較し、成功率を落とさずtoken/探索回数を減らす|
|Reload|W28で100回更新し、State保持・リーク・失敗復帰を確認|
|決定性|認証matrixの全suiteでcanonical State hash一致。妥当性試験は別|
|Log負荷|既定診断ON/OFFを比較し、CPU overhead 5%以内を初期目標。lossは明示|
|GameView|同じBuildとStateの実画像。Runner crash後にConsoleとArtifactが残る|
|Quest|固定Scene/解像度/品質でwarmup後30分のframe timing・miss・thermalを測る|
|ML描画|CPU参照誤差・holdout画質・GPU時間・memory・fallbackを同時評価|
|実用性|新規ゲームがEngine内部patchなしで開始→clear/save→再開まで動く|

Questの72Hzは1フレーム約13.89ms。CPUとGPUは単純加算しない。アプリのCPU/GPU時間に加えて提出Frame、Miss、安定性を測る。許容負荷は固定sceneで定義し、「あらゆるゲームで72FPS」などとしない。

LLM成功率には、特定Scene専用の裏パッチ、テスト基準の緩和、入力の直接書換えによるcheatを含めない。成功だけを選別せず実行回数と失敗理由を残す。

---

## 18. 完成までの工程・人間時間

|工程|週|人間時間の計画|主要なリスク|
|---|---:|---:|---|
|成立性|1〜4|80|数値・Host・SDK|
|核とGameView|5〜12|160|契約過大化、初期GPU|
|検索・診断|13〜20|160|stale index、ログ量|
|Reload|21〜28|160|State移行、ALC、GPU寿命|
|決定論物理|29〜48|400|精度、安定性、クロスCPU|
|Platform|49〜64|320|Android/Quest/Apple/ABI|
|描画・ゲーム基盤|65〜76|240|機能統合、性能|
|機械学習描画|77〜88|240|モデル、品質、GPU差|
|Beta化|89〜100|240|外部利用、診断、安全性|
|Release|101〜104|80|clean build、対応matrix|
|**基本計画**|**104週**|**2,080時間**|未計測の見積もり|
|**リスク予備**|**追加26週**|**520時間**|特定機能へ先に使い切らない|

作業時間はAgentの自律実行時間ではなく、人間の設計・指示・レビュー・解析・実機・統合の予算。各工程はAgent実装と人間検証の繰り返しを含む。人間の作業時間は過去の会話で確定していないため、週20時間は計画の仮定である。

|人間の投入時間|2,080〜2,600時間の単純換算|注意|
|---|---:|---|
|10時間/週|208〜260週、約48〜60か月|Agentが動いても判断待ちが律速|
|20時間/週|104〜130週、約24〜30か月|本計画の基準|
|30時間/週|約70〜87週、約16〜20か月|依存関係/試験/SDK待ちによりこの通り短縮できるとは限らない|

以前の数週間MVPや6〜10か月Alphaとは完成範囲が異なる。今回は独自の強い決定性、ホットリロード/移行の受入、指定マルチプラットフォーム、実ML描画、外部利用可能なSDKまで含める。

W48の物理が未達なら8〜24週の追加を再見積もりする。Runtimeやモデル由来の大きなブロッカーが重なれば26週を超える。将来のモデル性能向上による自動短縮は予定に織り込まない。

---

## 19. 最初の12週間の詳細

|週|主要成果|最低受入|
|---:|---|---|
|1|SDK/依存lock、要件、CI、実機/署名棚卸し|CoreCLRとDesktop AOTの空アプリを実行|
|2|固定小数点候補・raw test・ARM64比較|数値結果、精度、性能を記録|
|3|C# Vulkan最小表示、Code/Shader更新実験|実画像・Build証拠、更新可能範囲を確認|
|4|Android/Quest/iOS Host canary、数値採否|成否を明示したmatrixとADR|
|5|ID、Schema、JSONC、Revision|不正入力を構造化エラーで拒否|
|6|最小ECS、固定Tick、RNG/入力|Headlessの同一入力再実行|
|7|CLI、共通Command、Dry Run/差分|競合・不正Patch・部分更新を拒否|
|8|GameView、Pause/Step、Inspector最小|CLI変更が実画面で確認できる|
|9|Component生成器とAOT登録|生成元との対応、AOTでserialize|
|10|Authoring/Runtime状態の分離|実験変更が無断保存されない|
|11|最初の小型ゲーム＋Scenario|失敗→修正→成功→復元を同じ入力で確認|
|12|LLMに一巡させる評価|3種類以上のタスクと介入/時間/tokenの基準値|

**W1から大規模ECS/Rendererを並列に作らせない。W8の可視確認とW12の開発ループを最初の製品成果にする。**

W13〜W104も一週ずつ、作業・受入・依存を別紙に記載している。後半を今から固定納期として扱わず、4週ごとに再評価する。

---

## 20. 週次運用とLLMの役割

### 20.1 一週間の20時間

|活動|時間|
|---|---:|
|仕様・タスク分割・Agent指示|3|
|実装レビュー・必要な手修正|6|
|自動試験・実機・不具合解析|6|
|統合・CI・依存更新|3|
|文書・評価・次週計画|2|

曜日や時刻は固定しない。勤務・家庭の都合に合わせ、実機検証の連続した時間を確保する。4週間ごとに、計画と実績の人間時間、再作業率、未解決リスクから次の4週間を調整する。

### 20.2 Agent構成

人間はProduct/Architecture/受入責任者。統合用セッションを一つ、実装worktreeを最大二つ、必要な時だけ独立レビューを置く。モデル名は固定依存にせず、各runで実際のモデル識別子を記録する。Astraでも将来モデルでも同じ検証経路を使う。

共有契約（FieldId、数値、Snapshot、GPU lifetime、Debug Protocol）は統合担当のみ変更可能にする。GPU実機とQuestは排他ジョブにし、Agentが同時にinstall/起動/測定しない。

Codexの公式ガイドでも、明確なgoal/context/constraints/done条件、短いAGENTS.md、テストとレビューが案内されている。[S14] 本計画ではその運用を受入Artifactまで具体化する。Agentの数を増やした分だけ速くなるとは仮定しない。

### 20.3 Agentの作業完了条件

```text
Commit ID
+ Build manifest
+ 実行した受入試験
+ FrameBundle / Trace / determinism report等の証拠
+ 変更した公開契約
+ 既知の問題
+ 次の担当者向けの短い引継ぎ
```

「実装しました」という文だけでは完了ではない。テスト基準・画像baseline・性能予算を自分の実装に合わせて変更するPRは別承認。サンプルだけ通すhardcodeを禁じる。

### 20.4 AGENTS.mdの核

```text
Goal: C# LLM-first native game engine, not a hackathon demo.
Do not add Unity/Unreal/Three.js as a host.
Engine-owned CPU code and authoritative physics are C#.
All persisted editor changes go through the common command layer.
Do not feed rendering/ML floating-point output directly into deterministic state.
Every query/capture identifies its source/build/runtime revision.
Do not weaken acceptance tests or baselines without separate approval.
AOT builds must be executed, not merely compiled.
Unsupported platform features must fail explicitly or use a declared fallback.
Never claim a task finished without the required execution artifacts.
```

具体的なコマンドは実装と同時に追記し、存在しないコマンドを使えると書かない。

---

## 21. リスクと中止ではなく再設計の判断

|リスク|早期検出|対応|
|---|---|---|
|固定小数点が遅い/不安定|W2/W4の数値試験、W37以降Solver|数値形式、範囲、反復、データ配置を再設計。float置換を隠さない|
|物理の精度/決定性を混同|妥当性とraw hashを別CI|同じ誤りを繰返すだけのSolverを合格にしない|
|Android NativeAOT未成熟|W4と月次canary|CoreCLR検証経路、AOT別対応表。正式対応日は外部依存|
|C# Native Hostが成立しない|W4、W49|Binding/SDK/Host設計の再評価。手書きC++追加は要求変更として承認|
|Code Reloadで参照が残る|W24〜W28の連続試験|State分離、timeout、再起動復元|
|ECS/Rendererを作り込みすぎる|W8/W12の可視・Agent gate|単純実装へ戻し、公開契約を守る|
|ログが性能・tokenを圧迫|W17/W20/W96|集計、対象限定trace、lossの明示、Context上限|
|MLが実用的でない|W77/W78の基準評価|モデルを縮小/再選定。非NN経路を残し効果を誇張しない|
|2年先のSDK/モデル変化|四半期互換試験|version lockと計画的更新。新機能の追随を常時主工程にしない|
|一人で統合不能|毎週の仕掛り量・再作業率|実装並行数を減らし、受入と統合を優先|

---

## 22. v1.0の最終受入

以下を満たした段階を完成とする。

1. 他の開発者がTemplateから小型ゲームを作り、Engine内部patchなしで配布できる。
2. Windows/macOS/Linux/指定Android/iOS/Questの、公開した必須matrixを実機で検証している。
3. CoreCLR開発実行とNativeAOT対応Targetの配布実行を同じlogicから生成できる。実験Targetは実験と明示する。
4. 物理/Gameplayの正規Stateが、宣言したSimulation仕様・入力・認証Targetでbit一致し、Snapshot再開も一致する。
5. LLMが検索、変更、ビルド、実行、画像/状態/Trace確認、不具合再現を完了できる。
6. Data/Asset/Code変更について、反映、非対応判定、移行、再起動復元が実際に機能する。
7. 実際の学習済みモデル1系統がGPU描画へ統合され、品質/時間/メモリ/代替経路を比較できる。
8. GameView、構造化ログ、診断、配布手順、依存情報、known issuesが使用可能である。

Android NativeAOTの正式対応が必須という別条件を追加する場合、この計画の終点はその外部条件待ちになり得る。実験的成功と製品サポートは区別する。逆に、その条件を将来へ分けても、Android/Questそのものの実機動作はv1必須から削らない。

---

## 23. v2以降へ残すもの

C# GPU DSL、D3D12、高度なNeural Material/Texture/Radiance Cache、vendor SDK、広範なScene Editor、ネットワークrollbackサービス、複雑な物理形状や布/流体、学習用並列Worldの大規模化はv1の証拠が揃ってから追加する。

完成後の発展は「機能を増やすこと」だけでなく、検索時間、LLM介入工数、再現成功率、Reload時間、実機不具合の特定時間を改善することにも置く。

---

## 24. 一次資料と技術判断の根拠

以下は2026-09-30に参照した公開一次資料。仕様・工数表そのものは本提案の設計判断であり、各社がこのエンジンの実現や納期を保証しているわけではない。将来週で採用するSDK/ライブラリは改めて確認する。

- **[S1] BEPU Docs — Questions and Answers / Determinism.** 同一機と異なるCPUでの決定性の区別。 https://docs.bepuphysics.com/QuestionsAndAnswers.html
- **[S2] Photon Quantum — Fixed Point.** 固定小数点、raw値、変換、overflow、精度の設計例。ページに版更新上の注意があるため、現在版SDKの詳細としてではなく設計参考として利用。 https://doc.photonengine.com/quantum/v3/manual/quantum-ecs/fixed-point
- **[S3] Microsoft — Supported code changes.** Hot Reload/Edit and Continueの制約。 https://learn.microsoft.com/en-us/visualstudio/debugger/supported-code-changes-csharp?view=vs-2022
- **[S4] Microsoft — Assembly unloadability.** collectible ALCと協調的アンロード。 https://learn.microsoft.com/en-us/dotnet/standard/assembly/unloadability
- **[S5] Microsoft — Native AOT overview.** 動的ロード/コード生成制約、debug情報、Target。 https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/
- **[S6] Microsoft — .NET support policy.** 安定版/RC/サポート期間。 https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core
- **[S7] Microsoft — Roslyn SDK.** Compiler構文/意味API。 https://learn.microsoft.com/en-us/dotnet/csharp/roslyn-sdk/
- **[S8] Microsoft — CoreCLR Progress and Mono Timeline for .NET MAUI.** 2026-07-14公開。モバイルRuntime進捗。 https://devblogs.microsoft.com/dotnet/coreclr-progress-and-mono-timeline-dotnet-maui/
- **[S9] Microsoft — XA1040.** Android NativeAOTの実験状態。 https://learn.microsoft.com/en-us/dotnet/android/messages/xa1040
- **[S10] Microsoft — Native AOT for iOS-like platforms.** .NET 9以降の対応。 https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/ios-like-platforms/
- **[S11] Slang — Introduction.** module、reflection、targetと責務。 https://shader-slang.org/slang/user-guide/introduction
- **[S12] Khronos — VK_KHR_cooperative_matrix.** 行列演算機能の設計。 https://docs.vulkan.org/features/latest/features/proposals/VK_KHR_cooperative_matrix.html
- **[S13] Khronos — OpenXR Lifecycle.** 予測表示時刻とFrame loop。 https://docs.vulkan.org/tutorial/latest/OpenXR_Vulkan_Spatial_Computing/05_Predictive_Frame_Loop/02_xr_lifecycle.html
- **[S14] OpenAI — Codex best practices.** Context、AGENTS、タスク境界、検証。 https://developers.openai.com/codex/learn/best-practices

過去の会話添付設計書との位置づけ：本書は `CSharp_LLM_First_Game_Engine_Design.md` および `CSharp_LLM_Engine_Astra_Spec_and_Estimate_2026-09-05.md` を長期製品向けに再構成した新計画。100時間版やThree.js版とは別計画であり、過去資料を上書きしていない。
