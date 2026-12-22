# Gameplay Design Patternsを改善候補へ結び付ける

原典：Staffan Björk & Jussi Holopainen の公開Wiki https://gdp.cse.chalmers.se/index.php?title=Main_Page 。以下は既存ページの **パターン名・参照リンク** と、それを使った独自の検討質問であり、本文の転載ではない。

## 実在するパターンの選択例

|候補（既存Wikiへのリンク）|設計上の相談に使える問い|想定される副作用・検証点|
|---|---|---|
|[Cooldown](https://gdp.cse.chalmers.se/index.php?title=Cooldown)|強力な行動を連続できないようにすると、いつ使うかの判断が生まれるか|待機だけが増えるなら作業化する|
|[Budgeted Action Points](https://gdp.cse.chalmers.se/index.php?title=Budgeted_Action_Points)|共通の行動予算を複数の手段に配分すると選択が生まれるか|最適配分が固定化していないか|
|[Converters](https://gdp.cse.chalmers.se/index.php?title=Converters)|資源を別の資源へ変えることで意思決定や循環が生まれるか|無限増殖や価値のない中間通貨がないか|
|[Collecting](https://gdp.cse.chalmers.se/index.php?title=Collecting)|収集物が移動・発見・学習・意思決定に寄与するか|作業的な回収だけにならないか|
|[Check Points](https://gdp.cse.chalmers.se/index.php?title=Check_Points)|失敗時の巻き戻し距離は目標の緊張感と釣り合うか|長過ぎる罰やリスクの無効化がないか|
|[Dynamic Difficulty Adjustment](https://gdp.cse.chalmers.se/index.php?title=Dynamic_Difficulty_Adjustment)|上達が異なるプレイヤーにも挑戦を保てるか|上達が無意味だと感じられないか|
|[Asymmetric Goals](https://gdp.cse.chalmers.se/index.php?title=Asymmetric_Goals)|異なる目標を持たせると新しい駆け引きが生まれるか|理解負荷と不公平感が増えないか|
|[Alarms](https://gdp.cse.chalmers.se/index.php?title=Alarms)|行動が敵や世界へ通知されるとリスクが可視化されるか|演出だけにならないか|
|[Analysis Paralysis](https://gdp.cse.chalmers.se/index.php?title=Analysis_Paralysis)|選択肢が多過ぎてテンポが悪化していないか|意思決定の自由を削り過ぎないか|

上記リンクのタイトルはWikiのパターン名。ページが未完成／改名された場合は分類ページ https://gdp.cse.chalmers.se/index.php?title=Category:Patterns を確認する。

## 再利用する際の6手順

1. 問題を観察可能な形にする（例：「移動の大半がダッシュで、歩行のメリットが認識されない」）。
2. 「どの体験を作りたいか」を先に書く（爽快感／焦り／探索など）。
3. 対象のパターンを1つ選び、実装するルールと想定Dynamicsを具体的に書く。
4. 意図しない副作用（待機時間、複雑化、不公平、メタの作業化）を先に列挙する。
5. 元のゲーム性を削っていないか確認し、小さな実験にする。
6. 結果の原因を1つに絞れないなら、次の試験では変更の数を減らす。

パターンの採用は改善の十分条件ではない。参照リンクは原典の所在を示すもので、効果の実証を意味しない。
