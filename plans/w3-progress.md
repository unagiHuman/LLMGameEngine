# W3 描画・Reload成立性の進捗

更新日: 2026-10-01（日本時間）。ユーザーの「W3へ進んでOK」で着手。Windowsを先行し、他Targetは未検証とする。

## 現在の受入

Windows候補の実GPU描画・Shader交換・CoreCLRメソッド更新を確認した。対応Commitでの最終runとhosted CIの保存は作業中。W3は成立性試験で、製品Renderer/Reloadの完成ではない。正式な数値形式・初期Backend採否はW4。

|W3項目|実装・状態|
|---|---|
|C# Vulkan三角形|Silk.NET.Vulkan 2.23.0、256×256 RGBA8_UNORM offscreen、GPU readbackをPNG/raw保存。CoreCLRとNativeAOTで成功|
|Shader再現ビルド|Slang 2026.19 archive/hash固定。3つのstage生成物を別フォルダへ2回compile、全byte一致。無効sourceをcompile診断して拒否|
|Shader差し替え|同じRendererで新pipeline作成→GPU完了→交換→旧pipeline破棄。RenderEpoch 1→2、青→橙の実画像変化|
|失敗Shader|壊れたSPIR-Vをdriverへ渡す前に拒否。旧pipelineで再描画し、全RGBA一致・epoch2維持|
|CoreCLRコード更新|実metadata/IL/PDB deltaをApplyUpdate。同一process/delegateで+1→+3へ変更、Host state42保持|
|非対応コード変更|署名変更をW3RELOAD001、compile失敗をCS1525で適用前に拒否。+3の継続実行を確認|
|既存Shader資産|現repoに移行対象なし、ユーザーへpathを確認中。新規canaryの成功と区別する|
|他Platform/CPU・window|未検証。window/swapchain、Metal/OpenXR/Android/Questを成功扱いにしない|

受入条件は実行前に[W3試作仕様](../spec/rendering-reload-prototype.md)へ記録した。判断の理由・NativeAOT loader修正は[ADR 0003](../adr/0003-w3-vulkan-and-reload-feasibility.md)。原計画書は変更していない。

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

既存Shader資産の提供/移行試験、window/swapchain、validation layer、他GPU/CPU/OSの試験は未検証。CoreCLR任意編集・製品Epoch/ALC/状態移行・100回交換/リークはW22〜28。W2 ARM64 raw/性能比較は保留を維持する。W4はまだ着手していない。
