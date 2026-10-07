# 物理Material

2026-10-07の依頼でMaterial27を実装した。[公開C#・命令](../spec/physics-materials-v27.md)を入口とする。原W37の反発、W38の摩擦／warm、W43のController、W44の完全保存／寿命、W47の制作Labに関係する。テスト制作に必要な対象確認で、全Physics Alpha・出荷完成の認証とは扱わない。

## 実装

PhysicsMaterialはQ32.32 rawの静止摩擦／動摩擦／反発と、摩擦／反発それぞれのcombineを持つ。摩擦0〜2・静止≧動・反発0〜1を検査する。Average／Minimum／Multiply／Maximumの順で大きいcombineを採用し、nearest-evenで対称合成する。Multiply摩擦は2へ飽和。未指定側はWorld値を継承し、双方未指定の接触は旧数値経路を維持する。

通常接触・sphere／shape／Mesh CCD、Joint付きCCD・Controller投影batchに行別係数を渡す。全累積無拘束接線proposalで静止円錐内をstick、外を動摩擦clipとする。warm検査は静止円錐上限。v19安定化の反発0制限を維持し、非zeroMaterialを拒否する。

WorldのWithMaterialChangesは同Tickの所有CAS候補。Sessionは完全ECS handleとnullable authoredのExpectedをqueue時／FIFO適用時に検査する。保留Materialは1寿命1件、構造FIFO64内。Body／Plane／Meshに設定し、削除でbindingを消す。形状／Joint変更では現存値を維持。同値no-opの全bytes、無関係warm／Sleepと全Joint warm、pose／速度／Tick／target／triggerを保持し、変更contactのwarmだけ破棄・実隣接Dynamic Islandをwakeする。

PHYMTL27は旧codecのglobal摩擦検査へ新cacheを流さず、旧完全numericをcold内包し、全cacheとMaterialを外側で現在pair係数に照合する。RIGSES27／CPLSES27は全保留材質・Actor input／XYZ床plan／Impulse／ECS／RNGを所有し、late失敗は旧版を保持する。Game PHYCGM27、Lab PHYLAB27、SDK9の27pairと明示wireへ接続。旧26以下のnumeric／codec／SDK pairは維持し、profile不一致は拒否する。

Consoleは選択Body／Plane／Mesh／Actor、Labは選択Actor支持体をIce／Grip／Bounce／World継承へ編集する。Inspectでauthored／effective／pendingと完全ownerを表示する。Controller作者input・幾何carryは従来契約で、Materialは実Rigid接触Impulseに作用する。

## 必要な確認

|対象|結果|
|---|---|
|numeric／Session／Game CPU|33項目passed、PID58196。combine全4種・優先／対称／丸め／飽和・範囲拒否、analytic stick／slide／bounce、実Plane接触とWorld μ0超過cache復元、shape／Mesh CCD反発、異種Joint摩擦・Controller投影行、v19反発拒否、変更支持の選択wake・非空warm選択破棄／無関係保持、no-op／CAS拒否、Body／terrain ID再利用、fullhandle／重複／late ECS・RNG／FIFO削除後CAS原子性、Restore、全pending保存・Replay・旧26保存bytes維持|
|別PID再開|2項目passed、PID69908。材質2件＋XYZ plan＋3Actor input＋Dynamic Impulseから8Tick、完全Game SHA256 `54828599e379e58371de656134d3efe62cea3a41b7bcb4103234bfe972ffa80a` exact一致|
|Lab CPU|6項目passed、PID61768。PHYLAB27、選択支持・保留fullhandle・次Tick・frame/HUD、Dynamic支持Bounce、Replay／Reset、candidate Capture失敗保持|
|生成SDK9・実Console GPU|13項目passed／19 controls、PID68448。選択Collider Material、次Tick・Actor／Dynamic保留保存Load／Replay・Plane設定、stale CAS旧state／image保持、Method Reload・failed Method保持・別PID exact Restart、継承Reset後の新logic|
|GPU回収|Runner PID8632／56180、Created＝Destroyed311／311、live0／allocation0、非poisoned、submitted27＋7＝completed27＋7|
|起動境界|11項目passed。生成SDKの16file checksum／新27・旧26pair、誤migrationと旧26SDKへの新profile準備前拒否、SDK CPU ready／Inspect、Scene false・stabilized true・旧26snapshotへの明示27拒否。起動PS3本のParserは別途error0|

Session／Sample／CLI／生成SDK／Console／Labのtargeted CoreCLR Buildは警告0・エラー0。LabのGPUは追加せず、Console一回で共通表示を確認した。全旧matrix／G5全suite・NativeAOT全面repeatは行っていない。

最初の検証report実装がreflection JSONのAOT analyzerで拒否されたためUtf8JsonWriterへ修正。CCD fixtureのBox半extent1/32が既存最小1/8外だったため最小内へ修正。Controller＋Hingeの直接push／回転床fixtureは既存clearance／normal residualで具体拒否した。閾値・反復上限は変更せず、遠方Actor＋静止Plane上の2球Ball Joint・異種摩擦の最小配置にして新投影行を確認した。拒否された一般配置を対応済みとは扱わない。起動probeの初回はhelper環境の `DOTNET_MODIFIABLE_ASSEMBLIES=debug` 不足を修正した。これらは短い要約に残し、失敗runの大きい重複記録は整理する。

所有CAS／profile封筒／旧wrapper境界とnumeric全経路を独立読み取りレビュー。空cacheの選択保持確認にならないよう、非空warmとJoint投影の2ケースだけを追加した。最終改行・文書整理では数値／GPU確認を反復しない。

再現入口はbuilt Sampleの `--verify-materials --output <new>`／`--resume-materials <pending.game> --output <new>`、Lab `--production-controller-only --controller-profile Material27 --scene-editing true`、Console `--verify --profile material27`。短い記録と再開用保存は `artifacts/material27/evidence`、整理結果は `artifacts/material27/summary.json`。

private Build／生成SDK／Shader／Method cache／重複logを132.29MiB削除し、12 evidence file／159,504bytes（約155.77KiB）と短いsummaryだけ保持した。共有tools／NuGet供給・旧証拠は保持。13組のSample Source／templateと両READMEの完全一致、HEAD同値行の元改行・新規Source LF、git diff --checkを確認した。

## 後続

Compound child／Mesh triangle別Material、異方性・転がり摩擦・粘性／速度依存係数、外部Material asset参照、自動Controller氷上移動は未実装。固定rosterの有限質量Actor、実行時roster、一般edge／corner支持と経路合成、長期64Hz／大規模性能も既存後続のまま。NativeAOT全制作・他CPU／Target・全旧回帰／CI／出荷受入は別。
