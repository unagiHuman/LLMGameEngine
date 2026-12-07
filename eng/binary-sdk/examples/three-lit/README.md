# 太陽の影と霧

Windows の `game-three` に `AuthorShaders/ThreeScene.cs` をコピーします。`MeshStandardMaterial` の地面、箱、球を `HemisphereLight` と `DirectionalLight` で照らします。2 秒で太陽の位置・色・強さを更新します。

`renderer.shadowMap.enabled` と `sun.castShadow` で影を作ります。箱と球は `castShadow`、地面は `receiveShadow` を設定します。`Scene.fog` はカメラからの視深度で色を混ぜます。
