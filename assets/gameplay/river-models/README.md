# River Spear：Blender素材

Blender MCPから既存の鮎を複製・軽量化し、川石4種類を制作した。鮎の原本 `artifacts/blender-ayu-20261018/ayu.blend` は変更していない。原本SHA-256と公開参考資料はmanifestと元のasset.jsonに対応する。写真をテクスチャには使用していない。

- `river-assets.blend`：編集用Scene、鮎と4種類の石、確認用Camera／照明。
- `ayu-game.glb`：元の約22cmの寸法を保った軽量版。体・ひれと尾の2Mesh。
- `river-stones.glb`：4種類の正規化Mesh。用途に合わせて拡縮する。
- `manifest.json`：ゲーム用FMV1 Mesh／RGBA8 atlasのhash・頂点数・範囲・制約。
- `author.py`：元の鮎を開いたBlenderでMCPから実行。専用Collectionを新設し、元Collectionを変更しない。
- `presentation.py`：author.pyの後に実行するGLB／確認Sceneの保存と実レンダリング。

ゲームは `src/Samples.LanternTrail/Assets/River` の6 Mesh／2 atlasをAssemblyへ埋め込み、公開 `ForwardReloadPayload.DecodeMesh`／`Texture2DAsset`／`RenderSceneBuilder` で使用する。GLB全体をエンジンが実行時importできるという意味ではない。Shader／Source tree／Blenderを配布先へ要求しない。

ゲーム座標は頭が+X、上が+Y。現行ステージの大きさに合わせ鮎を3倍（全長約66cm）で使用し、胴体の命中proxyは半軸250mm＋半径65mmの向き付きcapsuleへ変更した。尾ひれだけをhingeで振る静止素材で、骨格や柔らかい胴体変形は未実装。共通Windows／Webの現行opaque材質に合わせ、ひれの透過・微細Normalは省略した。

大岩のMeshは正規化ellipsoidの内側に収まり、保守的な命中proxyと対応する。小石は既存の装飾扱いを継続し、実Meshの最下点を川底へ接地させる。石の4種類は花崗岩・粘板岩・緑色石・砂岩を意識した創作で、地質学的同定ではない。
