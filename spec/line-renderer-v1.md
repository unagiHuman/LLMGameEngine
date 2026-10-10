# 点列のLine Renderer・公開C#契約

2026-10-09。`Engine.Rendering.Vulkan.RenderLineDefinition`は、任意の点列から世界単位幅の線Meshと任意のunlit Materialを作る公開engine helper。既存`ForwardMesh`／32byte Position・Normal・UV、`RenderSceneBuilder.SetGeometry`／`TryEdit`、通常Surface／Forward blendを使い、Backend／頂点ABI／packet／保存schemaを増やさない。

参照したUnityの機能は[Unity 6のLine Renderer properties](https://docs.unity3d.com/6000.0/Documentation/Manual/class-LineRenderer-line-renderer-properties.html)と[SetPositions](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/LineRenderer.SetPositions.html)。点列、幅と色、向き、連結と端、UVを扱う用途を対応させる。Unity componentのbinary互換や同じpixel結果を意味しない。

| 操作 | このengineの入口 |
| --- | --- |
| 点列と点数 | `new RenderLineDefinition(positions, options)`／`PositionCount`／`Positions` |
| 全点／一点更新 | immutable `WithPositions`／`WithPosition` |
| 世界座標／local座標 | 世界点を渡す／local点へ明示`WithTransform(localToWorld)` |
| 線の全幅と変幅 | `RenderLineOptions.Width`／`WidthCurve` |
| HDR色とopacity | `ColorGradient`／`EmissionScale` |
| Camera向き／固定法線 | `Alignment=View`／`FixedNormal`と`Normal` |
| 始点・終点を接続 | `Loop=true` |
| テクスチャUV | `TextureMode=Stretch`／`Tile`と`TileLength` |
| 角 | `Corner=Miter/Bevel/Round`、`MiterLimit`／`CornerSegments` |
| 端 | `Cap=Butt/Square/Round`、`CapSegments` |
| MeshとMaterial | `CreateMesh(id,camera)`／`Material(entry,blend)`／`MaterialBinding` |

Definitionは入力点と2種類のkey配列を検査してコピーし、read-only viewを返す。`With...`は旧版を変えず新しいDefinitionを返す。生成するMeshの配列も毎回独立したsnapshot。Sceneへ渡した後は既存Sceneの所有copyとrevision契約に従う。動的点列をCPUで生成してGPUへuploadする方式で、前の解析GPUトレイルSampleと転送・保存の範囲を区別する。

点は2〜1024個、成分は有限±1e6m。線の`Width`は直径・世界mで0〜100。幅curveは2〜8個の`RenderLineWidthKey(Position,Multiplier)`、Multiplierは0〜16。色gradientは2〜8個の`RenderLineColorKey(Position,ColorLinear)`、RGBはlinear HDR 0〜10000、Aはopacity 0〜1。両key集合は0と1を端に持ち、単調増加・隣接差1e-6以上。curveとgradientの位置は重複除去後の累積世界arc lengthを正規化した値。幅は各断面でpiecewise linear補間し、間をtriangleで接続する。色はMaterialのFragmentでpiecewise linear評価する。Hermite curveや点indexによるsamplingは暗黙に行わない。

連続点間の距離1µm未満をcoalesceし、Loopの最後に重複した始点があれば除く。閉じた線は3個以上の異なる点を要し、それ未満は有限のcollapsed Meshになる。Loopでは幅curveの始終Multiplier一致を要求する。色の始終差は許可し、closing segment末端と始点に明示した色境界を作る。全点同一も4頂点・面積0のMeshにする。幅0、180度折返し、視線とtangentの平行でもfinite Position、非zero Normal、finite UVを保つ。幅curveの形を細かく出す場合は点列も増やす。keyだけではMeshを自動細分化しない。

View alignmentは現在の`ForwardCamera`を必ず明示して再生成する。Perspectiveでは各点からEyeへ、OrthographicではCameraの保存ViewDirectionへ向ける。固定法線では`Normal`を使う。向きが平行な場合は最も平行でない世界軸から安定したsideを作る。Miterの半幅に対するoffset倍率は`MiterLimit`1〜16で制限し、急角度・反転でBevelへ戻る。Round角の分割は1〜16、Round端の分割は2〜16（他の端はCapSegments1を許可）。直線端のSquareは半幅だけ接線方向へ延長し、Roundは半円を足す。自己交差する線やnonplanarの折返しを幾何unionや透明sortとして処理しない。

`WithTransform`は有限affine行列からworld点を作り、幅はworld mのまま保持する。FixedNormalはinverse transposeで変換し、逆行列や法線が不成立なら拒否する。非均等scale・反転・translationに対応する。Scene instanceはidentity Worldで描く。非identity Worldをさらに掛けると、そのscaleは既に生成した帯幅にも作用する。

UV.yは断面0〜1、UV.xはStretchで累積長0〜1、Tileで累積世界長／`TileLength`。TileLengthは1e-4〜1e6m。閉ループのclosing segment末端は最後のUを持ち、始点へ接続する。UVを生成時にfractionで折り返さない。通常Meshとして任意の公開Material／Texture2D samplerへ渡せる。組込`Material`はproceduralな色gradient／edge featherのunlit Surfaceで、画像textureを読み込まない。

組込Materialは3個のFragment Nativeと1個のscalar uniform `lineUvLength`を使う。`MaterialBinding(material,programId)`またはbinding overloadが現DefinitionのUvLengthへ更新し、他のbindingを保持する。点・線の全長が変わってもCookし直さず同Materialを使える。gradient・feather・EmissionScaleなど構造的な見た目変更は新MaterialのCookを要する。`UvLengthUniform`の値を独自に変更して対応を壊さない。

AdditiveはRGB×opacity×edge coverageをEmissionへ一度掛け、CastShadow=falseにする。PremultipliedではEmissionへopacityを掛けず、Surface alphaとして渡して既存backendが一度掛ける。Opaqueはalpha／featherを使わない。Materialに指定したblendとForwardMaterial.Blendを合わせる。複数線の一般alpha透明、局所shadow、tangent-based Normal mapping、任意attachmentの履歴、Temporalと前頂点Motionを追加した扱いにはしない。

GPU資源・候補適用・回収は既存ownerに従う。Definitionの点列はScene入力で、Pipelineのowned保存物へ自動追加しない。SaveCurrentは受理済みShader／Material defaultsとuniformを保存する。coldには同じScene mesh入力が必要。rootの並行制作と限定製品の検証結果は[進捗](../plans/line-renderer-progress.md)へ分けて記録する。再利用の入口は[Line Lab](../assets/showcase/line-renderer-lab/README.md)。
