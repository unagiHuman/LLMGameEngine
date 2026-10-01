# W3 描画・Reload成立性の進捗

更新日: 2026-10-01（日本時間）。ユーザーの「W3へ進んでOK」で着手。Windowsを先行し、他Targetは未検証とする。

## 現在の受入

Windowsの最小受入を完了した。Commit `4131fa4bb35a4282b62b6b40ed934430c7cf2b1e`のclean sourceで実GPU描画・Shader交換・CoreCLRメソッド更新を検証し、hosted CIも成功。既存Shader資産は未提供のため、その移行試験は未検証。W3は成立性試験で、製品Renderer/Reloadの完成ではない。正式な数値形式・初期Backend採否はW4。

|W3項目|実装・状態|
|---|---|
|C# Vulkan三角形|Silk.NET.Vulkan 2.23.0、256×256 RGBA8_UNORM offscreen、GPU readbackをPNG/raw保存。CoreCLRとNativeAOTで成功|
|Shader再現ビルド|Slang 2026.19 archive/hash固定。3つのstage生成物を別フォルダへ2回compile、全byte一致。無効sourceをcompile診断して拒否|
|Shader差し替え|同じRendererで新pipeline作成→GPU完了→交換→旧pipeline破棄。RenderEpoch 1→2、青→橙の実画像変化|
|失敗Shader|壊れたSPIR-Vをdriverへ渡す前に拒否。旧pipelineで再描画し、全RGBA一致・epoch2維持|
|CoreCLRコード更新|実metadata/IL/PDB deltaをApplyUpdate。同一process/delegateで+1→+3へ変更、Host state42保持|
|非対応コード変更|署名変更をW3RELOAD001、compile失敗をCS1525で適用前に拒否。+3の継続実行を確認|
|既存Shader資産|現repoに移行対象なし、path未回答。提供後の移行試験は未検証。新規canaryの成功と区別する|
|他Platform/CPU・window|未検証。window/swapchain、Metal/OpenXR/Android/Questを成功扱いにしない|

受入条件は実行前に[W3試作仕様](../spec/rendering-reload-prototype.md)へ記録した。判断の理由・NativeAOT loader修正は[ADR 0003](../adr/0003-w3-vulkan-and-reload-feasibility.md)。原計画書は変更していない。

## Commit対応の最終受入

[最終report](../artifacts/w3/run-20261001-014139-736/report.json)、[独立監査](../artifacts/w3/run-20261001-014139-736/independent-validation.json)。Commit `4131fa4`、作業ツリー変更0。外側18コマンド/5検査、W3内16コマンド/9検査が成功。Source72件は対象CommitのGit blobの全byte、生成物160件とW3内125件は保存した実ファイルのSHA256と一致。元の数値fixtureと3 lockは変更なし。

|実行|結果・証拠|
|---|---|
|CoreCLR GPU|PID38992、17検査成功。[初期PNG](../artifacts/w3/run-20261001-014139-736/w3/gpu-coreclr/initial.png) / [交換PNG](../artifacts/w3/run-20261001-014139-736/w3/gpu-coreclr/replacement.png) / [拒否後PNG](../artifacts/w3/run-20261001-014139-736/w3/gpu-coreclr/after-invalid.png)|
|NativeAOT GPU|PID10936、17検査成功。[report](../artifacts/w3/run-20261001-014139-736/w3/gpu-nativeaot/report.json)。同じGPUの各rawはCoreCLRと全byte一致|
|CoreCLR更新|PID40640、6tick成功、ApplyUpdate1回。`40→41→42→45→48→51→54`。state42/PID/delegate維持、拒否2件は未適用。[report](../artifacts/w3/run-20261001-014139-736/w3/reload/report.json)|
|Shader|公式archive/実bin11件を照合。3stage×2生成物の全byte一致、無効source拒否。[report](../artifacts/w3/run-20261001-014139-736/w3/shaders/report.json)|

独立監査で6 PNGの署名・CRC・zlib展開がraw全byteと一致し、別の幾何実装でも各63372画素の不一致0、被覆13778、未知色0を確認した。epochは各Runtimeで1→2→2。baseline PEの+1とIL deltaの+3をmetadataから確認し、fixture4件はCommit内容と一致する。

最終report SHA256: `2ac60d2eed0602dab567a960bfd8c1b2f34a0a03bb4f582f7450ac95fb37b717`。
[保存ZIP](../artifacts/w3/run-20261001-014139-736.zip)は26,048,736 bytes、SHA256 `2717421f5e909c658ea5526edbbd1432aad8a1fdf9954e43e1a1081edb30400e`。Build/log/report/画像/delta/独立監査を含み、SDK/cacheを含めない。

