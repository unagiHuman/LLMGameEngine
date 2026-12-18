# SoftStep の数の土台と決定論の検査台 v1（S0）

2026-12-18。作業指示 `plans/physics-softstep-s0-s1-workorder.md`、調査 `plans/physics-solver-redesign-survey.md`（3 節・4 節）。

## 1. 数の形式（2026-12-18 ユーザー決定）

新しい剛体の solver（SoftStep、`src/Engine.Physics.SoftStep`）の数は **IEEE 754 binary32（float32）**。機種（x64／ARM64）、runtime（CoreCLR／NativeAOT）、JIT の段（tier0／tier1）、SIMD の有無をまたいで、同じ入力・同じ Save から同じ bit を出すことを契約にする（Box2D v3・Jolt・Rapier と同じ方式）。今の solver（`RigidDynamicsWorld`、Q32.32、`PHYDYN01`）とは別の契約 ID（`engine.physics.softstep/v1 s1 float32 2026-12-18`）を持ち、今の solver の bit・Save・probe には触れない。

## 2. 規則

| 規則 | 理由 | 守り方 |
|---|---|---|
| 融合積和（`FusedMultiplyAdd`、`Fma.*`、`MultiplyAdd*`）を使わない | 丸めが 1 回減り、機種で結果が変わる | build 時の検査。RyuJIT・ILC は `a*b+c` を勝手に融合しない（dotnet/runtime#10137）。x86-64-v3 の NativeAOT の機械語に `vfmadd` が無いことも確かめる（報告） |
| `Math`／`MathF` の超越関数（Sin、Cos、Tan、Atan2、Exp、Log、Pow など）を使わない | 実装が OS・CPU・版で違う | `SoftMath.Sin`／`Cos`／`SinCos` を自前（象限の簡約＋固定の多項式、Cody-Waite の 3 分割）。\|x\|≤4096 で約 1e-7、外は ±4096 に切り詰める |
| 平方根は `MathF.Sqrt` だけ（`SoftMath.Sqrt`）。`1/sqrt` は 2 回の正確な演算 | IEEE が正確な丸めを要求する | `SoftMath.cs` の中だけで呼ぶ |
| 見積もり命令（`*Estimate`、`ReciprocalSqrtEstimate`）を使わない | 精度が機種で違う | build 時の検査 |
| `Vector<T>` を使わない。SIMD は `Vector128` のみ。`Vector256`／`Vector512`／`Vector64`、`System.Runtime.Intrinsics.X86`／`Arm` の直呼び、`System.Numerics` の Vector2/3/4・Quaternion・Matrix は使わない | 幅が機種で変わる。`System.Numerics` の一部（Lerp 等）は .NET 9 から MultiplyAddEstimate を使う | build 時の検査。`Vector256` は S4 で NativeAOT の命令セットを決めてから |
| 演算の順序を固定 | 浮動小数は結合則が成り立たない | 式は左から右（C# の規定）、和は決まった順（例：`a.X*b.X + a.Y*b.Y + a.Z*b.Z`）。SIMD の経路は scalar と同じ演算を同じ順で書く。並列なし（S1 は 1 thread）。並列の合わせ方は S4 で決める |
| `double`・`decimal`・`Half` を使わない。float 型の static メソッド（`float.Sin` など）を呼ばない | 混在で丸めが変わる | build 時の検査 |
| -0 | 符号付きゼロは比較で等しいが bit は違う | 状態は bit のまま保存・hash する（Load 後も同じ bit で続く）。符号に敏感な演算は `SoftMath` で順序を固定：`Min(a,b)=a<b?a:b`、`Max(a,b)=a>b?a:b`（同値・NaN は b）、`Sign` は ±0 を +0、`CanonicalZero` で -0→+0 |
| NaN | 機種で伝わり方は同じだが、出たら矛盾 | tick の終わりに全 body を検査し、非有限なら `SOFT_INTERNAL_NONFINITE` でその tick を捨て、旧状態を保つ（6 節）。入口では作者の非有限値を `SOFT_INPUT_NOT_FINITE` で止める |
| float→int | .NET 9 以降は飽和だが明示する | `SoftMath.ToInt32Saturating`：NaN→0、範囲外は飽和、他は 0 方向へ切り捨て。`RoundToInt32` は 0 から遠い方へ丸めて同じ規則 |
| `Dictionary`／`HashSet`／`GetHashCode`、`Random`、`DateTime`、`TickCount`、`Parallel`／`Task`／`ThreadPool` を使わない | 列挙順・時刻・予定で結果が変わる | build 時の検査。id の照会は昇順の配列と二分探索 |
| 並べ替えは一意な鍵だけ | 鍵が等しいと sort の結果が実装に依存する | body id・pair 鍵（id の組）は一意。広域の順は（太らせた AABB の min x、id） |

