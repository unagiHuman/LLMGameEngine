# WebGPU read-only arena と Compute IR 対応

2026-10-11。[共通資源配置 v1](webgpu-resource-layout-v1.md) の次の工程。個別 Scene の分岐を追加せず、作者の論理 Plan と Windows wrapper を維持する。今回の通常確認は Linux の対象 build／Slang／公開 CLI と executor の状態・所有検証であり、画面を使わない。

## 上限を超える read-only sample の自動配置

同一 Kind／ResourceId の重複排除後に `3 + unique Storage sample + Motion table > 8` となる Shader／Compute Pass へ `webgpu-resource-layout-v2` を適用する。それ以外は v1 と同じ配置・費用を維持する。caller が明示した binding 数の下限と WebGPU の上限 8 は変更しない。

v2 は sampled read-only Storage Buffer を scalar float arena の一つの binding にまとめる。color／numeric／normal／roughness の論理 sample はそれぞれの幅・高さ・channel・filter・address・semantic を保つ。R32／RG32 の既存 packed read は scalar index、RGBA の vector read は四つの scalar read へ wrapper suffix 内で変換する。作者生成関数の prefix／Source map は変えない。fixed input／output／aux、Pair の第二出力、Motion table、texture は統合しない。

manifest の `resourceLayout.readOnlyArena` は `binding` と IR 順の unique ResourceId 列を持つ。Browser は exact Plan からこの配置を再導出する。旧 v1／Storage Uniform ABI は従来経路で読む。v2 の layout 除去、v1 への偽装、arena の resource 順・binding の不一致は allocation 前に拒否する。

各論理 sample の metadata lane 6／7 は arena 内の base float index の low16／high16 を、それぞれ exact f32 整数として保持する。大きい offset を一つの f32 整数で格納しない。slice 開始は 16 byte に丸め、copy は元の論理 byte 数だけを使う。offset／bytes は manifest を信用せず、所有 resource の解決済み extent／format から決める。

Owner が eligible Pass の最大 arena byte 数の scratch を一つ所有し、device の `maxBufferSize`／`maxStorageBufferBindingSize` と既存 256 MiB transaction budget へ allocation 前に計上する。logical Storage budget は従来どおり別に判定する。arena は logical resources、History、front／back swap に入れない。

実行する Pass ごとに、同じ GPUCommandEncoder へ `current(ResourceId) → arena slice` の copy を記録してから dispatch する。frame 冒頭で一括 copy しない。未変更の Retained producer は accepted front、同 frame で更新した producer は candidate back、History は既存の front／reset seed 選択から読む。`WhenInputsChange` が skip した Pass は copy も skip する。Pair の出力と成功時の世代採用は従来どおり独立した logical Buffer を使う。失敗候補で scratch が変わっても旧 front／signature／generation は保持し、次回実行で再 copy する。

binding 削減の代わりに scratch memory と GPU 内 copy が増える。通常 draw の画像 readback や CPU への Buffer 転送は追加しない。GPU 時間・driver 使用量・性能上の損益は今回未測定。大きい資源が arena/device/owned budget に収まらない場合は明示拒否する。write arena、論理出力の物理 alias、自動 Pass 分割は未実装。

## Fold／outlined Compute

WebGPU build-host は共通 IR の `FoldRange`、outlined Compute validation、選択した outlined Native 関数を既存 Slang generator／CLI から WGSL へ Cook する。bounded Fold の count 1..2048、nesting／scope、pure Native、型・所有・資源・node 予算の既存制約を維持する。別 backend を直接 Shader generator に指定してこれらの IR を通す経路は追加しない。

公開最小例 `WebGpuShaderIrRecipe` は四回の Fold と Uniform、outlined validation／Native を一つの数値 Compute に宣言する。Cook は生成された loop／有限 guard／NaN sentinel、Source map、Uniform／8×8 dispatch ABI と warm cache を確認する。不正な Native 式の actual Slang compiler failure は新 candidate へ記録し、受理済み manifest／再利用可能な Shader を保持する。

今回の確認は source／WGSL／reflection と失敗保持まで。Fold の実 GPU 数値、Native の全式、実機での finite guard、海全体の Shader Cook 完了を認証しない。

## 通常確認の入口

```bash
pwsh -File eng/verify-webgpu-authoring.ps1 -Recipe motion-history -OutputDirectory artifacts/my-arena-ir-check
node eng/verify-webgpu-resources.mjs --site artifacts/my-arena-ir-check/site --output artifacts/my-arena-ir-check/node-report.json
```

小さい `resource-arena` fixture は八つの異なる mixed-format LUT、Retained Pair、二段の arena consumer を公開 C# から作る。`resource-arena-color` は Scene color と同 frame の七つの色 producer を読む。成功、reuse skip、同 frame copy 順、Pair、失敗保持／再試行、予算、不正 ABI の allocation 前拒否、回収へ確認を絞る。
