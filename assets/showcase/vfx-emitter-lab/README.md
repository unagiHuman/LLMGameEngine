# 有限GPU Emitter Lab

ゲーム側の公開C#でrate／識別付きburst／開始停止／Move／Killを組み立て、3 NumericHistoryから固定tetrahedral mesh粒子をHDR Forwardへ加算描画するV2の制作例。SourceのAPI例であり、実GPU・共有Present・性能の確認結果は[進捗](../../../plans/vfx-gpu-emitters-progress.md)で別に記録する。

|manifest|module|効果設定|
|---|---|---|
|sparks.json|SparksModule|1,024 slot、rate220、lifetime2秒、橙色の火花|
|rain.json|RainModule|2,048 slot、rate800、lifetime1.4秒、下向きの青い粒子|
|dust.json|DustModule|512 slot、rate100、lifetime3.5秒、緩やかな粉塵|

DustもAdditive emissionの例。alpha煙の透過／吸収／並べ替えは含まない。雨も固定tetrahedronで、billboardや伸長した雨筋ではない。

- `Scene.cs`：公開Options、固定Mesh／Material、有限controller command列、不透明床と遮蔽Box、移動Camera、Composerの構成。
- `Module.cs`：3つのLive入口、`WithFrame`によるUniform更新、CPU-only Source診断、HDR加算featureを要求する`windows-vfx` Profile。
- [公開契約](../../../spec/vfx-gpu-emitters-v1.md) / [VFX全体計画](../../../plans/vfx-gpu-particles-plan.md)。

デモtimelineは初期burstとrate、2秒でStop、3秒でStart、3.5秒でorigin移動、4秒で追加burst、5秒でKill、5.5秒でStart、8秒でStop。host elapsed2.5〜3秒はparticle clockを2.5秒でpauseし、その後は連続したclockで再開する。Instance.Worldはidentity、Originはworld位置として使う。過去birthはMoveに追従せず、local座標のInstanceを動かす場合は全birthがそのWorldへ従う。

## 起動

固定.NETとSlangを準備したcheckoutのCoreCLR Live製品を使う。`<toolchain-root>`はそのcheckout、`<fixed-shaders>`には`geometry-validate.comp.spv`／`finite-validation.comp.spv`を含む固定Shader製品を渡す。実行先は新しいdirectoryを指定する。manifestを交換して3例を選ぶ。

```powershell
& <dotnet.exe> <Engine.GraphicsShowcase.Live.dll> graphics-showcase `
  --engine-root <toolchain-root> --shaders <fixed-shaders> `
  --live-source <vfx-checkout>/assets/showcase/vfx-emitter-lab/sparks.json `
  --output <new-run> --frames 180 --animation-step 0.016666667 --capture-every 6
```

Sceneは1920×1080 producerを宣言し、Live consumerは1440×810へ縮小Presentする。`--watch`はC#の完全候補更新、`--inspect-source --engine-root <toolchain-root> --live-source <manifest> --output <new-inspection>`はDeviceを作らない作者診断の入口。

Forward GPU1で使う。`ENGINE_SHOWCASE_RENDER_THREAD=1`は既存owner入口。`ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT=2`はfused Deferred限定のため拒否される。

## ゲーム側の操作と保存

`GpuParticleEmitterOptions`のcapacity／rate／seed／寿命／速度等は構造値で、完全候補で変更する。開始停止／Move／Burst／Kill／clockは`GpuParticleEmitterController`で作り、`composition.WithFrame(controller.Frame())`をLive parameterまたは`job.SetParameters`へ渡す。有限scheduleは16 section、birth総数は16,777,215まで。slotはordinal%capacityで最新birthへ置き換え、生存particleも上書きし得る。

```csharp
controller.Pause();
controller.Advance(.125f); // pause中はclockを保持
controller.Step(.125f);   // pauseを維持して1回進める
controller.Resume();
controller.Seek(.5f);     // 有限timelineを指定clockで再構成
string effectJson = controller.Save();
var restored = GpuParticleEmitterController.Restore(effectJson);
```

同clockの通常packet変更は次のclock変更まで保留する。Resetで新epochにすれば同clockでも新入力を受理する。Killはその時刻までのbirthを消しrateも停止する。複数killの間や過去へのrewindは元の有限timelineから再構成する。MaximumDeltaSecondsはAdvance／Stepのdelta上限で、Seekのgapをage0へresetする値ではない。

効果JSONはstrictな手書きschema1で、全Options、finite section列、clock／epoch／kill cursor／pause／last commandを保存する。未知／欠落／重複fieldや範囲違反を拒否する。現在のowned Pipelineと同じ入力で組に保存する。新ownerでは3 Historyがcoldとなり、保存clockとtimelineから解析的に再構成する。GPU checkpointは含まれない。同clockの保留入力を保存するとcold ownerはその入力を初回受理するため、warm表示との比較用保存はclock進行と成功Draw後に行う。

## focused確認

wrapperは対象Probeをlocked restore／CoreCLR buildし、`vfx-emitters`だけを実行する。Shader製品は事前に用意する。

```powershell
pwsh -File eng/verify-vfx-emitters.ps1 `
  -OutputDirectory <new-run> -ToolchainRoot <toolchain-root>

pwsh -File eng/verify-vfx-emitters.ps1 `
  -OutputDirectory <new-gpu-run> -ToolchainRoot <toolchain-root> `
  -Gpu -ShaderDirectory <fixed-shaders>
```

検査入口はfractional rate、event再送／失敗保持、pause／step、section／ordinal上限、JSON26 role opt-inと旧V1 JSON25、GPU birth／velocity／vertexの独立式、同clock／新epoch、複数kill／rewind／gap、cold owned復元、guard失敗の旧表示保持と回収を扱う。成功結果は実行後の`checks/report.json`で判定する。

GPU確認で出力したPipelineと効果入力を別processで確認する入口：

```powershell
& <dotnet.exe> <Engine.Rendering.PipelineProbe.dll> vfx-emitters `
  --restore-pipeline <run>/checks/emitter.dpv `
  --snapshot <run>/checks/emitter-input.json --output <new-restore-run>
```

`numeric-history-input-v1`は同PlanのHistoryが全てnumericの場合に限る。color Historyとの同居、alpha煙／sort／collision／indirect／atomic、Forward GPU2、NativeAOT／SDK／他Targetの受入はこの例の確認範囲へ含めない。
