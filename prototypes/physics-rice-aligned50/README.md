# 50Hz鍋動作・境界分割削減の再現

[実装・採否・実測](../../plans/physics-rice-aligned50-progress.md)／[契約](../../spec/physics-rice-aligned50-v1.md)／[全cohort集計](results.json)。新整数Tick authorとW11を採用し、全体速度利益は未確認。半Tick上限は未採用。

1. 親`546f1a9`の前工程fixed50を別checkoutで再現するか、private `llmge-rice-fixed50-20261015/v1`と元`physics-rice-fixed50-cloud-20261015`を再利用する。基準のsource／数値DLL・W10 seed／全Save gzipが必要。現checkoutを別branchへ切り替えない。
2. `build.py freeze candidate`→`build.py build candidate runtime`／`focused`／`lab`を直列で実行する。前工程builderを再利用し、236入力（228 C#／8設定）を凍結する。runtime consumer C#／csprojは親とbyte一致する。
3. `run.py prepare candidate`で新／旧focused、fresh新authorの4秒seed、Lab4構成・profile不一致拒否、両profile matchedを確認。firstのW10／W11はヘッダとprofile以外の全byteが一致することを確認する。secondは異軌跡として扱う。
4. `run.py measure candidate`で旧／新の二製品を独立ABBA、各first／secondの半秒warm→元保存再Load→半秒測定、profile=falseで比較する。各自Replay／中間Load、同profile反復の全Save gzip／29統計・公開work42／17／7を厳密比較する。異profile間の保存一致は要求しない。
5. `run.py compatibility candidate`で旧W10／64各二窓を新製品で実行し、旧原本の全保存・数値・公開workへ直接照合する。
6. 時間利益が不安定だったため、`build-cpu.py`で別CPU consumerを一度だけBuildした。既存ComparisonのLinux x64 thread CPU時計を再利用し、同じexecutableへ旧／新の元Core／Physics DLLだけを配置する。数値sourceの再Buildはしない。`run.py cpu candidate`で別8reportを採り、全保存・仕事量が一次比較と一致することを確認する。warm CPUの0は未計測。CPUと壁時計の近傍時計費を含む診断で、一次時間へ混ぜない。
7. 最終投影増への追加案として`prepare-cap.py freeze`→`build.py build cap runtime`→`prepare-cap.py products`→`run.py cap-prepare cap`→`run.py cap-measure cap`を実行した。`cap.patch`は元candidateへの1箇所の追加のみ。新しい数値DLLと、変更していないfocused／Lab consumerを使う。品質と投影減少は確認したが速度不安定で見送り。通常sourceへ適用しない。未採用なのでcapの追加旧互換matrixやfinal-measureは実行していない。
8. `summarize.py`で28reportの全結果・hashを集計する。原本を上書きせず、新しい実行先を使う。Build／engineは全て直列。

ROOT／RAWは`RICE_ALIGNED50_ROOT`／`RICE_ALIGNED50_RAW`、SDK／Lab参照製品は前工程と同じ`RICE_FIXED50_SDK`／`RICE_FIXED50_RENDER`で変更できる。基準BASEと旧原本OLDは各scriptに明示した参照先を変更する。Cloud既定はprivate `/workspace/.cache/llmge-rice-aligned50-20261015/`、ignored `artifacts/physics-rice-aligned50-cloud-20261015/`。

SDK／cache／数値DLL／Rendering製品／測定原本は同梱しない。fresh cloneの公開CPU Probeは新規Aligned seedを生成できるが、旧原本との厳密照合には基準製品／保存列が必要。別cohortの時間や率を合算せず、hypotheticalな境界下限と実受理Substeps、最終投影PositionIterationsとPositionRepairsを区別する。Windows描画／GPU／他Target・長期50Hzの認証ではない。
