# W1の追加作業と残課題

更新日: 2026-10-01（日本時間）。2026-09-30夜からのユーザー依頼「w1を進めれるところでよろしく」に基づく追加作業。
W1の最低受入とGitHub hosted CIを確認済み。Day1で成立した空Coreに、環境の詳細と再現・保存運用を追加した。実機の詳細棚卸しは補完待ち。

## 今回進めた範囲

- Core起動reportをW1の継続作業向けに整理し、固定runtime `10.0.12`の一致とOS/process architecture/PowerShell版を記録。
- 同じCommitをGit bundleから別フォルダへcloneし、空のNuGet cacheで確認する`eng/verify-clean.ps1`を作成・実行。
- [依存候補](../spec/dependency-candidates.md)の公式資料・license・AOT/ARM64の未確認項目を整理。候補は未採用。
- [証拠の保存運用](../spec/evidence-policy.md)を文書化。
- VulkanからIntel UHD GraphicsとNVIDIA GeForce RTX 4070 Laptop GPUを列挙。実描画やCompute性能試験はまだ行っていない。
- ADB `35.0.2`、ローカルAndroid SDKとUnity同梱のSDK/JDK/NDKの版を棚卸し。Unity EditorをHostとして利用していない。
- ユーザー申告: Quest 3/iPhone/Androidに加え、MacとApple署名環境あり。型番/OS/Apple署名の実行確認は未実施。
- `adb devices -l`は接続端末0台。所有の有無とは区別する。
- ユーザー指定の[非公開GitHubリポジトリ](https://github.com/unagiHuman/LLMGameEngine)をoriginへ接続。既存mainにはMIT LICENSEだけがあり、その履歴を保持して統合。Actionsは有効、接続前の実行履歴は0件。

## 実行確認

- W1の通常検証: [report](../artifacts/w1/run-20260930-145324-771/report.json)。両Runtime起動と不正引数拒否を含む10コマンド・2metadata確認に成功。
- 同一PC再現の保存点: `2df61167c18aa7341e651656fc6370bc3aac5566`。これをGit bundleへ保存し、新規cloneで再構築・起動した。
- 新規cloneの再現: [reproduction.json](../artifacts/w1/clean-20260930-150942-551/reproduction.json) / [実行report](../artifacts/w1/clean-20260930-150942-551/execution/report.json)。10コマンド・2metadata確認が成功、作業ツリー変更0件。
- ソース16件・生成物9件・source bundleのSHA256は、rootと独立レビューで全件一致を確認。
- 移動用の[証拠ZIP](../artifacts/w1/clean-20260930-150942-551.zip)（約3.7MiB）と[SHA256](../artifacts/w1/clean-20260930-150942-551.sha256.json)を保存。ZIPにはソースbundle、Build、log、reportを含み、SDK/cacheは含めない。

SDK ZIPだけ既存downloadから再利用し、SHA512を再検証して新規展開した。NuGetのpackages/HTTP/scratch/plugins cacheは全て新clone配下。
同じWindows PCのOSとMSVCを使った再現であり、別PCやhosted CIの成功ではない。
直接folder cloneでのGit所有者判定の失敗は以前のrunに保存し、bundle経由で解消した。globalなGit安全設定は変更していない。

## GitHub接続の状態

- `origin`: `https://github.com/unagiHuman/LLMGameEngine.git`。非公開、default branchはmain。
- リモート初期Commit: `858af412818c535025168b46ab1b8f210f325840`。MIT LICENSEを含む既存履歴はローカル統合Commit `24a26431cf51ff50b440b7ec28e9d751fe0ace32`で保持。
- 初回pushは自動承認レビューの拒否後、ユーザーの「よいです」で明示承認を得て実行済み。ソース・計画・設定を通常pushし、SDK、cache、実行生成物、署名鍵は送信対象から除外。
- 初回[CI run 36795305817](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36795305817)はCommit `66a331d3ecef013b779bde04c356e70ef1d86b16`で成功。Windows Server 2025 x64 / runner image `windows-2025-vs2026` `20260922.246.2`、SDK `10.0.401` / runtime `10.0.12`、10コマンド・2metadata確認が成功、作業ツリー変更0件。
- 初回の[取得report](../artifacts/w1/github-run-36795305817/execution/report.json)で生成物9件のSHA256は全一致。sourceは13/16件がcheckoutのLF→CRLF変換によりCommit blobと不一致、残り3件のlockは一致。初回runと証拠はそのまま残す。
- `.gitattributes`へ`* -text`を追加し、Commitのバイト列を保持してCIを再確認した。既存のsource、lock、原計画書のバイト列は変更していない。

## GitHub hosted CIの受入確認

- [CI run 36795773609](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36795773609): `success`。対象Commit `25d9ccf278797cb5866bb602a21da7907fcd4aa5`。CoreCLR/NativeAOTの空Core起動と不正引数exit 2を含む10コマンド・2metadata確認が成功。managed buildは警告0/エラー0、作業ツリー変更0件。
- SDK `10.0.401` / runtime `10.0.12` / `win-x64`。Windows Server 2025 x64、runner image `windows-2025-vs2026` `20260922.246.2`。同一PCのclone再現とは独立したhosted環境での実行。
- [取得report](../artifacts/w1/github-run-36795773609/execution/report.json) / [run metadata](../artifacts/w1/github-run-36795773609/run.json) / [照合結果](../artifacts/w1/github-run-36795773609/validation.json)。source 16/16件は対象Commit blobと直接SHA256一致、生成物9/9件も再計算一致。rootと独立レビューで確認。
- [ローカル証拠ZIP](../artifacts/w1/github-run-36795773609.zip)（約3.5MiB）と[SHA256](../artifacts/w1/github-run-36795773609.sha256.json)を保存。GitHub artifactは14日保存であり、長期保存は保証しない。
- 成功範囲はWindows x64の空Core起動。ECS、描画、物理、クロスCPU決定性、Mobile Hostの検証は含まない。結果保存の文書更新では、CIで検証したsource・lock・検証script・workflowを変更していない。

## W1に残ること

- 2026-10-01の最新ユーザー指示で下記の棚卸し詳細は後回しとし、Windows基点で[W2](w2-progress.md)へ進む。
- Quest 3/Android/iPhone/Macの型番・OSと、MacのCPU/Xcode、接続/開発者設定・Apple署名環境の棚卸しを補完する。所有と署名環境の存在は確認済み。未確認の詳細は未検証と記録する。

原計画W1の最低受入（Windows CoreCLR/NativeAOTの空Core起動と実機・署名環境の確保状況の記録）は達成済み。GitHubへのpush・CI・証拠保存も完了した。型番や開発環境などの棚卸し詳細は、未確認を残して補完する。

## 後続週と追加検証

- W2の前提: ARM64実行機を確認する。MacがApple Siliconかは未確認。x64/ARM64でのraw数値比較はW2の作業。
- W3: Vulkan三角形とReloadの成立性試験。
- W4: Android/Quest/iOS/macOSの最小Host canary、署名したアプリの起動、数値形式・初期Backendの判断。
- 最低OS/GPU/端末条件と別PCのclean再現は未確定・未検証。現時点のローカル実測はWindows x64 build 26200.9550と列挙したGPUに限定する。これら全てをW1の必須受入として扱わない。

W2以降の数値実装、Renderer、Mobile Hostには今回着手していない。
