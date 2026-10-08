# 泡＋変形Motionの容量削減・Console統合 v1

2026-10-08。公開C#のShader／Pass／Resourceで水面を組み立てる。[10.55の海の追加制作](ocean-rendering-priority-v1.md)の後続で、確認結果は[専用進捗](../plans/foam-motion-console-progress.md)へ記録する。

Windows CoreCLRの主要経路確認済み。既存4 Historyと上限を維持した1080p容量削減、実Consoleの共有表示／完全Reload／cold Restart／失敗旧版保持／正常回収を確認した。確認範囲・数値・未認証領域は専用進捗を参照する。

## 保存と精度

`PackedTemporalSurfaceHistory`は、旧frameのdevice Depth、world Normal、全32bit ObjectIdを1枚のNumericHistoryへ保存する。RGBA32Fの配置は(depth, octahedral normalの12bit×2整数, ObjectIdのlow16, high16)。Normalだけを量子化し、DepthとObjectIdは従来の精度を維持する。packed整数はfloat32で正確に表現できる24bit以内で、NaNを利用するbitcastは行わない。backgroundは(1,0,0,0)、cold zeroは不受理。非有限、範囲外、整数でないpacked値は具体的に拒否する。

`Record`／`ReprojectMotion`は型付きC#から利用する。旧Normalの正規化した方向とdecoded unit Normalとの最大vector誤差を保守的に`.003`とし、正規化したnormal dotからこの量を引いて作者の`NormalCosThreshold`と比較する。入力Normalの長さ二乗は`.99`～`1.01`を要求し、helperは検査後に明示的に正規化する。精度変更によって旧フル精度の受理境界を広げない。厳しい閾値はHistoryを拒否し得る。Motionの対応validだけで受理せず、Depth・Normal・exact ObjectIdを同じ旧donorで確認する。旧guide／identity分離APIとIRは維持する。

`ReprojectMotion`は`TexelUv(previousUV)`で旧donorの中心を決め、`floor(donor / TexelSize)`の整数座標から`LoadBufferTexel`でpacked値を読む。このraw texel loadはbindingのfilter／address modeを使わず、非整数・非有限・実資源の範囲外の座標を拒否する。低水準APIへ渡す`previousPacked`は、作者が**RGBA32Fかつ現在の`RenderBufferExtent.Render`と同じ実寸**のNumericHistoryとして宣言する必要がある。`ShaderSampled2D`はextent／formatを保持しないため、この式API自身は宣言の一致を検査しない。旧HDRも同じRenderExtentのlinear HDR Color Historyから`TextureFilter.Nearest`で読み、同じdonor中心を`TemporalAntiAliasing.ResolveSurface`へ渡す。高水準`TemporalSurfaceHistoryAuthoring.Build`はこれらの資源と読み方を構成する。

`TemporalSurfaceHistoryAuthoring.Build(c,view,inputColor,id,deformationMotion,options)`は同ViewのDepth／Normal／identityからpacked currentSurfaceを1 Computeで作り、作者のMotionまたは既存rigid Motionを使ってHDRをresolveする。旧Surface1＋旧HDR1の2 Historyを宣言する。currentSurfaceはStoreHistory sourceのためRetained。現在guideとidentityはShaderで直接読み、別の全画面Bufferや受理診断Passを追加しない。

`WithOptions`は同IRのresolve Shader定義を返す。受理済みownerへ反映するには、保持したcompositionの`ResolvePassId`と最新Revisionを使い、`RenderAuthoringJob.SetParameters`へ渡す。数値変更は既存の検査・保存へ接続し、appearance変更としてHistoryを保守的にcoldにする。

```csharp
var values = temporal.WithOptions(new TemporalSurfaceHistoryOptions {
    HistoryWeight = .7f, DeviceDepthTolerance = .002f,
    NormalCosThreshold = .85f
});
job.SetParameters(session, session.Revision, temporal.ResolvePassId, values);
```

泡1＋旧Geometry頂点1＋packed Surface1＋HDR1で既存4 Historyに収める。pixel cacheはowned保存に含めず、Reload／Restartは新ownerのcold状態から始める。泡の同Clock保持とHDR Temporalのframe単位更新は異なるので、同Tickでの画像完全一致を泡のidempotenceの証明として扱わない。

## 中間資源の寿命

`WaterSurfaceAuthoring.Build`の`signalLifetime`と`GeometryDeformationMotionAuthoring.Build`の`motionLifetime`は作者が明示する。既定Retainedを維持し、既存の保存とShader式を変えない。通常表示ではFrameTransientを選択できる。水面Colorの後にMotionを宣言し、waterSignalの最後のreadとMotionの最初のwriteを重ねないことで、既存の同容量・非重複lifetimeのGPU Buffer再利用を使う。

FrameTransientは常駐診断Tensorとして読めない。必要な診断は明示Retained構成またはHistoryから読む。FFT→Geometryの祖先とNumericHistory sourceは既存Retained条件を維持する。Layerはmainと同Layoutを使い、背景だけ別形式にする変更をこの工程へ混ぜない。

Buffer16／Extended24、Pass16／Extended24、graph96、History4、論理Storage／Deferred256MiB、owned保存512KiBなどの既存上限を引き上げない。実native peakはHistory二面・Post・Image・共有slot等を含む別観測であり、論理予算と区別する。

## Consoleの所有境界

既存水面configurationにoptional `DeformationTemporal`を追加する。既定falseはJSON省略し旧configuration bytesを維持する。trueの候補はimmutable FFT recipe、seed、Clock、同meshのWorldGridと全精度Surface UV、4 HistoryのSourceを照合する。作者のpublic helperから作るDPVを完全候補として一括Reloadする。

HDR HistoryのSourceはTemporalのlinear HDR出力とする。この出力をTargetのPost入口へ接続し、BloomがあればそのInput、なければToneのInputと照合する。最終`plan.OutputResource`は後続のTone／FXAAを経た表示用出力であり、HDR HistoryのSourceとは異なる。Targetが生成したPost出力をHistoryへ保存する構成は既存`TARGET_PROFILE_DEPENDENCY`で拒否する。

Game.TickからFFTと泡の同じ完成時刻を設定する。Camera移動はGPU旧頂点／旧CameraのMotionへ接続する。候補準備中の旧Play、失敗時の旧Snapshot／接続保持、成功時の新owner採用、cold Restart、共有GPU資源の回収を既存経路で扱う。通常表示へ画像／Tensorのreadbackを追加しない。

## 制作例

```csharp
// c、waves、foam、viewは同じauthoring compositionの公開handles。
// main/LayerはStandardHalfWithSurfaceUv、meshはIdentity Worldの固定UV格子。
var water = WaterSurfaceAuthoring.Build(c, view, view.Layers["background"],
    "water", accumulatedFoam: foam,
    signalLifetime: RenderResourceLifetime.FrameTransient);
var motion = GeometryDeformationMotionAuthoring.Build(c, view,
    "game-sphere", "waterMotion", waves.Vertices,
    recipe.Grid.Width, recipe.Grid.Height, 1,
    motionLifetime: RenderResourceLifetime.FrameTransient);
var temporal = TemporalSurfaceHistoryAuthoring.Build(c, view,
    water.Color, "water-temporal", motion.Motion);
return temporal.Color;
```

上記は構成fragment。recipeの格子幅・高さは作者が保持する値を渡す。実装と一致する完成例・診断入口は進捗へ記録する。Windows CoreCLR先行で、SDK template／NativeAOT全GPU／他Target、全海表現の完成、一般clipmap・砕波・physical caustics・透明spray、長期60FPSは別工程。
