# 米の接触Solverの改善結果

後続の持続manifold／warm start／Soft Stepは[明示v4の進捗](physics-rice-persistent-progress.md)へ。以下はv3製品と測定時点の履歴として保持する。

2026-10-10。明示CachedContacts v3の1,000粒384Tickは品質・再現・保存再開の確認を通過した。64Hzの15.625ms/Tickは未達で、全384Tickが超過している。[採用契約](../spec/physics-rice-contact-solver-v3.md)／[元prototypeの記録](physics-rice-progress.md)と区別する。

## 最終受理結果

[最終384Tick report](../artifacts/physics-rice-optimization/relax150-default-384/report.json)はCoreCLR既定実行、初期Tick0、warmup0、toss入力Tick128／256。物理6秒分を計算した。Step以外のSave／oracleは時間集計の外に置いた。

| 区間 | Tick数 | 平均ms | p95 ms | 最大ms | 15.625ms超過 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 初期落下 | 32 | 134.193 | 155.181 | 255.120 | 32 |
| pile | 96 | 123.114 | 151.728 | 164.019 | 96 |
| あおり・着地 | 256 | 145.486 | 355.589 | 409.021 | 256 |

独立全pair oracleの最大米間侵入は0.245087mm、Solver統計は0.248566mm。鍋／床はoracle0.062561mm、統計0.062408mm。流出最大0、microstep最大32、位置反復最大64、Tick全体再試行0だった。

`ReplayExact=true`（16Tick）、`LoadExact=true`（32Tick suffix）、`NegativeAndCopyChecks=true`。無効Axis・余剰保存byte、sweep拒否と遅い候補容量拒否の状態保持、平行／反平行／1LSB傾斜／交差／端点近傍の接触fixtureを含む。最終W03 Saveは96,032bytes、SHA256は`e3c54ec38209bcfad7aa1125023f6f476e401924533255bc2fa2a3286b393d82`。

## 採用範囲

局所microstep rollbackと切上げ移動境界、鍋2端点・平行米2点の法線ブロック、lazy normal／frictionとSoA、body Axis norm／pair kernelの再利用、厳密な端点shortcut、COM-onlyのSOR1.5と上限1/4 slopを採用した。4法線passと最終摩擦pass、fresh実Capsule guard、0.25mm上限を維持した。

旧constructorとW02 LoadはLegacyを保ち、Cachedは明示constructorかmode付きLoadで選ぶ。新modeの決定性と旧mode互換を別の契約として扱う。跨Tickのwarm状態・新たなdamping・Axis凍結は追加していない。

最終候補のanalyzer buildとLab製品`20261010-202603-4868c1`は警告0／error0。計測後に不要な制御分岐を整理し、公開定数の互換metadataを修正した。物理式の変更ではなく、384Tickを再実行する理由にはしない。LabのCore／Physics DLLは最終Probe製品と完全一致し、CLI cached4Tick／legacy1Tickを確認した。保存した最終製品からTick384→385の[再開smoke](../artifacts/physics-rice-optimization/final-product-smoke/report.json)も通過した。新製品のGPU試遊は再実行していない。

再Buildせず最新Labを起動する入口は次の通り。[製品・原本の記録](../artifacts/physics-rice-optimization/completion.json)と[整理記録](../artifacts/physics-rice-optimization/cleanup.json)を残し、この作業の私有Build cacheと重複出力を削除する。

```powershell
pwsh -File eng/physics-rice-lab.ps1 -Product artifacts/physics-rice-lab/product-20261010-202603-4868c1 -Grains 1000 -Solver cached -AutoToss
```

## 同条件の32Tick比較

同じ旧W02 Tick128を入力し、同一最終製品・通常CoreCLRのLegacy／Cachedを順に計測した。Cachedはmode付きLoadによる明示変換。平均は317.172→263.035msで17.07%減、両modeとも全32Tickが15.625msを超過した。

| mode | 平均ms | p95 ms | 最大ms | 原本 |
| --- | ---: | ---: | ---: | --- |
| Legacy | 317.172 | 462.935 | 483.199 | [report](../artifacts/physics-rice-optimization/final-legacy-toss-32/report.json) |
| Cached | 263.035 | 443.907 | 461.030 | [report](../artifacts/physics-rice-optimization/final-cached-toss-32/report.json) |

Legacy Saveは旧golden SHA256 `ae6109cbb49e755e05fe7026c9ec013a40eed133f7f83c3880a5dc5a16f40efd`と一致した。W02から変換したCachedのReplay16／Load32／negative・接触境界確認も通過した。旧mode互換と新mode内の再現を確認した結果であり、二つのmodeの軌道一致や384Tick全区間の改善率を示さない。

## 不採用の候補

| 候補 | 限定結果 | 判断・原本 |
| --- | --- | --- |
| 異なる隣接米のsingle rowを共有粒で2×2化・4pass | pile平均132.928ms | SOR1.25候補118.856msより悪化。[report](../artifacts/physics-rice-optimization/neighbor-block-fresh-128/report.json) |
| 同neighbor block・2pass | pile平均134.459ms | pass削減でも悪化。[report](../artifacts/physics-rice-optimization/neighbor-two-fresh-128/report.json) |
| 初期TGS単点／予測・support cull／角位置補正 | fresh残差で拒否した候補あり | 品質を緩めず不採用。[TGS](../artifacts/physics-rice-optimization/tgs-first-toss-4/report.json)／[support cull](../artifacts/physics-rice-optimization/support-cull-fresh-64/report.json)／[角補正](../artifacts/physics-rice-optimization/angular-projection-fresh-64/report.json) |

neighbor試作は[保存source](../artifacts/physics-rice-optimization/prototypes/neighbor-block.cs)へ残した。候補同士の短い性能比較を、最終384Tickの全区間改善率へ拡張しない。

## 残る作業

[受理済みv2の1,000粒](../artifacts/physics-rice/final-1000/report.json)の平均392.437／380.017／391.593msは別製品・別計測条件であり、最終v3との厳密なpaired比率ではない。初回Legacy測定は別試行と約3秒間重複したため、性能baselineから除外する。最終比較は逐次実行の新しい32Tick原本を用いる。

現在の位置反復・多いmicrostep・拘束準備と速度拘束の費用は残る。次の判断は必要な短いprofileで費用と収束を照合して行う。成功済み全suiteの再実行、NativeAOT／GPU hostの追加認証、他粒数の新mode確認は今回に含めない。
