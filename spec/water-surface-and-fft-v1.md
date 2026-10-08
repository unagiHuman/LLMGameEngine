# 水面屈折・吸収色・泡・GPU FFT v1

2026-10-08、制作ロードマップ10.52／R27の初回範囲。実測と合否は[専用進捗](../plans/water-surface-and-fft-progress.md)を参照する。標準C#から型付きShader／Pass／Resourceを組み立てる。[一般Compute→Geometry](compute-geometry-and-ocean-v1.md)を共用し、通常制作に水専用Backendの編集を要求しない。

## 一般の同視点Layer

`RenderAuthoringComposer.Deferred(..., layers: [...])`に`RenderDeferredLayerAuthoringDefinition`を渡す。`RenderSceneSelection.Include/Exclude`は所有コピーしたObjectIdを明示する。重複・0・4096件超を拒否し、各FrameのSceneにないIDは`DEFERRED_LAYER_OBJECT_ID`で拒否する。最初は最大1 Layer、Windowsの`same-view-deferred-layer-v1`、同Scene／Camera／解像度／Surface Layout／Geometry Programを共用する。

Primaryの全instance table／baseInstance順序と生成頂点を共用し、Layerでは描画maskだけを変更する。Geometry、Layer Geometry／Lighting、Postを同じfused Submit／Fenceへ記録する。背景専用のCPU画像転送や別FrameのCaptureを通常表示へ挟まない。独立照明宣言も一般C#の`RenderGBufferLightingDefinition`を使う。LayerのShadowは全Sceneのcasterを対象とする。

`RenderDeferredOutputs.Layers[id]`から`Color`と名前付き`Depth`を取得する。Depthは同じShader ABIの`depth2D`を使うが、Binding／Graph／native descriptorは正確なLayer資源へ接続する。Colorの意味はLinearColor、Depthはdevice zero-to-one。PrimaryのDepthと取り違えない。`InspectDeferredLayer`、`ReadDeferredLayerGBuffer`、`ReadDeferredLayerLighting`は実資源・選択・Geometry／Lighting世代を示し、Readは明示診断だけである。

専用予算はPrimary＋Layer全資源を含む。既定64MiB／最大256MiBを維持する。2つのStandard G-buffer＋2 HDRだけで1080p約284.77MiBになり、追加出力なしでも現在の上限を超える。今回の同解像度構成を1080p対応済みと扱わない。軽量背景／packed attachment／低解像度Layerは後続である。非fused実行を黙って代替しない。

Deferred JSONはLayer使用時のみschema4、ColorPlanはLayerまたは名前付きDepth使用時のみ21。旧schemaは旧出力を保つ。現在のLayer Binding、全Cook製品、選択、依存をowned保存し、cold復元で再実行する。`SetDeferredLightingBatch(..., layers: ...)`と`ReloadDeferredLighting(..., layers: ...)`は既存の検査・失敗旧版保持を使う。Layerだけの照明変更もappearance-changeを作り、依存Historyをcoldへ戻す。候補では未使用Layer HDRも全finite検査する。

## GPU FFT波

`OceanFftAuthoring.Build(OceanFftSettings)`は初回にseeded Phillips係数を生成し、signed16に量子化した所有RGBA8 Data textureへ格納する。通常のTime変更はTextureを再生成・転送せず、型付きUniformだけを変更する。

`Compose(composer,prefix,meshId)`はスペクトル時間発展、行radix-2逆FFT、列逆FFT、32B頂点packを普通のCompute／Bufferとして宣言し、公開`GeometryVertices`へ接続する。N=8または16を明示する。N16は10 Compute／10 Buffer、N8は8。実行中の直接DFTではない。CPUのdouble DFTは診断oracleだけである。

Hermitian対称のheightから、複素packed derivativeと同じ逆FFTを使ってnormalを生成する。DCとNyquist-axisは0、周期端はN+1の複製knotsで閉じる。量子化後係数の総和から全Timeを覆う保守的Boundsを作り、既存GPU guardへ渡す。GPU結果は描画だけであり、権威あるSimulationへ直接戻さない。

`OceanFftComposition.TimePassId`と`recipe.WithTime(time)`から`job.SetParameters`する。Stage数のため、水面合成と組み合わせる際は作者が`RenderResourceProfile.Extended`を明示する。内部で上限を緩めない。choppy水平変位、複数cascade／LOD、tessellation、正確な前変形Motion、浮力・流れは未対応。

