# 球形米の接触スロット再利用 v1

2026-10-11。[候補prefix再利用](physics-rice-grid-cursor-v1.md)に続くSphereCcd限定の接触更新検索削減。既に分かっている持続接触のworking slotへ書込み、新規・不明slotは従来のhash検索へ戻す。数値結果・warm対応・候補／接触順・保存を維持する。実測と受理範囲は[進捗](../plans/physics-rice-contact-slots-progress.md)へ記録する。

## working slotの保証

`BeginPersistentContacts`で受理済みwarm行をworking配列へコピーし、既存hashを作る。trial中は既存行の更新と末尾への追加だけを行い、行を移動・削除・再利用しない。Tick末のcompact／sortはaccepted配列へ行うため、このtrialのworking indexを変更しない。

SphereCcd pairは既存`GrainSpherePairPreparation.ContactSlot`に保存したfeature0のslotを使用する。`PreparePersistentContacts`のfresh witnessを`AppendPersistentPair`へ渡す際、既知の非負slotも渡す。slotが不明／新規の場合は元のStore検索・新規追加を実行し、戻り値を従来どおりpair準備へ保存する。候補mappingの履歴resetでslot情報を忘れても、次の従来検索で現在working rowを取得できる。

Sphere以外の二点pairや旧SolverからのAppendは既知slotを渡さず、従来hash経路を使う。幾何・normal／anchor算術・発見判定・counterを省略しない。

## 鍋・床のスロット

SphereCcdのconstructor準備で`Count*2`個のintを確保する。追加payloadは1,000Bodyで8,000byte、array headerや総heap実測とは区別する。Tick／substep／build中の追加割当は0。

Sphere壁はBodyごとに鍋feature0、床feature2の二つである。`Body*2+Feature/2`へworking slotを保存し、二つのfeatureを混同しない。SphereCcdの`BeginPersistentContacts`で全要素を`-1`へ初期化し、コピー済みwarm行の`B==-1`かつfeature0／2だけをseedする。その直後の`BeginSphereTickPreparation`やpair履歴resetでは、このmapをclearしない。

`StoreSphereWall`は非負slotなら同じ行を更新して戻り、表を書き戻さない。未登録なら従来Storeを実行し、返されたslotを表へ登録する。geometryや鍋Poseのcacheではなく、同じkeyの格納先だけを再利用する。旧Solverの鍋／床は従来Storeへ戻す。

## warm更新・容量・拒否

従来Storeの既存行更新を共通`UpdatePersistent(index,value)`へ抽出する。hash経路・既知slot経路ともに次を同じ式と順で実行する。

1. old／new normalの元のQ16 Dotが`19*S/20`より大きいことを確認する。
2. ParameterA／Bの差がそれぞれ`S/25`以下なら、old NormalImpulse／PreviousStepを引き継ぐ。
3. その場合もnormal全要素の完全一致が必要なTangentImpulse0／1の引継ぎを維持する。
4. working行を元の位置へ書込み、`persistentEnabled[index]=true`にする。disabled行でも従来Store同様に更新して再有効化する。

slotの既知性だけでwitness対応やwarm継承を認めない。`FindPersistent`のenabled条件を更新条件へ追加しない。既存keyの更新は従来どおり容量検査前に実行する。未知keyは従来hashで確認し、新規行だけ32,768上限と`RICE_PERSISTENT_CONTACT_COUNT`を通す。容量満了の実験を行わなければ、この点はコード上の保証として記録する。

拒否後の再試行／次Tick／Loadではaccepted行からmapを再seedし、拒否trialのslotを持ち越さない。mapとpair slotはSave対象外で、W08・warm保存順・時計・幅hint・統計を変更しない。

## 限定確認と境界

同W08 warm入力の全32Tick Save／全整数統計、旧golden、二回目あおりのLoadと再実行、既存CCD12へ絞る。既知rowのwarm条件分岐、disabled更新、鍋／床のseed・新規作成・再更新・再seedは対象kernel fixtureで比較する。

対象kernelは同じ入出力の格納更新を比較し、反射呼出・CPU accountingの費用を明記する。全Tickでの利益とは分ける。候補／CCD、soft・friction・relaxation、品質0.25mm／最大32repair、旧既定cached／Capsuleを維持する。局所時計／Jobs・準備全体のTick一回化、新GPU／Native／SDK／一般World・ECS／他CPU・Target／長時間／全root Buildは対象外。
