# ECS の速い道 v1（J14）

2026-12-18。作業指示 `plans/ecs-fast-path-j14-workorder.md`、前段の測定 J12（`artifacts/js-backend/j12/report.md`）。結果は `artifacts/ecs-fast/j14/report.md`。

## 1. 位置づけ

数万〜数十万の entity を毎 tick、決定論のまま動かすための ECS。今の `EcsWorld`（`src/Engine.Simulation`、Q32.32、EntityId と component、保存 `EcsSnapshot`）の**横に並べて置く新しい入口**。今の ECS の API・Save・試験は変えず、互いに参照しない。

| project | 中身 |
|---|---|
| `src/Engine.Numerics.Deterministic` | `SoftMath` と数の規則の検査（`SoftNumericRules.targets`）。SoftStep と共有 |
| `src/Engine.Simulation.Fast` | `FastWorldBuilder`・`FastWorld`・`IFastSystem`・`FastChunk`・`FastQ32`。数の規則の検査（`SOFT_NUMERIC_RULE`）を build の前に通す |
| `src/Engine.Js.Ecs.Fast` | `FastRenderBridge`：速い道の列を直接読んで three.js の行列を書く。共有の配置は `EcsRenderBridge` と同じで、page は `js/engine/ecs.js` をそのまま使う |
| `src/Samples.FastBoids` | J12 の群れを速い道で書いた例（`Flock`）。数の規則の検査あり |
| `src/Engine.Simulation.Fast.Probe` | selftest・最小例・群れの速さと tick ごとの Save hash（CoreCLR／NativeAOT） |

## 2. 形

- **表（table）**：同じ列を全部持つ entity の行の集まり。列は `float`（float32）か `int`（int32）。列ごとに連続した配列が 2 本ある（今の値と作業用）。行は詰めて並び、破棄すると最後の行がその穴へ移る。
- **entity**：`FastEntity(Table, Slot, Generation)`。slot は生きている間は変わらず、行は移る。破棄で generation が上がり、古い値は `ECS_FAST_ENTITY` で止まる。空いた slot は後入れ先出しで再利用する（Save に入る）。
- **上限**：表の容量は作者が決める（`Table(name, capacity)`）。engine の固定の小さい上限は無い。.NET の配列の大きさ（4 byte の値で約 5.4 億行）と、Build の時に process が使えるメモリの半分（`ECS_FAST_CAPACITY_MEMORY`）で止める。列は 1 表に 64 まで。
- **system**：`IFastSystem` を実装し、表・読む列（どの表でも）・書く列（自分の表だけ）・区切りの行数（既定 1024）を宣言する。1 列を書く system は 1 つだけ。
- **書く列の無い system**（J16b で決定、許す）：書く列が空の system も宣言できる。`Prepare` が読む列から作業領域（例：複数の表をまとめた格子）を作り、後の system が同じ object を通して読む。作業領域は毎 tick 作り直し、Save に入らない（5 節の決まりの通り）。読む列は宣言するので、宣言していない読みの検査は今のまま働く。`Run` を 1 回にしたい時は区切りの行数を大きくする。selftest「a system without writes runs」。

```text
FastWorldBuilder.Table(name, capacity) → FastTableBuilder.Float(name[, initial]) / Float(name, min, max, initial) / Int(name[, initial])
FastWorldBuilder.System(name, table, IFastSystem, reads, writes, chunkRows = 1024)
FastWorldBuilder.Build(threads = 1, logCapacity = 65536) → FastWorld
FastWorld.Step() / Create(table) / Destroy(entity) / Set(entity, column, value) / Get / Current(column) / Previous(column)
          Count / Capacity / RowOf / EntityAt / IsLive / LogWritten / LogAt / Save() / Load(bytes) / Describe() / LastStatistics
IFastSystem.Prepare(in FastSystemContext)  一度、1 thread
IFastSystem.Run(in FastChunk)              区切りごと、複数の thread で同時に
IFastSystem.Finish(in FastSystemContext)   一度、1 thread（区切りごとの値を区切りの順に合わせる）
FastChunk.Read(column) 全行 / Write(column) 自分の行 / Entity(table, row) / RowCount / Destroy(entity) / Create(table).Set(column, value)
```

