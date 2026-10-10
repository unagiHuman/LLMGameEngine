# 最初の自前学習実験: Learning Walk

2026-10-06。描画・物理を統合して push 済みの main `cdba8f3b09aec8a28ee9fc997b071376f875726c` を基点に、`codex/learning-walk-experiment` で実施。ユーザーの「最初の実験を出来るところまで」という依頼に対する、小型ゲームエージェントの実験である。

参照は[長期計画10節](CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md#10-simulationと描画mlの分離)と[週次計画](CSharp_LLM_First_Engine_Weekly_Plan_104w.md)の物理・ML境界。モデルの実数出力をSimulationの状態へ直接書かず、選んだ離散入力を既存APIへ渡して記録する。Neural Rendering工程の達成とは別。

## 実装

- [環境](../src/Samples.LearningWalk/README.md): 既存 PhysicsWalk の Compile Link、固定床、有限16 Tick、JSONL reset/step/close。raw座標はlossless十進文字列。
- [学習](../experiments/learning-walk/README.md): CPU PyTorch 2.14.1、ランダム初期化 Transformer、2層・4 head・幅32、33,826 parameters。instruction4 token＋距離／接地／X／Z＋ACTから2操作を選ぶ教師模倣。
- [実行入口](../eng/learning-walk.ps1): private CoreCLR build、環境検査、教師生成、3 training seed の指示あり／maskモデル、同じholdoutで実操作、保存重み再読込と記録操作再実行。

両指示で観測markerは初期X＋0.125。RIGHTはmarker到達後に待つ、WAITは初期X維持。成功は16 Tickの終点・接地・位置許容S/1024等で判定する。seed、tick、成功flag、教師actionはモデル入力に含めない。指示なしの決定的モデルは同じ配置の両指示で同じ操作列になり、paired成功率の上限は50%。

## 凍結した設定と入力

train24 seed・48 episode・768 frame（23 unique raw配置）、validation8 seed・16 episode・256 frame。教師ラベルはWAIT576／RIGHT192。test8 seed・16 episodeで、負X/Zのraw開始配置を使う。train/validation/testのraw配置重複0を実測拒否。test開始token16件のうち6件は粗い量子化後にtrain frameと一致するので、入力token全体が未知という結果ではない。

120 epoch・learning rate0.003・batch128・training seed17／29／43を実験前に固定。最小validation cross entropyでcheckpoint選択、testは選択へ使わない。各policyのtest resetを保存した原本と一致照合する。新結果のみへ書き、過去の失敗・goldenを変更しない。

## 原本と検証

原本は `artifacts/learning-walk/pilot-v2`。CoreCLR Buildは警告0／エラー0。環境18検査passed（正／誤操作、不正入力保持、完全PHYWALK1 Save／Load／Replayを含む）。`experiment`に凍結設定・評価開始配置・全source/製品hash・教師data/hash・重み/hash・全loss CSV・全評価操作列／raw状態を残す。

`pilot-v1`はBuild前にlocal pip targetのACLでtorchを読めず失敗。原本failure.jsonを保持し、プロジェクト内packageだけを親の標準ACLへ戻してv2へ再試行した。評価条件の緩和はない。

## 実測結果

|policy|成功episode|成功率|
|---|---|---|
|指示ありTransformer、seed17／29／43|各16／16|各100%|
|指示mask Transformer、seed17／29／43|各8／16|各50%|
|教師rule|16／16|100%|
|常にWAIT|8／16|50%|
|常にRIGHT|0／16|0%|
|random（固定seed）|2／16|12.5%|

指示ありの各modelはRIGHT8／8・WAIT8／8、指示maskはRIGHT0／8・WAIT8／8。重みのdisk再読込後logits完全一致、記録actionを再実行した全観測・終点完全一致、paired mask操作列一致、実験中source変更0、環境host正常closeを確認してcompletedを確定した。学習は各約7.5〜9.0秒、6model計約48.2秒。教師生成・全評価を含む実験は945.54秒（約15.8分）で、既存Walkの完全候補検証を省略していない。

`results.svg`が実験生成図、追加のMatplotlib3.10.8図は`results.png`／`results-matplotlib.svg`。入力report／CSV／traceは追加描画で変更しない。CPU／CoreCLRの限られたpilot結果である。

終了後、Windowsのpipe出力でも日本語をUTF-8に保つ`PYTHONUTF8=1`を入口scriptへ追加した。v2のJSON・dataset・traceは明示UTF-8で正しく保存済み。source-hashes.jsonは変更前の入口scriptを含む実行時原本であり、この事後の表示用環境設定を学習性能の追加検証とは扱わない。

## 範囲

2つの固定日本語文字列、数値観測、固定距離・単一scene、少数の開始配置のpilotである。自由な言語理解、画像観測、RL、複雑なゲーム攻略、大量並列学習、GPU／他Target／NativeAOT推論の認証はしていない。wrapper task metadataを保存から継続するresume APIも未提供。

次に距離の異なる目標か「左へ進め」を一つ追加し、別版の評価配置を事前固定して再学習する。その後に画像観測・報酬学習へ進む。
