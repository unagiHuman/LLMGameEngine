# 平面反射と主ビューの TAA

Windows の `game-skeleton` を生成し、同梱の `GameRules.cs` と `AuthorShaders` の 2 本のモジュールをゲームの同じ相対位置に置きます。`build-game.ps1 -Project <game>` でビルドし、製品を起動します。PostModule が HDR Forward を選び、`SkeletonPostSettings.TemporalAntialiasing` を有効にします。

主ビューの層マスクは 1、反射のマスクは 2 です。オレンジの箱を両方で描き、青い箱は反射だけに描きます。反射の色を床の標準の色マップにつなぎます。主カメラと鏡の投影には元のカメラを渡します。

`Describe` は現在の時刻を `SetMaterialShaderValue` と `SetPostShaderValue` で毎フレーム渡します。骨組みで `TemporalAntialiasing = new()` を選ぶと、値が変わっても TAA の色・深度・モーション履歴を保持します。明示パイプラインでは `new() { AppearancePolicy = ForwardTaaAppearancePolicy.PreserveOnValueChange }` を `TemporalAntialiasing` に渡します。`ResetOnValueChange` を指定すると従来のリセットを選べます。

主ビューだけが Halton 8 と深度付き履歴を使います。通常のカメラ移動は再投影し、カメラカットでは `ForwardFrameInput.TemporalResetReason` または `ForwardRenderer.ResetTemporalHistory` で明示的に履歴を破棄します。描画寸法を変更した新しいレンダラーは履歴を初期化します。主マスク・層割り当て、追加ターゲット構成の切り替えでも履歴を初期化します。

Cube と出力 viewport も同じ主ビューと併用できます。出力 viewport は TAA 履歴に寄与せず、その矩形の診断深度と object ID は無効値になります。カメラ依存の別の後処理を出力 viewport と使う場合は、独立のオフスクリーン画像を合成してください。GPU1 とシングルサンプル Forward を使用します。

`find-api.ps1 -ThreeJs TRAANode`、`find-api.ps1 -ThreeJs TAARenderPass`、`find-api.ps1 -Code appearance-change` で検索できます。
