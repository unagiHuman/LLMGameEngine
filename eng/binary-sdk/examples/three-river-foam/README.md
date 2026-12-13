# 渓流の泡

加算合成とインスタンスの API を試す作例です。写実的な水面の出発点には向きません。写実向けには[流れの場・前フレームの泡・深度合成](../../docs/threejs-differences.md#river-water)を参照してください。

Windows の `game-three` に `AuthorShaders/ThreeScene.cs` をコピーします。3,000 枚の加算の泡と、`OneFactor`／`OneMinusSrcAlphaFactor` で重ねる水際の泡を、それぞれ一つの `InstancedBufferGeometry` で描きます。水面の光と岸の石には `InstancedMesh` を使います。石の透明度は材質の `opacity`、各石の色は `setColorAt` で設定します。

視点 2 は加算の泡を 0 枚に、視点 3 は 1,750 枚にします。視点 3 では `aFoam` の先頭行も動かし、`needsUpdate` で更新を通知します。
