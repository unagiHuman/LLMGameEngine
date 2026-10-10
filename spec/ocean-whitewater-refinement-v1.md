# 白波の破断・実形状と水膜境界の制作契約

2026-10-10、10.88。[前工程10.87](ocean-water-lighting-v1.md)の公開C#契約を使い、Tidal Coveのゲーム側を調整する。[確認記録](../plans/ocean-whitewater-refinement-progress.md)。初回は受理済みDLLを再利用し、実画面に残る筋の修正で明示的なColor選択APIを一つ追加した。保存schema・Pass・Historyは追加しない。

## 新しい泡と輸送した泡の細部

Material経路の入力coverageは瞬間的な波頭・接触泡であり、輸送済み密度は別のmaterialCoast readerから取得する。従来は生の入力coverageと細部処理済みの輸送泡をunionしていたため、発生直後の白い面が細部の穴を埋めていた。

Referenceでは両方へ同じ公開`SampleDeformedMaterialCoverage`／`SampleMaterialCoverage`を適用してから、`1-(1-fresh)*(1-old)`で合成する。新しい泡の座標は明示したFoam planeのorigin／AxisU／AxisVから求め、年齢0・identity differentialを宣言する。輸送した泡は現在の平均出生座標・年齢・局所変形と支持confidenceを使う。時間で周期的に貼り直さない。

同じData atlasのtile periodはpatch `.9m`、bubble `.32m`。atlas内の4／16個のsiteによる代表間隔は約22.5cm／2cmであり、物理的な泡半径ではない。2帯域の明示footprint／Mip filterを保つ。両集団で合計4texture read（従来2）、同じNative宣言とResourceを再利用する。

Breakup `.86`、bubble `.64`、coverage erosion `.55`、age1.5〜10秒で最大`.35`、stretch1.05〜2.6・age.15〜2.8秒でsplit erosion`.42`／最大loss`.18`。union後の光学応答は`1-(1-c)^1.22`。Historyの密度・年齢・出生座標を変更する処理ではない。Legacyの制作設定は保持する。

## 白波の凹凸と照明

Reference Spectral Gridでは同じ瞬間crest supportを最大8cmの実Geometryへ加える。3つの非整列mode（波長約6.41／3.86／3.33m）を固定格子のGaussian filterで評価し、C1形状のfactor`.12〜1`で持ち上げ高さを変える。速度`(.13,.36)m/s`、既存の更新されるGeometry clockを使う。

高さ`B*L`のworld勾配・固定world rateは積微分で計算し、`AddWorldHeight`から現在の水平mapのtangent／parameter rateへ反映する。保持三角形を読む集光と前成功頂点のMotionも同じ形状を使う。基本modeのNyquist余裕と、非線形smoothstepの全harmonic／任意変形のalias proofは区別する。Virtualは従来の均一shellを使い、未更新の新clockは作らない。

泡radianceは同Sun／Sky／geometry Shadow・現在Normalを維持する。最終filtered coverageの`.65`乗で空洞遮蔽を近似し、Sky gain`.72〜1`、Sun gain`.55〜1`を掛ける。coverage自体はエンジンで一度だけ適用する。この陰影は光学的な多孔質層の近似で、体積ray march・泡内部の自己Shadowではない。

実Geometryの厚みと泡の細部は追加するが、古い泡尾部の体積、離れたspray、overturning、保存型砕波solverを実装したとはしない。

## 固定格子の水膜境界

97格子のZ間隔は約58cm。岸勾配`.17`に対する旧3cm transitionは約18cm、0.30cellにしかならず、頂点Film高さと連続Film勾配から作る法線が境界で食い違う。

Reference専用`ReferenceFilm`をtransition`.14m`、dry separation`.01m`、coverage`.06m`とし、GeometryとColorが`FilmFor(scene.ReferenceCoastQuality)`で同じ設定を選ぶ。白波supportも水深`.14〜.34m`へ移し、Film遷移全体で追加shellをゼロにする。Contact／wetness HistoryとLegacy `.03/.025/.025m`は保持する。広い遷移は描画政策であり、全三角の補間誤差を解消するLODではない。

### 光学処理で拒否された画素の背景選択

Filmを広げても、通常の水光学でfacing／depth／monotonicityを拒否した画素は、従来Color選択の`active ? waterColour : primaryColour`から未処理の水Mesh色を表示していた。緑の細長い三角形として残ったため、`WaterSurfaceAppearance.CompositeRejectedSurfaceWithBackground`を追加する。

既定falseは従来IR／HLSL／Uniformを維持する。明示trueでは通常Colorのinactive画素を、既存のwater-excluded背景の同UV RGBへ戻す。構造診断では追加Sampleも宣言せず、診断の条件と出力を維持する。不正なnumeric候補を背景で隠す設定ではなく、eager guardを維持する。Tidal CoveのReferenceだけがtrueを宣言する。

```csharp
var appearance = new WaterSurfaceAppearance
{
    CompositeRejectedSurfaceWithBackground = true,
    CompositeClearBackground = true
};
// BuildAuthoredへのbackgroundは、水のObjectIdをExcludeした同Viewで作者が供給する。
```

この選択はfacingだけでなくdepth-invalid／occluded／clearなど通常air-side inactive画素にも適用する。Colorだけの契約で、Depth／Normal／ObjectId／Motionは元の水Geometryを保持する。水面裏側・水中輸送、透明Depthやclip Geometryの修復を推定しない。追加Resource／Pass／History／Native宣言は不要。

## 確認範囲

CoastSun／CoastalDay、1080p producer、動くCamera、24作者Pass／4History、Native32／nodes4096／resources8を維持して実画像を確認する。GPU費用は同じ時刻・Camera・Sunと受理済み製品の既存10.87録画と比較し、Capture近傍や初期化待ちを描画時間と区別する。

独立の数式検査、実Shader受理、共有Present、目視品質を区別する。有限で表示できることを参考動画の完成品質や安定60FPSとは扱わない。
