# ビルド済み SDK の配布の進捗

形は [spec/engine-distribution-v1.md](../spec/engine-distribution-v1.md)（J26）。ここでは、GitHub から誰でも取れるようにする部分を記録する。

## 2026-12-27：GitHub で作って下書きに置く流れ

足りなかった物は 2 つ。配布物の置き場所と、ユーザーの Windows PC 以外で SDK を作る方法（engine 独自の libnode がその PC にしか無かった）。

- `eng/libnode/fetch-libnode.ps1`：libnode の package を、この repository の Release `libnode-26.15.0-pc.1` から取り、SHA-512 が `libnode.json` と同じ時だけ残す。`engine.ps1 sdk setup` が呼ぶ。既にある package は照合だけする。
- `.github/workflows/sdk-release.yml`（手で起動）：SDK を作る → まっさらな Windows で導入・ゲームの作成・CoreCLR と NativeAOT の build・browser 向けの書き出し・削除 → 下書きの Release。

### 確認

- `libnode-26.15.0-pc.1` の Release を公開（ユーザーの許可のもと、Windows のセッションが実施）。Mac でも取得して SHA-512 の一致を確認。
- 1 回目の実行（Actions の run 52065457673、`cc5a1525`）で全段階が成功：SDK の build と検査、まっさらな Windows での導入と二回目の導入、js-three のゲームの作成、CoreCLR と NativeAOT の build、`engine web`、削除。
- 下書き `sdk-20261227-055611-cc5a152`（ZIP 449 MB）ができた。公開はしていない。GitHub の Windows には GPU が無く、描画は未確認。

## 2026-12-27：1 行での導入と、エラー番号の説明

Stride 4.5 との比較から取り入れた 2 つ。

- `get.ps1`：`powershell -c "irm https://raw.githubusercontent.com/unagiHuman/LLMGameEngine/main/get.ps1 | iex"`。公開済みの一番新しい SDK を取り、SHA-256 を確かめて `install.bat` を動かす。`dotnet tool` にしなかった理由：.NET を先に入れる必要があり、NuGet への登録も要る。
- `eng/binary-sdk/docs/errors.md`：js-three のゲーム、`engine` コマンド、導入で出る 434 個の番号の意味と直し方。
- `engine explain <番号か文面>`（`explain-error.ps1`）：上の説明を引く。無い番号は C# の API の索引（`find-api.ps1 -Code`）に聞く。
- ゲームの起動・再読込の失敗と `engine` コマンドの失敗は、最後の行に `What to do: engine explain <番号>` を出す。
- `eng/verify-js-errors.mjs`：対象のコードにある番号が全部説明にあるか、消えた番号が残っていないかを調べる。

### 確認

- Mac：`verify-js-errors.mjs` が合格。知らない設定名を渡したページで `What to do: engine explain JS_WORLD_SETTING` が出た。
- 2 回目の実行（run 52067618586）は `engine explain` の試験で失敗。知らない番号を「説明できた」と返す不具合を直した。検査が番号の頭文字を決め打ちにしていて、布・粒・海などの番号を見落としていたのも直した。
- 3 回目の実行（run 52069718630、`2f7cca40`）で全段階が成功。`engine explain`（番号、文面、知らない番号、失敗時の案内）、Windows PowerShell 5.1 での `get.ps1` による導入、同じ窓での `engine`、壊れたファイルの拒否を確認。下書きは `sdk-20261227-063734-2f7cca4`。
- GPU のある Windows（RTX 4070 Laptop、Windows 11）で下書き `sdk-20261227-063734-2f7cca4` を試した：導入、self-test、ゲームの作成、保存での再読み込み、`engine release` の製品の表示、削除は成功。**`engine dev` の窓が画面に出ない不具合**が見つかった。隠して起動したプログラムの最初の `ShowWindow` を Windows が無視するため。Windows のセッションが `GameWindow` で 2 回呼ぶように直した（`e069131b`）。
- 再読み込みの失敗時の `What to do: engine explain ...` を、`engine dev iterate` と `status` にも出すようにした（Mac で状態のファイルに入ることを確認）。
- 未確認：`get.ps1` が公開済みの Release を探してダウンロードする所（公開するまで試せない。試験は手元のファイルを渡した）、SmartScreen の警告、.NET や PowerShell 7 が無い PC での導入。
- C# だけのひな型の開発で出る番号（`GAME_DEV_...` など）は、説明の対象にしていない。

## 残り

1. 窓の修正を入れた下書きを作り直し、Windows で `engine dev` の窓が見えることを確かめる。
2. ユーザーが新しい下書きを公開する。それより前の下書き 2 つは使わない。
3. 1 行での導入を公開後に試し、`README.md` の「まだ配布していません」を 1 行での導入に替える。

## 2026-12-27：下書き `sdk-20261227-080912-88b8235` の Windows での再確認

別セッションの報告（Windows 11、RTX 4070 Laptop、PowerShell 7.6、.NET SDK 10.0.403）。照合、導入（56 秒）、`engine dev` の窓の表示、書き間違いの時の前の画面の保持と `What to do` の行、`engine release`、削除が成功。

未確認：窓の上のマウス、ブラウザーで取った ZIP の警告、.NET や PowerShell 7 の無い PC、Intel GPU、公開後の 1 行での導入。
