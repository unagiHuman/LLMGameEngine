# JS backend の作業予定

2026-12-18 Claude。ユーザー指示「その三つも作業予定にいれてもらえる？」。J8（取り込みの準備）の後に行う 3 つの作業を、順番と範囲だけ決めて置く。各作業の詳しい作業指示（`plans/js-backend-*-jN-workorder.md`）は、着手の前に書く。この文書は実行の許可ではない。

## ここまで（済）

| 段階 | 内容 | 結果・報告 |
|---|---|---|
| J1 | V8（libnode）を CoreCLR・NativeAOT に組み込む | 合格（`artifacts/js-backend/j1`） |
| J2 | WebGL2 の命令を Vulkan で実行し、Chrome と比べる | 合格（`j2/`） |
| J3・J3b | engine の device と窓へ統合、1 frame 全体を JS 側で描く、SPIR-V の cache | 合格（`j3/`、`j3b/`） |
| J4 | A の鹿を改変せずに動かす | 9 視点が Chrome とほぼ同じ、目隠し判定 4 対 5（`j4/`） |
| J5 | C# の ECS を正本にして three.js へ描く | 行列一致、確保 0 B、決定論一致。接触ありの物理は止まる（`j5/`） |
| J6 | 鹿の GPU の速さ | 描画は Chrome と同程度。差は提示の中断（`j6/`） |
| J7 | 提示の方式（F1 同じ device／F2 DXGI flip）、窓に合わせた出力、GPU2 の揺れ | 選べる形で入れた。既定は不変（`j7/`） |
| J8 | J3〜J7 を engine へ取り込む | 済。2026-12-18 `engine` に `e2007116` で merge・push、SDK `20261218-004320-e200711` を公開（`j8/`） |
| J11 | 物理：箱の接触で止まる・Step が遅い | J11・J11b 済（`codex/physics-j11` 0c7aa7c8、2026-12-19 統合：engine `4ad040ee`、SDK `20261218-191839-4ad040e`）。角速度は 16 rad/s へ切り詰めて止まらなくなった（案 A、ユーザー決定）。既定の積み箱は次に接触の残差（`DYNAMICS_CONTACT_RESIDUAL`、tick 70〜180）で止まる。水平な箱は opt-in の `StepWithBoxFaces` で 600 tick。床に 3,000 個で 1 tick 約 1.2 s（`artifacts/physics-j11b/report.md`）。案 A′（残差の持ち越し）の J11c は作業指示 `plans/physics-contact-residual-j11c-workorder.md` を書いたが、ユーザーの提案で着手直後に止めた（変更なし）。solver の作り直しの調査（`plans/physics-solver-redesign-survey.md`）の結果を見てから決める |

## 判断待ちの順番（2026-12-19 ユーザー「判断待ちのは優先順位順にこなしていって」、Claude が決めた順）
1. **SoftStep S3**（眠り・island、body の増減、`SoftRigidSession`、E2 を接触ありで）：作業指示 `plans/physics-softstep-s3-workorder.md`、SoftStep の Opus session、branch `codex/physics-soft-s3`。今の物理が積み箱で止まるのが、ゲームを作る時の一番大きな詰まりなので先頭。
2. **J9b-1**（`fetch`・`Blob`・`ImageBitmap`・`GLTFLoader`・Canvas 2D の文字・mouse 事件・窓の focus）：作業指示 `plans/js-backend-browser-parts-j9b1-workorder.md`、worktree engine-js、branch `codex/js-j9b`。Codex で始めたが、ユーザー「codexは今使わないで、opus5.5でよろ」で止め、Opus 5.5 の session（js-j9b）へ移した（J9b-2 も同じ session で続ける）。1 と file が重ならないので並べる。
3. **J9b-2**（three.js の公式の例 20 本前後で、そのまま動く割合を測る）：download は同日ユーザー「よいよ」で承認、Claude が取得（`games/three-r174-examples`、r174 `c6620cee`、22 本・71 file・26 MB、repository の外）。作業指示 `plans/js-backend-threejs-examples-j9b2-workorder.md`、J9b-1 の後に同じ branch で。
4. **J15**（普通の three.js の重さの測定）：J9b-1 の後。
5. **SoftStep S4**（SoA／SIMD・彩色・並列、数千個の 64 Hz）：S3 の後。
6. **J10**（engine 自身の描画を窓に合わせる）：J15 の後。
7. **J13**（群衆）：J9b と S3 の後、最後。
各段は統合（`engine` へ merge・push・SDK の公開）まで行う。
- **1・2・3 済（2026-12-19）**：S3（`artifacts/physics-soft/s3/report.md`、9 基準中 8 合格。転がり抵抗 0 の球が眠らない 1 つは不合格のまま。全部眠った 3,000 個で 1 tick 0.002 ms、E2 を接触ありで 600 tick・1 tick 53.5 ms）と J9b（`artifacts/js-j9b/report.md`・`j9b2/report.md`、例 22 本中 20 本がそのまま動き Chrome と同じ絵。Draco と pointer lock は名前を出して止める）を 1 回で統合：engine `5903d9cb`、SDK `20261219-014502-5903d9c`。回帰・skeleton・game-three・確保・速さ 0、replay 114/114、IR 280/280、js-ecs-fast・js-three の画像は前と同じ byte。次の部品の案は pointer lock（半日）、Worker＋wasm の decoder（1 日）。
- **4・5 着手（2026-12-19）**：J15 `plans/js-backend-plain-threejs-cost-j15-workorder.md`（js-j9b の session）、S4 `plans/physics-softstep-s4-workorder.md`（SoftStep の session）。

## 次の 3 つ（この順。J8 の取り込みが `engine` に入ってから）

### J9：SDK・template への組み込み（JS backend をゲーム制作で使えるようにする）
- **J9a 済**（2026-12-18）：`engine` に `e1d04cc7` で merge・push、SDK `20261218-040558-e1d04cc` を公開。template js-three・js-ecs、SDK の JS の部品、dev の読み直し、見える HTML の UI（`artifacts/js-j9a/report.md`）。J9b は未着手。
- **目的**：公開 SDK で新しいゲームを作る時に、three.js の JS をそのまま使ったゲームを作り、build・実行・製品化（NativeAOT）できること。
- **決めた事**（2026-12-18 ユーザー）：
  - template は**両方**：JS だけのゲームと、C# の ECS ＋ JS の描画（J5 の bridge）。今の template は `EcsWorld` を使わず、POCO と JSON。
  - 見える HTML の UI（DOM の表示）は**範囲に入れる**。
  - libnode（`libnode.dll` 111 MiB。今の公開 SDK は 213 MB）は**中間の形**：JS の部分は SDK の一部として同じ版で一緒に公開する（別 module にしない）。ただし `libnode.dll` は SDK の中に複製せず、承認済みの NuGet package（`Microsoft.JavaScript.LibNode.win-x64` 26.3.27）からゲームの build 時に取る。JS を使わないゲームの製品には入れない。SDK の build の隔離された NuGet cache でこの形が通らなければ、「browser の部品は既定で入れない」と同じく、選んだ時だけ SDK に入れる形にする（J9 の最初に確かめる）。
- **まだ決める事**：
  - three.js の版（r174 固定か）と、`third_party` の配り方（license の表示を含む）。
- **範囲の候補**：
  - `new-game` の JS 用 template、`build-game` で JS と three.js を製品へ同梱、dev session での JS の保存→再読込（hot reload）。
  - SDK の docs：JS で書く時の入口、使える browser の機能の一覧（`spec/js-backend-browser-surface-v1.md`）と、使えない所の診断。
  - 見える HTML の UI（DOM の表示）：three.js の例や鹿の panel が使う程度の DOM・CSS を、engine の UI で描く。対応する範囲と、対応しない所の診断を `spec/js-backend-browser-surface-v1.md` に書く。
  - **ブラウザの部品を広げる**（2026-12-18 ユーザー「加えて」。普通の three.js のゲームが止まる所を先に埋める）：
    - 画像・model の読み込み：`<img>`／`Image`、`fetch`（file と相対 URL。network は使わない）、`createImageBitmap`／`ImageBitmap`、`Blob`／`URL.createObjectURL` の必要な範囲。`TextureLoader`、`GLTFLoader`（`.gltf`／`.glb`、埋め込みと外部の画像）、`CubeTextureLoader` が three.js を変えずに動くこと。PNG・JPEG の decode は engine 側（C#）で行い、新しい package は足さない（必要なら作業指示で判断を仰ぐ）。
    - 文字：Canvas 2D の `fillText`／`strokeText`／`measureText`／`font`。font の扱い（OS の font を読むか、同梱の font か）と Chrome と違う所は spec に書く。
    - 入力：pointer から `mousedown`／`mouseup`／`mousemove`／`click`／`dblclick`／`contextmenu` を作る（Chrome と同じ順）。窓の `focus`／`blur`。文字入力と IME は範囲外（spec の「黙って違う所」に残す）。
    - 上に入らない部品（Web Audio、2 つ目の WebGL canvas など）は今まで通り名前を出して止める。
  - **three.js の例で測る**：three.js r174 の公式の例（`examples/*.html`）から 20 本前後を選び、そのまま動く割合を測る。
    - 選び方：texture・model の読み込み、文字、OrbitControls などの入力、後処理（EffectComposer）、影、instancing、skinning／animation を含むように選ぶ。WebGPU・WebXR・音の例は除く。選んだ一覧と理由を報告に残す。
    - 例の file（three.js の repository の物、MIT）は engine の repository に入れない。ローカルの外の場所に置き、使う版と hash を記録する。download が要るので、着手前にユーザーの了承を取る。
    - 各例について：動いた／止まった（止まった部品の名前）／動くが絵が違う、を表にする。動いた物は Chrome（同じ大きさ・DPR 1）と画像を並べ、目で見た差を書く。
    - 止まった物の原因を部品ごとに数え、次に足す部品の順を決める材料にする。
- **確認**：公開 SDK から作った新しいゲームで、鹿相当の場面が CoreCLR・NativeAOT の製品で動くこと。SDK の既定の build（browser の部品なし）の大きさと時間が、JS を使わないゲームで変わらないこと。three.js の例 20 本前後の「そのまま動く割合」と、止まった部品の一覧。
- **分け方**：作業が大きいので、J9a（SDK・template・HTML の UI）と J9b（部品を広げる・例で測る）に分けて作業指示を書く。J9b は J9a の template を使わずに sample で進められるので、並べてもよい（同じ file を触らない範囲で）。

### J10：engine 自身の描画を窓の大きさに合わせる
- **目的**：C# の描画（Forward、Engine.Three）も、描く大きさを窓の client × DPR に合わせられること。大きい画面で絵が引き伸ばされないこと。
- **今**：画面へ出す経路は描画の解像度を 1920×1080 以下の 16:9 に限る（`ForwardRenderer.cs` の検査、spec `input-actions-window-v1.md`）。J7 で JS backend の経路だけ `WindowOutputSize.FollowClient` で窓に合わせられるようにした。engine の Forward は診断で止まる。
- **範囲の候補**：
  - 中間 target・History・影・後処理（SSGI、Bloom、FSR などの内部倍率）を、出力の大きさに追従させる。
  - 大きさの上限は device の能力と DeviceBudget で決める（engine 独自の固定値を足さない。`three-limits-match-threejs` の方針）。
  - 大きさを替える時の資源の作り直し・回収と、失敗時に旧い大きさで描き続けること。
  - Engine.Three の `setSize`・`setPixelRatio` が Three.js と同じ意味になること。
- **確認**：代表の scene を 1280×720・1920×1080・2560×1440 相当（DPR の上書き）で、近景・遠景の画像と GPU 時間・メモリ。既定（1920×1080 固定）の画像は byte 一致のまま。

### J11：engine の物理（接触で止まる・Step が遅い）
- **目的**：箱を床に落とし積む程度の接触で物理が止まらないこと。多数の body の Step を実用の速さにすること。
- **今**（J5 の報告の「E2 の物理」）：
  - 床と箱・箱どうしの接触があると、どの設定でも tick 58〜123 で `RIGID_ANGULAR_SPEED` か `DYNAMICS_CONTACT_RESIDUAL` で止まる（重力・摩擦・形・落下の高さ・生まれる場所を変えても同じ）。
  - 接触なしでも、Step は 364 個で約 18 ms、3,640 個で約 217 ms。64 Hz（約 15.6 ms）に届かない。AGENTS.md の物理の「長期 64Hz は未達」とも関わる。
  - `EcsPhysicsSession` は始めた後に body を増やせないので、J5 は `MutableRigidSession` を使った。body の上限は 4096。
- **範囲の候補**：
  - 止まる原因の特定（検査の閾値が正しいか、接触の解き方が発散しているか）と修正。検査を緩めて止まらなくするのではなく、発散の原因を直す。
  - Step の時間の内訳（広域判定・接触・解く・積分）を測り、大きい順に直す。
  - `EcsPhysicsSession` で body を増減できるようにするか。
- **確認**：J5 の E2 を接触ありで 600 tick 止まらずに動くこと、決定論（`Save()` の hash）、物理の既存の回帰。速さの目標は作業指示で決める。
- 物理の担当範囲（`plans/history/physics.md`、進捗文書）と重ならないかを着手前に確かめる。

### J12：C# の ECS で大量のオブジェクトを動かし、three.js で描く（測定）
2026-12-18 ユーザー「よろしく」。作業指示は `plans/js-backend-ecs-scale-j12-workorder.md`。
- **目的**：「ブラウザの three.js では JS で動かすのが難しい量を、C# の ECS で動かして three.js で描ける」かを数字で確かめる。
- **今**（J5）：つなぎは 3,640 個で表 0.27 ms・行列 0.06 ms・確保 0 B、描画側の合計は約 3.6 ms／frame。物理なしの ECS で 1 万個を超える数は測っていない。Chrome の three.js が JS で同じ動きをした場合との比較もない。
- **範囲**：物理なしの ECS の system（群れなど）で 1 万・5 万・10 万個。engine＋ECS と Chrome の three.js（JS で同じ動き）を、tick・frame・GPU の時間で比べる。詰まった所（行列の転送、画面外の描画、ECS の Step）を特定する。高速化は別の作業。
- 物理（J11）は使わない。

