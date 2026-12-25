# Mac と iPhone の通信の確認手順（2026-12-26）

対象は branch `codex/js-network-apple`（統合後は `engine`）。確認だけの手順で、merge、push、SDK の公開の許可ではない。
用意する物と、うまくいかない時の対処は、`mac-iphone-check-2026-12-23.md` と同じ（いつもの Mac の checkout、Xcode、Node 24 以降、対にした iPhone）。

Windows では V8 が JavaScriptCore の代わりをして、全項目が通っている。ここで確かめるのは、JavaScriptCore そのもの、Apple の TLS、iPhone の通信の許可と背景からの復帰。

## 手順 1：Mac の JavaScriptCore（画面なし、約 1 分）

```bash
. .tools/mac-env.sh
node eng/verify-js-network-apple.mjs
```

- **合格**：11 行の `ok` と `JS_NETWORK_APPLE PASS`。

## 手順 2：見本をまとめる

2 つ目の端末でサーバーを動かしたままにする。`0.0.0.0` は同じ Wi-Fi の中の機器からもつながる指定なので、家などの信頼できる Wi-Fi で行い、終わったら Ctrl+C で止める。

```bash
node eng/binary-sdk/examples/js-online/server.mjs 8787 0.0.0.0
```

元の端末で、見本を iPhone 用にまとめる。前の出力は名前を変えて残す。

```bash
[ ! -e artifacts/ios/js-game-package ] || mv artifacts/ios/js-game-package artifacts/ios/js-game-package-$(date +%m%d-%H%M)
eng/ios/build-js-game-package.sh artifacts/ios/js-game-package --game eng/binary-sdk/examples/js-online/src --query "?bot=1"
```

- **合格**：最後に `JS_GAME_PACKAGE` の行が出る。この見本に指の操作は無いので、指の項目だけの `FAIL` は記録して進む。

## 手順 3：iPhone と Mac で同じ部屋に入る

iPhone を Mac と同じ Wi-Fi につなぐ。Mac の番号は `ipconfig getifaddr en0` で分かる。下の `192.168.1.5` を置き換える。アプリの名前は「きつねの森」のまま、上書きで入る。

```bash
eng/ios/run-probe.sh artifacts/ios/js-online-app --app js --query "?server=ws://192.168.1.5:8787&name=iPhone&bot=1"
artifacts/ios/js-game-package/run/JsGameTool --query "?name=Mac"
```

| 確かめること | 合格 |
|---|---|
| iPhone で通信の許可を聞かれる | 許可する。初回は間に合わず「一人で遊びます」になることがある。同じ命令でもう一度開く |
| 両方の画面 | 相手が見え、滑らかに動く。人数が 2 人。木の実の数が両方で合う |
| iPhone を home へ出して 5 秒で戻す | 自分で部屋に戻り、相手がまた動く |
| iPhone を home へ出して 30 秒で戻す | 止まらない。部屋へ戻るか、切れたことが画面に出る |
| サーバーを Ctrl+C で止め、すぐ動かし直す | 両方が部屋へ戻る |

`https` と `wss` は、インターネットに置いたサーバーができた時に確かめる。

## 結果の書き方

`plans/engine-ios-port-progress.md` の末尾に、commit、機種、OS、各項目の合格・不合格・未実施を書く。行わなかった項目は合格に数えない。
