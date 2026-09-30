# W1の追加作業と残課題

更新日: 2026-10-01（日本時間）。2026-09-30夜からのユーザー依頼「w1を進めれるところでよろしく」に基づく追加作業。
W1全体は進行中。Day1で成立した空Coreに、環境の詳細と再現・保存運用を追加する。

## 今回進めた範囲

- Core起動reportをW1の継続作業向けに整理し、固定runtime `10.0.12`の一致とOS/process architecture/PowerShell版を記録。
- 同じCommitをGit bundleから別フォルダへcloneし、空のNuGet cacheで確認する`eng/verify-clean.ps1`を作成・実行。
- [依存候補](../spec/dependency-candidates.md)の公式資料・license・AOT/ARM64の未確認項目を整理。候補は未採用。
- [証拠の保存運用](../spec/evidence-policy.md)を文書化。
- VulkanからIntel UHD GraphicsとNVIDIA GeForce RTX 4070 Laptop GPUを列挙。実描画やCompute性能試験はまだ行っていない。
- ADB `35.0.2`、ローカルAndroid SDKとUnity同梱のSDK/JDK/NDKの版を棚卸し。Unity EditorをHostとして利用していない。
- ユーザー申告: Quest 3/iPhone/Androidに加え、MacとApple署名環境あり。型番/OS/Apple署名の実行確認は未実施。
- `adb devices -l`は接続端末0台。所有の有無とは区別する。
- リモート保存先は未定。hosted CIの実行状態は未検証。

## 実行確認

- W1の通常検証: [report](../artifacts/w1/run-20260930-145324-771/report.json)。両Runtime起動と不正引数拒否を含む10コマンド・2metadata確認に成功。
- 最終保存点: `2df61167c18aa7341e651656fc6370bc3aac5566`。これをGit bundleへ保存し、新規cloneで再構築・起動した。
- 新規cloneの再現: [reproduction.json](../artifacts/w1/clean-20260930-150942-551/reproduction.json) / [実行report](../artifacts/w1/clean-20260930-150942-551/execution/report.json)。10コマンド・2metadata確認が成功、作業ツリー変更0件。
- ソース16件・生成物9件・source bundleのSHA256は、rootと独立レビューで全件一致を確認。
- 移動用の[証拠ZIP](../artifacts/w1/clean-20260930-150942-551.zip)（約3.7MiB）と[SHA256](../artifacts/w1/clean-20260930-150942-551.sha256.json)を保存。ZIPにはソースbundle、Build、log、reportを含み、SDK/cacheは含めない。

SDK ZIPだけ既存downloadから再利用し、SHA512を再検証して新規展開した。NuGetのpackages/HTTP/scratch/plugins cacheは全て新clone配下。
同じWindows PCのOSとMSVCを使った再現であり、別PCやhosted CIの成功ではない。
直接folder cloneでのGit所有者判定の失敗は以前のrunに保存し、bundle経由で解消した。globalなGit安全設定は変更していない。

## W1に残ること

1. GitHubの保存先とCI初回実行。ユーザー回答は未定なので接続先待ち。別PCでのclean再現もまだ未検証。
2. Quest 3/Android/iPhone/Macの型番・OS・接続/開発者設定と、MacのCPU/Xcode、Apple署名/provisioningの実確認。
3. 初期検証Targetの最低OS/GPU/端末条件を絞る。現時点の実測対象はWindows x64 build 26200.9550と列挙したGPUに限定する。
4. W2でraw数値を比較するARM64実行機の確認。MacがApple Siliconかはまだ確認していない。

このPCで進められるW1の実行・再現・保存・候補調査を完了した。W1全体は上記未確認項目を残して進行中。
W2以降の数値実装、Renderer、Mobile Hostには今回着手していない。
