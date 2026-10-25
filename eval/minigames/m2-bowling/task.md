# 2投のボウリング

3Dのレーンでボールを転がしてピン10本を倒すゲームを作ってください。球は(0,0.25,0)、レーン幅4m、前方+Zへ延びます。ピンはz=4から始まる4段の三角形（1/2/3/4本、間隔0.55m、高さ0.8m）です。左右入力で投球方向を調整し、Spaceの押下端で球を毎秒8mで発射します。調整なしは中央方向です。球とピンの衝突・ピンの転倒を物理として扱い、倒れたピンは同じ試合で重複して数えないでください。

投球は発射から256tickで確定し、残ったピンを保って次の球を初期位置へ戻します。2投後に試合終了。少なくとも1本倒せたらWon=true、0本ならLost=true。UIには倒した総数と投球数を表示。Rで全ピンと投球をリセットします。Inspectに `throws`（発射回数0〜2）、`pinsDown`（Scoreと同じ0〜10）、`ended`（2投が確定したか）を追加します。試合の保存／復元も実装してください。

公開する再現条件：中央へ1tick Space、255tick待機、再び1tick Space、255tick待機で2投終了し、少なくとも1本倒れます。1投目確定時に保存／1tick更新／復元しても、状態と再保存bytesが完全に戻ることを確認します。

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