## 3. 数の規則

SoftStep と同じ float32＋機種をまたぐ決定論の規則（`spec/physics-softstep-numeric-v1.md` 2 節、2026-12-18 ユーザー決定）。

- FMA なし。`Math`／`MathF` を直接呼ばない（平方根・sin/cos は `SoftMath`）。`Vector<T>` なし。`double`・`decimal` なし。`Dictionary`／`HashSet`・`Parallel`／`Task`／`ThreadPool`・時刻・乱数なし。
- `Engine.Simulation.Fast` と `Samples.FastBoids` は `../Engine.Numerics.Deterministic/SoftNumericRules.targets` を読み、全 source を build の前に検査する（`SOFT_NUMERIC_RULE`）。
  - `SoftMath` と規則は共有の project `Engine.Numerics.Deterministic` にある（J14b で物理の project から移した。数の結果は 1 bit も変わらない）。速い道は物理を参照しない。
- 並列は `Thread` と `Interlocked` で自前に作る。区切りの大きさと合わせる順が固定なので、scheduling は結果に入らない（4 節）。
- 状態は bit のまま保存・比較する。-0 もそのまま持つ。
- **今の ECS の Q32.32 との変換は `FastQ32`**：
  - `ToFloat(raw)`：int64→float32 の 1 回の丸め（最近接・偶数）と、2^-32 の正確な倍。
  - `FromFloat(v)`：2^32 の正確な倍と、0 から遠い方への丸め。Int64 に飽和する。
  - どちらも機種によらない。非有限の値は入口で `ECS_FAST_INPUT_NOT_FINITE`。

## 4. tick の進め方

`Step()` は system を宣言の順に 1 回ずつ回し、最後に確定する。tick は全部か無か。

1. **Prepare**（1 thread）：表の全行を読める（例：近くを探す格子を作る）。
2. **Run**（区切りごと）：
   - 区切り i は行 [i×chunkRows, …) を持つ。区切りの大きさは thread 数によらない。
   - 書く列は、その区切りの行だけを今の値から作業用へ写してから system に渡す。
   - **読みは「この system の前の状態」**：tick の頭の値と、この tick で前の system が書いた列。自分が書く列を他の行から読むと tick の頭の値になる（群れの Jacobi 型）。
   - 区切りは 1..N の thread が 1 つの番号札から取る。どの thread が回しても同じ bit になる。
3. **区切りの後の検査**（同じ thread）：
   - 書いた float の列に非有限の値があれば、その tick を捨てる。
   - 範囲付きの列（`Float(name, min, max, initial)`）は範囲へ切り詰め、数を数える（`LastStatistics.Clamped`、保存しない）。
4. **Finish**（1 thread）：区切りごとの値を区切りの順に合わせる。
5. **確定**：
   - 書いた列は今の値と作業用を入れ替える。前の値は `Previous()` で読める。
   - 生成・破棄を行う。順は、破棄（system の順・区切りの順・頼んだ順。死んだ entity や二重の破棄は数えて無視）のあとに生成（同じ順）。
   - 容量を超える生成は落として数える（`CreatesDropped`）。
   - 構造の変更（生成・破棄・行の移動）は表ごとの log の環に入る。

**確保**：定常状態で 1 tick 0 B。区切りの数が増えた時だけ、命令の buffer を広げる。worker の合図は kernel の event（AutoResetEvent）。ManualResetEventSlim の managed lock は、NativeAOT で初めて待ちに入る競合の時に確保する。

**捨てる時**（旧状態を保つ）：

