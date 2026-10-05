# 公開View座標・AO・SSR — 実装と現在地

2026-10-04（日本時間）。ユーザーの「次よろしく」に従い、公開AO / SSRを実装した。[標準C#制作ロードマップ](llm-rendering-authoring-roadmap.md)のS5初回範囲。[契約・C#制作例](../spec/screen-space-effects-v1.md)を参照する。

## 公開APIと接続

- `RenderViewShader.Reconstruct / Project / Eye / TexelUv / IncidentDirection`。任意UVとDepthからWorld位置を復元し、元VPで画面へ投影する。背景 / 画面外 / Camera背面を明示的なValidityで扱い、PerspectiveとOrthographicを区別。
- `ScreenSpaceAmbientOcclusion.Visibility / Apply`。固定hemisphereの8〜32 sample、world radius / bias、同frame Depth / Normalからvisibilityを返す。作者がAmbient項や明示した全色乗算へ利用する。
- `ScreenSpaceReflection.Trace / Add`。8〜64 world一定step、Depth / Normal / Roughness / source Colorから、Radiance / Hit / Confidence / HitUv / HitDistanceを返す。missは0で、合成・代替は作者が宣言する。

Color / 数値Compute双方から公開Shader / Passへ接続し、Bufferを経由した分割構成と直接Color構成を提供する。新View ABIは44float、IR schema9 / ColorPlan schema7。旧pixel Viewの24float、旧ABI / source / schemaを維持。実CameraとDepth extentは現在の所有Frameから供給し、Pipeline保存にScene / Cameraを混入しない。

Nearestで選んだDepthのtexel中心へUVを揃えるAPIを公開した。独立extentのComputeも同じDepth extentで復元する。Shader値、資源依存、Camera検査、実GPU、必要時Tensor取得、出所Inspect、候補失敗時の旧版保持、現在値の所有DPV3と別PID復元へ接続した。Catalogは`render-authoring-v3`、17契約、新IDは`screen-space.effects`。全Catalogは31,952 UTF-8 bytesで32KiB予算内。

## 確認結果

最終[両Runtime統合確認](../artifacts/screen-effects/integration-v2/report.json)は成功。Windows CoreCLR / NativeAOT各58検査と、関連する従来制作API各128検査を通過した。新機能各7 Renderer・関連回帰各7 Rendererと別PID復元childのlive / allocationはすべて0。GPU/Buildは直列で実行した。

先行CoreCLRの[run-v3](../artifacts/screen-effects/run-v3/report.json)は53検査成功。NVIDIA GeForce RTX 4070 Laptop GPUで64×48の実GPU出力、AO / SSRの独立World参照、正投影 / 透視投影と独立17×13 Computeの座標復元を確認した。float absolute toleranceは0.003、fixtureの最大差は各5.9604645e-08。全値が有限で、近傍geometryの遮蔽、平面の自己遮蔽なし、SSR hit / missを確認した。

現在AO radiusの値変更で再Cook / native資源増加なし。無効radiusの候補は`PIPELINE_NONFINITE_RESULT`で拒否し、旧Revision / 画像を保持。DPV3は291,146 bytes、現在値の.55とschema9宣言 / 製品 / Surface依存を保存し、元Compiler / source / authoring Bindingなしで別Renderer・別PIDの画像完全一致を確認した。通常Drawは画像readback / 画像copy 0。

直接Color構成も最終runで成功。分割Compute構成との全f32差0、新Surface Coordinate ABI / schema9 / 44floatの実製品、所有保存からの別Renderer画像・全f32一致を確認した。直接ColorのfixtureはAO強度0 / SSR強度.6で、非zero AOの可視確認はCompute→Color側。SSRの独立ray参照はOrthographic、Perspectiveは座標往復の確認範囲。作者がColor Graph内でAO / SSRを組み立てる経路と、明示Bufferへ分割する経路の双方を実GPUへ接続した。Vulkan Validationは有効化していない。長時間測定や全保存点監査は追加していない。

## 修正した問題と初回run

SSR32 stepの初回製品は1,354,912 bytesで既存1MiB上限へ達し、`run-v1`は`POST_PACKAGE_SIZE`で拒否された。上限を変更せず、新schema9の同じ入力のReconstruct / Projectを一度のmulti-output callへまとめた。SourceMapの各NodeとComputeのfinite guardを維持し、SSR563,248 bytes / AO238,780 bytesへ縮小。旧schemaの生成sourceを変更しない。

`run-v2`の座標検査は、背景からの無効復元位置0を再度Projectした結果を検査側が無条件に比較して失敗した。Validで背景をgateするfixtureへ修正し、`run-v3`で通過。失敗原本を保持している。

`integration-v1`はCoreCLRの新機能53検査と関連回帰128検査を通過し、NativeAOT publishも完了したが、PowerShellの`Start-Process -Wait`が持続するCompiler Serverを待ち続けた。GPU probeが起動していないことを確認して該当wrapperを停止し、検証scriptを起動したProcessだけの`WaitForExit()`へ修正。初回partial runを成功済みの両Runtime統合結果として扱わない。

## 実行方法と次の依存

```powershell
pwsh -NoProfile -File eng/shader.ps1 catalog --id screen-space.effects
pwsh -NoProfile -File eng/verify-screen-space-effects.ps1 -OutputDirectory artifacts/screen-effects/<new-run> -Gpu
```

最終runは`-ShaderDirectory artifacts/gpu-game-view/integration-v7/shaders/a`で既存固定Shaderを使用した。OutputDirectoryは未作成のworkspace内を指定する。

Hi-Z、refinement / denoise / blur、時間方向の蓄積、Motion / jitter / 再投影、複数View、一般BSDF合成、画面外のProbe / ray反射・動的GIは後続。SSRの一定stepは薄い面をmissし得る。AOの全色乗算とSSRの加算は作者が選ぶ合成であり、Ambientだけの分離やenergy-conserving材質応答全体を実装済みとしない。

今回のConsole / SDK / 1080p共有Present、安定60FPS / 長期性能、他Target実機、全旧回帰 / fresh clone / CI / 正式保存点、LLM制作成功率の測定は追加していない。次はMotion / Camera・Objectの前frame状態 / jitter / 再投影を公開契約へ足し、Historyを使うTAAとAO / SSRの時間方向改善に接続する。
