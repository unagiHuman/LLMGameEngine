# 1〜2cmスライス肉の切断・たわみ・転倒Sample契約

2026-10-10。`Samples.SoftMeat --slice --thickness-mm 15`。通常自由切断の[契約](soft-meat-sample-v1.md)を保持し、20×8×10cmの肉塊から右端の一枚を切り離し、まな板に倒れて静止する限定モードを追加する。厚さは10〜20mm、代表15mm。皮・骨・調理はこの工程に含まれない。

## 体積・切断・力

`SoftMeatModel.CreateSliceBlock(thickness)`は、予定の材料切断面X=`.10-thickness`と厚さ方向の中間層を持つ非一様格子を作る。Yは4セル、Zは5セル。初期240node／840tet、厚さ方向は2セル。分離後も同じCPU doubleの体積XPBDを用い、既存の切断面・質量・signed体積・接続guard、node1500／tet2000／受理切断64回の上限を維持する。

Slice材質はstrain modulus1200／volume modulus70000、速度減衰係数2.5を用いる。初回のstrain1800から、[柔らかさ調整](../plans/soft-meat-softness-progress.md)で形状剛性だけを下げた。これはSampleの見た目を作る係数であり、鹿肉の実測物性として校正した値ではない。床Y=.50m、120Hz・6反復、床投影と体積barrierの処理は通常モードと共通。初回・最適化・Jobs・材質工程の旧実測は各時点の係数による結果として保持する。

刃は既存`CutSweep`へ有限sweepを送る。材料切断面は格子内に作者指定し、その位置から20µm未満・法線Xが>.999999の代表刃だけ、その材料面を保持する。最初の実world接触を必要とし、そのcellのworld→rest mapで有限patchを写す。刃の通過部分から順に接続を解放する。自重変形後の同じ境界の再refinementで微小要素を作らないための限定近似であり、任意の斜め切断を格子面へ自動吸着させる方式ではない。他の刃面と通常自由切断は従来のmappingを使い、微小要素となる候補の旧状態保持も維持する。

完全分離した薄片の上部へ`ApplyBladePush(.12)`で+X向きの速度impulseを一度だけ加える。rest高さの下1/4では0、上端で.12m/s、その間は線形。分離前や二回目の呼出しは適用しない。その後は重力・弾性・減衰・接触だけで動く。片の回転・移動・着地姿勢をclockやanimationで指定しない。

## 接触の範囲

床接触に加え、元肉塊の現在のAABBを一方向+Xの障害物として薄片nodeを投影する。AABBは動く肉塊から毎回求め、薄片から元肉塊へ反作用impulseを返さない。境界余裕は50µm。一般の柔軟体同士の面接触・自己接触・複数スライスの積み重なりを解決するcontractではない。`BlockContacts`と`BlockPenetrationMetres`はこのproxyに対して観測する。

## 操作と代表負荷

`-Slice -ThicknessMm 15`で起動し、Sを押すと新しい肉塊へ戻して代表刃を進める。左grab／右自由切断／中orbit／R reset／C Capture／Esc closeは保持する。右刃の深さは通常.14m、Shift押下で.025m。このモードの厚さ指定は代表材料面の厚さで、別の位置を自由切断した片の厚さを固定するものではない。

benchmarkは600描画frame周期。frame0で戻し、60〜120でX=`SlicePlaneX`、Z=.070〜−.070mの刃をY=.600→.485mへ進める。受理cut後に分離していれば押し力を一度与え、残りのframeは観察する。各描画frameは120Hzの物理を2step。通常操作は実時間accumulatorで120Hzを更新する。両者の時間進行を混同しない。

## 判定と計測

`InspectSlice()`はauthoritative nodeの質量・位置・速度から、分離、厚さ、重心、傾き、たわみ、速度、床／block contactを求める。重心の移動と全体の回転は質量重み付きHorn quaternion fitで除き、`RigidFitRmsMetres`／`RigidFitMaximumMetres`を記録する。`BendingMetres`は高さ別の中心線について、restの質量分布による曲がりを同じfitで除いたずれ。描画vertexの重複を物理粒子として集計しない。

Horn fitはseed quaternion `[1,0,0,0]`から40回反復する。厳密な180度反転など、seedが最大固有vectorと直交する特殊姿勢では最適回転へ到達せず、剛体運動をたわみとして数えたり傾きを誤診断したりする例外が残る。この診断を全姿勢の厳密なfit保証としない。体積XPBDの権威状態をこのfitで動かさない。