- 書いた列の非有限の値：`ECS_FAST_INTERNAL_NONFINITE`。表・列・行・slot を示す。
- system の例外：`ECS_FAST_SYSTEM_FAILED`（内側の例外つき）。
- system が起こした `ECS_FAST_*`（例：宣言していない列の読み）：その code。
- 捨てた後も、Tick・列・entity・Save の byte は前のまま。`Previous()` は一度だけ `Current()` と同じになり、描画は 1 frame 補間しない。

**tick の外の変更**：`Create`／`Destroy`／`Set` は Step の間に呼ぶ（Step の中では `ECS_FAST_IN_STEP`）。`Set` は今と前の両方を変える（瞬間移動。補間しない）。

### 4.1 tick と frame を重ねる（J17b）

JsGame は既定で、tick（`Tick` の hook）と frame（page・描画の準備・present）を main thread で順に回す。1 frame の仕事が 16.7 ms を超えると、FIFO の present が数 frame 分まとめて待ち、間隔の p95 が約 50 ms になる（J14・J16b）。

`JsGameOptions.Step` を置くと、tick を 3 つに分けて、Step を JsGame の tick thread で回す。

| 段 | thread | 速い道での中身 |
|---|---|---|
| `Tick` | main | tick の境の入力：`TakeRequests`、`world.Set` |
| `Step` | tick thread | `world.Step()`、続けて `bridge.Snapshot()` |
| `AfterStep` | main | `bridge.Sync()`（構造の変更を page の event へ、snapshot を差し替え） |

**流れ（実時間の再生・`--stats`・`--dev`）**：

- 時計が tick T に届いた時、tick T の Step はもう前の frame の間に走っている。main はそれを待ち（`tickWaitMs`）、`AfterStep`、`Tick` の数を 1 進める。
- 続けて、すぐ tick T+1 の `Tick`（入力）を取り、Step を tick thread で始める。main はそのまま frame（`BeforeFrame`＝`Write(alpha)`、page、present）へ進む。
- 最初の tick だけは重ねずにその場で回す（`Write` が初めて snapshot を読む前に、snapshot を 1 つ作るため）。
- 遅れの規則：250 ms を超えて遅れたら時計を今へ合わせて残りを捨てる（前と同じ）。重ねる時だけ、1 frame で進める tick は 2 つまでとし、残りは次の frame からに回す（`alpha` は 1 で止まる）。2 つ目はその場で回して待つ。理由：present が 40〜50 ms 止まった後に届いた 3〜4 つの tick を続けて待つと（Step 7〜10 ms × 2〜3）、その frame も 16.7 ms を超え、次の present がまた止まる、という揺れが続いた（魚群 10 万匹、12 thread、同じ設定で 3 回に 1 回ほど p95 42〜45 ms）。64 tick/s と 60 frame/s では 2 つ届く frame は普通にある（約 15 frame に 1 回）ので、上限は 2 とし、遅れは 1 frame に約 1 tick ずつ取り戻す。tick の順と中身、入力を取る境目は変わらない。
- `--capture`・`--self-test`（決まった刻み）は重ねない：`Tick`→`Step`→待つ→`AfterStep` を順に回す（前と同じ順、同じ絵）。thread の受け渡しと snapshot の経路は同じ。
- development の再読み込みと終わりは、走っている Step を待つ。Setup（`Rebuild`）は Step の外で回る。

**同期の点**：

- tick thread への合図と待ちは kernel の event 2 つ（AutoResetEvent。確保なし）。
- `Tick` と `AfterStep` の間（Step が走りうる間）、main thread は world に触らない。`Write` は snapshot だけを読み、`TakeRequests` は page の要求の環だけを読む。
- `FastWorld.InStep`（J17b）：Step の間 true。snapshot を使わない `Write` は、これが true なら `ECS_BRIDGE_IN_STEP` で止まる。Step の間の `Create`／`Destroy`／`Set` は今まで通り `ECS_FAST_IN_STEP`。
- Step の例外は待ちの所で main へ投げ直す（前に `Tick` が投げたのと同じ所でゲームが止まる）。

