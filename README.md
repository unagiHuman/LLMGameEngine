# C# LLM-first Game Engine

独立したC#ゲームエンジンの開発リポジトリ。Windowsを基点に、W2数値試作とW3 Vulkan三角形・Shader交換・CoreCLRメソッド更新を確認済み。他Platformを意識し、未実行Targetは未検証とする。
ECS・接触物理・製品Renderer/Reload・GameView・Mobile Hostはまだ実装していない。

## 参照入口

- [計画書](plans/README.md)
- [現在の週・次の作業](plans/current-week.md)
- [Day 1の結果と残課題](plans/day1-report.md)
- [W1の追加作業](plans/w1-progress.md)
- [W2の数値試作と検証](plans/w2-progress.md)
- [W3の描画・Reload成立性と検証](plans/w3-progress.md)
- [W3の試作仕様](spec/rendering-reload-prototype.md)
- [W3の技術判断](adr/0003-w3-vulkan-and-reload-feasibility.md)
- [数値候補の契約・試験基準](spec/numeric-prototype.md)
- [数値候補の採否記録](adr/0002-w2-fixed-point-candidate.md)
- [v1要件](spec/requirements.md)
- [Platformの目標と実測状態](spec/platform-matrix.md)
- [依存候補と未検証項目](spec/dependency-candidates.md)
- [証拠の保存運用](spec/evidence-policy.md)
- [SDK・Windows SDKの採用理由](adr/0001-day1-dotnet-and-windows-toolchain.md)

## Windowsでの再現手順

PowerShell 7以上、Visual StudioのC++ x64 tools、公式NuGetへの接続が必要。
プロジェクトルートで実行する。

```powershell
pwsh -File .\eng\bootstrap.ps1
pwsh -File .\eng\bootstrap-shaders.ps1
pwsh -File .\eng\verify.ps1 -Gpu
```

`bootstrap.ps1`は固定した.NET SDKを`.tools/dotnet`へダウンロードし、Microsoftのリリース情報にあるSHA512を確認して展開する。
既存のシステムSDKやPATHは変更しない。
`verify.ps1`はlocked restore、CoreCLR/NativeAOT起動、各3155数値検査とraw一致、比較器の負の対照に加え、W3のShader再現ビルド・CoreCLRメソッド更新・描画両Runtime buildを確認する。`-Gpu`で実GPU三角形/Shader交換/拒否後の旧画像維持を検証する。GPU不在のCIでは省略し、GPUを未検証と記録する。
NativeAOT用のWindows SDKは復元専用projectに分離し、EngineのRuntime依存に加えない。

Shader compilerは公式Slang 2026.19をworkspaceへ取得しarchive SHA256を固定する。実binとarchiveのbyte一致もbuild時に確認する。システムのcompiler/PATHを変更しない。
結果は毎回、新しい`artifacts/w3/run-<UTC時刻>/`に保存する。同じ証拠フォルダは再利用しない。Day1/W1/W2の証拠は旧パスで保持する。
`report.json`に実行コマンド、終了結果、起動metadata、ソースと生成物のSHA256を記録する。
Commitが無い場合、sourceRevisionはnullと理由を記録する。

NuGet依存を意図的に変更する際だけ`-UpdateLocks`を指定し、lock差分と変更理由をレビューする。
通常の確認とCIはlock更新を行わない。

ソースをCommit済みで、作業ツリーがcleanな場合は、同じPC上の新規cloneでも確認できる。

```powershell
pwsh -File .\eng\verify-clean.ps1 -Gpu
```

この確認では保存済みCommitをGit bundleへまとめてからcloneし、NuGetのpackages/HTTP/scratch/plugins cacheとbuild生成物を引き継がない。既存の公式SDK ZIPがある場合はコピーし、SHA512を再検証して新しいSDKとして展開する。
Slang archiveも固定hashを再確認して新しく展開する。証拠は`artifacts/w3/clean-<UTC時刻>/`。同じPCのOS/native toolchainを利用するため、別PCやhosted CIの検証とは分ける。W3のこの新規clone経路はまだ未実行。

数値試験はBuild済みRunnerに`--numeric-probe tests/numerics/vectors-q32.32-v1.json`を渡して実行する。rawはJSON文字列で保存する。ARM64比較と正式な数値形式の採否は後続作業。

## 現在の構成

|パス|役割|
|---|---|
|`src/Engine.Core`|C#起動入口、Q32.32と1軸運動のW2 prototype|
|`src/Engine.Runner`|CoreCLR/NativeAOTのHostと数値検証CLI|
|`src/Engine.Rendering.Vulkan`|W3のVulkan offscreen三角形、Windows system loader、GPU readback|
|`src/Engine.Rendering.Probe`|Shader交換/拒否・実画像の検証CLI、CoreCLR/NativeAOT|
|`src/Engine.Reload.Probe`|固定SDK Roslynのdelta生成・CoreCLR method更新。AOT更新は対象外|
|`assets/shaders/w3`|ソースから再現ビルドするW3 canary Shader|
|`eng/verify-w3.ps1`|主verifyから呼ぶW3検証、GPUは明示switch|
|`eng/shader-toolchain.json`|Slang配布物/target/profile/hashのlock|
|`third_party`|固定取得元/配布物から保持したlicense/notices|
|`tests/numerics`|凍結したgolden・固定seed・motionのfixture|
|`eng/compare-numeric.ps1`|数値reportのpayload/hashを照合|
|`eng/WindowsSdk`|リンク用Windows SDKを取得する復元専用project。build/配布しない|
|`eng/dependencies.json`|SDK取得元、SHA512、Toolchain観測、ライセンス情報|
|`global.json`|SDK `10.0.401`を固定|
|`packages.lock.json`（各project）|NuGet解決版とcontent hash|
|`.github/workflows/windows-core.yml`|同じ検証スクリプトを実行し、証拠を保存するCI設定|

W1保存点`2df6116`の同一PC再現と、W1 hosted CIの起動証拠は[W1報告](plans/w1-progress.md)に保持。W2は[GitHubリポジトリ](https://github.com/unagiHuman/LLMGameEngine)へpush済み。[CI run 36799122436](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36799122436)でCommit `0826bab`の各Runtime3155検査、source23件・生成物16件のhash一致、ローカルとのraw全文一致を確認した。詳細は[W2進捗](plans/w2-progress.md)。
`.tools`、`.cache`、`artifacts`、`bin`、`obj`はGit管理対象外。CI証拠はGitHubで14日保存し、取得したlog/report/BuildのZIPとSHA256もローカル保存。リモート証拠の長期保管は未整備。
指定リポジトリにあった[MIT License](LICENSE)を既存履歴ごと保持する。SDKや外部依存のライセンスとは分けて扱う。

W3はCommit `4131fa4`でWindows最小受入を完了。[CI run 36802347851](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36802347851)も成功した。実GPU描画はローカルのCoreCLR/AOT各17検査と実PNG/rawで確認し、hosted CIはGPU未検証。既存Shader資産は未提供で移行未検証。証拠は[W3進捗](plans/w3-progress.md)へまとめる。