## Hosted CI

[CI run 36802347851](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36802347851)はCommit `4131fa4`で成功。Windows Server 2025 / build26100 / x64 / PowerShell7.6.6、SDK10.0.401/runtime10.0.12。外側18コマンド/5検査、W3内14コマンド/4検査。W1起動、W2各3155検査、Shader再現、CoreCLR更新/拒否、描画両Runtime buildを実行した。

[CI report](../artifacts/w3/github-run-36802347851/execution/report.json)、[独立監査](../artifacts/w3/github-run-36802347851/validation.json)。GPUはrequested=false/status=unverifiedで、hostedでの描画成功を主張しない。CI source72件・生成物144件・W3内109件のhash監査が成功、sourceはCommit blobと一致した。
ローカル/hostedのShader3組とW2 raw payloadは全byte一致。Reloadは各run内の生成物hash/実更新を検証し、跨runのdelta全byte一致を受入条件にしない。9生成物中fixture/baseline/ILの7件は同hash、metadata/PDB deltaの2件はhash差を観測した。差はmetadataの#GUID第3項目16byteとPDBの#Pdb冒頭17byteに限定され、原因は断定していない。両runで同じ+3実更新とHost状態維持を確認し、実行結果と生成物の来歴を別に記録する。

CI report SHA256: `079e03417301096a6360c4867573c0101364355d6c39af4710458b59bd1c9418`。
[保存ZIP](../artifacts/w3/github-run-36802347851.zip)は25,320,460 bytes、SHA256 `cfcac573c77746a7060af3a1c94b4e9d644869c31401b9a270297542a9b59c46`。GitHubのartifactは14日保存、取得したBuild/log/report/metadata/監査はローカルZIPへ保管する。リモート証拠の長期保管は未整備。

## 候補検証

[candidate report](../artifacts/w3/candidate-20261001-013445-923/report.json)。ソース未Commitの探索runで、sourceRevisionは前週の保存点。対応Commitの最終受入とは分ける。検証中に交換Shader来歴のmetadata条件を追加したため、このrunを最終script検証とは扱わない。

- 外側18コマンド/5検査とW3内16コマンド/9検査が成功。W1起動、W2の各3155数値検査・raw一致も維持。
- GPUはNVIDIA GeForce RTX 4070 Laptop GPU、API/loader 1.4.341、graphics queue0、追加extensionなし。system loader path/hash記録。validation layerは未検証。
- 各Runtime17検査、被覆13778画素、edge除外63372画素の幾何比較に差0。CPUは画像を描かず、GPU rawをPNGにlossless包装する。
- 初期RGBA hash `ba62d0ac9843964677732ab3ba523717ca044f95282a3a008bc08f8cefd62de5`、交換後/拒否後hash `93519f5acced42c8802c60e52c3d6d28f1516835cc2584f5fbbe6188130b1309`。同じGPUのCoreCLR/AOTで全byte一致。クロスPlatform描画決定性の認証ではない。
- Reloadは同一PID28144で `40→41→42→45→48→51→54`。ApplyUpdate1回、署名拒否/compile失敗はApplyUpdateなし。fixture4、baseline2、delta3の計9生成物と固定SDK Roslyn2DLLをhash管理。

## 再現

プロジェクトrootでPowerShell 7:

```powershell
pwsh -File .\eng\bootstrap.ps1
pwsh -File .\eng\bootstrap-shaders.ps1
pwsh -File .\eng\verify.ps1 -Gpu
```

新規`artifacts/w3/run-<UTC>/`へ保存する。`-Gpu`なしはW1/W2、Shader再現、CoreCLR更新、描画両Runtime buildまでを検証し、GPUを`unverified`にする。hosted CIはこのCPU経路を使う。clean sourceからの同一PC新規cloneは`eng/verify-clean.ps1 -Gpu`、現在W3では未実行。

## 残る境界

既存Shader資産の提供/移行試験、window/swapchain、validation layer、他GPU/CPU/OSの試験は未検証。CoreCLR任意編集・製品Epoch/ALC/状態移行・100回交換/リークはW22〜28。W2 ARM64 raw/性能比較は保留を維持する。W4はまだ着手していない。記録を更新するdoc-only Commit後も、検証対象のコード/Shader/lock/検証script/CI設定は`4131fa4`と同じ内容に維持する。
