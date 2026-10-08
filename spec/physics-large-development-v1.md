# Large Gameの可視Lab・Console・SDK接続

2026-10-09。[数千Body計画](../plans/physics-large-world-plan.md)の工程7.2／7.3。[Gameと保存](physics-large-game-v1.md)を制作入口へ接続する。工程7.2のSample／Lab／Consoleは93focused・11hash、実GPU／UI・再開／Reload・正常回収を確認済み。工程7.3では独立SDK10と保存の再利用、必要な起動確認・短い通常JIT計測を扱う。結果は[進捗](../plans/physics-large-world-progress.md)を参照する。

## 表示の所有と出所

初回は完全ECSから表示を作り、その後は同じ受理状態からの変更分だけを使う。EntityId・完全handle・Colliderを同時に照合し、旧寿命のdestroyed、新寿命のcreated、同寿命component changeの順で反映する。床PlaneはBindingだけを持ち、BodyのPose componentを要求しない。

Forkした別のGameが同じTickへ到達する場合があるため、TickやScene世代だけで差分の出所を証明しない。表示専用の現在tokenと直前Stepのpredecessor tokenを使う。表示cacheが現在tokenと同じならPoseを再利用し、predecessorと同じなら最後の差分を適用する。それ以外は完全ECSから再構築する。Load／resetは新しいtoken、受理済みForkは同じ現在tokenを保持する。複数固定Tickの間に表示しなかった場合も完全取得へ戻れる。

token・表示cache・壁時計は物理／Gameの権威ある保存、fingerprint、FrameCommitmentへ含めない。Step候補で作ったtokenとcacheは成功時だけ採用する。staged Captureは私有候補から準備し、Captureとhost公開準備が成功した後のCommitで表示cacheを交換する。

opaque tokenは公開constructorを持たない参照objectであり、callerが任意のtokenをGameへ設定して承認済み状態を装う入口はない。表示Frameの公開配列は防御copyを返す。Sleepの色集合も私有の置換値として通常Step／完全Load後に更新し、Forkで受理済みの集合を共有する。表示Tickは既存のint範囲をcheckedで検査し、黙って上限へ丸めない。

Sphere／Boxと材質を共有し、Body4,000＋床1の4,001instanceを既存4,096枠に収める。選択とSleepは既存instanceの色で表示する。ForwardBindingのCanonicalStateには既存の小さいDevelopmentFrameCommitmentを使い、巨大なGame保存のBase64を入れない。表示差分の利用だけで、全Instances生成やRenderer検査がactive数に比例するとは扱わない。

## 制作と試遊の境界

旧64Body Game／Lab／SDKの入口・保存・容量を維持し、独立Large入口で1,000／4,000を選ぶ。容量・総数・active／Sleep・予約／入力・workerを集計し、詳細Inspectは選択1体を標準にする。入力・削除には完全寿命を使う。

Playは既存の固定64Hz accumulatorと最大8Tickの追いつきを使い、手動Stepを残す。Load・Reset・Restart・Reload・Pauseの境界で壁時計を設定し直す。物理へ可変dtを渡さず、予算不足は破棄した実時間として表示する。

保存起動は保存されたprofile／recipe／seedを照合したfactoryを使う。default BurstでNaturalSleepの保存をLoadしない。Jobsはcallerが所有し、Game保存外の設定としてFork／同じownerへのLoadへ引き継ぐ。worker数の一致を物理結果の決定性と混同しない。

新制作経路のログは既定Test、試遊はPlay、詳細調査だけDetailedを明示する。ログを減らしても完全Save／Loadや最新checkpointを省かない。確認後は終了済みの今回の私有ビルド・cacheを削除し、短い結果と必要な保存・失敗証拠を残す。

