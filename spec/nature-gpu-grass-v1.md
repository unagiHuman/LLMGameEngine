# N2 GPU草の頂点変形・一括描画

`RenderGrassWind.MaterialEntryPoint(name)`を明示masked Surfaceのentryに使い、`ForwardScene.GpuGrassWindTick`へ64Hzの非負整数Tick、草の`ForwardInstance.GpuGrassWind=true`を渡す。GPUは根元固定matrixと共通時刻から、ローカル高さyの二乗に比例するXZ変形を計算する。法線は同じ曲げの逆Jacobianを適用してからworld逆転置を通す。色とmasked shadowは同じ頂点処理を使う。

時刻は256秒周期の正確な1/64秒float。既存208byte frameのshadowParameters.z、160byte instanceのn2.wの0/1を、明示GPU草Sceneに限って使う。既存のForward PCFとは併用しない。古い材質・Sceneのsource／ABIと予約値は維持し、新規owned Scene schema8／Web packet12で用途を区別する。

初回はopaque StandardHalf GBuffer・固定topology・Motion/History／追加layer／generated geometryなし。一般vertex graphや全deformationの公開ではない。新しいProfileの色・影を配布Cook、DPV packageのsource再構成、SPIR-V／WGSLの両方へ接続する。風Tick／instance flag／材質の対応、affine matrixと所有Mesh boundsを検証し、不正候補は旧状態を保持して拒否する。

`VegetationMeshBuilder.GrassBlades`は選択planeごと5本、各4segmentの実形状。未参照の境界頂点2個が最大曲げを包み、CPU boundsの過小評価を避ける。草のmatrix・頂点bufferは毎Tick変更せず、時刻だけを更新する。樹木の従来CPU shearは維持する。草の配置・密度帯による対象選択は引き続き共通C#側。

GPU草を材質／Meshで連続配置し、色と単一mapの影を最大4回ずつのinstanced drawへまとめる。草は対象群をまとめて投入し、視錐台外の頂点はGPUのclipに任せる。Computeによるcompaction／遮蔽判定やindirect drawは次工程。GPU処理量とCPU選別費用の交換を隠さず、代表GPU時間・instance数・draw数を測る。

通常確認は、根元の不変・中間segmentの曲げ・法線微分・bounds・長い時計・owned roundtrip、実GPUでの風だけによる草と影の変化、一括／単体描画のColor・Depth・ID／shadow一致、静的instance upload再利用、不正入力の旧画像保持、終了解放。Sourceなし3空cache／空EM_CACHEのCoreCLR／NativeAOT／LLVM WASMと実Chromeで近遠・右drag／W/S歩行・保存復元を確認する。GPU queryはwarm4／近遠各12sample、全frame60FPS認証とは分ける。shader1MiB／数値64MiB／Web256MiB／診断1回4MiBの上限は維持する。

生成は配布SDKの`new-nature-gpu-grass-game.ps1`。共通C#最小例は同SDKの`tools/nature-gpu-grass/SurfaceRecipe.cs`／`SceneDemo.cs`。試遊は`eng/play-nature-gpu-grass.ps1`、既定Web8849。

実植生の形状・材質／両面透過、coverage mip・時間AA、風Motion、GPU配置／選別・indirect、密度拡大と広域streamingは継続する。
