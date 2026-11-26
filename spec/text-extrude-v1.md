# Windows の押し出し文字

`WindowsTextRasterizer.Extrude` はインストール済みのフォントを DirectWrite で整形し、字形ごとに `GetGlyphRunOutline` を呼ぶ。直線とサンプリングした三次曲線を輪郭にし、包含関係と fill rule で穴を分ける。既存の `PrimitiveFactory.Extrude` で表・裏・側面・任意の bevel を作り、一つの `ForwardMesh` にまとめる。XY 平面、Y 上向き、文字の基準線を原点として +Z に押し出す。`Size` は em のワールド長。

Windows 上で一度 Cook し、通常の Mesh として登録・保存する。描画時にフォントを再度開く必要はない。フォントや Windows のフォールバック差は Cook 結果に反映される。通常の Scene 資源や DeviceBudget、マテリアル、影の処理を使う。

1行・128 UTF-16単位、最大4,096輪郭点、65,536頂点、196,608インデックス。三次曲線は2〜24分割、bevel は1〜8段。縦書き、立体化できる単色輪郭の無い文字、複雑な交差輪郭は対象外。無効な設定は `TEXT_EXTRUDE_*`、指定済み予算超過は標準の予算診断を返す。SDF／MSDF は対象外。小さいラベルには既存 `WindowsTextRasterizer.Cook` の bitmap quad を使える。