### J13：群衆（ECS で動きとアニメーションを持ち、three.js で多数の骨入りの model を描く）
2026-12-18 ユーザー「アニメーションも ECS にして、群衆が表現できると素敵」。作業指示は J12 と J9b の結果を見てから書く。
- **目的**：数千〜数万の歩く・走るキャラクターを、C# の ECS で決定論的に動かし（移動とアニメーションの状態）、three.js で描く。
- **形（案）**：
  - ECS：移動（目的地へ向かい、近い者を避ける。一様格子で近傍を探す）と、アニメーションの状態（clip、再生位置、速さ、crossfade の相手と重み）を component に持ち、tick で進める。移動の速さで Walk／Run を選ぶ。状態は Save に入り、replay で一致する。engine の `GltfAnimationMixer` の規則（clip の長さ、crossfade）に合わせる。
  - bridge：行列に加えて、kind ごとの「instance ごとの数値」（clip、再生位置、crossfade の相手・重み）を共有メモリで渡す道を足す（v1 は行列だけ）。
  - three.js：three.js は `SkinnedMesh` を instancing できないので、読み込み時に clip ごとの骨の行列を texture に焼き（three.js の `AnimationMixer` で標本を取る）、1 つの `InstancedMesh` で描く。頂点 shader は instance の数値でその texture を読む（three.js の `onBeforeCompile`。three.js 自身は変えない）。
  - 参考の比較：three.js の普通の書き方（1 体ずつ `SkinnedMesh`＋`AnimationMixer`）が何体で 60 fps を割るか。Chrome で同じ群衆を JS で動かした場合。
- **model**：engine にある Khronos の Fox（`assets/models/fox/Fox.glb`、Survey／Walk／Run、CC0／CC BY 4.0、表記あり）。新しい download なし。
- **前提**：`GLTFLoader` と glb の中の画像を読むため J9b（画像・model の読み込み）の後。数の上限と詰まる所は J12 の結果を使う。
- **確認**：1,000・1 万・5 万体（届く所まで）で tick・frame・GPU の時間、近景で骨の動きと足の滑り、遠景で群れの見え方。決定論（`Save()` の hash）。

### J14：ECS の速い道（大量の entity を毎 tick 動かす）
2026-12-18 ユーザー「J14 に入れて」「それでよい」。作業指示 `plans/ecs-fast-path-j14-workorder.md`。**済**（2026-12-18）：10 万体 6 thread 12.5 ms／tick、64 Hz は約 12 万体まで（`artifacts/ecs-fast/j14/report.md`）。SoftStep S0〜S2 と一緒に `engine` の `319a7468` へ統合・push、SDK `20261218-053834-319a746` を公開。ただし速い道の project はまだ SDK に入っていない（ゲームから使うには SDK・template への組み込みが要る）。SoftMath と数の規則を共有の project へ移すのも残り。→ **J14b**（2026-12-18 ユーザー「始めて」）：作業指示 `plans/sdk-fast-soft-j14b-workorder.md`（共有の数の project、SDK の部品、template `js-ecs-fast`、docs `ecs-fast.md`・`softstep.md`）。**済**（2026-12-18）：`engine` の `d89cbccb` に統合・push、SDK `20261218-064449-d89cbcc` を公開（`artifacts/sdk-fast-soft/report.md`）。
- **目的**：C# の ECS（`EcsWorld` の system）で、数万〜10 万の entity を決定論のまま毎 tick 動かし、64 Hz に近づける。J13（群衆）の前提。
- **今**（J12 の途中の値、群れの動き、1 tick の中央値）：engine の ECS は 1 万個 27.8 ms・5 万 144.9 ms・10 万 303.3 ms。Chrome の JS は同じ動きで 6.0・37.4・80.6 ms（engine が約 4〜5 倍遅い）。1 万個の内訳は、群れの計算 5.3 ms に対し、system の呼び出しの仕組み 6.8 ms、行の読み書き（`setNumericRows` など）、残りが未分解。描く側（bridge＋three.js）は 10 万個で 1 frame 2.7 ms と Chrome と同等。
- **論点**（J12 の報告で確かめる）：行の読み書きと system の呼び出しの重さ、Q32.32 の固定小数点の費用、まとまった配列を直接・SIMD・並列で回す道（SoftStep と同じ float32＋機種をまたぐ決定論の規則を使うか）、Save・replay・決定論の契約をどう保つか、既存の ECS の API・保存を変えずに並べて置けるか。
- **確認**：J12 の群れの場面で 1 万・5 万・10 万個の tick の時間、決定論（CoreCLR／NativeAOT、Save→Load の継続）。既存の ECS の Save・試験は変えない。
- **順番**：J12 の後、J13 の前。SoftStep（物理の作り直し）と数の規則・検査台を共有できるかを作業指示の時に決める。

### J15：普通の three.js のまま、裏で ECS が肩代わりする（まず測定）
2026-12-18 ユーザー「J15 に入れて」。LLM は普通の three.js（`Mesh`・`Object3D`・`animate()` のロジック）で書き、エンジンが裏で ECS を使って重さと決定論を肩代わりする。LLM に新しい書き方を覚えさせない。前に Claude が出した「JS から書く ECS」（JS の system を C# の ECS の列の上で回す）は、LLM に ECS の書き方を求めるので、こちらを先に見る。
- **肩代わりできる見込みの物**：
  - 物の位置と描画：`Object3D` の位置・回転を ECS の列に写し、行列の計算、画面外の除外、同じ形・材質の物を 1 draw にまとめる事を C# が並列で行う（three.js を書き換えずに WebGL の段でまとめる道もある）。
  - 時間と乱数：`requestAnimationFrame` の時刻・`Math.random` を固定の tick・種つきの乱数にし、同じ入力から同じ絵にする。
  - LLM が知っている形の部品：よく使われる JS の物理ライブラリと同じ形の API を、裏で SoftStep が動かす（`Engine.Three` と同じ考え方。外部の code は写さない）。
- **肩代わりできない物**：`animate()` の中の任意のゲームのロジック（自動で ECS の system にして並列にはできない。JS の 1 thread のまま）。JS の変数の状態の Save・Load、読み直し後の状態の継続。
- **まず測る**：素直に書いた three.js のゲーム（物を 1 個ずつ `Mesh` にする、`animate()` で動かす）を、物の数 1 千・1 万・5 万で、engine と Chrome で走らせ、1 frame の時間を JS のロジック、three.js の走査（`updateMatrixWorld`・描く物の一覧・並べ替え）、draw の回数と GPU に分ける。どの肩代わりが効くかを数で決めてから作る。
- **順番**：J14b の後。J13（群衆）とは独立。作業指示はまだ書いていない。
- **論点（追加）**：時間・乱数をエンジンが決めれば、状態を保存する代わりに入力の記録を早送りで流し直して、読み直しの後も同じ場面へ戻せる（長く遊ぶほど戻すのに時間がかかる。code を変えた所より前の動きが変われば着く場面も変わる）。
- **後で（ユーザー 2026-12-18「後で」）**：JS で書いた重い所を、C# の system へ書き換える道。実行中に自動で訳すのは無理（型が決まらない、何を読み書きするか前もって分からない）。代わりに build の時に、測って重い関数を見つけ、決まった形（数の列を回す loop）なら道具が、そうでなければ LLM が C# の system に書き換える。決定論があるので、書き換える前と後の結果を tick ごとに比べて同じことを確かめられる。JS 側の呼び出しはそのまま残す。J15 の測定で、ロジックの重さが問題になると分かってから考える。

### J16：魚群デモ（Three.js の見た目のまま、群れを C# の ECS で動かす）
2026-12-18 ユーザー「Three.jsで作成した魚群をThree.js+ECSデモとして使いたい」「ないですので、作ることになります」「今すぐ始める」。
- **形**：見た目の JS（魚の形・くねりの shader・水中・光・操作）はブラウザ版と ECS 版で共通。群れの計算だけを差し替える（ブラウザ版は JS、ECS 版は C# の速い道）。同じ絵で、60 fps を保てる魚の数・決定論・Save を並べて見せる。オリジナル、外部の素材なし、`games/` の下のゲーム（engine の source に入れない）。
- **J16a（前半、着手 2026-12-18）**：ブラウザ版、Chrome での測定、ECS 版の設計。作業指示 `plans/fish-school-demo-j16a-workorder.md`。J14b と並行。
- **J16a 済**（2026-12-18）：ブラウザ版 `games/fish-school-web`、Chrome で 60 fps・64 tick/s は 2 万匹まで（3 万で tick 15.7 ms）、決定論一致。画質は未受理（大きい魚が丸すぎる、ひれ、角張った岩）。報告 `artifacts/fish-school/j16a/report.md`。
- **J16b 済**（2026-12-18）：engine の 2 点を `engine` の `9f7173c9` に統合・push、SDK `20261218-082655-9f7173c` を公開。ECS 版 `games/fish-school-ecs`。60 fps はブラウザ 2.5 万、ECS 6 thread 3 万・12 thread 5 万（64 tick/s は 10 万まで、50 ms の引っかかりは J17b）。環境光の不具合は J17a。見た目は未受理（`artifacts/fish-school/j16b/report.md`）。
- **J16b の作業指示**（`plans/fish-school-demo-j16b-workorder.md`、branch `codex/fish-j16b`、見た目の直しも含む）：ECS 版、engine に足す 2 点（魚ごとの追加の値を instance 属性へ渡す、ページから C# へ小数の入力を送る）。最終の数は J14b の後に測り直す。

- **J16c（着手 2026-12-18、作業指示 `plans/fish-school-look-j16c-workorder.md`）**：見た目を上げる。A 素材（BarramundiFish.glb CC0、Poly Haven の砂・岩 CC0）、B 絵作り（銀色・透けるひれ・色の抜け・粒・光の筋・bloom 等）、C 実写（Wikimedia Commons、6 枚・20 MB まで）と比べる。download はユーザー承認済み（2026-12-18）。J16 の session。

- **J16c 済**（2026-12-18）：水・魚・砂・岩を作り直し（素材 CC0、bloom、色の抜け、光の筋、粒、水面の窓）。engine の直し 3 件（`<img>`、GLSL ES 1.00、APP13 の JPEG）を `engine` の `373b72df` に統合・push、SDK `20261218-111625-373b72d` を公開、`games/fish-school-ecs` をこの SDK へ指し直した。画質は未受理（大きい魚が灰色の石像、形が Barramundi）。報告 `artifacts/fish-school/j16c/report.md`。
  - **未解決**：公開 SDK で build した ECS 版の 10 万匹・6 thread は p95 31〜40 ms・tick 中央 11.8〜16 ms。J16c・J17b が手元の SDK で測った値（p95 17.3 ms・tick 9.4 ms）より遅い。J16c の直しの有無では説明できない（直しの入った公開 SDK でも遅い）。調査（`artifacts/fish-school/slow-sdk/report.md`）：SDK・folder・exe 名の違いではなく、present が 60 Hz の vsync で待たなくなる時間帯に遅くなる（frame 中央 14 ms、present 中央 2〜9 ms、tick 12〜16 ms）。理由は未特定。次は `--stats` に present mode・画面・合成の状態を記録する。
- **J16d（着手 2026-12-18、作業指示 `plans/fish-school-hero-fish-j16d-workorder.md`）**：魚 1 匹（trevally）の質を上げる。J16 の session。
  - 結果（2026-12-18）：自作の trevally（`src/view/trevally.js`）と `?hero=1`。写真比較では未受理（頭が丸い玉、近景の鱗がモザイク、群れの中で灰色）。報告 `artifacts/fish-school/j16d/report.md`。
  - engine の直し 1 つ（alpha to coverage、`1ec757c1`）をユーザー指示で統合：engine `b3edfcc6`、SDK `20261218-121140-b3edfcc`。integrate 全 0・speedgate 0、js-ecs-fast ALL PASS・画像同 byte。
- **present の記録と既定の DxgiFlip（2026-12-18、ユーザー指示「A で進めて」）**：engine `6e40fe6a`、SDK `20261218-124422-6e40fe6`。--stats に presentation／presenter。JS のゲームの既定を DxgiFlip に（付けない時だけ RendererDevice へ戻し、記録する）。統合確認全 0、js-ecs-fast 同 byte。遅い回の主因は計算 thread の遅れ（tick 10→14〜18 ms）で、窓が後ろの時に多い。報告 `artifacts/fish-school/slow-sdk/report.md`。
- **省電力の減速を外す（2026-12-18、ユーザー指示「統合して」）**：engine `37b20a0a`、SDK `20261218-130808-37b20a0`。JS のゲームは起動時に自分の process の EcoQoS を外す（`--allow-power-throttling` で比較）。100k 魚群で半分の速さに落ちる回が 3／6 → 0／6。tick が 13〜15 ms に伸びる回は残る（原因未確認）。
- **J16f・TS-1（2026-12-19）**：J16f（海の写実、src/view のみ、game は git の外）。TS-1（隔離した Opus 5.5、TypeScript＋js-three、$26.78・89 分、1 万匹 60 fps）は J16f と目隠しで 9 対 1（左右を入れ替えて 2 回）。TS の型エラーは 1 件だけ（存在しない `Vector3.refract`）。報告 `artifacts/fish-school/ts1/report.md`。
- **shader の WebGL 規則（2026-12-19、ユーザー指示「エンジン側のバグは直してください」「統合して」）**：engine `b7b159f2`、SDK `20261218-182508-b7b159f`。J16e の engine の違い 2 件を、shaderc の SPIR-V に後から規則を当てて直した（`SpirvWebGlRules`）。(1) 初期化しない Function／Private 変数を 0 に（ANGLE と同じ。three.js の物理材質の iridescence の欄が不定値で NaN → 黒い点。再現 226 → 0）。(2) 浮動小数の演算すべてに NoContraction（driver の FMA 融合で float hash が場所により変わり、値ノイズに継ぎ目。再現で消えた）。integrate j16e すべて 0、js-ecs-fast ALL PASS（3 画素が 1 段違う）。fish-school-ecs を新 SDK へ切り替え、det 851592098a897399 は CoreCLR／NativeAOT × 1・6 thread で同じ、10 万匹 p95 18.0 ms。速さは fish 10 万匹・TS-1 4K で旧版と雑音の範囲（GPU 時間は単独では測っていない）。

