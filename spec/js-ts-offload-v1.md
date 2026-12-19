# TypeScript の重い method を C# の Fast ECS で動かす（J18・v1）

作業指示：[plans/js-ts-offload-j18-workorder.md](../plans/js-ts-offload-j18-workorder.md)。設計：[plans/js-ts-offload-j18-design.md](../plans/js-ts-offload-j18-design.md)。
使い方と変換できる範囲：[tools/offload/README.md](../tools/offload/README.md)。

## 形

- 変換は開発 command（`dev-game offload add`）で一度だけ。生成した C#（`offload/<Class>_<method>.g.cs`、手で直さない）と
  `offload/offload.json`（method・元の hash・一致確認の結果）を game に置く。build は変換しない。
- C# はゲームの assembly の module initializer で `OffloadRuntime.Register` に載り、`JsGame` の page 拡張（`IJsPageExtension`）
  として毎回の page 読み込み（dev の再読み込みも）で働く。
- page の module には手を入れない。`game.js` の load hook（`__pageModuleAppend`）が、変換した class のある module の末尾に一行
  を足し、その module 自身の束縛（class、module の配列）を渡して、`Class.prototype.method` を C# の呼び出しに差し替える。
  module の本体はそのまま評価される。
- 数値・配列は page の typed array のまま（V8 の backing store は動かない）を C# が pointer で読み書きする。複写しない。
- 並列にできる loop ごとに、行数＝反復数の table と、loop 本体を system にした `FastWorld` を一つ持つ。chunk の大きさは固定
  （256 行）なので、thread 数で結果が変わらない。全 world が一つの `FastJobPool`（`--offload-threads N`、既定は論理 CPU 数）を共有する。

## 設計の前提からの変更（理由）

- **ECS の column を JS へ渡す方式はやめ、JS の typed array を C# が直接使う。** index.ts が constructor 直後に `big.inst` を
  GPU の instance buffer に渡すので、後から field を ECS の column の view に替えると TS を変えずにその結び付きが切れる。また
  `FastWorld` の column は int[] の二重 buffer で毎 tick 入れ替わり、固定の JS view で追えない。table は反復の番号だけを持つ。
- **FastWorld を外の thread pool で作れるようにした**（`FastWorldBuilder.Build(FastJobPool)`）。loop ごとに world を作るので、
  world ごとに worker thread を持つと thread が増えすぎるため。

## 数値の規則

JS の規則に合わせる（double、Float32Array への store で float32 に丸め、`Math.imul`・bit 演算・`%`・`Math.floor` は JS と同じ）。
ECS の float32 の機械間決定性の規則は適用しない。sin・exp・pow は .NET のもので、V8 と最後の bit が違いうる。同じ機械では
thread 数 1／6／12 で同じ結果。一致は呼び出しごとに同じ状態から JS と C# を両方動かして比べる（許容：絶対 1e-6 と相対 1e-6 の大きい方）。

## 古くなった変換

page 読み込みのたびに、変換に使った `src/*.js`（tsc の出力）の hash を `offload.json` と、build に入った C# の hash と比べる。
違えば `JS_OFFLOAD_STALE <file>:<Class>.<method>` を出してその method は JavaScript のまま動く。dev の session では保存して読み直す
たびに同じ確かめをし、`dev-game iterate`・`status` もこの行を出す（page 拡張の `Notices`）。`offload check` は TS 側の
宣言の hash も比べ、変わったのが変換した宣言か、同じ file の別の所かを示す。
