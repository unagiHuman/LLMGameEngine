# Physics向け固定小数点3D数値：v0事前契約

日付: 2026-10-03。新しい`Engine.Physics`の数値APIと独立検証の限定契約。原W29のQuaternion/Matrix/角度関数やG5全体の完成条件ではない。[実装計画](../plans/deterministic-physics-plan.md)を参照する。

同じ作業フォルダで別チャットが[複数Sphereの限定基盤](deterministic-physics-foundation-v1.md)を実装中のため、こちらではSolverを重複作成せず、独立した製品数値候補と補足検証を担当する。既存P6や並行Solverの数値式を無断で置き換えない。

## 数値API

|項目|契約|
|---|---|
|ID|`physics-q32.32-vector-rne-checked-v0`|
|Scalar|既存`fix64-q32.32-rne-checked-v1-prototype`。signed64 raw、Int128中間、RNE ties-to-even、checked|
|Vector|immutable `PhysicsVector3(long XRaw,long YRaw,long ZRaw)`。右手系Cross|
|加減/scale/div|各成分でchecked。scale/divはscalarの丸め規則|
|Dot|raw積をX→Y→Zの順にInt128でchecked加算し、和を最後に一度RNE|
|Cross|各成分の2つのraw積の差をInt128でchecked計算し、一度RNE|
|Length|raw成分の二乗をUInt128でchecked加算し、整数sqrtをnearest整数へ一度丸める|
|Scalar sqrt|非負`raw*2^32`のnearest整数平方根。負入力拒否|
|Normalize|zeroはfalse/zero出力。それ以外はnearest raw lengthによる成分RNE除算。overflowは例外|

sqrtはOS浮動小数点を使わない。整数radicandの平方根には半整数のtieが存在しない。Int128最小値を安全に扱い、最終long範囲外を拒否する。wrap/saturateは使わない。無制限のlong全域でVector演算が閉じているとはしない。

Dot/Crossで積を先に丸める式とは結果が異なるため、本候補のIDを既存scalarや並行Physics基盤から分ける。将来採用時にはSolverの版とgoldenを明示的に更新する。

Normalizeはtiny vectorで厳密な単位長を保証しない。例えば`(1,1,0)raw`はnearest length=1rawとなり、結果の成分が各1になる。幾何法線への採用時にはtiny距離の明示fallback/拒否・unit誤差・有効質量の扱いを別契約で固定する。本APIが存在するだけで接触法線の品質を保証しない。

## 初回試験前の基準

- Dot/Cross/Length/scalar sqrtを、独立BigInteger整数・有理数oracleとraw一致で比較する。固定seedと正負tie、0、平方数±1、long/Int128境界を含める。oracleはproduction mathへ依存しない。
- 正常結果とoverflow/負sqrt/zero正規化を別判定する。中間overflowが起こる場合、最終数学値だけが範囲内でも成功へ変更しない。
- `(3,4,0)`などの既知Vector、tiny normalize、right-handed Cross、Parse/ToString往復を検査する。
- Windows x64 CoreCLR/NativeAOT、repeat runの順序付きraw payload/bytes/SHA256を比較する。Runtime/PID/clockはpayloadから外す。
- 比較器はpayloadのみ改変と、hash再計算済みの異なるpayloadの双方を拒否する。最初の異なる観測を特定する。
- 旧scalarの凍結fixtureと旧numeric probeを維持する。既存Scene、Course、GameSave、Physics契約のIDを変更しない。

## 限定Sphere基盤への補足受入

新数値候補は並行Solverへ未接続。補足検証ではその公開APIを読み取り、物理式/版は[事前基盤契約](deterministic-physics-foundation-v1.md)に従う。

|試験|事前基準|
|---|---|
|解析運動|無床/重力-8/dt1/64/二進で厳密な初期値。各Tickの連続解析位置・速度とraw一致（基盤は定加速度の半解析積分）|
|衝突|正面/反発0・1/質量1と2。独立有理数衝突速度から64raw以内、momentum誤差≤0.000001、elastic energy相対誤差≤0.00001|
|床|半径.5、重力-8、256Tick。貫通≤基盤契約1/4096、接線速度保持（摩擦0）|
|復元|warm cacheが有効な接触途中から新process再開。全suffixのSave bytes一致|
|隔離/拒否|公開Bodies/Contacts/Save改変、順序/版/上限不正。拒否前後Save bytes一致|
|微小距離回帰|1rawずつの斜め中心差を経由する半径1/8・質量1・速度±(32,32,0)・反発1。自己Save/Load bytes一致、各速度の反転誤差≤64raw、momentum誤差各軸≤64raw、energy相対誤差≤0.00001、保存法線length誤差≤4raw|
|退化調査|3D斜め法線、再hashした壊れたcache。事前契約の品質が保証されないケースは成功扱いせず課題として残す|

独立数値の一致とSolverの妥当性を分ける。未実行のARM64/他OS、全旧回帰、fresh clone/CI/正式保存点は今回の主要経路確認に含めない。性能は観測のみで、汎用Physicsのp95/zero allocation閾値はまだ設定しない。