**snapshot**（`FastRenderBridge.Snapshot()`）：

- Step の直後（同じ thread）に、描く列（姿勢の列と instance 属性の列、重複を除く）の `Previous()` と `Current()`、表ごとの行数と log の位置を写す。
- 前の値が要らない列（`Current` 補間だけの属性）は今の値だけ。`Previous()` が `Current()` と同じ buffer の列（書かれなかった列・Load の後・捨てた tick）は 1 回だけ写す。
- 組は 2 つ：shown（`Write` が読む）と pending（`Snapshot` が書く）。`Sync` が pending を shown にする。pending が `Sync` の見た world と違えば（Snapshot の後に行が変わった、Snapshot が無い）、`Sync` はその場で shown を取り直す。
- 一度でも `Snapshot()` を呼んだ bridge は、それ以後 `Write` で world を読まない。呼ばない bridge は前と同じ（world の `Previous`／`Current` を読む）。
- `Write` は同じ値から同じ式で書くので、行列と属性は world から読んだ時と同じ bit。
- `Snapshot()` の後の `Set` は次の tick から絵に出る（`Write` は Step の直後の値を読む）。

**Write の並列**（`FastRenderBridge.WriteThreads`、既定 1＝前と同じ）：

- 重ねても、main thread の `Write` が長いと絵が乱れる。魚群 10 万匹で `Write` は約 5 ms。main の 1 frame の仕事が約 6.5 ms になり、present が約 42 ms ずつまとめて待った（GPU の使用率は約 45%）。`Write` を止めると間隔の p95 は 16.9 ms になった（診断用の一時の build）。
- `WriteThreads` = N なら、行を 4096 行の区切りに分け、呼んだ thread と N−1 本の補助 thread が 1 つの番号札から取る（FastJobs と同じ形、kernel の event、確保なし）。どの区切りも同じ式で同じ値から書くので、bit は thread 数によらない。
- Step の thread と同時に走るので、合わせた数を機械の thread 数に収める。

**メモリ**：snapshot は 2 組 ×（前と今）× 描く列の数 × 容量 × 4 byte（`SnapshotBytes`）。魚群 10 万匹（表 3 つ、描く列 12、うち前の値が要る 11）で 2 × 23 × 10 万 × 4 ≈ 18 MB。最初の `Snapshot()` で確保し、以後は確保しない。

**遅延**：

- 絵：時計の時刻 t に描く状態は前と同じ（tick T−1 と T の間を alpha で補間）。
- 入力：page の要求は 1 tick（1/64 s ≈ 15.6 ms）遅れて入る。tick T+1 の入力は時計が tick T に届いた frame の頭で取るため。決定論の契約は変わらない（入力は tick の境で取り込み、記録と再生は tick の番号つき）。
- tick thread で `Step` が 1 tick より長くかかる時は、main が待つ（重ねない時と同じく、その frame が遅れる）。

**確保**：

- 定常状態の tick の確保は 0 B（main の hook、tick thread、world の worker）。
- `FastWorld.WorkerAllocatedBytes`（J17b）：worker thread が区切りを回す間に確保した byte（呼んだ thread は含まない）。`GC.GetAllocatedBytesForCurrentThread` の差を worker ごとの枠に足す（確保なし）。
- `--stats` は重ねる時、page と同時に確保する main thread を除くため、thread ごとに数える：main の `Tick`・`AfterStep`、tick thread の `Step`、`JsGameOptions.StepWorkerAllocatedBytes`（worker）。

## 5. 決定論の契約

契約 ID `engine.simulation.fast/v1 float32 2026-12-18`（`FastWorld.ContractId`）。同じ宣言・同じ入力・同じ Save からは、次の組み合わせで同じ bit になる。

