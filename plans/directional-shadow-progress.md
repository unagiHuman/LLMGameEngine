# 公開 Directional Shadow の進捗

2026-10-04の継続「よろしく」。[追加計画](../spec/shadow-resource-extension-plan.md)の第一段階を[限定契約](../spec/directional-shadow-v1.md)として実装。2026-10-05にConsole／SDKの主要経路まで確認した。次はCascade。

名前付きDepth producerを宣言し、型付きhandleをMaterialのDirect LightingまたはVisibility式へ接続する。独立Frame UBO、全Scene Caster、実Depth画像、明示Graph barrier、新Surface ABIへ接続した。旧Camera Light VP／legacy ShadowEnabled／main-camera可視性には依存しない。

Library schema4と既存DPV3/DPV4へproducer所有値・Light ID・Material参照を保存する。Depth pixelsをcheckpointせず、別Renderer／別PIDで再描画する。`InspectDirectionalShadows`、明示`ReadDirectionalShadow`、owned CLI inspect、Catalog v9を追加。Console／SDK metadataは`namedShadows`を出力し、通常描画にreadbackを追加しない。

## 制作の入口

```csharp
// job.Buildのcompose内。cはRenderAuthoringComposer。
var sun = RenderLight.Directional("sun", ForwardCamera.Game.DirectionToLight,
    Vector3.One, 2, castShadow: true);
var depth = c.DirectionalShadow("sunMap", "world", sun,
    ForwardCamera.Game.LightViewProjection, 512, depthBias: .001f, pcfRadius: 1);
var shader = new RenderShaderBuilder(RenderShaderKind.Material);
shader.SetLighting(new RenderLighting([sun]));
var shadow = shader.Shadow("sunDepth", depth);
var surface = shader.MaterialSurface();
var binding = c.Material("lit", shader.BuildSurface("litSurface", surface with {
    LightingRadiance = MaterialLighting.Direct(shader.Graph, surface, shadow)
}));
// bindingをForwardMaterial.ProgramBindingへ設定したSceneを、Build成功後に適用する。
return c.Forward("main", "world", "view").Color;
```

生のvisibilityには`shader.Graph.ShadowVisibility(shadow, worldPosition)`を使う。所有producerの省略、Lightとの不一致、未対応Stage／投影／map数は具体的に拒否する。確認は`eng/verify-directional-shadow.ps1 -OutputDirectory <new> -ShaderDirectory <fixed shaders>`。

## 主要経路確認

- 最終Direct：`artifacts/directional-shadow/integration-v4/run-CoreCLR`、`integration-v5/run-NativeAOT`。両Runtime各95検査。Nearest／3×3 PCF、独立投影Depth／GGX参照、CastShadow変更／Caster移動、対応する赤Lightだけの減衰、緑Light／青Emission保持、Camera外Caster、standalone visibility、通常画像転送0。
- 独立HDR参照の最大差は両PCFで約4.215e-8。PCF=1は影63／部分158／lit1768画素（固定65×49 receiver領域）。品質全般の認証ではない。
- owned cold復元／別PID復元は同RuntimeでColor／Map一致。parent各7＋child各1 Rendererの正常回収、live／allocation0。Shadowなしの新authoring構成で旧Library／producerを除去し、新Scene IDへの交換も確認した。
- 最終Console：`artifacts/directional-shadow/console-integration-v4/report.json`。89 script検査、Package CPU13／GPU7、Sample CoreCLR／NativeAOT／SDK v2 CoreCLRの各39検査が成功。各経路で`namedShadows`と実producer／Pass／Casterの出所、Preview、所有保存・別Runner復元、失敗候補の旧版保持を確認した。
- 3経路それぞれ1920×1080の実Present8回、通常画像readback／CPU画像転送0。正常producer計21／consumer3 Rendererのlive／allocation0、各consumerのNT handle開閉9／9を確認。これは短い機能確認で、60FPSの性能測定ではない。
- CLI inspectは所有`sunMap`のScene／Light／size128／Surface Shadow ABIを列挙。主payload49,283 B／別候補49,292 Bで512KiB予算を維持した。Catalog v9は18契約、LFを含む32,608 UTF-8 bytesで32KiB以内。

## 修正・失敗記録

初回Compileはlong／ulongの観測型とloop内stackallocを修正。`probe-v1`と`integration-v3`は構成削除検査追加前の成功run。`integration-v1/v2`のlocked restore失敗は、共通Rendering Libraryのdefault lockがCoreCLR形状、ProbeはNativeAOT形状だったため。Rendering／Vulkan、後述のCoreのlockへ既存Compiler 10.0.12のNativeAOT依存形状を明示的に揃え、以後locked restore成功。既存パッケージのversion／contentHashは変更していない。変更前lockとrestoreログは`artifacts/directional-shadow/lock-repair`に保持した。

Console `console-integration-v1`はfixtureのCook cacheが返した仮想Package pathをCLI入力へ書いたため失敗。最初の物理Cook pathを保持するようfixtureを修正し、既存成功Direct原本は変更せず`console-input-v2`へ訂正入力と理由を保存した。v2は入力fixture生成、v3はSDK生成時のCore default lockの依存形状不一致で失敗。検証scriptに既存InputFileの入口を追加し、CoreのNativeAOT lockを揃えたv4で成功した。各失敗runは保持している。

独立レビューで、新authoring構成のMaterial libraryがnullでも旧libraryを保持する問題を発見し修正した。`TryApplyAuthoring`は完全置換、`TryApplyComposition`は既存Material libraryを保つ変更入口とする。

## 残務

1 map・orthographic・Opaque Fragment・Nearest／3×3 PCFのみ。Cascade／Point／Spot Shadow、動的projectionの値更新、一般geometry／薄い物体／長時間・品質・1080p性能、今回のShadow構成でのReload／Runner再起動後の共有再接続、他GPU／他Target、正式CI・clone・保存点は後続。Probe captureは新Shadowも明示拒否し、既存`Provenance.Shadows=false`を維持する。GPU Depth／visibilityをSimulationの権威Stateへ直接戻さない。