### 魚群デモは TS 版で進める（2026-12-19 ユーザー「TS版で今後は進めます」）
- Qiita の紹介記事のデモとして、魚群は TS-1（`games/ts-fish-1`、TypeScript＋js-three、目隠しで J16f に 9 対 1）を元にする。J16f（`games/fish-school-web`／`fish-school-ecs`）の見た目の手直しはしない。音は優先度が低い。
- TS-1 の残る欠点：全体が青すぎる（砂も青）、魚が鱗の無い樹脂のよう、school の手前の魚の形が崩れる、default の群れが箱形。群れは JS（1 万匹）で、C# の ECS は使っていない。SDK は 37b20a0 の写し（`games/sdk-ts-1`）。

### J18：TS の記述のまま、重い loop を開発中に C# の ECS へ移す（2026-12-19 ユーザー「その形で開始してください」、記事にする）
- 設計と経緯 `plans/js-ts-offload-j18-design.md`、作業指示 `plans/js-ts-offload-j18-workorder.md`。題材は TS-1 の `school.ts`（変えない）。dev の命令 `offload add` で 1 回変換し、生成した C# は source に残す。TS が変わったら `JS_OFFLOAD_STALE` を出して JS に戻す。データは速い ECS の列、実行は `JobScheduler`、数の意味は JS。js-j9b の session、branch `codex/js-ts-offload`。
- J15 の結果（`artifacts/js-j15/report.md`、branch `codex/js-j15`、未統合）：一番重いのは three.js の物ごとの発行の JS。engine は Chrome の 2〜2.3 倍遅く、差は WebGL の呼び出しではなく three.js の JS 自体。原因の調査は J18 の後。

- **J18・S4・J15 統合（2026-12-19）**：engine `e8411f37`（候補 c6b929b7）、SDK `20261219-064254-e8411f3`。J18 は TS-1 を変えずに 60 fps 約 2 万→3 万匹、1 tick 2.8〜6.3 倍、JS と差 0（報告 `artifacts/js-ts-offload/report.md`、NativeAOT の offload は未確認）。統合で `dev-game.ps1` の `[switch]$Verify` と局所変数 `$verify` の衝突（大文字小文字を区別しない）を直した。S4 は E2 w6 16.2〜20.9 ms（目標未達、残りは古い ECS の `EcsComponent` の確保 約 9 MB/tick）→ S5（速い ECS の session、`plans/physics-softstep-s5-workorder.md`）。ユーザー「古いのは出来れば後で削除」：`SoftRigidSession` は S5 の後、古い ECS（`Engine.Simulation`、8 project が依存）は別に計画。J19（TS 版の見た目、`plans/fish-school-ts-look-j19-workorder.md`、games/ts-fish-2）を魚群の session で開始。

- **2026-12-19 夕方**：S5＋jobs0 統合（engine `194f5c86`、SDK `20261219-090225-194f5c8`）。J20（three.js が遅い原因は V8 ではなく `gl` の Proxy と辞書の object、直して Chrome の 1.02〜1.24 倍、`artifacts/js-v8-speed/report.md`）を統合：engine `f363fdda`、SDK `20261219-100854-f363fdd`。記事の撮影で見つかった engine の未対応：classic の `<script>`（`JS_GAME_CLASSIC_SCRIPT`）、`Element.title` の代入（getter のみ）。J21（C# 側の記録と提示、`plans/js-record-present-j21-workorder.md`）と記事の仕上げ（`plans/qiita-article-finish-workorder.md`、Qiita の session）を並行。J22（Web Audio、`plans/js-webaudio-j22-workorder.md`）は J21 の後（ユーザー「J21 の後で J22 を始めて」）。J19c（魚の頭と鱗を形で作る）は J19 に 8 対 0。

- **2026-12-19 夜**：J21（C# の記録と提示を JS と重ねる、60 fps の数 約 9 千→約 1.1 万、Chrome 約 1.3 万、`artifacts/js-record-present/report.md`）・J21b（古典的な script・反映属性・`:empty`、渓流が変更なしで動く、`artifacts/js-page-gaps/report.md`）・J22（Web Audio、three.js の音が JS を変えずに鳴る、Chrome の OfflineAudioContext と 13 試験一致、OGG は未対応、`artifacts/js-webaudio/report.md`、耳での確認は未）を統合：engine `72ee99d4`、SDK `20261219-134012-72ee99d`。古い公開 SDK 34 個を削除（ユーザー指示）。

- **2026-12-19 深夜**：mac-port（ユーザーが Mac で作った macOS 対応、three.js のゲームが Mac の窓で動く）を統合：engine `25cc1fad`、SDK `20261219-144318-25cc1fa`。JS ホストの Node-API の context の漏れ（Windows でも約 1.8 MB/秒）も直った。Mac の切り替えは Windows の build 検査に合わせて `'$(OS)'` に書き換え、手直し後の Mac の build は未確認。Mac の build 設定を 1 か所に集める整理は後（`artifacts/js-mac-port/report.md`）。

- **2026-12-20**：main を engine `25cc1fad` へ fast-forward（ユーザー承認）。ゲームのデモで足りない部品に着手（ユーザー「ゲームのデモで足りない部品にてをつけて」）：J23（pointer lock、Worker・WebAssembly、Draco・KTX2・Meshopt、続けて J10、`plans/js-demo-parts-j23-workorder.md`、JS の session、worktree engine-js）と J24（three.js から SoftStep を使う入口、cannon-es 等の形、`plans/js-physics-j24-workorder.md`、SoftStep の session、worktree engine-physics-soft）を並行。

- **2026-12-20 早朝**：J23・J24 を engine `4d26e449` に統合（候補 `5c765745`）、SDK `20261219-175820-4d26e44` を公開。
  - J23：pointer lock（Windows）、Worker と WebAssembly、three r174 の Draco・KTX2・Meshopt を変更なしで、BC の圧縮 texture、窓の per-monitor DPI と Engine.Three の `setSize`・`setPixelRatio`（報告 `artifacts/js-demo-parts/report.md`）。
  - J24：`'cannon-es'` を SoftStep へ向ける JS の物理（報告 `artifacts/js-physics/report.md`、仕様 `spec/js-physics-cannon-v1.md`）。本物の cannon-es との比較は未実施（手元に無い）。
  - 確認：integrate 全 0（game-three は 1 回目に開発セッションの `request.json` の共有違反で止まり、再実行で通過）、replay 114/114、IR 280/280、JS の雛形 2 つの画像は前と同じ byte、NativeAOT の js-three 製品 593 frame・16.67 ms・exit 0。

- **2026-12-20**：開発セッションの命令の file（`request.json` 等）が一瞬「使用中」になると受け手ごと落ちる不具合を直し、engine `4adf264e`、SDK `20261219-215937-4adf264` を公開（`eng/binary-sdk/dev-session.ps1` の `Invoke-ControlFileRetry`、共有違反だけ最大 5 秒再試行）。integrate 全 0、DLL の差 0。

- **2026-12-20**：J24b に着手（ユーザー「物理で足りないものを実装」）。衝突の filter と trigger、一斉に崩れる時の遅さ、円柱（`plans/js-physics-j24b-workorder.md`、SoftStep の session、`codex/js-physics-b`）。

- **2026-12-20**：J24b を engine `e059ae72` に統合（候補 `f6dded5a`）、SDK `20261220-010236-e059ae7` を公開。衝突の filter・trigger、1 万個の崩れの遅さ（CoreCLR の段階 JIT、`AggressiveOptimization` で最大 33.7 → 13〜14.6 ms、落ち着いた後は CoreCLR で約 5% 遅い）、`CANNON.Cylinder`。報告 `artifacts/js-physics/report-b.md`。integrate 全 0、DLL の差は物理の 2 つだけ、JS の雛形の画像は同じ byte、NativeAOT 製品 601 frame・exit 0。本物の cannon-es との比較は未実施。

- **2026-12-20**：main を engine `e059ae72` へ fast-forward（ユーザー承認）。J24c に着手（ユーザー「物理の残りをよろしく」、デモは別のスレッド）：崩れる間の遅い frame、`CANNON.ConvexPolyhedron`、球が眠らない・drop10k・P1flat Q6（`plans/js-physics-j24c-workorder.md`、`codex/js-physics-c`）。本物の cannon-es との比較は download の承認待ち。

- **2026-12-20**：J24c を engine `79da6b9a` に統合（候補 `98b64798`）、SDK `20261220-032836-79da6b9` を公開、main も同じ所へ fast-forward（ユーザー承認）。1 万個の崩れの frame p99 31.2 → 19.4〜19.7 ms、`CANNON.ConvexPolyhedron`（PHYSOFT3）、その場で回る球の転がり抵抗。未達：drop10k 43.0 ms（目標 15.6）、P1flat Q6 922（基準 950）。直すと全場面の hash が変わるので baseline 更新の判断待ち。報告 `artifacts/js-physics/report-c.md`。

- **2026-12-20**：ユーザー決定「よろしく」：drop10k と P1flat Q6 を直すため、SoftStep の決定論の baseline（全場面の hash）を更新してよい（基準は緩めない）。S6 に着手（`plans/physics-softstep-s6-workorder.md`、`codex/physics-soft-s6`）。

- **2026-12-20**：SoftStep S6 を engine `f476b449` に統合（候補 `8a4479a3`）、SDK `20261220-054146-f476b44` を公開。P1flat Q6 922 → 995/1000（合格）、drop10k 41.8 → 24.1 ms（6 worker、目標 15.6 ms は未達。次は solve のデータを field ごとの配列に詰め直して 4 点ずつ）、契約 ID s6（s4 の保存は option なしで止まる）、全場面の hash を更新（ユーザー決定）。報告 `artifacts/js-physics/report-s6.md`。

- **2026-12-20**：main を engine `f476b449` へ fast-forward（ユーザー承認）。S7 に着手（ユーザー「drop10k の速さもよろしく」、目標 6 worker で 15.6 ms、`plans/physics-softstep-s7-workorder.md`、`codex/physics-soft-s7`）。

- **2026-12-20**：Mac 側から入った SoftStep の凸多面体と箱のすり抜けの修正（`3cff2443`、engine `e6a68a98`・`d239eded`）を Windows で確認し、SDK `20261220-070113-d239ede` を公開。integrate 全 0（DLL の差は SoftStep だけ）、JS の雛形の画像は同じ byte、JS の物理の確認 75/75（NativeAOT）、デモの hash は既定 `bf17c150` 不変・凸多面体の場面 `651b2054` → `573b5fd3`、1 万個 p99 18.9 ms、SoftStep 回帰 36 OK（S6 の baseline）、自己試験全合格。

- **2026-12-20**：main を engine `d239eded` へ fast-forward（ユーザー承認）。片付け（ユーザー承認）：games の sdk-j24b・sdk-j24c・j24-demo・j24c-demo・s6b-*・s6p-* と公開 SDK 5 つ（4d26e44・4adf264・e059ae7・79da6b9・f476b44）を削除、デモの src は `artifacts/js-physics/demo-src-j24c/` に保存。J24d に着手（ユーザー「物理の修正は手をつけておいて」）：凸多面体の山が眠らない件、`Heightfield`・`Trimesh`、拘束は S7 の統合の後（`plans/physics-softstep-j24d-workorder.md`、新しい Opus の session、worktree engine-js、`codex/physics-soft-j24d`）。

- **2026-12-20**：J25（three.js をエンジンの中で Chrome に近づける：発行、uniform、5 万個の ring の溢れ、updateMatrixWorld。libnode の pointer compression は対象外）の作業指示 `plans/js-speed-j25-workorder.md`（ユーザー「始めて」）。実装の並行は 2 系統まで（S7・J24d が動いている）なので、S7 の統合の後に J21 の session で engine-physics-soft を使って始める。

- **2026-12-20**：ユーザー決定「外部向けの主な入口を、js-three にします。また、エンジンをインストールする bat を用意する必要がありますね」。J26（配布の手順、install.bat、js-three を主役にした文書、libnode と製品の license の表示）の作業指示 `plans/engine-distribution-j26-workorder.md`。実装の並行は 2 系統までのため、J25 との順番を決めてから始める。

- **2026-12-20**：順番はユーザー決定「J25 を先に」。S7 の統合の後に J25、J25（または J24d）が終わって枠が空いたら J26。

- **2026-12-20 夕方**：S7 統合（engine `edc2ca04`、SDK `20261220-090814-edc2ca0`）。drop10k 6 worker 24.1 → 約 15.0 ms（目標 15.6 ms）、hash は投機の距離 0.005 m だけで変わる（新基準 `artifacts/physics-soft/s7/baseline`）、契約 ID は s6。統合の確認：回帰全て 0、差は SoftStep の 4 file、JS template 画像一致、NativeAOT 製品 exit 0。merge の間に engine へ文書 3 commit が入ったため、候補の再利用ではなく作り直しで公開。Mac の Vector128 は未確認。J24d（段 1・2 済み：凸多面体・円柱の山が眠る、Heightfield・Trimesh、JS 87/87）に engine の取り込みと段 3 を依頼、J25 を J9b の session で開始（engine-physics-soft、`codex/js-speed-j25`）。

- **2026-12-20**：main を engine `edc2ca04`（S7 入り）へ fast-forward（ユーザー「進めて」）。

- **2026-12-20 夜**：J25 済（`codex/js-speed-j25` `b2877a57`、`artifacts/js-speed-j25/report.md`）。uniform の記録 135 → 103 ns／draw、5 万個の ring の溢れの写しを使い回して確保 8.4 MB → 16 KB／frame。gl.js は変えず（書き換え 2 案は速くならず）。場面 A の 60 fps の上限は約 1.15 万のまま、目標 1.2 万は未達：残る差は three.js の JS が libnode の V8 で遅いこと（gl 呼び出しは Chrome 以下、gl なしでも描画の段 9.9〜10.3 vs 7.3 ms）。J24d 段 3（joint：Point・Hinge＋motor・Distance・Lock、`2e8cbd15`）済、`_flush` の不具合を直してから J25 とまとめて統合。J26 を J9b の session で開始（engine-physics-soft、`codex/engine-distribution-j26`）。

