# 公開C#の条件付きShader評価

2026-10-09。`ShaderGraphBuilder.When<T>`は条件が成立する画素だけで、作者が指定した式の範囲を評価する。従来の`Select`と`SampleWhen`の意味は維持する。実GPU費用・画面比較の結果は本工程の進捗資料へ記録する。

```csharp
var graph = shader.Graph;
var empty = graph.Constant(new Vector4(0, 0, 0, 1), ShaderSemantic.LinearColor);
var reflection = graph.When(waterVisible, empty, () =>
{
    // 公開Depth / Shader / Resourceから作者が構築する式。
    // この範囲のsampleや計算はwaterVisibleがfalseの画素で実行しない。
    return BuildReflection(shader);
});
```

`body`は制作時に一度呼ばれる標準C# factoryであり、GPU上でCLRを実行するcallbackではない。Shaderは条件をGPUの`[branch] if`へ変換する。fallbackを先に評価し、条件が成立する場合だけbodyの結果で置き換える。Tの型・色空間／座標意味はfallbackとbodyで厳密に一致させる。条件は同GraphのBoolである。

## 評価と検査

- conditionとfallbackの依存は範囲の外で先に構築する。fallbackは成立する条件でも有限値を検査する。
- body内の計算・sample・数値検査は、当該範囲が実行される場合だけ行う。未実行の範囲の数値結果を検査したとは扱わない。
- Input／Uniformの宣言はbody内でも全体の入力である。GPUではbranchの前へ移し、CPU参照でも全入力を先に検査する。未実行のbodyに使うUniformも省略・NaNは許可しない。
- 選択したbodyの返り値とfallbackの有限検査は単調な異常flagへ接続する。後段のSelect等で失敗を隠さず、最終出力を診断NaNとして候補検査へ戻す。
- Nativeの許可Stage・Capability、Resourceの所有とBindingは、未実行のbodyも完全宣言として検査する。false条件で未対応機能や不正Bindingを隠せない。

数値Computeの各演算検査とColorの既存sample／座標検査は、それぞれの既存契約を維持する。Whenは全てのColor演算へ新たな有限検査を追加する契約ではない。Colorで数値をBoolへ縮約する前に不正値を観測する必要がある場合は、既存の`Divide(value, 1)`等のcheckpointを残す。Tidalの雲Box判定もclip長をこのcheckpointへ通してから比較する。

内部の中間値はそのbodyの外で再利用できない。Whenの返り値と、全体のInput／Uniformだけが外へ出られる。親の式を子のbodyで使うことはできる。独立したbody間で内部値を直接引用すると`SHADER_CONDITIONAL_SCOPE`となる。複数成分が必要なら同じ返り値のVectorとして構成し、独立計算を重複させない。

factoryがthrowしたGraphは`SHADER_CONDITIONAL_CONSTRUCTION_FAILED`で以後の編集を拒否する。新しい候補Graphを作り直す。bodyからBuildはできない。既存の候補失敗時の旧版保持を変更しない。

## 保存・能力・制限

使用時だけShader IR24となり、`When`ノードにcondition／fallback／返り値とbody開始IDを保存する。閉じた連続範囲、依存順序、正しく入れ子になった範囲、rootの漏出を保存データから独立に検査する。Whenを古いIRへ混入した場合も拒否する。

Compute限定で、公開Colorと数値Computeに使う。Vertex／Fragmentは`SHADER_CONDITIONAL_STAGE`で拒否する。最大入れ子16、既存4096ノード／32Native／8 sampled Resourcesは変更しない。Programの`UsesConditionalRegions`とCatalogの`shader.typed-expression`から発見できる。

生成Manifestは`compute-conditional-region-v1`を要求する。既定の実装済みSlang SPIR-V Profileは能力を宣言し、明示Target Profileに不足する場合は`SHADER_CAPABILITY_REQUIRED`を返す。ABI、Color Plan、GPU資源やHistoryの追加を必要としない。

`OutlineComputeValidation()`と`ReuseComputeConstantProofs()`の明示制作政策をIR24でも保持する。後者はCPUが検査済みの有限float32 literalだけのComputeCheckを再利用する。Uniform・sample・Native・算術結果・Divide・Expの検査は省略しない。旧入口、When／proof未使用のIR1〜23と生成Sourceを保持する。

## 作者 GLSL の制御フロー

作者 GLSL の、ループを含む腕・texture を読む腕・48 演算以上と見積もった腕には、GLSL の保存形式にある構造化制御を使う。頂点と材質フラグメント、Color・数値 pass の各入口で同じ判定を行う。ループ内の早期終了と、重い後続処理がある場合の早期 return も構造化する。フラグメントで分岐前に確定できる座標は微分を分岐前に計算し、分岐内のサンプルに渡す。腕や反復で座標が決まる場合の評価順と、マスク付きの影に必要な discard 判定は従来どおり。Cook と Inspect の GLSL 制御情報で、生成された分岐・ループの数と、先に評価した位置・理由を確認できる。先に評価した位置は制作時の情報で、保存 IR の読み込みからは復元されない。

既存コンパイラが実行分岐にした lit 材質の texture 読み込みは、微分位置を変えた際に画素差が出たため、該当する既存分岐と微分位置を維持する。Cook と Inspect はその位置を `LegacyDerivativeSites` に記録する。

## Tidal Coveでの接続

反射の全式を水面可視条件で囲み、Cloudの合成を同じrayのBox交差条件で囲む。密度の3 noise帯はpuffのsupportが0の点で省略し、最終の密度/domain検査は範囲外へ残す。波、雲の積分step数、自己照明LUTの8 tap、SSRの歩進数、出力解像度は維持する。GPUがbranch内を実際に省略する費用と、画像差は同Productで測定して判定する。

## 明示的な Water Signal 実行範囲（PC）

`WaterSurfaceOptions.SignalEvaluation` の既定値 `Eager` は従来の全画素評価と検査を維持する。`WaterSignalEvaluation.Scoped` は Signal の optical body のみを water mask の真の場合に実行し、偽の場合は従来と同じ `(-1,-1,0,0)` を返す。偽の画素では実行されない body 内の途中値・sample・作者 callback の有限性検査は行われない。入力、uniform、mask、共有 shading、fallback と選択結果、および実行された body の検査は維持する。Colour や他 pass の意味は変えない。変更には composition の再構築が必要で、共有 shading または Colour を独自に条件付きとする target policy との併用は `WATER_SIGNAL_SCOPE_INCOMPATIBLE_TARGET_POLICY` で拒否する。
