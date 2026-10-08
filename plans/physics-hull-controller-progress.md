# Controller・Compound Hullの進捗

2026-10-08。「Controller対応・CompoundのHull」へ対応。ブランチ`codex/physics-controller-next`、親保存Sourceは`a6278821d25ea3c6189b25ab83905e60aa904f43`。計画索引、長期9.3／9.4、W34／W43を確認し、[単体Hull29](physics-convex-hull-progress.md)の続きとして実装した。公開範囲と使用例は[Controller・Compound Hull v30](../spec/physics-hull-controller-v30.md)。

## 実装した範囲

- flat Compoundの1〜8子へCook済みHullを追加。全tensor／parallel axis、実子Query・接触・子ID、Plane／静的Mesh・限定CCD・Material／Sleep warm保存へ接続。
- Coupled26／Material27／Joint28のCapsule Actorが、静的Hullの障害物・walkable面、並進kinematic床、角速度0のDynamic支持と動的Hull・Joint応答を使う。
- 全頂点／子定義の支持witnessとowned pending生成、原子失敗保持、sticky CPLSES30、PHYCVX30／PHYCGM30／PHYLAB30を追加。旧primitive保存と単体PHYCVX29を維持。
- Game／source SDK9の完全Body命令、現在契約Inspect、host Load／PrepareCode／Replayへ接続。host ContractはScene編集前後で固定する。
- 可視Labの`Hull + Pair`、実Hull face／Trigger edge／子local pose、通常Save／Load／Replayを追加。Hullにprimitive編集を適用しない。

Actorはidentity直立kinematic Capsuleのまま。Hullの角速度付きkinematic床と回転する現在支持体は具体コードで拒否する。旧16／17／18／23／24／25 profile、一般回転Hull支持、有限質量Actor、roster変更、汎用頂点編集UIは今回拡張しない。

## 必要な対象検証

Windows x64 CoreCLRへ限定した。最終結果は[簡易記録](../artifacts/hull-controller/summary.json)。

|確認|結果|
|---|---|
|Controller／Compound／Game／host|46項目成功。実面支持／側面clip／Compound gap・子ID、並進carry、有限mass Dynamic支持、Capsule push／Joint warm再開、同寸法異頂点witness、回転拒否・後段ECS/RNG失敗の全保持、旧保存／new sticky／history128Tick交代、host Load／PrepareCode／Replayを確認|
|Compound numeric|上記46に含む。解析tensor／回転子・parallel axis、Body／Plane／Mesh接触、Query、32m/sと8m/s Plane面CCD、Material／Sleep warm全bytes再開、新旧decoderと範囲を確認|
|別プロセスGame再開|2項目成功。producer PID29116／consumer PID61016、完全warmから8Tickの全bytes一致|
|生成source SDK9|7項目成功。完全Compound Hull命令、host Load／PrepareCode、Entity Query／全geometry、実子Mesh、Replayを確認|
|Lab CPU|4項目成功。pending30 Save／Load、唯一Tick、実3Hull Mesh、通常Replay|
|実可視Vulkan Lab|4項目成功。実Win32 buttonで生成・pending Save／Load・8Step・Replay、実画像、通常close／GPU回収|

対象計63項目。最終Sample／Lab／SDK consumer／GeneratorのBuildは警告0・エラー0。Sample／Lab／生成SDKの`Engine.Physics.dll`は同じSHA256 `e215f5f47b0f1ecd7a1d29cb7741d748b14a7070105171e27f736975d6c18116`。Labは13frame、Vulkan Created=Destroyed=412、live0／allocationBytes0、submitted=completed=33、poisoned=false。表示はVulkan Color readbackをWin32へ表示する既存Lab方式。

source SDKのhost処理をCPUで確認し、実GPUはLabで確認した。新SDKの実Console UI／Runner Compile・Restart全matrixは今回実行していない。NativeAOT／ARM64／全旧回帰／長期性能／64Hz／CI／出荷認証は追加していない。cached restoreは既存NuGet供給を使い、共有lock／依存を変更せずauditはオフライン省略。

## 修正した境界

Compound Hull CCDの事前rank3縮約が一方の子の接触点だけを残し、32m/sで角速度、8m/sで法線残差へ達した。新CompoundHull30だけで全法線行を既存unilateral active-setへ渡し、両衝突を成功させた。行数・反復・残差・速度のguardは緩めていない。

平坦HullのController probeがGJK停滞したため、有限face／edge／vertexの上界と独立support planeの下界をController30へ追加した。既存1024raw guard／Advance proofを維持し、公開Query／単体Hull29 sweepを変更していない。

初期fixtureのAPI名と履歴checkpoint交代Tickの期待を修正した。履歴2window仕様は変更しない。Hull利用でGame.Contractが変わる案はhost候補検査に合わないため、固定host契約と現在numeric契約のInspectを分け、実DevelopmentOwnerと生成SDKで確認した。初期失敗コードは簡易記録に残し、不要な詳細ログ・私有生成物は削除する。

整理完了。今回の616file／114,788,408bytes（約109MiB）を削除し、簡易summary・12小型証拠の計約163KiBを残した。旧証拠、共有`.tools`／NuGet供給、主workspaceは変更していない。

次に拡張する場合は一般回転Hull支持と回転近接CCDの具体拒否境界を扱う。Cylinder／Heightfield等の別形状、頂点編集UI、性能計測は別の依頼範囲とする。
