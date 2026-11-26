# Forward の画面幅の線・Sprite・SSR

`RenderLineDefinition` は既定 1,024 点。大きな入力では `RenderLineOptions.DeviceBudget` と対応するシーン・パイプライン予算を指定する。点列と生成した頂点・インデックスを入力予算に数える。GPU の確保は既存の Scene 所有者が検査する。

`CreatePixelMesh` は指定カメラとレンダー解像度で線幅を決め、近平面でクリップする。各区間を butt 端の三角形リボンとして生成する。連続線の角で覆いが重なる場合がある。点の組を描くには `disconnected: true`、閉路を描くには `RenderLineOptions.Loop` を選ぶ。幅とカメラが変わったら mesh を再生成する。破線の `Dash` は世界距離を使用し、加算と premultiplied 材質で使える。不透明材質での指定は `LINE_DASH_BLEND_UNSUPPORTED`。

`ForwardGeometry.Sprite` はカメラを向く quad を世界空間に生成する。サイズ、回転と `sizeAttenuation` を指定できる。配置の描画には既存の unlit 材質を使う。基本 GPU billboard の `SpriteMaterial(atlas, tint, ForwardMaterialBlend.Additive)` はサンプルした alpha と opacity を RGB に一度だけ掛ける。描画側の blend も Additive にする。ソフトパーティクルの深度差による減衰は premultiplied 側で選べる。

`SkeletonPostSettings.ScreenSpaceReflection` を指定すると、同じ視点の色・深度・法線・粗さを用いて、有限ステップの画面内反射を HDR に加算する。`ReflectionOnly` は黒に対する寄与を出力する。画面外と遮蔽された反射源を取り込めない。既存の `ScreenSpaceEffectsAuthoring.Build` で使える階層深度や履歴をこの最小構成には含めていない。
