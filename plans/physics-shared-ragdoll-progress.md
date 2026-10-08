# 共有World・混在ラグドールSceneの進捗

後続の[64Hz性能改善](physics-ragdoll-64hz-progress.md)で重複計算の削減と明示Converged PGSを追加した。以下の約101msや「次」は共有World統合時点の履歴として保持する。最新の条件別計測・新旧modeと未達の接触集中ピークは後続資料を参照する。

2026-10-08のユーザー依頼「共有Worldへの接続／混在テストSceneの制作／必要な確認と性能改善、ECSと絡めて高速化」。物理用`codex/physics-controller-next`、開始点`e9e0d83cd92f4f986467bc71bd9cc9b68694cffb`。長期8章とW46／W47の固定順・代表Scene確認に対応する。テスト制作向けで、出荷受入ではない。[公開契約と操作](../spec/physics-shared-ragdoll-v2.md)。

## 実装

- 明示`CreateSharedWorld`で骨mapをWorldのsubsetとし、普通のDynamic箱とラグドールを一つのPhysics Tickで解決する。EnterPhysicsはmappedだけ転送し、現在Tick・unmapped状態・無関係warmを保持する。
- `RagdollEcsSession`で全Colliderの固定Entityと、15骨の公開BoneBinding Componentを所有する。Physics→一括Pose mirror→ECS System→完全pair公開、失敗全保持、現在Stateの完全保存。
- 受理済みWorld／橋／ECSのForkとComponent一括更新で、保存decodeとBodyごとの全検査を減らす。外部Loadの完全検査は維持する。
- Sessionの未公開Bridge候補だけで二重World Fork／中間Saveを省き、不変prototypeの保存bytesを私有再利用する。Lab候補も完全Gameの直接Forkへ接続する。公開Bridge Stepの原子的境界と外部Loadは維持する。
- `RagdollGame(mixed:true)`、共通床／箱3個／15骨、保留hit命令、独立ECS観測System、4 worker poolを持つ混在Game／可視Lab／Consoleへ接続する。旧独立Gameとcodecを維持する。
- Recovery／Animationでも共通numeric Worldを継続する。復帰は固定表示の補間で、get-up AIやkinematic animationの完成ではない。

## 対象確認

Windows x64、.NET SDK10.0.401／CoreCLR10.0.12。対象Game／Lab／Consoleと依存だけを全ReleaseでBuild、警告0／エラー0。入口は`eng/verify-ragdoll-mixed.ps1`。最終[CPU report](../artifacts/ragdoll-mixed/report.json)は**446確認passed**、[Lab CPU](../artifacts/ragdoll-mixed/lab-cpu/report.json)は10確認passed。各Tick比較を含む件数であり、機能数ではない。

共有Worldでbox-hit→128 Tick、途中Tick64の完全保存から64 Tick再開。逐次／4 workerと途中再開の完全pair保存bytes・全接触／Trigger event bytesが一致した。箱と骨の接触event208、床へのpositive impulse event6,633。骨盤の高さ1.5→0.48108m、world Up dot0.73733で下降と傾きを観測した。完全に横倒しになったという判定ではない。128 Tickで最大Joint anchor誤差0.00047388m、axis error raw7,441、既存guardの拒否なし。許容値は緩めていない。

Recovery中の数値World／ECS継続、再入時のunmapped状態／無関係warm／Tick保持、mapped warmのcold化、公開cloneの独立性、保護Component・decoded pending topology拒否、保留hit重複拒否と一度消費を確認した。物理後のECS callback失敗は独立Jobのdrainと完全pair／36件のpending Add保持を確認し、再試行の保存・全eventが逐次と一致した。この初回callback時点のQueryはpending Addのflush前で空であり、ゲームComponentの実書込rollbackを同時に確認したという意味ではない。後段Game logic失敗でも完全Gameとpending hitを保持した。旧RAGGAME1初期／warm roundtripも通過した。

[実Lab](../artifacts/ragdoll-mixed/lab-visible/report.json)は20操作／18frame、実WM_COMMANDから2回のStep x32、箱↔骨contact、pending Save／Load、Recovery Save／Load、Animation復帰と全modeでの共通Tickを確認した。[実Console](../artifacts/ragdoll-mixed/console-visible/report.json)は10確認、cold Restartとpending保存／画像の一致、共通ECS時計、失敗旧owner保持を確認した。実Vulkan Color readbackを可視Win32／GDIへ表示するプレビューで、direct GPU Presentではない。Labのnative765／765、Consoleの2 Runner合計680／680、全live0／allocation0、Fence完了、両ALC unloadを確認した。

可視確認後の最後の変更は受理済みcandidateのcopy／encode削減と同じ不変recipe参照だけで、UI／数値計算を変えていない。最終CPUで削減前後の128 Tick／256 state・event hash、途中・終端・pending Game・Lab保存4原本の全bytesが一致した。[照合記録](../artifacts/ragdoll-mixed/comparison.json)。最終Lab CPUでも候補失敗／Commit前authority保持を確認し、可視確認を重複実行しなかった。[最終製品](../artifacts/ragdoll-mixed/products.json)と[可視製品](../artifacts/ragdoll-mixed/products-visible.json)を区別して保持する。全旧回帰・NativeAOT・CI・長期soakは実行していない。

## 短い性能計測

同じ最終Release製品、計測processだけ`DOTNET_TieredCompilation=0`。Pose更新は同じ18Componentを8 sample、候補Forkと結果照合は時間外。SceneはTick64 checkpointからwarm2＋計測8 Tick、`RagdollEcsSession.Step`内のPhysics／mirror／ECS／最終pair検査・encodeを含む。外側のSave・event encode・disk・GPUは時間外。managed割当は全threadの8 sample／Tick合計。

|対象|中央値ms|最大ms|managed割当 bytes|
|---|---:|---:|---:|
|18 Poseを個別Set|5.9337|6.6003|71,570,352|
|同じ18 Poseを一括Set|0.37565|0.5465|4,580,880|
|混在World＋ECS、逐次|101.49695|112.5089|206,655,336|
|同じScene、4 worker|101.69550|112.8456|207,782,944|

一括同期は時間約93.7%・割当約93.6%削減し、全ECS bytes一致。Joint位置64が逐次の単一大Islandで、今回4 workerの安定した全Step改善は得られなかった。直前runは逐次103.97575／4 worker96.02035ms、copy／encode削減後の割当は8 Tickで各約2.09MB減ったが、時間の変動を確かな速度改善と扱わない。通常の公開Gameはpool未指定で逐次、Lab／Consoleの混在プレビューは4 worker接続の試用構成である。一般64Hzや描画込み性能は未達で、Joint projectionと私有memo割当が次の性能対象。

## 保存と整理

実行結果・製品／Source hash、必要な途中／終端checkpointと短い画像・回収記録を残す。今回の私有Build／obj／CLI cacheと重複ログは整理し、共有工具・NuGet供給・過去の証拠を保持する。実際の削除件数と容量は[最終記録](../artifacts/ragdoll-mixed/completion.json)へ記録する。初回は依存DLLのDebug混入と既に整理済みShader指定を修正し、全Release／有効な既存固定Shaderで受入した。初回の時間値を速度比較に使わない。

## 残る境界

任意rig／retarget・部分ragdollのweight、実get-up、kinematic animationに沿うCollider、複数ragdoll、動的bone roster／固定root topologyの変更、CCDや高度Jointとの合成は別工程。15骨のJoint位置64解決は逐次で、workerを増やすだけで単一大Islandが速くなるとは扱わない。
