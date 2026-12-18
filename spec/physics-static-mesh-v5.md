# 静的Triangle Mesh / BVH v5 — 事前契約

2026-10-04「次よろしく」の実装範囲。W35（静的Mesh / BVH）、W36・W38・W43・W46の接触／cache／保存／Labへ限定接続する。独立C# Physicsであり、Unity Physicsや浮動小数点を権威あるSimulationへ使わない。これは一般Mesh Physics、G5、全104週の完成宣言ではない。

## Cookと所有権

- immutable `RigidStaticMesh`、nonzero stable TriangleId、1〜1024 triangle。入力を所有コピーし、ID順・windingを保つcyclic least-vertex順にcanonical化。
- Q32.32 raw、1/65536m gridへround-to-nearest-ties-even。local各成分±64m。量子化後の非zero全edgeと最小altitude≥1gridをexact整数で検査し、退化を黙って削除しない。
- median BVH、最大centroid extent（同値X→Y→Z）、TriangleId tie、leaf最大4。候補はAABB境界inclusive・ID昇順。BVHとcoplanar共有edge情報はcanonical Triangleから再構築。
- Cook保存 `PHYMESH1` version1、契約fingerprintとSHA256。Loadはhash／上限／順序／設定／再Cook canonicalを検査。AssetHashはCook bytesの識別であり、一般永続asset DBではない。
- winding同向・逆edgeのexact coplanar隣接2面の内部edgeを識別し、Sphere／Capsuleのghost edge contactを抑制する。外周・本物のridgeを保つ。非manifold soupの全姿勢安定性は約束しない。

## Colliderと有限接触

- `RigidStaticMeshCollider(Id, Mesh, Position)` はtranslationのみ。最大16、body／planeと共通nonzero ID空間。配置と移動後bounds各成分±1024m。dynamic Mesh・scale・Mesh回転は未対応。
- Sphere／回転Box／Capsule／flat Compound全leaf対finite Triangle。Face／edge／vertexを有限領域で判定、Boxは13軸SATとfinite clipping。薄いTriangleの深さを区間intersection幅0で処理しない。面を跨ぐCapsuleはwhole-segmentのsigned supportを使用する。
- TwoSidedとFrontOnlyをCookへ保存。FrontOnlyはBox COM／Sphere center／Capsule選択axis witnessがwinding front側なら候補、背側はface／edge／vertexとも拒否。面上tieはfront。normalはprimitive BodyAからMesh BodyBへ、IDの大小で交換しない。
- ChildAはstable primitive child、ChildB=0。Feature high8=0xD5、low32=TriangleId、残りはkind／subfeature。primitive leaf × Triangleごと最大4点、world全接触最大8192、重複key拒否。点は既存contact boundを維持。
- 接触は既存4substep／12velocity／16position、normal角Impulse・Coulomb摩擦・warm cache・Joint/nullspace位置補正・Sleepへ接続。Meshはzero DOFでIslandを橋渡ししない。既存最大深さ1/2m、残差1/2048m、角速度16rad/s等を維持。2026-12-18 ユーザー決定（J11b）。作者入力だけで 16 rad/s を超える場合は入口で拒否する。solver・積分の結果は [回転 v0](physics-rotation-v0.md#j11b) に従って 16 rad/s 以内に切り詰める。離散接触であり高速通過を保証しない。
- Mesh接触の角度付き位置補正は1/8192mの小さな支持overlapをtargetにし、linear metricの非線形角度更新による正gapへのovershootを防ぐ。既存1/4096m activation・1/2048m残差・1/2m深さ拒否を維持。Meshなし数値は変更しない。等深度のfinite Box faceはclipped polygon中心へまとめ、不均等深度は最大4点を保つ。
- Meshが存在するworldへCCD bodyを設定すると `MESH_CCD_UNSUPPORTED`。黙ってMeshを無視する／離散へfallbackする経路を作らない。
- 連結する複数coplanar TriangleへCapsule軸が交差するとき、whole-axis支持endpointの面への投影が有限patch内であることを確認し、支持点を含む最小TriangleIdだけが接触を所有する。支持projectionがpatch外なら一般凹patchのMTDを未証明として `MESH_CAPSULE_PATCH_SUPPORT` で拒否し全Stateを保持する。単独Triangle prism・交差しない有限edge接触・共面の有限clipped intervalは対応する。

## 完全保存と互換

Meshありworldは `PHYMESH5` version5、3MiB上限。全Cook asset・target ID/placementと旧worldの完全nested payload（全body／Joint／cache／Tick／Sleep）を所有する。LoadはMesh contextをconstructor前に渡し、cache／Island／canonical検証まで使う。nested PHYMESH5再帰は拒否。RestoreはMesh内容・sidedness・配置も同一であることを確認してから全Stateを交換し、失敗時に元Stateを保つ。

Meshなしの既存数値経路、PHYDYN01／PHYSHAP2／PHYACT03／PHYCCD04、旧free/contact/dynamics payload SHAは維持する。Geometry=nullのMesh bodyも角度付き位置Solverを選ぶ。Cook証拠と世界保存は別形式。一般ECS／SDK／Console world保存は今回の対象外。

## 受入

独立BigInteger/解析fixtureでRNE／退化／BVH候補、有限face/edge/vertex、Sphere/Box/Capsule対大faceのPlane同値、crossing capsule、internal diagonal・外周・backface・Compound childを確認。斜面／段差／有限gapの離散動作、摩擦cache／Joint／非bridge Sleep、全Save／128Tick別PID再開、候補失敗とforeign topology拒否を検証する。

Windows CoreCLR／NativeAOT／CoreCLR repeat全payload bytes一致、旧SHA、Source前後変更0。固定Terrain Labで実Cook Meshを描き、Step／Impulse／Reset／Save／Load／Replayと実GPUを両Runtime確認する。証拠は新規runへ保存し、失敗runを残す。一般ragdoll全姿勢／長期・Mesh CCD・filter/trigger/kinematic/query World・ARM64/他OS・大規模性能・全旧回帰／Clone／CI／正式保存点は後続。
