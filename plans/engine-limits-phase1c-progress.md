# エンジン上限 第1段階C：Shader製品・保存・cache

2026-10-26。[作業指示書](engine-limits-phase1c-workorder.md)、[設計書5.3／7章](engine-limits-unity-parity.md)に基づく。公開契約は[render-device-budget-v1.md](../spec/render-device-budget-v1.md#第1段階cshader製品と保存予算)。

## 作業場所と結果

`engine` の `ff95dcbdc2f4bc171f16b9b1b7ca03cbef2a8372` から、cleanだった `artifacts/worktrees/engine-limits` で `codex/engine-limits-phase1c` を作成した。repository rootの指示書を同byteでコピーした。

明示DeviceBudgetのShader製品、DPV7／TPB3、Cook／driver cacheの予算と退役を追加した。旧preset、旧writer、既定、意味・hashの検査は維持する。大きい製品を新形式で保存し、別processで復元して実GPUへ渡せる。

今回の指示に従い、この短命branchへのcommitだけを行う。engineへのmerge、push、SDK公開は行わない。既存assetsやゲーム専用Source、公開SDKのcurrent.jsonを変更していない。

## 実装したもの

| 領域 | 変更 |
| --- | --- |
| Shader生成と製品 | Shader compiler、Post／Material／GBuffer／Lighting package、Cook、Reflection、SPIR-Vの容量をIR内のDeviceBudgetへ接続。旧IRは1MiB。IRのhash照合をparse前に維持し、file長を所有copy前に検査 |
| DPV7 | 80byteの明示予算header、Brotli、展開body SHA-256。Color／Material library／Deferredの3種。slot24／8等のresolverを正規番号・実在file参照へ切替。byte-plane変換の追加確保も検査 |
| 保存前後の安全 | 所有製品のサイズをcopy前に見積り、総量・乗算overflow・stream残量・path・enum・hash・未使用fileを検査。途中切断、圧縮爆弾、不完全展開、圧縮／展開後の余剰byteを拒否 |
| TPB3 | 新magic／versionと内側Probe契約1／2。外側と内包DPV7の予算を協調。既存SPB／SPVの独立予算、Cubeとreceiptの関連、原子的なProbe更新を維持 |
| cache | ShaderCookCacheBudget、DriverPipelineCacheBudget。profile／ABI／compilerとdevice identityをkeyへ含める。明示したbyte／件数で古いentryを退役。旧constructorの容量・既定は据置き |
| 親保存とCLI | base64＋JSON escapeの保守的見積りと親予算検査。親checkpoint／wireは増加なし。PipelineProbeのarchive読込入口、Shader CLIの入力予算検査、旧Console CLIの具体的な未接続診断を追加 |
| 検証と文書 | 常設の第1段階C fixture／script、旧DLLでもcompileできる保存互換reader、公開契約、本書、AGENTS要約 |

DPV7／TPB3のbyte表とAPI例は公開契約に記載する。保存側はPlanの明示入力N byteから保存N／展開N／file N／既知一時copy12Nを導く。読込側の上限は別に渡し、archiveに書かれた大きな要求だけでは増やさない。

`WorkingBytes` とcacheのbyte量は既知のpayload配列の予算であり、CLR object、JSON DOM、compiler／driver内部を含むprocess全heapや全VRAMの測定値ではない。Material Program8、Uniform／Texture ABI、IR入力2MiB、Native式4096文字等は今回拡張していない。

## 主要確認

正本はこのworktreeのartifacts。失敗runも保持し、結果を上書きしていない。

| 確認 | 結果・証拠 |
| --- | --- |
| 最終CoreCLR | [集約](../artifacts/phase1c-final-both/report.json)。C 46条件／6 teardown、既存保存代表200条件／24 teardown、A・B 75条件／8 teardownが成功。全teardownでlive／allocation0 |
| 最終NativeAOT | 同じ集約でC 46条件／6 teardown、保存代表200条件／24 teardown、A・B 75条件／8 teardownが成功。全teardownでlive／allocation0 |
| 対象Build | CoreCLRのPipelineProbeとCLIは警告0／エラー0。NativeAOT publish成功、warning／error診断なし。新しいreflection依存を導入していない |
| 1MiB超 | 実CookしたSource 1,256,118byte。Cook済みmoduleのfunctionに意味を変えないOpNopを加えた合成SPIR-V 1,200,000byteをpackage化。旧presetは生成Sourceの1MiB予算で拒否 |
| 新保存とGPU | 25種類、DPV7保存904,938byte・展開21,949,373byte。全製品・Planを往復し、別processのphysical hash一致。TPB3も保存943,782byteで往復。RTX4070 Laptopの16×16実GPUで独立定数参照0.25と一致 |
| 失敗時の保持 | 旧ownerと候補の重複中にnative予算で拒否。候補の部分確保を全回収し、旧revision／History／描画を保持 |
| cache | 別Cookerでdisk hit、compiler起動0。memory／diskの1entry退役後も返却済み製品を保持。driverの異なる予算は別key、同じ予算の再起動では読込byte数>0、保持1entryを確認 |
| 不正入力 | length／count破損、path、圧縮爆弾、途中切断、余剰byte、hash、要求予算超過、TPB block長破損を拒否。親checkpoint超過も拒否 |
| TPBの最終予算検査 | 外側と内包DPVの実展開量が重なる計算をwrite／read共通へ整理。[CoreCLR](../artifacts/phase1c-tpb-final-core-run/report.json)／[NativeAOT](../artifacts/phase1c-tpb-final-native-run/report.json)のC各46条件／6 teardownを再Build後に再確認し、全回収。旧形式とA・Bの処理は変更なし |
| 新旧DLLの互換 | [旧reader](../artifacts/phase1c-compat/final-old.json)と[新版DLL差替え](../artifacts/phase1c-compat/final-new.json)で25file、全結果同byte・拒否0。[集約](../artifacts/phase1c-compat/summary.json)。DPV1〜6、TPB1／2、SPB1／SPV1を含む |
| 新形式の旧版拒否 | [旧版実行結果](../artifacts/phase1c-compat/old-rejects-new.json)。DPV7はDEV_PIPELINE_SIZE、TPB3はPROBE_PIPELINE_SIZEで拒否。新版の予算なし入口もBUDGET_REQUIREDで拒否 |
| CLI | 新archiveの別process読込、Shader inspect成功。[旧Console入口](../artifacts/phase1c-edit/cli-check.json)は明示予算未接続を診断し、期待どおりexit1。CLIは私有offline Buildで警告0／エラー0 |

旧reader用fixtureは `artifacts/limits-final/build-CoreCLR` のA・B保存済みDLLでcompileした。同じ実行物へ今回のDLLを差し替えた。旧writerの現在読める保存表現を生成し、旧DLLでも読めることを確認した25fileには、DPV1×1、DPV2×1、DPV3×4、DPV4×1、DPV5×4、DPV6×1、TPB1×6、TPB2×4、SPB1×2、SPV1×1を含む。

既存のDPV1／DPV2の保存・GPU検査をそのまま呼び、Probeの既存保存・GPU・原子的更新の代表本体も使用した。Catalog全体のサイズ検査は別の失敗として保持し、保存の代表入口では呼ばない。Catalog側の許容値は緩めていない。

### roller v3の追加Cook

[結果](../artifacts/phase1c-roller/report.json)。保存済み `cook-roller3-shape/cook/cook-0005` の最大Geometry相当Computeを使用。元Source／製品は変更せず、専用IRコピーへDeviceBudgetと2MiBを明示して、今回のShader CLIからCookした。元SPIR-V 1,037,420byteに対し新製品1,037,404byte、diagnosticsなし。binary hashは異なるので同byteとは扱わない。Cookの通過確認であり、rollerの絵・GPU実行・洗い波の全bit保存・時間品質の再受入ではない。

### 測定の範囲

集約run（phase1c-final-both）のCoreCLRで25製品Cookは17,721.0015ms。大きいowned製品のrenderer準備9,115.215ms、16×16の初回GPU stage合計34.753ms、native現在量2,938,752byte。冷間cache、他のCPU作業との並行を含み、旧版との速度比較・全frame時間・ピークheap・60FPSの認定ではない。TPB見積り共通化後の[追加測定](../artifacts/phase1c-edit/tpb-final-summary.json)はCoreCLRでCook21,702.6608ms／準備10,560.122ms／stage25.228ms、NativeAOTでCook19,836.5805ms／準備13,683.109ms／stage41.089ms。同じbyte規模でもcache・clock・CPU負荷の条件は揃えておらず、Runtime間の速度比にはしない。

## 保持した失敗と未確認

- `phase1c-run-v1` はShader compiler内に残っていた生成Source1MiB検査を検出。DeviceBudgetへ接続後に再確認した。
- `phase1c-run-v2` は多数Native呼出しのSlang stack overflow。既存の明示 `OutlineComputeValidation`／`OutlineComputeNativeFunctions` を使う容量fixtureへ修正した。任意の巨大Shaderを安全にCookできるという認定ではない。timeoutは延長していない。
- `phase1c-run-v3` は往復後のpackage pathをそのまま比べたfixture誤り。保存参照と製品hashの対応で比較し直した。
- `phase1c-focused-v1` はfixtureの宣言量超過。短い明示Source spanへ変更し、同じ入力予算内に収めた。
- `phase1c-run-v7` はIRをhash前にparseすることで既存の不正入力診断順が変わったことを検出。hashをparse前へ戻し、旧保存検査を再確認した。
- `phase1c-final-core-v1` はfixtureでDPV6のつもりがDPV2を生成。既存Extended presetの圧縮条件を明示して訂正した。
- `phase1c-final-core-v2` は旧owner保持fixtureに必要な9資源Shaderを渡していなかった。正しい組合せで再確認した。productionのsample検査を緩めていない。
- Catalogを含む既存Probe wrapperは `catalog-version-bounded` で停止。実際はregistry全体の32KiB期待値に関する既存問題であり、schema番号だけの問題ではない。保存代表本体の200条件と分けて扱う。
- 初期に選んだ古い保存物の一部は、基点DLLでも `MATERIAL_PACKAGE_SOURCE` で拒否された。今回の退行として数えず、古い生成Sourceの一般互換を解決済みともしない。
- CLIのlocked restoreは基点のlockにあるSdkGenerator依存不一致で失敗。追跡lockを変更せず、既存方針の私有offline restore／出力を使い、警告0／エラー0とCLI診断を確認した。

未確認はWebGPU／他OS、driverの長期churnとメモリ逼迫、任意の大規模Shaderのcompiler耐性、process全体のピークheap、Console／Liveの新encoding、SourceなしSDK配布、一般画質・時間品質・安定60FPS。旧fixtureの成功をこれらの認証へ広げない。

## 第1段階Dへの申し送りとmerge判断

1. Catalogの旧preset表記・schema表示と全体サイズfixtureを整理する。今回の保存予算APIを公開例へ接続する。
2. Console／Liveの親asset encodingとcheckpoint／wireへ明示予算を通す。親の上限だけを上げず、今回のbase64／JSON見積りを使う。
3. SDK generator・SourceなしSDK・Webの公開経路へ新API／保存形式を接続する。公開SDKは今回更新していない。
4. 制作側でShader／Plan／cacheの予算を明示し、実機の能力・所有メモリと区別して診断する。IR2MiBやMaterial実ABI等の残る包絡は別工程で扱う。

mergeの判断材料は、新しいbyte形式とpublic APIを追加する一方で既定・旧writerを維持した点、旧25保存物の新旧一致、1MiB／8MiB／slot24超のGPU経路と拒否時の回収を確認した点、公開SDK／Console統合と全Targetの確認を残す点である。ゲーム専用変更は含まない。今回のbranchへのcommitを確認し、統合・push・SDK公開はユーザーの別判断とする。

再実行例：

```powershell
pwsh -NoProfile -File eng/verify-engine-limits-phase1c.ps1 `
  -OutputDirectory artifacts/phase1c-new-run -Gpu -Runtime Both `
  -ShaderDirectory artifacts/limits-shaders-v1/a `
  -ProbeInputs C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/static-probe-visibility/integration-core-v3/probe-visibility
```

`ProbeInputs` は既存の固定SPB／SPV4fileを使う任意のTPB2代表追加である。未指定でもTPB1、DPV7／TPB3、旧DPV1〜6、A・B境界を確認する。旧形式の新旧DLL比較には `eng/fixtures/EngineLimitsArchiveCompatibility.cs` を使う。
