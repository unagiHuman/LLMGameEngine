# Field・Shader数値API・描画診断 v1

2026-10-16。海制作で露出した共通の不足をエンジンへ取り込む。制作の入口は標準C#と型付きShader／Pass／Resourceとし、海の固定Pass列や泡の密度式を本体の必須処理にしない。

## 1. Field

`RenderFieldAxis`は有限・単調なworld座標とsample indexの対応を宣言する。`Uniform`または最大16個の区分線形knotを使う。`RenderFieldDomain2D`、名前付き`RenderFieldSlot`、`RenderFieldChannel<T>`を`RenderFieldLayout`へまとめる。channelは数値NoneのRGBA成分を明示的に選び、色やworld座標への変換を暗黙に行わない。

`RenderFieldCoordinates`はCPU対応のworld/sample変換、atlasのhalf-texel、slice内clampを型付き式へ変換する。外域はClamp。座標系の単位と意味は作者の契約であり、軸名Yを常にworld高度だと仮定しない。

Vulkanの`RenderFieldBinding.BindCurrent`／`BindHistory`は既存のRGBA32Float storage／completed NumericHistoryを利用する。割当、producer、StoreHistory、clock／resetは作者が明示する。Layoutとextent、sample対象slot/channel、所有元、formatを検査する。Vulkan側の固定extent／LayeredRows上限は維持する。MaterialからのHistory直読みは未対応として拒否し、current Material fieldは既存のMaterialField登録を必要とする。

```csharp
var coverage = new RenderFieldChannel<ShaderFloat>("coverage", 0);
var velocity = new RenderFieldChannel<ShaderFloat2>("velocity", 2, 3);
var state = new RenderFieldSlot("state", coverage);
var flow = new RenderFieldSlot("flow", velocity);
var layout = new RenderFieldLayout(new(
    RenderFieldAxis.Uniform(-8, 8, 128),
    RenderFieldAxis.Uniform(-4, 4, 64)), [state, flow]);
// currentは同じlayout/ownerで宣言・書込み済みのstorage。
var field = RenderFieldBinding.BindCurrent(b, layout, current);
var at = field.At(point); // point: 同じGraphの数値Float2
var c = at.Sample(state).Read(coverage);
var u = at.Sample(flow).Read(velocity);
```

`At(point)`は変換した式を明示共有する。繰返しの`Sample(slot, point)`は構成を繰り返すため、複数slotでは`At`を使う。式は既存IRへ展開され、4096nodeの上限や費用を免除しない。これはGPUの流体solverや可変topology mesherではない。

## 2. Shader数値API

数値NoneのFloat2／3／4を`Vector2/3/4`で組み立て、`Component/Components`で選択する。`Abs/Floor/Frac/Clamp/Smoothstep`、scalar／boolの`Equal`、`Not/And/Or`を公開する。Compute／Fragmentで使え、型・所有・semanticを検査する。既存のFloat4 Compute成分取得は旧schema／hashを維持し、新演算・新stageはShader IR schema32へ保存する。

`Clamp`は`min(max(x,lo),hi)`、`Frac`は`x-floor(x)`。`Smoothstep`は既存のguard付き除算とcubic式を使い、同じedgeの除算は拒否する。`And/Or/Select`の入力はeagerであり、非活動branchの危険演算を保護する用途にはComputeの`When`を使う。非有限結果・不正型を無検査で通さない。

再利用は既存`ShaderComponent<TInput,TOutput>`、C#の関数、返却された`ShaderExpr`の共有を利用する。一般的なGPU関数module／再帰／任意CLR実行を追加したものではない。Nativeやnodeの上限は維持する。

## 3. 診断

### Native

`ShaderAuthoringInspection.InspectNative(function)`はRegister前の宣言も検査できる。program版は宣言数／残枠、各関数の字数、開き括弧の**総数**と最大深さ、宣言引数数、実call数・最大call引数数、Sourceを返す。既存上限は32関数／4096文字／総開き括弧64／16引数。字句・型の受理とは別であり、費用内でもgrammar不正は拒否する。

### 論理資源予算

`plan.InspectResourceBudget(width,height,depthBytes,materialPrograms)`はDeviceを作らず、resolved extentと論理payloadの内訳・既存byte gateを返す。storage宣言gateとGeometry検査gateは同じcapを持つ別の計算であり、勝手に合算した新制限へ替えない。History二面、safe Geometry、画像packing、late／Deferredなどを区別する。

driver padding、command／descriptor、Scene mesh／texture、出力UI・Presentなどの除外をreportへ記載する。`KnownLogicalPayloadBytes`はGPU総常駐量ではない。Material libraryを省略した場合は外部Materialの影ownerを推測しない。byte予算内でもDevice能力・graph容量・Shader／Scene契約の検査は必要。

### Geometry GPU guard

既存16byte receiptの第4wordを、失敗理由bitsのcomplementとして利用する。旧guardはUINT_MAXのままで受理し、失敗理由を`legacy-guard-unspecified`と明示する。新固定guardは、非有限頂点・不正Normal・bounds外・不正world-grid extent・UV不一致を記録する。追加buffer／descriptor／画像転送はない。

理由はstream中の失敗頂点のunionであり、最小の失敗vertexだけの理由とは断定しない。`InspectGeometryFailure()`は実完了したreceipt、生成元Pass／resource／Shader hash、生成元のSourceと出力nodeを返す。Sourceは調査入口であり、未観測の失敗中間nodeを捏造しない。NaNが上流のsample guardから伝播した場合、その根本演算・slot・実値の特定は別途必要である。

候補Applyの失敗は既存の旧版保持と回収を維持し、構造化診断のconnection pathへPass→resource→mesh→vertexを渡す。通常表示の画像readbackは追加しない。

## 検証と制作境界

実検証の範囲・製品・途中失敗は[進捗](../plans/render-foundation-api-progress.md)へ記録する。API動作と画質の受理は別とし、今回の導入を泡の写実性改善や60FPS認証として扱わない。海の出生・排水・厚み・色・epoch／tile設定はScene recipeに残す。
