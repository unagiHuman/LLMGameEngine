# 球形米の候補prefix再利用 v1

2026-10-11。[27Head共有](physics-rice-ccd-work-v1.md)の共有rowをSphereCcdだけで進め、既に除外したBody IDのリンクを後続Bodyが再走査する費用を減らす。数値契約・W08・候補列・拒否順を維持する。性能と受理結果は[進捗](../plans/physics-rice-grid-cursor-progress.md)へ記録する。

## rowとcursorの寿命

`GrainGrid.Build`はID降順で挿入するため、cellのHeadは最小ID、Next列は昇順になる。候補生成は全BodyをID昇順で処理する。同cellのBodyもその部分列なので、現在の`i`より後に処理するBodyのIDは必ず大きい。

自cellのrow所有者は、従来どおり変更していない`grid.Head`から求める。所有者がそのbuildで最初に処理される際、全27要素を現在gridのHeadへ上書きする。rowのcursorを所有者の計算に使わない。追加配列・辞書・stamp・全clearは不要で、既存の108,000byte／1,000Body payloadとbuild内追加割当0を維持する。

各近傍列では、共有rowから読み取ったIDが`j<=i`である間だけNextを進め、最初の`j>i`又は`-1`をrowへ保存する。そのIDから後ろを従来どおり列挙する。**有効な候補列を走査した後の終端をrowへ保存しない。** その後ろにあるpartnerは後続Bodyにも必要になり得る。

次のbuildでは、そのbuildの最小IDが必ず全27要素を上書きする。cell所属や所有者が変わった場合、前buildが拒否されてrowが途中まで進んだ場合も、この初期化を経る。Tickをまたぐ候補authorityや保存状態を追加しない。

## 集合・順・例外の維持

除去するprefixは元の`AppendSphereGridPair`でも最初の`j<=i`でreturnしていた列である。その時点では位置の読取・ベクトル減算・距離判定・容量判定・pair appendを実行していない。後続の同cell Bodyでもこのprefixは必ず対象外になる。

残る列は元のID昇順列のsuffixであり、dz→dy→dxの近傍順とBody順を変えない。元のQ16減算・丸め距離・軸判定・pair append・65,536組上限をそのまま通す。候補数と全tupleの並び、成功後だけのpairRevision更新を維持する。

安全cell範囲`[-1023,1022]`外は従来のHead／pair算術のinterleavingへ戻す。境界fallbackにはcursorを使わず、既存候補追加後の`RICE_GRID_BOUNDS`を含む拒否順を維持する。grid.Nextはbuild中に不変で、有効なIDだけを持つ。

接触準備、swept候補、相対coverage、CCD、soft／friction／relaxation、warm保存、区間幅、pass、0.25mm上限と最大32repair、旧既定cached／Capsuleは変更しない。

## 限定確認

固定W08 Tick128 COMの同process旧新kernel比較で、全candidate列と順を比較する。走査suffixを誤って失う変更、負座標、次buildの所有者交替、容量拒否後の再build、候補追加後の境界拒否は小さなkernel専用配置で確認する。これらの合成COMは受理物理Sceneやpublic位置上限の認証には使わない。

統合は既存CCD12、同入力交互32Tickの全Save／全整数統計、二回目あおり32Tickの再実行／Loadと侵入oracle、再利用LabのCPU入口へ絞る。成功済みquiet96／cold128や変更していない摩擦fixtureを繰り返さない。新GPU・NativeAOT・SDK・一般World／ECS・他CPU／Target・長時間・全root Buildは対象外。
