# 可変Joint Session／制作接続 v13

2026-10-05。ユーザーの「順番に進めていってください」による第一工程。長期計画§8〜11/15、原104週W40〜48、[Joint解法](physics-dynamics-v1.md)、[Joint付きCCD](physics-joint-ccd-v4.md)、[Body寿命v12](physics-mutable-session-v12.md)を使う。以下は今回の限定契約で、検証結果は別の進捗へ記録する。

`RigidDynamicsWorld.WithJointChanges(additions, removals)` はTickを進めず独立候補を返す。最大64Joint、非zero独立uint ID、BallSocket／Hinge／既存limit・motor、既存の数値範囲・残差・CCD制約を維持する。未知削除／重複／ID衝突／同batch削除再作成／不正定義は具体拒否する。Body raw、既存Joint warm、無関係contact cache、保留kinematic targetを保持し、新規Jointはcold、直接接続pairのcontact cacheを除去し、全dynamic島をwakeする。constructor、完全Save/Load・State検査が成功した候補だけを返す。接続pairの物理衝突除外、島再構成、Joint CCDの自動profile選択は既存解法を使う。

`MutableRigidSession(..., jointTopology: true)` だけでJoint編集を有効にする。既定false／RIGSES12のbytes・固定Joint拒否を維持する。新profileの完全保存はRIGSES13／version13／専用fingerprint／SHA256。ECS allocator／generation／RNG、Physics全定義・warm・CCD・Sleep、構造FIFO64とJoint寿命表を含む。

v13は数値側の `ContactManifoldCcdProfile` を所有する。新worldの最終optional `contactManifoldCcd` または `WithContactManifoldCcd()` で明示でき、v13 Sessionでは自動的に独立copyへ適用する。PHYPAT13は従来の完全Physics保存を外包し、専用数値fingerprint・長さ・SHA・canonical nested保存を検査し、二重wrapperとRestoreのprofile違いを拒否する。Body／Joint候補変更後もこのflagを保持する。旧Physics形式とv12は旧解法のままで、数値更新を同fingerprintへ隠さない。

