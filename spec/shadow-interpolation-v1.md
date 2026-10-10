# 公開Shadowの比較結果補間

2026-10-08、10.67。`RenderShadowFilter.Interpolated`で、Directional Shadowの比較結果をfractional UVから補間する。旧`Nearest`は既存の整数texel PCFを保つ。追加Pass／History／Shadow Map／Samplerは必要ない。

## 作者の入口

`new RenderDirectionalShadow(..., pcfRadius: 1, filter: RenderShadowFilter.Interpolated)`または既存のimmutable宣言の`WithFilter(...)`を使う。単一map／CascadeでownerがFilterを持ち、Material／G-buffer Lighting／Color／数値Computeのtyped Shadow handleへ一致したmodeを伝える。低水準のGraph作者は`ShadowMap2D(name, filter)`／`ShadowCascades2D(name, filter)`を使い、BindingのFilterと一致させる。

Filterの変更はShaderのsampling契約を変えるため、完全候補Compile／検査／交換を行う。`HasSameLayout`は異なるFilterを拒否し、`SetDirectionalShadowValues`のno-Cook更新で切り替えない。`WithProjection`／`WithCascades`／`Refit`はFilterを保つ。既存の投影・bias・radius0／1の値更新契約は維持する。

## 数式と境界

receiverのWorldPositionを宣言済みrow-vector VPへ投影する。UVはhalf-open `[0,1)`、device depthは`[0,1]`で、範囲外receiverはlit。receiver depthから既存のnonnegative DepthBiasを一度引き、各texelのdevice depthと`<=`で比較する。深度を補間してから比較しない。

補間座標は`p=uv*size-.5`、originは`floor(p)`、fractionは`p-floor(p)`。radius0は周囲4比較のbilinear結果。radius1は3×3の各tapのbilinear結果を平均する。範囲外tapは1、読んだdepthのnonfinite／範囲外値は既存GPU guardへ報告する。

36回の重複fetchを行わず、4×4の16 unique texelへ集約する。各axisのweightは低端`1-fraction`、高端`fraction`、内部1。2axisの積で比較結果を重み付けし、`(2*radius+1)^2`で正規化し、float32丸めによる数ulpの超過を`[0,1]`へclampする。radius0は2×2、radius1は4×4。Cascadeのsplit選択／boundary blendは従来どおり各mapのvisibilityの後に行う。

## 保存と互換

旧Nearest宣言のJSON schema1／2、hash domain、旧resource kind／生成Shader sourceを保持する。Interpolated宣言はschema3／4で`filter:"Interpolated"`を厳密保存する。modeだけ異なる宣言は同hashにならない。新resource kindとIR22、明示Capabilityでsampling契約を分け、mode不一致を拒否する。

80／384byte Shadow metadata、descriptor配置、既存ABI stringsの物理layoutは同じ。new kind／IR／生成source hashは新Shader製品を区別する。旧Cook製品の検査契約を新しい補間へ暗黙に変更しない。Shader32 Native、Graph／Pass／History、既存容量と保存上限を維持する。

## 範囲

Tidal Coveは`run.ps1 -ShadowFilter Nearest|Interpolated`で選択、既定Interpolated。同じ宣言をmain／Layer／caustics／沿岸mistへ接続し、Source inspectionとShadow InspectからFilterを取得する。可視率診断はTarget postを通るため、raw visibilityの数値検査はfocused GPU fixtureで行う。

比較結果の連続化は、広いmapの低解像度、斜面bias、contact shadow、Cascade配置、geometry／SSR／水際のaliasingを自動的に解消するものではない。実GPUの独立oracle、旧source hash、owned cold、実Sceneの固定画面・移動表示と費用を[進捗](../plans/shadow-interpolation-progress.md)へ記録する。
