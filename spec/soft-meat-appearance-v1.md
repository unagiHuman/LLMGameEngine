# 柔らかい肉Sampleの材質と材料座標

2026-10-10。Windows CoreCLRの`Samples.SoftMeat`で、公開描画APIから鹿肉の材質を制作する。[制作結果](../plans/soft-meat-appearance-progress.md)／[素材と生成Prompt](../assets/showcase/soft-meat-appearance/README.md)。

`MeatAppearance`はSample内部の制作helperで、`Texture2DAsset`、`ForwardMaterial`、`MaterialProgramBinding`、`MaterialShaderAuthoring`、`MaterialNormalMapping`、`ShaderDevelopmentCooker`の公開C#を使う。engine API・保存schemaの追加ではない。外面と新しい切断面に別の512×512 sRGB画像を使い、Linear／Repeatと全mipを選ぶ。粗さは外面.29、切断面.25から色によって弱く変化する。弱い接線法線はUVの画面上の幅で減衰する。画像から実形状の変位を加えない。

`SurfaceData`の元の4引数constructorを保ち、描画専用の`RestPositions`を追加する。元の節点・成功cutの補間済みRest座標を、Position／Normalと同じ描画頂点順で供給する。Sceneは各三角形のRest法線の最大軸を選び、退化しない平面へ投影する。模様の幅は.12m。両切断側は同じ材料座標を使い、現在world位置で毎frame貼り直さない。接線基底の微分に必要なUVの面積を確保するため、描画頂点だけを三角形cornerごとに分ける。任意斜面の完全なtriplanar／繊維方向の連続場ではない。

物理model、現在Position／Normal、tet、CutIndices、切断の順序と予算、120Hz物理、6反復・4barrier、Jobsの既定2workerを保つ。表示用頂点の複製は拘束・接触・つかむ節点へ戻さない。木製板は256×256のC#画像を使い、各box面のUVを0〜1へ置く。板の材質情報の`BoardTileMetres=.40`は現行のbox UVへ適用されていない公称値で、実world周期の診断として使わない。

3画像の論理texture容量はmip込み3,145,724bytes。実GPUメモリは別のresource observationへ残す。材質式用の追加画像を増やさないが、今回のHostはSurface材質用にHDR Forwardへ接続し、既存extract／tone／packとShadowを使う。Bloom／FXAAはOFF。旧固定Forwardとの差は色画像だけでなくこの描画経路も含む。

固定Slang2026.19と既定wrapperを祖先checkoutで探し、起動時にunbound default材質とnamed surface材質をCookする。Cook結果はrun専用保存先へ置き、共通cacheを再利用する。工具の自動downloadはしない。材質生成・shader compile・初回uploadをframe時間の比較へ混ぜない。PNG録画も別runとする。今回の表示は肉の吸収・内部散乱・透過を解く生体光学モデルではない。
