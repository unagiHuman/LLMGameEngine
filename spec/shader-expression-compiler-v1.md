# 型付きGraphへの式入力 v1

`ShaderExpressionCompiler` は、明示的に束縛した `ShaderExpr<T>` と `ShaderSampled2D` を使い、文字列を既存 `ShaderGraphBuilder` のノードへ変換する。ゲームが定義をCookする制作時の入口であり、実行時にC#コードを生成・ロードせず、Native関数も自動登録しない。既存の演算・型・意味・Stage・Capability・資源所有・有限性・予算・保存契約をそのまま使う。

`let` と最後の式、四則演算、scalar比較、三項選択、boolの論理演算、`xyzw` swizzle、scalarからの `float2`／`float3`／`float4` 構築に対応する。builtinは `abs`／`floor`／`frac`／`min`／`max`／`clamp`／`smoothstep`／`saturate`／`lerp`／`exp`／`pow`／`dot` と `sample(resource, uv, lod)`。演算幅・意味・Stageは既存Graphが受け付ける範囲で、暗黙の色・座標意味変換はしない。vectorとscalarの乗算は `Scale`、他の四則は同じ幅とする。選択と論理演算は既存Graphと同じeager評価であり、条件付き処理の省略を望むComputeは既存の `When` を使う。

入力は最大65536文字、式の入れ子は最大128。Graphのノード・資源・Native等の既存上限や明示DeviceBudgetを変更しない。未知の構文／名前／型は `SHADER_EXPRESSION_SYNTAX`／`SHADER_EXPRESSION_SYMBOL`／`SHADER_EXPRESSION_TYPE`、既存の型・意味・予算違反は既存コードを維持して、式の位置とHintを返す。名前の不一致には近い候補を返す。構築途中で失敗したGraphは破棄し、以前受理したProgram／rendererへ候補を適用しない。

SDKの `examples/shader-expression/` に最小例と対応範囲を置く。`find-api.ps1 -Type Engine.Rendering.ShaderExpressionCompiler`、`find-api.ps1 -Code SHADER_NATIVE_DECLARATION`、Catalog `shader.typed-expression` が発見入口。Nativeの長さ・構文診断にも、この入口へのHintを付ける。Nativeの4096文字／括弧64個／引数16個の上限は変えない。

一般HLSL、任意文・代入・ループ、暗黙の関数宣言、資源の自動作成、動的C#実行、全Stage・全Targetの対応は含まない。利用できるGraph操作を正確に診断し、未対応を黙って別表現にしない。
