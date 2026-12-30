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

ソースを使わない一連の試験（`verify-core.sh --ios-parts`、SDK `20261230-215437-ae04316`、M3）：**全段階合格**。Mac 版の既存の試験も同じ回で合格。

- `ios-arm64` の ZIP は 28,438,449 B。Mac 製品用の ZIP（93.9 MB）は要らない。
- 部品の取り違え・破損・片方だけの削除と修復、2 場面、材質の欠落、場面の未到達、証明書のない環境での停止、アプリの組み立てとリンク（ad hoc 署名）を含む。
- 同じ SDK を別の場所に導入し、`engine release -Target ios-arm64` で、2 場面のゲームと `ocean` を使うゲームを開発用の署名まで作った。

まだ確かめていないこと

- iPhone の実機（導入、起動、絵、指、音、復帰、保存）。`-Run` は端末につながずに書いた部分がある。
- 無料の Apple Account、Xcode 26.3 以外、別の Mac。
- 許諾の読み方は[仕様 §2](../spec/engine-ios-module-v1.md)の判断で、専門家の確認は受けていない。
