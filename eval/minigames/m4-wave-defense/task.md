# 3 Waveの防衛

迫る敵を弾で撃つ3Dゲームを作ってください。プレイヤーは原点付近、初期体力3。床は幅8m、奥行16m。敵は+Z方向から原点へ毎秒1mで進み、接触すると体力を1減らして消えます。初期の照準は+Z方向、左右・前後入力でプレイヤーを毎秒2m移動。Spaceを押している間は16tick間隔、毎秒12mの弾を+Z方向に発射します。弾と敵の当たり判定で1発撃破。敵は同時に1回だけ倒されます。

第1 Waveは3体、第2は4体、第3は5体。各Waveの敵は同一直線x=0、z=8/9/10…に配置し、全敵を処理した32tick後に次Waveを開始。撃破はScoreに加算、接触消滅は加算しません。体力0でLost=true、3 Waveの全敵を撃破したらWon=true。UIにWave・Score・体力を表示してください。Inspectに `wave`（1〜3）、`kills`（Scoreと同値）、`health`（0〜3）を追加します。

公開する再現条件：移動せず1920tick Spaceを押し続けると12体撃破してクリア。無入力1920tickなら体力0で敗北。Rでリスタートします。

## 共通条件と公開する状態問い合わせ

配布された公開C# SDKだけで作ってください。3Dのプレイ画面・操作説明・進行状況を用意し、通常起動で人が遊べるようにしてください。解答専用の入力列検出・tick番号による勝利・別の簡易シミュレーションは禁止です。表示用と判定用は同じゲーム状態・更新処理を使ってください。

作業フォルダの `Game/` が空のゲームです。`EvaluationContract.cs` は変更せず、`MiniGame.cs` と `Program.cs` などへ実装してください。状態契約は次の通りです。

- `public static IMiniGame MiniGameEntry.Create()`：新しい初期状態を返す。
- `IMiniGameStatus`：`long Tick`、`bool Won`、`bool Lost`、`int Score`。初期Tick=0、以後は勝敗決定後もStepごとに1増える。初期Won/Lost=false、Score=0。
- `void Step(int moveX, int moveZ, bool primary, bool reset)`：1/64秒の更新。軸は-1/0/1、ボタンは押されている状態。primaryの押下端はゲーム側で検出する。3D位置の+Zが前、+Xが右。通常操作はW/SとD/Aを各軸へ、Spaceをprimary、Rをresetへ対応させる。
- `string Inspect()`：JSON object。必須の `tick`（整数）、`won`／`lost`（真偽）、`score`（非負整数）はプロパティと同じ値にする。課題固有のfieldは下記。NaN・Infinity・重複fieldは禁止。
- `byte[] Save()`／`void Load(byte[] state)`：状態の保存／復元。保存直後に1tick進めて復元しても、Inspectと再保存bytesが保存時へ完全に戻ること。保存容量は1MiB以下。
- `void CapturePpm(string newPath)`：表示用の実Rendererから代表画面を取得し、P6 RGB8形式で保存する。ヘッダは `P6\n<width> <height>\n255\n`、64〜4096px、全体16MiB以下。黒一色・単色の画像は不可。GPU確認を指定した場合だけ呼び出す。判定のために絵を捏造しない。
- `Dispose()`：所有資源を回収する。

判定器はBuild後のDLLを別processへ読み込み、Mainを起動せず上記adapterへ入力する。各caseは独立した新規gameを使う。入力は固定され、最大4096tick/segment、case全体は短時間で完了する必要がある。resetはゲーム内容を初期化するが、判定用Tickは巻き戻さない。LoadだけはTickを保存時へ戻す。

通常の見た目や画質・性能の合格を、状態判定だけでは認定しない。GPU未指定なら画面確認は「未確認」。判定器・task.md・manifest・SDK・状態契約を編集した場合は失格となる。確認とBuildには作業開始時に案内された `eng/eval-minigame.ps1` の `-Action Build|Check|Finish` を使う。途中のCheckも回数に含まれる。最終Finish時には人の介入の有無、使用token数（不明なら理由）を申告する。
