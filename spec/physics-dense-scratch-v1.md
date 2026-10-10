# 密集接触の整数除算・座標変換とTick内scratch

2026-10-09。[数千Body計画](../plans/physics-large-world-plan.md)の追加工程10。結果は[進捗](../plans/physics-large-world-progress.md)へ記録する。旧productionは99bc953。数値mode、演算順、反復数、保存形式と容量は維持する。

## 位置witnessの領域

`TickPositionWorkspace`に成功witness用の辞書を一つだけ置き、同じStepの4 substepで容量を再利用する。`PositionSolve`に入るたびgeometry参照、unchanged入力、全辞書entryを消す。同じgeometry配列が再登場しても、前phaseの成功証明を使わない。既存の`BeginGeometry`は現在phase内のgeometry変更でも証明を消す。

Mesh、CCD guard、Sleep/activityの既存eligibility、成功計算後だけの記憶、完全入力比較、固定反復数と最後の残差検査を保つ。workspaceがない呼出は従来どおりoperation-localに作成する。並列位置Jobへこの辞書を共有せず、coordinatorだけが所有する。

workspaceは`StepCandidate`の私有localで、次Tick、World、Fork、Loadや保存へ引き継がない。失敗時は候補と一緒に破棄する。大きい辞書そのものを小blockへ分割する変更や、公開event配列の再利用は今回含めない。

## 正確な共通係数の除去

`DynamicsMath.Divide`の非power-of-two経路で、符号を外した分子と正の分母が両方2^32の整数倍の場合だけ、それぞれを32bit右shiftしてから除算する。入力のdenominator guard、Int128.MinValueを含むunsigned magnitude生成、最後の符号復元とchecked Int64境界を維持する。

分子N=fN'、分母D=fD'なら商は同じで、剰余R=fR'である。RとD-Rの比較、同率時の商の偶奇も同じになる。先行するchecked numeratorの計算や、そのoverflowを省かない。係数を持たない入力とpower-of-two分母は既存経路を通る。摩擦行のQ32 numeratorとdeterminantにこの正確な共通係数がある場合、除算の整数幅を縮小できる。近似逆数やfloatは使わない。

## 接触点の座標変換

warm contactの`Local`は既存の`PositionLocal`へ接続する。checked conjugation、point subtraction、回転の順を保ち、Geometryの成功済み姿勢行列のTransposeを使う。共役Quaternionから作る行列とTransposeは同じ丸め結果になる。GeometryなしとLegacyは元のConjugate／Rotate経路を通る。Compatible、Cached、ValidateStateの呼出位置・短絡順、温存するcontactの判断と全Body検査は変えない。新しいLocal結果の辞書やBody-validity receiptは追加しない。

## 必要な確認と記録

`eng/verify-physics-dense-scratch.ps1`は99bc953のarchiveと候補を別の私有source mirrorへ固定し、同じ診断でRelease CoreCLRの最小Sample closureだけをoffline buildする。source/product SHAを残し、既存成功suiteを網羅的に繰り返さない。

新しいDivide診断は独立BigInteger oracleから商・剰余・nearest-evenを求め、内部の既存entry pointへ正規入力を渡す。符号極値、denominator拒否、同率丸め、Int64境界、共通係数の有無とdeterminant幅を確認する。private証明やscratch fieldを書き換えない。

Local診断は元のConjugate／Rotateをoracleにし、正負identity、一般3D回転、norm64境界、非unit、共役のoverflowとpoint差の先頭overflow、Geometry共有での反復とPosition変更を比較する。既存のprivate pure-math methodを正規入力で呼び、private fieldを編集しない。

既存の短いpublic診断で、密集64Boxの逐次／workerと途中Load、Fork、後段ECS失敗・drainとretryの完全保存／event一致を確認する。性能は同じ密集64Box／初期1096接触のwarm32・測定96Tick、自然GCの短窓で旧／新を比較する。JIT条件固定の費用比較と通常JITを区別し、保存・hash・再生確認は窓外へ置く。実時間host／描画・長期64Hzの認証にはしない。

完了後は今回の私有mirror／build／CLI cacheを削除し、小さい結果、実出所、失敗や悪化を含む記録だけを残す。