静止候補は、分離済み、傾き75度以上、最高Y−床高が厚さ+.015m以内、質量重み付きRMS速度≤.005m/s、最大node速度≤.02m/s、床contact3node以上。Hostは切断終了後にこの条件を連続30frame確認して静止と記録する。benchmarkの切断開始frameからこの確認frameまでを`SliceActive`とし、切断・転倒・接地・静止確認の全費用を`SliceCutToSettle`へ含める。

代表主測定は1080p producer／1440×810 consumer、FIFO・3 Present contexts、60Hz待機、600frame warmup後1800frame。PNG／内部GPU Profilerは停止する。起動後最初のcutを含むwarmup0の独立runも残す。WorkMsは入力・切断・solve・診断・surface生成・GPU Draw／共有copy・Present返信を含み、pacing、frame観測rowのbuffer追加とrun後のfile書出しは除く。入力／cut／slice cycle記録のbuffer費用は各stage内に含む。frame開始間隔はpacingと観測を含む。16.67msの期限、中央値／p95／最大、超過件数を記録し、平均60frame開始/秒だけで全frame期限達成としない。Present retirementの観測であり、physical scanoutの認証ではない。実測と達成判定は[制作進捗](../plans/soft-meat-slice-progress.md)へ記録する。

`SliceCutToSettle`は切断中と切断終了後を含む。解析の`PostBladeFallAndSettleConfirmation`は刃操作が終わった後の転倒・静止確認だけを選ぶ。分離後も刃を進めるframeは`DetachedButStillCutting`であり、切断終了後の時間へ混ぜない。`ContactWhileActive`は切断中とも重なるため、これらのframe件数を単純に足さない。

実録画は同製品の別runで、`-Record -CaptureEvery 2`なら30fps相当の実PNGを記録する。`captures.json`はsimulation tickと画像の対応を残す。録画runの費用をFPS判定へ入れない。

## 最適化の補足

連続配列とcomponent-v2 Jobsの[実行契約](soft-meat-jobs-v1.md)／[専用進捗](../plans/soft-meat-jobs-progress.md)を追加した。Hostの既定は2worker、既存`Step(double)`は逐次実行を保持する。分離後のcomponent内では元tet相対順を保ち、各反復の全component完了後に従来の接触処理を行う。係数・切断・解像度・静止条件と計測境界を維持し、描画込みの新しい性能値は専用進捗へ記録する。以下のStage2の数値と原本はJobs導入前の結果として保持する。

2026-10-10のStage2はCPU品質、Source／製品freezeと主GPU測定を確認し、[進捗](../plans/soft-meat-slice-optimization-progress.md)へ記録する。主測定の非時間fieldと実録画の同Frame／Tick診断・decoded RGBAは旧版に一致するが、FPS改善と常時60の達成は確認できなかった。120Hz・6反復、CPU doubleの体積状態、有限patchの通過順、全候補guardと旧状態保持、切断予算、接触と静止条件、Work／frame開始間隔の計測範囲を維持する。

rest辺長とinverse rest行列はtet生成時に求める不変値として扱う。cut候補の可変node、頂点ID、face tag、constraint multiplierは候補が所有し、不変値の共有で元状態を変更しない。componentと受理済みtopology診断は `TopologyRevision` が変わるまで再利用できるが、受理前の候補topology検査を省略しない。現在の位置・速度・変形の診断はそのframeで求める。

`CutSweep`のno-op preflightは、既存held coplanar面と、全authoritative rest tetがその面をstraddleしないことを必要とする。未切断の内部face pairは `TopologyRevision` とheld planeのobject identityでcacheし、失敗候補のface／planeは使わない。従来のpair→有限triangle→incident entry順で全0hitを確認した場合だけ、clone前に `CUT_NO_NEW_MATERIAL` を返す。hitが一つでもあれば従来の候補処理へ戻し、初回heldなし／rest straddling／非coplanarも従来通り。入力・切断上限guard、拒否理由、accepted pathの全guardを保持する。

SceneのCamera cacheはYaw／Pitchで更新する。index変換の再利用は現在のindex列全体の一致を条件とし、windingと退化face除外を保持する。頂点・法線の現在値とmeshのmaterial／instance対応は従来と同じ。公開Renderer／Presenterの契約は変更しない。