Consoleでは `--profile large1000|large4000`、Labでは `--scenario LargeMutable1000|LargeMutable4000` を使う。新規起動の `--large-initial-count` は保護Bodyを含む総数、`--large-recipe Burst|NaturalSleep` と `--workers 1..32` を明示できる。worker既定は4。空に近いSceneから生成を試すときは初期総数1、または可視Clearを選ぶ。標準Game constructorの既定総数1,000／4,000は維持する。

```powershell
pwsh -File eng/engine.ps1 physics console --profile large1000 --large-initial-count 1 --large-recipe Burst --workers 4 --log-level play --output artifacts/large-console-play
pwsh -File eng/engine.ps1 physics lab --scenario LargeMutable4000 --large-initial-count 1 --large-recipe NaturalSleep --workers 4 --log-level test --output artifacts/large-lab-test
```

出力先は新規の場所を選ぶ。Consoleは既存DEVHOST1の最新checkpointと明示保存を使い、Restart／Reloadにrecipe・worker・ログ選択を引き継ぐ。Labの明示保存は `session.lmutgame`、正常終了時の現在状態は `latest.lmutgame`。中身は新Gameの完全LMUTGM01そのもので、停止／試遊時計は含めない。Lab Loadは停止して壁時計を設定し直す。通常Labの共有ログには直近256件のUI操作、Playには操作履歴を残さない。

## 独立SDK10

`PhysicsLargeMutableDevelopment` templateはschema10、ID `physics-large-mutable-development-v1`、serializer `DEVHOST1/LMUTGM01/RIGSES37`、migration `current-only-version1-strict-no-profile-or-layout-migration` を厳密に照合する。factoryは `Generated.<GameName>.PhysicsLargeMutableGame`。6つのGame／表示／Capture sourceとLogic・Code providerを現在のSampleから一致させ、独立したLarge専用Program／DevelopmentProgramを生成する。旧64BodyのGame・Authoring・診断sourceやSample assemblyを要求しない。

生成したcsprojはframework・language・nullable・development・JSON source generationとcompiled Logic SHAを自身で宣言する。公開8 engine projectへ参照し、CoreCLRではReload.CoreClrとそのReload依存を加える。CoreCLR確認ではrepositoryのDirectory.Build.propsを継承しない条件で生成・buildした。NativeAOT用の条件は保持するが、この工程のNative／GPU実行の認証ではない。

```powershell
pwsh -File eng/engine.ps1 project create --name LargePhysicsGame --path ../LargePhysicsGame --template PhysicsLargeMutableDevelopment --runtime CoreCLR
pwsh -File eng/engine.ps1 project open --path ../LargePhysicsGame --game-profile large4000 --large-initial-count 1 --large-recipe NaturalSleep --workers 4 --log-level play
pwsh -File eng/engine.ps1 project open --path ../LargePhysicsGame --save path/to/complete.devhost --workers 4 --log-level play
```

`--large-initial-count` は新規Scene専用で、`--save` と同時には受理しない。保存時にprofileを省略すると、認証したDEVHOST1のprofileからaliasを選び、受理branchのinitial Gameからrecipe／seedを引き継いで完全Loadする。明示したprofile／recipeの不一致は拒否する。workerとログは保存外のcaller設定。SDK10のoptionsを旧SDK7へ広げず、SDK7＋Large optionsは拒否する。

起動・保存確認は実CPU Runnerと固定8Tickの完全保存を手動実行の参照へ照合する。CLIの引数接続は私有の意図的失敗launcherで確認し、可視Consoleの新しいGPU認証と呼ばない。実可視Lab／Consoleの根拠は工程7.2である。

## 試用の範囲

Burstはゼロ重力の疎なraw Sphere／Box、NaturalSleepは通常Stepから静止へ移る同じ疎配置である。密な床落下、一般Joint／CCD／Controller、形状全組合せをこの制作Sceneの性能保証へ含めない。Game Step、生成burst、完全Save／Load、host checkpoint／wire、描画を分けて報告する。64Hzの未達は対応範囲として残し、長期試用・出荷認証と区別する。
