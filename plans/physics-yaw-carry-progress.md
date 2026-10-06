# 有限yaw Box床の幾何carry

2026-10-06、順次作業の工程5。[v17契約](../spec/physics-yaw-carry-v17.md)のYawBoxCarryWorld／YAWCTL17を実装し、Windows x64数値限定受入を完了した。

## 実装と範囲

fixed COM・finite Box床、identity直立Capsule、作者指定の床LocalAnchorを使うprescribed geometric carry。外側Tickから絶対elapsedのshortest nlerpを求め、同raw targetとendpoint rawを保持する。norm8／matrix guard20／有限床のdisk余白、Actorと床のfilled-cylinder全orbit、exact current Ray／Overlapを検査する。床だけが壁を掃く配置も拒否し、保守的な軌道enclosureの拒否を正確なTOIと呼ばない。

全sceneとpending／active／terminal plan、current pose／Carryを完全保存し、canonical外部Loadと固定Sceneの値照合Restore、独立Fork／getterを接続した。terminal planを次の成功Stepまで保持して最後の非zero Carryを再構成する。唯一のQueryWorldはall-static Tick0 viewで、外側Tickを権威時計とする。Rigid Step、friction・慣性応答、dynamic Impulse、歩行を実行したと主張しない。

## 限定受入

原本は `artifacts/yaw-carry-v2/report.json`、SHA256 `bfd53f9a285f775a40333a8b9ba8161ea485fa807cf062d6f0098f007e7c38d8`、status passed／stage complete。

- CoreCLR／NativeAOT／CoreCLR repeat各16,608検査。9case groupで独立BigInteger sampler／quarter／margin／bounds、正逆yaw／sign crossing／near-unit同raw target、有限支持境界、曲線trap、floor-only wall／ceiling、保存・原子拒否・所有隔離を確認した。
- pending／mid各128Tickを両Runtimeの4新別PIDで再開。各consumer1,417検査、全State／Query Save／support result／event／final Saveが一致。
- 7 raw reportのruntime計55,492検査。別にhelper7,786検査。444全bytes比較17,184,514bytesが一致。
- 宣言76 source／literal ProjectReference閉包／import・tool入力、27 private製品／解決済みgraph、shared lock／producer rawは検証窓で変更0。Probe→Physics→Coreの3projectとoffline private Core／AOT製品を分離した。

入口は `eng/verify-physics-yaw-carry.ps1 -SourceRoot <このcheckout> -OutputDirectory <fresh workspace artifact>`。helper SHA256 `ee9176504b5fbb69be33ee12c8de84aa0ea7e85807e37e78ad45d057b87ff687`。実sourceと製品をBuild／実行中に変更しない。

## 先行smokeと失敗原本

`yaw-carry-smoke-v1`はCoreCLR Build／main16,608検査がpassedした初回smoke。formal matrixへ成功を継承せず、v2で全実行した。

`yaw-carry-v1`は全2 private Build／CoreCLR mainがpassedした後、helperのpublic case selector `boundaries` とraw fixture prefix `boundary-` の名前不一致で停止した。source／lock／product変更0のfailed原本を保持し、case名は維持してprefix対応だけを修正した。oracle、fixture入力、geometry、solver budgetを変更していない。

未Buildの独立静的レビュー時には、定姿勢の近unit authored qをProbe samplerがnormalizeしてしまう不一致も修正した。事前契約のsource==target raw保持をoracleへ反映し、q=(0,S+3,0,0)の32Tick fixtureを最初のBuild前に固定した。このqはnormalizeすると別rawになるため、恒等qだけでは検出できない不一致を検査する。

## 後続

一般回転kinematic CCD／物理的な回転床carry、歩行／Jump／dynamic／Jointとの同時運用、ECS／Game／Lab／SDK／Console制作接続、広範囲品質／長時間／安定64Hz、他Target／ARM64／G5／CIは未認証。今回の2新production fileは旧source・codecの意味を変えない。共通旧物理回帰は工程4の専用原本を参照する。次は工程6のController＋Jointを別DYNJNT18／MUTJNT18へ接続する。
