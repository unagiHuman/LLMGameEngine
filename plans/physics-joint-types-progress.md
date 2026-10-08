# Jointの種類の拡張

2026-10-07の依頼でJoint28を実装した。[公開C#・制作命令](../spec/physics-joint-types-v28.md)を入口とする。原W40〜41／W42／W43／W44／W47に関係し、テスト制作に必要な対象確認と出荷受入を区別する。

## 実装

既存BallSocket／HingeにFixed／Distance／Slider／Spring／SixDofを追加。移動／回転の各軸をFree／Locked／Limitedに設定し、位置／速度target・ばね／減衰・最大力付きdriveを暗黙積分する。Springと柔らかいdriveは硬いnullspaceから除外し、通常接触・CCD・Controllerの拘束行と反応Impulseを種類別に接続する。rotating frameのJacobian／SO(3) log微分を使い、π付近と不成立配置を具体拒否する。旧row32／pivot／inverse residual／pose cap／反復上限を維持した。

immutable Advanced定義、12axis-local累積Impulse、硬い違反／soft差／座標の診断を追加。Worldの明示flag・PHYJNT28外側保存と4096bytes descriptorを導入し、旧codecのcold transportはStepしない。Material27との順序を固定し、旧保存に28を隠す混在を拒否する。

同endpointの完全定義CASはJoint ID／ulong世代、両Body UUID／完全ECS handleとExpectedをqueue／FIFOで照合。対象warmだけcold、Material／contact／無関係Joint warm／pose／Tickを保持し、実Islandをwakeする。保留1寿命1件、FIFO64・late ECS／RNG失敗の旧版保持を維持する。RIGSES28／CPLSES28はMaterial flagを独立保存、Game／Lab／SDK9のJoint28はMaterial27＋複数Controllerを包含する。

Console／Labは全7種類の選択・preset生成・選択Jointの種類変更CASを同じ公開APIへ接続。PHYCGM28／PHYLAB28・Labの選択Joint世代・wire／SDKの28pairへ接続し、Inspectに全descriptor／owner／保留と診断を公開する。詳細axis設定は公開C#から作成・編集する。

## 確認

- numeric／Session／Game CPU：43項目passed、PID31536。5新種類のhard／free／soft軸、Slider stop、6DOF velocity drive、全kind warm保存再開、descriptor／profile拒否、warm limit解除、非空warmの対象のみcold・Material／pose保持、Sleep実Island選択wake、Fixed／Slider／Spring CCD、Coupled Fixed＋異種Material接触、独立Material flag、CAS世代／重複／再接続拒否、late RNG／FIFO Body削除後CASの原子性、Joint ID再利用、pending全保存・Replay・旧Material27保存bytes維持。
- 別プロセス再開：2項目passed、PID61916。6DOF編集＋Material＋XYZ床plan＋3Actor input＋Body Impulseを保留して保存し、8Tick後の完全Game SHA256 `1c2816d53a3637207c9486e38c78b8850987d59d9ef4a8597bdad4de83b27e9f` が一致。
- 起動境界：生成SDK9のstabilized=true／scene-editing=falseを準備前に拒否。起動PS3本と対象CPU helperのParser errors=0、6項目passed。

- Lab CPU：5項目passed、PID68108。全7kindの所有preset／CAS、PHYLAB28のActor・Joint選択、保留編集Load／Step／Replay、stale定義・不正envelope・Capture失敗保持、削除による選択解除。
- 生成SDK9・実Console：10項目passed／26 controls、PID27436。全7kind変更、stale旧state／image保持、pending Save／Load／Replay、Method Reload後保留定義維持・別PID exact Restart・新logicで1回適用。Runner PID48056／42876、Created＝Destroyed202／202、live0／allocation0、submitted＝completed29＋7、非poisoned。
- Labの実ボタン操作：4項目passed、PID20116。Create／Joint Next／Spring CAS／pending Save・Load／Replay、実8Step・14frame、native HWND可視・画像と全101資源回収、live0／allocation0・submitted＝completed19。

対象Sample／Session／CLI／生成SDK／Console／LabはCoreCLR Build警告0・エラー0。Labの新ボタンは専用短いsmokeで確認し、全旧matrix／NativeAOT全面repeat／他Target／CI／正式出荷受入は行っていない。

初回Buildでlocal変数scope重複と検証fixtureのinitializer構文を修正。対象テストでSleep無効時CASの空state参照を修正。独立読み取りレビューでlimit warmのprior side保持不足を修正し、適用済みImpulseを減らせるpredictive境界の回帰1件を追加した。Lab新smoke初回は実3Stepで共通の8Step受入条件に届かなかったため、閾値を維持して試験手順を8Stepへ修正した。初回も全ボタン適用・GPU回収は正常。予算／閾値を緩めず、失敗は最終summaryの短い記録へ残す。

再現は `eng/verify-physics-joint-types.ps1 -ProgramPath <built Samples.PhysicsController.dll> -OutputDirectory <new>`（対象CPU＋別PID再開）。Labは `--production-controller-only --controller-profile Joint28 --scene-editing true`、Consoleは生成SDK9を指定して `--verify --profile joint28`。短い証拠は `artifacts/joint28/evidence` と `artifacts/joint28/summary.json` に整理する。

今回の私有Build・生成SDK・Shader／Reload・dotnet home・重複ログ／helperを834files・137,502,257bytes（131.13MiB）削除した。証拠13files・307,711bytesと短いsummaryだけ保持し、共有.tools／NuGet供給と過去の証拠は保持した。Sample／SDK templateのSource13pairとREADMEはbytes一致、最終改行を既存形式へ揃え、diff checkも通過。検証後の変更は文書・改行・証拠整理だけで、再Buildは行っていない。

## 後続

6DOF回転座標のπ境界unwrap、破断／gear／pulley、任意graph・全接触配置の品質、外部Joint asset、数値詳細の専用UI、長期64Hz／大規模性能は後続。既存の有限質量Actor／実行時roster、経路合成、Materialのchild／triangle別・異方性なども別工程のまま。
