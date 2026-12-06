# 風で動く草の影と post の光

SDK の `new-game.ps1` で標準の骨組みを作り、このフォルダの `GameRules.cs` と `AuthorShaders` をコピーする。`build-game.ps1 -Project <game> -OutputDirectory <product>` で製品を作る。Windows Vulkan Forward の作例。1,936 本の草を保持インスタンスの区画にまとめ、主カメラと太陽の 3 カスケードに渡す。

## 風で動く境界

`CompileVertex(..., displacementBound: .24f)` の値は、元の各頂点から `transformed` までのローカル座標での最大距離。uniform、頂点属性、インスタンス属性が取りうる全範囲を含める。草の振幅を .24 以下に制限してから、材質の `CullWithVertexDisplacement = true` を設定する。選別用の境界を広げるという点で Three.js の `boundingSphere` と同じ用途。エンジンは非等方スケールやシアーを含む変換を境界に適用する。

`frustumCulled: false` の行は表示と影の選別を無効にする。`SHADOW_COST_CULL=off` で作例の影を従来の提出と比較できる。主・追加ビューは `CompileVertex` の変位上限を引き続き使う。影は光源投影の左右上下から完全に外れたものを除く。境界が証明できない生成頂点、スキニング、モーフ、組み込み Deferred 草は従来の経路を使う。

開発ホストの `dev-game.ps1 stats -Json` の `shadowPasses` と、`ENGINE_GPU_PROFILE_DIRECTORY`、`ENGINE_GPU_PROFILE_SCENE=1` を指定した製品の `sceneWork.shadowPasses` に、光源・面ごとの draw、instance、`culledInstances` が出る。`displacementCulledInstances` は変位上限付きの行の除外があった場合に出る。`ENGINE_GPU_PROFILE_VIEWS=1` を加えると段別 GPU timestamp を取得できる。`SHADOW_COST_EXTRA_VIEW=1` で追加ビュー、`SHADOW_COST_LOCAL_LIGHTS=1` で点光源とスポットの面も確認できる。

境界の試験では `ENGINE_SHADER_AUDIT_VERTEX_DISPLACEMENT=1` の状態で材質を再 Cook して同じ環境で試験する。実際に GPU で描いた頂点の変位が上限を超え、その診断値が画面に届くと `SHADER_GLSL_VERTEX_DISPLACEMENT_EXCEEDED` に頂点モジュール名が出る。作例で `SHADOW_COST_AUDIT_FAIL=1` を加えると過小な境界を再現する。自分の場面では試験時にカリングを切り、視点と風の時刻を変えて対象を画面に入れる。監査は視点から見えない頂点やすべての入力値に対する数学的な証明を代替しない。

## post の影

`ConfigurePost` で `ColorSampleBinding.ForwardDirectionalShadow("sun")` を設定し、GLSL で同じ名前に束縛した `sampler2DShadow` を `shadowVisibility(sunDepth, p)` で読む。`p` はワールド位置。`PostModule` は各画素の視線上で太陽の可視率を積分する。`SHADOW_COST_READS` を `0`、`1`、`4`、`8` に変えて `user-post` の GPU 時間を採る。`SHADOW_COST_READER=texture` は同じ位置を使い、`PostTexture2D` の線形 RGBA8 サンプラーで読む計測用の切替。`SHADOW_COST_RECEIVE=off` は主ビューの地面の受影を切り、`forward-pass` の比較に使う。

1080p の B-4 相当の 8 段と水面用 1 回の post は RTX 4070 Laptop GPU で、影関数のインライン化後に約 2.5〜2.7 ms。水面・霧・光の積分も含む値。負荷は境界の重なり、PCF 半径、マップへのアクセスの局所性で変わる。半径 0 でも補間付きの設定では 2×2 の深度比較を行う。光の筋を描く領域を絞るか、独立した小さいターゲットで積分してから補間する。1 枚の固定投影で足りる場面では、`ForwardLightShadow.Directional` の単独マップを使うと実際のカスケード切替と段間の補間を省ける。
