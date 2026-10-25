# 主波の閉泡群と実三角形への着水 v1

公開の標準C# Shader／Pass／Resourceを使うTidal制作仕様。実装は `assets/showcase/tidal-cove/BreakerFoam*.cs`。最終Sourceと実画面は [専用進捗](../plans/breaker-foam-landing-progress.md) の凍結receiptで確認する。

1. 8群に9body、2neck、2childを配置し、104閉shell／7,488頂点／43,680 indicesを固定Meshに持つ。各bodyのREST配置・不等径・出生遅延を公開helperで共有し、各slotは同frameの最終水面三角形から独立に位置・法線を読む。毎TickのCPU Mesh生成はない。
2. fresh光学密度は同じ出生・寿命・配置によるREST支持のunionへ限定する。nearest群と前後群の27候補をbounded Foldで調べる。旧6層の光学増幅はActiveBreakerFoamで外す。これは生成領域の支持であり、実閉体積のraster coverageや保存泡の質量ではない。Offでは旧光学応答を保持する。
3. 離脱は同epochの前成功frameから閾値を横切った場合に限り、実anchor P／N／速度と時刻を保存する。child中心の共通式を描画・接触で用いる。cold後半開始、巻戻し、100ms超のstep、周期変更で過去の発射・着水を作らない。
4. 各childの前成功中心から現在中心へのfoot segmentを検査する。現在の水面bufferの公表32byte ABIと実indexed三角形を読み、launch REST chart近傍638三角形から前面を横切る最小tを選ぶ。fold済worldXZを高さやUVへ逆変換しない。退化・平行・逆向き・範囲外は未命中。地形は同knotsのWorldTerrainHeight Atlasを読み、下降交差を7回の二分探索で絞る。両者の小さいtを採る。
5. 接触点・時刻・法線・水／地形modeと水面の三角形barycentric由来UVを保存する。水面接触後は同UVの現在の実三角形へ追従し、地形接触は静的地形の接触点を保持する。0.18秒のC1遷移でcontact frameへ収束、0.45秒まで不等径の横拡大、厚みを減らしながら消散する。land lifeもC1復帰し、出生／消失とMotionの可視性を同じ式で判定する。
6. 前成功world頂点Historyを使い、実変形・落下・着水追従のMotionを維持する。resetや未出生ではvalidを落とす。27作者Pass／6Historyを維持し、着水のfieldは同State Historyの8×12へ収める。通常Game Viewで画像／State readbackは行わず、必要時Captureだけ取得する。

接触は局所窓内の点segmentと現在meshの検査であり、移動meshの連続sweep、全落下経路の探索保証、泡全体の衝突、流体の質量保存やsprayではない。水面への追従は保存したmaterial UVで、波面を流れるfoam advectionは別工程。光学支持は保守的な名目寸法、shell同士の重なりはopaque描画でありsolid unionではない。任意時刻の非自己交差／参考画質／60FPSは別の受入項目とする。