- CoreCLR（tier の切り替えあり・なし）と NativeAOT（portable x64、x86-64-v3）
- thread 数 1..N
- Save→Load の継続

検査は `fast-probe boids --hash`。手順は `artifacts/ecs-fast/j14/scripts/determinism.ps1`。ARM64 は機材が無く未確認（probe に x64 だけの経路は無い）。system の object の field は毎 tick 作り直す作業領域とし、次の tick を左右する物は列に置く（Save は列だけを持つ）。

## 6. 診断（`FastWorldException.Code`）

| code | いつ |
|---|---|
| `ECS_FAST_NAME` | 名前が空・65 文字以上・使えない文字・重複 |
| `ECS_FAST_CAPACITY`／`_CAPACITY_MEMORY` | 容量が 1 未満・配列の上限超え／表が process の使えるメモリの半分を超える |
| `ECS_FAST_COLUMN_COUNT` | 1 表に 65 列以上 |
| `ECS_FAST_INPUT_NOT_FINITE`／`_INPUT_RANGE` | 作者の値（初期値・`Set`・`FastQ32.FromFloat`）が非有限／範囲外、範囲そのものが不正 |
| `ECS_FAST_TABLE_UNKNOWN`／`_COLUMN_UNKNOWN`／`_COLUMN_KIND`／`_COLUMN_TABLE` | 無い表・列、float と int の取り違え、他の表の列 |
| `ECS_FAST_WRITE_TABLE`／`_WRITE_CONFLICT` | 他の表の列を書く宣言、1 列を 2 つの system が書く |
| `ECS_FAST_SYSTEM_NULL`／`_CHUNK_ROWS`／`_THREADS`／`_LOG`／`_BUILT` | 実装なし・区切り 0・thread 0 か 257 以上・log の大きさ・builder の再利用 |
| `ECS_FAST_UNDECLARED_READ`／`_UNDECLARED_WRITE` | system が宣言していない列を読む・書く（その tick を捨てる） |
| `ECS_FAST_ENTITY`／`_ROW`／`_TABLE_FULL`／`_IN_STEP` | 生きていない entity、無い行、容量いっぱいの `Create`、Step の中で world を変える |
| `ECS_FAST_INTERNAL_NONFINITE`／`_SYSTEM_FAILED` | tick を捨てた（4 節） |
| `ECS_FAST_LOG`／`_LOG_OVERRUN` | log の番号が範囲外・環から消えた（読む側は作り直す） |
| `ECS_FAST_SAVE_MAGIC`／`_CONTRACT`／`_DEFINITION`／`_CORRUPT`／`_NONFINITE`／`_RANGE`／`_SIZE` | Load の拒否（何も変えない）、Save が 1 配列に入らない |

`FastWorld.Describe()` は、表（行数・容量・列・書く system）、system（読む・書く列、区切り）、tick、thread 数、契約、宣言の指紋、直前の tick の統計を JSON で返す。

## 7. Save

little endian。

| 部分 | 中身 |
|---|---|
| 頭 | magic `ECSFAST1`、契約 ID（長さつき UTF-8）、宣言の SHA-256、tick（int64）、表の数 |
| 表ごと | 行数、使った slot の数、空き slot の数 |
| 表ごと | slot ごとの generation と行＋1（0 は空き） |
| 表ごと | 空き slot の stack、行の順の slot |
| 表ごと | 列ごとの生きている行の bit |

- 宣言の指紋に入る物：表と列の名前・型・初期値の bit・範囲の bit、system の名前・表・読む列・書く列・区切りの行数。区切りの大きさは、区切りごとの和を合わせる system の結果を変えるので入れる。
- 入らない物：thread 数、統計、log、`Previous()`。
- Load は全部を検査してから置き換える。拒否なら何も変えない。Load の後は log が 0 から始まり（描画の橋は作り直す）、`Previous()` は `Current()` と同じ。

## 8. 最小例（`src/Engine.Simulation.Fast.Probe/Example.cs`）

