# TestFlight への配布

2026-12-23 作成。iPhone 用のゲームをビルドし、TestFlight へ送る仕組み。Claude に「TestFlight でビルドして」と頼むと、[専用のスキル](../.agents/skills/llmgameengine-testflight/SKILL.md)に沿ってこの手順を行う。

## 使い方

| したいこと | コマンド |
| --- | --- |
| 送らずに確かめる | `eng/ios/testflight.sh game` |
| TestFlight へ送る | `eng/ios/testflight.sh game --upload` |
| SDK で作ったゲームを送る | `./build-game.sh <ゲームのフォルダー> --testflight --upload` |

`game` は Lantern Trail、`js` はきつねの森。ほかは iOS 用の `.csproj` を指定する。

| 指定 | 意味 |
| --- | --- |
| `--version 1.2` | 遊ぶ人に見える版。省略すると `.csproj` の値 |
| `--build 7` | ビルド番号。省略すると UTC の日時（例 `202612230854`）で、毎回増える |
| `--external` | 外部テスターや App Store にも出せるビルド。省略すると内部テスター専用 |
| `--settings <ファイル>` | API キーの設定ファイル |

結果は `artifacts/ios/testflight/<ゲーム>/<ビルド番号>/` に残る（git の管理外）。`.xcarchive` は Xcode の Organizer でも開ける。

## 初回の準備（ユーザーが行う）

1. **アプリの ID を登録する**：[Apple Developer](https://developer.apple.com/account/resources/identifiers/list) の Identifiers で、ゲームの bundle ID を登録する。Lantern Trail は `dev.llmgameengine.lanterntrail`、きつねの森は `dev.llmgameengine.foxforest`、魚群は `dev.llmgameengine.fishschool`。
2. **アプリを作る**：[App Store Connect](https://appstoreconnect.apple.com/apps) の「新規 App」で、1 の ID を選ぶ。アプリ名はほかのアプリと重ならない名前にする。
3. **内部テスターのグループを作る**：アプリの TestFlight の画面で、自分を入れる。

送信には、Xcode にログイン済みの Apple アカウントを使う。Xcode の Settings → Accounts で確かめる。

### API キーを使う場合（任意）

Xcode のログインが切れても送れる。App Store Connect の「ユーザとアクセス」→「統合」でキーを作り、`.p8` をリポジトリの外に置いて、`~/.appstoreconnect/testflight.env` に次の 3 行を書く。このファイルがあれば自動で使う。

```text
ASC_KEY_ID=...
ASC_ISSUER_ID=...
ASC_KEY_PATH=~/.appstoreconnect/private_keys/AuthKey_....p8
```

キーは送信の権限そのものなので、チャットやリポジトリに貼らない。

## 仕組み

1. `run-probe.sh --build-only` で、NativeAOT のアプリを開発用の署名で作る。前回の結果は消してから作る（ゲームから消したファイルが、アプリに残るため）。
2. `eng/ios/sdk/testflight.sh` が写しにビルド番号を入れ、署名し直し、`.xcarchive` にまとめる。元のアプリは変えない。
3. 送る前に検査する：実機用か、iOS SDK 26 以上か、アイコン、プライバシーの申告、ライセンス表示。この Mac のユーザーのフォルダー名が入ったファイルがあれば止める。
4. 送らない時は、Xcode で開発用の `.ipa` に書き出して、まとめ方が正しいかを確かめる。Apple のアカウントには触れない。
5. `--upload` では、Xcode が配布用の署名と profile を Apple のアカウントに用意し、署名し直して送る。

## 知っておくこと

- **暗号の申告**：魚群ゲームの main の写し（`artifacts/ios/fishmain`）と、2026-12-24 に送った別のゲームのほかは、`Info.plist` に `ITSAppUsesNonExemptEncryption` を書いていない。送った後、App Store Connect の画面で答えるまでテストを始められない。毎回の質問をなくすには、ユーザーが内容を判断してから値を書く。
- **Xcode の期限**：Apple の[提出の案内](https://developer.apple.com/app-store/submissions/)によると、2027 年 4 月から iOS 27 の SDK が必要。今は Xcode 26.3 と iOS workload 26.2 に固定しているので、それまでに上げる。
- ビルドを試せるのは最大 90 日。内部テスターは最大 100 人。
- 魚群ゲームは、公開版 `sim-62` の写し `artifacts/ios/fish62` を使う（git の管理外、進み具合の保存あり）。`artifacts/ios/fish` は古い `sim-44` の写し。

## 確かめたこと（2026-12-23、Mac）

- **C# のゲーム**（`testflight.sh game`）：ビルドから書き出しまで成功。`.ipa` は 8.7 MB。
- **three.js のゲーム**（きつねの森、版とビルド番号を指定）：書き出しまで成功。8.8 MB。`.ipa` の中のビルド番号も指定どおり。
- **魚群ゲームの公開版 `sim-62` の写し**（`testflight.sh artifacts/ios/fish62/app/FishSchool.Ios.csproj`）：書き出しまで成功。49 MB。
- **魚群ゲームの古い写し**（`testflight.sh artifacts/ios/fish/app/FishSchool.Ios.csproj`）：書き出しまで成功。48 MB。アイコンを足し、普通に開いた時も 10 分 60 fps だった軽い設定に近い描き方（内部 720 行、自動で 540 行まで）にした。最初の場面が動くことは Mac だけで確認。
- **SDK で作ったゲーム**（`build-game.sh --testflight`）：新しいゲームを作り、版 0.2 で書き出しまで成功。作成済みの SDK の写しに新しいスクリプトを入れて試した。SDK 全体の作り直しはしていない。
- **送信**（魚群ゲーム `sim-62`、版 1.0、ビルド 202612230947、内部テスター専用）：Xcode のログインで成功。約 2 分 20 秒。数分後に App Store Connect に並び、暗号の申告待ちになった。配布用の署名は Xcode が用意した。`MoltenVK.framework` の dSYM がないという警告が出るが、送信は通る（MoltenVK の中のクラッシュは番地だけになる）。
- **2 回目の送信**（魚群ゲームの main の写し `artifacts/ios/fishmain`、版 1.0、ビルド 202612231213、内部テスター専用）：成功。52 MB。数分で処理が終わり、暗号の申告待ちになった。申告はビルドごとに必要。
- **3 回目の送信**（同じ写し、ビルド 202612231339）：成功。ユーザーの判断で、このゲームの `Info.plist` に `ITSAppUsesNonExemptEncryption` を `false` で入れた。暗号や通信の機能を足した時は見直す。
- **別のゲームの初めての送信**（非公開の three.js のゲーム、版 1.0、ビルド 202612240548、内部テスター専用、2026-12-24）：成功。46 MB。約 5 分後の確認で「テスト中」になっていた。ユーザーの判断で、このゲームも `ITSAppUsesNonExemptEncryption` は `false`。
- **アプリの登録がない時**：送信は `Error Downloading App Information` で止まる。先に Apple Developer で App ID を、App Store Connect でアプリを登録する。
- **止まるべき場合**：シミュレーター用のアプリ、アイコンのないアプリ、中身の足りない API キーの設定、この Mac のフォルダー名が入ったアプリ。どれも送る前に理由を出して停止。

## まだ確かめていないこと

- iPhone での速さ、メモリ、音、保存（魚群ゲーム `sim-62`）。TestFlight から入れて遊べたことは、ユーザーが確認済み（2026-12-23）。
- API キーでの送信。
- 配布用の署名で作ったアプリの長時間の動作。10 分の計測は、すべて開発用の署名で行った。
