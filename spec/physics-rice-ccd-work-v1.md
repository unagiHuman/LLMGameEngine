# 球形米のgrid cellごとの27Head共有 v1

2026-10-11。[Sphere予測／CCD v8](physics-rice-sphere-ccd-v8.md)と[法線行縮小・準備融合](physics-rice-sphere-rows-v1.md)に続く、SphereCcd限定のgrid候補生成費用の整理。旧数値結果との完全一致を条件とし、W08・Solver選択・候補集合と順・区間幅・CCD証明を変えない。この契約には測定結果を含めず、速度改善や64Hz達成は対応する実測記録で判断する。

## 対象経路と作業領域

`RiceGrainWorld.BuildPairs`は従来と同じ順で`grid.Build(positions)`、`positions.CopyTo(pairOrigin,0)`、`pairCount=0`を実行する。その後、SphereCcdだけが`RiceGrainSphereCandidates.cs`の`BuildSphereGridPairs`を使い、成功後に従来と同じ`pairRevision=unchecked(pairRevision+1)`を一回行う。他のSolverは元の候補生成loopを維持する。

`BeginSphereTickPreparation`の初回確保に`Count*27`個のint scratchを加える。これは既存のSphereCcd constructor準備から呼ばれ、Build／Tick時にこの配列を生成しない。1,000Bodyで108,000byte（約105.47KiB）のpayloadになり、配列headerや他の作業領域を含む総heap・実測メモリ量とは区別する。

scratchは各Body IDに27Headのrowを持つ。同じcellのBodyが共有するrowの所有者は、そのcellに属する最小Body IDとする。追加の辞書・cell一覧・stampを作らず、全rowのclearも要求しない。

## 最小IDによる現在buildのrow保証

`GrainGrid.Build`はBody ID降順にcellへ挿入し、各Bodyの`Next`を既存Headへ接続してHeadを自IDへ更新する。このため各cellのHeadはそこに属する最小IDになり、HeadからのリンクはID昇順になる。

候補生成のouter loopは従来どおり`i=0..Count-1`。自cellのHeadを`first`とすると、最初にそのcellを処理するBodyは必ず`i==first`である。そのBodyが`row[first*27]`の全27要素を現在gridのHeadへ上書きし、同cellの後続Bodyは上書き済みrowを読む。

この保証は各`BuildPairs`に独立して成立する。別buildでcell所属や最小IDが変わっても、そのbuildの最小IDが先に現在rowを全上書きする。build中はpositions・gridを変更しないため、前Tick・prediction・終端検査など別buildの古いrowを読まない。rowが部分的に古い場合も、最初のBodyによる全上書き前には共有経路で読まれない。

## 境界とHeadの評価順

各cell座標が全て`[-1023,1022]`にある場合だけ、元の`dz`／`dy`／`dx`順で27Headを先に読む。この範囲なら全近傍Keyが既存gridの有効範囲`[-1024,1023]`に収まり、整数cell加算もoverflowしない。

`Head`は既存gridのKeyとhash bucketを読むだけで、gridやBodyを更新しない。最大1,000Bodyに対してbucketは8,192個あり、現在buildの探索も満杯にならない。したがって有効範囲内のHeadをpair算術より前へ移しても、新しい例外やBody・pair状態の変更を挟まない。

上記範囲外では元のnested loopへ戻し、各Head読取の直後にそのcellのpair算術を実行するinterleavingを維持する。境界の近傍Keyで起こる`RICE_GRID_BOUNDS`と、それ以前のpair算術・容量拒否の順を変えない。`grid.Build`や`CellOf`自身の既存checked算術・境界拒否も変更しない。

## pair集合・順・丸め・容量

共有するものは27個のHeadだけである。各Bodyは従来と同じ近傍順、同じHeadからの`j=grid.Next[j]`リンク順で全partnerを走査する。cell単位にpairをまとめず、近傍・Body・pairを省略しない。

`AppendSphereGridPair`は次の元の判定と評価順を維持する。

1. `j<=i`を除外し、保存するpairは`(i,j)`のままとする。
2. `positions[j]-positions[i]`を元のcheckedベクトル減算で求める。
3. 同じ`reach=Cell`でX／Y／Zの軸距離を判定する。
4. `GrainVector.Dot(delta,delta).Raw`と`(F(reach)*F(reach)).Raw`の元のQ16・nearest-even丸めを使って距離を比較する。整数squareだけの別比較へ置き換えない。
5. 採用pairについてだけ`pairCount==pairs.Length`を確認し、同じ位置で`RICE_PAIR_COUNT`をthrowする。
6. 元と同じ順で`pairs[pairCount++]=(i,j)`をappendする。

途中で拒否した場合は`pairRevision`を進めない。正常終了した場合だけ一回進める。上限65,536組、pairOrigin、以後の持続接触mappingとwarm row順、候補を受け取るすべての経路を維持する。

## 保存と維持する境界

Head rowはSave対象外の作業領域であり、Body・warm接触・clockの保存authorityを追加しない。Load後の新Worldでもconstructor準備を行い、最初のbuildで現在rowを作る。拒否によってscratchが途中まで更新されても、受理済みBody・warm・Tick・統計・時間をpublishしない既存の失敗atomic契約を維持する。

- W08数値Contractと保存形式、公開mode／既定、SphereCcd以外のSolver。
- static／swept候補集合と順、相対運動coverage、Impulse前後のmotion guard、幅hintと区間幅。
- canonical接触順、soft法線・摩擦spin・hard relaxation、warm保存・再開。
- 候補65,536組・持続接触32,768行、fresh residual、0.25mm上限、最大32pass repair。

この変更に新しいCCD算術、motionの近似、pass削減、品質上限の緩和は含めない。

初期試作のInt64 sweep距離経路、同clockの鍋geometry cache、対称candidate membershipの3変更は採用しない。現行の実行経路はこれらを元へ戻しており、試作Sourceは`prototype-source`と対応する進捗記録にのみ残す。このgrid共有契約の機能・確認結果へ合算しない。

## 必要な確認範囲

実行確認は元の候補生成との全pair列・pairCount一致、既存CCD fixture、短い全Tick Save・整数統計とLoadへ絞る。同cellの先頭／後続IDと別buildのHead変更は現在buildの全上書き保証をレビューする。近傍Keyの範囲外fallback、容量拒否、pairRevisionは元の評価順と成功後の更新を構造で確認し、専用の合成overflow／容量試験を追加しない。性能については同じ候補入力での費用と、同じwarm入力の短いあおりにおけるTick全体を区別する。

統合確認は既存CCD fixture、全Tick Save・統計一致、保存／Load、独立侵入oracleへ絞る。この仕様だけで受理済みや64Hz達成としない。新GPU実行、NativeAOT、SDK、一般World／ECS、他CPU／Target、長時間・出荷と全root Buildは今回の範囲外。
