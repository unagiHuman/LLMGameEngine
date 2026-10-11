# 沿岸波頭の肩・内側lipと泡座標

2026-10-11。[Continuousの初回制作](ocean-continuous-crest-v1.md)で残った薄い面と縦筋を対象にする。実結果は[進捗](../plans/ocean-crest-roll-progress.md)へ記録する。

明示 `SurfPacket Continuous`／`GeometryGrid CoastalParametric`／`GeometryDetail Virtual` を使う。公開C# `OceanGeometryAuthoring.Build` の一つの97×193海面、同frame FFT／Coast／Runup／Film／tail relief、前成功頂点の一般Motion、24作者Pass／4Historyを維持する。Engine／Liveの受理済みDLLを再利用し、新しいEngine APIや保存schemaは導入しない。

従来の変位 `(0,.06,.62)*S*B(q)` は全断面で方向が一定で、上端の肩と内側へ戻るlipを別々に作れない。今回は同packet曲線から `q=restZ-CrestPath(restX,phase)` を求め、C2 compact bell `B(q;c,r)=max(0,1-((q-c)/r)^2)^3` を使う。Z変位は `.88*S*B(q;-.08,1)`、Y変位は `.24*S*B(q;.18,.70)`。別の中心／幅を持つ二曲線で丸い肩と戻りを制作する。Sは既存の横支持・phase rise／fall・現在surface-ground depthによるwet支持。全空間接線へprofileとS双方の積微分を加え、actual triangle Normal／Depth／Motionを使用する。基礎Bounds／Shadow fitはY+.24m／Z+.88mを含む。

これは有限な作者surface変形。単一interface上の断面の厚みであり、独立した泡体積・内部空洞の光路・全時刻非退化・衝突・保存流体の保証ではない。既存のfinite／非退化／Bounds／UV／topology guardを弱めず、失敗候補は原本を保持する。Virtual細波、既存泡照明3Y／同Sun／Sky／geometry Shadow、露出を保ち、形状改善を照明増量へ置き換えない。

Fresh泡の支持とpore座標は同画素のSurfaceUvから再構成する同restを使う。fold後worldXZの平面投影は垂直／折返し面で座標が圧縮され、縦へ伸びたdetailを作るため使わない。既存planeのOrigin／AxisU／AxisVをrestへ適用し、すでに読むSurfaceUvを共有する。追加texture／Native／Passは不要。これはrest座標の制作政策で、surface arclength／strain metricではない。輸送済みcoast materialのcoverage／age／座標・通常のOff／Curved／Breakingは維持する。

終了条件は対象ゲームのCompile／Inspect、変更した二profileのShader式と独立数式・積微分の代表CPU確認、低いCoastSun視点での実1080p共有表示・Camera移動・一周期・正常回収、実録画と短いGPU／memory計測。旧suite／全Targetを再実行しない。形状を実画面で評価し、自然破断・着水泡・surface metric／Geometry細波・参考品質と60FPSを別の残務として扱う。
