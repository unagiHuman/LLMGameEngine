# 50Hzの探索木・算術・接触準備・normal配置を個別比較

[結果と採否](../../plans/physics-rice-aligned50-candidates-progress.md)／[事前契約](../../spec/physics-rice-aligned50-candidates-v1.md)／[全cohort集計](results.json)。通常の基準は`f73f9fc`、数値は`7d70d09`。未採用の数値patchと観測patchは通常sourceへ自動適用しない。

- `impl.py`：私有copyへtree／early／layoutを個別適用。treeはpreorderのsubtree終端をLeft欄へ保存、earlyは6成分＋dtの非overflow guardでwarmを先に判定、layoutはWallVelocityだけを同slot cold配列へ分離する。
- `arithmetic.py`：cutoff／gapの独立数値変換と共通算術fixture。一般cutoffのsigned ceil・安全域／fallback、14Dの厳密定数除算を実装する。`--fixtures`のProbe patchは数値patchとは別。
- `layout_fixtures.py`：64B配置へ既存8fixtureのwall入力・oracle／比較を対応させる。cold値を比較から落とさず、旧88B期待2箇所だけ64Bへ変える。
- `Program.Candidates50Fixtures.cs`：tree144条件（Count1〜1000、全葉一意、refit、容量0/1/7/32768）とearly22条件（成功／失敗warm、不明slot、6成分域とdt境界、overflow）。全166caseのtrace hashを基準と直接比較する。`focused-v1.patch`は修正前の失敗fixtureへ戻す差分で、通常利用しない。
- `manage.py`：元236入力のfreeze、個別私有copy、offline Build、source／製品manifestを保持。runtimeは元Core／typed consumer binaryへ固定し、数値DLLだけを変える。focusedは共通consumer binaryに実測済みの数値DLLをpinし、layoutだけadapterを別Buildする。PhysicsのAOT互換解析は無効化しない。
- `run.py`：個別ABBA、別thread CPU診断、関連focused、early機会counter観測。全gzip Save・29統計／公開42・17・7を直接照合。cross-layoutだけNormalRowBytes88→64を明示例外とし、自己Replay／Loadは64を含む全項を照合する。
- `summarize.py`：原本から一次／CPU／counter観測を分けて集計する。p95はnearest rank。観測や別cohortの時間を一次利益へ混ぜない。

私有数値stageはbase／tree／cutoff／gap／early／layout、tree-v2はtree後にquery終端fieldを一度localへ読む変更。`tree-v2.patch`はtreeからの追加差分、`early-audit.patch`はearlyからの観測差分。ほかの数値patchは全てbaseから独立。追加配列はlayoutのGrainVector[32768]1本だけで、hot行から移した786,432Bと同量のcold payloadを追加する（総payload削減なし、headerのみ増）。treeは比較のため旧stack配列を残す。cutoff／gap／earlyは追加配列0。early-auditはprivate long3個＝24Bで、計測時間を速度証拠に使わない。

再実行は新しいroot／rawで行い、既存原本を上書きしない。

```bash
export RICE_CANDIDATES50_ROOT=/workspace/.cache/llmge-rice-aligned50-candidates-NEW
export RICE_CANDIDATES50_RAW=/workspace/LLMGameEngine/artifacts/physics-rice-aligned50-candidates-NEW
python3 prototypes/physics-rice-aligned50-candidates/manage.py prepare base
# 各modeを順に。tree-v2はtree作成後。
python3 prototypes/physics-rice-aligned50-candidates/manage.py prepare tree
python3 prototypes/physics-rice-aligned50-candidates/manage.py build tree runtime
python3 prototypes/physics-rice-aligned50-candidates/run.py measure tree
```

同じ3行をcutoff／gap／early／layout／tree-v2へ使う。生成patchは新RAWへ出力し、Git内の保存patchを上書きしない。元W11入力とbase製品は[前工程](../physics-rice-aligned50/README.md)のignored原本／cacheを使用する。fresh cloneだけではこれらを取得できない。SDKは`RICE_FIXED50_SDK`、通常製品の元pathはmanage.pyのPARENT／REFERENCE、入力pathはrun.pyで明示される。

focusedは`manage.py prepare base-focused-v2`→`build base-focused-v2 focused`、続いて`run.py focused base-focused-v2 --aligned50-fixtures`。tree／cutoff／gap／early／tree-v2は`manage.py verify <mode>`→`run.py focused <mode>-verify --aligned50-fixtures`で同一compiled consumerへ実測数値DLLをpinする。layoutは`prepare layout-focused-v2`→`build layout-focused-v2 focused`し、`run.py focused layout-focused-v2 --aligned50-fixtures`／`--adaptive-fixtures`／`--preparation-fixtures`／`--support-union-fixtures`を実行する。共通算術fixtureはcutoff9,924／gap57,732条件、旧codec／pose／guard／late拒否も元suiteを残す。

CPU診断は`manage.py cpu base|gap|early|layout`で以前の同一CPU consumer binaryと各実測数値DLLを組み合わせ、`run.py cpu gap|early|layout`で一度だけABBAを実行。warm CPUは未採取で0なので集計しない。一次をこの追加診断で置き換えない。`manage.py prepare early-audit`→`build early-audit runtime`→`run.py audit early-audit`は実省略件数の確認だけ。

Build／engineはrootが直列実行。全source／製品／失敗log／全Save列は新ignored `artifacts/physics-rice-aligned50-candidates-cloud-20261015/`、cacheは`/workspace/.cache/llmge-rice-aligned50-candidates-20261015/`。SDK／package／DLL／原本はpushしない。通常コードへの採否と性能限界は結果資料を参照する。Linux managed CPU限定で、Windows可視／GPUの検証へ拡張しない。