- **2026-12-20 夜**：libnode の差し替えの見積もり（ユーザー「download してよい」、Electron v45.8.2、`artifacts/js-v8-speed/electron/report.md`）。場面 C のロジック 1 万個：node.exe 23.6 ms、Electron の Node（pointer compression 有効）17.7 ms、Chrome 17.8 ms。three.js の Object3D の bench は Electron の方が遅い（2.29 vs 1.91 ms、`rotate`）。自前の build（ClangCL の部品が要る）はユーザーの判断待ち。

- **2026-12-20 夜**：J24d（凸多面体の山の眠り、Heightfield・Trimesh、joint、cannon-es.js の _flush）と J25 を統合（engine `40070d75`、SDK `20261220-125235-40070d7`）。回帰全て 0、template 画像一致、物理の JS 検査 108/108（NativeAOT）。libnode の自前 build に着手（ユーザー「進める」「download してよい」）：今の libnode は Microsoft の v8-jsi（commit `18d52411`、Node 26.15＋未統合の埋め込み API `node_embedding_*`）なので、その source を `C:\Users\tiger\UnityProj\v8jsi\s` に取り、`--experimental-enable-pointer-compression`（sandbox なし）・Temporal なし・OpenSSL の asm なしで build。VS は 17.14＋ClangCL 19.1.5 にユーザーが更新。

- **2026-12-20 夜**：J26（外部配布）統合（engine `f19954e8`、SDK `20261220-132240-f19954e`）。`eng/package-engine-sdk.ps1`（配布 ZIP 約 401 MiB）、`install.bat`／`engine` 命令（new・dev・release・uninstall）、js-three を主役の README・QUICKSTART、libnode 等の第三者表示と製品の THIRD-PARTY-NOTICES.txt、手元 path（user 名）の除去、scene-skeletal・CesiumMan を配布から除外。新 SDK は配布の検査で 1,713 file に不要な物なし。別の PC・前提の実際の導入・SmartScreen は未確認。報告 `artifacts/engine-distribution/report.md`。

### J27（2026-12-21）：libnode を pointer compression 付きで作り直す（試し）

- 同じ source（v8-jsi 18d52411、Node 26.15）を pointer compression・sandbox 無し・Temporal 無しで手元 build し、製品の libnode.dll だけ差し替えて交互に測った。場面 A の 60 fps 上限 約 11k → 12k〜12.5k、C 10k 40 → 33 ms（Chrome 32.1）、B 10k 約 4% 減。
- 報告 `artifacts/js-v8-speed/libnode-pc/report.md`、DLL と nupkg の写しは `C:\Users\tiger\UnityProj\v8jsi\built-pc`。
- 12-21 ユーザー決定「いれる」「Windows のみ、Mac は触らない」で engine に統合（f4dfc931）：`Engine.LibNode.win-x64` 26.15.0-pc.1 を `.tools/libnode-feed` から参照、SDK は packages/ に同梱（JS ゲームは libnode を download しない）。手順 `eng/libnode/`。stela manifest 無し・heap 4 GiB（Chrome と同じ）・Temporal 無し・署名無し。回帰すべて 0、JS 画像 2 枚同 byte、NativeAOT 製品 600 frame exit 0。物理の JS 確認（108）は今回再実行せず。
- 同日、Mac 用 SDK に Engine.Js.Offload 等を足す `eng/mac/sdk-add-js-extras.sh` を engine に入れた（ee23fc05、SDK の中身は変わらないので公開なし）。

