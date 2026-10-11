# 白波の細部・内部陰影と岸へ広がる着水泡

2026-10-11。[局所崩れ](ocean-crest-breakup-v1.md)の同一本の波を、細部／陰影→着水泡の順で制作する。[実結果](../plans/ocean-whitewater-shore-progress.md)と各凍結stageを参照する。明示Continuous＋CoastalParametric＋Virtualだけを変更し、旧Off／Curved／Breakingの制作を維持する。標準C#のhelper・公開Shader／Coast material契約を使用し、Engine DLL／保存schema、97×193 topology／前成功Motion、24作者Pass／4History・既存予算を維持する。

白波のfresh表示は同packetのcへ `f=1-(1-c)^1.75` の光学的な密度補正を使う。旧指数2より弱くするが、空間支持の零点は変えない。既存owned atlasを同rest座標と明示footprintで読む。patch tile .70m／pore tile .26m、breakup .74／bubble .30／erosion .40とする。これはtile寸法で、実bubble直径やsurface arclengthの保証ではない。fresh支持内の古い泡表示へ `(1-.40f)` を掛け、別座標のoldが孔を埋め戻すことを抑える。Historyのcoverage／age／material座標を削除せず、fresh支持が退くとold表示を戻す。

FoamRadianceのContinuousだけ、微小表面の方向を `normalize(n+2.5Y)` とし、旧3Yより面の向きを残す。unit入力に対する長さは少なくとも1.5で、既存のnormalize guardを維持する。Skyは実normal応答55%と上向き補填45%、同filtered coverageのcoreからSky応答を.70〜1／Sun応答を.55〜1へ変える。実水面Normal・水光学・露出・Sun／geometry Shadowを変えず、unpremultiplied radianceへ作用してcoverageを二重に掛けない。これは上向きmicro-surface分布と局所多孔質の陰影近似で、実自己Shadow／独立泡体積やmultiple scatteringではない。実CoastSunのSun=(-.26845,.46947,-.84115)では、岸向き垂直面のwrapが約1.792以下だとSun項が零になる。初回.85／次1.35の暗い画面を受理せず、密度と照明を再調整した。

生成水面のShadow頂点共有と依存自体は既存契約にあるが、全水面を不透明casterにすると海底・集光・透過光まで遮る。今回の描画でそのflagを単純に有効化しない。選択的foam caster／透過Shadowは別の公開契約として設計する。Shadow biasはworld2.5cmの既定を維持する。

着水泡は同collapse patch／q支持・同7.5秒clockから作り、現在の湿った接触だけで出生させる。出生時間の立ち上がりはpatch開始+.25〜+.65秒、減衰は旧+1.1〜+1.55から+1.5〜+2.3秒へ延ばす。岸側qの立ち上がり-.10〜.25mは維持し、終端fadeを旧.95〜1.60から1.8〜3.0mへ広げる。最大源はphase5.85秒で零になり、周期境界前に1.65秒を残す。空間／時間支持の積分は約1.94／1.66倍だが、地表・wet gate前の作者包絡であり、実泡量／可視幅や保存流体ではない。

TailFoamと同Impact支持を共有して岸向きflowへ接続し、物質座標・平均年齢・減衰は既存Historyに任せる。同じ.002〜.025m thin-wet／.35〜.8m shallow gateを維持する。乾いた岸へ無条件に書かず、既存の地表上wet residueの表示を使う。波本体のHeight／Gradient／Rate式・collapse Value／X／Rateは不変だが、広げたTailFoamがflow／Historyと尾部reliefを変えるため、最終Geometryの一致を主張しない。新Historyや時計の再貼付は導入しない。

通常確認はgame Compile／Inspect、段階ごとの同CoastSun実1080p・Camera移動と録画、短いGPU／native memory・回収に絞る。今回の定数・既存式調整に旧数値suiteを反復しない。参考画質と安定60は実結果と残務を区別する。