## 屈折・水深色・泡

`WaterSurfaceAuthoring.Build`は数値ComputeでRGBA=(背景UV.xy, optical path, foam coverage)を生成し、Color Passで合成する。UV=(-1,-1)は水でない画素。Shader・Buffer・Passの出所を公開し、別の公開Passから信号を使うこともできる。

背景Layerは**水面ObjectIdだけをExclude**する。helperはExcludeかつ非空を検査するが、どのObjectが水であるかは作者の契約である。Primary Depthと背景Depthの差、air-side normal、有限の座標復元から水面を判別する。同Depthの不透明前景は元色を保持する。

Snell方向を画面へ投影し、最大3回の背景Depth補正を行う。nearest Depthの復元はtexel中心を使い、Colorは連続UVのlinear samplingを使う。画面外、背景なし、前景に遮られた移動先などは明示した元背景UVへ戻す。これはscreen-space近似で、画面外のray、複数水面、屈折する物体の完全visibilityを解くものではない。背景のない光路は`MaximumOpticalPath`、取得光路もその上限へclampする。

吸収は`exp(-Absorption*path)`、残りを`ScatteringColour`へ寄せる。係数の単位はScene world unitの逆数。これは限定のBeer-Lambert＋指定散乱色モデルで、完全な水中多重散乱ではない。Schlick Fresnelで透過と反射を配分する。`reflection`へ入射radianceを渡す場合は`IncidentRadiance`、SSR／Probe等の材質重み込み成分を渡す場合は`AlreadyWeighted`で二重Fresnelを避ける。省略時はPrimary色を使うため、作者がその意味を合わせる。

泡は`Up`方向の浅さとnormal傾斜から瞬間coverageを作る。波の砕け・FFT Jacobian・蓄積／移流Historyではない。`ShoreFoamDepth`、`CrestFoamSlope/Width`、`FoamStrength/Colour`を公開する。`WithOptions`は同IRのSignal／Composite定義を返す。**両Passへ値を設定してからDraw**する。現行の2回`SetParameters`をatomic更新だと扱わない。

## ゲーム側の最小構成

```csharp
var fft = OceanFftAuthoring.Build(new() {
    Resolution = 16, Size = new(6, 5), MaximumAmplitude = .35f, Seed = 7
});
// Sceneにはfft.CreateGeometry("water")のidentity instanceと、水面ObjectId=1を追加済み。
WaterSurfaceComposition? water = null;
OceanFftComposition? waves = null;
var result = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => {
    c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
    waves = fft.Compose(c, "fft", "water");
    var view = c.Deferred("scene", "world", "view", lighting,
        guideStorage: RenderDeferredGuideStorage.GBufferImage,
        layers: [new("opaque", RenderSceneSelection.Exclude(1), opaqueLighting)]);
    water = WaterSurfaceAuthoring.Build(c, view, view.Layers["opaque"], "water",
        new WaterSurfaceOptions(), reflection: incidentReflection);
    return water.Color;
}, RenderTargetProfile.WindowsDeferred);
// Appliedを確認した後:
job.SetParameters(session, session.Revision, waves!.TimePassId, fft.WithTime(seconds));
session.Draw(scene.ToForwardFrameInput());
```

`lighting`／`opaqueLighting`はゲーム側の標準G-buffer Lighting宣言、`incidentReflection`は同composer所有の公開Colorである。未使用反射のため別extra outputを作る必要はない。最小例の実装とCLI fixtureは`WaterSurfaceChecks.cs`にある。

## 探索と検証

Catalog `pipeline.numeric-buffer`からFFT／水面helper、`development.authoring-job`からLayer／Inspectを取得する。`water-api-probe`はCPU契約とbounded Catalog、`water-surface --engine-root ... --output 新規ディレクトリ --gpu --shaders ...`は独立DFTと代表実GPUの経路である。helperは`eng/verify-water-surface.ps1`。通常表示のreadbackは画像0、生成Geometry guardは既存16B／Meshである。明示Captureと全数値Readは別費用として扱う。

Console／共有Game View／SDKの全面統合、他Target／NativeAOT実GPU、一般Scene動画品質、1080p容量削減、長期60FPS、LLM制作評価は別の受入である。
