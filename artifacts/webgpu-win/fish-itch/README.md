# ReefSchool を静的なサイトに書き出す

Windows でリポジトリのルートから次を実行する。確認環境は Node.js 24.13.1 と Windows の `tar.exe`。外部からの取得やインストールは不要。

```powershell
Set-Location artifacts/webgpu-win/fish-itch
node export.mjs
```

- 入力は準備済みの `../fish/game/src/`、`../fish/three/r174/`、`../fish/bindings.mjs` と `../fish-compute/` の GPU 実装・起動処理。`page.js` は書き出し用の雛形で、前回の群れの処理を挿入して出力する。
- ゲームの MIT ライセンスは `../fish/game/SOURCE.txt` に記載の原本 `C:/Users/tiger/UnityProj/games/reef-school-public/LICENSE` から読む。別の場所に原本がある場合は `node export.mjs "D:\reef-school-public\LICENSE"` のように指定する。
- 成果物は `out/ReefSchool/` と `out/ReefSchool.zip`。ファイル別のサイズと ZIP の SHA-256 は `out/sizes.json` に出る。再実行時に同じ名前の生成物を更新する。出力先には手作業でファイルを追加しない。

## 手元で開く

```powershell
node check.mjs --serve
```

表示された `http://127.0.0.1:…/games/reef/index.html` をブラウザで開く。終了は Ctrl+C。サーバーは書き出し済みのファイルをそのまま返す。フォルダを別の静的 HTTP サーバーに置いてもよい。ES モジュールを使うため HTTP で開く。実機で WebGPU を使う場合はループバックまたは HTTPS で配信する。

- 通常は WebGPU で計算し、直前の tick の結果を表示する。初期化できなければ JS に切り替わる。描画にはどちらも WebGL2 を使う。
- URL 末尾の `?offload=js` で JS を指定できる。`?offload=gpu` で GPU を要求でき、使えない場合は理由を表示して JS で進む。
- 右上の表示とコンソール、`window.reefSchool.mode` と `.reason` で確認できる。`?ui=0` または `?offload=gpu&ui=0` で方式表示と操作案内を隠せる。
- 1〜5 で視点を切り替える。0 で自由視点にしてドラッグで向きを変え、W/A/S/D/Q/E で移動する。

## itch.io に載せる手順（利用者が実施）

HTML のゲームとしてページを用意する。

1. `out/ReefSchool.zip` をアップロードする。ZIP 直下に `index.html` がある状態を保つ。
2. 「This file will be played in the browser」を選ぶ。
3. 埋め込みの大きさを幅 1280、高さ 720 に設定する。
4. 「SharedArrayBuffer support」のチェックは不要。初期設定のままでよい。

## 自動検査

```powershell
node check.mjs
```

前回と同じ Windows の Chrome とローカルの puppeteer-core が必要。共有 GPU ロックを `../fish-compute/gpu-lock.cjs` で取得し、専用の `.chrome-profile/` で headless 起動する。アダプターが取れない場合だけ窓を使う。検査後に Chrome を閉じてロックを解放する。

`plain` は直配信、`itch-sab` は指定の COOP・COEP を使った同一オリジンの iframe、`itch-plain` は特別なヘッダーのない別ポートの iframe。各方式で自動、JS 指定、WebGPU なしの模擬を実行する。毎回新しい `check-NN/` に JSON、ログ、PNG を保存し、失敗があれば終了コードを 1 にする。

`node check.mjs --split-sab` は `itch-sab` の親子を別ポートにした場合の拒否を再現する診断用コマンド。この Chrome では指定のヘッダーだけだと読み込みが拒否される。[結果と制約](report.md)を参照。

## Claude の artifact に載せる

```powershell
node export.mjs
node claude-export.mjs
```

`out/ReefSchool-claude/` ができる。artifact のページは自分の file と決まった CDN しか読めないので、three.js r174 を同梱せず jsDelivr（`three@0.174.0`）から読む。あとは itch.io 版と同じ。2026-12-21 に作った artifact は所有者だけが見られる状態で、共有は claude.ai の画面から行う。
