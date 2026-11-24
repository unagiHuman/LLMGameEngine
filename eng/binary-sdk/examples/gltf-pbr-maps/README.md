# glTF の標準 PBR と骨格付き材質

Node.js で `node generate.mjs <新しいフォルダ>` を実行すると、画像を内蔵した GLB を作ります。外部の素材は不要です。`mapped.glb` は標準マップ、マスク、半透明、UV変換、接線あり／なしを含みます。`skinned.glb` は1関節のアニメーションと同じ標準マップを使います。`orientation.glb` は回転先の色と、同じ光を受けた実法線・法線マップの明るさを検査します。通常 UV と鏡像 UV をそれぞれ接線あり・なしで描きます。

公開済みSDKの `new-game.ps1 -Template game-skeleton` で作ったゲームに [Program.cs](Program.cs) と [StudioHdr.cs](../scene-environment/StudioHdr.cs) をコピーします。同じSDKの `build-game.ps1` でビルドし、製品に SDK のパス、生成した GLB のディレクトリ、新しい出力ディレクトリの順に渡します。

静的モデルは `GltfSceneImporter.ImportFile`、`GltfRenderBinding.Register`、`Instantiate` で描きます。骨格付きは `IncludeSkinsAndAnimations` を指定し、`GltfAnimatedInstance.Register` と `ApplyClip` を使います。作例は `SetMaterial` で一つの glTF 材質インデックスを差し替え、半透明にした描画の影が無効になることを確認します。

Windows Forward で glTF metallic-roughness、基本色・法線・AO・発光、MASK・BLEND、KHR_texture_transform、KHR_materials_emissive_strength を使えます。UV0を使い、接線を省略したメッシュは画面微分から法線の接線枠を求めます。両面はG6の範囲です。両側の法線が必要な場合は厚みのある閉じた形状にするか、材質ファクトリーで裏面を処理します。clearcoat、transmission、未対応の必須拡張とUV1以降は具体的な診断を返します。
