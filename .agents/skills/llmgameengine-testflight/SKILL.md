---
name: llmgameengine-testflight
description: "iPhone 用のゲームをビルドして TestFlight へ送る。「TestFlight でビルドして」「TestFlight に上げて」「テスターに配って」「iPhone に配布して」と頼まれた時に使う。C# のゲームと three.js のゲームの両方が対象。Mac が必要。"
---

# TestFlight でビルドする

手順と初回の準備の全文は [TestFlight への配布](../../../plans/engine-ios-testflight.md)。

## 頼まれた時の流れ

1. **対象を決める**：`game`（Lantern Trail）、`js`（きつねの森）、または iOS 用のゲームの `.csproj`。会話から決まらなければ聞く。
2. **ゲームの中身を作り直す**：`game` と `js` は、作成済みの素材をアプリに入れるだけなので、ゲームや描画を変えた後は先に素材を作り直す（`eng/ios/build-game-package.sh`、`eng/ios/build-js-game-package.sh`）。どちらも新しい出力先が要る。
3. **送らずに確かめる**：

   ```bash
   eng/ios/testflight.sh game
   ```

   `TESTFLIGHT_READY` が出れば、ビルド、同梱物の検査、Xcode での書き出しまで成功。Apple とは通信しない。
4. **送る**：`--upload` を付ける。

   ```bash
   eng/ios/testflight.sh game --upload
   ```

   `TESTFLIGHT_UPLOADED` が出れば受け付け済み。Apple の処理の後で TestFlight に出る。処理の完了までは確かめていないと伝える。

## 守ること

- 送信は Apple のアカウントへの公開操作。ユーザーがそのゲームの送信を頼んだ時だけ `--upload` を付ける。「ビルドして」だけなら 3 まで進め、アプリ名とバージョンを示して、送ってよいかを聞く。1 回の承認を次の送信に使い回さない。
- 既定は内部テスター専用。`--external` は、外部テスターや App Store に出すと言われた時だけ付ける。
- API キー（`.p8`）、キーの ID、発行者 ID を、表示・リポジトリ・記録に出さない。キーの作成、アプリの登録、契約の同意、暗号の申告はユーザーが行う。
- `TESTFLIGHT_UPLOAD_FAILED` の時は `upload.log` を読む。検査を外したり、別の送り方に替えたりしない。
