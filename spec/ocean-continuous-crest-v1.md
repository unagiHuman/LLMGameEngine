# 連続した沿岸波頭の公開C#制作

2026-10-11。局所Breaking試作の硬い32分節を、同frameの海面へ接続する制作単位。実結果は[進捗](../plans/ocean-continuous-crest-progress.md)を参照する。

この文書は初回stage-v9の契約。後続の同じContinuous入口では[肩・内側lipと泡座標](ocean-crest-roll-v1.md)へ更新し、最大.88m／.24mの別profileを使う。初回の.62m／.06mと同bell変形は凍結旧構成の履歴として読む。

`SurfPacket Continuous`／`GeometryGrid CoastalParametric`を明示する。公開`OceanGeometryAuthoring.Build`の一つのGPU海面へ、FFT／event／coastal runup／Film／保存泡のreliefを評価し、その結果へ有限な局所水平foldを加える。既存CameraHeightfieldのHeightOnly検査を変更しない。旧Off／Curved／BreakingとCameraLodは別の比較経路として保持する。

固定矩形97×193の正規UV／indicesとidentity Worldを維持。rest座標はX(-32,-15,9,32)、Z(-40,-8,5,16)、UV(0,1/6,5/6,1)で区分線形に対応する。中央24×13mへ64×128cellを配置し、外側へ連続した同Meshを接続する。Camera追従LODではない。実表示の近景に必要な密度へ配分し、FFT4〜24mと3.2mの解析bridgeを保持する。区分境界・fold後の任意投影の全時刻alias proofは今回の契約に含めない。

最終構成は`GeometryDetail Virtual`を明示する。初回Grid候補ではfold前restに加えたGをfold後worldで差し引いており、同成分の相殺にならないため受理しない。現在はGeometryへ細波Gを加えず、同actual world点のPをNormal／光学の仮想細波として一回評価する。BRDFのfull-P消失分散を維持する。保存泡の尾部reliefとそのGeometry clockは細波Gから独立に保持する。AutoはContinuousだけVirtualに解決し、明示Continuous＋Gridはwrapper／直接C#入口とも具体的に拒否する。折り返した面のbasis／metricへ細波を輸送する契約を追加してからGeometry細部を戻す。既存CameraLod等のGrid実装は変更しない。

波頭の曲線は既存packetの六C2 lobeと同phaseで求める。局所bell `max(1-u²,0)³`、横支持、phaseのrise／impact fade、実海面と地面のwet支持を積とし、最大水平.62m／高さ.06mの変位を与える。Positionだけでなく空間接線へ全積微分を適用する。これは有界な作者変形であり、質量保存、波の衝突、砕波solverではない。非退化接線・finite／Bounds／UV／topologyの既存GPU guardが成功したframeだけを受理する。

折り返し後の世界XZは多値になり得る。fresh泡はGBuffer SurfaceUvの正規parameterからrestを再構成して同packet支持を読む。Colorは実Depth位置と同画素Normal／Footprintを使用し、資源を増やさない。集光は固定source-rest→正規parameterを明示し、現在の実三角Position／Normalを読む。実fold世界XZの逆写像や一般first-hitと呼ばない。Coastのcoverage／age／wetness／flowは既存の未変形planar-rest macroモデルを維持し、foldから保存泡への厳密な体積・運動量移譲は後続。

Motionは公開`GeometryDeformationMotionAuthoring`で前成功三頂点を参照する。既存sea頂点Historyを置換し、5つ目を追加しない。一つのproducer／geometry bindingを置換するため、24作者Pass／4History、Native32／nodes4096／resources8の上限は保持する。Float2のvertex UVだけを既存Native経路でFloat3へpromoteし、その後は型付きC#でrestとfoldを組む。Float4のGBuffer記録は公開Componentを使い、光学Shaderへ追加Nativeを登録しない。

通常frameでCPU Mesh生成／SetGeometry／波面readbackを行わない。旧80白波InstanceとそのPose更新をContinuousでは作らない。頂点数・History容量は増えるため、CPU削減をGPU／VRAM削減と同一視しない。泡の自然破断、飛沫、巻き込みの内部空洞・水厚／裏面光学・self shadowは別工程として評価する。

Continuousだけ既存`-ShoreLayerDiagnostic Layers`を使用できる。Rは最終Signal泡coverage、GはFilmのsurface coverage、Bは反射応答で、通常の表示変換を通る画像診断。生のtensor値とは区別する。固定3.6秒の実診断では波の前面にもR／Gが残り、泡支持やair-side maskの消失は観測されなかった。通常色の青い波頭を、座標欠落と断定しない。

連続波頭の泡照明は`normalize(N + 3*Y)`による広い上向きmicro-surface応答を明示する。旧opaque capと同じ幅で、低いSunを背にした細かな泡の向きの分布を近似する制作政策。同じSun irradiance／Sky／geometry Shadowを使い、Emission／露出を足さず、実Geometry／水のNormal・Fresnel・Motionを変更しない。旧Curved／Breakingの`.75*Y`は維持する。体積の多重散乱・透過／水面裏側の光学solverとして扱わず、実画像で制作効果を評価する。
