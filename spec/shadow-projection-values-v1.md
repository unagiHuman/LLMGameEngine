# Shadow Projectionの現在値とCamera移動 v1

2026-10-05。公開C#で宣言した単一／Cascade Directional Shadowの現在値を、同じGPU資源とCook製品へ反映する。[Cascade](cascaded-directional-shadow-v1.md)／[一般Shader・Fog](render-generic-shadow-fog-v1.md)／[Probe Capture](shadow-probe-capture-v1.md)の所有・意味を基礎とする。結果は[専用進捗](../plans/shadow-projection-values-progress.md)へ記録する。

## 制作入口と変更範囲

```csharp
// Cameraはゲーム側が更新する。投影と選択Viewは明示的に再Fitする。
var next = shadow.Refit(movedCamera, casterDepthPadding: 10);
sceneBuilder.SetCamera("view", movedCamera);
var frame = sceneBuilder.BuildFrame(binding, "view", shadowEnabled: false)
    .WithDirectionalShadowValues(next);
job.SetDirectionalShadowValues(session, session.Revision, next, frame);
session.Draw(frame.ToForwardFrameInput());
var payload = job.SaveCurrent(session);
```

`WithProjection`は単一MapのVP／bias／PCFを、`WithCascades`はCascadeの各VP／selection View／split／bias／PCF／blendを検査して新しいimmutable宣言を返す。`Refit(camera, padding)`は既存Fit recipeで現在のintervalを再Fitし、各MapのID・解像度・bias・PCF・blendを保持する。Camera移動・回転に加え、FOV／projection変更も作者が再Fitする。Eye／方向の一致だけでcoverageが証明されたとは扱わない。

固定されるのはproducer／Scene／Light ID、Light方向、単一／Cascadeのmode、Map数、Map IDの順番、各解像度とABI。`HasSameLayout`でこの境界を検査する。構造変更は`RENDER_SHADOW_VALUES_LAYOUT`で拒否し、既存の候補交換へ進める。helperのmode違いは`RENDER_SHADOW_VALUES_MODE`。Perspective／Point／Spot／Virtual Shadow Mapの実装は追加しない。

`RenderSceneFrame.WithDirectionalShadowValues`は既知の明示Material Bindingを同じlayoutの現在値へ交換した所有Snapshotを作る。元FrameとSimulation Bindingを変えない。Library defaultだけのFrameはそのまま。Raster Cameraと独立Selection Cameraの変更は別の公開Scene操作で行い、helperで暗黙移動しない。

## 実行と検査

Rendererの`SetDirectionalShadowValues(values, frame?)`、Session／Jobのexpected Revision付き入口を使用する。Frameを渡すと、新しい値に対するCamera選択・全casterのfinite変換・描画入力をCPU検査する。省略時もlayout／Binding／保存closureを検査するが、次DrawのCamera／geometry検査は残る。値更新だけでは描画しない。

更新対象は設定済みPipelineの宣言authorityである。独立したG-buffer lighting producerだけのIDは`RENDER_SHADOW_ID`、設定済み宣言と独立producerに同じIDがある場合は`RENDER_SHADOW_VALUES_AMBIGUOUS`で変更前に拒否する。独立producer同士の同ID／別投影Mapは、従来のtarget別Binding検査と描画を維持する。

元宣言は所有handleとして有効であり、明示的に受理した現在値へ解決する。実行中は元の完全hashと現在の完全hashを検査し、任意の同ID別内容を受理しない。以前の中間値のhashを現在値と取り違えない。Frame helperで新しいBindingを明示する制作も可能。

全Material・Deferred lighting・一般Color／Compute／Fogのmetadataと所有保存closureを準備し、完了Fence後に既存bufferへ書く。Mapの投影UBOは次Drawで更新する。Cook・画像／Framebuffer／descriptor／Shader pipelineの新規確保は行わない。GPU操作は既存Rendererの所有threadで行う。

失敗した契約検査は旧値・Revision・出力・warm Historyを保持する。成功は描画／Previewの保持cacheを無効化し、次Drawまで旧pixelsを新値の結果として取得させない。Historyのpixels／世代／frame数は値更新自体では変えず、必要なresetは作者が別途明示する。同hashの成功操作は実uploadを省き、Session Revisionは既存の値更新APIと同じく成功操作で進む。device loss後の一般rollbackは既存のpoison規則で扱う。

## 保存と出所

Inspectは現在の宣言hash／各Mapの行列とnative handleを示す。値受理とGPU再描画の完了を区別する。`SaveCurrent`は現在ShadowをMaterial default／宣言、Deferred Binding、一般Passのsampleへ閉じ、旧IR／SPIR-V／Reflectionを再使用する。GPU Depth pixelsは保存せず、cold復元後に再生成する。旧影なし・旧宣言の既定bytesと既存DPV／wire／Catalog予算を維持する。

Shadow付きProbeは固定したcreation sourceの派生物である。Projection変更後の保存Package／宣言hashは変わり、既存の`RequireCurrentSource`でstaleとなる。暗黙再Bakeは行わない。単独provenance保存・再Bake recipeは次工程。

## 今回の確認範囲

単一／3 Cascade × Forward／Deferredで、平行移動・回転したCamera、手動VP／split／bias／PCF／blend更新と再Fitを確認する。独立caster depth、実DepthからのFog積分と一般Color visibility、同一native handle・Cook数、失敗時warm保持、現在値のowned保存・cold／別PID復元を主要経路とする。Materialの現在値・native保持と、任意same-IDの拒否も確認する。

通常Drawに画像転送を追加しない。これは限定方向Shadowの制作基盤であり、一般漏れ／ちらつき品質・動的Probe・1080p性能・長期60FPS・Console／SDK新操作・他Targetの追加認証とは分ける。