- **2026-12-25 みんなで遊ぶ部屋**：engine `b9a24088`、SDK `20261225-170553-b9a2408`（ブラウザー対応）。`js/engine/room.js` と見本 `examples/js-online`（サーバー付き）。参加・滑らかな表示・伝言・値・先着・つなぎ直し（`spec/js-room-v1.md`）。遅れが 40〜80 ms ばらつく回線でも歩きが止まらない。エンジンと Chrome の 2 人で確認（候補 SDK の NativeAOT と web 出力でも）。動きの予測は入れていない。
- **2026-12-29 雲の仕上げ**：engine `0e95008b`、SDK `20261229-143641-0e95008`。[仕様](../spec/js-clouds-v1.md)。雲の中をたどる歩幅を濃さから決めて斜めの筋を減らし、雲の切れ間から差す光の筋（`beams`）を足した。GPU 時間の差は測定の揺れの範囲。確認中に engine へ別の修正が入ったため、合わせた版で候補を確認し直し、公開は同じ commit から作り直した（候補と違うのは開発用ツールの 20 file で、大半はビルドごとの識別番号。公開 SDK で製品・Web・`engine dev` を確認）。WebGL2 49 ページは単独で成功。外から見た近い雲の縁、雲の中のごく薄い筋は残る。画質は未受理、Mac・iPhone は未確認。
- **2026-12-29 影：止まっている物を取っておく**：engine `ee65399b`、SDK `20261229-092233-ee65399`（候補と 2,572 file 一致）。[仕様](../spec/js-lamps-v1.md)の「影」。止まっている物の影を 2 枚目の画像に取っておき、奥行きごと写して動く物だけを描く。別々の小物 3,000 個の中を 9 人が歩く場面（影つき 10 個、1080p）で exe 21.3 → 12.2 ms、Chrome 12.5 → 4.4 ms。灯り自体が動く面は全部描き直す。WebGL2 49 ページは単独で成功（他の検査と同時では 6 ページが時間切れ）。Mac・iPhone は未確認。
- **2026-12-29 影を落とす灯りを増やす**：engine `3d103faf`、SDK `20261229-083924-3d103fa`（候補と 2,570 file 一致）。[仕様](../spec/js-lamps-v1.md)の「影」。`castShadow = true` と書くだけで、4 個以上の影を 1 枚にまとめ、変わった面だけ描き直す。1080p・影つき 12 個で exe 3.7 → 0.9 ms、Chrome 3.0 → 0.5 ms。64 個で約 1.1 ms（three.js は 16 個で描けなくなる）。絵は three.js と 2 段以内。`VolumetricLight` も同じ影を読む。灯りの多い場面で `--collect-scenes` が止まる公開済みの不具合も直した。別々の小物が何千個もある中を人が歩く場合が一番重い（3,000 個・影つき 10 個で exe 21 ms）。WebGL2 49 ページ成功。Mac・iPhone は未確認。
- **2026-12-29 立体的な雲・谷の霧・雲の影**：engine `c6f8e9fd`、SDK `20261229-074053-c6f8e9f`（候補と 2,569 file 一致）。[仕様](../spec/js-clouds-v1.md)。`new Sky({volumetric: true})` だけで、`renderer.render()` は変わらない。天気 `mist`。1080p で平らな空より GPU 1〜3 ms 増、メモリー約 60 MB 増。`volumetric` なしの絵は 2 場面で全画素一致。1 つ目の候補で、Web 書き出しの一覧に `clouds.js` が無く空のページが動かない不具合を見つけて直し、漏れを `verify-js-web.mjs` で止めた。WebGL2 49 ページは単独で成功（他の検査と同時では 4 ページが時間切れ）。近い雲の縞など画質は未受理、Mac・iPhone は未確認。
- **2026-12-29 たくさんの灯り**：engine `cad1d371`、SDK `20261229-050023-cad1d37`（候補と 2,568 file 一致）。[仕様](../spec/js-lamps-v1.md)。`PointLight`・`SpotLight` を並べるだけで、届く距離のある灯りが多い場面は場所ごとに届く灯りだけを計算する。1080p・128 個で exe 5.4 → 0.9 ms、Chrome 8〜9 → 0.6 ms、Chrome の最初の絵 6.9 → 0.4 秒。絵は three.js と最大 1 段（トゥーンの輪郭だけ最大 12 段）。距離の無い灯り・影を落とす灯りは three.js のまま。Mac・iPhone は未確認。
- **2026-12-29 `Bounce` の最初の計算で画面を止めない**：engine `e283fdcf`、SDK `20261229-020245-e283fdc`（候補と 2,567 file 一致）。ブラウザは Worker、exe とアプリ版は C# が描画の裏で計算。exe の最長の `update()` 0.37〜0.40 秒 → 14 ms、Chrome 1.7〜2.9 秒 → 13 ms 以下。書き出した Web 版は、別のサイトの枠の中・Worker 禁止・Worker のファイル欠けの Chrome で動作。決まった手順の絵と数値は前と同じ。Mac・iPhone は未確認。
- **2026-12-29 面どうしが返し合う光 `Bounce`**：engine `23840690`、SDK `20261229-005042-2384069`（候補と 2,566 file 一致）。[仕様](../spec/js-bounce-v1.md)。確認は製品（NativeAOT）と Web の `bounce`、手足・借りた動き・押せる物・地形・海・布、WebGL2 49 ページ、Web 書き出し。先読みの検査は、他の検査と同時の初回だけ 11 件中 3 件が 25 秒の時間切れ、同じ製品の単独の再実行で 11 件成功。Chrome の河口の絵は導入前から毎回 1 段階・約 700 画素揺れる。画質と Mac・iPhone は未受理・未確認。
- **2026-12-28 広い地形・空と天気・川**：engine `39df9f5c`、SDK `20261228-090703-39df9f5`（ブラウザー対応）：`terrain.js`・`plants.js`（起伏、地面の層、草、木や岩）、`sky.js`（時刻、8 つの天気、濡れと雪）、`river.js`（下り道、滝、石の回り込み、河口）。見本 `land`。`Character`・`Ocean`・`NavMesh` などは地形をそのまま受け取る（NavMesh は一部分ずつ）。1920×1080 の見本で GPU 5.0〜7.3 ms。全確認は 1 つ前の候補（`fcf2653c`）、公開した版は川の河口と文言を直した後の短い確認。絵は未受理：河口の境目がはっきり見える、夕方の手前が暗い、木の形の切り替わりが見える、エンジンと Chrome で細かい画素が違う。Mac・iPhone の実機は未確認。仕様 [地形](../spec/js-terrain-v1.md)・[空](../spec/js-sky-v1.md)・[川](../spec/js-river-v1.md)。
- **2026-12-28 手足を物に合わせる**：engine `3065cf47`、SDK `20261227-223248-3065cf4`（ブラウザー対応）：`limbs.js`（`Limbs`）と見本 `limbs`。`Character` と組にすれば、はしごの横桟・縁・押す箱・段と坂に手足が付く。`hold()` で好きな物を持つ。確認 `eng/verify-js-limbs.mjs`。公開版の NativeAOT で候補と同じ絵（PNG が一致）。[仕様](../spec/js-limbs-v1.md)。Mac・iPhone の実機は未確認。
- **2026-12-28 人型の対応表・リターゲット・計算で作る動き**：engine `b14db90c`、SDK `20261228-053738-b14db90`（ブラウザー対応）：別の人型のクリップをそのまま使う（`human.js`、見本 `borrow`、[仕様](../spec/js-human-v1.md)）。クリップなしで歩く・走る・跳ぶ・見る・打つ `Body`、何本脚でも足場を選ぶ `Legs`、`play` の `mirror`（見本 `legs`、[仕様](../spec/js-body-v1.md)）。全確認は 1 つ前の候補で行い、そのあと入った iPhone 用のシェーダー集めは、WebGL2 の 49 ページ・`prepare`・`collect` と見本 `borrow`・`legs`・`limbs` だけを確かめた。公開版は候補と全ファイル一致。ギャロップ、尾と首、起き上がり、Mac・iPhone の実機は残る。
- **2026-12-28 追いかけるカメラ**：engine `90267a13`、SDK `20261228-001014-90267a1`（ブラウザー対応）：`follow.js`（`FollowCamera`）と見本 `follow`。壁・角・天井・水を避け、狙う・敵を捉える・入力まで受け持つ（[仕様](../spec/js-follow-v1.md)）。低いまぐさの戸口で約 50 cm 動く点と、Mac・iPhone の実機は残る。公開前の検査のうち npm とフォントの 2 つは、残っていたフォルダのために前から空振りしていたので、新しいフォルダでやり直して通した。次は人型の共通の対応表とリターゲット。
- **2026-12-27 登る・つかまる・しゃがむ・泳ぐ**：engine `dc0521e9`、SDK `20261227-141119-dc0521e`（ブラウザー対応）：`Character` に追加（見本 `climb`、確認 `eng/verify-js-climb.mjs`、`spec/js-character-v1.md`）。縁と `Ocean` は何も書かなくても見つける。はしごと岩は `userData.climb = true`。`Animator` の状態の `speed` に関数を渡せる（はしごで止まると手足も止まる）。骨付きモデルを高さ 0 以外で始めると足元がずれる不具合を修正。Mac と iPhone は未確認。
- **2026-12-27 歩く人・動く床・押せる物**：engine `0e17fa53`、SDK `20261227-103609-0e17fa5`（ブラウザー対応）：`character.js`（`Character`）と見本 `push`。昇降台・回転台・動く床は、何も知らせなくても人を運ぶ。箱を押す、引く、乗る、縁から落とす。本物の `cannon-es` は摩擦が約 60 倍に効くため、押している間だけ床との摩擦を外す。[仕様](../spec/js-character-v1.md)。Mac・iPhone の実機は未確認。
- **2026-12-27 動きのつなぎ**：`animator.js`（`Animator`）と見本 `moves`。engine `abff7f67`、SDK `20261227-074834-abff7f6`（browser）。公開版の NativeAOT で、候補と同じ絵（PNG が一致）。以前の公開確認で「135 枚を比べた」としたうち 28 枚は描き直していなかった。今回から古い見本 5 本も描き直して比べる。[仕様](../spec/js-animator-v1.md)。
- **2026-12-27 海と湖の水面**：engine `5aaec183`、SDK `20261227-062639-5aaec18`（ブラウザー対応）。`js/engine/ocean.js` の `Ocean`。波・岸の泡・映り込み・水中の見え方と、`float()` で船や `cannon-es` の体が浮く。絵の波と `heightAt()` の差は平均 1 cm 以下。2400×1350 で GPU 約 +1.4 ms。仕様 `spec/js-ocean-v1.md`、試験 `eng/verify-js-ocean.mjs` 25 項目、見本 `pages/sea`。`distort.js` の写しが別の texture へ入る不具合も修正。砕ける波・船の跡・川は無い。Mac・iPhone は未確認。
- **2026-12-27 画面のゆがみ**：engine `1816b34f`、SDK `20261227-050057-1816b34`（ブラウザー対応）。`js/engine/distort.js` の `Heat`（陽炎）と `DistortionMaterial`（結界・水・透明な人）、`Particles` の `distort`、`Impacts` の `distort`、`Film` の `heat`。背景の写しは自動。仕様 `spec/js-distort-v1.md`、試験 `eng/verify-js-distort.mjs` 15 項目、見本 `pages/haze`。Mac・iPhone は未確認。
- **2026-12-27 隠れて撃つ敵**：engine `7e71ac67`、SDK `20261227-034714-7e71ac6`（ブラウザー対応）。`Brains` の `cover: true`（`js/engine/cover.js`、`spec/js-brain-v1.md`）。隠れ場所を床の縁から自動で見つけ、体を出して撃ち、場所を変える。`brains.shot` で伏せる。試験 `eng/verify-js-cover.mjs` 13 項目、見本 `pages/shootout`。Mac・iPhone は未確認。手榴弾で追い出す動きは無い。
- **2026-12-27 canvas の antialias**：engine `85336097`、SDK `20261227-022120-8533609`（ブラウザー対応）。`antialias: true` が黙って効かなかったのを、4 標本で描いて平均するようにした。canvas から写した深度の上下も直した。試験 `verify-js-webgl2.mjs` は 48 ページ。Mac・iPhone の実機は未確認。
- **2026-12-27 壊れる物（engine `03d77056`、SDK `20261227-011846-03d7705`、browser 込み）**：`fracture.js` の `Breakable`。mesh や group を渡し、`break({at, push, reach})` で木箱・壁・ガラス・壺が破片に分かれて積もる（`spec/js-fracture-v1.md`）。exe は C# で計算し、JavaScript・Chrome と 1 bit まで同じ。破片 285 個で 1 フレーム 2〜4 ms、約 1,000 個で平均 7 ms。見本 `pages/breaking`、試験 `eng/verify-js-fracture.mjs`。Mac・iPhone は未確認。
- **2026-12-27 布と揺れ物（engine `197b946f`、SDK `20261226-232520-197b946`、browser 込み）**：`cloth.js`（`Cloth` 旗・マント・幕、`Sway` 髪・しっぽ、`Rope` 綱と下げた物）。three.js の mesh や model を渡して毎フレーム `update` を呼ぶだけで、揺れる骨と着ている人の体はエンジンが見つける。exe では 1 フレーム分をまとめ、C# の複数スレッドで計算する（JavaScript と 1 bit まで同じ）。止まった布はほぼ計算しない。見本 `pages/cloth` の 10 個・8,700 点で exe 4.7〜6.5 ms、Chrome 12〜13 ms、旗 60 枚を足した 34,000 点で 11 ms・40 ms。仕様は [js-cloth-v1](../spec/js-cloth-v1.md)。候補 SDK の NativeAOT とブラウザー版は開発版と計算も絵も一致し、これまでの見本、WebGL2 45 頁、乗り物 44 項目も通った。無い物：布どうし・布自身の衝突、破れ、布が物を押し返すこと。exe と Chrome は少し違う（原因は未調査）。未確認：実機の Mac と iPhone。同じ SDK に、乗り物を本物の cannon-es 0.20.0 と比べた結果の文書と見本の変更も入る。
- **2026-12-26 乗り物**：`cannon-es` の書き方のまま `RaycastVehicle`・`RigidVehicle`・`ConeTwistConstraint` と、1 つの体の複数の形（`addShape` の offset・向き）が動く（`spec/js-physics-cannon-v1.md`、SoftStep は `spec/physics-softstep-world-v1.md` §19.5・§20）。使わない world は計算も保存も前と同じ。見本 `pages/drive`、試験 `eng/verify-js-vehicle.mjs`。車 100 台で 1 step 約 0.5 ms、他に箱が 2,000 個あると約 3.5 ms（光線が全ての体を調べるため）。本物の cannon-es との数値の比較は未実施（手元に無い）。
- **2026-12-26 敵の集団行動**：`js/engine/brain.js` の `brains.squad([a, b, c])`（`spec/js-brain-v1.md`「組」）。囲む・2 人ずつ順番に攻める・隊列・互いに知らせる・保存。試験 `eng/verify-js-squad.mjs` 13 条件、見本 `pages/squad` はエンジンと Chrome で同じ計算（1,920 歩と 2,170 歩の hash が一致）。あわせて `navigation.js` の誤りを直した：切れない曲がり角の 5 cm 手前で次へ向かい、近くに人がいると門の縁に引っかかって止まる。このため `Crowd` の動きは、以前の SDK と細かい所で変わる。
- **2026-12-26 Mac・iPhone の通信（engine `720864a0`、SDK `20261225-233513-720864a`、実機では未確認）**：JavaScriptCore で動く所にも `fetch`・`WebSocket`・`XMLHttpRequest`・`EventSource`・`Room`（中身は .NET の通信。`spec/js-network-v1.md`）。`node eng/verify-js-network-apple.mjs` 11 項目が Windows の CoreCLR と NativeAOT で合格（JavaScriptCore の代わりは V8）。一緒に直した物：続けて届く stream の読み取りが止まる件、`URL` の書き換え、`TextDecoder` の stream、`FormData`、`Response.clone`。Mac・iPhone の実機は未確認で、手順は `plans/mac-iphone-network-check-2026-12-26.md`。
- **2026-12-26 部屋の審判役（engine `720864a0`、SDK `20261225-233513-720864a`、browser）**：`Room` に `hosted`（審判役が動かす物）と `ask`／`onAsk`（審判役の判定）、抜けた時の引き継ぎ（`spec/js-room-v1.md`）。見本 `js-online` にイノシシを追加。`node eng/verify-js-room.mjs` 10 項目と、exe と Chrome の同時プレイで確認。
- **2026-12-26 カットシーン（engine `a5422387`、SDK `20261226-030256-a542238`、browser 込み）**：`cutscene.js`（`Cutscene`、`spec/js-cutscene-v1.md`）。カメラ、GSAP の綴りの動き、ゲームの動きに重ねる animation、字幕、声、黒帯、飛ばす・待つ・途中を見る。でたらめな 20 万場面で、コマ数・`seek`・飛ばしによる違いは真反対の向きの 1 件だけ。exe・NativeAOT・Chrome で状態と絵が一致。同じ SDK に js-character の見本のタッチ操作（`d29b1eaa`、別セッション）も入る。未確認：実機の iPhone、音を耳で聞くこと。
- **2026-12-26 粒子の効果（engine `01176e09`、SDK `20261226-034313-01176e0`、browser 込み）**：`particles.js`（`Particles`、`looks`）。火・煙・火花・火の粉・ほこり・雨・雪・水はね・波紋の見た目を持ち、位置は GPU が年齢から計算する。風・重力・抵抗、地面での着地と跳ね返り、奥からの並べ替え、境目のぼかし。[仕様](../spec/js-particles-v1.md)、見本 `pages/campsite`。exe・NativeAOT・Chrome で粒子の数が一致し、GPU の位置は 160 通りで `positionOf()` と一致。2 万個の更新 0.4 ms、並べ替え付き 3.7 ms。未確認：実機の iPhone、大きな粒子の GPU 時間。
- **2026-12-26 エフェクトの確認の場（engine `deb78428`、SDK `20261226-052927-deb7842`、ブラウザー対応）**：`engine effect src/effects/fire.js`。1 つのエフェクトを時刻ごとに昼と夜で描き、1.7 m の人と並べ、大きさ・白飛び・見えやすさ・GPU の時間を出す。[仕様](../spec/js-effect-view-v1.md)。これで `looks.fire` の白飛びと水平に切れた根元を見つけて直した。焚き火のゲームの炎も直した。あわせて、exe の終了時に WebSocket の別れの返事を最大 300 ms 待つ（NativeAOT で 10 回中 3 回、相手側に 15 秒残った）。未確認：候補 SDK、NativeAOT での切断の修正。
- **2026-12-26 計算で作る炎・煙・爆発（engine `deb78428`、SDK `20261226-052927-deb7842`、ブラウザー対応）**：`engine bake fire|smoke|explosion` が流体を計算して連番画像にし、`js/engine/film.js` の `Film` と `Particles` の `film` が再生する。[仕様](../spec/js-effect-film-v1.md)。1 色・2 色の texture を画像から作れない穴も埋めた。
- **2026-12-26 軌跡と着弾の効果（engine `c84cae52`、SDK `20261226-074234-c84cae5`、browser 込み）**：`impact.js`（`Trail`、`Impacts`、`Marks`、`Shake`）。剣や弾に付けるだけの軌跡、`Raycaster` の結果を渡すと材質（`userData.surface`）に合わせて火花・粉・光・跡を出す着弾、当たった三角形に沿い物や bone と動く跡、`camera.position` を変えない揺れ。爆発は `engine bake` のフィルムを使える。[仕様](../spec/js-impact-v1.md)、見本 `pages/impacts`。あわせて、`Particles` のフィルム再生に出ていたしま模様を直した。候補 SDK の NativeAOT とブラウザー版が開発中の絵と一致。GPU の中央値は 1920x1080 指定（実際は 2400x1350）で、効果なし 1.5 ms、連射 1.7 ms、弾 200 発ずつ 3.8 ms。未確認：実機の Mac と iPhone。
- **2026-12-26 ラグドール（engine `89148c7b`、SDK `20261226-102935-89148c7`、browser 込み）**：`ragdoll.js`（`Ragdoll`）。skin のある model を渡すだけで、骨の名前に頼らず腕・脚・肘・膝・胴・頭を見分け、`fall({at, push})` で今の姿勢と速さのまま崩れ落ちる。階段・坂・壁・地形（mesh、InstancedMesh、高さの関数）に接し、中央値 2.4 秒で静止、`rise()` でアニメーションへ戻る。物理の library は使わない。書き方は 1 体ずつ `update` のままで、exe では倒れている全員を配列にまとめ、C# の複数スレッドで計算する（JavaScript と 1 bit まで同じ）。同じ場面の体は互いに押し合い、重なって山になる（立っている人は動かない）。倒れる間、40 体で exe 1.5 ms・Chrome 3.6 ms、300 体で 7.9 ms・28 ms、密集すると 40 体 2.0 ms・4.3 ms、300 体 8.9 ms・33 ms。仕様は [js-ragdoll-v1](../spec/js-ragdoll-v1.md)。候補の NativeAOT と web 出力は開発版と絵も数値も一致し、倒れ始めの 1 フレームは製品で 40 体 8〜10 ms・300 体 19 ms。同時に入った Mac・iPhone 側の描画の変更も、C# の回帰（IR 280・再生 114・画像）と 4 ゲームの速さ（差 1% 未満）で Windows を確認。未確認：実機の Mac と iPhone。
- **2026-12-26 多言語対応（branch `codex/js-language`）**：HTML はタイ語などの折り返し、右から左の並び、`:lang`／`:dir`、中国語・韓国語の字体が Chrome と同じになった（言語の配置 56 例中 55 例、既存の 125＋76 例はすべて一致）。`getComputedStyle` は指定のない物の初期値と配置後の px を返す（以前は空文字。10 要素 920 値の比較で差 736 → 22）。`language.js`（`Language`：文章の表、数の形、切り替え）と `engine languages`（全言語の絵と、はみ出しの一覧）を追加。見本 `pages/languages` は 7 言語で exe と Chrome の文章・検出結果が一致。仕様と限界は `spec/js-language-v1.md`。候補 SDK で見本 16 本と言語の見本（NativeAOT と Chrome）、WebGL2 44 頁、C# の HTML（画素差 0）を確認。ボタンの文字も 1 字ずつ測るため、日本語のボタンの幅が端数（0.02 px ほど）変わり、丸めで 1 px ずれる所がある。C# の描画の回帰は、変更が `lang` の字体だけなので省いた。未確認：Mac・iPhone、窓での日本語入力の実操作。
- **2026-12-26 セーブ（engine `7fd7e419`、SDK `20261226-022324-7fd7e41`、browser 込み）**：`save.js`（`Save`、`spec/js-save-v1.md`）。mesh・Map・Vector3・自作 class をそのまま渡し、同じ object へ戻す。スロット、最初から、古い版の変換、増減する敵。iPhone の `localStorage` も追加。`World.fromJSON` はゲームの途中でも使え、`Agent` に `toJSON`／`fromJSON`。でたらめな状態 20 万通りの往復で食い違い 0、exe と Chrome で起動し直しても状態が一致。候補 SDK の NativeAOT とブラウザー版でも一致し、これまでの見本は前と同じ。未確認：実機の iPhone（iPhone 用の host は Windows では build できない）、本物のキー入力の再確認（窓が前に出ず中止。再生した入力では通過）。
- **2026-12-26 npm の部品（engine `8b30e475`、SDK `20261226-013349-8b30e47`、browser）**：`npm install` した部品を名前で `import` するだけで、製品・`engine dev`・ブラウザー版・iPhone の一つの script が同じ file を使う（`tools/packages`、`JsPackages.cs`）。ブラウザー向けの file を選び、CommonJS は ES module に包み、使う file だけを製品へ入れる（Colyseus の client は 32 MB → 1.2 MB）。使えない部品は build・保存の時に名前と理由を出す。見本 `examples/js-colyseus`（server が動きと当たりを決める撃ち合い）。確認：`node eng/verify-js-packages.mjs` 11 条件、見本を exe（CoreCLR）と Chrome で同時に、iPhone のページの host（Windows の V8 で代用）、開発セッションの誤りと復帰、worker と `cannon-es`。候補 SDK `js-npm-2` から作った NativeAOT の製品と Chrome でも見本が動いた。未確認：実機の Mac・iPhone。残り：ブラウザーの worker は名前での import ができない（警告を出す）。
- **2026-12-25 通信**：engine `dd239176`、SDK `20261225-135010-dd23917`（ブラウザー対応）。http(s) の `fetch`、`WebSocket`、`XMLHttpRequest`、`EventSource` が Windows 版でもブラウザーと同じ書き方で動く（`src/Engine.Js/js/network.js`、`spec/js-network-v1.md`）。同じページを Chrome と比べ、64 行のうち違いは 3 行（中断の文言、途中で切れた時の状態の順、空白を含む WebSocket の住所）。40 MB の受信 81 ms、往復は 1 コマ（約 16 ms）。見本 `pages/online` でエンジンと Chrome の 2 人が同じ場にいることを確認。Mac・iPhone は通信なし。
- **2026-12-25 敵の頭脳**：engine `68cde421`、SDK `20261225-125904-68cde42`（ブラウザー対応）。`js/engine/brain.js`（`Brains`・`Sight`・`SightHelper`、`spec/js-brain-v1.md`）。視界・音・行動の切り替え・自分の行動・保存。隠れているかの判定は three.js の Raycaster と 9,000 本で一致、敵 200 体で 1 回 0.07 ms。見本 `pages/sneak` はエンジンと Chrome で同じ計算（3,420 歩の hash 938618146）。あわせて `navigation.js` の誤り（床の長方形の境目に乗ったまま境目に沿って歩くと止まる。SDK `20261225-120018-a4e5103` までにある）を直し、`nav.slide` を足した。このため見本 chase の 600 歩の hash は 227155799 から 4215967968 に変わった。候補 SDK の NativeAOT・ブラウザー書き出しでも同じ。Mac・iPhone は未確認。
- **2026-12-25 1 つの GLB を区画に分ける道具**：engine `a4e51033`、SDK `20261225-120018-a4e5103`（ブラウザー対応）。`engine split town.glb src\town`（`tools/world/split.mjs`、Node だけ、`spec/js-world-split-v1.md`）と `world.open(folder, loader)`。区画より大きい mesh は境目で切り、動く物と骨の付いた物は丸ごと、同じ形・材質・画像は 1 つだけ持つ。遠景の簡単な形は画像の色から自動で作る。1 km の街（7.3 MB、木 約 700 本、家は全部で 1 mesh）を 1.7 秒で 289 区画に分け、分ける前と全区画を並べた絵の差は 8 を超える画素が 9（Chrome 27）。Draco（LittlestTokyo）・meshopt・KTX2 の実 file でも一致。`world.js` の誤り（何も無い区画で `entered(null)` を呼ぶ。SDK `20261225-111915-418247b` にある）も直した。候補 SDK の道具・NativeAOT・ブラウザー書き出しでも同じ。Mac・iPhone は未確認。
- **2026-12-25 広い世界の分割読み込み**：engine `418247b3`、SDK `20261225-111915-418247b`（ブラウザー対応）。`world.js`（`World`、`spec/js-world-v1.md`）。`build(x, z)` に普通の three.js で区画を書けば、近い区画を作り、GPU へ少しずつ送り、離れた区画のメモリを返す。遠景の代わりの形、変わった状態の保存、道探しとオクルージョンカリングへの出入りの連絡も自動。見本 `pages/bigtown`（64 m の区画 36・遠景 286・人 144）で 1.26 km 走り、形 363→367・画像 38→40、`update` は最大 6.5 ms・描画は最大 3.6 ms、最初の読み込み 1.8 秒。Chrome でも同じ絵（差は輪郭だけ）。`navigation.js` に床を少しずつ作る `addLater`・`removeLater`・`work` を追加。候補 SDK の NativeAOT・ブラウザー書き出しでも同じ絵。Mac・iPhone は未確認。
- **2026-12-25 歩ける場所・道探し・群衆**：engine `2b44d6b6`、SDK `20261225-102258-2b44d6b`（ブラウザー対応）：`navigation.js`（`NavMesh`・`Crowd`、`spec/js-navigation-v1.md`）。地形の mesh から歩ける床を自動で作り（重なる階・段・坂・門の開閉・飛び移り）、道は最短との差が平均ほぼ 0・最大 7%（416 本）。避け合いは ORCA、幅 1.2 m の口を 30 人が 25 秒で通り重なり 5 cm 未満。作成は 200 m 四方の丘 0.4 秒・470 m 四方の街 0.7 秒、更新は 300 人 0.6 ms・1000 人 約 3 ms（Node）。見本 `pages/chase` は engine と Chrome で全員の位置が一致。候補 SDK の NativeAOT・ブラウザー書き出しでも一致。`Character` の操り（`steer`）は Node で階段・通路・角を確認。Mac・iPhone は未確認。
- **2026-12-25 隠れた物を描かない処理**：engine `76e6117b`、SDK `20261225-091054-76e6117`（ブラウザー対応）：`occlusion.js`。隠す形を CPU で 256×128 の深度の画へ描き、裏に完全に入る mesh と `InstancedLod` の 1 個ごとを省く（影は残す、表は `spec/js-occlusion-v1.md`）。見本 `pages/town`（家 676・木 8,112、1080p）：描画命令 262〜297 → 11〜45、三角形 243〜273 万 → 7〜40 万、GPU 中央値 4.3 → 3.2 ms、JavaScript 1.1 → 1.7 ms。何も隠れない場面では JavaScript が約 0.35 ms 増える。絵は 4 時点とも有り無しで同一（Chrome は 1 時点）、C# と JavaScript の選びも同一。候補 SDK の NativeAOT とブラウザー書き出しでも同一。`three/webgpu`・Mac・iPhone は未確認。
- **2026-12-25 要素のスクロール**：engine `a9fab54f`、SDK `20261225-082517-a9fab54`（ブラウザー対応）：`overflow: auto`・`scroll` の箱がホイール・棒・指・key・script で動く（`scroll.js`、表は `spec/js-backend-browser-surface-v1.md`）。Chrome との比較：配置と値 35/36（残りは中身の多い `dialog` に Chrome が残す余分な横の棒）、入力の列はすべて同じ、従来の配置 125/125・表 76/76・DOM 41/41。配置は、中身が変わるか何かが自分で動いている時だけ計算し直す（動かない 100 行の一覧で 1 frame 6.7 ms → 0.08 ms、500 行で 37 ms → 0.4 ms、JS の処理だけ）。`globalThis.__uiCheck` を立てると、使い回した結果を毎回新しい配置と比べる（`eng/verify-js-html.mjs` は常に立てる）。再生入力に `wheel` を追加。未確認：実物のマウス・タッチ・Mac・iPhone。無いもの：ページ自体の scroll、`scroll-snap`、横のホイール、scroll anchoring、C# へ変換した HTML での scroll。
- **2026-12-25 ふつうのページの部品 18 項目**：engine `00217b79`、SDK `20261225-074515-00217b7`（ブラウザー対応）。普通のページとして書いた小さな店のゲームが Chrome では動き engine では動かなかった所を埋めた：`<link rel=stylesheet>`、`dispatchEvent` と event の class、`<dialog>`・`<details>`・`<progress>`・`<meter>`・`<output>`、Canvas 2D の残り（`canvas2d.js`・`canvaspaint.js`）とページの絵としての 2D canvas、`elementFromPoint`、`alert`・`confirm`、`:has()` 等の selector、`rem`・`min()`・`clamp()`・`fit-content`、`float`・段組・`sticky`・`aspect-ratio`、箇条書きの印、部品の既定の見た目、UI の 512 quad の上限の撤廃、一番外の `await` の間の frame。ts2cs にも button・入力欄・立体の枠・箇条書きの印を入れた。残り：要素の scroll、`text-decoration`、`select` の印、`<rt>` の字の配分。
- **2026-12-25 HTML 画面の残り**：engine `3abd408b`、SDK `20261225-054810-3abd408`（ブラウザー対応）。`backdrop-filter`・SVG の文字・`clip-path`・`.svg` のファイル・表。背景ぼかしだけ GPU（`UiBackdropGpu.cs`、`ui-overlay/backdrop.slang`。下の絵を写し、縮小してから2方向にぼかす）で、他は今までの CPU の絵と切り取り。Chrome 159 との比較：配置 125/125 と表 76/76、DOM 41/41、`backdrop-filter` のページの平均差 0.56 段。使わない 8 ページは前の SDK と同じ画像。GPU は 13 枚で中央値約 0.7 ms 増、HTML の並べ直しの CPU は約 5 % 増。候補 SDK で NativeAOT（作業 branch の CoreCLR と同じ絵）とブラウザー版（Chrome と同一）を確認。Vulkan の検証層・macOS／iOS は未確認。JS 版だけ。
- **2026-12-25 動画と音の要素**：engine `a84757f8`、SDK `20261224-235401-a84757f`（ブラウザー対応）。`<video>`・`<audio>`・`new Audio()`（`media.js`、`MediaHost.cs`、`MediaPlayer.cs`、`MediaFile.cs`）を Windows の Media Foundation で別 thread が先に読み、`VideoTexture`・`drawImage`・`createImageBitmap`・`createMediaElementSource`・見える HTML で使う。Chrome と事件の順・位置の移動・音の時刻が一致（違いは `spec/js-backend-browser-surface-v1.md` の 32）。1080p の動画を HTML に出して 60 fps、最長の間隔 約 38 → 19 ms：動画の縮小を GPU に任せ、`UiOverlayGpu.cs` が複数枚の絵を前の frame を待たずに差し替える（`local-frames-in-flight-probe` に確認を追加）。固定刻みでは絵も音も毎回同じで、NativeAOT も CoreCLR と同一。動画の無い 20 ページは前の公開版と同じ byte。macOS・iOS、`controls`、字幕、`srcObject` は無い。
- **2026-12-25 全画面・各種の監視・`DOMParser`**：engine `2ec51a02`、SDK `20261224-224256-2ec51a0`（ブラウザー対応）。`requestFullscreen`（Windows。`GameWindow.Fullscreen.cs`、窓の枠を外して画面を覆う）、`ResizeObserver`・`IntersectionObserver`（`observers.js`）、`MutationObserver`（`mutations.js`）、`DOMParser`（`xml.js`）。three.js の SVG・Collada・KMZ・3MF・AMF・VTK の loader が小さな見本で動く。Chrome と 54 項目中 51 が一致（差は `spec/js-backend-browser-surface-v1.md` の 29〜31）。実際の窓で出入りと位置の復元、NativeAOT（CoreCLR と同じ絵）、ブラウザー版（Chrome と同一）、旧 13 ページ（公開版と同じ byte）を確認。`ResizeObserver`・`IntersectionObserver` の使用中は毎 frame の layout が 2 回になる（60 箱の HUD で CPU 約 2.5 ms）。Mac・iOS の全画面は無い（`fullscreenEnabled` が false）。焚き火のゲームをこの SDK で作り直し、12 場面が前と同じ絵。
- **2026-12-25 HTML 画面の filter・mask と角ごとの角丸**：engine `c71fcf9e`、SDK `20261224-213831-c71fcf9`（ブラウザー対応）。`HtmlUiPainter.Group.cs` が箱と中身を CPU で1枚の絵にして効果と mask を掛け、中身が同じ間は使い回す（`transform`・`opacity` で動かしても作り直さない）。角ごとの半径と、辺ごとに違う枠は `HtmlUiPainter.Corners.cs`、C# 版（ts2cs）にも入れた。`inset` の影が箱の縁で消える誤りと、傾いた角丸の縁も修正。確認は `eng/verify-js-html.mjs`、`tools/ts2cs/tests/html.mjs`、Chrome と並べた 7 ページ、NativeAOT（傾いた縁で 1/255 の差だけ）、ブラウザー版（Chrome と同一）。毎 frame 変わる filter は CPU の時間がかかる（400×200 で色 約2 ms、ぼかし 約4 ms、`drop-shadow` 約6 ms、1280×720 全体のぼかし 約22 ms）。残り：`backdrop-filter`、WebGL の canvas と文中の要素への filter、C# 版の filter・mask、傾いた切り取りの縁。
- **2026-12-24 ページ自身の font（Windows）**：engine `c1ec7817`、SDK `20261224-133629-c1ec781`（browser）。`@font-face`・`FontFace`・`document.fonts`（TTF・OTF・WOFF・WOFF2、可変 font）を HTML と Canvas 2D で使う。文字の幅と行の高さは Chrome とほぼ 0.1 px 以内。自前の font を使わない 6 ページと焚き火・人の見本は同じ絵。`font: inherit` を読むので、button にそう書いたページは字の大きさが Chrome と同じに変わる。NativeAOT と CoreCLR は同じ絵。無い物：`local()`、`size-adjust` 等、macOS・iOS（`JS_FONT_UNSUPPORTED`）、ts2cs の HTML。見つけた別の欠け：日本語の行頭の「、」「。」を前の行へ送る処理（禁則）、文中の `<b>`・`<span>` の `getBoundingClientRect` が 0（`artifacts/js-font-face/`）。
- **2026-12-24 HTML の行の中の縦位置**：engine `54da1161`、SDK `20261224-173013-54da116`（browser）。文字・画像・ボタン・入力欄・文中の箱を Chrome と同じ基準線に揃え、行の高さもそこから決める。`vertical-align`、`<sub>`・`<sup>`、flex と grid の `align-items: baseline` に対応（ui.js と `ThreeHtmlLayout.cs` の両方）。確認は `eng/verify-js-html.mjs`、`tools/ts2cs/tests/html.mjs`、Chrome と比べた 37 件と 1 ページ。大きさの違う文字や画像が混じる行は、作り直したゲームで数 px 動くことがある。空の `<span>` だけの行は高さがなくなる。残り：自前の日本語フォントでの約物詰め、タイ語の辞書改行、ソフトハイフン。実際のキー入力の試験は、窓を手前に出せず今回は未実行（文字入力のコードは変更なし）。
- **2026-12-24 HTML の改行と文中の要素の位置**：engine `4b67f67b`、SDK `20261224-142621-4b67f67`（browser）。改行できる所は Chrome 159 の実測の表で決め（行頭の「、」、行末の「（」、`-` の後、要素をまたぐ語）、`word-break`・`overflow-wrap`・`<wbr>` を読む。文中の要素の `getBoundingClientRect`・`getClientRects`・`offset*` が値を返す。`<body>` を省いたページの中身は `body` に入る。新しい配置の検査 63/65、従来の 124/124 が Chrome と一致し、焚き火・キャラクターの絵は変わらない。残り：文中の箱を baseline に揃えない（検査の 2 件）、約物の間を詰めない、辞書が要る言語の改行。
- **2026-12-26 ブラウザー向け書き出しのレビュー**：gpt-6.3-astra（max）の 25 件のうち重い 7 件を直した（公開 file の選別、`-Html` の範囲、`three` の実体、計算の変換の二重呼び出し、`World` の終わり、`Room` の時間切れの質問、状態の大きさ）。確認は `eng/verify-js-web.mjs`。残り 18 件（中 14・低 4）も同日に直した：全ページの import map、見つからない import の警告、`-Product` の照合、途中の folder を残さない、`-Slim`、計算の配列の 0・関数の順・`count`、`compute.free`／`dispose`、`World` の共通の物と shader、透ける壁の遮蔽、休んだ審判の交代、server の起動し直し、見本の入力と `devicePixelRatio`。`share` した buffer は、three.js が形を捨てても残る（返すのは `free`）。未確認：itch.io の実物、Chrome 以外、Mac・iPhone。
- **2026-12-24 動き情報と FSR 2**：branch `codex/js-motion`。`engine/motion` の `motionOf` が、頁の shader から画素ごとの動きを作る（WebGLRenderer と WebGPURenderer の forceWebGL）。`upscalerOf` は AMD FSR 2.2.1（MIT）。見本は `examples/js-upscale`。使わない頁の絵は公開版と同じ（3 本で確認）。動きの値は 8 例の数値で確認（1.28 px に 1.29）。残り：半透明・morph・BatchedMesh（`R32UI` の texture が未対応）、Mac・iPhone、DLSS・MetalFX。
- **2026-12-24 Web Audio の残りの node と OGG**：engine `39e554a1`、SDK `20261224-121409-39e554a`（browser）。Delay（輪の中も）・Convolver・DynamicsCompressor・StereoPanner・WaveShaper・ConstantSource・ChannelSplitter／Merger・IIRFilter・PeriodicWave・`setValueCurveAtTime`・`getFrequencyResponse`、C# の Ogg Vorbis の decoder（C# のゲームの `AudioLoader` も）。Chrome と比べた 40 件中 39 件が基準内。残り 1 件（sine で遅延の時間を揺らす）は差 1.8e-3 で基準 1e-4 の外：Chrome の sine の表の誤差が読む位置に出る。壊した OGG 1,500 個で落ちない。NativeAOT で 4 秒の残響は音 1 秒あたり 9 ms（CoreCLR 23〜29 ms）。無い物：AudioWorklet、ScriptProcessor、Opus、FLAC、3 つ目以降の merger の入力。C#（`Engine.Three`）と ts2cs には新しい node を足していない。Mac は未確認。使った例：焚き火のゲーム（夜の森と火の OGG、森の残響）（`artifacts/js-webaudio/nodes/`）。
- **2026-12-24 画素の読み返し**：branch `codex/js-readback`。three.js の `readRenderTargetPixelsAsync`（`PIXEL_PACK_BUFFER` への `readPixels`）が動くようにし、GPU が終えた frame の画素は待たずに渡す（320×240 の受け取り 67 → 0.9 ms）。frame の外の同期の読み返しが直前の frame の命令を繰り返す不具合と、256 KiB を超える data の後に止まる不具合を修正。確認は専用の 11 例と密林のゲーム 2 場面（修正前と一致、差は修正前どうしの揺れの範囲）。残り：RGBA／UNSIGNED_BYTE 以外（half float 等）の読み返し、Mac・iPhone。
- **2026-12-24 HTML 画面の文字の入力欄（Windows）**：engine `4d4c4db1`、SDK `20261224-112622-4d4c4db`（browser）。`input` の文字の欄と `textarea`、IME（候補の窓、`composition*`）、選択、取り消し、copy・paste、form の送信と検査、Tab と focus の輪（`edit.js`、`GameWindow.TextInput.cs`）。Chrome と比べた 228 手順中 227 が一致（残りは記録の道具だけの選択範囲）、8 場面の絵、NativeAOT 製品の本物の窓で Google 日本語入力の変換・候補・確定を確認。本物の窓で見つけて直した物：候補の窓が出ない（窓宛てだけの `PeekMessage` で、入力の仕組みの隠れた窓に届かない）、確定後の caret、変換中の `code`、125% の画面の丸い半透明の箱の線。高さを決めた button の文字は Chrome と同じ中央になった。未確認：Microsoft IME、本物の窓を通した copy・paste。未対応：macOS・iOS、日付・色・file の欄、`contenteditable`、`textarea` のつまみ。
- **2026-12-24 HTML 画面の `element.animate()` と一覧を作る DOM**：engine `b080f12f`、SDK `20261224-102526-b080f12`（browser）。`animate.js`（一時停止・逆再生・途中への移動・`onfinish`・`finished`、CSS の animation と値の計算を共有）、`cloneNode`・`replaceChildren`・`dataset`・`<template>`・`DocumentFragment`・`before`／`after`・兄弟の要素。`removeChild` などは子でない要素を Chrome と同じく例外で断る。Chrome と並べた 37 例が一致、見本の絵の差は平均 0.19／255。NativeAOT 製品、C# 版（絵は前と同じ）、Web 出力を確認。未対応：`composite`（log に出して置き換えで描く）、scroll の timeline、`DOMParser`、`MutationObserver`、`classList.replace`。Mac・iPhone は未確認。
- **2026-12-24 HTML 画面の SVG と `innerHTML`**：engine `c899e8a4`、SDK `20261224-081414-c899e8a`（browser）。`svg.js` が図形・グラデーション・破線・`use` を、表示する大きさの絵にして貼る。変わった時だけ CPU で描き直す（毎フレーム変わる 120 px のゲージ約 1 ms、600×290 は約 6 ms）。CSS の transition・animation、図形ごとの click と `:hover` が効く。`innerHTML` への代入は、これまで何も起きず警告も無かった。Chrome と位置を比べた 124 例が一致、見本の絵の差は平均 0.22／255。NativeAOT 製品、C# 版（絵は前と同じ）、Web 出力を確認。未対応：SVG の `text`・`clip-path`・`mask`・`filter`・`<animate>`、`.svg` の file、`cloneNode`・`replaceChildren`・`dataset`・`DOMParser`。Mac・iPhone は未確認。
- **2026-12-24 HTML 画面の半透明の色と文字の縁**：engine `9bc7fb72`、SDK `20261224-071936-9bc7fb7`。HTML の quad だけ sRGB の値のまま混ぜ（同じ画像の UNORM view）、文字の縁は色の明るさに応じて Chrome（Windows）と同じ補正をする。`Engine.Three` 版も同じ。engine の UI は linear のまま。速さは同じ。Mac・iPhone は未確認。
- **2026-12-24 HTML 画面の CSS（続き）**：engine `ef3cadb5`、SDK `20261224-063555-ef3cadb`。`flex-wrap`、斜め・円・円錐・繰り返しのグラデーション、角丸の `overflow`（`HtmlUiPainter.Clip.cs`、四隅だけ切り抜いた絵に差し替える）。1行の flex も Chrome に合わせた（`row-reverse`、伸び縮みの最小・最大、はみ出す中央揃え、交差方向の auto の余白）。Chrome と位置を比べた 103 例がすべて一致。flex と角丸は `Engine.Three` 版も。未対応：複数の値の `border-radius`、`mask`、SVG、`element.animate()`。
- **2026-12-24 HTML 画面の CSS**：engine `18c54c8f`、SDK `20261224-031904-18c54c8`。`grid`（`grid.js`）、背景の画像と層、`letter-spacing`、`::before`・`::after`、`+`・`~` を追加。flex の箱の高さが `inset`・`min-height` で決まる時の中身の位置、`inline-flex`、1024px より長い1行の文字、inline の要素の箱も修正。確認は `eng/verify-js-html.mjs`、Chrome と位置を比べた 49 例（すべて一致）、見本 2 ページの絵、NativeAOT 製品。未対応：`flex-wrap`、円・斜めのグラデーション、SVG、`element.animate()`。`Engine.Three` 版は flex と inline の修正だけ。Mac の字間は未確認。
- **2026-12-24 HTML 画面の動き**：engine `383f0422`、SDK `20261224-020604-383f042`。`transform`・`animation`（`@keyframes`）を ui.js に、傾いた四角の描画を `HtmlUiPainter.Transform.cs` に追加。確認は `eng/verify-js-html.mjs` と、Chrome と並べた 24 箱の 1 ページ（位置と大きさは 0.1 px まで同じ）。あわせて、角丸の箱のグラデーションの角、`height` の %、flex の中の文字に影が二重に出る不具合を修正（最初の 2 つは C# 版も）。C# 版に `transform`・`animation` は入れていない。残り：`grid`・`::before`・`<svg>`・`background-image: url()`・`element.animate()`。
- **2026-12-24 HTML 画面の見た目**：engine `00a1ccf1`、SDK `20261224-010243-00a1ccf`。`box-shadow`・`text-shadow`・`<img>`・`transition` を ui.js と `HtmlUiPainter` に追加（`HtmlUiPainter.Effects.cs`）。HTML に書いた `<img src>` は読まれていなかったので、`setAttribute('src')` と一緒に読むようにした。確認は `eng/verify-js-html.mjs` と、Chrome と並べた 1 ページ。C# 版（`Engine.Three` の HTML）には入れていない。残り：`transform`・`animation`・`grid`・`::before`・`<svg>`・`background-image: url()`。
- **2026-12-23 描画先のメモリの使い回し**：`gl.invalidateFramebuffer` で中身を捨てた描画先は、次に描かれるまで画像を持たず、ほかの描画先が同じメモリを使う（`SharedTargets.cs`）。GL の中身は残る約束なので、捨てると言われた物だけが対象で、呼ばないページは変わらない。three.js 用の入口は `js/engine/targets.js` の `discardTarget`、使った量は `--stats` の `discardedTargets`。並びが 30 フレーム同じなら配置を計算し直し、120 フレーム使わない分は返す。照合ページ `src/Samples.ThreeJs/js/pages/discard` は Chrome と同じ行（通常と WholePasses）、描画先 26.5 → 10.5 MB。`webgl_water` は同じ画像で 105 → 54 MB。魚群のゲームの写し（2400×1350）は 400・2000 フレーム目が同 byte、GPU 専用 534 → 468 MB、フレーム間隔と GPU の負荷は同じ。呼ばない公式例 22 本は前と同じ画像。cube・配列・3D・mipmap 付きは対象外。NativeAOT・macOS・iOS と Vulkan の検証層は未確認。魚群のゲーム本体にはまだ入れていない。
- **2026-12-23 Windows のメモリ削減**：WebGL2 の層の 4 つ。1 MiB 以下の buffer は 8 MiB の block に相乗り（Windows では確保 1 回に最低 64 KiB かかる）。画素なしで作った texture は 1 段だけ確保し、mipmap が要る時に全段へ。読み込みで大きくなった upload の ring は、静かな 120 frame の後に縮む。`<img>` は V8 の memory へ展開し、GL へ送った後に画素を捨てて元の圧縮 file を残す（また使えば展開し直す）。魚群のゲーム（2400×1350、起動 40〜50 秒後）で GPU 専用 772 → 638〜654 MB、GPU 共有 187 → 67 MB、working set 1,262 → 1,049 MB、private 1,928 → 1,593 MB。frame 間隔の中央は 16.67 ms のまま。three.js の例 22 本と魚群の 3 場面は公開版と画素が同じ、照合ページ `src/Samples.ThreeJs/js/pages/memory` は Chrome と同じ（WholePasses でも）。`webgl_shadowmap` だけは、同時に多く動かすと公開版でも稀に馬の並びが変わる（モデルの読み終わる順）。起動直後のピークはほぼ変わらない（GPU 専用＋共有 1,059 → 948 MB、working set 1,535 → 1,426 MB）。Mac・iPhone の実機は未確認。
- **2026-12-22 TypeScript の計算を build で compute へ**：`src/*.compute.ts` の関数を、build と開発 session が GLSL・WGSL へ変換する。ブラウザ用のフォルダーは `publish-js-web.ps1`。仕様 [js-compute-build-v1.md](../spec/js-compute-build-v1.md)、結果 [js-tsl-compute-progress.md](js-tsl-compute-progress.md)。
- **2026-12-22 uniform block と GPU compute**：three.js の `WebGPURenderer({forceWebGL: true})`・TSL と、engine だけの拡張 `ENGINE_compute` を足した。ブラウザでは同じページが WebGPU で動く。照合ページ `src/Samples.ThreeJs/js/pages/compute` は 8 行が Chrome と一致、compute 5 行が期待値。経緯・速さ・ゲーム（worm-weave-tsl）の結果は `plans/js-tsl-compute-progress.md`。TypeScript の計算を compute へ変換する道具は試作で、SDK には入れていない（`games/worm-weave-tsl/tools/ts2compute.mjs`）。
- **2026-12-22 WebGL2 の複数描画先（MRT）**：`count` 2 以上の `WebGLRenderTarget` の 2 枚目以降が 0 のまま残る不具合を修正（`games/worm-weave` で発見）。再現ページ 12 条件が期待値、照合ページ 22 行が Chrome 156 と一致、MRT を使わない 12 ページ（公式例 8、worm-weave、aose-stream、j22-pages、template）は旧 SDK と同じ画像、`envlight-check`・`j9b-check` 合格。整数の描画先と `clearBuffer*` は未対応。Vulkan の検証層・NativeAOT・macOS は未確認。
- **2026-12-21 WebGPU（ブラウザ）**：段階 3（guinea-herd の計算を wasm で、Windows と全条件 hash 一致、3 万匹 p95 14.4 ms）、魚群の wasm の C#（JS と同じ速さ、NativeAOT-LLVM は wasm の thread 非対応）、魚群の WebGPU compute（1 万匹で frame の処理 5.9→0.6 ms、10 万匹 24 倍、小魚のずれ p95 約 3.9 cm を利用者が許可）、itch.io 版（静的 zip、header なし、GPU／JS 自動）を engine に統合（`316b21d2`、`9af30cf7`）。ブラウザ向け SDK `20261221-012758-ad7e8eb`。報告は `artifacts/webgpu-win/{stage3,fish,fish-compute,fish-itch}/report.md`。利用者の方針：エンジンの上は C# の並列のまま、ブラウザは itch.io に載せられる形、wasm の thread は使える時だけの上乗せ。
- **2026-12-27 pipeline の先行作成と GPU の名前**：`shader-package.json` の実行が `shaders.pkg` の隣に `pipelines.txt` も書き、Windows / macOS の製品が読み込み中に最大 4 スレッドで先に作る（iPhone で使っていた `PipelineList`）。焚き火のゲーム、保存なしの初回起動：描画の途中で作る時間が CoreCLR 582 / 576 → 0 / 0 ms、NativeAOT 570 → 0 ms（18 本を 0.2〜0.3 秒で作成、待ち 0）。計測開始後のフレーム間隔に差は無い。起動全体の短縮と macOS は未測定。変更前・一覧あり・なし・壊れた一覧・名前付きの絵は全画素一致。`--gpu-markers`（`ENGINE_GPU_MARKERS=1`）で pass と材質の名前を出し、Nsight Graphics の capture で確認（RenderDoc は未確認）。
- **2026-12-27 計算用 pipeline の先行作成**：`pipelines.txt` に GPU compute（`src/*.compute.ts` と `ENGINE_compute`）の pipeline も入れ、描画用と同じく読み込み中に別スレッドで作る。
  それまでは最初の dispatch で 1 個ずつ作り、ジャングルのゲームの初回起動で約 1.2 秒かかっていた。既存のゲームは NativeAOT の製品を作り直すだけで効く。測定値は統合 commit に記す。