```csharp
var b = new FastWorldBuilder();
var bee = b.Table("bee", 10_000);
var px = bee.Float("px"); var py = bee.Float("py"); var vx = bee.Float("vx"); var vy = bee.Float("vy");
b.System("swarm", bee.Handle, new Swarm(px, py, vx, vy), reads: [px, py, vx, vy], writes: [px, py, vx, vy]);
using var world = b.Build(threads: 4);
for (int i = 0; i < 10_000; i++) { var e = world.Create(bee.Handle); world.Set(e, px, i % 100 - 50f); world.Set(e, py, i / 100 - 50f); }
for (int tick = 0; tick < 64; tick++) world.Step();

sealed class Swarm(FastColumn<float> px, FastColumn<float> py, FastColumn<float> vx, FastColumn<float> vy) : IFastSystem
{
    float cx, cy;
    public void Prepare(in FastSystemContext ctx)   // 1 thread: the centre, in row order
    { var x = ctx.Read(px); var y = ctx.Read(py); float sx = 0, sy = 0; for (int i = 0; i < x.Length; i++) { sx += x[i]; sy += y[i]; } cx = sx / x.Length; cy = sy / x.Length; }
    public void Run(in FastChunk c)                  // each chunk, any thread: its own rows
    {
        var x = c.Read(px); var y = c.Read(py); var u = c.Read(vx); var v = c.Read(vy);
        var ox = c.Write(px); var oy = c.Write(py); var ou = c.Write(vx); var ov = c.Write(vy);
        for (int r = 0; r < c.Count; r++)
        {
            int i = c.Start + r;
            float nu = (u[i] + (cx - x[i]) * 0.5f / 64f) * 0.99f, nv = (v[i] + (cy - y[i]) * 0.5f / 64f) * 0.99f;
            ou[r] = nu; ov[r] = nv; ox[r] = x[i] + nu / 64f; oy[r] = y[i] + nv / 64f;
        }
    }
}
```

群れ全体（近くの 8 体、格子、向き）は `src/Samples.FastBoids/Flock.cs`（約 200 行）。

## 9. 描画（`FastRenderBridge`）

- 1 つの種類（kind）が 1 つの表を描く。表の行 i が instance の行 i で、10 万体なら 1 つの `InstancedMesh`、1 draw になる。
- `Sync()` は world の構造の変更の log を page の event（create／destroy／move／reset）に変える。遅れが log の環を超えたら、または Load の後は作り直す。
- `Write(alpha)` は `Previous()` と `Current()` の姿勢の列を補間し、`Matrix4.compose` の行列を書く。式は `EcsRenderBridge` と同じ（位置は線形、向きは短い弧の nlerp、大きさは線形）。確保は無い。
- world を書かない。page からの要求は `TakeRequests` で tick の境に取り、入力として記録する。
- **instance 属性**（J16b）：`FastRenderKind.Attributes` に `FastRenderAttribute(name, 列 1〜4, 補間)` を置くと、page の `ecs.define(kind, {instanced: true, …, attributes: [name]})` が geometry に同じ名前の `InstancedBufferAttribute`（vec1〜4）を付ける。
  - 補間は成分ごと：`Linear`（前→今）、`Cyclic(period)`（短い向き、結果は [0, period)）、`Current`（今の値）。式は double で計算して float に 1 回丸める（行列と同じ）。`Write` の中で行列の後に書き、確保は無い。
  - 共有の配列は種類ごと・属性ごとに 容量 × 成分数 の float（`LedgerBytes` に入る）。`ExposeEcs` は `__ecs.attributes[種類][名前]` に置く（属性の無い world では置かない）。
  - Save に入らない（元の列が入る）。行の移動は列ごと動くので属性も付いて行く。
  - 検査：`ECS_BRIDGE_ATTRIBUTE_NAME`（GLSL の名前でない・three.js が使う名前・重複）、`_TABLE`（他の表の列）、`_SIZE`（0 個か 5 個以上の列、補間の数が列と違う）、`_COUNT`（1 種類に 9 個以上。WebGL2 の頂点属性 16 のうち行列 4 と位置・法線・uv などを残す）、`_PERIOD`（`Cyclic` の周期が正の有限でない）。page は宣言の無い名前・geometry の同じ名前の別の大きさ・instanced でない種類を止める。
