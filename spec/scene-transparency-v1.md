# 共通Sceneの透明・加算合成 v1

2026-10-21。P1-38の初回範囲。標準HDR Forwardのdefault GGX材質で、任意のaffine Worldを持つ複数Meshをカメラ依存で合成する。既存Opaque／Additive／作者順Premultipliedの契約を維持する。

```csharp
builder.AddTransparentMaterial("glass", new(.1f, .7f, 1, .45f), textureId: "coverage");
builder.AddTransparentMaterial("glow", new(1, .3f, .02f, .6f), additive: true);
builder.AddInstance("pane", "vertical-quad", "glass", world, 100, castShadow: false);
```

WindowsのLinear対応は、配布SDKの所有パッケージを指定して使う。

```csharp
var alphaPaths = paths with {
    MaterialPackage = MaterialShaderPackage.Load(Path.Combine(sdkShaders, "material-alpha/package.json"))
};
using var renderer = new ForwardRenderer(alphaPaths, settings, pipelineShaders);
```

エンジン開発時のCook入力は`MaterialShaderAuthoring.StraightAlphaFragment()`。Webは同じIRのSurface wrapperからVertex／Fragmentの両方をCookし、instanceのcolor／materialを両Stageともflatにする。

- `AlphaBlend` はstraight RGBの `src.rgb * src.a + dst.rgb * (1-src.a)`、`AlphaAdditive` は `src.rgb * src.a + dst.rgb`。線形HDRで合成した後、既存Tone処理を一度だけ適用する。alphaは色factor×texture alpha。factor／textureのRGBは従来の色空間を維持する。
- 不透明物の後、透明／加算を一つのqueueにして奥から手前へ描く。不透明Depthを検査し、透明はDepth／Object IDへ書き込まない。宛先alphaも保持する。影を投げる指定は拒否する。
- `RenderSceneTransparency.Sort` は変換したlocal AABB中心の射影方向深さで順序を決める。Perspectiveはclip W、Orthographicはclip Z。同深度はObject ID昇順。camera変更ごとに共通C#で再計算し、Webへはその順序のframeを送る。Object ID／所有Mesh／Materialを並べ替えて破壊しない。
- Web packet schema7は各materialにblendを明示する。旧opaque packet2〜6は同形式を維持。初回Web Hostは32instanceまで。未知Blend／不正alpha／無効transform／不適合pipelineは描画前に拒否する。
- Windowsはdefault HDR Forward＋独立blend対応GPU。Webは`WebGpuForwardHost`。Deferred／GBuffer、Motion、Layer、custom Material programとの合成は今回未対応で、具体的に拒否する。
- Linear filterは`MaterialShaderAuthoring.StraightAlphaFragment()`をCookした`shaders/material-alpha/package.json`をWindowsの`ForwardShaderPaths.MaterialPackage`へ指定する。専用ABIは`engine-straight-alpha-surface-v1`。sRGB imageからdecoded texelを読み、既存のfloat補間を適用し、RGBはstraight、alphaは線形coverageとして別々に扱う。Webの同IRはraw RGBA8の各texelをdecodeしてから補間する。rawの旧alpha ShaderはNearest限定のまま。
- `StraightAlphaEntryPoint`はSurface IRへ明示markerを保持する。初回はidentity Vertex・既定sampled／factor／metallic／roughness等の入力、default HDR Forward packageに限定する。追加resource／user uniform／Temporal／独自LightingRadiance、名前付きlibrary、Screen Data／GBufferは明示拒否する。旧opaque／masked／premultipliedのABIやIRを置換しない。
- Windowsは既存version2の独立samplerも維持する。共通Web packetは従来のNearest／Linear・Clamp／Repeat表現で、独立min／mag／U／V指定は従来どおり未対応診断とする。
- Object単位のsortであり、交差Mesh・同一Mesh内の自己重なり、OIT／屈折／色付き透過影は提供しない。必要に応じてMeshを分割する。透明Objectの選択はCPU Pickingを使い、GPU ID診断は背後の不透明物を指す。

主要確認は半透明2層と加算の実画素、camera反転時の順序、不透明遮蔽、alpha0、近遠／短いmouse移動、不正候補の旧frame保持とGPU資源回収。対象Buildと配布DLLからのCoreCLR／NativeAOT／WASM、実Chromeを確認し、代表GPU時間・所有メモリを短く記録する。全Target／全template・写実品質／安定60FPSの認証ではない。