- **2026-12-28 裏でのリンクと、部品に分けた pipeline**：`KHR_parallel_shader_compile` を出し、`linkProgram` から GLSL の変換・反映・頂点側と画素側の pipeline の部品（`VK_EXT_graphics_pipeline_library`）を別スレッドで作る。描画時は結合だけ（約 0.01 ms）で、最適化した版が後で替わる。`compileAsync` は本当に用意ができてから終わる。必須の shader package（iPhone）、一覧 `pipelines.txt` にあるプログラム、拡張の無い GPU は今までの経路。
  ジャングル、一覧なし、driver が知らない exe 名の初回：操作できるまで 9.9〜12.5 秒 → engine だけで 5.9 秒、ゲームが `compileAsync` を少しずつ呼ぶと 4.0〜4.7 秒。描画時の生成 6.6〜8.6 秒 → 1 ms。絵は 3 場面で全画素一致、WebGL2 のページ 49 件合格。macOS・iPhone・他社 GPU・Vulkan の検証層は未確認。
- **2026-12-28 シェーダーの先読み `prepare`**：`js/engine/prepare.js`（[仕様](../spec/js-prepare-v1.md)）。three.js の `compileAsync` を物 1 つずつに分けて頼み、読み込みの絵を動かし続ける。WebGLRenderer と WebGPURenderer、engine とブラウザで同じ。ひな形 `js-three`・`js-three-parts` は最初から使う。
- **2026-12-28 空気の中で見える光 `VolumetricLight`**：`js/engine/volumetric.js`（[仕様](../spec/js-volumetric-v1.md)）。太陽・スポットライト・点光源の光の筋を、three.js の影の絵を使って半分の大きさで計算する。WebGLRenderer のみ。Mac・iPhone は未確認。
  22 種類の材質の試験ページで、engine の最初の 1 枚 0.43 秒 → 0.03 秒、Chrome（WebGPU）の初回の表示 1.8 秒 → 0.8〜1.0 秒。影と全画面の pass は最初の 1 枚で作る。
