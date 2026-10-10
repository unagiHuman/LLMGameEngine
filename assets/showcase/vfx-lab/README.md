# GPU火花Lab

ゲーム側の公開C#で、2,048個の固定mesh粒子をCompute／NumericHistoryから更新し、HDR Forwardへ加算描画する最小例。

- `Scene.cs`: 静的tetrahedron topology、不透明の床と遮蔽Box、移動Camera、ShaderとPassの構成。
- `Module.cs`: Live入口、clock値変更、CPU-only Source診断、HDR加算能力を要求する`windows-vfx` Profile。デモは3秒ごとにclockをrewindしてburstを再開始する。
- [契約](../../../spec/vfx-gpu-particles-v1.md) / [検証と残務](../../../plans/vfx-gpu-particles-progress.md)。

`GpuParticleBurstOptions`は完全候補で変更する。`GpuParticleBurstComposition.WithTime`は同じShaderの値更新であり、再Cookや粒子ごとのCPU更新を必要としない。GPU状態はPresentation専用。owned復元ではage0から再開始する。

## 起動

固定.NETとSlangを準備したcheckoutのCoreCLR Live製品で実行する。`<toolchain-root>`はそのcheckout、`<fixed-shaders>`には`geometry-validate.comp.spv`／`finite-validation.comp.spv`を含む固定Shader製品を渡す。実行先は新しいdirectoryを指定する。

```powershell
& <dotnet.exe> <Engine.GraphicsShowcase.Live.dll> graphics-showcase `
  --engine-root <toolchain-root> --shaders <fixed-shaders> `
  --live-source <vfx-checkout>/assets/showcase/vfx-lab/live-source.json `
  --output <new-run> --frames 180 --animation-step 0.016666667 --capture-every 6
```

Liveは1920×1080 producerを共有し、consumerで1440×810へ縮小Presentする。`--watch`ではC#の完全候補を更新できる。`--inspect-source --engine-root <toolchain-root> --live-source <manifest> --output <new-inspection>`はDeviceを作らず作者の宣言を取得する。

今回のForwardはGPU1で確認する。`ENGINE_SHOWCASE_RENDER_THREAD=1`を使用できる。`ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT=2`は現在のfused Deferred専用契約により拒否される。

focused確認の入口は`eng/verify-vfx-particles.ps1 -OutputDirectory <new-run> -ToolchainRoot <toolchain-root> -Gpu -ShaderDirectory <fixed-shaders>`。検証は公開API／Cook／保存、独立CPU式とのGPU状態対照、同clock、Camera、rewind／gap、寿命、加算／遮蔽、候補失敗保持と回収を扱う。
