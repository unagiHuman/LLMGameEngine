# 主ビューの半解像度で描く光芒

Windows Vulkan Forward の骨組みに `GameRules.cs` と `AuthorShaders` の2ファイルをコピーし、`dev-game.ps1 start` で起動します。`GameRules` の太陽 `sun` が、色描画と光芒で同じカスケードを使います。

側面の高窓を斜めに通る暖色の光芒を、暗い石造りの室内で観察できます。窓の外へ向けて霞の密度を下げ、床に届く光と空気中の筋を見分けられるようにしています。

1. `PostModule.ConfigureTargets` の `GlslScreenTarget("rays", 1)` は主ビューの内部解像度を各軸で半分に切り上げます。`0` は等倍、`2` は各軸の 1/4 です。内部倍率や窓のサイズに合わせて再確保されます。
2. `GlslInputs.ScreenPass` で主深度を読み、`cameraInverseViewProjection` と `sceneCameraPosition` で視線を求めます。近面から見える面までのうち、高窓から光が届く室内の範囲を 20 ステップで積分します。Interleaved Gradient Noise で隣接画素のサンプル位置を分散し、位相を描画フレームごとに更新します。窓や太陽を動かす場合は、積分範囲の窓高と太陽の傾きも合わせてください。
3. 同じサイズのターゲットで横・縦に5点ずつぼかします。最終 `CompilePost` は隣接4点を双線形補間し、ぼかしと同じ距離に応じた深度重みを掛けます。床などに落ちる太陽影は 2048 のカスケードと PCF 半径1で描きます。

起動前に `M2_RENDER_LEVEL=2` を設定すると各軸の 1/4 で比較できます。`M2_FIXED_DITHER=1` は等倍・4ステップ・画素固定のディザで比較するモードです。

画面連動ターゲットはフレーム内で一時使用します。GLSL の固定サイズの先行描画、ジオメトリ、材質、History の入力には使えません。Compute に渡せる入力は主深度、名前付き Forward 太陽影、数値テクスチャです。Windows Vulkan Forward の主色は MSAA 解決後に使えます。WebGPU、Deferred は `GLSL_SCREEN_TARGET_UNSUPPORTED` で拒否されます。
