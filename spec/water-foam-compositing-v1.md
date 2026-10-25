# 水膜と泡の独立coverage v1

2026-10-13。沿岸画質工程のための公開C#契約。再利用沿岸部品と自動修正工程の完成とは分ける。

`WaterSurfaceAppearance.FoamCompositing`は、泡を完全な水面色の中で混ぜるか、画面上の独立したcoverageとして扱うかを明示する。

| 値 | 意味 |
| --- | --- |
| `WithinSurface`（既定） | 従来の水面色内で泡coverage `f`を適用し、完成した水面色へsurface coverage `s`を適用する。最終泡係数は`f*s`。 |
| `IndependentCoverage` | rawの泡coverage `f`を画面上のcoverageとして扱う。内部の色混合だけ`f/s`、最後の水面合成は同じ`s`。最終泡係数は`f`。 |

独立方式は`SurfaceCoverageFromFoam`または`SurfaceCoverageFromDonor`の一方を必須とし、その戻り値を`0 <= f <= s <= 1`で検査する。callbackは一回だけ評価し、内部と外側で同じ式を使う。Donor方式では、現在のrasterから確定した屈折・同UVの背景情報も使える。`s=0,f=0`は分母1を選択して0とし、正のcoverageにepsilonを足さない。非有限値・負値・`s<f`は無効であり、暗黙のclampは行わない。不正enumとcallback欠落も具体的な契約エラーになる。

## 制作例

呼出側が同じframeの水膜coverageを組み立てる。`filmCoverage`は作者が宣言した式であり、エンジンが接触や地形を推測しない。

```csharp
var appearance = new WaterSurfaceAppearance
{
    FoamCompositing = WaterSurfaceFoamCompositing.IndependentCoverage,
    SurfaceCoverageFromFoam = (shader, world, foam) =>
    {
        var g = shader.Graph;
        var film = filmCoverage(shader, world);
        return g.Add(foam,
            g.Multiply(g.Subtract(g.Constant(1f), foam), film));
    }
};
```

`s = f+(1-f)*film`なので、同UV背景`B`、泡を含まない水の光学色`W`、泡の光学色`F`に対し、最終色は

`B*(1-f)*(1-film) + W*(1-f)*film + F*f`

になる。薄い水膜で泡が二重に弱まらず、泡の孔へ余分な水面opacityを足さない。`film=0`でも独立した泡coverageを表せるが、実rasterの水面が非active／拒否である場合は表示を有効化しない。

等価な減算形`1-(1-film)*(1-f)`はfloat32でdry Film時に`s<f`へ丸められるため、制作例では加算形を使う。部分水没のopaque泡を光学処理するTidalのDonor policyは同UV exact identityで`s=1`を選ぶ場合がある。この場合の水係数は`s-f`であり、常に`film*(1-f)`とは限らない。

raw `Signal.w`、`FoamRadiance`／Scattering callbackへのcoverage、構造診断は変えない。変更は通常Colorの最後の光学混合に限定する。既存のrefraction donor検査、Depth、背景／clear選択、数値guardを維持する。新Texture／Pass／Historyを必要とせず、coverageの既存Native guardを置き換えるためNative数も追加しない。

## 沿岸で残る別の問題

泡のために持ち上げたGeometryの最終深度からFilm coverageを求めると、細孔で泡を光学的に消した後も透明な隆起が残りうる。このAPIだけで未隆起の水深を復元しない。

Tidalの候補では、後方reliefの高さを飽和した`live`ではなく実cohort密度で重み付けし、同じ積微分をNormalへ渡す。body／rim支持とcrownのfield契約は保つ。未隆起Filmの明示データ、太いbodyと細いrimの表現域一致は、実画像に応じて別途進める。

## 確認範囲

CPUの契約拒否と既定IR／Source、独立した色の恒等式、実GPUのraw SignalとColor tensor、失敗時旧owner保持・回収を区別して記録する。海の参考画質・60FPS・全TargetはこのAPIの合格条件へ合算しない。実結果は[沿岸制作進捗](../plans/coastal-quality-authoring-progress.md)へ記載する。
