# glTF のモーフターゲット

`GltfSceneImporter` はプリミティブの POSITION、NORMAL、TANGENT の相対差分を読み込む。法線の基点が必要で、TANGENT の差分には基点の接線も必要。差分のアクセサーは FLOAT の VEC3 で、通常・疎形式を同じ検証で読む。メッシュの既定ウェイトは省略時に全てゼロで、ノードの値があればメッシュの値の代わりに使う。同一メッシュの全プリミティブでターゲット数を揃える。

`IncludeSkinsAndAnimations: true` で、LINEAR、STEP、CUBICSPLINE の weights チャンネルも読み込む。ウェイトは有限な浮動小数点値で、負数や 1 を超える値も指定できる。ミキサーはノード単位にウェイトを補間する。通常レイヤーの重みが 1 未満のときはノードの既定値が残りを埋め、加算レイヤーでは指定した時刻からの差を足す。サンプルした `SceneGraph` はウェイトを `gltf.morphWeights` コンポーネントに保持する。バージョン 1 は有限 float の往復表現を文字列配列で保存する。

## ゲーム側の最小例

```csharp
using Engine.Assets;
using Engine.Rendering;

var asset = GltfSceneImporter.ImportFile("face.glb", new(IncludeSkinsAndAnimations: true));
var scene = new RenderSceneBuilder();
using var face = GltfAnimatedInstance.Register(asset, scene, "face");
var index = face.GetMorphTargetDictionary("node/0")["Smile"];
face.SetMorphWeight("node/0", "Smile", 0.7f);
var applied = face.GetMorphTargetInfluences("node/0")[index];
// カメラを登録し、ここで BuildFrame して Windows Vulkan で描く。
```

`mesh.extras.targetNames` のないモデルでは `"0"`、`"1"` のような添字文字列を使う。上の例は skeleton のゲーム側で宣言する。毎フレームの宣言には `GltfSceneAsset.Declare` で既定値またはクリップを選ぶ方法もある。スキン付きモーフには `RegisterGpuSkinned` を使う。CPU スキニングとの併用は `GLTF_MORPH_CPU_SKINNING_UNSUPPORTED`、共有静的バインディングは `GLTF_MORPH_BINDING_REQUIRED` を返す。

## Vulkan の実行と予算

同じ compute dispatch で、基点に各差分とウェイトの積を足してから関節変換を適用する。接線の符号は基点を引き継ぎ、スキニングの反転を反映する。色と影は同じ頂点を使う。固定の差分は1頂点・1ターゲットあたり48 byte。各プリミティブの GPU 所有者は差分、現在・前回ウェイト、出力バッファを予算に計上する。更新時はウェイトだけを関節パレットと同じバッファに送る。

既定は8ターゲット、明示した `GltfImportOptions.MorphDeviceBudget` と対応するシーン・レンダラーの DeviceBudget では最大64。入力・実 GPU メモリの上限も適用する。Three.js r187 の WebGL はモーフを配列テクスチャに配置し、デバイスとシェーダーの制約で扱える数が決まる。エンジンでは上限内のすべての非ゼロウェイトが寄与する。

deferred の変形 motion は前回描画が成功したウェイトを使い、既存の GPU スキニングと同じく1つの不透明な identity-world インスタンスが必要。Forward の TAA と motion blur への変形の接続は今後の作業。WebGPU、Scene Document、単独 GBuffer、GPU フレームの重ね合わせ、独自頂点材質との併用は診断で拒否する。

