# 柔らかい肉をつかんで自由切断する最小サンプル

`codex/venison-butchery` の独立Windows CoreCLRサンプル。肉をつかむと体積が変形し、マウスで選んだ位置・向きの刃で切れ込みを入れ、横断すると分離する。分離した片も柔らかく、再びつかみ、再切断できる。

このcheckoutで起動する。

```powershell
pwsh -File eng/soft-meat.ps1
```

| 操作 | 動作 |
| --- | --- |
| 左ドラッグ | 肉の表面をつかんで引く |
| 右ドラッグ | 深い刃で連続切断。肉の外から内側を横切ってもよい |
| Shift＋右ドラッグ | 浅い切れ込み |
| 中ドラッグ | 視点を回す。次の切断面の向きも変わる |
| R / C / Esc | リセット / 診断画像を保存 / 終了 |

赤い肉塊と明るい断面を、既存の公開Vulkan描画APIへ渡す。皮・骨・調理は次の工程。操作、計算、切断予算と近似の詳細は[契約](../../spec/soft-meat-sample-v1.md)、このPCの実測値と実録画は[進捗](../../plans/soft-meat-sample-progress.md)を参照する。

```powershell
# CPU機能確認
pwsh -File eng/soft-meat.ps1 -Checks

# PNG録画・内部Profilerなしの固定負荷。毎描画frameで120Hzを2step。
pwsh -File eng/soft-meat.ps1 -Benchmark -Paced -Frames 1800 -Warmup 600

# 実画面の録画。録画の時間はFPS評価へ使わない。
pwsh -File eng/soft-meat.ps1 -Benchmark -Paced -Record -Frames 600 -Warmup 0
```

出力は `artifacts/soft-meat/run-*`。`report.json`、`frames.jsonl`、`cuts.json`を残し、終了時にproducer／consumer両側のGPU資源を回収する。`-OutputDirectory`で新しい保存先を指定できる。`-ShadersDirectory`は既存の固定forward SPIR-V一式を指定する。省略時は祖先checkoutの工具・Shader cacheを使い、工具を自動downloadしない。

通常の操作は60Hz描画・120Hz物理。benchmarkも `-Paced` で60Hz描画を選び、省略時は無待機の負荷試験になる。比較用に `-StrokeEnd`（右ボタン解放時に一括切断）を選べる。上限に達したらRでリセットする。今回の実測は有限の肉塊・切断操作ループであり、無制限の細分化を対象にしていない。
