# WebGPU 共通資源配置・入力変更時更新 v1

2026-10-11。完全な `RenderAuthoringPlan` を `render-authoring-webgpu-v1` で公開する共通経路の追加契約。作者は従来の論理資源・sample・更新条件を宣言し、海などの個別 Scene 名による分岐を使わない。

## 論理 sample と物理 binding

`WebGpuRenderResourceLayout.Create(pass)` は compiler／GPU を呼ばず、Shader IR の resource 順で決定的に配置する。同じ Kind／ResourceId の read-only sample は一つの binding を共有し、異なる Kind または ResourceId は共有しない。各論理 sample の filter／address／semantic と 16 float の metadata は独立して残す。Motion table は unique sample の後へ移す。

| binding | 内容 |
|---|---|
| 0 | Scene 入力 texture |
| 1／2 | input／output Storage Buffer |
| 3 | 作者 Uniform、各 sample metadata、必要 View を格納する Uniform Buffer |
| 4 | aux read-only Storage Buffer。ComputePair は第二出力に置換 |
| 5 以降 | unique sample。texture と Storage Buffer を同じ順序で配置 |
| unique sample の直後 | 必要な場合の Motion table read-only Storage Buffer |
| 31 | 既存の 64 byte dispatch Uniform |

binding 3 は scalar float 列を `float4 blocks[]` で格納し、最小 16 byte、末尾を 16 byte に丸める。作者 Uniform の順序／値／offset と論理 sample の offset は変えない。要求 byte 数は core 上限 65,536 と実 device の `maxUniformBufferBindingSize` を allocation 前に検査する。

事前 Storage Buffer 数は `max(caller, 3 + unique storage samples + motion table)`。texture は Storage Buffer 数へ加算しない。上限 8 を維持し、Cook reflection の active binding と runtime の型／byte 数を別に照合する。例えば同じ色資源の 6 aliases と Motion の代表 Plan は、従来の論理宣言 11 本から物理 Storage Buffer 5 本になる。

manifest の各 Shader／Compute Pass に `resourceLayout`（`abi`、`uniformByteSize`、`storageBufferBindings`、`sampleBindingCount`）を保存し、samples／Motion に実 binding を保存する。ABI は `webgpu-resource-layout-v1`。Cook cache の binding ABI には配置の canonical hash を含める。lowering は作者生成関数の後の wrapper だけに適用し、作者 Source map と共通 Plan JSON の schema を維持する。Windows wrapper と従来の program 単位 Cook overload は従来 ABI を維持する。

Browser は exact Plan から配置を再導出し、manifest・reflection・Uniform offsets・binding の型／重複を allocation 前に検査する。新 ABI を示す artifact から `resourceLayout` を削除した入力は拒否する。実際の旧 ABI の公開物は binding 3 の Storage Buffer 経路で受け入れる。

異なる ResourceId の read-only arena packing は [v2 の追加工程](webgpu-arena-and-shader-ir-v2.md) で実装した。書込み先の統合と一般 image の配置は未実装。既存 `packed-buffer-v1` の R32／RG32 チャネル密度とは別の機能である。

## Retained Compute の WhenInputsChange

通常の Compute／ComputePair に `WhenInputsChange` を指定できる。全出力は Retained。sample は先に宣言した Retained／WhenInputsChange Compute の Storage Buffer だけを読む。EveryFrame、FrameTransient、History、raster 出力への依存と入出力の自己参照は拒否する。Pair は既存の異なる二出力、同 extent／format／lifetime、唯一の writer の契約を維持する。Geometry 前段 closure は EveryFrame を維持する。

再実行 signature は f32 化した Uniform の bit 列、必要な View の float 列、output extent、前段 producer の世代から作る。TypedArray も scalar 列として比較し、同じ f32 値への変更は再利用、signed zero の変更は再実行する。初回、入力変更、明示 reset は実行し、同じ入力は dispatch を省く。変更した producer の候補世代を同じ frame の consumer へ伝え、依存する Pass だけを更新する。Clock を Uniform に指定した場合はその値も通常の入力として比較する。

未変更の出力は accepted front を保持し、後段はそれを読む。実行した出力は candidate back を読み、既存の guard／GPU error scope／History transaction の成功後に front と signature／generation／統計を採用する。Pair は両出力をまとめて採用する。失敗時は受理済み値と signature／generation を保持し、次 frame で再試行する。再利用される Buffer も owner が所有し、交換／resize／dispose 時に回収する。

`resetComputeReuse(id?)` は指定 Pass または全対象を invalidate し、次の draw で依存更新する。未知 id と busy 中の操作は拒否する。`inspectComputeReuse()` は `passId`／`valid`／`generation`／`executions`／`reuses`／`reason` の所有 copy を返す。GPU の全数値を読み戻さず、再実行・再利用の理由を確認できる。

## 実装確認

```bash
pwsh -File eng/verify-webgpu-authoring.ps1 -Recipe motion-history -OutputDirectory artifacts/my-resource-check
node eng/verify-webgpu-resources.mjs --site artifacts/my-resource-check/site --output artifacts/my-resource-check/node-report.json
```

build-host は公開 C# Plan、Source／保存 roundtrip、物理予算、Slang WGSL reflection、warm cache を確認する。site に小さい aliases／packed Pair／retained LUT chain／Camera 依存の fixture を残す。Node は実 Browser executor と fake device で bind group／Uniform upload／再利用／依存更新／失敗保持／再試行／回収を確認する。`--legacy <旧 authoring.manifest.json>` を追加すると実旧 ABI の互換入口も確認する。

今回の実装工程は画面を使わない。Node の device／receipt stub は実 GPU の数値、描画品質、性能の証明ではない。Linux の結果は [汎用ビルド計画](../plans/webgpu-generic-build-plan.md) に記録し、実 GPU／Windows 実機／一般 Gameplay WASM の確認を分ける。
