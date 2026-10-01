# W1からの保存・検証運用

計画書のCommit・Build・Report・既知問題・引継ぎを、現在の小さい実装で再現するための運用。
リモート保存先はユーザー指定の[非公開GitHubリポジトリ](https://github.com/unagiHuman/LLMGameEngine)。ソースはGit、ローカル実行証拠は`artifacts/`へ保存する。

## Sourceと保存点

- ソース、計画、要件、ADR、SDK指定、NuGet lock、検証/CI script、引継ぎをGitへ保存する。
- 受入確認と差分レビュー後、関連する変更をローカルCommitにまとめる。Commitは作業保存点であり、週全体や製品完成の判定とは分ける。
- Build/SDK/package cache、署名鍵、環境secretをCommitに含めない。依存取得元とhashは文書・lockへ記録する。
- `.gitattributes`でcheckout時の改行変換を無効にし、Commit内のバイト列を保持する。source hashは対象Commitの実体と照合する。
- ユーザー指定のGitHub保存先へremote/CIを接続する。既存LICENSEと履歴を保持し、通常のpushで同期する。外部公開は別の依頼範囲として扱う。

## 実行証拠

- 各runは新しいフォルダを使い、失敗runも保存する。既存log、exe、reportを上書きして新しい結果と混ぜない。
- 通常確認は`eng/verify.ps1`。exact SDK、locked restore、CoreCLR build/起動、AOT publish/起動、負の入力を確認する。
- W2から数値候補の独立reference・解析運動・CoreCLR/AOT raw比較を追加。golden/閾値を試験結果に合わせて変更しない。Runtime/時間/性能をraw payloadに含めず、負の対照は合成データとして明示する。
- W3から固定Shader compilerのarchive/実binとソース/生成物hash、独立2回compile、CoreCLR実method更新/非対応診断を追加する。`-Gpu`を指定したrunだけ実GPU raw/PNG/Shader hash/RenderEpochを追加する。省略時はGPU未検証。画像はGPU readbackから生成し、CPU mockを受入に使わない。
- W4以降はComputeのraw buffer/CPU参照/guard、Scene正規payload、ECSの全Tick field/allocator/pending、CLI保存のbyte保持を追加する。新しい根拠は`artifacts/windows-foundation/`へ保存する。W8は同じFrameのGPU画像/State/Revision/Buildを対応付け、hidden control自動検証と人間の可視操作を分ける。
- `report.json`にsource Commit/変更状態、source file hash、Build hash、SDK/runtime/OS/CPU、コマンドとexit code、観測・判定を保存する。
- UIがない段階はFrameBundle不要。実描画や物理が入った段階で対象の画像/State/Tickを追加する。
- W1の同一PC上の再現確認は`eng/verify-clean.ps1`。保存したCommitをGit bundleへまとめ、新規clone、空NuGet cache、新しく展開したSDKを使う。SDK ZIPの再利用はSHA512確認後だけ許可し、その事実をreportへ記録する。
- 同じPCの再現を別PC/OSの検証やhosted CI実行と表記しない。CIは実行済みのrun URL・結果を得るまで未検証。

## 保管とCI

- 生の証拠は`artifacts/w1/`・`artifacts/w2/`・`artifacts/w3/`・`artifacts/windows-foundation/`、新規clone/cacheは`.cache/repro/`へ置く。Git管理対象外。
- この段階の受入runはlog/report/実行BuildをまとめたZIPとSHA256もローカル保存し、移動できる形にする。
- SDK/cacheを証拠ZIPへ含めない。正規ソースはGit Commitを指定して再構築する。
- 生の証拠やcloneの自動削除はまだ設けない。リモート証拠の長期保管・バックアップは別途未整備。
- GitHub CI設定は証拠を14日保存する初期設定。これはローカル証拠の保管期限や長期保存の保証ではない。
- 月次mobile/AOT canaryはW4でHost試験が成立してから実行可能なjobへ接続し、determinism suiteはW2以降の数値試験から段階的に追加する。空のjobや未実行を成功として扱わない。