これらは **`SoftMath` と値型（`SoftVector3`、`SoftQuaternion`、`SoftMatrix3`）に閉じ込める**。他の file は `Math`／`MathF` を直接呼ばない。将来 Q48.16 などへ移す時（調査の危険 1）は、この 2 file と演算子を置き換える。

### build 時の検査（`SOFT_NUMERIC_RULE`）

`src/Engine.Numerics.Deterministic/SoftNumericRules.targets`（J14b で `SoftMath.cs` と共に共有の project へ移した。SoftStep と ECS の速い道が読む）。CoreCompile の前に、project の全 source（生成物を含む、`Link` 付きを除く）から comment と文字列・文字の literal を取り除き、正規表現で禁止の API を探す。見つかれば `SOFT_NUMERIC_RULE: <規則>: '<一致した綴り>'` の error で build が止まる。`SoftMath.cs` だけは `MathF.Sqrt` を許す。検査そのものが働く事は、禁止の API を 1 行足した写しで build が止まる事で確かめる（報告）。

限界：正規表現の検査なので、別名（`using X = System.Math`）や reflection は見ない。綴りを変えた抜け道は review と、実際の bit 比較（3 節）で捕まえる。

## 3. 決定論の検査台（`src/Engine.Physics.SoftStep.Probe`）

| 使い方 | 中身 |
|---|---|
| `scene <名前> --ticks 600 --out <dir> --hash` | 場面を固定して回し、tick ごとの `Save()` の SHA-256（float は bit のまま）を `ticks.csv` の `hash` 列に書く。`summary.json` に最後の hash |
| 同じ `--resume-at 300` | 300 tick 目で Save→Load して続ける。Load 直後に Save が同じ byte か確かめる |
| `--scalar` または `ENGINE_SOFTSTEP_SIMD=0` | 積分を scalar の経路で回す（既定は Vector128）。経路は Save に入らない |
| `selftest --out <dir>` | 数の規則（sqrt の正確さ、sin/cos の精度、-0、NaN、float→int）、入口の診断 21 種、NaN の tick の拒否と旧状態の保持、Save→Load の byte と継続、SIMD と scalar、公開の最小例。最後に **数の指紋**（固定の入力に対する `SoftMath`・値型の結果の bit の SHA-256）を出す。runtime・機種の間で比べる |
| `isa --out <dir>` | `Vector128`／`Vector256` の hardware 対応、SSE4.1/4.2・AVX・AVX2・FMA・AVX-512 の有無、接触の行の小さな kernel を scalar／Vector128／Vector256 で測り bit を比べる（S4 の判断材料） |

比べ方：同じ場面の `ticks.csv` の `hash` 列が全 tick 一致すること。組み合わせは CoreCLR（既定の tier 切り替えあり）、CoreCLR scalar、NativeAOT（既定の portable x64）、NativeAOT（`IlcInstructionSet=x86-x64-v3`）、Save→Load 継続。手順は `artifacts/physics-soft/s0-s1/` の script（`determinism.ps1`）。

**ARM64**：機材がないので未確認。probe は x64 専用の経路を持たず（`Vector128` の汎用 API と scalar だけ）、`-r win-arm64`／`linux-arm64` で同じ command になる。ARM64 で同じ hash と数の指紋が出れば機種をまたぐ一致の確認になる。

## 4. NativeAOT の命令セット

製品の既定（portable x64）でも `Vector128` は SSE 系の命令に落ちる（報告に `Vector128.IsHardwareAccelerated` と機械語の確認）。`Vector256` は portable x64 では software の扱いになりうるので、S1 の solver では使わない。S4 で `IlcInstructionSet`（例 x86-x64-v3）を製品に決めるかを、`isa` の測定と合わせて判断する。

## 5. 変更の扱い

規則・検査・契約 ID を変えるのは、結果の bit が変わる変更をした時（契約 ID を上げる）と、規則を足す時。規則を緩める変更はユーザーの判断を要する。

## 6. 止めずに続ける事と、止める事

- 作者の入力の誤り：入口で `SOFT_*` の具体的な診断（world の spec 5 節）。
- solver の中の範囲外の値（速さ・角速度・位置・押し戻し）：切り詰め・持ち越しにして、回数と最大を `LastStatistics` に数える（保存しない）。
- 内部の矛盾（非有限の値）：その tick を捨てて `SOFT_INTERNAL_NONFINITE`。tick は二重の状態の入れ替えで全部か無か（Save の往復を使わない）。
