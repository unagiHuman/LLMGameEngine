preview GIFはローカルのみのLLM解析用で、リポジトリには含まれない。必要時に生成し、解析後は削除してよい。記録されたパスや録画情報は参照用で、ファイルの存在を保証しない。

# 点列のLine Renderer

任意の点列から線を描く公開`Engine.Rendering.Vulkan.RenderLineDefinition`のSample。幅と色が変わる青紫のwave、丸い角と端を持つmagentaのbolt、local座標からworldへ変換するgoldの閉ループを一緒に描く。点列を毎frame更新し、同じCook済みMaterialを使う。

![波線・稲妻・閉ループの実GPU録画](preview.gif)

6秒、960×540の実録画。実1080p GPU Captureを100msのsimulation間隔で60枚取得し、縮小とGIF palette変換だけを行った。生成画像・補間frameは含まない。10fpsのCapture間隔は実機の描画FPSを表さない。

AI用の識別子は`render.point-lines`。[ai-sample.json](ai-sample.json)にLive入口、Source、調整箇所、確認範囲を登録する。このmetadataはLive用のsource manifestとは別。Live Sourceには[line.json](line.json)を指定する。

`Scene.cs`、`LineAppearance.cs`、`Module.cs`と`line.json`を一緒に複製する。`RenderLineDefinition`を含む更新済み`Engine.Rendering.Vulkan` DLLが必要。公開helperはengine側にあり、Sampleの3個のC#からそのまま使う。配布SDKへの同梱とAuthoring Catalogの更新は別工程。

```csharp
var line = new RenderLineDefinition(
    [new Vector3(-1, 1, 0), new Vector3(0, 1.5f, 0), new Vector3(1, 1, 0)],
    new RenderLineOptions {
        Width = .08f, Cap = RenderLineCap.Round, Corner = RenderLineCorner.Round,
        ColorGradient = [new(0, new Vector4(.05f, .6f, 1, 1)), new(1, new Vector4(.7f, .08f, 1, 1))]
    });
var material = line.Material();
var mesh = line.CreateMesh("beam", camera);
composer.Material("lineSurface", material);
var binding = line.MaterialBinding(material, "lineSurface");
// Additive ForwardMaterial.ProgramBindingへbindingを渡す。
// Scene instanceはWorld=Identity、CastShadow=false。

var moved = line.WithPosition(1, new Vector3(0, 1.8f, .2f));
var candidate = moved.CreateMesh("beam", camera);
var updatedBinding = moved.MaterialBinding(material, "lineSurface");
// Scene.TryEditの中でcandidateとupdatedBindingを同時に適用する。
// 全体の登録と更新はScene.csのLineLabScene.Frameを参照。
```

点列は2〜1024個。幅curveと色gradientはそれぞれ2〜8keyを使い、0と1を端に持つ単調増加の位置を指定する。位置は重複coalesce後の累積世界arc lengthを正規化した値。`Width`は世界mの全幅で、幅curveは各断面で線形に採取する。細かい変幅を表すには点列も増やす。HDR色とopacityはMaterialのFragmentで線形に評価する。

| 調整したい内容 | 主な入口 |
| --- | --- |
| 点列・移動・形状 | `Scene.cs`の`Wave`／`Bolt`／`Ring`、`WithPositions`／`WithPosition` |
| 幅と色 | `RenderLineOptions.Width`／`WidthCurve`／`ColorGradient`／`EmissionScale` |
| 向きとlocal座標 | `Alignment`／`Normal`、`WithTransform`、`RingTransform` |
| 連結と角と端 | `Loop`、`Corner`／`MiterLimit`／`CornerSegments`、`Cap`／`CapSegments` |
| texture用UV | `TextureMode=Stretch/Tile`／`TileLength` |
| 背景の材質と光・Bloom | `LineAppearance.cs`、`Scene.cs`の`Compose` |

View alignmentは現在のCameraを渡してMeshを生成する。FixedNormalは明示した法線へ向ける。Sampleのringはlocal座標の点列を`WithTransform`でworldへ焼き、全ての線をidentity World instanceで描く。非均等scaleを焼いても幅の指定は世界mのまま保持する。

StretchはUV.xを全長0〜1、Tileは累積世界長／`TileLength`として出す。UVを先にfractionで折り返さない。画像textureが必要なら生成MeshのUVを通常の公開Material／Texture2D samplerへ渡す。組込Materialは画像なしのunlit gradientとedge feather。Additiveのopacityとcoverageは発光へ一度掛け、CastShadow=falseとする。

`Frame`は全candidateを先に生成し、ひとつの`Scene.TryEdit`でGeometry・Materialのlength uniform・Cameraを更新する。新しい点列へ変更した後も`MaterialBinding`で現在の`lineUvLength`を更新すると、全長の変わったTile線でもgradientを保てる。点列と全長だけの変更ではMaterialをCookし直さない。色gradient・feather・EmissionScaleを変更するときは新MaterialをCookする。

このSampleはCPUで任意の点列とMeshを生成してGPUへuploadする。未知attachmentの過去位置を記録する自動trailではない。[双彗星の連結トレイル](../vfx-trail-lab/README.md)は有限の作者軌道からGPUで解析再生成する別の例。一般の複数線alpha透明、自己交差の幾何union、Temporal／前頂点Motion、局所ShadowはこのAPIに追加していない。

`SaveCurrent`は受理済みShader／Material defaultsとuniformを保存する。DefinitionのCPU点列やScene MeshはPipelineへ自動保存しないため、cold復元には同じScene Mesh入力を与える。

凍結したWindows CoreCLR／Forward／GPU1製品で、CPU／Cookを含むfocused38項目を確認した。点列・keyのsnapshot、幅・UV・向きの独立計算、丸い角と端、Loop seam、degenerateと入力拒否、全長更新時のMaterial再Cookなし、actual GPUのHDR色・opacityを検査している。1e-7という小さいTile UV長でもgradientが終点まで保たれることを確認した。

描画後のMaterial／defaults保存は40,951bytes、既存512KiB内。同じcaller-supplied Scene Meshを渡したbindingなしcoldでHDRと表示画像がexact一致した。失敗したMaterial候補の旧owner保持、全native資源の回収も確認した。Core／Rendering DLLとLive hostは再利用し、新しいCPU helperをVulkan DLLへ追加した限定製品。全root Buildと配布SDKの認証へ拡張しない。

Sampleは7作者Pass／5Compute／7Buffer／0History。実1920×1080 producerから1440×810共有Presentへ、NoProfile360frame／Camera359変更とProfile180frame／Camera179変更を確認した。通常画像転送0、producer／consumer／共有handleを回収した。CPU Meshの通常GPU uploadは行っている。

Live初期のShader／Plan保存は256×144設定で226,342bytes。focusedの線構成の40,951bytesとは別の保存物で、CPU点列やScene Meshの自動owned保存を意味しない。Profileのwarm150frameでnative13stageのfirst-startからlast-endは中央値1.803024ms／p95 3.379208ms。共有publication copyとconsumer Presentは範囲外で、安定60FPSの認証ではない。APIの機能確認と、全視点の制作品質・他Targetの確認範囲を分けて記録する。

詳細な入力上限、丸い角と端、closed seam、finite fallback、保存とblendの契約は[公開C#仕様](../../../spec/line-renderer-v1.md)、実行条件と検証原本は[進捗](../../../plans/line-renderer-progress.md)を参照する。
