# 米と中華鍋の試用契約 v2（文書入口はv1を維持）

一般のRigid/Batched Worldとは別の、Q16.16・同一Capsule粒子の試用World。1 unit = 1 cm、時間は実秒、固定Tickは1/64秒。米の半径1mm、中心線半長1.5mm（全長5mm）をQ16で量子化し、正規化質量1。全粒同質量なので実質量の共通係数は運動へ影響しない。重力981 unit/s²、円摩擦係数0.3、反発0。既存primitive寸法制限やQ32物理の数値／保存契約を変更しない。

1LSBは約0.0001526mm。hot pathはchecked Int64中間値とnearest-evenの積／商／整数sqrtで、floatを使わない。描画用公開VectorだけQ32へ正確に16bit shiftする。最初のQ32版は256粒384Tickを通過したが約162〜279ms/Tickで遅く、別実験契約`physics-rice-capsule-bowl-q16-v2-experimental`へ分離した。旧v1保存の互換読込は追加しない。

鍋は半径100mm・深さ30mmの開いた球面cap。姿勢と並進を作者入力から整数clockで生成し、接触速度は v + ω×r。規定運動の鍋は無限質量であり、手／鍋の力学応答や一般凹Meshではない。Tossは短い有限運動で、入力がないとき鍋は固定。米は真のCapsule中心線距離で接触し、均一Capsuleの慣性と角Impulseを使う。軸対称形状のAxisと角運動量を保持する。

連続数値配列・再利用grid/pair scratch・決定したindex順の逐次接触処理を使用。候補範囲は球包絡。COM速度＋Capsule中心線の端点速度（長軸まわりのspinを除く）＋鍋の運動から4/8/16/32substepを選び、相対鍋座標の前後位置から内壁の横断を捕まえる。同じsubstepの並進pose差と中点の角速度を接触へ使う。位置補正が候補の余裕0.05unitを消費したら再生成する。これは鍋の内壁へ限定したsweep guardで、米同士の一般CCD／外壁／厚いrimの実装ではない。開口を越えた米の流出は計数し、内部へ強制回収しない。

事前品質条件：最終の米間／内壁／4cm下のtabletopの最大侵入は半径1/4（0.25mm）以下。速度成分400unit/s以下、角速度成分512rad/s以下、位置±64unit、Axis squared norm誤差4raw以内（Q16）。移動量が32substepのsweep予算を超えると拒否する。毎Tickは受理状態から私有候補へ計算し、品質／範囲失敗はTick・状態を保持して拒否する。品質失敗は同じ入力から位置反復を2→4→8→16→32へ有限再試行する。初回8反復の余裕を見て2から開始したが、品質閾値は実測後に緩めていない。

必要な確認は256→512→1000粒の各384Tick（6秒）：初め2秒固定pile、Tick128・256であおり、最後着地。短いStep時間・割当・接触解決数・侵入・流出を記録。1000粒の初期16Tick再実行／Tick128保存後のあおり32Tick suffix一致と、32Tickごとの全pair独立幾何oracleを確認する。独立oracleはfloat座標／double線分計算で、誤差余裕0.0001mmを加える。性能の目安は物理15.625ms/Tick、host描画を含む安定64Hzの認証とは区別する。NativeAOTは今回の最小試用には要求しない。

`Contacts`は採用attempt内の反復で実際に解決した接触の累計、`CandidatePairs`は採用attempt内の瞬間最大。拒否attemptの費用はStep wall時間に含まれる。`MaximumBowlPenetrationRaw`はtabletopも含む境界値。`AirborneGrains`は「開口より上、または内壁に非接触で上向き速度5unit/s以上」の表示指標で、粒同士の支持を含む厳密な空中判定ではない。`RICEW02`にはTick・tossStart・Position/Axis/V/world momentumを保存し、導出scratch／統計は保存しない。

試作をそのまま完成ゲーム、一般ECS／SDK／Jobs、熱／粘性／油／具材、鍋外壁衝突へ拡張して認証しない。記録は小JSON・実GPU GIFと最新製品に絞り、私有Build cacheとPNG列は確認後に削除する。
