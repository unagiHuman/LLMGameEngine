# 球形米の支持変更範囲と接線行の所有契約

2026-10-12。[進捗と試行結果](../plans/physics-rice-range-progress.md)。明示SphereAdaptiveの支持速度snapshotを変更Body集合へ絞り、SphereCcd／SphereAdaptiveの接線scratchを144→112bytesへ縮める。既存のQ16最近接偶数丸め、checked例外・部分更新順、候補／solve順、warm、保存形式、品質0.25mm、反復・32repair、W08／W09を変更しない。

## 支持速度の変更範囲

前回の支持callが正常終了してから、sphere normal／frictionが速度を書いたBodyをulong bitsetへ記録する。成功した各速度代入の直後に記録し、その後の角運動量・応答計算が拒否されても書込を見失わない。次の支持callはBody昇順に前回snapshotと比較し、実際に差があるBodyだけ元のchecked依存世代を更新する。重複書込と相殺はsnapshot比較で解決する。

支持impulseの書込も同じ集合へ追加し、全passが成功した後だけ集合のunionをsnapshotへcopyする。冷えた開始、full row準備、dt変更、失敗／retryではreceiptを失効させ、元の全Body比較・copyへ戻る。bulk integration／restoreの書込はこのreceiptへ持ち越さない。旧private入口`SolveAdaptiveSupport(dt)`は全Body経路を維持し、private fixtureの直接scratch書込を暗黙に変更追跡済みと扱わない。

## 接触順から直後の支持への共有

Futureの追加接触はcanonical順にsortし、既存Orderのactive roster書込loopでrank変更の最小位置とbase seedを記録する。追加しか起きない同じlocal intervalに限り、直後の支持callへ一度だけ渡す。dt、支持世代、topology世代、old／new／active件数、速度追跡の有効性を消費時に照合し、冷えたtopology、先頭挿入、整合しない件数では元の全行走査へ戻す。

変更位置より前のrankは再代入せず、新slotのedgeだけを元と同じcanonical順に登録する。base seedはrank昇順に元の`SeedAdaptiveSupport`を通し、続くBody速度比較・checked世代更新も元の順を維持する。準備／normal／摩擦の途中拒否はfinallyで失効する。receiptは次call、次Tick、Loadへ持ち越さず、保存の権威状態に加えない。既存GraphRows／TopologyBuildRows／TopologyReuseRows／Seedsは元と同じ論理量を元の段階で計上する。

## 球接線scratch

球CCD族はDirection、JacobianA、JacobianB、ResponseA、InverseMass、Impulseだけを112bytesに保持する。denominatorとResponseBは準備時以降不要なので保持しないが、準備時のCross→ResponseA→angular→左結合denominator→checked両negation→inverse massの元の順は実行する。

二方向のNormalize、axis0代入、axis1代入、warm impulse復元、Prepared公開の順を維持する。axis1が拒否された場合のaxis0部分更新も維持する。ApplyはA速度→A角運動量→A応答→B速度→B角運動量→B応答の順、対称RNEと元のraw-product拒否点を維持する。一般GrainVelocityRowの型・factory・他solverは維持し、球CCD族だけが専用二配列を所有する。Load後のcold prepared scratchと保存の権威warm値を混同しない。

## 診断と確認範囲

公開AdaptiveWork末尾へSupportVelocityBodyChecks／SupportVelocityCopyBodies／SupportVelocityTrackedCalls、SupportRosterReceiptCalls／SupportRosterReceiptRows／SupportRankPrefixReusesを追加する。処理したtrialの量を累積し、accepted Tickで公開、拒否時は最終受理値を保持する。既存workと保存形式を変えない。

RiceProbeの専用入口は`--solver adaptive --shape sphere --ticks 1`に`--support-tracking-fixtures`、`--support-roster-fixtures`、`--tangent-packing-fixtures`のどれか一つを加える。新規outputを使い、load／別fixture／CCD diagnosticsとの併用を拒否する。独立参照と旧private wrapperでchecked部分状態、丸め、canonical roster、支持seedと世代、行size／stride／warm／scratch所有を比較する。

現在探索の位置cacheとcoverage木SIMDは別の未採用試行であり、この通常契約に含めない。比較は固定製品のRelease Linux x64／SDK10.0.401／CoreCLR10.0.12／worker1で行う。AOT互換解析を有効に保つが、NativeAOT実行、Windows描画、GPU、SDK、他CPU／worker、長期64Hzの認証には広げない。
