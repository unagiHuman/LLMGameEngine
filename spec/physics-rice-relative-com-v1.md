# 球形米の相対COM差・摩擦行準備の再利用 v1

2026-10-11。[Cloud引継ぎ](../plans/physics-codex-cloud-handoff.md)の次工程。
SphereCcdの接触探索入口で計算した `COM[B] - COM[A]` を、同じ候補姿勢のdrift・分離証明・Sphere witnessへ渡す。
計算済み整数値の共有であり、新しい接触解法や幾何近似ではない。
加えて、SphereCcdの摩擦行準備で対称なB側のJacobian・Responseと角応答DotをA側から再利用する。

## 適用と維持する契約

- SphereCcdはSphereを必須とするため、witnessは両COMそのもの。入口の差を距離判定・normal生成・分離証明の登録にも使える。位置を変更する処理を共有の間へ挿入しない。
- 正接触のdrift検査とActivateを先に行い、その後にnegative certificateを確認する。driftのSquared上限、証明のL1とMarginの厳密不等号を維持する。
- Q16のchecked減算・元の括弧・Squared・LengthRaw・NormalizeTwiceを維持する。微小距離の軸Cross fallbackも変えない。
- `tests`、manifold refresh/reuse、証明reuse、known slotの更新、canonical順とwarm継承条件を維持する。
- Capsule、SphereContacts、Localの旧wrapperとaxis／margin guardを保持する。公開API・数値Contract・W08・品質0.25mm／最大32repair・拒否後の受理状態保持を変更しない。
- 新配列・新cache・Tick中の追加割当を導入しない。CCD専用分岐の費用を含めて全Tickで採否を判断する。

## 球の摩擦行準備

SphereCcdのcontact planeはpairで `ArmB = -ArmA`、wallで `ArmB = 0`。SphereのResponseは姿勢に依存しない等方慣性の積である。
実接触の有限なnormal／radius／tangentではchecked演算と負値化が安全な範囲に収まり、nearest-even丸めは符号に対して対称。
成分の保守的上限はnormal `S+4`、arm `9708`、tangent `S`、Jacobian `19416`、Response約 `2.22e6`。Dotの整数中間値は約 `1.3e11` 以下でInt64境界から十分離れる。
したがってpairのB JacobianとResponseをA側の負値とし、`Dot(-ja,-ra)` を同じ丸め済み `Dot(ja,ra)` で置き換えられる。
wallのB側はゼロを保つ。分母は元の `linear + angularA + angularB` の左結合を維持し、逆質量の除算も変えない。
任意のInt64値に対する汎用演算の書換えではなく、既存SphereCcd接触行でのみ使用する。
旧 `VelocityAxis`、tangent生成、warm Impulse復元と適用順は維持する。

## 今回の必要な確認

Linux x64／固定SDK10.0.401／CoreCLR／Release／worker1で、編集前の製品とTick128保存を先に確保する。
変更前後を同processの独立AssemblyLoadContextへ読み込み、同じ入力・warm32／measure32・交互先行順・自然GC・同じprofile設定で比較する。
各warm／測定TickのSave全byteとLastStatistics全整数項目を時計外で照合し、StepとPreparation内訳を記録する。

接触／CCDの12fixture、あおりの保存再開／再実行と独立侵入oracle、旧Capsuleの代表経路を対象にする。
摩擦軸は旧generic計算と専用計算の全Jacobian／Response／Direction／分母／逆質量／Impulseを直接照合する。
通過防止・拒否のSave／Tick／統計保持と同入力の再試行を維持する。
旧Windows計測から改善率を算出せず、短窓をhost64Hz・実GPU・NativeAOT・SDK・他CPU・長時間の認証へ広げない。
結果と採否は[進捗](../plans/physics-rice-relative-com-progress.md)へ残す。
