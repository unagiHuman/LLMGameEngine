# 50Hzの補正収束・区間再試行ピーク

[結果・採否](../../plans/physics-rice-peak50-progress.md)／[比較契約](../../spec/physics-rice-peak50-v1.md)／[全集計](results.json)。基準`340197c`（通常数値`7d70d09`）。3案とも未採用で、通常コードへ自動適用しない。

- `observe.py`／`observe.patch`：純読取の全pair・鍋床整数oracleでpass0〜32の残差／移動Body数を記録。区間guardまでの成功／失敗trial時計も粗く記録する。118 long＝944B、新配列0。CollectTimings=trueが必要。一般synthetic極値の例外互換observerではない。
- `guards.py`／`guards.patch`：最初に拒否するpair／floor／bowlとpost-impulse／幅成長を区別。8event/Tick固定long、72 long＝576B＋bool、新配列0。速度証拠には使わない。
- `repair.py`／`repair.patch`：既存dirty配列とSphere未使用EndpointS欄で、不変endpointのno-op判定と元tests増分を再利用。pairRevisionで全失効し、補正pass・順・鍋走査は維持。追加配列／field0。
- `retry.py`／`retry.patch`：postguard失敗のAdaptiveだけ、無書込み間隔の同じbody／warm復元2回目を省く。coverage continue・最小幅拒否・非Adaptiveの元順を保持。追加配列／field0。`retry-fixtures.patch`は9条件の冪等性補題で、数値patchと別。
- `residual.py`／`residual.patch`：全Sphere solverで同一の鍋端点残差評価を2→1回にする。Capsuleは2端点を維持。追加配列／field0。
- `manage.py`：新source／製品を隔離しmanifest保存。runtimeは元typed consumer／Core binaryへpin。focused／別CPUも共通consumerと実測数値DLLを共有する。`run.py`は独立ABBA・原本全Save／公開work比較、`summarize.py`は読取集計だけ。

既存原本へ追記せず新root／rawを指定する。

```bash
export RICE_PEAK50_ROOT=/workspace/.cache/llmge-rice-peak50-NEW
export RICE_PEAK50_RAW=/workspace/LLMGameEngine/artifacts/physics-rice-peak50-NEW
python3 prototypes/physics-rice-peak50/manage.py prepare base
python3 prototypes/physics-rice-peak50/manage.py prepare observe
python3 prototypes/physics-rice-peak50/manage.py build observe runtime
python3 prototypes/physics-rice-peak50/run.py observe observe
python3 prototypes/physics-rice-peak50/manage.py prepare repair
python3 prototypes/physics-rice-peak50/manage.py build repair runtime
python3 prototypes/physics-rice-peak50/run.py measure repair
```

同じprepare／build／measureをretry／residualへ使う。guardsはprepare／build後`run.py observe guards`。生成patchは新RAWへ書き、保存patchを上書きしない。元W11二入力・基準製品は[前工程](../physics-rice-aligned50/README.md)のignored原本／cacheへ依存し、fresh cloneだけでは取得できない。SDKは`RICE_FIXED50_SDK`、PARENT元製品pathはmanage.py、入力pathはrun.pyに明示する。

focusedは`manage.py prepare focused`→`build focused focused`→`run.py focused focused --aligned50-fixtures`。各候補は`manage.py verify repair|retry|residual`で同一compiled consumerへ実測Physics／Coreをpinし、`run.py focused repair-verify --aligned50-fixtures`等で実行する。repairには`--adaptive-fixtures`／`--projection-fixtures`、residualには`--projection-fixtures`も実行済み。projectionは旧closest-point算術で、repairloop直接検査とは称さない。

CPU診断は`manage.py cpu cpu-base|cpu-repair|cpu-retry|cpu-residual`で以前の同一CPU consumer binaryと各実測数値DLLを組み合わせ、`run.py cpu repair|retry|residual`で各一度だけABBA。warm CPUは未採取の0なので集計しない。primaryとCPUと観測を混ぜない。

保存原本は`artifacts/physics-rice-peak50-cloud-20261015/`、source／製品は`/workspace/.cache/llmge-rice-peak50-20261015/`。SDK／package／DLL／rawはpushしない。Build／engineはroot直列。Linux managed CPU限定で、Windows可視／GPU／他Target／長期性能へ結果を拡張しない。
