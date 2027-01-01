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

iPhone 16 Pro Max（A18 Pro）

- `engine release -Target ios-arm64 -Run` と同じ処理で、検査・署名・導入・起動・応答の確認まで 67 秒。`PLAYER_OK frames=120 draws=266 errors=0 size=1912x880 aot=True`。確認の後、ゲームは開いたまま残る。
- 最初の 1 回は、アプリは動いたのに `IOS_NO_ANSWER` になった。アプリの文字は `devicectl` の標準エラーに出るのに、標準出力だけを読んでいたため。両方を読むように直した。失敗した回も、Mac で合格した製品は残り、`device` は `not checked` のままだった。
- `engine`（`1082e562`、Android 対応を含む）を取り込んだ SDK `20261230-234407-b73a1ea` で、一連の試験の 71 段階が合格。その ZIP を別の場所に導入し、`engine new` → `engine add ios-arm64` → `engine release -Target ios-arm64 -Run` で iPhone に入れて同じ応答を得た（76 秒）。

Windows（別のセッションによる確認、`96e03ac8`）

- `check.cjs` と Mac 用の依存表、`verify-js-packages.mjs` 11 件、`verify-js-network-apple.mjs` が合格。`bundle.mjs` の出力は変更前と全バイト一致。統合後の `f66b957f` から Windows の公開 SDK も作れた。
- 指摘を受けて、製品のフォルダーが入れ替わることと、npm が使えないことを README に足した。npm を import するゲームは `JS_BUNDLE_RESOLVE` で署名の前に止まる。

配布の下書き（`f66b957f`、SDK `20261231-001505-f66b957`）

- GitHub に非公開の下書き `sdk-20261231-001505-f66b957-macos-arm64` を作った。本体 63.5 MB、追加機能 0.7 MB、Mac 製品 93.9 MB、iPhone 28.4 MB。
- 下書きから落とし直し、`com.apple.quarantine` を付け、空の HOME に導入。Mac 用の .app の作成と自己検査、iPhone 用の `-CheckOnly` まで合格。.NET と PowerShell は手元の取得済みの物を使った。
- 配る ZIP は、名前の入らない場所（`/Users/Shared/…`）を `--out` にして作る。ホームの下で作ると、エンジンの DLL 33 個の PDB の場所に利用者名が残る。2027-01-01 にビルドの側で直した（下）。

まだ確かめていないこと

- iPhone での絵の見え方、指、音、復帰、保存。2 分を超える動作、速さ、発熱。
- 画面のロック中と、開発元を信頼していない時の案内（`-Run`）。
- 無料の Apple Account、Xcode 26.3 以外、別の Mac。
- 許諾の読み方は[仕様 §2](../spec/engine-ios-module-v1.md)の判断で、専門家の確認は受けていない。

## 2027-01-01　作った Mac の場所を残さない

- 公開中の `sdk-20270101-023335-18dbcf8-macos-arm64`（`18dbcf80`）も、ホームの下で作られていて、エンジンの DLL 33 個（ZIP の中の重複を含む）に利用者名が残っている。メールアドレスは無い。同じ日に差し替えた（下）。
- 直し：Mac 用のライブラリのビルドに PathMap を付け、場所を `/_/…` にした。日本語・空白・`,`・`=` を含む場所でも確認。梱包の前に、ホーム・出力先・作業場の場所が中身に残っていれば `SDK_MAKER_PATH` で止める。前の作りの中身では 18 個を見つけて止まった。
- `engine` の `20d684c3` は、JS の部品を足した時に Mac 用の照合表（`imports.json`）が更新されておらず、Mac 用 SDK の梱包が `SDK_IMPORTS` で止まる状態だった。`node eng/modules/check.cjs --mac-lock` で合わせた。
- `20d684c3` を取り込んだ SDK `20270101-085650-94cf527` を、わざとホームの下で作り、一連の試験の 71 段階が合格。出来た ZIP 4 つを入れ子まで開き、2,144 ファイルに利用者名なし。
- 新しい `engine/simulation` の `createPhysicsSimulation` を使うゲームを、導入した SDK から iPhone 用に作った。Node での収集と再生、JavaScriptCore での表示（20 世代以上の更新を絵で確認）、署名まで合格。iPhone の実機では未確認。
- `57e51803` から作った `sdk-20270101-101128-57e5180-macos-arm64` を公開した。試験 71 段階、ZIP の中の 2,144 ファイルに利用者名なし、下書きから落とした物だけでの導入・Mac 用アプリ・iPhone 用の `-CheckOnly` が合格。公開後、サインインなしで落とした 4 つの ZIP も一致。`18dbcf8` の版は非公開の下書きに戻した（消していない）。
