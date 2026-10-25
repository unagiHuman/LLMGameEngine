# 共通 WebGPU Post v1

2026-10-11。共通 `RenderAuthoringBuilder` の ToneMap に続き、Fxaa を `render-authoring-webgpu-v1` の実行範囲へ追加する。Scene 名や海専用 Shader を使わず、Windows の固定 `assets/shaders/pipeline/effects.slang` を共有する。

```csharp
var b = new RenderAuthoringBuilder();
var plan = b.Build(b.Fxaa("fxaa", b.ToneMap("tone", b.SceneColor)));
```

Fxaa は sRGB encoded color を入出力とし、LinearColor の直接入力は公開 C# で拒否する。出力 extent は render extent と同じ。既存 Windows source の `fxaa(int2)`／`pixel`／`samplePixel`、luma／threshold／direction／tap clamp を書き換えず、mode 3 と同じ FXAA call と alpha-one store を共通 8×8 compute entry に追加する。新たな作者 Uniform や quality 設定は持たない。

Cook input は固定 effects source の exact prefix を含み、変更した source だけ新 cache key で Cook する。`WebGpuRenderAuthoring.CookAsync` は optional `WebGpuPostShaderSources` を受け取り、Fxaa がある Plan で source がない場合は compiler 起動前に拒否する。通常 publisher は checkout の固定 source を渡す。Plan 保存 schema と Windows の経路は維持する。

manifest の Fxaa Pass に `kernelAbi=engine-fxaa-64-v1` と WGSL artifact を持つ。active ABI は group 0 の binding 1=read-only scalar Storage、2=scalar write Storage、31=64 byte Uniform、`authoredMain` 8×8×1。binding 31 の先頭四つの uint は input width／height／output width／height。共通 Target check の Storage Buffer budget は二本として報告する。

Browser は kernel ABI、reflection、entry／workgroup、empty author Uniform／samples、sRGB input／output を allocation 前に検査する。入力 producer は render extent の RGBA color を出す Shader／Tone／Fxaa に限定し、compact な数値 Buffer を sRGB と偽装した Plan も拒否する。出力は従来の candidate Buffer と finite guard、GPU error scope、成功時 swap に含める。失敗時は旧 accepted Buffer を保持し、busy lock を解除して再試行できる。Fxaa の Buffer／parameters は Owner が交換／resize／dispose 時に回収する。

Linux の build／Slang WGSL／ABI、共有 source prefix、warm cache、compiler failure時の旧 manifest 保持、executor の bind／extent／順序・失敗保持／回収を確認する。Node の device は fake であり、実 GPU 数値・画面品質・時間・Windows 実機との全画素一致は今回未検証。Bloom、一般 author Post settings、全 Post 機能はこの追加に含めない。
