# Forward の旧型材質、材質の霧と影の PCF

Windows Vulkan HDR Forward の opt-in 機能。名前付きの材質は既存の Surface IR と Cook 製品を使う。

## 材質と霧

- Lambert は拡散を π で割り、法線と光方向の内積を掛ける。Phong はこれに r187 の Blinn–Phong、近似 Schlick Fresnel と独立の鏡面色・shininess を足す。Toon は法線と光の内積を1行の数値画像の横方向へ写し、R の値を使う。画像を省略すると幅を偏微分で調整する2段の応答になる。1行画像は LOD 0、nearest または linear の clamp。光源、半球光、距離減衰、影と cookie は Forward の宣言を使う。
- Basic と Matcap は作者が色・マップを選ぶ。Normal はビュー空間法線を 0〜1 へ写す。Depth は BasicDepthPacking の灰色階調を生成する。エンジンの通常のトーンマップはこれらの出力にも作用する。旧型の環境反射マップ、Depth のバイトパックと旧型の透明プリセットは未対応。
- `GlslInputs.FlatMaterial` と各対応プリセットの `flatShading` はワールド位置の偏微分を使う。GLSL の `flat` 補間とは別の入力。既存の三角形 wireframe は固定 1 px。
- `ForwardMaterialFog.Standard`、`ForwardMaterialFog.BuildSurface` または各プリセットに設定を渡した材質は、描いているフラグメントのビュー奥行きで霧を評価する。premultiplied RGB は霧の後で alpha を掛ける。線・粒子では発光色を合成前に処理する。背景描画はこの処理の外にある。無名の既定材質への scene 全体の自動適用は未対応。別経路の `ForwardDepthFog` と `VolumeFogAuthoring` は従来の仕様。

## 影と cookie

- `ForwardLightShadow.Filter` の PCF と PCFSoft は同じ5点。回転を画素やテクセルごとに変えず、各点の比較を双線形補間する。点光源では別の cube 面に移った場合も実テクセル中心を使う。透視投影は各タップのレイと受光面の交点、正射影は受光面を投影した線形勾配を使う。ラスタライズ時のサブピクセル丸めを勾配に応じて許容する。
- 平行光は `DirectionalProjection` の正射影と PCF／PCFSoft を指定する。NormalBias は受光点を世界単位で法線方向へ移す。半径は0〜8 shadow texel。PCF を選ばないカメラの平行光、および既定 Legacy の局所光は元の経路を通る。Variance は `FORWARD_LOCAL_SHADOW_VSM_UNSUPPORTED`。PCSS は未対応。
- spot cookie は同じ透視射影でサンプルし、画像の RGB を光色に掛ける。nearest と linear の clamp を使用できる。sRGB は補間前に線形化する。RGBA8 を既存のライトバッファに格納し、入力予算と実デバイスの storage buffer 上限に含める。画像を指定した場合にだけ場面 JSON に格納する。正射影行列も明示した場合だけ保存する。
