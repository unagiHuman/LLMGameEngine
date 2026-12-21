# ReefSchool のブラウザ用 compute

このフォルダを PowerShell 7 の現在位置にする。Node 24、同じ worktree の `../fish/game`、`../fish/three`、`../fish/out/browser-wasm/site` と前回の配信・計測コードを使う。再取得・再コンパイルは不要。結果は [報告](report.md) と各 `measure-NN` にある。

## 再現

```powershell
pwsh -NoProfile -File build.ps1
pwsh -NoProfile -File measure.ps1 -Run measure-11 -Task all
node measure/summary.mjs measure-11 measure-11 measure-11
```

- `build.ps1` は指定元の GPU ロック実装をここにコピーし、モジュールの構文とメモリ上の配信準備を確認する。WGSL は実行時に Chrome でコンパイルする。
- `measure.ps1` は build を含む。未使用の番号を指定する。分割実行では `probe` がアダプターとパイプライン、`check` が誤差、`bench` が描画なし、`page` が描画ありの3組、`compat` が WebGPU 無効の模擬と従来の verify。全計測を通じてロックを保持し、別の利用者がいれば待つ。終了時に Chrome とループバックのサーバーを閉じてロックを解放する。
- Chrome と puppeteer-core は [起動コード](measure/run.mjs) の指定先だけを使う。自動計測は headless から始め、アダプターが取れない場合だけ窓で再試行する。利用者のプロファイルは使わない。専用の `.chrome-profile`、`.tmp`、コピーした `gpu-lock.cjs` はコミットしない。
- 今回の分割結果は `node measure/summary.mjs measure-01 measure-02 measure-03` で再集計できる。引数は bench、page、check の順。省く欄は `-`。列は報告の順で、時刻は ms、距離は m。
- 各回の `run.log` に起動、URL、警告、終了を、`processes.jsonl` に各試行前後の dotnet、codex、node、chrome の PID と累積 CPU 秒を記録する。各 JSON の `adapter` は同じ Chrome の probe または当該 GPU 実行で取得した情報。可視性・フォーカスは実際のページの値。

## Claude の前面確認用

後日の手動確認では未使用の番号で次を実行する。これは自動計測とは別で、ロックを保持したまま専用の前面 Chrome を開く。

```powershell
pwsh -NoProfile -File measure.ps1 -Run measure-12 -Task view
```

開いたタブの `http://127.0.0.1:動的ポート/?offload=gpu` で 1 が遠景、2 が主役、5 が群れの中。0 で自由カメラ、ドラッグで方向、WASD と Q/E で短く移動する。近距離の個体の頭と胴の切替、手前を避ける反応、影と群れの輪郭を確認する。同じタブでクエリを変える。終了時はタブを閉じ、スクリプトの終了を確認する。

|クエリ|内容|
|---|---|
|`?offload=gpu`|描画は直前の tick、計算は今回の tick|
|`?offload=gpu&lag=0`|今回の読み戻し完了後に LOD と描画|
|`?offload=js`、`?offload=wasm`、`?offload=verify`|前回の各方式。未指定は従来の JS|
|`&measure=1` を追加|準備後600 tick を測り、画面と `window.result` に表示|

アダプターやデバイスを初期化できないときは JS で開始し、画面と JSON の `fallback` に理由を出す。計算中の異常は失敗として表示する。自動計測は意図した互換検査以外のフォールバックを失敗として扱う。
