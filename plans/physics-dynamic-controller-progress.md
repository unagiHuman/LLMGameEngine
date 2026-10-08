# Dynamic Body押し返しと限定Session

2026-10-06、順次作業の工程4。[v16契約](../spec/physics-dynamic-controller-v16.md)の数値DYNCTL16／一般ECS Session MUTCTL16を実装し、Windows x64の限定受入を完了した。旧共通物理経路の追加回帰は下記へ別に記録する。

## 実装と所有境界

identity直立kin CapsuleをXZ各成分1/32m以内の水平直線targetで動かし、明示CCDのdynamic Sphere／Box／Capsuleを同じRigid積分で押す。支持はstatic無限UnitY Plane。static primitive／Meshは障害物として扱う。Actorの無限応答質量、有限支持・Jump・air・step・carryの拒否を公開契約に保持した。

既存solverに、新profileだけのprimitive near-contact closureとpure-yaw Box faceのpredictive normal targetを接続した。後者は回転による再閉鎖を抑える数値stabilizationで、restitutionと区別する。対象外のpairのtargetは0。全行の最終残差と、post-impulseの全区間Bernstein支持面／証明済み正prefixを権威とする。旧public Stepのpolicy=falseでは演算・処理順を維持し、旧PHYPAT13の意味を変更しない。旧8 impact／32 contact／12 iteration／残差上限を増やして通すことはしなかった。

Sessionは唯一のRIGSES14を所有し、Actor／GroundのUUID・完全handleと定義、Body FIFO64／slot・generation／field・RNG、warm／Sleep／Trigger／CCD／pending Inputを完全保存する。数値Step→pose mirror→ECS System→完全Saveの全成功後に原子交換する。Jointとin-place Body／terrain編集はこのprofileで拒否する。Restoreは同寿命の定義／geometry／mode／filter／static pose／保護disabled pairを照合し、合法な新generationへの再生成とdynamic current-state復元を許す。

## 原本と検査結果

原本は `artifacts/dynamic-controller-v4/report.json`、SHA256 `9b1b6cbd3953ceda012551cf91c55d0ced0d24b5de3b7c60b76c0d758551e80f`、status passed／stage complete。

- 数値10caseはCoreCLR／NativeAOT／CoreCLR repeat各153検査。中心Sphereの独立Impulse、偏心Box角応答、摩擦、wake、質量の違う接触連鎖、static wall、jam原子拒否、filter／Trigger、所有隔離・外部semantic Save、pending／warm／sleep再開を確認。
- Session8groupは同3実行各470検査。FIFO／UUID・handle／構造変更／RNG／System失敗rollback、rehashした有効外部candidateのRestore所有拒否、合法な削除・再生成、現在Joint拒否を確認。
- 12 raw reportのruntime検査計1,923。別にhelperの917検査。715全bytes比較、74,173,698bytesが一致。
- 数値2＋Session pending／mixed各2の6新別PID128Tickは、全State／event／final Save一致。consumerの限定coverageと、main producerの全fixture coverageを区別し、3 Session producer全coverageを確認。
- 宣言112 source／project-reference・import・tool入力、78 private製品／解決済みgraph、shared lock、producer rawは検証窓の前後で変更0。

入口は `eng/verify-physics-dynamic-controller.ps1 -SourceRoot <このcheckout> -OutputDirectory <fresh workspace artifact>`。offline private Buildを4製品へ分離し、既存shared lockを生成・変更しない。Build／実行中の入力変更や新rawへのgolden置換は受入に含めない。

## 失敗原本と修正

`dynamic-controller-v1`／`v2`は全4 Build成功後の数値検査で、偏心yaw Boxのrotation proximity／摩擦のadvance limit／Sphere連鎖のimpact limitを検出した。`v3`はSphere／摩擦／連鎖／再開が通ったが、偏心Boxのimpact limitが残った。いずれもfailed reportとrawを保持する。

固定支持gap、dynamic endpoint接触closure、実raw yawの経路証明と限定predictive targetを順に補い、新しいv4を全実行した。最初のSphere analytic oracle、既存残差／iteration／impact budgetを変更しない。別にv3のSession CoreCLR smoke470検査がpassedしたが、v4の親受入へ継承しなかった。

## 追加回帰と残る範囲

共通衝突コードに対して従来Physics.Probeのdefault suiteを追加実行した。`artifacts/dynamic-controller-legacy-v2/report.json`、SHA256 `4c34ad52acf8e7ecbb688139ceb6ebd628e9799ffbaf71d64fd1027af565af81` がpassed。CoreCLR／NativeAOT／CoreCLR repeat各55,811検査・17,319行、全payload SHA `12fa2d07bcd4b33dbe54d3d093ece6dccbc614b5433fafba23f311d7982add59` を維持した。旧v0〜v9の8固定prior SHAも全passed。15領域×両Runtimeの30新別PID128Tick、33 reportのruntime計167,463検査、helper596検査、62成功全bytes比較56,981,982bytes、宣言152 source変更0を確認した。2意図したnegative comparatorは拒否として成功し、成功比較数へ含めない。一般mutable／ECSの別only-mode、Game／Lab／Console、全repository旧suiteをこのdefault suiteから認証しない。

初回 `dynamic-controller-legacy-v1` はNuGet vulnerability metadataの外部取得が不可能なNU1900でlocked Restoreを停止した。原本を保持し、`eng/verify-physics.ps1` に明示`-Offline`を追加した。cacheをsourceに選び、同じlocked Restoreと既存oracleを使い、offline時に外部audit取得だけを行わない。shared lockを変更しない。入口は `eng/verify-physics.ps1 -OutputDirectory <fresh> -Offline`。この回帰をpackage vulnerability監査とは呼ばない。

新Game／Lab／SDK／Console制作接続、回転床、Joint混在、偏心Boxの広範囲・長時間品質、安定64Hz、大規模性能、ARM64／他Target、G5／CI／正式Alpha保存点はこの限定受入の対象外。次は工程5の有限yaw Box床carryを別profileで実装する。
