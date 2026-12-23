# iPhone 用エンジン SDK

C# のゲームを、エンジンのソースなしで iPhone アプリにするためのフォルダー。Mac（Apple シリコン）で使う。

## 必要な物

- Xcode 26.3 と、開発用の署名（Xcode で一度、実機にアプリを入れておく）
- Mac で最初の画像を確かめるための MoltenVK：`brew install molten-vk`
- .NET：最初に一度 `./setup.sh`（約 2.7 GB。用意済みなら `./setup.sh --dotnet <フォルダー>`）

## 作る

```bash
./new-game.sh ~/Games/Fireflies Fireflies com.example.fireflies
```

```bash
./build-game.sh ~/Games/Fireflies --self-test
```

1 つ目は、動く作例（灯りを集めるゲーム）を自分の名前で写す。2 つ目は、ビルドし、つないだ iPhone で最後まで自動で遊んで確かめる。普通に開く時は `--run`、ビルドだけなら何も付けない。

TestFlight へは `./build-game.sh <ゲームのフォルダー> --testflight` で、送らずに確かめる。`--upload` を足すと送る。先に、bundle ID の登録と App Store Connect でのアプリの作成が要る。指定できることは `testflight.sh` の先頭にある。

## ゲームのフォルダー

| 場所 | 中身 |
| --- | --- |
| `Game/` | ルール、場面、描画の計画。iPhone を知らない普通の C# |
| `App/` | iPhone の画面、指、UI、音、保存。`IosGame` を継承する |
| `Cook/` | ビルドのたびに Mac で動く。描画の計画を iPhone 用に変換し、最初の画像 `out/game/first-*.png` を描く |
| `out/` | 作られた物。消してよい |

使える機能は `lib/*.xml` と `lib-ios/*.xml` の説明を探す。

## 知っておくこと

- **描画の大きさ**：端末の解像度のままだと、iPhone 16 Pro Max では約 20 秒後に GPU が遅くなり 60 fps を保てなかった。作例は縦横 2/3 で描いて拡大する（`PixelsPerPoint`）。5 秒の計測で決めず、数分は動かす。
- **アイコン**：`App/Assets.xcassets/AppIcon.appiconset/icon-1024.png` を差し替える。1024×1024、透過なしの PNG。
- **ライセンス**：`THIRD-PARTY-NOTICES.txt` はアプリに入る。作例の「ライセンス」ボタンのように、遊ぶ人が読める場所を残す。ゲームに足した素材や部品の分は自分で足す。
- **プライバシー**：`app/PrivacyInfo.xcprivacy` は「何も集めない、送らない」という申告。通信、分析、広告、`NSUserDefaults` を使うなら、写しを直して `App.csproj` の `EnginePrivacyManifest` で指定する。`build-game.sh` は、使っている関数の種類が申告にあるかだけを確かめる。申告の内容の正しさはゲームの作者が確かめる。
- **未対応**：Deferred の描画、three.js のゲーム、シミュレーターでの描画。
