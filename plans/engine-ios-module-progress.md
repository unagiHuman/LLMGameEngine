# iPhone 用モジュール（ios-arm64）の進捗

[仕様](../spec/engine-ios-module-v1.md) ｜ [使い方](../eng/mac/core/README.md) ｜ [作る側の手順](../eng/ios/module/README.md) ｜ ブランチ `claude/engine-ios-module`（基点 `aeb2a35d`）

## 2026-12-31

作った物

- `eng/ios/module/`：共通のアプリ、部品を作るスクリプト、利用者側の `ios.ps1`。
- Mac 版 SDK：`engine release -Target ios-arm64 [-Run] [-Device] [-Team] [-CheckOnly]`、対象ごとの部品の追加・修復・削除、`verify-core.sh --ios-parts`、試験 `test-ios.ps1`。
- `bundle.mjs` は SDK の中の Node でも動く。これまでの `node` での使い方は同じ。

手元の試し（M3、Mac 版 SDK `20261230-124824-3d26ef4` と組み合わせ、空白と日本語を含む場所）

| 確認 | 結果 |
|---|---|
| 途中で材質が増えるゲーム、2 場面 | 検査・リンク・署名まで 57 秒。欠落 0。アプリ 29 MB |
| 2 回目の長い再生でだけ出る材質 | `JS_SHADER_MISSING` で署名前に停止 |
| 目印が出ない場面 / 目印の書き忘れ | `IOS_SCENE_NOT_REACHED` / `IOS_SCENES` で停止 |
| 束ねた結果 | Node 24 で作った物と全バイト一致 |

