# ReefSchool の比較を開く

Windows で `artifacts/webgpu-win/fish` を作業ディレクトリにする。Node 24.13.1、段階3と同じ固定工具とローカルパッケージ、Claude が用意した `game/` と `three/r174/` が必要。コピーは `game/SOURCE.txt` の版を使う。新規チェックアウトには実体も生成物も入らない。

ビルド時は Git の権限を上げた PowerShell を使う。`environment.ps1` は子プロセスに `safe.directory=*` を設定し、EM_CACHE は作業ツリー直下の `.cache/emscripten` に固定する。既存の記録と重ならない番号を指定する。

```powershell
pwsh -NoProfile -File ./build.ps1 -Run build-03
pwsh -NoProfile -File ./measure.ps1 -Run measure-04
node serve.mjs 8080
```

同じ作業フォルダに `out/browser-wasm/site/Fish.js` と `Fish.wasm` が残っていれば最初の行は省ける。2行目は描画なしの Node 検査と計測。最後の行はローカル配信で、終了は Ctrl+C。サーバーは 127.0.0.1 のみで待ち受け、COOP は same-origin、COEP は require-corp。ゲームの index.html にローカルの import map と起動スクリプトを差し込み、配信時に school.js と world.js の末尾から非公開の定数を渡す。file:// では開けない。

## Claude の前面確認

Chrome を前面にし、同じウィンドウ寸法、表示倍率、視点で毎回新しく開く。該当タブにフォーカスを置き、測定中に他へ切り替えない。

- [JS](http://127.0.0.1:8080/?offload=js&measure=1) は元のメソッドを時間計測だけで包む。
- [wasm](http://127.0.0.1:8080/?offload=wasm&measure=1) は3メソッドを C# に置き換える。
- [verify](http://127.0.0.1:8080/?offload=verify&measure=1) は毎回比較し、JS の状態で次へ進む。

初期化180回、描画64フレームの後に600フレーム測る。右上、console、`window.result` の JSON で `ok === true`、`ticks === 600`、各 `methods.*.calls === 1200` を確認する。verify は `verify.pass === true`、`verify.calls === 5064`、`verify.first === null` も必要。不一致の最初の値とビットは `verify.first` に残る。`visibilityState` が visible、`hasFocus` が true で、途中の `changes` に非表示やフォーカス外れがないことも確認する。魚群の位置、向き、影、近景とカメラ操作は別途目で確認する。

時間は ms。`perTick` は大小2群の合計、`perCall` は1呼び出し。`total` は受け渡し込み、`copy` は転送、`writeback` は書き戻し、`compute` はその残り。`frameMs` は描画コールバック内の経過時間、`intervalMs` は開始間隔。verify のフレームには比較も入る。ブラウザはページ本来の可変 dt を使う。

`measure=1` を外すと結果の表示はない。`?offload=js` は prototype を変えず、`?offload=verify` は `window.fishVerify` で比較を追える。結果表示後も描画は続き、`window.result` は計測終了時のまま残る。
