# 可変物理の地形・Body編集への拡張順

2026-10-05の継続「次の作業にはいってください」で、後続の[Capsule Controller Session v15](physics-mutable-controller-v15.md)を実装し、[両Runtime8,200検査・4別PID128Tick](../plans/physics-mutable-controller-progress.md)を確認した。Ground／段差／保留床targetの完全ownerと寿命変更時の再probeを新MUTCTL15／一般ECSへ接続した。次は新Controller sceneのGame／Lab／SDK Console。dynamic push／回転床、長期性能・他Targetは後続。以下の「controller以降未実装」は設計時点の履歴として読む。

2026-10-05。ユーザーの「順番に進めていってください」によるJoint工程の次段階を整理した設計案。数値API／RIGSES14基盤は[限定契約](physics-mutable-authoring-v14.md)と[専用進捗](../plans/physics-mutable-authoring-progress.md)の範囲を実装・検証済み。続く「次よろしく」でGame3／SDK7／PHYLAB14・表示／Consoleを[制作契約](physics-mutable-authoring-development-v3.md)の範囲で実装し、[統合5,400検査・実GPU](../plans/physics-mutable-authoring-development-progress.md)を確認した。以下の提案表現は設計時点の履歴、controller以降は未実装。[Joint進捗](../plans/physics-mutable-joints-progress.md)、[Body制作接続](../plans/physics-mutable-development-progress.md)、長期計画§8〜11/15、原104週W40〜48を参照する。

## 地形・Body定義の所有候補

数値層は `WithTerrainChanges`（Plane／Mesh追加と削除）と `WithBodyDefinitionChanges`（primitive形状・寸法・質量変更）を先に設ける。現Plane16／Mesh16／Collider96、Meshの決定論Cook・FrontOnly・1024triangle・並進姿勢、Body64の上限を維持する。同batchで同IDを削除再作成せず、異なるFIFOコマンドなら別のECS寿命として再利用する。

Body編集はColliderId／UUID／完全handleを保ち、pose／速度／角運動量、static／kinematic属性、CCD・filterを保持する。新慣性で角速度等を再検査し、関係するcontact cacheと当該endpointのJoint warmだけをcoldにする。Joint定義・Joint寿命は保持する。地形削除は当該cache／filter／disabled pairを整理する。無関係raw／warm／保留kinematic targetを保ち、構造変更時は全dynamicをwakeする。候補の初期接触・完全Save／Load・trigger対応が成功した後に公開し、失敗では全ownerを保持する。

Session基盤は専用RIGSES14として実装した。旧v12／13の固定Plane・Mesh、旧Kind、fingerprintと拒否を維持し、新profileだけ地形のUUID coverage／allocator／pending変更を保存する。全Plane／Mesh固定owner照合を新profileで一般化した。後続Gameの床100／trigger200は作者側のpinned方針を明示する。Bodyの古い編集要求は完全ECS handleに加えて旧shape／dimensions／massのraw定義一致をqueue時・FIFO適用時に検査する。移動poseをこの比較に含めない。同一定義へ戻った後も拒否するrevision CASではない。

## Game・SDK・可視化

新MUTGAME3／SDK7／PHYLAB14は旧1／2、SDK5／6、Lab12／13のLoad／Save／Replay／Resetを元profileで保つ。Joint・Terrainを別allocatorで所有する。Plane生成、Cook済みMesh生成、Terrain削除、Body編集を完全tapeに保存し、初期Stateからの再実行で現在bytesを照合する。Meshの外部pathを権威tapeへ保存しない。

Terrainの権威寿命は既存ECSのUUID／slot／generationを使い、Jointのulong表から分離する。ColliderIdカウンターは作者の便利入力であり寿命そのものではない。`body-destroy` はBodyだけ、`terrain-destroy` はPlane／Meshだけを受け付ける。`body-edit` は13引数 `[UUID,index,generation,oldShape,oldDx,oldDy,oldDz,oldMass,newShape,newDx,newDy,newDz,newMass]` を候補とする。複数保留編集の扱いは明示し、現在定義だけのCASで意図しない連鎖を受理しない。

最大PHYMESH1は77,908bytes、Base64は103,880文字の見込み。公開wireの32引数／各64KiBを増やさず、65,536＋38,344文字のcanonical2chunkを提案する。厳密な長さ・Base64・Cook hash・canonical保存を検査する。Mesh全頂点をInspectorへ出さず、Cook hash／triangle数／boundsを表示し、metadata予算を候補公開前に検査する。

Plane壁、空いた位置の2triangle Flat／Ramp、空中Actorの形状・寸法・質量変更を初回Presetとする。Consoleは選択配列indexではなくUUID／完全handleを保持し、再登録で同UUIDが別寿命になれば選択を解除する。任意Capsule寸法とMeshは現在の固定表示Assetだけでは表現できないため、候補のAsset／Rendererを準備し、実Capture成功後にownerと画像を交換する。GPU floatを権威Physicsへ戻さない。

公開接続の前に、通常commandのmetadataを実際にserializeして512KiB予算をCapture前に検査する境界を設ける。巨大な定義／診断は旧owner・画像を保持して拒否し、IL適用後の不確実な失敗は旧poison契約を保つ。Sphere／Box寸法とmassの更新には既存常駐Meshを使える。任意Capsule／新MeshでAsset集合が変わる場合は、同Asset数／同Instances／同Tickを要求する既存TryReloadへ押し込めず、独立Renderer候補のfull Captureと応答／checkpoint準備まで成功してからowner・Renderer・画像を交換する。候補失敗では候補だけを回収する。

表示資産は保存Physicsから生成し、Cook hash／寸法／recipe versionの安定IDと実vertex／index bytesのHashを持つ。共有資産でもinstance出所は各UUID／完全handleへ対応する。Planeは無限の衝突面と有限の表示範囲を区別する。MeshのFrontOnlyは衝突sidednessで、現在の両面描画を片面Cull実装済みとは扱わない。SDK6原本を凍結し、新Gameは三値profileで旧bool APIのfalse→v1／true→v2を維持する。

## 後続の歩行統合と受入

新MutableControllerSessionでGround／段差途中経路を値として所有し、唯一のRIGSES14と接続した。GroundのUUID／完全handle／地形定義hashとStepProgressのtargetを保存し、地形削除・再利用・Body編集時に候補で再probeする。static／並進kinematic地形の数値・一般ECS Sessionが今回の範囲で、ゲーム制作接続・dynamic押し返し・回転床は別の契約として検査する。

地形生成→接触／Query／CCD／trigger→削除→ID再利用、古い完全handleの拒否、Body慣性oracle・影響warmの除去・無関係State保持、Joint寿命保持、侵入／角速度超過／後段失敗の全owner保持を受入対象にする。mixed pendingから別PID128Tickを両Runtimeで再開し、旧v12／13・Game1／2・SDK5／6・Lab12／13の全bytesを照合する。その後に長期性能、ARM64／他OS、全旧回帰・CI・clean環境再現を進め、存在しないTargetの実測を成功扱いしない。
