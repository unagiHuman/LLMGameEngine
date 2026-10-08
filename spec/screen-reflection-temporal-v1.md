# 反射点Motionと受理済み材質・照明のTemporal契約

2026-10-06。[GGX](screen-reflection-ggx-v1.md)と[receiver／source検査](screen-reflection-quality-v1.md)の拡張。公開C#からShader／Pass／Resourceを構成し、固定内部Pass列の編集を制作条件にしない。検証結果は[進捗](../plans/screen-reflection-temporal-progress.md)へ記録する。

## 反射点の照合

`ReflectionHistoryValidation.RequirePoint`はreceiverの`ShaderTemporalSurface`へ次の条件を追加する。

- 現在とreceiver donorに保存した旧SSR hitが存在する。
- 現在hitのnearest source texelでMotionが有効。同じ登録・形状・Vertexに基づく現在→前Worldの剛体変換を利用する。
- 予測した前source UVと保存した旧hit texelの距離が指定pixel以内。予測した前device depthと旧source guideのdepthが指定以内。
- 現在／前sourceのexact low16／high16 ObjectIdが同じで、world normalが指定cosine以上。

同じObjectIdでも異なる点への移動を検出する。UV距離はrender解像度のpixel単位、depthはdevice depth単位。normal比較は回転に対して保守的で、回転をすべて追跡できる保証ではない。Screen-spaceの中心hitのみを照合し、GGX全tapの対応・曲面・隠れ面・変形Meshの対応を証明しない。現在missは旧色を復活させない。

入力はlossless `ScreenReflectionHitRecord`。旧hit、現在hitのUV／distance／confidence、設定値はreceiver拒否やmissで隠れても検査する。所有Graph、numeric Resource、色空間の既存検査を維持し、不正値を暗黙にクランプしない。エラーのSourceは`<ReflectionHistoryValidation>:RequirePoint`へ接続する。

## 公開recipeと値変更

```csharp
var reflection = ScreenReflectionAuthoring.Build(c, view, "ssr", new(128L * 1024 * 1024)
{
    Filter = ScreenReflectionFilterMode.Ggx,
    GgxSamples = 8,
    Temporal = true,
    ValidateReflectedSource = true,
    ValidateReflectedPoint = true,
    TemporalSourcePixelTolerance = 1.5f,
    TemporalSourceDepthTolerance = .002f
});
// 作者が宣言済みPassへ値を適用する。IR/Cook/Bindingは変わらない。
var values = reflection.WithTemporalPointSettings(1.25f, .0015f);
// session.SetParameters(expectedRevision, reflection.Passes["resolved"].Id, values);
```

`ValidateReflectedPoint=true`は既定で、`Temporal && ValidateReflectedSource`の時に有効。共有hitが必要で、`ShareHitInformation=false`は`SCREEN_TEMPORAL_POINT_REQUIRES_SHARED_HITS`で拒否する。作者が`ValidateReflectedPoint=false`を明示すれば従来のObjectIdだけの照合を利用できる。

設定はpixel `(0,64]`、device depth `(0,1)`、normal cosine `[0,1]`。初期Optionsと`WithTemporalPointSettings`がfinite／範囲を検査し、違反は`SCREEN_TEMPORAL_POINT_SETTINGS`。非構成のhelper呼び出しは`SCREEN_TEMPORAL_POINT_REQUIRED`。sample数・構造変更は通常候補交換で行う。

`Plan.Hits`と`Histories.ReflectedPoint`を公開する。4本はguide／identity／reflection／hit recordで、旧`Histories.ReflectedSource`はpoint opt-out時だけ使用する。既存共有hitをそのまま保存し、この検査のための追加current Bufferは作らない。Bilateral spatialのsource-ID Bufferは別の意味として保持する。Temporal resolveのsampled Resourceは最大8、History最大4、native function最大32、DPV512KiB・既存Storage予算を維持する。既に保存した旧Planは旧Shader／History宣言のまま復元され、新recipeへの変換は明示候補で行う。

## 材質・照明変更

Rendererは前completed Drawと現在の受理済みappearance署名を照合する。Scene材質因子・Programの値／製品hash、instanceの材質割当／CastShadow、主・追加Deferred照明Binding、Color／Computeの作者Uniform、Directional Shadow値、legacy照明値を含む。Mesh／Texture／Cubeの全bytesは再走査せず、受理済みhashを利用する。CameraのView／Eye／jitterとinstance Worldは含めず、Motionによる再投影を続ける。

変更があれば次のDrawを`appearance-change`でcoldにし、以後の同じ受理値でwarmへ戻る。署名はSubmit成功後だけ更新する。無効setter／failed候補は旧Rendererの署名・Historyを保持する。同じ受理値ではresetしない。作者Uniform全体を含むため、アニメーションUniformを毎frame変更する構成では毎frame保守的にcoldになる。局所材質Revision・局所radiance rejectionは後続で、今回の全History無効化と区別する。

これは静的Probe Assetを自動再Bakeする契約ではない。Probe／Shadow／照明の受理済み出所変更に対して古いTemporal色を混ぜない。明示camera cut／simulation branchのresetも維持する。GPU Historyは派生cacheでありSimulationへ戻さず、owned保存は宣言・現在値のみを保持してcoldに復元する。

## 探索と代表入口

```powershell
./eng/engine.ps1 render shader catalog --id screen-space.effects
./eng/engine.ps1 render probe ssr-temporal --probe <saved.spb> --output <new-directory> --shaders <fixed-directory>
```

標準C#の最小実行例は[ScreenReflectionTemporalChecks.cs](../src/Engine.Rendering.PipelineProbe/ScreenReflectionTemporalChecks.cs)。独自診断も同じ`RequirePoint`のDecisionを公開Computeへ出力する。要求Capture、Pass Inspect、`InspectRenderMotion`、`InspectColorHistory`のGeneration／ResetReasonで受理・拒否を確認する。
