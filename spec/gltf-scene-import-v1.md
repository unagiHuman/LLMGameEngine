# GLB／glTF Scene・PNG／JPEG取込 v1

2026-10-18。[制作基盤G1](../plans/instant-game-capability-roadmap.md)のP0-01／04／05を進める。新しい`Engine.Assets`は既存`Engine.Gameplay.SceneGraph`／Prefabと`Engine.Rendering`を参照し、物理・描画Backend・旧Diagnostics.GltfImporterを置き換えない。

## 公開入口

```csharp
var asset = GltfSceneImporter.ImportFile("models/prop.glb");
// メモリーと明示resolverでも同じ入口を使用できる。
// GltfSceneImporter.Import(bytes, uri => resources[uri]);
var hierarchy = asset.CreateHierarchy();
using var registered = GltfRenderBinding.Register(asset, sceneBuilder, "prop");
using var instance = registered.Instantiate("prop-01", Matrix4x4.CreateTranslation(2, 0, 0), firstObjectId: 100);
instance.Hierarchy.SetLocalTransform(instance.Identity.RootId, Matrix4x4.CreateTranslation(3, 0, 0));
instance.UpdateTransforms();
// sceneBuilder.BuildFrame(binding, "camera")で最終Camera・投影も検査し、既存Rendererへ渡す。
```

`ImportFile`は同じフォルダ以下の依存を読み、URIをdecodeして既存SafePathで検査する。親への脱出・絶対path・redirected pathを拒否する。ネットワーク取得は暗黙に行わない。メモリー版のresolverは呼び出し側が所有し、戻したbytesをImporterが複製する。URIごとに一回だけ取得し、依存URI／SHA256／byte数を保存する。

## 静的Sceneの対応

- glTF 2.0 JSON、GLB version2のJSON／BIN chunk、外部buffer／image、base64 data URI。GLB未知chunkは規約に従いskipし、長さ・整列・順序・重複を検査する。
- Scene選択、Nodeの親子、matrixまたはTRS、複数Mesh／primitive／material、同Meshの複数Nodeからの参照。Node名とextras／extensions／camera番号を保持する。glTFのcolumn-major matrixをSystem.Numerics row-vector表現へ対応させる。循環・複数parent・不正rootを拒否する。
- bufferView offset／stride、accessor offset、float POSITION／NORMAL／TANGENT、floatまたはnormalized unsigned UV／COLOR、unsigned8／16／32 index、疎accessorのzero初期値／既存値への上書き。範囲・整列・個数・疎indexの昇順・有限性を検査する。
- triangle／strip／fanを既存indexed triangleへ接続。NORMAL欠落時はflat face Normalを生成する。元のdegenerate triangleは無面積であり、生成Normalは有限placeholderを使う。
- coreのbase color／metallic／roughness、normal／occlusion／emissive／metallic-roughness texture参照、alpha mode／cutoff／double-sidedを取込データとして保持する。Tangent／Vertex Colorも保持する。

現在、skin／animation／morph、圧縮Mesh・必須extension、POINT／LINE、UV1等の追加属性は具体的な診断で拒否する。rig／clipはG5、追加の材質・描画経路は後続工程。静的取込の確認を全glTF仕様の対応へ拡張しない。

sourceと依存の合計は64MiB、Cookした画像／Geometryの論理payloadも64MiB。buffer／accessor等の個数を有界にし、既存Meshの65536頂点／196608 index、Scene Graphの4096nodeを維持する。Node／primitive数が多い素材も、描画への登録では既存Rendererの128Mesh／128Material／4096instanceへ従う。論理payloadは総CPU／VRAMの実確保量ではない。

## 画像Cook

`ImageAssetCooker.Cook/CookFile`はPNG／JPEGを`ImageAsset`の所有RGBA8へ変換する。上左原点、非乗算alpha、各辺1〜1024。大きい画像を黙って縮小しない。`ToTexture`で色空間・Filter・Address・mip・alpha無視を明示し、既存Texture2DAssetのsRGB mipを再利用する。

