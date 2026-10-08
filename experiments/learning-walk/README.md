# 最初の学習実験: 指示から離散操作を学ぶ

既存の C# `PhysicsWalkGame` を環境にして、ランダム初期化の小型 Transformer を CPU で学習する。最初に経験する研究の流れは **環境を定義 → 教師データを生成 → 学習 → 未使用の開始配置で実操作 → 指示なしの対照実験 → 失敗と再現用記録を読む**。

今回は「右へ進め」「待て」という2つの固定文字列と数値観測から、RIGHT / WAIT の2操作を選ぶ模倣学習。汎用 LLM の事前学習、自由な文章の理解、画面を見て行動する能力、強化学習はまだ扱わない。エンジンの ML 描画工程とは別の小さなゲームエージェント実験である。

## 実行

リポジトリの `.tools/dotnet` が利用可能で、Python 3.12 が必要。初回の CPU PyTorch はプロジェクトの `.tools/learning-python-packages` に入れる。

```powershell
./eng/learning-walk.ps1 -SetupPython
# 導入済みなら:
./eng/learning-walk.ps1
# 自分の Python を選ぶなら:
./eng/learning-walk.ps1 -PythonPath C:/path/to/python.exe
```

毎回、新しい `artifacts/learning-walk/run-...` に private Build、環境検査（初回18、距離拡張後25）、教師データ、重み、学習曲線、全評価の操作列と結果を保存する。古い失敗・結果を上書きしない。GPU と既存エンジン source の変更は不要。

初回の実測では学習が1 model約8秒、教師生成と全評価を含め約16分。物理側の完全候補検証を維持しているため、学習そのものより環境を繰り返し動かす時間が長い。[実測結果と範囲](../../plans/learning-walk-pilot-progress.md)を参照。

## 自分で読む順番

1. [config.json](config.json): 課題・学習回数・3学習seed・train/validation/test の分割。
2. [run.py](run.py) の `tokens`: モデルが見られる情報の全リスト。4文字分の指示、目標までの距離、接地、X/Z位置、次の操作を問い合わせる ACT token。seed、時刻、成功判定、教師の答えを入力しない。
3. `TinyPolicy`: token embedding、位置 embedding、2層・4 head の Transformer と2操作の出力層。既存の学習済み重みを使わない。
4. `train`: 教師の操作との cross entropy を小さくする。test は重みを選ぶのに使わず、validation loss が最小の重みを保存する。
5. `evaluate`: 保存から読み直したモデルが1 Tick ごとに操作を決め、実際の C# 環境が返す次の状態を再び入力する。

評価の主指標は16 Tick 後の課題成功率。教師操作の約75%が WAIT なので、操作の正解率だけではゲームを遂行できたとは言えない。

## 比較の読み方

同じ開始配置に対して両指示を試す。両課題とも同じ marker を観測し、指示以外の初期状態は同じ。RIGHT は marker まで進んで止まること、WAIT は初期位置で待つことを終点で判定する。

指示あり3モデルと、指示4 token を同じ MASK にした3モデルを同じデータ・学習回数で学習する。教師 rule、常に WAIT、常に RIGHT、random 操作も比較する。指示なしの決定的モデルは同じ開始配置で同じ操作列になるため、両課題を同時に解けず、paired 平均成功率は最大50%。この条件も実行時に検査する。

train は24 seed・48 episode、validation は8 seed・16 episode。test は8 seed・16 episodeで、少数の pilot である。train の小さな正 X/Z 初期配置に対して test は負 X/Z の配置を使い、raw開始状態の重複を拒否する。同じ seed 数とユニーク配置数は一致するとは限らない。粗い数値 token へ変換した後の重複は別集計するため、raw配置未使用というだけで新しい言語・環境へ汎化したとは言わない。

## 保存された結果

`experiment/report.json` が集計、`results.svg` が曲線・成功率・操作軌跡。`*-episodes.jsonl` には各操作と前後の raw 状態、`*.pt` には自前学習した重み、`*-loss.csv` には全 epoch、`train.jsonl` / `validation.jsonl` には教師データを残す。`frozen-test-starts.json`、source / 製品 / dataset / 重みの SHA-256 によって比較の入力を確認できる。

モデルの実数出力は argmax で action 0/1 にし、既存の入力 API を通して物理へ渡す。モデル自体の跨Runtime決定性は主張しない。同じ記録済み action 列を reset 条件と共に再実行し、全観測が一致することを検査する。環境側では完全 PHYWALK1 の Save / Load / Replay も検査する。wrapper の指示・経過 Tick を保存から継続する resume API は今回提供していない。

## 次に変える1点

距離比較の2回目を実装した。再実行は `./eng/learning-walk.ps1 -Experiment Distance`。標準では保存済みの `artifacts/learning-walk/pilot-v2/experiment` から教師dataを再利用する。別の初回runを使う場合は `-BaselineDirectory <completed-pilot-run>/experiment` を指定する。[距離比較の設定](config-distance.json)、[実装](distance.py)、[比較条件と結果](../../plans/learning-walk-distance-progress.md)を参照。

固定8歩と混合4／8／12歩のdataは各768frame、3学習seed・同じmodel／optimizer／epoch、共通の混合距離validationで新たに学習する。testは新しい4開始位置×初期goal6／10×2指示で、旧「8 Tick進む」戦略も比較する。目標は同じ成功条件のまま変え、距離別・RIGHT別にも集計する。初期goal6／10はtrain／validationに含めないが、12歩の教師軌跡は途中で残距離6／10を通るので、全ての数値が未知という実験ではない。

この距離比較の次は「左へ進め」と負方向の操作を追加し、教師・train分割を変更して再学習するのが小さな課題。評価設定は学習前に別版として固定し、結果が悪いことを理由に成功条件を緩めない。その後に画像観測、複数行動、報酬による強化学習へ進める。
