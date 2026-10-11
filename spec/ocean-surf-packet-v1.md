# 曲線状の沿岸波と同じ泡帯 v1

後続10.99の[泡輪郭・roller・残留尾部の契約](ocean-surf-foam-finish-v1.md)でSurfPacketを拡張した。以下の高さ.65mや初回の泡方針は10.98の契約として保持し、現制作は新仕様と[進捗](../plans/ocean-surf-foam-finish-progress.md)を参照する。

2026-10-10。既存Tidal Coveに一本の岸向き演出波を追加する制作契約。参考画質や物理砕波の完成を意味しない。

## 制作入口

`assets/showcase/tidal-cove/run.ps1 -SurfPacket Curved` を明示する。既定 `Off` は旧制作を保つ。
CurvedはReference Surface、Spectral時間、Material泡、通常表示で使う。Underwater／Legacy／他診断との組合せは具体的に拒否する。
`CoastalRecipe.cs` の `SurfPacketRecipe` は標準C#から公開Shader演算を組み立てるゲーム側recipeである。
受理済みLiveの16入力上限内へ収めるため、既存ファイルに配置する。エンジンのBackend分岐や上限変更を追加しない。

## 波面と時計

- 中心X=-3m、幅20m（中央12mは最大支持、両端はsmooth fade）。
- 波頭Z=-5→2.5m、速度1m/s。湾曲は `crestZ = frontZ + .012*(x+3)^2`。
- 最大高さ.65m。前面幅.85m、背面幅2.8m。滑らかな非対称heightfieldで、巻き込む面はない。
- 周期7.5秒、出現・消失各.7秒。周期端で高さと一階微分が0になる。
- 波頭泡の支持は同じqの `(-1.05,-.40,.20,.65)m` のsmooth band。前端は高さの残る前面内に置き、sourceとfresh appearanceへ同じ幅を渡す。
- CPU `PhaseSeconds(elapsed)` をGeometry、Coast source、Water appearanceそれぞれの型付き `tidalSurfPhase` Uniformへ同じ値で送る。
- 絶対 `waterFoamTime`／FFT clockを維持する。周期を泡年齢から求めず、既存Historyの時間を巻き戻さない。

`Sample` はHeight、world XZ Gradient、固定world HeightRate、CrestFoam、TailFoamを同じ曲線・時間支持から返す。
Gradient／Rateは空間・時間・左右fadeの積微分を含む。Foam出力は有界の形状支持で、保存coverageや物理的出生率とは区別する。

## 接続

既存Reference Runupの後、Film・contact/flow計算の前へ波のHeight／Gradient／Rateを加算する。
同じ結果が実Geometry・接触・流れを駆動し、集光は既存の実頂点を参照する。Boundsへ.65mの包絡を加える。
泡sourceは同波頭のCrestFoamと実contactのwet支持で発生する。旧FFTの無関係なcrestを追加sourceにしない。
表示も同じ波頭の位置からfresh泡を作る。既存owned atlas、FoamRadiance、輸送coverage・年齢・物質座標から尾部と残留泡を描く。
TailFoamは調整用の支持出力で、保存された尾部の代わりに毎frame貼り直す方式へ使わない。
同Sun／Sky／Shadowと水の透過・散乱の既存制作を再利用する。
Geometryのphase更新は細波clockの有無に依存させない。Fixed＋Virtualのように細波heightがない構成でも宣言済みpacket時計を更新する。

## 範囲と判断

追加Pass／Resource／History／Nativeは不要。既存24作者Pass／4History、Native32／nodes4096／resources8を維持する。
最初に低い海岸視点で曲線状の前面・白い波頭と短い尾が読めるかを実画像で判断する。
その後一周期以上の実録画、対象のGPU受理・回収を確認する。静止Cameraでも波clockは進む。
HeightOnlyで足りなければ水平変位・別波頭Geometryへ進む。3D overturning、保存型砕波、流体・spray solverや参照品質の完成とは呼ばない。
完成したrunと所見は [制作進捗](../plans/ocean-surf-packet-progress.md)へ記録する。
