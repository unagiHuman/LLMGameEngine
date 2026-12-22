# iOS 対応の進捗

作業の一覧は[タスクリスト](engine-ios-port-tasks.md)。ここには結果だけを書く。

## 段 1：Mac で C# の経路を通す（2026-12-22）

branch `mac-port`（03ac04b0 から）。Apple M3、macOS 15.6、.NET 10.0.14、MoltenVK（Homebrew）。
ユーザーの指示で段 1 を開始。D1 は「C# のゲームを先にする」に決定。

### 変えたこと

- **表示方式の既定**：方式を指定しない描画器は `ForwardRenderer.DefaultWindowPresentPath` を使う。Mac は `RendererDevice`、Windows は従来の `SeparateDevice`。明示した方式は置き換えない。Mac で `SeparateDevice` は `GPU_PRESENT_PATH_UNSUPPORTED`、`DxgiFlip` は `GPU_PRESENT_DXGI_UNSUPPORTED` で止まる（実行で確認）。
- **`Samples.SceneWindow`（SDK の scene-window 雛形と同じソース）**：user32 の呼び出しを Windows だけにし、Mac の自己検査は自プロセスの AppKit の待ち行列へ NSEvent を送る。検査項目と合格値は変えていない。
  - 検査中は窓が本物のマウスを無視する。最初の版では、操作中のマウスの移動が混ざって失敗した。
  - AppKit の待ち行列は送ったイベント 4500 件のうち 4490 件しか渡さなかった。そのため Mac では入力あふれの検査を 2 コマ続けて送る。
- **NativeAOT の lock**：`eng/mac/publish-native.sh <csproj> <出力先>` が、専用の `packages.osx-arm64-native.lock.json` を使って発行する。
  - 通常の lock とは中身が違い、共用できない。`Directory.Build.targets` で分ける案は、Windows の開発用 bundle 検査が lock の条件を固定で照合するため採らなかった。
  - 新しいプロジェクトは `--update-lock` で作る。lock が無い時は `NATIVE_LOCK_MISSING`、内容が違う時は `NU1403` で止まる。
  - `SceneWindow` が参照するプロジェクトの lock を追加した。iOS も RID 名の lock で同じ形にできる見込み（未確認。今は `ios-arm64` を拒否する）。

### 確認

| 項目 | 結果 |
| --- | --- |
| `SceneWindow --self-test`（28 回表示、入力、窓の寸法変更、フォーカス、資源回収） | 最終版で CoreCLR 12 回、NativeAOT 12 回とも成功。資源は作成 131＋10、解放 131＋10 |
| CoreCLR と NativeAOT の画像 | 5 枚とも完全一致（各 5 回と、同じ入力記録の再生 1 回）。保存データ、入力記録、scene graph も一致 |
| 計算：Windows の記録 `artifacts/webgpu-win/stage1/calc-probe/trace-win.json` との比較 | ARM64 の CoreCLR と NativeAOT の両方で全刻み一致（群れ 1 万体 64/64、SoftStep の箱 128/128） |
| `ForwardProbe --gpu`（窓なし） | 85 件合格。画像ファイルは変更前と全て同じ |
| JS のゲーム（Mac の確認用） | 自己検査 120 コマ、誤り 0 |

代表画像と `window.json` は `artifacts/mac/scene-window/`（git の対象外）。

### 分かったこと・残り

- **Windows では未確認**。既定の方式は変えていないが、この Mac ではビルドの再確認も自己検査もできない。`engine` へ入れる前に Windows で `SceneWindow --self-test` を実行する。
- 隠れた窓への表示は、約 1 秒待つことがある（600 コマのうち 17 回、最大 1,017 ms。例外なし）。描画先の画像を待つ時間切れと見ているが、原因は確かめていない。iOS で背面に回る時に関係するため、段 3 で描画を止める処理と合わせて見る。
- 途中の版で 1 回だけ、CoreCLR の自己検査が 20 秒で終わらず打ち切った。原因は不明。その後の最終版 24 回では起きていない。
- Windows の `SceneWindow` の記録はリポジトリに無く、Windows との画像比較はしていない。
- 比べた計算は上の 2 場面だけ。物理の全機能の一致を示すものではない。
