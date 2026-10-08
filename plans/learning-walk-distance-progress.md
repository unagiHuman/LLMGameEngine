# 2回目: 未学習の初期目標距離を試す

2026-10-06の「次の実験よろ」に対応。[初回](learning-walk-pilot-progress.md)の2固定指示・数値観測・同じCPU Transformerを使い、目標までの距離を変える。長期計画10節の境界を維持し、離散actionを既存PhysicsWalkのcommand tapeへ記録する。描画工程・既存Engine sourceは変更しない。

## 凍結した比較

|群|教師の初期goal|training frame|validation|model / 学習|
|---|---|---|---|---|
|fixed|8歩のみ|768|共通256frame、4／8／12歩|2層、幅32、4head、33,826 parameters、120epoch、seed17／29／43|
|mixed|4／8／12歩をseed順にcycle|768|同じ共通256frame|fixedと同じ|

両群のRIGHT教師labelは192、WAITは576。fixed教師dataは初回pilot-v2の原本hashと物理source閉包の不変を確認して新runへコピー。旧モデルをそのまま使う比較ではなく、両群とも共通の新validation cross entropyでcheckpointを選ぶ。testはcheckpoint選択に使わない。[設定](../experiments/learning-walk/config-distance.json)と[実装](../experiments/learning-walk/distance.py)。

testは新seed1008〜1011の4raw開始位置×初期goal6／10×RIGHT／WAIT＝各policy16episode。初回test開始位置、今回train／validationとraw配置重複0。train／validationに初期goal6／10はないが、mixedの教師軌跡は途中で残距離6／10を通る。test開始token列は両群のtraining全frameと重複0／16。全ての数値・embeddingが未知という汎化ではなく、新しい初期配置と目標の組合せを調べる。

教師rule、RIGHT指示時だけ8Tick進んで止まる固定戦略、fixed3モデル、mixed3モデルを同じ16episodeで実操作させる。成功は前回と同じhorizon16／Grounded／raw位置許容S/1024。距離別・RIGHT別・WAIT別に集計する。3モデルは同じtestを共有するので、48の独立test配置とは扱わない。

## 環境と確認

[JSONL環境](../src/Samples.LearningWalk/README.md)のresetにoptional `goalSteps`（1〜16、既定8）を追加。markerは初期X＋goalSteps×S/64。両指示の共通marker、観測schema、act0/1、床固定、成功許容は保持し、goalSteps・時刻・seedをモデル入力へ直接追加しない。

CoreCLR private Buildは警告0／エラー0。旧18＋追加7＝25環境検査passed。既定goal8の完全`episode.phywalk`は初回原本と全bytes hash一致。goal4／12教師、pairedgoal10、invalid goal範囲・型の旧状態保持、短horizon、goal12の完全Save／Load／Replayを確認する。

原本は `artifacts/learning-walk/distance-v1`。旧pilot-v2のdata／重み／図／報告を変更せず、新しい教師data、全epoch CSV、6重み、凍結test開始状態、全policy操作列・raw観測・終点、source／製品hashを別folderへ残す。

## 実測結果

|policy|全16episode|RIGHT goal6|RIGHT goal10|WAIT|
|---|---|---|---|---|
|教師rule|16／16|4／4|4／4|8／8|
|RIGHT指示時に8Tick進む固定戦略|8／16|0／4|0／4|8／8|
|fixed seed17|15／16|4／4|3／4|8／8|
|fixed seed29|16／16|4／4|4／4|8／8|
|fixed seed43|16／16|4／4|4／4|8／8|
|mixed seed17|16／16|4／4|4／4|8／8|
|mixed seed29|16／16|4／4|4／4|8／8|
|mixed seed43|16／16|4／4|4／4|8／8|

唯一の学習model失敗はfixed seed17・test seed1008・goal10のRIGHT。実操作は8回RIGHT後に8回WAITで、2歩分（134,217,728 raw）届かず終了した。mixed seed17は同じ初期状態で10回進んで停止した。時刻はmodel入力に含めていないため、8回停止という観測だけから内部で時刻を記憶したとは断定しない。絶対Xと残距離のどちらを使うかという機構は追加の入力介入・ablationで調べる余地がある。

学習budgetを増やさず、今回の3seed・小規模testでは距離を多様化した群が全件成功した。fixedの2modelも全件成功しているので、任意の距離での優位や一般的な改善率を主張しない。fixed seed17のcheckpointは共通validation最小のepoch24、他5modelはepoch120。選択はtestの前に行い、どれも120epochを完了した。

全8policy・128episodeの全操作／観測を保存。正常host close後にcompletedを確定し、学習中source変更0、旧pilot-v2全保存file hash変更0、保存重みの再読込logits完全一致、mixed seed17のgoal6／10記録action再実行の全観測・終点一致を確認した。教師生成・学習・評価を含む実験は746.31秒（約12.4分）。図は`experiment/results.png`／`results.svg`、集計は`experiment/report.json`、失敗例を含む原本は`*-episodes.jsonl`。

再実行:

```powershell
./eng/learning-walk.ps1 -Experiment Distance
# 別の初回runを使う場合:
./eng/learning-walk.ps1 -Experiment Distance -BaselineDirectory <completed-pilot-run>/experiment
```

## 範囲と次

Windows CoreCLR／CPU、単一scene、2固定指示、離散整数距離の小規模pilot。自由な言語・画像観測・RL・任意距離の保証とは分ける。成功条件を結果に応じて緩めない。次は左方向の操作・指示を足すか、数値のカテゴリtoken化が未使用距離に与える制限を別実験で調べる。