新CCDは認証済みTOI poseの該当primitive leaf pairに対し、独立SAT／Plane検査で4096raw band内のBox面manifoldを回収する。sweepの丸めoverlap witnessが持つ斜めのGJK normalではなく、この幾何検査のnormalを使う。既存discrete contact／queryの64raw marginは変えない。決定順で独立normal basis（最大32）を解き、省略した点も全normal残差を検査する。Joint0でも同じ面解決を使い、位置補正1/4096m、角速度16rad/s、8impact batch、32row等の既存上限は緩めない。2026-12-18 ユーザー決定（J11b）。作者入力だけで 16 rad/s を超える場合は入口で拒否する。solver・積分の結果は [回転 v0](physics-rotation-v0.md#j11b) に従って 16 rad/s 以内に切り詰める。任意形状・任意回転・CCD全場面の成功を約束する契約ではない。

初期bandではGJKの単一証人が離反を示しても、SAT／Planeの実contact点にclosingがあれば先にfraction0の面応答へ渡す。固定法線の全leaf support gapから初期深さを検査し、3072rawを超える場合は `CCD_MANIFOLD_INITIAL_DEPTH` で拒否する。深い点を除いた浅い部分だけで面を認証しない。既存の8batchとnormal impulseの進捗検査を維持する。Box–Sphereの曲面接触とSAT edgeも、この独立primitive幾何検査の対応範囲に含む。

全contact点がnonclosingとなった後のrestは固定support軸で証明する。Boxの3軸それぞれの法線角速度投影とcompound offset、Capsule半segment、Sphereのoffsetから初期support rateを外向き丸めで計算し、残りの正規化Euler全経路の増加上界 `2 × radius × |omega|² × duration` を加える。両Bodyの角rate合計から下向き丸めしたCOM離反rateを差し引き、初期深さと全残り経路が既存band・1024raw guard内に収まる場合だけ休止とする。接線COM移動で法線侵入量を過大評価しない。別のimpact後は再計算し、処理済みpairを無条件にskipしない。これは丸め付き数値band内の経路証明で、数学的な無接触や最初の物理TOIの証明ではない。

```csharp
var session = new MutableRigidSession(world, bindings, jointTopology: true);
session.QueueCreateJoint(definition, endpointAHandle, endpointBHandle);
session.Step();
MutableJointHandle lifetime = session.GetJointHandle(definition.Id);
session.QueueDestroyJoint(lifetime);
```

Joint寿命は `MutableJointHandle(uint Id, ulong Generation)`。初期JointはID順で1から割当、生成成功のFIFO適用時に単調ulong番号を消費する。削除後同IDの生成でも別番号、失敗候補では番号を消費しない。最大値到達では明示拒否しwrapしない。Snapshot復元は番号・次番号も戻すので、復元後の寿命はその保存時点のものとなる。`JointBindings` は定義、寿命、両endpointのUUID／完全ECS handleを所有copyで返す。Jointを架空のEntityへ変換しない。

生成endpointはqueue時に既存Bodyである必要があり、queueとFIFO適用の双方でslot／generation／ColliderIdを検査する。Body生成を保留した同FIFOに、その未生成BodyをendpointとするJointをqueueする操作は初回範囲外。Body削除は接続Jointが残ると拒否する。Joint削除→Body削除の順のFIFOは許可する。Joint編集後のStep失敗、late duplicate、stale endpoint／Joint削除、後段ECS失敗はPhysics／ECS／RNG／pending／寿命表を全bytes保持する。

Restoreは同initial lineage／profile、同Physics settings／Sleep／固定Plane・Meshとそのownerを要求し、v13ではBody／Jointの寿命・定義の復元を許可する。v12の固定Joint endpoint owner検査を緩めない。Joint表はphysics Joint IDsと完全一致、非zeroで重複しないgeneration、generation < nextを検査する。SHAは整合性検査で、外部Snapshot単体から歴史の真正性を証明するものではない。Gameの完全tape Replayは初期Stateから寿命表を含む最終bytesまで照合する。

制作層は新 `physics-mutable-ecs-joints-v2`／MUTGAME2、SDK6、PHYLAB13。旧MUTGAME1／SDK5／PHYLAB12は元profileのまま読込み・保存し、Joint編集を明示拒否する。新commandは `joint-spawn`（完全定義＋両UUID／handle、32引数）、`joint-destroy`（ID／ulong寿命）、`joint-preset`（ID／種／両UUID）を提供する。presetは現在寿命を解決する作者用便利入力で、現COMにworld anchorを合わせたstatic床→dynamicのBall／Hingeを構築する。完全handleのstale検査は `joint-spawn` を用いる。

新Game契約は `mutable-body64-primitiveccd3-joint64-fifo64-lifetime-userpending63-game-tape-score-ledger-fullsave-v2`。v2の `body-spawn` はdynamic Sphere／Box／Capsuleの3形状に作者設定としてCCDを指定する。Joint CCDの全dynamic位置補正予算を、未接続の落下Boxも維持するための制作設定で、Joint追加時に既存WorldのCCD指定を暗黙に書き換えない。v1のBoxは従来のdiscrete設定を維持する。公開Sessionでは作者がCCDを指定し、指定しない組合せのStepが数値ガードを超えれば候補全体を拒否する。

可視Lab／ConsoleはBall／Hinge生成・Joint削除・古い寿命の試行、Joint線／endpoint UUID・handle、実pendingと履歴からの削除shortcutを接続する。観測は整数rawをread-only JSONで返し、物理の権威Stateには戻さない。既存256² Vulkan→GDI観測はGPU直接Present／readback0とは扱わない。新Joint編集は任意Jointパラメータのin-place変更、破断・ragdoll制作全体、可変地形、controller統合、parallel／長期性能／ARM64／他Target／G5の完成を含まない。
