# ビルド済み SDK の配布の進捗

形は [spec/engine-distribution-v1.md](../spec/engine-distribution-v1.md)（J26）。ここでは、GitHub から誰でも取れるようにする部分を記録する。

## 2026-12-27：GitHub で作って下書きに置く流れ

足りなかった物は 2 つ。配布物の置き場所と、ユーザーの Windows PC 以外で SDK を作る方法（engine 独自の libnode がその PC にしか無かった）。

- `eng/libnode/fetch-libnode.ps1`：libnode の package を、この repository の Release `libnode-26.15.0-pc.1` から取り、SHA-512 が `libnode.json` と同じ時だけ残す。`engine.ps1 sdk setup` が呼ぶ。既にある package は照合だけする。
- `.github/workflows/sdk-release.yml`（手で起動）：SDK を作る → まっさらな Windows で導入・ゲームの作成・CoreCLR と NativeAOT の build・browser 向けの書き出し・削除 → 下書きの Release。

### 確認

- Mac で、workflow の YAML が読めることと、Release の説明文の生成だけを確認。
- PowerShell の script と workflow は未実行（Mac に PowerShell が無く、libnode の Release もまだ無い）。

### 残り

1. ユーザーの Windows PC から libnode の package を Release に置く（command は `eng/libnode/README.md`）。
2. `main` と `engine` へ push し、workflow を起動する。初めての実行なので、直す所が出る見込み。
3. GPU のある Windows で、下書きの ZIP の `install.bat -SelfTest` を通す。
4. ユーザーが下書きを公開し、`README.md` の「まだ配布していません」を導入の手順に、libnode の注意書きを「`sdk setup` が自動で取る」に替える。
