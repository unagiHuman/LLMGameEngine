# P6 実装前契約の詳細補遺 v1

2026-10-01。`p6-windows-acceptance.md`と`fixtures-v1.json`の初回凍結は保持する。本補遺と`tests/p6/contract-details-v1.json`は、GPU実行・数値実装より前に独立算術レビューで不足を具体化したもの。元の許容幅・性能目標・既知goldenを緩めない。

## 球接触

速度clamp±4は水平Xだけ。Y/Zの有効候補範囲は±16、位置・static centerの各成分は±1024、static halfは正で1024以下。sphere radiusは正で16以下。floorを先に、static boxをordinal stable ID順に処理する。入力Tick0は初期状態、Tick1以降は積分前にイベントを反映する。Open48はTick48の積分前。release後はfriction0のcoast。goalは接触処理後に検査する。clear後は物理Tick112の状態を保持し、観測160件と実積分112件を区別する。

各boxのclosest pointとの差のraw整数`dx²+dy²+dz²`をUInt128で合計し、一度だけraw距離へsqrtを丸める。floor sqrt=qに対し`N-q²>q`ならq+1、それ以外qとする。整数Nにはちょうどhalfのsqrtは存在しない。一般Q32積に先に丸めてからsqrtしてはならない。normal各成分は差raw×2³²/distanceRawのnearest ties-to-even。normal×radiusもQ32 nearest ties-to-evenで、closest pointから外向きに位置を補正する。丸め後の距離はradiusから2raw以内の残差を許す。より大きい内向き残差は同じ順序で最大4回補正し、未解決は候補拒否。合計overflow・非有限float変換・不正範囲は候補公開前に拒否する。

distance0（中心がbox内部/面上）の場合は最も近いfaceまでの距離で選び、同距離はaxis X→Y→Z、同axisはnegative faceを優先する。faceからradius外側へ移す。接触normalとのdot velocityが負のときだけ内向き速度成分を除去し、外向き速度を失わせない。反発0、摩擦0。複数接触は限定順序解法で、汎用拘束解法・CCDを称さない。

独立対照はfixtureのcorner非接触・corner接触・inside tie・face接触。新接触実装が既存kinematic Courseや1軸Sceneの意味を変えない。

## 描画参照patch

正面quad、N=V=L=H=(0,0,1)、radiance=(1,1,1)、ambient0、alpha=roughness²、F0=.04(1-metal)+linearBaseColor×metal。GGX/Schlick/Smith-Schlick、per-channel Reinhard→sRGB→RGBA8 UNORM。5つの独立patchの期待値をfixtureへ保存する。比較はquad内部のみ、各channel許容8/255を維持する。factorはlinear、texture128はsRGB decode後にlinear factor .5を乗算する。glTF roughness G/metal Bはlinear。

このoracle patchのviewProjectionはidentity、quadのclipZ=.25、clipXY[-.5,.5]、Vulkan clipZ0..1、Depthclear1/LESS、ObjectIdclear0/quadId101。中心depthは.25±1e-6（D32）。D16の場合は事前の量子化誤差1/65535を加える。境界のcoverageは受入対象外、clear領域と中心8×8を調べる。通常game camera・shadow cameraは別の事前scene定義を保存して照合する。

skinは非identity inverseBindを含む。p=(1,0,0)、joint0 bindT(1,0,0)/poseT(2,0,0)の単joint結果(2,0,0)、joint1 bindT(0,1,0)/poseT(0,2,0)の結果(1,1,0)、weights(.5,.5)は(1.5,.5,0)。clip blend0/1/.5は同じ端点と中点の独立参照。CPUfloat誤差1e-6、authoritative raw Stateは全文不変。

Graphはsingle producerでduplicate writer拒否。UIを同じforward passで描くかresource versionを宣言し、暗黙の二重writerを許さない。shader cacheにはprofile・compilerSHA、streaming/cookにはdomainとcontract versionを含める。