- **2026-12-29 森の細部**：鹿肉のゲームで作った 3 つを engine へ。草に置いた物 `land.lay()`、手前の葉 `land.reveal()`（[仕様](../spec/js-terrain-v1.md)）、霧の色の向き `new Sky({hazeSun: 1})`（[仕様](../spec/js-sky-v1.md)）。書かなければ絵は変わらない。見本 `pages/thicket`。Mac・iPhone は未確認。
- **2026-12-30 四足の動物 `Animal`**：engine `c650dc4c`、SDK `20261229-224513-c650dc4`（ブラウザー対応）：`js/engine/animal.js`（[仕様](../spec/js-animal-v1.md)、見本 `pages/animal`）。クリップなしで歩く・速歩・駆け足、見る・食べる・座る・伏せる、クリップの足を地面に合わせる。`Legs` は、前足 2 本が背骨を共有する骨組みで前足を 1 本と数えていたのを直した。公開版は候補と全 2573 ファイル一致。片側からの立ち伏せ、泳ぎ、耳・顎、Mac・iPhone の実機は残る。動きの自然さは未受理。
- **2026-12-30 大勢の人と動物**：engine `61adf986`、SDK `20261230-024859-61adf98`（ブラウザー対応）：書き方は変えず、足場を調べる仕事を全員で共有し、exe では姿勢の計算を C# で行う（[仕様](../spec/js-crowd-v1.md)、[作業指示](js-crowd-workorder.md)）。人と動物 500 体・箱 400 個の `update` は、NativeAOT の exe で 8.4 ms、ブラウザーで 15〜17 ms。目安の 4 ms には届いていない。動く床は、そのフレームの最初の `update` より前に動かす。Mac・iPhone の実機は未確認。別件：起動直後にまれに NVIDIA のドライバーの中（裏のスレッドの `vkCreateGraphicsPipelines`）で落ちる。未修正。
- **2026-12-30 レンズのぼけ・使い込んだ素材・見た目の入口**：engine `8fb8d8c7`、SDK `20261230-043912-8fb8d8c`（ブラウザー対応）：`new Lens(renderer, {focus: hero})`、`wear(model)`、`js-backend.md` 冒頭の「Improve the look」（[仕様](../spec/js-look-v1.md)、[作業指示](js-look-workorder.md)）。GPU は 1080p で `Lens` +0.6〜1.2 ms、`wear` +0.3〜0.4 ms。画質は未受理：強くぼけた手前の縁の硬さ、細い線のちらつき、明るい縁に出る白い点と小さな白い四角、剥げの幅の一様さ。Mac・iPhone の実機は未確認。
- **2026-12-30 起動時にまれに落ちる件**：上と同じ SDK。NVIDIA のドライバー（610.78）は、最初に本当にコンパイルする時に `nvrtum64.dll` を準備し、済んだ印を最後に付けるので、その間に別のスレッドがコンパイルを始めると、使う直前の表が消えて無言で終わる（exe の名前による）。`Gpu.StartCompiler` が、どのキャッシュにも無い小さなシェーダーを最初に一つだけ単独で作る。二つのスレッドをわざとぶつける試験で、直す前は 24 回中 2 回、後は 73 回中 0 回。`Engine.Rendering.Vulkan` が直接作るパイプラインはこの守りの外（通常は 1 スレッド）。
- **2026-12-30 レンズのぼけの仕上げ**：engine `14044a66`、SDK `20261230-070634-14044a6`（ブラウザー対応）：手前の縁が動いている間も溶け、樽の右端の白い四角は消えた（[作業指示](js-lens-finish-workorder.md)）。使い方と既定は同じ。GPU は 1080p で +1.2〜1.5 ms（前は +0.7〜1.3 ms）、メモリは同じ。画質は未受理：帯の白い粒、電線と遠くの金属の瞬き、ごく小さい光の明滅が残り、ピントの合った細部が少し柔らかくなった。Mac・iPhone の実機は未確認。
- **2026-12-30 照り返しの光の仕上げ**：engine `6a6b84d5`、SDK `20261230-110818-6a6b84d`（ブラウザー対応）：壁のまだらと格子がほぼ消え、物の接する所が暗くなり、閉めた家の中が明るすぎなくなった（[作業指示](js-bounce-finish-workorder.md)）。使い方と既定は同じ。点滅する灯りの部屋で更新の p99 は 0.78 → 1.50 ms、GPU は最大 +0.41 ms。灯りの変化は 5 フレーム遅れて出る。画質は未受理：箱の右の縁の暗さ、計算中の天井ぎわの薄い斑点、動く物の間接の影なし。最初の更新は約 20 ms（目標 14 ms に未達）。Mac・iPhone の実機は未確認。あわせてエラー番号 8 つの説明を補った。
- **2026-12-31 動く人と物が照り返しの光をさえぎる影**：engine `aeb2a35d`、SDK `20261230-191611-aeb2a35`（ブラウザー対応）：歩く人の左右の足、球、箱、動物の足元が暗くなる（[作業指示](js-bounce-moving-workorder.md)）。`Bounce` の書き方は同じ。1080p で歩く人と箱数個は GPU +0.36 ms・更新 +0.05 ms、500 体は合計 +1.5 ms（目安 +1 ms を超過）。uniform の上限が小さい端末では細かく追う数を減らす。画質は未受理：球の接地点が明るめ、止まった箱の影が計算に入る時に薄くなる、大勢の遠い人は丸い影。Mac・iPhone の実機は未確認。
- **2026-12-31 動物の動きの仕上げ**：engine `1082e562`、SDK `20261230-224911-1082e56`（ブラウザー対応）：起き上がり・伏せ・曲がり方・草を食む首・耳（[作業指示](js-animal-finish-workorder.md)）。`Animal` の書き方は同じ。JS と C# の姿勢計算に同じ版の印を入れ、違えば JavaScript で計算する（固定の本体を使う Android の APK で計算が食い違うのを防ぐ。固定部品を作り直すまで Android の姿勢計算は JavaScript。exe の 500 体で更新 8.1 ms に対し 14.8 ms）。動きは未受理：狐の歩きはほぼ変わらない、駆け足で縮む時に脚が重なる、その場の回転は最大の急変がわずかに増えた、鹿の肩の皮が角ばる、腹や関節が地面に入ることがある。実写との比較、Mac・iPhone・Android の実機は未確認。

