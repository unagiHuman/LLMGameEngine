# 米の残留負荷：三対象の個別試作契約

対象は[前回の計測](../plans/physics-rice-load-audit-progress.md)から選んだ静的grid、Coverage葉、鍋guard。親sourceは`86fa9c3443f74ef07716777b1c27eb59783f794c`。実装と採用を区別し、数値／仕事量を変えない二案と、十分条件を厳密にして時間幅が変わり得るguardを別に評価する。

各候補を私有snapshotへ分離し、同じDLLの無効／有効を独立processのOFF→ON→ON→OFFで実行する。各processは元のW09二入力をfirst→secondの順で扱い、各入力は別process。元warmを保持して32Tick予熱後、元入力を再Loadし32Tickを測る。Step(bool)直接呼出しだけを時計内に置き、Save、公開統計・仕事量、独立double品質、圧縮は時計外。自己Replay32／Load16 suffixを各processで検証する。異なるDLL・時間帯の絶対時間は改善率として比較しない。

SDK10.0.401／.NET10.0.12、Linux managed、AVX2対応CPU、cgroup4CPU、既存PGO／GC／affinity・hot method方針を維持する。dt1024raw＝1/64秒、予算15.625ms、production侵入0.25mm、oracle0.2501mm、repair32、escape0を変えない。時間・GC・private診断は一致要件から除外する。

## 静的grid

成功した同じ`grid.Build`の直後だけ有効なreceiptを持たせ、4候補をpacked signed integerで比較する。Keyが許すcell範囲から全座標の絶対値は2^26未満、差はsigned Int32、3平方和はsigned Int64内。AVX2の偶数Int32 lane乗算で4つのInt64平方を得る。

Q16 RNEで丸めた距離平方がN以下になる最大raw値は`N*S+S/2-(N&1)`。軸判定・距離判定はinclusive、当たりlaneは元の順で一件ずつ容量検査・追加する。短いchain、境界cell、非対応ISAと対象外solverは元scalarへ戻す。fresh receipt外で新kernelを使わない。

BigInteger predicate、半端chain、負座標、cell／Key境界、容量残り0〜4と拒否時のordered prefix、実Step拒否の公開状態保持を確認する。元配置を用いた局所ABBAは全Stepとは別の診断とし、結果の曖昧さが残る場合だけ行う。

## Coverage

二案を独立flagで試す。known membership葉は既追加pairなのでoverlap比較を省く。成功した先行queryのbodyとの葉は、全domain refit後の対称性を使い比較を省く。後者のbitmapはqueryが成功した後だけsetし、batch外・失敗・初期化で無効にする。

内部nodeとleafまでの訪問、旧公開counterの加算位置、left-first順、容量拒否prefixを維持する。新private counterで実比較／省略数を区別する。既追加／未知、overlap／nonoverlap、先行／後続、bitmap境界、満容量と途中拒否、単独queryと失効を確認する。全Save byte、29統計、全公開work42／17／7が無効版と一致することを求める。

## 鍋guard

相対速度L1をbounded ceil L2へ、z軸回転の3D leverをXY leverへ絞る二案を別々と組合せで評価する。既存checked計算を先に実行し、各項を旧上界とのminでのみ縮める。旧3D rounding reserveを維持する。

成分を±2^30へ限定して平方和とceil rootを安全に算出する。相対速度は著者鍋のQ16回転係数のmetric上界`S+4`を含める。回転leverはXY pivot＋半径＋既存余裕＋XY移動＋XY鍋平行移動。著者軌道・dyadic dt範囲外は旧証明に戻る。閾値、lip判定、repair回数は緩めない。

BigInteger ceil norm・metric・dt／範囲境界、実guard回復とbudget境界、旧checked例外の順、各方式自身の保存再開と独立品質、証明を使った後の拒否・外部修復を確認する。旧版との軌道・仕事量差も記録し、一致を装わない。retry減少と追加証明費を両方測り、仕事量だけで採用しない。

[実測・採否](../plans/physics-rice-target-candidates-progress.md)／[再構成入口](../prototypes/physics-rice-target-candidates/README.md)。これはLinux CPUの限定試行であり、描画・一般World・他ISA・NativeAOTの認証ではない。
