# 米の持続接触Solverの実装結果

2026-10-10。基盤変更の第一段階として、明示`PersistentContacts` v4へ持続manifold、跨Tick warm start、Soft Stepを実装した。[契約](../spec/physics-rice-persistent-solver-v4.md)／[旧v3](physics-rice-contact-progress.md)。1,000粒の6秒・あおり二回は品質と再現の確認を通過したが、実時間64Hzは未達。Lab／Probeの既定cachedは維持する。

## 実装範囲

接触をBody／featureと局所parameterで保持し、相対COM・Axis変化で再生成する。二点支持の法線block、Soft Stepの2biased passと積分後のhard relaxation、必要時だけの慣性／摩擦準備を追加した。前回dtに応じた法線・摩擦Impulseのwarm startと、その完全なW04保存を実装した。

非接触候補にも、任意の分離軸の投影下界を保持する。相対COMとAxisの変化が保守的な分離margin内ならClosestを省く。Closestの精度へ依存しない証明で、共通並進を相殺し、pair配列のrevisionで失効させる。これは保存不要のderived scratchである。

鍋との同方向移動を速度の足算だけで細分化していたため、v4では絶対粒速度と鍋に対する相対速度・回転上界の大きい方を使う。米同士／床のabsolute移動境界、既存の角pose丸め余裕、並進の追加4raw、Impulse後の再検査を保つ。高速粒に合わせたWorld全体の細分化はまだ残る。局所CCDを実装したとは扱わない。

旧constructor／ContractId／W02／W03と一般Rigid Worldを維持する。W04はcontact172bytes、最大32,768contact／6MiB。旧保存上限100,000bytesは変更しない。private velocity配列はv4の接触容量に合わせ、旧modeの配列容量を維持した。

## 最終の6秒確認

[最終v2 report](../artifacts/physics-rice-persistent/final-v2-1000-384/report.json)は限定Windows x64 CoreCLR、Release、初期Tick0、warmup0、1,000粒384Tick、toss入力Tick128／256、profile有効。Stepだけを計測し、Save・replay・独立oracleを含めない。

| 区間 | Tick数 | 平均ms | p95 ms | 最大ms | 15.625ms超過 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 初期落下 | 32 | 115.632 | 156.401 | 262.066 | 32 |
| pile | 96 | 102.487 | 115.249 | 141.166 | 96 |
| あおり・着地 | 256 | 112.901 | 227.972 | 287.186 | 256 |

全384Tickでfresh幾何を受理した。米間侵入最大は内部統計0.248718mm、32Tickごとの独立全pair oracle0.248550mm。鍋／床は内部統計0.233612mm、標本oracle0.0000477mm。標本oracleの最大を全Tick最大へ読み替えない。流出最大0、microstep最大19、終端COM repair最大32pass。

`ReplayExact=true`（初期16Tick）、`LoadExact=true`（Tick128から32Tick suffix）、`NegativeAndCopyChecks=true`。有限segmentの平行・反平行・1LSB傾斜・交差・端点近傍、正Impulseを含むW04再開、mode変換、破損warm情報の拒否と拒否時の状態保持も確認した。最終Saveは1,212,324bytes、SHA256は`76f53275c422b5b24b518976802f0cfe8dbe212b51aaa92de372dc3bd5696cf4`。

位相平均は準備38.129ms、速度拘束41.064ms、位置repair21.101ms、fresh幾何5.397ms。跨Tick状態を持つ土台はできたが、全microstepの拘束準備と密集pileのrepairがまだ主費用である。旧v3の別製品・別軌道の6秒結果と、純粋な同条件改善率として比較しない。

## 同じ保存点からの32Tick比較

同一最終製品で、旧W02のTick128保存を入力し、Legacy／Cached／Persistentを順に実行した。profileは無効、warmup0、tossは絶対Tick128。新modeはwarmなしの明示変換で始める。Cached→Persistentの平均は264.914→186.672ms、29.53%減。ただし全32Tickが15.625msを超えている。

