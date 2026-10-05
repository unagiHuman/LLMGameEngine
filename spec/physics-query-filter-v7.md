# Physics Query / Filter / Trigger v7

2026-10-04の「次進めて」の実装前契約。W43 Query、W44完全保存、W47 Labの追加範囲。v0〜v6の数値・Solver・保存契約は維持する。

## 公開境界

`RigidDynamicsWorld.Raycast(origin,direction,maxDistanceRaw,filter=null)`、`Overlap(ContactBody shape,filter=null)`、`ShapeCast(ContactBody shape,translation,filter=null)`。Sphere/OBB/Capsule/flat Compoundの全leaf、Plane、静的有限Meshの全triangleを対象とし、TargetId/ChildId/TriangleId/SourceChildId/FeatureId、raw fraction/distance、Point/Normal、StartedInside/ProximityBandを返す。Worldと入力shapeを変更しない。全結果は独立配列。最初の結果をclosestとして利用できる。

Rayは非zero方向を固定小数点で正規化し、距離0〜64m、始終点の各座標±1024m以内。始点の内部・境界はfraction0。Overlapはtouchを含み、Skin/CCD bandを重なりに数えない。raw配置からexact rational距離・SATで判定し、深い重なりも許す。OBBはraw行列のaffine頂点/faceを扱い、転置を厳密inverseとみなさない。Capsuleはraw中心線とradiusで扱う。

ShapeCastは入力形状の姿勢を固定、対象も現在poseで固定する。入力v/Lを運動に使用せず、translation各成分±1/8m以内（既存Substep長と速度域へ写像）。入力Quaternionのnorm誤差≤8raw。回転Cast・任意長・target予測は今回の対象外。初期幾何overlapはfraction0。それ以外は既存Sweepの4096raw ProximityBand／数値反復・拒否規則で返す。厳密physical first-touchの保証ではない。RayとOverlapはこのbandを使わない。支持や数値証明が成立しないCastは診断で拒否し、別方式へ暗黙fallbackしない。

Ray/Castは初期有限面overlap/touchをsidednessにかかわらずfraction0/Normal0で返し、その後の非initial pathでMeshのFrontOnlyを尊重する。Overlap/Triggerは有限面のTwoSided幾何として扱い、背面でも実際の面との重なりなら含める。面の先の無限prismを体積にしない。Plane Overlap/TriggerはNormalの負側半空間。Mesh自体の厚みや閉volume inside判定は持たない。

Ray/Castの同順位はFraction→TargetId→ChildId→TriangleId→SourceChildId→FeatureId、OverlapはID群順。入力enumeration順・辞書順・clock・GPUに依存しない。形状leafごと/triangleごとの結果を保持し、root pairに潰さない。Query形状のIDだけで自己除外しない。

Overlap結果はFraction/Distance/Point/Normal0、StartedInside=trueとして識別子を返す。MTDやpenetration witnessを装わない。Ray/Cast通常hitのNormalはtargetから外向き。全Query結果上限8192、超過はQUERY_RESULT_COUNTで拒否し全Stateを保持する。

## Filter / Trigger

追加constructor引数 `collision: RigidCollisionConfiguration?`。immutable sparse `ColliderCollisionFilter(Id,Layer,Mask,IsTrigger=false)` と `DisabledCollisionPair`。未指定ColliderはLayer1/Maskall/solid。Layerは32bitのsingle nonzero bit、Mask0を許す。Body/Plane/Meshの既存IDを共有し、未知・重複・自己pairを拒否。最大96 metadata/4560 disabled pairs。外部配列を所有し、公開配列はclone。

物理pairは両方向のLayer/Maskが交差し、個別pair無効化がなく、双方solidのときだけ接触/CCDを生成する。Joint接続pairの既存接触抑制も維持。narrowphase/sweep前に除外し、除外形状の支持制約・角Impulse・warm cache・位置補正・接触Island/wakeを作らない。Joint拘束自体はFilter/Triggerから独立。

旧GeometryなしSphere CCDのscene単位制約は継承し、dynamic BoxがTrigger/Mask0でも拒否する。この構成には新Geometry付きWorldを使う。

`RigidQueryFilter(Layer,Mask,SourceId=0,IncludeTriggers=true)`、nullはLayer1/Maskall/Source0/Triggerを含む。sourceは既存IDのみ。query Layer/MaskとtargetのLayer/Maskを両方向で検査。SourceIdは自己除外と個別disabled pairに使う。sourceのmetadataはquery Layer/Maskを置き換えず、Joint接続抑制はQueryへ適用しない。無効layer・未知sourceはhit数にかかわらず拒否。

TriggerはBody/Plane/Meshへ指定可能。各Tickの全Solver/位置補正/Sleep完了後の幾何overlapをcollider root pairへ集約。static Bodyを含むBody同士/Body–Plane/Body–Meshのみ。Plane–Mesh/Mesh–Mesh等のstatic surface pairは生成しない。片側以上Triggerでmutual maskとdisabledを満たすpairについて、前Tick集合との差からEnter/Stay/Exitを生成する。Tick0は空集合、最初のStepでEnter。ID min/maxで正規化・dedupし、イベントはpair ID→Kind順、Tickはcommit後のTick。Impulseやwakeを発生させず、静的Triggerで島を橋渡ししない。高速通過がTick終端に重ならない場合はイベントなし（連続Trigger検知は別工程）。

StepはTrigger幾何・イベント配列生成も含め全Stateを候補で処理し、成功時にbody/cache/Joint/Sleep/activepairs/Tickを一括確定する。結果のTriggerEventsは観測であり、過去イベント列はWorld Stateに保持しない。

## 保存・受入

collision=nullは旧Save bytes/fingerprint、既存全15,075payload行SHA `527b81b528dad58d23cff08b014e5a04caa9d871713f8cbc045f0ece28d9175b` を保持。明示config（空でも）だけPHYQRY07 envelope: magic/version/fingerprint、metadata/disabled/activepair/nested長、各固定順配列、従来完全Save、SHA256。上限は旧Mesh3MiB＋metadata/pair固定予算。nested v7を拒否。configを全nested decoderのconstructor/cache/island検証へ渡し、activepairはTick0の空集合、Tick>0の現在幾何と一致検証。Restoreはconfig込みtopology同値のみ、失敗は全State保持。

独立解析Ray/距離・SAT/triangle oracle、境界touch/rawgap、全primitive/Compound/Mesh/Plane、hit ID/tie/ownership、不正入力/失敗保持を確認。Filterは全physical経路のバイパス、TriggerはEnter/Stay/Exit/静的/Compound/背面/深い重なり/高速通過、SleepとJointを確認。両Runtime/repeat全bytes一致、Trigger非zero状態から別PID128Tick suffix/final一致、実行中Source変更0を確認する。Labへ固定raw Query fixture・hit/normal/range・Trigger観測を追加し、Save/Load/Replayと両Runtime実GPU描画/資源回収を確認する。

一般Kinematic/ECS/SDK・Console、ARM64/他OS、一般controller、長時間/大規模World性能、G5/Clone/CI/正式保存点は今回未認証。これは全W29〜48完成宣言ではない。
