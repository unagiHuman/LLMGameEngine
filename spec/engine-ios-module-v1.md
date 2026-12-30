# iPhone 用モジュール v1　Apple Silicon Mac から js-three を自分の iPhone へ

2026-12-31 ｜ 基点 `engine` の `aeb2a35d` ｜ [使い方](../eng/mac/core/README.md)の「iPhone app」 ｜ [作る側の手順](../eng/ios/module/README.md) ｜ [進捗](../plans/engine-ios-module-progress.md)

最初の設計（`dbe3c83f`）は、利用者の Mac に iOS 用の .NET（約 2.7 GB）を入れて NativeAOT で作る形だった。試すと、その部分は配る側で済ませられたので、この版に置き換えた。

## 1　決めたこと

- Mac 版 SDK に同じ版の `ios-arm64-<id>.zip` を足す。Mac 製品用の ZIP は不要。`engine dev` と既存のゲームの宣言・lock は変えない。
- 入口は `engine release -Target ios-arm64`。`-CheckOnly` は署名なしの検査まで。iPhone を変えるのは `-Run` を付けた時だけ。
- 利用者に要る物は、Mac 版 SDK、Xcode（iOS 26.2 SDK 以上）、開発用の署名、iOS 16 以上の iPhone。iOS 用の .NET、Node.js、エンジンのソースは要らない。
- App Store、TestFlight、他人への配布、C# のゲーム（`eng/ios/sdk`）、証明書やプロファイルの作成・更新は対象外。

## 2　なぜ「つなぐ前の部品」を配るか

全ゲームのアプリ本体は同じで、違うのは `js-game/` のデータだけ。だから本体は配る側で機械語にしておける。

ただし完成したアプリは配らない。Xcode の許諾（EA1990）§2.2 A は、macOS 以外の Apple SDK で作ったアプリの配布に別の契約を求め、§2.7 は SDK の再配布を禁じる。そこで Apple の物を含まない部品（NativeAOT が出したオブジェクト、MIT の .NET の静的ライブラリ、MoltenVK）を配り、Apple の SDK とのリンクと署名は**利用者自身の Xcode**で行う。静的ライブラリで配る他のエンジンやライブラリと同じ分け方。これは許諾文を読んだ上での判断で、法律家の確認は受けていない。

| 部品 | 中身 |
|---|---|
| `player/` | アプリ本体のオブジェクト 4 個、.NET の静的ライブラリ 13 個、公開する名前の一覧、`runtimeconfig.bin` |
| `MoltenVK.framework` | 1.4.2 の端末用 |
| `tool/` | 場面を動かしてシェーダーを集め、iPhone と同じ実行部で再生する Mac 用の道具 |
| その他 | `bundle.mjs`（SDK に入っている Node で動く）、JSC 用 `web.js`、`Info.plist`、申告、許諾文、`ios.ps1` |

Node、shaderc、Mac 用 MoltenVK、three.js、固定シェーダーは Mac 版 SDK の物を使う。固定シェーダーは iPhone 用と全ファイルが一致した。

## 3　作る順番

1. `ios.json` を検査し、Xcode、署名、`-Run` なら iPhone を先に確かめる。人にしか直せない物を長い処理の前に出すため。
2. `src/` を Mac 製品と同じ規則で選び、秘密と作業機の場所を探す。スクリプトを 1 ファイルに束ねる。
3. 場面ごとに動かしてシェーダーを集める（`--collect-scenes`）。
4. 集めた分だけで、場面ごとに同じか長い時間を再生する。足りなければ `JS_SHADER_MISSING`、目印が出なければ `IOS_SCENE_NOT_REACHED`。
5. iPhone と同じ実行部（JavaScriptCore）を Mac で動かし、絵と、先に作るパイプラインの一覧を残す。
6. アプリを組み立ててリンクし、読み込むライブラリと作業機の場所の混入を検査し、内側から署名する。
7. `deliverables/ios-arm64/` の前の製品と交換する。途中で失敗したら前の製品が残る。人が変えた製品や別のゲームの製品は上書きしない。
8. `-Run` なら導入・起動し、120 コマ描いた応答を待つ。応答は毎回違う番号で照合する。結果は `delivery.json` の `device` に書く。

`-Run` が失敗しても、Mac で合格した製品は残り、`device` は `not checked` のまま。iPhone の中を元に戻すことは約束しない。

## 4　場面の表

`start`（query なし）は必ず検査する。ほかの場面は `ready` が必須。ページがその場面を映した時に `console.log` で出す文を書く。検査できるのは名前を書いた場面だけで、隠し面、通信や時刻で変わる物、書き忘れは見つけられない。

## 5　署名と個人情報

- すでに Mac にある開発用プロファイルのうち、bundle ID、期限、登録端末、鍵が合う物を選ぶ。専用の物を優先し、次に期限の長い物。複数のチームが当てはまれば `-Team` を求める。
- パスワード、API キー、証明書のファイルは受け取らない。Xcode に作成や更新をさせる指定も使わない。
- 証明書の番号、チーム、端末の番号は `delivery.json`・`summary.txt` に書かない。作業用の写しは本人だけが読める場所に置き、終わったら消す。
- 完成した `.app` には証明書とプロファイルが入る。本人だけで持つ。
- 無料の Apple Account は、Apple の資料では 7 日で切れる。この手順で通るかは**未確認**。

## 6　Mac 版 SDK の側

`components/` は対象ごとのフォルダーに分けた。追加・修復・削除・再導入は、ほかの対象に触れない。知らない物があれば版の削除を止める。1 部品の上限（256 MB）はそのままで、版全体の照合だけ 768 MB にした。iPhone 用の部品は、SDK と同じコミットで、変更のない作業場から作った物しか入れられない。

## 7　未対応と未確認

- 物理（`engine/physics`、`cannon-es`）は別の DLL が要るため止める。compute、offload、ECS は Mac 版と同じく対象外。
- npm の依存は Mac 製品と同じく対象外。
- Xcode 26.3 以外、iPhone の実機での各追加機能（基本のゲームの起動と描画は確認済み）、無料アカウント、別の Mac。