| mode | 平均ms | p95 ms | 最大ms | 原本 |
| --- | ---: | ---: | ---: | --- |
| Legacy | 313.725 | 451.427 | 479.523 | [report](../artifacts/physics-rice-persistent/final-legacy-toss-32/report.json) |
| Cached | 264.914 | 457.076 | 466.871 | [report](../artifacts/physics-rice-persistent/final-cached-toss-32/report.json) |
| Persistent | 186.672 | 287.347 | 395.370 | [report](../artifacts/physics-rice-persistent/final-persistent-toss-32/report.json) |

Legacy最終Saveは旧golden `ae6109cbb49e755e05fe7026c9ec013a40eed133f7f83c3880a5dc5a16f40efd`と一致。Persistentは再実行16／Load32／negativeを通過した。比較は同じ初期Bodyと入力を持つ異なるSolverであり、軌道の数値一致や6秒全区間の29.53%改善を要求・証明するものではない。

## Labと保存・整理

最終Probe buildは警告0／error0。Lab製品`20261010-220721-383e16`も警告0／error0で、検証済みCore／Physics DLLをbyte一致で再利用した。W04のTick384→388再開と既定cached4TickのCPU CLIを確認。実GPUの描画・録画は今回再実行していない。

以下は物理checkoutでの起動入口。再Buildは不要。

```powershell
pwsh -File eng/physics-rice-lab.ps1 -Product artifacts/physics-rice-lab/product-20261010-220721-383e16 -Grains 1000 -Solver persistent -AutoToss
```

[製品・対象Source](../artifacts/physics-rice-persistent/product.json)／[結果・次工程](../artifacts/physics-rice-persistent/completion.json)／[整理記録](../artifacts/physics-rice-persistent/cleanup.json)を保存する。試行report、最終warm保存、Tick139失敗の再現保存と最新Labだけを残し、私有build／重複試行Snapshot／旧Lab製品を回収する。共有dotnet／packages・受理済みRendering製品と過去の小原本は保つ。

## 試行と修正

- 初回[whole-toss-8](../artifacts/physics-rice-persistent/whole-toss-8/report.json)は品質passでも平均471.218ms、最大32分割。全`SegmentRetries=0`で、Impulse後の不安定再試行よりもincomingの移動境界が細分化の原因だった。
- [common-toss-8](../artifacts/physics-rice-persistent/common-toss-8/report.json)と[separation-toss-8](../artifacts/physics-rice-persistent/separation-toss-8/report.json)は同じW02 Tick128の8Tick、最終Save SHAが双方`6f0140b7c457ed056278c33ceb2bfe246a252833eb5f3e69e51d56f143da2935`。分離証明を加えるとmanifold再生成最大163,602→26,007、pair tests253,695→38,939。短いcold実行の時間差を長期改善率へ拡張しない。
- 最初の[384Tick試行](../artifacts/physics-rice-persistent/final-1000-384/report.json)はTick139で摩擦Snapshot境界により拒否した。Q16 scaleの二段nearest-even丸めが、大きいImpulseでCoulomb円をわずかに広げていた。signed Int128の分子を長さ上界で直接除算し、ゼロ方向の切捨てで円内を保証した。旧上限とLoad検証の4raw余裕を広げない。
- その受理済みTick138からの[回帰2Tick](../artifacts/physics-rice-persistent/friction-regression-2/report.json)は拒否を解消し、再実行／Load／negative確認もpass。その後の修正版6秒が上記最終結果である。失敗原本と再現Snapshotは保持する。

## 次の基盤変更

1. 高速粒・接触近傍だけの予測／CCDと局所細分化を実装し、全1,000粒のmicrostep反復を減らす。candidate coverageと床／鍋の通過防止を相対運動で証明する。
2. contact準備をTick単位へ寄せ、substepは局所anchorとgap更新を中心にする。連続するsoft pass間の同じblock行列も再利用する。
3. 書込Bodyが競合しない拘束batchを固定順で構成してJobsへ渡す。worker数による決定性・warm保存を保つ。
4. 密集pileの終端COM repairへの依存を減らす。上限や位置誤差を緩めて速度を達成しない。

一般ECS／SDK統合、NativeAOT、GPU込みhost64Hz、他CPU／他Target、長時間・正式出荷受入は今回の確認に含めない。成功済み6秒を無変更で再実行しない。以後は対象変更の短い比較へ絞る。