既定decoderはWindows WIC。各呼出しでCOM初期化／解放を管理し、memory streamの全寿命中bytesをpinし、frame／converter／decoder／stream／factoryを解放する。独自decoderは`IAssetImageDecoder`で供給できる。Cook後のRGBAと既存Render Scene DocumentはWindows codecを必要としないが、今回Browserでの実Cookは未確認。Font／Audioの共通CookはP0-04の残務。

## 描画へのBindingと制限

`GltfRenderBinding.Register`で選択Sceneが参照するMesh／Materialだけを一回登録し、複数instanceが共有する。各instanceは独立の既存SceneGraph／Prefabを持ち、編集後の`UpdateTransforms`が表示Worldをまとめて更新する。座標・ComponentをSimulationへ暗黙に書き戻さない。

登録・生成・同期・削除には既存`RenderSceneBuilder.TryEdit`を使う。ID衝突・容量・材質対応外・不正Worldなどで部分採用しない。最終Cameraを含む検査は従来どおり`BuildFrame`で行う。instanceをDispose後に共有BindingをDisposeする。使用中の共有資源削除は拒否する。GPU所有は既存Rendererが管理する。

既定Forward adapterはopaque base-color textureとscalar metallic／roughness。glTF OPAQUEの規約どおりfactor／imageのalphaは表示時だけ無視し、元の画像データは保持する。linear filterには既存のsRGB対応MaterialShaderPackageを使う。旧固定UNORM Shaderでは`TEXTURE_LINEAR_REQUIRES_SRGB_SHADER`となるため、サンプルは公開Cook済みMaterialを使用する。

2026-10-19の[独立sampler](texture-independent-sampler-v1.md)で、core min 6種／mag 2種／S/T各3種をWindows Forwardのbase-colorへ接続した。Mirror・軸別wrap・混在filterも扱う。独立設定にはversion2対応のCook済みMaterialを使い、旧Shaderへの適用は`TEXTURE_SAMPLER_SHADER_VERSION`で拒否する。以前は拒否していた[Khronos BoxTextured](https://raw.githubusercontent.com/KhronosGroup/glTF-Sample-Assets/main/Models/BoxTextured/glTF/BoxTextured.gltf)を実GPUで確認した。

normal／MR／occlusion／emissive map、alpha blend／mask、double-sided、非白Vertex Color等の標準adapterは残務。`materialFactory`から公開Material Programへ接続する入口はあるが、名前付きTextureの独立samplerとWebGPUは未接続である。汎用Loader全体は限定対応として管理する。

`AssetImportException`の`Code`／`Location`／`Detail`を診断入口とする。`ASSET_PATH_ESCAPE`、`GLB_HEADER`、`GLTF_ACCESSOR_BOUNDS`、`GLTF_HIERARCHY`、`GLTF_FORWARD_MATERIAL_CAPABILITY`、`GLTF_SAMPLER`、`GLTF_BINDING_REJECTED`など。描画時のShader／Target不適合はRendering側の診断で区別する。静的な公開データの取込であり、任意コードのGPU sandboxではない。

## 使用例と検証

- [独立した実GPU例](../examples/GltfSceneStarter/README.md)：エンジンDLL参照から取込・共有登録・階層更新・近遠／Camera移動を実描画する。
- `pwsh -File eng/verify-asset-import.ps1`：Windows CoreCLRのCPU検証。
- `pwsh -File eng/verify-asset-import.ps1 -Runtime NativeAOT`：新しいWIC Interopを含む対象検証。固定Native工具／Windows SDKを使用する。

実行結果・製品・失敗原本・未確認は[進捗](../plans/instant-game-gltf-progress.md)に記録する。SDK同梱、一般ゲームHost、Browserでの取込／描画、Physics／Gameplayの自動Binding、参考画質や長期60FPSはこの契約の実装名だけで達成済みとしない。

形式の基準：[Khronos glTF 2.0仕様](https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html)。WICのstream寿命：[InitializeFromMemory](https://learn.microsoft.com/en-us/windows/win32/api/wincodec/nf-wincodec-iwicstream-initializefrommemory)、RGBA変換：[FormatConverter.Initialize](https://learn.microsoft.com/en-us/windows/win32/api/wincodec/nf-wincodec-iwicformatconverter-initialize)。
