# Console Texture v2の統合進捗

作成日: 2026-10-03。通常開発の主要経路確認。事前範囲は[専用仕様](../spec/development-texture-v2.md)。今回の変更はWindows x64先行の旧固定描画Consoleにnearest Texture2Dを交換・保存する経路であり、MaterialShaderPackageをこのConsoleへ接続したものではない。

`DevelopmentSession`のVisualにtexture EncodingVersion 2を許可し、Gravity GateとSDK v2の`DevelopmentPresentation`へ`ForwardTexturePayload.Apply`を接続した。新しいTextureは完全Snapshotへpayloadとhash・extent/filter/address/mip設定を保持し、旧1texel v1の読み取りを残す。SDK生成用Presentation templateにも同じ経路を反映した。公開CLI、既存保存形式、1asset 1MiBと要求／返信／完全Snapshotの4MiB予算は維持する。

CPU専用`DevelopmentTextureSuite`とConsoleの`--texture-probe`を追加した。前者はPrepare／Visual交換／完全Snapshotの復元と公開コピー隔離、不正候補の拒否を確認する。後者は実Runnerで3×5 RGBA8 nearest/repeat/mip Textureを交換し、binary Color Preview→Pause／完全Capture→別processの完全Snapshot復元→同じTick継続の全State・Color同値と失敗時保持を確認する。GPU資源の終了証拠は各Runnerの`renderer-dispose.json`で確認する。

## 確認

専用入口:

```powershell
pwsh -NoProfile -File eng/verify-development-textures.ps1 -OutputDirectory artifacts/development-console/texture-v2-new -Gpu -SdkV2
```

`-Gpu`省略時は実GPUを未確認として記録する。CoreCLR／NativeAOT SampleのCPU検査とConsole Buildを行い、`-SdkV2`は実SDK v2生成とCoreCLR Build、指定時は同じGPU経路を追加する。全packageは既存lockで復元し、新規生成ゲームだけ初回lockを作る。ネットワーク隔離環境でNuGet auditは未確認、`NuGetAudit=false`で既存package hash／versionの固定を保持する。

最初の[texture-v2-cpu-v1](../artifacts/development-console/texture-v2-cpu-v1/report.json)は標準プロジェクトの既存lockに対するRestoreのAOT指定不一致で停止。lockを変更せずRestoreを既存方式へ修正した。[texture-v2-cpu-v2](../artifacts/development-console/texture-v2-cpu-v2/report.json)はCoreCLR CPU15検査が通った後、別作業との共有Rendering PDB並行BuildのCS2012で停止した。両失敗runは保持し、以後Build／GPUを排他で実行する。

最終の[texture-v2-main-v3](../artifacts/development-console/texture-v2-main-v3/report.json)は、次の主要経路に成功した。24 commands、script45検査に失敗0。

| 経路 | 検査 | 実GPU | Renderer終了 |
|---|---:|---|---|
| Sample CoreCLR CPU | 15 | 使用なし | Renderer未作成 |
| Sample NativeAOT CPU | 15 | 使用なし | Renderer未作成 |
| Sample CoreCLR Console | 20 | 実行 | 2 Renderer、live0/allocation0 |
| Sample NativeAOT Console | 20 | 実行 | 2 Renderer、live0/allocation0 |
| SDK v2生成ゲーム CoreCLR Console | 20 | 実行 | 2 Renderer、live0/allocation0 |

3つの実GPU経路とも、7TickのTexture v2 Previewから完全Captureを取得し、別Runnerへ135,096bytesの完全Snapshotを復元して9Tick継続した。全Stateの正規JSONとColor hashが元／復元先で一致し、preview-colorはColorだけ1copy、submitted/completed serialの一致を実Readback証拠で確認した。各peerは別PIDで、同じBuild productsをcache再利用して起動した。malformed／stale／linear拒否後の完全State・Color・元PIDとcapture再利用も成功。

計6 Rendererはcreated/destroyedがそれぞれ101/101または93/93、live0/allocation0、poisoned=false、deviceWaitIdleResult=0で通常終了した。Native samplerを含む今回の追跡対象資源を回収した。公開Textureはnearest/repeatと非正方形extent／mipを保持し、古いv1 Snapshotとcaller/public copiesの隔離を確認した。SDKの実生成Sourceに変更済みPresentationが出力され、そのゲームで同じConsole経路が通過した。

今回のSourceは未commitの共有working tree。CPUの対象Source一覧はrun内`source-files.json`、実ConsoleのBuild/source/products識別と別PIDは各GPU caseのreceipt、products-manifest、launchとreportに保存した。日常確認として主要経路を確認済みであり、新規clone／CIを結んだ正式受入とは扱わない。

## 次の依存・制約

旧固定Shaderは手動sRGB decodeを使うため、Texture v2のlinear filteringは`TEXTURE_LINEAR_REQUIRES_SRGB_SHADER`で拒否し旧State／Rendererを保持する。MaterialShaderPackage経路のhardware sRGB decodeとfilter対応は別のRenderer APIとして扱う。新Pipelineのextent／Post／Material Package／完全Snapshotを既存Consoleへ接続する作業は残る。

Native UIの人間操作、表示FPS／物理Present、長時間、無期限history、SDK v2 NativeAOT、全旧回帰、新規clone、hosted CI、正式保存点、他Targetは今回確認していない。既存の未達性能予算と未確認Targetをこの局所確認で認証済みにしない。
