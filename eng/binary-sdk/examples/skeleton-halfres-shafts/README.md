# 主ビューの半解像度で描く光芒

Windows Vulkan Forward の骨組みに `GameRules.cs` と `AuthorShaders` の2ファイルをコピーし、`dev-game.ps1 start` で起動します。`GameRules` の太陽 `sun` が、色描画と光芒で同じカスケードを使います。

側面の高窓を斜めに通る暖色の光芒を、暗い石造りの室内で観察できます。窓の外へ向けて霞の密度を下げ、床に届く光と空気中の筋を見分けられるようにしています。

1. `PostModule.ConfigureTargets` の `GlslScreenTarget("rays", 1)` は主ビューの内部解像度を各軸で半分に切り上げます。`0` は等倍、`2` は各軸の 1/4 です。内部倍率や窓のサイズに合わせて再確保されます。
2. `GlslInputs.ScreenPass` で `sceneDepth` を主ビューのデバイス深度に結び、正規化 UV で読みます。`cameraInverseViewProjection` と `sceneCameraPosition` で視線を求め、近クリップ面から見える面までを 28 ステップで積分します。距離はカメラから最大 28 ワールド単位です。カメラと太陽影の近面を揃え、カスケード範囲内から影を読み始めます。画素のハッシュでサンプル位置を分散し、開始位相は描画フレームごとに更新します。
3. 同じサイズの `blurredRays` に 3×3 の深度付きぼかしを描きます。最終 `CompilePost` は `BuildShader` 内の GLSL 関数で4点を補間し、深度差が 0.5 以上の点を棄却してから加算します。両方の処理に作者側で重みを指定できます。

比較するには起動前に `M2_FIXED_DITHER=1` を設定します。等倍・4ステップ・画素固定のディザに切り替わります。

画面連動ターゲットはフレーム内で一時使用します。GLSL の固定サイズの先行描画、ジオメトリ、材質、History の入力には使えません。Compute に渡せる入力は主深度、名前付き Forward 太陽影、数値テクスチャです。WebGPU、Deferred、MSAA は `GLSL_SCREEN_TARGET_UNSUPPORTED` で拒否されます。
