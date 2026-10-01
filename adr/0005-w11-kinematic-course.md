# 0005: W11の3Dコースと限定kinematic判定

日付: 2026-10-01。状態: Windows実装の判断、受入結果は`plans/w11-progress.md`へ別記する。

W11は橋・扉・障害物の小型3Dコースと、同一入力による失敗→合法Scene変更→成功→復元を要求する。既存Scene v1、WorldとGameViewは1軸の凍結した試作契約なので、そこへ座標や物理の意味を黙って追加しない。

`Engine.Course`に別形式`course-3d-v1`、readonly raw XYZ/box IR、固定input、`kinematic-course-v1`とCLI/UI共通Handlerを置く。既存Fix64とstable IDを再利用し、CPUへfloatを戻さない。新しい外部packageは加えず、project referenceの増加だけを意図的にlockへ反映する。

静的solidのswept AABB、足中心のsupport、box goal、即terminalのfallを使う。縁の回転・滑り・重力・動的剛体を模擬したと扱わない。Scene変更は指定橋のhalfZと指定扉のopenの2fieldに限定する。Sourceの全byte復元とfresh replayを確認し、途中Snapshot復元や一般ECSのallocator復元とは区別する。

Presentationは独立Vulkan box rendererのperspective/depth、Win32のGPU readback canvasを使う。Source/input/State/box proxies/camera/actual Buildと画像を同じframeへ結びつける。旧1軸renderer/fixtureの受入は維持する。

新Course contractsは手書きの限定契約で、W9のMotion Component生成、一般ECS Component、Schema migration、Prefab、汎用Physics Solverの完成を意味しない。後続では3D Componentの正式契約と生成経路へ統合する際に、この形式の互換性を明示して移行する。Windows以外とARM64のbit一致は後続検証へ残す。
