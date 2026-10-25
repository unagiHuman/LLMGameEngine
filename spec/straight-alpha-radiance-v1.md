# Straight-alpha authored radiance v1

公開入口は ShaderGraphBuilder.BuildStraightAlphaSurface(entry, surface)。BaseColor.W を coverage とし、LightingRadiance を省略すると既存の Frame 方向光応答を使う。指定時は作者の非負 LinearColor radiance に Emission を一度だけ加え、Exposure 適用後の straight RGB と coverage を HDR raster に渡す。AlphaBlend と AlphaAdditive は raster blend が coverage を一度だけ乗算する。

同じ所有 Shader IR を Vulkan と WebGPU の fixed host wrapper から Cook する。Surface の normal／metallic／roughness／base texture・instance factor、world position／view direction と pure Native 関数を利用できる。例は DirectionalLightShader.Direct に明示した方向と radiance を渡す。Scene の Light table や Shadow を暗黙継承しない。

今回の公開範囲は identity vertex、unbound Surface、Deferred SortedAlphaLayer または既存 HDR Forward。追加 uniform・texture・field・sceneLights・shadow resource と Temporal は引き続き拒否する。一般の屈折、OIT、透明物体の Shadow cast／receive は対象外。

IR／plan／DPV の既存形式と binding ABI は変更しない。default StraightAlphaFragment の canonical IR を維持する。作者の radiance は finite かつ非負、coverage は 0..1、normal は有限非零。既存 Surface wrapper が invalid を NaN として伝える。native の明示的な ValidatePipelineFiniteOutputs による候補検査はこれを拒否する。通常 Draw 自体に毎回の全出力検査や rollback を追加する変更ではない。Depth／ObjectId は opaque producer のものを read-only で借用する。

[動作例](../assets/showcase/scene-alpha-radiance/SurfaceRecipe.cs)、[検証記録](../plans/instant-game-alpha-radiance-progress.md)。