### J17：J16b で見つかった engine の 2 つの問題（ユーザー 2026-12-18「統合して直して」）
- **J17a 済**（2026-12-18）：原因は WebGL2 の層が新しい深度を 0 で始めていた事（WebGL は 1.0）。`engine` の `4b0d30cc` に統合・push、SDK `20261218-090750-4b0d30c` を公開（`artifacts/js-envlight/report.md`）。
- **J17a**：engine の three.js で環境光（`scene.environment`、PMREM）がほとんど効かない。作業指示 `plans/js-envlight-j17a-workorder.md`（J16 の session が着手、worktree `engine-js`、branch `codex/js-envlight`）。
- **J17b 済**（2026-12-18）：C# の tick を専用の thread で描画と重ね、snapshot・Write の並列・1 frame 2 tick まで。魚群 10 万匹で 12・6 thread とも 60 fps（J17b の測定）、tick の確保 0 B、hash 不変。`engine` の `fd9ab9f3` に統合・push、SDK `20261218-101809-fd9ab9f` を公開。`games/fish-school-ecs` をこの SDK へ指し直した。統合後の確認：決定論一致、12 thread 10 万匹 p95 17.5〜17.7 ms。6 thread 10 万匹は 34〜40 ms だったが、J16c の作業途中の重い page（bloom・新しい魚）で測った物で比較にならない。J16c の後に測り直す（`artifacts/js-tick-overlap/report.md`）。
- **J17b**：tick と描画が同じ thread で、frame が 16.7 ms を超えると 50 ms の引っかかりが出る。目標は魚群 10 万匹で 12 thread 60 fps。作業指示 `plans/js-tick-overlap-j17b-workorder.md`（J14 の session、worktree `engine-ecs-fast`、branch `codex/js-tick-overlap`）。
- 2 つは file が重ならないので並べる。J16b の統合の後に始める。

### 後で：TypeScript で書く（ユーザー 2026-12-18「後で、TSで魚群デモをThree.js使って書くのをLLMにやらせてよいでしょうか」）
- LLM に TypeScript＋three.js で魚群デモ（J16 と同じ物）を書かせる。型の検査で、走らせる前に誤りが分かる見込み。
- 要る物：
  - engine の JS backend が `.ts` を読めること。埋め込みの Node（v26）の型の除去（type stripping）で `.ts` の module をそのまま読める見込み（未確認）。読めなければ build の時に JS へ変換する。
  - `dev-game` が `.ts` の保存も見ること。誤りの file:行を `.ts` の行で出すこと。
  - 型の検査の道具（`typescript`）と three.js の型（`@types/three`、r174 に合う版）。どちらも npm からの download が要るので、その時にユーザーの承認を取る。
  - Chrome 版も同じ `.ts` から作る（変換の道具が要る。これも download の承認）。
- LLM に書かせるのは試行なので、始める時にユーザーの承認を取る。比べるなら、JS で書いた J16 と、同じ課題・同じ見た目の基準で。
- 順番：J16b の後。**ユーザー 2026-12-18「J16が終わったら試してみてください」→ 同日「TS版はそれ以降に承認があればつくるかんじで」**：J16b の結果を見てユーザーが決める。始めるには改めてユーザーの承認が要る（自動では始めない）。npm からの download（`typescript`・`@types/three` と変換の道具）は、始める時に名前・出所・大きさを示して承認を取る。

## 並べ方
- J9 と J10 は、どちらも窓・描画・SDK に触るので、順に行う（J9 → J10）。J9b（部品を広げる・例で測る）は Engine.Js の JS 側と sample が中心なので、J9a と並べてよい。ただし実装の並行は最大 2 系統なので、J11b（物理）が終わってから始める。
- J13 は J9b・J12・J14 の後。
- J12 は測定で、J9・J10 と file がほぼ重ならない（sample と測定用の page だけ）。空いた系統から始めてよい。
- J11 は物理だけで、J9・J10 と file が重ならないので、並行してよい（実装の並行は最大 2 系統）。GPU を使う確認は GPU lock で排他。
- J8 の取り込みと、別に進む engine の作業（`codex/three-p102` など）の後に、それぞれ最新の `engine` から始める。
