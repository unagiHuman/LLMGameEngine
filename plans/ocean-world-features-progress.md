# 物体で波が弱まる場と、水面を水平線までつなぐ輪（2026-11-06）

ユーザー指示「物体で波が弱まるエンジン機能」「水面の端を水平線までつなぐエンジン機能」をこのセッションで実行。きっかけは tidal-cove の試遊で、波が岩を素通りし、水面の端（x=±32）がまっすぐな線に見えたこと（ゲーム側は岩の移動と岬で対処済み、ゲームの `78fbc61`）。branch `codex/ocean-world-features`（`engine` の `1c46c06` から）。

## 実装

| 機能 | 公開 API | 仕様 |
|---|---|---|
| 物体で波が弱まる場 | `WorldObstacleField`、`WorldObstacleFieldAuthoring`、`WorldObstacleFootprint`、`WorldObstacleShelter`、`WorldObstacleFieldDomain` | [world-obstacle-field-v1](../spec/world-obstacle-field-v1.md) |
| 水面を水平線までつなぐ輪 | `OceanFarFieldDefinition`、`OceanFarFieldAuthoring`、`OceanFarFieldComposition` | [ocean-far-field-v1](../spec/ocean-far-field-v1.md) |

Catalog：前者を `resource.field`、後者を `pipeline.numeric-buffer` に登録（`render-authoring-v93` のまま）。

## 確認（Windows CoreCLR、GPU2）

| 確認 | 結果 |
|---|---|
| `eng/verify-world-obstacle-field.ps1 -Gpu` | CPU 32 件、GPU 5 件。GPU と CPU 参照の相対誤差の最大 4.2e-7。資源は全回収 |
| `eng/verify-ocean-far-field.ps1` | 定義・メッシュ・拒否と、GPU で輪 0 の全成分ビット一致、外側の輪の相対誤差 1.7e-7、単位法線、資源の全回収 |
| `authoring-catalog-api` | 77 件成功。全体 32,734 byte（上限 32,768）、`pipeline.numeric-buffer` 8,187 byte（上限 8,192） |
| `eng/engine.ps1 sdk build` | 成功。API 索引に新しい型が載る |

## 既知の問題と未確認

- Catalog の余裕が全体で 34 byte、`pipeline.numeric-buffer` で 5 byte しかない。次に海の API を足すときは項目の分割が要る。
- 実ゲーム（tidal-cove）での見え方と速度は未確認。SDK 公開後にゲームへ組み込んで確認する。
- NativeAOT、WebGPU、Vertex stage での読み出しは未確認・対象外。物体の場は不変（動く物体は作り直し）、足元は楕円だけ。輪は見た目の続きで、計算範囲は広げない。
- 新しい worktree では `sdk setup` と `webgpu setup` の後も、SDK の書き出しが `microsoft.dotnet.ilcompiler.llvm` 系 3 パッケージを worktree の NuGet キャッシュに要求した。ユーザーの NuGet キャッシュから写して通した（中身は書き出しスクリプトが固定の SHA で照合）。
