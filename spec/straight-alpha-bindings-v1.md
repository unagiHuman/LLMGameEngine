2026-10-22：[透明材質のScene Light table](straight-alpha-lights-v1.md)を追加。明示RenderLightingとDirectional／Point／Spot、owned Scene schema6／Web packet9を通常SDKへ接続。

# Straight-alpha material bindings v1

公開入口は ShaderGraphBuilder.BuildBoundStraightAlphaSurface(entry, surface)。従来の BuildStraightAlphaSurface はunbound専用のまま維持する。MaterialProgram(alphaPassId, fragment) と SortedAlphaLayer(alphaPassId, ..., fragment) に同じIRを登録し、選択された全透明Materialへ同じProgramIdの MaterialProgramBindingを明示する。opaqueでのalpha program利用、別ProgramId、欠落binding／Texture・Uniform型不一致・異なるownerの影を拒否する。

対応はuser Uniform最大16、Texture2D最大4、単一の非cascade方向光Shadow。既存320byte Material uniform ABI、80byte Shadow metadataとbinding7／8を再利用し、base／色TextureはsRGB decode-before-filterを維持する。normal TextureはData。Scene Light table、Cube、field、Temporal／変形vertexは引き続き対象外。

Shadowはopaqueの同frame producerをlightingと共有し、透明meshはcastしない。Shadowがあるplanでは作者指定LightingRadianceを必須とし、作者がShadowVisibilityを明示的な光応答へ適用する。Frameの影を暗黙に継承しない。主StandardHalf GBuffer、単一sorted層、共通Web alpha Sceneは32instance以内、History／追加層なし。

Common plan schema11、Vulkan ColorPlan34／DPV4を維持する。bound alpha／shadowつきalphaのWeb packetはschema8でcapacity／fixedTopologyMotionを明示し、caster付きframe.shadowはproducerがある場合だけ含む。従来unbound alphaはschema7を維持する。named alphaのreflectionと実際に使うalpha Shaderのhashも照合する。

bindingはSceneの所有resource。値／Textureの差し替えはWebでは新しいScene候補をapplyし、acceptedとcandidateの256MiB上限を維持する。Shader出力が不正ならWeb候補の有限検査は拒否し、accepted HDRと所有資源を保持する。nativeは明示ValidatePipelineFiniteOutputsによる候補検査を利用する。通常Drawへ毎回の全出力検査を追加する変更ではない。

[例](../assets/showcase/scene-alpha-bindings/SurfaceRecipe.cs)、[進捗](../plans/instant-game-alpha-bindings-progress.md)。