- **型付きの要求**（J16b）：`new FastRenderBridge(world, kinds, [new FastRequest("pointer", "ifff") { Min, Max }])`。型の文字は `i`（int32）・`f`（float32）で合わせて 8 個まで。枠の配置は今のまま（`RequestInts` = 2 + 8）で、f は float32 の bit を int の枠に入れる。
  - page は `ecs.request('pointer', mode, x, y, z)`（型の文字ごとに 1 つ）。`Math.fround` で float32 に丸め、非有限・範囲外をそこで止める。
  - `TakeRequests(tick, List<FastRequestValue>)` は確保なし（list に余裕がある時）。`FastRequestValue` は tick・要求の番号と名前・型・bit を値で持ち、`Int(k)`／`Float(k)`／`Bits(k)` で読む。記録した値は `FastRequestValue.FromBits` で同じ bit に戻る。
  - C# 側も同じ検査をする。非有限・範囲外の要求は使わず数え（`RejectedRequests`）、他を全部取った後で最初の 1 つを `ECS_BRIDGE_REQUEST_NOT_FINITE`／`_RANGE` で投げる。型の違う読みは `_TYPE`。
  - 決定論：取り込みは tick の境だけ。記録・再生は bit のまま。要求は Save に入らない。続く値（pointer の位置）は作者が表の列に `Set` して Save に入れる。
  - 今の `(名前, 整数の数)` の宣言と `int[]` の `TakeRequests` はそのまま（float の要求は bit を int で返し、同じ検査をする）。`Describe()` は float を含む要求にだけ `types`・`min`・`max` を足すので、今の宣言の JSON は同じ。
- **snapshot**（J17b、§4.1）：`Snapshot()` を Step の直後に呼ぶと、`Write` はその写しを読み、world に触らない。`Sync()` が写しを差し替える。`SnapshotBytes`、`Snapshots`。
- `EcsRenderBridge` に入口を足さず別の型にしたのは、今の型の constructor と表が EcsWorld の schema と `EcsComponent` に結び付いていて、足すと今の入口の中身が変わるため。

## 10. 未対応・限界

- 実行中に列を足す・外すことと、entity が別の表へ移ること（archetype の変更）。表は Build の時に決まる。
- 1 列を書く system は 1 つ。同じ列を順に書き重ねる system の鎖は無い（別の列を使う）。
- query（条件で行を選ぶ）、並べ替え、表をまたぐ参照の型（entity の列は int 2 本で持つ）。
- 1 表 1 種類の描画。同じ表の中の見た目の違いは、表を分けて作る（行ごとの値は instance 属性で渡せる）。
- Prepare は 1 thread（10 万の格子で約 1 ms）。
- world ごとに専用の worker thread を持つ。複数の world で thread を共有する仕組みは無い。
- ARM64 は未確認。
- SDK（J14b）：`eng/private/sdk-fast-soft.ps1` が 4 つの DLL（`Engine.Numerics.Deterministic`・`Engine.Simulation.Fast`・`Engine.Js.Ecs.Fast`・`Engine.Physics.SoftStep`）を `lib/js/<runtime>` に置き、template `js-ecs-fast` の `build/ecs-fast.props` だけが参照する。page へは `JsGameContext.ExposeEcs(FastRenderBridge)`（拡張、Engine.Js.Ecs.Fast）。game の code の数の規則の検査は opt-in（`EngineNumericRules=true`）。SDK の docs は `docs/ecs-fast.md`・`docs/softstep.md`。
