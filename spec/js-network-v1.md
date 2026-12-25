# 通信（three.js のゲーム・v1）

ブラウザーと同じ書き方で、Windows 版でも動く。追加の設定は無い。実装は `src/Engine.Js/js/network.js`。中身は Node の通信（TLS を含む）で、画面と同じスレッドの、コマの間に進む。

```js
const best = await (await fetch('https://example.com/scores')).json();
const ws = new WebSocket('wss://example.com/play');
ws.onmessage = e => apply(JSON.parse(e.data));
```

## 使える物

- `fetch`（http・https、全ての method、headers、FormData、stream、`AbortSignal`）、`WebSocket`、`XMLHttpRequest`（非同期だけ）、`EventSource`、`navigator.sendBeacon`、`navigator.onLine`（常に true）。
- `<img>`、フォント、音、動画、`TextureLoader` なども http(s) から読める。Worker の中でも `fetch` と `WebSocket` が使える。
- 証明書は Node の物と Windows が信頼する物。読むのは最初の https の時だけ（約 30 ms）。

## 決めたこと

- 失敗：`TypeError: Failed to fetch`。理由は console の `JS_FETCH_NETWORK`（住所の `?` より後ろは出さない）。console の error なので、`--capture` は終了コード 1。
- 最初のコマは、サーバーの返事を待たない（ゲームの file は今まで通り待つ）。
- 往復は最低 1 コマ（60 Hz で約 16 ms）。ブラウザーは 1 ms 未満。
- 再読込と終了で、全ての接続を閉じる。前のページの関数は、その後呼ばれない。

## ブラウザーと違う所

- 別の origin への制限（CORS）と、https のページから http・ws への制限が無い。ブラウザー版だけで失敗しないよう、サーバーごとに 1 回 `JS_NETWORK_BROWSER` で知らせる。OPTIONS への返事（独自 header や JSON の POST）までは確かめない。
- cookie を持たない。Windows の proxy 設定を使わない。
- 名前を出して止まる：同期の `XMLHttpRequest`（`JS_XHR_SYNC`）、http(s) からの module と `importScripts`。
- Mac・iOS の JavaScriptCore 版には通信が無い（`JS_FETCH_NETWORK`）。TS→C# 変換（ts2cs）も対象外。

## 見本と確認

- 見本 `src/Samples.ThreeJs/js/pages/online`：位置の共有（WebSocket）、ランキング（fetch）、お知らせ（EventSource）。サーバーは同じ場所の `server.mjs`（Node だけで動く。既定ではこの PC からしか届かない）。インターネットに置くには https・回数の制限・記録の検査が別に要る。
- `node eng/verify-js-network.mjs`（この PC の中だけ、GPU 不要）。
