# VFXの寿命曲線・HDR炎・解析的な形状

2026-10-09。公開C#で炎の単体を制作する最初の工程。炎固有のBackend分岐を追加せず、既存Compute、Geometry、RGBA Texture、Premultiplied Material、透明Temporal、Bloomを組み合わせる。実測と認証範囲は[進捗](../plans/vfx-fire-appearance-progress.md)に分ける。

## 公開入口

- `RenderScalarCurve4`：immutableな4点 `(age,value)`。両端ageは0／1、隣接間隔は0.0001以上。CPUの`Evaluate(float)`と、Shader用`RenderScalarCurveAuthoring.Evaluate`を持つ。
- `RenderColorCurve4`／`RenderColorCurveKey`：4点の非乗算済みLinearColor。RGB各0〜1。`RenderColorCurveAuthoring.Evaluate`でShaderを組み立てる。
- `GpuBillboardParticleOptions.Shape`／`GpuBillboardShapeOptions`：明示opt-inのサイズ曲線、静的XY Aspect、出生時の回転と角速度のspread、有限のworld sway。
- `GpuBillboardAppearanceOptions`／`GpuBillboardAppearanceAuthoring.Material`：atlas、Geometry設定、寿命色／opacity／radiance曲線と同ownerのCenters／SortedSlots／PreviousShape／Correspondenceを受け取る。
- `GpuBillboardParticleOptions.GeometryBounds`、明示Bounds付き`GpuParticleEmitterAuthoring.BuildEmitterWithGeometry`：生成形状を既存のGPU Geometry guardへ接続する。

```csharp
var geometry = new GpuBillboardParticleOptions {
    InterpolatedAppearance = true, TemporalAppearance = true,
    Emitter = new GpuBillboardParticleOptions().Emitter with { PackStateHistory = true },
    Shape = new() {
        Aspect = new(1, 2.8f),
        SizeOverLife = new(new(0, .7f), new(.2f, 1), new(.7f, .7f), new(1, .15f)),
        SwayAmplitude = new(.08f, .02f, .035f), SwayFrequencyHz = 1.3f
    }
};
var particles = GpuBillboardParticleAuthoring.BuildEmitter(c, "fire", "fire", geometry, input);
var material = GpuBillboardAppearanceAuthoring.Material(atlas, geometry,
    new() { RadianceScale = 12 }, particles.Centers, particles.SortedSlots,
    particles.PreviousShape, particles.Correspondence);
c.Material("fireSurface", material);
```

SceneのMaterial bindingは同じprogram IDを使い、透明instanceのWorldをidentityにする。サンプル[Scene.cs](../assets/showcase/vfx-fire-lab/Scene.cs)がメッシュ、構図、有限イベント、完全なbindingを示す。

## 色とcoverage

各曲線は3区間の線形補間。opacity／radiance曲線は0〜1、`RadianceScale`は0〜64、`Opacity`は0〜1、soft distanceは0.00001〜1000m。入力は有限値に限る。非乗算済みHDR放射は `atlas.rgb * ColorOverLife(age) * RadianceOverLife(age) * RadianceScale`。これを明示Emissiveへ渡し、LightingRadianceは0とする。Coverageは2frame atlas alpha補間、opacity曲線、出生／消滅fade、同camera rayのopaque距離fadeの積。Premultiplied ABIがcoverageを一度だけ掛ける。

Atlasはstraight RGBA8のData／Linear／Clamp、tile境界を半texel内へ制限して2frameを補間する。現行サンプルは内蔵ImageGenの16コマを64pixel×4×4へimportし、game側の生成C#へlossless圧縮で埋めた素材を使う。SceneのMaterial ProgramBindingから供給し、素材SourceをLive watch／hashへ含める。[品質改修の生成条件と実録画](../plans/vfx-fire-quality-progress.md)を参照する。Shader productそのものへtexture pixelsを含める契約ではない。流体シミュレーションや火からSceneへ届く動的な照明はこの工程の機能に含まれない。

## 形状・Bounds・前フレーム

サイズ曲線は0〜4、Aspect各0.01〜4。回転初期値±2π、spread0〜2π、角速度±8rad/s、spread0〜8rad/s。Sway amplitude各±1m、frequency0〜8Hz。

安定birthのgeneration `g=ordinal+1`、seed `s`から `u=((g+17s)%1021)/1021`、`v=((17g+13s)%1031)/1031` を得る。GPUは既存Nativeのuint3内部演算でmodを正確に計算する。新しい公開uint粒子layoutは追加しない。角度は初期値とspreadに、age×lifetime×角速度を加える。Swayは各軸の位相差を持つ `amplitude*(sin(ωt+phase)-sin(phase))`。出生時の変位は0で、各軸の絶対変位は2×abs(amplitude)以下。

Quad半径は `Emitter.Radius * .707106781 * SizeOverLife(age)`、Aspect倍率の後に回転する。GeometryBoundsは最大サイズとAspect長から全Cameraの包絡球を求め、Emitterの既存包絡へ不足半径とswayの最大変位を足して外向きに丸める。通常のGeometry guard、候補失敗時の旧owner保持を使う。

PreviousShape.xyzは旧clockのsway込みcenter、.wは旧半径。CorrespondenceのoldAge／generationから旧回転を同じ式で再評価し、最後に成功したCamera basisで旧点を復元する。現在のsort rankをparticle identityに使わない。Reactiveはatlas進行、寿命coverage差、寿命HDR色差を合わせる。重なりを保守的に拒否する既存Temporal契約を維持する。

## 所有・保存・限界

旧Shape=nullのShader宣言、旧SpriteMaterial入口は維持する。Shapeを指定して旧field-backed SpriteMaterialを使うと明示拒否する。新Materialを使う。曲線と型は既存IRの定数／Native署名に含め、新schema／History／頂点ABIを増やさない。

サンプルのLive初期保存DPVはShader／Plan／有限inputを含み、atlasはSceneのMaterial ProgramBindingから供給する。現行368,777bytes（初回371,314bytes）はtextureを含む完全なasset-owned saveの確認値ではない。Draw後のProbe `SaveCurrent`は411,444bytesで、atlasをMaterial defaultsとして保存する。現行cold検査は入力の全Material ProgramBindingを除き、保存defaultsだけからatlas／fieldを供給してfinite／nonzero layerとexact particle state／Geometryを確認した。初回の384,716bytesとgame bindingを再供給したcold検査は[初回履歴](../plans/vfx-fire-appearance-progress.md)、現行結果は[品質改修](../plans/vfx-fire-quality-progress.md)を参照する。

単一Emitter、既定64／最大128slot、GPU stable O(N²) rank、32byte頂点、packed粒子2＋View2の4History、Extended24Passを維持する。clock同値は保持、rewind／gap／epochは既存有限Emitter契約、新ownerはfinite controlからcold再構築する。GPU checkpointは保存しない。確認対象はWindows CoreCLR／HDR Forward／GPU1。他Target、NativeAOT、SDK、GPU2、大量sort／indirectは別工程。

次の制作工程はfire＋smoke＋sparksの共有EffectSystem、その後に魔法弾のcore＋ribbon＋impact＋aftermath。単体の機能と、複数Emitterを共通clock／2 state Historyへ載せる機能を区別する。
