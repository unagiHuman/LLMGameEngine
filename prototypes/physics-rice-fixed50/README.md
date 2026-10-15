# 固定50Hzの実測再現

[実装・実測](../../plans/physics-rice-fixed50-progress.md)／[契約](../../spec/physics-rice-fixed50-v1.md)／[集計・hash](results.json)／[公開CPU Probe](../../tests/Engine.Physics.RiceFixedStep.Probe/README.md)。50Hzへの変更は機能変更であり、同じ軌跡・同じ仕事量の最適化率とは扱わない。

1. `build.py freeze v1`でCore／Physics／RiceProbe／RiceLab／新CPU Probeと固定loop・Lab共有sourceをprivate directoryへ複製し、235入力（227 C#／8設定）のSHAを凍結する。
2. `build.py build v1 runtime`、`build.py build v1 focused`、`build.py build v1 lab`を順番に実行する。SDK10.0.401、cached offline restore、managed Linuxを使う。Labだけ受理済みCloud setupのRendering DLLを再利用する。3製品の数値Physics DLLは同じSHA。
3. `run.py prepare v1`で時計／pose／codec／拒否とaccumulatorのfocused、fresh1,000粒の50/64Hz各4秒seed、Lab headless生成／Load／不一致拒否、通常Probe matchedを確認する。
4. `run.py measure v1`で64a→50a→50b→64bの各first/second、計8独立processを測る。半秒warm→元入力再Load→半秒測定、profile=false。各自Replay全窓／中間Load、同rate反復全Save gzip／29統計・公開work42/17/7を確認する。
5. 旧scanの元二W09とnext工程の`final-on-a-first|second` report／全Save gzipが利用できる場合は、`run.py compatibility v1`で追加2processを実行し、旧64Hz原本との厳密比較を行う。今回の初稿driverではこの2本をmeasureの末尾で続けて実行したが、再現scriptでは原本依存を分けた。数値製品と実行commandは同じ。
6. 全原本が揃っている場合、`summarize.py`で集計する。原本を上書きせず、新しいROOT／RAWを使う。全Build・engine実行は直列。

`RICE_FIXED50_ROOT`／`RICE_FIXED50_RAW`／`RICE_FIXED50_SDK`で実行先を変更でき、Lab参照は`RICE_FIXED50_RENDER`で変更できる。SDK／cache／Rendering製品はこのprototypeに同梱しない。対象C#変更後は別名で凍結・Buildし、既存計測製品へ上書きしない。

今回の原本はignored `artifacts/physics-rice-fixed50-cloud-20261015/`、private snapshotは`/workspace/.cache/llmge-rice-fixed50-20261015/v1/`。fresh cloneでも公開Probeの新規seed・実測は可能だが、旧原本とのbyte比較にはignored旧原本が別途必要。旧64Hz保存は読み込めるが、W10を旧製品で読むことは保証しない。Windows可視描画・GPU・NativeAOT・他Target・長期50Hzは未実行。
