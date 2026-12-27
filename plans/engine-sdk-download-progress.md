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
- PowerShell の script（`get.ps1`、`explain-error.ps1`、`engine explain`）は未実行。workflow に、番号を引く試験と、Windows PowerShell 5.1 での 1 行導入・壊れたファイルの拒否の試験を足した。
- C# だけのひな型の開発で出る番号（`GAME_DEV_...` など）は、説明の対象にしていない。

## 残り

1. push して workflow をもう一度動かし、新しい下書きを作る。
2. GPU のある Windows で、下書きの ZIP の `install.bat -SelfTest` を通す。
3. ユーザーが下書きを公開し、`README.md` の「まだ配布していません」を 1 行での導入に、libnode の注意書きを「`sdk setup` が自動で取る」に替える。
